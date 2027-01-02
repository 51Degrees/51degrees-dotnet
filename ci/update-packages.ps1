param (
    [Parameter(Mandatory)][string]$RepoName
)
$ErrorActionPreference = "Stop"

. "$PSScriptRoot/packages.ps1"

# Updates the third party packages one solution at a time. Passing a solution
# rather than the repository root keeps dotnet-outdated away from the projects
# in submodules.
#
# The packages built here are left out by name. In the default Package mode
# the root Directory.Build.targets turns each FiftyOneReference item into a
# PackageReference, which dotnet-outdated finds but cannot change, because the
# item is in an imported file. Their versions are the package versions in the
# root Directory.Build.props, which publish-package.ps1 records.
# dotnet-outdated's --exclude leaves out every package whose name contains the
# text anywhere, ignoring case.
$OwnPackageNameText = 'FiftyOne.'
# JsonSchema.Net is held below 7.3, because later versions need a later
# System.Text.Json than 8 on .NET Framework, so it is moved by hand.
$HeldPackageNameText = 'JsonSchema.Net'
$solutions = @($Families | ForEach-Object { $_.Solutions + $_.Framework }) + ($ExampleSolutions | ForEach-Object { $_.Framework })
foreach ($solution in $solutions | Where-Object { $_ } | Sort-Object -Unique) {
    ./dotnet/outdated.ps1 -RepoName:$RepoName -Target $solution -ExtraArgs '--exclude', $OwnPackageNameText, '--exclude', $HeldPackageNameText
}

# dotnet-outdated moves only the project files, so each nuspec's third party
# dependencies are then moved to the versions its projects now reference.
foreach ($change in Update-NuspecDependencies -Root ([IO.Path]::Combine($pwd, $RepoName))) {
    Write-Output "$($change.Nuspec) $($change.Framework): $($change.Id) $($change.Version) -> $($change.Expected)"
}
