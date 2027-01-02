# CI

The scripts here are what the shared 51Degrees workflows call, in the order
the [common-ci](https://github.com/51Degrees/common-ci) README describes.
[`packages.json`](packages.json) lists the NuGet packages, with their
folders, the packages each depends on and the property holding each one's
version. A package packed from a nuspec names it in `Nuspec`. Its
`NotDeclared` lists the third party packages its projects reference that the
nuspec leaves out on purpose, with the reason, as `{"<id>": "<reason>"}`.
[`families.json`](families.json) lists the folders that came from separate
repositories, with the solutions each builds. `packages.ps1` reads both and
holds the rest of what is particular to this repository, which is the native
engines and the examples.

## Versions

Each NuGet package has its own version, continuing from the version it last
published. A package is published when a file that counts under its folders
changed since its last tag, and so is every package that depends on it, so
that it requires the new version. Documentation, tests and examples do not count,
which common-ci's plan decides, and nor does a project file or nuspec whose
only changes are to package metadata such as the description or links, which
[`release-plan-filter.ps1`](release-plan-filter.ps1) decides. NuGet takes the lowest version that meets a requirement, so a fix
reaches the users of a dependent only when the dependent is published too.
Each is published at its next patch version and tagged `<package>/<version>`,
for example `FiftyOne.Pipeline.Core/4.5.131`. Until a package has a tag of its
own, it continues from its family's last tag, such as `pipeline/4.5.130`,
which every package of the family was last published at. The publish tags it
at that commit in its own checkout only, and pushes only the tags of the
packages it releases.
common-ci's
[`steps/release-plan.ps1`](https://github.com/51Degrees/common-ci/blob/main/steps/release-plan.ps1)
works out the plan from `packages.json`, and the publish prints it. The run's
single version, which the shared workflow asks for, is that of
`FiftyOne.Pipeline.Core`. After a publish, a pull request records the
published versions in the root `Directory.Build.props`, one property for each
package, which is what Package mode restores against.

The scripts only ever move the patch number. A major or minor version moves
only by a tag pushed by hand, such as `FiftyOne.Pipeline.Core/4.6.0`, after
which the patch numbers follow it.

`packages.Tests.ps1` checks `packages.json` and the version properties against the project files, and runs common-ci's release plan on a throwaway repository. It needs Pester 5 or later and, for the plan, a checkout of common-ci in a folder named `common-ci` beside this repository, without which those tests are skipped. From the repository root:

```
Invoke-Pester ci/packages.Tests.ps1, ci/release-plan-filter.Tests.ps1
```

`bare-sites.Tests.ps1` tests the functions `test-bare-sites.ps1` uses, which don't need the .NET Framework. [`.github/workflows/ci-script-tests.yml`](../.github/workflows/ci-script-tests.yml) runs every `ci/*.Tests.ps1` this way on Linux and Windows, for a pull request that changes `ci` and a push to `rc` or `main`.

## What runs where

| Script | Pull request | Publish |
| --- | --- | --- |
| `fetch-assets.ps1` | Data files into the `cxx` data submodules | Same |
| `setup-environment.ps1` | The data file paths, the https certificate and the browser driver settings | Same |
| `build-project.ps1` | Every family and the examples, Project mode, and on the x64 msbuild job the pages of the .NET Framework sites. That job first checks that every nuspec declares what its projects reference | |
| `check-pull-request.ps1` | That every nuspec declares what its projects reference, whichever files change, through `.github/workflows/check-pull-request.yml` | |
| `run-unit-tests.ps1` | The library tests | |
| `check-tests-ran.ps1` | Called by `run-unit-tests.ps1`, fails when a results file has no tests | |
| `get-next-package-version.ps1` | | Prints the plan, each package's last and next version and why it is or is not released |
| `release-plan-filter.ps1` | | Called by the plan, leaves out a project file or nuspec whose only changes are to package metadata |
| `package-update-required.ps1` | | Whether the plan releases any package |
| `check-version-bump.ps1` | | Refuses a package whose major or minor number moves |
| `build-package-requirements.ps1` | | The native libraries, one job per platform |
| `build-package.ps1` | | Packs the packages the plan releases, signs once |
| `install-package.ps1` | | Rebuilds the examples against the packages |
| `run-integration-tests.ps1` | The example tests and the Selenium contract | Same, against the packages |
| `test-bare-sites.ps1` | Called by `run-integration-tests.ps1` on the Windows x64 msbuild job. Packs FiftyOne.Pipeline.Web and its FiftyOne dependencies from the branch, then tests it as a publish would. A nightly or publish that builds no FiftyOne.Pipeline.Web package packs it from the branch in the same way | Called by `run-integration-tests.ps1` on Windows. Installs FiftyOne.Pipeline.Web into bare .NET Framework sites by PackageReference and by packages.config, and fails unless each serves a page and the 51Degrees JavaScript |
| `run-performance-tests.ps1` | The console examples, and the web overhead with the User-Agents `evidence-user-agents.ps1` writes from the YAML evidence | Same |
| `publish-package.ps1` | | Pushes, tags each package in one push, opens the versions pull request |

[`.github/workflows/examples-published.yml`](../.github/workflows/examples-published.yml)
tests the examples against the packages a customer installs today. It runs
nightly, by hand, from another workflow through `workflow_call`, and on a pull
request that changes it, its scripts, or `unreleased-examples.json`.
`build-examples-against-published.ps1` asks nuget.org for the newest listed
version of every package in `packages.json`, changes the references of the
pipeline and location examples and their tests from the package projects to
those packages in its own checkout, and builds every example and example test
in Package mode at those versions. It fails on any warning, when a FiftyOne
package the restores resolved is not at the listed version, and when a
package project was built. `test-examples-against-published.ps1` fails when a
key or free data file the tests read is missing, runs the example tests as
`run-integration-tests.ps1` does on the free data files, and lists every test
that did not pass in the job summary.
An example or test that needs a change not yet released goes in
`unreleased-examples.json`, with the last version that doesn't have the change.
`get-left-out-examples.ps1` leaves it out until a later version is published, and
the job summary names it.

`select-options.ps1` chooses the entries a pull request runs. The standard set
is `Ubuntu_x64_Release`, with the Selenium contract, and `Windows_x64_Release`,
the only build of the .NET Framework projects. Both leave out the IP
Intelligence tests that load the Enterprise data file and the web example
tests, but still run each IP Intelligence example with no settings on the free
data files (the `WithoutSettings` category) and that assembly's `Unit` tests,
which need no data file. Every entry leaves out the Human Confidence tests in
the `CloudStaging` category, which need the staging cloud.
`run-integration-tests.Tests.ps1` checks this with Pester 5 or later. A native
change adds Linux ARM and Windows x86, an IP Intelligence change
runs the Enterprise tests, a web change runs the web example tests on Linux, and
a change outside the package folders adds every entry but macOS. macOS and
performance run only when `rc` itself or the release pull request is built,
which `.github/workflows/release-pull-request.yml` does on every entry.
`select-options.Tests.ps1` tests the selection, run with Pester 5 or later.

A test that measures something, such as the memory an engine keeps after it is
disposed, writes a line starting `Build log: ` to its output. The output of a
test that passes is kept only in its results file, so `run-test-lanes.ps1`
ends by printing those lines, which `build-log-lines.ps1` reads from the
results files, and each job's log then holds what its runner measured.
`build-log-lines.Tests.ps1` tests the reading, run with Pester 5 or later.

The workflows pass the secrets to the shared workflows with `secrets: inherit`,
and each job exports every `_51DEGREES_` secret and organisation variable
under its own name, with nothing copied from one name to another. The signing
secrets reach only the job that builds the packages, and the publishing ones
only the job that publishes. Each test reads the key it needs by its name.
The resource keys and the license keys are organization secrets:

- `_51DEGREES_LICENSE_KEY`, the data license. The shared `fetch-assets.ps1`
  downloads `TAC-HashV41.hash` and `51Degrees-EnterpriseIpiV41.ipi` from the
  Distributor with it, and fails naming it when it is not set. The data file
  update example tests read it too.
- `_51DEGREES_RESOURCE_KEY_BESPOKE`, the resource key that carries every
  property, for the live cloud tests. A test that runs a cloud example gives
  it this key as `_51DEGREES_RESOURCE_KEY`, the name a customer sets, which
  no job sets. `run-integration-tests.ps1` does the same for the cloud example
  that the Selenium contract runs against.
- `_51DEGREES_RESOURCE_KEY_BASIC`, `_51DEGREES_RESOURCE_KEY_51DID` and
  `_51DEGREES_LICENSE_KEY_51DID`, for the live 51Did tests. The license key
  reads only results sealed with the 51Did resource key.
  `.github/workflows/cloud-51did.yml` runs those tests on their own, nightly,
  with the same names.
- `_51DEGREES_LICENSE_KEY_BESPOKE`, for the Accept-CH tests of the cloud web
  examples, which ask for one SetHeader property each with `values`.
- `_51DEGREES_CLOUD_ENDPOINT`, an organisation variable naming the cloud the
  tests and examples call. When it is not set they call the public cloud, as
  a customer's copy does.

A live cloud test with no key skips and names the variable it needs.

The shared workflows never receive `CLOUD_STAGING_ENDPOINT` or
`RESOURCE_KEY_BESPOKE_STAGING`, because common-ci passes on only `_51DEGREES_`
names and the CI names on its own list, such as `CI_ACCESS_TOKEN`, and these
two are neither. `CLOUD_STAGING_ENDPOINT`, an organization variable, names the
staging cloud, and `RESOURCE_KEY_BESPOKE_STAGING`, an organization secret, is
a resource key that carries every property and that the staging cloud
resolves.
The Human Confidence tests in the `CloudStaging` category check what the
production cloud does not serve yet, so they call the staging cloud with those
names and `_51DEGREES_RESOURCE_KEY_BASIC`. `run-integration-tests.ps1` leaves
that category out, and
[`.github/workflows/cloud-human-confidence.yml`](../.github/workflows/cloud-human-confidence.yml)
runs it nightly and on a pull request that changes the Human Confidence
example or its tests. The step fails when a name is empty, and unless each
target framework of the test project wrote one results file in which both
staging tests passed. `cloud-human-confidence.Tests.ps1` tests the step's
script, run with Pester 5 or later.

`build-package.ps1` reads the strong name key as
`STRONG_NAME_KEY_BASE64` and the code signing key vault as the
five `CODE_SIGNING_KEY_VAULT_` names, and stops naming the first one that is
not set. It writes the strong name key to `51Degrees.snk`, and each project
signs with the private key only when that file is there, so every other build
public signs with `51Degrees.publickey`, as a local build does. The Package
job in `.github/workflows/publish.yml` gets its NuGet key from nuget.org
trusted publishing and gives it to `publish-package.ps1` as
`NUGET_API_KEY`, with `CI_ACCESS_TOKEN` for git and
the GitHub releases.

`run-unit-tests.ps1` and `run-integration-tests.ps1` each begin by running
`start-chrome-once.ps1`, which asks the Chrome driver for its version and
starts Chrome once, headless, and then runs one session through the driver as
a browser test does (the driver started and ready, a session, a blank page and
the session ended), printing how long each part took. The first start of
Chrome and the first driver session on a runner take many times longer than
the ones after them, so both are made before the browser tests and count
against no test's limit. A part that takes more than 300 seconds is stopped,
and one that fails is reported, both as warnings, and the tests then run as
they would have. `start-chrome-once.Tests.ps1` tests it with stand-ins for
Chrome and the driver, run with Pester 5 or later.
