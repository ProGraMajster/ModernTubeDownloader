[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $ResultsDirectory,
    [switch] $BranchCI
)
$ErrorActionPreference = 'Stop'
$files = @(Get-ChildItem -LiteralPath $ResultsDirectory -Recurse -Filter '*.trx' -File)
if ($files.Count -eq 0) { throw 'No TRX results were produced.' }

# The release workflow, pull requests and ordinary local runs must never opt in.
if ($BranchCI) {
    if ($env:GITHUB_ACTIONS -cne 'true' -or $env:GITHUB_EVENT_NAME -cne 'push' -or
        $env:GITHUB_REF -cne 'refs/heads/work/1.5.0' -or
        $env:GITHUB_WORKFLOW_REF -cne 'ProGraMajster/ModernTubeDownloader/.github/workflows/ci.yml@refs/heads/work/1.5.0') {
        throw 'The opt-in test policy is restricted to the work/1.5.0 push workflow.'
    }
    if ($files.Count -ne 2 -or 'core-validation.trx' -cnotin $files.Name -or 'release-validation.trx' -cnotin $files.Name) {
        throw 'Branch CI requires both Core and Windows test results.'
    }
    $reviewed = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($group in (Get-Content -LiteralPath "$PSScriptRoot/ci-opt-in-tests.json" -Raw | ConvertFrom-Json)) {
        if ([string]::IsNullOrWhiteSpace($group.reason)) { throw 'Missing opt-in reason.' }
        foreach ($name in $group.tests) { $reviewed.Add($name, $group.reason) }
    }
}

foreach ($file in $files) {
    [xml] $results = Get-Content -LiteralPath $file.FullName -Raw
    $run = $results.TestRun
    $counters = $run.ResultSummary.Counters
    $rows = @($run.Results.UnitTestResult)
    if ($run.ResultSummary.outcome -cne 'Completed' -or [int]$counters.passed -le 0 -or
        [int]$counters.executed -ne [int]$counters.passed -or
        [int]$counters.total -ne $rows.Count) {
        throw "Failed or incomplete test run: $($file.FullName)"
    }
    foreach ($counter in 'failed', 'error', 'timeout', 'aborted', 'inconclusive', 'passedButRunAborted',
                         'notRunnable', 'disconnected', 'inProgress', 'pending') {
        if ([int]$counters.$counter -ne 0) { throw "Unexpected $counter count in $($file.FullName)" }
    }
    if (!$BranchCI -or $file.Name -ceq 'core-validation.trx') {
        if ([int]$counters.total -ne [int]$counters.passed -or @($rows | Where-Object outcome -cne 'Passed').Count) {
            throw "All tests must pass, with no skips: $($file.FullName)"
        }
        continue
    }

    # VSTest can report notExecuted=0 even with NotExecuted rows. Match each row
    # to its defining method, allowing multiple passed cases of a theory.
    $definitions = @{}
    foreach ($definition in $run.TestDefinitions.UnitTest) { $definitions.Add($definition.id, $definition) }
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $skipped = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($row in $rows) {
        $definition = $definitions[$row.testId]
        $method = $definition.TestMethod
        $name = "$($method.className).$($method.name)"
        if (!$definition -or $definition.Execution.id -cne $row.executionId -or $definition.name -cne $row.testName -or
            [IO.Path]::GetFileName($method.codeBase) -ine 'ModernTubeDownloader.Tests.dll') {
            throw "Invalid Windows test identity: $($row.testName)"
        }
        $definitions.Remove($row.testId)
        if ($skipped.Contains($name)) { throw "Repeated skipped test: $name" }
        if ($row.outcome -cne 'Passed') {
            $reason = $row.Output.ErrorInfo.Message
            if ($row.outcome -cne 'NotExecuted' -or $row.testName -cne $name -or $seen.Contains($name) -or
                !$reviewed.ContainsKey($name) -or !$reviewed[$name].Equals($reason, [StringComparison]::Ordinal)) {
                throw "Unexpected test result: $($row.testName) ($($row.outcome))"
            }
            [void]$skipped.Add($name)
            Write-Output "Opt-in test not executed: $name - $reason"
        }
        [void]$seen.Add($name)
    }
    if ($definitions.Count -or $rows.Count -ne ([int]$counters.passed + $skipped.Count) -or
        [int]$counters.notExecuted -notin @(0, $skipped.Count)) {
        throw 'Windows test definitions, results and counters disagree.'
    }
    foreach ($name in $reviewed.Keys) {
        if (!$seen.Contains($name)) { throw "Missing opt-in test: $name" }
    }
    foreach ($name in 'ModernTubeDownloader.Tests.PendingRemoteTests.BrowserConfirmsOneLostReceiptAfterPairingAgainOverPinnedLoopback',
                      'ModernTubeDownloader.Tests.WebRemoteApiContractTests.StaticWorkerInIsolatedBrowser') {
        if (!$seen.Contains($name) -or $skipped.Contains($name)) { throw "Missing required browser test: $name" }
    }
    Write-Output "Windows tests passed: $($counters.passed). Reviewed opt-in skips: $($skipped.Count)."
}
