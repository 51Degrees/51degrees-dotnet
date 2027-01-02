# Runs the example tests that build-examples-against-published.ps1 built
# against the packages on nuget.org, on the free data files, with the keys
# the organization secrets hold. A test that skips proves nothing, so a
# missing key or free data file fails the run here, before any test, rather
# than letting the tests that need it skip. The on-premise update example tests
# need a data file other than the free Lite one, so the job restores the
# enterprise TAC file from the shared daily copy and they run on it. Every
# test that did not pass is listed in the job summary with its reason.
param (
    # The JSON file build-examples-against-published.ps1 wrote the versions to.
    [string]$VersionsFile = "published-versions.json",
    # The folder under test-results the results files are written to.
    [string]$Name = "published",
    [string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"

$Root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$RepoName = Split-Path $Root -Leaf
$Data = Join-Path $Root 'cxx' 'data'

# The keys the example tests read. Each is an organization secret.
$Keys = @(
    '_51DEGREES_RESOURCE_KEY_BESPOKE'
    '_51DEGREES_RESOURCE_KEY_BASIC'
    '_51DEGREES_LICENSE_KEY_BESPOKE'
)
# The free data files and evidence the example tests read, where the
# examples look for them.
$Files = @(
    'device-detection/51Degrees-LiteV4.1.hash'
    'device-detection/TAC-HashV41.hash'
    'device-detection/20000 Evidence Records.yml'
    'ip-intelligence/51Degrees-LiteV41.ipi'
    'ip-intelligence/51Degrees-IPIV4AsnIpiV41.ipi'
    'ip-intelligence/evidence.yml'
)
$missing = @($Keys | Where-Object { -not [Environment]::GetEnvironmentVariable($_) })
foreach ($key in $missing) {
    Write-Host "::error title=Missing key::$key is not set, so the tests that need it would skip."
}
$absent = @($Files | Where-Object { -not (Test-Path -LiteralPath (Join-Path $Data $_) -PathType Leaf) })
foreach ($file in $absent) {
    Write-Host "::error title=Missing data file::cxx/data/$file is not there, so the tests that read it would skip."
}
if ($missing -or $absent) {
    exit 1
}

# The tests given a data file read these names. Device detection uses the
# enterprise TAC file, so the on-premise update example tests run on it, and
# IP intelligence the free file.
$env:_51DEGREES_DD_PATH = Join-Path $Data 'device-detection' 'TAC-HashV41.hash'
$env:_51DEGREES_IPI_PATH = Join-Path $Data 'ip-intelligence' '51Degrees-LiteV41.ipi'

# The web examples and their tests run over https, and the browser tests
# use a driver that matches the installed Chrome, as setup-environment.ps1
# sets up for the other runs.
dotnet dev-certs https
$env:SE_SKIP_DRIVER_IN_PATH = "true"
try {
    & "$PSScriptRoot/start-chrome-once.ps1"
} catch {
    Write-Host "::warning title=Chrome not started::$_"
}

# The same example test assemblies run-integration-tests.ps1 runs.
$Filter = "^FiftyOne\.(?!DeviceDetection\.Example\.Tests\.Web\.dll$).*Examples?\.Tests.*\.dll$"
$AssemblyFilters = [ordered]@{
    # These call the staging cloud, which only cloud-human-confidence.yml
    # is given.
    '^FiftyOne\.HumanConfidence\.Examples\.Tests\.dll$' =
        'TestCategory!=CloudStaging'
    # The other IP Intelligence on-premise tests load the Enterprise file.
    '^FiftyOne\.IpIntelligence\.Example\.Tests\.OnPremise\.dll$' =
        'TestCategory=WithoutSettings|TestCategory=Unit'
}
# The tests that need a change not yet released, which the build's log names.
$versions = Get-Content -Raw -LiteralPath $VersionsFile | ConvertFrom-Json -AsHashtable
$leftOut = & "$PSScriptRoot/get-left-out-examples.ps1" -Versions $versions |
    Where-Object { $_.Test } | Group-Object Project
foreach ($group in $leftOut) {
    $assembly = [IO.Path]::GetFileNameWithoutExtension($group.Name)
    $pattern = "^$([regex]::Escape($assembly))\.dll$"
    $filters = @($group.Group | ForEach-Object { "Name!=$($_.Test)" })
    if ($AssemblyFilters.Contains($pattern)) {
        $filters = @("($($AssemblyFilters[$pattern]))") + $filters
    }
    $AssemblyFilters[$pattern] = $filters -join '&'
}

Push-Location (Split-Path $Root -Parent)
try {
    & "$PSScriptRoot/run-test-lanes.ps1" `
        -RepoName $RepoName `
        -Name $Name `
        -Configuration $Configuration `
        -BlameHangTimeout "20m" `
        -Filter $Filter `
        -AssemblyFilters $AssemblyFilters `
        -OutputFolder $Name
    $lanesFailed = $LASTEXITCODE -ne 0
} finally {
    Pop-Location
}

# Each results file, with every test that did not pass and why.
$results = Join-Path $Root 'test-results' $Name $Name
$reports = @(Get-ChildItem -Path $results -Filter '*.trx' -File -ErrorAction SilentlyContinue |
    Sort-Object Name)
$summary = [Text.StringBuilder]::new()
[void]$summary.AppendLine('## Example tests against the published packages')
[void]$summary.AppendLine()
[void]$summary.AppendLine('| Test assembly | Passed | Failed | Skipped |')
[void]$summary.AppendLine('| --- | ---: | ---: | ---: |')
$notPassed = [Collections.Generic.List[string]]::new()
$failed = $lanesFailed
$totals = @{ Passed = 0; Failed = 0; Skipped = 0 }
foreach ($report in $reports) {
    $run = ([xml](Get-Content -Raw -LiteralPath $report.FullName)).TestRun
    # The assembly the results are from, with the target framework the
    # results file is named after.
    $codeBase = @($run.TestDefinitions.UnitTest)[0].TestMethod.codeBase
    $framework = [regex]::Match($report.Name, 'net[0-9.]+(?=(\[\d+\])?\.trx$)').Value
    $label = "$([IO.Path]::GetFileNameWithoutExtension($codeBase)) $framework".Trim()
    $counters = $run.ResultSummary.Counters
    $passed = [int]$counters.passed
    $failedCount = [int]$counters.failed + [int]$counters.error + [int]$counters.timeout + [int]$counters.aborted
    $skipped = [int]$counters.total - $passed - $failedCount
    $totals.Passed += $passed
    $totals.Failed += $failedCount
    $totals.Skipped += $skipped
    [void]$summary.AppendLine("| $label | $passed | $failedCount | $skipped |")
    if ($passed -eq 0) {
        Write-Host "::error::No test passed in $label."
        $failed = $true
    }
    foreach ($result in @($run.Results.UnitTestResult)) {
        if ($null -eq $result -or $result.outcome -eq 'Passed') { continue }
        $message = "$($result.Output.ErrorInfo.Message)".Trim()
        if (-not $message) { $message = "$($result.Output.StdOut)".Trim() }
        $message = ($message -split "`r?`n" | Select-Object -First 1)
        $notPassed.Add("- $($result.outcome): $($result.testName) ($label): $message")
    }
}
if ($reports.Count -eq 0) {
    Write-Host "::error::The tests wrote no results files."
    $failed = $true
}
[void]$summary.AppendLine("| Total | $($totals.Passed) | $($totals.Failed) | $($totals.Skipped) |")
if ($notPassed.Count -gt 0) {
    [void]$summary.AppendLine()
    [void]$summary.AppendLine('### Tests that did not pass')
    [void]$summary.AppendLine()
    $notPassed | ForEach-Object { [void]$summary.AppendLine($_) }
}
$text = $summary.ToString()
Write-Host $text
if ($env:GITHUB_STEP_SUMMARY) {
    $text | Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY
}
if ($failed) {
    exit 1
}
