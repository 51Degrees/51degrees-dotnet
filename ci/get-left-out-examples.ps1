# Gets the entries of unreleased-examples.json to leave out of a run against
# the published packages.
#
# The list names each example and test that needs a change to a package that
# isn't released yet. An entry is left out while the published version of its
# package is Until or older. With any later version it runs again, without a
# change here, and fails if the change isn't in it. Remove the entry once a
# later version is published.
#
# An entry has an Example, a project that isn't built, with the TestFiles that
# use it, or a Test, by its method name, with the Project it is in.
param (
    # The published versions, by package id.
    [Parameter(Mandatory)][System.Collections.IDictionary]$Versions,
    [string]$List = (Join-Path $PSScriptRoot 'unreleased-examples.json'),
    # Says each entry that is left out in the log and the job summary.
    [switch]$Report
)
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot
foreach ($entry in Get-Content -Raw -LiteralPath $List | ConvertFrom-Json) {
    $name = $entry.Example ? $entry.Example : $entry.Test
    # An example or test that moved would run again unseen, or stay out
    # unseen, so it is an error.
    $paths = $entry.Example ? @($entry.Example) + @($entry.TestFiles) : @($entry.Project)
    foreach ($path in $paths) {
        if (-not (Test-Path -LiteralPath (Join-Path $root $path) -PathType Leaf)) {
            throw "$path is in unreleased-examples.json and is not in this tree."
        }
    }
    if ($entry.Test -and -not (Get-ChildItem -Recurse -File -Filter '*.cs' `
            -LiteralPath (Split-Path (Join-Path $root $entry.Project)) |
            Select-String -List -Pattern "void $($entry.Test)\(")) {
        throw "$($entry.Test) is in unreleased-examples.json and is not in $($entry.Project)."
    }
    if (-not $Versions.Contains($entry.Package)) {
        throw "$($entry.Package) is in unreleased-examples.json and is not a published package."
    }
    $version = $Versions[$entry.Package]
    if ([version]$version -gt [version]$entry.Until) { continue }
    if ($Report) {
        $said = "$name is left out, as $($entry.Package) $version does not have $($entry.Needs)."
        Write-Host $said
        if ($env:GITHUB_STEP_SUMMARY) {
            "- $said" | Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY
        }
    }
    $entry
}
