# Tests for the script of the step in .github/workflows/cloud-51did.yml that
# runs the live cloud 51Did tests, run with Pester 5 or later.
#
# The step's script is read from the workflow and run in a child PowerShell
# with dotnet replaced by a function that records each call and the keys it
# sees, so no build or test runs and no real key is needed. A child process is
# used because the script ends with exit, which would end the test run itself.

BeforeAll {
    $workflow = Join-Path $PSScriptRoot '..' '.github' 'workflows' 'cloud-51did.yml'
    $lines = @(Get-Content -LiteralPath $workflow)
    $start = $lines | Select-String -Pattern '^(\s*)run: \|\s*$' |
        Select-Object -First 1
    $indent = $start.Matches[0].Groups[1].Value.Length
    $body = foreach ($line in $lines[$start.LineNumber..($lines.Count - 1)]) {
        if ($line.Trim() -and $line -notmatch "^\s{$($indent + 1),}") { break }
        if ($line.Length -gt $indent + 2) { $line.Substring($indent + 2) } else { '' }
    }

    $script:Root = Join-Path ([IO.Path]::GetTempPath()) "cloud-51did-$([Guid]::NewGuid())"
    New-Item -ItemType Directory -Path $Root | Out-Null
    $script:Calls = Join-Path $Root 'calls.txt'
    $script:Step = Join-Path $Root 'step.ps1'
    # Each call is recorded with the value of every _51DEGREES_ name the
    # tests would see, so a test can check that no key was copied.
    $callsLiteral = "'" + ($Calls -replace "'", "''") + "'"
    # A test call also writes the results file its trx logger names, with one
    # result of the outcome in Outcome, or none when Outcome is empty.
    $outcomeLiteral = "'" + ((Join-Path $Root 'outcome.txt') -replace "'", "''") + "'"
    Set-Content -LiteralPath $Step -Value (@(
        'function dotnet {'
        '  $keys = @(Get-ChildItem env: | Where-Object Name -like "_51DEGREES_*" |'
        '    Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" })'
        "  Add-Content -LiteralPath $callsLiteral -Value ((`$args -join ' ') + ' | ' + (`$keys -join ' '))"
        '  if ($args[0] -eq "test") {'
        '    $folder = $args[[array]::IndexOf($args, "--results-directory") + 1]'
        '    $file = ($args | Where-Object { $_ -like "trx;LogFileName=*" }) -replace "^trx;LogFileName="'
        "    `$outcome = (Get-Content -Raw -LiteralPath $outcomeLiteral).Trim()"
        '    if ($outcome -ne "none") {'
        '      New-Item -ItemType Directory -Force -Path $folder | Out-Null'
        '      $result = if ($outcome) { "<UnitTestResult testName=`"Live`" outcome=`"$outcome`" />" } else { "" }'
        '      Set-Content -LiteralPath (Join-Path $folder $file) -Value "<TestRun><Results>$result</Results></TestRun>"'
        '    }'
        '  }'
        '  $global:LASTEXITCODE = 0'
        '}'
    ) + $body)
    # The outcome each test call writes: Passed, NotExecuted, empty for a run
    # with no results in its file, or none for no file at all.
    function Set-Outcome([string]$Outcome) {
        Set-Content -LiteralPath (Join-Path $script:Root 'outcome.txt') -Value $Outcome
    }

    # From the temporary folder, where the step's results folder, whose
    # runner.temp expression stays as text here, is made.
    function Invoke-Step {
        Push-Location $script:Root
        try {
            $output = & pwsh -NoProfile -NonInteractive -File $script:Step 2>&1
        } finally {
            Pop-Location
        }
        [pscustomobject]@{
            ExitCode = $LASTEXITCODE
            Output   = ($output | Out-String)
            Calls    = @(if (Test-Path -LiteralPath $script:Calls) {
                Get-Content -LiteralPath $script:Calls })
        }
    }
}

AfterAll {
    Remove-Item -LiteralPath $script:Root -Recurse -Force -ErrorAction SilentlyContinue
}

Describe 'the Cloud 51Did step' {

    BeforeEach {
        $script:Saved = @(Get-ChildItem env: |
            Where-Object { $_.Name -like '_51DEGREES_*' })
        $script:Saved | ForEach-Object { Remove-Item "Env:$($_.Name)" }
        Remove-Item -LiteralPath $script:Calls -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath (Join-Path $script:Root '${{ runner.temp }}') -Recurse -Force -ErrorAction SilentlyContinue
        Set-Outcome 'Passed'
        $env:_51DEGREES_RESOURCE_KEY_BASIC = 'resource-basic'
        $env:_51DEGREES_RESOURCE_KEY_BESPOKE = 'resource-bespoke'
        $env:_51DEGREES_RESOURCE_KEY_51DID = 'resource-51did'
        $env:_51DEGREES_LICENSE_KEY_51DID = 'license-51did'
    }

    AfterEach {
        Get-ChildItem env: | Where-Object { $_.Name -like '_51DEGREES_*' } |
            ForEach-Object { Remove-Item "Env:$($_.Name)" }
        $script:Saved | ForEach-Object { Set-Item "Env:$($_.Name)" $_.Value }
    }

    It 'runs each test project once' {
        $result = Invoke-Step

        $result.ExitCode | Should -Be 0
        $tests = @($result.Calls | Where-Object { $_ -like 'test *' })
        $tests.Count | Should -Be 2
        $tests | Where-Object { $_ -like '*FiftyOne.Did.Tests.csproj*' } |
            Should -HaveCount 1
        $tests | Where-Object { $_ -like '*FiftyOne.Did.Cloud.Tests.csproj*' } |
            Should -HaveCount 1
    }

    It 'gives the tests each key under its own name only' {
        $result = Invoke-Step

        $expected = '_51DEGREES_LICENSE_KEY_51DID=license-51did ' +
            '_51DEGREES_RESOURCE_KEY_51DID=resource-51did ' +
            '_51DEGREES_RESOURCE_KEY_BASIC=resource-basic ' +
            '_51DEGREES_RESOURCE_KEY_BESPOKE=resource-bespoke'
        $tests = @($result.Calls | Where-Object { $_ -like 'test *' })
        foreach ($call in $tests) {
            ($call -split ' \| ', 2)[1] | Should -Be $expected
        }
    }

    It 'fails naming the 51Did resource key when its license key has a value and it is empty' {
        $env:_51DEGREES_RESOURCE_KEY_51DID = ''

        $result = Invoke-Step

        $result.ExitCode | Should -Not -Be 0
        $result.Output | Should -Match '_51DEGREES_RESOURCE_KEY_51DID'
        $result.Calls | Should -BeNullOrEmpty
    }

    It 'fails when no resource key reached the job' {
        $env:_51DEGREES_RESOURCE_KEY_BASIC = ''
        $env:_51DEGREES_RESOURCE_KEY_BESPOKE = ''
        $env:_51DEGREES_RESOURCE_KEY_51DID = ''
        $env:_51DEGREES_LICENSE_KEY_51DID = ''

        $result = Invoke-Step

        $result.ExitCode | Should -Not -Be 0
        $result.Output | Should -Match '_51DEGREES_RESOURCE_KEY_BESPOKE'
        $result.Calls | Should -BeNullOrEmpty
    }

    # Every key is required, so with no 51Did keys the run fails naming
    # each, and nothing runs.
    It 'fails naming each 51Did key when both are empty' {
        $env:_51DEGREES_RESOURCE_KEY_51DID = ''
        $env:_51DEGREES_LICENSE_KEY_51DID = ''
        $result = Invoke-Step
        $result.ExitCode | Should -Not -Be 0
        $result.Output | Should -Match '::error::_51DEGREES_RESOURCE_KEY_51DID is empty or missing'
        $result.Output | Should -Match '::error::_51DEGREES_LICENSE_KEY_51DID is empty or missing'
        $result.Calls | Should -BeNullOrEmpty
    }

    It 'fails when no test passed, and shows each one that skipped' {
        Set-Outcome 'NotExecuted'
        $result = Invoke-Step
        $result.ExitCode | Should -Not -Be 0
        $result.Output | Should -Match '::warning::Live skipped'
        $result.Output | Should -Match '::error::No test in FiftyOne.Did.Tests passed'
    }

    It 'fails when a test project writes no results' {
        Set-Outcome 'none'
        $result = Invoke-Step
        $result.ExitCode | Should -Not -Be 0
        $result.Output | Should -Match '::error::FiftyOne.Did.Tests wrote no results'
    }
}
