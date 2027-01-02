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

using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.FlowElements;
using FiftyOne.Pipeline.Engines.Exceptions;
using FiftyOne.Pipeline.Engines.FlowElements;
using FiftyOne.Pipeline.Engines.Services;
using FiftyOne.Pipeline.Engines;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net;
using System.Threading.Tasks;
using System.Threading;
using System;

namespace FiftyOne.DeviceDetection.Hash.Tests.FlowElements
{
    /// <summary>
    /// The real engine reads the published date from a data file's header,
    /// and the data update service loads a new file only when that date is
    /// later than that of the loaded data.
    /// </summary>
    /// <remarks>
    /// The new files are the free data file with another year in its
    /// published date. Updates that would be downloaded are answered in the
    /// process, so no test uses the network.
    /// </remarks>
    [TestClass]
    public class PublishedDateTests : TestsBase
    {
        private const string DataFileName = "51Degrees-LiteV4.1.hash";

        // The published date is a 16 bit year, then a byte each for the
        // month and the day.
        private const int PublishedOffset = 66;
        private const int PublishedLength = 4;

        // More reads than a process may have files open.
        private const int ManyReads = 20000;

        // Only ends a wait that would never end.
        private static readonly TimeSpan Wait = TimeSpan.FromMinutes(2);

        private string _directory;
        private string _path;
        private byte[] _good;
        private DateTime _start;

        [TestInitialize]
        public override void Init()
        {
            base.Init();
            _directory = Directory.CreateDirectory(Path.Combine(
                Path.GetTempPath(),
                Path.GetRandomFileName())).FullName;
            _path = Path.Combine(_directory, DataFileName);
            _good = File.ReadAllBytes(Find(DataFileName));
            File.WriteAllBytes(_path, _good);
            _start = File.GetLastWriteTimeUtc(_path);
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
                base.Cleanup();
            }
        }

        /// <summary>
        /// The date read from a file's header is the one the engine reports
        /// once it has loaded that file.
        /// </summary>
        [TestMethod]
        [DataRow(DataFileName)]
        public void PublishedDate_Header_IsTheDateOfTheLoadedFile(string name)
        {
            var path = Find(name);
            using (var loggerFactory = new LoggerFactory())
            using (var engine = new DeviceDetectionHashEngineBuilder(loggerFactory)
                .SetPerformanceProfile(PerformanceProfiles.LowMemory)
                .SetAutoUpdate(false)
                .SetDataFileSystemWatcher(false)
                .SetDataUpdateOnStartup(false)
                .Build(path, false))
            {
                var read = Read(engine, path);

                Assert.AreEqual(
                    engine.DataFiles.Single().DataPublishedDateTime, read);
                Assert.AreEqual(DateTimeKind.Utc, read.Kind);
                Assert.AreNotEqual(default(DateTime), read);
            }
        }

        /// <summary>
        /// A file written later is loaded only when it was published later,
        /// whether the application asks for a check, the watcher sees the
        /// file, or a download brings it.
        /// </summary>
        [TestMethod]
        [DataRow("check", 1)]
        [DataRow("check", 0)]
        [DataRow("check", -1)]
        [DataRow("watcher", 1)]
        [DataRow("watcher", 0)]
        [DataRow("watcher", -1)]
        [DataRow("download", 1)]
        [DataRow("download", 0)]
        [DataRow("download", -1)]
        public void PublishedDate_NewFile_LoadedOnlyWhenLater(
            string route,
            int years)
        {
            var file = WithYears(years);
            var http = new Answers(route == "download" ? file : null);
            using (var loggerFactory = new LoggerFactory())
            using (var client = new HttpClient(http))
            {
                var service = new DataUpdateService(
                    loggerFactory.CreateLogger<DataUpdateService>(), client);
                var reports = new BlockingCollection<AutoUpdateStatus>();
                service.CheckForUpdateComplete +=
                    (sender, e) => reports.Add(e.Status);
                using (var engine = Build(
                    loggerFactory, service, route == "watcher"))
                {
                    if (route == "check")
                    {
                        // With an update URL, a check does not look at the
                        // file in place.
                        engine.DataFiles.Single()
                            .Configuration.DataUpdateUrl = null;
                    }
                    var refreshes = 0;
                    engine.RefreshCompleted +=
                        (sender, e) => Interlocked.Increment(ref refreshes);
                    var loaded =
                        engine.DataFiles.Single().DataPublishedDateTime;

                    if (route == "check")
                    {
                        WriteLater(file);
                    }
                    if (route == "watcher")
                    {
                        WriteInPlace(file);
                    }
                    else
                    {
                        service.CheckForUpdate(engine);
                    }

                    AssertReported(
                        reports,
                        years > 0 ?
                            AutoUpdateStatus.AUTO_UPDATE_SUCCESS :
                            AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED);
                    Assert.AreEqual(years > 0 ? 1 : 0, refreshes);
                    var now = engine.DataFiles.Single().DataPublishedDateTime;
                    Assert.AreEqual(
                        years > 0 ? loaded.Year + years : loaded.Year,
                        now.Year);
                    if (years > 0)
                    {
                        Assert.AreEqual(Read(engine, _path), now);
                    }
                    if (route == "download")
                    {
                        // Only a later download replaces the data file.
                        CollectionAssert.AreEqual(
                            Published(years > 0 ? file : _good),
                            Published(File.ReadAllBytes(_path)));
                    }
                }
            }
        }

        /// <summary>
        /// A file that is not a data file, is cut short, has no published
        /// date or an impossible one, or is missing gives no date but an
        /// error.
        /// </summary>
        [TestMethod]
        [DataRow("text")]
        [DataRow("empty")]
        [DataRow("short")]
        [DataRow("no date")]
        [DataRow("30 February")]
        [DataRow("missing")]
        public void PublishedDate_NotADataFile_Throws(string kind)
        {
            using (var loggerFactory = new LoggerFactory())
            using (var engine = Build(loggerFactory, null, false))
            {
                var path = Path.Combine(_directory, "other.dat");
                if (kind != "missing")
                {
                    File.WriteAllBytes(path, NotADataFile(kind));
                }

                Assert.ThrowsExactly<ApplicationException>(
                    () => Read(engine, path));
            }
        }

        /// <summary>
        /// The engine has no License Key and the update URL it has by
        /// default. A check loads a later file put in place, and reports one
        /// that is not later as not needed. It requests nothing, whether or
        /// not the watcher is on and the engine has a temporary copy.
        /// </summary>
        [TestMethod]
        [DataRow(1, true, true)]
        [DataRow(1, true, false)]
        [DataRow(1, false, true)]
        [DataRow(1, false, false)]
        [DataRow(0, true, true)]
        [DataRow(0, true, false)]
        [DataRow(0, false, true)]
        [DataRow(0, false, false)]
        public void PublishedDate_NoLicenseKey_ChecksTheFileInPlace(
            int years,
            bool watcher,
            bool copy)
        {
            var http = new Answers(null) { Fail = true };
            using (var loggerFactory = new LoggerFactory())
            using (var client = new HttpClient(http))
            {
                var service = new DataUpdateService(
                    loggerFactory.CreateLogger<DataUpdateService>(), client);
                using (var engine = BuildForCheck(
                    loggerFactory, service, watcher, copy, null, null))
                {
                    var year =
                        engine.DataFiles.Single().DataPublishedDateTime.Year;
                    WriteLater(WithYears(years));

                    var status = service.CheckForUpdate(engine);

                    Assert.AreEqual(
                        years > 0 ?
                            AutoUpdateStatus.AUTO_UPDATE_SUCCESS :
                            AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED,
                        status);
                    Assert.AreEqual(
                        year + years,
                        engine.DataFiles.Single().DataPublishedDateTime.Year);
                    Assert.IsFalse(http.Asked, "A download was asked for.");
                }
            }
        }

        /// <summary>
        /// An application's own URL is requested with no License Key, and the
        /// URL the engine has by default is requested with one. A later file
        /// in place is not loaded when the server has nothing newer.
        /// </summary>
        [TestMethod]
        [DataRow("https://update.invalid/data", null)]
        [DataRow(null, "not-used")]
        public void PublishedDate_OwnUrlOrLicenseKey_IsRequested(
            string url,
            string licenseKey)
        {
            var http = new Answers(null);
            using (var loggerFactory = new LoggerFactory())
            using (var client = new HttpClient(http))
            {
                var service = new DataUpdateService(
                    loggerFactory.CreateLogger<DataUpdateService>(), client);
                using (var engine = BuildForCheck(
                    loggerFactory, service, false, true, url, licenseKey))
                {
                    var loaded =
                        engine.DataFiles.Single().DataPublishedDateTime;
                    WriteLater(WithYears(1));

                    var status = service.CheckForUpdate(engine);

                    Assert.IsTrue(http.Asked, "No download was asked for.");
                    Assert.AreEqual(
                        AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED, status);
                    Assert.AreEqual(
                        loaded,
                        engine.DataFiles.Single().DataPublishedDateTime);
                }
            }
        }

        /// <summary>
        /// The date is read from a file whose path has a letter outside
        /// ASCII, which the Windows ANSI code pages of western Europe hold.
        /// </summary>
        [TestMethod]
        public void PublishedDate_NonAsciiPath_IsRead()
        {
            var path = Path.Combine(
                Directory.CreateDirectory(
                    Path.Combine(_directory, "Donn\u00e9es")).FullName,
                DataFileName);
            File.WriteAllBytes(path, WithYears(1));

            var read = DeviceDetectionHashEngine.ReadPublishedDate(path);

            Assert.AreEqual(
                DeviceDetectionHashEngine.ReadPublishedDate(_path).Year + 1, read.Year);
        }

        /// <summary>
        /// A native library from an earlier release, which has no function
        /// that reads the date, gives an error that says so.
        /// </summary>
        [TestMethod]
        public void PublishedDate_NativeFunctionMissing_SaysWhatToDeploy()
        {
            var missing = new EntryPointNotFoundException("No such function.");

            var thrown = Assert.ThrowsExactly<InvalidOperationException>(
                () => DeviceDetectionHashEngine.ReadPublishedDate(_path, path => throw missing));

            Assert.AreSame(missing, thrown.InnerException);
            StringAssert.Contains(thrown.Message, "same package version");
        }

        /// <summary>
        /// A new file whose header cannot be read is not loaded. The check
        /// fails, the engine keeps its data, a download leaves the data file
        /// as it was, and a watched file stays in place. A file published
        /// later is loaded after it.
        /// </summary>
        [TestMethod]
        [DataRow("check", "text")]
        [DataRow("check", "empty")]
        [DataRow("check", "short")]
        [DataRow("check", "no date")]
        [DataRow("check", "30 February")]
        [DataRow("watcher", "text")]
        [DataRow("watcher", "empty")]
        [DataRow("watcher", "short")]
        [DataRow("watcher", "no date")]
        [DataRow("watcher", "30 February")]
        [DataRow("download", "text")]
        [DataRow("download", "empty")]
        [DataRow("download", "short")]
        [DataRow("download", "no date")]
        [DataRow("download", "30 February")]
        public void PublishedDate_HeaderUnreadable_KeepsTheLoadedData(
            string route,
            string kind)
        {
            var broken = NotADataFile(kind);
            var http = new Answers(route == "download" ? broken : null);
            using (var loggerFactory = new LoggerFactory())
            using (var client = new HttpClient(http))
            {
                var service = new DataUpdateService(
                    loggerFactory.CreateLogger<DataUpdateService>(), client);
                var reports = new BlockingCollection<AutoUpdateStatus>();
                service.CheckForUpdateComplete +=
                    (sender, e) => reports.Add(e.Status);
                using (var engine = Build(
                    loggerFactory, service, route == "watcher"))
                {
                    if (route == "check")
                    {
                        // With an update URL, a check does not look at the
                        // file in place.
                        engine.DataFiles.Single()
                            .Configuration.DataUpdateUrl = null;
                    }
                    var refreshes = 0;
                    engine.RefreshCompleted +=
                        (sender, e) => Interlocked.Increment(ref refreshes);
                    var loaded =
                        engine.DataFiles.Single().DataPublishedDateTime;

                    if (route != "download")
                    {
                        MoveIn(broken, 1);
                    }
                    if (route != "watcher")
                    {
                        var thrown = Assert.ThrowsExactly<DataUpdateException>(
                            () => service.CheckForUpdate(engine));
                        Assert.AreEqual(
                            AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR,
                            thrown.Status);
                        Assert.IsInstanceOfType<ApplicationException>(
                            thrown.InnerException);
                    }

                    AssertReported(
                        reports, AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR);
                    Assert.AreEqual(0, refreshes);
                    Assert.AreEqual(
                        loaded,
                        engine.DataFiles.Single().DataPublishedDateTime);
                    Assert.IsTrue(
                        (route == "download" ? _good : broken)
                            .SequenceEqual(File.ReadAllBytes(_path)),
                        "The data file is not the one expected.");

                    var later = WithYears(1);
                    if (route == "download")
                    {
                        http.File = later;
                    }
                    else
                    {
                        MoveIn(later, 2);
                    }
                    if (route != "watcher")
                    {
                        service.CheckForUpdate(engine);
                    }
                    AssertReported(
                        reports, AutoUpdateStatus.AUTO_UPDATE_SUCCESS);
                    Assert.AreEqual(1, refreshes);
                    Assert.AreEqual(
                        loaded.Year + 1,
                        engine.DataFiles.Single().DataPublishedDateTime.Year);
                    Assert.IsTrue(
                        reports.All(IsExtra), "A check was reported twice.");
                }
            }
        }

        /// <summary>
        /// The update on start-up compares the header of the downloaded file
        /// with that of the data file on disk. The engine loads the download
        /// when it is later or there is nothing to compare it with, and the
        /// file on disk otherwise.
        /// </summary>
        [TestMethod]
        [DataRow("good", "1", AutoUpdateStatus.AUTO_UPDATE_SUCCESS)]
        [DataRow("good", "0", AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED)]
        [DataRow("good", "-1", AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED)]
        [DataRow("good", "text", AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR)]
        [DataRow("good", "empty", AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR)]
        [DataRow("good", "short", AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR)]
        [DataRow("good", "no date", AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR)]
        [DataRow("good", "30 February",
            AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR)]
        [DataRow("good", "server error",
            AutoUpdateStatus.AUTO_UPDATE_HTTPS_ERR)]
        [DataRow("missing", "-1", AutoUpdateStatus.AUTO_UPDATE_SUCCESS)]
        [DataRow("text", "-1", AutoUpdateStatus.AUTO_UPDATE_SUCCESS)]
        [DataRow("30 February", "-1", AutoUpdateStatus.AUTO_UPDATE_SUCCESS)]
        public void PublishedDate_StartUp_LoadsTheLaterFile(
            string local,
            string download,
            AutoUpdateStatus expected)
        {
            PutLocal(local);
            var years = int.TryParse(download, out var moved) ? moved : 0;
            var served = download == years.ToString() ?
                WithYears(years) : NotADataFile(download);
            var goodYear = BitConverter.ToInt16(_good, PublishedOffset);
            using (var loggerFactory = new LoggerFactory())
            using (var client = new HttpClient(new Answers(served)
            {
                Fail = download == "server error"
            }))
            {
                var service = new DataUpdateService(
                    loggerFactory.CreateLogger<DataUpdateService>(), client);
                var reports = new ConcurrentQueue<AutoUpdateStatus>();
                service.CheckForUpdateComplete +=
                    (sender, e) => reports.Enqueue(e.Status);
                using (var engine = Build(loggerFactory, service, false, true))
                {
                    var used = expected == AutoUpdateStatus.AUTO_UPDATE_SUCCESS;
                    Assert.AreEqual(expected, reports.Single());
                    Assert.AreEqual(
                        used ? goodYear + years : goodYear,
                        engine.DataFiles.Single().DataPublishedDateTime.Year);
                    Assert.IsTrue(
                        (used ? served : _good)
                            .SequenceEqual(File.ReadAllBytes(_path)),
                        "The data file is not the one expected.");
                }
            }
        }

        /// <summary>
        /// The request on start-up names the date in the header of the data
        /// file on disk, or no date when that cannot be read. The file's
        /// write time is later than the date of the download, and the server
        /// has nothing newer for a request that names a later date than the
        /// download's.
        /// </summary>
        [TestMethod]
        [DataRow("good", 1)]
        [DataRow("text", -1)]
        [DataRow("missing", -1)]
        public void PublishedDate_StartUp_AsksSinceTheFileOnDisk(
            string local,
            int years)
        {
            PutLocal(local);
            var year = BitConverter.ToInt16(_good, PublishedOffset);
            if (local != "missing")
            {
                File.SetLastWriteTimeUtc(_path, new DateTime(
                    year + 2, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            }
            var served = WithYears(years);
            var http = new Answers(served)
            {
                Published = new DateTime(
                    year + years,
                    _good[PublishedOffset + 2],
                    _good[PublishedOffset + 3],
                    0, 0, 0, DateTimeKind.Utc),
            };
            using (var loggerFactory = new LoggerFactory())
            using (var client = new HttpClient(http))
            {
                var service = new DataUpdateService(
                    loggerFactory.CreateLogger<DataUpdateService>(), client);
                using (var engine = Build(loggerFactory, service, false, true))
                {
                    Assert.AreEqual(
                        local == "good" ?
                            http.Published.Value.AddYears(-years) :
                            (DateTime?)null,
                        http.Since?.UtcDateTime);
                    Assert.AreEqual(
                        year + years,
                        engine.DataFiles.Single().DataPublishedDateTime.Year);
                    Assert.IsTrue(
                        served.SequenceEqual(File.ReadAllBytes(_path)),
                        "The download was not saved.");
                }
            }
        }

        /// <summary>
        /// With no data file on disk, a download whose header cannot be read
        /// fails the start-up, and no file is saved.
        /// </summary>
        [TestMethod]
        [DataRow("text")]
        [DataRow("empty")]
        [DataRow("short")]
        [DataRow("30 February")]
        public void PublishedDate_StartUp_NothingToLoadFails(string download)
        {
            PutLocal("missing");
            using (var loggerFactory = new LoggerFactory())
            using (var client = new HttpClient(
                new Answers(NotADataFile(download))))
            {
                var service = new DataUpdateService(
                    loggerFactory.CreateLogger<DataUpdateService>(), client);

                var thrown = Assert.ThrowsExactly<DataUpdateException>(
                    () => Build(loggerFactory, service, false, true));

                Assert.AreEqual(
                    AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR, thrown.Status);
                Assert.IsEmpty(Directory.GetFiles(
                    _directory, "*", SearchOption.AllDirectories));
            }
        }

        /// <summary>
        /// When neither header can be read, or the server answers with an
        /// error and the header of the file on disk cannot be read, the
        /// start-up fails with the error of loading the file on disk, which
        /// is left as it was.
        /// </summary>
        [TestMethod]
        [DataRow(false, AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR)]
        [DataRow(true, AutoUpdateStatus.AUTO_UPDATE_HTTPS_ERR)]
        public void PublishedDate_StartUp_NeitherReadableFails(
            bool serverError,
            AutoUpdateStatus expected)
        {
            PutLocal("text");
            using (var loggerFactory = new LoggerFactory())
            using (var client = new HttpClient(
                new Answers(NotADataFile("30 February"))
                {
                    Fail = serverError
                }))
            {
                var service = new DataUpdateService(
                    loggerFactory.CreateLogger<DataUpdateService>(), client);
                var reports = new ConcurrentQueue<AutoUpdateStatus>();
                service.CheckForUpdateComplete +=
                    (sender, e) => reports.Enqueue(e.Status);

                var thrown = Assert.Throws<Exception>(
                    () => Build(loggerFactory, service, false, true));

                Assert.IsNotInstanceOfType<DataUpdateException>(thrown);
                Assert.AreEqual(expected, reports.Single());
                Assert.IsTrue(NotADataFile("text")
                    .SequenceEqual(File.ReadAllBytes(_path)));
            }
        }

        /// <summary>
        /// Reading the date leaves no file open, whether or not the file is
        /// a data file. A file left open would stop the reads at the most a
        /// process may have open, be listed by Linux, and stop Windows
        /// opening the file for this process alone.
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void PublishedDate_ManyReads_LeaveNoFileOpen(bool dataFile)
        {
            using (var loggerFactory = new LoggerFactory())
            using (var engine = Build(loggerFactory, null, false))
            {
                var expected = engine.DataFiles.Single().DataPublishedDateTime;
                var path = Path.Combine(_directory, "read.dat");
                File.WriteAllBytes(
                    path, dataFile ? _good : NotADataFile("no date"));

                for (var i = 0; i < ManyReads; i++)
                {
                    if (dataFile)
                    {
                        Assert.AreEqual(expected, Read(engine, path));
                    }
                    else
                    {
                        var thrown = Assert.ThrowsExactly<ApplicationException>(
                            () => Read(engine, path));
                        Assert.DoesNotContain(
                            "too many", thrown.Message.ToLowerInvariant());
                    }
                }

#if !NETFRAMEWORK
                if (Directory.Exists("/proc/self/fd"))
                {
                    Assert.AreEqual(0, Directory.GetFiles("/proc/self/fd")
                        .Count(f => new FileInfo(f).LinkTarget == path));
                }
#endif
                using (new FileStream(
                    path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                }
            }
        }

        // Takes reports until one has the status. A system can raise more
        // than one event for a write, and the reports of the others are
        // passed over.
        private static void AssertReported(
            BlockingCollection<AutoUpdateStatus> reports,
            AutoUpdateStatus expected)
        {
            AutoUpdateStatus status;
            do
            {
                Assert.IsTrue(
                    reports.TryTake(out status, Wait),
                    $"The check was not reported as {expected}.");
            }
            while (status != expected && IsExtra(status));
            Assert.AreEqual(expected, status);
        }

        private static bool IsExtra(AutoUpdateStatus status) =>
            status == AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED ||
            status == AutoUpdateStatus.AUTO_UPDATE_IN_PROGRESS;

        private static string Find(string name) =>
            TestHelpers.Utils.GetFilePath(name).FullName;

        private static DateTime Read(DeviceDetectionHashEngine engine, string path) =>
            ((IDataFilePublishedDateEngine)engine).GetDataFilePublishedDate(
                engine.DataFiles.Single().Identifier, path);

        // Puts the kind of file given where the engine reads its data.
        private void PutLocal(string kind)
        {
            if (kind == "missing")
            {
                File.Delete(_path);
            }
            else if (kind != "good")
            {
                File.WriteAllBytes(_path, NotADataFile(kind));
            }
        }

        // An engine on a temporary copy of the data file, so that a new file
        // can be put in its place.
        private DeviceDetectionHashEngine Build(
            ILoggerFactory loggerFactory,
            IDataUpdateService service,
            bool watch,
            bool startUp = false)
        {
            var temp = Directory.CreateDirectory(
                Path.Combine(_directory, "temp")).FullName;
            return new DeviceDetectionHashEngineBuilder(loggerFactory, service)
                .SetPerformanceProfile(PerformanceProfiles.LowMemory)
                .SetTempDirPath(temp)
                .SetDataFileSystemWatcher(watch)
                .SetDataUpdateOnStartup(startUp)
                // The watcher needs automatic updates. The timer is left for
                // a day, so it never makes a check here.
                .SetAutoUpdate(watch)
                .SetUpdatePollingInterval(TimeSpan.FromDays(1))
                .SetUpdateRandomisationMax(TimeSpan.Zero)
                .SetDataUpdateLicenseKey("not-used")
                .SetDataUpdateUrl("https://update.invalid/data")
                .SetDataUpdateVerifyMd5(false)
                .SetDataUpdateDecompress(false)
                .Build(_path, true);
        }

        // An engine that only the application's own checks update, as one with
        // no License Key has to be.
        // The profile leaves the data file closed once it is loaded.
        private DeviceDetectionHashEngine BuildForCheck(
            ILoggerFactory loggerFactory,
            IDataUpdateService service,
            bool watcher,
            bool copy,
            string url,
            string licenseKey)
        {
            var builder = new DeviceDetectionHashEngineBuilder(
                    loggerFactory, service)
                .SetPerformanceProfile(PerformanceProfiles.MaxPerformance)
                .SetTempDirPath(Directory.CreateDirectory(
                    Path.Combine(_directory, "temp")).FullName)
                .SetAutoUpdate(false)
                .SetDataFileSystemWatcher(watcher)
                .SetDataUpdateOnStartup(false);
            if (url != null)
            {
                builder.SetDataUpdateUrl(url);
            }
            if (licenseKey != null)
            {
                builder.SetDataUpdateLicenseKey(licenseKey);
            }
            return builder.Build(_path, copy);
        }

        // The data file with its published year moved.
        private byte[] WithYears(int years)
        {
            var file = (byte[])_good.Clone();
            var year = BitConverter.ToInt16(file, PublishedOffset);
            BitConverter.GetBytes((short)(year + years))
                .CopyTo(file, PublishedOffset);
            return file;
        }

        private static byte[] Published(byte[] file) =>
            file.Skip(PublishedOffset).Take(PublishedLength).ToArray();

        private byte[] NotADataFile(string kind)
        {
            switch (kind)
            {
                case "text":
                    return Enumerable.Repeat((byte)'a', 4096).ToArray();
                case "empty":
                    return new byte[0];
                case "short":
                    return _good.Take(PublishedOffset + 1).ToArray();
                default:
                    // The whole file but for its published date, so only the
                    // date is wrong.
                    var file = (byte[])_good.Clone();
                    Array.Clear(file, PublishedOffset, PublishedLength);
                    if (kind == "30 February")
                    {
                        BitConverter.GetBytes((short)2027)
                            .CopyTo(file, PublishedOffset);
                        file[PublishedOffset + 2] = 2;
                        file[PublishedOffset + 3] = 30;
                    }
                    return file;
            }
        }

        // Puts a new file in place of the data file in one step, with a
        // later write time than the file it replaces and the engine's copy.
        private void WriteLater(byte[] file)
        {
            var next = Path.Combine(_directory, "next.tmp");
            File.WriteAllBytes(next, file);
            File.SetLastWriteTimeUtc(next, DateTime.UtcNow.AddMinutes(1));
            File.Delete(_path);
            File.Move(next, _path);
        }

        // Moves a new file in from a folder that is not watched, so the
        // watcher sees one change. The write time is set, so each new file is
        // later than the one before it whatever the clock says.
        private void MoveIn(byte[] file, int minutes)
        {
            var next = Path.Combine(Directory.CreateDirectory(
                Path.Combine(_directory, "next")).FullName, DataFileName);
            File.WriteAllBytes(next, file);
            File.SetLastWriteTimeUtc(next, _start.AddMinutes(minutes));
            File.Delete(_path);
            File.Move(next, _path);
        }

        // Writes the start of a new file over the data file with one write, so
        // the watcher never sees part of a file.
        private void WriteInPlace(byte[] file)
        {
            using (var stream = new FileStream(
                _path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
            {
                stream.Write(file, 0, PublishedOffset + PublishedLength);
            }
        }

        // Answers a request for an update with the file, or as not modified
        // when there is none.
        private sealed class Answers : HttpMessageHandler
        {
            public byte[] File { get; set; }

            // Answers with a server error instead.
            public bool Fail { get; set; }

            // The date of the file. When set, a request for a file modified
            // since that date or a later one is answered as not modified.
            public DateTime? Published { get; set; }

            // The date the last request named, or null for none.
            public DateTimeOffset? Since { get; private set; }

            public bool Asked { get; private set; }

            public Answers(byte[] file)
            {
                File = file;
            }

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                Asked = true;
                Since = request.Headers.IfModifiedSince;
                return Task.FromResult(Fail ?
                    new HttpResponseMessage(
                        HttpStatusCode.InternalServerError) :
                    File == null || Since >= Published ?
                    new HttpResponseMessage(HttpStatusCode.NotModified) :
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(File),
                    });
            }
        }
    }
}
