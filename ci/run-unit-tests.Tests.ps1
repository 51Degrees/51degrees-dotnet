# Tests for how ci/run-unit-tests.ps1 ends, run with Pester 5 or later. The
# script runs from a folder of its own, where stand-ins that do nothing take
# the place of the scripts it calls, apart from check-tests-ran.ps1.

BeforeAll {
    $script:SavedTestFilter = $env:_51DEGREES_TEST_FILTER

    function Invoke-UnitTests([string]$BuildMethod, [string]$TestFilter) {
        $env:_51DEGREES_TEST_FILTER = $TestFilter
        Push-Location $script:Root
        try {
            # vstest is only on Windows, so a function stands in for it.
            $output = & pwsh -NoProfile -NonInteractive -Command (
                "function vstest.console.exe { `$global:LASTEXITCODE = 0 }; " +
                "& ./ci/run-unit-tests.ps1 -RepoName repo -Name Test -Arch x86 " +
                "-BuildMethod $BuildMethod; exit `$LASTEXITCODE") 2>&1
            [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = ($output | Out-String) }
        } finally {
            Pop-Location
        }
    }

    function Add-File([string]$Path, [string]$Content) {
        New-Item -ItemType File -Force -Path (Join-Path $script:Root $Path) -Value $Content | Out-Null
    }
}

AfterAll {
    $env:_51DEGREES_TEST_FILTER = $SavedTestFilter
}

Describe 'run-unit-tests.ps1' {
    BeforeEach {
        $script:Root = Join-Path $TestDrive ([Guid]::NewGuid())
        foreach ($name in 'ci/start-chrome-once.ps1', 'ci/run-test-lanes.ps1', 'dotnet/run-unit-tests.ps1') {
            Add-File $name 'exit 0'
        }
        foreach ($name in 'run-unit-tests.ps1', 'check-tests-ran.ps1') {
            Copy-Item (Join-Path $PSScriptRoot $name) (Join-Path $script:Root 'ci')
        }
        New-Item -ItemType Directory -Path (Join-Path $script:Root 'repo') | Out-Null
        $script:DeviceDetection = 'repo/bin/x86/Release/FiftyOne.DeviceDetection.Tests.Framework.dll'
        $script:Pipeline = 'repo/bin/Release/FiftyOne.Pipeline.Web.Framework.Tests.dll'
        $script:Results = 'repo/test-results/unit/Test/one.trx'
        $script:OneTest = '<TestRun><ResultSummary><Counters total="1" /></ResultSummary></TestRun>'
    }

    It 'passes when a <_> run is narrowed to assemblies that are not unit tests' -ForEach 'dotnet', 'msbuild' {
        (Invoke-UnitTests $_ 'Example\.Tests\.Web').ExitCode | Should -Be 0
    }

    It 'fails when a whole run writes no results' {
        (Invoke-UnitTests 'dotnet' '').ExitCode | Should -Not -Be 0
    }

    It 'passes when both .NET Framework assemblies were built' {
        Add-File $DeviceDetection ''
        Add-File $Pipeline ''
        Add-File $Results $OneTest
        (Invoke-UnitTests 'msbuild' '').ExitCode | Should -Be 0
    }

    It 'fails when the Pipeline .NET Framework assembly was not built' {
        Add-File $DeviceDetection ''
        Add-File $Results $OneTest
        $result = Invoke-UnitTests 'msbuild' ''
        $result.ExitCode | Should -Be 1
        $result.Output | Should -Match 'FiftyOne\.Pipeline\.Web\.Framework\.Tests\.dll'
    }
}
