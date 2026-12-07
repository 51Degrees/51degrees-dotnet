param (
    # The location install-package.ps1 uses for the packages about to be
    # published.
    [string]$PackageFolder = "$pwd/package",
    # For a package built outside the job that has the private key, whose
    # assemblies are public signed. ASP.NET checks the strong name of each
    # assembly it shadow copies, which a public signed one fails, so the
    # sites then run without shadow copies.
    [switch]$NoShadowCopy
)
$ErrorActionPreference = "Stop"
$PSNativeCommandUseErrorActionPreference = $true

# A customer installs FiftyOne.Pipeline.Web into a .NET Framework site and
# adds nothing else. This does the same with the package about to be
# published, once by PackageReference and once by packages.config, hosts each
# site in the ASP.NET runtime, and fails unless it answers an ordinary page
# and the 51Degrees JavaScript. The runtime runs ASP.NET's classic pipeline,
# where the module the package registers runs as it does under IIS in classic
# mode. IIS's integrated pipeline, and with it the system.webServer section
# the package's Web.config transform adds, is not tested here. The example
# sites and the test projects bring their own configuration, references and
# binding redirects, so they cannot show that the package works without them.
# These sites have only what the package brings: its own
# App_Data/51Degrees.json, and for packages.config the binding redirects NuGet
# in Visual Studio writes, which are written here as it would write them. The
# assemblies that fail to load are printed for information. Only the two
# answers decide the result.

if (-not $IsWindows) {
    Write-Host "The .NET Framework sites are tested on Windows only"
    return
}
$package = Get-ChildItem $PackageFolder -Filter 'FiftyOne.Pipeline.Web.*.nupkg' -ErrorAction SilentlyContinue |
    Where-Object Name -match '^FiftyOne\.Pipeline\.Web\.\d+\.\d+\.\d+' |
    Select-Object -First 1
if (-not $package) {
    Write-Host "No FiftyOne.Pipeline.Web package was built, so there is none to install"
    return
}
$version = [regex]::Match($package.Name, '^FiftyOne\.Pipeline\.Web\.(.+)\.nupkg$').Groups[1].Value
Write-Host "Installing FiftyOne.Pipeline.Web $version into bare .NET Framework sites"

$work = Join-Path $pwd 'bare-sites'
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $work | Out-Null

# Restores find the package being published first, then nuget.org, and keep
# what they download apart from the runner's own cache.
Set-Content "$work/nuget.config" @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <config>
    <add key="globalPackagesFolder" value="$work/restored" />
  </config>
  <packageSources>
    <clear />
    <add key="published" value="$($package.DirectoryName)" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
"@

Copy-Item "$PSScriptRoot/bare-site" "$work/host-source" -Recurse
dotnet build "$work/host-source/BareSiteHost.csproj" -c Release -o "$work/host"

$nuget = (Get-Command nuget -ErrorAction SilentlyContinue).Source
if (-not $nuget) {
    $nuget = "$work/nuget.exe"
    Invoke-WebRequest 'https://dist.nuget.org/win-x86-commandline/v6.11.1/nuget.exe' -OutFile $nuget
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($package.FullName, "$work/package")
$content = "$work/package/content/net462"

# The token of a public key is the last eight bytes of the SHA-1 hash of the
# key, in reverse order.
function Get-PublicKeyToken([byte[]]$Key) {
    $hash = [Security.Cryptography.SHA1]::HashData($Key)
    -join ($hash[-1..-8] | ForEach-Object { $_.ToString('x2') })
}

# The binding redirects NuGet in Visual Studio writes into a packages.config
# site's Web.config: for each strong named assembly in bin that another
# assembly in bin references at a different version, a redirect of every
# version up to the one in bin to that one.
function Get-BindingRedirects([string]$Bin) {
    $assemblies = @{}
    $references = foreach ($file in Get-ChildItem $Bin -Filter *.dll) {
        $stream = [IO.File]::OpenRead($file.FullName)
        $pe = [Reflection.PortableExecutable.PEReader]::new($stream)
        try {
            if (-not $pe.HasMetadata) {
                continue
            }
            $metadata = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
            if (-not $metadata.IsAssembly) {
                continue
            }
            $definition = $metadata.GetAssemblyDefinition()
            $key = $metadata.GetBlobBytes($definition.PublicKey)
            if ($key.Length -gt 0) {
                $assemblies[$metadata.GetString($definition.Name)] = @{
                    Version = $definition.Version
                    Token = Get-PublicKeyToken $key
                }
            }
            foreach ($handle in $metadata.AssemblyReferences) {
                $reference = $metadata.GetAssemblyReference($handle)
                [pscustomobject]@{
                    Name = $metadata.GetString($reference.Name)
                    Version = $reference.Version
                }
            }
        } finally {
            $pe.Dispose()
            $stream.Dispose()
        }
    }
    $names = $references |
        Where-Object { $assemblies[$_.Name] -and $assemblies[$_.Name].Version -ne $_.Version } |
        ForEach-Object Name |
        Sort-Object -Unique
    foreach ($name in $names) {
        $assembly = $assemblies[$name]
        "      <dependentAssembly>"
        "        <assemblyIdentity name=""$name"" publicKeyToken=""$($assembly.Token)"" culture=""neutral"" />"
        "        <bindingRedirect oldVersion=""0.0.0.0-$($assembly.Version)"" newVersion=""$($assembly.Version)"" />"
        "      </dependentAssembly>"
    }
}

# A bare site. It has a Web.config that names the framework, an ordinary
# page and the configuration the package installs.
function New-Site([string]$Name, [string[]]$Sections) {
    $site = [IO.Path]::GetFullPath("$work/$Name")
    $temp = [IO.Path]::GetFullPath("$work/temp/$Name")
    New-Item -ItemType Directory -Path "$site/bin", "$site/App_Data" | Out-Null
    Copy-Item "$content/App_Data/51Degrees.json" "$site/App_Data/"
    Set-Content "$site/hello.html" "<html><body>hello</body></html>"
    $hosting = $NoShadowCopy ? '<hostingEnvironment shadowCopyBinAssemblies="false" />' : ''
    Set-Content "$site/Web.config" @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <system.web>
    <compilation debug="false" targetFramework="4.6.2" tempDirectory="$temp" />
    <httpRuntime targetFramework="4.6.2" />
    $hosting
  </system.web>
$($Sections -join "`n")
</configuration>
"@
    New-Item -ItemType Directory -Path $temp | Out-Null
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
    if ($code -ne 0) {
        "$Label could not be hosted, the host exited with $code"
    }
    Write-Host "::endgroup::"
    if (-not ($lines -match '^GET /hello\.html status=200 ')) {
        "$Label did not answer an ordinary page with 200"
    }
    if (-not ($lines -match '^GET /51Degrees\.core\.js status=200 start=fiftyoneDegreesManager')) {
        "$Label did not serve the 51Degrees JavaScript"
    }
}

$failures = @()

# PackageReference, as a project that references only the package. NuGet
# writes no binding redirects for it, and none are generated.
$project = "$work/package-reference-project"
New-Item -ItemType Directory -Path $project | Out-Null
Set-Content "$project/Site.csproj" @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net462</TargetFramework>
    <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>
    <AutoGenerateBindingRedirects>false</AutoGenerateBindingRedirects>
    <GenerateBindingRedirectsOutputType>false</GenerateBindingRedirectsOutputType>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="FiftyOne.Pipeline.Web" Version="[$version]" />
    <PackageReference Include="Microsoft.NETFramework.ReferenceAssemblies" Version="1.0.3" PrivateAssets="all" />
  </ItemGroup>
</Project>
"@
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
$frameworks = 'net462', 'net461', 'net46', 'net452', 'net451', 'net45', 'net403', 'net40',
    'net35', 'net20', 'netstandard2.0', 'netstandard1.6', 'netstandard1.5', 'netstandard1.4',
    'netstandard1.3', 'netstandard1.2', 'netstandard1.1', 'netstandard1.0'
foreach ($installed in Get-ChildItem "$work/packages" -Directory) {
    $lib = Join-Path $installed.FullName 'lib'
    $folder = $frameworks | ForEach-Object { Join-Path $lib $_ } | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $folder -and (Test-Path "$lib/*.dll")) {
        $folder = $lib
    }
    if ($folder) {
        Copy-Item "$folder/*.dll" "$site/bin/"
    }
}
$redirects = @(Get-BindingRedirects "$site/bin")
if ($redirects) {
    $config = Get-Content -Raw "$site/Web.config"
    $runtime = "  <runtime>`n    <assemblyBinding xmlns=""urn:schemas-microsoft-com:asm.v1"">`n" +
        ($redirects -join "`n") + "`n    </assemblyBinding>`n  </runtime>`n</configuration>"
    Set-Content "$site/Web.config" ($config -replace '</configuration>\s*$', $runtime)
}
$failures += Test-Site $site "FiftyOne.Pipeline.Web $version by packages.config"

if ($failures) {
    $failures | ForEach-Object { Write-Host "::error title=Bare site::$_" }
    throw "FiftyOne.Pipeline.Web $version does not work in a bare .NET Framework site."
}
Write-Host "FiftyOne.Pipeline.Web $version works in a bare .NET Framework site by PackageReference and packages.config"
