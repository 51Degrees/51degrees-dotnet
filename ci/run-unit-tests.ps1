param (
    [Parameter(Mandatory)][string]$RepoName,
    [string]$Name = "Release_x64",
    [string]$Configuration = "Release",
    [string]$Arch = "x64",
    [string]$BuildMethod = "dotnet",
    # How deeply a pull request is tested, as select-options.ps1 chose.
    # standard leaves out the IP Intelligence engine tests, which load the
    # Enterprise data file. Empty, for the branch itself or a release, runs
    # every test.
    [string]$Depth
)

# The two old-style .NET Framework test projects run with vstest, on Windows,
# where msbuild built them. Every other test project is SDK-style and runs
# with dotnet test, whose host also honours the redirects an SDK project
# generates for its net462 build, which the x64 vstest host does not.
# The shared step runs FiftyOne.Pipeline.Web.Framework.Tests, and
# FiftyOne.DeviceDetection.Tests.Framework is run below.
$OldStyle = "^FiftyOne\.Pipeline\.Web\.Framework\.Tests\.dll$"

# The library test assemblies. The example tests are integration tests, and
# the test helper packages are not tests. A native library is loaded by a
# host of the assembly's own platform, which the engine test projects set.
$Filter = "^FiftyOne\.(?!Pipeline\.Web\.Framework\.Tests\.dll$)(?!DeviceDetection\.Tests\.Framework\.dll$)(?!.*Examples?\.Tests)(?!.*TestHelpers).*Tests?(\.Core|\.Framework)?\.dll$"
# A run can be narrowed to some assemblies by setting _51DEGREES_TEST_FILTER,
# which the probe workflow does.
if ($env:_51DEGREES_TEST_FILTER) {
    $Filter = $env:_51DEGREES_TEST_FILTER
}

$Exclude = $Depth -eq 'standard' ?
    '^FiftyOne\.IpIntelligence\.OnPremise\.Tests\.dll$' : ''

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

if ($IsWindows) {
    # Windows PowerShell runs on .NET Framework.
    powershell -NoProfile -File "$PSScriptRoot/newtonsoft-on-net-framework.ps1"
}

# The SDK-style assemblies run in parallel lanes, which ci/run-test-lanes.ps1
# describes.
& "$PSScriptRoot/run-test-lanes.ps1" `
    -RepoName $RepoName `
    -Name $Name `
    -Configuration $Configuration `
    -BlameHangTimeout "20m" `
    -Filter $Filter `
    -Exclude $Exclude `
    -OutputFolder "unit"
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

if ($BuildMethod -eq "msbuild" -and -not $env:_51DEGREES_TEST_FILTER) {
    # The shared step passes when it finds no assembly to run.
    $pipeline = @(Get-ChildItem -Path $RepoName -Recurse -File -Filter '*.dll' |
        Where-Object { $_.Name -match $OldStyle -and $_.FullName -match '[\\/]bin[\\/]' })
    if ($pipeline.Count -eq 0) {
        Write-Host "::error::No build of FiftyOne.Pipeline.Web.Framework.Tests.dll was found."
        exit 1
    }
    ./dotnet/run-unit-tests.ps1 `
        -RepoName $RepoName `
        -Name $Name `
        -Configuration $Configuration `
        -Arch $Arch `
        -BuildMethod "msbuild" `
        -BlameHangTimeout "20m" `
        -Filter $OldStyle
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }

    # vstest runs an x64 .NET Framework assembly in its own process unless it
    # is told not to. These tests didn't find version 8.0.0.0 of
    # Microsoft.Extensions.Logging.Abstractions there, and they do in a test
    # host of their own. ci/setup-environment.ps1 has put vstest on the path.
    $framework = @(Get-ChildItem -Path $RepoName -Recurse -File `
        -Filter 'FiftyOne.DeviceDetection.Tests.Framework.dll' |
        Where-Object { $_.FullName -match "[\\/]bin[\\/]$Arch[\\/]$Configuration[\\/]" })
    if ($framework.Count -ne 1) {
        Write-Host "::error::$($framework.Count) builds of FiftyOne.DeviceDetection.Tests.Framework.dll were found, not 1."
        exit 1
    }
    vstest.console.exe $framework[0].FullName /InIsolation /Logger:trx `
        "/ResultsDirectory:$RepoName/test-results/unit/$Name"
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }

    # The .NET Framework example sites are hosted with IIS Express and asked
    # for their pages with no settings. The x86 job is left out, as it is
    # when ci/build-project.ps1 compiles their pages.
    if ($Arch -eq "x64") {
        & "$PSScriptRoot/test-framework-sites.ps1" -RepoName $RepoName
        if ($LASTEXITCODE -ne 0) {
            exit $LASTEXITCODE
        }
    }
}

# A run narrowed to some assemblies may have no unit tests among them.
if ($env:_51DEGREES_TEST_FILTER) {
    exit 0
}
& "$PSScriptRoot/check-tests-ran.ps1" -Folder "$RepoName/test-results/unit/$Name"
exit $LASTEXITCODE
