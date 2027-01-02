# Fails when a results file in the folder has no tests. vstest and dotnet test
# both exit 0 for an assembly they find no tests in, such as one with no test
# adapter beside it, so its tests would stop running with nothing to show it.
param (
    [Parameter(Mandatory)][string]$Folder
)
$ErrorActionPreference = 'Stop'

$reports = @(Get-ChildItem -LiteralPath $Folder -Filter '*.trx' -File -Recurse)
if ($reports.Count -eq 0) {
    Write-Host "::error::The tests wrote no results files."
    exit 1
}
$empty = 0
foreach ($report in $reports) {
    $summary = ([xml](Get-Content -Raw -LiteralPath $report.FullName)).TestRun.ResultSummary
    if ([int]$summary.Counters.total -gt 0) { continue }
    $empty++
    # The runner's own message names the assembly.
    $message = (@($summary.Output.StdOut) + @($summary.RunInfos.RunInfo.Text) |
        Where-Object { $_ }) -join ' ' -replace '\s+', ' '
    Write-Host "::error title=No tests ran::$($report.Name) has no tests. $message"
}
if ($empty -gt 0) { exit 1 }
Write-Host "Each of the $($reports.Count) results files has tests."
exit 0
