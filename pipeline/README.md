# 51Degrees Pipeline for .NET

![51Degrees](https://raw.githubusercontent.com/51Degrees/51degrees-dotnet/main/.github/images/logo-160.png "Data rewards the curious") **Pipeline API**

[Developer Documentation](https://51degrees.com/documentation/_pipeline_api__concepts__pipeline_basics.html?utm_source=nuget&utm_medium=package&utm_campaign=51degrees-dotnet&utm_content=fiftyone.pipeline&utm_term=top "developer documentation")
| NuGet | Package | NuGet | Package |
| --- | --- | --- | --- |
| [![NuGet](https://img.shields.io/nuget/v/FiftyOne.Pipeline.CloudRequestEngine.svg)](https://www.nuget.org/packages/FiftyOne.Pipeline.CloudRequestEngine) | CloudRequestEngine | [![NuGet](https://img.shields.io/nuget/v/FiftyOne.Pipeline.JavaScriptBuilder.svg)](https://www.nuget.org/packages/FiftyOne.Pipeline.JavaScriptBuilder) | JavaScriptBuilder |
| [![NuGet](https://img.shields.io/nuget/v/FiftyOne.Pipeline.Core.svg)](https://www.nuget.org/packages/FiftyOne.Pipeline.Core) | Core | [![NuGet](https://img.shields.io/nuget/v/FiftyOne.Pipeline.JsonBuilder.svg)](https://www.nuget.org/packages/FiftyOne.Pipeline.JsonBuilder) | JsonBuilder |
| [![NuGet](https://img.shields.io/nuget/v/FiftyOne.Pipeline.Engines.svg)](https://www.nuget.org/packages/FiftyOne.Pipeline.Engines) | Engines | [![NuGet](https://img.shields.io/nuget/v/FiftyOne.Pipeline.Web.svg)](https://www.nuget.org/packages/FiftyOne.Pipeline.Web) | Web |
| [![NuGet](https://img.shields.io/nuget/v/FiftyOne.Pipeline.Engines.FiftyOne.svg)](https://www.nuget.org/packages/FiftyOne.Pipeline.Engines.FiftyOne) | Engines.FiftyOne | [![NuGet](https://img.shields.io/nuget/v/FiftyOne.Pipeline.Web.Shared.svg)](https://www.nuget.org/packages/FiftyOne.Pipeline.Web.Shared) | Web.Shared |
| [![NuGet](https://img.shields.io/nuget/v/FiftyOne.Pipeline.AgentSignature.svg)](https://www.nuget.org/packages/FiftyOne.Pipeline.AgentSignature) | AgentSignature | | |

## Introduction

This repository contains all the projects required to build the .NET implementation of the Pipeline API.
Individual engines (For example, device detection) are in separate repositories.

The [specification](https://github.com/51Degrees/specifications/blob/main/pipeline-specification/README.md)
is also available on GitHub and is recommended reading if you wish to understand
the concepts and design of this API.

## Dependencies

Visual Studio 2022 or later is recommended. Although Visual Studio Code can be used for working with most of the projects.

The Pipeline packages are written in C# and target .NET Standard 2.0 and .NET 10. `FiftyOne.Did` targets .NET 10 only.

The Web integration targets the following:
    - .NET 10, in `FiftyOne.Pipeline.Web`
    - .NET Framework 4.6.2, in `FiftyOne.Pipeline.Web.Framework`

The tests run under .NET 10. On Windows the agent signature tests for .NET
Standard also run under .NET Framework 4.6.2, and the tests of
`FiftyOne.Pipeline.Web.Framework` run under .NET Framework 4.6.2 only.

The [tested versions](https://51degrees.com/documentation/_product_summaries__tested_versions.html?utm_source=nuget&utm_medium=package&utm_campaign=51degrees-dotnet&utm_content=fiftyone.pipeline&utm_term=dependencies) page shows the .NET versions that we currently test against. The software may run fine against other versions, but additional caution should be applied.

## Strong naming

All NuGet packages published from this repository are strong-name signed so they can be referenced by strong-named consumer applications (notably .NET Framework hosts that enforce strong-name identity at assembly load).

### How signing is wired

The same `51Degrees.publickey` file is committed at the root of each shipping repo. Signing is configured once via [`Directory.Build.props`](https://github.com/51Degrees/51degrees-dotnet/blob/main/pipeline/Directory.Build.props) and applies to every project:

- **Local developer builds** use the [PublicSign](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/compiler-options/security#publicsign) pattern — the compiler stamps the public key into each assembly so it is identified as strong-named, but no cryptographic signature is produced. Only `51Degrees.publickey` (committed) is needed, so contributors can build and test without any secrets.
- **Production builds (CI only)** receive the matching private `.snk` from a GitHub organization secret, so the assemblies in the published NuGet packages carry a real cryptographic signature.

The same public key token appears on every `FiftyOne.*` DLL shipped from this repo and its upstream library repos (`caching-dotnet`, `common-dotnet`), so the dependency chain remains consistent under strong-name identity checks.

### Why `vendor/Stubble/` exists

Strong-named assemblies can only reference other strong-named assemblies. `FiftyOne.Pipeline.JavaScriptBuilder` depends on [Stubble.Core](https://github.com/StubbleOrg/Stubble), and the upstream NuGet package is not strong-named. A request to publish a strong-named build has been open in that project since December 2019 — see [StubbleOrg/Stubble#85](https://github.com/StubbleOrg/Stubble/issues/85) — with no progress in over five years.

Rather than wait, the Stubble source is vendored under [`vendor/Stubble/`](https://github.com/51Degrees/51degrees-dotnet/tree/main/pipeline/vendor/Stubble) and built from source as a project reference. It inherits the strong-naming configuration from the repo root and ships strong-signed alongside our own assemblies. Stubble is MIT-licensed and the upstream copyright and licence notices are preserved unchanged in the vendored tree.

## Solutions and projects

- **FiftyOne.Pipeline** - The core projects that comprise the Pipeline API.
  - *FiftyOne.Pipeline.Core* - The core Pipeline classes such as Pipeline, FlowData, FlowElement and Evidence.
  - *FiftyOne.Pipeline.Engines* - Functionality for AspectEngines, a specialized FlowElement with additional features.
  - *FiftyOne.Pipeline.Engines.FiftyOne* - Functionality that is specific to 51Degrees aspect engines.
- **FiftyOne.Pipeline.Web** - Projects that are relevant to the Pipeline API ASP.NET integration.
  - *FiftyOne.Pipeline.Web* - ASP.NET Core integration.
  - *FiftyOne.Pipeline.Web.Framework* - ASP.NET Framework integration.
  - *FiftyOne.Pipeline.Web.Minify* - FlowElement which takes the JavaScript function from the JavaScriptBundler element and minifies it.
  - *FiftyOne.Pipeline.Web.Shared* - Shared code that is used by both Core and Framework ASP.NET integrations.
- **FiftyOne.Pipeline.Elements** - Projects for various common Flow Elements that are used by multiple other solutions.
  - *FiftyOne.Pipeline.AgentSignature* - An element that checks the request signature an automated agent sends under the IETF Web Bot Auth protocol and reports which agent signed the request. Where a gateway takes HTTPS and calls the site over HTTP, set the scheme the signatures are checked with, using `SetFixedScheme("https")` on its builder. A fetch of an agent's keys ends at the fetch timeout, which `SetFetchTimeout` sets and which is 5 seconds by default. Within it the element's own client tries the host's addresses in turn, at most the first 8 that may be fetched from. An agent card registry, which `SetRegistry` adds, is kept for an hour with the cards it lists, and is read again when the next signature that names a key directory or a `jwks_uri` arrives.
  - *FiftyOne.Pipeline.DerivedProperty* - An element that computes a new property from properties other elements have already put into the flow data, following a script written in YAML or JSON.
  - *FiftyOne.Pipeline.JavaScriptBuilder* - An element that packages values from all 'JavaScript' properties from all engines into a single JavaScript function.
  - *FiftyOne.Pipeline.JsonBuilder* - An element that serializes all properties from all engines into JSON format.
- **FiftyOne.CloudRequestEngine** - Projects related to making general requests to the 51Degrees cloud.
  - *FiftyOne.Pipeline.CloudRequestEngine* - An engine that makes requests to the 51Degrees cloud service.

## Installation

You can either clone this repository and reference the projects locally or you can reference the [NuGet][nuget] packages directly.

```
Install-Package FiftyOne.Pipeline.Core
Install-Package FiftyOne.Pipeline.Engines
Install-Package FiftyOne.Pipeline.Engines.FiftyOne
Install-Package FiftyOne.Pipeline.Web
Install-Package FiftyOne.Pipeline.Web.Minify
Install-Package FiftyOne.Pipeline.JsonBuilder
Install-Package FiftyOne.Pipeline.JavaScriptBuilder
Install-Package FiftyOne.Pipeline.AgentSignature
Install-Package FiftyOne.Pipeline.CloudRequestEngine
```

Note that the packages have dependencies on each other so you'll never need to install all of them individually.
For example, Installing `FiftyOne.Pipeline.Engines.FiftyOne` will automatically add `FiftyOne.Pipeline.Engines` and `FiftyOne.Pipeline.Core`.

## Examples

### Pipeline Examples

There are several examples available that demonstrate how to make use of the Pipeline API in isolation. These are described in the table below.
If you want examples that demonstrate how to use 51Degrees products such as device detection, then these are available in the corresponding [repository](https://github.com/51Degrees/51degrees-dotnet/tree/main/examples/device-detection) and on our [website](https://51degrees.com/documentation/_device_detection__examples__index.html?utm_source=nuget&utm_medium=package&utm_campaign=51degrees-dotnet&utm_content=fiftyone.pipeline&utm_term=pipeline-examples).

| Example                                   | Description |
|-------------------------------------------|-------------|
| CustomFlowElement\\1. Simple Flow Element  | Shows how to create a custom flow element that returns star sign based on a supplied date of birth. |
| CustomFlowElement\\2. On Premise Engine    | Shows how to modify SimpleFlowElement to make use of the 'engine' functionality and use a custom data file to map dates to star signs rather than relying on hard coded data. |
| CustomFlowElement\\3. Client-side evidence | Shows how to modify SimpleFlowElement to request the data of birth from the user using client-side JavaScript. |
| CustomFlowElement\\4. Cloud Engine         | Shows how to modify SimpleFlowElement to perform the star sign lookup via a cloud service rather than locally. |
| DerivedProperty                           | Shows how to compute a new property from properties already in the flow data, using a script written in YAML. Covers a script built into the package, a script read from a file, building from a configuration file, and what a customer sees when a source property is missing. |
| ResultCaching                             | Shows how the result caching feature works. |
| UsageSharing                              | Shows how to share usage with 51Degrees. This helps us to keep our products up to date and accurate. |
| Did\\CreatorContextWeb                     | A demo web server for the 51Did creator context flow, run the way production does, with the browser verifying and the server redeeming. See Examples\\Did\\README.md. |
| HumanConfidence\\HumanConfidenceWeb        | A demo web server for Human Confidence: the passive level from the request, the browser tests, and the sealed active level redeemed by the server. See Examples\\HumanConfidence\\README.md. |
| HumanConfidence\\HumanConfidenceGate       | A Human Confidence gate in front of product pages and a price API, in one file. A holding page gets the sealed value and the server redeems it. See Examples\\HumanConfidence\\README.md. |
| HumanConfidence\\HumanConfidenceJa4Gate    | A Human Confidence gate for a host whose TLS terminator reports the visitor's JA4 and HTTP/2 settings, in one file. There is no holding page. See Examples\\HumanConfidence\\README.md. |

The CloudRequestEngine\\GettingStarted and CustomFlowElement\\4. Cloud Engine examples require a Resource Key. Each reads the `_51DEGREES_RESOURCE_KEY` environment variable. A resource key with the free properties used by the examples can be created at https://51degrees.com/configure/Wkqxf3Bs?utm_source=nuget&utm_medium=package&utm_campaign=51degrees-dotnet&utm_content=fiftyone.pipeline&utm_term=pipeline-examples.

Every example that calls the 51Degrees cloud (CloudRequestEngine\\GettingStarted, CustomFlowElement\\4. Cloud Engine, Did\\CreatorContextWeb, HumanConfidence\\HumanConfidenceWeb, HumanConfidence\\HumanConfidenceGate, and HumanConfidence\\HumanConfidenceJa4Gate) reads the service to call from the `_51DEGREES_CLOUD_ENDPOINT` environment variable, which is the API base including the `/api/v4/` segment and defaults to `https://cloud.51degrees.com/api/v4/`. This is the same variable the `CloudRequestEngineBuilder` honours when no endpoint is set. A host other than `cloud.51degrees.com` would be used to (a) use an on premise web server, or (b) use a privately hosted version of the 51Degrees cloud for performance reasons. This is the private hosting option of the cloud service. Both run the same service, so the examples work unchanged against either. The 51Degrees cloud offers no star sign product, so the CustomFlowElement\\4. Cloud Engine example says so rather than giving a star sign.

## Web integration

`FiftyOne.Pipeline.Web` provides `FiftyOneMiddleware` for ASP.NET Core, and
`FiftyOne.Pipeline.Web.Framework` provides `PipelineModule` for ASP.NET on
.NET Framework. Each creates one Flow Data for each request, processes it,
and disposes of it when the request ends. Application code reads it through
`IFlowDataProvider` in ASP.NET Core, or through `PipelineCapabilities` from
`Request.Browser` on .NET Framework.

### Flow Data and threads

A Flow Data cannot be used by two threads at once. A controller handles each
request one step at a time, so reading the Flow Data there is safe. An
application that hands work from a request to another thread or task reads
the values that work needs from the Flow Data on the request's thread, into
its own variables, and passes those values, not the Flow Data. The Flow Data
is disposed of when the request ends, so work that outlives the request must
not keep it either. A Flow Data is not safe to use from several threads at
once, and an application that shares one across threads is responsible for
any locking.

The values of an on-premise Engine, such as Device Detection or IP
Intelligence, are read from native memory when they are asked for, and no lock
is taken. So the Engine's Element Data is not safe to use from several threads
at once either, a read included. A Flow Element in a parallel group that reads
such values is responsible for that too.

This controller, based on the NetCore example, hands values to another task.

```csharp
// _statistics is a service of the application's own, which the controller
// is given in its constructor.
public IActionResult Index()
{
    var math = _flow.GetFlowData()?.Get(MathElement.math);
    if (math == null)
    {
        return View();
    }
    // Read on the request's thread, into variables of its own.
    var operation = math.Operation;
    var result = math.Result;
    // Hand the values, not the Flow Data, to the other task.
    _ = Task.Run(() => _statistics.Count(operation, result));
    ViewData["Message"] = $"{operation} = {result}";
    return View();
}
```

## Cancelling processing

Pass a `CancellationToken` to `CreateFlowData` to stop processing when the token
is cancelled. The pipeline checks the token between elements, so once it is
cancelled no further elements run.

```csharp
using var cts = new CancellationTokenSource();
using var flowData = pipeline.CreateFlowData(cts.Token);
flowData.AddEvidence("key", "value");

// Cancel processing if it has not finished within one second (for example
// when a web request is aborted). Elements after the cancellation point are
// skipped.
cts.CancelAfter(TimeSpan.FromSeconds(1));
flowData.Process();
```

In the ASP.NET Core integration the token is wired to `HttpContext.RequestAborted`,
and in the .NET Framework integration to `HttpResponse.ClientDisconnectedToken`, so
processing stops automatically when the client disconnects.

An element with long-running work can check `flowData.GetStopToken()` itself
to stop sooner; elements that don't are simply skipped once the token is cancelled.

## Errors and log entries

The Cloud Request Engine leaves the License Key, the sealed Human Confidence
result, and the transaction out of its own error messages.

An exception that your own `HttpClient` or handler throws is given back as the
same object. The License Key, the sealed result, and the transaction are hidden
in its message where that can be set, and nothing else on it is changed.

A log entry about an error of the Cloud Request Engine holds the text of the
error and not the exception. The License Key, the sealed result, and the
transaction are left out of that text. The same goes for an entry about another
element that throws the engine's exception again, on its own or as a cause. An
entry about any other error in the Pipeline leaves them out too. The
transaction is the one kept for the page, sent or not, and any `transaction` or
`challenge` in the Evidence. The License Key of every Cloud Request Engine in
the Pipeline is left out. In a Pipeline with a `DerivedCloudEngine` and no Cloud
Request Engine, the values in the Evidence are left out.

The message of the error that `Process` throws, which is an `AggregateException`
or a type derived from it, and the `errors` the JSON Builder writes, leave the
same values out. `IFlowData.Errors` and
`InnerExceptions` hold the exceptions themselves.

In `JsonResponse` of `CloudRequestData`, `(hidden)` takes the place of the
License Key. In the reason a Property has no value it takes the place of the
sealed result, the transaction, the challenge, and the page id of the request
too. A number equal to the License Key becomes the string `"(hidden)"`.
Everything else is as the service sent it.

A request with a value named `humanconfidence`, `humanconfidencepage`,
`transaction`, or `challenge`, under any prefix, is not cached. It is neither
served from the results cache nor stored in it. A blank value isn't counted.

An element of your own can do the same for its values. Override `ErrorLogText`
of `FlowElementBase`, which is given the error, its text, and the element that
reports it, and returns the text to log. Where no element returns any, the log
entry holds the exception.

## Tracing

The pipeline emits an OpenTelemetry-compatible tracing span for every flow
element executed by `flowData.Process()`, from an `ActivitySource` named
`FiftyOne.Pipeline` (also available as
`FiftyOne.Pipeline.Core.Constants.TRACING_SOURCE_NAME`). Nothing is emitted
unless something listens to that source, so there is no cost when tracing
is not configured.

Each span is named `element.<ElementDataKey>` (for example `element.device`)
and carries `element.type` and `element.data_key` tags. Elements inside a
parallel section each get their own span; the parallel wrapper itself does
not emit one. An element that throws marks its span with error status;
error handling is otherwise unchanged.

The spans attach to the caller's current `Activity`, so they group into
one trace when something already traces the request, as the ASP.NET Core
instrumentation does. Without an ambient activity (a console application
or a background worker), each element span becomes its own single-span
trace; start an activity around `flowData.Process()` to group them.

Register the source with your tracer to collect the spans:

```csharp
services.AddOpenTelemetry().WithTracing(tracing =>
{
    tracing.AddSource("FiftyOne.Pipeline");
    // exporter configuration goes here
});
```

## Tests

- **FiftyOne.Pipeline.CloudRequestEngine.Tests** - Tests for the CloudRequestEngine and builder.
- **FiftyOne.Pipeline.Core.Tests** - Tests for FlowElement and FlowData base classes.
- **FiftyOne.Pipeline.Engines.Tests** - Tests for AspectEngines and AspectData base classes.
- **FiftyOne.Pipeline.Engines.FiftyOne.Tests** - Tests for 51Degrees specific aspect engines.
- **FiftyOne.Pipeline.Examples.Tests** - Tests for developer examples. This will automatically run all the examples and ensure they do not crash.
- **FiftyOne.Pipeline.Web.Tests** - Tests for web integration functionality.

The tests can be run from within Visual Studio or (in most cases) by using the `dotnet test` command line tool.

## Project documentation

For complete documentation on the Pipeline API and associated engines, see the [51Degrees documentation site][Documentation].

[Documentation]: https://51degrees.com/documentation/index.html?utm_source=nuget&utm_medium=package&utm_campaign=51degrees-dotnet&utm_content=fiftyone.pipeline&utm_term=project-documentation
[nuget]: https://www.nuget.org/profiles/51Degrees

## Find out more

- [Build your own](https://51degrees.com/build-your-own?utm_source=nuget&utm_medium=package&utm_campaign=51degrees-dotnet&utm_content=fiftyone.pipeline&utm_term=find-out-more-build-your-own)
- [Pipeline API documentation](https://51degrees.com/documentation/_pipeline_api__concepts__pipeline_basics.html?utm_source=nuget&utm_medium=package&utm_campaign=51degrees-dotnet&utm_content=fiftyone.pipeline&utm_term=find-out-more-documentation)
- [Pipeline API examples](https://51degrees.com/documentation/_pipeline_api__examples__index.html?utm_source=nuget&utm_medium=package&utm_campaign=51degrees-dotnet&utm_content=fiftyone.pipeline&utm_term=find-out-more-examples)
- https://github.com/51Degrees/51degrees-dotnet
