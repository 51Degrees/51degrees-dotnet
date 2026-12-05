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

foreach ($product in $products) {
    Write-Host "Generating the $($product.DataType) accessors"
    ./tools/ci/generate-accessors.ps1 -DataType:$($product.DataType)

    Copy-Item "tools/CSharp/$($product.Interface)" "$PSScriptRoot/../$($product.Shared)/Data/"
    Copy-Item "tools/CSharp/$($product.Base)" "$PSScriptRoot/../$($product.Shared)/"
}
