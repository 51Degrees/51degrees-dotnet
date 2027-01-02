# Tests for ci/generate-accessors.ps1, run with Pester 5 or later.
#
# Each test copies the script into a folder of its own, laid out as this
# repository is, with a tools repository whose generator does nothing and
# whose interfaces are written as the real one writes them.

BeforeAll {
    $script:Repo = Resolve-Path (Join-Path $PSScriptRoot '..')

    # The script's remarks, taken from the interface this repository keeps,
    # so a test fails if the two differ.
    $script:Remarks = [regex]::Match(
        ((Get-Content -LiteralPath (Join-Path $Repo 'device-detection/Shared/Data/IDeviceData.cs') -Raw) -replace "`r`n", "`n"),
        "\t/// <remarks>`n(\t/// .*`n)*?\t/// </remarks>`n").Value

    # Lays out a folder as the repository and the tools repository are, with
    # the interfaces the tools repository writes, and returns the folder the
    # script runs in.
    function New-Layout {
        param($Interface = $null)
        $root = Join-Path ([IO.Path]::GetTempPath()) "generate-accessors-$([Guid]::NewGuid())"
        foreach ($folder in 'ci', 'device-detection/Shared/Data', 'ip-intelligence/Shared/Data', 'work/tools/ci', 'work/tools/CSharp') {
            New-Item -ItemType Directory -Force -Path (Join-Path $root $folder) | Out-Null
        }
        Copy-Item (Join-Path $PSScriptRoot 'generate-accessors.ps1') (Join-Path $root 'ci')
        Set-Content -LiteralPath (Join-Path $root 'work/tools/ci/generate-accessors.ps1') -Value 'param($DataType)'
        foreach ($name in 'IDeviceData', 'IIpIntelligenceData') {
            $text = $Interface ?? "namespace Sample`n{`n`t/// <summary>`n`t/// A sample.`n`t/// </summary>`n`tpublic interface $name : IAspectData`n`t{`n`t}`n}`n"
            Set-Content -LiteralPath (Join-Path $root "work/tools/CSharp/$name.cs") -Value $text -NoNewline
        }
        foreach ($name in 'DeviceDataBase', 'IpIntelligenceDataBase') {
            Set-Content -LiteralPath (Join-Path $root "work/tools/CSharp/$name.cs") -Value '' -NoNewline
        }
        return $root
    }

    function Invoke-Script {
        param([string]$Root)
        Push-Location (Join-Path $Root 'work')
        try {
            & (Join-Path $Root 'ci/generate-accessors.ps1') -RepoName 'tools' | Out-Null
        }
        finally {
            Pop-Location
        }
    }
}

Describe 'generate-accessors.ps1' {
    It 'finds the remarks in the interface this repository keeps' {
        $Remarks | Should -Not -BeNullOrEmpty
    }

    It 'adds the remarks after the summary of <Path>' -ForEach @(
        @{ Path = 'device-detection/Shared/Data/IDeviceData.cs'; Name = 'IDeviceData' }
        @{ Path = 'ip-intelligence/Shared/Data/IIpIntelligenceData.cs'; Name = 'IIpIntelligenceData' }
    ) {
        $root = New-Layout
        try {
            Invoke-Script -Root $root
            $text = Get-Content -LiteralPath (Join-Path $root $Path) -Raw
            $text | Should -BeExactly "namespace Sample`n{`n`t/// <summary>`n`t/// A sample.`n`t/// </summary>`n$Remarks`tpublic interface $Name : IAspectData`n`t{`n`t}`n}`n"
        }
        finally {
            Remove-Item -Recurse -Force $root
        }
    }

    It 'keeps the line ends of an interface written with carriage returns' {
        $root = New-Layout -Interface "namespace Sample`r`n{`r`n`t/// <summary>`r`n`t/// A sample.`r`n`t/// </summary>`r`n`tpublic interface IDeviceData : IAspectData`r`n`t{`r`n`t}`r`n}`r`n"
        try {
            Invoke-Script -Root $root
            $text = Get-Content -LiteralPath (Join-Path $root 'device-detection/Shared/Data/IDeviceData.cs') -Raw
            $text | Should -BeExactly "namespace Sample`r`n{`r`n`t/// <summary>`r`n`t/// A sample.`r`n`t/// </summary>`r`n$($Remarks -replace "`n", "`r`n")`tpublic interface IDeviceData : IAspectData`r`n`t{`r`n`t}`r`n}`r`n"
        }
        finally {
            Remove-Item -Recurse -Force $root
        }
    }

    It 'stops, and changes no file here, when an interface already has remarks' {
        $root = New-Layout -Interface "namespace Sample`n{`n`t/// <summary>`n`t/// A sample.`n`t/// </summary>`n$Remarks`tpublic interface IDeviceData : IAspectData`n`t{`n`t}`n}`n"
        try {
            { Invoke-Script -Root $root } | Should -Throw '*already has remarks*'
            Join-Path $root 'device-detection/Shared/Data/IDeviceData.cs' | Should -Not -Exist
        }
        finally {
            Remove-Item -Recurse -Force $root
        }
    }

    It 'stops when an interface has no summary just before it' {
        $root = New-Layout -Interface "namespace Sample`n{`n`tpublic interface IDeviceData : IAspectData`n`t{`n`t}`n}`n"
        try {
            { Invoke-Script -Root $root } | Should -Throw '*no summary just before its interface*'
        }
        finally {
            Remove-Item -Recurse -Force $root
        }
    }
}
