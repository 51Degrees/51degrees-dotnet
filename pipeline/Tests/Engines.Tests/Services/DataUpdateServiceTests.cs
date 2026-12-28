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

using FiftyOne.Common.Wrappers.IO;
using FiftyOne.Pipeline.Engines.Configuration;
using FiftyOne.Pipeline.Engines.Exceptions;
using FiftyOne.Pipeline.Engines.FlowElements;
using FiftyOne.Pipeline.Engines.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FiftyOne.Common.TestHelpers;
using FiftyOne.Pipeline.Engines.Data;
using System.Collections.Generic;
using System.Linq;

using Microsoft.Extensions.Logging;
namespace FiftyOne.Pipeline.Engines.Tests.Services
{
    [TestClass]
    public class DataUpdateServiceTests
    {
        private TestLogger<DataUpdateService> _logger;
        private Mock<IFileSystem> _fileSystem;
        private Mock<IFileWrapper> _fileWrapper;
        private Mock<IDirectoryWrapper> _directoryWarpper;
        private Mock<Func<TimerCallback, object, TimeSpan, Timer>> _timerFactory;

        private Mock<MockHttpMessageHandler> _httpHandler;
        private HttpClient _httpClient;

        private int _ignoreWranings = 0;
        private int _ignoreErrors = 0;
        // The update callback fires on a threadpool thread. When the CI runner
        // runs many test assemblies in parallel the threadpool can be starved,
        // delaying the callback well past a few seconds. The wait short-circuits
        // as soon as the event fires, so a generous ceiling costs passing runs
        // nothing and only avoids spurious timeouts under load.
        private const int TEST_TIMEOUT_MS = 30000;
        // Only ends a test whose check for an update never ends.
        private const int LOGGER_UNLOCK_TIMEOUT_MS = 60000;
        // The polling interval in the timer race tests, long enough that no
        // timer fires while a test runs.
        private const int RACE_POLLING_SECONDS = 47;

        private bool _didDumpLogs;

        private DataUpdateService _dataUpdate;

        /// <summary>
        /// Initialise the test instance.
        /// </summary>
        [TestInitialize]
        public void Init()
        {
            // Create mocks
            _logger = new TestLogger<DataUpdateService>();
            _fileWrapper = new Mock<IFileWrapper>();
            _directoryWarpper = new Mock<IDirectoryWrapper>();
            _fileSystem = new Mock<IFileSystem>();
            _fileSystem.Setup(f => f.File).Returns(_fileWrapper.Object);
            _fileSystem.Setup(f => f.Directory).Returns(_directoryWarpper.Object);
            _timerFactory = new Mock<Func<TimerCallback, object, TimeSpan, Timer>>();

            // Create the HttpClient using the mock handler
            _httpHandler = new Mock<MockHttpMessageHandler>() { CallBase = true };
            _httpClient = new HttpClient(_httpHandler.Object);

            // Configure the mock handler to return an 'OK' status code.
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Callback((HttpRequestMessage request) =>
                {
                })
                .Returns(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StringContent("<empty />", Encoding.UTF8, "application/xml"),
                });            

            // Create the data update service
            _dataUpdate = new DataUpdateService(
                _logger,
                _httpClient,
                _fileSystem.Object,
                _timerFactory.Object);

            OnDataUpdateServiceCreated();
        }

        private void OnDataUpdateServiceCreated()
        {
            _dataUpdate.DebugLoggingEnabled = true;

            Func<string, Action> lockLoggerFor = reason => () =>
            {
                Console.WriteLine($"{DateTime.Now:O} Locking logger for {reason}");
                Monitor.Enter(_logger);
                Console.WriteLine($"{DateTime.Now:O} Locked logger for {reason}");
            };
            Func<string, Action> unlockLoggerFrom = reason => () =>
            {
                Console.WriteLine($"{DateTime.Now:O} Unlocking logger from {reason}");
                Monitor.Exit(_logger);
                Console.WriteLine($"{DateTime.Now:O} Unlocked logger from {reason}");
            };

            _dataUpdate.OnTimeredCheckForUpdateEntered += lockLoggerFor("timered CheckForUpdate");
            _dataUpdate.OnTimeredCheckForUpdateWillExit += unlockLoggerFrom("timered CheckForUpdate");

            _dataUpdate.OnDataFileUpdatedEntered += lockLoggerFor("DataFileUpdated");
            _dataUpdate.OnDataFileUpdatedWillExit += unlockLoggerFrom("DataFileUpdated");

            _didDumpLogs = false;
        }

        /// <summary>
        /// Cleanup and do any common asserts
        /// (e.g. checking no errors were logged)
        /// </summary>
        [TestCleanup]
        public void Cleanup()
        {
            // A check for an update that is still running has the logger's
            // lock, and dumping the logs waits for it.
            if (!_didDumpLogs)
            {
                DumpLoggerLogs();
            }
            _logger.AssertMaxErrors(_ignoreErrors);
            _logger.AssertMaxWarnings(_ignoreWranings);
        }

        private void DumpLoggerLogs()
        {
            Console.WriteLine($"[{DateTime.Now:O}] Trying to lock logger for {nameof(DumpLoggerLogs)}");
            if (Monitor.TryEnter(_logger, LOGGER_UNLOCK_TIMEOUT_MS))
            {
                Console.WriteLine($"[{DateTime.Now:O}] Did lock logger for {nameof(DumpLoggerLogs)}");
                try
                {
                    if (_didDumpLogs)
                    {
                        return;
                    }
                    _didDumpLogs = true;
                    foreach (var entry in _logger.ExtendedEntries)
                    {
                        Console.WriteLine($"[LOGGER LOGS] [{entry.Timestamp:O}] {entry.LogLevel} > {entry.Message} | {entry.Exception}");
                    }
                }
                finally
                {
                    Monitor.Exit(_logger);
                    Console.WriteLine($"[{DateTime.Now:O}] Unlocked logger for {nameof(DumpLoggerLogs)}");
                }
            }
            if (!_didDumpLogs)
            {
                Assert.Fail($"[{DateTime.Now:O}] Failed to lock {nameof(_logger)} in {LOGGER_UNLOCK_TIMEOUT_MS}ms");
            }
        }

        /// <summary>
        /// Check that an argument null exception is thrown if the
        /// configuration parameter is null
        /// </summary>
        [TestMethod]
        public void DataUpdateService_Register_Null()
        {
            Assert.ThrowsExactly<ArgumentNullException>(() =>
                _dataUpdate.RegisterDataFile(null));
        }

        /// <summary>
        /// A data source held in memory is updated by giving the service the
        /// new data, which the engine is given unchanged. With no file
        /// behind the data source, nothing is written to disk.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_UpdateFromMemory_GivesTheEngineTheData()
        {
            var engine = new Mock<IOnPremiseAspectEngine>();
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = new DataFileConfiguration()
                {
                    Identifier = "memory",
                    MemoryOnly = true,
                },
            };
            using var data = new MemoryStream(new byte[] { 1, 2, 3 });

            var status = _dataUpdate.UpdateFromMemory(file, data);

            Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_SUCCESS, status);
            engine.Verify(e => e.RefreshData("memory", data), Times.Once());
            _fileWrapper.Verify(
                f => f.WriteAllBytes(It.IsAny<string>(), It.IsAny<byte[]>()),
                Times.Never());
        }

        /// <summary>
        /// Check that a timer will be created with the default timing values
        /// if the AutomaticUpdatesEnabled property is set.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_Register_AutoUpdateDefaults()
        {
            // Arrange
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            var config = new DataFileConfiguration()
            {
                AutomaticUpdatesEnabled = true
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = config
            };
            engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);

            // Act
            _dataUpdate.RegisterDataFile(file);

            // Assert
            // Make sure the time interval is as expected
            _timerFactory.Verify(f => f(
                It.IsAny<TimerCallback>(),
                It.Is<object>(o => (o as AspectEngineDataFile) == file),
                It.Is<TimeSpan>(t => t.TotalSeconds >= Constants.DATA_FILE_DEFAULT_UPDATE_POLLING_SECONDS &&
                    t.TotalSeconds <= Constants.DATA_FILE_DEFAULT_UPDATE_POLLING_SECONDS +
                    Constants.DATA_FILE_DEFAULT_RANDOMISATION_SECONDS)));
        }

        /// <summary>
        /// Check that a timer will be created with the expected interval
        /// when the engine specifies an 'UpdateAvailableTime'
        /// </summary>
        [TestMethod]
        public void DataUpdateService_Register_AutoUpdateExpectedTime()
        {
            // Arrange
            TimeSpan testTime = TimeSpan.FromDays(1);
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            var config = new DataFileConfiguration()
            {
                AutomaticUpdatesEnabled = true,
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = config, 
                UpdateAvailableTime = DateTime.UtcNow.Add(testTime)
            };

            // Act
            // The service works the interval out at a moment between these
            // two, so they give its limits however long that takes.
            var before = DateTime.UtcNow;
            _dataUpdate.RegisterDataFile(file);
            var after = DateTime.UtcNow;

            // Assert
            // Make sure the time interval is as expected
            var minExpectedSeconds =
                (file.UpdateAvailableTime - after).TotalSeconds;
            var maxExpectedSeconds =
                (file.UpdateAvailableTime - before).TotalSeconds +
                config.MaxRandomisationSeconds;
            _timerFactory.Verify(f => f(
                It.IsAny<TimerCallback>(),
                It.Is<object>(o => (o as AspectEngineDataFile) == file),
                It.Is<TimeSpan>(t => t.TotalSeconds >= minExpectedSeconds &&
                    t.TotalSeconds <= maxExpectedSeconds)));
        }

        /// <summary>
        /// Check that a timer will be created with the expected timing 
        /// values if the interval property is set.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_Register_AutoUpdateConfiguredInterval()
        {
            // Arrange
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            var config = new DataFileConfiguration()
            {
                AutomaticUpdatesEnabled = true,
                PollingIntervalSeconds = 0
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = config,
            };

            // Act
            _dataUpdate.RegisterDataFile(file);

            // Assert
            // Make sure the time interval is as expected
            _timerFactory.Verify(f => f(
                It.IsAny<TimerCallback>(),
                It.Is<object>(o => (o as AspectEngineDataFile) == file),
                It.Is<TimeSpan>(t => t.TotalSeconds >= 0 &&
                    t.TotalSeconds <= Constants.DATA_FILE_DEFAULT_RANDOMISATION_SECONDS)));
        }

        /// <summary>
        /// Check that a timer will be created with the expected timing 
        /// values if the randomization property is set to zero.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_Register_AutoUpdateNoRandomisation()
        {
            // Arrange
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            var config = new DataFileConfiguration()
            {
                AutomaticUpdatesEnabled = true,
                MaxRandomisationSeconds = 0
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = config,
            };
            engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);

            // Act
            _dataUpdate.RegisterDataFile(file);

            // Assert
            // Make sure the time interval is as expected
            _timerFactory.Verify(f => f(
                It.IsAny<TimerCallback>(),
                It.Is<object>(o => (o as AspectEngineDataFile) == file),
                It.Is<TimeSpan>(t => t.TotalSeconds == Constants.DATA_FILE_DEFAULT_UPDATE_POLLING_SECONDS)));
        }

        /// <summary>
        /// Check that, if the same data file is registered twice, it will not
        /// result in two update timers being started.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_Register_AutoUpdateSameEngineTwice()
        {
            // Arrange
            // Configure the timer factory to return a timer that does 
            // nothing. This is needed so that the timer can be stored against
            // the configuration, otherwise the second call to register will
            // not know that the engine is already registered.
            _timerFactory.Setup(f => f(
                It.IsAny<TimerCallback>(),
                It.IsAny<object>(),
                It.IsAny<TimeSpan>()))
                .Returns(new Timer((o) => { }));

            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            var config = new DataFileConfiguration()
            {
                AutomaticUpdatesEnabled = true,
                MaxRandomisationSeconds = 0,
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = config,
            };

            // Act
            _dataUpdate.RegisterDataFile(file);
            _dataUpdate.RegisterDataFile(file);

            // Assert
            // Check that the timer factory was only called once.
            _timerFactory.Verify(f => f(
                It.IsAny<TimerCallback>(),
                It.IsAny<object>(),
                It.IsAny<TimeSpan>()), 
                Times.Once());
        }

        /// <summary>
        /// Check that enabling the FileSystemWatcher will create a watcher
        /// and assign it to the configuration object as expected, but only
        /// when automatic updates are enabled. AutomaticUpdatesEnabled is the
        /// master switch for all automatic update activity, so with it disabled
        /// no watcher is created even if FileSystemWatcherEnabled is true.
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void DataUpdateService_Register_FileSystemWatcher(bool autoUpdateEnabled)
        {
            // Arrange
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            string tempData = Path.GetTempFileName();
            try
            {
                var config = new DataFileConfiguration()
                {
                    FileSystemWatcherEnabled = true,
                    DataFilePath = tempData,
                    AutomaticUpdatesEnabled = autoUpdateEnabled
                };
                var file = new AspectEngineDataFile()
                {
                    Engine = engine.Object,
                    Configuration = config
                };

                // Act
                _dataUpdate.RegisterDataFile(file);

                // Assert
                if (autoUpdateEnabled)
                {
                    Assert.IsNotNull(file.FileWatcher,
                        "A file system watcher should be created when automatic " +
                        "updates are enabled.");
                }
                else
                {
                    Assert.IsNull(file.FileWatcher,
                        "No file system watcher should be created when automatic " +
                        "updates are disabled, as AutoUpdate is the master switch.");
                }
            }
            finally
            {
                // Make sure we tidy up the temp file.
                if (File.Exists(tempData)) { File.Delete(tempData); }
            }
        }

        /// <summary>
        /// A file system watcher set through the builder, or left at its
        /// default, is created only while automatic updates are enabled,
        /// because automatic updates are the master switch for all
        /// automatic update activity.
        /// </summary>
        [TestMethod]
        [DataRow(true, null, true)]
        [DataRow(false, null, false)]
        [DataRow(false, true, false)]
        [DataRow(true, true, true)]
        [DataRow(true, false, false)]
        public void DataUpdateService_Register_WatcherOnlyWithAutomaticUpdates(
            bool autoUpdate, bool? watcher, bool created)
        {
            var engine = new Mock<IOnPremiseAspectEngine>();
            string tempData = Path.GetTempFileName();
            try
            {
                var builder = new DataFileConfigurationBuilder()
                    .SetAutoUpdate(autoUpdate);
                if (watcher.HasValue)
                {
                    builder.SetDataFileSystemWatcher(watcher.Value);
                }
                var file = new AspectEngineDataFile()
                {
                    Engine = engine.Object,
                    Configuration = builder.Build(tempData, false),
                };

                _dataUpdate.RegisterDataFile(file);

                Assert.AreEqual(
                    created,
                    file.FileWatcher != null,
                    $"With automatic updates {autoUpdate} and the watcher " +
                    $"set to '{watcher}', a watcher should " +
                    (created ? "" : "not ") + "be created.");
                file.Dispose();
            }
            finally
            {
                if (File.Exists(tempData)) { File.Delete(tempData); }
            }
        }

        /// <summary>
        /// A file system watcher that cannot be created, here because the
        /// folder of the data file is not there, does not stop the data
        /// file being registered. The engine goes on with its data, and one
        /// warning names the file.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_Register_WatcherNotCreated_Warns()
        {
            // The one warning is the one expected.
            _ignoreWranings = 1;
            var engine = new Mock<IOnPremiseAspectEngine>();
            var missing = Path.Combine(
                Path.GetTempPath(),
                Guid.NewGuid().ToString("N"),
                "data.hash");
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = new DataFileConfiguration()
                {
                    FileSystemWatcherEnabled = true,
                    DataFilePath = missing,
                    AutomaticUpdatesEnabled = true,
                },
            };

            _dataUpdate.RegisterDataFile(file);

            Assert.IsNull(file.FileWatcher);
            Assert.AreEqual(
                1,
                _logger.WarningEntries.Count(w => w.Contains(missing)),
                "One warning should name the data file not watched.");
        }

        /// <summary>
        /// Check that the FileSystemWatcher works as expected.
        /// This is not great as we need to make use of the file system. 
        /// However, in this instance, the inclusion is justified by the 
        /// interplay between the FileSystemWatcher and the operating 
        /// system. 
        /// Running the test with the FileSystemWatcher mocked out 
        /// would be fairly meaningless as it would not include the
        /// unintuitive behavior of the watcher. e.g. raising multiple events
        /// for a single copy operation.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_UpdateFromWatcher()
        {
            // Arrange
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            string tempData = Path.GetTempFileName();
            try
            {
                var config = new DataFileConfiguration()
                {
                    FileSystemWatcherEnabled = true,
                    DataFilePath = tempData
                };
                var file = new AspectEngineDataFile()
                {
                    Engine = engine.Object,
                    Configuration = config
                };
                engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);

                _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(It.IsAny<string>()))
                    .Returns((string tempFile) => { return File.GetLastWriteTimeUtc(tempFile); });
                // Configure a ManualResetEvent to be set when processing
                // is complete.
                ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
                List<DataUpdateCompleteArgs> completeEventArgs = new List<DataUpdateCompleteArgs>();
                // The watcher raises its events on its own thread, and often
                // more than once for one copy, so the list is locked where it
                // is written and where it is read.
                _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
                {
                    lock (completeEventArgs)
                    {
                        completeEventArgs.Add(e);
                    }
                    completeFlag.Set();
                };

                // Act
                _dataUpdate.RegisterDataFile(file);
                string temp2 = Path.GetTempFileName();
                File.WriteAllText(temp2, "Testing");
                File.Copy(temp2, tempData, true);
                
                // Wait until processing is complete.
                completeFlag.Wait(TEST_TIMEOUT_MS);

                DumpLoggerLogs();
                
                //Wait until logging is done.

                // Assert
                Assert.IsTrue(completeFlag.IsSet, "The 'CheckForUpdateComplete' " +
                    "event was never fired");

                // TODO: Make sure `RefreshData` is called actually once regardless of microsecond fluctuations in the 3 change dates
                engine.Verify(e => e.RefreshData(config.Identifier), Times.AtLeastOnce());
                try
                {
                    engine.Verify(e => e.RefreshData(config.Identifier), Times.Once());
                }
                catch (MockException e)
                {
                    Assert.Inconclusive($"{nameof(IOnPremiseAspectEngine.RefreshData)} called more than once: {e}");
                }

                // FileSystemWatcher often fires multiple events for a single file.
                // As long as the update was successful once, the test is passed.
                lock (completeEventArgs)
                {
                    Assert.IsTrue(completeEventArgs.Any(e => e.Status == AutoUpdateStatus.AUTO_UPDATE_SUCCESS));
                }
            }
            finally
            {
                // Make sure we tidy up the temp file.
                //if (File.Exists(tempData)) { File.Delete(tempData); }
            }
        }

        /// <summary>
        /// This test is the same as the one above but creates a 'new' file 
        /// of around 1.6Gb in size. 
        /// This ensures that the watcher event handler logic still works 
        /// when the copy operation takes a long time.
        /// It is commented out by default as, even under good conditions,
        /// it takes 20+ seconds to run.
        /// </summary>
        //[TestMethod]
        //public void DataUpdateService_Update_FileSystemWatcher_LargeFile()
        //{
        //    // Arrange
        //    Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
        //    string tempData = Path.GetTempFileName();
        //    try
        //    {
        //        engine.Setup(e => e.DataFilePath).Returns(tempData);
        //        EngineDataUpdateConfiguration config = new EngineDataUpdateConfiguration()
        //        {
        //            FileSystemWatcherEnabled = true,
        //            Engine = engine.Object
        //        };
        //        _fileWrapper.Setup(w => w.GetCreationTimeUtc(It.IsAny<string>()))
        //            .Returns((string file) => { return File.GetCreationTimeUtc(file); });
        //        // Configure a ManualResetEvent to be set when processing
        //        // is complete.
        //        ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
        //        _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
        //        {
        //            completeFlag.Set();
        //        };

        //        // Act
        //        _dataUpdate.RegisterEngine(config);
        //        string temp2 = Path.GetTempFileName();
        //        using (var writer = File.CreateText(temp2))
        //        {
        //            for (int i = 0; i < 40000000; i++)
        //            {
        //                writer.Write("Thequickbrownfoxjumpsoverthelazydog");
        //            }
        //        }
        //        File.Copy(temp2, tempData, true);
        //        // Wait until processing is complete.
        //        completeFlag.Wait(TEST_TIMEOUT_MS);

        //        // Assert
        //        Assert.IsTrue(completeFlag.IsSet, "The 'CheckForUpdateComplete' " +
        //            "event was never fired");
        //        engine.Verify(e => e.RefreshData(), Times.Once());
        //    }
        //    finally
        //    {
        //        // Make sure we tidy up the temp file.
        //        if (File.Exists(tempData)) { File.Delete(tempData); }
        //    }
        //}

        /// <summary>
        /// Automatic check for updates. 
        /// File system check only.
        /// File is not new so nothing happens.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_UpdateFromFile_FileNotUpdated()
        {
            // Arrange
            ConfigureTimerImmediateCallback();
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            var config = new DataFileConfiguration()
            {
                AutomaticUpdatesEnabled = true,
                FileSystemWatcherEnabled = false
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = config
            };
            ConfigureFileNoUpdate(engine, file);
            // Configure a ManualResetEvent to be set when processing
            // is complete.
            ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
            DataUpdateCompleteArgs completeEventArgs = null;
            _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
            {
                completeEventArgs = e;
                completeFlag.Set();
            };

            // Act
            _dataUpdate.RegisterDataFile(file);
            // Wait until processing is complete.
            completeFlag.Wait(TEST_TIMEOUT_MS);

            DumpLoggerLogs();

            // Assert
            Assert.IsTrue(completeFlag.IsSet, "The 'CheckForUpdateComplete' " +
                "event was never fired");
            // Make sure that refresh is not called on the engine.
            engine.Verify(e => e.RefreshData(config.Identifier), Times.Never());
            // Verify that timer factory was only called once to 
            // set up the initial timer.
            _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Once());
            Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED, completeEventArgs.Status);
        }        

        /// <summary>
        /// Automatic check for updates. 
        /// File system check only.
        /// File is new, check engine refreshed and timer recreated.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_UpdateFromFile_FileUpdated()
        {
            // Arrange
            // Configure the timer to execute immediately. 
            // When subsequent timers are created, they will not execute.
            ConfigureTimerImmediateCallbackOnce();
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            var config = new DataFileConfiguration()
            {
                AutomaticUpdatesEnabled = true,
                FileSystemWatcherEnabled = false
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = config
            };
            ConfigureFileUpdate(engine, file);
            // Configure a ManualResetEvent to be set when processing
            // is complete.
            ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
            DataUpdateCompleteArgs completeEventArgs = null;
            _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
            {
                completeEventArgs = e;
                completeFlag.Set();
            };

            // Act
            _dataUpdate.RegisterDataFile(file);
            // Wait until processing is complete.
            completeFlag.Wait(TEST_TIMEOUT_MS);

            DumpLoggerLogs();

            // Assert
            Assert.IsTrue(completeFlag.IsSet, "The 'CheckForUpdateComplete' " +
                "event was never fired");
            // Make sure that refresh is not called on the engine.
            engine.Verify(e => e.RefreshData(config.Identifier), Times.Once());
            // Verify that timer factory was called twice. Once for the 
            // initial timer and again after the update was complete.
            _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Exactly(2));
            Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_SUCCESS, completeEventArgs.Status);
        }

        /// <summary>
        /// A check that applies an update and starts before registration
        /// has stored its timer must still leave the next check's timer
        /// stored.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_UpdateFromFile_FileUpdated_CheckBeforeTimerStored()
        {
            using (var race = new TimerRace())
            {
                // Arrange
                ConfigureTimerRace(race);
                Mock<IOnPremiseAspectEngine> engine =
                    new Mock<IOnPremiseAspectEngine>();
                var config = new DataFileConfiguration()
                {
                    AutomaticUpdatesEnabled = true,
                    FileSystemWatcherEnabled = false
                };
                var file = new RaceDataFile(race)
                {
                    Engine = engine.Object,
                    Configuration = config
                };
                ConfigureFileUpdate(engine, file);

                // Act
                _dataUpdate.RegisterDataFile(file);
                race.RegistrationReturned(file);
                race.WaitForCheck();

                // Assert
                race.AssertOrderForced();
                engine.Verify(e => e.RefreshData(config.Identifier),
                    Times.Once());
                Assert.AreEqual(2, race.TimersCreated,
                    "Timers created." + race.Events);
                Assert.AreSame(race.Next, file.Timer,
                    "The timer stored is not the next check's." +
                    race.Events);
            }
        }

        /// <summary>
        /// A check that finds no update and starts before registration has
        /// stored its timer must still set the stored timer to run the next
        /// check. A check whose download fails takes the same path, the
        /// retry after a 429 response among them.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_UpdateFromFile_FileNotUpdated_CheckBeforeTimerStored()
        {
            using (var race = new TimerRace())
            {
                // Arrange
                ConfigureTimerRace(race);
                Mock<IOnPremiseAspectEngine> engine =
                    new Mock<IOnPremiseAspectEngine>();
                var config = new DataFileConfiguration()
                {
                    AutomaticUpdatesEnabled = true,
                    FileSystemWatcherEnabled = false,
                    PollingIntervalSeconds = RACE_POLLING_SECONDS,
                    MaxRandomisationSeconds = 0
                };
                var file = new RaceDataFile(race)
                {
                    Engine = engine.Object,
                    Configuration = config
                };
                ConfigureFileNoUpdate(engine, file);

                // Act
                _dataUpdate.RegisterDataFile(file);
                race.RegistrationReturned(file);
                race.WaitForCheck();

                // Assert
                race.AssertOrderForced();
                engine.Verify(e => e.RefreshData(config.Identifier),
                    Times.Never());
                Assert.AreEqual(1, race.TimersCreated,
                    "Timers created." + race.Events);
                Assert.AreSame(race.First, file.Timer,
                    "The timer stored is not the first one." + race.Events);
                Assert.AreEqual(
                    TimeSpan.FromSeconds(RACE_POLLING_SECONDS),
                    GetTimerDueTime(file.Timer),
                    "The timer stored is not set to run the next check." +
                    race.Events);
            }
        }

        /// <summary>
        /// Unregistering a data file must stop its update timer, so that
        /// the file is not checked again.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_Unregister_StopsTimer()
        {
            var timers = ConfigureInertTimers();
            try
            {
                var file = CreateAutoUpdateFile();
                _dataUpdate.RegisterDataFile(file);
                Assert.AreEqual(1, timers.Count, "Timers created.");
                Assert.IsNotNull(file.Timer, "No timer after registering.");

                // Act
                _dataUpdate.UnRegisterDataFile(file);

                // Assert
                Assert.IsNull(file.Timer,
                    "The timer is still stored after unregistering.");
            }
            finally
            {
                timers.ForEach(t => t.Dispose());
            }
        }

        /// <summary>
        /// A check that is running when its data file is disposed
        /// registers the file again, which must not create a timer.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_Register_DisposedFile_CreatesNoTimer()
        {
            var timers = ConfigureInertTimers();
            try
            {
                var file = CreateAutoUpdateFile();
                _dataUpdate.RegisterDataFile(file);
                file.Dispose();

                // Act
                _dataUpdate.RegisterDataFile(file);

                // Assert
                Assert.AreEqual(1, timers.Count,
                    "A timer was created for a disposed data file.");
                Assert.IsNull(file.Timer,
                    "A timer is stored on a disposed data file.");
                Assert.IsFalse(file.IsRegistered,
                    "A disposed data file was registered again.");
            }
            finally
            {
                timers.ForEach(t => t.Dispose());
            }
        }

        /// <summary>
        /// A logger that disposes a data file when the service logs that
        /// it is registering the file, which is after the service's first
        /// check that the file is not disposed.
        /// </summary>
        private sealed class DisposeOnRegisterLogger : ILogger<DataUpdateService>
        {
            private readonly AspectEngineDataFile _file;

            public DisposeOnRegisterLogger(AspectEngineDataFile file)
            {
                _file = file;
            }

            public IDisposable BeginScope<TState>(TState state) => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception exception,
                Func<TState, Exception, string> formatter)
            {
                if (formatter(state, exception).Contains(
                    "Registering file with auto update service"))
                {
                    _file.Dispose();
                }
            }
        }

        /// <summary>
        /// A data file disposed while it is being registered, after the
        /// service's first check that it is not disposed, gets no timer
        /// and no file watcher, and is not kept in the service's list of
        /// data files.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_Register_DisposedDuringRegistration_NotKept()
        {
            var timers = ConfigureInertTimers();
            var dataFilePath = Path.GetTempFileName();
            var file = new AspectEngineDataFile()
            {
                Engine = new Mock<IOnPremiseAspectEngine>().Object,
                Configuration = new DataFileConfiguration()
                {
                    AutomaticUpdatesEnabled = true,
                    FileSystemWatcherEnabled = true,
                    DataFilePath = dataFilePath,
                    PollingIntervalSeconds = RACE_POLLING_SECONDS,
                    MaxRandomisationSeconds = 0
                }
            };
            var service = new DataUpdateService(
                new DisposeOnRegisterLogger(file),
                _httpClient,
                _fileSystem.Object,
                _timerFactory.Object);
            try
            {
                // Act
                service.RegisterDataFile(file);

                // Assert
                var list = (List<AspectEngineDataFile>)typeof(DataUpdateService)
                    .GetField("_configurations",
                        System.Reflection.BindingFlags.NonPublic |
                        System.Reflection.BindingFlags.Instance)
                    .GetValue(service);
                lock (list)
                {
                    Assert.IsFalse(list.Contains(file),
                        "A data file disposed while it was being registered " +
                        "is kept in the service's list.");
                }
                Assert.IsNull(file.Timer,
                    "A timer is stored on a disposed data file.");
                Assert.IsNull(file.FileWatcher,
                    "A file watcher is stored on a disposed data file.");
            }
            finally
            {
                file.FileWatcher?.Dispose();
                timers.ForEach(t => t.Dispose());
                File.Delete(dataFilePath);
            }
        }

        /// <summary>
        /// A data file disposed while it is being registered, after the
        /// service's first check, gets no check on start-up.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_Register_DisposedDuringRegistration_NoStartUpCheck()
        {
            var timers = ConfigureInertTimers();
            // An engine with a temporary folder and a data file path, so a
            // check on start-up would reach the data update URL.
            var engine = new Mock<IOnPremiseAspectEngine>();
            engine.Setup(e => e.TempDataDirPath).Returns(Path.GetTempPath());
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = new DataFileConfiguration()
                {
                    AutomaticUpdatesEnabled = true,
                    UpdateOnStartup = true,
                    DataUpdateUrl = @"http://www.test.com",
                    DataFilePath = Path.Combine(
                        Path.GetTempPath(), Guid.NewGuid().ToString("N")),
                    FileSystemWatcherEnabled = false,
                    PollingIntervalSeconds = RACE_POLLING_SECONDS,
                    MaxRandomisationSeconds = 0
                }
            };
            var service = new DataUpdateService(
                new DisposeOnRegisterLogger(file),
                _httpClient,
                _fileSystem.Object,
                _timerFactory.Object);
            try
            {
                // Act
                try
                {
                    service.RegisterDataFile(file);
                }
                catch (DataUpdateException)
                {
                    // A check that ran on the disposed file can fail, which
                    // the assertion below reports more plainly.
                }

                // Assert
                _httpHandler.Verify(
                    h => h.Send(It.IsAny<HttpRequestMessage>()),
                    Times.Never(),
                    "A check on start-up ran for a data file disposed while " +
                    "it was being registered.");
            }
            finally
            {
                timers.ForEach(t => t.Dispose());
            }
        }

        /// <summary>
        /// The random delay added to the polling interval must be safe to
        /// calculate on several timer threads at once. A random number
        /// generator used unsafely returns the same value to different
        /// threads, which is counted here as a duplicate. The delay range
        /// is large enough that duplicates by chance are few.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_IntervalRandomisation_ThreadSafe()
        {
            const int threads = 4;
            const int perThread = 50000;
            const int allowedDuplicates = 100;
            var randomise = (Func<TimeSpan, IDataFileConfiguration, TimeSpan>)
                Delegate.CreateDelegate(
                    typeof(Func<TimeSpan, IDataFileConfiguration, TimeSpan>),
                    _dataUpdate,
                    typeof(DataUpdateService).GetMethod(
                        "ApplyIntervalRandomisation",
                        System.Reflection.BindingFlags.NonPublic |
                        System.Reflection.BindingFlags.Instance));
            var config = new DataFileConfiguration()
            {
                MaxRandomisationSeconds = int.MaxValue
            };
            var results = new TimeSpan[threads][];
            using (var start = new ManualResetEventSlim(false))
            {
                var tasks = Enumerable.Range(0, threads).Select(t =>
                    Task.Factory.StartNew(() =>
                    {
                        var values = new TimeSpan[perThread];
                        start.Wait();
                        for (int i = 0; i < perThread; i++)
                        {
                            values[i] = randomise(TimeSpan.Zero, config);
                        }
                        results[t] = values;
                    }, TaskCreationOptions.LongRunning)).ToArray();

                // Act
                start.Set();
                Assert.IsTrue(Task.WaitAll(tasks, TEST_TIMEOUT_MS),
                    "The threads did not finish.");
            }

            // Assert
            var all = results.SelectMany(r => r).ToArray();
            int duplicates = all.Length - all.Distinct().Count();
            Assert.IsTrue(duplicates <= allowedDuplicates,
                $"{duplicates} of {all.Length} random delays repeated " +
                $"another, where at most {allowedDuplicates} are expected " +
                "by chance.");
        }

        /// <summary>
        /// Make the timer factory create timers that never fire.
        /// </summary>
        /// <returns>The timers it creates, to be disposed by the test.</returns>
        private List<Timer> ConfigureInertTimers()
        {
            var timers = new List<Timer>();
            _timerFactory.Setup(f => f(
                It.IsAny<TimerCallback>(),
                It.IsAny<object>(),
                It.IsAny<TimeSpan>()))
                .Returns(() =>
                {
                    var timer = new Timer(_ => { }, null,
                        Timeout.Infinite, Timeout.Infinite);
                    timers.Add(timer);
                    return timer;
                });
            return timers;
        }

        private static AspectEngineDataFile CreateAutoUpdateFile()
        {
            return new AspectEngineDataFile()
            {
                Engine = new Mock<IOnPremiseAspectEngine>().Object,
                Configuration = new DataFileConfiguration()
                {
                    AutomaticUpdatesEnabled = true,
                    FileSystemWatcherEnabled = false,
                    PollingIntervalSeconds = RACE_POLLING_SECONDS,
                    MaxRandomisationSeconds = 0
                }
            };
        }

        /// <summary>
        /// Configure the engine to have a temp path but no temp file.
        /// Therefore file system check will not occur but URL check will.
        /// Configure HTTP handler to return 'NotModified' 
        /// (i.e. no update is available)
        /// </summary>
        [TestMethod]
        public void DataUpdateService_UpdateFromUrl_NoUpdate()
        {
            // Arrange
            ConfigureTimerImmediateCallback();
            ConfigureHttpNoUpdateAvailable();
            // Getting no data from the URL will cause an error to be logged
            // so we need to ignore this
            _ignoreWranings = 1;

            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            string tempPath = Path.GetTempPath();
            engine.Setup(e => e.TempDataDirPath).Returns(tempPath);
            var config = new DataFileConfiguration()
            {
                AutomaticUpdatesEnabled = true,
                DataUpdateUrl = @"http://www.test.com",
                DataFilePath = "test.dat",
                FileSystemWatcherEnabled = false
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = config
            };
            engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);
            // Configure a ManualResetEvent to be set when processing
            // is complete.
            ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
            DataUpdateCompleteArgs completeEventArgs = null;
            _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
            {
                completeEventArgs = e;
                completeFlag.Set();
            };

            // Act
            _dataUpdate.RegisterDataFile(file);
            // Wait until processing is complete.
            completeFlag.Wait(TEST_TIMEOUT_MS);

            DumpLoggerLogs();

            // Assert
            Assert.IsTrue(completeFlag.IsSet, "The 'CheckForUpdateComplete' " +
                "event was never fired");
            _httpHandler.Verify(h => h.Send(It.IsAny<HttpRequestMessage>()), Times.Once());
            // Make sure engine was not refreshed
            engine.Verify(e => e.RefreshData(config.Identifier), Times.Never());
            Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED, completeEventArgs.Status);
        }

        /// <summary>
        /// A stream that gives the first bytes of a body and then fails, as
        /// a download does when the connection drops before the body ends.
        /// </summary>
        private sealed class CutShortStream : MemoryStream
        {
            internal const string FailureText = "The body ended early.";

            public CutShortStream(byte[] body, int length)
                : base(body, 0, length)
            {
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                var read = base.Read(buffer, offset, count);
                if (read == 0)
                {
                    throw new IOException(FailureText);
                }
                return read;
            }

            public override int Read(Span<byte> buffer)
            {
                var read = base.Read(buffer);
                if (read == 0)
                {
                    throw new IOException(FailureText);
                }
                return read;
            }

            public override Task<int> ReadAsync(
                byte[] buffer, int offset, int count,
                CancellationToken cancellationToken) =>
                Task.FromResult(Read(buffer, offset, count));

            public override ValueTask<int> ReadAsync(
                Memory<byte> buffer,
                CancellationToken cancellationToken = default) =>
                new ValueTask<int>(Read(buffer.Span));
        }

        /// <summary>
        /// A stream that gives the first bytes of a body and then gives
        /// nothing more until it is released, as a download does when the
        /// server stops sending without closing the connection. A read that
        /// is cancelled ends at once.
        /// </summary>
        private sealed class StallingStream : MemoryStream
        {
            private readonly ManualResetEventSlim _release;

            public StallingStream(
                byte[] body, int length, ManualResetEventSlim release)
                : base(body, 0, length)
            {
                _release = release;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                var read = base.Read(buffer, offset, count);
                if (read == 0)
                {
                    _release.Wait();
                }
                return read;
            }

            public override async Task<int> ReadAsync(
                byte[] buffer, int offset, int count,
                CancellationToken cancellationToken)
            {
                var read = base.Read(buffer, offset, count);
                if (read == 0)
                {
                    await Task.Run(
                        () => _release.Wait(cancellationToken),
                        cancellationToken);
                }
                return read;
            }

            public override async ValueTask<int> ReadAsync(
                Memory<byte> buffer,
                CancellationToken cancellationToken = default)
            {
                var read = base.Read(buffer.Span);
                if (read == 0)
                {
                    await Task.Run(
                        () => _release.Wait(cancellationToken),
                        cancellationToken);
                }
                return read;
            }
        }

        /// <summary>
        /// The client's timeout, in seconds, in the test of a download
        /// whose body stops arriving.
        /// </summary>
        private const int STALL_CLIENT_TIMEOUT_SECONDS = 1;

        /// <summary>
        /// A download whose body stops arriving ends when no bytes have
        /// arrived for the client's timeout, and is reported as the failure
        /// to access the data update service with status
        /// AUTO_UPDATE_HTTPS_ERR. Waiting for ever would leave the check
        /// unfinished, and the data updates specification says "A failure
        /// MUST NOT stop later checks for updates".
        /// </summary>
        [TestMethod]
        public void DataUpdateService_UpdateFromUrl_BodyStopsArriving()
        {
            // Arrange
            _httpClient = new HttpClient(_httpHandler.Object)
            {
                Timeout = TimeSpan.FromSeconds(STALL_CLIENT_TIMEOUT_SECONDS)
            };
            ConfigureRealFileSystem();
            ConfigureTimerImmediateCallbackOnce();
            var body = File.ReadAllBytes(@"Resources/file.gz");
            using (var release = new ManualResetEventSlim(false))
            {
                _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                    .Returns(() => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                    {
                        Content = new StreamContent(
                            new StallingStream(body, body.Length / 2, release)),
                    });
                ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
                DataUpdateCompleteArgs completeEventArgs = null;
                _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
                {
                    completeEventArgs = e;
                    completeFlag.Set();
                };

                Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
                string tempPath = Path.GetTempPath();
                string dataFile = Path.GetTempFileName();
                if (File.Exists(dataFile)) { File.Delete(dataFile); }
                try
                {
                    engine.Setup(e => e.TempDataDirPath).Returns(tempPath);
                    var config = new DataFileConfiguration()
                    {
                        AutomaticUpdatesEnabled = true,
                        DataUpdateUrl = @"http://www.test.com",
                        DataFilePath = dataFile,
                        VerifyMd5 = false,
                        DecompressContent = true,
                        FileSystemWatcherEnabled = false,
                        VerifyModifiedSince = false,
                        UpdateOnStartup = false
                    };
                    var file = new AspectEngineDataFile()
                    {
                        Engine = engine.Object,
                        Configuration = config
                    };
                    engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);

                    // Act
                    _dataUpdate.RegisterDataFile(file);
                    completeFlag.Wait(TEST_TIMEOUT_MS);

                    DumpLoggerLogs();

                    // Assert
                    Assert.IsTrue(completeFlag.IsSet, "The check did not end " +
                        "when the body stopped arriving.");
                    engine.Verify(e => e.RefreshData(config.Identifier), Times.Never());
                    Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_HTTPS_ERR, completeEventArgs.Status);
                    _ignoreErrors = 1;
                    var errors = _logger.ExtendedEntries
                        .Where(e => e.LogLevel == LogLevel.Error)
                        .ToList();
                    Assert.AreEqual(1, errors.Count);
                    Assert.AreEqual("Error during check for data update", errors[0].Message);
                    var error = errors[0].Exception as DataUpdateException;
                    Assert.IsNotNull(error, "The error logged is not a DataUpdateException.");
                    Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_HTTPS_ERR, error.Status);
                    StringAssert.Matches(error.Message, new System.Text.RegularExpressions.Regex(
                        "^Error accessing data update service at '[^']+' for engine '[^']*'$"));
                    Assert.IsNotNull(error.InnerException, "The cause is not attached.");
                }
                finally
                {
                    release.Set();
                    if (File.Exists(dataFile)) { File.Delete(dataFile); }
                }
            }
        }

        /// <summary>
        /// A download whose body ends early is reported as the failure to
        /// access the data update service, the first row of the Errors
        /// table in the data updates specification. The status is
        /// AUTO_UPDATE_HTTPS_ERR, and the service logs one entry at Error,
        /// "Error during check for data update", with an error attached
        /// that carries that row's message and the cause.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_UpdateFromUrl_BodyEndsEarly()
        {
            // Arrange
            ConfigureRealFileSystem();
            ConfigureTimerImmediateCallbackOnce();
            var body = File.ReadAllBytes(@"Resources/file.gz");
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Returns(() => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StreamContent(
                        new CutShortStream(body, body.Length / 2)),
                });
            ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
            DataUpdateCompleteArgs completeEventArgs = null;
            _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
            {
                completeEventArgs = e;
                completeFlag.Set();
            };

            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            string tempPath = Path.GetTempPath();
            string dataFile = Path.GetTempFileName();
            if (File.Exists(dataFile)) { File.Delete(dataFile); }
            try
            {
                engine.Setup(e => e.TempDataDirPath).Returns(tempPath);
                var config = new DataFileConfiguration()
                {
                    AutomaticUpdatesEnabled = true,
                    DataUpdateUrl = @"http://www.test.com",
                    DataFilePath = dataFile,
                    VerifyMd5 = false,
                    DecompressContent = true,
                    FileSystemWatcherEnabled = false,
                    VerifyModifiedSince = false,
                    UpdateOnStartup = false
                };
                var file = new AspectEngineDataFile()
                {
                    Engine = engine.Object,
                    Configuration = config
                };
                engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);

                // Act
                _dataUpdate.RegisterDataFile(file);
                completeFlag.Wait(TEST_TIMEOUT_MS);

                DumpLoggerLogs();

                // Assert
                Assert.IsTrue(completeFlag.IsSet, "The 'CheckForUpdateComplete' " +
                    "event was never fired");
                engine.Verify(e => e.RefreshData(config.Identifier), Times.Never());
                Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_HTTPS_ERR, completeEventArgs.Status);
                _ignoreErrors = 1;
                var errors = _logger.ExtendedEntries
                    .Where(e => e.LogLevel == LogLevel.Error)
                    .ToList();
                Assert.AreEqual(1, errors.Count);
                Assert.AreEqual("Error during check for data update", errors[0].Message);
                var error = errors[0].Exception as DataUpdateException;
                Assert.IsNotNull(error, "The error logged is not a DataUpdateException.");
                Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_HTTPS_ERR, error.Status);
                StringAssert.Matches(error.Message, new System.Text.RegularExpressions.Regex(
                    "^Error accessing data update service at '[^']+' for engine '[^']*'$"));
                Assert.IsNotNull(error.InnerException, "The cause is not attached.");
                StringAssert.Contains(error.InnerException.ToString(), CutShortStream.FailureText);
            }
            finally
            {
                if (File.Exists(dataFile)) { File.Delete(dataFile); }
            }
        }

        /// <summary>
        /// The size of the client's buffer for a response body, in bytes,
        /// in the test that a download is not read into memory first. It is
        /// smaller than Resources/file.gz, which is 35 bytes.
        /// </summary>
        private const int SMALL_RESPONSE_BUFFER_BYTES = 16;

        /// <summary>
        /// A download larger than the client's buffer for a response body
        /// still updates the data file, because the body is copied to the
        /// temporary file as it arrives rather than read into memory first.
        /// A data file served in one piece larger than that buffer, which is
        /// 2 GB by default, could otherwise never be updated.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_UpdateFromUrl_BodyLargerThanBuffer()
        {
            // Arrange
            _httpClient = new HttpClient(_httpHandler.Object)
            {
                MaxResponseContentBufferSize = SMALL_RESPONSE_BUFFER_BYTES
            };
            ConfigureRealFileSystem();
            ConfigureTimerImmediateCallbackOnce();
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Returns(() => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StreamContent(File.OpenRead(@"Resources/file.gz")),
                });
            ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
            DataUpdateCompleteArgs completeEventArgs = null;
            _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
            {
                completeEventArgs = e;
                completeFlag.Set();
            };

            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            string tempPath = Path.GetTempPath();
            string dataFile = Path.GetTempFileName();
            if (File.Exists(dataFile)) { File.Delete(dataFile); }
            try
            {
                engine.Setup(e => e.TempDataDirPath).Returns(tempPath);
                var config = new DataFileConfiguration()
                {
                    AutomaticUpdatesEnabled = true,
                    DataUpdateUrl = @"http://www.test.com",
                    DataFilePath = dataFile,
                    VerifyMd5 = false,
                    DecompressContent = true,
                    FileSystemWatcherEnabled = false,
                    VerifyModifiedSince = false
                };
                var file = new AspectEngineDataFile()
                {
                    Engine = engine.Object,
                    Configuration = config
                };
                engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);

                // Act
                _dataUpdate.RegisterDataFile(file);
                completeFlag.Wait(TEST_TIMEOUT_MS);

                DumpLoggerLogs();

                // Assert
                Assert.IsTrue(completeFlag.IsSet, "The 'CheckForUpdateComplete' " +
                    "event was never fired");
                Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_SUCCESS, completeEventArgs.Status,
                    "A body larger than the client's buffer did not update the data file.");
                engine.Verify(e => e.RefreshData(config.Identifier), Times.Once());
            }
            finally
            {
                if (File.Exists(dataFile)) { File.Delete(dataFile); }
            }
        }

        /// <summary>
        /// Configure the engine to have a temp path but no temp file.
        /// Therefore file system check will not occur but URL check will.
        /// Configure HTTP handler to return an update.
        /// </summary>
        /// <remarks>
        /// This test writes to and reads from the file system temp path.
        /// This is required in this case in order to fully test the 
        /// interaction between the various temp files that are required.
        /// </remarks>
        [TestMethod]
        public void DataUpdateService_UpdateFromUrl_UpdateAvailable()
        {
            // Arrange
            // For this test we want to use the real FileWrapper to allow
            // the test to perform file system read/write operations.
            IFileSystem fileSystem = ConfigureRealFileSystem();
            // Configure the timer to execute immediately. 
            // When subsequent timers are created, they will not execute.
            ConfigureTimerImmediateCallbackOnce();

            // Configure the mock HTTP handler to return the test data file
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Callback((HttpRequestMessage request) =>
                {
                })
                .Returns(() => {
                    // MD5 for data was calculated and verified using 
                    // https://md5file.com/calculator
                    // http://onlinemd5.com/
                    string md5 = "08527dcbdd437e7fa6c084423d06dba6";

                    var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                    {
                        Content = new StreamContent(File.OpenRead(@"Resources/file.gz")),
                    };

                    response.Content.Headers.Add("Content-MD5", md5);
                    return response;
                });
            // Configure a ManualResetEvent to be set when processing
            // is complete.
            ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
            DataUpdateCompleteArgs completeEventArgs = null;
            _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
            {
                completeEventArgs = e;
                completeFlag.Set();
            };

            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            string tempPath = Path.GetTempPath();
            string dataFile = Path.GetTempFileName();
            if (File.Exists(dataFile)) { File.Delete(dataFile); }
            try
            {
                // Configure the engine to return the relevant paths.
                engine.Setup(e => e.TempDataDirPath).Returns(tempPath);
                var config = new DataFileConfiguration()
                {
                    AutomaticUpdatesEnabled = true,
                    DataUpdateUrl = @"http://www.test.com",
                    DataFilePath = dataFile,
                    VerifyMd5 = true,
                    DecompressContent = true,
                    FileSystemWatcherEnabled = false,
                    VerifyModifiedSince = false
                };
                var file = new AspectEngineDataFile()
                {
                    Engine = engine.Object,
                    Configuration = config
                };
                engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);

                // Act
                _dataUpdate.RegisterDataFile(file);
                // Wait until processing is complete.
                completeFlag.Wait(TEST_TIMEOUT_MS);

                DumpLoggerLogs();

                // Assert
                Assert.IsTrue(completeFlag.IsSet, "The 'CheckForUpdateComplete' " +
                    "event was never fired");
                _httpHandler.Verify(h => h.Send(It.IsAny<HttpRequestMessage>()), Times.Once());
                // Make sure engine was refreshed
                engine.Verify(e => e.RefreshData(config.Identifier), Times.Once());
                // The timer factory should have been called twice, once for
                // the initial registration and again after the update was
                // applied to the engine.
                _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(), 
                    It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Exactly(2));
                Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_SUCCESS, completeEventArgs.Status);
            }
            finally
            {
                if (File.Exists(dataFile)) { File.Delete(dataFile); }
            }
        }

        /// <summary>
        /// Configure the engine to have a temp path but no temp file.
        /// Therefore file system check will not occur but URL check will.
        /// Configure HTTP handler to return an update but with the wrong MD5 
        /// hash.
        /// </summary>
        /// <remarks>
        /// This test writes to and reads from the file system temp path.
        /// This is required in this case in order to fully test the 
        /// interaction between the various temp files that are required.
        /// </remarks>
        [TestMethod]
        public void DataUpdateService_UpdateFromUrl_MD5Invalid()
        {
            // Arrange
            // For this test we want to use the real FileWrapper to allow
            // the test to perform file system read/write operations.
            IFileSystem fileSystem = ConfigureRealFileSystem();
            // Configure the timer to execute immediately. 
            // When subsequent timers are created, they will not execute.
            ConfigureTimerImmediateCallbackOnce();

            // Configure the mock HTTP handler to return the test data file
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Callback((HttpRequestMessage request) =>
                {
                })
                .Returns(() => {
                    string md5 = "08527dcbdd437e7fa6c084423d06dba0";

                    var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                    {
                        Content = new StreamContent(File.OpenRead(@"Resources/file.gz")),
                    };

                    response.Content.Headers.Add("Content-MD5", md5);
                    return response;
                });
            // Configure a ManualResetEvent to be set when processing
            // is complete.
            ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
            DataUpdateCompleteArgs completeEventArgs = null;
            _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
            {
                completeEventArgs = e;
                completeFlag.Set();
            };

            // Set when the check on the timer's thread has nothing left to do.
            ManualResetEventSlim checkEnded = new ManualResetEventSlim(false);
            _dataUpdate.OnTimeredCheckForUpdateWillExit += checkEnded.Set;

            // The invalid MD5 will cause an error to be logged so we want
            // to ignore this
            _ignoreErrors = 1;

            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            string tempPath = Path.GetTempPath();
            string dataFile = Path.GetTempFileName();
            try
            {
                // Configure the engine to return the relevant paths.
                engine.Setup(e => e.TempDataDirPath).Returns(tempPath);
                var config = new DataFileConfiguration()
                {
                    AutomaticUpdatesEnabled = true,
                    DataUpdateUrl = @"http://www.test.com",
                    DataFilePath = dataFile,
                    VerifyMd5 = true,
                    FileSystemWatcherEnabled = false
                };
                var file = new AspectEngineDataFile()
                {
                    Engine = engine.Object,
                    Configuration = config
                };
                engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);

                // Act
                _dataUpdate.RegisterDataFile(file);
                // Wait until processing is complete.
                completeFlag.Wait(TEST_TIMEOUT_MS);
                Assert.IsTrue(checkEnded.Wait(TEST_TIMEOUT_MS),
                    "The check for an update did not end.");

                DumpLoggerLogs();

                // Assert
                Assert.IsTrue(completeFlag.IsSet, "The 'CheckForUpdateComplete' " +
                    "event was never fired");
                _httpHandler.Verify(h => h.Send(It.IsAny<HttpRequestMessage>()), Times.Once());
                // Make sure engine was not refreshed
                engine.Verify(e => e.RefreshData(config.Identifier), Times.Never());
                // The timer factory should only be called once when the engine
                // is registered. As the update fails, the timer will be reset
                // rather than creating a new one with new data.
                _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                    It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Once());
                Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_ERR_MD5_VALIDATION_FAILED, completeEventArgs.Status);
            }
            finally
            {
                if (File.Exists(dataFile)) { File.Delete(dataFile); }
            }
        }



        /// <summary>
        /// Configure the engine to have a temp path but no temp file.
        /// Therefore file system check will not occur but URL check will.
        /// Configure HTTP handler to return an exception and ensure it 
        /// is handled correctly.
        /// </summary>
        /// <remarks>
        /// This test writes to and reads from the file system temp path.
        /// This is required in this case in order to fully test the 
        /// interaction between the various temp files that are required.
        /// </remarks>
        [TestMethod]
        public void DataUpdateService_UpdateFromUrl_HttpException()
        {
            // Arrange
            // For this test we want to use the real FileWrapper to allow
            // the test to perform file system read/write operations.
            IFileSystem fileSystem = ConfigureRealFileSystem();
            // Configure the timer to execute immediately. 
            // When subsequent timers are created, they will not execute.
            ConfigureTimerImmediateCallbackOnce();

            // Configure the mock HTTP handler to throw an exception
            var errorText = "There was an error!";
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Throws(new Exception(errorText));
            // Configure a ManualResetEvent to be set when processing
            // is complete.
            ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
            DataUpdateCompleteArgs completeEventArgs = null;
            _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
            {
                completeEventArgs = e;
                completeFlag.Set();
            };

            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            string tempPath = Path.GetTempPath();
            string dataFile = Path.GetTempFileName();
            if (File.Exists(dataFile)) { File.Delete(dataFile); }
            try
            {
                // Configure the engine to return the relevant paths.
                engine.Setup(e => e.TempDataDirPath).Returns(tempPath);
                var config = new DataFileConfiguration()
                {
                    AutomaticUpdatesEnabled = true,
                    DataUpdateUrl = @"http://www.test.com",
                    DataFilePath = dataFile,
                    VerifyMd5 = true,
                    DecompressContent = true,
                    FileSystemWatcherEnabled = false,
                    VerifyModifiedSince = false,
                    UpdateOnStartup = false
                };
                var file = new AspectEngineDataFile()
                {
                    Engine = engine.Object,
                    Configuration = config
                };
                engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);

                // Act
                _dataUpdate.RegisterDataFile(file);
                // Wait until processing is complete.
                completeFlag.Wait(TEST_TIMEOUT_MS);

                DumpLoggerLogs();

                // Assert
                Assert.IsTrue(completeFlag.IsSet, "The 'CheckForUpdateComplete' " +
                    "event was never fired");
                _httpHandler.Verify(h => h.Send(It.IsAny<HttpRequestMessage>()), Times.Once());
                // Make sure engine was not refreshed
                engine.Verify(e => e.RefreshData(config.Identifier), Times.Never());
                // The timer factory should have been called once for
                // the initial registration.
                // After the update fails, the same timer will be 
                // reconfigured to try again later.
                _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                    It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Once());
                // We expect one error to be logged so make sure it's
                // ignored in cleanup and verify its presence.
                _ignoreErrors = 1;
                Assert.AreEqual(1, _logger.ErrorEntries.Count());
                Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_HTTPS_ERR, completeEventArgs.Status);
            }
            finally
            {
                if (File.Exists(dataFile)) { File.Delete(dataFile); }
            }
        }

        /// <summary>
        /// Configure the engine use both file system watcher and automated 
        /// updates.
        /// Also configure it to check both files and URL.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_UpdateAllEnabled_NoUpdates()
        {
            // Arrange
            IFileSystem fileSystem = ConfigureRealFileSystem();
            ConfigureTimerImmediateCallbackOnce();
            ConfigureHttpNoUpdateAvailable();
            // Getting no data from the URL will cause an error to be logged
            // so we need to ignore this
            _ignoreWranings = 1;

            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            string tempPath = Path.GetTempPath();
            string dataFile = Path.GetTempFileName();
            try
            {
                // Configure the engine to return the relevant paths.
                engine.Setup(e => e.TempDataDirPath).Returns(tempPath);
                var config = new DataFileConfiguration()
                {
                    AutomaticUpdatesEnabled = true,
                    FileSystemWatcherEnabled = true,
                    DataUpdateUrl = @"http://www.test.com",
                    DataFilePath = dataFile
                };
                var file = new AspectEngineDataFile()
                {
                    Engine = engine.Object,
                    Configuration = config
                };
                engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);
                // Configure a ManualResetEvent to be set when processing
                // is complete.
                ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
                DataUpdateCompleteArgs completeEventArgs = null;
                _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
                {
                    completeEventArgs = e;
                    completeFlag.Set();
                };

                // Act
                _dataUpdate.RegisterDataFile(file);
                // Wait until processing is complete.
                completeFlag.Wait(TEST_TIMEOUT_MS);

                DumpLoggerLogs();

                // Assert
                Assert.IsTrue(completeFlag.IsSet, "The 'CheckForUpdateComplete' " +
                    "event was never fired");
                _httpHandler.Verify(h => h.Send(It.IsAny<HttpRequestMessage>()), Times.Once());
                // Make sure engine was not refreshed
                engine.Verify(e => e.RefreshData(config.Identifier), Times.Never());
                // Verify that timer factory was only called once to 
                // set up the initial timer.
                _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                    It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Once());
                Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED, completeEventArgs.Status);
            }
            finally
            {
                if (File.Exists(dataFile)) { File.Delete(dataFile); }
            }
        }

        /// <summary>
        /// Manual check for updates. 
        /// File system check only.
        /// File is not new so nothing happens.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_CheckForUpdate_FileNotUpdated()
        {
            // Arrange
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            var config = new DataFileConfiguration()
            {
                AutomaticUpdatesEnabled = true,
                FileSystemWatcherEnabled = false
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = config
            };
            ConfigureFileNoUpdate(engine, file);

            // Act
            var result = _dataUpdate.CheckForUpdate(engine.Object);

            // Assert
            // Make sure that refresh is not called on the engine.
            engine.Verify(e => e.RefreshData(config.Identifier), Times.Never());
            // Verify that timer factory has not been called to 
            // set up a new timer.
            _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Never());
            Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED, result);
        }

        /// <summary>
        /// Manual check for updates. 
        /// File system check only.
        /// File is new so refresh is called.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_CheckForUpdate_FileUpdated()
        {
            // Arrange
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            var config = new DataFileConfiguration()
            {
                AutomaticUpdatesEnabled = true,
                FileSystemWatcherEnabled = false
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = config
            };
            ConfigureFileUpdate(engine, file);

            // Act
            var result = _dataUpdate.CheckForUpdate(engine.Object);

            // Assert
            // Make sure that refresh is called on the engine.
            engine.Verify(e => e.RefreshData(config.Identifier), Times.Once());
            // Automatic updates stay on after a manual check, so the data
            // file is registered again with one timer for the next check.
            _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Once());
            Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_SUCCESS, result);
        }
        
        /// <summary>
        /// Manual update check, URL returns no update available.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_CheckForUpdate_UrlNoUpdate()
        {
            // Arrange
            ConfigureHttpNoUpdateAvailable();
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            string tempPath = Path.GetTempPath();
            engine.Setup(e => e.TempDataDirPath).Returns(tempPath);
            var config = new DataFileConfiguration()
            {
                DataUpdateUrl = @"http://www.test.com",
                FileSystemWatcherEnabled = false,
                AutomaticUpdatesEnabled = false
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = config
            };
            engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);

            // Act
            var result = _dataUpdate.CheckForUpdate(engine.Object);

            // Assert
            // Make sure that refresh is not called on the engine.
            engine.Verify(e => e.RefreshData(config.Identifier), Times.Never());
            Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED, result);
        }

        /// <summary>
        /// Configure the engine to update on startup and have no existing 
        /// data file on disk.
        /// The update service should download the latest file and save it.
        /// </summary>
        /// <remarks>
        /// This test writes to and reads from the file system temp path.
        /// This is required in this case in order to fully test the 
        /// interaction between the various temp files that are required.
        /// </remarks>
        /// <remarks>
        /// The test should result in the same behavior regardless of
        /// whether auto updates and enabled or disabled.
        /// </remarks>
        [TestMethod]
        [DataRow(true, false)]
        [DataRow(false, false)]
        [DataRow(true, true)]
        [DataRow(false, true)]
        public void DataUpdateService_Register_UpdateOnStartup_NoFile(
            bool autoUpdateEnabled, 
            bool engineSetNull)
        {
            // Arrange
            // For this test we want to use the real FileWrapper to allow
            // the test to perform file system read/write operations.
            IFileSystem fileSystem = ConfigureRealFileSystem();
            // Configure the timer to execute as normal
            ConfigureTimerAccurateCallback();

            // Configure the mock HTTP handler to return the test data file
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Callback((HttpRequestMessage request) =>
                {
                })
                .Returns(() => {
                    // MD5 for data was calculated and verified using 
                    // https://md5file.com/calculator
                    // http://onlinemd5.com/
                    string md5 = "08527dcbdd437e7fa6c084423d06dba6";

                    var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                    {
                        Content = new StreamContent(File.OpenRead(@"Resources/file.gz")),
                    };

                    response.Content.Headers.Add("Content-MD5", md5);
                    return response;
                });
            // Configure a ManualResetEvent to be set when processing
            // is complete.
            ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
            DataUpdateCompleteArgs completeEventArgs = null;
            _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
            {
                completeEventArgs = e;
                completeFlag.Set();
            };

            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            string tempPath = Path.GetTempPath();
            string dataFile = Path.GetTempFileName();
            // We want to make sure there is no existing data file.
            // The update service should create it.
            File.Delete(dataFile);
            try
            {
                // Configure the engine to return the relevant paths.
                engine.Setup(e => e.TempDataDirPath).Returns(tempPath);
                var config = new DataFileConfiguration()
                {
                    AutomaticUpdatesEnabled = autoUpdateEnabled,
                    DataUpdateUrl = @"http://www.test.com",
                    DataFilePath = dataFile,
                    VerifyMd5 = true,
                    DecompressContent = true,
                    FileSystemWatcherEnabled = false,
                    VerifyModifiedSince = false,
                    UpdateOnStartup = true                    
                    
                };
                var file = new AspectEngineDataFile()
                {
                    Engine = engineSetNull ? null : engine.Object,
                    Configuration = config,
                    TempDataDirPath = tempPath,
                };
                engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);

                // Check that files do not exist before the test starts
                Assert.IsFalse(File.Exists(file.DataFilePath), "Data file already exists before test starts");
                Assert.IsFalse(File.Exists(file.TempDataFilePath), "Temp data file already exists before test starts");

                // Act
                _dataUpdate.RegisterDataFile(file);
                // Wait until processing is complete.
                completeFlag.Wait(TEST_TIMEOUT_MS);

                DumpLoggerLogs();

                // Assert
                Assert.IsTrue(completeFlag.IsSet, "The 'CheckForUpdateComplete' " +
                    "event was never fired");
                _httpHandler.Verify(h => h.Send(It.IsAny<HttpRequestMessage>()), Times.Once());
                // Make sure engine was refreshed
                if (engineSetNull == false)
                {
                    engine.Verify(e => e.RefreshData(config.Identifier), Times.Once());
                }
                if (autoUpdateEnabled)
                {
                    // If auto update is enabled then the timer factory 
                    // should have been called once to set up the next
                    // update check.
                    _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                        It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Once());
                }
                // Check that files exist at both the original and temporary
                // locations.
                Assert.IsTrue(File.Exists(file.DataFilePath), "Data file does not exist after test");
                Assert.IsTrue(File.Exists(file.TempDataFilePath), "Temp data file does not exist after test");
                Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_SUCCESS, completeEventArgs.Status);
            }
            finally
            {
                if (File.Exists(dataFile)) { File.Delete(dataFile); }
            }
        }

        /// <summary>
        /// Configure the engine to update on startup and operate 
        /// entirely in memory
        /// The update service should download the latest file and
        /// use it to refresh the engine.
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void DataUpdateService_Register_UpdateOnStartup_InMemory(
            bool engineSetNull)
        {
            // Arrange
            // Configure the test to have no file system. This will 
            // verify that everything takes place in memory.
            ConfigureNoFileSystem();
            // Configure the timer to execute as normal
            ConfigureTimerAccurateCallback();

            // Configure the mock HTTP handler to return the test data file
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Callback((HttpRequestMessage request) =>
                {
                })
                .Returns(() => {
                    // MD5 for data was calculated and verified using 
                    // https://md5file.com/calculator
                    // http://onlinemd5.com/
                    string md5 = "08527dcbdd437e7fa6c084423d06dba6";

                    var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                    {
                        Content = new StreamContent(File.OpenRead(@"Resources/file.gz")),
                    };

                    response.Content.Headers.Add("Content-MD5", md5);
                    return response;
                });
            // Configure a ManualResetEvent to be set when processing
            // is complete.
            ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
            DataUpdateCompleteArgs completeEventArgs = null;
            _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
            {
                completeEventArgs = e;
                completeFlag.Set();
            };            

            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            string tempPath = Path.GetTempPath();

            // Configure the engine to return the relevant paths.
            engine.Setup(e => e.TempDataDirPath).Returns(tempPath);
            var initialStream = new MemoryStream();
            var config = new DataFileConfiguration()
            {
                AutomaticUpdatesEnabled = true,
                DataUpdateUrl = @"http://www.test.com",
                VerifyMd5 = true,
                DecompressContent = true,
                FileSystemWatcherEnabled = false,
                VerifyModifiedSince = false,
                UpdateOnStartup = true,
                MemoryOnly = true,
                DataStream = initialStream
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engineSetNull ? null : engine.Object,
                Configuration = config
            };
            engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);

            // Add a callback to check that the data passed to the engine
            // is the uncompressed file contents.
            string dataPassedToEngine = "";
            engine.Setup(e => e.RefreshData(config.Identifier, It.IsAny<Stream>()))
                .Callback((string identifier, Stream data) =>
            {
                using (StreamReader reader = new StreamReader(data))
                {
                    dataPassedToEngine = reader.ReadToEnd();
                }
            });

            // Act
            _dataUpdate.RegisterDataFile(file);
            // Wait until processing is complete.
            completeFlag.Wait(TEST_TIMEOUT_MS);

            DumpLoggerLogs();

            // Assert
            Assert.IsTrue(completeFlag.IsSet, "The 'CheckForUpdateComplete' " +
                "event was never fired");
            _httpHandler.Verify(h => h.Send(It.IsAny<HttpRequestMessage>()), Times.Once());
            if (engineSetNull)
            {
                Assert.AreNotEqual(initialStream, file.Configuration.DataStream);
                // Read the data from the stream.
                using (StreamReader reader = new StreamReader(file.Configuration.DataStream))
                {
                    dataPassedToEngine = reader.ReadToEnd();
                }
            }
            else
            {
                // Make sure engine was refreshed with the expected data.
                engine.Verify(e => e.RefreshData(config.Identifier, It.IsAny<Stream>()), Times.Once());
            }
            // Check that the stream contained the expected data.
            Assert.AreEqual($"TESTING{Environment.NewLine}".Trim(), dataPassedToEngine.Trim());
            // The timer factory should have been called once.
            _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Once());
            Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_SUCCESS, completeEventArgs.Status);
        }


        /// <summary>
        /// Configure the engine to update on startup.
        /// The update service will find that an update is not required.
        /// In this scenario, confirm that the timer is configured so that
        /// the service will check again in the future.
        /// </summary>
        [TestMethod]
        [DataRow(true, false)]
        [DataRow(false, false)]
        [DataRow(true, true)]
        [DataRow(false, true)]
        public void DataUpdateService_Register_UpdateOnStartup_NotNeeded(
            bool engineSetNull,
            bool autoUpdateEnabled)
        {
            // Arrange
            // For this test we want to use the real FileWrapper to allow
            // the test to perform file system read/write operations.
            IFileSystem fileSystem = ConfigureRealFileSystem();
            // Configure the timer to execute as normal
            ConfigureTimerAccurateCallback();
            // Configure the HTTP client to return a 'NOT_MODIFIED' status
            ConfigureHttpNoUpdateAvailable();

            // Configure a ManualResetEvent to be set when processing
            // is complete.
            ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
            DataUpdateCompleteArgs completeEventArgs = null;
            _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
            {
                completeEventArgs = e;
                completeFlag.Set();
            };

            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            string tempPath = Path.GetTempPath();
            string dataFile = Path.GetTempFileName();
            using (var writer = File.CreateText(dataFile))
            {
                writer.WriteLine("TEST");
            }

            try
            {
                // Configure the engine to return the relevant paths.
                engine.Setup(e => e.TempDataDirPath).Returns(tempPath);
                var config = new DataFileConfiguration()
                {
                    AutomaticUpdatesEnabled = true,
                    DataUpdateUrl = @"http://www.test.com",
                    DataFilePath = dataFile,
                    VerifyMd5 = true,
                    DecompressContent = true,
                    FileSystemWatcherEnabled = false,
                    VerifyModifiedSince = false,
                    UpdateOnStartup = true

                };
                var file = new AspectEngineDataFile()
                {
                    Engine = engineSetNull ? null : engine.Object,
                    Configuration = config,
                    TempDataDirPath = tempPath,
                };
                engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);

                // Act
                _dataUpdate.RegisterDataFile(file);
                // Wait until processing is complete.
                completeFlag.Wait(TEST_TIMEOUT_MS);

                DumpLoggerLogs();

                // Assert
                Assert.IsTrue(completeFlag.IsSet, "The 'CheckForUpdateComplete' " +
                    "event was never fired");
                _httpHandler.Verify(h => h.Send(It.IsAny<HttpRequestMessage>()), Times.Once());
                if (autoUpdateEnabled)
                {
                    // If auto update is enabled then the timer factory 
                    // should have been called once to set up the next
                    // update check.
                    _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                        It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Once());
                }
                Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED, completeEventArgs.Status);
            }
            finally
            {
                if (File.Exists(dataFile)) { File.Delete(dataFile); }
            }
        }

        /// <summary>
        /// An update on start-up that fails, with a data file at the
        /// configured location. The data file is registered without an
        /// exception, so the engine builds from the local file, the
        /// failure is logged as a warning, and the scheduled updates are
        /// still set up when automatic updates are on.
        /// </summary>
        [TestMethod]
        [DataRow(System.Net.HttpStatusCode.Forbidden,
            AutoUpdateStatus.AUTO_UPDATE_ERR_403_FORBIDDEN, true)]
        [DataRow(System.Net.HttpStatusCode.TooManyRequests,
            AutoUpdateStatus.AUTO_UPDATE_ERR_429_TOO_MANY_ATTEMPTS, true)]
        [DataRow(System.Net.HttpStatusCode.InternalServerError,
            AutoUpdateStatus.AUTO_UPDATE_HTTPS_ERR, false)]
        public void DataUpdateService_Register_UpdateOnStartup_Fails_UsesLocalFile(
            System.Net.HttpStatusCode statusCode,
            AutoUpdateStatus expectedStatus,
            bool autoUpdateEnabled)
        {
            ConfigureRealFileSystem();
            ConfigureHttpStatusCode(statusCode);
            _ignoreWranings = 1;
            var reports = new List<DataUpdateCompleteArgs>();
            _dataUpdate.CheckForUpdateComplete += (sender, e) => reports.Add(e);

            var dataFile = Path.GetTempFileName();
            File.WriteAllText(dataFile, "TEST");
            try
            {
                var file = StartupFile(dataFile, autoUpdateEnabled);

                _dataUpdate.RegisterDataFile(file);

                DumpLoggerLogs();
                _httpHandler.Verify(
                    h => h.Send(It.IsAny<HttpRequestMessage>()), Times.Once());
                Assert.HasCount(1, reports,
                    "The check on start-up was not reported once.");
                Assert.AreEqual(expectedStatus, reports[0].Status);
                var warning = _logger.ExtendedEntries.Single(
                    e => e.LogLevel == LogLevel.Warning);
                Assert.AreEqual(
                    $"Update on startup failed for {file.Identifier} with " +
                    $"status {expectedStatus}. The engine uses its local data",
                    warning.Message);
                Assert.IsInstanceOfType<DataUpdateException>(warning.Exception);
                _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                    file, It.IsAny<TimeSpan>()),
                    autoUpdateEnabled ? Times.Once() : Times.Never());
                Assert.AreEqual("TEST", File.ReadAllText(dataFile),
                    "The local data file was changed.");
            }
            finally
            {
                if (File.Exists(dataFile)) { File.Delete(dataFile); }
            }
        }

        /// <summary>
        /// An update on start-up whose download fails its integrity check,
        /// with a data file at the configured location. The download is
        /// refused before it is copied, so the local data file is left as
        /// it was and the engine builds from it.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_Register_UpdateOnStartup_IntegrityCheckFails_UsesLocalFile()
        {
            ConfigureRealFileSystem();
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Returns(() =>
                {
                    var response = new HttpResponseMessage(
                        System.Net.HttpStatusCode.OK)
                    {
                        Content = new StreamContent(
                            File.OpenRead(@"Resources/file.gz")),
                    };
                    // Not the MD5 of the file, so the check fails.
                    response.Content.Headers.Add(
                        "Content-MD5", "08527dcbdd437e7fa6c084423d06dba0");
                    return response;
                });
            _ignoreErrors = 1;
            _ignoreWranings = 1;
            var reports = new List<DataUpdateCompleteArgs>();
            _dataUpdate.CheckForUpdateComplete += (sender, e) => reports.Add(e);

            var dataFile = Path.GetTempFileName();
            File.WriteAllText(dataFile, "TEST");
            try
            {
                var file = StartupFile(dataFile, false);

                _dataUpdate.RegisterDataFile(file);

                DumpLoggerLogs();
                Assert.HasCount(1, reports,
                    "The check on start-up was not reported once.");
                Assert.AreEqual(
                    AutoUpdateStatus.AUTO_UPDATE_ERR_MD5_VALIDATION_FAILED,
                    reports[0].Status);
                var warning = _logger.ExtendedEntries.Single(
                    e => e.LogLevel == LogLevel.Warning);
                Assert.AreEqual(
                    $"Update on startup failed for {file.Identifier} with " +
                    "status AUTO_UPDATE_ERR_MD5_VALIDATION_FAILED. The " +
                    "engine uses its local data",
                    warning.Message);
                Assert.AreEqual("TEST", File.ReadAllText(dataFile),
                    "The local data file was changed.");
            }
            finally
            {
                if (File.Exists(dataFile)) { File.Delete(dataFile); }
            }
        }

        /// <summary>
        /// An update on start-up that cannot reach the update server, with
        /// data in memory. The engine starts from the data it was given,
        /// and the failure is logged as a warning.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_Register_UpdateOnStartup_Unreachable_UsesDataInMemory()
        {
            ConfigureNoFileSystem();
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Throws(new HttpRequestException("No connection."));
            _ignoreWranings = 1;
            var data = new MemoryStream(Encoding.UTF8.GetBytes("TEST"));
            var file = new AspectEngineDataFile()
            {
                Identifier = "memory",
                Configuration = new DataFileConfiguration()
                {
                    Identifier = "memory",
                    AutomaticUpdatesEnabled = false,
                    DataUpdateUrl = @"http://www.test.com",
                    FileSystemWatcherEnabled = false,
                    VerifyModifiedSince = false,
                    UpdateOnStartup = true,
                    MemoryOnly = true,
                    DataStream = data,
                },
            };

            _dataUpdate.RegisterDataFile(file);

            DumpLoggerLogs();
            Assert.AreSame(data, file.Configuration.DataStream);
            var warning = _logger.ExtendedEntries.Single(
                e => e.LogLevel == LogLevel.Warning);
            Assert.AreEqual(
                "Update on startup failed for memory with status " +
                "AUTO_UPDATE_HTTPS_ERR. The engine uses its local data",
                warning.Message);
        }

        /// <summary>
        /// An update on start-up that fails with no data file at the
        /// configured location still fails, because there is nothing for
        /// the engine to start from. That includes a 429, which a later
        /// check could succeed after, because an on-premise engine cannot
        /// be built with no data.
        /// </summary>
        [TestMethod]
        [DataRow(System.Net.HttpStatusCode.Forbidden,
            AutoUpdateStatus.AUTO_UPDATE_ERR_403_FORBIDDEN)]
        [DataRow(System.Net.HttpStatusCode.TooManyRequests,
            AutoUpdateStatus.AUTO_UPDATE_ERR_429_TOO_MANY_ATTEMPTS)]
        public void DataUpdateService_Register_UpdateOnStartup_Fails_NoLocalFile_Throws(
            System.Net.HttpStatusCode statusCode,
            AutoUpdateStatus expectedStatus)
        {
            ConfigureRealFileSystem();
            ConfigureHttpStatusCode(statusCode);
            var dataFile = Path.Combine(
                Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dat");
            var file = StartupFile(dataFile, true);

            var ex = Assert.ThrowsExactly<DataUpdateException>(
                () => _dataUpdate.RegisterDataFile(file));

            Assert.AreEqual(expectedStatus, ex.Status);
            Assert.IsFalse(File.Exists(dataFile));
            _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Never());
        }

        /// <summary>
        /// An exception raised by a handler of the start or the end of the
        /// check on start-up passes to the caller, with a data file on disk
        /// and a check that fails, so it is never taken for a failed check.
        /// A handler of the start that throws stops the check before any
        /// request is made.
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void DataUpdateService_Register_UpdateOnStartup_HandlerThrows_PassesToCaller(
            bool onStarted)
        {
            ConfigureRealFileSystem();
            ConfigureHttpStatusCode(System.Net.HttpStatusCode.TooManyRequests);
            // A failed check logs its warning before the end handlers run.
            _ignoreWranings = onStarted ? 0 : 1;
            var raised = new InvalidOperationException("Handler failed.");
            if (onStarted)
            {
                _dataUpdate.CheckForUpdateStarted += (sender, e) =>
                    throw raised;
            }
            else
            {
                _dataUpdate.CheckForUpdateComplete += (sender, e) =>
                    throw raised;
            }

            var dataFile = Path.GetTempFileName();
            File.WriteAllText(dataFile, "TEST");
            try
            {
                var file = StartupFile(dataFile, true);

                var ex = Assert.ThrowsExactly<InvalidOperationException>(
                    () => _dataUpdate.RegisterDataFile(file));

                DumpLoggerLogs();
                Assert.AreSame(raised, ex);
                _httpHandler.Verify(
                    h => h.Send(It.IsAny<HttpRequestMessage>()),
                    onStarted ? Times.Never() : Times.Once());
                _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                    It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Never());
            }
            finally
            {
                if (File.Exists(dataFile)) { File.Delete(dataFile); }
            }
        }

        /// <summary>
        /// A data file at the path given whose update on start-up is on and
        /// whose engine has not been built yet, as the engine builders
        /// register it.
        /// </summary>
        private static AspectEngineDataFile StartupFile(
            string path, bool autoUpdateEnabled)
        {
            return new AspectEngineDataFile()
            {
                Identifier = "startup",
                TempDataDirPath = Path.GetTempPath(),
                Configuration = new DataFileConfiguration()
                {
                    Identifier = "startup",
                    AutomaticUpdatesEnabled = autoUpdateEnabled,
                    DataUpdateUrl = @"http://www.test.com",
                    DataFilePath = path,
                    VerifyMd5 = true,
                    DecompressContent = true,
                    FileSystemWatcherEnabled = false,
                    VerifyModifiedSince = false,
                    UpdateOnStartup = true,
                },
            };
        }

        /// <summary>
        /// Check that unregistering a data file works without exception.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_Unregister()
        {
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            var config = new DataFileConfiguration()
            {
                AutomaticUpdatesEnabled = true,
                PollingIntervalSeconds = int.MaxValue
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = config,
            };

            // Act
            _dataUpdate.RegisterDataFile(file);

            // Assert
            _dataUpdate.UnRegisterDataFile(file);
        }

        /// <summary>
        /// Check that a failure when updating does not prevent the next
        /// update check from occurring.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_Register_TimerSetAfter429()
        {
            // Arrange
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            var config = new DataFileConfiguration()
            {
                AutomaticUpdatesEnabled = true,
                PollingIntervalSeconds = 47,
                MaxRandomisationSeconds = 0,
                DataUpdateUrl = "https://test.com",
                FileSystemWatcherEnabled = false
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = config,
                UpdateAvailableTime = DateTime.UtcNow.AddDays(-1)
            };
            ConfigureFileNoUpdate(engine, file);
            ConfigureHttpTooManyRequests();
            ConfigureTimerImmediateCallbackOnce();
            // Configure a ManualResetEvent to be set when processing
            // is complete.
            ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
            _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
            {
                completeFlag.Set();
            };

            // Act
            _dataUpdate.RegisterDataFile(file);
            // Wait until processing is complete.
            completeFlag.Wait(TEST_TIMEOUT_MS);

            DumpLoggerLogs();

            // Assert
            Assert.IsTrue(completeFlag.IsSet, "The 'CheckForUpdateComplete' " +
                "event was never fired");
            // Ignore the error that is logged due to the 429
            _ignoreErrors = 1;
            // Check that the timer has been set to go off again.
            Assert.IsNotNull(file.Timer);
            // We use reflection to get the due time of the new check 
            // from the update timer.
            // This is because we can only access the value through private
            // fields.
            // If this test fails in future, it may be because the internal 
            // implementation of the timer has changed and the field names 
            // are different.
            // At time of writing we're looking at an unsigned integer field:
            //   file.Timer.m_timer.m_timer.m_dueTime
            // This is the number of milliseconds until the next update
            // will fire.
            string timerFieldName = "_timer";
            string dueTimeFieldName = "_dueTime";
#if NETCOREAPP2_0 || NETCOREAPP2_1 || NETCOREAPP2_2
            timerFieldName = "m_timer";
            dueTimeFieldName = "m_dueTime";
#endif
            var privateFlags =
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance;
            var field = file.Timer.GetType().GetField(timerFieldName, privateFlags);
            var fieldValue = field.GetValue(file.Timer);
            field = fieldValue.GetType().GetField(timerFieldName, privateFlags);
            fieldValue = field.GetValue(fieldValue);
            field = fieldValue.GetType().GetField(dueTimeFieldName, privateFlags);
            fieldValue = field.GetValue(fieldValue);
            var dueTime = TimeSpan.FromMilliseconds((uint)fieldValue);
            // Check that the timer has been set to expire in 10 seconds.
            Assert.AreEqual(47, dueTime.Seconds);
        }

        /// <summary>
        /// Check that a remote update answered with a 400 or a 500 status
        /// code reports an HTTPS error, does not refresh the engine and
        /// re-arms the polling timer so the update is attempted again later.
        /// </summary>
        [TestMethod]
        [DataRow(System.Net.HttpStatusCode.BadRequest)]
        [DataRow(System.Net.HttpStatusCode.InternalServerError)]
        public void DataUpdateService_Register_TimerSetAfterHttpError(
            System.Net.HttpStatusCode statusCode)
        {
            // Arrange
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            var config = new DataFileConfiguration()
            {
                AutomaticUpdatesEnabled = true,
                PollingIntervalSeconds = 47,
                MaxRandomisationSeconds = 0,
                DataUpdateUrl = "https://test.com",
                FileSystemWatcherEnabled = false
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = config,
                UpdateAvailableTime = DateTime.UtcNow.AddDays(-1)
            };
            ConfigureFileNoUpdate(engine, file);
            ConfigureHttpStatusCode(statusCode);
            ConfigureTimerImmediateCallbackOnce();
            // Configure a ManualResetEvent to be set when processing
            // is complete.
            ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
            DataUpdateCompleteArgs completeEventArgs = null;
            _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
            {
                completeEventArgs = e;
                completeFlag.Set();
            };

            // Act
            _dataUpdate.RegisterDataFile(file);
            // Wait until processing is complete.
            completeFlag.Wait(TEST_TIMEOUT_MS);

            DumpLoggerLogs();

            // Assert
            Assert.IsTrue(completeFlag.IsSet, "The 'CheckForUpdateComplete' " +
                "event was never fired");
            // Ignore the error that is logged due to the failed request
            _ignoreErrors = 1;
            _httpHandler.Verify(h => h.Send(It.IsAny<HttpRequestMessage>()), Times.Once());
            // Make sure engine was not refreshed
            engine.Verify(e => e.RefreshData(config.Identifier), Times.Never());
            Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_HTTPS_ERR, completeEventArgs.Status);
            // The timer factory is only called for the initial timer.
            // After the failure, the same timer is re-armed with the
            // configured polling interval.
            _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Once());
            Assert.IsNotNull(file.Timer);
            Assert.AreEqual(47, GetTimerDueTime(file.Timer).Seconds);
        }

        /// <summary>
        /// Check that a remote update request that times out is reported
        /// as an HTTPS error, does not refresh the engine and re-arms the
        /// polling timer so the update is attempted again later.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_Register_TimerSetAfterTimeout()
        {
            // Arrange
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            var config = new DataFileConfiguration()
            {
                AutomaticUpdatesEnabled = true,
                PollingIntervalSeconds = 47,
                MaxRandomisationSeconds = 0,
                DataUpdateUrl = "https://test.com",
                FileSystemWatcherEnabled = false
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = config,
                UpdateAvailableTime = DateTime.UtcNow.AddDays(-1)
            };
            ConfigureFileNoUpdate(engine, file);
            // Configure the mock HTTP handler to time out in the same way
            // that HttpClient does when its request timeout expires.
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Throws(new TaskCanceledException("The request timed out"));
            ConfigureTimerImmediateCallbackOnce();
            // Configure a ManualResetEvent to be set when processing
            // is complete.
            ManualResetEventSlim completeFlag = new ManualResetEventSlim(false);
            DataUpdateCompleteArgs completeEventArgs = null;
            _dataUpdate.CheckForUpdateComplete += (object sender, DataUpdateCompleteArgs e) =>
            {
                completeEventArgs = e;
                completeFlag.Set();
            };

            // Act
            _dataUpdate.RegisterDataFile(file);
            // Wait until processing is complete.
            completeFlag.Wait(TEST_TIMEOUT_MS);

            DumpLoggerLogs();

            // Assert
            Assert.IsTrue(completeFlag.IsSet, "The 'CheckForUpdateComplete' " +
                "event was never fired");
            // Ignore the error that is logged due to the timeout
            _ignoreErrors = 1;
            _httpHandler.Verify(h => h.Send(It.IsAny<HttpRequestMessage>()), Times.Once());
            // Make sure engine was not refreshed
            engine.Verify(e => e.RefreshData(config.Identifier), Times.Never());
            Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_HTTPS_ERR, completeEventArgs.Status);
            // The timer factory is only called for the initial timer.
            // After the failure, the same timer is re-armed with the
            // configured polling interval.
            _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Once());
            Assert.IsNotNull(file.Timer);
            Assert.AreEqual(47, GetTimerDueTime(file.Timer).Seconds);
        }

        /// <summary>
        /// Check that the update request carries an If-Modified-Since header
        /// equal to the publish date of the current data when the option
        /// is enabled, and no such header when it is disabled.
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void DataUpdateService_CheckForUpdate_IfModifiedSince(
            bool verifyModifiedSince)
        {
            // Arrange
            DateTime publishDate = new DateTime(2024, 3, 5, 10, 30, 0, DateTimeKind.Utc);
            bool headerPresent = false;
            DateTimeOffset? headerValue = null;
            // Configure the mock HTTP handler to record the header and
            // return a 'NotModified' status code.
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Callback((HttpRequestMessage request) =>
                {
                    headerPresent = request.Headers.Contains("If-Modified-Since");
                    headerValue = request.Headers.IfModifiedSince;
                })
                .Returns(new HttpResponseMessage(System.Net.HttpStatusCode.NotModified)
                {
                    Content = new StringContent("<empty />", Encoding.UTF8, "application/xml"),
                });
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            string tempPath = Path.GetTempPath();
            engine.Setup(e => e.TempDataDirPath).Returns(tempPath);
            var config = new DataFileConfiguration()
            {
                DataUpdateUrl = @"http://www.test.com",
                FileSystemWatcherEnabled = false,
                AutomaticUpdatesEnabled = false,
                VerifyModifiedSince = verifyModifiedSince
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = config,
                DataPublishedDateTime = publishDate
            };
            engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);

            // Act
            var result = _dataUpdate.CheckForUpdate(engine.Object);

            // Assert
            _httpHandler.Verify(h => h.Send(It.IsAny<HttpRequestMessage>()), Times.Once());
            Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_NOT_NEEDED, result);
            Assert.AreEqual(verifyModifiedSince, headerPresent);
            if (verifyModifiedSince)
            {
                Assert.IsNotNull(headerValue);
                Assert.AreEqual(new DateTimeOffset(publishDate), headerValue.Value);
            }
            else
            {
                Assert.IsNull(headerValue);
            }
        }

        /// <summary>
        /// Check that the If-Modified-Since header falls back to the last
        /// write time of the data file, and not its creation time, when
        /// the data has no publish date.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_CheckForUpdate_IfModifiedSince_NoPublishDate_UsesLastWriteTime()
        {
            // Arrange
            const string dataFilePath = "data.dat";
            var created = new DateTime(2023, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            var lastWritten = new DateTime(2024, 3, 5, 10, 30, 0, DateTimeKind.Utc);
            // Newer than the data file, so the update service goes on to
            // check the remote server.
            var tempLastWritten = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            _fileWrapper.Setup(w => w.Exists(dataFilePath)).Returns(true);
            _fileWrapper.Setup(w => w.GetCreationTimeUtc(dataFilePath))
                .Returns(created);
            _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(dataFilePath))
                .Returns(lastWritten);
            _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(
                It.Is<string>(s => s != dataFilePath)))
                .Returns(tempLastWritten);
            DateTimeOffset? headerValue = null;
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Callback((HttpRequestMessage request) =>
                {
                    headerValue = request.Headers.IfModifiedSince;
                })
                .Returns(new HttpResponseMessage(System.Net.HttpStatusCode.NotModified)
                {
                    Content = new StringContent("<empty />", Encoding.UTF8, "application/xml"),
                });
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            engine.Setup(e => e.TempDataDirPath).Returns(Path.GetTempPath());
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = new DataFileConfiguration()
                {
                    DataFilePath = dataFilePath,
                    DataUpdateUrl = @"http://www.test.com",
                    FileSystemWatcherEnabled = false,
                    AutomaticUpdatesEnabled = false,
                    VerifyModifiedSince = true
                }
            };
            engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);

            // Act
            _dataUpdate.CheckForUpdate(engine.Object);

            // Assert
            _httpHandler.Verify(h => h.Send(It.IsAny<HttpRequestMessage>()), Times.Once());
            Assert.IsNotNull(headerValue);
            Assert.AreEqual(new DateTimeOffset(lastWritten), headerValue.Value);
        }

        /// <summary>
        /// Check that a programmatic update still checks the remote server
        /// and refreshes the engine when automatic updates are disabled.
        /// No polling timer is created as automatic updates are off.
        /// </summary>
        /// <remarks>
        /// This test writes to and reads from the file system temp path.
        /// This is required in this case in order to fully test the
        /// interaction between the various temp files that are required.
        /// </remarks>
        [TestMethod]
        public void DataUpdateService_CheckForUpdate_AutoUpdateDisabled_UrlUpdateAvailable()
        {
            // Arrange
            // For this test we want to use the real FileWrapper to allow
            // the test to perform file system read/write operations.
            IFileSystem fileSystem = ConfigureRealFileSystem();

            // Configure the mock HTTP handler to return the test data file
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Callback((HttpRequestMessage request) =>
                {
                })
                .Returns(() => {
                    // MD5 for data was calculated and verified using
                    // https://md5file.com/calculator
                    // http://onlinemd5.com/
                    string md5 = "08527dcbdd437e7fa6c084423d06dba6";

                    var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                    {
                        Content = new StreamContent(File.OpenRead(@"Resources/file.gz")),
                    };

                    response.Content.Headers.Add("Content-MD5", md5);
                    return response;
                });

            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            string tempPath = Path.GetTempPath();
            string dataFile = Path.GetTempFileName();
            if (File.Exists(dataFile)) { File.Delete(dataFile); }
            try
            {
                // Configure the engine to return the relevant paths.
                engine.Setup(e => e.TempDataDirPath).Returns(tempPath);
                var config = new DataFileConfiguration()
                {
                    AutomaticUpdatesEnabled = false,
                    DataUpdateUrl = @"http://www.test.com",
                    DataFilePath = dataFile,
                    VerifyMd5 = true,
                    DecompressContent = true,
                    FileSystemWatcherEnabled = false,
                    VerifyModifiedSince = false
                };
                var file = new AspectEngineDataFile()
                {
                    Engine = engine.Object,
                    Configuration = config
                };
                engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);

                // Act
                var result = _dataUpdate.CheckForUpdate(engine.Object);

                DumpLoggerLogs();

                // Assert
                _httpHandler.Verify(h => h.Send(It.IsAny<HttpRequestMessage>()), Times.Once());
                // Make sure engine was refreshed
                engine.Verify(e => e.RefreshData(config.Identifier), Times.Once());
                // Verify that timer factory has not been called to
                // set up a new timer.
                _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                    It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Never());
                Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_SUCCESS, result);
                Assert.IsTrue(File.Exists(file.DataFilePath), "Data file does not exist after test");
            }
            finally
            {
                if (File.Exists(dataFile)) { File.Delete(dataFile); }
            }
        }

        /// <summary>
        /// A manual update check must not turn off automatic updates. The
        /// data file still has automatic updates on and the one polling timer
        /// that registering it created, and no second timer is created, whether
        /// the check finds no newer data, fails, or finds an update.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/5a250650766c025c42aa9d7943bd6781f4447646/pipeline-specification/features/data-updates.md#automatic-update-master-switch">Specification</see>
        /// </summary>
        [TestMethod]
        [DataRow(System.Net.HttpStatusCode.NotModified, false)]
        [DataRow(System.Net.HttpStatusCode.InternalServerError, true)]
        public void DataUpdateService_ManualCheck_KeepsAutomaticUpdates(
            System.Net.HttpStatusCode status, bool throws)
        {
            // Arrange
            _timerFactory.Setup(f => f(
                It.IsAny<TimerCallback>(),
                It.IsAny<object>(),
                It.IsAny<TimeSpan>()))
                .Returns((TimerCallback callback, object state, TimeSpan interval) =>
                    new Timer(callback, state, Timeout.Infinite, Timeout.Infinite));
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Returns(() => new HttpResponseMessage(status)
                {
                    Content = new StringContent("<empty />", Encoding.UTF8, "application/xml"),
                });
            _ignoreErrors = 1;
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            engine.Setup(e => e.TempDataDirPath).Returns(Path.GetTempPath());
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = new DataFileConfiguration()
                {
                    AutomaticUpdatesEnabled = true,
                    DataUpdateUrl = @"http://www.test.com",
                    FileSystemWatcherEnabled = false,
                    VerifyModifiedSince = false
                }
            };
            engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);
            _dataUpdate.RegisterDataFile(file);
            var timer = file.Timer;
            Assert.IsNotNull(timer, "Registering should have created the timer.");

            // Act
            if (throws)
            {
                Assert.ThrowsExactly<DataUpdateException>(
                    () => _dataUpdate.CheckForUpdate(engine.Object));
            }
            else
            {
                _dataUpdate.CheckForUpdate(engine.Object);
            }

            // Assert
            Assert.IsTrue(file.AutomaticUpdatesEnabled,
                "A manual check turned off automatic updates.");
            Assert.AreSame(timer, file.Timer);
            _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Once());
        }

        /// <summary>
        /// A refresh from downloaded data that fails reports the message
        /// the specification's table of errors gives for a refresh from
        /// data held in memory, word for word, so that support sees the same
        /// text from every language. A programmatic check passes the error
        /// to its caller.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/706de1f0cb3edd560eb7fd7ef3bb19b93a4883dc/pipeline-specification/features/data-updates.md#errors">Specification</see>
        /// </summary>
        [TestMethod]
        public void DataUpdateService_ManualCheck_InMemoryRefreshFails_Message()
        {
            // Arrange
            ConfigureNoFileSystem();
            _timerFactory.Setup(f => f(
                It.IsAny<TimerCallback>(),
                It.IsAny<object>(),
                It.IsAny<TimeSpan>()))
                .Returns((TimerCallback callback, object state, TimeSpan interval) =>
                    new Timer(callback, state, Timeout.Infinite, Timeout.Infinite));
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Returns(() =>
                {
                    var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                    {
                        Content = new StreamContent(File.OpenRead(@"Resources/file.gz")),
                    };
                    response.Content.Headers.Add(
                        "Content-MD5", "08527dcbdd437e7fa6c084423d06dba6");
                    return response;
                });
            _ignoreErrors = 1;
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            engine.Setup(e => e.TempDataDirPath).Returns(Path.GetTempPath());
            var config = new DataFileConfiguration()
            {
                AutomaticUpdatesEnabled = true,
                DataUpdateUrl = @"http://www.test.com",
                VerifyMd5 = true,
                DecompressContent = true,
                FileSystemWatcherEnabled = false,
                VerifyModifiedSince = false,
                MemoryOnly = true,
                DataStream = new MemoryStream()
            };
            var file = new AspectEngineDataFile()
            {
                Engine = engine.Object,
                Configuration = config
            };
            engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);
            engine.Setup(e => e.RefreshData(config.Identifier, It.IsAny<Stream>()))
                .Throws(new ApplicationException("The data cannot be used."));
            _dataUpdate.RegisterDataFile(file);

            // Act
            var thrown = Assert.ThrowsExactly<DataUpdateException>(
                () => _dataUpdate.CheckForUpdate(engine.Object));

            // Assert
            Assert.AreEqual(
                AutoUpdateStatus.AUTO_UPDATE_REFRESH_FAILED, thrown.Status);
            Assert.AreEqual(
                "An error occurred when applying a data update to engine " +
                $"'{engine.Object.GetType().Name}'.",
                thrown.Message);
        }

        /// <summary>
        /// After a manual check that finds an update, automatic updates are
        /// still on and the data file has one polling timer, for the next
        /// check, as after an update found by the timer.
        /// </summary>
        [TestMethod]
        public void DataUpdateService_ManualCheck_UpdateFound_KeepsAutomaticUpdates()
        {
            // Arrange
            IFileSystem fileSystem = ConfigureRealFileSystem();
            _timerFactory.Setup(f => f(
                It.IsAny<TimerCallback>(),
                It.IsAny<object>(),
                It.IsAny<TimeSpan>()))
                .Returns((TimerCallback callback, object state, TimeSpan interval) =>
                    new Timer(callback, state, Timeout.Infinite, Timeout.Infinite));
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Returns(() =>
                {
                    var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                    {
                        Content = new StreamContent(File.OpenRead(@"Resources/file.gz")),
                    };
                    response.Content.Headers.Add(
                        "Content-MD5", "08527dcbdd437e7fa6c084423d06dba6");
                    return response;
                });
            Mock<IOnPremiseAspectEngine> engine = new Mock<IOnPremiseAspectEngine>();
            string dataFile = Path.GetTempFileName();
            if (File.Exists(dataFile)) { File.Delete(dataFile); }
            try
            {
                engine.Setup(e => e.TempDataDirPath).Returns(Path.GetTempPath());
                var file = new AspectEngineDataFile()
                {
                    Engine = engine.Object,
                    Configuration = new DataFileConfiguration()
                    {
                        AutomaticUpdatesEnabled = true,
                        DataUpdateUrl = @"http://www.test.com",
                        DataFilePath = dataFile,
                        VerifyMd5 = true,
                        DecompressContent = true,
                        FileSystemWatcherEnabled = false,
                        VerifyModifiedSince = false
                    }
                };
                engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(file);
                _dataUpdate.RegisterDataFile(file);

                // Act
                var result = _dataUpdate.CheckForUpdate(engine.Object);

                // Assert
                Assert.AreEqual(AutoUpdateStatus.AUTO_UPDATE_SUCCESS, result);
                Assert.IsTrue(file.AutomaticUpdatesEnabled,
                    "A manual check turned off automatic updates.");
                Assert.IsNotNull(file.Timer, "The polling timer is missing.");
                // The one from registering, and the one that replaced it
                // for the next check.
                _timerFactory.Verify(f => f(It.IsAny<TimerCallback>(),
                    It.IsAny<object>(), It.IsAny<TimeSpan>()), Times.Exactly(2));
            }
            finally
            {
                if (File.Exists(dataFile)) { File.Delete(dataFile); }
            }
        }

#region Private methods
        private void ConfigureNoFileSystem()
        {
            // Configure the file system wrappers to be 'strict'. 
            // This means that any calls to methods that have not been 
            // set up will throw an exception.
            // We use this behavior to verify there is no interaction 
            // with the file system.
            _fileWrapper = new Mock<IFileWrapper>(MockBehavior.Strict);
            _directoryWarpper = new Mock<IDirectoryWrapper>(MockBehavior.Strict);
        }
        private IFileSystem ConfigureRealFileSystem()
        {
            // For this test we want to use the real file system wrappers to allow
            // the test to perform file system read/write operations.
            var fileSystem = new RealFileSystem();
            _dataUpdate = new DataUpdateService(
                _logger,
                _httpClient,
                fileSystem,
                _timerFactory.Object);

            OnDataUpdateServiceCreated();

            return fileSystem;
        }

        private void ConfigureTimerImmediateCallback()
        {
            // Configure the timer factory to return a timer that will
            // execute the callback immediately
            _timerFactory.Setup(f => f(
                It.IsAny<TimerCallback>(),
                It.IsAny<object>(),
                It.IsAny<TimeSpan>()))
                .Returns((TimerCallback callback, object state, TimeSpan interval) =>
                {
                    return new Timer(callback, state, 0, Timeout.Infinite);
                });
        }

        private void ConfigureTimerAccurateCallback()
        {
            // Configure the timer factory to return a timer that will
            // execute the callback immediately
            _timerFactory.Setup(f => f(
                It.IsAny<TimerCallback>(),
                It.IsAny<object>(),
                It.IsAny<TimeSpan>()))
                .Returns((TimerCallback callback, object state, TimeSpan interval) =>
                {
                    return new Timer(callback, state, 
                        (int)interval.TotalMilliseconds, Timeout.Infinite);
                });
        }

        private void ConfigureTimerImmediateCallbackOnce()
        {
            // Configure the timer factory to return a timer that will
            // execute the callback immediately
            int counter = 0;
            _timerFactory.Setup(f => f(
                It.IsAny<TimerCallback>(),
                It.IsAny<object>(),
                It.IsAny<TimeSpan>()))
                .Returns((TimerCallback callback, object state, TimeSpan interval) =>
                {
                    // Only return the timer of the first call.
                    // For subsequent calls (when the engine is registered 
                    // again following a successful update) just return
                    // null to prevent repeated updates.
                    if (counter == 0)
                    {
                        counter++;
                        return new Timer(callback, state, 0, Timeout.Infinite);
                    }
                    else
                    {
                        return null;
                    }
                });
        }

        private void ConfigureFileNoUpdate(Mock<IOnPremiseAspectEngine> engine, 
            AspectEngineDataFile config)
        {
            string dataFile = @"C:\test\tempFile.dat";
            string tempFile = @"C:\test\dataFile.dat";
            engine.Setup(e => e.TempDataDirPath).Returns(@"C:\test");
            engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(config);
            config.TempDataFilePath = tempFile;
            config.Configuration.DataFilePath = dataFile;

            // Configure file wrapper to return specified creation dates 
            // for data files.
            _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(It.Is<string>(s => s == dataFile)))
                .Returns(new DateTime(2018, 05, 10, 12, 0, 0));
            _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(It.Is<string>(s => s == tempFile)))
                .Returns(new DateTime(2018, 05, 10, 12, 0, 0));
        }

        private void ConfigureFileUpdate(Mock<IOnPremiseAspectEngine> engine,
            AspectEngineDataFile config)
        {
            string dataFile = @"C:\test\tempFile.dat";
            string tempFile = @"C:\test\dataFile.dat";
            engine.Setup(e => e.TempDataDirPath).Returns(@"C:\test");
            engine.Setup(e => e.GetDataFileMetaData(It.IsAny<string>())).Returns(config);
            config.TempDataFilePath = tempFile;
            config.Configuration.DataFilePath = dataFile;

            // Configure file wrapper to return specified creation dates 
            // for data files.
            _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(It.Is<string>(s => s == dataFile)))
                .Returns(new DateTime(2018, 05, 11, 12, 0, 0));
            _fileWrapper.Setup(w => w.GetLastWriteTimeUtc(It.Is<string>(s => s == tempFile)))
                .Returns(new DateTime(2018, 05, 10, 12, 0, 0));
        }

        private void ConfigureHttpNoUpdateAvailable()
        {
            // Configure the mock HTTP handler to return an 'NotModified' 
            // status code.
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Callback((HttpRequestMessage request) =>
                {
                })
                .Returns(new HttpResponseMessage(System.Net.HttpStatusCode.NotModified)
                {
                    Content = new StringContent("<empty />", Encoding.UTF8, "application/xml"),
                });
        }

        private void ConfigureHttpTooManyRequests()
        {
            // Configure the mock HTTP handler to return a 429 
            // 'TooManyRequests' status code.
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Callback((HttpRequestMessage request) =>
                {
                })
                .Returns(new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests)
                {
                    Content = new StringContent("<empty />", Encoding.UTF8, "application/xml"),
                });
        }

        private void ConfigureHttpStatusCode(System.Net.HttpStatusCode statusCode)
        {
            // Configure the mock HTTP handler to return the specified
            // status code.
            _httpHandler.Setup(h => h.Send(It.IsAny<HttpRequestMessage>()))
                .Callback((HttpRequestMessage request) =>
                {
                })
                .Returns(new HttpResponseMessage(statusCode)
                {
                    Content = new StringContent("<empty />", Encoding.UTF8, "application/xml"),
                });
        }

        private static TimeSpan GetTimerDueTime(Timer timer)
        {
            // We use reflection to get the due time of the next check
            // from the update timer.
            // This is because we can only access the value through private
            // fields.
            // If this fails in future, it may be because the internal
            // implementation of the timer has changed and the field names
            // are different.
            // At time of writing we're looking at an unsigned integer field:
            //   timer._timer._timer._dueTime
            // This is the number of milliseconds until the next update
            // will fire.
            string timerFieldName = "_timer";
            string dueTimeFieldName = "_dueTime";
            var privateFlags =
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance;
            var field = timer.GetType().GetField(timerFieldName, privateFlags);
            var fieldValue = field.GetValue(timer);
            field = fieldValue.GetType().GetField(timerFieldName, privateFlags);
            fieldValue = field.GetValue(fieldValue);
            field = fieldValue.GetType().GetField(dueTimeFieldName, privateFlags);
            fieldValue = field.GetValue(fieldValue);
            return TimeSpan.FromMilliseconds((uint)fieldValue);
        }

        /// <summary>
        /// Create every timer with the race, and tell it when a check starts
        /// and when it completes.
        /// </summary>
        private void ConfigureTimerRace(TimerRace race)
        {
            _timerFactory.Setup(f => f(
                It.IsAny<TimerCallback>(),
                It.IsAny<object>(),
                It.IsAny<TimeSpan>()))
                .Returns((TimerCallback callback, object state,
                    TimeSpan interval) => race.Create(callback, state));
            _dataUpdate.CheckForUpdateStarted += (sender, e) =>
                race.CheckStarted(e.DataFile);
            _dataUpdate.CheckForUpdateComplete += (sender, e) =>
                race.CheckWentPastTimer(e.DataFile, "completed");
        }

        /// <summary>
        /// Data file that tells the race when a check re-registers it, which
        /// a check that applied an update does after clearing its timer and
        /// before creating the next one.
        /// </summary>
        private sealed class RaceDataFile : AspectEngineDataFile
        {
            private readonly TimerRace _race;

            public RaceDataFile(TimerRace race)
            {
                _race = race;
            }

            public override bool AutomaticUpdatesEnabled
            {
                get
                {
                    _race.CheckWentPastTimer(this, "re-registered");
                    return base.AutomaticUpdatesEnabled;
                }
            }
        }

        /// <summary>
        /// Forces a check to reach its timer before registration has stored
        /// it. Creating the first timer starts the check on a thread of its
        /// own, and registration is then held until the check has gone past
        /// the point where it reads the timer, or has been waiting for
        /// <see cref="BlockedMilliseconds"/>. The check waits on nothing of
        /// the test's before then, so a wait that lasts is for something
        /// registration holds. The check is then held until registration
        /// has returned. Every wait is bounded, so a design that deadlocks
        /// fails rather than hangs, and each failure message lists what the
        /// two threads did in order.
        /// </summary>
        private sealed class TimerRace : IDisposable
        {
            private const int WaitSeconds = 10;
            // How long the check must keep waiting before registration is
            // released, so that a brief wait elsewhere is not taken for it.
            private const int BlockedMilliseconds = 100;
            private const int PollMilliseconds = 10;

            private readonly List<string> _events = new List<string>();
            private readonly ManualResetEventSlim _wentPast =
                new ManualResetEventSlim(false);
            private readonly ManualResetEventSlim _registered =
                new ManualResetEventSlim(false);
            private Thread _check;
            private int _timers;
            private int _wentPastOnce;
            private bool _registrationReleased;
            private bool _registeredInTime = true;
            private bool _checkFinished;

            public Timer First { get; private set; }

            public Timer Next { get; private set; }

            public int TimersCreated => Volatile.Read(ref _timers);

            public string Events
            {
                get
                {
                    lock (_events)
                    {
                        return " Events: [" +
                            string.Join(", ", _events) + "]";
                    }
                }
            }

            /// <summary>
            /// The timer factory. The first call is registration, which
            /// starts the check and waits for it. Later calls are the check
            /// creating the next timer. No timer created here calls the
            /// service.
            /// </summary>
            public Timer Create(TimerCallback callback, object state)
            {
                var timer = new Timer(_ => { }, null,
                    Timeout.Infinite, Timeout.Infinite);
                if (Interlocked.Increment(ref _timers) > 1)
                {
                    Next = timer;
                    Add("check created the next timer");
                    return timer;
                }
                First = timer;
                Add("registration created the first timer");
                _check = new Thread(() => callback(state))
                {
                    IsBackground = true
                };
                _check.Start();
                _registrationReleased = HoldRegistration(_check);
                return timer;
            }

            public void CheckStarted(AspectEngineDataFile file)
            {
                if (Thread.CurrentThread == _check)
                {
                    Add($"check started with {Name(file.Timer)} stored");
                }
            }

            /// <summary>
            /// Called at points after the check has read the timer. The
            /// first call on the check's thread lets registration go on,
            /// then waits until registration has returned.
            /// </summary>
            public void CheckWentPastTimer(
                AspectEngineDataFile file,
                string what)
            {
                if (Thread.CurrentThread != _check ||
                    Interlocked.Exchange(ref _wentPastOnce, 1) == 1)
                {
                    return;
                }
                Add($"check {what} with {Name(file.Timer)} stored");
                _wentPast.Set();
                _registeredInTime = _registered.Wait(
                    TimeSpan.FromSeconds(WaitSeconds));
            }

            public void RegistrationReturned(AspectEngineDataFile file)
            {
                Add($"registration returned with {Name(file.Timer)} stored");
                _registered.Set();
            }

            public void WaitForCheck()
            {
                _checkFinished = _check != null &&
                    _check.Join(TimeSpan.FromSeconds(WaitSeconds * 3));
            }

            public void AssertOrderForced()
            {
                Assert.IsNotNull(_check,
                    "Registration created no timer." + Events);
                Assert.IsTrue(_registrationReleased,
                    "The check neither went past the timer nor waited " +
                    "for registration." + Events);
                Assert.IsTrue(_registeredInTime,
                    "Registration did not return while the check waited." +
                    Events);
                Assert.IsTrue(_checkFinished,
                    "The check did not finish." + Events);
            }

            public void Dispose()
            {
                _registered.Set();
                _check?.Join(TimeSpan.FromSeconds(WaitSeconds));
                First?.Dispose();
                Next?.Dispose();
                _wentPast.Dispose();
                _registered.Dispose();
            }

            /// <summary>
            /// Wait until the check has gone past the timer, or has been
            /// waiting for <see cref="BlockedMilliseconds"/>.
            /// </summary>
            private bool HoldRegistration(Thread check)
            {
                var deadline = DateTime.UtcNow.AddSeconds(WaitSeconds);
                DateTime? waitingSince = null;
                while (DateTime.UtcNow < deadline)
                {
                    if (_wentPast.Wait(PollMilliseconds))
                    {
                        return true;
                    }
                    if ((check.ThreadState & ThreadState.WaitSleepJoin) == 0)
                    {
                        waitingSince = null;
                    }
                    else if (waitingSince == null)
                    {
                        waitingSince = DateTime.UtcNow;
                    }
                    else if (DateTime.UtcNow - waitingSince.Value >=
                        TimeSpan.FromMilliseconds(BlockedMilliseconds))
                    {
                        Add("check waited for registration");
                        return true;
                    }
                }
                return false;
            }

            private string Name(Timer timer)
            {
                if (timer == null)
                {
                    return "no timer";
                }
                if (timer == First)
                {
                    return "the first timer";
                }
                return timer == Next ? "the next timer" : "another timer";
            }

            private void Add(string message)
            {
                lock (_events)
                {
                    _events.Add(message);
                }
            }
        }
#endregion
    }
}