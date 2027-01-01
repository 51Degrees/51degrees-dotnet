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

using FiftyOne.Common.TestHelpers;
using FiftyOne.Common.Wrappers.IO;
using FiftyOne.Pipeline.Engines.Configuration;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.Exceptions;
using FiftyOne.Pipeline.Engines.FlowElements;
using FiftyOne.Pipeline.Engines.Services;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;

namespace FiftyOne.Pipeline.Engines.Tests.Services;

/// <summary>
/// A watched, polled, or downloaded file is loaded only when the published
/// date in its header is later than that of the data the engine has
/// loaded. Otherwise the check is reported as not needed, whatever the
/// file's modification time says.
/// </summary>
[TestClass]
public class DataUpdateServicePublishedDateTests
{
    /// <summary>
    /// How long a test waits for the service to report a check.
    /// </summary>
    private const int CheckTimeoutMilliseconds = 30000;

    /// <summary>
    /// How long a watcher test waits after the first report for any
    /// further events the watcher raises for the same write.
    /// </summary>
    private const int WatcherSettleMilliseconds = 1000;

    /// <summary>
    /// The MD5 hash of Resources/file.gz, which the download tests serve.
    /// </summary>
    private const string DownloadMd5 = "08527dcbdd437e7fa6c084423d06dba6";

    private static readonly DateTime LoadedPublished =
        new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc);

    private TestLogger<DataUpdateService> _logger;
    private Mock<MockHttpMessageHandler> _httpHandler;
    private HttpClient _httpClient;
    private Mock<Func<TimerCallback, object, TimeSpan, Timer>> _timerFactory;
    private Mock<IFileWrapper> _fileWrapper;
    private Mock<IFileSystem> _fileSystem;
    private string _folder;
    private readonly List<AspectEngineDataFile> _files =
        new List<AspectEngineDataFile>();
    private readonly List<DataUpdateCompleteArgs> _reports =
        new List<DataUpdateCompleteArgs>();
    /// <summary>
    /// The errors a test expects in the log, which only a watched file that
    /// cannot be used gives.
    /// </summary>
    private int _errors;
    /// <summary>
    /// The warnings a test expects in the log, which only a start-up that
    /// falls back to the data file on disk gives.
    /// </summary>
    private int _warnings;
    private readonly ManualResetEventSlim _reported =
        new ManualResetEventSlim(false);
    /// <summary>
    /// Set once a test has written the first part of a file that is written
    /// in two parts.
    /// </summary>
    private readonly ManualResetEventSlim _firstPartWritten =
        new ManualResetEventSlim(false);

    [TestInitialize]
    public void Init()
    {
        _logger = new TestLogger<DataUpdateService>();
        _httpHandler = new Mock<MockHttpMessageHandler> { CallBase = true };
        _httpClient = new HttpClient(_httpHandler.Object);
        _timerFactory = new Mock<Func<TimerCallback, object, TimeSpan, Timer>>();
        _fileWrapper = new Mock<IFileWrapper>();
        _fileSystem = new Mock<IFileSystem>();
        _fileSystem.Setup(f => f.File).Returns(_fileWrapper.Object);
        _folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(_folder);
    }

    [TestCleanup]
    public void Cleanup()
    {
        // Disposing a data file stops its watcher.
        foreach (var file in _files)
        {
            file.Dispose();
        }
        _httpClient.Dispose();
        _reported.Dispose();
        _firstPartWritten.Dispose();
        try
        {
            Directory.Delete(_folder, true);
        }
        catch (IOException)
        {
            // A watcher can still hold the folder for a moment.
        }
        _logger.AssertMaxErrors(_errors);
        _logger.AssertMaxWarnings(_warnings);
    }

    /// <summary>
    /// The days the new file's header is published after the loaded data.
    /// One is later and is loaded. Zero is the same and minus one is
    /// earlier, and neither is loaded.
    /// </summary>
    private static bool IsLater(int days) => days > 0;

    [TestMethod]
    [DataRow(1)]
    [DataRow(0)]
    [DataRow(-1)]
    public void DataUpdateService_PublishedDate_WatchedFile(int days)
    {
        string dataFilePath = Path.Combine(_folder, "data.dat");
        File.WriteAllText(dataFilePath, "loaded");
        var engine = CreateEngine(days);
        var file = CreateDataFile(engine, new DataFileConfiguration
        {
            FileSystemWatcherEnabled = true,
            DataFilePath = dataFilePath
        });
        var service = CreateService(new RealFileSystem());

        service.RegisterDataFile(file);
        // Written now, so its modification time is newer than the data
        // the engine loaded.
        File.WriteAllText(dataFilePath, "new");
        WaitForReports(IsLater(days) ?
            AutoUpdateStatus.AUTO_UPDATE_SUCCESS :
            AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED);

        AssertOutcome(engine, file, IsLater(days));
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(0)]
    [DataRow(-1)]
    public void DataUpdateService_PublishedDate_PolledFile(int days)
    {
        string dataFilePath = Path.Combine(_folder, "data.dat");
        string tempFilePath = Path.Combine(_folder, "temp.dat");
        var engine = CreateEngine(days);
        var file = CreateDataFile(engine, new DataFileConfiguration
        {
            FileSystemWatcherEnabled = false,
            DataFilePath = dataFilePath
        });
        file.TempDataFilePath = tempFilePath;
        // The data file was modified after the copy the engine uses.
        _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(dataFilePath))
            .Returns(LoadedPublished.AddDays(2));
        _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(tempFilePath))
            .Returns(LoadedPublished.AddDays(1));
        var service = CreateService(_fileSystem.Object);

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(
            IsLater(days) ?
                AutoUpdateStatus.AUTO_UPDATE_SUCCESS :
                AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED,
            status);
        AssertOutcome(engine, file, IsLater(days));
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(0)]
    [DataRow(-1)]
    public void DataUpdateService_PublishedDate_DownloadedFile(int days)
    {
        var engine = CreateEngine(days);
        var file = CreateDownloadedFile(engine);
        string dataFilePath = file.DataFilePath;
        var service = CreateService(new RealFileSystem());

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(
            IsLater(days) ?
                AutoUpdateStatus.AUTO_UPDATE_SUCCESS :
                AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED,
            status);
        // The date is read from the download before it is copied over
        // the data file.
        engine.As<IDataFilePublishedDateEngine>().Verify(r =>
            r.GetDataFilePublishedDate(
                It.IsAny<string>(),
                It.Is<string>(p => p != dataFilePath)),
            Times.Once());
        AssertOutcome(engine, file, IsLater(days));
        Assert.AreEqual(
            IsLater(days) == false,
            File.ReadAllText(dataFilePath) == "loaded",
            "The data file is replaced only by newer data.");
    }

    /// <summary>
    /// An engine whose loaded data has no published date has nothing to
    /// compare, so every new file whose header can be read is loaded.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_NothingLoaded()
    {
        string dataFilePath = Path.Combine(_folder, "data.dat");
        string tempFilePath = Path.Combine(_folder, "temp.dat");
        var engine = CreateEngine(-1);
        var file = CreateDataFile(engine, new DataFileConfiguration
        {
            FileSystemWatcherEnabled = false,
            DataFilePath = dataFilePath
        });
        file.DataPublishedDateTime = default;
        file.TempDataFilePath = tempFilePath;
        _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(dataFilePath))
            .Returns(LoadedPublished.AddDays(2));
        _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(tempFilePath))
            .Returns(LoadedPublished.AddDays(1));
        var service = CreateService(_fileSystem.Object);

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_SUCCESS, status);
        engine.Verify(e => e.RefreshData(file.Identifier), Times.Once());
        engine.As<IDataFilePublishedDateEngine>().Verify(r =>
            r.GetDataFilePublishedDate(file.Identifier, dataFilePath),
            Times.Once());
    }

    /// <summary>
    /// A file whose header cannot be read is not loaded, and the check
    /// passes the error to its caller, whether or not the loaded data has a
    /// date to compare with.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void DataUpdateService_PublishedDate_HeaderUnreadable(
        bool loadedHasDate)
    {
        var failures = new List<Exception>();
        var engine = CreateUnreadableEngine(failures);
        var file = CreatePolledFile(engine);
        if (loadedHasDate == false)
        {
            file.DataPublishedDateTime = default;
        }
        var service = CreateService(_fileSystem.Object);

        var thrown = Assert.ThrowsExactly<DataUpdateException>(() =>
            service.CheckForUpdate(engine.Object));

        Assert.AreEqual(
            AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR, thrown.Status);
        // Tried as often as a refresh is, and only the last is reported.
        Assert.HasCount(10, failures);
        Assert.AreSame(failures.Last(), thrown.InnerException);
        Assert.AreEqual(
            "An error occurred when reading the header of a new data file " +
            $"for engine '{engine.Object.GetType().Name}' after 10 tries.",
            thrown.Message);
        Assert.AreEqual(
            AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR,
            _reports.Single().Status);
        engine.Verify(
            e => e.RefreshData(It.IsAny<string>()),
            Times.Never());
    }

    /// <summary>
    /// A watched file whose header cannot be read is not loaded and stays in
    /// place, and the failure is reported and logged once.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_WatchedHeaderUnreadable()
    {
        _errors = 1;
        string dataFilePath = Path.Combine(_folder, "data.dat");
        string next = Path.Combine(_folder, "next");
        Directory.CreateDirectory(next);
        next = Path.Combine(next, "data.dat");
        File.WriteAllText(dataFilePath, "loaded");
        File.WriteAllText(next, "broken");
        var engine = CreateUnreadableEngine(new List<Exception>());
        var file = CreateDataFile(engine, new DataFileConfiguration
        {
            FileSystemWatcherEnabled = true,
            DataFilePath = dataFilePath
        });
        var service = CreateService(new RealFileSystem());

        service.RegisterDataFile(file);
        // Moved in from another folder, so the watcher sees one change.
        File.Delete(dataFilePath);
        File.Move(next, dataFilePath);
        WaitForReports(AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR);

        // Any other event of the same change finds nothing more to do.
        lock (_reports)
        {
            Assert.AreEqual(1, _reports.Count(r =>
                r.Status == AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR));
            Assert.IsTrue(_reports.All(r =>
                r.Status == AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR ||
                r.Status == AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED ||
                r.Status == AutoUpdateStatus.AUTO_UPDATE_IN_PROGRESS));
        }
        engine.Verify(
            e => e.RefreshData(It.IsAny<string>()),
            Times.Never());
        Assert.AreEqual("broken", File.ReadAllText(dataFilePath));
        Assert.HasCount(1, _logger.ErrorEntries);
    }

    /// <summary>
    /// A watched file is written in two parts, and the first is shorter than
    /// the header. The second is written once the first try has failed, so a
    /// later try reads the header, the file is loaded, and no failure is
    /// reported.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_WatchedInTwoParts()
    {
        var file = CreateWatchedInParts(
            1,
            path => File.AppendAllText(path, "whole"),
            out var engine);
        var service = CreateService(new RealFileSystem());

        service.RegisterDataFile(file);
        File.WriteAllText(file.DataFilePath, "part ");
        _firstPartWritten.Set();
        WaitForReports(AutoUpdateStatus.AUTO_UPDATE_SUCCESS);

        engine.Verify(e => e.RefreshData(file.Identifier), Times.Once());
        lock (_reports)
        {
            Assert.IsTrue(_reports.All(r =>
                r.Status == AutoUpdateStatus.AUTO_UPDATE_SUCCESS ||
                r.Status == AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED));
            Assert.AreEqual(1, _reports.Count(r =>
                r.Status == AutoUpdateStatus.AUTO_UPDATE_SUCCESS));
        }
    }

    /// <summary>
    /// A watched file is completed during the last try, so the check fails.
    /// The file is checked again and loaded, also when the copy ends by
    /// giving it a write time earlier than the one the check began with.
    /// </summary>
    [TestMethod]
    [DataRow(1)]
    [DataRow(-1)]
    public void DataUpdateService_PublishedDate_ChangedDuringFailedCheck(
        int minutes)
    {
        _errors = 1;
        var file = CreateWatchedInParts(
            10,
            path =>
            {
                var written = File.GetLastWriteTimeUtc(path);
                File.AppendAllText(path, "whole");
                File.SetLastWriteTimeUtc(path, written.AddMinutes(minutes));
            },
            out var engine);
        var service = CreateService(new RealFileSystem());

        service.RegisterDataFile(file);
        File.WriteAllText(file.DataFilePath, "part ");
        _firstPartWritten.Set();
        WaitForReports(AutoUpdateStatus.AUTO_UPDATE_SUCCESS);

        engine.Verify(e => e.RefreshData(file.Identifier), Times.Once());
        lock (_reports)
        {
            Assert.AreEqual(1, _reports.Count(r =>
                r.Status == AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR));
            Assert.AreEqual(1, _reports.Count(r =>
                r.Status == AutoUpdateStatus.AUTO_UPDATE_SUCCESS));
        }
    }

    /// <summary>
    /// A file that cannot be opened is not one whose header cannot be read,
    /// so a programmatic check gives the error of a refresh that failed.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_CannotBeOpened()
    {
        var failures = new List<Exception>();
        var engine = CreateUnreadableEngine(failures);
        var file = CreatePolledFile(engine);
        _fileWrapper.Setup(w => w.OpenRead(file.DataFilePath))
            .Throws(new IOException("In use."));
        var service = CreateService(_fileSystem.Object);

        var thrown = Assert.ThrowsExactly<DataUpdateException>(() =>
            service.CheckForUpdate(engine.Object));

        Assert.AreEqual(
            AutoUpdateStatus.AUTO_UPDATE_REFRESH_FAILED, thrown.Status);
        Assert.AreSame(failures.Last(), thrown.InnerException);
        Assert.AreEqual(
            AutoUpdateStatus.AUTO_UPDATE_REFRESH_FAILED,
            _reports.Single().Status);
        engine.Verify(
            e => e.RefreshData(It.IsAny<string>()),
            Times.Never());
    }

    /// <summary>
    /// A watched file that cannot be opened, because it is in use or because
    /// the process has no permission to read it, is waited for, and then
    /// reported as timed out. The test sets the time.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void DataUpdateService_PublishedDate_WatchedCannotBeOpened(
        bool inUse)
    {
        string dataFilePath = Path.Combine(_folder, "data.dat");
        File.WriteAllText(dataFilePath, "loaded");
        var engine = CreateEngine(1);
        var file = CreateDataFile(engine, new DataFileConfiguration
        {
            FileSystemWatcherEnabled = true,
            DataFilePath = dataFilePath
        });
        var now = LoadedPublished;
        _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(dataFilePath))
            .Returns(LoadedPublished.AddDays(2));
        _fileWrapper.Setup(w => w.OpenRead(dataFilePath))
            .Callback(() => now = now.AddMinutes(6))
            .Throws(inUse ?
                new IOException("In use.") :
                (Exception)new UnauthorizedAccessException("No permission."));
        var service = CreateService(_fileSystem.Object);
        service.UtcNow = () => now;

        service.RegisterDataFile(file);
        File.WriteAllText(dataFilePath, "new");
        WaitForReports(AutoUpdateStatus.AUTO_UPDATE_TIMEOUT);

        lock (_reports)
        {
            Assert.AreEqual(1, _reports.Count(r =>
                r.Status == AutoUpdateStatus.AUTO_UPDATE_TIMEOUT));
        }
        engine.As<IDataFilePublishedDateEngine>().Verify(r =>
            r.GetDataFilePublishedDate(It.IsAny<string>(), It.IsAny<string>()),
            Times.Never());
        engine.Verify(
            e => e.RefreshData(It.IsAny<string>()),
            Times.Never());
    }

    /// <summary>
    /// A watched file that the process may not read at first is loaded once
    /// it may, though its write time stays the same.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_WatchedReadableLater()
    {
        string dataFilePath = Path.Combine(_folder, "data.dat");
        File.WriteAllText(dataFilePath, "loaded");
        var engine = CreateEngine(1);
        var file = CreateDataFile(engine, new DataFileConfiguration
        {
            FileSystemWatcherEnabled = true,
            DataFilePath = dataFilePath
        });
        var opens = 0;
        _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(dataFilePath))
            .Returns(LoadedPublished.AddDays(2));
        _fileWrapper.Setup(w => w.OpenRead(dataFilePath))
            .Returns(() => ++opens < 3 ?
                throw new UnauthorizedAccessException("No permission.") :
                new MemoryStream());
        var service = CreateService(_fileSystem.Object);

        service.RegisterDataFile(file);
        File.WriteAllText(dataFilePath, "new");
        WaitForReports(AutoUpdateStatus.AUTO_UPDATE_SUCCESS);

        AssertOutcome(engine, file, true);
    }

    /// <summary>
    /// A watched data file whose header can be read once the file holds
    /// both its parts. The second part is written by the try given, which
    /// still fails, so the test and not a clock decides when. Writing the
    /// first part empties the file before it fills it, and the watcher can
    /// report that at once, so no try counts until the part is written.
    /// </summary>
    private AspectEngineDataFile CreateWatchedInParts(
        int completedByTry,
        Action<string> complete,
        out Mock<IOnPremiseAspectEngine> engine)
    {
        string dataFilePath = Path.Combine(_folder, "data.dat");
        File.WriteAllText(dataFilePath, "loaded");
        engine = CreateEngine(1);
        var tries = 0;
        engine.As<IDataFilePublishedDateEngine>()
            .Setup(r => r.GetDataFilePublishedDate(
                It.IsAny<string>(),
                It.IsAny<string>()))
            .Returns((string identifier, string path) =>
            {
                _firstPartWritten.Wait(CheckTimeoutMilliseconds);
                if (File.ReadAllText(path) == "part whole")
                {
                    return LoadedPublished.AddDays(1);
                }
                if (++tries == completedByTry)
                {
                    complete(path);
                }
                throw new IOException("The file is shorter than its header.");
            });
        return CreateDataFile(engine, new DataFileConfiguration
        {
            FileSystemWatcherEnabled = true,
            DataFilePath = dataFilePath
        });
    }

    /// <summary>
    /// A file of a kind that has no published date is loaded.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_HeaderWithoutDate()
    {
        var engine = new Mock<IOnPremiseAspectEngine>();
        engine.As<IDataFilePublishedDateEngine>()
            .Setup(r => r.GetDataFilePublishedDate(
                It.IsAny<string>(),
                It.IsAny<string>()))
            .Returns(default(DateTime));
        var file = CreatePolledFile(engine);
        var service = CreateService(_fileSystem.Object);

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_SUCCESS, status);
        AssertOutcome(engine, file, true);
    }

    /// <summary>
    /// Published dates are compared in UTC. A local date is converted to
    /// UTC and a date of unspecified kind is taken to be UTC, so only a
    /// date that is later in UTC is loaded. The machine's time zone is
    /// used, so a machine on UTC cannot tell a local date from a UTC one.
    /// </summary>
    [TestMethod]
    [DataRow(DateTimeKind.Local, 1)]
    [DataRow(DateTimeKind.Local, 0)]
    [DataRow(DateTimeKind.Local, -1)]
    [DataRow(DateTimeKind.Unspecified, 1)]
    [DataRow(DateTimeKind.Unspecified, 0)]
    [DataRow(DateTimeKind.Unspecified, -1)]
    public void DataUpdateService_PublishedDate_DateKind(
        DateTimeKind kind,
        int days)
    {
        var utc = LoadedPublished.AddDays(days);
        var published = kind == DateTimeKind.Local ?
            utc.ToLocalTime() :
            DateTime.SpecifyKind(utc, DateTimeKind.Unspecified);
        var engine = new Mock<IOnPremiseAspectEngine>();
        engine.As<IDataFilePublishedDateEngine>()
            .Setup(r => r.GetDataFilePublishedDate(
                It.IsAny<string>(),
                It.IsAny<string>()))
            .Returns(published);
        var file = CreatePolledFile(engine);
        var service = CreateService(_fileSystem.Object);

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(
            IsLater(days) ?
                AutoUpdateStatus.AUTO_UPDATE_SUCCESS :
                AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED,
            status);
        AssertOutcome(engine, file, IsLater(days));
    }

    /// <summary>
    /// The loaded data's published date is compared in UTC too.
    /// </summary>
    [TestMethod]
    [DataRow(1)]
    [DataRow(0)]
    [DataRow(-1)]
    public void DataUpdateService_PublishedDate_LoadedDateLocal(int days)
    {
        var engine = CreateEngine(days);
        var file = CreatePolledFile(engine);
        file.DataPublishedDateTime = LoadedPublished.ToLocalTime();
        var service = CreateService(_fileSystem.Object);

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(
            IsLater(days) ?
                AutoUpdateStatus.AUTO_UPDATE_SUCCESS :
                AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED,
            status);
        AssertOutcome(engine, file, IsLater(days));
    }

    /// <summary>
    /// The data file is disposed while the engine reads the date of a new
    /// file. Dispose, after which the engine frees its data, returns only
    /// once the date has been read, and the engine is not refreshed.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void DataUpdateService_PublishedDate_DisposedDuringRead(
        bool download)
    {
        var steps = new ConcurrentQueue<string>();
        Thread dispose = null;
        AspectEngineDataFile file = null;
        var engine = new Mock<IOnPremiseAspectEngine>();
        engine.As<IDataFilePublishedDateEngine>()
            .Setup(r => r.GetDataFilePublishedDate(
                It.IsAny<string>(),
                It.IsAny<string>()))
            .Returns(() =>
            {
                dispose = new Thread(() =>
                {
                    file.Dispose();
                    steps.Enqueue("disposed");
                });
                dispose.Start();
                if (Monitor.IsEntered(file.UpdateSyncLock))
                {
                    // Dispose cannot return, so it is only waited for until
                    // it has closed the file.
                    SpinWait.SpinUntil(() => file.TimerClosed);
                }
                else
                {
                    // Nothing holds dispose back.
                    dispose.Join();
                }
                steps.Enqueue("read");
                return LoadedPublished.AddDays(1);
            });
        file = download ?
            CreateDownloadedFile(engine) :
            CreatePolledFile(engine);
        var service = CreateService(
            download ? new RealFileSystem() : _fileSystem.Object);

        var status = service.CheckForUpdate(engine.Object);
        Assert.IsNotNull(dispose, "The date was not read.");
        dispose.Join();

        CollectionAssert.AreEqual(
            new[] { "read", "disposed" },
            steps.ToArray(),
            "Dispose returned while the date was being read.");
        Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED, status);
        engine.Verify(
            e => e.RefreshData(It.IsAny<string>()),
            Times.Never());
    }

    /// <summary>
    /// The data file is disposed after the check has begun and before the
    /// date is read. The engine is not asked for the date, and nothing is
    /// downloaded.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_DisposedBeforeRead()
    {
        var engine = CreateEngine(1);
        var file = CreatePolledFile(engine);
        ((DataFileConfiguration)file.Configuration).DataUpdateUrl =
            "http://www.test.com";
        file.TempDataDirPath = _folder;
        // The last thing the check does before it asks for the date.
        _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(file.TempDataFilePath))
            .Returns(() =>
            {
                file.Dispose();
                return LoadedPublished.AddDays(1);
            });
        var service = CreateService(_fileSystem.Object);

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED, status);
        engine.As<IDataFilePublishedDateEngine>().Verify(r =>
            r.GetDataFilePublishedDate(It.IsAny<string>(), It.IsAny<string>()),
            Times.Never());
        engine.Verify(
            e => e.RefreshData(It.IsAny<string>()),
            Times.Never());
        _httpHandler.Verify(
            h => h.Send(It.IsAny<HttpRequestMessage>()),
            Times.Never());
    }

    /// <summary>
    /// A local date is converted to UTC before it is compared, whether it
    /// is the new file's or the loaded data's, and a date of unspecified
    /// kind is not. The offset is fixed, so each row gives the same result
    /// in every time zone. It moves the hour of both dates past midnight, so
    /// the result is another one when the date is not converted, or when a
    /// date of unspecified kind is.
    /// </summary>
    [TestMethod]
    [DataRow(DateTimeKind.Local, DateTimeKind.Utc, 10, 20, 0)]
    [DataRow(DateTimeKind.Local, DateTimeKind.Utc, -10, 2, 1)]
    [DataRow(DateTimeKind.Utc, DateTimeKind.Local, -10, 2, 0)]
    [DataRow(DateTimeKind.Utc, DateTimeKind.Local, 10, 20, 1)]
    [DataRow(DateTimeKind.Unspecified, DateTimeKind.Utc, -10, 20, 0)]
    [DataRow(DateTimeKind.Unspecified, DateTimeKind.Utc, 10, 2, 1)]
    [DataRow(DateTimeKind.Utc, DateTimeKind.Unspecified, 10, 2, 0)]
    [DataRow(DateTimeKind.Utc, DateTimeKind.Unspecified, -10, 20, 1)]
    public void DataUpdateService_PublishedDate_FixedOffset(
        DateTimeKind publishedKind,
        DateTimeKind loadedKind,
        int offsetHours,
        int hour,
        int days)
    {
        DateTime As(DateTimeKind kind, DateTime utc) =>
            DateTime.SpecifyKind(
                kind == DateTimeKind.Local ? utc.AddHours(offsetHours) : utc,
                kind);
        var loaded = LoadedPublished.AddHours(hour);
        var published = As(publishedKind, loaded.AddDays(days));
        var engine = new Mock<IOnPremiseAspectEngine>();
        engine.As<IDataFilePublishedDateEngine>()
            .Setup(r => r.GetDataFilePublishedDate(
                It.IsAny<string>(),
                It.IsAny<string>()))
            .Returns(published);
        var file = CreatePolledFile(engine);
        file.DataPublishedDateTime = As(loadedKind, loaded);
        var service = CreateService(_fileSystem.Object);
        service.LocalToUtc = local => DateTime.SpecifyKind(
            local.AddHours(-offsetHours), DateTimeKind.Utc);

        service.CheckForUpdate(engine.Object);

        AssertOutcome(engine, file, IsLater(days));
    }

    /// <summary>
    /// Published dates are compared as days. An engine that gives them a
    /// time has a file from later the same day not loaded, and one from the
    /// next day loaded however few hours are between them.
    /// </summary>
    [TestMethod]
    [DataRow(0, 23, false)]
    [DataRow(23, 24, true)]
    [DataRow(23, 0, false)]
    public void DataUpdateService_PublishedDate_ComparedAsDays(
        int loadedHour,
        int hour,
        bool loaded)
    {
        var engine = new Mock<IOnPremiseAspectEngine>();
        engine.As<IDataFilePublishedDateEngine>()
            .Setup(r => r.GetDataFilePublishedDate(
                It.IsAny<string>(),
                It.IsAny<string>()))
            .Returns(LoadedPublished.AddHours(hour));
        var file = CreatePolledFile(engine);
        file.DataPublishedDateTime = LoadedPublished.AddHours(loadedHour);
        var service = CreateService(_fileSystem.Object);

        service.CheckForUpdate(engine.Object);

        AssertOutcome(engine, file, loaded);
    }

    /// <summary>
    /// A file that is not newer is logged at information level with both
    /// published dates. It stays where it is, so the next check finds it
    /// again, and it is not read or logged again until it is written again,
    /// a file of another length has its write time, or the loaded data
    /// changes.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_NotNewerReadOnce()
    {
        var engine = CreateEngine(-1);
        var file = CreatePolledFile(engine);
        var real = new RealFileSystem();
        _fileSystem.Setup(f => f.GetFileInfo(file.DataFilePath))
            .Returns(() => real.GetFileInfo(file.DataFilePath));
        File.WriteAllText(file.DataFilePath, "older");
        var service = CreateService(_fileSystem.Object);

        AssertCheck(1);
        AssertCheck(1);
        // Written again.
        _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(file.DataFilePath))
            .Returns(LoadedPublished.AddDays(3));
        AssertCheck(2);
        AssertCheck(2);
        // Other data loaded, still later than the file's.
        file.DataPublishedDateTime = LoadedPublished.AddHours(1);
        AssertCheck(3);
        AssertCheck(3);
        // Another file, which has the write time of the one before it.
        File.WriteAllText(file.DataFilePath, "another older");
        AssertCheck(4);
        AssertCheck(4);

        var logged = NotLoadedMessages();
        StringAssert.Contains(logged[0], $"'{file.DataFilePath}'");
        StringAssert.Contains(logged[0], "2026-11-01 00:00:00Z");
        StringAssert.Contains(logged[0], "2026-11-02 00:00:00Z");
        StringAssert.Contains(logged[2], "2026-11-02 01:00:00Z");

        void AssertCheck(int reads)
        {
            Assert.AreEqual(
                AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED,
                service.CheckForUpdate(engine.Object));
            engine.As<IDataFilePublishedDateEngine>().Verify(r =>
                r.GetDataFilePublishedDate(
                    file.Identifier, file.DataFilePath),
                Times.Exactly(reads));
            Assert.HasCount(reads, NotLoadedMessages());
        }
    }

    /// <summary>
    /// A download that is not newer is logged at information level with
    /// both published dates, and not by the name of its temporary file.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_NotNewerDownloadLogged()
    {
        var engine = CreateEngine(0);
        CreateDownloadedFile(engine);
        var service = CreateService(new RealFileSystem());

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED, status);
        var logged = NotLoadedMessages();
        Assert.HasCount(1, logged);
        StringAssert.StartsWith(logged[0], "The downloaded data file ");
        Assert.HasCount(
            3,
            logged[0].Split("2026-11-02 00:00:00Z"),
            "Both dates are given.");
        Assert.DoesNotContain(".tmp", logged[0]);
    }

    /// <summary>
    /// The messages logged at information level for files not loaded.
    /// </summary>
    private string[] NotLoadedMessages() =>
        _logger.InfoEntries
            .Where(m => m.Contains("is not loaded"))
            .ToArray();

    /// <summary>
    /// Once a newer file is loaded, its date is that of the loaded data, so
    /// the next check does not load the same file again.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_SameFileLoadedOnce()
    {
        var engine = CreateEngine(1);
        var file = CreatePolledFile(engine);
        var service = CreateService(_fileSystem.Object);

        var first = service.CheckForUpdate(engine.Object);
        var second = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_SUCCESS, first);
        Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED, second);
        engine.Verify(e => e.RefreshData(file.Identifier), Times.Once());
        Assert.AreEqual(
            LoadedPublished.AddDays(1), file.DataPublishedDateTime);
    }

    /// <summary>
    /// A download whose header cannot be read is not loaded and does not
    /// replace the data file, and the check passes the error to its caller.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_DownloadHeaderUnreadable()
    {
        var failures = new List<Exception>();
        var engine = CreateUnreadableEngine(failures);
        var file = CreateDownloadedFile(engine);
        var service = CreateService(new RealFileSystem());

        var thrown = Assert.ThrowsExactly<DataUpdateException>(() =>
            service.CheckForUpdate(engine.Object));

        Assert.AreEqual(
            AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR, thrown.Status);
        Assert.AreSame(failures.Last(), thrown.InnerException);
        Assert.AreEqual(
            AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR,
            _reports.Single().Status);
        engine.Verify(
            e => e.RefreshData(It.IsAny<string>()),
            Times.Never());
        Assert.AreEqual("loaded", File.ReadAllText(file.DataFilePath));
        Assert.AreEqual(LoadedPublished, file.DataPublishedDateTime);
    }

    /// <summary>
    /// A download of a kind that has no published date replaces the data
    /// file and is loaded.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_DownloadHeaderWithoutDate()
    {
        var engine = new Mock<IOnPremiseAspectEngine>();
        engine.As<IDataFilePublishedDateEngine>()
            .Setup(r => r.GetDataFilePublishedDate(
                It.IsAny<string>(),
                It.IsAny<string>()))
            .Returns(default(DateTime));
        var file = CreateDownloadedFile(engine);
        var service = CreateService(new RealFileSystem());

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_SUCCESS, status);
        AssertOutcome(engine, file, true);
        Assert.AreNotEqual("loaded", File.ReadAllText(file.DataFilePath));
    }

    /// <summary>
    /// The update on start-up runs before there is an engine, so the
    /// download is compared with the data file on disk. It replaces that
    /// file when it is later, or when there is nothing to compare.
    /// </summary>
    [TestMethod]
    [DataRow("1", true)]
    [DataRow("0", false)]
    [DataRow("-1", false)]
    [DataRow("missing", true)]
    [DataRow("unreadable", true)]
    [DataRow("no date", true)]
    [DataRow("no reader", true)]
    public void DataUpdateService_PublishedDate_StartUp(
        string local,
        bool replaced)
    {
        var file = CreateStartUpFile(local, () => LoadedPublished);
        var service = CreateService(new RealFileSystem());

        service.RegisterDataFile(file);

        Assert.AreEqual(
            replaced ?
                AutoUpdateStatus.AUTO_UPDATE_SUCCESS :
                AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED,
            _reports.Single().Status);
        Assert.AreEqual(
            replaced == false,
            File.ReadAllText(file.DataFilePath) == "local");
        var logged = NotLoadedMessages();
        Assert.HasCount(replaced ? 0 : 1, logged);
        if (replaced == false)
        {
            StringAssert.Contains(logged[0], "the data file on disk was");
        }
    }

    /// <summary>
    /// The request on start-up names the published date of the data file on
    /// disk and not its write time, which here is later than the download's
    /// published date. The server answers that nothing is newer when the
    /// request names a date that is not before the download's, so a request
    /// with the wrong date gets no download. With no such date the request
    /// names none, and the download is then always sent.
    /// </summary>
    [TestMethod]
    [DataRow("1", true, true)]
    [DataRow("0", true, false)]
    [DataRow("-1", true, false)]
    [DataRow("missing", false, true)]
    [DataRow("unreadable", false, true)]
    [DataRow("no date", false, true)]
    [DataRow("no reader", false, true)]
    public void DataUpdateService_PublishedDate_StartUpModifiedSince(
        string local,
        bool named,
        bool replaced)
    {
        var file = CreateStartUpFile(local, () => LoadedPublished);
        ((DataFileConfiguration)file.Configuration).VerifyModifiedSince = true;
        if (File.Exists(file.DataFilePath))
        {
            File.SetLastWriteTimeUtc(
                file.DataFilePath, LoadedPublished.AddDays(5));
        }
        var requested = ServeModifiedSince(LoadedPublished);
        var service = CreateService(new RealFileSystem());

        service.RegisterDataFile(file);

        Assert.AreEqual(
            named ? LoadedPublished.AddDays(-int.Parse(
                local, CultureInfo.InvariantCulture)) : (DateTime?)null,
            requested.Single()?.UtcDateTime);
        Assert.AreEqual(
            replaced ?
                AutoUpdateStatus.AUTO_UPDATE_SUCCESS :
                AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED,
            _reports.Single().Status);
        Assert.AreEqual(
            replaced == false,
            File.Exists(file.DataFilePath) &&
                File.ReadAllText(file.DataFilePath) == "local");
    }

    /// <summary>
    /// A request made while the engine runs names the published date of the
    /// loaded data in UTC. When that data has none, the request names none
    /// and the download is sent, whatever the write time of the data file.
    /// </summary>
    [TestMethod]
    [DataRow("utc")]
    [DataRow("local")]
    [DataRow("no date")]
    public void DataUpdateService_PublishedDate_LoadedModifiedSince(
        string loaded)
    {
        var engine = CreateEngine(1);
        var file = CreateDownloadedFile(engine);
        ((DataFileConfiguration)file.Configuration).VerifyModifiedSince = true;
        file.DataPublishedDateTime =
            loaded == "no date" ? default :
            loaded == "local" ?
                DateTime.SpecifyKind(
                    LoadedPublished.AddHours(9), DateTimeKind.Local) :
                LoadedPublished;
        File.SetLastWriteTimeUtc(
            file.DataFilePath, LoadedPublished.AddDays(5));
        var requested = ServeModifiedSince(LoadedPublished.AddDays(1));
        var service = CreateService(new RealFileSystem());
        service.LocalToUtc = local => DateTime.SpecifyKind(
            local.AddHours(-9), DateTimeKind.Utc);

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(
            loaded == "no date" ? (DateTime?)null : LoadedPublished,
            requested.Single()?.UtcDateTime);
        Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_SUCCESS, status);
        AssertOutcome(engine, file, true);
    }

    /// <summary>
    /// A file downloaded on start-up whose header cannot be read is not
    /// saved. The data file on disk is used, with a warning. When its header
    /// cannot be read either, the engine cannot use it, so nothing is logged
    /// and loading it gives the error.
    /// </summary>
    [TestMethod]
    [DataRow("0", 1)]
    [DataRow("unreadable", 0)]
    public void DataUpdateService_PublishedDate_StartUpUnreadable(
        string local,
        int warnings)
    {
        _warnings = warnings;
        var file = CreateStartUpFile(
            local, () => throw new IOException("The file is cut short."));
        var service = CreateService(new RealFileSystem());

        service.RegisterDataFile(file);

        Assert.AreEqual(
            AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR,
            _reports.Single().Status);
        Assert.AreEqual("local", File.ReadAllText(file.DataFilePath));
        Assert.HasCount(warnings, _logger.WarningEntries);
    }

    /// <summary>
    /// The server answers with an error on start-up. A warning says that the
    /// data file on disk is used, and only when its header can be read.
    /// </summary>
    [TestMethod]
    [DataRow("0", 1)]
    [DataRow("no reader", 1)]
    [DataRow("unreadable", 0)]
    public void DataUpdateService_PublishedDate_StartUpServerError(
        string local,
        int warnings)
    {
        _warnings = warnings;
        var file = CreateStartUpFile(local, () => LoadedPublished);
        _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
            .Returns(() => new HttpResponseMessage(
                HttpStatusCode.InternalServerError));
        var service = CreateService(new RealFileSystem());

        service.RegisterDataFile(file);

        Assert.AreEqual(
            AutoUpdateStatus.AUTO_UPDATE_HTTPS_ERR,
            _reports.Single().Status);
        Assert.AreEqual("local", File.ReadAllText(file.DataFilePath));
        Assert.HasCount(warnings, _logger.WarningEntries);
    }

    /// <summary>
    /// A data file on disk that cannot be opened may be a good one, so the
    /// update on start-up does not replace it, also when there is no way to
    /// read a published date. Nothing is logged, as loading the file gives
    /// the error.
    /// </summary>
    [TestMethod]
    [DataRow("unreadable", AutoUpdateStatus.AUTO_UPDATE_REFRESH_FAILED)]
    [DataRow("no reader", AutoUpdateStatus.AUTO_UPDATE_NEW_FILE_CANT_RENAME)]
    public void DataUpdateService_PublishedDate_StartUpLocalCannotBeOpened(
        string local,
        AutoUpdateStatus expected)
    {
        var file = CreateStartUpFile(local, () => LoadedPublished);
        var service = CreateService(new RealFileSystem());

        using (new FileStream(
            file.DataFilePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.None))
        {
            service.RegisterDataFile(file);
        }

        Assert.AreEqual(expected, _reports.Single().Status);
        Assert.AreEqual("local", File.ReadAllText(file.DataFilePath));
        Assert.IsEmpty(_logger.WarningEntries);
    }

    /// <summary>
    /// A file is put in place, and the server refuses the request. The check
    /// returns the status of that failure and logs it, and throws nothing.
    /// The file is not looked at, whether or not it is newer.
    /// </summary>
    [TestMethod]
    [DataRow(403, 0, AutoUpdateStatus.AUTO_UPDATE_ERR_403_FORBIDDEN)]
    [DataRow(403, 1, AutoUpdateStatus.AUTO_UPDATE_ERR_403_FORBIDDEN)]
    [DataRow(429, 0, AutoUpdateStatus.AUTO_UPDATE_ERR_429_TOO_MANY_ATTEMPTS)]
    [DataRow(500, 1, AutoUpdateStatus.AUTO_UPDATE_HTTPS_ERR)]
    public void DataUpdateService_PublishedDate_InPlaceRefused(
        int answer,
        int days,
        AutoUpdateStatus expected)
    {
        _errors = 1;
        var engine = CreateRefused(days, answer, true, out var file);
        var service = CreateService(new RealFileSystem());

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(expected, status);
        Assert.AreEqual(expected, _reports.Single().Status);
        var logged = _logger.ExtendedEntries
            .Single(e => e.LogLevel == LogLevel.Error).Exception;
        Assert.AreEqual(expected, ((DataUpdateException)logged).Status);
        engine.Verify(
            e => e.RefreshData(It.IsAny<string>()),
            Times.Never());
        Assert.AreEqual("loaded", File.ReadAllText(file.DataFilePath));
    }

    /// <summary>
    /// With a data update URL, a check requests it and does not look at a
    /// later file put in place, which is not loaded when the server has
    /// nothing newer.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_UrlBeforeFileInPlace()
    {
        var engine = CreateRefused(1, 304, true, out var file);
        var service = CreateService(new RealFileSystem());

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED, status);
        _httpHandler.Verify(
            h => h.Send(It.IsAny<HttpRequestMessage>()), Times.Once());
        engine.As<IDataFilePublishedDateEngine>().Verify(r =>
            r.GetDataFilePublishedDate(It.IsAny<string>(), It.IsAny<string>()),
            Times.Never());
        engine.Verify(
            e => e.RefreshData(It.IsAny<string>()),
            Times.Never());
        Assert.AreEqual("loaded", File.ReadAllText(file.DataFilePath));
    }

    /// <summary>
    /// The Distributor's own URL with no License Key counts as no URL. The
    /// file in place is checked and nothing is requested, whether or not the
    /// watcher is on, and whether or not the file was written after the
    /// engine's copy or there is such a copy.
    /// </summary>
    [TestMethod]
    [DataRow(true, "older copy", 1)]
    [DataRow(true, "newer copy", 1)]
    [DataRow(true, "no copy", 1)]
    [DataRow(false, "older copy", 1)]
    [DataRow(false, "newer copy", 1)]
    [DataRow(false, "no copy", 1)]
    [DataRow(true, "older copy", 0)]
    [DataRow(false, "older copy", 0)]
    [DataRow(false, "no copy", -1)]
    public void DataUpdateService_PublishedDate_NoLicenseKeyChecksFile(
        bool watcher,
        string copy,
        int days)
    {
        var engine = CreateRefused(
            days, 403, copy == "older copy", out var file);
        NoLicenseKey(file, watcher);
        if (copy == "no copy")
        {
            File.Delete(file.TempDataFilePath);
            file.TempDataFilePath = null;
            file.TempDataDirPath = null;
            engine.Setup(e => e.TempDataDirPath).Returns((string)null);
        }
        var service = CreateService(new RealFileSystem());

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(
            IsLater(days) ?
                AutoUpdateStatus.AUTO_UPDATE_SUCCESS :
                AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED,
            status);
        AssertOutcome(engine, file, IsLater(days));
        _httpHandler.Verify(
            h => h.Send(It.IsAny<HttpRequestMessage>()), Times.Never());
    }

    /// <summary>
    /// With no dates to compare, the file in place is loaded only when it
    /// was written after the engine's copy, so the same file is not loaded
    /// at each check. A file that is not there is not looked at.
    /// </summary>
    [TestMethod]
    [DataRow("no reader", true, true)]
    [DataRow("no reader", false, false)]
    [DataRow("no date", true, true)]
    [DataRow("no date", false, false)]
    [DataRow("no loaded date", true, true)]
    [DataRow("no loaded date", false, false)]
    [DataRow("no file", true, false)]
    public void DataUpdateService_PublishedDate_NoLicenseKeyNoDates(
        string kind,
        bool inPlace,
        bool loaded)
    {
        var engine = CreateRefused(1, 403, inPlace, out var file);
        NoLicenseKey(file, true);
        if (kind == "no reader")
        {
            var plain = new Mock<IOnPremiseAspectEngine>();
            plain.Setup(e => e.GetDataFileMetaData(It.IsAny<string>()))
                .Returns(file);
            file.Engine = plain.Object;
            engine = plain;
        }
        else if (kind == "no date")
        {
            engine.As<IDataFilePublishedDateEngine>()
                .Setup(r => r.GetDataFilePublishedDate(
                    It.IsAny<string>(), It.IsAny<string>()))
                .Returns(default(DateTime));
        }
        else if (kind == "no loaded date")
        {
            file.DataPublishedDateTime = default;
        }
        else
        {
            File.Delete(file.DataFilePath);
        }
        var service = CreateService(new RealFileSystem());

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(
            loaded ?
                AutoUpdateStatus.AUTO_UPDATE_SUCCESS :
                AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED,
            status);
        engine.Verify(
            e => e.RefreshData(file.Identifier),
            loaded ? Times.Once() : Times.Never());
    }

    /// <summary>
    /// The header of the file in place cannot be read. The check throws when
    /// the watcher is off and the file was written after the engine's copy,
    /// and otherwise logs the failure and returns its status.
    /// </summary>
    [TestMethod]
    [DataRow(false, true, true)]
    [DataRow(false, false, false)]
    [DataRow(true, true, false)]
    [DataRow(true, false, false)]
    public void DataUpdateService_PublishedDate_NoLicenseKeyBrokenFile(
        bool watcher,
        bool inPlace,
        bool thrown)
    {
        _errors = thrown ? 0 : 1;
        var engine = CreateRefused(1, 403, inPlace, out var file);
        NoLicenseKey(file, watcher);
        engine.As<IDataFilePublishedDateEngine>()
            .Setup(r => r.GetDataFilePublishedDate(
                It.IsAny<string>(), It.IsAny<string>()))
            .Throws(new IOException("The file is cut short."));
        var service = CreateService(new RealFileSystem());

        AutoUpdateStatus status;
        if (thrown)
        {
            status = Assert.ThrowsExactly<DataUpdateException>(() =>
                service.CheckForUpdate(engine.Object)).Status;
        }
        else
        {
            status = service.CheckForUpdate(engine.Object);
        }

        Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR, status);
        Assert.HasCount(_errors, _logger.ErrorEntries);
        _httpHandler.Verify(
            h => h.Send(It.IsAny<HttpRequestMessage>()), Times.Never());
    }

    /// <summary>
    /// The write time of the file in place cannot be read. With the watcher
    /// on, a check that looks at the file logs the failure and returns its
    /// status, and one that requests a URL does not ask for the time.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void DataUpdateService_PublishedDate_WriteTimeCannotBeRead(
        bool ownUrl)
    {
        _errors = ownUrl ? 0 : 1;
        var engine = CreateRefused(1, 304, true, out var file);
        var url = file.Configuration.DataUpdateUrl;
        NoLicenseKey(file, true);
        if (ownUrl)
        {
            ((DataFileConfiguration)file.Configuration).DataUpdateUrl = url;
        }
        _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(It.IsAny<string>()))
            .Throws(new UnauthorizedAccessException());
        _fileSystem.Setup(f => f.Directory.Exists(It.IsAny<string>()))
            .Returns(true);
        var service = CreateService(_fileSystem.Object);

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(
            ownUrl ?
                AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED :
                AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR,
            status);
        Assert.HasCount(_errors, _logger.ErrorEntries);
    }

    /// <summary>
    /// Only a request to the URL the Distributor serves data files from, with
    /// no License Key in it, needs one. A key that the application put in the
    /// URL itself counts, and so does one a URL formatter added.
    /// </summary>
    [TestMethod]
    [DataRow("https://distributor.51degrees.com/api/v2/download", true)]
    [DataRow("https://Distributor.51Degrees.com/api/v2/download" +
        "?LicenseKeys=&Download=True&Type=HashV41", true)]
    [DataRow("https://distributor.51degrees.com/api/v2/download" +
        "?LicenseKeys=%7C&Type=HashV41", true)]
    [DataRow("https://distributor.51degrees.com/api/v2/download" +
        "?LicenseKeys=ABC&Type=HashV41", false)]
    [DataRow("https://distributor.51degrees.com/api/v2/download" +
        "?Type=HashV41&licensekeys=ABC", false)]
    [DataRow("https://distributor.51degrees.com:443/API/V2/Download", true)]
    [DataRow("https://distributor.51degrees.com/api/v2/download/", false)]
    [DataRow("https://distributor.51degrees.com:8443/api/v2/download", false)]
    [DataRow("http://distributor.51degrees.com/api/v2/download", false)]
    [DataRow("https://distributor.51degrees.com/other", false)]
    [DataRow("https://www.test.com/api/v2/download", false)]
    [DataRow("https://www.test.com/data?from=" +
        "https://distributor.51degrees.com/api/v2/download", false)]
    public void DataUpdateService_NeedsLicenseKey(string url, bool expected) =>
        Assert.AreEqual(
            expected, DataUpdateService.NeedsLicenseKey(new Uri(url)));

    /// <summary>
    /// Gives the data file the Distributor's own URL. No configuration of
    /// these tests has a License Key.
    /// </summary>
    private static void NoLicenseKey(AspectEngineDataFile file, bool watcher)
    {
        var configuration = (DataFileConfiguration)file.Configuration;
        configuration.DataUpdateUrl =
            DataUpdateService.DistributorUrl.AbsoluteUri;
        configuration.FileSystemWatcherEnabled = watcher;
        // The watcher itself is not created, so only the check looks at the
        // file.
        configuration.AutomaticUpdatesEnabled = false;
    }

    /// <summary>
    /// With no file put in place since the engine loaded its data, a
    /// download that is refused throws and is not logged.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_NothingInPlaceRefusedThrows()
    {
        var engine = CreateRefused(0, 403, false, out _);
        var service = CreateService(new RealFileSystem());

        var thrown = Assert.ThrowsExactly<DataUpdateException>(() =>
            service.CheckForUpdate(engine.Object));

        Assert.AreEqual(
            AutoUpdateStatus.AUTO_UPDATE_ERR_403_FORBIDDEN, thrown.Status);
        Assert.AreEqual(thrown.Status, _reports.Single().Status);
    }

    /// <summary>
    /// A later file was put in place and the engine cannot be refreshed from
    /// it. That failure throws and is not logged.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_LaterInPlaceFailsThrows()
    {
        var engine = CreateEngine(1);
        var failure = new IOException("The components cannot be read.");
        engine.Setup(e => e.RefreshData(It.IsAny<string>())).Throws(failure);
        CreatePolledFile(engine);
        var service = CreateService(_fileSystem.Object);

        var thrown = Assert.ThrowsExactly<DataUpdateException>(() =>
            service.CheckForUpdate(engine.Object));

        Assert.AreEqual(
            AutoUpdateStatus.AUTO_UPDATE_REFRESH_FAILED, thrown.Status);
        Assert.AreSame(failure, thrown.InnerException);
    }

    /// <summary>
    /// The check that has a place for the error gives it there, whether or
    /// not a file was put in place, and neither throws nor logs it.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void DataUpdateService_PublishedDate_ErrorGivenToCaller(
        bool inPlace)
    {
        var engine = CreateRefused(0, 403, inPlace, out _);
        var service = CreateService(new RealFileSystem());

        var status = service.CheckForUpdate(
            engine.Object, null, out var error);

        Assert.AreEqual(
            AutoUpdateStatus.AUTO_UPDATE_ERR_403_FORBIDDEN, status);
        Assert.AreEqual(status, ((DataUpdateException)error).Status);
        Assert.AreEqual(status, _reports.Single().Status);
    }

    /// <summary>
    /// The same check gives the error of a header that cannot be read, and
    /// no error when the check did not fail.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_ErrorOnlyOfAFailure()
    {
        var failures = new List<Exception>();
        var unreadable = CreateUnreadableEngine(failures);
        CreatePolledFile(unreadable);
        var later = CreateEngine(1);
        CreatePolledFile(later);
        var service = CreateService(_fileSystem.Object);

        Assert.AreEqual(
            AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR,
            service.CheckForUpdate(unreadable.Object, null, out var error));
        Assert.AreSame(failures.Last(), error.InnerException);
        Assert.AreEqual(
            AutoUpdateStatus.AUTO_UPDATE_SUCCESS,
            service.CheckForUpdate(later.Object, null, out error));
        Assert.IsNull(error);
        Assert.ThrowsExactly<ArgumentNullException>(() =>
            service.CheckForUpdate(null, null, out error));
    }

    /// <summary>
    /// An engine whose update URL answers with the status code given, with a
    /// file put in place after its copy of the data was made, or before.
    /// </summary>
    private Mock<IOnPremiseAspectEngine> CreateRefused(
        int days,
        int answer,
        bool inPlace,
        out AspectEngineDataFile file)
    {
        var engine = CreateEngine(days);
        file = CreateDownloadedFile(engine);
        file.TempDataFilePath = Path.Combine(_folder, "copy.dat");
        File.WriteAllText(file.TempDataFilePath, "loaded");
        File.SetLastWriteTimeUtc(
            file.DataFilePath,
            File.GetLastWriteTimeUtc(file.TempDataFilePath)
                .AddMinutes(inPlace ? 1 : -1));
        _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
            .Returns(() => new HttpResponseMessage((HttpStatusCode)answer));
        return engine;
    }

    /// <summary>
    /// The save of a file downloaded on start-up stops half way, or the file
    /// that was written cannot be renamed over the data file on disk, and it
    /// cannot be copied over that file either. That file stays as it was and
    /// is used, with a warning, and nothing else is left beside it.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void DataUpdateService_PublishedDate_StartUpSaveFails(
        bool halfWritten)
    {
        _warnings = 1;
        var file = CreateStartUpFile("1", () => LoadedPublished);
        var service = CreateSaveFails(halfWritten, true, out var failure);

        service.RegisterDataFile(file);

        Assert.AreEqual(
            AutoUpdateStatus.AUTO_UPDATE_NEW_FILE_CANT_RENAME,
            _reports.Single().Status);
        var warning = _logger.ExtendedEntries
            .Single(e => e.LogLevel == LogLevel.Warning);
        Assert.AreSame(failure, warning.Exception.InnerException);
        AssertOnlyDataFile(file, "local");
    }

    /// <summary>
    /// The same while the engine runs. The check passes the error to its
    /// caller, the engine keeps its data, and the next check saves and loads
    /// the download.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void DataUpdateService_PublishedDate_SaveFails(bool halfWritten)
    {
        var engine = CreateEngine(1);
        var file = CreateDownloadedFile(engine);
        var service = CreateSaveFails(halfWritten, true, out var failure);

        var thrown = Assert.ThrowsExactly<DataUpdateException>(() =>
            service.CheckForUpdate(engine.Object));

        Assert.AreEqual(
            AutoUpdateStatus.AUTO_UPDATE_NEW_FILE_CANT_RENAME, thrown.Status);
        Assert.AreSame(failure, thrown.InnerException);
        engine.Verify(
            e => e.RefreshData(It.IsAny<string>()),
            Times.Never());
        AssertOnlyDataFile(file, "loaded");

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_SUCCESS, status);
        AssertOutcome(engine, file, true);
        Assert.AreNotEqual("loaded", File.ReadAllText(file.DataFilePath));
        Assert.HasCount(1, Directory.GetFiles(_folder));
    }

    /// <summary>
    /// The engine loads later data while a download is being saved, or once
    /// it has been saved. The download is not loaded, and one not yet saved
    /// leaves the data file as it is.
    /// </summary>
    [TestMethod]
    [DataRow(false, 2)]
    [DataRow(false, 1)]
    [DataRow(true, 2)]
    [DataRow(true, 1)]
    public void DataUpdateService_PublishedDate_LaterDataLoadedMeanwhile(
        bool saved,
        int days)
    {
        var engine = CreateEngine(1);
        var file = CreateDownloadedFile(engine);
        void LoadOther()
        {
            File.WriteAllText(file.DataFilePath, "other");
            file.DataPublishedDateTime = LoadedPublished.AddDays(days);
        }
        var service = CreateService(
            new DataUpdateServiceDisposeTests.CopyHookFileSystem((from, to) =>
            {
                if (saved == false)
                {
                    LoadOther();
                }
            }));
        var rename = service.RenameOver;
        service.RenameOver = (from, to) =>
        {
            rename(from, to);
            if (saved)
            {
                LoadOther();
            }
        };

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED, status);
        AssertOutcome(engine, file, false);
        AssertOnlyDataFile(file, "other");
        Assert.AreEqual(
            LoadedPublished.AddDays(days), file.DataPublishedDateTime);
    }

    /// <summary>
    /// The file beside the data file cannot be written whole, or cannot be
    /// renamed. The download is copied over the data file in place, and
    /// nothing else is left beside it.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void DataUpdateService_PublishedDate_SavedInPlace(bool halfWritten)
    {
        var engine = CreateEngine(1);
        var file = CreateDownloadedFile(engine);
        var service = CreateSaveFails(halfWritten, false, out _);

        var status = service.CheckForUpdate(engine.Object);

        AssertSavedInPlace(engine, file, status);
        Assert.HasCount(1, Directory.GetFiles(_folder));
    }

    /// <summary>
    /// The same in a folder the process may not create files in, where it
    /// may write the data file.
    /// </summary>
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void DataUpdateService_PublishedDate_SavedInAFixedFolder()
    {
        var engine = CreateEngine(1);
        var file = CreateDownloadedFile(engine);
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "fixed"));
        MoveDataFile(file, Path.Combine(folder.FullName, "data.dat"));
        var mode = folder.UnixFileMode;
        folder.UnixFileMode = UnixFileMode.UserRead | UnixFileMode.UserExecute;
        try
        {
            var status = CreateService(new RealFileSystem())
                .CheckForUpdate(engine.Object);

            AssertSavedInPlace(engine, file, status);
        }
        finally
        {
            folder.UnixFileMode = mode;
        }
    }

    /// <summary>
    /// A data file that is a link stays one, and the file it names gets the
    /// download.
    /// </summary>
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void DataUpdateService_PublishedDate_SavedThroughALink()
    {
        var engine = CreateEngine(1);
        var file = CreateDownloadedFile(engine);
        var link = file.DataFilePath;
        var named = Path.Combine(_folder, "named.dat");
        MoveDataFile(file, named);
        File.CreateSymbolicLink(link, named);
        file.Configuration.DataFilePath = link;

        var status = CreateService(new RealFileSystem())
            .CheckForUpdate(engine.Object);

        AssertSavedInPlace(engine, file, status);
        Assert.AreEqual(named, new FileInfo(link).LinkTarget);
        Assert.AreNotEqual("loaded", File.ReadAllText(named));
    }

    /// <summary>
    /// A data file that is a link to a file that is not there yet stays a
    /// link, and the download makes the file it names.
    /// </summary>
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void DataUpdateService_PublishedDate_SavedThroughAnEmptyLink()
    {
        var engine = CreateEngine(1);
        var file = CreateDownloadedFile(engine);
        var link = file.DataFilePath;
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "other"));
        var named = Path.Combine(folder.FullName, "named.dat");
        File.Delete(link);
        File.CreateSymbolicLink(link, named);

        var status = CreateService(new RealFileSystem())
            .CheckForUpdate(engine.Object);

        AssertSavedInPlace(engine, file, status);
        Assert.AreEqual(named, new FileInfo(link).LinkTarget);
        Assert.IsTrue(File.Exists(named));
    }

    /// <summary>
    /// The data file has the permissions afterwards that it had before.
    /// </summary>
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    [DataRow(UnixFileMode.UserRead | UnixFileMode.UserWrite)]
    [DataRow(UnixFileMode.UserRead | UnixFileMode.UserWrite |
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite)]
    public void DataUpdateService_PublishedDate_ModeIsKept(UnixFileMode mode)
    {
        var engine = CreateEngine(1);
        var file = CreateDownloadedFile(engine);
        File.SetUnixFileMode(file.DataFilePath, mode);

        var status = CreateService(new RealFileSystem())
            .CheckForUpdate(engine.Object);

        AssertSavedInPlace(engine, file, status);
        Assert.AreEqual(mode, File.GetUnixFileMode(file.DataFilePath));
    }

    /// <summary>
    /// A data file that cannot be written is left as it is, and the check
    /// reports it.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_ReadOnlyIsNotReplaced()
    {
        var engine = CreateEngine(1);
        var file = CreateDownloadedFile(engine);
        File.SetAttributes(file.DataFilePath, FileAttributes.ReadOnly);
        try
        {
            var thrown = Assert.ThrowsExactly<DataUpdateException>(() =>
                CreateService(new RealFileSystem())
                    .CheckForUpdate(engine.Object));

            Assert.AreEqual(
                AutoUpdateStatus.AUTO_UPDATE_NEW_FILE_CANT_RENAME,
                thrown.Status);
            AssertOnlyDataFile(file, "loaded");
        }
        finally
        {
            File.SetAttributes(file.DataFilePath, FileAttributes.Normal);
        }
    }

    /// <summary>
    /// The engine loads later data while the download is being saved, and
    /// the file beside the data file cannot be renamed. The download is not
    /// copied over the data file either.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_LaterDataNotSavedOver()
    {
        var engine = CreateEngine(1);
        var file = CreateDownloadedFile(engine);
        var service = CreateService(new RealFileSystem());
        service.RenameOver = (from, to) =>
        {
            File.WriteAllText(file.DataFilePath, "other");
            file.DataPublishedDateTime = LoadedPublished.AddDays(2);
            throw new IOException("The file is in use.");
        };

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED, status);
        AssertOutcome(engine, file, false);
        AssertOnlyDataFile(file, "other");
    }

    private static void MoveDataFile(AspectEngineDataFile file, string path)
    {
        File.Move(file.DataFilePath, path);
        file.Configuration.DataFilePath = path;
    }

    private void AssertSavedInPlace(
        Mock<IOnPremiseAspectEngine> engine,
        AspectEngineDataFile file,
        AutoUpdateStatus status)
    {
        Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_SUCCESS, status);
        AssertOutcome(engine, file, true);
        Assert.AreNotEqual("loaded", File.ReadAllText(file.DataFilePath));
    }

    /// <summary>
    /// A service whose first save of a download fails, half way through the
    /// write or at the rename, and in place too where asked. Later ones are
    /// saved.
    /// </summary>
    private DataUpdateService CreateSaveFails(
        bool halfWritten,
        bool inPlaceToo,
        out Exception failure)
    {
        var thrown = new IOException("The disk is full.");
        var saves = 0;
        var failsInPlace = inPlaceToo;
        failure = thrown;
        var service = CreateService(
            new DataUpdateServiceDisposeTests.CopyHookFileSystem((from, to) =>
            {
                if (failsInPlace && Path.GetFileName(to) == "data.dat")
                {
                    failsInPlace = false;
                    throw thrown;
                }
                if (halfWritten && saves++ == 0)
                {
                    var whole = File.ReadAllBytes(from);
                    File.WriteAllBytes(to, whole.Take(whole.Length / 2)
                        .ToArray());
                    throw thrown;
                }
            }));
        var rename = service.RenameOver;
        service.RenameOver = (from, to) =>
        {
            if (halfWritten == false && saves++ == 0)
            {
                Assert.AreEqual(
                    Path.GetDirectoryName(to), Path.GetDirectoryName(from));
                throw thrown;
            }
            rename(from, to);
        };
        return service;
    }

    /// <summary>
    /// The data file has the content given, and no other file is beside it.
    /// </summary>
    private void AssertOnlyDataFile(AspectEngineDataFile file, string content)
    {
        Assert.AreEqual(content, File.ReadAllText(file.DataFilePath));
        Assert.AreEqual(
            file.DataFilePath, Directory.GetFiles(_folder).Single());
    }

    /// <summary>
    /// A download is compared with the data the engine has loaded and not
    /// with the file on disk, which here is an older one that was put in
    /// place and not loaded.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_OlderFileOnDisk()
    {
        var engine = CreateEngine(0);
        var file = CreateDownloadedFile(engine);
        file.PublishedDateFromFile = path => path == file.DataFilePath ?
            LoadedPublished.AddDays(-1) :
            LoadedPublished;
        var service = CreateService(new RealFileSystem());

        var status = service.CheckForUpdate(engine.Object);

        Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED, status);
        AssertOutcome(engine, file, false);
        Assert.AreEqual("loaded", File.ReadAllText(file.DataFilePath));
    }

    /// <summary>
    /// With no data file on disk, a download whose header cannot be read
    /// fails the start-up, and no file is saved.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_StartUpNothingToLoad()
    {
        var failure = new IOException("The file is cut short.");
        var file = CreateStartUpFile("missing", () => throw failure);
        var service = CreateService(new RealFileSystem());

        var thrown = Assert.ThrowsExactly<DataUpdateException>(() =>
            service.RegisterDataFile(file));

        Assert.AreEqual(
            AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR, thrown.Status);
        Assert.AreSame(failure, thrown.InnerException);
        Assert.AreEqual(
            AutoUpdateStatus.AUTO_UPDATE_UNKNOWN_ERROR,
            _reports.Single().Status);
        Assert.IsEmpty(Directory.GetFiles(
            _folder, "*", SearchOption.AllDirectories));
    }

    /// <summary>
    /// A watched file that changes before the engine names itself is kept
    /// for the engine to load. It is the data file on disk, so there is
    /// nothing to compare it with.
    /// </summary>
    [TestMethod]
    public void DataUpdateService_PublishedDate_WatchedWithoutEngine()
    {
        string dataFilePath = Path.Combine(_folder, "data.dat");
        File.WriteAllText(dataFilePath, "loaded");
        var file = new AspectEngineDataFile
        {
            Configuration = new DataFileConfiguration
            {
                FileSystemWatcherEnabled = true,
                DataFilePath = dataFilePath
            },
            PublishedDateFromFile = path => LoadedPublished
        };
        _files.Add(file);
        var service = CreateService(new RealFileSystem());

        service.RegisterDataFile(file);
        File.WriteAllText(dataFilePath, "new");
        WaitForReports(AutoUpdateStatus.AUTO_UPDATE_SUCCESS);

        lock (_reports)
        {
            Assert.IsTrue(_reports.Any(r =>
                r.Status == AutoUpdateStatus.AUTO_UPDATE_SUCCESS));
        }
    }

    /// <summary>
    /// A data file that is updated on start-up, before there is an engine.
    /// </summary>
    /// <param name="local">
    /// The days the download is published after the file on disk, or what is
    /// wrong with that file.
    /// </param>
    /// <param name="download">
    /// Gives the published date of the download.
    /// </param>
    private AspectEngineDataFile CreateStartUpFile(
        string local,
        Func<DateTime> download)
    {
        string dataFilePath = Path.Combine(_folder, "data.dat");
        if (local != "missing")
        {
            File.WriteAllText(dataFilePath, "local");
        }
        var file = new AspectEngineDataFile
        {
            Configuration = new DataFileConfiguration
            {
                AutomaticUpdatesEnabled = false,
                FileSystemWatcherEnabled = false,
                UpdateOnStartup = true,
                DataFilePath = dataFilePath,
                DataUpdateUrl = "http://www.test.com",
                VerifyMd5 = true,
                DecompressContent = true,
                VerifyModifiedSince = false
            },
            // There is no copy of the data file here yet, as on a machine
            // where the engine has not run.
            TempDataDirPath = Path.Combine(_folder, "temp")
        };
        if (local != "no reader")
        {
            file.PublishedDateFromFile = path =>
                path != dataFilePath ? download() :
                local == "unreadable" ?
                    throw new IOException("The local file is cut short.") :
                local == "no date" ? default :
                LoadedPublished.AddDays(-int.Parse(
                    local, CultureInfo.InvariantCulture));
        }
        _files.Add(file);
        ServeDownload();
        return file;
    }

    /// <summary>
    /// A data file checked without a watcher, modified after the copy the
    /// engine uses.
    /// </summary>
    private AspectEngineDataFile CreatePolledFile(
        Mock<IOnPremiseAspectEngine> engine)
    {
        string dataFilePath = Path.Combine(_folder, "data.dat");
        string tempFilePath = Path.Combine(_folder, "temp.dat");
        var file = CreateDataFile(engine, new DataFileConfiguration
        {
            FileSystemWatcherEnabled = false,
            DataFilePath = dataFilePath
        });
        file.TempDataFilePath = tempFilePath;
        _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(dataFilePath))
            .Returns(LoadedPublished.AddDays(2));
        _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(tempFilePath))
            .Returns(LoadedPublished.AddDays(1));
        return file;
    }

    /// <summary>
    /// A data file on disk with a new file to download.
    /// </summary>
    private AspectEngineDataFile CreateDownloadedFile(
        Mock<IOnPremiseAspectEngine> engine)
    {
        string dataFilePath = Path.Combine(_folder, "data.dat");
        File.WriteAllText(dataFilePath, "loaded");
        engine.Setup(e => e.TempDataDirPath).Returns(_folder);
        var file = CreateDataFile(engine, new DataFileConfiguration
        {
            FileSystemWatcherEnabled = false,
            DataFilePath = dataFilePath,
            DataUpdateUrl = "http://www.test.com",
            VerifyMd5 = true,
            DecompressContent = true,
            VerifyModifiedSince = false
        });
        file.TempDataDirPath = _folder;
        ServeDownload();
        return file;
    }

    /// <summary>
    /// An engine whose new files are published the given number of days
    /// after the data it has loaded. A refresh loads such a file, so the
    /// date of the loaded data becomes the file's, as an engine's does.
    /// </summary>
    private static Mock<IOnPremiseAspectEngine> CreateEngine(int days)
    {
        var engine = new Mock<IOnPremiseAspectEngine>();
        engine.As<IDataFilePublishedDateEngine>()
            .Setup(r => r.GetDataFilePublishedDate(
                It.IsAny<string>(),
                It.IsAny<string>()))
            .Returns(LoadedPublished.AddDays(days));
        engine.Setup(e => e.RefreshData(It.IsAny<string>()))
            .Callback(() => engine.Object.GetDataFileMetaData()
                .DataPublishedDateTime = LoadedPublished.AddDays(days));
        return engine;
    }

    /// <summary>
    /// An engine that cannot read the header of any new file, and lists
    /// each failure.
    /// </summary>
    private static Mock<IOnPremiseAspectEngine> CreateUnreadableEngine(
        List<Exception> failures)
    {
        var engine = new Mock<IOnPremiseAspectEngine>();
        engine.As<IDataFilePublishedDateEngine>()
            .Setup(r => r.GetDataFilePublishedDate(
                It.IsAny<string>(),
                It.IsAny<string>()))
            .Returns(() =>
            {
                failures.Add(new IOException($"Try {failures.Count + 1}."));
                throw failures.Last();
            });
        return engine;
    }

    private AspectEngineDataFile CreateDataFile(
        Mock<IOnPremiseAspectEngine> engine,
        DataFileConfiguration configuration)
    {
        var file = new AspectEngineDataFile
        {
            Engine = engine.Object,
            Configuration = configuration,
            DataPublishedDateTime = LoadedPublished
        };
        engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>()))
            .Returns(file);
        _files.Add(file);
        return file;
    }

    private DataUpdateService CreateService(IFileSystem fileSystem)
    {
        var service = new DataUpdateService(
            _logger,
            _httpClient,
            fileSystem,
            _timerFactory.Object);
        service.CheckForUpdateComplete += (sender, e) =>
        {
            lock (_reports)
            {
                _reports.Add(e);
            }
            _reported.Set();
        };
        return service;
    }

    private void ServeDownload()
    {
        _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
            .Returns(() => Download());
    }

    private static HttpResponseMessage Download()
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(
                File.OpenRead(Path.Combine("Resources", "file.gz")))
        };
        response.Content.Headers.Add("Content-MD5", DownloadMd5);
        return response;
    }

    /// <summary>
    /// Serves the download only to a request that names no date, or one
    /// before the date given, and lists the date of each request.
    /// </summary>
    private List<DateTimeOffset?> ServeModifiedSince(DateTime published)
    {
        var requested = new List<DateTimeOffset?>();
        _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
            .Returns((HttpRequestMessage request) =>
            {
                var since = request.Headers.IfModifiedSince;
                requested.Add(since);
                return since >= published ?
                    new HttpResponseMessage(HttpStatusCode.NotModified) :
                    Download();
            });
        return requested;
    }

    /// <summary>
    /// Waits for the watcher to report a check with the status given, then
    /// for any further events of the same write. A system can raise more
    /// than one event for a write, and the others are reported too.
    /// </summary>
    private void WaitForReports(AutoUpdateStatus expected)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(
            CheckTimeoutMilliseconds);
        while (DateTime.UtcNow < deadline)
        {
            _reported.Wait(deadline - DateTime.UtcNow);
            lock (_reports)
            {
                if (_reports.Any(r => r.Status == expected))
                {
                    break;
                }
                _reported.Reset();
            }
        }
        Thread.Sleep(WatcherSettleMilliseconds);
    }

    /// <summary>
    /// A newer file was loaded and reported as a success. Any other file
    /// left the engine alone and was reported as not needed.
    /// </summary>
    private void AssertOutcome(
        Mock<IOnPremiseAspectEngine> engine,
        AspectEngineDataFile file,
        bool loaded)
    {
        engine.Verify(
            e => e.RefreshData(file.Identifier),
            loaded ? Times.Once() : Times.Never());
        engine.As<IDataFilePublishedDateEngine>().Verify(r =>
            r.GetDataFilePublishedDate(file.Identifier, It.IsAny<string>()),
            Times.AtLeastOnce());
        lock (_reports)
        {
            Assert.IsNotEmpty(_reports, "No check was reported.");
            if (loaded)
            {
                Assert.IsTrue(_reports.Any(r =>
                    r.Status == AutoUpdateStatus.AUTO_UPDATE_SUCCESS));
            }
            else
            {
                Assert.IsTrue(_reports.All(r =>
                    r.Status == AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED));
            }
        }
    }
}
