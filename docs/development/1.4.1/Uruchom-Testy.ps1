[CmdletBinding()]
param(
    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9-]{0,31}$')]
    [string] $SessionName = 'default',
    [switch] $PrepareOnly
)

$ErrorActionPreference = 'Stop'
$manifestPath = Join-Path $PSScriptRoot 'BUILD.json'
$app = Join-Path $PSScriptRoot 'Program\ModernTubeDownloader.exe'
$applicationAssembly = Join-Path $PSScriptRoot 'Program\ModernTubeDownloader.dll'
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$utf8 = [System.Text.UTF8Encoding]::new($false)

function Assert-NoLink([string] $Path) {
    if ([IO.File]::GetAttributes($Path) -band [IO.FileAttributes]::ReparsePoint) {
        throw "Ścieżka używa dowiązania. Wybierz zwykły lokalny folder. $Path"
    }
}

function Assert-LocalAncestors([string] $Path) {
    if ([IO.Path]::GetPathRoot($Path) -notmatch '^[A-Za-z]:\\$') {
        throw 'Testy wymagają lokalnego dysku Windows.'
    }
    for ($parent = $Path; $parent; $parent = [IO.Path]::GetDirectoryName($parent)) {
        Assert-NoLink $parent
    }
}

function Assert-ApplicationClosed {
    $currentSession = [Diagnostics.Process]::GetCurrentProcess().SessionId
    $running = @(Get-Process -Name ModernTubeDownloader,ModernTubeDownloader.Updater -ErrorAction SilentlyContinue |
        Where-Object SessionId -eq $currentSession)
    if ($running.Count) {
        throw 'Zamknij ModernTubeDownloader, również w zasobniku, i poczekaj na zakończenie aktualizatora.'
    }
}

function Read-LocalArray([string] $Path) {
    if (![IO.File]::Exists($Path)) { return }
    $json = [IO.File]::ReadAllText($Path)
    if (!$json.TrimStart().StartsWith('[')) { throw "Oczekiwano listy w pliku $Path" }
    $json | ConvertFrom-Json
}

function Set-JsonProperty($Object, [string] $Name, $Value) {
    if ($Object.PSObject.Properties[$Name]) { $Object.$Name = $Value }
    else { Add-Member -InputObject $Object -NotePropertyName $Name -NotePropertyValue $Value }
}

function Get-Sha256([string] $Path) {
    $stream = [IO.File]::OpenRead($Path)
    $algorithm = [Security.Cryptography.SHA256]::Create()
    try { [BitConverter]::ToString($algorithm.ComputeHash($stream)).Replace('-', '') }
    finally { $algorithm.Dispose(); $stream.Dispose() }
}

Assert-ApplicationClosed
Assert-LocalAncestors $manifestPath
$manifest = [IO.File]::ReadAllText($manifestPath) | ConvertFrom-Json
if ([string] $manifest.commit -cnotmatch '^[a-f0-9]{40}$' -or
    [string] $manifest.exeSha256 -notmatch '^[a-f0-9]{64}$' -or
    [string] $manifest.assemblySha256 -notmatch '^[a-f0-9]{64}$') {
    throw 'Manifest BUILD.json nie zawiera poprawnego commita i sum SHA-256.'
}
$commit = $manifest.commit
$shortCommit = $commit.Substring(0, 7)
$profile = Join-Path $tempRoot "mtd-automation-smoke-manual-141-$shortCommit-$SessionName"
$mediaRoot = Join-Path $tempRoot "mtd-organizer-media-141-$shortCommit-$SessionName"
$marker = Join-Path $profile '.mtd-manual-profile'
$mediaMarker = Join-Path $mediaRoot '.mtd-manual-media'
Assert-LocalAncestors $app
Assert-NoLink $applicationAssembly
if ((Get-Sha256 $app) -ne $manifest.exeSha256 -or (Get-Sha256 $applicationAssembly) -ne $manifest.assemblySha256) {
    throw "Pliki programu nie odpowiadają kandydatowi $shortCommit. Sprawdź dołączoną paczkę."
}
Assert-LocalAncestors ([IO.Path]::GetFullPath($tempRoot).TrimEnd('\'))

$normalProfile = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'ModernTubeDownloader'
foreach ($original in $normalProfile, $env:MODERNTUBEDOWNLOADER_DATA_ROOT) {
    if ([string]::IsNullOrWhiteSpace($original)) { continue }
    $original = [IO.Path]::GetFullPath($original).TrimEnd('\', '/')
    foreach ($directory in $profile, $mediaRoot) {
        if ($directory.Equals($original, [StringComparison]::OrdinalIgnoreCase) -or
            $directory.StartsWith($original + '\', [StringComparison]::OrdinalIgnoreCase) -or
            $original.StartsWith($directory + '\', [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Katalog testowy pokrywa się z istniejącym profilem aplikacji.'
        }
    }
}

function Confirm-OwnedDirectory([string] $Directory, [string] $MarkerPath) {
    if (!(Test-Path -LiteralPath $Directory)) {
        $null = New-Item -ItemType Directory -Path $Directory
        [IO.File]::WriteAllText($MarkerPath, $commit, $utf8)
    }
    Assert-LocalAncestors $Directory
    if (![IO.File]::Exists($MarkerPath)) { throw 'Katalog nie należy do testów. Użyj innej nazwy sesji.' }
    Assert-NoLink $MarkerPath
    if (![IO.Directory]::Exists($Directory) -or [IO.File]::ReadAllText($MarkerPath) -ne $commit) {
        throw 'Katalog nie należy do tego środowiska testowego. Użyj innej nazwy sesji.'
    }
}
Confirm-OwnedDirectory $profile $marker
Confirm-OwnedDirectory $mediaRoot $mediaMarker

$pending = New-Object 'System.Collections.Generic.Stack[string]'
$pending.Push($profile)
$pending.Push($mediaRoot)
while ($pending.Count -gt 0) {
    $directory = $pending.Pop()
    foreach ($entry in [IO.Directory]::EnumerateFileSystemEntries($directory)) {
        $attributes = [IO.File]::GetAttributes($entry)
        if ($attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Dowiązanie w profilu testowym. $entry" }
        if ($attributes -band [IO.FileAttributes]::Directory) { $pending.Push($entry) }
    }
}

# The VOD pause does not apply to the independent LIVE scheduler.
$inactiveLiveStates = @('6', '7', '8', '9', '10', 'Completed', 'Partial', 'Failed', 'Cancelled', 'Interrupted')
foreach ($record in @(Read-LocalArray (Join-Path $profile 'live-sessions.json'))) {
    if ([string] $record.state -notin $inactiveLiveStates) {
        throw 'Profil zawiera aktywne, zaplanowane albo nierozpoznane zadanie LIVE. Użyj innej sesji testowej.'
    }
}
foreach ($record in @(Read-LocalArray (Join-Path $profile 'queue.json'))) {
    if ($null -ne $record.liveSession) {
        throw 'Kolejka zawiera starsze zadanie LIVE, które podlega migracji przy starcie. Użyj innej sesji testowej.'
    }
}
$updateStatePath = Join-Path $profile 'Updates\state.json'
if ([IO.File]::Exists($updateStatePath)) {
    $updateState = [IO.File]::ReadAllText($updateStatePath) | ConvertFrom-Json
    if ($updateState -isnot [pscustomobject] -or $updateState.lastInstallerRequest -or $updateState.installOnExit -or $updateState.stagedArchive) {
        throw 'Profil zawiera przygotowaną aktualizację albo niesprawdzony stan instalatora. Użyj innej sesji.'
    }
}

$settingsPath = Join-Path $profile 'settings.json'
$settings = if ([IO.File]::Exists($settingsPath)) { [IO.File]::ReadAllText($settingsPath) | ConvertFrom-Json }
            else { [pscustomobject]@{language = 'pl'} }
if ($settings -isnot [pscustomobject]) { throw 'Nieprawidłowy plik ustawień profilu testowego.' }
$downloadDirectory = Join-Path $mediaRoot 'Pobrane'
$organizerDestination = Join-Path $mediaRoot 'Uporzadkowane'
$temporaryDirectory = Join-Path $profile 'Robocze'
foreach ($directory in $downloadDirectory, $organizerDestination, $temporaryDirectory) {
    [void] [IO.Directory]::CreateDirectory($directory)
    Assert-LocalAncestors $directory
}

$safeSettings = @{
    queuePaused = $true
    autoResumeAfterRestart = $false
    autoResumeLiveAfterRestart = $false
    enableWebRemote = $false
    browserIntegrationEnabled = $false
    useCookieFile = $false
    cookieSource = 0
    cookieFilePath = $null
    useCustomYtDlp = $false
    useCustomFfmpeg = $false
    useCustomDeno = $false
    customYtDlpArguments = ''
    overwriteExistingFiles = $false
    conflictBehavior = 0
    finalOutputDirectory = $downloadDirectory
    temporaryDirectory = $temporaryDirectory
}
foreach ($setting in $safeSettings.GetEnumerator()) {
    Set-JsonProperty $settings $setting.Key $setting.Value
}
if ($settings.updates -isnot [pscustomobject]) { Set-JsonProperty $settings 'updates' ([pscustomobject]@{}) }
foreach ($option in @{automaticChecks = $false; installAtStartup = $false; mode = 0; policyVersion = 1}.GetEnumerator()) {
    Set-JsonProperty $settings.updates $option.Key $option.Value
}
if ($settings.startup -isnot [pscustomobject]) { Set-JsonProperty $settings 'startup' ([pscustomobject]@{}) }
Set-JsonProperty $settings.startup 'startWithWindows' $false

$pendingSettings = Join-Path $profile ('.settings-manual-' + [guid]::NewGuid().ToString('N') + '.tmp')
[IO.File]::WriteAllText($pendingSettings, ($settings | ConvertTo-Json -Depth 100), $utf8)
if ([IO.File]::Exists($settingsPath)) { [IO.File]::Replace($pendingSettings, $settingsPath, [NullString]::Value) }
else { [IO.File]::Move($pendingSettings, $settingsPath) }

Write-Host "Commit: $commit"
Write-Host "Program: $app"
Write-Host "Profil testowy: $profile"
Write-Host "Folder pobierania: $downloadDirectory"
Write-Host "Organizer · źródło: $downloadDirectory"
Write-Host "Organizer · cel: $organizerDestination"
if ($PrepareOnly) { return }

Assert-ApplicationClosed
$start = New-Object System.Diagnostics.ProcessStartInfo
$start.FileName = $app
$start.WorkingDirectory = Split-Path -Parent $app
$start.Arguments = '--support-diagnostics'
$start.UseShellExecute = $false
$start.EnvironmentVariables['MODERNTUBEDOWNLOADER_DATA_ROOT'] = $profile
$start.EnvironmentVariables['MODERNTUBEDOWNLOADER_QA_SKIP_PROTOCOL'] = '1'
$process = [Diagnostics.Process]::Start($start)
try { Write-Host "PID: $($process.Id). Tryb wsparcia przy starcie: wszystkie moduły, 30 min." }
finally { $process.Dispose() }
