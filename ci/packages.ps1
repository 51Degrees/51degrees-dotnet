# Shared by the scripts in this folder, which dot-source it. Paths are
# relative to the repository root.

# Which packages a publish releases, and at which version, is worked out by
# common-ci's steps/release-plan.ps1 from packages.json. common-ci runs these
# scripts from its own root, with this repository checked out inside it, and
# a checkout of common-ci beside this repository is found too. Only the
# publish asks for the plan, so a build or a test runs without it.
$releasePlan = @(
    (Join-Path $PSScriptRoot '..' '..'),
    (Join-Path $PSScriptRoot '..' '..' 'common-ci')) |
    ForEach-Object { Join-Path $_ 'steps' 'release-plan.ps1' } |
    Where-Object { Test-Path $_ } |
    Select-Object -First 1
if ($releasePlan) {
    . $releasePlan
}
Remove-Variable releasePlan

# Each NuGet package has its own version, continuing from the version it last
# published, and each release of it is the tag '<package>/<version>', for
# example 'FiftyOne.Pipeline.Core/4.5.131'. A publish releases a package when
# a file that counts under its folders changed since its last tag, together
# with every package that depends on one it releases, and only the patch
# number moves.
#
# packages.json lists the packages, each after the packages it depends on.
# Name, Path, ExtraPaths, DependsOn and Publish are the fields common-ci's
# release plan reads. Name is the NuGet package id and Path the folder of the
# project the package is built from. ExtraPaths holds what the package builds
# with outside that folder: the root Directory.Build.targets, its family's
# Directory.Build.props and Images, and for some packages a folder
# they compile, such as the cxx submodule of the on-premise engines. The root
# Directory.Build.props is left out, because the publish records the released
# versions there, which would otherwise count as a change to every package.
# DependsOn names the packages its projects reference. The other fields are
# this repository's:
#
#   Family    the folder of families.json the package is built in
#   Project   the project dotnet packs
#   Nuspec    for a package packed from a nuspec, the nuspec, with Projects
#             the projects whose assemblies it holds and Solution the .NET
#             Framework solution msbuild builds them with
#   Property  the MSBuild property in the root Directory.Build.props holding
#             the package's last published version, which its own projects
#             and every project referencing it read
#
# PowerShell variable names ignore case, so the list has a name no script
# that reads this file gives a variable of its own, such as the $packages
# that holds the built packages.
$PackageList = @(Get-Content -Raw "$PSScriptRoot/packages.json" | ConvertFrom-Json)

# families.json lists the folders that came from separate repositories, in
# the order they build, with what dotnet builds for each:
#
#   Path       the folder
#   Solutions  what dotnet builds for the folder, in dependency order
#   Framework  the .NET Framework solutions, which need msbuild on Windows
#   Platform   whether the solutions take a Platform (the on-premise engines).
#              The others build as Any CPU, which is all their solutions define.
#   NotOn      the architectures the folder is not built for. IP Intelligence
#              ships no x86 library, as its own repository never did.
$Families = @(Get-Content -Raw "$PSScriptRoot/families.json" | ConvertFrom-Json)

# The example solutions, built and tested but never packed.
$ExampleSolutions = @(
    @{ Path = 'examples/device-detection/FiftyOne.DeviceDetection.Examples.Core.slnf'; Framework = 'examples/device-detection/FiftyOne.DeviceDetection.Examples.sln'; Platform = $true }
    @{ Path = 'examples/ip-intelligence/FiftyOne.IpIntelligence.Examples.Core.slnf';   Framework = 'examples/ip-intelligence/FiftyOne.IpIntelligence.Examples.sln';   Platform = $true; NotOn = @('x86') }
)

# The engines with a native library, built once per platform before packing.
$NativeEngines = @(
    @{ Project = 'device-detection/Hash.Engine.OnPremise'; Library = 'FiftyOne.DeviceDetection.Hash.Engine.OnPremise.Native.dll' }
    @{ Project = 'ip-intelligence/Engine.OnPremise';        Library = 'FiftyOne.IpIntelligence.Engine.OnPremise.Native.dll' }
)

# A family tag, '<family>/<version>', marks a release that published every
# package of the family at that version. A package with no tag of its own
# continues from its family's last tag, so this tags it '<package>/<version>'
# at the family tag's commit, in this checkout only. A package whose project
# is not at that commit was not in that release, so it gets no tag and starts
# from the FirstVersion packages.json gives it.
function Add-FamilyStartTags {
    param (
        [Parameter(Mandatory)][string]$RepoPath,
        [Parameter(Mandatory)]$Packages
    )
    # A missing file is an answer here, not a failure.
    $PSNativeCommandUseErrorActionPreference = $false
    foreach ($package in $Packages) {
        if (@(Get-ReleasedVersions $RepoPath $package.Name).Count -gt 0) {
            continue
        }
        $family = @(Get-ReleasedVersions $RepoPath $package.Family)[-1]
        if ($null -eq $family) {
            continue
        }
        $familyTag = "$($package.Family)/$family"
        $project = $package.Project ?? $package.Nuspec
        & git -C $RepoPath cat-file -e "${familyTag}:$project" 2>$null
        if ($LASTEXITCODE -ne 0) {
            continue
        }
        & git -C $RepoPath tag "$($package.Name)/$family" "$familyTag^{commit}"
        if ($LASTEXITCODE -ne 0) {
            throw "Could not tag $($package.Name) at $familyTag."
        }
    }
    $global:LASTEXITCODE = 0
}

# Returns, for every package in the order of packages.json, the last published
# version, the version this publish gives it, whether it is released and why,
# with its Property and its packages.json entry. The released packages are
# common-ci's release plan, which is every package that changed since its last
# tag and every package depending on one of them, so that the dependant
# requires the new version. The others keep their last version, which the
# released packages then require. Deterministic for a commit, so every job of
# a run computes the same answer.
function Get-PackageVersions {
    param ([Parameter(Mandatory)][string]$RepoName)
    if (-not (Get-Command Get-ReleasePlan -ErrorAction SilentlyContinue)) {
        throw "common-ci's steps/release-plan.ps1 was not found, so the " +
            "release cannot be planned. Check out common-ci beside this repository."
    }
    Add-FamilyStartTags -RepoPath $RepoName -Packages $PackageList
    $plan = @(Get-ReleasePlan $RepoName $PackageList)
    $versions = [ordered]@{}
    foreach ($package in $PackageList) {
        $release = $plan | Where-Object Name -eq $package.Name
        if ($release) {
            $last = $release.Previous
            $next = $release.Version
            $reason = $release.Reason
        } else {
            $last = @(Get-ReleasedVersions $RepoName $package.Name)[-1]
            if ($null -eq $last) {
                throw "$($package.Name) has no '$($package.Name)/<version>' tag."
            }
            $next = $last
            $reason = 'unchanged, as is every package it depends on'
        }
        $versions[$package.Name] = @{
            Last = "$last"
            Next = "$next"
            Release = $null -ne $release
            Reason = $reason
            Property = $package.Property
            Package = $package
        }
    }
    return $versions
}

# The MSBuild properties that set every package's version for a build, so a
# project packs with its own version and depends on the others at theirs.
function Get-VersionProperties {
    param ([Parameter(Mandatory)]$Versions)
    return @($Versions.Values | ForEach-Object { "-p:$($_.Property)=$($_.Next)" })
}

# Whether a family's or the examples' solutions are built for an architecture.
function Test-BuiltFor {
    param ([Parameter(Mandatory)]$Item, [Parameter(Mandatory)][string]$Arch)
    return -not ($Item.NotOn -and ($Item.NotOn -contains $Arch))
}

# The msbuild platform of a solution: the job's architecture for the engine
# solutions, Any CPU for the rest.
function Get-SolutionPlatform {
    param ([Parameter(Mandatory)]$Item, [Parameter(Mandatory)][string]$Arch)
    return $Item.Platform ? $Arch : "Any CPU"
}

# The package projects of the given solutions and solution filters, as paths
# relative to the repository root. Tests, examples, tools and performance
# tests are left out, as they are never packed.
function Get-PackableProjects {
    param ([Parameter(Mandatory)][string[]]$Solutions)
    $projects = foreach ($solution in $Solutions) {
        $folder = Split-Path $solution -Parent
        if ($solution -like '*.slnf') {
            $filter = Get-Content $solution -Raw | ConvertFrom-Json
            $base = Join-Path $folder (Split-Path $filter.solution.path -Parent)
            $filter.solution.projects | ForEach-Object { Join-Path $base $_ }
        } else {
            Select-String -Path $solution -Pattern '^Project\("[^"]+"\)\s*=\s*"[^"]+",\s*"([^"]+\.csproj)"' |
                ForEach-Object { Join-Path $folder $_.Matches[0].Groups[1].Value }
        }
    }
    $projects |
        ForEach-Object { $_.Replace('\', '/') } |
        Where-Object { "/$_" -notmatch '/(Tests|Examples|examples|Tools|performance-tests)/' -and $_ -notmatch '\.Tests?\.csproj$' } |
        Sort-Object -Unique
}

# The target frameworks of a project as a nuspec group names them, net10.0
# for an SDK project and net462 for a .NET Framework one.
function Get-ProjectFrameworks {
    param ([Parameter(Mandatory)][xml]$Xml)
    $sdk = @($Xml.SelectNodes("//*[local-name()='TargetFramework' or local-name()='TargetFrameworks']"))
    if ($sdk.Count -gt 0) {
        return @($sdk | ForEach-Object { $_.InnerText.Split(';', [StringSplitOptions]::RemoveEmptyEntries) } | Sort-Object -Unique)
    }
    return @($Xml.SelectNodes("//*[local-name()='TargetFrameworkVersion']") |
        ForEach-Object { 'net' + $_.InnerText.TrimStart('v').Replace('.', '') })
}

# The version of each third party package a project references, by name,
# whether the version is an attribute or a child element. A version taken
# from a property is left out, as only MSBuild can say what it is.
function Get-PackageReferenceVersions {
    param ([Parameter(Mandatory)][xml]$Xml)
    $versions = @{}
    foreach ($item in $Xml.SelectNodes("//*[local-name()='PackageReference']")) {
        $version = $item.GetAttribute('Version')
        if (-not $version) {
            $version = @($item.SelectNodes("*[local-name()='Version']"))[0].InnerText
        }
        if ($item.Include -and $item.Include -notlike 'FiftyOne.*' -and $version -and $version -notlike '*$(*') {
            $versions[$item.Include] = $version
        }
    }
    return $versions
}

# Each third party dependency a nuspec lists at a version other than the one
# its projects reference for that framework. dotnet-outdated moves only the
# project files, and a package that depends on an older version than its
# assembly was built against fails to load in an app that uses it.
function Get-NuspecDependencyDrift {
    param ([Parameter(Mandatory)][string]$Root)
    foreach ($package in $PackageList | Where-Object Nuspec) {
        $nuspec = [xml](Get-Content -Raw (Join-Path $Root $package.Nuspec))
        foreach ($project in $package.Projects) {
            $xml = [xml](Get-Content -Raw (Join-Path $Root $project))
            $versions = Get-PackageReferenceVersions $xml
            foreach ($framework in Get-ProjectFrameworks $xml) {
                $dependencies = $nuspec.SelectNodes(
                    "//*[local-name()='group'][@targetFramework='$framework']/*[local-name()='dependency']")
                foreach ($dependency in $dependencies) {
                    $expected = $versions[$dependency.id]
                    if ($expected -and $dependency.version -ne $expected) {
                        [pscustomobject]@{
                            Nuspec    = $package.Nuspec
                            Framework = $framework
                            Id        = $dependency.id
                            Version   = $dependency.version
                            Expected  = $expected
                        }
                    }
                }
            }
        }
    }
}

# Moves each dependency Get-NuspecDependencyDrift finds to the version its
# projects reference, changing only that version's text in the nuspec.
function Update-NuspecDependencies {
    param ([Parameter(Mandatory)][string]$Root)
    $drift = @(Get-NuspecDependencyDrift -Root $Root)
    foreach ($nuspec in $drift | Group-Object Nuspec) {
        $path = Join-Path $Root $nuspec.Name
        $text = [IO.File]::ReadAllText($path)
        foreach ($change in $nuspec.Group) {
            $group = "(?s)(<group targetFramework=""$([regex]::Escape($change.Framework))"">.*?)(</group>)"
            $text = [regex]::Replace($text, $group, {
                param($match)
                $dependency = "(<dependency id=""$([regex]::Escape($change.Id))"" version="")[^""]*("")"
                [regex]::Replace($match.Groups[1].Value, $dependency, "`${1}$($change.Expected)`${2}") + $match.Groups[2].Value
            })
        }
        [IO.File]::WriteAllText($path, $text)
    }
    return $drift
}
