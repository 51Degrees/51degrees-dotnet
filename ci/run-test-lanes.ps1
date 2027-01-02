param (
    [Parameter(Mandatory)][string]$RepoName,
    [Parameter(Mandatory)][string]$Name,
    [Parameter(Mandatory)][string]$Configuration,
    [Parameter(Mandatory)][string]$Filter,
    [Parameter(Mandatory)][string]$OutputFolder,
    [string]$BlameHangTimeout = "20m",
    # How long one assembly may run. $BlameHangTimeout only ends a test that
    # hangs, so an assembly whose tests are all slow could use up the job's
    # own limit. The longest a run has taken is 25 minutes.
    [TimeSpan]$AssemblyLimit = "00:50:00",
    # Assemblies matching this are left out, even when they match $Filter.
    [string]$Exclude,
    # A 'dotnet test --filter' expression by assembly name pattern. An
    # assembly runs only the tests the filter of the first pattern it
    # matches selects, and every test when it matches none.
    [System.Collections.IDictionary]$AssemblyFilters = @{}
)
$ErrorActionPreference = "Stop"

# Runs the test assemblies matching $Filter in parallel, where the shared
# common-ci step ran them one after another. Each assembly still gets its own
# 'dotnet test', with the same arguments and results folder as the shared
# step, so the steps that publish the results are unchanged.
#
# First, one at a time with nothing else running:
#
#   exclusive  assemblies that need the runner to themselves. Some assert on
#              timings, such as the share usage and pipeline overhead budgets
#              and the loading dictionary, and fail when they share the CPU.
#              The IP Intelligence engine tests load the 8 GB Enterprise file
#              in profiles that hold it in memory, and could not allocate
#              their collections on a 16 GB runner with other tests alongside.
#
# Then two lanes alongside each other:
#
#   memory     the IP Intelligence example tests, which also load the
#              Enterprise file, one at a time.
#   pool       everything else, one fewer at once than the runner has cores.
#
# And a third once the memory lane has finished, alongside the pool lane if
# it is still running:
#
#   ports      the web example tests, which bind the fixed ports 5001, 5002
#              and 5151, so only one of them can run at a time. They start
#              real browsers, and on a 4 core runner a browser can take
#              longer than the driver's one minute limit to start while the
#              memory lane is loading the Enterprise file.
#
# A test project's builds for each target framework share a file name, and in
# a lane they run one after another rather than at the same time, because some
# tests write files of fixed names to the temporary folder.
#
# Each assembly's output is printed in one piece when it finishes, so the log
# reads as it did before.

$ExclusivePattern = '^FiftyOne\.(Caching\.Tests|Pipeline\.Engines\.Tests|Pipeline\.Engines\.FiftyOne\.Tests|IpIntelligence\.OnPremise\.Tests|IpIntelligence\.Tests\.Core)\.dll$'
$PortsLane = 'Example\.Tests\.Web|IpIntelligence\.Example\.Tests\.Cloud|GettingStartedAPI\.Tests'
$MemoryLane = '^FiftyOne\.IpIntelligence\.Example\.Tests\.OnPremise\.dll$'

# The assembly and the framework folder it was built for, as the log file
# names them, so one line names one build of one test project.
function Get-AssemblyLabel($Path) {
    [IO.Path]::GetFileNameWithoutExtension($Path) + " " +
        [IO.Path]::GetFileName([IO.Path]::GetDirectoryName($Path))
}

$RepoPath = [IO.Path]::Combine($pwd, $RepoName)
$ResultPath = [IO.Path]::Combine($RepoPath, "test-results", $OutputFolder, $Name)
$LogPath = [IO.Path]::Combine($RepoPath, "test-results", "logs", $OutputFolder, $Name)
New-Item -ItemType Directory -Force -Path $LogPath | Out-Null

# The same search as the shared step: any matching file in a bin folder, apart
# from the performance tests.
$assemblies = @(Get-ChildItem -Path $RepoPath -Recurse -File -Filter "*.dll" |
    Where-Object {
        $_.DirectoryName -like "*bin*" -and
        $_.Name -notlike "*performance*" -and
        $_.Name -match $Filter -and
        -not ($Exclude -and $_.Name -match $Exclude)
    } |
    Sort-Object FullName)
if ($assemblies.Count -eq 0) {
    Write-Host "No test assemblies match '$Filter'"
    exit 0
}

# The filter each assembly runs with, by its full path.
$testFilters = @{}
foreach ($assembly in $assemblies) {
    foreach ($pattern in $AssemblyFilters.Keys) {
        if ($assembly.Name -match $pattern) {
            $testFilters[$assembly.FullName] = $AssemblyFilters[$pattern]
            break
        }
    }
}

$exclusive = @()
$lanes = [ordered]@{ ports = @(); memory = @(); pool = @() }
foreach ($assembly in $assemblies) {
    if ($assembly.Name -match $ExclusivePattern) { $exclusive += $assembly.FullName }
    elseif ($assembly.Name -match $PortsLane) { $lanes.ports += $assembly.FullName }
    elseif ($assembly.Name -match $MemoryLane) { $lanes.memory += $assembly.FullName }
    else { $lanes.pool += $assembly.FullName }
}
$poolSize = [Math]::Max(1, [Environment]::ProcessorCount - 1)
# An assembly's output is printed when it finishes, so a job killed at its
# time limit says nothing about the assembly it was running. Every assembly
# is named here, and each exclusive one again as it starts.
Write-Host "Exclusive: $($exclusive.Count) assemblies, one at a time first"
foreach ($assembly in $exclusive) {
    Write-Host "  exclusive: $(Get-AssemblyLabel $assembly)"
}
foreach ($lane in $lanes.Keys) {
    Write-Host "Lane '$lane': $($lanes[$lane].Count) assemblies"
    foreach ($assembly in $lanes[$lane]) {
        Write-Host "  $($lane): $(Get-AssemblyLabel $assembly)"
    }
}
Write-Host "The pool runs $poolSize at once"

# Waits for the limit, then writes to $LimitLog what the assembly's processes
# were doing, being their processor time, their memory and the stacks of their
# threads, and ends them. No memory dump is kept. The test host is ended first,
# so that 'dotnet test' can still name the test that was running.
$endAtLimit = {
    param($Assembly, $Limit, $LimitLog)
    # An error here must never lead to ending an assembly before its limit.
    $ErrorActionPreference = 'Stop'
    Start-Sleep -Milliseconds ([TimeSpan]$Limit).TotalMilliseconds
    $ErrorActionPreference = 'Continue'
    $name = [IO.Path]::GetFileNameWithoutExtension($Assembly)
    $folder = [IO.Path]::GetDirectoryName($Assembly)
    # Get-Process gives no command line on macOS, so ps is asked there.
    function Get-CommandLines {
        if ($IsMacOS) {
            & /bin/ps -axww -o 'pid=,command=' | ForEach-Object {
                $id, $command = $_.Trim() -split ' ', 2
                [pscustomobject]@{ Id = [int]$id; Command = $command }
            }
        } else {
            Get-Process | ForEach-Object {
                [pscustomobject]@{ Id = $_.Id; Command = "$($_.CommandLine)" }
            }
        }
    }
    function Get-Running([string]$Holding = $name) {
        $ids = @(Get-CommandLines | Where-Object {
            $_.Id -ne $PID -and $_.Command.Contains($folder) -and
            $_.Command.Contains($name) -and $_.Command.Contains($Holding)
        } | ForEach-Object Id)
        if ($ids.Count -gt 0) {
            @(Get-Process -Id $ids -ErrorAction SilentlyContinue)
        }
    }
    $running = @(Get-Running)
    Add-Content $LimitLog "The assembly was still running after $Limit, so it was ended."
    foreach ($process in $running) {
        Add-Content $LimitLog ("Process {0} {1}: {2:N0}s of processor time, {3:N0} MB" -f
            $process.Id, $process.ProcessName, $process.CPU, ($process.WorkingSet64 / 1MB))
    }
    $hosts = @(Get-Running 'testhost')
    try {
        $tools = Join-Path ([IO.Path]::GetTempPath()) "dotnet-stack-$([Guid]::NewGuid())"
        # Nothing here may take longer than a few minutes, or the assembly
        # would not be ended.
        $install = Start-Process dotnet -PassThru -NoNewWindow `
            -ArgumentList 'tool', 'install', 'dotnet-stack', '--tool-path', "`"$tools`"" `
            -RedirectStandardOutput "$LimitLog.install" -RedirectStandardError "$LimitLog.errors"
        if (-not $install.WaitForExit(120000)) {
            $install.Kill($true)
            throw "dotnet-stack took longer than two minutes to install."
        }
        if (-not (Test-Path $tools)) { throw "dotnet-stack was not installed." }
        $tool = Get-ChildItem $tools -Recurse -Force -Filter 'dotnet-stack.dll' |
            Select-Object -First 1
        foreach ($process in $hosts) {
            # Run on the newest .NET there is, as the tool can be built for one
            # that isn't installed.
            $stacks = Start-Process dotnet -PassThru -NoNewWindow `
                -ArgumentList 'exec', '--roll-forward', 'LatestMajor', "`"$($tool.FullName)`"",
                    'report', '--process-id', $process.Id `
                -RedirectStandardOutput "$LimitLog.stacks" -RedirectStandardError "$LimitLog.errors"
            if (-not $stacks.WaitForExit(60000)) { $stacks.Kill($true) }
            Get-Content "$LimitLog.stacks" | Add-Content $LimitLog
        }
    } catch {
        Add-Content $LimitLog "The stacks could not be read: $($_.Exception.Message)"
    }
    Remove-Item "$LimitLog.install", "$LimitLog.stacks", "$LimitLog.errors" -ErrorAction SilentlyContinue
    $hosts | Stop-Process -Force -ErrorAction SilentlyContinue
    if ($hosts.Count -gt 0) { Start-Sleep -Seconds 60 }
    Get-Running | Stop-Process -Force -ErrorAction SilentlyContinue
}

# Runs one assembly and returns its name, exit code, time and log file. On
# macOS a test host killed within a second of starting is retried, as the
# shared step does.
$runOne = {
    param($Assembly, $Configuration, $ResultPath, $LogPath, $BlameHangTimeout, $TestFilter, $AssemblyLimit, $EndAtLimit)
    $log = [IO.Path]::Combine($LogPath, [IO.Path]::GetFileNameWithoutExtension($Assembly) + "-" +
        [IO.Path]::GetFileName([IO.Path]::GetDirectoryName($Assembly)) + ".log")
    $filterArgs = $TestFilter ? @('--filter', $TestFilter) : @()
    $attempt = 0
    do {
        $attempt++
        $limitLog = "$log.limit"
        Remove-Item $limitLog -ErrorAction SilentlyContinue
        # A runspace of its own, as a thread job would count towards the
        # lanes' limit.
        $guard = [powershell]::Create().AddScript("$EndAtLimit").AddArgument($Assembly).AddArgument($AssemblyLimit).AddArgument($limitLog)
        $guard.BeginInvoke() | Out-Null
        $sw = [Diagnostics.Stopwatch]::StartNew()
        & dotnet test $Assembly --no-build --configuration $Configuration `
            --results-directory $ResultPath @filterArgs `
            --blame-crash --blame-hang-timeout $BlameHangTimeout -l trx *> $log
        $code = $LASTEXITCODE
        $sw.Stop()
        $guard.Stop()
        $guard.Dispose()
        if (Test-Path $limitLog) {
            Get-Content $limitLog | Add-Content $log
            Remove-Item $limitLog
            if ($code -eq 0) { $code = 1 }
        }
        $retry = $IsMacOS -and $code -eq 137 -and $sw.ElapsedMilliseconds -lt 1000 -and $attempt -le 2
    } while ($retry)
    [pscustomobject]@{ Assembly = $Assembly; ExitCode = $code; Seconds = [int]$sw.Elapsed.TotalSeconds; Log = $log; TestFilter = $TestFilter }
}

$results = @()
function Write-Result($Result, $Lane) {
    $status = $Result.ExitCode -eq 0 ? "passed" : "FAILED (exit $($Result.ExitCode))"
    $only = $Result.TestFilter ? ", only $($Result.TestFilter)" : ""
    Write-Host "::group::$([IO.Path]::GetFileName($Result.Assembly)) $status in $($Result.Seconds)s ($Lane$only)"
    Get-Content $Result.Log | Write-Host
    Write-Host "::endgroup::"
}

# The time now. It is written the same way whatever the runner's culture,
# because a culture of its own would write a different separator.
function Get-UtcTime {
    [DateTime]::UtcNow.ToString(
        'HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture)
}

foreach ($assembly in $exclusive) {
    Write-Host "Starting $(Get-AssemblyLabel $assembly) at $(Get-UtcTime) UTC"
    $result = & $runOne $assembly $Configuration $ResultPath $LogPath $BlameHangTimeout $testFilters[$assembly] $AssemblyLimit $endAtLimit
    $results += $result
    Write-Result $result "exclusive"
}

# Starts a lane as a thread job and returns the job, or returns nothing when
# the lane has no assemblies.
function Start-Lane([string]$Lane) {
    $items = $lanes[$Lane]
    if ($items.Count -eq 0) { return }
    $throttle = $Lane -eq 'pool' ? $poolSize : 1
    $groups = @($items | Group-Object { [IO.Path]::GetFileName($_) } |
        ForEach-Object { , @($_.Group) })
    Start-ThreadJob -Name $Lane -ThrottleLimit 3 -ScriptBlock {
        param($Groups, $Throttle, $RunOne, $Configuration, $ResultPath, $LogPath, $BlameHangTimeout, $TestFilters, $AssemblyLimit, $EndAtLimit)
        $Groups | ForEach-Object -ThrottleLimit $Throttle -Parallel {
            $run = [scriptblock]::Create($using:RunOne)
            $filters = $using:TestFilters
            foreach ($assembly in $_) {
                & $run $assembly $using:Configuration $using:ResultPath $using:LogPath $using:BlameHangTimeout $filters[$assembly] $using:AssemblyLimit $using:EndAtLimit
            }
        }
    } -ArgumentList $groups, $throttle, $runOne.ToString(), $Configuration, $ResultPath, $LogPath, $BlameHangTimeout, $testFilters, $AssemblyLimit, $endAtLimit.ToString()
}

# Prints the output of each assembly the lane's job has finished since it was
# last asked.
function Receive-Lane($Job) {
    foreach ($result in @(Receive-Job $Job)) {
        $script:results += $result
        Write-Result $result "$($Job.Name) lane"
    }
}

function Test-Running($Job) {
    $Job -and $Job.State -in 'NotStarted', 'Running'
}

# The memory and pool lanes start now, and the ports lane once the memory
# lane has finished, or at once when the memory lane has nothing to run.
$jobs = @(foreach ($lane in 'memory', 'pool') { Start-Lane $lane })
$memoryJob = $jobs | Where-Object Name -eq 'memory'
$portsStarted = $false
while ($true) {
    foreach ($job in $jobs) { Receive-Lane $job }
    if (-not $portsStarted -and -not (Test-Running $memoryJob)) {
        $portsStarted = $true
        if ($lanes.ports.Count -gt 0) {
            # The memory lane's last output is printed first, so the log
            # shows it finished before the ports lane started.
            if ($memoryJob) { Receive-Lane $memoryJob }
            $after = $memoryJob ? 'after the memory lane' : 'with no memory lane to wait for'
            Write-Host "Starting the ports lane at $(Get-UtcTime) UTC, $after"
            $jobs += Start-Lane 'ports'
        }
        continue
    }
    if (@($jobs | Where-Object { Test-Running $_ }).Count -eq 0) {
        foreach ($job in $jobs) {
            Receive-Lane $job
            if ($job.State -eq 'Failed') { throw "The $($job.Name) lane failed: $($job.ChildJobs[0].JobStateInfo.Reason)" }
        }
        break
    }
    Start-Sleep -Seconds 2
}
$jobs | Remove-Job

Write-Host "Test assemblies, slowest first:"
$results | Sort-Object Seconds -Descending | ForEach-Object {
    Write-Host ("  {0,5}s  {1}  {2}" -f $_.Seconds, ($_.ExitCode -eq 0 ? "passed" : "FAILED"), [IO.Path]::GetFileName($_.Assembly))
}
# What the tests wrote for the build log, such as a figure a test measured,
# which a passing test's own output does not reach.
& "$PSScriptRoot/build-log-lines.ps1" -ResultPath $ResultPath | Write-Host
if ($results.Count -ne $assemblies.Count) {
    throw "Expected $($assemblies.Count) results but got $($results.Count)."
}
$failed = @($results | Where-Object { $_.ExitCode -ne 0 })
if ($failed.Count -gt 0) {
    Write-Host "::error::$($failed.Count) test assemblies failed."
    exit 1
}
exit 0
