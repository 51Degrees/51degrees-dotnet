param (
    [Parameter(Mandatory)][string]$RepoName,
    [string]$Name = "Release_x64",
    [string]$Configuration = "Release",
    [string]$Arch = "x64",
    [string]$BuildMethod = "dotnet",
    [string]$Version,
    # How deeply a pull request is tested, as select-options.ps1 chose.
    # standard runs only the IP Intelligence on-premise example tests that
    # need no Enterprise data file. Empty, for the branch itself or a
    # release, runs them all.
    [string]$Depth,
    # False, from select-options.ps1, unless the pull request changes the web
    # integration or the web examples.
    [bool]$WebExamples = $true,
    # False, from select-options.ps1, on every entry of a pull request but
    # one, so the browser contract runs once.
    [bool]$SeleniumContract = $true
)
$ErrorActionPreference = "Stop"
$PSNativeCommandUseErrorActionPreference = $true

# Every warning is an error in the builds 51Degrees runs. Each CI script
# that builds sets this until the shared workflows set it in every job.
$env:_51DEGREES_WARNINGS_AS_ERRORS = "true"

. "$PSScriptRoot/packages.ps1"

# The example tests. On a pull request they ran against the projects, built
# by build-project.ps1. On a publish, install-package.ps1 has rebuilt the
# examples against the packages about to be published, which is what a
# customer installs.
# FiftyOne.DeviceDetection.Example.Tests.Web is left out. It holds the generic
# base classes the web example tests derive from, and has no tests of its own.
$Filter = "^FiftyOne\.(?!DeviceDetection\.Example\.Tests\.Web\.dll$).*Examples?\.Tests.*\.dll$"
# A run can be narrowed to some assemblies by setting _51DEGREES_TEST_FILTER,
# which the probe workflow does.
if ($env:_51DEGREES_TEST_FILTER) {
    $Filter = $env:_51DEGREES_TEST_FILTER
}
# A test is treated as hung after 20 minutes, the limit the separate examples
# repository allowed, because the IP Intelligence examples load the 6 GB
# Enterprise file.
# Every example test project is SDK-style, so dotnet test runs them on every
# platform. The host is picked from the assembly's platform, which the
# on-premise example test projects set, so an x86 build loads its x86 library.
# They run in parallel lanes, which ci/run-test-lanes.ps1 describes, less
# those a pull request leaves out.
# The Human Confidence tests in the CloudStaging category call the staging
# cloud, whose names never reach this flow, so they are left out here and
# .github/workflows/cloud-human-confidence.yml runs them.
$AssemblyFilters = [ordered]@{
    '^FiftyOne\.HumanConfidence\.Examples\.Tests\.dll$' =
        'TestCategory!=CloudStaging'
}
# At standard depth the IP Intelligence on-premise example tests run only
# the WithoutSettings category, which runs each example as a fresh clone
# does, on the free data files, and the Unit category, which needs no data
# file. The others load the Enterprise data file.
if ($Depth -eq 'standard') {
    $AssemblyFilters['^FiftyOne\.IpIntelligence\.Example\.Tests\.OnPremise\.dll$'] =
        'TestCategory=WithoutSettings|TestCategory=Unit'
}
$Exclude = @(
    if (-not $WebExamples) { '^FiftyOne\.DeviceDetection\.Example\.Tests\.Web\.' }
) -join '|'
# Tests FiftyOne.Pipeline.Web in bare .NET Framework sites like a
# customer's, which test-bare-sites.ps1 describes. On a publish that
# releases FiftyOne.Pipeline.Web, that is the package about to be published.
# On a pull request, or a nightly or publish that builds no
# FiftyOne.Pipeline.Web package, it is the one packed from the branch, on
# the Windows x64 msbuild job. A failure is
# raised when this script ends, so the example tests and the contract
# still run.
$bareSites = $null
try {
    & "$PSScriptRoot/test-bare-sites.ps1" -Configuration $Configuration -Arch $Arch -BuildMethod $BuildMethod
} catch {
    Write-Host "::error title=Bare sites::$_"
    $bareSites = $_
}
function Assert-BareSites {
    if ($bareSites) {
        throw $bareSites
    }
}

# The first start of Chrome on a runner takes many times longer than the
# starts after it, so it is made here, before the browser tests, where it
# counts against no test's limit. Linux on Arm64 has no Chrome driver, and
# the browser tests do not run there.
if (-not ($IsLinux -and $Arch -eq 'arm64')) {
    try {
        & "$PSScriptRoot/start-chrome-once.ps1"
    } catch {
        Write-Host "::warning title=Chrome not started::$_"
    }
}

& "$PSScriptRoot/run-test-lanes.ps1" `
    -RepoName $RepoName `
    -Name $Name `
    -Configuration $Configuration `
    -BlameHangTimeout "20m" `
    -Filter $Filter `
    -Exclude $Exclude `
    -AssemblyFilters $AssemblyFilters `
    -OutputFolder "integration"
if ($LASTEXITCODE -ne 0) {
    throw "The example tests failed."
}

# The shared Selenium contract tests, run against the device detection web
# examples. Lite data has neither the DeviceType property nor the JavaScript
# properties the contract needs, so on-premise runs only with the TAC file.
if (-not $SeleniumContract) {
    Write-Host "Another entry runs the Selenium contract for this pull request."
    Assert-BareSites
    return
}
if ($IsLinux -and $Arch -eq 'arm64') {
    Write-Host "::warning title=Selenium skipped::No selenium-manager build for linux-arm64. The contract runs on x64 and macOS."
    Assert-BareSites
    return
}
# The contract needs every property, so the cloud example runs with the key
# that carries them all, which it reads as _51DEGREES_RESOURCE_KEY.
$resourceKey = $env:_51DEGREES_RESOURCE_KEY_BESPOKE
if (-not $resourceKey) {
    Write-Host "::warning title=No Resource Key::_51DEGREES_RESOURCE_KEY_BESPOKE is not set, so the Selenium contract is not run."
    Assert-BareSites
    return
}
if (-not (Test-Path selenium-api-tests)) {
    git clone --depth 1 https://github.com/51Degrees/selenium-api-tests.git
}

function Invoke-ContractTests {
    param (
        [Parameter(Mandatory)][string]$Label,
        [Parameter(Mandatory)][string]$Project,
        [Parameter(Mandatory)][int]$Port,
        [string[]]$BuildArgs = @(),
        [hashtable]$ExampleEnv = @{}
    )
    Write-Host "::group::Selenium contract against the $Label example on port $Port"
    $example = $null
    $previous = @{}
    try {
        dotnet build $Project @BuildArgs
        # The example's variables are set for this run only, and each one
        # gets its earlier value back afterwards, because a later script
        # in the same job may read the same name.
        foreach ($variable in $ExampleEnv.Keys) {
            $previous[$variable] = [Environment]::GetEnvironmentVariable($variable)
            Set-Item -Path "Env:$variable" -Value $ExampleEnv[$variable]
        }
        $env:ASPNETCORE_URLS = "http://localhost:$Port"
        $example = dotnet run --no-build --project $Project @BuildArgs --no-launch-profile 2>&1 &
        curl -sS -o $(if ($IsWindows) { 'NUL' } else { '/dev/null' }) --retry 60 --retry-delay 2 --retry-connrefused "http://localhost:$Port"
        # The suite reads the address and language of the running example
        # under its _51DEGREES_ names. Without _51DEGREES_EXAMPLE_URL it
        # launches an example of its own.
        ${env:_51DEGREES_EXAMPLE_URL} = "http://localhost:$Port"
        ${env:_51DEGREES_EXAMPLE_LANG} = 'dotnet'
        dotnet test selenium-api-tests -c Release --filter TestCategory=Contract
    } catch {
        if ($example) { Write-Host ">>> $Label example output >>>"; Receive-Job $example | Out-Host; Write-Host "<<< example output <<<" }
        throw
    } finally {
        if ($example) { Remove-Job -Force $example }
        Remove-Item Env:ASPNETCORE_URLS, Env:_51DEGREES_EXAMPLE_URL -ErrorAction SilentlyContinue
        foreach ($variable in $previous.Keys) {
            if ($null -eq $previous[$variable]) {
                Remove-Item -Path "Env:$variable" -ErrorAction SilentlyContinue
            } else {
                Set-Item -Path "Env:$variable" -Value $previous[$variable]
            }
        }
        Write-Host "::endgroup::"
    }
}

# The examples build in the job's own configuration, as build-project.ps1 or
# install-package.ps1 built them. The cloud example is built again here as
# AnyCPU, because those scripts build it for the job's platform, into another
# folder. Building the cloud example as Release on a Debug job rebuilt the
# pipeline projects in Release while an MSBuild node from the earlier build
# still held their output.
$references = $Version ? @() : @("-p:_51DEGREES_REFERENCES=Project")
$failed = @()
$cloudProject = "$RepoName/examples/device-detection/Cloud/GettingStarted-Web"
$onPremiseProject = "$RepoName/examples/device-detection/OnPremise/GettingStarted-Web"
try {
    # Platform is named, as build-package.ps1 does. Without it the shared
    # projects are built twice into one folder, once with no Platform and
    # once as AnyCPU, and the two builds can write the same file at once.
    Invoke-ContractTests -Label 'cloud' -Project $cloudProject -Port 8095 `
        -BuildArgs (@('-c', $Configuration, '-p:Platform=AnyCPU') + $references) `
        -ExampleEnv @{ _51DEGREES_RESOURCE_KEY = $resourceKey }
} catch {
    Write-Host "::error title=Selenium contract (cloud)::$_"
    $failed += 'cloud'
}
$tacFile = "$PWD/$RepoName/cxx/data/device-detection/TAC-HashV41.hash"
if ($Arch -eq 'x86') {
    Write-Host "::warning title=Selenium on-premise skipped::The native library on this job is x86, so the example would have to run as an x86 process."
} elseif (-not (Test-Path $tacFile)) {
    Write-Host "::warning title=Selenium on-premise skipped::No TAC data file, which needs the device detection licence."
} else {
    try {
        Invoke-ContractTests -Label 'on-premise' -Project $onPremiseProject -Port 8096 `
            -BuildArgs (@('-c', $Configuration, "-p:Platform=$Arch") + $references) `
            -ExampleEnv @{ '_51DEGREES_DD_PATH' = (Resolve-Path $tacFile).Path }
    } catch {
        Write-Host "::error title=Selenium contract (on-premise)::$_"
        $failed += 'on-premise'
    }
}
Remove-Item Env:_51DEGREES_EXAMPLE_LANG -ErrorAction SilentlyContinue
if ($failed) {
    throw "The Selenium contract failed against the $($failed -join ' and ') example."
}
Assert-BareSites
