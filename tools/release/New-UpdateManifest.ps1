[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$Version,

    [Parameter(Mandatory)]
    [string]$OutputPath,

    [string]$ReleaseNotesUrl,

    [string]$PublishedAtUtc,

    [string]$X64DownloadUrl,

    [string]$X64Sha256,

    [string]$X64InstallerPath,

    [string]$Arm64DownloadUrl,

    [string]$Arm64Sha256,

    [string]$Arm64InstallerPath,

    [switch]$AllowPlaceholderUrls
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. "$PSScriptRoot/Get-Sha256Hex.ps1"

# Load the JSON and host cmdlets from this PowerShell installation.
Import-Module -Name "$PSHOME/Modules/Microsoft.PowerShell.Utility/Microsoft.PowerShell.Utility.psd1"

function Assert-ValidSemVer {
    param([string]$RawVersion)

    $normalized = $RawVersion.Trim()
    if ($normalized.StartsWith('v', [System.StringComparison]::OrdinalIgnoreCase)) {
        $normalized = $normalized.Substring(1)
    }

    if ($normalized -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$') {
        throw "Version '$RawVersion' must use strict numeric MAJOR.MINOR.PATCH SemVer format."
    }

    return $normalized
}

function Assert-TrustedHttpsUrl {
    param(
        [string]$Url,
        [string]$FieldName,
        [switch]$AllowPlaceholder
    )

    if ([string]::IsNullOrWhiteSpace($Url)) {
        throw "$FieldName cannot be empty."
    }

    $uri = $null
    if (-not [Uri]::TryCreate($Url.Trim(), [UriKind]::Absolute, [ref]$uri)) {
        throw "$FieldName '$Url' is not a valid absolute URI."
    }

    if ($uri.Scheme -ne [Uri]::UriSchemeHttps) {
        throw "$FieldName '$Url' must use HTTPS."
    }

    if ($uri.IsLoopback) {
        throw "$FieldName '$Url' cannot point to loopback."
    }

    $hostName = $uri.DnsSafeHost.ToLowerInvariant()
    $isPlaceholderHost = $hostName -eq 'example.com' -or $hostName.EndsWith('.example.com') -or
                         $hostName -eq 'example.org' -or $hostName.EndsWith('.example.org') -or
                         $hostName -eq 'example.net' -or $hostName.EndsWith('.example.net')
    if (-not $AllowPlaceholder -and $isPlaceholderHost) {
        throw "$FieldName '$Url' uses a placeholder domain. Pass -AllowPlaceholderUrls only for offline dry-runs."
    }

    return $uri.ToString()
}

function Resolve-Sha256Hex {
    param(
        [string]$ExplicitSha256,
        [string]$FilePath,
        [string]$ArchitectureLabel
    )

    if (-not [string]::IsNullOrWhiteSpace($FilePath)) {
        if (-not (Test-Path -LiteralPath $FilePath -PathType Leaf)) {
            throw "Installer/archive file for '$ArchitectureLabel' was not found at '$FilePath'."
        }

        $computed = Get-Sha256Hex -Path $FilePath
        if (-not [string]::IsNullOrWhiteSpace($ExplicitSha256) -and
            $ExplicitSha256.Trim().ToLowerInvariant() -ne $computed) {
            throw "Provided SHA-256 for '$ArchitectureLabel' does not match computed hash '$computed'."
        }

        return $computed
    }

    if ([string]::IsNullOrWhiteSpace($ExplicitSha256)) {
        throw "Either -${ArchitectureLabel}Sha256 or -${ArchitectureLabel}InstallerPath must be provided when -${ArchitectureLabel}DownloadUrl is specified."
    }

    $trimmed = $ExplicitSha256.Trim().ToLowerInvariant()
    if ($trimmed -notmatch '^[0-9a-f]{64}$') {
        throw "SHA-256 digest for '$ArchitectureLabel' must be 64 lowercase/uppercase hex characters."
    }

    return $trimmed
}

function Build-AssetEntry {
    param(
        [string]$Architecture,
        [string]$DownloadUrl,
        [string]$ExplicitSha256,
        [string]$InstallerPath,
        [switch]$AllowPlaceholder
    )

    if ([string]::IsNullOrWhiteSpace($DownloadUrl)) {
        return $null
    }

    $validatedUrl = Assert-TrustedHttpsUrl -Url $DownloadUrl -FieldName "assets.$Architecture.url" -AllowPlaceholder:$AllowPlaceholder
    $sha256 = Resolve-Sha256Hex -ExplicitSha256 $ExplicitSha256 -FilePath $InstallerPath -ArchitectureLabel $Architecture

    $entry = [ordered]@{
        url    = $validatedUrl
        sha256 = $sha256
    }

    if (-not [string]::IsNullOrWhiteSpace($InstallerPath) -and (Test-Path -LiteralPath $InstallerPath -PathType Leaf)) {
        $fileInfo = Get-Item -LiteralPath $InstallerPath
        $entry['fileName'] = $fileInfo.Name
        $entry['sizeBytes'] = [int64]$fileInfo.Length
    }

    return $entry
}

$normalizedVersion = Assert-ValidSemVer -RawVersion $Version

if ([string]::IsNullOrWhiteSpace($PublishedAtUtc)) {
    $PublishedAtUtc = [DateTimeOffset]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ', [System.Globalization.CultureInfo]::InvariantCulture)
}
else {
    $parsedTime = [DateTimeOffset]::MinValue
    if (-not [DateTimeOffset]::TryParse(
            $PublishedAtUtc,
            [System.Globalization.CultureInfo]::InvariantCulture,
            [System.Globalization.DateTimeStyles]::AssumeUniversal -bor [System.Globalization.DateTimeStyles]::AdjustToUniversal,
            [ref]$parsedTime)) {
        throw "PublishedAtUtc '$PublishedAtUtc' is not a valid ISO-8601 timestamp."
    }
    $PublishedAtUtc = $parsedTime.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ', [System.Globalization.CultureInfo]::InvariantCulture)
}

if ([string]::IsNullOrWhiteSpace($ReleaseNotesUrl)) {
    if ($AllowPlaceholderUrls) {
        $ReleaseNotesUrl = "https://example.com/deskmate/releases/v$normalizedVersion"
    }
    else {
        throw '-ReleaseNotesUrl is required unless -AllowPlaceholderUrls is set for a dry-run.'
    }
}

$validatedReleaseNotesUrl = Assert-TrustedHttpsUrl -Url $ReleaseNotesUrl -FieldName 'releaseNotesUrl' -AllowPlaceholder:$AllowPlaceholderUrls

$assets = [ordered]@{}
$x64Entry = Build-AssetEntry -Architecture 'x64' -DownloadUrl $X64DownloadUrl -ExplicitSha256 $X64Sha256 -InstallerPath $X64InstallerPath -AllowPlaceholder:$AllowPlaceholderUrls
if ($null -ne $x64Entry) {
    $assets['x64'] = $x64Entry
}

$arm64Entry = Build-AssetEntry -Architecture 'arm64' -DownloadUrl $Arm64DownloadUrl -ExplicitSha256 $Arm64Sha256 -InstallerPath $Arm64InstallerPath -AllowPlaceholder:$AllowPlaceholderUrls
if ($null -ne $arm64Entry) {
    $assets['arm64'] = $arm64Entry
}

if ($assets.Count -eq 0) {
    throw 'At least one architecture asset (x64 or arm64) must be specified when generating update.json.'
}

$manifest = [ordered]@{
    schemaVersion   = 1
    version         = $normalizedVersion
    publishedAtUtc  = $PublishedAtUtc
    releaseNotesUrl = $validatedReleaseNotesUrl
    assets          = $assets
}

$outputDirectory = Split-Path -Parent $OutputPath
if (-not [string]::IsNullOrWhiteSpace($outputDirectory)) {
    New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
}

$json = ($manifest | ConvertTo-Json -Depth 5) + "`n"
[System.IO.File]::WriteAllText($OutputPath, $json, [System.Text.UTF8Encoding]::new($false))
Write-Host "Generated update manifest ($normalizedVersion) -> $OutputPath"
