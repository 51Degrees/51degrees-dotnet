## Examples

The examples provided demonstrate how to use the 51Degrees device detection in
both cloud-based and on-premise environments. They showcase different aspects of
device detection, including retrieving device details based on User-Agent and
User-Agent Client Hints HTTP header values, accessing meta-data, performing TAC
and native model lookups, viewing match metrics, offline processing, and
performance optimization. These examples serve as practical guides for
developers to understand and implement device detection capabilities within
their applications.

## Cloud resource keys

The cloud property tiers changed in May 2026. The examples and this
documentation now reflect what is free and what needs a paid subscription.

A free resource key that selects the free tier properties can be created
[here](https://51degrees.com/configure/Wkqxf3Bs?utm_source=github&utm_medium=readme&utm_campaign=51degrees-dotnet&utm_content=readme.md&utm_term=cloud-resource-keys). A resource key that also
includes the paid properties used by the examples can be created
[here](https://51degrees.com/configure/hYzn3TV3?utm_source=github&utm_medium=readme&utm_campaign=51degrees-dotnet&utm_content=readme.md&utm_term=cloud-resource-keys). See
https://51degrees.com/pricing?utm_source=github&utm_medium=readme&utm_campaign=51degrees-dotnet&utm_content=readme.md&utm_term=cloud-resource-keys to get a paid subscription with more properties.

Of the properties the examples display, the free tier includes:

- IsMobile, DeviceType, IsCrawler, DeviceId, UserAgents
- ScreenPixelsWidth, ScreenPixelsHeight, ScreenPixelsHeightJavaScript
- The three SetHeader*Accept-CH properties
- JavascriptGetHighEntropyValues

Any paid Resource Key includes:

- HardwareVendor, HardwareName, HardwareModel
- PlatformVendor, PlatformName, PlatformVersion
- BrowserVendor, BrowserName, BrowserVersion
- ScreenPixelsWidthJavaScript, JavascriptHardwareProfile, Promise, Fetch

Only a Pro or Bespoke Resource Key includes:

- PriceBand
- The TAC and native model hardware profile properties

To use the resource key in the example it can be supplied as an environment
variable called "_51DEGREES_RESOURCE_KEY".

Some on-premise examples require you to provide a license key. You can find
out about resource keys and license keys at our [pricing
page](https://51degrees.com/pricing?utm_source=github&utm_medium=readme&utm_campaign=51degrees-dotnet&utm_content=readme.md&utm_term=cloud-resource-keys-2).

## On-premise data file

The on-premise examples need a device detection data file. The examples locate
the file in the following order:

1. The "_51DEGREES_DD_PATH" environment variable, which can be set to an
   explicit path to the data file.
2. The data submodule of this repository, `cxx/data`. When the free 'Lite'
   file is missing, the example downloads it there with the data
   repository's script, and prints the command it runs.
3. A search of the folder hierarchy, walking up from the working directory,
   for the expected data file name.

## Running examples with changes to Pipeline packages

A common use case is to make a change to the Device Detection or Pipeline
packages in this repository and then use these examples to observe the
results of the change.

By default, the examples use the packages published to NuGet. To build them
against the projects in this repository instead, set `_51DEGREES_REFERENCES`
to `Project`, as the
[root README](https://github.com/51Degrees/51degrees-dotnet/blob/main/README.md#package-and-project-references) describes,
for example from the root of the repository:

```
dotnet build FiftyOne.slnx -p:_51DEGREES_REFERENCES=Project
```

The tables below describe the examples available in this repository.

### Cloud

| Example                       | Description                                                                                                                                                                                                                     |
|-------------------------------|---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| GettingStarted-Console        | How to use the 51Degrees Cloud service to determine details about a device based on its User-Agent and User-Agent Client Hints HTTP header values.                                                                              |
| GettingStarted-Web            | How to use the 51Degrees Cloud service to determine details about a device as part of a simple ASP.NET website.                                                                                                                 |
| GettingStarted-Web-ClientOnly | A simple ASP.NET website used for integration testing with cloud services. Defaults to using cloud.51degrees.com as the cloud end point.                                                                                        |
| Metadata                      | How to access the meta-data that relates to things like the properties populated device detection                                                                                                                               |
| TacLookup                     | How to get device details from a TAC (Type Allocation Code) using the 51Degrees cloud service.                                                                                                                                  |
| NativeModelLookup             | How to get device details from a native model name using the 51Degrees cloud service.                                                                                                                                           |
| GetAllProperties              | How to iterate through all properties available in the cloud response.                                                                                                                                                          |
| pmp-web                       | Pages carrying the 51Degrees Preference Management Platform and the client script in every arrangement the shared browser tests check, built as plain files so every language can serve the same pages. See its README.     |
| ClientHints                   | Legacy example. Retained for the associated automated tests. See GettingStarted-Web instead.                                                                                                                                    |
| ClientHints Not Integrated    | Legacy example. Our ASP.NET integration will automatically set the `Accept-CH` header that is used to request User-Agent Client Hints headers.This example demonstrates how to do this without using the integration component. |
| Framework-Web                 | How to use the 51Degrees Cloud service to determine details about a device as part of a simple ASP Framework website using System.Web.                                                                                          |

### On-Premise

| Example                    | Description                                                                                                                                                                                                                      |
|----------------------------|----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| GettingStarted-Console     | How to use the 51Degrees on-premise device detection API to determine details about a device based on its User-Agent and User-Agent Client Hints HTTP header values.                                                             |
| GettingStarted-Web         | How to use the 51Degrees on-premise service to determine details about a device as part of a simple ASP.NET website.                                                                                                             |
| Metadata-Console           | How to access the meta-data that relates to things like the properties populated device detection                                                                                                                                |
| OfflineProcessing-Console  | Example showing how to ingest a file containing data from web requests and perform detection against the entries.                                                                                                                |
| Performance-Console        | How to configure the various performance options and run a simple performance test.                                                                                                                                              |
| PerformanceMultiProperty-Console | Clock-time performance test that reads every available scalar property on each detection, plus an isolated property-read throughput, to measure the on-premise property-read path.                                          |
| PerformanceSweep-Console   | Clock-time performance test that sweeps the number of properties read per detection, showing how end-to-end throughput moves from detection-dominated to read-dominated.                                                          |
| UpdateDataFile-Console     | How to configure the Pipeline to automatically update the device detection data file on startup.                                                                                                                                 |
| MatchMetrics-Console       | How to retrieve meta data concerning properties and values from the data file.                                                                                                                                                   |
| ClientHints                | Legacy example. Retained for the associated automated tests. See GettingStarted-Web instead.                                                                                                                                     |
| ClientHints Not Integrated | Legacy example. Our ASP.NET integration will automatically set the `Accept-CH` header that is used to request User-Agent Client Hints headers. This example demonstrates how to do this without using the integration component. |
| Framework-Web              | How to use the 51Degrees on-premise service to determine details about a device as part of a simple ASP Framework website using System.Web.                                                                                      |

## Flow Data and threads

A Flow Data cannot be used by two threads at once. The web examples handle
each request one step at a time, and read the Flow Data there. An application
that hands work from a request to another thread or task reads the values that
work needs from the Flow Data on the request's thread, into its own variables,
and passes those values, not the Flow Data. The Flow Data is disposed of when
the request ends, so work that outlives the request must not keep it either.
The [pipeline README](https://github.com/51Degrees/51degrees-dotnet/blob/main/pipeline/README.md#flow-data-and-threads) shows such a hand-off.
