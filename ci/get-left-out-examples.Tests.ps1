# Tests for which examples and tests a run against the published packages
# leaves out, run with Pester 5 or later.

BeforeAll {
    # A test's answers don't belong in the run's summary.
    $script:Summary = $env:GITHUB_STEP_SUMMARY
    $env:GITHUB_STEP_SUMMARY = ''
    $script:Script = Join-Path $PSScriptRoot 'get-left-out-examples.ps1'
    $script:RealList = Join-Path $PSScriptRoot 'unreleased-examples.json'

    # A list of the tests' own, as the real one is empty when every change is
    # released.
    $script:Example = [pscustomobject]@{
        Package = 'A.Package'
        Until = '4.6.2'
        Needs = 'a change'
        Example = 'pipeline/Examples/CloudRequestEngine/GettingStarted/GettingStarted.csproj'
        TestFiles = @('pipeline/Tests/CloudRequestEngine.Examples.Tests/GettingStartedWithoutKeyTests.cs')
    }
    $script:Test = [pscustomobject]@{
        Package = 'A.Package'
        Until = '4.6.2'
        Needs = 'a change'
        Project = 'examples/device-detection/Tests/Example.Tests.OnPremise/FiftyOne.DeviceDetection.Example.Tests.OnPremise.csproj'
        Test = 'UpdateDataFile_WithoutSettings'
    }

    function Get-LeftOut($Entries, [string]$Version) {
        $list = Join-Path $TestDrive 'list.json'
        ConvertTo-Json @($Entries) -Depth 5 | Set-Content $list
        @(& $script:Script -Versions @{ 'A.Package' = $Version } -List $list)
    }
}

AfterAll {
    $env:GITHUB_STEP_SUMMARY = $script:Summary
}

Describe 'get-left-out-examples.ps1' {
    It 'leaves out an entry while its package is at <_>' -ForEach '4.6.2', '4.6.1', '4.5.30' {
        $entries = Get-LeftOut @($Example, $Test) $_
        $entries.Count | Should -Be 2
        $entries[0].Example | Should -Be $Example.Example
        $entries[1].Test | Should -Be $Test.Test
    }

    It 'leaves out nothing with <_>' -ForEach '4.6.3', '4.6.10', '4.7.0' {
        Get-LeftOut @($Example, $Test) $_ | Should -BeNullOrEmpty
    }

    It 'leaves out nothing with an empty list' {
        $list = Join-Path $TestDrive 'empty.json'
        '[]' | Set-Content $list
        & $Script -Versions @{} -List $list | Should -BeNullOrEmpty
    }

    It 'fails for a <_> that is not there, whatever the version' -ForEach 'Example', 'TestFiles', 'Project', 'Test' {
        $entry = ($_ -in 'Example', 'TestFiles' ? $Example : $Test).PSObject.Copy()
        $entry.$_ = $_ -eq 'TestFiles' ? @('moved') : 'moved'
        { Get-LeftOut $entry '4.7.0' } | Should -Throw 'moved is in unreleased-examples.json*'
    }

    It 'fails for a package that is not published' {
        $entry = $Example.PSObject.Copy()
        $entry.Package = 'Another.Package'
        { Get-LeftOut $entry '4.6.2' } | Should -Throw 'Another.Package*not a published package*'
    }

    It 'finds all that the real list names' {
        . "$PSScriptRoot/packages.ps1"
        $versions = @{}
        $PackageList | ForEach-Object { $versions[$_.Name] = '0.0.1' }
        @(& $Script -Versions $versions).Count |
            Should -Be @(Get-Content -Raw $RealList | ConvertFrom-Json).Count
    }
}
