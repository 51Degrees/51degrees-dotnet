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
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines;
using FiftyOne.Pipeline.Engines.Services;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using Constants = FiftyOne.DeviceDetection.TestHelpers.Constants;
using Utils = FiftyOne.DeviceDetection.TestHelpers.Utils;

namespace FiftyOne.DeviceDetection.Hash.Tests.FlowElements
{
    /// <summary>
    /// The real engine, given a data file it cannot use. A refresh must fail
    /// with an error and leave the engine answering from the data it had, and
    /// the data update service must report the failure and apply a later good
    /// file.
    /// </summary>
    /// <remarks>
    /// One broken file is the Lite data file with a version the native code
    /// does not support in its first 16 bytes, so its header cannot be read.
    /// The other has the next year in its published date and one more
    /// component in its header than the file holds, so only the refresh
    /// fails. The later file has the next year in its published date, as only
    /// later data is loaded. Each change is one write of the start of the
    /// header in place, so the file watcher sees each change once and never a
    /// partial file. Each test
    /// holds up to four copies of the data file beside its engine, so in a 32
    /// bit process it takes the base class's turn.
    /// </remarks>
    [TestClass]
    public class BrokenDataFileTests : TestsBase
    {
        // The version is four 32 bit numbers at the start of the file, and
        // the published date starts with a 16 bit year. The count in the
        // components' collection header is at byte 94, as collection
        // positions are 32 bit.
        private const int PublishedYearOffset = 66;
        private const int ComponentCountOffset = 94;
        private const int WrittenEnd = ComponentCountOffset + sizeof(uint);
        private static readonly int[] UnsupportedVersion = { 1, 2, 3, 4 };

        private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

        // Longer than the steps file write times move in.
        private static readonly TimeSpan WriteTimeStep =
            TimeSpan.FromMilliseconds(50);

        private string _directory;
        private string _master;
        private byte[] _good;
        private byte[] _broken;

        [TestInitialize]
        public override void Init()
        {
            base.Init();
            var source = Utils.GetFilePath(Constants.LITE_HASH_DATA_FILE_NAME);
            _directory = Directory.CreateDirectory(Path.Combine(
                Path.GetTempPath(),
                Path.GetRandomFileName())).FullName;
            _master = Path.Combine(_directory, source.Name);
            _good = File.ReadAllBytes(source.FullName);
            File.WriteAllBytes(_master, _good);
            _broken = (byte[])_good.Clone();
            for (var i = 0; i < UnsupportedVersion.Length; i++)
            {
                BitConverter.GetBytes(UnsupportedVersion[i])
                    .CopyTo(_broken, i * sizeof(int));
            }
        }

        [TestCleanup]
        public override void Cleanup()
        {
            try
            {
                Directory.Delete(_directory, true);
            }
            catch (IOException)
            {
                // The native code can still hold a temporary copy for a moment.
            }
            finally
            {
                _good = null;
                _broken = null;
                base.Cleanup();
            }
        }

        /// <summary>
        /// A refresh from a data file the engine cannot use fails with an
        /// error, and the engine goes on answering from the data it had.
        /// </summary>
        [TestMethod]
        [DataRow(PerformanceProfiles.LowMemory)]
        [DataRow(PerformanceProfiles.MaxPerformance)]
        [DataRow(PerformanceProfiles.HighPerformance)]
        [DataRow(PerformanceProfiles.Balanced)]
        [DataRow(PerformanceProfiles.BalancedTemp)]
        public void Refresh_BrokenFile_FailsAndKeepsAnswering(
            PerformanceProfiles profile)
        {
            var loggerFactory = new LoggerFactory();
            var engine = new DeviceDetectionHashEngineBuilder(loggerFactory)
                .SetPerformanceProfile(profile)
                .SetTempDirPath(Directory.CreateDirectory(
                    Path.Combine(_directory, "temp")).FullName)
                .SetAutoUpdate(false)
                .SetDataFileSystemWatcher(false)
                .SetDataUpdateOnStartup(false)
                .Build(_master, true);
            // Disposing the pipeline also disposes the engine.
            using (var pipeline = new PipelineBuilder(loggerFactory)
                .AddFlowElement(engine)
                .Build())
            {
                var before = Lookup(pipeline, engine);

                WriteHeader(_master, _broken);
                Exception thrown = null;
                try
                {
                    engine.RefreshData(engine.DataFiles.Single().Identifier);
                }
                catch (Exception e)
                {
                    thrown = e;
                }

                Assert.IsNotNull(
                    thrown,
                    "The refresh from a file the engine cannot use did not " +
                    "fail with an error.");
                Assert.AreEqual(
                    before,
                    Lookup(pipeline, engine),
                    "The engine does not answer from the data it had.");
            }
        }

        /// <summary>
        /// The data update service reports a broken file as a failed check
        /// when its header cannot be read, and as a failed refresh when the
        /// rest of a later file cannot be used. The engine keeps answering,
        /// and a later good file is still applied.
        /// </summary>
        [TestMethod]
        [DataRow(PerformanceProfiles.LowMemory, false)]
        [DataRow(PerformanceProfiles.MaxPerformance, false)]
        [DataRow(PerformanceProfiles.HighPerformance, false)]
        [DataRow(PerformanceProfiles.Balanced, false)]
        [DataRow(PerformanceProfiles.BalancedTemp, false)]
        [DataRow(PerformanceProfiles.LowMemory, true)]
        [DataRow(PerformanceProfiles.MaxPerformance, true)]
        [DataRow(PerformanceProfiles.HighPerformance, true)]
        [DataRow(PerformanceProfiles.Balanced, true)]
        [DataRow(PerformanceProfiles.BalancedTemp, true)]
        public void Watcher_BrokenFile_ReportsFailureAndAppliesLaterFile(
            PerformanceProfiles profile,
            bool headerReadable)
        {
            var later = (byte[])_good.Clone();
            var year = BitConverter.ToInt16(_good, PublishedYearOffset);
            BitConverter.GetBytes((short)(year + 1))
                .CopyTo(later, PublishedYearOffset);
            var broken = _broken;
            if (headerReadable)
            {
                broken = (byte[])later.Clone();
                BitConverter.GetBytes(
                    BitConverter.ToUInt32(_good, ComponentCountOffset) + 1)
                    .CopyTo(broken, ComponentCountOffset);
            }
            var loggerFactory = new LoggerFactory();
            var service = new DataUpdateService(
                loggerFactory.CreateLogger<DataUpdateService>(),
                new HttpClient());
            var reports = new BlockingCollection<AutoUpdateStatus>();
            // Every status, so a failure says what the service did report.
            var seen = new ConcurrentQueue<string>();
            var clock = Stopwatch.StartNew();
            service.CheckForUpdateComplete += (sender, e) =>
            {
                seen.Enqueue($"{e.Status} at {clock.ElapsedMilliseconds} ms");
                reports.Add(e.Status);
            };
            var builder = new DeviceDetectionHashEngineBuilder(
                loggerFactory, service);
            builder.SetPerformanceProfile(profile);
            builder.SetTempDirPath(Directory.CreateDirectory(
                Path.Combine(_directory, "temp")).FullName);
            builder.SetDataFileSystemWatcher(true);
            builder.SetDataUpdateOnStartup(false);
            // Automatic updates must be on for the watcher. The polling timer
            // is left for a day so the test never downloads anything.
            builder.SetAutoUpdate(true);
            builder.SetDataUpdateLicenseKey("not-used");
            builder.SetUpdatePollingInterval(TimeSpan.FromDays(1));
            builder.SetUpdateRandomisationMax(TimeSpan.Zero);

            var engine = builder.Build(_master, true);
            // Disposing the pipeline also disposes the engine.
            using (var pipeline = new PipelineBuilder(loggerFactory)
                .AddFlowElement(engine)
                .Build())
            {
                var before = Lookup(pipeline, engine);

                WriteHeader(_master, broken);
                var brokenAt = clock.ElapsedMilliseconds;
                Assert.IsTrue(
                    WaitFor(reports, headerReadable ?
                        AutoUpdateStatus.AUTO_UPDATE_REFRESH_FAILED :
                        AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR),
                    "The update service did not report the failure. " +
                    Reported(seen, brokenAt, -1));
                Assert.AreEqual(
                    before,
                    Lookup(pipeline, engine),
                    "The engine does not answer from the data it had.");

                WriteHeader(_master, later);
                var goodAt = clock.ElapsedMilliseconds;
                Assert.IsTrue(
                    WaitFor(reports, AutoUpdateStatus.AUTO_UPDATE_SUCCESS),
                    "The update service did not apply the later good file. " +
                    Reported(seen, brokenAt, goodAt));
                Assert.AreEqual(before, Lookup(pipeline, engine));
            }
        }

        // What the service reported, and when each file was written, for a
        // failure message.
        private static string Reported(
            ConcurrentQueue<string> seen,
            long brokenAt,
            long goodAt) =>
            $"The broken file was written at {brokenAt} ms" +
            (goodAt < 0 ? "" : $" and the good file at {goodAt} ms") +
            ". The service reported " +
            (seen.IsEmpty ? "nothing" : string.Join(", ", seen)) + ".";

        // The device and whether it is mobile, for a mobile User-Agent.
        private static string Lookup(
            IPipeline pipeline,
            DeviceDetectionHashEngine engine)
        {
            using (var data = pipeline.CreateFlowData())
            {
                data.AddEvidence("header.user-agent", Constants.MobileUserAgent);
                data.Process();
                var device = data.GetFromElement(engine);
                return $"{device.DeviceId.Value};{device.IsMobile.Value}";
            }
        }

        // Writes the start of the header from the data in place with one write.
        // The service only refreshes for a later write time, so the write waits
        // until the clock is clear of the last one, and it tries again while
        // the service or the native code has the file open.
        private static void WriteHeader(string path, byte[] data)
        {
            var last = File.GetLastWriteTimeUtc(path);
            while (DateTime.UtcNow - last < WriteTimeStep)
            {
                Thread.Sleep(10);
            }
            var deadline = DateTime.UtcNow + Wait;
            while (true)
            {
                try
                {
                    using (var stream = new FileStream(
                        path,
                        FileMode.Open,
                        FileAccess.Write,
                        FileShare.ReadWrite))
                    {
                        stream.Write(data, 0, WrittenEnd);
                    }
                    return;
                }
                catch (IOException) when (DateTime.UtcNow < deadline)
                {
                    Thread.Sleep(10);
                }
            }
        }

        // Takes reports until one has the status, ignoring the others that the
        // watcher raises for the same change.
        private static bool WaitFor(
            BlockingCollection<AutoUpdateStatus> reports,
            AutoUpdateStatus status)
        {
            var deadline = DateTime.UtcNow + Wait;
            while (true)
            {
                var remaining = deadline - DateTime.UtcNow;
                if (remaining < TimeSpan.Zero ||
                    reports.TryTake(out var report, remaining) == false)
                {
                    return false;
                }
                if (report == status)
                {
                    return true;
                }
            }
        }
    }
}
