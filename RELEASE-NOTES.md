# Release notes

## First release from this repository

The packages that used to come from eight repositories now come from this one:
`FiftyOne.Common`, `FiftyOne.Caching`, the `FiftyOne.Pipeline.*` and
`FiftyOne.Did*` packages, `FiftyOne.DeviceDetection*`, `FiftyOne.IpIntelligence*`
and `FiftyOne.Geolocation*`. Package ids are unchanged. Consumers upgrade as for
any other version.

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

### Names of environment variables and build options

Every environment variable that the packages, examples and tests read, and
every build option, has a name that starts `_51DEGREES_`, and
[environment-variables.md](environment-variables.md) lists them all.
These changes can break code or scripts that name the old ones:

- `FiftyOne.Pipeline.CloudRequestEngine` no longer has
  `Constants.FOD_CLOUD_API_URL`, and `FiftyOne.Did` no longer has
  `DidClient.EndpointEnvironmentVariable`. Both held a variable name that
  neither package reads. The cloud address is read from
  `_51DEGREES_CLOUD_ENDPOINT`, as before.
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