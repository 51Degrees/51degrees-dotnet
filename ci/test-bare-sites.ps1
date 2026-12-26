param (
    # The location install-package.ps1 uses for the packages about to be
    # published.
    [string]$PackageFolder = "$pwd/package",
    # The job's build, as build-project.ps1 had it. When there is no package
    # to test, as on a pull request, or a nightly or publish that builds no
    # FiftyOne.Pipeline.Web package, the package is packed from the branch on
    # the Windows x64 msbuild job, building its two assemblies first.
    [string]$Configuration = "Release",
    [string]$Arch = "x64",
    [string]$BuildMethod = "dotnet",
    # For a package built without the private key, whose assemblies are then
    # public signed. They fail the strong name check ASP.NET makes on each
    # assembly it shadow copies, so the sites run without shadow copies. A
    # package packed from the branch without the key gets this anyway.
    [switch]$NoShadowCopy
)
$ErrorActionPreference = "Stop"
$PSNativeCommandUseErrorActionPreference = $true

# Every warning is an error in the builds 51Degrees runs. Each CI script
# that builds sets this until the shared workflows set it in every job.
$env:_51DEGREES_WARNINGS_AS_ERRORS = "true"

# A customer installs FiftyOne.Pipeline.Web into a .NET Framework site and
# adds nothing else. This script does the same, once by PackageReference and
# once by packages.config. It hosts each site in the ASP.NET runtime and
# fails unless the site answers an ordinary page and the 51Degrees
# JavaScript. The package is the one about to be published, or on a pull
# request, or a nightly or publish that builds no FiftyOne.Pipeline.Web
# package, the one packed from the branch. The runtime runs ASP.NET's classic
# pipeline, where the module the package registers runs as it would under IIS
# in classic mode. IIS's integrated pipeline is not tested here, and so
# neither is the system.webServer section the package's Web.config transform
# adds. The example sites and the test projects bring their own
# configuration, references and binding redirects, so they can't show the
# package working without them. These sites have only what the package
# brings. That is its own App_Data/51Degrees.json and, for packages.config,
# the binding redirects NuGet in Visual Studio would write, written here the
# same way. Assemblies that fail to load are printed for information. Only
# the two answers decide the result.

if (-not $IsWindows) {
    Write-Host "The .NET Framework sites are tested on Windows only"
    return
}
. "$PSScriptRoot/packages.ps1"
. "$PSScriptRoot/bare-sites.ps1"

# Packs FiftyOne.Pipeline.Web and its FiftyOne dependencies from the branch
# into a folder, the way build-package.ps1 packs them. The nuspec takes the
# net10.0 assembly from pipeline/Web's build folder and the .NET Framework
# one from pipeline/Web.Framework's. A Test job that downloads the Build
# job's packages has neither, so both are built here first, the net10.0 one
# with dotnet and the .NET Framework one with msbuild.
function New-BranchPackages([string]$Root, [string]$Output, [string]$Configuration, [string]$Nuget) {
    $properties = Get-BranchVersionProperties
    $names = Get-PackageClosure @('FiftyOne.Pipeline.Web')
    foreach ($package in $PackageList | Where-Object { $_.Name -in $names -and -not $_.Nuspec }) {
        Write-Host "::group::Packing $($package.Name) $BranchVersion from the branch"
        # Platform is named, as build-package.ps1 does, so a project two of
        # these packages share is built once.
        dotnet pack (Join-Path $Root $package.Project) -c $Configuration -o $Output `
            -p:Platform=AnyCPU -p:_51DEGREES_REFERENCES=Project -p:_51DEGREES_BUILT_ON_CI=true `
            @($properties | ForEach-Object { "-p:$_" })
        Write-Host "::endgroup::"
    }
    $web = $PackageList | Where-Object Name -eq 'FiftyOne.Pipeline.Web'
    # Each build's exit code is checked below, so a failure stops with its
    # own message rather than PowerShell's, as Test-Site does.
    $PSNativeCommandUseErrorActionPreference = $false
    $project = $web.Projects | Where-Object { $_ -like 'pipeline/Web/*' }
    Write-Host "::group::Building $project for net10.0"
    # Platform is named, as build-package.ps1 does, so a project the two
    # builds share is built once.
    dotnet build (Join-Path $Root $project) -c $Configuration -f net10.0 -p:Platform=AnyCPU `
        -p:_51DEGREES_REFERENCES=Project -p:_51DEGREES_BUILT_ON_CI=true `
        @($properties | ForEach-Object { "-p:$_" })
    Write-Host "::endgroup::"
    if ($LASTEXITCODE -ne 0) {
        throw "$project did not build for net10.0, so FiftyOne.Pipeline.Web can't be packed"
    }
    $framework = $web.Projects | Where-Object { $_ -like 'pipeline/Web.Framework/*' }
    Write-Host "::group::Building $framework with msbuild"
    msbuild (Join-Path $Root $framework) -t:build -restore -verbosity:minimal `
        "-p:Configuration=$Configuration" -p:Platform=AnyCPU -p:_51DEGREES_REFERENCES=Project -p:_51DEGREES_BUILT_ON_CI=true `
        @($properties | ForEach-Object { "-p:$_" })
    Write-Host "::endgroup::"
    if ($LASTEXITCODE -ne 0) {
        throw "$framework did not build, so FiftyOne.Pipeline.Web can't be packed"
    }
    $PSNativeCommandUseErrorActionPreference = $true
    & $Nuget pack (Join-Path $Root $web.Nuspec) -NonInteractive -OutputDirectory $Output `
        -Properties ((@("config=$Configuration") + $properties) -join ';') -Version $BranchVersion
}

$package = Get-ChildItem $PackageFolder -Filter 'FiftyOne.Pipeline.Web.*.nupkg' -ErrorAction SilentlyContinue |
    Where-Object Name -match '^FiftyOne\.Pipeline\.Web\.\d+\.\d+\.\d+' |
    Select-Object -First 1
if (-not $package -and ($BuildMethod -ne 'msbuild' -or $Arch -ne 'x64')) {
    Write-Host "No FiftyOne.Pipeline.Web package was built. The Windows x64 msbuild job packs one from the branch."
    return
}

$work = Join-Path $pwd 'bare-sites'
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $work | Out-Null

$nuget = (Get-Command nuget -ErrorAction SilentlyContinue).Source
if (-not $nuget) {
    $nuget = "$work/nuget.exe"
    Invoke-WebRequest 'https://dist.nuget.org/win-x86-commandline/v6.11.1/nuget.exe' -OutFile $nuget
}

if (-not $package) {
    $root = (Resolve-Path "$PSScriptRoot/..").ProviderPath
    New-BranchPackages -Root $root -Output "$work/branch" -Configuration $Configuration -Nuget $nuget
    $package = Get-Item "$work/branch/FiftyOne.Pipeline.Web.$BranchVersion.nupkg"
    if (-not (Test-Path "$root/51Degrees.snk")) {
        $NoShadowCopy = $true
    }
}
$version = [regex]::Match($package.Name, '^FiftyOne\.Pipeline\.Web\.(.+)\.nupkg$').Groups[1].Value
Write-Host "Installing FiftyOne.Pipeline.Web $version into bare .NET Framework sites"

# Restores look for the package under test first, then nuget.org, and keep
# their downloads out of the runner's own cache.
Set-Content "$work/nuget.config" @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <config>
    <add key="globalPackagesFolder" value="$work/restored" />
  </config>
  <packageSources>
    <clear />
    <add key="under-test" value="$($package.DirectoryName)" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
"@

Copy-Item "$PSScriptRoot/bare-site" "$work/host-source" -Recurse
dotnet build "$work/host-source/BareSiteHost.csproj" -c Release -o "$work/host"

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($package.FullName, "$work/package")
$content = "$work/package/content/net462"

# A bare site. It has a Web.config that names the framework, an ordinary
# page and the configuration the package installs.
function New-Site([string]$Name, [string[]]$Sections) {
    $site = [IO.Path]::GetFullPath("$work/$Name")
    $temp = [IO.Path]::GetFullPath("$work/temp/$Name")
    New-Item -ItemType Directory -Path "$site/bin", "$site/App_Data", $temp | Out-Null
    Copy-Item "$content/App_Data/51Degrees.json" "$site/App_Data/"
    Set-Content "$site/hello.html" "<html><body>hello</body></html>"
    Set-Content "$site/Web.config" (Get-SiteWebConfig $temp $Sections $NoShadowCopy)
    return $site
}

# Hosts the site, asks it for both pages and returns what was wrong.
function Test-Site([string]$Site, [string]$Label) {
    Write-Host "::group::$Label"
    Copy-Item "$work/host/BareSiteHost.exe" "$Site/bin/"
    $PSNativeCommandUseErrorActionPreference = $false
    $lines = @(& "$Site/bin/BareSiteHost.exe" $Site 'hello.html' '51Degrees.core.js' 2>&1 |
        ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    $lines | ForEach-Object { Write-Host $_ }
    Write-Host "::endgroup::"
    Get-SiteFailures $lines $code $Label
}

$failures = @()

# PackageReference, in a project that references only the package.
$project = "$work/package-reference-project"
New-Item -ItemType Directory -Path $project | Out-Null
Set-Content "$project/Site.csproj" (Get-PackageReferenceProject $version)
dotnet build "$project/Site.csproj" -c Release -o "$project/out"
$site = New-Site 'package-reference' @()
Copy-Item "$project/out/*.dll" "$site/bin/" -Exclude 'Site.dll'
$failures += Test-Site $site "FiftyOne.Pipeline.Web $version by PackageReference"

# packages.config, as NuGet in Visual Studio installs it (the lowest versions
# the dependencies allow, each package's assemblies for the framework, the
# package's content and Web.config transform, and the binding redirects).
& $nuget install FiftyOne.Pipeline.Web -Version $version -Framework net462 `
    -DependencyVersion Lowest -OutputDirectory "$work/packages" `
    -ConfigFile "$work/nuget.config" -NonInteractive
$transform = [xml](Get-Content -Raw "$content/Web.config.transform")
$sections = @($transform.configuration.ChildNodes | ForEach-Object OuterXml)
$site = New-Site 'packages-config' $sections
foreach ($installed in Select-NewestPackages (Get-ChildItem "$work/packages" -Directory)) {
    $folder = Get-LibraryFolder $installed.FullName
    if ($folder) {
        Copy-Item "$folder/*.dll" "$site/bin/"
    }
}
$redirects = @(Get-BindingRedirects "$site/bin")
Set-Content "$site/Web.config" (Add-BindingRedirects (Get-Content -Raw "$site/Web.config") $redirects)
$failures += Test-Site $site "FiftyOne.Pipeline.Web $version by packages.config"

if ($failures) {
    $failures | ForEach-Object { Write-Host "::error title=Bare site::$_" }
    throw "FiftyOne.Pipeline.Web $version does not work in a bare .NET Framework site."
}
Write-Host "FiftyOne.Pipeline.Web $version works in a bare .NET Framework site by PackageReference and packages.config"
