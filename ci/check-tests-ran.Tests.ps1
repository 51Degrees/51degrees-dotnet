# Tests for ci/check-tests-ran.ps1, run with Pester 5 or later.

BeforeAll {
    $script:Script = Join-Path $PSScriptRoot 'check-tests-ran.ps1'

    function Write-Report([string]$Name, [int]$Total, [string]$Message) {
        Set-Content -LiteralPath (Join-Path $script:Folder $Name) -Value @(
            '<?xml version="1.0" encoding="utf-8"?>'
            '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
            '<ResultSummary outcome="Completed">'
            "<Counters total=""$Total"" passed=""$Total"" />"
            "<RunInfos><RunInfo outcome=""Warning""><Text>$Message</Text></RunInfo></RunInfos>"
            '</ResultSummary></TestRun>')
    }

    function Invoke-Check {
        $output = & pwsh -NoProfile -NonInteractive -File $script:Script -Folder $script:Folder 2>&1
        [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = ($output | Out-String) }
    }
}

Describe 'check-tests-ran.ps1' {
    BeforeEach {
        $script:Folder = Join-Path $TestDrive ([Guid]::NewGuid())
        New-Item -ItemType Directory -Path $script:Folder | Out-Null
    }

    It 'passes when every results file has tests' {
        Write-Report 'one.trx' 3
        Write-Report 'two.trx' 1
        (Invoke-Check).ExitCode | Should -Be 0
    }

    It 'fails when one has none, and gives the runner''s message' {
        Write-Report 'one.trx' 3
        Write-Report 'two.trx' 0 'No test is available in A.Tests.dll.'
        $result = Invoke-Check
        $result.ExitCode | Should -Be 1
        $result.Output | Should -Match 'two\.trx has no tests\. No test is available in A\.Tests\.dll'
        $result.Output | Should -Not -Match 'one\.trx'
    }

    It 'fails when there is no results file' {
        (Invoke-Check).ExitCode | Should -Be 1
    }
}
