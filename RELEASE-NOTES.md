# Release notes

## First release from this repository

The packages that used to come from eight repositories now come from this one:
`FiftyOne.Common`, `FiftyOne.Caching`, the `FiftyOne.Pipeline.*` and
`FiftyOne.Did*` packages, `FiftyOne.DeviceDetection*`, `FiftyOne.IpIntelligence*`
and `FiftyOne.Geolocation*`. Package ids are unchanged. Consumers upgrade as for
any other version.

### .NET 10 in place of .NET 8 and .NET 9

Microsoft's support for .NET 8 and .NET 9 ended on 10 November 2026, as its
[support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)
says, and .NET 10 is supported until 14 November 2028. Every package that had a
.NET 8 build has a .NET 10 build instead. Every .NET Standard build stays, so
.NET Framework applications are not affected. The examples and tests that
targeted .NET 8 target .NET 10.

These changes can break an application on .NET 8 or .NET 9:

- `FiftyOne.Did`, `FiftyOne.Pipeline.Web`, `FiftyOne.DeviceDetection.RobotsTxt`
  and `FiftyOne.DeviceDetection.RobotsTxt.Cloud` have no .NET Standard build,
  so a .NET 8 or .NET 9 application can no longer install them. Move the
  application to .NET 10 to take this release.
- `FiftyOne.Pipeline.Engines`, `FiftyOne.Pipeline.AgentSignature` and
  `FiftyOne.DeviceDetection.PropertyKeyed` give a .NET 8 or .NET 9 application
  their .NET Standard build, the one .NET Framework applications use. In that
  build `FiftyOne.Pipeline.Engines` reads JSON with Newtonsoft.Json and
  decompresses data files with SharpZipLib, which it brings as dependencies,
  and the agent signature element reads JSON with Newtonsoft.Json and verifies
  RSA-PSS signatures with BouncyCastle.

### Data files are loaded by published date

The Device Detection Hash and IP Intelligence on-premise engines load a watched
or downloaded data file only when it was published on a later day than the data
they have loaded. The modification time of the file does not decide it.

These changes can need action in an application that updates its data files:

- `CheckForUpdate` requests the data update URL when there is one, and does not
  look at a file put in place. An application with a License Key, or with an
  update URL of its own, that puts a file in place gets `AUTO_UPDATE_NOT_NEEDED`
  when the server has nothing newer, and the file is not loaded. When the server
  has data newer than the loaded data, the download replaces the file put in
  place, even when that file is later still. To load such a file, leave the file
  system watcher on with automatic updates on, and it is loaded when it arrives.
  Or set `Configuration.DataUpdateUrl` of the engine's data file to null once the
  engine is built, and `CheckForUpdate` looks at the file. Update polling then
  downloads nothing either.
- With no data update URL, `CheckForUpdate` loads a file put in place when it
  was published later, and returns `AUTO_UPDATE_NOT_NEEDED` when it was not. It
  does so with the file system watcher on too. The 51Degrees Distributor's own
  URL with no License Key counts as no URL, so an application on the free Lite
  data file makes no request. An engine of your own that gives no published date
  loads the file when it was written after the engine's temporary copy.
- When the update fails after a file was put in place, `CheckForUpdate` logs the
  error and returns its status, such as `AUTO_UPDATE_HTTPS_ERR`, if the file
  system watcher is off and the engine uses a temporary copy. Otherwise it
  throws a `DataUpdateException`. `DataUpdateService` has a second
  `CheckForUpdate`, with an `out Exception` parameter, which gives the caller
  every failure of the check and does not throw or log it.
- To load the file in place whatever its published date is, call the engine's
  `RefreshData` with the identifier of the data file.
- To go back to an older data file and stay on it, turn off the update on
  start-up with `SetDataUpdateOnStartup(false)` and automatic updates with
  `SetAutoUpdate(false)`, put the file in place, and restart the application.
  With either of them on, a newer download replaces the older file.
  `CheckForUpdate` can still download a newer file.
- With the update on start-up on, each start asks the data update URL for a
  download, also when there is a data file on disk and the file system watcher
  is off. The start waits for the answer and for any download, and a newer
  download replaces the data file. When the update fails, the engine starts
  from the data file on disk and a warning is logged. To start without a
  request, use `SetDataUpdateOnStartup(false)`.

### Changes carried from the C and C++ code

The on-premise engines build from [51degrees-cxx](https://github.com/51Degrees/51degrees-cxx),
which replaces the separate device-detection-cxx and ip-intelligence-cxx
repositories. These changes arrive with it.

IP Intelligence:

- An IPv4-mapped IPv6 address such as `::ffff:8.8.8.8` gets the same answers as
  `8.8.8.8`, in every text form and as 16 bytes, as the
  [address forms section of the specification](https://github.com/51Degrees/specifications/blob/main/ip-intelligence-specification/pipeline-elements/ip-intelligence-on-premise.md)
  describes. `::8.8.8.8` and `64:ff9b::8.8.8.8` stay IPv6 addresses.
  ([51degrees-cxx#55](https://github.com/51Degrees/51degrees-cxx/pull/55))
- An address below the lowest key in a graph gets no value for that graph's
  properties rather than the answer for an unrelated network. A property that
  is mandatory with a default reads as that default. (51degrees-cxx#55)
- The Balanced performance profile keeps in memory what the named required
  properties need, so naming properties gives faster lookups.
  ([51degrees-cxx#49](https://github.com/51Degrees/51degrees-cxx/pull/49))

Device Detection:

- A single header longer than `maxMatchedUserAgentLength`, 500 bytes by
  default, is ignored rather than matched on.
  ([51degrees-cxx#19](https://github.com/51Degrees/51degrees-cxx/pull/19))
- `DeviceId` can be named as a required property, and naming it alongside
  properties that do not cover every component gives the full id rather than
  zeros. ([51degrees-cxx#21](https://github.com/51Degrees/51degrees-cxx/pull/21))
- A data file holding two header names that differ only in case, such as the
  Lite file published in March 2022 with both `x-Device-User-Agent` and
  `X-Device-User-Agent`, gives answers, because the two names now share one
  header. A data file with a header name the data set cannot use fails to load
  with `CORRUPT_DATA`.
  ([51degrees-cxx#249](https://github.com/51Degrees/51degrees-cxx/pull/249))
- A pseudo header whose name has one segment gets every header it needs.
  ([51degrees-cxx#253](https://github.com/51Degrees/51degrees-cxx/pull/253))

Both products:

- A data file reload that fails leaves the data set in use and reports the
  failure, so the engine goes on answering from the old data. `RefreshData`
  throws as before, now with the status message.
  ([51degrees-cxx#60](https://github.com/51Degrees/51degrees-cxx/pull/60))
- A rejected data file reports `INCORRECT_VERSION` or `CORRUPT_DATA`, and the
  corrupt data message asks to check the file is complete and uncompressed.
  ([51degrees-cxx#35](https://github.com/51Degrees/51degrees-cxx/pull/35))
- A value or property with no description or URL gives an empty string, where
  data files since June 2025 gave the first string in the file.
  ([51degrees-cxx#37](https://github.com/51Degrees/51degrees-cxx/pull/37))
- A start or reload with no memory left for the data set's handle reports
  insufficient memory, and after a reload that fails this way the data set in
  use stays in use.
  ([51degrees-cxx#258](https://github.com/51Degrees/51degrees-cxx/pull/258))
- Reading the values of a profile that cannot be read throws an
  `ApplicationException` saying why, for example that every entry in the
  profiles cache is in use.
  ([51degrees-cxx#257](https://github.com/51Degrees/51degrees-cxx/pull/257))

### Changes in the .NET code

- `Pipeline.Process` on a disposed pipeline throws `ObjectDisposedException`,
  as `FlowData.Process` has always documented.
- One data refresh of the on-premise Device Detection Hash engine or IP
  Intelligence engine runs at a time. A `RefreshData` call made while another
  refresh of the same engine is in progress, from any thread or from the data
  update service, waits for it to finish. `RefreshCompleted` is raised once the
  refresh has finished and the engine has released its refresh lock, so the
  events of two refreshes can arrive in either order.
- `IDataFilePublishedDateEngine` is a new interface in
  `FiftyOne.Pipeline.Engines`. The Device Detection Hash and IP Intelligence
  on-premise engines implement it, and read the published date from a data
  file's header without loading the file. A watched or downloaded data file is
  loaded only when that date is a later day, in UTC, than that of the loaded
  data. Otherwise the check is reported as `AUTO_UPDATE_NOT_NEEDED`, the file
  and both dates are logged at information level, and a download does not
  replace the data file. Data downloaded into memory is loaded. An engine of
  your own that does not implement the interface has every such file loaded.
- A watched or downloaded data file whose header cannot be read, or whose
  published date is empty or is not a day of the calendar, is not loaded by an
  engine that implements `IDataFilePublishedDateEngine`. The engine keeps its
  data, a download does not replace the data file, and the check is reported as
  `AUTO_UPDATE_UNKNOWN_ERROR`. `CheckForUpdate` throws `DataUpdateException`
  with that status. For a file put in place it logs the error and returns the
  status instead when the file system watcher is on, when the engine uses no
  temporary copy, or when the file wasn't written after that copy. The header
  is tried 10 times over about two seconds first, as a refresh is, so a file
  that is still being copied can be completed.
- A watched data file that cannot be opened, because it is in use or the
  process has no permission to read it, is waited for. The check is reported as
  `AUTO_UPDATE_TIMEOUT` when it still cannot be opened after 10 minutes.
- The update on start-up of the Device Detection Hash and IP Intelligence
  on-premise engines compares the published date of the downloaded file with
  that of the data file on disk. When the download is not newer, or its header
  cannot be read, it is not saved and the engine loads the file on disk. When
  there is no file on disk, a download whose header cannot be read fails the
  start-up and is not saved. A file on disk that cannot be opened is not
  replaced. An engine builder of your own can override
  `GetPublishedDateFromFile` to have the same.
- The `If-Modified-Since` header of a request for an update is the published
  date of the loaded data. At the update on start-up it is the date in the
  header of the data file on disk. When that date is not known the request has
  no such header, so an engine of your own whose data has no published date
  downloads the whole file at each check.
- A downloaded data file is written beside the data file and then renamed over
  it, so a write that stops part way leaves the data file as it was. If the
  file can't be written there or renamed, for example because the process has
  no permission to create files in the folder, the download is copied over the
  data file as in earlier releases. That's also done when the data file's path
  is a symbolic link, so the link stays. If the copy fails too, the check is
  reported as `AUTO_UPDATE_NEW_FILE_CANT_RENAME`.
- The on-premise engine projects build the native library for the machine's
  architecture when built as AnyCPU, so they build from any solution.
- The test helpers find the data files in the `cxx` data folders.
- The built in HumanConfidence derived property script is version 0.10.0.
  HumanConfidence is High, Medium or Low, and never Unknown. With on-premise
  device detection it has no value until the 51Degrees JavaScript has run,
  with a message naming the properties that could not be read. Treat a
  HumanConfidence with no value as not established, rather than as any of the
  three answers.
- A derived property script that compares a property with `true` or `false`
  reads the string the element stored, where the element offers it, as a
  comparison with text already did. On-premise device detection offers it, so
  there a stored Unknown or N/A gives no value where it read as `false`. Other
  element data, such as that of cloud device detection, is read as before.
- With on-premise device detection, a derived property script that compares a
  property with text or with `true` or `false` reads a value another element
  set for that property, such as a script that replaces it, as every other
  caller does, where it read the string the data file holds.
- The packages that read YAML, `FiftyOne.Pipeline.DerivedProperty` and
  `FiftyOne.Pipeline.Translation`, use YamlDotNet 18.1.2, whose assembly
  version is 18.0.0.0. An application that pins an earlier YamlDotNet, or a
  .NET Framework application with a binding redirect for it, raises them to
  match. A derived property script nested more deeply than YamlDotNet reads is
  refused as not valid, as any other script that cannot be read is.

### Names of environment variables and build options

Every environment variable that the packages, examples and tests read, and
every build option, has a name that starts `_51DEGREES_`, and
[environment-variables.md](environment-variables.md) lists them all.
`Constants.FOD_CLOUD_API_URL` in `FiftyOne.Pipeline.CloudRequestEngine` and
`DidClient.EndpointEnvironmentVariable` in `FiftyOne.Did` are obsolete. Each
now holds `_51DEGREES_CLOUD_ENDPOINT`, the variable both packages read the
cloud address from, so code that sets the variable through them still
reaches the packages. Use `Constants.CLOUD_ENDPOINT_ENV_VAR` and
`DidClient.CloudEndpointEnvironmentVariable` in new code.

These changes can break code or scripts that name the old ones:

- The packages no longer read the `FOD_CLOUD_API_URL` environment variable,
  which the last release read for the cloud address when
  `_51DEGREES_CLOUD_ENDPOINT` was unset or empty. Set
  `_51DEGREES_CLOUD_ENDPOINT` instead. The value of a constant is copied into
  the code that uses it when that code is compiled, so code compiled against
  the last release still sets `FOD_CLOUD_API_URL` through either constant
  until it is compiled again.
- The examples read each setting under one name only. The resource key is
  `_51DEGREES_RESOURCE_KEY`, and the Device Detection examples no longer take
  the key from another variable whose name starts with it. The evidence file
  of the on-premise examples is `_51DEGREES_EVIDENCE_YAML`, and the port of the
  Human Confidence and creator context web examples is
  `_51DEGREES_EXAMPLE_HTTP_PORTS`, as in the other web examples. The examples'
  shared code no longer has the constants that held other names.
- The build options are `_51DEGREES_REFERENCES`, in place of
  `FiftyOneReferences`, and `_51DEGREES_BUILT_ON_CI`, in place of
  `BuiltOnCI`, and each package's version property is
  `_51DEGREES_<package>_VERSION`, such as `_51DEGREES_PIPELINE_CORE_VERSION`
  in place of `FiftyOnePipelineCoreVersion`. A `Directory.Build.local.props`
  that sets the old name needs the new one.

### Code written for the last release

Code written for the last release keeps compiling and starting. Where this
release would otherwise throw, it goes on and logs one warning.

- Data updates with License Keys that hold several products ask for the
  product of the loaded data file when the Distributor lists it. When no
  product is known, as for an update on start-up, or the product is not
  listed or is refused, they ask for the first product listed, as the last
  release got, and log a warning naming it. The warning is logged once for
  each data file, and again only when another product is taken. Name the
  product with `FiftyOneUrlFormatter` or a `Product` in the data update URL
  to choose another.
- A Pipeline whose usage sharing element is not the last Flow Element, or is
  in a parallel group, is built with one warning. The builders that add usage
  sharing add it last.
- The Agent Signature Element ignores, with one warning, a registry address
  that is not HTTPS, carries user information or is written as a private
  address. The warning leaves out the address's user information and query.
  No agent card properties come from such a registry.
- An Agent Signature Element built from an `AgentSignatureConfiguration`
  given to its constructor uses each period as given, as the last release
  did, so `Timeout.InfiniteTimeSpan` as `WaitBudget` or `FetchTimeout` still
  means no limit and a `MaxLifetime` longer than a year still applies. Where
  a period is one .NET cannot work with, the element uses another for itself,
  logs one warning and leaves the configuration unchanged. A `WaitBudget` or
  `FetchTimeout` below -1 ms, counted in whole milliseconds as .NET counts
  it, uses the default, where the last release threw from each request that
  waited for a key directory or failed every key directory fetch. A
  `FetchTimeout` longer than .NET accepts, about 49.7 days on .NET 8 and later
  and 24.8 days on .NET Framework, uses the longest it accepts, so key
  directories are still fetched where the last release failed every fetch. A
  `WaitBudget` longer than about 24.8 days uses that, as the last release did
  without a warning. A `CacheLifetime` or `ClockSkew` too large for the
  element's time arithmetic is held to the largest it can use. The builder's
  setters still refuse a negative period or one longer than a year, as they
  did.
- `AddFiftyOne` turns on Razor runtime compilation for the app's views, as the
  last release did, so an app whose own views rely on it keeps working. That
  loads the Razor compiler when the app starts and puts the compilation
  reference assemblies in the app's publish output. The FiftyOneJS view is
  compiled into the package and is not compiled when the app runs.
  `FiftyOne.Pipeline.Web` depends on
  `Microsoft.AspNetCore.Mvc.Razor.RuntimeCompilation` and
  `Microsoft.Extensions.FileProviders.Embedded` at the versions the last
  release gave. Microsoft marks the runtime compilation types obsolete from
  .NET 10 (warning ASPDEPR003, see https://aka.ms/aspnet/deprecate/003), and
  `AddFiftyOne` turns runtime compilation on all the same. An app's build
  shows that warning only where the app's own code names one of those types,
  such as `MvcRazorRuntimeCompilationOptions`.
- The file system watcher runs only while automatic updates are enabled, as
  in the last release, whatever `SetDataFileSystemWatcher` is set to. A
  watcher that cannot be created is logged as a warning and the engine goes
  on without it.
- `UseLazyLoading(int)` reads the number as seconds, as the last release did.

### The 51Did client

The cloud's 51Did endpoints take `sealedResult` and `transaction` in place of
`result` and `challenge`, and answer with `status` and the Human Confidence
Value a 51Did carries. `FiftyOne.Did` sends and reads the new names. Code
written for the last release builds and runs as before, with obsolete warnings,
except where the cloud answers with a redirect (the last item below).

- `DidClient.RedeemSealedResultAsync` takes `sealedResult` and `transaction`.
  `RedeemAsync` is obsolete and makes the same call. Both send each value under
  its new name and its old one, so they work against every cloud release.
- `RedeemResult.Outcome` says what happened at redemption: `Success`,
  `Expired`, `Replayed`, `Unconfirmed` or `Unreadable`. The `Expired`,
  `Replayed`, `Unreadable` and `Unconfirmed` members of `ContextOutcome` are
  obsolete. They keep their values and are still read.
- `RedeemResult.HumanConfidence` and the new `DidClient.VerifyDetailedAsync`
  give the Human Confidence Value a 51Did carries (`High`, `Medium`, `Low` or
  `Absent`) to a client holding a License Key valid for Human Confidence, and
  `HumanConfidenceNullReason` says why there is none.
- `VerifyAsync` reads `valid` only from a 200, so a 400 is invalid whatever
  its body says.
- A `DidClient` created without an `HttpClient` of its own does not follow
  redirects, so a redirect answer from the cloud is a failure and every call
  raises `HttpRequestException` for it. A `DidClient` given an `HttpClient`
  follows that client's own setting, which should not follow redirects.
