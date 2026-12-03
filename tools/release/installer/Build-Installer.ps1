[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$Version,

    [Parameter(Mandatory)]
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime,

    [Parameter(Mandatory)]
    [string]$PublishDir,

    [Parameter(Mandatory)]
    [string]$OutputDir,

    [string]$InnoCompilerPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$issPath = Join-Path $PSScriptRoot 'DeskMate.iss'

if (-not (Test-Path -LiteralPath $PublishDir -PathType Container)) {
    throw "Publish directory '$PublishDir' does not exist."
}

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

function Resolve-IsccPath {
    param([string]$ExplicitPath)

    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath)) {
        if (Test-Path -LiteralPath $ExplicitPath -PathType Leaf) {
            return $ExplicitPath
        }
        throw "Specified Inno Setup compiler was not found at '$ExplicitPath'."
    }

    $command = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    if ($null -ne $command) {
        return $command.Source
    }

    $candidates = @(
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
    )

    foreach ($candidate in $candidates) {
        if (-not [string]::IsNullOrWhiteSpace($candidate) -and (Test-Path -LiteralPath $candidate -PathType Leaf)) {
            return $candidate
        }
    }

    return $null
}

$iscc = Resolve-IsccPath -ExplicitPath $InnoCompilerPath
if ($null -eq $iscc) {
    throw "Inno Setup 6 compiler (ISCC.exe) was not found. Install Inno Setup 6 or omit -PackageInstaller to produce portable .zip archives only."
}

$arch = if ($Runtime -eq 'win-arm64') { 'arm64' } else { 'x64' }
$expectedExe = Join-Path $OutputDir "DeskMate-v$Version-$Runtime-setup.exe"

Write-Host "> $iscc /DAppVersion=$Version /DAppArch=$arch /DPublishDir=$PublishDir /DRepoRoot=$repoRoot /DOutputDir=$OutputDir $issPath"
& $iscc `
    "/DAppVersion=$Version" `
    "/DAppArch=$arch" `
    "/DPublishDir=$PublishDir" `
    "/DRepoRoot=$repoRoot" `
    "/DOutputDir=$OutputDir" `
    $issPath | Out-Host

if ($LASTEXITCODE -ne 0) {
    throw "ISCC.exe failed with exit code $LASTEXITCODE."
}

if (-not (Test-Path -LiteralPath $expectedExe -PathType Leaf)) {
    throw "Inno Setup completed, but expected installer binary '$expectedExe' was not generated."
}

return $expectedExe
