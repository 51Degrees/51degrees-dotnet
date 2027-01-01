/* *********************************************************************
 * This Original Work is copyright of 51 Degrees Mobile Experts Limited.
 * Copyright 2027 51 Degrees Mobile Experts Limited, Davidson House,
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

using FiftyOne.Common;
using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.FlowElements;
using FiftyOne.Pipeline.CloudRequestEngine;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.DeviceDetection.Examples;

public static class ExampleUtils
{
    /// <summary>
    /// The default environment variable key used to get the resource key
    /// to use when running cloud examples.
    /// </summary>
    public const string CLOUD_RESOURCE_KEY_ENV_VAR = "_51DEGREES_RESOURCE_KEY";

    /// <summary>
    /// The default environment variable key used to get the end point URL
    /// to use when running cloud examples. Can be used to override the
    /// appsettings.json configuration for testing custom end points.
    /// </summary>
    public const string CLOUD_ENDPOINT_ENV_VAR = "_51DEGREES_CLOUD_ENDPOINT";

    /// <summary>
    /// The environment variable that holds how many seconds a console
    /// example that uses the cloud waits for each request.
    /// </summary>
    public const string CLOUD_TIMEOUT_ENV_VAR =
        "_51DEGREES_CLOUD_TIMEOUT_SECONDS";

    /// <summary>
    /// The value of an environment variable.
    /// </summary>
    /// <param name="name">The variable's name.</param>
    /// <returns>The value, or null when the variable is not set.</returns>
    public static string FromEnvironment(string name) =>
        Environment.GetEnvironmentVariable(name);

    /// <summary>
    /// The term that tags a contact link shown because the Resource Key
    /// in use leaves some of the properties an example asks for without
    /// values.
    /// </summary>
    public const string PAID_PROPERTIES_TERM = "paid-properties";

    /// <summary>
    /// A property that needs a paid Resource Key, which the cloud examples
    /// look for to tell whether the key has the paid properties.
    /// </summary>
    public const string PAID_PROPERTY = "HardwareVendor";

    /// <summary>
    /// A link to a 51degrees.com page, tagged with the example's file and
    /// the place in its output, so that a visit can be traced to both.
    /// </summary>
    /// <param name="page">
    /// The page's path, without a leading slash.
    /// </param>
    /// <param name="content">
    /// The example's file as a lower case slug.
    /// </param>
    /// <param name="term">
    /// The place in the output as a lower case slug.
    /// </param>
    public static string TaggedLink(string page, string content, string term)
    {
        return "https://51degrees.com/" +
            page + "?utm_source=code&utm_medium=example" +
            "&utm_campaign=51degrees-dotnet" +
            "&utm_content=" + content + "&utm_term=" + term;
    }

    /// <summary>
    /// The term that tags a configuration link shown so that a Resource Key
    /// with the missing properties can be created.
    /// </summary>
    public const string CREATE_KEY_TERM = "create-key";

    /// <summary>
    /// The properties the examples use that only a Pro or Bespoke Resource
    /// Key includes. PriceBand is shown by GettingStarted-Web, and TAC and
    /// NativeModel are the evidence the TAC and NativeModel examples look
    /// up. The other paid properties, such as HardwareVendor, PlatformName,
    /// and BrowserName, are in every paid key.
    /// </summary>
    public static readonly IReadOnlyCollection<string>
        PRO_OR_BESPOKE_PROPERTIES = new HashSet<string>(
            new[]
            {
                "PriceBand", "TAC", "NativeModel",
            },
            StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The message shown when the Resource Key in use doesn't include
    /// paid properties an example asks for. The properties a Resource Key
    /// has are chosen when it's created and can't be changed afterwards,
    /// so the message says which key they need, links to the configuration
    /// page to create one that includes them, and links to the contact page
    /// to ask which key is needed.
    /// </summary>
    /// <param name="content">
    /// The example's file as a lower case slug, which tags the links.
    /// </param>
    /// <param name="property">
    /// The one property that is missing, or null for some of those the
    /// example uses.
    /// </param>
    /// <param name="configureUrl">
    /// The configurator link for the properties the example needs, or null
    /// for the configuration page.
    /// </param>
    /// <param name="missing">
    /// When property is null, the properties the example looked for that
    /// the key doesn't include, which decide the key the message names.
    /// See <see cref="KeyTier"/>.
    /// </param>
    public static string PaidKeyMessage(
        string content,
        string property = null,
        string configureUrl = null,
        IEnumerable<string> missing = null)
    {
        var one = property != null;
        return (one ?
                $"{property} is" :
                "Some of the properties this example uses are") +
            " not in the Resource Key in use. " +
            (one ? "It needs " : "They need ") +
            KeyTier(one ? new[] { property } : missing) +
            ": create one that includes " + (one ? "it" : "them") + " at " +
            (configureUrl ??
                TaggedLink("configure", content, CREATE_KEY_TERM)) +
            ", or contact us about which key you need at " +
            TaggedLink("contact-us", content, PAID_PROPERTIES_TERM) + ".";
    }

    /// <summary>
    /// The Resource Key that the missing properties need. If any of them is
    /// in <see cref="PRO_OR_BESPOKE_PROPERTIES"/>, that's a Pro or Bespoke
    /// one. Otherwise, or when they aren't given, any paid one has them.
    /// </summary>
    private static string KeyTier(IEnumerable<string> missing)
    {
        return missing != null &&
            missing.Any(p => PRO_OR_BESPOKE_PROPERTIES.Contains(p)) ?
            "a Pro or Bespoke Resource Key" :
            "a paid Resource Key";
    }

    /// <summary>
    /// The message for some of the properties an example uses as HTML for
    /// a web example's page, with the links as anchors.
    /// </summary>
    /// <param name="content">
    /// The page's file as a lower case slug, which tags the links.
    /// </param>
    /// <param name="missing">
    /// The properties the page looked for that the key doesn't include,
    /// or null for <see cref="PAID_PROPERTY"/>.
    /// </param>
    public static string PaidKeyMessageHtml(
        string content,
        IEnumerable<string> missing = null)
    {
        var configure = WebUtility.HtmlEncode(
            TaggedLink("configure", content, CREATE_KEY_TERM));
        var contactUs = WebUtility.HtmlEncode(
            TaggedLink("contact-us", content, PAID_PROPERTIES_TERM));
        return "Some of the properties this example uses are not in the " +
            "Resource Key in use. They need " + KeyTier(missing) +
            ": create one that includes them on the " +
            $"<a href=\"{configure}\">configuration page</a>, or " +
            $"<a href=\"{contactUs}\">contact us</a> about which key you " +
            "need.";
    }

    /// <summary>
    /// Writes <see cref="PaidKeyMessage"/> after an example's results.
    /// </summary>
    /// <param name="output">
    /// Where to write the message.
    /// </param>
    /// <param name="content">
    /// The example's file as a lower case slug, which tags the links.
    /// </param>
    /// <param name="property">
    /// The one property that is missing, or null for some of those the
    /// example uses.
    /// </param>
    public static void WritePaidKeyNote(
        TextWriter output,
        string content,
        string property = null)
    {
        output.WriteLine();
        output.WriteLine(PaidKeyMessage(content, property));
    }

    /// <summary>
    /// True when the pipeline's device properties are known and don't
    /// include <see cref="PAID_PROPERTY"/>, so the Resource Key in use is
    /// missing the properties a paid key has. See
    /// <see cref="MissingProperties"/>.
    /// </summary>
    public static bool LacksPaidProperties(IPipeline pipeline)
    {
        return MissingProperties(pipeline, PAID_PROPERTY).Count > 0;
    }

    /// <summary>
    /// The properties that the pipeline's device properties are known not
    /// to include. A cloud pipeline knows its properties once it has asked
    /// the cloud service for them. When it couldn't, the device element
    /// has no entry, which is unknown rather than missing, so the list is
    /// empty.
    /// </summary>
    /// <param name="pipeline">The pipeline to look in.</param>
    /// <param name="names">The properties to look for.</param>
    public static IReadOnlyList<string> MissingProperties(
        IPipeline pipeline,
        params string[] names)
    {
        if (pipeline.ElementAvailableProperties.TryGetValue(
                "device", out var properties) == false)
        {
            return Array.Empty<string>();
        }
        return names.Where(n => properties.Keys.Any(k => string.Equals(
                k, n, StringComparison.OrdinalIgnoreCase)) == false)
            .ToList();
    }

    /// <summary>
    /// True when the exception, or one it wraps, comes from a request to
    /// the cloud service that failed, including a failure to read which
    /// properties the resource key includes.
    /// </summary>
    public static bool IsCloudFailure(Exception exception)
    {
        return Causes(exception).Any(e =>
            e is CloudRequestException ||
            e is PropertiesNotYetLoadedException);
    }

    /// <summary>
    /// True when the exception is the one
    /// FiftyOne.Pipeline.CloudRequestEngine 4.5.130 and earlier throw while
    /// building the pipeline for a resource key that includes none of an
    /// engine's properties. Later versions give the engine no properties
    /// instead.
    /// </summary>
    /// <param name="exception">The exception the pipeline threw.</param>
    /// <param name="elementDataKey">The engine's key, as "hardware".</param>
    public static bool IsProductMissing(
        Exception exception,
        string elementDataKey)
    {
        return exception.GetType() == typeof(PipelineException) &&
            exception.Message.StartsWith(
                $"Failed to load properties for '{elementDataKey}'",
                StringComparison.Ordinal);
    }

    /// <summary>
    /// Reports in one line that a request to the cloud service failed,
    /// with the service's message and status code and the underlying cause,
    /// rather than as an unhandled exception and a stack trace. A failure
    /// to read which properties the resource key includes is a fault in
    /// the request, not a key without a property, so it is reported as
    /// one. The caller ends with a non-zero exit code.
    /// </summary>
    /// <param name="exception">
    /// The exception the pipeline threw.
    /// </param>
    /// <param name="output">
    /// Where to write the line.
    /// </param>
    public static void ReportCloudFailure(
        Exception exception,
        TextWriter output)
    {
        var cloud = Causes(exception).OfType<CloudRequestException>()
            .FirstOrDefault();
        var failure = (Exception)cloud ?? exception;
        var status = cloud != null && cloud.HttpStatusCode > 0 ?
            $" (status code {cloud.HttpStatusCode})" :
            string.Empty;
        var root = failure.GetBaseException();
        var cause = root != failure && root.Message != failure.Message ?
            $" {root.Message}" :
            string.Empty;
        output.WriteLine(
            "The example stopped because the request to the cloud " +
            $"service failed. {failure.Message}{status}{cause}");
    }

    /// <summary>
    /// The exception and every exception it wraps, including each one an
    /// <see cref="AggregateException"/> holds.
    /// </summary>
    private static IEnumerable<Exception> Causes(Exception exception)
    {
        if (exception == null)
        {
            yield break;
        }
        yield return exception;
        var inner = exception is AggregateException aggregate ?
            aggregate.InnerExceptions :
            (IEnumerable<Exception>)new[] { exception.InnerException };
        foreach (var cause in inner.SelectMany(Causes))
        {
            yield return cause;
        }
    }

    /// <summary>
    /// Reports that the resource key in use does not carry the
    /// properties an example needs, in plain words rather than as an
    /// unhandled exception and a stack trace.
    /// <para>
    /// The cloud service refuses per property when a key carries some but
    /// not all of the properties an example displays. That is not a fault
    /// in the example but a subscription that does not cover what the
    /// example asks for, so the person running it needs to be told which
    /// properties are missing and that a paid subscription supplies them.
    /// The caller decides the exit code, and it must not be zero, because
    /// an example that could not do its work has not succeeded.
    /// </para>
    /// </summary>
    /// <param name="exception">
    /// The exception the pipeline threw.
    /// </param>
    /// <param name="output">
    /// Where to write the message.
    /// </param>
    /// <param name="exampleNeeds">
    /// What this example needs, in words, for example "the 'hardware'
    /// properties returned by a TAC lookup".
    /// </param>
    /// <param name="configureUrl">
    /// The configurator link to create a key with those properties.
    /// </param>
    /// <param name="content">
    /// The example's file as a lower case slug, which tags the contact
    /// link.
    /// </param>
    /// <param name="missing">
    /// The properties the example needs that decide the key the message
    /// names, or null for any paid key. See <see cref="KeyTier"/>.
    /// </param>
    public static void ReportMissingProperties(
        Exception exception,
        TextWriter output,
        string exampleNeeds,
        string configureUrl,
        string content,
        IEnumerable<string> missing = null)
    {
        output.WriteLine();
        output.WriteLine(
            "This example could not run because the resource key in " +
            $"use does not include {exampleNeeds}.");
        output.WriteLine();
        output.WriteLine("The service reported:");
        output.WriteLine($"  {exception.Message}");
        output.WriteLine();
        output.WriteLine(
            "A key with them is supplied as the first command line " +
            $"argument or in the environment variable " +
            $"'{CLOUD_RESOURCE_KEY_ENV_VAR}'.");
        output.WriteLine(PaidKeyMessage(
            content, configureUrl: configureUrl, missing: missing));
    }


    /// <summary>
    /// If data file is older than this number of days then a warning will be displayed.
    /// </summary>
    public const int DataFileAgeWarning = 30;

    private const string DATA_OPTION = "--data-file";
    private const string DATA_OPTION_SHORT = "-d";
    private const string UA_OPTION = "--user-agent-file";
    private const string UA_OPTION_SHORT = "-u";
    private const string JSON_OPTION = "--json-output";
    private const string JSON_OPTION_SHORT = "-j";
    private const string HELP_OPTION = "--51help";
    private const string HELP_OPTION_SHORT = "-51h";

    private static string OptionMessage(string message, string option, string shortOption)
    {
        var padding = 32 - option.Length - shortOption.Length;
        return $"  {option}, {shortOption}{new string(' ', padding)}: {message}";
    }

    /// <summary>
    /// Print the available options to the output.
    /// </summary>
    private static void PrintHelp()
    {
        Console.WriteLine("Available options are:");
        Console.WriteLine(OptionMessage("Path to a 51Degrees Hash data file", DATA_OPTION, DATA_OPTION_SHORT));
        Console.WriteLine(OptionMessage("Path to a User-Agents YAML file", UA_OPTION, UA_OPTION_SHORT));
        Console.WriteLine(OptionMessage("Path to a file to output JSON format results to", JSON_OPTION, JSON_OPTION_SHORT));
        Console.WriteLine(OptionMessage("Print this help", HELP_OPTION, HELP_OPTION_SHORT));
    }


    /// <summary>
    /// Parse the command line arguments passed to the example to get the common
    /// options.
    /// </summary>
    /// <param name="args">
    /// Command line options.
    /// </param>
    /// <returns>
    /// Parsed options, or null if help output is requested.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// If an invalid argument is passed.
    /// </exception>
    public static ExampleOptions ParseOptions(string[] args)
    {
        var options = new ExampleOptions();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("-"))
            {
                switch (args[i])
                {
                    case DATA_OPTION:
                    case DATA_OPTION_SHORT:
                        // Set data file path
                        options.DataFilePath = args[i + 1];
                        break;
                    case UA_OPTION:
                    case UA_OPTION_SHORT:
                        // Set data file path
                        options.EvidenceFile = args[i + 1];
                        break;
                    case JSON_OPTION:
                    case JSON_OPTION_SHORT:
                        // Set data file path
                        options.JsonOutput = args[i + 1];
                        break;
                    case HELP_OPTION:
                    case HELP_OPTION_SHORT:
                        // Set data file path
                        PrintHelp();
                        return null;
                    default:
                        throw new ArgumentException(
                            $"The option '{args[i]}' is not recognized. " +
                            $"Use {HELP_OPTION} ({HELP_OPTION_SHORT}) to list options");
                }
            }
            else
            {
                // Do nothing, this is a value.
            }
        }
        return options;
    }

    /// <summary>
    /// The data repository's folder, relative to the root of this repository.
    /// It holds the free data files, each listed as a link until it is
    /// downloaded, and the scripts that download them.
    /// </summary>
    private static readonly string DataFolder = Path.Combine("cxx", "data");

    /// <summary>
    /// Added to a data file's name to give the name of the file beside it
    /// that holds the address it is downloaded from.
    /// </summary>
    private const string LinkExtension = ".link";

    /// <summary>
    /// Sent with each download, so that downloads by these examples can be
    /// counted. It is left out inside GitHub Actions, where the data
    /// repository's script names the build instead, so that test runs are
    /// not counted as people using the examples.
    /// </summary>
    private const string DownloadSource = "examples-51degrees-dotnet";

    private static readonly bool IsWindows =
        Environment.OSVersion.Platform == PlatformID.Win32NT;

    private static readonly bool InGitHubActions =
        Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";

    /// <summary>
    /// The data repository's download script for this platform.
    /// </summary>
    private static readonly string DataScript = IsWindows ?
        "get-data-files.ps1" :
        "get-data-files.sh";

    /// <summary>
    /// Finds a file by name. The data repository in cxx/data is looked in
    /// first, and a free data file it links to is downloaded there when it
    /// is missing. Any other file is searched for within the working
    /// directory, and then each parent directory in turn, until it is found
    /// or a timeout is triggered.
    /// </summary>
    /// <param name="filename">
    /// The name of the file to find.
    /// </param>
    /// <param name="dir">
    /// The directory to start looking from. If not provided the current directory is used.
    /// </param>
    /// <returns>
    /// The path to the file, or null if it could not be found.
    /// </returns>
    public static string FindFile(
        string filename,
        DirectoryInfo dir = null)
    {
        var data = FindDataFolder(dir);
        if (data != null && Path.GetFileName(filename) == filename)
        {
            var file = FindInFolder(data, filename);
            if (file != null)
            {
                return file;
            }
            // A linked file is only looked for here, so that an older copy
            // elsewhere in the tree is never used in place of the download.
            var link = FindInFolder(data, filename + LinkExtension);
            if (link != null)
            {
                return DownloadDataFile(data, link, filename);
            }
        }
        return FileUtils.FindFile(filename, dir);
    }

    /// <summary>
    /// Walks up from the directory to find the data repository. A folder
    /// without the download script, such as a submodule that has not been
    /// checked out, is passed over.
    /// </summary>
    private static string FindDataFolder(DirectoryInfo dir)
    {
        var current = dir ??
            new DirectoryInfo(Directory.GetCurrentDirectory());
        while (current != null)
        {
            var data = Path.Combine(current.FullName, DataFolder);
            if (File.Exists(Path.Combine(data, DataScript)))
            {
                return data;
            }
            current = current.Parent;
        }
        return null;
    }

    private static string FindInFolder(string folder, string filename)
    {
        try
        {
            var files = Directory.GetFiles(
                folder,
                filename,
                SearchOption.AllDirectories);
            return files.Length > 0 ? files[0] : null;
        }
        // A folder that cannot be read does not hold the file.
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Downloads a free data file with the data repository's script, which
    /// saves it beside its link, and says what it runs. The script is used
    /// rather than a download here so that every language downloads the
    /// files the same way.
    /// </summary>
    /// <returns>
    /// The path to the file, or null if it could not be downloaded.
    /// </returns>
    private static string DownloadDataFile(
        string data,
        string link,
        string filename)
    {
        var script = Path.Combine(data, DataScript);
        ProcessStartInfo start;
        if (IsWindows)
        {
            var powerShell = PowerShell();
            start = new ProcessStartInfo(
                powerShell,
                $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" " +
                $"\"{filename}\"" +
                (InGitHubActions ? "" : $" -Source {DownloadSource}"));
            if (powerShell == WindowsPowerShell)
            {
                // Started from PowerShell 7, Windows PowerShell inherits its
                // module path and then cannot load its own commands.
                start.Environment.Remove("PSModulePath");
            }
        }
        else
        {
            start = new ProcessStartInfo(
                "sh",
                $"\"{script}\" " +
                (InGitHubActions ? "" : $"-s {DownloadSource} ") +
                $"\"{filename}\"");
        }
        start.UseShellExecute = false;
        var command = $"{start.FileName} {start.Arguments}";
        Console.WriteLine($"'{filename}' is missing, so downloading it with:");
        Console.WriteLine($"  {command}");
        try
        {
            using (var process = Process.Start(start))
            {
                process.WaitForExit();
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
        }
        var file = Path.Combine(Path.GetDirectoryName(link), filename);
        if (File.Exists(file))
        {
            return file;
        }
        Console.Error.WriteLine(
            $"'{filename}' could not be downloaded. Run this command to get it:");
        Console.Error.WriteLine($"  {command}");
        return null;
    }

    private const string WindowsPowerShell = "powershell";

    /// <summary>
    /// PowerShell 7 when it is on the path, otherwise Windows PowerShell.
    /// </summary>
    private static string PowerShell()
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var folder in path.Split(Path.PathSeparator))
        {
            try
            {
                if (File.Exists(Path.Combine(folder.Trim('"'), "pwsh.exe")))
                {
                    return "pwsh";
                }
            }
            // A malformed entry on the path cannot hold PowerShell 7.
            catch (ArgumentException)
            {
            }
        }
        return WindowsPowerShell;
    }

    /// <summary>
    /// Get an explicit device detection data file path from the
    /// environment, from
    /// <see cref="Constants.DEVICE_DETECTION_DATA_FILE_ENV_VAR"/>.
    /// </summary>
    /// <returns>
    /// The path from the environment, or null if the variable is not set.
    /// </returns>
    public static string GetDataFilePathFromEnv()
    {
        var path = Environment.GetEnvironmentVariable(
            Constants.DEVICE_DETECTION_DATA_FILE_ENV_VAR);
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }

    /// <summary>
    /// Get the path to a device detection data file. The environment
    /// variables are checked first for an explicit path, using
    /// <see cref="GetDataFilePathFromEnv"/>. If none is set, the folder
    /// hierarchy is searched for the supplied file name using
    /// <see cref="FindFile(string, DirectoryInfo)"/>.
    /// </summary>
    /// <param name="filename">
    /// The data file name to search for when no environment variable
    /// supplies an explicit path.
    /// </param>
    /// <param name="dir">
    /// The directory to start searching from. If not provided the current
    /// directory is used.
    /// </param>
    /// <returns>
    /// The path to the data file, or null if no file could be found.
    /// </returns>
    public static string FindDataFile(
        string filename,
        DirectoryInfo dir = null)
    {
        return GetDataFilePathFromEnv() ?? FindFile(filename, dir);
    }


    /// <summary>
    /// Get information about the specified data file
    /// </summary>
    /// <param name="dataFile"></param>
    /// <param name="engineBuilder"></param>
    public static DataFileInfo GetDataFileInfo(string dataFile,
        DeviceDetectionHashEngineBuilder engineBuilder)
    {
        DataFileInfo result = new DataFileInfo();

        using (var engine = engineBuilder
            .Build(dataFile, false))
        {
            result = GetDataFileInfo(engine);
        }

        return result;
    }

    /// <summary>
    /// Get information about the data file used by the specified engine
    /// </summary>
    /// <param name="engine"></param>
    public static DataFileInfo GetDataFileInfo(DeviceDetectionHashEngine engine)
    {
        DataFileInfo result = new DataFileInfo();
        result.PublishDate = engine.DataFiles[0].DataPublishedDateTime;
        result.Tier = engine.DataSourceTier;
        result.Filepath = engine.DataFiles[0].DataFilePath;
        return result;
    }

    /// <summary>
    /// Display information about the data file and log warnings if specific requirements
    /// are not met.
    /// </summary>
    /// <param name="pipeline"></param>
    /// <param name="logger"></param>
    public static void CheckDataFile(IPipeline pipeline, ILogger logger)
    {
        // Get the 'engine' element within the pipeline that performs device detection.
        // We can use this to get details about the data file as well as meta-data describing
        // things such as the available properties.
        var engine = pipeline.GetElement<DeviceDetectionHashEngine>();
        CheckDataFile(engine, logger);
    }

    /// <summary>
    /// Display information about the data file and log warnings if specific requirements
    /// are not met.
    /// </summary>
    /// <param name="engine"></param>
    /// <param name="logger"></param>
    public static void CheckDataFile(DeviceDetectionHashEngine engine, ILogger logger)
    {
        if (engine != null)
        {
            var info = GetDataFileInfo(engine);
            LogDataFileInfo(info, logger);
            LogDataFileStandardWarnings(info, logger);
        }
    }

    /// <summary>
    /// Display information about the data file and log warnings if specific requirements
    /// are not met.
    /// </summary>
    /// <param name="engine"></param>
    /// <param name="logger"></param>
    public static void LogDataFileInfo(DataFileInfo info, ILogger logger)
    {
        if (info != null)
        {
            logger.LogInformation($"Using a '{info.Tier}' data file created " +
                $"'{info.PublishDate}' from location '{info.Filepath}'");
        }
    }

    /// <summary>
    /// Log a warning if the data file is old. An example run on the free
    /// Lite data file says what the Enterprise data file adds in its own
    /// output, with <see cref="WriteEnterpriseNote"/> or
    /// <see cref="WriteEnterpriseOffer"/>.
    /// </summary>
    /// <param name="engine"></param>
    /// <param name="logger"></param>
    public static void LogDataFileStandardWarnings(DataFileInfo info, ILogger logger)
    {
        if (info != null)
        {
            if (DateTime.UtcNow > info.PublishDate.AddDays(DataFileAgeWarning))
            {
                logger.LogWarning($"This example is using a data file that is more than " +
                    $"{DataFileAgeWarning} days old. A more recent data file may be needed " +
                    $"to correctly detect the latest devices, browsers, etc. The latest lite " +
                    $"data file is downloaded by running get-data-files.ps1 -Update or " +
                    $"get-data-files.sh -u in the data repository, the cxx/data submodule, " +
                    $"from GitHub https://github.com/51Degrees/data. Contact us " +
                    $"about the Enterprise data file, which includes automatic daily " +
                    $"updates, at https://51degrees.com/contact-us?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-examplebase-exampleutils.cs&utm_term=data-file-age-warning");
            }
        }
    }

    /// <summary>
    /// Shown in place of a value for a property that the data file in use
    /// does not have. Every property the examples ask for is in the
    /// Enterprise data file.
    /// </summary>
    public const string NEEDS_ENTERPRISE = "needs the Enterprise data file";

    /// <summary>
    /// Reports whether the engine's data file has the property. The Lite
    /// data file leaves out the properties only the Enterprise data file
    /// has, such as HardwareVendor, HardwareName and DeviceType.
    /// </summary>
    public static bool HasProperty(DeviceDetectionHashEngine engine, string name)
    {
        return engine.Properties.Any(p => string.Equals(
            p.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Reports whether the engine uses the free Lite data file.
    /// </summary>
    public static bool IsLiteDataFile(DeviceDetectionHashEngine engine)
    {
        return engine.DataSourceTier == "Lite";
    }

    /// <summary>
    /// Writes, after an example has shown properties that the data file in
    /// use does not have, where to ask for a copy of the Enterprise data
    /// file.
    /// </summary>
    /// <param name="output"></param>
    /// <param name="contactUs">
    /// The link to the contact page, tagged with the example's file so that
    /// an enquiry can be traced to the example.
    /// </param>
    public static void WriteEnterpriseNote(TextWriter output, string contactUs)
    {
        output.WriteLine();
        output.WriteLine("Some of these properties need the Enterprise data " +
            $"file. Contact us for a copy at {contactUs}");
    }

    /// <summary>
    /// Writes, after an example that shows no properties has run on the
    /// free Lite data file, what the Enterprise data file adds and where to
    /// ask for a copy.
    /// </summary>
    /// <param name="output"></param>
    /// <param name="contactUs">
    /// The link to the contact page, tagged with the example's file so that
    /// an enquiry can be traced to the example.
    /// </param>
    public static void WriteEnterpriseOffer(TextWriter output, string contactUs)
    {
        output.WriteLine();
        output.WriteLine("This example used the free Lite data file. The " +
            "Enterprise data file adds many more properties, such as " +
            "HardwareVendor, HardwareName and DeviceType. Contact us for a " +
            $"copy at {contactUs}");
    }

    /// <summary>
    /// Checks if the supplied 51Degrees resource key / license key is invalid.
    /// Note that this cannot determine if the key is definitely valid, just whether it is
    /// definitely invalid.
    /// </summary>
    /// <param name="key">
    /// The key to check.
    /// </param>
    /// <returns></returns>
    public static bool IsInvalidKey(string key)
    {
        return KeyUtils.IsInvalidKey(key);
    }

    /// <summary>
    /// This collection contains the various input values that will be passed to the device
    /// detection algorithm when running examples
    /// </summary>
    public static readonly List<Dictionary<string, object>>
        EvidenceValues = new List<Dictionary<string, object>>()
    {
        // A User-Agent from a mobile device.
        new Dictionary<string, object>()
        {
            { "header.user-agent",
                "Mozilla/5.0 (Linux; Android 9; SAMSUNG SM-G960U) AppleWebKit/537.36 " +
                "(KHTML, like Gecko) SamsungBrowser/10.1 Chrome/71.0.3578.99 Mobile " +
                "Safari/537.36" }
        },
        // A User-Agent from a desktop device.
        new Dictionary<string, object>()
        {
            { "header.user-agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
                "(KHTML, like Gecko) Chrome/78.0.3904.108 Safari/537.36" }
        },
        // Evidence values from a windows 11 device using a browser that supports
        // User-Agent Client Hints.
        new Dictionary<string, object>()
        {
            { "header.user-agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
                "(KHTML, like Gecko) Chrome/98.0.4758.102 Safari/537.36" },
            { "header.sec-ch-ua-mobile", "?0" },
            { "header.sec-ch-ua",
                "\" Not A; Brand\";v=\"99\", \"Chromium\";v=\"98\", " +
                "\"Google Chrome\";v=\"98\"" },
            { "header.sec-ch-ua-platform", "\"Windows\"" },
            { "header.sec-ch-ua-platform-version", "\"14.0.0\"" }
        },

        //A note on User-Agent Client Hint representations:
        //There are 3 common ways to represent UACH:
        //- [HTTP header map](https://wicg.github.io/ua-client-hints/)
        //- getHighEntropyValues() JS API call result in JSON format
        //- Structured User Agent Object from OpenRTB 2.6

        //Links:
        //-
        //[getHighEntropyValues()](https://developer.mozilla.org/en-US/docs/Web/API/NavigatorUAData/getHighEntropyValues)
        //-
        //[device.sua](https://51degrees.com/blog/openrtb-structured-user-agent-and-user-agent-client-hints?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-examplebase-exampleutils.cs&utm_term=evidencevalues)
        //- [OpenRTB 2.6
        //spec](https://github.com/InteractiveAdvertisingBureau/openrtb2.x/blob/main/2.6.md#objectuseragent)

        //51Degrees historically used HTTP header map to represent User-Agent Client Hints and expected the evidence to
        //be provided as HTTP headers (or same name query parameters).

        //However in version 4.5 we introduced the ability to perform device detection using the 2 other User-Agent
        //Client Hints representations as evidence (internally it is done through conversion to the HTTP-header
        //representation, but it's an implementation detail).  The 2 evidence parameter names in question are:
        //`51D_gethighentropyvalues` and `51D_structureduseragent` - the engine consumes them as either
        //query or cookie params.

        new Dictionary<string, object>()
        {

        //`query.51D_gethighentropyvalues` or `cookie.51D_gethighentropyvalues` is a base64-encoded JSON-string result of
        //calling a getHighEntropyValues() API, that normally would return a value similar to the below:
        //
        //{"architecture":"arm","brands":[{"brand":"Google Chrome","version":"131"},{"brand":"Chromium","version":"131"}
        //,{"brand":"Not_A Brand","version":"24"}],"fullVersionList":[{"brand":"Google Chrome","version":"131.0.6778.140"}
        //,{"brand":"Chromium","version":"131.0.6778.140"},{"brand":"Not_A Brand","version":"24.0.0.0"}],
        //"mobile":false,"model":"","platform":"macOS","platformVersion":"15.1.1"}
        //
        //to obtain the below evidence we called this JavaScript snippet in the Chrome browser dev console:
        //`btoa(JSON.stringify(await navigator.userAgentData.getHighEntropyValues(
        //['bitness', 'architecture','fullVersionList','model', 'platformVersion'])))`
        {"query.51d_gethighentropyvalues",
         "eyJhcmNoaXRlY3R1cmUiOiJhcm0iLCJicmFuZHMiOlt7ImJyYW5kIjoiR29vZ2xlIENocm9tZSIsInZlcnNpb24iOiIxMzEifSx7ImJyY"+
         "W5kIjoiQ2hyb21pdW0iLCJ2ZXJzaW9uIjoiMTMxIn0seyJicmFuZCI6Ik5vdF9BIEJyYW5kIiwidmVyc2lvbiI6IjI0In1dLCJmdWxsVmV"+
         "yc2lvbkxpc3QiOlt7ImJyYW5kIjoiR29vZ2xlIENocm9tZSIsInZlcnNpb24iOiIxMzEuMC42Nzc4LjE0MCJ9LHsiYnJhbmQiOiJDaHJv"+
         "bWl1bSIsInZlcnNpb24iOiIxMzEuMC42Nzc4LjE0MCJ9LHsiYnJhbmQiOiJOb3RfQSBCcmFuZCIsInZlcnNpb24iOiIyNC4wLjAuMCJ9X"+
         "SwibW9iaWxlIjpmYWxzZSwibW9kZWwiOiIiLCJwbGF0Zm9ybSI6Im1hY09TIiwicGxhdGZvcm1WZXJzaW9uIjoiMTUuMS4xIn0="
         },
        },

        //`query.51D_structureduseragent` or `cookie.51D_structureduseragent` is a JSON-string representation of
        //User-Agent Client Hints used in the
        //[OpenRTB 2.6](https://github.com/InteractiveAdvertisingBureau/openrtb2.x/blob/main/2.6.md#objectuseragent)
        new Dictionary<string, object>()
        {
        {"query.51D_structureduseragent",
            "{\"browsers\":[{\"brand\":\"Chromium\",\"version\":[\"124\",\"0\",\"6367\",\"91\"]},{\"brand\":"+
            "\"Google Chrome\",\"version\":[\"124\",\"0\",\"6367\",\"91\"]},{\"brand\":\"Not-A.Brand\",\"version\""+
            ":[\"99\",\"0\",\"0\",\"0\"]}],\"platform\":{\"brand\":\"Windows\",\"version\":[\"14\",\"0\",\"0\"]},"+
            "\"mobile\":0,\"architecture\":\"x86\",\"source\":2}"},
        },

        // A User-Agent from a headless browser. Chrome and browsers based on
        // it announce this with the 'HeadlessChrome' token in place of
        // 'Chrome', which is what the IsHeadless property reads. Note that
        // IsHeadless reports what the browser says about itself and does not
        // on its own mean the session is automated.
        new Dictionary<string, object>()
        {
            { "header.user-agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
                "(KHTML, like Gecko) HeadlessChrome/139.0.0.0 Safari/537.36" }
        }
    };

    /// <summary>
    /// Checks if an environment variable exists with the key name provided
    /// and then runs the action with the value, or an empty string if the
    /// key does not exist.
    /// </summary>
    /// <param name="envVarName"></param>
    /// <param name="setValue"></param>
    public static void GetKeyFromEnv(
        string envVarName,
        Action<string> setValue)
    {
        var superKey = Environment.GetEnvironmentVariable(envVarName);
        if (string.IsNullOrWhiteSpace(superKey) == false)
        {
            setValue(superKey);
        }
        else
        {
            setValue(string.Empty);
        }
    }

    /// <summary>
    /// Get the resource key from the '_51DEGREES_RESOURCE_KEY' environment
    /// variable.
    /// </summary>
    /// <returns>
    /// The resource key, or null if the variable is not set.
    /// </returns>
    public static string GetResourceKeyFromEnv()
    {
        var value = Environment.GetEnvironmentVariable(
            CLOUD_RESOURCE_KEY_ENV_VAR);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    /// <summary>
    /// The most seconds an HttpClient can be told to wait, as it holds
    /// the time as a whole number of milliseconds.
    /// </summary>
    private const int MAX_CLOUD_TIMEOUT_SECONDS = int.MaxValue / 1000;

    /// <summary>
    /// Get how many seconds to wait for each cloud request from the
    /// environment.
    /// </summary>
    /// <returns>
    /// The seconds, or null to use the default if the variable is not set.
    /// </returns>
    public static int? GetCloudTimeoutFromEnv()
    {
        var value = FromEnvironment(CLOUD_TIMEOUT_ENV_VAR);
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        if (int.TryParse(value, NumberStyles.None,
            CultureInfo.InvariantCulture, out var seconds) == false ||
            seconds == 0 ||
            seconds > MAX_CLOUD_TIMEOUT_SECONDS)
        {
            throw new ArgumentException(
                $"The environment variable '{CLOUD_TIMEOUT_ENV_VAR}' must " +
                $"be a whole number of seconds from 1 to " +
                $"{MAX_CLOUD_TIMEOUT_SECONDS}, and it is '{value}'.");
        }
        return seconds;
    }

    /// <summary>
    /// Get the resource key from the environment and run the action with
    /// the value, or an empty string if no resource key is set.
    /// </summary>
    /// <param name="setValue"></param>
    public static void GetResourceKeyFromEnv(Action<string> setValue)
    {
        var key = GetResourceKeyFromEnv();
        setValue(string.IsNullOrWhiteSpace(key) ? string.Empty : key);
    }

    // Match-metric properties are computed in managed code (not via the native
    // value getters), and multi-value (list) properties don't exercise the
    // scalar value getters, so both are excluded when a benchmark wants to
    // measure only the scalar property-read path.
    private static readonly HashSet<string> _metricProperties =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "DeviceId", "Difference", "Drift", "Method", "Iterations", "MatchedNodes", "UserAgents" };
    private static readonly HashSet<Type> _scalarValueTypes =
        new HashSet<Type> { typeof(string), typeof(bool), typeof(int), typeof(double) };

    /// <summary>
    /// The scalar, non-metric 'device' properties that actually resolve against
    /// the loaded data file (Lite exposes far fewer than Enterprise). Shared by
    /// the property-read performance examples so they measure the same set.
    /// </summary>
    public static List<string> DiscoverReadableScalarProperties(
        IPipeline pipeline, Dictionary<string, object> sampleEvidence)
    {
        var candidates = pipeline.ElementAvailableProperties["device"].Values
            .Where(p => _scalarValueTypes.Contains(p.Type)
                && _metricProperties.Contains(p.Name) == false)
            .Select(p => p.Name)
            .ToList();

        var readable = new List<string>();
        using (var data = pipeline.CreateFlowData())
        {
            data.AddEvidence(sampleEvidence).Process();
            var device = data.Get<IDeviceData>();
            foreach (var name in candidates)
            {
                try { var _ = device[name]; readable.Add(name); }
                catch { /* not available in this data file */ }
            }
        }
        return readable;
    }

    /// <summary>
    /// The line that separates the closing section from an example's own
    /// output.
    /// </summary>
    private const string FindOutMoreRule =
        "==========================================";

    /// <summary>
    /// A link to a 51degrees.com page, tagged with the example's file so
    /// that a visit can be traced to the example.
    /// </summary>
    /// <param name="page">
    /// The page's path, without a leading slash.
    /// </param>
    /// <param name="content">
    /// The example's file as a lower case slug.
    /// </param>
    public static string FindOutMoreLink(string page, string content)
    {
        return TaggedLink(page, content, "find-out-more");
    }

    /// <summary>
    /// Writes the section every example ends with, which says where to
    /// find out more about what the example showed.
    /// </summary>
    /// <param name="output">
    /// Where to write the section.
    /// </param>
    /// <param name="content">
    /// The example's file as a lower case slug, which tags each link.
    /// </param>
    /// <param name="onPremise">
    /// True for an example that reads a data file, which uses the native
    /// engine as well.
    /// </param>
    public static void WriteFindOutMore(
        TextWriter output,
        string content,
        bool onPremise = true)
    {
        const string repository =
            "    https://github.com/51Degrees/51degrees-dotnet/tree/main/";
        output.WriteLine();
        output.WriteLine(FindOutMoreRule);
        output.WriteLine("Find out more");
        output.WriteLine("  Device detection:");
        output.WriteLine("    " + FindOutMoreLink("device-detection", content));
        output.WriteLine(onPremise ?
            "  Data files and prices:" :
            "  Plans and prices:");
        output.WriteLine("    " + FindOutMoreLink("pricing", content));
        output.WriteLine("  Talk to 51Degrees about using it:");
        output.WriteLine("    " + FindOutMoreLink("contact-us", content));
        output.WriteLine(
            "  The source code for this example and what it uses:");
        output.WriteLine(repository + "examples/device-detection");
        output.WriteLine(repository + "device-detection");
        if (onPremise)
        {
            output.WriteLine("    https://github.com/51Degrees/51degrees-cxx");
        }
        output.WriteLine(repository + "pipeline");
    }
}
