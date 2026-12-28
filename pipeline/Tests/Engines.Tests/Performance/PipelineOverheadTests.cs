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

using FiftyOne.Caching;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Caching;
using FiftyOne.Pipeline.Engines.Configuration;
using FiftyOne.Pipeline.Engines.TestHelpers;
using FiftyOne.Pipeline.Tests.Shared;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.Engines.Tests.Performance
{
    [TestClass]
    /// <summary>
    /// These tests use a pipeline with an engine that does nothing to check 
    /// various aspects of the performance overhead of the pipeline as a whole.
    /// </summary>
    public class PipelineOverheadTests
    {
        /// <summary>
        /// The most processor time a Process call may cost, in milliseconds.
        /// Processor time is what the call itself uses, however busy the
        /// machine is. These tests only look for gross performance problems,
        /// so the limit is over three times the most a quiet machine took
        /// below, and is the same on every machine. Measured by elapsed
        /// time, which is no less, per call at rc 41d4145, slowest first:
        /// - AMD EPYC 7551, 64 processors, Linux, quiet (issue #301):
        ///   no cache 0.1109 to 0.1384 ms, cache 0.1091 to 0.1221 ms,
        ///   concurrency about 0.123 ms on each of 64 threads.
        /// - GitHub's runners: under the old limit of 0.1 ms. Each test
        ///   writes its measurement, with the machine's operating system,
        ///   .NET version and processor count, as a "Build log: " line,
        ///   which each CI job's log shows (ci/build-log-lines.ps1).
        /// A call on 64 threads costs about what it costs on one, so the
        /// thread count does not on its own change whether a test passes.
        /// </summary>
        private const double MaxMsPerCall = 0.5;

        /// <summary>
        /// The machine a measurement was taken on, for the build log.
        /// </summary>
        private static string Machine =>
            $"{RuntimeInformation.OSDescription}, " +
            $"{RuntimeInformation.FrameworkDescription}, " +
            $"{Environment.ProcessorCount} processors";

        private IPipeline _pipeline;
        private EmptyEngine _engine;

        [TestInitialize]
        public void Initialise()
        {
            var loggerFactory = new LoggerFactory();
            var builder = new PipelineBuilder(loggerFactory);
            _engine = new EmptyEngineBuilder(loggerFactory)
                .Build() as EmptyEngine;

            _pipeline = builder.AddFlowElement(_engine)
                .Build();
        }

        private Timer CreateTimer(TimerCallback callback, object state, TimeSpan interval)
        {
            return new Timer(callback, state, interval, TimeSpan.FromMilliseconds(-1));
        }

        /// <summary>
        /// Check that the overhead of the pipeline is not too high.
        /// Note that this test is only intended to catch gross performance
        /// problems. In general, the overhead of the pipeline should be
        /// well below this threshold.
        /// </summary>
        [TestMethod]
        public void PipelineOverhead_NoCache()
        {
            int iterations = 10000;
            var start = ThreadCpuTime.Now;
            for (int i = 0; i < iterations; i++)
            {
                using (var flowData = _pipeline.CreateFlowData())
                {
                    flowData.Process();
                }
            }

            double msOverheadPerCall =
                (ThreadCpuTime.Now - start).TotalMilliseconds / iterations;
            Console.WriteLine($"Build log: PipelineOverhead_NoCache " +
                $"{msOverheadPerCall}ms per call ({Machine})");
            Assert.IsLessThan(MaxMsPerCall,
                msOverheadPerCall, $"Pipeline overhead per Process call was " +
                $"{msOverheadPerCall}ms. Maximum permitted is {MaxMsPerCall}ms");
        }

        /// <summary>
        /// Check that the overhead of the pipeline is not too high.
        /// Note that this test is only intended to catch gross performance
        /// problems. In general, the overhead of the pipeline should be
        /// well below this threshold.
        /// </summary>
        [TestMethod]
        public void PipelineOverhead_Cache()
        {
            _engine.SetCache(new DefaultFlowCache(new CacheConfiguration()
            {
                Builder = new LruPutCacheBuilder(),
                Size = 100
            }));
            // Count the calls that reach the engine, as only the first should
            // when the cache is working.
            int processed = 0;
            _engine.OnProcessEngineEntered +=
                () => Interlocked.Increment(ref processed);

            int iterations = 10000;
            var start = ThreadCpuTime.Now;
            for (int i = 0; i < iterations; i++)
            {
                using (var flowData = _pipeline.CreateFlowData()) {
                    flowData.AddEvidence("test.value", 10)
                        .Process();
                }
            }

            double msOverheadPerCall =
                (ThreadCpuTime.Now - start).TotalMilliseconds / iterations;
            Assert.AreEqual(1, processed,
                "Every call after the first should be answered from the " +
                "cache.");
            Console.WriteLine($"Build log: PipelineOverhead_Cache " +
                $"{msOverheadPerCall}ms per call ({Machine})");
            Assert.IsLessThan(MaxMsPerCall,
                msOverheadPerCall, $"Pipeline overhead per Process call was " +
                $"{msOverheadPerCall}ms. Maximum permitted is {MaxMsPerCall}ms");
        }

        /// <summary>
        /// Check that the overhead of the pipeline is not too high when
        /// running in multi-threaded environment. Each thread's processor
        /// time is measured. It does not include time spent waiting for
        /// another thread, which
        /// <see cref="Pipeline_ProcessDoesNotHoldUpAnotherThread"/> checks.
        /// Note that this test is only intended to catch gross performance
        /// problems. In general, the overhead of the pipeline should be
        /// well below this threshold.
        /// </summary>
        [TestMethod]
        public void PipelineOverhead_Concurrency()
        {
            int iterations = 10000;
            int threads = Environment.ProcessorCount;
            List<Task<TimeSpan>> tasks = new List<Task<TimeSpan>>();

            // Create the threads.
            // Each will create a FlowData instance and process it.
            for (int i = 0; i < threads; i++)
            {
                tasks.Add(new Task<TimeSpan>(() =>
                {
                    var start = ThreadCpuTime.Now;
                    for (int j = 0; j < iterations; j++)
                    {
                        using (var flowData = _pipeline.CreateFlowData()) {
                            flowData.Process();
                        }
                    }
                    return ThreadCpuTime.Now - start;
                }));
            }
            // Start all tasks together
            foreach (var task in tasks)
            {
                task.Start();
            }
            // Wait for tasks to complete.
            Task.WaitAll(tasks.ToArray());

            // Calculate the time per call from the task results.
            List<double> results = tasks
                .Select(t => t.Result.TotalMilliseconds / (double)iterations).ToList();
            Console.WriteLine($"Build log: PipelineOverhead_Concurrency " +
                $"{string.Join(",", results.OrderByDescending(r => r))}ms " +
                $"per call on {threads} threads ({Machine})");
            Assert.IsTrue(results.All(r => r < MaxMsPerCall),
                    $"Pipeline overhead per Process call was too high for " +
                    $"{results.Count(r => r >= MaxMsPerCall)} out of {threads} threads." +
                    $" Maximum permitted is {MaxMsPerCall}ms. Actual results: " +
                    $"{string.Join(",", results.OrderByDescending(r => r))}");
        }

        /// <summary>
        /// Check that a Process call does not stop to wait, such as for a
        /// sleep, which processor time does not show. The few waits that are
        /// allowed are for the runtime's own work, such as collecting
        /// garbage. The count is only there on Linux.
        /// </summary>
        [TestMethod]
        [OSCondition(OperatingSystems.Linux)]
        public void PipelineOverhead_DoesNotWait()
        {
            int iterations = 10000;
            var before = ThreadWaits.Count;
            for (int i = 0; i < iterations; i++)
            {
                using (var flowData = _pipeline.CreateFlowData())
                {
                    flowData.Process();
                }
            }

            var waits = ThreadWaits.Count - before;
            Console.WriteLine($"{waits} waits in {iterations} calls");
            Assert.IsLessThan(iterations / 10, waits,
                $"The thread waited {waits} times in {iterations} calls.");
        }

        /// <summary>
        /// Check that a Process call does not wait for one that is running on
        /// another thread. The first call is held in the engine, and the
        /// second has to finish while it is.
        /// </summary>
        [TestMethod]
        public void Pipeline_ProcessDoesNotHoldUpAnotherThread()
        {
            // Only ends the test if a call hangs.
            var hangGuard = TimeSpan.FromMinutes(1);
            using var held = new ManualResetEventSlim(false);
            using var release = new ManualResetEventSlim(false);
            int processed = 0;
            _engine.OnProcessEngineEntered += () =>
            {
                if (Interlocked.Increment(ref processed) == 1)
                {
                    held.Set();
                    release.Wait();
                }
            };
            void Process()
            {
                using (var flowData = _pipeline.CreateFlowData())
                {
                    flowData.Process();
                }
            }

            var first = new Thread(Process) { IsBackground = true };
            var second = new Thread(Process) { IsBackground = true };
            first.Start();
            var firstHeld = held.Wait(hangGuard);
            second.Start();
            var secondFinished = second.Join(hangGuard);
            release.Set();
            first.Join();
            second.Join();

            Assert.IsTrue(firstHeld, "The first call never reached the engine.");
            Assert.IsTrue(secondFinished,
                "A Process call waited for one running on another thread.");
        }
    }
}
