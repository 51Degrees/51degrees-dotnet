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
using FiftyOne.Pipeline.Core.Configuration;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Engines;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.Linq;
using System.Net.Http;

/// <summary>
/// @example Cloud/TAC-Console/Program.cs
///
/// This example shows how to use the 51Degrees Cloud service to lookup the details of a device 
/// based on a given 'TAC'. More background information on TACs can be found through various online 
/// sources such as <a href="https://en.wikipedia.org/wiki/Type_Allocation_Code">Wikipedia</a>.
/// 
/// This example is available in full on [GitHub](https://github.com/51Degrees/51degrees-dotnet/blob/main/examples/device-detection/Cloud/TAC-Console/Program.cs). 
/// 
/// @include{doc} example-require-resourcekey.txt
///
/// Required NuGet Dependencies:
/// - [FiftyOne.DeviceDetection](https://www.nuget.org/packages/FiftyOne.DeviceDetection/)
/// - [Microsoft.Extensions.Configuration.Json](https://www.nuget.org/packages/Microsoft.Extensions.Configuration.Json/)
/// - [Microsoft.Extensions.DependencyInjection](https://www.nuget.org/packages/Microsoft.Extensions.DependencyInjection/)
/// - [Microsoft.Extensions.Logging.Console](https://www.nuget.org/packages/Microsoft.Extensions.Logging.Console/)
/// </summary>
namespace FiftyOne.DeviceDetection.Examples.Cloud.TacLookup
{
    public class Program
    {
        public class Example
        {
            // Example values to use when looking up device details from TACs.
            public const string Tac1 = "35925406";
            public const string Tac2 = "86386802";

            /// <summary>
            /// The line written instead of any lookup when the resource key
            /// does not include the hardware lookup.
            /// </summary>
            public const string NoHardwareLookup =
                "The resource key does not include " +
                "HardwarePlatform.Profiles, the hardware lookup this " +
                "example needs, so no devices are listed. Create a " +
                "resource key that includes it at " +
                "https://51degrees.com/configure/QKyYH5XT?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-cloud-tac-console-program.cs&utm_term=no-hardware-lookup" +
                ", or contact us about it at " +
                "https://51degrees.com/contact-us?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-cloud-tac-console-program.cs&utm_term=no-hardware-lookup" +
                ".";

            public void Run(IServiceProvider serviceProvider, TextWriter output)
            {
                output.WriteLine("This example shows the details of devices " +
                    "associated with a given 'Type Allocation Code' or 'TAC'.");
                output.WriteLine("More background information on TACs can be " +
                    "found through various online sources such as Wikipedia: " +
                    "https://en.wikipedia.org/wiki/Type_Allocation_Code");
                output.WriteLine("----------------------------------------");

                var pipelineOptions = serviceProvider.GetRequiredService<PipelineOptions>();
                var loggerFactory = serviceProvider.GetRequiredService<ILoggerFactory>();

                // In this example, we use the FiftyOnePipelineBuilder and configure it from a file.
                // For a demonstration of how to do this in code instead, see the
                // NativeModelLookup example.
                // For more information about builders in general see the documentation at
                // https://51degrees.com/documentation/_pipeline_api__concepts__configuration__builders__index.html?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-cloud-tac-console-program.cs&utm_term=run

                // Create the pipeline using the service provider and the configured options.
                using (var pipeline = new FiftyOnePipelineBuilder(loggerFactory, serviceProvider)
                    .BuildFromConfiguration(pipelineOptions))
                {
                    // The engine's properties are the ones the resource key
                    // includes, so without Profiles there is nothing to look
                    // up.
                    var includesProfiles = pipeline
                        .GetElement<HardwareProfileCloudEngine>()
                        .Properties.Any(p => string.Equals(p.Name, "Profiles",
                            StringComparison.OrdinalIgnoreCase));
                    if (includesProfiles == false)
                    {
                        output.WriteLine(NoHardwareLookup);
                        return;
                    }

                    // Pass a TAC into the pipeline and list the matching devices.
                    AnalyseTac(Tac1, pipeline, output);
                    AnalyseTac(Tac2, pipeline, output);
                }
            }

            static void AnalyseTac(string tac, IPipeline pipeline, TextWriter output)
            {
                // Create the FlowData instance.
                using (var data = pipeline.CreateFlowData())
                {
                    // Add the TAC as evidence.
                    data.AddEvidence(Shared.Constants.EVIDENCE_QUERY_TAC_KEY, tac);
                    // Process the supplied evidence.
                    data.Process();
                    // Get result data from the flow data.
                    var result = data.Get<MultiDeviceDataCloud>();
                    output.WriteLine($"Which devices are associated with the TAC '{tac}'?");
                    // The 'MultiDeviceDataCloud' object contains one or more instances
                    // implementing 'IDeviceData'.
                    // This is the same interface used for standard device detection, so we have
                    // access to all the same properties.
                    if (result.Profiles.Count == 0)
                    {
                        output.WriteLine(
                            "\tNo devices are associated with this TAC.");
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

            /// <summary>
            /// This Run method is called by the example test to avoid the need to duplicate the 
            /// service provider setup logic.
            /// </summary>
            /// <param name="options"></param>
            /// <param name="output"></param>
            /// <param name="httpClient">
            /// The client that sends requests to the cloud service, or null
            /// for a new one.
            /// </param>
            public void Run(
                PipelineOptions options,
                TextWriter output,
                HttpClient httpClient = null)
            {
                // Initialize a service collection which will be used to create the services
                // required by the Pipeline and manage their lifetimes.
                using (var serviceProvider = new ServiceCollection()
                    // Add the configuration to the services collection.
                    .AddSingleton(options)
                    // Make sure we're logging to the console.
                    .AddLogging(l => l.AddConsole())
                    // Add an HttpClient instance. This is used for making requests to the
                    // cloud service.
                    .AddSingleton(httpClient ?? new HttpClient())
                    // Add the builders that will be needed to create the engines specified in the 
                    // configuration file.
                    .AddSingleton<CloudRequestEngineBuilder>()
                    .AddSingleton<HardwareProfileCloudEngineBuilder>()
                    .BuildServiceProvider())
                {
                    // Get the resource key setting from the config file. 
                    var resourceKey = options.GetResourceKey();

                    // If we don't have a resource key then log an error.
                    if (string.IsNullOrWhiteSpace(resourceKey))
                    {
                        serviceProvider.GetRequiredService<ILogger<Program>>().LogWarning(
                            $"No resource key specified on the command line or in " +
                            $"the environment variable '{ExampleUtils.CLOUD_RESOURCE_KEY_ENV_VAR}'. " +
                            $"The 51Degrees cloud service is accessed using a 'ResourceKey'. " +
                            $"For more information see " +
                            $"https://51degrees.com/documentation/_services__cloud__resource_keys.html?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-cloud-tac-console-program.cs&utm_term=resource-key-required. " +
                            $"TAC lookup requires a paid subscription. See " +
                            $"https://51degrees.com/pricing?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-cloud-tac-console-program.cs&utm_term=resource-key-required to get a paid subscription with " +
                            $"more properties. Once subscribed, a resource key with the " +
                            $"properties required by this example " +
                            $"can be created at https://51degrees.com/configure/QKyYH5XT?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-cloud-tac-console-program.cs&utm_term=resource-key-required. You " +
                            $"can now populate the environment variable mentioned at the start " +
                            $"of this message with the resource key or pass it as the first " +
                            $"argument on the command line.");
                    }
                    else
                    {
                        new Example().Run(serviceProvider, output);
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

            // Load the configuration file
            var config = new ConfigurationBuilder()
                .AddJsonFile("appsettings.json")
                .Build();

            // Bind the configuration to a pipeline options instance
            PipelineOptions options = new PipelineOptions();
			var section = config.GetRequiredSection("PipelineOptions");
            // Use the 'ErrorOnUnknownConfiguration' option to warn us if we've got any
            // misnamed configuration keys.
            section.Bind(options, (o) => { o.ErrorOnUnknownConfiguration = true; });

            // Get the resource key setting from the config file. 
            var resourceKeyFromConfig = options.GetResourceKey();
            var configHasKey = string.IsNullOrWhiteSpace(resourceKeyFromConfig) == false &&
                    resourceKeyFromConfig.StartsWith("!!") == false;

            // If no resource key is specified in the config file then override it with the key
            // from the environment variable / command line. 
            if (configHasKey == false)
            {
                options.SetResourceKey(resourceKey);
            }
            // Wait as long for each cloud request as the environment says, if it does.
            options.SetCloudTimeout(ExampleUtils.GetCloudTimeoutFromEnv());

            // Each failure is reported in plain words and the example still
            // ends with the Find out more section. A failed request to the
            // cloud service, and a key that includes the lookup but not
            // every property this example displays, end with exit code 1.
            try
            {
                new Example().Run(options, Console.Out);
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
                // FiftyOne.Pipeline.CloudRequestEngine 4.5.130 and earlier
                // throw this while building the pipeline for a key without
                // the 'hardware' properties, rather than giving the engine
                // none.
                Console.WriteLine(Example.NoHardwareLookup);
            }
            catch (PipelineConfigurationException exception)
            {
                // Building from the configuration file reports a failure,
                // including a request the cloud service refused, in this
                // exception's message rather than as the failure itself.
                Console.WriteLine("The example stopped because the " +
                    "pipeline could not be built from its configuration.");
                Console.WriteLine(exception.Message);
                Environment.ExitCode = 1;
            }
            catch (PropertyMissingException exception)
            {
                ExampleUtils.ReportMissingProperties(
                    exception,
                    Console.Out,
                    "every 'hardware' property this example displays, " +
                    "which needs a paid subscription",
                    "https://51degrees.com/configure/QKyYH5XT?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-cloud-tac-console-program.cs&utm_term=resource-key-required",
                    ContentSlug,
                    new[] { "TAC" });
                Environment.ExitCode = 1;
            }

            ExampleUtils.WriteFindOutMore(
                Console.Out, ContentSlug, onPremise: false);
        }

        /// <summary>
        /// This file as a lower case slug, which tags the links in the
        /// closing section.
        /// </summary>
        private const string ContentSlug =
            "examples-cloud-tac-console-program.cs";
    }
}
