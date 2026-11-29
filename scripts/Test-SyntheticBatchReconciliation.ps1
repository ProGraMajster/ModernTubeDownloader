[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Fixture,
    [Parameter(Mandatory)][string]$Reconciled,
    [string]$SettledFixture
)
$ErrorActionPreference = 'Stop'
function Resolve-SyntheticRoot([string]$path) {
    $path = [IO.Path]::GetFullPath($path)
    $temp = [IO.Path]::GetTempPath().TrimEnd('\') + '\'
    if (!$path.StartsWith($temp, [StringComparison]::OrdinalIgnoreCase) -or (Split-Path $path -Leaf) -notlike 'mtd-automation-smoke-*') {
        throw 'Expected a synthetic TEMP root.'
    }
    if ((Test-Path -LiteralPath $path) -and (@(Get-Item -LiteralPath $path -Force) + @(Get-ChildItem -LiteralPath $path -Recurse -Force) |
        Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint })) { throw 'Synthetic roots may not contain reparse points.' }
    return $path
}
function Read-Json([string]$path) { Get-Content -LiteralPath $path -Raw | ConvertFrom-Json -AsHashtable }
function Write-Canonical($value) { ConvertTo-Json -InputObject $value -Depth 50 -Compress }
function Assert-SameFile([string]$first, [string]$second) {
    if ((Get-FileHash -LiteralPath $first).Hash -cne (Get-FileHash -LiteralPath $second).Hash) { throw "Unexpected file change: $second" }
}
$Fixture = Resolve-SyntheticRoot $Fixture; $Reconciled = Resolve-SyntheticRoot $Reconciled
$sourceBatch = Join-Path $Fixture 'Batch'; $actualBatch = Join-Path $Reconciled 'Batch'
foreach ($file in 'queue.json','history.json','live-sessions.json') {
    Assert-SameFile (Join-Path $Fixture $file) (Join-Path $Reconciled $file)
}
$sessions = @(Get-ChildItem -LiteralPath $sourceBatch -Directory | Sort-Object Name)
$actual = @(Get-ChildItem -LiteralPath $actualBatch -Directory | Sort-Object Name)
if ($sessions.Count -ne 6 -or ($sessions.Name -join ',') -cne ($actual.Name -join ',')) { throw 'Expected six unchanged session identities.' }
$completeJobs = [Collections.Generic.HashSet[string]]::new()
foreach ($job in (Read-Json (Join-Path $Fixture 'queue.json'))) {
    if ($job.status -eq 6) { [void]$completeJobs.Add($job.id) }
}
$evidence = foreach ($source in $sessions) {
    $target = Join-Path $actualBatch $source.Name
    if (((Get-ChildItem -LiteralPath $source.FullName -Name -Force | Sort-Object) -join ',') -cne 'entries.jsonl,session.json' -or
        ((Get-ChildItem -LiteralPath $target -Name -Force | Sort-Object) -join ',') -cne 'entries.jsonl,session.json,updates.jsonl') {
        throw "Unexpected file manifest for $($source.Name)"
    }
    $manifest = Read-Json (Join-Path $source.FullName 'session.json')
    $persisted = Read-Json (Join-Path $target 'session.json')
    if (([guid]$manifest.id).ToString('N') -ne $source.Name -or !$manifest.paused -or $manifest.automaticRequested -or $manifest.workflowPhase -ne 0 -or
        $manifest.importedCount -ne 3) { throw "Unexpected pre-reconciliation state for $($source.Name)" }
    $manifest.workflowPhase = 6
    if ((Write-Canonical $manifest) -cne (Write-Canonical $persisted)) { throw "Unexpected session metadata change for $($source.Name)" }
    $entries = Join-Path $source.FullName 'entries.jsonl'
    Assert-SameFile $entries (Join-Path $target 'entries.jsonl')
    $original = @(Get-Content -LiteralPath $entries | ForEach-Object { $_ | ConvertFrom-Json -AsHashtable })
    $updated = @(Get-Content -LiteralPath (Join-Path $target 'updates.jsonl') | ForEach-Object { $_ | ConvertFrom-Json -AsHashtable })
    if ($original.Count -ne 3 -or @($original.id | Select-Object -Unique).Count -ne 3 -or $updated.Count -ne 2 -or
        $original[0].status -ne 9 -or !$completeJobs.Contains($original[0].queueItemId)) { throw "Unexpected initial rows or journal length for $($source.Name)" }
    for ($i = 1; $i -le 2; $i++) {
        $expected = $original[$i]
        if ($expected.status -ne 4 -or !$completeJobs.Contains($expected.queueItemId)) { throw 'Only linked duplicates may be completed.' }
        $expected.status = 9
        $expected.revision++
        if ((Write-Canonical $expected) -cne (Write-Canonical $updated[$i - 1])) { throw "Unexpected change to Batch row $($expected.id)" }
    }
    [pscustomobject]@{ sessionId = $persisted.id; rows = 3; updated = 2; phaseBefore = 0; phaseAfter = 6;
        completedRowIds = @($updated.id); linkedQueueIds = @($updated.queueItemId); entriesSha256 = (Get-FileHash -LiteralPath $entries).Hash }
}
if ($SettledFixture) {
    $SettledFixture = Resolve-SyntheticRoot $SettledFixture
    if (Test-Path -LiteralPath $SettledFixture) { throw 'Choose a fresh settled fixture path.' }
    Copy-Item -LiteralPath $Fixture -Destination $SettledFixture -Recurse
    foreach ($session in $actual) {
        $destination = Join-Path (Join-Path $SettledFixture 'Batch') $session.Name
        foreach ($file in 'session.json','updates.jsonl') { Copy-Item -LiteralPath (Join-Path $session.FullName $file) -Destination (Join-Path $destination $file) }
    }
}
[pscustomobject]@{ result = 'PASS'; sessions = @($evidence); settledFixture = $SettledFixture } | ConvertTo-Json -Depth 6
