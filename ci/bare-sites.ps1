# Shared by test-bare-sites.ps1 and its tests. Both dot-source it after
# packages.ps1.

# A public key's token is the last eight bytes of the key's SHA-1 hash,
# reversed.
function Get-PublicKeyToken([byte[]]$Key) {
    $hash = [Security.Cryptography.SHA1]::HashData($Key)
    -join ($hash[-1..-8] | ForEach-Object { $_.ToString('x2') })
}

# The binding redirects NuGet in Visual Studio writes into a packages.config
# site's Web.config. Each strong named assembly in bin that another assembly
# in bin references at a different version gets one, from every version up
# to the one in bin to that one.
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

# Frameworks a .NET Framework 4.6.2 site takes a package's assemblies
# from, nearest first.
$SiteFrameworks = 'net462', 'net461', 'net46', 'net452', 'net451', 'net45', 'net403', 'net40',
    'net35', 'net20', 'netstandard2.0', 'netstandard1.6', 'netstandard1.5', 'netstandard1.4',
    'netstandard1.3', 'netstandard1.2', 'netstandard1.1', 'netstandard1.0'

# The folder a site takes an installed package's assemblies from. That's
# the nearest framework's under lib, or lib itself for an old package that
# keeps them there. Nothing for a package without assemblies.
function Get-LibraryFolder([string]$Package) {
    $lib = Join-Path $Package 'lib'
    $folder = $SiteFrameworks | ForEach-Object { Join-Path $lib $_ } |
        Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $folder -and (Test-Path (Join-Path $lib '*.dll'))) {
        $folder = $lib
    }
    return $folder
}

# nuget.exe installs every version a dependency asks for, each in a folder
# named '<id>.<version>'. A packages.config site keeps the highest version
# of each package. A prerelease sorts before the release of its version.
function Select-NewestPackages([IO.DirectoryInfo[]]$Folders) {
    $parsed = foreach ($folder in $Folders) {
        $match = [regex]::Match($folder.Name, '^(.+?)\.(\d+(?:\.\d+){1,3})(?:-(.+))?$')
        if (-not $match.Success) {
            continue
        }
        [pscustomobject]@{
            Folder     = $folder
            Id         = $match.Groups[1].Value
            Version    = [version]$match.Groups[2].Value
            Release    = -not $match.Groups[3].Success
            Prerelease = $match.Groups[3].Value
        }
    }
    foreach ($id in $parsed | Group-Object Id) {
        ($id.Group | Sort-Object Version, Release, Prerelease | Select-Object -Last 1).Folder
    }
}

# A minimal Web.config for a site, holding the framework, the folder
# ASP.NET compiles into and the sections given. Shadow copies are turned
# off when asked. ASP.NET checks the strong name of each assembly it shadow
# copies, and the public signed assemblies of a package built without the
# private key fail that check.
function Get-SiteWebConfig([string]$Temp, [string[]]$Sections, [bool]$NoShadowCopy) {
    $hosting = $NoShadowCopy ? '<hostingEnvironment shadowCopyBinAssemblies="false" />' : ''
    return @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <system.web>
    <compilation debug="false" targetFramework="4.6.2" tempDirectory="$Temp" />
    <httpRuntime targetFramework="4.6.2" />
    $hosting
  </system.web>
$($Sections -join "`n")
</configuration>
"@
}

# Adds binding redirects to a Web.config's text.
function Add-BindingRedirects([string]$Config, [string[]]$Redirects) {
    if (-not $Redirects) {
        return $Config
    }
    $runtime = "  <runtime>`n    <assemblyBinding xmlns=""urn:schemas-microsoft-com:asm.v1"">`n" +
        ($Redirects -join "`n") + "`n    </assemblyBinding>`n  </runtime>`n</configuration>"
    return $Config -replace '</configuration>\s*$', $runtime
}

# A project that references only FiftyOne.Pipeline.Web, pinned to the
# given version. NuGet writes no binding redirects for it and none are
# generated.
function Get-PackageReferenceProject([string]$Version) {
    return @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net462</TargetFramework>
    <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>
    <AutoGenerateBindingRedirects>false</AutoGenerateBindingRedirects>
    <GenerateBindingRedirectsOutputType>false</GenerateBindingRedirectsOutputType>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="FiftyOne.Pipeline.Web" Version="[$Version]" />
    <PackageReference Include="Microsoft.NETFramework.ReferenceAssemblies" Version="1.0.3" PrivateAssets="all" />
  </ItemGroup>
</Project>
"@
}

# What was wrong with a site, judged from the host's output and exit code.
# The ordinary page must answer 200, and the JavaScript must answer 200 with
# the 51Degrees script.
function Get-SiteFailures([string[]]$Lines, [int]$Code, [string]$Label) {
    if ($Code -ne 0) {
        "$Label could not be hosted, the host exited with $Code"
    }
    if (-not ($Lines -match '^GET /hello\.html status=200 ')) {
        "$Label did not answer an ordinary page with 200"
    }
    if (-not ($Lines -match '^GET /51Degrees\.core\.js status=200 start=fiftyoneDegreesManager')) {
        "$Label did not serve the 51Degrees JavaScript"
    }
}

# The version given to FiftyOne.Pipeline.Web and its FiftyOne dependencies
# when packed from the branch. No published package has it, so a site
# restores these and nothing else of ours.
$BranchVersion = '0.0.0-branch'

# MSBuild and nuspec properties that set the branch version on each of
# those packages.
function Get-BranchVersionProperties {
    $names = Get-PackageClosure @('FiftyOne.Pipeline.Web')
    return @($PackageList | Where-Object { $_.Name -in $names } |
        ForEach-Object { "$($_.Property)=$BranchVersion" })
}
