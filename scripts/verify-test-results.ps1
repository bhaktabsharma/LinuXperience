#Requires -Version 5.1
<#
  Verifies the result files a test run left in a folder (default artifacts/test-results): summary.json, junit.xml and, if present, list.txt
  (the output of "--list"). It fails unless the run passed AND the files agree with each other. CI runs it after the test step, as a second,
  independent check next to the runner's exit code. It changes nothing.

  Usage:  pwsh scripts/verify-test-results.ps1 [-ResultsDir artifacts/test-results] [-MaxSkipped 0] [-RequireList]
  Exit code 0 = verified, 1 = a problem was found (every problem is printed).
#>
param(
    [string]$ResultsDir = 'artifacts/test-results',
    [int]$MaxSkipped = -1,
    [switch]$RequireList
)
$ErrorActionPreference = 'Stop'
. (Join-Path (Join-Path $PSScriptRoot 'lib') 'signing.ps1')

$summaryPath = Join-Path $ResultsDir 'summary.json'
$junitPath = Join-Path $ResultsDir 'junit.xml'
$listFile = Join-Path $ResultsDir 'list.txt'
$listPath = ''
if (Test-Path -LiteralPath $listFile) { $listPath = $listFile }

$problems = @(Get-LxTestResultProblems -SummaryPath $summaryPath -JUnitPath $junitPath -ListPath $listPath -MaxSkipped $MaxSkipped)
if ($RequireList -and -not $listPath) { $problems += "The --list output '$listFile' is missing, so discovery could not be compared." }

if ($problems.Count -gt 0) {
    Write-Host "TEST RESULTS NOT VERIFIED ($($problems.Count) problem(s)):"
    foreach ($p in $problems) { Write-Host "  - $p" }
    exit 1
}
$summary = Get-Content -LiteralPath $summaryPath -Raw | ConvertFrom-Json
Write-Host ("Test results verified: discovered {0}, passed {1}, failed {2}, skipped {3}; summary, JUnit file{4} agree." -f $summary.discovered, $summary.passed, $summary.failed, $summary.skipped, $(if ($listPath) { ' and --list' } else { '' }))
exit 0
