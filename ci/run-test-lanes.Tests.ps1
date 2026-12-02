# Tests for ci/run-test-lanes.ps1, run with Pester 5 or later.
#
# An assembly's output is printed when it finishes, so a job killed at its
# time limit says nothing about the assembly it was running. These tests hold
# the script to naming every assembly it is about to run, and each exclusive
# one again as it starts. They also hold it to starting the ports lane only
# once the memory lane has finished, with the pool lane alongside the memory
# lane.
#
# The test makes a folder holding empty files named as four test assemblies,
# one that runs on its own and one for each lane, puts a stand-in for dotnet
# first on the path, and reads what the script printed. The stand-in passes
# and writes nothing to the output. As each assembly starts it writes a file
# listing the assemblies that had already finished, and it writes another as
# the assembly ends. The memory lane's stand-in waits for the pool lane's to
# start, for at most 10 seconds, so the pool lane is seen to start before the
# memory lane ends only when the two run alongside each other.

BeforeAll {
    $script:Script = Join-Path $PSScriptRoot 'run-test-lanes.ps1'
    $script:Root = Join-Path ([IO.Path]::GetTempPath()) "run-test-lanes-$([Guid]::NewGuid())"
    $script:Repo = 'repo'
    $script:Bin = Join-Path $Root $Repo 'bin' 'Release' 'net8.0'
    $script:Tools = Join-Path $Root 'tools'
    $script:Trace = Join-Path $Root 'trace'
    New-Item -ItemType Directory -Path $Bin, $Tools, $Trace | Out-Null

    $script:Exclusive = 'FiftyOne.Caching.Tests.dll'
    $script:Pooled = 'FiftyOne.Pipeline.Core.Tests.dll'
    $script:Memory = 'FiftyOne.IpIntelligence.Example.Tests.OnPremise.dll'
    $script:Ported = 'FiftyOne.DeviceDetection.Example.Tests.Web.Cloud.ClientOnly.dll'
    foreach ($name in $Exclusive, $Pooled, $Memory, $Ported) {
        New-Item -ItemType File -Path (Join-Path $Bin $name) | Out-Null
    }

    if ($IsWindows) {
        Set-Content -LiteralPath (Join-Path $Tools 'dotnet.ps1') -Value @(
            '$trace = $env:RUN_TEST_LANES_TRACE'
            '$name = [IO.Path]::GetFileNameWithoutExtension($args[1])'
            '$ended = @(Get-ChildItem -LiteralPath $trace -Filter ''*.ended'' |'
            '    ForEach-Object BaseName)'
            '[IO.File]::WriteAllLines('
            '    (Join-Path $trace "$name.started"), [string[]]$ended)'
            'if ($name -eq $env:RUN_TEST_LANES_WAITER) {'
            '    $awaited = Join-Path $trace "$($env:RUN_TEST_LANES_AWAITED).started"'
            '    $deadline = [DateTime]::UtcNow.AddSeconds(10)'
            '    while (-not (Test-Path -LiteralPath $awaited) -and'
            '        [DateTime]::UtcNow -lt $deadline) {'
            '        Start-Sleep -Milliseconds 100'
            '    }'
            '}'
            'New-Item -ItemType File -Path (Join-Path $trace "$name.ended") | Out-Null'
            'exit 0')
    } else {
        $dotnet = Join-Path $Tools 'dotnet'
        Set-Content -LiteralPath $dotnet -Value (@(
            '#!/bin/sh'
            'trace="$RUN_TEST_LANES_TRACE"'
            'name=$(basename "$2" .dll)'
            'for f in "$trace"/*.ended; do'
            '  [ -e "$f" ] && basename "$f" .ended'
            'done > "$trace/$name.started"'
            'if [ "$name" = "$RUN_TEST_LANES_WAITER" ]; then'
            '  i=0'
            '  while [ ! -e "$trace/$RUN_TEST_LANES_AWAITED.started" ] &&'
            '    [ "$i" -lt 100 ]; do'
            '    sleep 0.1'
            '    i=$((i + 1))'
            '  done'
            'fi'
            'touch "$trace/$name.ended"'
            'exit 0') -join "`n")
        chmod +x $dotnet
    }

    $script:SavedPath = $env:PATH
    $script:SavedTestFilter = $env:_51DEGREES_TEST_FILTER
    $env:PATH = $Tools + [IO.Path]::PathSeparator + $env:PATH
    Remove-Item Env:_51DEGREES_TEST_FILTER -ErrorAction SilentlyContinue
    $env:RUN_TEST_LANES_TRACE = $Trace
    $env:RUN_TEST_LANES_WAITER = [IO.Path]::GetFileNameWithoutExtension($Memory)
    $env:RUN_TEST_LANES_AWAITED = [IO.Path]::GetFileNameWithoutExtension($Pooled)

    # Everything the script printed, as one string.
    function Get-Output {
        Push-Location $Root
        try {
            (& $Script -RepoName $Repo -Name 'Release_x64' -Configuration 'Release' `
                -Filter '^FiftyOne\..*\.dll$' -OutputFolder 'unit' *>&1 |
                Out-String)
        } finally {
            Pop-Location
        }
    }

    # The assemblies that had finished when the one named started.
    function Get-FinishedBefore($Assembly) {
        $name = [IO.Path]::GetFileNameWithoutExtension($Assembly)
        @(Get-Content -LiteralPath (Join-Path $Trace "$name.started"))
    }
}

AfterAll {
    $env:PATH = $SavedPath
    $env:_51DEGREES_TEST_FILTER = $SavedTestFilter
    Remove-Item Env:RUN_TEST_LANES_TRACE, Env:RUN_TEST_LANES_WAITER,
        Env:RUN_TEST_LANES_AWAITED -ErrorAction SilentlyContinue
    Remove-Item -Recurse -Force -LiteralPath $Root -ErrorAction SilentlyContinue
}

Describe 'run-test-lanes.ps1' {
    BeforeAll {
        $script:Output = Get-Output
    }

    It 'names every assembly it is about to run, with its framework' {
        $Output | Should -Match ([regex]::Escape('exclusive: FiftyOne.Caching.Tests net8.0'))
        $Output | Should -Match ([regex]::Escape('pool: FiftyOne.Pipeline.Core.Tests net8.0'))
    }

    It 'names each exclusive assembly as it starts it, with the time' {
        $Output | Should -Match 'Starting FiftyOne\.Caching\.Tests net8\.0 at \d\d:\d\d:\d\d UTC'
    }

    It 'runs the pool lane alongside the memory lane' {
        $memoryName = [IO.Path]::GetFileNameWithoutExtension($Memory)
        (Get-FinishedBefore $Pooled) -contains $memoryName | Should -BeFalse
    }

    It 'starts the ports lane only once the memory lane has finished' {
        $memoryName = [IO.Path]::GetFileNameWithoutExtension($Memory)
        (Get-FinishedBefore $Ported) -contains $memoryName | Should -BeTrue
        $finished = $Output.IndexOf("$Memory passed")
        $start = $Output.IndexOf('Starting the ports lane at')
        $ports = $Output.IndexOf("$Ported passed")
        $finished | Should -BeGreaterThan -1
        $start | Should -BeGreaterThan $finished
        $ports | Should -BeGreaterThan $start
    }
}
