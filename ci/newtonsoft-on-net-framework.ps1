# Prints how Newtonsoft.Json writes numbers on .NET Framework.
$ErrorActionPreference = 'Stop'
$d = Join-Path $env:TEMP ('nj-' + [guid]::NewGuid().ToString('N').Substring(0,8)); New-Item -ItemType Directory $d | Out-Null
try {
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'
Invoke-WebRequest -UseBasicParsing 'https://api.nuget.org/v3-flatcontainer/newtonsoft.json/13.0.4/newtonsoft.json.13.0.4.nupkg' -OutFile "$d\n.zip"
Expand-Archive "$d\n.zip" "$d\n"
$dll = "$d\n\lib\net45\Newtonsoft.Json.dll"
$src = @'
using System; using System.Collections.Generic; using Newtonsoft.Json;
public static class V { public static string D() { return JsonConvert.SerializeObject(new List<object>{ 0.0, -0.0, 1.0, -1.0, 0.1, 0.5, 1e-7, 1e21, 1e15, 1e16, 123456789012345.0, 0.0001, 0.00001, 18.542741172521133, double.Epsilon, double.MaxValue, double.MinValue, double.NaN, double.PositiveInfinity, double.NegativeInfinity, 51.507, -0.1278 }); }
public static string F() { return JsonConvert.SerializeObject(new List<object>{ 0.1f, 1f, 1e9f, 123456789f, 3.14159f, float.NaN, float.PositiveInfinity }); }
public static string M() { return JsonConvert.SerializeObject(new List<object>{ 1m, 1.50m, 0.1m, -12.345m, new Version(1,2,3), System.Globalization.CultureInfo.GetCultureInfo("en-GB"), new Dictionary<double,int>{{1.5,1}}, new int[,]{{1,2},{3,4}} }); } }
'@
Add-Type -Path $dll
Add-Type -TypeDefinition $src -ReferencedAssemblies $dll
"clr $([Environment]::Version) release $((Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full').Release)"
[V]::D(); [V]::F(); [V]::M()
} finally { Remove-Item -Recurse -Force $d -ErrorAction SilentlyContinue }
