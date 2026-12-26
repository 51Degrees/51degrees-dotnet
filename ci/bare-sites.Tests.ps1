# Pester tests (version 5 or later) for ci/bare-sites.ps1, which
# test-bare-sites.ps1 uses. They run on any platform. Hosting the sites
# needs the .NET Framework, so that part is left to the job itself.

BeforeAll {
    . (Join-Path $PSScriptRoot 'packages.ps1')
    . (Join-Path $PSScriptRoot 'bare-sites.ps1')
    $script:Key = [IO.File]::ReadAllBytes((Join-Path $PSScriptRoot '..' '51Degrees.publickey'))

    # Compiles an assembly with the given name and version, public signed
    # with the given key. Uses the compiler Add-Type loads.
    Add-Type -TypeDefinition 'public class BareSitesTestsCompilerLoaded {}'
    function New-TestAssembly {
        param ([string]$Path, [string]$Name, [string]$Version, [string]$Source,
            [string[]]$References = @(), [byte[]]$PublicKey)
        $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText(
            "[assembly: System.Reflection.AssemblyVersion(""$Version"")] $Source")
        $metadata = [Microsoft.CodeAnalysis.MetadataReference[]]@(
            @([object].Assembly.Location) + $References |
                ForEach-Object { [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($_) })
        $options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new(
            [Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary)
        if ($PublicKey) {
            $options = $options.WithCryptoPublicKey(
                [Collections.Immutable.ImmutableArray]::Create[byte]($PublicKey)).WithPublicSign($true)
        }
        $compilation = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create(
            $Name, [Microsoft.CodeAnalysis.SyntaxTree[]]@($tree), $metadata, $options)
        New-Item -ItemType Directory -Force (Split-Path $Path -Parent) | Out-Null
        $stream = [IO.File]::Create($Path)
        try {
            $result = $compilation.Emit($stream)
        } finally {
            $stream.Dispose()
        }
        if (-not $result.Success) {
            throw ($result.Diagnostics -join "`n")
        }
    }
}

Describe 'Get-BindingRedirects' {
    BeforeAll {
        # Strong named and plain assemblies, each at 1.0 and 2.0. bin holds
        # the 2.0 ones and an assembly built against the 1.0 ones.
        $script:Old = Join-Path $TestDrive 'old'
        $script:Bin = Join-Path $TestDrive 'bin'
        foreach ($pair in @(@($Old, '1.0.0.0'), @($Bin, '2.0.0.0'))) {
            New-TestAssembly "$($pair[0])/Signed.dll" Signed $pair[1] 'public class Signed {}' -PublicKey $Key
            New-TestAssembly "$($pair[0])/Plain.dll" Plain $pair[1] 'public class Plain {}'
        }
        New-TestAssembly "$Bin/Site.dll" Site 1.0.0.0 'public class Site { public Signed S; public Plain P; }' `
            @("$Old/Signed.dll", "$Old/Plain.dll")
    }

    It 'redirects a strong named assembly referenced at another version to the one in bin' {
        $token = Get-PublicKeyToken $Key
        $config = [xml]"<runtime>$((Get-BindingRedirects $Bin) -join '')</runtime>"
        $redirects = @($config.runtime.dependentAssembly)
        $redirects.Count | Should -Be 1
        $redirects[0].assemblyIdentity.name | Should -Be 'Signed'
        $redirects[0].assemblyIdentity.publicKeyToken | Should -Be $token
        $redirects[0].bindingRedirect.oldVersion | Should -Be '0.0.0.0-2.0.0.0'
        $redirects[0].bindingRedirect.newVersion | Should -Be '2.0.0.0'
    }

    It 'writes none when every reference is to the version in bin' {
        $same = Join-Path $TestDrive 'same'
        New-Item -ItemType Directory $same | Out-Null
        Copy-Item "$Bin/Signed.dll" $same
        New-TestAssembly "$same/Site.dll" Site 1.0.0.0 'public class Site { public Signed S; }' @("$Bin/Signed.dll")
        @(Get-BindingRedirects $same) | Should -BeNullOrEmpty
    }
}

Describe 'Select-NewestPackages' {
    It 'keeps the highest version of each package, comparing versions as numbers' {
        $names = 'System.Text.Json.9.0.0', 'System.Text.Json.10.0.0', 'System.Text.Json.8.0.6',
            'Json.More.Net.2.0.1.2', 'Json.More.Net.2.0.1.10'
        $folders = $names | ForEach-Object { [IO.DirectoryInfo]::new((Join-Path $TestDrive $_)) }
        @(Select-NewestPackages $folders | ForEach-Object Name) | Sort-Object |
            Should -Be @('Json.More.Net.2.0.1.10', 'System.Text.Json.10.0.0')
    }

    It 'puts a release after the prereleases of its version' {
        $names = 'FiftyOne.Pipeline.Web.4.6.3', 'FiftyOne.Pipeline.Web.4.6.3-beta', 'FiftyOne.Pipeline.Web.0.0.0-branch'
        $folders = $names | ForEach-Object { [IO.DirectoryInfo]::new((Join-Path $TestDrive $_)) }
        @(Select-NewestPackages $folders).Name | Should -Be 'FiftyOne.Pipeline.Web.4.6.3'
    }
}

Describe 'Get-LibraryFolder' {
    It 'takes the nearest framework a .NET Framework 4.6.2 site can use' {
        $package = Join-Path $TestDrive 'near'
        foreach ($framework in 'net45', 'net472', 'netstandard2.0') {
            New-Item -ItemType Directory -Force "$package/lib/$framework" | Out-Null
        }
        Get-LibraryFolder $package | Should -Be (Join-Path $package 'lib' 'net45')
    }

    It 'takes .NET Standard when the only .NET Framework build is too new' {
        $package = Join-Path $TestDrive 'standard'
        foreach ($framework in 'net472', 'netstandard2.0') {
            New-Item -ItemType Directory -Force "$package/lib/$framework" | Out-Null
        }
        Get-LibraryFolder $package | Should -Be (Join-Path $package 'lib' 'netstandard2.0')
    }

    It 'takes lib itself for an old package with its assemblies there, and nothing without assemblies' {
        $old = Join-Path $TestDrive 'old-layout'
        New-Item -ItemType Directory -Force "$old/lib" | Out-Null
        Set-Content "$old/lib/Old.dll" ''
        Get-LibraryFolder $old | Should -Be (Join-Path $old 'lib')
        $none = Join-Path $TestDrive 'content-only'
        New-Item -ItemType Directory -Force "$none/content" | Out-Null
        Get-LibraryFolder $none | Should -BeNullOrEmpty
    }
}

Describe 'Get-SiteWebConfig and Add-BindingRedirects' {
    It 'names the framework, and turns shadow copies off only when asked' {
        $with = [xml](Get-SiteWebConfig 'C:\temp\site' @() $true)
        $with.configuration.'system.web'.compilation.targetFramework | Should -Be '4.6.2'
        $with.configuration.'system.web'.hostingEnvironment.shadowCopyBinAssemblies | Should -Be 'false'
        $without = [xml](Get-SiteWebConfig 'C:\temp\site' @() $false)
        $without.configuration.'system.web'.hostingEnvironment | Should -BeNullOrEmpty
    }

    It 'keeps the sections given and adds the redirects inside the configuration' {
        $config = Get-SiteWebConfig 'C:\temp\site' @('<system.webServer><modules /></system.webServer>') $false
        $redirect = '      <dependentAssembly><assemblyIdentity name="A" /></dependentAssembly>'
        $xml = [xml](Add-BindingRedirects $config @($redirect))
        $xml.configuration.'system.webServer' | Should -Not -BeNullOrEmpty
        $xml.configuration.runtime.assemblyBinding.dependentAssembly.assemblyIdentity.name | Should -Be 'A'
        Add-BindingRedirects $config @() | Should -BeExactly $config
    }
}

Describe 'Get-PackageReferenceProject' {
    It 'references FiftyOne.Pipeline.Web at exactly the version given, and nothing else of its own' {
        $xml = [xml](Get-PackageReferenceProject '0.0.0-branch')
        $references = @($xml.Project.ItemGroup.PackageReference)
        ($references | Where-Object Include -eq 'FiftyOne.Pipeline.Web').Version | Should -Be '[0.0.0-branch]'
        @($references | Where-Object { $_.Include -ne 'FiftyOne.Pipeline.Web' -and $_.PrivateAssets -ne 'all' }) |
            Should -BeNullOrEmpty
        $xml.Project.PropertyGroup.AutoGenerateBindingRedirects | Should -Be 'false'
    }
}

Describe 'Get-SiteFailures' {
    BeforeAll {
        $script:Page = 'GET /hello.html status=200 start='
        $script:Script = 'GET /51Degrees.core.js status=200 start=fiftyoneDegreesManager=function(){'
    }

    It 'finds nothing wrong when the page and the 51Degrees script are served' {
        @(Get-SiteFailures @($Page, $Script) 0 'Site') | Should -BeNullOrEmpty
    }

    It 'fails a site that does not serve the 51Degrees script, as 4.6.2 did' {
        $failures = @(Get-SiteFailures @($Page, 'GET /51Degrees.core.js status=404 start=<html>') 0 'Site')
        $failures | Should -Be @('Site did not serve the 51Degrees JavaScript')
    }

    It 'fails a site that serves something else at the script''s path' {
        @(Get-SiteFailures @($Page, 'GET /51Degrees.core.js status=200 start=<html>') 0 'Site') |
            Should -Be @('Site did not serve the 51Degrees JavaScript')
    }

    It 'fails a site that does not answer the page, and a host that exits with an error' {
        $failures = @(Get-SiteFailures @('GET /hello.html status=500 start=<title>Could not load', $Script) 1 'Site')
        $failures | Should -Contain 'Site could not be hosted, the host exited with 1'
        $failures | Should -Contain 'Site did not answer an ordinary page with 200'
    }
}

Describe 'Get-BranchVersionProperties' {
    It 'gives FiftyOne.Pipeline.Web and every FiftyOne package it depends on the branch version' {
        $properties = Get-BranchVersionProperties
        $names = Get-PackageClosure @('FiftyOne.Pipeline.Web')
        foreach ($name in 'FiftyOne.Pipeline.Web', 'FiftyOne.Pipeline.Core', 'FiftyOne.Common', 'FiftyOne.Caching') {
            $names | Should -Contain $name
        }
        $properties.Count | Should -Be $names.Count
        foreach ($package in $PackageList | Where-Object { $_.Name -in $names }) {
            $properties | Should -Contain "$($package.Property)=$BranchVersion"
        }
        $names | Should -Not -Contain 'FiftyOne.DeviceDetection'
    }
}

Describe 'New-BranchPackages in test-bare-sites.ps1' {
    # With no Platform the shared projects are built twice into one folder,
    # and the two builds can write the same file at once. That fails only on
    # some runs, so the script's commands are read rather than run.
    It 'names AnyCPU in every dotnet pack and dotnet build' {
        $tree = [Management.Automation.Language.Parser]::ParseFile(
            (Join-Path $PSScriptRoot 'test-bare-sites.ps1'), [ref]$null, [ref]$null)
        $function = $tree.Find({ param ($node)
            $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
            $node.Name -eq 'New-BranchPackages' }, $true)
        $commands = @($function.FindAll({ param ($node)
            $node -is [Management.Automation.Language.CommandAst] -and
            $node.GetCommandName() -eq 'dotnet' -and
            $node.CommandElements[1].Extent.Text -in 'pack', 'build' }, $true))

        $commands | Should -Not -BeNullOrEmpty
        foreach ($command in $commands) {
            $command.CommandElements.Extent.Text |
                Should -Contain '-p:Platform=AnyCPU' -Because "'$($command.Extent.Text)' has to name it"
        }
    }
}
