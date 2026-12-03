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


// Ignore Spelling: ip API

using FiftyOne.IpIntelligence.Examples;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

[assembly: Parallelize]
namespace FiftyOne.IpIntelligence.Example.Tests.Cloud
{
    /// <summary>
    /// Runs the Cloud examples against the real 51Degrees Cloud service
    /// (cloud.51degrees.com by default). Requires the
    /// _51DEGREES_RESOURCE_KEY_BESPOKE environment variable to be set, and
    /// gives each example that key in _51DEGREES_RESOURCE_KEY.
    /// </summary>
    /// <remarks>
    /// Note that these tests do not generally ensure the correctness
    /// of the example, only that the example will run without
    /// crashing or throwing any unhandled exceptions.
    /// </remarks>
    [TestClass]
    public class TestCloudExamples
    {
        private string _resourceKey;

        [TestInitialize]
        public void Init()
        {
            _resourceKey = ExampleResourceKey.Require();
        }

        private static readonly string RepoRootPath =
            Path.GetFullPath(
                Path.GetDirectoryName(
                    ExampleUtils.FindFile("FiftyOne.IpIntelligence.Examples.sln"))!);

        private static readonly string CloudExamplePath =
            Path.Combine(RepoRootPath, "Cloud", "GettingStarted-Console");
        private static readonly string MixedCloudExamplePath =
            Path.Combine(RepoRootPath, "Cloud", "Mixed", "GettingStarted-Console");
        private static readonly string GetAllPropertiesExamplePath =
            Path.Combine(RepoRootPath, "Cloud", "GetAllProperties-Console");
        private static readonly string MetadataExamplePath =
            Path.Combine(RepoRootPath, "Cloud", "Metadata-Console");

        public static IEnumerable<object[]> CloudExamplesToTest =>
        [
            [
                CloudExamplePath,
                new string[]
                {
                    "VMCBBUK",
                },
                new string[]
                {
                    "United Kingdom",
                    "GB",
                },
                new string[]
                {
                    "82.12.34.0",
                    "82.12.34.255",
                },
                "82.12.34.x",
            ],
            [
                MixedCloudExamplePath,
                new string[]
                {
                    "VMCBBUK",
                },
                new string[]
                {
                    "United Kingdom",
                    "GB",
                },
                new string[]
                {
                    "82.12.34.0",
                    "82.12.34.255",
                },
                "82.12.34.x",
            ],
        ];

        /// <summary>
        /// Runs a Cloud example as a separate process (matching how a user
        /// would run it) and verifies the output contains the expected
        /// IP intelligence values for one of the IPs in
        /// <see cref="ExampleUtils.EvidenceValues"/>.
        /// </summary>
        [TestMethod]
        [DynamicData(nameof(CloudExamplesToTest))]
        public void Example_Cloud_GettingStarted(
            string examplePath,
            string[] networkNames,
            string[] countryNames,
            string[] ipRanges,
            string rangeDescriptor)
        {
            var (exitCode, result, errorOutput) = RunCloudExampleProcess(examplePath);

            Assert.AreEqual(0, exitCode,
                $"Cloud example should exit successfully. Error output: {errorOutput}");

            Assert.Contains("Input values:", result,
                "Output should contain input values section");
            Assert.Contains("Results:", result,
                "Output should contain results section");

            Assert.IsTrue(networkNames.Any(x => result.Contains(x)),
                $"Output should contain {networkNames[0]} as registered name");
            Assert.IsTrue(countryNames.Any(x => result.Contains(x)),
                $"Output should contain {countryNames[0]} as country or code");
            Assert.IsTrue(ipRanges.Any(x => result.Contains(x)),
                $"Output should contain IP range values {rangeDescriptor}");

            Assert.IsTrue(Regex.IsMatch(result, @"\d+\.\d+\.\d+\.\d+"),
                "Output should contain IP address values in dotted decimal format");

            Assert.IsTrue(Regex.IsMatch(result, @"[\d\-]\d+\.\d+"),
                "Output should contain numeric values (coordinates, ranges, etc.)");

            // Only unhandled exceptions indicate a broken example. The engine
            // logs recoverable problems (such as a transient cloud warm-up
            // failure that it then retries) to stdout, and those log lines
            // contain the words 'Exception' and 'Error' without the example
            // itself having failed - the exit code assertion above covers that.
            Assert.DoesNotContain("Unhandled exception", result,
                StringComparison.OrdinalIgnoreCase,
                "Output should not contain an unhandled exception");
        }

        /// <summary>
        /// Runs the GetAllProperties Cloud example and verifies it lists the
        /// property values returned for the analysed IP address.
        /// </summary>
        [TestMethod]
        public void Example_Cloud_GetAllProperties()
        {
            var (exitCode, result, errorOutput) =
                RunCloudExampleProcess(GetAllPropertiesExamplePath);

            Assert.AreEqual(0, exitCode,
                $"GetAllProperties example should exit successfully. " +
                $"Error output: {errorOutput}");

            Assert.Contains("What property values are associated with", result,
                "Output should introduce the property values for an IP address.");
            Assert.IsTrue(
                Regex.IsMatch(result, @".+ = .+"),
                "Output should list properties as 'name = value' pairs.");
            Assert.DoesNotContain("Unhandled exception", result,
                "Output should not contain an unhandled exception.");
        }

        /// <summary>
        /// Runs the Metadata Cloud example and verifies it prints the engine
        /// metadata sections (accepted evidence keys and the property listing).
        /// </summary>
        [TestMethod]
        public void Example_Cloud_Metadata()
        {
            var (exitCode, result, errorOutput) =
                RunCloudExampleProcess(MetadataExamplePath);

            Assert.AreEqual(0, exitCode,
                $"Metadata example should exit successfully. " +
                $"Error output: {errorOutput}");

            Assert.Contains("Accepted evidence keys:", result,
                "Metadata output should list the accepted evidence keys.");
            Assert.Contains("Property -", result,
                "Metadata output should list the available properties.");
            Assert.DoesNotContain("Unhandled exception", result,
                "Output should not contain an unhandled exception.");
        }

        /// <summary>
        /// How long a built Cloud console example may run. The example
        /// itself is timed, not its build.
        /// </summary>
        private const int RunTimeoutMilliseconds = 60000;

        /// <summary>
        /// Runs the build of a Cloud console example that was made with its
        /// solution before the tests, passing the resource key and optional
        /// custom endpoint through the same environment variables the example
        /// reads. Standard input is closed so examples that pause for a key
        /// press (guarded by <see cref="Console.IsInputRedirected"/>) do not
        /// block the test. Each run's time is written to the build log, and
        /// an example still running at the limit is stopped and what it wrote
        /// is shown in the failure.
        /// </summary>
        private (int ExitCode, string Output, string Error) RunCloudExampleProcess(
            string examplePath)
        {
            var dll = FindBuild(examplePath);
            var name = Path.GetFileNameWithoutExtension(dll);
            // The app host matches the architecture the example was built
            // for, which the dotnet on the path might not.
            var host = Path.ChangeExtension(
                dll, OperatingSystem.IsWindows() ? ".exe" : null);
            var startInfo = new ProcessStartInfo(
                File.Exists(host) ? host : "dotnet")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                WorkingDirectory = Path.GetDirectoryName(dll),
                CreateNoWindow = true,
            };
            if (File.Exists(host) == false)
            {
                startInfo.ArgumentList.Add(dll);
            }
            startInfo.Environment[ExampleUtils.RESOURCE_KEY_ENV_VAR] = _resourceKey;
            var endPoint = Environment.GetEnvironmentVariable(
                ExampleUtils.CLOUD_ENDPOINT_ENV_VAR);
            if (string.IsNullOrWhiteSpace(endPoint) == false)
            {
                startInfo.Environment[ExampleUtils.CLOUD_ENDPOINT_ENV_VAR] = endPoint;
            }

            using var process = new Process { StartInfo = startInfo };
            var output = new StringBuilder();
            var error = new StringBuilder();

            process.OutputDataReceived += (sender, e) => Append(output, e.Data);
            process.ErrorDataReceived += (sender, e) => Append(error, e.Data);

            var timer = Stopwatch.StartNew();
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            // Signal end-of-input so the example never waits for a key press.
            process.StandardInput.Close();

            if (process.WaitForExit(RunTimeoutMilliseconds) == false)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
                Assert.Fail(
                    $"{name} was still running after " +
                    $"{RunTimeoutMilliseconds} ms. It wrote:" +
                    Environment.NewLine + Text(output) +
                    Environment.NewLine + Text(error));
            }
            // Block until the async output handlers have flushed everything.
            process.WaitForExit();
            Console.WriteLine(
                $"Build log: {name} ran in {timer.ElapsedMilliseconds} ms.");

            var result = Text(output);
            var errorOutput = Text(error);

            Console.WriteLine("Cloud Example Output:");
            Console.WriteLine(result);

            if (!string.IsNullOrEmpty(errorOutput))
            {
                Console.WriteLine("Cloud Example Error Output:");
                Console.WriteLine(errorOutput);
            }

            return (process.ExitCode, result, errorOutput);
        }

        private static void Append(StringBuilder text, string line)
        {
            if (line != null)
            {
                lock (text)
                {
                    text.AppendLine(line);
                }
            }
        }

        private static string Text(StringBuilder text)
        {
            lock (text)
            {
                return text.ToString();
            }
        }

        /// <summary>
        /// The newest build of the example in the folder that can be run,
        /// being an assembly with its runtime configuration beside it.
        /// </summary>
        private static string FindBuild(string examplePath)
        {
            var bin = Path.Combine(examplePath, "bin");
            var config = Directory.Exists(bin) ?
                Directory.EnumerateFiles(bin, "*.runtimeconfig.json",
                        SearchOption.AllDirectories)
                    .Where(f => File.Exists(Path.Combine(
                        Path.GetDirectoryName(f),
                        Path.GetFileName(f).Replace(
                            ".runtimeconfig.json", ".dll"))))
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault() :
                null;
            Assert.IsNotNull(config, $"No build of the example under {bin}. " +
                "The example is built with its solution before the tests run.");
            return Path.Combine(
                Path.GetDirectoryName(config),
                Path.GetFileName(config).Replace(".runtimeconfig.json", ".dll"));
        }
    }
}
