# Tests for ci/start-chrome-once.ps1, run with Pester 5 or later.
#
# Each test names a stand-in for Chrome in CHROME_BIN and a stand-in for the
# Chrome driver in CHROMEWEBDRIVER, which the script reads before it looks
# anywhere else, and reads what the script prints. No stand-in driver answers,
# so the driver session the script then runs is never ready.

BeforeAll {
    $script:Script = Join-Path $PSScriptRoot 'start-chrome-once.ps1'
    $script:Root = Join-Path ([IO.Path]::GetTempPath()) "start-chrome-once-$([Guid]::NewGuid())"
    New-Item -ItemType Directory -Path $Root | Out-Null
    $script:SavedChrome = $env:CHROME_BIN
    $script:SavedDriver = $env:CHROMEWEBDRIVER

    # A program that does what its body says, whatever arguments it is given.
    function New-Program {
        param($Name, $WindowsBody, $ShellBody)
        if ($IsWindows) {
            $path = Join-Path $Root "$Name.cmd"
            Set-Content -LiteralPath $path -Value "@echo off`r`n$WindowsBody"
        } else {
            $path = Join-Path $Root $Name
            Set-Content -LiteralPath $path -Value "#!/bin/sh`n$ShellBody"
            chmod +x $path
        }
        return $path
    }

    $script:Driver = New-Program 'driver' 'exit /b 0' 'exit 0'

    # Everything the script prints, as one string.
    function Get-Printed {
        param($Chrome, $LimitSeconds = 30, $DriverPath = $Driver)
        $env:CHROME_BIN = $Chrome
        $env:CHROMEWEBDRIVER = $DriverPath
        return (& $Script -LimitSeconds $LimitSeconds *>&1 | Out-String)
    }
}

AfterAll {
    $env:CHROME_BIN = $SavedChrome
    $env:CHROMEWEBDRIVER = $SavedDriver
    Remove-Item -Recurse -Force -LiteralPath $Root -ErrorAction SilentlyContinue
}

Describe 'start-chrome-once' {
    It 'says how long a Chrome that starts took' {
        $chrome = New-Program 'starts' 'exit /b 0' 'exit 0'

        $printed = Get-Printed $chrome

        $printed | Should -Match ([regex]::Escape("Started Chrome $chrome once before the browser tests in "))
        $printed | Should -Not -Match ([regex]::Escape("Chrome $chrome exited"))
    }

    It 'warns of a Chrome that exits with an error, with its code' {
        $chrome = New-Program 'fails' 'exit /b 3' 'exit 3'

        $printed = Get-Printed $chrome

        $printed | Should -Match ([regex]::Escape("::warning title=Chrome did not start::Chrome $chrome exited with code 3 after "))
        $printed | Should -Not -Match ([regex]::Escape("Started Chrome $chrome"))
    }

    It 'stops a Chrome that does not finish within the limit and warns' {
        $chrome = New-Program 'stalls' 'ping -n 60 127.0.0.1 >nul' 'sleep 60'

        $watch = [Diagnostics.Stopwatch]::StartNew()
        $printed = Get-Printed $chrome -LimitSeconds 2

        $printed | Should -Match ([regex]::Escape("::warning title=Chrome slow to start::Chrome $chrome did not finish its first start within 2 s, so it was stopped."))
        $watch.Elapsed.TotalSeconds | Should -BeLessThan 30
    }

    It 'warns when the driver is not ready for a session' {
        $chrome = New-Program 'starts-for-driver' 'exit /b 0' 'exit 0'

        $printed = Get-Printed $chrome

        $printed | Should -Match ([regex]::Escape("::warning title=Chrome driver not ready::The Chrome driver $Driver was not ready after "))
        $printed | Should -Not -Match ([regex]::Escape("Ran one Chrome driver session"))
    }

    It 'starts the driver again on another port when its port is taken' {
        $chrome = New-Program 'starts-for-taken' 'exit /b 0' 'exit 0'
        $starts = Join-Path $Root 'taken-starts.txt'
        $taken = New-Program 'driver-port-taken' `
            "echo %* >> `"$starts`"`r`necho bind() failed: Address already in use`r`nexit /b 1" `
            "echo `"`$@`" >> '$starts'`necho 'bind() failed: Address already in use'`nexit 1"

        $printed = Get-Printed $chrome -DriverPath $taken

        # The script also runs the driver once with --version.
        $ports = @(Get-Content -LiteralPath $starts | Where-Object { $_ -match '--port=' })
        $ports.Count | Should -Be 5
        @($ports | Sort-Object -Unique).Count | Should -BeGreaterThan 1
        $printed | Should -Match ([regex]::Escape("::warning title=Chrome driver not ready::"))
    }

    It 'starts the driver once when it exits for another reason' {
        $chrome = New-Program 'starts-for-other' 'exit /b 0' 'exit 0'
        $starts = Join-Path $Root 'other-starts.txt'
        $other = New-Program 'driver-other-failure' `
            "echo %* >> `"$starts`"`r`nexit /b 1" `
            "echo `"`$@`" >> '$starts'`nexit 1"

        Get-Printed $chrome -DriverPath $other | Out-Null

        @(Get-Content -LiteralPath $starts | Where-Object { $_ -match '--port=' }).Count | Should -Be 1
    }

    # A program can end while one it started still holds its output, as Chrome
    # does. The script runs in its own PowerShell here, because a late write
    # used to end the whole process rather than fail inside it.
    It 'carries on when something Chrome started writes after Chrome ends' {
        $chrome = New-Program 'writes-late' `
            'start /b cmd /c "ping -n 2 127.0.0.1 >nul & echo late & echo late 1>&2"' `
            "( i=0; while [ `$i -lt 30 ]; do sleep 0.1; echo late; echo late >&2; i=`$((i+1)); done ) &`nexit 0"
        $slow = New-Program 'driver-slow' 'ping -n 5 127.0.0.1 >nul' 'sleep 4'
        $env:CHROME_BIN = $chrome
        $env:CHROMEWEBDRIVER = $slow

        $printed = & (Get-Process -Id $PID).Path -NoProfile -File $Script -LimitSeconds 30 2>&1 | Out-String

        $LASTEXITCODE | Should -Be 0 -Because $printed
        $printed | Should -Match ([regex]::Escape("Started Chrome $chrome once before the browser tests in "))
        $printed | Should -Match ([regex]::Escape("::warning title=Chrome driver not ready::"))
    }

    It 'carries on when something the driver started writes after the driver ends' {
        $chrome = New-Program 'starts-for-late-driver' 'exit /b 0' 'exit 0'
        # It leaves nothing behind when asked for its version, so only the
        # session's start is tested. Its port is always taken, so the script
        # starts it five times and is still running when the first ones' late
        # writes come.
        $late = New-Program 'driver-writes-late' `
            "if `"%~1`"==`"--version`" exit /b 0`r`nstart /b cmd /c `"ping -n 2 127.0.0.1 >nul & echo late & echo late 1>&2`"`r`necho Address already in use`r`nping -n 2 127.0.0.1 >nul`r`nexit /b 1" `
            "[ `"`$1`" = --version ] && exit 0`necho 'Address already in use'`n( i=0; while [ `$i -lt 30 ]; do sleep 0.1; echo late; echo late >&2; i=`$((i+1)); done ) &`nsleep 0.5`nexit 1"
        $env:CHROME_BIN = $chrome
        $env:CHROMEWEBDRIVER = $late

        $printed = & (Get-Process -Id $PID).Path -NoProfile -File $Script -LimitSeconds 30 2>&1 | Out-String

        $LASTEXITCODE | Should -Be 0 -Because $printed
        $printed | Should -Match ([regex]::Escape("::warning title=Chrome driver not ready::"))
    }

    It 'warns of a Chrome that cannot be run, and carries on to the driver' -Skip:$IsWindows {
        $chrome = Join-Path $Root 'not-a-program'
        Set-Content -LiteralPath $chrome -Value 'not a program'

        $printed = Get-Printed $chrome

        $printed | Should -Match ([regex]::Escape("::warning title=Chrome did not start::Chrome $chrome exited with code 126 after "))
        $printed | Should -Match ([regex]::Escape("::warning title=Chrome driver not ready::"))
    }
}
