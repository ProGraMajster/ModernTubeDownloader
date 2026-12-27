$ErrorActionPreference = 'Stop'
$gate = Join-Path $PSScriptRoot '../Assert-TestResults.ps1'
$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../ci-opt-in-tests.json') -Raw | ConvertFrom-Json
$optional = @(foreach ($group in $manifest) {
    foreach ($name in $group.tests) { @{ Name = $name; Reason = $group.reason } }
})
if (!$optional.Count) { throw 'Expected a non-empty opt-in manifest.' }

function Write-Fixture([string]$Path, [string]$Assembly, [string]$Scenario) {
    $cases = @(@{ Name = "$Assembly.RequiredTests.MustPass"; Reason = '' })
    if ($Assembly -eq 'ModernTubeDownloader.Tests') {
        $cases += @{ Name = "$Assembly.PendingRemoteTests.BrowserConfirmsOneLostReceiptAfterPairingAgainOverPinnedLoopback"; Reason = '' }
        if ($Scenario -ne 'missing-browser') {
            $cases += @{ Name = "$Assembly.WebRemoteApiContractTests.StaticWorkerInIsolatedBrowser"; Reason = '' }
        }
        $cases += $optional
    }
    switch ($Scenario) {
        'unknown' { $cases += @{ Name = "$Assembly.RequiredTests.Unlisted"; Reason = $optional[0].Reason } }
        'duplicate' { $cases += $optional[0] }
        'missing' { $cases = $cases[0..($cases.Count - 2)] }
        'core-skip' { $cases += $optional[0] }
    }
    if ($Scenario -eq 'wrong-assembly') { $Assembly = 'Other.Tests' }
    $definitions = [Text.StringBuilder]::new()
    $passed = 0
    $rows = foreach ($case in $cases) {
        $id = [guid]::NewGuid()
        $execution = [guid]::NewGuid()
        $name = $case.Name
        $split = $name.LastIndexOf('.')
        $class = $name.Substring(0, $split)
        $method = $name.Substring($split + 1)
        if ($Scenario -eq 'wrong-class' -and $name -ceq $optional[0].Name) { $class = 'Other.Tests' }
        $null = $definitions.Append(@"
<UnitTest id="$id" name="$name"><Execution id="$execution" />
<TestMethod codeBase="$Assembly.dll" className="$class" name="$method" /></UnitTest>
"@)
        $output = ''
        if ($case.Reason -and $Scenario -ne 'all-pass') {
            $outcome = 'NotExecuted'
            $reason = [Security.SecurityElement]::Escape($case.Reason)
            if ($Scenario -eq 'reason' -and $name -ceq $optional[0].Name) { $reason += ' changed' }
            $output = "<Output><ErrorInfo><Message>$reason</Message></ErrorInfo></Output>"
        } else {
            $passed++
            $outcome = if ($Scenario -eq 'false-success') { 'Failed' } else { 'Passed' }
        }
        "<UnitTestResult testId='$id' executionId='$execution' testName='$name' outcome='$outcome'>$output</UnitTestResult>"
    }
    if ($Scenario -eq 'bad-counter') { $passed++ }
    # VSTest reports notExecuted=0 even when individual results say NotExecuted.
    [IO.File]::WriteAllText($Path, @"
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
<Results>$($rows -join '')</Results><TestDefinitions>$definitions</TestDefinitions>
<ResultSummary outcome="Completed"><Counters total="$($cases.Count)" executed="$passed" passed="$passed"
 failed="0" error="0" timeout="0" aborted="0" inconclusive="0" passedButRunAborted="0" notRunnable="0"
 notExecuted="0" disconnected="0" warning="0" completed="0" inProgress="0" pending="0" /></ResultSummary>
</TestRun>
"@)
}

function Assert-Gate([string]$Case, [switch]$BranchCI, [switch]$Reject) {
    $options = @{ ResultsDirectory = $directory }
    if ($BranchCI) { $options.BranchCI = $true }
    try { $null = & $gate @options }
    catch {
        if (!$Reject) { throw }
        return
    }
    if ($Reject) { throw "Result gate accepted invalid case '$Case'." }
}

$context = @{
    GITHUB_ACTIONS = 'true'
    GITHUB_EVENT_NAME = 'push'
    GITHUB_REF = 'refs/heads/work/1.5.0'
    GITHUB_WORKFLOW_REF = 'ProGraMajster/ModernTubeDownloader/.github/workflows/ci.yml@refs/heads/work/1.5.0'
}
$original = @{}
$directory = [IO.Directory]::CreateTempSubdirectory('mtd-result-gate-').FullName
$core = Join-Path $directory 'core-validation.trx'
$windows = Join-Path $directory 'release-validation.trx'
try {
    foreach ($key in $context.Keys) {
        $original[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
        [Environment]::SetEnvironmentVariable($key, $context[$key], 'Process')
    }
    Write-Fixture $core 'ModernTubeDownloader.Core.Tests' 'all-pass'
    Write-Fixture $windows 'ModernTubeDownloader.Tests' 'all-pass'
    Assert-Gate 'strict pass'
    Assert-Gate 'branch all pass' -BranchCI
    Write-Fixture $windows 'ModernTubeDownloader.Tests' 'known'
    Assert-Gate 'known opt-ins' -BranchCI
    Assert-Gate 'strict release' -Reject
    foreach ($key in $context.Keys) {
        [Environment]::SetEnvironmentVariable($key, 'other', 'Process')
        Assert-Gate "invalid $key" -BranchCI -Reject
        [Environment]::SetEnvironmentVariable($key, $context[$key], 'Process')
    }
    foreach ($case in 'unknown', 'duplicate', 'missing', 'missing-browser', 'wrong-class', 'wrong-assembly', 'reason', 'false-success', 'bad-counter') {
        Write-Fixture $windows 'ModernTubeDownloader.Tests' $case
        Assert-Gate $case -BranchCI -Reject
    }
    Write-Fixture $windows 'ModernTubeDownloader.Tests' 'known'
    Write-Fixture $core 'ModernTubeDownloader.Core.Tests' 'core-skip'
    Assert-Gate 'Core skip' -BranchCI -Reject
    [IO.File]::Delete($core)
    Assert-Gate 'missing Core' -BranchCI -Reject
    Write-Output 'Result gate regression checks passed.'
} finally {
    foreach ($key in $original.Keys) { [Environment]::SetEnvironmentVariable($key, $original[$key], 'Process') }
    [IO.File]::Delete($core)
    [IO.File]::Delete($windows)
    [IO.Directory]::Delete($directory)
}
