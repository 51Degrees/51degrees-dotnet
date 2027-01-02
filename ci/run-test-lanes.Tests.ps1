# Tests for ci/run-test-lanes.ps1, run with Pester 5 or later.
#
# An assembly's output is printed when it finishes, so a job killed at its
# time limit says nothing about the assembly it was running. These tests hold
# the script to naming every assembly it is about to run, and each exclusive
# one again as it starts. They also hold it to starting the ports lane only
# once the memory lane has finished, with the pool lane alongside the memory
# lane, to starting the ports lane at once when the memory lane is empty, and
# to running the ports lane after a memory lane assembly fails.
#
# Each test makes a folder holding empty files named as test assemblies, puts
# a stand-in for dotnet first on the path, and reads what the script printed.
# The stand-in writes nothing to the output. As each assembly starts it writes
# a file listing the assemblies that had already finished, and it writes
# another as the assembly ends. The memory lane's stand-in waits for the pool
# lane's to start, for at most 10 seconds, so the pool lane is seen to start
# before the memory lane ends only when the two run alongside each other. The
# stand-in fails the assembly it is told to and passes every other. Its
# settings are written into it, so the test sets no environment variable.

BeforeAll {
    $script:Script = Join-Path $PSScriptRoot 'run-test-lanes.ps1'
    $script:Repo = 'repo'
    $script:Exclusive = 'FiftyOne.Caching.Tests.dll'
    $script:Pooled = 'FiftyOne.Pipeline.Core.Tests.dll'
    $script:Memory = 'FiftyOne.IpIntelligence.Example.Tests.OnPremise.dll'
    $script:Ported = 'FiftyOne.DeviceDetection.Example.Tests.Web.Cloud.ClientOnly.dll'
    $script:Roots = @()
    $script:SavedTestFilter = $env:_51DEGREES_TEST_FILTER
    Remove-Item Env:_51DEGREES_TEST_FILTER -ErrorAction SilentlyContinue

    function Get-BaseName([string]$Assembly) {
        [IO.Path]::GetFileNameWithoutExtension($Assembly)
    }

    # Makes a folder for one run of the script, holding the assemblies named,
    # a trace folder and the stand-in for dotnet, and returns its path. The
    # assembly named by $Waiter waits for the one named by $Awaited to start,
    # and the one named by $Failing exits 1.
    function New-Fixture([string[]]$Assemblies, [string]$Waiter,
        [string]$Awaited, [string]$Failing) {
        $root = Join-Path ([IO.Path]::GetTempPath()) "run-test-lanes-$([Guid]::NewGuid())"
        $script:Roots += $root
        $bin = Join-Path $root $Repo 'bin' 'Release' 'net8.0'
        $tools = Join-Path $root 'tools'
        $trace = Join-Path $root 'trace'
        New-Item -ItemType Directory -Path $bin, $tools, $trace | Out-Null
        foreach ($name in $Assemblies) {
            New-Item -ItemType File -Path (Join-Path $bin $name) | Out-Null
        }
        $waiterName = $Waiter ? (Get-BaseName $Waiter) : ''
        $awaitedName = $Awaited ? (Get-BaseName $Awaited) : ''
        $failingName = $Failing ? (Get-BaseName $Failing) : ''

        if ($IsWindows) {
            $quote = { param($s) "'" + ($s -replace "'", "''") + "'" }
            Set-Content -LiteralPath (Join-Path $tools 'dotnet.ps1') -Value @(
                "`$trace = $(& $quote $trace)"
                "`$waiter = $(& $quote $waiterName)"
                "`$awaited = $(& $quote $awaitedName)"
                "`$failing = $(& $quote $failingName)"
                '$name = [IO.Path]::GetFileNameWithoutExtension($args[1])'
                '$ended = @(Get-ChildItem -LiteralPath $trace -Filter ''*.ended'' |'
                '    ForEach-Object BaseName)'
                '[IO.File]::WriteAllLines('
                '    (Join-Path $trace "$name.started"), [string[]]$ended)'
                'if ($name -eq $waiter) {'
                '    $started = Join-Path $trace "$awaited.started"'
                '    $deadline = [DateTime]::UtcNow.AddSeconds(10)'
                '    while (-not (Test-Path -LiteralPath $started) -and'
                '        [DateTime]::UtcNow -lt $deadline) {'
                '        Start-Sleep -Milliseconds 100'
                '    }'
                '}'
                'New-Item -ItemType File -Path (Join-Path $trace "$name.ended") | Out-Null'
                'exit ($name -eq $failing ? 1 : 0)')
        } else {
            $quote = { param($s) "'" + ($s -replace "'", "'\''") + "'" }
            $dotnet = Join-Path $tools 'dotnet'
            Set-Content -LiteralPath $dotnet -Value (@(
                '#!/bin/sh'
                "trace=$(& $quote $trace)"
                "waiter=$(& $quote $waiterName)"
                "awaited=$(& $quote $awaitedName)"
                "failing=$(& $quote $failingName)"
                'name=$(basename "$2" .dll)'
                'for f in "$trace"/*.ended; do'
                '  [ -e "$f" ] && basename "$f" .ended'
                'done > "$trace/$name.started"'
                'if [ "$name" = "$waiter" ]; then'
                '  i=0'
                '  while [ ! -e "$trace/$awaited.started" ] &&'
                '    [ "$i" -lt 100 ]; do'
                '    sleep 0.1'
                '    i=$((i + 1))'
                '  done'
                'fi'
                'touch "$trace/$name.ended"'
                '[ "$name" != "$failing" ]') -join "`n")
            chmod +x $dotnet
        }
        $root
    }

    # Runs the script in the folder New-Fixture made and returns everything
    # it printed, as one string, and its exit code.
    function Invoke-Lanes([string]$Root, [hashtable]$More = @{}) {
        $savedPath = $env:PATH
        $env:PATH = (Join-Path $Root 'tools') + [IO.Path]::PathSeparator + $env:PATH
        Push-Location $Root
        try {
            $global:LASTEXITCODE = 0
            $output = & $Script -RepoName $Repo -Name 'Release_x64' -Configuration 'Release' `
                -Filter '^FiftyOne\..*\.dll$' -OutputFolder 'unit' @More *>&1 |
                Out-String
            [pscustomobject]@{ Output = $output; ExitCode = $LASTEXITCODE }
        } finally {
            Pop-Location
            $env:PATH = $savedPath
        }
    }

    # The assemblies that had finished when the one named started.
    function Get-FinishedBefore([string]$Root, [string]$Assembly) {
        $name = Get-BaseName $Assembly
        @(Get-Content -LiteralPath (Join-Path $Root 'trace' "$name.started"))
    }
}

AfterAll {
    $env:_51DEGREES_TEST_FILTER = $SavedTestFilter
    foreach ($root in $Roots) {
        Remove-Item -Recurse -Force -LiteralPath $root -ErrorAction SilentlyContinue
    }
}

Describe 'run-test-lanes.ps1 with an assembly in every lane' {
    BeforeAll {
        $script:Root = New-Fixture -Assemblies $Exclusive, $Pooled, $Memory, $Ported `
            -Waiter $Memory -Awaited $Pooled
        $script:Run = Invoke-Lanes $Root
        $script:Output = $Run.Output
    }

    It 'names every assembly it is about to run, with its framework' {
        $Output | Should -Match ([regex]::Escape('exclusive: FiftyOne.Caching.Tests net8.0'))
        $Output | Should -Match ([regex]::Escape('pool: FiftyOne.Pipeline.Core.Tests net8.0'))
    }

    It 'names each exclusive assembly as it starts it, with the time' {
        $Output | Should -Match 'Starting FiftyOne\.Caching\.Tests net8\.0 at \d\d:\d\d:\d\d UTC'
    }

    It 'runs the pool lane alongside the memory lane' {
        (Get-FinishedBefore $Root $Pooled) -contains (Get-BaseName $Memory) |
            Should -BeFalse
    }

    It 'starts the ports lane only once the memory lane has finished' {
        (Get-FinishedBefore $Root $Ported) -contains (Get-BaseName $Memory) |
            Should -BeTrue
        $finished = $Output.IndexOf("$Memory passed")
        $start = $Output.IndexOf('Starting the ports lane at')
        $ports = $Output.IndexOf("$Ported passed")
        $finished | Should -BeGreaterThan -1
        $start | Should -BeGreaterThan $finished
        $ports | Should -BeGreaterThan $start
        $Output | Should -Match 'Starting the ports lane at \d\d:\d\d:\d\d UTC, after the memory lane'
    }

    It 'exits 0 when every assembly passes' {
        $Run.ExitCode | Should -Be 0
    }
}

Describe 'run-test-lanes.ps1 with no memory lane' {
    BeforeAll {
        $script:Root = New-Fixture -Assemblies $Pooled, $Ported
        $script:Run = Invoke-Lanes $Root
        $script:Output = $Run.Output
    }

    It 'starts the ports lane at once and runs it' {
        $Output | Should -Match ([regex]::Escape("Lane 'memory': 0 assemblies"))
        $Output | Should -Match 'Starting the ports lane at \d\d:\d\d:\d\d UTC, with no memory lane to wait for'
        $Output | Should -Match ([regex]::Escape("$Ported passed"))
        $Run.ExitCode | Should -Be 0
    }
}

Describe 'run-test-lanes.ps1 when a memory lane assembly fails' {
    BeforeAll {
        $script:Root = New-Fixture -Assemblies $Pooled, $Memory, $Ported `
            -Failing $Memory
        $script:Run = Invoke-Lanes $Root
        $script:Output = $Run.Output
    }

    It 'still runs the ports lane once the memory lane has finished' {
        $Output | Should -Match ([regex]::Escape("$Memory FAILED (exit 1)"))
        (Get-FinishedBefore $Root $Ported) -contains (Get-BaseName $Memory) |
            Should -BeTrue
        $Output | Should -Match ([regex]::Escape("$Ported passed"))
    }

    It 'exits 1' {
        $Run.ExitCode | Should -Be 1
    }
}

# The stand-in for dotnet is a script that PowerShell runs itself on Windows,
# so there is no process to end there.
Describe 'run-test-lanes.ps1 with an assembly that does not end' -Skip:$IsWindows {
    BeforeAll {
        $script:Root = New-Fixture -Assemblies $Exclusive, $Pooled
        $dotnet = Join-Path $Root 'tools' 'dotnet'
        $name = Get-BaseName $Exclusive
        $text = [IO.File]::ReadAllText($dotnet)
        [IO.File]::WriteAllText($dotnet, $text.Replace(
            "touch ", "[ `"`$name`" = '$name' ] && while :; do sleep 1; done`ntouch "))
        $script:Run = Invoke-Lanes $Root @{ AssemblyLimit = '00:00:05' }
        $script:Output = $Run.Output
    }

    It 'ends it at the limit and says what it was doing' {
        $Output | Should -Match ([regex]::Escape("$Exclusive FAILED"))
        $Output | Should -Match 'The assembly was still running after 00:00:05, so it was ended'
        $Output | Should -Match 'Process \d+ \S+: [\d,.]+s of processor time, [\d,.]+ MB'
    }

    It 'runs the assemblies after it, and exits 1' {
        $Output | Should -Match ([regex]::Escape("$Pooled passed"))
        $Run.ExitCode | Should -Be 1
    }
}
