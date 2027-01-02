param (
    # The data file change workflow passes the tools repository here, as the
    # generator runs there. This repository is found from this script instead.
    [Parameter(Mandatory)][string]$RepoName,
    # The workflow passes one data type, but this repository holds both
    # products. The accessors of both are generated in the one run, so they
    # arrive in one pull request rather than two runs pushing to the same
    # branch. Accepted so the workflow can still pass it.
    [string]$DataType
)
$ErrorActionPreference = "Stop"

# Regenerates the property accessors of both products from the data file
# metadata, with the shared tools repository, when a data file changes.
$products = @(
    @{ DataType = "HashV41"; Interface = "IDeviceData.cs"; Base = "DeviceDataBase.cs"; Shared = "device-detection/Shared" }
    @{ DataType = "IpIntelligence"; Interface = "IIpIntelligenceData.cs"; Base = "IpIntelligenceDataBase.cs"; Shared = "ip-intelligence/Shared" }
)

# The tools repository writes each interface with a summary and no remarks,
# so the remarks are added here, after its summary, with the line ends the
# file already has.
$remarks = @(
    "`t/// <remarks>"
    "`t/// Where an on-premise engine provides the data, the values are"
    "`t/// read from native results when they are asked for, so an instance is not"
    "`t/// safe to use from several threads at once, and it takes no lock. The caller"
    "`t/// is responsible for thread-safe access."
    "`t/// </remarks>"
)

function Add-Remarks {
    param([Parameter(Mandatory)][string]$Path)
    $bytes = [IO.File]::ReadAllBytes($Path)
    $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    $text = [IO.File]::ReadAllText($Path)
    if ($text -match "\t/// <remarks>\r?\n(\t/// .*\r?\n)*?\t/// </remarks>\r?\n\tpublic interface ") {
        throw "$Path already has remarks before its interface, so none are added."
    }
    $found = [regex]::Match($text, "\t/// </summary>(\r?\n)\tpublic interface ")
    if (-not $found.Success) {
        throw "$Path has no summary just before its interface, so its remarks have no place."
    }
    $newLine = $found.Groups[1].Value
    $at = $found.Groups[1].Index + $newLine.Length
    $text = $text.Insert($at, ($remarks -join $newLine) + $newLine)
    [IO.File]::WriteAllText($Path, $text, [Text.UTF8Encoding]::new($bom))
}

foreach ($product in $products) {
    Write-Host "Generating the $($product.DataType) accessors"
    ./tools/ci/generate-accessors.ps1 -DataType:$($product.DataType)

    # The remarks go in before either file is copied, so a file that can't
    # take them leaves this repository's files as they were.
    Add-Remarks -Path (Join-Path $PWD "tools/CSharp/$($product.Interface)")
    Copy-Item "tools/CSharp/$($product.Interface)" "$PSScriptRoot/../$($product.Shared)/Data/"
    Copy-Item "tools/CSharp/$($product.Base)" "$PSScriptRoot/../$($product.Shared)/"
}
