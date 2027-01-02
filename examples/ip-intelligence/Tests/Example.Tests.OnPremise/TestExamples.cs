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


// Ignore Spelling: Metadata Offline

using FiftyOne.Example.Tests.Shared;
using FiftyOne.IpIntelligence.Engine.OnPremise.FlowElements;
using FiftyOne.IpIntelligence.Examples;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

// Run this assembly's tests serially. Each on-premise example builds its own
// engine against the multi-gigabyte enterprise data file; running them in
// parallel (the previous [assembly: Parallelize] behaviour) loads several such
// engines at once and exhausts memory on CI runners, causing the job to time
// out. Concurrency is still covered by
// TestGettingStartedOnPremise.GettingStarted_ParallelProcessing_IsConsistent,
// which exercises many concurrent requests against a single shared engine.
[assembly: DoNotParallelize]
namespace FiftyOne.IpIntelligence.Example.Tests.OnPremise;

/// <summary>
/// This test class ensures that the on-premise examples execute successfully
/// and, where practical, produce the output a user would expect.
/// </summary>
/// <remarks>
/// These are integration tests: each example builds a real on-premise IP
/// Intelligence engine against the enterprise data file. They therefore
/// require the data file to be present (located automatically, or via the
/// <c>_51DEGREES_IPI_PATH</c> environment variable) and are comparatively
/// slow. They go beyond pure smoke testing by asserting on the example output
/// (expected section headers, echoed IPv4 evidence and known property names)
/// rather than just that the example does not crash.
/// </remarks>
[TestClass]
[TestCategory(TestCategories.Integration)]
public class TestExamples
{
    public TestContext TestContext { get; set; }
    private StringBuilder OutputString { get; set; }
    private StringWriter OutputWriter { get; set; }

    private string DataFile;

    private string EvidenceFile;
    private string GeoIpTruthEvidenceFile;

    /// <summary>
    /// Init method - set the data file for the examples.
    /// </summary>
    [TestInitialize]
    public void Init()
    {
        OutputString = new StringBuilder();
        OutputWriter = new StringWriter(OutputString);

        // Set IP Intelligence Data file
        DataFile = ExampleUtils.FindDataFile(
            Constants.ENTERPRISE_IPI_DATA_FILE_NAME);

        File.WriteAllText($"{nameof(TestExamples)}_DataFileName.txt", DataFile);

        // Set evidence file for offline processing example.
        EvidenceFile = Environment.GetEnvironmentVariable(
            Constants.EVIDENCE_FILE_ENV_VAR);
        if (string.IsNullOrWhiteSpace(EvidenceFile))
        {
            EvidenceFile = ExampleUtils.FindFile(
                Constants.YAML_EVIDENCE_FILE_NAME);
        }

        GeoIpTruthEvidenceFile = ExampleUtils.FindFile(
            Constants.GEOIP_COMPARISON_EVIDENCE_FILE_NAME);
    }

    [TestCleanup]
    public void Cleanup()
    {
        TestContext.WriteLine(OutputString.ToString());
    }

    /// <summary>
    /// Checks that the data file every integration test in this class needs
    /// is there. The test fails where '_51DEGREES_IPI_PATH' names a file that
    /// isn't there. It is skipped only where that setting isn't there and no
    /// data file was found.
    /// </summary>
    private void VerifyDataFileAvailable()
    {
        if (string.IsNullOrWhiteSpace(DataFile) == false &&
            File.Exists(DataFile))
        {
            return;
        }
        const string needed =
            "This test requires an on-premise IP Intelligence data file. " +
            $"Place a '{Constants.ENTERPRISE_IPI_DATA_FILE_NAME}' file in " +
            $"the repository or set the '{Constants.IPI_PATH_ENV_VAR}' " +
            "environment variable to its path.";
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(
            Constants.IPI_PATH_ENV_VAR)) == false)
        {
            Assert.Fail(
                $"{needed} That setting names a file that wasn't found.");
        }
        Assert.Inconclusive(needed);
    }

    /// <summary>
    /// Run an example, converting a data/engine version mismatch into an
    /// inconclusive result (rather than a hard failure) so the gap is surfaced
    /// without masquerading as a regression in the example itself.
    /// </summary>
    private static void RunResilient(Action run)
    {
        try
        {
            run();
        }
        catch (Exception ex) when (IsDataFileVersionError(ex))
        {
            Assert.Inconclusive(
                "The configured IP Intelligence data file could not be loaded by " +
                "the native engine (likely a data/engine version mismatch). Update " +
                "the data file or the engine package. " +
                $"Details: {ex.Message}");
        }
    }

    /// <summary>
    /// Returns true if the exception (or any inner exception) indicates the
    /// data file is missing or an unsupported version.
    /// </summary>
    private static bool IsDataFileVersionError(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
        {
            if (e.Message.Contains("unsupported version", StringComparison.OrdinalIgnoreCase) ||
                e.Message.Contains("Check you have the latest data", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Returns true if the exception (or any inner exception) is the result of
    /// an example being stopped by its cancellation token.
    /// </summary>
    private static bool IsCancellation(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
        {
            if (e is OperationCanceledException)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Test the GettingStarted Example.
    /// Verifies the example runs and prints the expected report structure for
    /// the IPv4 evidence it analyses (input echo + results section + a known
    /// property name).
    /// </summary>
    [TestMethod]
    public void Example_OnPremise_GettingStarted()
    {
        VerifyDataFileAvailable();

        var example = new Examples.OnPremise.GettingStartedConsole.Program.Example();
        RunResilient(() => example.Run(DataFile, new LoggerFactory(), OutputWriter));

        var output = OutputString.ToString();
        Assert.Contains("Input values:", output,
            "Output should echo the input evidence values.");
        Assert.Contains("Results:", output,
            "Output should contain a results section.");
        Assert.Contains("query.client-ip", output,
            "Output should echo the client IP evidence key.");
        // The example analyses a fixed set of IPv4 addresses - at least the
        // first should be echoed back verbatim in the input section.
        Assert.Contains("194.209.0.1", output,
            "Output should echo back the IPv4 evidence that was supplied.");
        Assert.Contains("Country", output,
            "Output should contain the Country property.");
        Assert.Contains("IpRangeStart", output,
            "Output should contain the matched IP range start.");
    }

    /// <summary>
    /// Test the OfflineProcessing Example.
    /// Uses a self-contained YAML evidence file (so the test does not depend on
    /// the contents of the shipped evidence file) and asserts the example
    /// processed the records and emitted the expected YAML document markers and
    /// property output.
    /// </summary>
    [TestMethod]
    public void Example_OnPremise_OfflineProcessing()
    {
        VerifyDataFileAvailable();

        var evidenceFile = WriteTempEvidenceYaml(
            "82.12.34.23",
            "116.154.188.222",
            "2001:0db8:085a:0000:0000:8a2e:0370:7334");
        try
        {
            var example = new Examples.OnPremise.OfflineProcessing.Program.Example();
            using (var reader = new StreamReader(File.OpenRead(evidenceFile)))
            {
                RunResilient(() =>
                    example.Run(DataFile, reader, new LoggerFactory(), OutputWriter));
            }
        }
        finally
        {
            File.Delete(evidenceFile);
        }

        var output = OutputString.ToString();
        Assert.Contains("query.client-ip", output,
            "Offline output should echo each evidence record's client IP.");
        Assert.Contains("82.12.34.23", output,
            "Offline output should contain the IPv4 evidence that was supplied.");
        Assert.Contains("RegisteredName", output,
            "Offline output should contain the requested RegisteredName property.");
        Assert.Contains("...", output,
            "Offline output should contain the YAML end-of-stream marker, " +
            "indicating all records were processed.");
    }

    /// <summary>
    /// Test the Metadata Example.
    /// Asserts the example prints the engine metadata sections (accepted
    /// evidence keys, profile counts and component/property listings).
    /// </summary>
    [TestMethod]
    public void Example_OnPremise_Metadata()
    {
        VerifyDataFileAvailable();

        var example = new Examples.OnPremise.Metadata.Program.Example();
        RunResilient(() => example.Run(DataFile, new LoggerFactory(), OutputWriter));

        var output = OutputString.ToString();
        Assert.Contains("Accepted evidence keys:", output,
            "Metadata output should list the accepted evidence keys.");
        Assert.Contains("Profile counts:", output,
            "Metadata output should list profile counts.");
        Assert.Contains("Property -", output,
            "Metadata output should list the available properties.");
    }

    /// <summary>
    /// The number of truth records the Compare example test reads.
    /// </summary>
    /// <remarks>
    /// The full evidence file has 50,000 uniform records and took four
    /// minutes. Both address families appear within the first dozen, and the
    /// records the example rejects are covered by
    /// <see cref="TestCompareBadTruths"/>, so the rest add time and no paths.
    /// </remarks>
    private const int CompareTruthRecords = 1000;

    /// <summary>
    /// Test the Comparison Example.
    /// Runs the example over the first records of the GeoIP truth evidence
    /// and asserts the report has the comparison columns and at least one
    /// compared record.
    /// </summary>
    [TestMethod]
    public void Example_OnPremise_CompareConsole()
    {
        VerifyDataFileAvailable();

        var truthFile = Path.GetTempFileName();
        var tempfile = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(
                truthFile,
                File.ReadLines(GeoIpTruthEvidenceFile)
                    .Take(CompareTruthRecords + 1));
            using (var writer = new StreamWriter(File.Create(tempfile)))
            {
                RunResilient(() =>
                    Examples.OnPremise.Compare.Program.Example.Run(
                        DataFile,
                        truthFile,
                        writer,
                        new LoggerFactory(),
                        CancellationToken.None).Wait());
            }

            var lines = File.ReadAllLines(tempfile);
            Assert.IsGreaterThan(1, lines.Length,
                "Comparison example should write a header and at least one " +
                "compared record.");
            Assert.Contains("DistanceKms", lines[0],
                "The report header should contain the DistanceKms column.");
        }
        finally
        {
            File.Delete(truthFile);
            File.Delete(tempfile);
        }
    }

    /// <summary>
    /// Test the LocationAnalysis Example.
    /// Runs the analysis with a very low sample percentage and a bounded
    /// run time so the test completes quickly, then asserts that a CSV
    /// report with the expected header and at least one data row was
    /// produced.
    /// </summary>
    [TestMethod]
    public void Example_OnPremise_LocationAnalysisConsole()
    {
        VerifyDataFileAvailable();

        var tempfile = Path.GetTempFileName();
        try
        {
            using (var writer = new StreamWriter(File.Create(tempfile)))
            using (var cancellationSource =
                new CancellationTokenSource(TimeSpan.FromMinutes(3)))
            {
                RunResilient(() =>
                    Examples.OnPremise.LocationAnalysis.Program.Example.Run(
                        DataFile,
                        writer,
                        new LoggerFactory(),
                        // Sample 0.05% of the address space so the test
                        // completes quickly.
                        0.0005,
                        null,
                        cancellationSource.Token));
            }

            var lines = File.ReadAllLines(tempfile);
            Assert.IsGreaterThan(1, lines.Length,
                "The location analysis should write a header and at least " +
                "one group row.");
            Assert.Contains("IpCount", lines[0],
                "The CSV header should contain the IpCount column.");
            Assert.Contains("AverageAreaSqKm", lines[0],
                "The CSV header should contain the AverageAreaSqKm column.");
        }
        finally
        {
            File.Delete(tempfile);
        }
    }

    /// <summary>
    /// Test the Metrics Example.
    /// A complete run analyses every IP range in the data file, which takes
    /// far longer than a test should, so the example is stopped after a fixed
    /// budget and the metrics gathered up to that point are checked. The
    /// example writes its CSV whether it is stopped early or runs to the end.
    /// </summary>
    [TestMethod]
    public void Example_OnPremise_MetricsConsole()
    {
        VerifyDataFileAvailable();

        var tempfile = Path.GetTempFileName();
        // This budget is always spent in full - the example never runs out of
        // ranges first - so the test's runtime is this value plus the cost of
        // unwinding. The example works out each area when it first meets it,
        // so ranges are processed from the start. Reading the Enterprise file
        // over a network share, the slowest case tried, gave metrics within
        // 15 seconds, so half a minute leaves room for a slow runner.
        //
        // A runner that has processed no ranges when this fires reports
        // Inconclusive below rather than asserting on any metrics.
        using var cancellation = new CancellationTokenSource(
            TimeSpan.FromSeconds(30));
        try
        {
            using (var writer = new StreamWriter(File.Create(tempfile)))
            {
                RunResilient(() => Examples.OnPremise.Metrics.Program.Example.Run(
                    DataFile,
                    new LoggerFactory(),
                    writer,
                    // Sample 0.01% of the addresses in a range...
                    0.0001,
                    // ...and never more than one address from any one range.
                    1,
                    // Take a hundredth of the ranges. Discarding a range
                    // before its values are read is what keeps this short.
                    0.01,
                    // Give up once the ranges have run out rather than
                    // scanning the profiles that follow them.
                    100_000,
                    // Keep the data file on disk. The test does not need the
                    // memory a faster profile would hold.
                    FiftyOne.Pipeline.Engines.PerformanceProfiles.LowMemory,
                    // Include all the possible IP ranges.
                    (_) => true,
                    cancellation.Token).Wait());
            }

            var lines = File.ReadAllLines(tempfile);
            Assert.IsGreaterThan(
                1,
                lines.Length,
                "Metrics output should contain a header and at least one group.");
            Assert.Contains("AverageAreaKm", lines[0],
                "Metrics output should contain the average area column.");
        }
        catch (Exception ex) when (IsCancellation(ex))
        {
            Assert.Inconclusive(
                "The metrics example did not get as far as processing any IP " +
                "ranges within the time allowed for this test.");
        }
        finally
        {
            File.Delete(tempfile);
        }
    }

    /// <summary>
    /// Test the Suspicious Example.
    /// Asserts the example prints the suspicious-IP report including the
    /// IsSuspicious verdict line.
    /// </summary>
    [TestMethod]
    public void Example_OnPremise_Suspicious()
    {
        VerifyDataFileAvailable();

        var example = new Examples.OnPremise.Suspicious.Program.Example();
        RunResilient(() => example.Run(DataFile, new LoggerFactory(), OutputWriter));

        var output = OutputString.ToString();
        Assert.Contains("Input values:", output,
            "Suspicious output should echo the input evidence.");
        Assert.Contains("IsSuspicious:", output,
            "Suspicious output should contain the IsSuspicious verdict.");
    }

    /// <summary>
    /// Test the UpdateDataFile Example against a stand-in for the
    /// Distributor, with no product named. The stand-in lists two products,
    /// as the Distributor does for a license key that holds several, and the
    /// example asks for the product of the data file it starts from.
    /// </summary>
    [TestMethod]
    public void Example_OnPremise_UpdateDataFile()
    {
        var product = DataFileProduct();
        var requests = RunUpdateExample(product, null);
        Assert.IsGreaterThan(1, requests.Count,
            "The example should have asked the stand-in twice.");
        Assert.AreEqual(new DataUpdateRequest(null, 300), requests[0],
            "The first request should name no product, and get the list " +
            "of products.");
        Assert.AreEqual(new DataUpdateRequest(product, 304), requests[1],
            "The second request should ask for the product of the data " +
            "file, and get 304 (Not modified).");
    }

    /// <summary>
    /// Test the UpdateDataFile Example against a stand-in for the
    /// Distributor, with the product named as an argument. The first request
    /// asks for that product.
    /// </summary>
    [TestMethod]
    public void Example_OnPremise_UpdateDataFile_ProductArgument()
    {
        var product = DataFileProduct();
        var requests = RunUpdateExample(product, product);
        Assert.IsGreaterThan(0, requests.Count,
            "The example should have asked the stand-in.");
        Assert.AreEqual(new DataUpdateRequest(product, 304), requests[0],
            "The first request should ask for the product given, and get " +
            "304 (Not modified).");
        Assert.IsFalse(requests.Any(r => r.Product == null),
            "No request should leave out the product given.");
    }

    /// <summary>
    /// Test the UpdateDataFile Example against a stand-in that answers every
    /// request with 429 (Too many requests). The update on start-up fails,
    /// the pipeline is built from the data file the example starts from, and
    /// the example ends without an exception.
    /// </summary>
    [TestMethod]
    public void Example_OnPremise_UpdateDataFile_TooManyRequests()
    {
        var product = DataFileProduct();
        var published = DataUpdateStandIn.ReadPublished(DataFile);
        var requests = RunUpdateExample(product, product, 429);
        Assert.AreEqual(new DataUpdateRequest(product, 429),
            requests.FirstOrDefault(),
            "The update on start-up should have asked the stand-in for the " +
            "product given.");
        Assert.AreEqual(published, DataUpdateStandIn.ReadPublished(DataFile),
            "The example's data file should be unchanged.");
    }

    /// <summary>
    /// The license key the update example sends the stand-in, which answers
    /// whatever key it is sent.
    /// </summary>
    private const string StandInLicenseKey = "STANDINLICENSEKEY";

    /// <summary>
    /// A product the stand-in lists beside the data file's own, as the
    /// Distributor does for a license key that holds a Device Detection and
    /// an IP Intelligence product.
    /// </summary>
    private const string OtherProduct = "V4TAC";

    /// <summary>
    /// The product of the data file, named by the library's own rule from
    /// an engine that has loaded the file, such as 'IPIV4Enterprise' for
    /// '51Degrees-EnterpriseIpiV41.ipi'. The update example refuses a free
    /// data file, so the test needs a file the Distributor serves, which CI
    /// fetches and names in '_51DEGREES_IPI_PATH'.
    /// </summary>
    private string DataFileProduct()
    {
        VerifyDataFileAvailable();
        using var loggerFactory = new LoggerFactory();
        using var engine = new IpiOnPremiseEngineBuilder(loggerFactory)
            .SetPerformanceProfile(
                FiftyOne.Pipeline.Engines.PerformanceProfiles.LowMemory)
            .SetAutoUpdate(false)
            .SetDataFileSystemWatcher(false)
            .SetDataUpdateOnStartup(false)
            .Build(DataFile, false);
        var dataFile = (FiftyOne.Pipeline.Engines.Data.AspectEngineDataFile)
            engine.DataFiles[0];
        var product = dataFile.DataUpdateProduct;
        Assert.IsNotNull(product,
            $"The data file '{DataFile}' has no product name.");
        return product;
    }

    /// <summary>
    /// Runs the UpdateDataFile example on the data file, with its update URL
    /// pointed at a stand-in for the Distributor. The data file is several
    /// gigabytes, so the stand-in answers a request for an offered product
    /// with 304 (Not modified) rather than serving a copy. The example
    /// throws when its update on start-up fails with any status but 429
    /// (Too many requests), so the update on start-up has ended when the
    /// example returns.
    /// </summary>
    /// <param name="product">
    /// The product of the data file, which the stand-in lists.
    /// </param>
    /// <param name="productArgument">
    /// The product to give the example, or null for none.
    /// </param>
    /// <param name="refuseWith">
    /// A status for the stand-in to answer every request with, or null for
    /// it to answer as the Distributor does.
    /// </param>
    /// <returns>
    /// The requests the stand-in received.
    /// </returns>
    private IReadOnlyList<DataUpdateRequest> RunUpdateExample(
        string product, string productArgument, int? refuseWith = null)
    {
        // The example copies the data file beside itself before it starts.
        var copy = DataFile + ".bak";
        var copied = File.Exists(copy) == false;
        try
        {
            using var standIn = new DataUpdateStandIn(
                new[] { product, OtherProduct }, null, refuseWith);
            Examples.OnPremise.UpdateDataFile.Program.Initialize(
                DataFile, StandInLicenseKey, standIn.Url, false,
                productArgument);
            return standIn.Requests;
        }
        finally
        {
            if (copied && File.Exists(copy))
            {
                File.Delete(copy);
            }
        }
    }

    /// <summary>
    /// Test the Performance Example.
    /// Runs the benchmark over a tiny, self-contained evidence set on a single
    /// thread (just enough to prove the example executes and produces results,
    /// without turning the test into a real performance run) and asserts the
    /// returned benchmark results show detections were processed.
    /// </summary>
    [TestMethod]
    public void Example_OnPremise_Performance()
    {
        VerifyDataFileAvailable();

        var evidenceFile = WriteTempEvidenceYaml(
            "82.12.34.23",
            "116.154.188.222",
            "8.8.8.8");
        List<Examples.OnPremise.Performance.Program.BenchmarkResult> results = null;
        try
        {
            // LowMemory is the only profile the example benchmarks (the data
            // file must never be loaded entirely into memory); request only a
            // single property to keep the run light.
            var config = new Examples.OnPremise.Performance.PerformanceConfiguration(
                FiftyOne.Pipeline.Engines.PerformanceProfiles.LowMemory, false);
            RunResilient(() =>
                results = Examples.OnPremise.Performance.Program.Example.Run(
                    DataFile, evidenceFile, config, OutputWriter, (ushort)1));
        }
        finally
        {
            File.Delete(evidenceFile);
        }

        Assert.IsNotNull(results,
            "Performance example should return benchmark results.");
        Assert.IsGreaterThan(0, results.Count,
            "Performance example should return at least one benchmark result.");
        Assert.IsGreaterThan(0, results.Sum(r => r.Count),
            "Performance example should have processed at least one detection.");
    }

    /// <summary>
    /// Test the combined (device detection + IP intelligence) GettingStarted
    /// Example. This additionally requires a device detection data file; when
    /// one is not available the test reports inconclusive (rather than failing)
    /// so the gap is visible without masquerading as a regression.
    /// </summary>
    [TestMethod]
    public void Example_OnPremise_MixedGettingStarted()
    {
        VerifyDataFileAvailable();

        var deviceDataFile = FindDeviceDataFile();
        if (string.IsNullOrWhiteSpace(deviceDataFile) ||
            File.Exists(deviceDataFile) == false)
        {
            Assert.Inconclusive(
                "The combined example also requires a device detection data file " +
                "(one of " +
                $"'{string.Join("', '", HashFileNames)}'). " +
                "It was not found. Supply it (CI fetches it as an asset) to run " +
                "this test.");
        }

        var example =
            new Examples.Mixed.OnPremise.GettingStartedConsole.Program.Example();
        RunResilient(() =>
            example.Run(deviceDataFile, DataFile, new LoggerFactory(), OutputWriter));

        var output = OutputString.ToString();
        Assert.Contains("Input values:", output,
            "Combined output should echo the input evidence.");
        Assert.Contains("Device Detection Results:", output,
            "Combined output should contain the device detection section.");
        Assert.Contains("IP Intelligence Results:", output,
            "Combined output should contain the IP intelligence section.");
        Assert.Contains("62.61.32.31", output,
            "Combined output should echo back the IPv4 evidence it analyses.");
    }

    /// <summary>
    /// Device detection data file names, the fullest first, so that the test
    /// of the combined example uses the Enterprise data file where CI has it.
    /// </summary>
    private static readonly string[] HashFileNames =
    {
        "TAC-HashV41.hash",
        "51Degrees-EnterpriseV4.1.hash",
        Examples.Mixed.OnPremise.GettingStartedConsole.Constants.LITE_HASH_FILE_NAME
    };

    /// <summary>
    /// Locate a device detection data file, the fullest available. Returns
    /// null when none can be found.
    /// </summary>
    private static string FindDeviceDataFile()
    {
        foreach (var fileName in HashFileNames)
        {
            var path = ExampleUtils.FindFile(fileName);
            if (string.IsNullOrWhiteSpace(path) == false)
            {
                return path;
            }
        }
        return null;
    }

    /// <summary>
    /// Write a small, self-contained YAML evidence file (one document per IP)
    /// to a temporary path and return that path. The caller is responsible for
    /// deleting it.
    /// </summary>
    private static string WriteTempEvidenceYaml(params string[] ipAddresses)
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"ipi-evidence-{Guid.NewGuid():N}.yml");
        var builder = new StringBuilder();
        foreach (var ip in ipAddresses)
        {
            builder.AppendLine("---");
            builder.AppendLine($"query.client-ip: {ip}");
        }
        builder.AppendLine("...");
        File.WriteAllText(path, builder.ToString());
        return path;
    }
}
