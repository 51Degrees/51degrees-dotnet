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
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Constants = FiftyOne.DeviceDetection.TestHelpers.Constants;
using ThreadState = System.Threading.ThreadState;
using Utils = FiftyOne.DeviceDetection.TestHelpers.Utils;

namespace FiftyOne.DeviceDetection.Hash.Tests.FlowElements
{
    /// <summary>
    /// One real engine refreshed from several threads, from its data file
    /// and from memory. One refresh of the engine runs at a time, each
    /// finishes without error, and the engine goes on answering. A refresh
    /// from memory holds several copies of the data file, so in a 32 bit
    /// process these tests take the base class's turn to hold a data set.
    /// </summary>
    [TestClass]
    public class ConcurrentRefreshTests : TestsBase
    {
        private const int Threads = 4;
        private const int RefreshesPerThread = 3;

        private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);

        private string _directory;
        private string _master;
        private byte[] _data;

        [TestInitialize]
        public override void Init()
        {
            base.Init();
            var source = Utils.GetFilePath(Constants.LITE_HASH_DATA_FILE_NAME);
            _directory = Directory.CreateDirectory(Path.Combine(
                Path.GetTempPath(),
                Path.GetRandomFileName())).FullName;
            _master = Path.Combine(_directory, source.Name);
            _data = File.ReadAllBytes(source.FullName);
            File.WriteAllBytes(_master, _data);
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
                _data = null;
                base.Cleanup();
            }
        }

        /// <summary>
        /// Several threads refresh the engine at once, each from the data
        /// file and from memory in turn. Every refresh finishes without
        /// error and the engine answers as it did before.
        /// </summary>
        [TestMethod]
        [DataRow(PerformanceProfiles.LowMemory)]
        [DataRow(PerformanceProfiles.MaxPerformance)]
        [DataRow(PerformanceProfiles.HighPerformance)]
        [DataRow(PerformanceProfiles.Balanced)]
        [DataRow(PerformanceProfiles.BalancedTemp)]
        public void Refresh_FromSeveralThreads_EachRefreshFinishes(
            PerformanceProfiles profile)
        {
            var loggerFactory = new LoggerFactory();
            var engine = Build(loggerFactory, profile);
            // Disposing the pipeline also disposes the engine.
            using (var pipeline = new PipelineBuilder(loggerFactory)
                .AddFlowElement(engine)
                .Build())
            {
                var before = Lookup(pipeline, engine);
                var identifier = engine.DataFiles.Single().Identifier;
                var completed = 0;
                engine.RefreshCompleted += (sender, e) =>
                    Interlocked.Increment(ref completed);
                var errors = new ConcurrentQueue<Exception>();

                using (var start = new Barrier(Threads))
                {
                    var threads = Enumerable.Range(0, Threads)
                        .Select(t => new Thread(() =>
                        {
                            start.SignalAndWait();
                            for (var i = 0; i < RefreshesPerThread; i++)
                            {
                                try
                                {
                                    Refresh(engine, identifier, (t + i) % 2 == 0);
                                }
                                catch (Exception e)
                                {
                                    errors.Enqueue(e);
                                }
                            }
                        })
                        { IsBackground = true })
                        .ToList();
                    threads.ForEach(t => t.Start());
                    foreach (var thread in threads)
                    {
                        Assert.IsTrue(
                            thread.Join(Wait),
                            "A refresh did not finish.");
                    }
                }

                Assert.IsEmpty(
                    errors,
                    "A refresh failed. " + string.Join(", ", errors));
                Assert.AreEqual(Threads * RefreshesPerThread, completed);
                Assert.AreEqual(
                    before,
                    Lookup(pipeline, engine),
                    "The engine does not answer as it did before.");
            }
        }

        /// <summary>
        /// A refresh started while another is reading its data waits for
        /// that refresh to finish before it runs.
        /// </summary>
        [TestMethod]
        [DataRow(PerformanceProfiles.LowMemory)]
        [DataRow(PerformanceProfiles.MaxPerformance)]
        public void Refresh_WhileAnotherIsInProgress_Waits(
            PerformanceProfiles profile)
        {
            var loggerFactory = new LoggerFactory();
            var engine = Build(loggerFactory, profile);
            // Disposing the pipeline also disposes the engine.
            using (var pipeline = new PipelineBuilder(loggerFactory)
                .AddFlowElement(engine)
                .Build())
            using (var gate = new GateStream(_data))
            {
                var identifier = engine.DataFiles.Single().Identifier;
                Exception firstError = null;
                Exception secondError = null;
                var openWhenSecondFinished = false;

                var first = new Thread(() =>
                {
                    try
                    {
                        engine.RefreshData(identifier, gate);
                    }
                    catch (Exception e)
                    {
                        firstError = e;
                    }
                })
                { IsBackground = true };
                var second = new Thread(() =>
                {
                    try
                    {
                        engine.RefreshData(identifier);
                    }
                    catch (Exception e)
                    {
                        secondError = e;
                    }
                    openWhenSecondFinished = gate.IsOpen;
                })
                { IsBackground = true };

                try
                {
                    first.Start();
                    Assert.IsTrue(
                        gate.Reading.Wait(Wait),
                        "The first refresh did not read its data.");
                    second.Start();
                    WaitUntilBlockedOrFinished(second);
                }
                finally
                {
                    gate.Open();
                }

                Assert.IsTrue(first.Join(Wait), "The first refresh did not finish.");
                Assert.IsTrue(second.Join(Wait), "The second refresh did not finish.");
                Assert.IsNull(firstError, $"The first refresh failed. {firstError}");
                Assert.IsNull(secondError, $"The second refresh failed. {secondError}");
                Assert.IsTrue(
                    openWhenSecondFinished,
                    "The second refresh finished while the first was still " +
                    "reading its data.");
            }
        }

        private DeviceDetectionHashEngine Build(
            ILoggerFactory loggerFactory,
            PerformanceProfiles profile) =>
            new DeviceDetectionHashEngineBuilder(loggerFactory)
                .SetPerformanceProfile(profile)
                .SetTempDirPath(Directory.CreateDirectory(
                    Path.Combine(_directory, "temp")).FullName)
                .SetAutoUpdate(false)
                .SetDataFileSystemWatcher(false)
                .SetDataUpdateOnStartup(false)
                .Build(_master, true);

        private void Refresh(
            DeviceDetectionHashEngine engine,
            string identifier,
            bool fromFile)
        {
            if (fromFile)
            {
                engine.RefreshData(identifier);
            }
            else
            {
                using (var stream = new MemoryStream(
                    _data, 0, _data.Length, false, true))
                {
                    engine.RefreshData(identifier, stream);
                }
            }
        }

        // Returns once the thread is blocked, as it is while it waits for a
        // lock, or has finished.
        private static void WaitUntilBlockedOrFinished(Thread thread)
        {
            var clock = Stopwatch.StartNew();
            while (thread.IsAlive &&
                (thread.ThreadState & ThreadState.WaitSleepJoin) == 0 &&
                clock.Elapsed < Wait)
            {
                Thread.Sleep(1);
            }
        }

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

        /// <summary>
        /// The data, read through a stream whose reads wait until the test
        /// opens it. It is not a <see cref="MemoryStream"/>, so the engine
        /// reads it in blocks.
        /// </summary>
        private sealed class GateStream : Stream
        {
            private readonly MemoryStream _inner;
            private readonly ManualResetEventSlim _open =
                new ManualResetEventSlim();

            public GateStream(byte[] data)
            {
                _inner = new MemoryStream(data, false);
            }

            // Set when the first read starts.
            public ManualResetEventSlim Reading { get; } =
                new ManualResetEventSlim();

            public bool IsOpen => _open.IsSet;

            public void Open() => _open.Set();

            public override bool CanRead => true;

            public override bool CanSeek => true;

            public override bool CanWrite => false;

            public override long Length => _inner.Length;

            public override long Position
            {
                get => _inner.Position;
                set => _inner.Position = value;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                Reading.Set();
                _open.Wait();
                return _inner.Read(buffer, offset, count);
            }

            public override long Seek(long offset, SeekOrigin origin) =>
                _inner.Seek(offset, origin);

            public override void Flush()
            {
            }

            public override void SetLength(long value) =>
                throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) =>
                throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    _inner.Dispose();
                    _open.Dispose();
                    Reading.Dispose();
                }
                base.Dispose(disposing);
            }
        }
    }
}
