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
  RSA-PSS and ECDSA P-256 signatures with BouncyCastle.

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
- The agent signature element sets `IsCrawler` to true in the device detection
  results for a request that carries a Web Bot Auth signature, being both
  `Signature` and `Signature-Input` with at least one signature input, an Inner
  List as RFC 9421 section 4.1 has it, whose `tag` is the String
  `"web-bot-auth"` and not a Token, and whose label is also in `Signature` with
  a Byte Sequence value as section 4.2 has it, whether or not the signature
  verifies. HumanConfidence then gives Low through its
  crawler rule, except that with on-premise device detection it still has no
  value until the 51Degrees JavaScript has run, as above, so there a signed
  request that runs no JavaScript gets no value. A pipeline that already has
  device detection before the agent signature element gets this with no change.
  The element has to come after device detection and outside any parallel group.
  It writes one warning, as the pipeline is built, when device detection comes
  after it or is in the same parallel group, and the pipeline is still built.
  Where device detection loads its results lazily, the
  element waits for them as reading a property does, and sets nothing if that
  wait times out, is canceled or fails.
- The agent signature element takes the `tag` parameter as a String only. A
  signature whose `tag` is a Token is not checked, and is Invalid with the
  reason `TagMismatch`. A key directory response is checked only when its
  signature's tag is the String `"http-message-signatures-directory"`, and
  is otherwise used as an unsigned response is.
- A key directory response's `Content-Digest` is checked over the body
  whenever it has a `sha-256` member, whether or not the response is signed,
  and a digest that does not match means the directory is not used. A
  `Content-Digest` or `Signature-Input` that cannot be read no longer counts
  against the response. Where a readable `Signature-Input` carries the
  directory tag, the `Signature` member for that label must be read and check
  out, or the directory is not used. A `Signature` under any other tag is no
  longer read.
- A request waits for its fetches for one wait budget in all, counted from
  its first wait. Before, each signature waited a budget of its own for the
  key directory and another for a registry's agent card, so a request with
  three signatures could wait six. A request with several signatures can now
  read Timeout sooner, where a later signature would otherwise have found its
  directory in time. The wait for a registry's agent card comes last, after the
  key directory of every signature checked, and only for the signature the
  request reports. Where the budget runs out first, the card's properties have
  no value and the signature's status stands.
- The warning for the first Timeout of a key directory gives the time the
  request waited for it. Where the wait budget has no limit and the request is
  canceled, it gives no time.
- A key directory, a key set, or an agent card whose fetch fails is logged as a
  warning once for each address and kind of document, and at debug level after
  that. At most 1,000 agent cards that requests name are warned of, 1,000 that
  registries name, and 1,000 of the others. The failure of an agent card that a
  request names is one line, where it was two. The addresses are forgotten
  every 60 minutes, so one that still fails after that is a warning again. An
  address the element does not fetch, because the address itself, the addresses
  its name resolves to, or the address an agent card names may not be fetched,
  is logged at debug level and does not count toward the 1,000. A client set
  with `SetHttpClient` cannot tell the element that it refused a name's
  addresses, so that is still a warning. The start up reachability check logs
  its own line only. An address or key id that a request names, the address of a
  registry, a media type that a response gives, and the message of an exception
  are each shortened to 200 characters in these lines, and a quote mark, a
  backslash, or a character that does not print is written as an escape.
- A fetch ends at `FetchTimeout` where a client set with `SetHttpClient` takes
  no notice of the canceled token, so the request reports that the key
  directory is not available and the failure is logged. Such a fetch did not
  end before, nothing said it had failed, and every request from that agent
  reported Timeout. An answer that comes as the time runs out, or after it, is
  not used.
- How long a key directory, an agent card, or a failed fetch is kept is measured
  on a clock that setting the system time does not move. That clock does not
  count the time a Linux or macOS computer is asleep, so an entry is kept that
  much longer there. The `created` and `expires` of a signature are compared
  with the system time.
- The .NET Standard build no longer reads a key directory or an agent card that
  is not JSON as RFC 8259 defines it, such as one with a comma after the last
  value, a comment, or text after the end, and reads one with a time too large
  for a 64 bit number, which it did not. The net10.0 build answered both this
  way already.
- A read of a registry ends with one warning that says how many of its agent
  cards could not be read, where there are any. A card there was no time left
  to fetch, or that came after the time limit, is one of them, and the second
  is left out, where it was used before.
- Where there is more than one registry, one that cannot be read costs only
  itself, whatever a client set with `SetHttpClient` throws, and its warning
  names it and says why. One card costs only itself in the same way. Before, an
  exception that is not one of the network's own ended the read of every
  registry, with one warning that named them all. A registry there was no time
  left to reach now has a warning that says so, where nothing was logged.
- A logger that throws does not change what a request reads, or what a fetch, a
  read of a registry, or the start up reachability check comes to. Before, a
  request that led to a warning could end in the logger's exception, a key
  directory that was read could be reported as not available, and the rest of a
  registry's cards were not read.
- A fetch of a key directory, a key set, or an agent card that fails with an
  exception that is not one of the network's own, which a client set with
  `SetHttpClient` can throw, has a warning like any other failed fetch, where
  nothing was logged. The request's answer is the same.
- The lines of a fetch are written once the requests that wait for it have the
  result, and those of a registry as soon as that registry has been read, on a
  thread that no request waits for. A slow logger does not hold up either.
- A `Signature`, `Signature-Input`, or `Signature-Agent` value with nothing in
  it but spaces and tabs is read as if it had not been sent. A request whose
  `Signature` and `Signature-Input` are both empty, or where one is empty and
  the other was not sent, is Absent with the reason `NoSignature`, where it was
  Invalid with the reason `Malformed`. One that is empty beside one that is not
  is still `Malformed`. Where forwarded evidence is trusted, an empty value
  under the `query.` prefix does not hide a signature under `header.`.
- `FiftyOne.Pipeline.Web` keeps the empty lines of a `Signature`,
  `Signature-Input`, or `Signature-Agent` header that a request sends as
  several lines, and joins the lines with a comma and a space. A request with an
  empty line beside a good one is Invalid with the reason `Malformed`, and a
  signature that covers the whole of a
  `Signature-Agent` header sent as two lines can be Verified. The text of every
  other header is as it was.
- Once the element is disposed, every line about a request, a fetch, a read of a
  registry, or the start up reachability check is at debug level and does not
  count toward the 1,000, because a shutdown says nothing about an address.
  Before, a fetch that the shutdown stopped was a warning. One that failed
  before the element was disposed still is.
- The warnings for a request signed with a shared secret, once for each key id,
  and for the first Timeout, once for each key directory, are also written for
  at most 1,000 of each in 60 minutes, after which they start again. Any other
  request signed with a shared secret is logged at debug level, where it had no
  line before.
- The agent signature element also takes the `keyid`, `alg` and `nonce`
  parameters, and a component's `key` parameter, as Strings only, as RFC 9421
  sections 2.3 and 2.1.2 give them. A `keyid` that is a Token is missing, so
  the signature is Invalid with the reason `MissingParameter`. An `alg` or
  `nonce` that is a Token is not read. A `signature-agent` component whose
  `key` is a Token names no member, so the signature is Unverified with the
  reason `NoAgent`. The type of a `Signature-Agent` member is still read as a
  String or a Token.
- A `Signature-Agent` member whose `type` parameter is there but is neither a
  String nor a Token, such as `;type` or `;type=1`, makes the header
  unreadable, so the signature is Invalid with the reason `Malformed`.
- A `Signature-Agent` member that names an address to fetch must be a URI as
  RFC 3986 defines it. A character that RFC 3986 does not allow, such as a
  space, a backslash, or `|`, or a `%` with no two hexadecimal digits after it,
  makes the header unreadable, so the signature is Invalid with the reason
  `Malformed`.
- The host in a `Signature-Agent` member must be a name or an IPv6 address in
  square brackets with no zone identifier. A name is one or more labels of
  ASCII letters, digits, hyphens, and underscores, with a single dot between
  labels and one more allowed at the end. Each label starts with a letter or a
  digit and has 63 characters at most. Any other host is Invalid with the
  reason `Malformed`.
- A `Signature-Agent` member of type `directory` must be a bare origin as it is
  written. A path of dots, such as `/.`, a `?`, a `#`, or an `@` with nothing
  beside it is Invalid with the reason `Malformed`.
- A `Signature-Agent` member that is a `data:` URI must state the media type
  `application/http-message-signatures-directory+json` exactly, with nothing
  after it but parameters, and its base64 must have no space in it. Otherwise
  the signature is Invalid with the reason `Malformed`.
- A covered component with the parameter `sf`, `bs`, or `tr` is not rebuilt,
  whichever component it is, so the signature is Unverified with the reason
  `ComponentUnavailable`. That covers a derived component, such as
  `"@path";sf`, and a component that also has a `key`. The same goes for a
  component of a key directory
  response's own signature, and for one with a `key` there, and the directory
  is then not used.
- A covered component whose value has a character outside ASCII cannot be
  rebuilt, so the signature is Unverified with the reason
  `ComponentUnavailable`, and a key directory response signed over such a value
  is not used. Only spaces and tabs are trimmed from a header's value. A Host
  header with nothing else in it, or one
  that starts with a colon, such as `:443`, names no host, so `@authority` and
  `@target-uri` cannot be rebuilt from it and the signature is Unverified with
  the reason `ComponentUnavailable` too.
- An empty port in the Host header, such as `example.com:` or `[::1]:`, is not
  part of `@authority` or `@target-uri`, as the default port is not. A good
  signature over `example.com` was Invalid with the reason `SignatureMismatch`
  where the header had the colon. A signature that covers the header itself
  still covers what was sent.
- The agent signature element checks a signature only where its covered
  components name each component identifier once, as RFC 9421 section 2.1
  requires, and its signature base holds no more than 64 KB
  (`Constants.MAX_SIGNATURE_BASE_BYTES`). The line of the signature's parameters
  counts toward the 64 KB, also where the signature covers no component. A
  signature that repeats an identifier is Invalid with the reason `Malformed`,
  and one whose base would be longer is Unverified with the new reason
  `BaseTooLarge`. Either still sets `IsCrawler` where the request carries a Web
  Bot Auth signature. A property with no value has the message of headers that
  could not be read in the first case, and of information the signature did not
  carry in the second. A key directory whose response signature has a base
  longer than 64 KB is not used.
- The agent signature element checks an `rsa-pss-sha512` signature only with an
  RSA key whose modulus has 2048 to 8192 bits (`Constants.MIN_RSA_MODULUS_BITS`
  and `Constants.MAX_RSA_MODULUS_BITS`) and whose exponent has 1 to 4 bytes
  (`Constants.MAX_RSA_EXPONENT_BYTES`) and a value from 2 to 2^31 - 1
  (`Constants.MAX_RSA_EXPONENT_BITS`). A request signature that names any other
  RSA key is not checked, and is Invalid with the reason `SignatureMismatch`. A
  key directory whose response is signed with such a key is not used, so a
  request that names that directory is Unverified with the reason
  `DirectoryUnavailable`, whichever of its keys the request names. Either still
  sets `IsCrawler` where the request carries a Web Bot Auth signature.
- The agent signature element checks a signature only with a key whose `kty`,
  and `crv` where the type has one, are the names RFC 7518 and RFC 8037 give, in
  the same case. An Ed25519 or P-256 key with no `crv`, a P-256 key whose `x` or
  `y` is not 32 bytes, and an RSA key whose modulus has a zero byte in front,
  are not read either. A request signature that names such a key is Invalid with
  the reason `SignatureMismatch`. One with a `crv` of `p-256` was Unverified
  with the reason `UnsupportedAlgorithm`.
- The agent signature element fetches a key directory, an agent card or a
  registry only from an address that the IANA IPv4 and IPv6 Special-Purpose
  Address Registries do not mark as not globally reachable, and never from a
  multicast address. An IPv6 address that carries an IPv4 address is held to
  the same rule for that IPv4 address too. The rule applies to an address
  written in the URL and to every address a name resolves to. The element's
  own client resolves each name once, checks each address, and connects only
  to an address that passed, in every build, and uses no proxy. In the .NET
  Standard 2.0 build the element sends these requests itself, over TLS
  authenticated against the host name. The element's own client asks for TLS
  1.2 or 1.3. On .NET Framework it asks for TLS 1.2 alone, so there a key
  directory that takes only TLS 1.3 is not fetched. A client set with
  `SetHttpClient` is used as given, and applies the same rule itself or sends
  the fetches through a proxy that does. A site local IPv6 address,
  `fec0::/10`, which neither registry lists, is no longer refused.
- A Pipeline does not build, and throws `PipelineConfigurationException`, where
  a Flow Element in it writes into the Element Data of an engine that could
  give one Element Data instance to more than one request through a results
  cache, at any depth of parallel groups. Such an engine also refuses a cache
  set after the Pipeline is built. A cache that gives each request a copy of
  its own, an `ICopyingFlowCache`, is taken. The agent signature element
  writes IsCrawler into Device Detection's Element Data, so an engine under
  the `device` key with a results cache is refused. The on-premise Device
  Detection engine already refused a cache, and cloud device detection keeps
  none, so their Pipelines build as before. These checks cover every supported
  way of building and configuring a Pipeline.
- A Flow Element that writes into another Flow Element's Element Data says so
  with `IWritesElementData`, whose keys are read once, as the Pipeline is
  built. An engine that overrides `Process` counts as having a cache for this
  check, unless it overrides `ProcessGivesEachRequestItsOwnData` to say that
  each request gets Element Data of its own.
- `AspectEngineBase.SetCache` is no longer virtual. It runs the check, then
  calls the new `protected virtual OnSetCache`, which an engine that handles a
  cache in its own way overrides instead. A subclass that overrode `SetCache`
  overrides `OnSetCache`. `SetCache(null)` throws `ArgumentNullException` on
  every engine. On an engine whose Element Data a Flow Element in its Pipeline
  writes, a cache set after the Pipeline is built throws
  `PipelineConfigurationException`, on the on-premise Device Detection and IP
  Intelligence engines and on cloud device detection too, where it threw
  `NotSupportedException` or logged a warning before.
- In the .NET Standard 2.0 build, which .NET Framework loads, the agent
  signature element builds each RSA public key of a fetched key directory once,
  the first time a signature names it, however many requests name it at once,
  and keeps it with the directory, within that cache's size limit and expiry.
  Later signatures that name the same key are checked without building it
  again. A key the element refuses is also read once.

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

Code written for the last release keeps compiling and starting, with two
exceptions.

- `AspectEngineBase.SetCache` is no longer virtual, so an engine that
  overrides it overrides `OnSetCache` instead, and an engine built against the
  last release's `FiftyOne.Pipeline.Engines` is rebuilt against this one. An
  engine package from the last release whose engine overrides `SetCache` does
  not load with this release's `FiftyOne.Pipeline.Engines`: the runtime throws
  `TypeLoadException` when the engine's type is loaded. The cloud request engine
  and the cloud device detection engine are two such packages. Take every
  51Degrees engine package from this release together.
- A Pipeline that pairs a Flow Element that writes into an engine's Element
  Data with a results cache that would share it no longer builds, as above.

Elsewhere, where this release would otherwise throw, it goes on and logs one
warning.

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
  that is not HTTPS, carries user information or is written as an address the
  element does not fetch from. The warning leaves out the address's user
  information and query. No agent card properties come from such a registry.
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
