[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Baseline,
    [Parameter(Mandatory)][string]$Candidate,
    [Parameter(Mandatory)][string]$FixtureEvidence,
    [Parameter(Mandatory)][string]$Evidence,
    [int[]]$Sizes = @(1000, 5000, 10000, 25000, 50000, 100000),
    [ValidateSet('Classic','Modern')][string[]]$Interfaces = @('Classic','Modern'),
    [ValidateRange(0,100)][int]$Cycles = 2,
    [ValidateSet('Standard','Debug','Trace')][string]$DiagnosticMode = 'Standard',
    [ValidateSet('Both','Before','After')][string]$Variant = 'Both'
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or $PSVersionTable.PSVersion.Major -lt 7) { throw 'PowerShell 7 on Windows is required.' }
if (Test-Path -LiteralPath $Evidence) { throw 'Choose a fresh evidence directory.' }
[void][IO.Directory]::CreateDirectory($Evidence)
$temp = [IO.Path]::GetTempPath().TrimEnd('\') + '\'
$results = foreach ($size in $Sizes) {
    foreach ($mode in $Interfaces) {
        $manifest = Get-Content -LiteralPath (Join-Path $FixtureEvidence "$size-$mode-1-before-fixture.json") -Raw | ConvertFrom-Json
        $source = [IO.Path]::GetFullPath($manifest.root)
        if (!$source.StartsWith($temp,[StringComparison]::OrdinalIgnoreCase) -or (Split-Path $source -Leaf) -notlike 'mtd-automation-smoke-*') { throw 'Expected an existing synthetic fixture.' }
        if (@(Get-Item -LiteralPath $source -Force) + @(Get-ChildItem -LiteralPath $source -Recurse -Force) |
            Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }) { throw 'Synthetic fixtures may not contain reparse points.' }
        $variants = if ($Variant -eq 'Both') { @('Before','After') } else { @($Variant) }
        foreach ($version in $variants) {
            $root = Join-Path $temp ('mtd-automation-smoke-stage3b-headless-' + [guid]::NewGuid().ToString('N'))
            [void][IO.Directory]::CreateDirectory($root)
            Get-ChildItem -LiteralPath $source -Force | Where-Object { $_.Name -notlike 'performance-*.jsonl' -and $_.Name -ine 'logs' } |
                ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $root -Recurse }
            $settingsFile = Join-Path $root 'settings.json'
            $settings = Get-Content -LiteralPath $settingsFile -Raw | ConvertFrom-Json -AsHashtable
            $settings.diagnostics = @{ advanced = ($DiagnosticMode -ne 'Standard'); includeTrace = ($DiagnosticMode -eq 'Trace') }
            $settings.temporaryDirectory = Join-Path $root 'temp'
            $settings.finalOutputDirectory = Join-Path $root 'output'
            $settings | ConvertTo-Json -Depth 50 | Set-Content -LiteralPath $settingsFile -Encoding utf8NoBOM
            $probe = if ($version -eq 'Before') { $Baseline } else { $Candidate }
            $key = "$size-$mode-$version-$DiagnosticMode"
            $raw = @(& dotnet $probe --stage3b-ui $root $size $mode $Cycles 2> (Join-Path $Evidence "$key.stderr.txt"))
            $code = $LASTEXITCODE
            $raw | Set-Content -LiteralPath (Join-Path $Evidence "$key.stdout.jsonl") -Encoding utf8NoBOM
            $measured = if ($code -eq 0) { $raw[-1] | ConvertFrom-Json -AsHashtable }
                else { @{ result = 'FAIL'; root = $root; records = $size; style = $mode; exitCode = $code } }
            $measured.variant = $version; $measured.diagnosticMode = $DiagnosticMode
            $measured | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $Evidence "$key.result.json") -Encoding utf8NoBOM
            $performance = @(Get-ChildItem -LiteralPath $root -Filter 'performance-*.jsonl' -File)
            if ($code -eq 0 -and ($performance.Count -ne 1 -or $performance[0].Name -ne ('performance-' + $measured.pid + '.jsonl'))) {
                throw "Missing or ambiguous application telemetry for $key"
            }
            if ($performance.Count -eq 1) {
                Copy-Item -LiteralPath $performance[0].FullName -Destination (Join-Path $Evidence "$key-events.jsonl")
            }
            Write-Host "$key $($measured.result)"
            $measured
        }
    }
}
ConvertTo-Json -InputObject @($results) -Depth 12 | Set-Content -LiteralPath (Join-Path $Evidence 'trials.json') -Encoding utf8NoBOM
if ($results.result -contains 'FAIL') { exit 1 }
