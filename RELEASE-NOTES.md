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
  System.Text.Json package and verifies RSA-PSS and ECDSA P-256 signatures
  with BouncyCastle.

### System.Text.Json in place of Newtonsoft.Json

The packages, examples, and tests no longer use Newtonsoft.Json. They read and
write JSON with System.Text.Json, which is part of .NET 10 and comes as a
package for the .NET Standard builds. The text the JSON and JavaScript builders
write is the same as before, apart from what's said below about your own classes.

These changes can break an application on any platform:

- Six converters are now System.Text.Json converters. They are
  `CloudJsonConverter` in `FiftyOne.Pipeline.CloudRequestEngine.Data`, and
  `AspectPropertyValueConverter`, `IPAddressValueConverter`,
  `JavaScriptConverter`, `LazyValueConverter`, and `WeightedValueConverter` in
  `FiftyOne.Pipeline.JsonBuilder.Converters`.
- Three members of the JSON builder take System.Text.Json's `JsonConverter`.
  They are the `JsonBuilderElement` constructor, the obsolete
  `JsonBuilderElementBuilder` constructor that takes converters, and
  `JsonBuilderElementBuilder.SetJsonConverters`. If you've written a converter
  for Newtonsoft.Json, write it again for System.Text.Json. The builder uses
  it for any type it converts, and copies the JSON it writes into its own text.
- Where one of your own classes is a property's value, the JSON builder leaves
  out a member marked `JsonIgnore`, from either library, or `IgnoreDataMember`.
  It follows `DataContract` and `DataMember` too, and a data contract lists
  what's written, so `IgnoreDataMember` has no effect in one. If one class gives
  two members the same name, the first is written, where that was an error. If
  your class hides a property of its base class, the order can differ.
  Newtonsoft.Json's other attributes, `ShouldSerialize` methods, and
  `JsonConvert.DefaultSettings` have no effect now. If one of its properties
  throws, you get the builder's error JSON, and the error is in the Flow Data.
- A cloud engine's values that are JSON objects are
  `Dictionary<string, object>` where they were Newtonsoft.Json's `JObject`. An
  integer too large for `Int32` is an `Int64`, where it was an error.
- A response from the cloud service, or a configuration file, that isn't valid
  JSON throws System.Text.Json's `JsonException` where it threw
  Newtonsoft.Json's `JsonReaderException`. JSON with single quotes, names with
  no quotes, comments, or trailing commas isn't valid in a response.
- A number in a list from the cloud service is given with a decimal point in
  every culture.
- The Device Detection package no longer brings `Microsoft.CSharp`.
- An application that used Newtonsoft.Json only because these packages brought
  it has to reference it itself.

These changes can affect an application on .NET Framework:

- The packages bring System.Text.Json 8. An application that doesn't use
  `FiftyOne.Pipeline.Web` needs binding redirects for System.Text.Json and
  System.Runtime.CompilerServices.Unsafe, and for the other packages
  System.Text.Json depends on where their versions differ. SDK-style projects
  generate them by default. Other projects generate them with
  `AutoGenerateBindingRedirects` set to `true`, or list them in `App.config`.
- A site that uses `FiftyOne.Pipeline.Web` needs no redirects for these
  packages, because the package loads the later version from the site's folders
  itself. You can remove the redirects for Newtonsoft.Json and
  Newtonsoft.Json.Schema, and the reference to Newtonsoft.Json.Schema, if
  nothing else in the site uses them.
- `JsonLoader` reads your own class by System.Text.Json's rules, as it does on
  .NET. It fills public properties and not fields, and a property with the type
  `object` gets a `JsonElement`.
- `Request.Browser` gives a value that's a JSON object as JSON on one line, where
  it was indented.

### Data files are loaded by published date

The on-premise engines for Device Detection Hash and IP Intelligence go by the
published date inside a data file, and the file's modification time doesn't
decide it. A watched or downloaded file is loaded only if it was published on a
later day than the data the engine already has.

These changes can need action if your application updates its data files:

- `CheckForUpdate` asks the data update URL if there is one, and doesn't look at
  a file you've put in place. So with a License Key, or an update URL of your
  own, you get `AUTO_UPDATE_NOT_NEEDED` when the server has nothing newer than
  the loaded data, and your file isn't loaded. If the server does have newer
  data, the download replaces your file, even if yours is later still. To load
  your own file, leave the file system watcher and automatic updates on, and
  it's loaded when it arrives. Or set `Configuration.DataUpdateUrl` of the
  engine's data file to null once the engine is built. `CheckForUpdate` then
  looks at the file, and update polling stops downloading too.
- Without a data update URL, `CheckForUpdate` loads the file you've put in place
  if it was published later, and returns `AUTO_UPDATE_NOT_NEEDED` if it wasn't,
  even with the file system watcher on. The 51Degrees Distributor's URL counts
  as no URL when it has no License Key, so an application on the free Lite data
  file makes no request. If you've written an engine that gives no published
  date, its file is loaded when it was written after the engine's temporary
  copy.
- An update can fail after you've put a file in place. With the file system
  watcher off and an engine that uses a temporary copy, `CheckForUpdate` logs
  the error and returns its status, such as `AUTO_UPDATE_HTTPS_ERR`. When the
  request fails in any other case, it throws a `DataUpdateException`. If you'd
  rather handle failures yourself, use the other `CheckForUpdate` on
  `DataUpdateService`. Its `out Exception` parameter gives you every failure of
  the check, and it neither throws nor logs them.
- `RefreshData`, called on the engine with the data file's identifier, loads the
  file in place whatever its published date.
- To go back to an older data file and stay on it, turn off the update on
  start-up with `SetDataUpdateOnStartup(false)` and automatic updates with
  `SetAutoUpdate(false)`, put the file in place, and restart the application.
  Leave either on and a newer download replaces the older file. `CheckForUpdate`
  can still download a newer one.
- With the update on start-up on, every start asks the data update URL for a
  download, even if there's a data file on disk and the file system watcher is
  off. The engine waits for the answer and any download, and a newer file
  replaces the one on disk. If the update fails, you get a warning in the log
  and the engine starts from the file on disk. `SetDataUpdateOnStartup(false)`
  starts it with no request.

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

The library's January release brings these
([51degrees-cxx#334](https://github.com/51Degrees/51degrees-cxx/pull/334)):

- Device Detection finds a match in about half the time in C++, and the matches
  are the same. That pull request has the figures. A .NET request does other
  work too, so the difference is smaller there.
- A data file that isn't consistent gives an error.
- An empty string in a list of weighted IP Intelligence values is empty. It
  used to repeat the value before it.
- With drift or difference above 0, a search has a limit on its work. One that
  reaches it gives no match for that component, which then uses exact matching.
- High entropy client hints come from the first evidence that can be used
  whole, or if there is none, from the first that gives any header.
- JSON from the engines escapes a backslash and the control characters.
- Any other standard C++ exception from the library is an
  `ApplicationException`.

### Changes in the .NET code

- `Pipeline.Process` on a disposed pipeline throws `ObjectDisposedException`,
  as `FlowData.Process` has always documented.
- One data refresh of the on-premise Device Detection Hash engine or IP
  Intelligence engine runs at a time. A `RefreshData` call made while another
  refresh of the same engine is in progress, from any thread or from the data
  update service, waits for it to finish. `RefreshCompleted` is raised once the
  refresh has finished and the engine has released its refresh lock, so the
  events of two refreshes can arrive in either order.
- The values of the on-premise Device Detection and IP Intelligence engines are
  read with no lock. One request's Element Data is not safe to use from several
  threads at once, and the caller is responsible for thread-safe access. **This
  can need action** if your code reads one Flow Data's values from several
  threads at once, or if a parallel group in your Pipeline has two Flow
  Elements that read one of these engines, such as a Derived Property element
  and a translation element. Read the values on one thread first, or hold a
  lock of your own for each use. Put the two Flow Elements one after the other.
  `ResultsLock` is obsolete, and nothing takes it.
- `IDataFilePublishedDateEngine` is a new interface in
  `FiftyOne.Pipeline.Engines`, for engines that can read the published date from
  a data file's header without loading the file. The Device Detection Hash and
  IP Intelligence on-premise engines implement it. They load a watched or
  downloaded file only when its date is a later day, in UTC, than the loaded
  data's. If it isn't, the check reports `AUTO_UPDATE_NOT_NEEDED`, the log has
  the file and both dates at information level, and a download doesn't replace
  the data file. Data downloaded into memory is loaded, and an engine of your
  own without the interface has every watched or downloaded file loaded.
- Engines with that interface don't load a watched or downloaded file if its
  header can't be read, or if its published date is empty or isn't a real date.
  They try the header 10 times over about two seconds first, as a refresh does,
  which gives a file that's still being copied time to finish. After that the
  engine keeps the data it has, a download doesn't replace the data file, and
  the status is `AUTO_UPDATE_UNKNOWN_ERROR`. `CheckForUpdate` throws a
  `DataUpdateException` with that status. For a file you've put in place, it
  logs the error and returns the status instead if the file system watcher is
  on, the engine has no temporary copy, or the file wasn't written after that
  copy.
- `SetFixedLanguage` on the Translation Engine takes a language on its own.
  With `fr` you get your French source, or the first by name if there are
  several, so `fr_CA` before `fr_FR`. `fr-FR` works as well as `fr_FR`. Before,
  only `fr_FR` did, and with the others the language came from the evidence.
  This can need action. If you've set one of those, every visitor now gets the
  fixed language, and if there's no source for it then
  `MissingTranslationBehavior` applies. To go by the evidence again, take the
  call out.
- A Translation Engine with a fixed language
  accepts no evidence, because none can change what it returns. It used to accept `query.translation`,
  `query.accept-language`, and `header.accept-language`. If nothing else in the
  Pipeline accepts them, they're no longer in the ETag or the `Vary` header. In
  a web application they aren't in the request to the cloud either, and the two
  from the query string aren't in shared usage or in what the page's script
  sends back. This can need action if an element of your own reads one of
  them. List it in that element's evidence key filter.
- If a watched data file can't be opened, because it's in use or the process
  isn't allowed to read it, the service keeps trying for 10 minutes and then
  reports `AUTO_UPDATE_TIMEOUT`.
- When too many files change at once, the file system watcher can lose the
  event for a new data file. The service now looks at the file when the watcher
  reports an error, and if it has changed it's handled as if the event had
  arrived, update events included. Each error is logged as a warning.
- In the update on start-up, the Device Detection Hash and IP Intelligence
  on-premise engines compare the download's published date with that of the file
  on disk. They save the download only if it's newer and its header can be read,
  and otherwise load the file on disk. With no file on disk, a download with an
  unreadable header isn't saved and the start-up fails. A file on disk that
  can't be opened is never replaced. To get this in an engine builder of your
  own, override `GetPublishedDateFromFile`.
- Update requests send the published date of the loaded data as
  `If-Modified-Since`, unless you've turned that off. In the update on start-up
  that's the date in the header of the file on disk. When the date isn't known
  the request goes without it, so an engine of your own with no published date
  downloads the whole file at each check.
- Downloads are written beside the data file and then renamed over it, so if the
  write stops part way, the data file is as it was. On Linux and macOS the new
  file belongs to the user the process runs as, so if your data file had another
  owner, that changes with an update. The .NET 10 build gives the new file the
  old one's permissions. The .NET Standard build, which .NET 8, .NET 9, and .NET
  Framework applications get, doesn't. Sometimes the file can't be written there
  or renamed, for example because the process can't create files in that folder.
  The download is then copied over the data file, as in earlier releases. A data
  file whose path is a symbolic link is updated by copying too, which keeps the
  link. If the copy fails as well, the status is
  `AUTO_UPDATE_NEW_FILE_CANT_RENAME`.
- `GetWeighted` is a new extension method that reads any IP Intelligence
  property as weighted values, for example
  `data.GetWeighted<string>("RegisteredName")`. A property with one value gives
  a list of one. What the properties themselves give hasn't changed. If another
  element sets one of the values, the on-premise engine's own value is still
  what `GetWeighted` gives, and with the cloud engine it's the one that was set.
- The JSON of the on-premise IP Intelligence engine always has `ip` and `ipv6`.
  The one that has no valid address is null, with the reason in `ipnullreason`
  or `ipv6nullreason`. Before, it was left out. `AsDictionary` and the Flow
  Data's `GetWhere` have both as well, and `data.Ip` and `data.IpV6` are as they
  were. This can need action if your code goes by whether `ip` or `ipv6` is
  there. In the JSON, look for a null instead. In `AsDictionary` and `GetWhere`,
  check `HasValue` before you read `Value`.
- The on-premise engine projects build the native library for the machine's
  architecture when built as AnyCPU, so they build from any solution.
- The time a cloud request engine waits after repeated failures, and the time
  the failures are counted over, are measured as time elapsed. A change to the
  computer's clock, such as for daylight saving, does not lengthen or shorten
  them.
- Usage sharing measures the interval in which it does not share the same
  evidence again as time elapsed. A change to the computer's clock does not
  lengthen or shorten it, and does not move the times the tracker stores.
- If you build the on-premise IP Intelligence engine without a property that
  your data file has, reading that property now gives the reason
  `PropertyExcludedFromEngineConfiguration`. It used to give
  `DataFileUpgradeRequired`, whichever data file you had. So did a property the
  engine was built with, where there was no result to read it from, and that
  gives `Unknown` now. The case of a tier's name no longer matters. This can
  need action if your code checks the reason or the message. An engine of your
  own whose `DataSourceTier` isn't one of the names its properties give in
  `DataTiersWherePresent` can implement the new `IDataTierEngine`.
- The test helpers find the data files in the `cxx` data folders.
- The client-side JavaScript and JSON are not cached, and carry no ETag, where
  the response can lack a value the request carried because a Flow Element could
  not say which evidence it accepts, as when the cloud service has not been
  reached. Where the evidence lacks such a value, or the accepted keys are not
  known, no `If-None-Match` matches, `*` included, and the client gets the
  content. The evidence is checked against the view of the request that both
  web integrations add to it. An evidence service of your own gets the check if
  it adds an `IReadOnlyDictionary<string, object>` as `server.http-request`.
  Put in it only what the service also adds to the evidence.
  `JavaScriptBuilderElement` sets
  `JavaScriptBuilderElementData.ParametersIncomplete` to `true` where its script
  can lack a parameter for that reason, and the response is then not cached. A
  builder that derives from it can set it too.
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
- The JavaScript Builder passes on only the query parameters that a Flow Element
  in the Pipeline accepts, so the `EvidenceKeyFilter` of an element must include
  a parameter for the script to send it back. With no Pipeline, or no filter to
  ask, the script has no parameters. This can need action if your page relies on
  a parameter that none of your elements accepts.
- The packages that read YAML, `FiftyOne.Pipeline.DerivedProperty` and
  `FiftyOne.Pipeline.Translation`, use YamlDotNet 18.1.2, whose assembly
  version is 18.0.0.0. An application that pins an earlier YamlDotNet, or a
  .NET Framework application with a binding redirect for it, raises them to
  match. A derived property script nested more deeply than YamlDotNet reads is
  refused as not valid, as any other script that cannot be read is.
- The web integrations, for ASP.NET Core and .NET Framework, collect Evidence
  with less work. They build the key of a value only where a Flow Element's
  filter might accept that key, and the value of a header, cookie, or parameter
  isn't read for a key that isn't built. Usage sharing, if the Pipeline has it,
  still reads every value of each request it reads. The Evidence is the same,
  except that on .NET Framework an error from reading a value comes only when
  something reads that value.
- If your .NET Framework code calls `CheckAndAddAll` on a
  `WebPipeline.EvidenceFiller` made from an `IFlowData`, your function is now
  called only for the keys the Pipeline's filter accepts.
- A class of your own that implements `IEvidenceKeyFilter` works unchanged, and
  is still asked about every key. It can implement the new
  `IEvidenceKeyPrefixFilter` instead to save that work. A class derived from
  `EvidenceKeyFilterWhitelist` can answer it with `ListMightIncludeAny` and
  `ListMightInclude`.
- A Flow Element's `EvidenceKeyFilter` is read several times for each request,
  so return the same filter each time.
- The agent signature element doesn't change `IsCrawler`, so a signed agent
  that looks like a browser can have an `IsCrawler` of false. If you want to
  treat signed agents as crawlers, check `AgentSignature` as well.
- The agent signature element's `FetchTimeout` ends every fetch, whichever
  client you set with `SetHttpClient`, unless you've set it to infinite.
- Key directories, agent cards, and registries are only fetched from globally
  reachable addresses, going by the IANA IPv4 and IPv6 Special-Purpose Address
  Registries, and never from multicast or site-local ones. If a name resolves to
  several addresses, each one is checked. The element's own client doesn't use a
  proxy.
  It uses TLS 1.2 or 1.3, or TLS 1.2 only on .NET Framework, so a key directory
  that requires 1.3 can't be fetched there. If you call `SetHttpClient`, your
  client must apply the address rule, or use a proxy that does.
- If a host has several addresses, the agent signature element's own client tries
  them in the order the resolver gives, all in the one `FetchTimeout`. It stops
  at 8, and doesn't count those it may not fetch from. Each address gets an equal
  share of the time that's left, for the TCP connection only, and the last one
  gets all of it. If the host has more than 8, a Debug line says so. A host with
  one address gets the whole timeout, and so does your own client.
- The agent signature element reads an agent card registry, and every card it
  lists, again after an hour. It read them once for the life of the process
  before. The hour counts from the end of the registry's last fetch, a failed
  one included. The next signature that names a key directory or a `jwks_uri`
  then starts the read. **This can need action** if your registry's server
  limits or charges for requests.
- An agent card is used for an hour from its own fetch. While a registry is read
  again, the card from the read before is used until the new one is there. After
  the read, a card that isn't listed any more, or couldn't be fetched, isn't
  used. So an agent's card properties can change, or lose their value.
- Each registry and each card has the whole of `FetchTimeout`. If you set your
  own client with `SetHttpClient`, it should end a fetch when its token is
  canceled. A read can end early, and a warning then says so.
- A card is used as soon as it's read. If there's no card to use, a request can
  wait for one, within its `WaitBudget`, in the first `FetchTimeout` of each
  read. That can be once an hour now.
- Registries are read at the same time, so a client set with `SetHttpClient` can
  have one fetch running for each. A card that two registries list is fetched
  for each of them. A registry that's added twice is read once, and a card
  that's listed twice in a registry is fetched once.
- If two cards name the same keys, the first one listed is used, and the first
  registry added comes first. It was the last one before. **This can need
  action** if you put a card or a registry last so that it's used.
- Log lines about an agent card registry, or a card it lists, give the address
  without its query and fragment. If a fetch ends in an exception, the line has
  the socket error, like `ConnectionRefused` or `HostNotFound`, or else the
  type of the innermost exception, and not the message. If you search your logs
  for a message, look for those. If a registry's address isn't a valid HTTP or
  HTTPS one and has an `@` in it, you only see its scheme and `...`, or just
  `...`.
- A request that starts a fetch of an agent's keys is now answered from that
  fetch, even if it's finished at once and can't be kept, such as with a
  `max-age` of 0. Before, the request could make a second fetch.
- The signature base is limited to 64 KB (`Constants.MAX_SIGNATURE_BASE_BYTES`).
  A longer one is Unverified, with the new reason `BaseTooLarge`.
- RSA keys must be 2048 to 8192 bits, with an odd exponent from 3 to 2^31 - 1
  in at most 4 bytes. A request signed with any other RSA key is Invalid, with
  `SignatureMismatch`. The limits are in `Constants`, as `MIN_RSA_MODULUS_BITS`,
  `MAX_RSA_MODULUS_BITS`, `MAX_RSA_EXPONENT_BITS`, and `MAX_RSA_EXPONENT_BYTES`.
- Some requests get a different result from the last release:

  | Request, right in every other way | Last release | This release |
  |---|---|---|
  | `Signature` and `Signature-Input` empty or only spaces, or one empty and the other missing | Invalid, `Malformed` | Absent, `NoSignature` |
  | `Signature`, `Signature-Input`, or `Signature-Agent` sent as several lines, one of them empty, with `FiftyOne.Pipeline.Web` | The empty line is left out | Invalid, `Malformed` |
  | `tag` as a Token (`tag=web-bot-auth`) | Verified | Invalid, `TagMismatch` |
  | `keyid` as a Token | Verified | Invalid, `MissingParameter` |
  | `key` of a `signature-agent` component as a Token | Verified | Unverified, `NoAgent` |
  | `key` of a `signature` or `signature-input` component as a Token | Verified | Unverified, `ComponentUnavailable` |
  | `nonce` as a Token | `AgentSignatureNonce` has the value | `AgentSignatureNonce` has no value |
  | `alg` as a Token, and a key with no `alg` that is an RSA key, or an Ed25519 or P-256 key with no `crv` or with `kty` in another case | Verified | Unverified, `UnsupportedAlgorithm` |
  | `alg` as a Token, and an Ed25519 key with `alg` ES256 | Unverified, `UnsupportedAlgorithm` | Invalid, `SignatureMismatch` |
  | `alg` as a Token, and an RSA or P-256 key whose `alg` isn't supported, such as RS256 or ES384 | `AgentSignatureAlgorithm` is the signature's `alg` | `AgentSignatureAlgorithm` is the key's `alg` in lower case |
  | The same component named twice | Unverified, `ComponentUnavailable` | Invalid, `Malformed` |
  | A component with a parameter that isn't for it, such as `"@path";sf`, `"@method";key="a"`, or `"host";x=1` | Verified | Unverified, `ComponentUnavailable` |
  | A covered value with a character outside ASCII | Verified, or Invalid, `SignatureMismatch` | Unverified, `ComponentUnavailable` |
  | Host header with only a port (`:8080`) or only spaces, with `@authority` covered | Verified, or Invalid, `SignatureMismatch` | Unverified, `ComponentUnavailable` |
  | Host header with an empty port (`example.com:`), signed as `example.com` | Invalid, `SignatureMismatch` | Verified |
  | Host header with an empty port, signed as `example.com:` | Verified | Invalid, `SignatureMismatch` |
  | `@target-uri` signed with a `?` at its end and no query after it | Invalid, `SignatureMismatch` | Unverified, `ComponentUnavailable` |
  | `Signature-Agent` sent as two lines, with `FiftyOne.Pipeline.Web`, and signed as one value with a comma and a space between them | Invalid, `SignatureMismatch` | Verified |
  | `Signature-Agent` sent as two lines, with `FiftyOne.Pipeline.Web`, and signed as one value with only a comma between them | Verified | Invalid, `SignatureMismatch` |
  | `type` in `Signature-Agent` with no value, or a number | Verified | Invalid, `Malformed` |
  | Address in `Signature-Agent` with a character that RFC 3986 doesn't allow, such as a space, `\`, `\|`, `^`, or `{`, or with a `%` without two hexadecimal digits | Verified | Invalid, `Malformed` |
  | Host in `Signature-Agent` with a label that starts with a hyphen or an underscore, or is longer than 63 characters, or an IPv6 address with a zone | Verified | Invalid, `Malformed` |
  | `Signature-Agent` of type `directory` with a path that leads back to the root, such as `/.` or `/a/..` | Verified | Invalid, `Malformed` |
  | `Signature-Agent` of type `directory` with an `@` and nothing in front of it | Unverified, `DirectoryUnavailable` | Invalid, `Malformed` |
  | Address in `Signature-Agent` of type `jwks_uri` or `cimd` with an `@` and nothing in front of it | Verified | Unverified, `DirectoryUnavailable` |
  | `data:` URI in `Signature-Agent` with a space in it, or a media type that only starts with the right one | Verified | Invalid, `Malformed` |
  | Ed25519 key with `crv` in another case | Verified | Invalid, `SignatureMismatch` |
  | Ed25519, RSA, or P-256 key with `kty` in another case, where the key has an `alg`, or the signature has one as a String | Verified | Invalid, `SignatureMismatch` |
  | Ed25519 or P-256 key with no `crv`, where the key has an `alg`, or the signature has one as a String | Verified | Invalid, `SignatureMismatch` |
  | RSA key with a zero byte in front of the modulus, where the key has an `alg`, or the signature has one as a String | Verified | Invalid, `SignatureMismatch` |
  | P-256 key with `crv` in lower case (`p-256`) and no `alg` | Unverified, `UnsupportedAlgorithm` | Invalid, `SignatureMismatch` |
  | P-256 key with `crv` in lower case and `alg` ES256 | Verified | Invalid, `SignatureMismatch` |
  | Key directory with a `Content-Digest` that doesn't match, and no signature, or one whose `tag` isn't `http-message-signatures-directory` | Verified | Unverified, `DirectoryUnavailable` |
  | Key directory with a signature over `"@authority";req=?0` | Verified | Unverified, `DirectoryUnavailable` |
  | Key directory with a `Signature`, a `Signature-Input`, or both, that don't give a signature that can be read, and with no signature in `Signature-Input` whose `tag` is `http-message-signatures-directory` | Unverified, `DirectoryUnavailable` | Verified |
  | Key directory with a `Content-Digest` that can't be read as a Dictionary (`sha-256=:!!:`), and a signature whose `tag` is `http-message-signatures-directory` | Unverified, `DirectoryUnavailable` | Verified |
  | Key directory with a signature whose `keyid` is a Token | Verified | Unverified, `DirectoryUnavailable` |
  | Key directory with a signature whose `tag` is a Token | The signature is checked | The signature isn't read |

  The other rules for signatures are in the
  [specification](https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/agent-signature-element.md).
- The agent signature element now takes the scheme from the connection, over TLS
  or not, and not from the protocol evidence. The scheme decides `@scheme`, the
  default port in `@authority`, and the start of `@target-uri`. The web
  integrations supply it as new evidence, `server.request-scheme`.
- This can need action. If a proxy takes HTTPS and calls your site over HTTP, a
  signature made for the `https` address is Invalid now, with
  `SignatureMismatch`, if it covers `@scheme`, `@target-uri`, or an `@authority`
  with port 80 or 443. Set the element's new `SetFixedScheme` option, or
  `FixedScheme` in a configuration file, to `https`. `UseForwardedHeaders`
  doesn't change the scheme here. An ASP.NET Core site that IIS runs out of
  process is always called over HTTP, so it needs the option too.
- `SetTrustForwardedEvidence(true)` also makes the element take the scheme a
  gateway gives in `Forwarded`, `X-Origin-Proto`, or `X-Forwarded-Proto`. Don't
  turn it on in a site that a browser can reach. It's for a service that only
  your own servers call. The three headers are in `Vary` if it's on and there's
  no fixed scheme.
- The scheme isn't known if two of those headers differ, or if one can't be read
  as `http` or `https`. It also isn't known if there's no
  `server.request-scheme`, as with an older web integration, and the request has
  one of the headers, or if evidence you add yourself has no scheme. A signature
  that needs it is then Unverified, with `ComponentUnavailable`.
- A request with no signature headers and a Web Bot Auth signature in its query
  parameters is Unverified now, with the new reason `ForwardedNotTrusted`. It
  was Absent. With `SetTrustForwardedEvidence(true)` the signature is checked,
  as before.
- The Cloud Request Engine sends `server.request-scheme`, `Forwarded`,
  `X-Origin-Proto`, and `X-Forwarded-Proto` only if the cloud service lists
  them. Usage sharing shares them like any other. The callback address in the
  JavaScript is made as before.
- The `Vary` header of the client-side JavaScript and JSON now names the headers
  of an element whose class isn't public, or is nested in another class, if the
  pipeline runs other elements in parallel. They were left out before. In such a
  pipeline the names can also be in a different order. An evidence key that's
  only `header.`, with no name, no longer adds an empty name.
- An evidence key filter of your own can implement `IVaryHeaders` to name
  headers for `Vary`. Use it if the filter has no list of keys, or if a header
  can change the result and isn't in the list.
- `EvidenceKeyFilterAggregator` implements `IVaryHeaders`. If you add a filter
  with case-sensitive keys to it, `Vary` now has that filter's headers too.
- The Cloud Request Engine and usage sharing never send the Authorization or
  Proxy-Authorization header, and send Referer only up to its first "?". A
  Referer that starts with one is sent empty. The rule is for evidence under the
  `header.` prefix, in any letter case. A query parameter with one of
  the names is sent as any other is. This is so in every configuration,
  including one that shares all evidence.
- The Cloud Request Engine doesn't accept Authorization or Proxy-Authorization
  when the cloud service lists them. A web integration adds either header to the
  evidence, and names it in Vary, only where another flow element accepts it.
- The Cloud Request Engine's results cache and the check for repeated usage
  compare Referer as it is sent. The evidence holds the whole values, and other
  flow elements read them.
- The Cloud Request Engine, usage sharing, and the JavaScript Builder no longer
  pass on the query keys `signature`, `signature-input`, `signature-agent`,
  `host`, `protocol`, `request-method`, `request-path`, and `request-query`,
  even if a Flow Element accepts them. Headers with the same names are sent as
  before, and your own Flow Elements still read the parameters. This can need
  action if a service of yours reads one of them. Give the parameter another
  name.
- The Cloud Request Engine doesn't send a header called `Request-Method`. The
  `request-method` it sends is the method of the request line.

### Results caches and derived property scripts

A derived property script can replace a property of an engine. If the engine
has a results cache, the cache now takes in the evidence of every element up
to the script, so each request gets the value for its own evidence.

You'll see fewer results come from the cache with such a script, and an engine
that's in two Pipelines doesn't share its results between them. The same goes
where two elements use the same element data key. If you use a cache of your
own that makes its own keys, add that evidence to them yourself, and something
that says which Pipeline it is. In every other Pipeline nothing changes.

### The cloud response is parsed once

The Cloud Request Engine parses the cloud service's response, and every cloud
engine in the Pipeline now reads that result. Each one used to parse the whole
text again. The values they give are the same, except for these:

- Text that looks like a date, such as `2026-11-30T09:00:00Z`, is now given as it
  was sent. Until now it was read as a date, so a `String` Property gave an error
  and the text in a list was changed. If your own engine gives a Property the type
  `DateTime`, it still gets a date from the usual ISO 8601 forms, but one with
  the type `Object` gets the text.
- The date, number, and depth settings in your application's
  `JsonConvert.DefaultSettings` don't change how the response is read any more.

This can need action if you've written your own cloud engine:

- `CloudAspectEngineBase` has a new `ProcessCloudEngine` that takes the parsed
  response, and the one that takes the JSON text is marked obsolete. An engine
  that overrides the old one works as before, but it gets a compiler warning,
  which stops a build that treats warnings as errors.
- To move over, override the new one and read your engine's part of the response
  with `ReadSection`. The response is a dictionary of System.Text.Json's
  `JsonElement` by name, and every engine gets the same one.
- Code that finds `ProcessCloudEngine` by its name alone, with reflection, has to
  give the parameter types too.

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

### Two IP Intelligence engines in one Pipeline

If a Pipeline has two on-premise IP Intelligence engines with different lists of
Properties, and the first one fails for a request, the second one's results are
now read correctly. Before this a Property could have another Property's value.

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
  that is not HTTPS, carries user information, or is written as an address the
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

### Usage sharing marks a changed value on its own element

Usage sharing's XML has the form the specification gives it. This can need action if
you send usage to a server of your own with `ShareUsageUrl`:

- A value is plain element text, with no CDATA section around it.
- A value with a character XML doesn't allow has `escaped="true"` on its element.
  The `BadSchema` element at the end of the record is still there, but it's
  deprecated and the next minor version leaves it out.
- The session id, the client IP, and the name of a field have such a character
  replaced too. Only `BadSchema` says so.
- A value longer than 10,000 characters is cut there and has `truncated="true"`
  on its element, without the text `[TRUNCATED BY USAGE SHARING]` in front. An
  emoji counts as one character and isn't cut in half.
