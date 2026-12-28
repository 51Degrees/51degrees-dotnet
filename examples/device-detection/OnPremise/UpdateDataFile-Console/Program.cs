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

using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.FlowElements;
using FiftyOne.Pipeline.Engines;
using FiftyOne.Pipeline.Engines.FiftyOne.Data;
using FiftyOne.Pipeline.Engines.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.Net.Http;

/// <summary>
/// @example OnPremise/UpdateDataFile-Console/Program.cs
/// 
/// This example illustrates various parameters that can be adjusted when using the on-premise
/// device detection engine, and controls when a new data file is sought and when it is loaded by
/// the device detection software.
/// 
/// Three main aspects are demonstrated:
/// - Update on Start-Up
/// - Filesystem Watcher
/// - Daily auto-update
/// 
/// # License Key
/// Updating the data file needs a 51Degrees licence key for the Enterprise data file. Without
/// one, the example shows the free Lite data file and says where to ask for a key.
/// <a href="https://51degrees.com/contact-us?utm_source=code&amp;utm_medium=example&amp;utm_campaign=51degrees-dotnet&amp;utm_content=examples-onpremise-updatedatafile-console-program.cs&amp;utm_term=header">Contact us</a>
/// for a licence key.
/// 
/// # Data Files
/// You can find out more about data files, licenses etc. at our [FAQ page](https://51degrees.com/resources/faqs?utm_source=code&amp;utm_medium=example&amp;utm_campaign=51degrees-dotnet&amp;utm_content=examples-onpremise-updatedatafile-console-program.cs&amp;utm_term=header)
/// 
/// ## Enterprise Data File
/// Enterprise (fully-featured) data files are typically released by 51Degrees five days a week
/// (Mon-Fri) and on-premise deployments can fetch and download those files automatically. Equally,
/// customers may choose to download the files themselves and move them into place to be detected
/// by the 51Degrees filesystem watcher.
/// 
/// ### Manual Download
/// If you prefer to download files yourself, you may do so here:
/// ```
/// https://distributor.51degrees.com/api/v2/download?LicenseKeys=<your_license_key>&Type=27&Download=True&Product=22
/// ```
/// 
/// ## Lite Data File
/// Lite data files (free-to-use, a small number of properties, no license key required) are created roughly
/// once a month and cannot be updated using auto-update, they may be downloaded from
/// [Github](https://github.com/51Degrees/data) with the scripts there, which are in the
/// `cxx/data` submodule of source distributions of this software.
/// 
/// # Update on Start-Up
/// You can configure the pipeline builder to download an Enterprise data file on start-up.
/// 
/// ## Pre-Requisites
/// - a license key
/// - a file location for the download
///      - this may be an existing file - which will be overwritten
///      - or if it does not exist must end in ".hash" and must be in an existing directory
///      
/// ## Configuration
/// - the pipeline must be configured to use a temp file
/// ``` {c#}
///    .UseOnPremise(dataFilename, true)
/// ```
/// - update on start-up must be specified, which will cause pipeline creation to block until a
/// file is downloaded
/// ``` {c#}
///      .setDataUpdateOnStartup(true)
/// ```
/// 
/// # File System Watcher
/// You can configure the pipeline builder to watch for changes to the currently loaded device
/// detection data file, and to replace the file currently in use with the new one. This is
/// useful, for example, if you wish to download and update the device detection file "manually" -
/// i.e. you would download it then drop it into place with the same path as the currently loaded
/// file. The new file is loaded only when it was published later than the one in use, by the date
/// in its header.
///
/// ## Pre-Requisites
/// - a license key
/// - the file location of the existing file
/// 
/// ## Configuration
/// - the pipeline must be configured to use a temp file
/// ``` {c#}
///    .UseOnPremise(dataFilename, true)
/// ```
/// 
/// ## Daily auto-update
/// Enterprise data files are usually created four times a week. Each data file contains a date
/// for when the next data file is expected. You can configure the pipeline so that it starts
/// looking for a newer data file after that time, by connecting to the 51Degrees distributor to
/// see if an update is available. If one is, then it is downloaded and will replace the existing
/// device detection file, which is currently in use.
///
/// ## Pre-Requisites
/// - a license key
/// - the file location of the existing file
/// 
/// ## Configuration
/// - the pipeline must be configured with a license key and the 'use temp file' flag must be set.
/// ``` {c#}
///    .UseOnPremise(dataFile, licenseKey, true)
/// ```
/// - Set the frequency in seconds that the pipeline should check for updates to data files.
/// A recommended polling interval in a production environment is around 30 minutes.
/// ``` {c#}
///    .SetUpdatePollingInterval(30*60)
/// ```
/// - Set the max amount of time in seconds that should be added to the polling interval. This is
/// useful in data-center applications where multiple instances may be polling for updates at the
/// same time. A recommended amount in production environments is 600 seconds.
/// ``` {c#}
///    .SetUpdateRandomisationMax(10*60)
/// ```
/// 
/// # Product
/// A license key can hold more than one product. With no product named, the data update service
/// asks for the product of the data file at the location given, which it reads from the file's
/// header before the engine loads it. 'TAC-HashV41.hash', for example, gives 'V4TAC'. To ask for
/// another product, or when there is no data file there yet, give its name as the third command
/// line argument. The example then names it with the URL formatter.
/// ``` {c#}
///    .SetDataUpdateUrlFormatter(new FiftyOneUrlFormatter("V4TAC"))
/// ```
///
/// # Update URL
/// The example downloads from the 51Degrees Distributor. To download from another address that
/// answers as the Distributor does, such as a copy you host, give it as the fourth command line
/// argument.
/// ``` {c#}
///    .SetDataUpdateUrl("https://example.com/api/v2/download")
/// ```
///
/// # Location
/// This example is available in full on [GitHub](https://github.com/51Degrees/51degrees-dotnet/blob/main/examples/device-detection/OnPremise/UpdateDataFile-Console/Program.cs).
/// </summary>
namespace FiftyOne.DeviceDetection.Examples.OnPremise.UpdateDataFile
{
    public class Program
    {
        public class Example : ExampleBase
        {
            /// <summary>
            /// Builder used to create a Pipeline instance
            /// </summary>
            public DeviceDetectionPipelineBuilder PipelineBuilder { get; private set; }
            /// <summary>
            /// Builder used to create an on-premise device detection engine.
            /// </summary>
            public DeviceDetectionHashEngineBuilder EngineBuilder { get; private set; }
            public ILogger<Example> Logger { get; private set; }

            /// <summary>
            /// Timeout to use when waiting for updates to complete.
            /// </summary>
            private TimeSpan _updateTimeout = new TimeSpan(0, 0, 20);

            /// <summary>
            /// Helper that is used to wait for updates to complete.
            /// </summary>
            private CompletionListener CompletionListener;

            /// <summary>
            /// Constructor
            /// </summary>
            /// <param name="pipelineBuilder">
            /// A builder used to create a pipeline that includes device detection.
            /// </param>
            /// <param name="engineBuilder">
            /// A builder used to create an on-premise device detection engine.
            /// Generally, we wouldn't need this in addition to the pipeline builder above.
            /// In this example, we use it to check information about the data file before 
            /// creating the full pipeline.
            /// </param>
            /// <param name="completionListener">
            /// A helper class that is used to watch for events that signal data updates have
            /// completed.
            /// </param>
            /// <param name="logger"></param>
            public Example(DeviceDetectionPipelineBuilder pipelineBuilder, 
                DeviceDetectionHashEngineBuilder engineBuilder,
                CompletionListener completionListener,
                ILogger<Example> logger)
            {
                PipelineBuilder = pipelineBuilder;
                EngineBuilder = engineBuilder;
                CompletionListener = completionListener;
                Logger = logger;
            }

            /// <summary>
            /// Run the example.
            /// </summary>
            /// <param name="dataFile">
            /// Path to a data file to use in this example. May be absolute or relative.
            /// If relative, the example will search for a matching file in the project 
            /// directories. 
            /// </param>
            /// <param name="licenseKey">
            /// The license key to use when requesting a data file update.
            /// </param>
            /// <param name="interactive">
            /// If this example is being run in an interactive session, set this to true.
            /// </param>
            /// <param name="product">
            /// The name of the product to download, such as 'V4TAC'. If null, the data
            /// update service asks for the product of the data file.
            /// </param>
            /// <param name="dataUpdateUrl">
            /// The address to download updates from. If null, the Distributor's is used.
            /// </param>
            public void Run(string dataFile, string licenseKey, bool interactive,
                string product = null, string dataUpdateUrl = null)
            {
                Logger.LogInformation("Starting example");

                licenseKey = CheckLicenseKey(licenseKey, Logger);
                dataFile = CheckDataFile(dataFile, Logger);

                string copyDataFile = dataFile + ".bak";
                if (File.Exists(dataFile))
                {
                    // Let's check this file out
                    var metadata = ExampleUtils.GetDataFileInfo(dataFile, EngineBuilder);
                    // and output the results
                    ExampleUtils.LogDataFileInfo(metadata, Logger);
                    if (metadata.Tier.Equals("Lite"))
                    {
                        Logger.LogError("Will not download an 'Enterprise' data file over the top of " +
                                "a 'Lite' data file, please supply another location.");
                        throw new ArgumentException("File supplied has wrong data tier");
                    }
                    Logger.LogInformation("Existing data file will be replaced with downloaded data file");
                    Logger.LogInformation("Existing data file will be copied to {}", copyDataFile);
                }

                // do we really want to do this
                if (interactive)
                {
                    Logger.LogWarning("Please note - this example will use available downloads " +
                            "in your licensed allocation.");
                    Logger.LogWarning("Do you wish to continue with this example (y)? ");
                    var key = Console.ReadKey();
                    if (key.Key != ConsoleKey.Y)
                    {
                        Logger.LogInformation("Stopping example without download");
                        return;
                    }
                }

                if (File.Exists(dataFile))
                {
                    File.Copy(dataFile, copyDataFile, true);
                    Logger.LogInformation("Existing data file copied to {}", copyDataFile);
                }

                Logger.LogInformation("Creating pipeline and initiating update on start-up - " +
                    "please wait for that to complete");

                // Build the device detection pipeline  and pass in the desired settings to configure
                // automatic updates.
                try
                {
                    var builder = PipelineBuilder
                        // specify the filename for the data file. When using update on start-up
                        // the file need not exist, but the directory it is in must exist.
                        // Any file that is present is overwritten. Because the file will be
                        // overwritten, the pipeline must be configured to copy the supplied
                        // file to a temporary file (createTempDataCopy parameter == true).
                        //
                        // For automatic updates to work you will also need to provide a license key.
                        // Contact us for a license key at https://51degrees.com/contact-us?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-onpremise-updatedatafile-console-program.cs&utm_term=run
                        .UseOnPremise(dataFile, licenseKey, true)
                        // Usage sharing is off because the evidence in this
                        // console example is not from real requests. A
                        // production deployment should leave it on, as what
                        // it shares improves the quality of the service.
                        .SetShareUsage(false)
                        // Enable update on startup, the auto update system
                        // will be used to check for an update before the
                        // device detection engine is created. This will block
                        // creation of the pipeline until the data file is downloaded.
                        .SetDataUpdateOnStartUp(true)
                        // Enable automatic updates once the pipeline has started.
                        .SetAutoUpdate(true)
                        // Watch the data file on disk and refresh the engine
                        // as soon as that file is updated.
                        .SetDataFileSystemWatcher(true)
                        // For the purposes of this example we are setting the time
                        // between checks to see if the file has changed to 1 second.
                        // By default this is 30 mins.
                        .SetUpdatePollingInterval(1);

                    if (string.IsNullOrWhiteSpace(dataUpdateUrl) == false)
                    {
                        // Download from this address in place of the
                        // Distributor's. The URL formatter still adds the
                        // license key, the type and any product named.
                        builder.SetDataUpdateUrl(dataUpdateUrl);
                    }

                    if (string.IsNullOrWhiteSpace(product) == false)
                    {
                        // Name the product to download. Without this, the
                        // data update service asks for the product of the
                        // data file, which it reads from the file's header.
                        builder.SetDataUpdateUrlFormatter(
                            new FiftyOneUrlFormatter(product));
                    }

                    // Record the result of the update on start-up, which the
                    // data update service reports on this thread while it
                    // builds the pipeline. A check by the polling timer can
                    // end at any time and must not be taken for it.
                    CompletionListener.WatchStartup();

                    // Build the pipeline.
                    using (var pipeline = builder.Build())
                    {
                        // thread blocks till update checking is complete - or if there is an
                        // exception we don't get this far
                        var startup = CompletionListener.StartupResult?.Status;
                        Logger.LogInformation("Update on start-up complete - status - " +
                            startup);

                        if (startup == AutoUpdateStatus.AUTO_UPDATE_SUCCESS ||
                            startup == AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED)
                        {
                            Logger.LogInformation("Changing the data file's write time to trigger a check ... " +
                                                  "please wait for that to complete");
                            // wait for the dataUpdateService to notify us that it has updated
                            CompletionListener.Reset();

                            // The new write time makes the file system watcher check the
                            // file, as it does when you put a new file in its place. A file
                            // is loaded only when the published date in its header is later
                            // than that of the data in use. This is the same file, so it is
                            // not loaded and the status is AUTO_UPDATE_NOT_NEEDED. A file
                            // published later is loaded, with AUTO_UPDATE_SUCCESS.
                            try
                            {
                                new FileInfo(dataFile).LastWriteTimeUtc = DateTime.UtcNow;
                            }
                            catch (IOException)
                            {
                                throw new InvalidOperationException("Could not modify file time, " +
                                                                    "abandoning example");
                            }

                            try
                            {
                                CompletionListener.WaitForComplete(_updateTimeout);
                                Logger.LogInformation($"Check on file modification complete, " +
                                                      $"status: {CompletionListener.Result.Status}");
                            }
                            catch (TimeoutException)
                            {
                                Logger.LogError("Timeout waiting for the data file to be checked.");
                            }
                        }
                        else if (startup ==
                            AutoUpdateStatus.AUTO_UPDATE_ERR_429_TOO_MANY_ATTEMPTS)
                        {
                            // The pipeline was built from the existing data
                            // file, as a failed update on start-up leaves it.
                            Logger.LogWarning("Auto update failed with 429 status code, " +
                                              "abandoning example");
                        }
                        else
                        {
                            Logger.LogError("Auto update was not successful, abandoning example");
                            throw new InvalidOperationException("Auto update failed: " +
                                                                startup);
                        }

                        Logger.LogInformation("Finished Example");
                    }
                }
                catch (Pipeline.Engines.Exceptions.DataUpdateException ex)
                {
                    if (ex.Status != AutoUpdateStatus.AUTO_UPDATE_ERR_429_TOO_MANY_ATTEMPTS)
                    {
                        throw;
                    }
                    Logger.LogWarning("Auto update failed with 429 status code, " +
                                      "abandoning example");
                }
            }

            private string CheckLicenseKey(string licenseKey, ILogger logger)
            {
                if (licenseKey == null)
                {
                    licenseKey = LicenseKeyFromEnvironment();
                }
                const string keySubmissionPaths = "as the second command line argument to this program, or as " +
                        $"an environment variable named '{Constants.DATA_UPDATE_LICENSE_KEY_ENV_VAR}'";
                if (licenseKey == null)
                {
                    logger.LogError("In order to test this example you will need a 51Degrees " +
                        "Enterprise license, which you can ask for at " +
                        "https://51degrees.com/contact-us?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-onpremise-updatedatafile-console-program.cs&utm_term=license-key-required. You must supply the " +
                        "license key " + keySubmissionPaths);
                    throw new ArgumentException("No license key available", nameof(licenseKey));
                }
                if (ExampleUtils.IsInvalidKey(licenseKey))
                {
                    logger.LogWarning("The license key supplied (" + keySubmissionPaths + ") is probably invalid.");
                }

                return licenseKey;
            }

            private string CheckDataFile(string dataFile, ILogger logger)
            {
                // No filename specified. Check the environment variables for an explicit
                // path before falling back to the default file name.
                if (dataFile == null)
                {
                    dataFile = ExampleUtils.GetDataFilePathFromEnv();
                    if (string.IsNullOrWhiteSpace(dataFile))
                    {
                        dataFile = Constants.ENTERPRISE_HASH_DATA_FILE_NAME;
                        logger.LogWarning($"No filename specified. Using default '{dataFile}'");
                    }
                }
                // Work out where the data file is if we don't have an absolute path.
                if (dataFile != null && Path.IsPathRooted(dataFile) == false)
                {
                    var fullPath = ExampleUtils.FindFile(dataFile);
                    if (fullPath == null)
                    {
                        dataFile = Path.Combine(Directory.GetCurrentDirectory(), dataFile);
                        logger.LogWarning($"File '{dataFile}' not found, a file will be " +
                            $"downloaded to that location on start-up");
                    }
                    else
                    {
                        dataFile = fullPath;
                    }
                }
                // If we do have an absolute path but the file does not exist, then log a warning.
                else if (dataFile != null && File.Exists(dataFile) == false)
                {
                    if (new FileInfo(dataFile).Directory.Exists == false)
                    {
                        logger.LogError("The directory must exist when specifying a " +
                            "location for a new file to be downloaded. Path specified was " +
                            $"'{dataFile}'");
                        throw new ArgumentException("Directory for new file must exist",
                            nameof(dataFile));
                    }
                    else
                    {
                        logger.LogWarning($"File '{dataFile}' not found, a file will be " +
                            $"downloaded to that location on start-up");
                    }
                }
                return dataFile;
            }
        }

        /// <summary>
        /// Where to ask for a licence key and a copy of the Enterprise data
        /// file, tagged with this example.
        /// </summary>
        private const string ContactUs = "https://51degrees.com/contact-us?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-device-detection-onpremise-updatedatafile-console-program.cs&utm_term=licence-key";

        /// <summary>
        /// The licence key from the environment, which is the value of
        /// '_51DEGREES_LICENSE_KEY'.
        /// </summary>
        public static string LicenseKeyFromEnvironment()
        {
            return ExampleUtils.FromEnvironment(
                Constants.DATA_UPDATE_LICENSE_KEY_ENV_VAR);
        }

        public static void Main(string[] args)
        {
            // Use the supplied path for the data file or find the lite file that is included
            // in the repository.
            var dataFile = args.Length > 0 ? args[0] : null;
            var licenseKey = args.Length > 1 ? args[1] :
                LicenseKeyFromEnvironment();
            // The product to download, in place of the data file's own.
            var product = args.Length > 2 ? args[2] : null;
            // The address to download from, in place of the Distributor's.
            var dataUpdateUrl = args.Length > 3 ? args[3] : null;

            if (string.IsNullOrWhiteSpace(licenseKey))
            {
                ExplainLicenseKey(dataFile, Console.Out);
                UpdateProgrammatically(dataFile, Console.Out);
                ExampleUtils.WriteFindOutMore(Console.Out, ContentSlug);
                return;
            }
            Initialize(dataFile, licenseKey, true, product, dataUpdateUrl);

            ExampleUtils.WriteFindOutMore(Console.Out, ContentSlug);
        }

        /// <summary>
        /// This file as a lower case slug, which tags the links in the
        /// closing section.
        /// </summary>
        private const string ContentSlug =
            "examples-device-detection-onpremise-updatedatafile-console-program.cs";

        /// <summary>
        /// Without a licence key there is no update to download, so the
        /// example shows the data file it would start from, the free Lite
        /// file unless another is given, and says what an update needs.
        /// </summary>
        private static void ExplainLicenseKey(string dataFile, TextWriter output)
        {
            dataFile = dataFile ??
                ExampleUtils.FindDataFile(Constants.LITE_HASH_DATA_FILE_NAME);
            if (dataFile != null && File.Exists(dataFile))
            {
                using (var loggerFactory = new LoggerFactory())
                {
                    // Without a data update service the builder must not
                    // watch or update the file.
                    var builder = new DeviceDetectionHashEngineBuilder(loggerFactory);
                    builder
                        .SetPerformanceProfile(PerformanceProfiles.LowMemory)
                        .SetAutoUpdate(false)
                        .SetDataFileSystemWatcher(false)
                        .SetDataUpdateOnStartup(false);
                    var info = ExampleUtils.GetDataFileInfo(dataFile, builder);
                    output.WriteLine($"The data file in use is the '{info.Tier}' " +
                        $"file published on {info.PublishDate:d}, at '{info.Filepath}'.");
                }
            }
            output.WriteLine();
            output.WriteLine("Updating the data file downloads the Enterprise data " +
                "file, which needs a License Key. Give the key as the second command " +
                "line argument, or in the environment variable " +
                $"'{Constants.DATA_UPDATE_LICENSE_KEY_ENV_VAR}'. Contact us for a key and a copy " +
                $"at {ContactUs}");
        }

        /// <summary>
        /// A programmatic update, which the application asks for itself. With
        /// no licence key there is nothing to download, so the update uses a
        /// data file put where the engine reads its data. A check loads it
        /// only when it was published later than the data in use, and a
        /// refresh of the engine loads it whatever its date. The engine
        /// reads a copy of the data file, so the file it was given is not
        /// changed.
        /// </summary>
        private static void UpdateProgrammatically(
            string dataFile, TextWriter output)
        {
            dataFile = dataFile ??
                ExampleUtils.FindDataFile(Constants.LITE_HASH_DATA_FILE_NAME);
            if (dataFile == null || File.Exists(dataFile) == false)
            {
                return;
            }
            var location = Path.Combine(
                Path.GetTempPath(),
                $"51Degrees-UpdateDataFile-{Guid.NewGuid():N}.hash");
            File.Copy(dataFile, location);
            try
            {
                using (var loggerFactory = new LoggerFactory())
                // The client does not follow redirects. The data update
                // service reads the answer that lists the products the
                // license key holds, which has a Location header.
                using (var httpClient = new HttpClient(new HttpClientHandler()
                {
                    AllowAutoRedirect = false,
                }))
                {
                    var dataUpdateService = new DataUpdateService(
                        loggerFactory.CreateLogger<DataUpdateService>(),
                        httpClient);
                    // Automatic updates and the file system watcher are off,
                    // so only the application's own call updates the engine.
                    // The engine works from a temporary copy of the file, so
                    // a new file can be put at the location while it runs.
                    using (var engine = new DeviceDetectionHashEngineBuilder(
                            loggerFactory, dataUpdateService)
                        .SetPerformanceProfile(PerformanceProfiles.LowMemory)
                        .SetAutoUpdate(false)
                        .SetDataFileSystemWatcher(false)
                        .SetDataUpdateOnStartup(false)
                        .Build(location, true))
                    {
                        output.WriteLine();
                        output.WriteLine("A programmatic update needs no " +
                            "License Key when the application has a new data " +
                            "file itself. The engine reads its data from " +
                            $"'{location}'.");

                        // A new data file arrives at the location. Here it is
                        // the same file again, written now.
                        File.Copy(dataFile, location, true);
                        File.SetLastWriteTimeUtc(location, DateTime.UtcNow);

                        // The application asks for the update. It has no
                        // License Key and sets no update URL, so nothing is
                        // downloaded. The data update service compares the
                        // published date in the header of the file at the
                        // location with that of the data in use, and refreshes
                        // the engine only when it is later.
                        var status = dataUpdateService.CheckForUpdate(engine);
                        if (status == AutoUpdateStatus.AUTO_UPDATE_SUCCESS)
                        {
                            output.WriteLine("A file published later was put " +
                                "there, and CheckForUpdate refreshed the " +
                                $"engine from it, with the status {status}.");
                        }
                        else
                        {
                            output.WriteLine("The same file was put there " +
                                "again, and CheckForUpdate gave the status " +
                                $"{status}. It loads a file only when the file " +
                                "was published later than the data in use.");

                            // To load the file whatever its date, for example
                            // to go back to an older one, the application
                            // refreshes the engine itself.
                            engine.RefreshData(
                                engine.DataFiles[0].Identifier);
                            output.WriteLine("RefreshData refreshed the " +
                                "engine from it, whatever its date.");
                        }
                    }
                }
            }
            finally
            {
                File.Delete(location);
            }
        }

        public static void Initialize(
            string dataFile, string licenseKey, bool interactive,
            string product = null, string dataUpdateUrl = null)
        {
            // Initialize a service collection, which will be used to create the services
            // required by the Pipeline and manage their lifetimes.
            using (var serviceProvider = new ServiceCollection()
                // Make sure we're logging to the console.
                .AddLogging(l => l
                    .AddConsole()
                    // Only display messages @ warning or above.
                    // Or info and above if the come from this example.
                    // This filters out some messages from the Pipeline that would otherwise 
                    // make this example harder to follow.
                    .AddFilter((c, l) => 
                    {
                        return l >= LogLevel.Warning ||
                            (c.StartsWith(typeof(Program).FullName) && l >= LogLevel.Information);
                    }))
                // Add an HttpClient instance. This is used for making requests to the
                // data update end point. It does not follow redirects, so the
                // data update service reads the answer that lists the
                // products the license key holds, which has a Location header.
                .AddSingleton(_ => new HttpClient(new HttpClientHandler()
                {
                    AllowAutoRedirect = false,
                }))
                // We want to use the standard data update service
                .AddSingleton<IDataUpdateService, DataUpdateService>()
                // Add the builders we're going to need.
                .AddTransient<DeviceDetectionPipelineBuilder>()
                .AddTransient<DeviceDetectionHashEngineBuilder>()
                // Add example classes.
                .AddSingleton<Example>()
                .AddSingleton<CompletionListener>()
                .BuildServiceProvider())
            {
                var example = serviceProvider.GetRequiredService<Example>();
                example.Run(
                    dataFile, licenseKey, interactive, product, dataUpdateUrl);
            }
        }
    }
}
