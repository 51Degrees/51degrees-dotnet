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

# What a project references, as MSBuild evaluates it, for each target
# framework under its nuspec group name (net10.0 for an SDK project, net462
# for a .NET Framework one). Packages holds each referenced package with its
# version. Projects holds the full path of each project. Two kinds of
# reference are not returned. One with PrivateAssets all is used only to
# build, and one the SDK adds itself, such as the .NET Framework reference
# assemblies, is not the project's own. FiftyOne references are evaluated in
# Package mode, so each is the package a customer's project gets.
function Get-ProjectReferences {
    param ([Parameter(Mandatory)][string]$Project)
    $Project = (Resolve-Path $Project).ProviderPath
    function Invoke-Evaluation([string[]]$Properties) {
        $query = '-getProperty:TargetFrameworks', '-getProperty:TargetFrameworkVersion',
            '-getItem:PackageReference', '-getItem:ProjectReference'
        $output = dotnet msbuild -getProperty:TargetFramework $Project -nologo '-p:_51DEGREES_REFERENCES=Package' @Properties @query
        return ($output -join "`n") | ConvertFrom-Json
    }
    $properties = (Invoke-Evaluation @()).Properties
    $frameworks = @("$($properties.TargetFrameworks);$($properties.TargetFramework)".Split(
        ';', [StringSplitOptions]::RemoveEmptyEntries) | Sort-Object -Unique)
    $sdk = $frameworks.Count -gt 0
    if (-not $sdk) {
        if (-not $properties.TargetFrameworkVersion) {
            throw "$Project names no target framework"
        }
        $frameworks = @('net' + $properties.TargetFrameworkVersion.TrimStart('v').Replace('.', ''))
    }
    $folder = Split-Path $Project -Parent
    foreach ($framework in $frameworks) {
        $items = (Invoke-Evaluation ($sdk ? @("-p:TargetFramework=$framework") : @())).Items
        $packages = @{}
        foreach ($item in $items.PackageReference) {
            if ($item.PrivateAssets -ne 'all' -and $item.IsImplicitlyDefined -ne 'true') {
                $packages[$item.Identity] = $item.Version
            }
        }
        [pscustomobject]@{
            Framework = $framework
            Packages  = $packages
            Projects  = @($items.ProjectReference | ForEach-Object {
                [IO.Path]::GetFullPath((Join-Path $folder $_.Identity.Replace('\', '/')))
            })
        }
    }
}

# Every FiftyOne package with the packages it depends on, directly or
# through another, taken from packages.json.
function Get-PackageClosure {
    param ([Parameter(Mandatory)][string[]]$Names, $Packages = $PackageList)
    $closure = [Collections.Generic.HashSet[string]]::new()
    $next = [Collections.Generic.Queue[string]]::new([string[]]$Names)
    while ($next.Count -gt 0) {
        $name = $next.Dequeue()
        if ($closure.Add($name)) {
            ($Packages | Where-Object Name -eq $name).DependsOn | Where-Object { $_ } |
                ForEach-Object { $next.Enqueue($_) }
        }
    }
    return @($closure)
}

# Where each nuspec disagrees with what the projects it packs reference, for
# each framework. Problem Version is a third party dependency the nuspec
# lists at a different version from the one its projects reference.
# dotnet-outdated moves only the project files, and a package that depends on
# an older version than its assembly was built against fails to load in an
# app that uses it. Problem Undeclared is a package a project references that
# the nuspec's group does not list, so an app installing the package never
# gets it. A FiftyOne package also counts as declared when a FiftyOne package
# in the group depends on it, because the app then gets it at the version
# released with them. A third party package left out on purpose is named,
# with the reason, under the package's NotDeclared in packages.json.
function Get-NuspecDependencyDrift {
    param ([Parameter(Mandatory)][string]$Root, $Packages = $PackageList)
    $Root = (Resolve-Path $Root).ProviderPath
    $packageOfProject = @{}
    foreach ($package in $PackageList) {
        foreach ($project in @($package.Project) + @($package.Projects) | Where-Object { $_ }) {
            $packageOfProject[[IO.Path]::GetFullPath((Join-Path $Root $project))] = $package.Name
        }
    }
    foreach ($package in $Packages | Where-Object Nuspec) {
        $nuspec = [xml](Get-Content -Raw (Join-Path $Root $package.Nuspec))
        $notDeclared = @($package.NotDeclared.PSObject.Properties | ForEach-Object Name)
        foreach ($project in $package.Projects) {
            foreach ($references in Get-ProjectReferences (Join-Path $Root $project)) {
                $framework = $references.Framework
                $dependencies = @($nuspec.SelectNodes(
                    "//*[local-name()='group'][@targetFramework='$framework']/*[local-name()='dependency']"))
                $declared = @($dependencies | ForEach-Object id)
                $versions = @{}
                foreach ($id in $references.Packages.Keys | Where-Object { $_ -notlike 'FiftyOne.*' }) {
                    $versions[$id] = $references.Packages[$id]
                }
                foreach ($dependency in $dependencies) {
                    $expected = $versions[$dependency.id]
                    if ($expected -and $dependency.version -ne $expected) {
                        [pscustomobject]@{
                            Nuspec    = $package.Nuspec
                            Framework = $framework
                            Id        = $dependency.id
                            Problem   = 'Version'
                            Version   = $dependency.version
                            Expected  = $expected
                        }
                    }
                }
                $undeclared = @($versions.Keys | Where-Object { $_ -notin $declared -and $_ -notin $notDeclared })
                $own = @($references.Packages.Keys | Where-Object { $_ -like 'FiftyOne.*' }) +
                    @($references.Projects | ForEach-Object { $packageOfProject[$_] } |
                        Where-Object { $_ -and $_ -ne $package.Name })
                if ($own) {
                    $reached = Get-PackageClosure @($declared | Where-Object { $_ -like 'FiftyOne.*' }) @($PackageList)
                    $undeclared += @($own | Where-Object { $_ -notin $reached })
                }
                foreach ($id in $undeclared | Sort-Object -Unique) {
                    [pscustomobject]@{
                        Nuspec    = $package.Nuspec
                        Framework = $framework
                        Id        = $id
                        Problem   = 'Undeclared'
                        Version   = $null
                        Expected  = $versions[$id]
                    }
                }
            }
        }
    }
}

# Throws when a nuspec leaves out a package its projects reference or
# depends on another version of one, with an error annotation for each.
function Assert-NuspecDependencies {
    param ([Parameter(Mandatory)][string]$Root)
    $drift = @(Get-NuspecDependencyDrift -Root $Root)
    foreach ($record in $drift) {
        $detail = $record.Problem -eq 'Version' ?
            "depends on $($record.Id) $($record.Version), but its projects reference $($record.Expected)" :
            "does not declare $($record.Id), which its projects reference"
        Write-Host "::error title=Nuspec dependencies::$($record.Nuspec) for $($record.Framework) $detail"
    }
    if ($drift) {
        throw "$($drift.Count) nuspec dependencies do not match what the projects reference."
    }
    Write-Host "Each nuspec declares what its projects reference"
}

# Moves each dependency Get-NuspecDependencyDrift finds at another version
# to the one its projects reference. Only the version's text in the nuspec
# changes. Undeclared packages are left for a person to declare.
function Update-NuspecDependencies {
    param ([Parameter(Mandatory)][string]$Root)
    $drift = @(Get-NuspecDependencyDrift -Root $Root | Where-Object Problem -eq 'Version')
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
