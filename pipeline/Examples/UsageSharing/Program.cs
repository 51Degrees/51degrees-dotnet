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

using FiftyOne.Pipeline.Core.Configuration;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Net.Http;

/// <summary>
/// @example UsageSharing/Program.cs
///
/// @include{doc} example-usage-sharing-intro.txt
/// 
/// Usage sharing is enabled by default if using a pipeline builder 
/// that is derived from FiftyOnePipelineBuilder.
/// For instance, the DeviceDetectionPipelineBuilder.
/// In this example, we show how to add a ShareUsageElement to a 
/// Pipeline using configuration.
/// 
/// As with all ElementBuilders, this can also be handled in code, 
/// using the ShareUsageBuilder. The commented section in the example 
/// demonstrates this.
/// 
/// The appsettings.json file contains all the configuration options.
/// These are all optional, so each can be omitted if the default 
/// for that option is sufficient:
/// 
/// @include UsageSharing/appsettings.json
/// 
/// For further details of what each setting does, see the 
/// [Share Usage reference](https://51degrees.com/documentation/_pipeline_api__features__usage_sharing.html?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-usagesharing-program.cs&utm_term=header) 
///
/// This example is available in full on [GitHub](https://github.com/51Degrees/51degrees-dotnet/blob/main/pipeline/Examples/UsageSharing/Program.cs).
/// 
/// Expected output
/// ```
/// Constructing pipeline from configuration file.
/// 
/// Pipeline created with share usage element, evidence processed 
/// with this pipeline will now be shared with 51Degrees using the 
/// specified configuration.
/// ```
/// </summary>
namespace Examples.UsageSharing
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var instance = new Program();
            instance.RunExample();
            WriteFindOutMore();

            Console.WriteLine("==========================================");
            Console.WriteLine("Example complete.");
            // Only wait for a key where there is a keyboard to press one
            // on, so the example also runs to completion from a script.
            if (Console.IsInputRedirected == false)
            {
                Console.WriteLine("Press any key to exit.");
                Console.ReadKey();
            }
        }

        /// <summary>
        /// Print where to find out more, so that anyone this example is
        /// shown to can follow up from the output itself.
        /// </summary>
        private static void WriteFindOutMore()
        {
            Console.WriteLine("==========================================");
            Console.WriteLine("Find out more");
            Console.WriteLine(
                "  What usage sharing sends, and what each setting does:");
            Console.WriteLine(
                "    https://51degrees.com/documentation/_pipeline_api__features__usage_sharing.html" +
                "?utm_source=code&utm_medium=example" +
                "&utm_campaign=51degrees-dotnet" +
                "&utm_content=examples-usagesharing-program.cs" +
                "&utm_term=find-out-more");
            Console.WriteLine("  How a pipeline works:");
            Console.WriteLine(
                "    https://51degrees.com/documentation/_pipeline_api__concepts__pipeline_basics.html" +
                "?utm_source=code&utm_medium=example" +
                "&utm_campaign=51degrees-dotnet" +
                "&utm_content=examples-usagesharing-program.cs" +
                "&utm_term=find-out-more");
            Console.WriteLine(
                "  Talk to 51Degrees about using the pipeline:");
            Console.WriteLine(
                "    https://51degrees.com/contact-us" +
                "?utm_source=code&utm_medium=example" +
                "&utm_campaign=51degrees-dotnet" +
                "&utm_content=examples-usagesharing-program.cs" +
                "&utm_term=find-out-more");
            Console.WriteLine(
                "  This repository, where the share usage element lives:");
            Console.WriteLine(
                "    https://github.com/51Degrees/51degrees-dotnet/tree/main/pipeline");
            Console.WriteLine(
                "  The device detection engine, whose pipeline builder " +
                "shares usage by default:");
            Console.WriteLine(
                "    https://github.com/51Degrees/51degrees-dotnet/tree/main/device-detection");
        }

        /// <summary>
        /// Run the example
        /// </summary>
        public void RunExample()
        {
            Console.WriteLine($"Constructing pipeline from configuration file.");
            Console.WriteLine();

            // Create the configuration object
            var config = new ConfigurationBuilder()
                    .AddJsonFile("appsettings.json")
                    .Build();
            // Bind the configuration to a pipeline options instance
            PipelineOptions options = new PipelineOptions();
            config.Bind("PipelineOptions", options);

            // We need to create an IServiceProvider that will allow
            // the PipelineBuilder to create the element builder instances 
            // it is going to use.
            // In this case, a ShareUsageBuilder.
            // As ShareUsageBuilder requires an ILoggerFactory and
            // an HttpClient instance, we need to add these to the 
            // service provider.
            IServiceProvider serviceProvider = new ServiceCollection()
                .AddSingleton<ILoggerFactory>(new LoggerFactory())
                .AddSingleton<HttpClient>()
                .AddSingleton<ShareUsageBuilder>()
                .BuildServiceProvider();
            var factory = serviceProvider.GetRequiredService<ILoggerFactory>();

            // Create the pipeline using the options object. Disposing the
            // pipeline also disposes the elements it built.
            using var pipeline = new PipelineBuilder(factory, serviceProvider)
                .BuildFromConfiguration(options);

            // Alternatively, the commented code below shows how to
            // configure the ShareUsageElement in code, rather than
            // using a configuration file.
            //var http = new System.Net.Http.HttpClient();
            //var sharingElement = new ShareUsageBuilder(factory, http)
            //    .SetSharePercentage(0.1)
            //    .SetMinimumEntriesPerMessage(2500)
            //    .Build();
            //var pipeline = new PipelineBuilder(factory)
            //    .AddFlowElement(sharingElement);

            Console.WriteLine($"Pipeline created with share usage " +
                $"element, evidence processed with this pipeline will " +
                $"now be periodically shared with 51Degrees using " +
                $"the specified configuration.");
        }
    }
}
