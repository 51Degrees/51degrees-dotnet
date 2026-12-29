# Checks that the environment ci/setup-environment.ps1 gives a job keeps a
# damaged PowerShell start-up profile from crashing the pwsh processes the
# build and the tests start. The profile is made and damaged here, in a cache
# folder of the test's own.
Describe 'The start-up profile of the pwsh processes a job starts' -Skip:(-not $IsLinux) {
    BeforeAll {
        # The line itself is run, because the whole script changes the machine.
        $script = Get-Content "$PSScriptRoot/setup-environment.ps1"
        $script:Setting = $script | Where-Object { $_ -match '^\$env:DOTNET_MultiCoreJitMinNumCpus = ' }
        $script:Before = @{
            XDG_CACHE_HOME = $env:XDG_CACHE_HOME
            DOTNET_MultiCoreJitMinNumCpus = $env:DOTNET_MultiCoreJitMinNumCpus
        }
        $env:XDG_CACHE_HOME = "$TestDrive/cache"
        $env:DOTNET_MultiCoreJitMinNumCpus = $null

        function Start-Shell {
            $output = & pwsh -NoProfile -NonInteractive -Command "'started'" 2>&1
            [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = "$output" }
        }

        # The first start writes the profile. Each assembly name in it then
        # ends too soon, as it did in the crashes on the hosted runners.
        Start-Shell | Out-Null
        $path = "$env:XDG_CACHE_HOME/powershell/StartupProfileData-NonInteractive"
        $latin1 = [Text.Encoding]::Latin1
        $text = $latin1.GetString([IO.File]::ReadAllBytes($path))
        $text.Contains('PublicKeyToken=') | Should -BeTrue
        $script:Damaged = $latin1.GetBytes(
            $text.Replace('PublicKeyToken=', "PublicKeyT$([char]7)$([char]0)en="))
        $script:ProfilePath = $path
    }

    BeforeEach {
        [IO.File]::WriteAllBytes($ProfilePath, $Damaged)
        $env:DOTNET_MultiCoreJitMinNumCpus = $null
    }

    AfterAll {
        foreach ($name in $Before.Keys) {
            [Environment]::SetEnvironmentVariable($name, $Before[$name])
        }
    }

    It 'crashes a pwsh that reads it when it is damaged' {
        $shell = Start-Shell
        if ($shell.ExitCode -eq 0) {
            Set-ItResult -Skipped -Because 'this pwsh starts with a damaged profile'
        }
        $shell.Output | Should -Match 'The given assembly name was invalid'
    }

    It 'is not read with the environment of the job' {
        $Setting | Should -Not -BeNullOrEmpty
        Invoke-Expression $Setting
        $shell = Start-Shell
        $shell.Output | Should -BeExactly 'started'
        $shell.ExitCode | Should -Be 0
    }
}
