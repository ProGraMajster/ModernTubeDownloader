[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$YtDlpPath,
    [Parameter(Mandatory)][string]$ReleaseTag,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{64}$')][string]$ExpectedBinarySha256,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
if ($ReleaseTag -notmatch '^\d{4}\.\d{2}\.\d{2}(?:\.\d+)?$') {
    throw 'Specify an exact yt-dlp release tag.'
}
$tool = (Resolve-Path -LiteralPath $YtDlpPath).ProviderPath
$binaryHash = (Get-FileHash -LiteralPath $tool -Algorithm SHA256).Hash.ToLowerInvariant()
if ($binaryHash -ne $ExpectedBinarySha256) {
    throw 'Binary SHA-256 does not match the reviewed release checksum.'
}

$directory = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath (Join-Path $directory 'evidence.json')) {
    throw 'Choose a new evidence directory for this capture.'
}
[void](New-Item -ItemType Directory -Path $directory -Force)
$utf8 = [Text.UTF8Encoding]::new($false)
$releaseCommit = Invoke-RestMethod "https://api.github.com/repos/yt-dlp/yt-dlp/commits/$ReleaseTag"
$commit = $releaseCommit.sha
if ($commit -notmatch '^[0-9a-f]{40}$') {
    throw 'Could not resolve the upstream release commit.'
}
foreach ($source in 'options.py', '__init__.py') {
    Invoke-WebRequest "https://raw.githubusercontent.com/yt-dlp/yt-dlp/$commit/yt_dlp/$source" -OutFile (Join-Path $directory $source)
}

Push-Location -LiteralPath $directory
try {
    $version = ((& $tool --ignore-config --version) -join [Environment]::NewLine).Trim()
    if ($LASTEXITCODE -ne 0 -or $version -ne $ReleaseTag) {
        throw 'yt-dlp reported a different version than the requested release.'
    }
    $helpLines = @(& $tool --ignore-config --help)
    if ($LASTEXITCODE -ne 0 -or $helpLines.Count -eq 0) {
        throw 'yt-dlp help capture failed.'
    }
} finally {
    Pop-Location
}

$lf = [string][char]10
[IO.File]::WriteAllText((Join-Path $directory 'help.txt'), ($helpLines -join $lf) + $lf, $utf8)
$hashes = [ordered]@{}
foreach ($name in 'help.txt', 'options.py', '__init__.py') {
    $hashes[$name] = (Get-FileHash -LiteralPath (Join-Path $directory $name) -Algorithm SHA256).Hash.ToLowerInvariant()
}
$evidence = [ordered]@{
    schemaVersion = 1
    version = $version
    asset = [IO.Path]::GetFileName($tool)
    binarySha256 = $binaryHash
    upstreamCommit = $commit
    files = $hashes
}
$json = $evidence | ConvertTo-Json -Depth 4
[IO.File]::WriteAllText((Join-Path $directory 'evidence.json'), $json + $lf, $utf8)
$json
