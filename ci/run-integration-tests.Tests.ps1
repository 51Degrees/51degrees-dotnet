# Tests for which example tests ci/run-integration-tests.ps1 runs at each
# depth, run with Pester 5 or later.
#
# Each test makes a folder holding empty files named as two example test
# assemblies, puts a stand-in for dotnet first on the path that writes each
# command line it is given to a file of its own, named in the stand-in, runs
# the script and reads those files. The script runs assemblies in parallel, and on Windows two
# writers appending to one file can collide, which loses a command line.
#
# The last two tests only read the script. One checks that it leaves the cloud
# address alone, and the other which Platform the Selenium contract builds name.

BeforeAll {
    $script:Script = Join-Path $PSScriptRoot 'run-integration-tests.ps1'
    $script:Root = Join-Path ([IO.Path]::GetTempPath()) "run-integration-tests-$([Guid]::NewGuid())"
    $script:Repo = 'repo'
    $script:Bin = Join-Path $Root $Repo 'examples' 'bin' 'Release' 'net8.0'
    $script:Tools = Join-Path $Root 'tools'
    $script:Calls = Join-Path $Root 'calls.txt'
    New-Item -ItemType Directory -Path $Bin, $Tools | Out-Null

    $script:IpExamples = 'FiftyOne.IpIntelligence.Example.Tests.OnPremise.dll'
    $script:DdExamples = 'FiftyOne.DeviceDetection.Example.Tests.OnPremise.dll'
    $script:HcExamples = 'FiftyOne.HumanConfidence.Examples.Tests.dll'
    foreach ($name in $IpExamples, $DdExamples, $HcExamples) {
        New-Item -ItemType File -Path (Join-Path $Bin $name) | Out-Null
    }

    if ($IsWindows) {
        # A PowerShell script rather than a batch file, because cmd would read
        # the '|' in a test filter as a pipe.
        Set-Content -LiteralPath (Join-Path $Tools 'dotnet.ps1') -Value (@(
            "Set-Content -LiteralPath ('$($Calls -replace "'", "''")' + '.' + [Guid]::NewGuid()) -Value (`$args -join ' ')",
            'exit 0') -join "`r`n")
    } else {
        $dotnet = Join-Path $Tools 'dotnet'
        Set-Content -LiteralPath $dotnet -Value (@(
            '#!/bin/sh',
            "echo `"`$*`" > '$Calls'.`$`$",
            'exit 0') -join "`n")
        chmod +x $dotnet
    }

    $script:SavedPath = $env:PATH
    $script:SavedTestFilter = $env:_51DEGREES_TEST_FILTER
    $env:PATH = $Tools + [IO.Path]::PathSeparator + $env:PATH
    Remove-Item Env:_51DEGREES_TEST_FILTER -ErrorAction SilentlyContinue

    # The command lines dotnet was given for the assembly named, none when
    # the script did not run it.
    function Get-Calls([string]$Depth, [string]$Assembly) {
        Remove-Item -Path "$Calls.*" -ErrorAction SilentlyContinue
        Push-Location $Root
        try {
            & $Script -RepoName $Repo -Depth $Depth -SeleniumContract $false *> $null
        } finally {
            Pop-Location
        }
        @(Get-ChildItem -Path "$Calls.*" -File |
            Get-Content |
            Where-Object { $_ -like "*$Assembly*" })
    }
}

AfterAll {
    $env:PATH = $SavedPath
    $env:_51DEGREES_TEST_FILTER = $SavedTestFilter
    Remove-Item -Recurse -Force -LiteralPath $Root -ErrorAction SilentlyContinue
}

Describe 'run-integration-tests.ps1' {
    It 'runs only the IP Intelligence examples with no settings and the unit tests at standard depth' {
        $calls = @(Get-Calls 'standard' $IpExamples)

        $calls.Count | Should -Be 1
        $calls[0] | Should -Match ([regex]::Escape(
            '--filter TestCategory=WithoutSettings|TestCategory=Unit'))
    }

    It 'runs every IP Intelligence example test at deep depth' {
        $calls = @(Get-Calls 'deep' $IpExamples)

        $calls.Count | Should -Be 1
        $calls[0] | Should -Not -Match '--filter'
    }

    It 'runs every IP Intelligence example test on the branch and in a release' {
        $calls = @(Get-Calls '' $IpExamples)

        $calls.Count | Should -Be 1
        $calls[0] | Should -Not -Match '--filter'
    }

    It 'runs every other example test at standard depth' {
        $calls = @(Get-Calls 'standard' $DdExamples)

        $calls.Count | Should -Be 1
        $calls[0] | Should -Not -Match '--filter'
    }

    # The staging cloud's names never reach this flow, so the tests that
    # call it run only in .github/workflows/cloud-human-confidence.yml.
    It 'leaves the staging cloud tests out of the Human Confidence example tests at <Label>' -ForEach @(
        @{ Label = 'standard depth'; Depth = 'standard' }
        @{ Label = 'deep depth'; Depth = 'deep' }
        @{ Label = 'the branch and in a release'; Depth = '' }
    ) {
        $calls = @(Get-Calls $Depth $HcExamples)

        $calls.Count | Should -Be 1
        $calls[0] | Should -Match ([regex]::Escape(
            '--filter TestCategory!=CloudStaging'))
    }

    # The contract runs the cloud example with the key that carries every
    # property, which the example reads as _51DEGREES_RESOURCE_KEY.
    It 'skips the Selenium contract naming _51DEGREES_RESOURCE_KEY_BESPOKE when it is not set' {
        $saved = $env:_51DEGREES_RESOURCE_KEY_BESPOKE
        Remove-Item Env:_51DEGREES_RESOURCE_KEY_BESPOKE -ErrorAction SilentlyContinue
        $env:_51DEGREES_RESOURCE_KEY = 'a customer key the contract must not use'
        Push-Location $Root
        try {
            $output = & $Script -RepoName $Repo -Depth 'standard' -SeleniumContract $true *>&1 |
                Out-String
        } finally {
            Pop-Location
            Remove-Item Env:_51DEGREES_RESOURCE_KEY -ErrorAction SilentlyContinue
            if ($null -ne $saved) { $env:_51DEGREES_RESOURCE_KEY_BESPOKE = $saved }
        }

        $output | Should -Match '_51DEGREES_RESOURCE_KEY_BESPOKE is not set'
    }

    # The example takes the cloud address from the job, so a run against
    # another cloud tests that cloud.
    It 'leaves the cloud address of the example to the job' {
        $text = Get-Content -Raw -LiteralPath $Script

        $text | Should -Not -Match '_51DEGREES_CLOUD_ENDPOINT\s*='
        $text | Should -Not -Match 'cloud\.51degrees\.com'
    }

    # With no Platform the shared projects are built twice into one folder,
    # and the two builds can write the same file at once. That fails only on
    # some runs, so the script's calls are read rather than run.
    It 'names a Platform for every example the contract builds' {
        $tree = [Management.Automation.Language.Parser]::ParseFile($Script, [ref]$null, [ref]$null)
        $calls = @($tree.FindAll({ param ($node)
            $node -is [Management.Automation.Language.CommandAst] -and
            $node.GetCommandName() -eq 'Invoke-ContractTests' }, $true))

        # Only strings in the -BuildArgs value count, so a comment or another
        # argument that mentions a Platform does not.
        $platforms = @(foreach ($call in $calls) {
            $elements = $call.CommandElements
            $values = @{}
            for ($i = 1; $i -lt $elements.Count - 1; $i++) {
                if ($elements[$i] -is [Management.Automation.Language.CommandParameterAst]) {
                    $values[$elements[$i].ParameterName] = $elements[$i + 1]
                }
            }
            $strings = @(if ($values.BuildArgs) {
                $values.BuildArgs.FindAll({ param ($node)
                    $node -is [Management.Automation.Language.StringConstantExpressionAst] -or
                    $node -is [Management.Automation.Language.ExpandableStringExpressionAst] }, $true)
            })
            "$($values.Label.Value) $(@($strings.Value) -like '-p:Platform=*')"
        })

        $platforms | Should -Be 'cloud -p:Platform=AnyCPU', 'on-premise -p:Platform=$Arch' -Because (
            'each contract build has to name one Platform in -BuildArgs, ' +
            "AnyCPU for the cloud example and the job's own for the on-premise one")
    }
}
