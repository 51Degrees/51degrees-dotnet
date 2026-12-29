# Working in this repository

If you have been asked to get an example running, follow
[Run the examples](#run-the-examples). It gives every step in order, from a
fresh clone to the output. The sections after it are notes on what is not
obvious from the code, for changing it. Keep them short and current. The
[README](README.md) describes the build, the tests and the layout.

## Run the examples

Run each command from the repository root unless the step says otherwise.
Device Detection's on-premise `GettingStarted-Console` is the quickest example
to show, because its data file is about 35 MB. IP Intelligence's on-premise
`GettingStarted-Console` needs a download of about 230 MB that unpacks to
about 460 MB, so run it second.

The examples build against the published NuGet packages unless
`_51DEGREES_REFERENCES` is set to `Project` (see
[References between the folders](#references-between-the-folders)). Those
packages carry the native engines, so running an example needs no C or C++
compiler and no CMake.

### Prerequisites

- Git.
- The .NET 10 SDK, because the getting-started examples target `net10.0`.
- Network access to GitHub, to nuget.org for the packages the examples
  restore, and to `distributor.51degrees.com` for the data files.
- For the data files, `curl`, `gzip` and `md5sum` (`md5` on macOS) on Linux
  and macOS, where the examples download with the shell script, and Windows
  PowerShell 5.1 or PowerShell 7 on Windows, where they use the PowerShell
  script.

Clone the repository with its submodules.

```
git clone --recurse-submodules https://github.com/51Degrees/51degrees-dotnet.git
cd 51degrees-dotnet
```

In a clone made without `--recurse-submodules`, fetch the submodules.

```
git submodule update --init --recursive
```

### Data files

The examples use the free Lite data files, which need no licence key. They are
not stored in this repository. The `cxx` submodule holds the
[data](https://github.com/51Degrees/data) repository as `cxx/data`, which has a
link to each file, and a script downloads them into `cxx/data/device-detection`
and `cxx/data/ip-intelligence`.

On Linux and macOS, run the shell script.

```
sh cxx/data/get-data-files.sh
```

On Windows, run the PowerShell script. Windows PowerShell can refuse to run a
script file under the policy Windows sets by default, so run it the way the
examples do.

```
powershell -NoProfile -ExecutionPolicy Bypass -File cxx/data/get-data-files.ps1
```

Where PowerShell 7 is installed, `pwsh cxx/data/get-data-files.ps1` does the
same on any system. Either script downloads every free file, and keeps a file
that is already there. To download one file, give its name, as in
`sh cxx/data/get-data-files.sh 51Degrees-LiteV4.1.hash`.

#### Check the files

- `cxx/data/device-detection/51Degrees-LiteV4.1.hash` is more than 10 MB.
- `cxx/data/ip-intelligence/51Degrees-LiteV41.ipi` is more than 100 MB.

### Run

`dotnet run` builds an example and runs it. The first run restores the
packages, so it takes longer.

Device Detection looks for `51Degrees-LiteV4.1.hash` in `cxx/data`, which it
finds from the folder it runs in or a folder above it (`FindFile` in
`examples/device-detection/ExampleBase/ExampleUtils.cs`). When the file is not
there, the example runs the download script for it, with Windows PowerShell on
Windows and `sh` on Linux and macOS. Run it from the repository root, on any
system.

```
dotnet run --project examples/device-detection/OnPremise/GettingStarted-Console
```

The IP Intelligence example looks for `51Degrees-LiteV41.ipi` in `cxx/data`
the same way (`FindFile` in
`examples/ip-intelligence/Examples/ExampleUtils.cs`), and runs the download
script for it when the file is not there. Run it from the repository root, on
any system.

```
dotnet run --project examples/ip-intelligence/OnPremise/GettingStarted-Console
```

To use another data file, give its path in the `_51DEGREES_IPI_PATH`
environment variable for IP Intelligence or `_51DEGREES_DD_PATH` for Device
Detection. A path given as the first argument after `--` takes the place of
either variable.

### Correct output

When the Device Detection example downloads its data file, it first prints
`'51Degrees-LiteV4.1.hash' is missing, so downloading it with:` and the
command, then the script's `Downloading` and `Saved` lines.

The Device Detection example processes six sets of evidence, then each device
ID it found as `query.51D_deviceId`. For each it prints `Input values:` and
the evidence, then `Results:` with `Mobile Device`, `Platform Name`,
`Platform Version`, `Browser Name`, `Browser Version`, `DeviceId`,
`Headless Browser`, `Has Web Driver` and `Window Visible`, and then `Matched`
with the parts of the User-Agent that matched. The Lite file has no
`IsHeadless`, `HasWebDriver` or `IsVisible`, so those three lines read
`No value (property missing from the resource key or data file)`. The console
logger then reports the data file, in lines like these.

```
info: FiftyOne.DeviceDetection.Examples.OnPremise.GettingStartedConsole.Program[0]
      Using a 'Lite' data file created '<date>' from location '<path>'
```

It also warns that the example uses the Lite file, and may warn that the file
is more than 30 days old. Both are expected. The exit code is 0.

The IP Intelligence example looks up five IPv4 addresses. For each it prints
`Input values:` with `query.client-ip`, then `Results:` with a line for each
property, starting with `RegisteredName`, `RegisteredOwner` and
`RegisteredCountry`. The
[data repository README](https://github.com/51Degrees/data#ip-intelligence)
says the Lite file has only those three. The example checks that the data
file has a property before it reads one, because reading a property the data
file does not have throws `PropertyMissingException` (`GetAs` in
`pipeline/Engines/Data/AspectDataBase.cs`). So with the Lite file every other
property, such as `IpRangeStart` and `Country`, reads
`needs the Enterprise data file`, and the example then says that some of the
properties need the Enterprise data file and gives a link to ask for a copy.
That is a limit of the Lite file, not a fault in your setup. The exit code is
0.

The paid data files have many more properties, as the
[pricing page](https://51degrees.com/pricing?utm_source=github&utm_medium=docs&utm_campaign=51degrees-dotnet&utm_content=agents.md&utm_term=correct-output)
describes.

### Cloud examples

The cloud examples need a resource key, which a person creates in the
configurator, so ask for one if none is set. A free key for the Device
Detection examples can be made
[here](https://51degrees.com/configure/Wkqxf3Bs?utm_source=github&utm_medium=docs&utm_campaign=51degrees-dotnet&utm_content=agents.md&utm_term=cloud-examples),
and one for the IP Intelligence examples
[here](https://51degrees.com/configure/1QWJwHxl?utm_source=github&utm_medium=docs&utm_campaign=51degrees-dotnet&utm_content=agents.md&utm_term=cloud-examples).

The Device Detection cloud example takes the key as its first argument or from
`_51DEGREES_RESOURCE_KEY`, unless the `ResourceKey` in its `appsettings.json`
has been filled in, which then wins.

```
export _51DEGREES_RESOURCE_KEY=<key>
dotnet run --project examples/device-detection/Cloud/GettingStarted-Console
```

In PowerShell, set `$env:_51DEGREES_RESOURCE_KEY = '<key>'` first. The output
has the same `Input values:` and `Results:` blocks for seven properties.
`Mobile Device` is in a free Resource Key. `Platform Name`, `Platform Version`,
`Browser Name`, `Browser Version`, `Hardware Vendor`, and `Hardware Name` need a
paid Resource Key, so a free key shows them as `not in the resource key in
use`, and the example ends by saying they need a paid Resource Key, with links
to create one that includes them and to contact us about which key is needed.
A Resource Key's properties are chosen when it's created and can't be
changed afterwards, so no example or page says to add properties to the key
in use. Properties only a Pro or Bespoke Resource Key has, such as PriceBand,
RegisteredName, Region, Road, and HumanConfidence, are named as needing one of
those. The IP Intelligence cloud example reads its key from
`_51DEGREES_RESOURCE_KEY` instead (`examples/ip-intelligence/README.md`).

### Pitfalls

- **A data file that is not there.** `cxx/data` holds a `.link` for each file
  rather than the file. Each example runs the download script for a missing
  file, so it needs the network and the tools under "Prerequisites". Check the
  file sizes as above.
- **Missing submodules.** The Device Detection example then logs `Failed to
  find a device detection data file` and asks for
  `git submodule update --init --recursive`, which fetches them. A zip
  download of the repository has no submodules, so clone with Git.
- **Project references.** `-p:_51DEGREES_REFERENCES=Project`, which CI uses,
  builds the native engines from `cxx`. That needs CMake 3.24 or later, a
  C++17 compiler, and PowerShell 7. The README says which platform the
  library is for. It is not needed to run the examples.
- **Platforms the packages cover.** The published
  `FiftyOne.DeviceDetection.Hash.Engine.OnPremise` 4.5.179 has native
  libraries for Windows x64 and x86, Linux x64 and arm64, and macOS x64 and
  arm64. `FiftyOne.IpIntelligence.Engine.OnPremise` 4.5.154 has Windows x64,
  Linux x64 and macOS x64 and arm64 only. Neither has Windows on Arm. On a
  platform a package lacks, the example cannot load the engine.
- **Warnings are errors in CI only.** The example projects set
  `TreatWarningsAsErrors`, which applies only when
  `_51DEGREES_WARNINGS_AS_ERRORS` is `true`, as CI sets it. A build from a
  clone shows the warnings and carries on.
- **The .NET Framework examples.** The `Framework-Web` examples need `msbuild`
  on Windows, as [Frameworks](#frameworks) says, and `dotnet run` cannot run
  them.
- **What CI does not test.** CI builds and tests the examples with project
  references (`ci/build-project.ps1`), and against the packages only when it
  publishes (`ci/README.md`). It runs most of the example tests with the paid
  data files that `ci/fetch-assets.ps1` fetches. Of those, the Device
  Detection ones send the output to `TextWriter.Null`, apart from the cloud
  TAC and native model lookups, which check that each lookup lists a device.
  The IP Intelligence ones check only a few words of it. The
  `TestExamplesWithoutSettings` classes run the console examples with no
  settings on the free files and check what each prints, so an example that
  is not in one of them is not tested as a fresh clone runs it.

## Environment variable names

[`environment-variables.md`](environment-variables.md) lists every
environment variable name that the packages, tests, examples and CI scripts
read, with what each holds. Use those names. A name 51Degrees defines starts
with `_51DEGREES_` and holds one thing, and no name is filled from another. A
change that needs a new name adds it to the list in the same piece of work,
because [`common/Test/EnvironmentVariableNamesTests.cs`](common/Test/EnvironmentVariableNamesTests.cs)
fails on a name the list does not have.
## References between the folders

A project that uses a package built in another folder declares a
`FiftyOneReference` item, not a `PackageReference` or a `ProjectReference`.
The root `Directory.Build.targets` turns it into one or the other from the
`_51DEGREES_REFERENCES` property, which defaults to `Package`. CI builds and
tests with `Project`, so a change that crosses folders is tested together.
When a package's dependency changes, change the item, and when a version
changes, change the package's `_51DEGREES_*_VERSION` property in the root
`Directory.Build.props`. A package that starts to reference another package
also needs it in its own `DependsOn` in `ci/packages.json`, or a release of the
package it references leaves it at the old requirement.
`ci/packages.Tests.ps1` checks both. The metadata that holds the path is `ProjectPath`, because
`Project` is the name MSBuild gives a `ProjectReference` GUID.

Each folder that came from a separate repository keeps its own
`Directory.Build.props`, which imports the root one on its first line. MSBuild
only imports the nearest file of that name, so a new folder needs the same
line.

## Native builds

The on-premise engine projects run `PreBuild.ps1`, which calls `cmake` on the
engine folder's `CMakeLists.txt`. That file includes `cxx/CMakeLists.txt` with
the other product turned off, so each engine compiles its own copy of common,
which the two products need built differently. The interface files and the
committed SWIG wrappers include through `cxx/src/`, so the repository root is
on the wrapper's include path. `RebuildSwig` is off in CI, so the committed
wrappers are what ships.

The engine's `CMakeLists.txt` sets `/W4` (MSVC) or `-Wall -Wextra` (GCC,
Clang) before it includes cxx, so the cxx libraries build that way too, and
the wrapper adds the SWIG macros that keep the warnings its prelude would turn
off. When the `_51DEGREES_WARNINGS_AS_ERRORS` environment variable is `true`,
in any case, every C and C++ warning is an error: the file sets
`CMAKE_COMPILE_WARNING_AS_ERROR`, the wrapper adds `/WX` or `-Werror`, linker
warnings are errors (`/WX`, `-Wl,--fatal-warnings` or `-Wl,-fatal_warnings`),
and so are CMake's own developer and deprecation warnings, through the
configure arguments `ci/cmake-warning-args.ps1` writes for the installed
CMake. Each CI script that builds sets the variable, and every MSBuild
project's `TreatWarningsAsErrors` depends on it too (the root
`Directory.Build.targets`). Without it, as in a build from a clone, warnings
in this repository's code are shown and do not stop the build. The cxx the
submodule pins sets `CMAKE_COMPILE_WARNING_AS_ERROR` itself, whatever the
variable says, so each engine turns the wrapper's `COMPILE_WARNING_AS_ERROR`
off again when the variable is not `true`, and the cxx libraries still stop on
a warning. The engine also sets cxx's CMake option
`_51DEGREES_WARNINGS_AS_ERRORS` to `ON` or `OFF` from the same test before it
includes cxx, which a cxx that reads the option follows and the pinned cxx
ignores. Fix a warning where it comes from, and a warning in `cxx/` in the
cxx repository. Never turn one off.
`ci/native-warnings.Tests.ps1` checks this, and fails when a CI script or
workflow builds without the variable.

## Data files

Tests and examples read the data files from `cxx/data/device-detection` and
`cxx/data/ip-intelligence`, the folders of the data submodule in cxx. The free
files are not committed. Each is a `<file>.link`, which
`cxx/data/get-data-files.ps1` or `get-data-files.sh` downloads. The examples
look in `cxx/data` before searching by name, and run the script themselves
when a linked file is missing. The IP Intelligence translation resources are
embedded from `cxx/data/ip-intelligence/Translations` with a wildcard, which
embeds nothing if the folder is missing, and the translation tests then fail.
CI puts the Enterprise files in the same folders, and `ci/fetch-assets.ps1`
copies or links the free files there from common-ci's assets, which each run
caches once, so no test job downloads a data file. A file added to the data
repository needs an entry in common-ci's `steps/fetch-assets.ps1` before CI
can use it.

## Layout

Every package project sits directly under its product folder, with that
folder's tests in `Tests` and examples in `Examples`, as the node repository
does. The folder is the package id without the `FiftyOne.<Product>.` prefix
(`pipeline/Core`, `device-detection/Cloud`), and the project file inside keeps
the full name, which sets the assembly and package id. A new project follows
the same rule. The submodules under `pipeline` keep their old names in
`.gitmodules`, because the name is only an identifier. The two example repositories became `examples/device-detection` and
`examples/ip-intelligence`, with their `Cloud`, `OnPremise` and `Tests` folders
at the top. `git log --follow -m` traces a file back through the import.

## Frameworks

Every package targets `net10.0`, and most also target `netstandard2.0` (or
`netstandard2.1`) for .NET Framework and other .NET Standard consumers. No
project targets .NET 8 or .NET 9, which are out of Microsoft support, so a
package with no .NET Standard target (`FiftyOne.Did`, `FiftyOne.Pipeline.Web`
and the two robots.txt packages) needs .NET 10. The test projects and the
examples target `net10.0`, and on Windows some also target .NET Framework.
`AgentSignatureStandardTests` tests the `netstandard2.0` build of the agent
signature element on `net10.0`, and on Windows on .NET Framework 4.6.2 as
well. Running every test needs the .NET 10 SDK only.
No `global.json` pins the SDK, so `dotnet` uses the newest SDK installed, and
CI builds with whatever SDK the runner has. The .NET Framework projects, which
are the `Web.Framework` integration and the `Framework-Web` examples, are
old-style projects that need `msbuild` on Windows.

## Versions

Each NuGet package has its own version, continues from the version it last
published and is tagged `<package>/<version>`, for example
`FiftyOne.Pipeline.Core/4.5.131`. A publish releases a package when a file
under its folders changed since its last tag, and with it every package that
depends on it, so that it requires the new version. Only the patch number
moves. `ci/packages.json` lists the packages, their folders, the packages each
depends on and the property in the root `Directory.Build.props` holding each
one's version, which its project and every `FiftyOneReference` to it read.
`ci/README.md` says how the publish uses them. A new package needs an entry
there with a `FirstVersion`, its own property, and a line in the root
`Directory.Build.props` that sets its project's `Version` from it.

## Pull requests

Pull requests target `rc`, not `main`. Changes collect on `rc` and reach `main`
together in one pull request when a release is wanted, and the publish builds
`main`.

Keep a pull request a draft until it has been reviewed, because the nightly
merges any pull request into `rc` that is not a draft and has no review
requested. The "Only rc into main" check fails a pull request into `main` from
any other branch.

## Tests that fail on timing

A test that fails on a time limit, a performance threshold or a timeout is
fixed, not run again until it passes. A failure that comes and goes costs
everyone who meets it the time to look into it.

A test does not assert on how long something took by the clock on the wall,
because other work on the machine changes that. It uses one of these instead:

- The processor time of the work, for a performance limit. It does not
  show a wait, such as a sleep, so a test of its own checks for those.
- A count of how often the thread waited, for work that must not wait. The
  tests can read one on Linux only.
- A clock the test sets, for a period that has to pass.
- A clock that only moves forward, such as `Stopwatch`, for a deadline.
- A count of operations, for work that must not be repeated.

To show that a call does not wait for something, the test holds that
something and checks that the call returns while it is held.

A larger number for a time limit is not a fix, and a limit is not set to fit
the slowest runner. A long limit that only ends a hang can stay, if it is many
times longer than the work.

A fix comes with two runs. The old test fails under load, and the new test
still fails when the code it covers is made slow or wrong. Where no such test
can be written, the pull request says so and gives the measurement.
