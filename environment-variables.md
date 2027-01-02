# Environment variable names

These are the environment variables that the packages, examples, tests and CI
scripts of this repository read. A name a customer uses, in the demos and the
examples, starts with `_51DEGREES_`. A secret or variable that only CI uses has
no prefix, its name says what it does, and it is listed under "Secrets and
variables only CI reads". Each name holds one thing, and no name is filled from
another.
[`common/Test/EnvironmentVariableNamesTests.cs`](common/Test/EnvironmentVariableNamesTests.cs)
reads the tables below. It fails on a `_51DEGREES_` name in the code that is
not listed here, on a listed name that nothing uses, on a secret or variable
only CI reads that has the prefix, and on any other name that is read or set
and is in neither of the last two tables.

## Keys

| Name | What it holds | Read by |
| --- | --- | --- |
| `_51DEGREES_RESOURCE_KEY` | The resource key a person running a cloud example sets. No CI job sets it. A test that runs a cloud example gives the example its key under this name. | The cloud examples |
| `_51DEGREES_RESOURCE_KEY_BESPOKE` | A resource key that carries every property | The live cloud tests, and the tests that run the cloud examples |
| `_51DEGREES_RESOURCE_KEY_BASIC` | A resource key on the basic data tier | The 51Did entitlement test, and the Human Confidence test of a key outside the Bespoke product, which calls the staging cloud in `CLOUD_STAGING_ENDPOINT` |
| `_51DEGREES_RESOURCE_KEY_51DID` | A resource key carrying 51Did | The live 51Did tests |
| `_51DEGREES_LICENSE_KEY` | A 51Degrees license key. CI downloads the paid data files with it. | The data file update examples as a customer runs them, and the web examples that read a result with a license key. The tests of the update examples need none, as they update from a local stand-in for the Distributor. |
| `_51DEGREES_LICENSE_KEY_51DID` | The license key that reads results sealed with `_51DEGREES_RESOURCE_KEY_51DID` | The live 51Did tests |
| `_51DEGREES_LICENSE_KEY_BESPOKE` | A license key that carries every property | The Accept-CH tests of the cloud web examples |

## Settings

| Name | What it holds | Default when it is not set |
| --- | --- | --- |
| `_51DEGREES_CLOUD_ENDPOINT` | The address of the cloud service to call, ending `/api/v4/` | The public cloud service |
| `_51DEGREES_CLOUD_TIMEOUT_SECONDS` | How many seconds a Device Detection cloud console example waits for each request, as a whole number above 0. The packages do not read it. | Two seconds |
| `_51DEGREES_DD_PATH` | The path of a Device Detection data file | The free file in `cxx/data/device-detection` |
| `_51DEGREES_IPI_PATH` | The path of an IP Intelligence data file | The free file in `cxx/data/ip-intelligence` |
| `_51DEGREES_EVIDENCE_YAML` | The path of a YAML evidence file for the on-premise example tests | `20000 Evidence Records.yml` for Device Detection and `evidence.yml` for IP Intelligence, found by name under `cxx/data` |
| `_51DEGREES_EXAMPLE_HTTP_PORTS` | The HTTP port, or ports, a web example listens on | 5151 |
| `_51DEGREES_EXAMPLE_HTTPS_PORTS` | The HTTPS ports a web example listens on | 5001 and 5002 |
| `_51DEGREES_EXAMPLE_URL` | The address of a web example that is already running, which the browser test suite, [selenium-api-tests](https://github.com/51Degrees/selenium-api-tests), drives | The suite launches an example of its own |
| `_51DEGREES_EXAMPLE_LANG` | The language of the web example the browser test suite drives | `dotnet` |
| `_51DEGREES_JA4_HEADER` | The request header in which the Human Confidence JA4 gate example finds the visitor's JA4, set by the TLS terminator or load balancer in front of it | No JA4 is sent |
| `_51DEGREES_H2_HEADER` | The request header in which the Human Confidence JA4 gate example finds the visitor's HTTP/2 settings | No HTTP/2 settings are sent |
| `_51DEGREES_GA4_MEASUREMENT_ID` | The GA4 measurement ID, `G-...`, to which the Human Confidence step 1 gate example sends the level | Nothing is sent to GA4 |
| `_51DEGREES_GA4_API_SECRET` | A Measurement Protocol API secret for that GA4 stream, which stays on the gate's server | Nothing is sent to GA4 |
| `_51DEGREES_GA4_ENDPOINT` | The Measurement Protocol address the Human Confidence step 1 gate example sends to, such as Google's validation server, `https://www.google-analytics.com/debug/mp/collect` | `https://www.google-analytics.com/mp/collect` |
| `_51DEGREES_RUN_NETWORK_TESTS` | Set to 1 to let the agent signature tests fetch live key directories | The tests that need the network are skipped |
| `_51DEGREES_TEST_FILTER` | A pattern of the test assemblies the CI scripts run | Every test assembly |
| `_51DEGREES_ALLOW_VERSION_BUMP` | `true` to let a publish move a package's major or minor number, read by common-ci's version check | The move is refused |

## Build options

MSBuild reads these as properties, given as `-p:<name>=<value>`, in a
`Directory.Build.local.props` file beside the root `Directory.Build.props`, or
as environment variables. Each package's version is a build option too, named
`_51DEGREES_<package>_VERSION` in the root `Directory.Build.props` and listed
in `ci/packages.json`.

| Name | What it holds | Default when it is not set |
| --- | --- | --- |
| `_51DEGREES_REFERENCES` | `Project` to build against the projects of the other folders, `Package` to build against the published packages | `Package` |
| `_51DEGREES_BUILT_ON_CI` | `true` when CI builds, so that an on-premise engine package packs the native library of every platform | `false` |
| `_51DEGREES_WARNINGS_AS_ERRORS` | `true`, in any case, to make warnings errors: each project's `TreatWarningsAsErrors`, every C and C++ compiler and linker warning of the on-premise engines, and CMake's own warnings. Each CI script that builds sets it. Set it as an environment variable, as the native build reads it from there. | Warnings are shown and do not stop the build |

## CMake options

The `CMakeLists.txt` of each on-premise engine reads these, given as
`-D<name>=<value>`, and passes them on to `cxx/CMakeLists.txt`, which names
them.

| Name | What it holds | Default when it is not set |
| --- | --- | --- |
| `_51DEGREES_32BIT` | `ON` to build the native library for 32-bit x86 | `OFF` |
| `_51DEGREES_BUILD_DEVICE_DETECTION` | `OFF` in the IP Intelligence engine, so only IP Intelligence is built | `ON` |
| `_51DEGREES_BUILD_IP_INTELLIGENCE` | `OFF` in the Device Detection engine, so only Device Detection is built | `ON` |

## Secrets and variables only CI reads

The shared workflows pass on only `_51DEGREES_` names and the CI secrets on
their own list, so `CLOUD_STAGING_ENDPOINT` and `RESOURCE_KEY_BESPOKE_STAGING`
reach only the workflow that names them.

| Name | What it holds | Read by |
| --- | --- | --- |
| `CI_ACCESS_TOKEN` | The GitHub token the publish pushes tags and makes releases with | The Package job in `.github/workflows/publish.yml` |
| `NUGET_API_KEY` | The nuget.org key, from nuget.org trusted publishing | `ci/publish-package.ps1` |
| `STRONG_NAME_KEY_BASE64` | The strong name key, base64 | `ci/build-package.ps1` |
| `CODE_SIGNING_KEY_VAULT_URL` | The address of the code signing key vault | `ci/build-package.ps1` |
| `CODE_SIGNING_KEY_VAULT_CLIENT_ID` | The client id the package build signs in to the key vault with | `ci/build-package.ps1` |
| `CODE_SIGNING_KEY_VAULT_TENANT_ID` | The tenant of that client | `ci/build-package.ps1` |
| `CODE_SIGNING_KEY_VAULT_CLIENT_SECRET` | The secret of that client | `ci/build-package.ps1` |
| `CODE_SIGNING_KEY_VAULT_CERTIFICATE_NAME` | The name of the code signing certificate in the key vault | `ci/build-package.ps1` |
| `CLOUD_STAGING_ENDPOINT` | The address of the staging cloud service, ending `/api/v4/`. An organization variable. It has no default. | `.github/workflows/cloud-human-confidence.yml`, and the Human Confidence tests in the `CloudStaging` category |
| `RESOURCE_KEY_BESPOKE_STAGING` | A resource key that carries every property and that the staging cloud resolves. An organization secret. | `.github/workflows/cloud-human-confidence.yml`, and the Human Confidence tests in the `CloudStaging` category |
| `LIVE_CLOUD_TESTS` | `false` on a build entry that leaves out the live cloud tests. `ci/setup-environment.ps1` sets it from `LiveCloudTests` in `ci/options.json`, and removes the resource keys there too. | The tests that run the cloud web examples, which skip when it is `false` |
| `CACHE_ENCRYPTION_KEY` | The key common-ci's fetch-assets action decrypts its shared daily copy of the data files with. An organization secret. | The Fetch the data files step in `.github/workflows/examples-published.yml` |

## Names other tools define

These are read or set under the name the tool gives them.

| Name | Defined by |
| --- | --- |
| `ASPNETCORE_URLS` | ASP.NET Core |
| `CHROME_BIN` | Chrome and the tools that start it |
| `CHROMEWEBDRIVER` | The GitHub runner images |
| `DOTNET_CLI_TELEMETRY_OPTOUT` | The .NET SDK |
| `DOTNET_MultiCoreJitMinNumCpus` | The .NET runtime |
| `DOTNET_NOLOGO` | The .NET SDK |
| `GITHUB_ACTIONS` | GitHub Actions |
| `GITHUB_JOB` | GitHub Actions |
| `GITHUB_STEP_SUMMARY` | GitHub Actions |
| `PATH` | The operating system |
| `ProgramFiles` | Windows |
| `PSModulePath` | PowerShell |
| `RUNNER_TEMP` | GitHub Actions |
| `SE_SKIP_DRIVER_IN_PATH` | Selenium |
| `windir` | Windows |
| `XDG_CACHE_HOME` | The XDG Base Directory Specification |
