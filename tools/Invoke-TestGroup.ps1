<#
.SYNOPSIS
Runs a group of test projects as CI does: one at a time, each to its end, with a second run for the few tests that fail.

.DESCRIPTION
A test that fails runs once more, alone in a new process. If it fails again, it is a failure. If it passes, it is flaky: the
group passes, and the test is reported as a warning on the run with what it said when it failed, so that a slow runner does
not stop a pull request and a test that fails now and then is still seen and fixed.

Only a failed test gets a second run. A test process that crashed or was stopped, an error outside a test (such as a fixture
that could not clean up), a run without any test, and more than -RetryLimit failures in one project fail the group at once.

On GitHub Actions it writes annotations, a job summary, and the output "flaky" (true when a test passed only the second time).
The projects have to be built first.

.EXAMPLE
./tools/Invoke-TestGroup.ps1 -Project tests/WpfStudio.Shell.Tests -Configuration Debug

.PARAMETER Group
The id of a group in .github/test-groups.json.

.PARAMETER Project
One test project in place of a group.

.PARAMETER RetryLimit
The most failed tests in one project that are run again. More than a few at once are not timing.
#>
[CmdletBinding()]
param(
    [string] $Group,
    [string] $Project,
    [string] $Configuration = 'Release',
    [string] $ResultsDirectory = 'TestResults',
    [int] $RetryLimit = 5
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$onGitHub = $env:GITHUB_ACTIONS -eq 'true'
$ResultsDirectory = [IO.Path]::GetFullPath($ResultsDirectory, $PWD.Path)

# What a .trx file says about a run. Its tests carry the name "dotnet test --filter FullyQualifiedName=" knows them by, which
# the rows of a theory share.
function Read-Results([string] $Path) {
    $results = [pscustomobject]@{ Total = 0; Skipped = 0; Passed = @(); Failed = @(); Errors = @() }
    if (-not (Test-Path -LiteralPath $Path)) { $results.Errors = @('The test run wrote no results.'); return $results }
    $trx = [Xml.XmlDocument]::new()
    $trx.Load($Path)
    $names = @{}
    foreach ($test in $trx.GetElementsByTagName('UnitTest')) { $names[$test.id] = "$($test.TestMethod.className).$($test.TestMethod.name)" }
    $tests = @(foreach ($result in $trx.GetElementsByTagName('UnitTestResult')) {
        [pscustomobject]@{
            Name = $names[$result.testId]
            Case = $result.testName
            Outcome = $result.outcome
            Seconds = if ($result.duration) { [math]::Round([timespan]::Parse($result.duration, [cultureinfo]::InvariantCulture).TotalSeconds, 1) } else { 0 }
            Message = "$($result.Output.ErrorInfo.Message)".Trim()
        }
    })
    $results.Total = $tests.Count
    $results.Skipped = @($tests | Where-Object Outcome -eq 'NotExecuted').Count
    $results.Passed = @($tests | Where-Object Outcome -eq 'Passed')
    $results.Failed = @($tests | Where-Object Outcome -notin 'Passed', 'NotExecuted')
    # xUnit reports every failed test here as "... [FAIL]". Anything else is an error that no test's result shows.
    $results.Errors = @($trx.GetElementsByTagName('RunInfo') | Where-Object { $_.outcome -eq 'Error' -and $_.Text -notmatch '\[FAIL\]\s*$' } | ForEach-Object { "$($_.Text)".Trim() })
    $results
}

function Invoke-Tests([string] $Path, [string] $Filter, [string] $ResultsName) {
    $trx = Join-Path $ResultsDirectory $ResultsName
    Remove-Item -LiteralPath $trx -ErrorAction Ignore
    $arguments = @('test', (Join-Path $root $Path), '--configuration', $Configuration, '--no-build', '--logger', "trx;LogFileName=$ResultsName", '--results-directory', $ResultsDirectory)
    if ($Filter) { $arguments += '--filter', $Filter }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    & dotnet @arguments | Out-Host
    $exitCode = $LASTEXITCODE
    $results = Read-Results $trx
    if ($exitCode -ne 0 -and -not $results.Failed -and -not $results.Errors) { $results.Errors = @("dotnet test ended with exit code $exitCode and no failed test.") }
    # The tests of a filter that matches none all "pass".
    if ($results.Total -eq $results.Skipped -and -not $results.Errors) { $results.Errors = @('No test ran.') }
    $results | Add-Member -PassThru -NotePropertyMembers @{ ExitCode = $exitCode; Seconds = $watch.Elapsed.TotalSeconds }
}

function Write-Annotation([string] $Level, [string] $Title, [string] $Message) {
    if (-not $onGitHub) { Write-Host "$($Level.ToUpperInvariant()): $Title. $Message"; return }
    $text = $Message -replace '%', '%25' -replace "`r", '%0D' -replace "`n", '%0A'
    Write-Host "::$Level title=$Title::$text"
}

# The first lines of a message, short enough for an annotation.
function Get-Start([string] $Message) {
    $lines = @($Message -split '\r?\n' | Where-Object { $_.Trim() } | Select-Object -First 6)
    $text = $lines -join "`n"
    if ($text.Length -gt 600) { $text.Substring(0, 600) + '...' } else { $text }
}

$run = & (Join-Path $PSScriptRoot 'Get-TestGroup.ps1') -Group $Group -Project $Project
$rows = @()
$details = @()
$anyFlaky = $false
$failedProjects = @()
foreach ($entry in $run) {
    $name = $entry.Path -replace '^.*/', ''
    $first = Invoke-Tests $entry.Path $entry.Filter "$name.trx"
    $seconds = $first.Seconds
    $errors = @($first.Errors)
    $failed = @($first.Failed)
    $flaky = @()

    $methods = @($failed.Name | Sort-Object -Unique)
    if ($failed -and -not $errors -and $methods.Count -le $RetryLimit) {
        Write-Host "Running $($methods.Count) failed test(s) of $name a second time: $($methods -join ', ')"
        $filter = ($methods | ForEach-Object { 'FullyQualifiedName=' + ($_ -replace '([\\()&|=!~])', '\$1') }) -join '|'
        $second = Invoke-Tests $entry.Path $filter "$name.second-run.trx"
        $seconds += $second.Seconds
        if ($second.Errors) { $errors += $second.Errors | ForEach-Object { "In the second run: $_" } }
        else {
            # Every test that failed has to have run again and passed: a name the filter did not find is still a failure.
            $flaky = @($failed | Where-Object { $_.Name -in $second.Passed.Name -and $_.Name -notin $second.Failed.Name })
            $failed = @($failed | Where-Object { $_ -notin $flaky })
        }
    }

    foreach ($test in $flaky) {
        $anyFlaky = $true
        $again = ($second.Passed | Where-Object Name -eq $test.Name | Measure-Object Seconds -Maximum).Maximum
        Write-Annotation 'warning' 'Flaky test' "$($test.Case) failed after $($test.Seconds) s and passed when run again alone, in $again s. What it said:`n$(Get-Start $test.Message)"
        $details += "**Flaky:** ``$($test.Case)`` failed after $($test.Seconds) s, then passed alone in $again s.", '', '~~~', (Get-Start $test.Message), '~~~', ''
    }
    foreach ($test in $failed | Select-Object -First 10) {
        Write-Annotation 'error' 'Test failed' "$($test.Case) failed after $($test.Seconds) s$(if ($second -and -not $errors) { ', and again when run alone' }).`n$(Get-Start $test.Message)"
    }
    foreach ($test in $failed) { $details += "**Failed:** ``$($test.Case)`` after $($test.Seconds) s.", '', '~~~', (Get-Start $test.Message), '~~~', '' }
    foreach ($message in $errors) {
        Write-Annotation 'error' "$name did not finish" (Get-Start $message)
        $details += "**$name did not finish:**", '', '~~~', (Get-Start $message), '~~~', ''
    }
    if ($failed -or $errors) { $failedProjects += $name }
    $result = if ($errors) { 'did not finish' } elseif ($failed) { "$($failed.Count) failed" } elseif ($flaky) { "passed, $($flaky.Count) flaky" } else { 'passed' }
    $rows += "| $name | $result | $($first.Total - $first.Skipped) | $($first.Skipped) | $([math]::Round($seconds)) s |"
    $second = $null
}

$summary = @('| Tests | Result | Run | Skipped | Time |', '| --- | --- | ---: | ---: | ---: |') + $rows + '' + $details
if ($env:GITHUB_STEP_SUMMARY) { $summary | Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Encoding utf8 }
if ($env:GITHUB_OUTPUT) { "flaky=$("$anyFlaky".ToLowerInvariant())" | Add-Content -LiteralPath $env:GITHUB_OUTPUT -Encoding utf8 }
Write-Host ($summary -join "`n")
if ($failedProjects) { Write-Host "Failed: $($failedProjects -join ', ')"; exit 1 }
exit 0
