# The checks that .github/workflows/check-pull-request.yml runs on every pull
# request, whichever files it changes.
#
# Each nuspec has to declare the packages its projects reference.

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

. "$PSScriptRoot/packages.ps1"

Assert-NuspecDependencies -Root (Split-Path $PSScriptRoot)
