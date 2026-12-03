[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string[]]$Runtime = @('win-x64'),

    [ValidateSet('Release')]
    [string]$Configuration = 'Release',

    [string]$OutputRoot,

    [switch]$SkipTests,

    [switch]$SkipLockCheck,

    [switch]$PackageInstaller,

    [string]$DownloadBaseUrl,

    [string]$ReleaseNotesUrl,

    [switch]$AllowPlaceholderUrls
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.IO.Compression.FileSystem

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$solutionPath = Join-Path $repoRoot 'DeskMate.sln'
$appProjectPath = Join-Path $repoRoot 'src\DeskMate.App\DeskMate.App.csproj'
$versionFilePath = Join-Path $repoRoot 'VERSION'
$licensePath = Join-Path $repoRoot 'LICENSE'
$manifestScriptPath = Join-Path $PSScriptRoot 'New-UpdateManifest.ps1'
$installerScriptPath = Join-Path $PSScriptRoot 'installer\Build-Installer.ps1'

if (-not (Test-Path -LiteralPath $versionFilePath -PathType Leaf)) {
    throw "Root VERSION file was not found at '$versionFilePath'."
}

$version = ([System.IO.File]::ReadAllText($versionFilePath)).Trim()
if ($version -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$') {
    throw "Root VERSION '$version' must match strict numeric MAJOR.MINOR.PATCH SemVer format."
}

if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $repoRoot 'artifacts\release'
}

$releaseRoot = Join-Path $OutputRoot "v$version"
$publishBaseDir = Join-Path $releaseRoot 'publish'
$packagesDir = Join-Path $releaseRoot 'packages'

if (Test-Path -LiteralPath $releaseRoot) {
    Remove-Item -LiteralPath $releaseRoot -Recurse -Force
}

New-Item -ItemType Directory -Path $publishBaseDir -Force | Out-Null
New-Item -ItemType Directory -Path $packagesDir -Force | Out-Null

function Invoke-DotNetChecked {
    param([string[]]$Arguments)

    Write-Host "> dotnet $($Arguments -join ' ')"
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $($Arguments -join ' ') failed with exit code $LASTEXITCODE."
    }
}

function Assert-CleanReleasePublish {
    param(
        [string]$PublishDirectory,
        [string]$RuntimeIdentifier
    )

    $exePath = Join-Path $PublishDirectory 'DeskMate.App.exe'
    if (-not (Test-Path -LiteralPath $exePath -PathType Leaf)) {
        throw "Release publish for '$RuntimeIdentifier' is missing DeskMate.App.exe at '$exePath'."
    }

    $requiredNoticePaths = @(
        'TERMS.md',
        'Assets\Fonts\OFL.txt',
        'Assets\Fonts\README.txt',
        'Assets\Icons\LUCIDE-LICENSE.txt',
        'Assets\Notices\NAUDIO-NOTICES.txt'
    )

    foreach ($relativeNotice in $requiredNoticePaths) {
        $noticePath = Join-Path $PublishDirectory $relativeNotice
        if (-not (Test-Path -LiteralPath $noticePath -PathType Leaf)) {
            throw "Release publish for '$RuntimeIdentifier' is missing bundled notice '$relativeNotice'."
        }
    }

    $leakedPdbFiles = @(Get-ChildItem -LiteralPath $PublishDirectory -Recurse -File -Filter '*.pdb')
    if ($leakedPdbFiles.Count -gt 0) {
        $sample = ($leakedPdbFiles | Select-Object -First 5 | ForEach-Object { $_.FullName }) -join ', '
        throw "Release publish for '$RuntimeIdentifier' must not contain .pdb symbols. Found: $sample"
    }

    $leakedGeminiFiles = @(Get-ChildItem -LiteralPath $PublishDirectory -Recurse -File | Where-Object {
            $_.Name -like 'DeskMate.Providers.GeminiLive*' -or $_.FullName -match '[\\/]providers[\\/]'
        })
    if ($leakedGeminiFiles.Count -gt 0) {
        $sample = ($leakedGeminiFiles | Select-Object -First 5 | ForEach-Object { $_.FullName }) -join ', '
        throw "Release publish for '$RuntimeIdentifier' leaked unbundled provider pack files: $sample"
    }

    $providersDir = Join-Path $PublishDirectory 'providers'
    if (Test-Path -LiteralPath $providersDir) {
        throw "Release publish for '$RuntimeIdentifier' must not stage a providers/ directory: '$providersDir'."
    }
}

Push-Location $repoRoot
try {
    if (-not $SkipLockCheck) {
        Invoke-DotNetChecked @('restore', $solutionPath, '--locked-mode')
        Invoke-DotNetChecked @('restore', $solutionPath, '--locked-mode', '-p:Configuration=Release')
    }

    if (-not $SkipTests) {
        Invoke-DotNetChecked @('build', $solutionPath, '-c', $Configuration, '--no-restore')
        Invoke-DotNetChecked @('test', $solutionPath, '-c', $Configuration, '--no-build')
    }

    $assetArtifactsByArch = @{}

    foreach ($rid in ($Runtime | Select-Object -Unique)) {
        $archKey = if ($rid -eq 'win-arm64') { 'arm64' } else { 'x64' }
        $ridPublishDir = Join-Path $publishBaseDir $rid
        New-Item -ItemType Directory -Path $ridPublishDir -Force | Out-Null

        Invoke-DotNetChecked @(
            'publish', $appProjectPath,
            '-c', $Configuration,
            '-r', $rid,
            '--self-contained', 'true',
            '-p:PublishSingleFile=false',
            '-p:DebugType=None',
            '-p:DebugSymbols=false',
            '-p:RestorePackagesWithLockFile=false',
            '-p:NuGetLockFilePath=obj/publish-unlocked.lock.json',
            '-o', $ridPublishDir
        )

        # NuGet native runtime packages (such as SkiaSharp/HarfBuzzSharp) ship .pdb symbols even with DebugType=None.
        # Strip any transitive .pdb files before verifying and archiving the Release publish output.
        Get-ChildItem -LiteralPath $ridPublishDir -Recurse -File -Filter '*.pdb' | Remove-Item -Force

        if (Test-Path -LiteralPath $licensePath -PathType Leaf) {
            Copy-Item -LiteralPath $licensePath -Destination (Join-Path $ridPublishDir 'LICENSE') -Force
        }

        Assert-CleanReleasePublish -PublishDirectory $ridPublishDir -RuntimeIdentifier $rid

        $zipFileName = "DeskMate-v$version-$rid-portable.zip"
        $zipPath = Join-Path $packagesDir $zipFileName
        if (Test-Path -LiteralPath $zipPath) {
            Remove-Item -LiteralPath $zipPath -Force
        }

        [System.IO.Compression.ZipFile]::CreateFromDirectory(
            $ridPublishDir,
            $zipPath,
            [System.IO.Compression.CompressionLevel]::Optimal,
            $false)

        $primaryArtifactPath = $zipPath

        if ($PackageInstaller) {
            $installerExePath = & $installerScriptPath `
                -Version $version `
                -Runtime $rid `
                -PublishDir $ridPublishDir `
                -OutputDir $packagesDir
            if (-not [string]::IsNullOrWhiteSpace($installerExePath) -and (Test-Path -LiteralPath $installerExePath -PathType Leaf)) {
                $primaryArtifactPath = $installerExePath
            }
        }

        $assetArtifactsByArch[$archKey] = $primaryArtifactPath
    }

    $packageFiles = @(Get-ChildItem -LiteralPath $packagesDir -File |
            Where-Object { $_.Extension -in @('.zip', '.exe') } |
            Sort-Object Name)

    if ($packageFiles.Count -eq 0) {
        throw "No release package artifacts were produced under '$packagesDir'."
    }

    $checksumLines = foreach ($pkg in $packageFiles) {
        $hash = (Get-FileHash -LiteralPath $pkg.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash *$($pkg.Name)"
    }
    $checksumsPath = Join-Path $packagesDir 'SHA256SUMS.txt'
    [System.IO.File]::WriteAllText(
        $checksumsPath,
        ($checksumLines -join "`n") + "`n",
        [System.Text.UTF8Encoding]::new($false))

    $usePlaceholderUrls = $AllowPlaceholderUrls.IsPresent -or [string]::IsNullOrWhiteSpace($DownloadBaseUrl)
    $effectiveDownloadBaseUrl = if ([string]::IsNullOrWhiteSpace($DownloadBaseUrl)) {
        "https://example.com/deskmate/updates/v$version"
    }
    else {
        $DownloadBaseUrl.TrimEnd('/')
    }

    $manifestArgs = @{
        Version    = $version
        OutputPath = (Join-Path $packagesDir 'update.json')
    }

    if (-not [string]::IsNullOrWhiteSpace($ReleaseNotesUrl)) {
        $manifestArgs['ReleaseNotesUrl'] = $ReleaseNotesUrl
    }

    if ($usePlaceholderUrls) {
        $manifestArgs['AllowPlaceholderUrls'] = $true
        Write-Warning "Using placeholder https://example.com/ URLs in update.json (dry-run mode). RemoteUpdateCheckService fails closed until live URLs are supplied."
    }

    if ($assetArtifactsByArch.ContainsKey('x64')) {
        $x64Artifact = $assetArtifactsByArch['x64']
        $manifestArgs['X64InstallerPath'] = $x64Artifact
        $manifestArgs['X64DownloadUrl'] = "$effectiveDownloadBaseUrl/$(Split-Path -Leaf $x64Artifact)"
    }

    if ($assetArtifactsByArch.ContainsKey('arm64')) {
        $arm64Artifact = $assetArtifactsByArch['arm64']
        $manifestArgs['Arm64InstallerPath'] = $arm64Artifact
        $manifestArgs['Arm64DownloadUrl'] = "$effectiveDownloadBaseUrl/$(Split-Path -Leaf $arm64Artifact)"
    }

    & $manifestScriptPath @manifestArgs

    Write-Host ''
    Write-Host "Release staging complete -> $packagesDir"
    Write-Host "Checksums: $checksumsPath"
}
finally {
    Pop-Location
}
