# Builds the examples and their tests against the packages published on
# nuget.org, at the newest listed version of each, as a customer who installs
# them today gets them. Nothing is built from the package projects in this
# tree.
#
# The examples under examples/ reach the packages through FiftyOneReference
# items, which Package mode turns into package references, at the versions
# given here as global properties. The examples in the pipeline and location
# folders, and their tests, reference the package projects next to them, so
# each of those references is changed to a reference to the published
# package in this checkout only. An example that unreleased-examples.json
# lists is left out, with the test files that use it. Every other project the builds reach must then be
# an example or a test, and every FiftyOne package restored must be at the
# version nuget.org lists, or the script fails.
param (
    # The JSON file the versions are written to, by package id.
    [string]$VersionsFile = "published-versions.json",
    [string]$Configuration = "Release",
    [string]$Arch = "x64"
)
$ErrorActionPreference = "Stop"
$PSNativeCommandUseErrorActionPreference = $true

# Every warning is an error in the builds 51Degrees runs.
$env:_51DEGREES_WARNINGS_AS_ERRORS = "true"

. "$PSScriptRoot/packages.ps1"

$Root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

# The registration index lists every version with whether it is listed. An
# unlisted version is one a customer does not get, so it is left out.
$RegistrationUrl = 'https://api.nuget.org/v3/registration5-gz-semver2'

function Get-PublishedVersion([string]$Id) {
    $index = Invoke-RestMethod "$RegistrationUrl/$($Id.ToLowerInvariant())/index.json"
    $entries = foreach ($page in $index.items) {
        $items = $page.items
        if ($null -eq $items) {
            $items = (Invoke-RestMethod $page.'@id').items
        }
        $items | ForEach-Object { $_.catalogEntry }
    }
    $listed = @($entries |
        Where-Object { $_.listed -ne $false -and $_.version -notmatch '-' } |
        Sort-Object { [version]($_.version -replace '\+.*$', '') })
    if ($listed.Count -eq 0) {
        throw "nuget.org lists no released version of $Id."
    }
    return $listed[-1].version -replace '\+.*$', ''
}

function Get-RelativePath([string]$Path) {
    [IO.Path]::GetRelativePath($Root, $Path).Replace('\', '/')
}

# Whether a path is an example or a test, which are never packed, by the
# rule the root Directory.Build.props gives IsPackable.
function Test-ExampleOrTest([string]$Path) {
    $relative = "/$(Get-RelativePath $Path)"
    return $relative -match '/(Examples|examples|Tests)/' -or
        $relative -match '\.Tests?\.csproj$'
}

$versions = [ordered]@{}
$projects = @{}
foreach ($package in $PackageList) {
    $versions[$package.Name] = Get-PublishedVersion $package.Name
    $packed = $package.Project ? @($package.Project) : @($package.Projects)
    foreach ($project in $packed) {
        $full = [IO.Path]::GetFullPath((Join-Path $Root $project))
        $projects[$full] = $package
    }
}
Write-Host "The newest listed version of each package on nuget.org:"
foreach ($id in $versions.Keys) {
    Write-Host "  $id $($versions[$id])"
}
$versions | ConvertTo-Json | Set-Content -LiteralPath $VersionsFile

# The examples that need a change not yet released, and the test files that
# use them, by full path.
$leftOut = @{}
& "$PSScriptRoot/get-left-out-examples.ps1" -Versions $versions -Report |
    Where-Object { $_.Example } |
    ForEach-Object { @($_.Example) + @($_.TestFiles) } |
    ForEach-Object { $leftOut[[IO.Path]::GetFullPath((Join-Path $Root $_))] = $true }

# The example solutions, and the example test projects outside examples/,
# which run-integration-tests.ps1 finds by the same name.
$testProjects = @(Get-ChildItem $Root -Recurse -File -Filter '*.csproj' |
    Where-Object {
        $_.Name -match '^FiftyOne\..*Examples?\.Tests.*\.csproj$' -and
        (Get-RelativePath $_.FullName) -notmatch '^(examples|cxx)/'
    } |
    Sort-Object FullName)
if ($testProjects.Count -eq 0) {
    throw "No example test projects were found outside examples/."
}

# The examples of the folders those test projects are in, as some tests run
# an example from its build output rather than referencing it. The .NET
# Framework examples, which are not SDK-style projects, build only with
# msbuild on Windows, and no test here runs them.
$exampleProjects = @($testProjects |
    ForEach-Object { (Get-RelativePath $_.FullName).Split('/')[0] } |
    Sort-Object -Unique |
    ForEach-Object { Join-Path $Root $_ 'Examples' } |
    Where-Object { Test-Path -LiteralPath $_ } |
    ForEach-Object { Get-ChildItem $_ -Recurse -File -Filter '*.csproj' } |
    Where-Object { ([xml](Get-Content -Raw -LiteralPath $_.FullName)).Project.Sdk } |
    Where-Object { -not $leftOut.ContainsKey($_.FullName) } |
    Sort-Object FullName)

# Each project the test projects and examples reach, with its references to
# the package projects changed to the published packages. Any other project
# they reach must be an example or a test.
$seen = @{}
$queue = [Collections.Generic.Queue[string]]::new()
@($testProjects) + @($exampleProjects) | ForEach-Object { $queue.Enqueue($_.FullName) }
while ($queue.Count -gt 0) {
    $path = $queue.Dequeue()
    if ($seen.ContainsKey($path)) { continue }
    $seen[$path] = $true
    $xml = [xml](Get-Content -Raw -LiteralPath $path)
    $changed = $false
    foreach ($reference in @($xml.SelectNodes('//*[local-name()="ProjectReference"]'))) {
        $target = [IO.Path]::GetFullPath((Join-Path (Split-Path $path) `
            $reference.GetAttribute('Include').Replace('\', '/')))
        $package = $projects[$target]
        if ($leftOut.ContainsKey($target)) {
            [void]$reference.ParentNode.RemoveChild($reference)
            $changed = $true
        } elseif ($package) {
            $replacement = $xml.CreateElement('PackageReference', $reference.NamespaceURI)
            $replacement.SetAttribute('Include', $package.Name)
            $replacement.SetAttribute('Version', $versions[$package.Name])
            [void]$reference.ParentNode.ReplaceChild($replacement, $reference)
            $changed = $true
            Write-Host ("$(Get-RelativePath $path): $(Get-RelativePath $target) " +
                "is now $($package.Name) $($versions[$package.Name])")
        } elseif (Test-ExampleOrTest $target) {
            $queue.Enqueue($target)
        } else {
            throw ("$(Get-RelativePath $path) references $(Get-RelativePath $target), " +
                "which is in this tree and is not a published package.")
        }
    }
    $folder = (Split-Path $path) + [IO.Path]::DirectorySeparatorChar
    $files = @($leftOut.Keys | Where-Object { $_.StartsWith($folder) -and $_ -like '*.cs' })
    if ($files.Count -gt 0) {
        $group = $xml.CreateElement('ItemGroup', $xml.Project.NamespaceURI)
        foreach ($file in $files) {
            $compile = $xml.CreateElement('Compile', $xml.Project.NamespaceURI)
            $compile.SetAttribute('Remove', $file.Substring($folder.Length))
            [void]$group.AppendChild($compile)
        }
        [void]$xml.DocumentElement.AppendChild($group)
        $changed = $true
    }
    if ($changed) {
        $xml.Save($path)
    }
}

$properties = @($PackageList | ForEach-Object {
    "-p:$($_.Property)=$($versions[$_.Name])"
})
$common = @('-c', $Configuration, '-p:_51DEGREES_REFERENCES=Package') + $properties

# Each build runs even when one before it failed, so one run names every
# example that does not build against the published packages.
$builds = @(
    foreach ($examples in $ExampleSolutions) {
        if (-not (Test-BuiltFor $examples $Arch)) { continue }
        $platform = $examples.Platform ? @("-p:Platform=$Arch") : @()
        @{ Path = Join-Path $Root $examples.Path; Arguments = $platform }
    }
    foreach ($project in @($exampleProjects) + @($testProjects)) {
        @{ Path = $project.FullName; Arguments = @() }
    }
)
$problems = @()
$PSNativeCommandUseErrorActionPreference = $false
foreach ($build in $builds) {
    $name = Get-RelativePath $build.Path
    Write-Host "::group::Building $name against the published packages"
    dotnet build $build.Path @common @($build.Arguments) 2>&1 |
        Tee-Object -Variable output | Out-Host
    $code = $LASTEXITCODE
    Write-Host "::endgroup::"
    # Every warning is an error here, including in the test projects that
    # do not make their own warnings errors. Each is listed once, outside the
    # collapsed group.
    $output | ForEach-Object { "$_" } |
        Where-Object { $_ -match ': (error|warning) [A-Z]+\d+:' } |
        ForEach-Object { $_.Trim() } |
        Sort-Object -Unique |
        ForEach-Object { $problems += $_ }
    if ($code -ne 0) {
        $problems += "$name did not build against the published packages."
    }
}
$PSNativeCommandUseErrorActionPreference = $true

# What the restores resolved. A project a build reached is listed with type
# 'project', and a package with its id and version.
$restored = @{}
$assetsFiles = @(Get-ChildItem $Root -Recurse -File -Filter 'project.assets.json' |
    Where-Object { (Get-RelativePath $_.FullName) -notmatch '^cxx/' })
if ($assetsFiles.Count -eq 0) {
    $problems += 'No restore wrote a project.assets.json.'
}
foreach ($file in $assetsFiles) {
    $assets = Get-Content -Raw -LiteralPath $file.FullName | ConvertFrom-Json -AsHashtable
    $owner = $assets.project.restore.projectPath
    foreach ($key in $assets.libraries.Keys) {
        $library = $assets.libraries[$key]
        $id, $version = $key -split '/', 2
        if ($library.type -eq 'project') {
            $target = [IO.Path]::GetFullPath((Join-Path (Split-Path $owner) $library.path))
            # The packages marked Publish false in packages.json are the
            # helpers the examples build from the tree, not packages a customer
            # restores. A published package, or a project that is neither a
            # package nor an example or test, built from the tree is the problem.
            if ($projects.ContainsKey($target)) {
                if ($projects[$target].Publish -ne $false) {
                    $problems += "$(Get-RelativePath $owner) builds $(Get-RelativePath $target) from this tree."
                }
            } elseif (-not (Test-ExampleOrTest $target)) {
                $problems += "$(Get-RelativePath $owner) builds $(Get-RelativePath $target) from this tree."
            }
        } elseif ($versions.Contains($id)) {
            $restored["$id $version"] = $true
            if ($version -ne $versions[$id]) {
                $problems += ("$(Get-RelativePath $owner) restored $id $version, " +
                    "where nuget.org lists $($versions[$id]).")
            }
        }
    }
}
# A package project that was built has an obj folder, which a fresh checkout
# does not. The packages marked Publish false in packages.json are the helpers
# the examples build from the tree, not packages a customer restores, so only a
# published package built from the tree is a problem.
foreach ($project in $projects.Keys) {
    if ($projects[$project].Publish -eq $false) { continue }
    if (Test-Path -LiteralPath (Join-Path (Split-Path $project) 'obj')) {
        $problems += "$(Get-RelativePath $project) was built from this tree."
    }
}
if ($restored.Count -eq 0) {
    $problems += 'No FiftyOne package was restored from nuget.org.'
}
if ($problems) {
    foreach ($problem in $problems) {
        Write-Host "::error::$problem"
    }
    throw "The examples did not build against the published packages alone."
}
Write-Host "The FiftyOne packages the examples restored, from nuget.org only:"
$restored.Keys | Sort-Object | ForEach-Object { Write-Host "  $_" }
