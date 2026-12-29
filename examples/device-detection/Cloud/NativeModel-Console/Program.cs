/* *********************************************************************
 * This Original Work is copyright of 51 Degrees Mobile Experts Limited.
 * Copyright 2026 51 Degrees Mobile Experts Limited, Davidson House,
 * Forbury Square, Reading, Berkshire, United Kingdom RG1 3EU.
 *
 * This Original Work is licensed under the European Union Public Licence
 * (EUPL) v.1.2 and is subject to its terms as set out below.
 *
 * If a copy of the EUPL was not distributed with this file, You can obtain
 * one at https://opensource.org/licenses/EUPL-1.2.
 *
 * The 'Compatible Licences' set out in the Appendix to the EUPL (as may be
 * amended by the European Commission) shall be deemed incompatible for
 * the purposes of the Work and the provisions of the compatibility
 * clause in Article 5 of the EUPL shall not apply.
 *
 * If using the Work as, or as part of, a network application, by
 * including the attribution notice(s) required under Article 5 of the EUPL
 * in the end user terms of the application under an appropriate heading,
 * such notice(s) shall fulfill the requirements of that article.
 * ********************************************************************* */

using FiftyOne.DeviceDetection.Cloud.Data;
using FiftyOne.DeviceDetection.Cloud.FlowElements;
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines;
using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.Linq;
using System.Net.Http;

/// <summary>
/// @example Cloud/NativeModel-Console/Program.cs
///
/// This example shows how to use the 51Degrees Cloud service to lookup the details of a device 
/// based on a given 'native model name'. Native model name is a string of characters that are 
/// returned from a query to the device's OS. 
/// There are different mechanisms to get native model names for 
/// [Android devices](https://developer.android.com/reference/android/os/Build#MODEL) and 
/// [iOS devices](https://gist.github.com/soapyigu/c99e1f45553070726f14c1bb0a54053b#file-machinename-swift)
/// 
/// This example is available in full on [GitHub](https://github.com/51Degrees/51degrees-dotnet/blob/main/examples/device-detection/Cloud/NativeModel-Console/Program.cs). 
/// 
/// @include{doc} example-require-resourcekey.txt
///
/// Required NuGet Dependencies:
/// - [FiftyOne.DeviceDetection](https://www.nuget.org/packages/FiftyOne.DeviceDetection/)
/// - [Microsoft.Extensions.Logging.Console](https://www.nuget.org/packages/Microsoft.Extensions.Logging.Console/)
/// </summary>
namespace FiftyOne.DeviceDetection.Examples.Cloud.NativeModelLookup
{
    public class Program
    {
        public class Example
        {
            // Example values to use when looking up device details from native model names.
            public const string NativeModel1 = "SC-03L";
            public const string NativeModel2 = "iPhone11,8";

            /// <summary>
            /// The line written instead of any lookup when the resource key
            /// does not include the hardware lookup.
            /// </summary>
            public const string NoHardwareLookup =
                "The resource key does not include " +
                "HardwarePlatform.Profiles, the hardware lookup this " +
                "example needs, so no devices are listed. Create a " +
                "resource key that includes it at " +
                "https://51degrees.com/configure/QKyYH5XT?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-cloud-nativemodel-console-program.cs&utm_term=no-hardware-lookup" +
                ", or contact us about it at " +
                "https://51degrees.com/contact-us?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-cloud-nativemodel-console-program.cs&utm_term=no-hardware-lookup" +
                ".";

            /// <summary>
            /// Runs the example.
            /// </summary>
            /// <param name="cloudRequestTimeoutSeconds">
            /// The seconds a request to the cloud service may take, or null
            /// for the default of 2 seconds. The tests give a longer one.
            /// </param>
            /// <param name="httpClient">
            /// The client that sends requests to the cloud service, or null
            /// for a new one.
            /// </param>
            public void Run(string resourceKey, ILoggerFactory loggerFactory, 
                TextWriter output, string cloudEndPoint = "",
                int? cloudRequestTimeoutSeconds = null,
                HttpClient httpClient = null)
            {
                output.WriteLine("This example shows the details of devices " +
                    "associated with a given 'native model name'.");
                output.WriteLine($"The native model name can be retrieved by " +
                    $"code running on the device (For example, a mobile app).");
                output.WriteLine($"For Android devices, see " +
                    $"https://developer.android.com/reference/android/os/Build#MODEL");
                output.WriteLine($"For iOS devices, see " +
                    $"https://gist.github.com/soapyigu/c99e1f45553070726f14c1bb0a54053b#file-machinename-swift");
                output.WriteLine("----------------------------------------");

                httpClient = httpClient ?? new HttpClient();

                // This example creates the pipeline and engines in code. For a demonstration
                // of how to do this using a configuration file instead, see the TacLookup example.
                // For more information about builders in general see the documentation at
                // https://51degrees.com/documentation/_pipeline_api__concepts__configuration__builders__index.html?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-cloud-nativemodel-console-program.cs&utm_term=run
                var cloudRequestEngineBuilder = new CloudRequestEngineBuilder(loggerFactory, httpClient)
                    .SetResourceKey(resourceKey);

                // If a cloud endpoint has been provided then set the
                // cloud pipeline endpoint. 
                if (string.IsNullOrWhiteSpace(cloudEndPoint) == false)
                {
                    cloudRequestEngineBuilder.SetEndPoint(cloudEndPoint);
                }
                if (cloudRequestTimeoutSeconds.HasValue)
                {
                    cloudRequestEngineBuilder.SetTimeOutSeconds(
                        cloudRequestTimeoutSeconds.Value);
                }

                // Create the cloud request engine.
                var cloudEngine = cloudRequestEngineBuilder.Build();
                // Create the hardware profile engine to process the response from the
                // request engine.
                var propertyKeyedEngine = new HardwareProfileCloudEngineBuilder(loggerFactory)
                    .Build();
                // Create the pipeline using the engines. Disposing the pipeline also
                // disposes the engines.
                using (var pipeline = new PipelineBuilder(loggerFactory)
                    .AddFlowElement(cloudEngine)
                    .AddFlowElement(propertyKeyedEngine)
                    .Build())
                {
                    // The engine's properties are the ones the resource key
                    // includes, so without Profiles there is nothing to look
                    // up.
                    var includesProfiles = propertyKeyedEngine.Properties
                        .Any(p => string.Equals(p.Name, "Profiles",
                            StringComparison.OrdinalIgnoreCase));
                    if (includesProfiles == false)
                    {
                        output.WriteLine(NoHardwareLookup);
                        return;
                    }

                    // Pass a native model into the pipeline and list the matching devices.
                    AnalyseNativeModel(NativeModel1, pipeline, output);
                    // Repeat for an alternative native model name.
                    AnalyseNativeModel(NativeModel2, pipeline, output);
                }
            }

            static void AnalyseNativeModel(string nativemodel, IPipeline pipeline, TextWriter output)
            {
                // Create the FlowData instance. This is wrapped in a using block to ensure 
                // resources are disposed correctly.
                using (var data = pipeline.CreateFlowData())
                {
                    // Add the native model key as evidence.
                    data.AddEvidence(Shared.Constants.EVIDENCE_QUERY_NATIVE_MODEL_KEY, nativemodel);
                    // Process the supplied evidence.
                    data.Process();
                    // Get result data from the flow data.
                    var result = data.Get<MultiDeviceDataCloud>();
                    output.WriteLine($"Which devices are associated with the " +
                        $"native model name '{nativemodel}'?");
                    // The 'MultiDeviceDataCloud' object contains one or more instances
                    // implementing 'IDeviceData'.
                    // This is the same interface used for standard device detection, so we have
                    // access to all the same properties.
                    if (result.Profiles.Count == 0)
                    {
                        output.WriteLine("\tNo devices are associated with " +
                            "this native model name.");
                    }
                    foreach (var device in result.Profiles)
                    {
                        var vendor = device.HardwareVendor.GetHumanReadable();
                        var name = device.HardwareName.GetHumanReadable();
                        var model = device.HardwareModel.GetHumanReadable();
                        output.WriteLine($"\t{vendor} {name} ({model})");
                    }
                }
            }
        }

        static void Main(string[] args)
        {
            // Use the command line args to get the resource key if present.
            // Otherwise, get it from the environment variable.
            string resourceKey = args.Length > 0 ? args[0] :
                ExampleUtils.GetResourceKeyFromEnv();

            // Configure a logger to output to the console.
            var loggerFactory = LoggerFactory.Create(b => b.AddConsole());
            var logger = loggerFactory.CreateLogger<Program>();

            if (string.IsNullOrEmpty(resourceKey))
            {
                logger.LogWarning($"No resource key specified on the command line or in the " +
                    $"environment variable '{ExampleUtils.CLOUD_RESOURCE_KEY_ENV_VAR}'. " +
                    $"The 51Degrees cloud service is accessed using a 'ResourceKey'. " +
                    $"For more information " +
                    $"see https://51degrees.com/documentation/_services__cloud__resource_keys.html?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-cloud-nativemodel-console-program.cs&utm_term=resource-key-required. " +
                    $"Native model lookup requires a paid subscription. See " +
                    $"https://51degrees.com/pricing?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-cloud-nativemodel-console-program.cs&utm_term=resource-key-required to get a paid subscription with more " +
                    $"properties. Once subscribed, a resource " +
                    $"key with the properties required by this example can be created at " +
                    $"https://51degrees.com/configure/QKyYH5XT?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-cloud-nativemodel-console-program.cs&utm_term=resource-key-required. You can now populate the " +
                    $"environment variable mentioned at the start of this message with the " +
                    $"resource key or pass it as the first argument on the command line.");
            }
            else
            {
                // Each failure is reported in plain words and the example
                // still ends with the Find out more section. A failed
                // request to the cloud service, and a key that includes the
                // lookup but not every property this example displays, end
                // with exit code 1.
                try
                {
                    new Example().Run(
                        resourceKey,
                        loggerFactory,
                        Console.Out,
                        cloudRequestTimeoutSeconds:
                            ExampleUtils.GetCloudTimeoutFromEnv());
                }
                catch (Exception exception)
                    when (ExampleUtils.IsCloudFailure(exception))
                {
                    ExampleUtils.ReportCloudFailure(exception, Console.Out);
                    Environment.ExitCode = 1;
                }
                catch (PipelineException exception)
                    when (ExampleUtils.IsProductMissing(exception, "hardware"))
                {
                    // FiftyOne.Pipeline.CloudRequestEngine 4.5.130 and
                    // earlier throw this while building the pipeline for a
                    // key without the 'hardware' properties, rather than
                    // giving the engine none.
                    Console.WriteLine(Example.NoHardwareLookup);
                }
                catch (PropertyMissingException exception)
                {
                    ExampleUtils.ReportMissingProperties(
                        exception,
                        Console.Out,
                        "every 'hardware' property this example displays, " +
                        "which needs a paid subscription",
                        "https://51degrees.com/configure/QKyYH5XT?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-cloud-nativemodel-console-program.cs&utm_term=resource-key-required",
                        ContentSlug,
                        new[] { "NativeModel" });
                    Environment.ExitCode = 1;
                }
            }

            // Dispose the logger to ensure any messages get flushed
            loggerFactory.Dispose();

            ExampleUtils.WriteFindOutMore(
                Console.Out, ContentSlug, onPremise: false);
        }

        /// <summary>
        /// This file as a lower case slug, which tags the links in the
        /// closing section.
        /// </summary>
        private const string ContentSlug =
            "examples-cloud-nativemodel-console-program.cs";
    }
}
