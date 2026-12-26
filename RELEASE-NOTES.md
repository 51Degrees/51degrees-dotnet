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
  build `FiftyOne.Pipeline.Engines` reads JSON with the System.Text.Json
  package and decompresses data files with SharpZipLib, which it brings as
  dependencies, and the agent signature element reads JSON with the
  System.Text.Json package and verifies RSA-PSS signatures with BouncyCastle.

### System.Text.Json in place of Newtonsoft.Json

The packages, examples and tests no longer use Newtonsoft.Json or
Newtonsoft.Json.Schema. They read and write JSON with System.Text.Json, which
is part of .NET 10 and comes as a package for the .NET Standard builds.

These changes can affect an application on .NET Framework:

- A .NET Framework application needs binding redirects for System.Text.Json
  and System.Runtime.CompilerServices.Unsafe, and for the other packages
  System.Text.Json depends on where their versions differ. SDK-style projects
  generate them by default. Other projects generate them with
  `AutoGenerateBindingRedirects` set to `true`, or list them in `Web.config`
  or `App.config`. The redirects for Newtonsoft.Json and
  Newtonsoft.Json.Schema that the examples carried are no longer needed.
- `FiftyOne.Pipeline.Web` validates a JSON configuration file with
  JsonSchema.Net, which it brings as a dependency, in place of
  Newtonsoft.Json.Schema, which the application had to add itself. A file
  the schema refuses still throws `PipelineConfigurationException`, with
  every finding in the inner exception's message rather than only the first.
  JsonSchema.Net is held below 7.3, because later versions need a later
  System.Text.Json than 8, so the application keeps System.Text.Json 8.

These changes can break an application on any platform:

- `CloudJsonConverter`, the converters in `FiftyOne.Pipeline.JsonBuilder.Converters`,
  the `JsonBuilderElement` constructor and
  `JsonBuilderElementBuilder.SetJsonConverters` use System.Text.Json's
  `JsonConverter`. A converter written for Newtonsoft.Json must be rewritten
  for System.Text.Json. A converter added to the JSON builder is used for any
  type it converts, and the builder copies the JSON it writes into its own
  text.
- A cloud engine's values that are JSON objects are
  `Dictionary<string, object>` where they were Newtonsoft.Json's `JObject`. A
  string that looks like a date stays a string, and an integer too large for
  `Int32` is an `Int64`.
- A response from the cloud service, or a configuration file, that is not
  valid JSON throws System.Text.Json's `JsonException` where it threw
  Newtonsoft.Json's `JsonReaderException`. JSON with single quotes is not
  valid.
- The JSON builder's text is the same as before.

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
