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
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Core.TypedMap;
using FiftyOne.Pipeline.Engines.Configuration;
using FiftyOne.Pipeline.Engines.TestHelpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace FiftyOne.Pipeline.Engines.Tests.FlowElements
{
    [TestClass]
    public class AspectEngineLazyLoadTests
    {
        private EmptyEngine _engine;

        private TestLoggerFactory _loggerFactory;

        /// <summary>
        /// How long a test waits for a step before it reads as a hang. It is
        /// also the lazy loading timeout in the tests that are not about the
        /// timeout.
        /// </summary>
        private const int HangGuardMS = 60000;

        /// <summary>
        /// The lazy loading timeout in the tests that let it run out. The
        /// engine is held for all of it, so its length does not matter.
        /// </summary>
        private const int ShortTimeoutMS = 50;

        /// <summary>
        /// Holds an engine given to <see cref="Hold"/> part way through its
        /// processing, after it has set the first value and before the
        /// second, until the test sets it.
        /// </summary>
        private readonly ManualResetEventSlim _gate =
            new ManualResetEventSlim(false);

        private readonly List<EmptyEngine> _engines = new List<EmptyEngine>();

        private CancellationTokenSource _cancellationTokenSource = 
            new CancellationTokenSource();

        [TestInitialize]
        public void Init()
        {
            _loggerFactory = new TestLoggerFactory();
            _engine = Build(new LazyLoadingConfiguration(HangGuardMS,
                    _cancellationTokenSource.Token));
        }

        /// <summary>
        /// Builds an engine that is disposed when the test ends. One that
        /// is not logs a warning when it is collected, which could be
        /// during the test.
        /// </summary>
        private EmptyEngine Build(LazyLoadingConfiguration configuration)
        {
            var engine = new EmptyEngineBuilder(_loggerFactory)
                .SetLazyLoading(configuration)
                .Build();
            _engines.Add(engine);
            return engine;
        }

        private void Hold(EmptyEngine engine)
        {
            engine.OnWillDelayProcessEngine += () => _gate.Wait();
        }

        /// <summary>
        /// Fails unless the call returns while the engine is held. What the
        /// call throws is thrown here.
        /// </summary>
        private void AssertReturnsWhileHeld(Action call)
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try { call(); }
                catch (Exception e) { error = e; }
            }) { IsBackground = true };
            thread.Start();
            var returned = thread.Join(HangGuardMS);
            if (returned == false)
            {
                _gate.Set();
                thread.Join();
            }
            Assert.IsTrue(returned,
                "The call waited for the engine to finish processing.");
            if (error != null)
            {
                ExceptionDispatchInfo.Capture(error).Throw();
            }
        }

        /// <summary>
        /// Fails unless the read waits while the engine is held, then lets
        /// the engine finish and returns what was read.
        /// </summary>
        private T AssertWaitsForTheEngine<T>(Func<T> read)
        {
            T value = default;
            Exception error = null;
            var thread = new Thread(() =>
            {
                try { value = read(); }
                catch (Exception e) { error = e; }
            }) { IsBackground = true };
            thread.Start();
            SpinWait.SpinUntil(
                () => thread.IsAlive == false || IsWaiting(thread),
                HangGuardMS);
            var waited = thread.IsAlive;
            _gate.Set();
            thread.Join();
            Assert.IsNull(error, $"The read failed. {error}");
            Assert.IsTrue(waited,
                "The read did not wait for the engine to finish processing.");
            return value;
        }

        private static bool IsWaiting(Thread thread) =>
            (thread.ThreadState & ThreadState.WaitSleepJoin)
                != 0;

        [TestCleanup]
        public void Cleanup()
        {
            _gate.Set();
            foreach (var engine in _engines)
            {
                engine.Dispose();
            }
            for(int i = 0, n = _loggerFactory.Loggers.Count; i < n; ++i)
            {
                foreach (var entry in _loggerFactory.Loggers[i].ExtendedEntries)
                {
                    Console.WriteLine($"[LOGGER {i} LOGS] [{entry.Timestamp:O}] {entry.LogLevel} > {entry.Message} | {entry.Exception}");
                }
            }
            // Check that no errors or warnings were logged.
            foreach (var logger in _loggerFactory.Loggers)
            {
                logger.AssertMaxErrors(0);
                logger.AssertMaxWarnings(0);
            }
        }

        /// <summary>
        /// Check that lazy loading works as expected:
        /// 1. The process method returns immediately.
        /// 2. Getting the value from the engine data will cause the 
        /// process to wait until processing has finished.
        /// Both hold with and without a cancellation token.
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void AspectEngineLazyLoad_Process(bool withToken)
        {
            // Arrange
            if (withToken == false)
            {
                _engine = Build(new LazyLoadingConfiguration(HangGuardMS));
            }
            Hold(_engine);

            // Act
            var evidence = new Dictionary<string, object>()
            {
                { "user-agent", "1234" }
            };
            var mockData = MockFlowData.CreateFromEvidence(evidence, false);
            // Use the mock flow data to populate this variable with the 
            // engine data from the call to process.
            EmptyEngineData engineData = null;
            mockData.Setup(d => d.GetOrAdd(It.IsAny<ITypedKey<EmptyEngineData>>(),
                It.IsAny<Func<IPipeline, EmptyEngineData>>()))
                .Callback((ITypedKey<EmptyEngineData> k, Func<IPipeline, EmptyEngineData> f) =>
                {
                    engineData = f(mockData.Object.Pipeline);
                })
                .Returns((ITypedKey<EmptyEngineData> k, Func<IPipeline, EmptyEngineData> f) =>
                {
                    return engineData;
                });
            var data = mockData.Object;

            // Process the data. This returns before the task is complete.
            AssertReturnsWhileHeld(() => _engine.Process(data));
            Assert.IsFalse(engineData.ProcessTask.IsCompleted);

            // Assert
            Assert.AreEqual(2,
                AssertWaitsForTheEngine(() => engineData.ValueTwo));
            // Check that the task is now complete (because the code to get
            // the property value will wait until it is complete)
            Assert.IsTrue(engineData.ProcessTask.IsCompleted);
        }

        /// <summary>
        /// Check that accessing a lazy loaded property that
        /// takes longer than the timeout works as expected.
        /// </summary>
        [TestMethod]
        public void AspectEngineLazyLoad_PropertyTimeout()
        {
            // Arrange
            // An engine that is held for longer than its timeout.
            _engine = Build(new LazyLoadingConfiguration(ShortTimeoutMS,
                    _cancellationTokenSource.Token));
            Hold(_engine);

            // Act
            var evidence = new Dictionary<string, object>()
            {
                { "user-agent", "1234" }
            };
            // Use the mock flow data to populate this variable with the
            // engine data from the call to process.
            var mockData = MockFlowData.CreateFromEvidence(evidence, false);
            EmptyEngineData engineData = null;
            mockData.Setup(d => d.GetOrAdd(It.IsAny<ITypedKey<EmptyEngineData>>(),
                It.IsAny<Func<IPipeline, EmptyEngineData>>()))
                .Callback((ITypedKey<EmptyEngineData> k, Func<IPipeline, EmptyEngineData> f) =>
                {
                    engineData = f(mockData.Object.Pipeline);
                })
                .Returns((ITypedKey<EmptyEngineData> k, Func<IPipeline, EmptyEngineData> f) =>
                {
                    return engineData;
                });
            var data = mockData.Object;

            // Process the data
            AssertReturnsWhileHeld(() => _engine.Process(data));
            // Attempt to get the value. This should cause the timeout
            // to be triggered.
            Assert.ThrowsExactly<TimeoutException>(() =>
                AssertReturnsWhileHeld(() =>
                {
                    var result = engineData.ValueTwo;
                }));
        }

        /// <summary>
        /// Check that a lazy loaded property that takes longer than the
        /// timeout raises a TimeoutException when the lazy loading
        /// configuration has no cancellation token.
        /// </summary>
        [TestMethod]
        public void AspectEngineLazyLoad_PropertyTimeoutWithoutToken()
        {
            // Arrange
            // An engine whose lazy loading has a timeout but no
            // cancellation token, and that is held for longer than the
            // timeout.
            var engine = Build(new LazyLoadingConfiguration(ShortTimeoutMS));
            Hold(engine);

            // Act
            var evidence = new Dictionary<string, object>()
            {
                { "user-agent", "1234" }
            };
            // Use the mock flow data to populate this variable with the
            // engine data from the call to process.
            var mockData = MockFlowData.CreateFromEvidence(evidence, false);
            EmptyEngineData engineData = null;
            mockData.Setup(d => d.GetOrAdd(It.IsAny<ITypedKey<EmptyEngineData>>(),
                It.IsAny<Func<IPipeline, EmptyEngineData>>()))
                .Callback((ITypedKey<EmptyEngineData> k, Func<IPipeline, EmptyEngineData> f) =>
                {
                    engineData = f(mockData.Object.Pipeline);
                })
                .Returns((ITypedKey<EmptyEngineData> k, Func<IPipeline, EmptyEngineData> f) =>
                {
                    return engineData;
                });
            var data = mockData.Object;

            // Process the data
            AssertReturnsWhileHeld(() => engine.Process(data));
            // Attempt to get the value. This should cause the timeout to be
            // triggered, and not fail on the absent cancellation token.
            Assert.ThrowsExactly<TimeoutException>(() =>
                AssertReturnsWhileHeld(() =>
                {
                    var result = engineData.ValueTwo;
                }));
        }

        /// <summary>
        /// Check that activating the cancellation token while
        /// waiting for processing for a lazy loaded property to
        /// complete will function as expected.
        /// </summary>
        [TestMethod]
        public void AspectEngineLazyLoad_ProcessCancelled()
        {
            // Arrange
            Hold(_engine);

            // Act
            var evidence = new Dictionary<string, object>()
            {
                { "user-agent", "1234" }
            };
            // Use the mock flow data to populate this variable with the
            // engine data from the call to process.
            var mockData = MockFlowData.CreateFromEvidence(evidence, false);
            EmptyEngineData engineData = null;
            mockData.Setup(d => d.GetOrAdd(It.IsAny<ITypedKey<EmptyEngineData>>(),
                It.IsAny<Func<IPipeline, EmptyEngineData>>()))
                .Callback((ITypedKey<EmptyEngineData> k, Func<IPipeline, EmptyEngineData> f) =>
                {
                    engineData = f(mockData.Object.Pipeline);
                })
                .Returns((ITypedKey<EmptyEngineData> k, Func<IPipeline, EmptyEngineData> f) =>
                {
                    return engineData;
                });
            var data = mockData.Object;

            // Process the data
            AssertReturnsWhileHeld(() => _engine.Process(data));

            // Cancel once this thread is waiting for the value. The engine
            // is held, so only the cancellation can end the wait.
            var reader = Thread.CurrentThread;
            new Thread(() =>
            {
                SpinWait.SpinUntil(() => IsWaiting(reader), HangGuardMS);
                _cancellationTokenSource.Cancel();
            }) { IsBackground = true }.Start();

            // Attempt to get the value.
            Assert.ThrowsExactly<OperationCanceledException>(() =>
            {
                var result = engineData.ValueTwo;
            });
            // This assert can help work out what is happening if the test fails.
            Assert.IsTrue(_cancellationTokenSource.IsCancellationRequested);
        }

        /// <summary>
        /// Check that throwing an exception from the engine's process method
        /// will be properly passed up through the lazy loading method.
        /// </summary>
        [TestMethod]
        public void AspectEngineLazyLoad_ProcessErrored()
        {
            // Arrange
            // Set the engine to throw an exception while processing
            var exceptionMessage = "an exception message";
            _engine.SetException(new Exception(exceptionMessage));
            // Act
            var evidence = new Dictionary<string, object>()
            {
                { "user-agent", "1234" }
            };
            // Use the mock flow data to populate this variable with the 
            // engine data from the call to process.
            var mockData = MockFlowData.CreateFromEvidence(evidence, false);
            EmptyEngineData engineData = null;
            mockData.Setup(d => d.GetOrAdd(It.IsAny<ITypedKey<EmptyEngineData>>(),
                It.IsAny<Func<IPipeline, EmptyEngineData>>()))
                .Callback((ITypedKey<EmptyEngineData> k, Func<IPipeline, EmptyEngineData> f) =>
                {
                    engineData = f(mockData.Object.Pipeline);
                })
                .Returns((ITypedKey<EmptyEngineData> k, Func<IPipeline, EmptyEngineData> f) =>
                {
                    return engineData;
                });
            var data = mockData.Object;

            // Process the data
            _engine.Process(data);


            // Attempt to get the value.
            try
            {
                var result = engineData.ValueOne;
            }
            catch (Exception e)
            {
                Assert.IsTrue(e is Exception);
                Assert.IsNotNull(e.InnerException);
                Assert.AreEqual(
                    $"One or more errors occurred. ({exceptionMessage})",
                    e.InnerException.Message);
            }
        }

        /// <summary>
        /// Check that throwing an exception from more than one engine's
        /// process method will be properly passed up through the lazy loading
        /// method and result in an AggregateException.
        /// </summary>
        [TestMethod]
        public void AspectEngineLazyLoad_ProcessMultipleErrored()
        {
            // Arrange
            // Set the engine to throw an exception while processing
            var exceptionMessage = "an exception message";
            var engine2 = Build(new LazyLoadingConfiguration(HangGuardMS,
                    _cancellationTokenSource.Token));
            _engine.SetException(new Exception(exceptionMessage));
            engine2.SetException(new Exception(exceptionMessage));
            // Act
            var evidence = new Dictionary<string, object>()
            {
                { "user-agent", "1234" }
            };
            // Use the mock flow data to populate this variable with the 
            // engine data from the call to process.
            var mockData = MockFlowData.CreateFromEvidence(evidence, false);
            EmptyEngineData engineData = null;
            mockData.Setup(d => d.GetOrAdd(It.IsAny<ITypedKey<EmptyEngineData>>(),
                It.IsAny<Func<IPipeline, EmptyEngineData>>()))
                .Callback((ITypedKey<EmptyEngineData> k, Func<IPipeline, EmptyEngineData> f) =>
                {
                    if (engineData == null)
                    {
                        engineData = f(mockData.Object.Pipeline);
                    }
                })
                .Returns((ITypedKey<EmptyEngineData> k, Func<IPipeline, EmptyEngineData> f) =>
                {
                    return engineData;
                });
            var data = mockData.Object;

            // Process the data twice
            _engine.Process(data);
            engine2.Process(data);

            // Attempt to get the value.
            try
            {
                var result = engineData.ValueOne;
            }
            catch (Exception e)
            {
                Assert.IsTrue(e is AggregateException);
                Assert.IsNotNull(((AggregateException)e).InnerExceptions);
                Assert.HasCount(2, ((AggregateException)e).InnerExceptions);
                Assert.AreEqual(
                    $"One or more errors occurred. ({exceptionMessage})",
                    ((AggregateException)e).InnerExceptions[0].Message);
                Assert.AreEqual(
                    $"One or more errors occurred. ({exceptionMessage})",
                    ((AggregateException)e).InnerExceptions[1].Message);
            }
        }



        /// <summary>
        /// Test that accessing results from an engine with Lazy Loading 
        /// enabled works as expected.
        /// <list type="number">
        /// <item>
        /// The call to <c>flowData.Process()</c> should complete while the
        /// dummy engine is held part way through its processing.
        /// </item>
        /// <item>
        /// As 'ValueOne' is populated before the dummy engine is held, its
        /// value should be accessible while it is.
        /// </item>
        /// <item>
        /// As 'ValueTwo' is populated after the dummy engine is let go, its
        /// value should not be accessible until then.
        /// </item>
        /// </list>
        /// </summary>
        [TestMethod]
        public void AspectEngineLazyLoad_Itegrated()
        {
            // Arrange
            var didSetValueOne = new ManualResetEventSlim(false);
            _engine.OnWillDelayProcessEngine += didSetValueOne.Set;
            Hold(_engine);
            var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(_engine)
                .Build();

            // Act
            using (var flowData = pipeline.CreateFlowData())
            {
                AssertReturnsWhileHeld(() => flowData.Process());

                // Assert
                var data = flowData.Get<EmptyEngineData>();
                Assert.IsNotNull(data);
                Assert.IsTrue(didSetValueOne.Wait(HangGuardMS),
                    "The engine did not start processing.");

                var valueOne = 0;
                AssertReturnsWhileHeld(() => valueOne = data.ValueOne);
                Assert.AreEqual(1, valueOne);
                Assert.IsFalse(data.ProcessTask.IsCompleted);
                Assert.AreEqual(2,
                    AssertWaitsForTheEngine(() => data.ValueTwo));
            }
        }

        /// <summary>
        /// Test that accessing results using the 'AsDictionary' method
        /// from an engine with Lazy Loading enabled works as expected.
        /// The call to 'AsDictionary' should wait until processing 
        /// is complete before returning and all expected properties
        /// should be present in the dictionary.
        /// </summary>
        [TestMethod]
        public void AspectEngineLazyLoad_Itegrated_AsDictionary()
        {
            // Arrange
            Hold(_engine);
            var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(_engine)
                .Build();

            // Act
            using (var flowData = pipeline.CreateFlowData())
            {
                AssertReturnsWhileHeld(() => flowData.Process());

                // Assert
                var data = flowData.Get<EmptyEngineData>();
                Assert.IsNotNull(data);
                var dictionary =
                    AssertWaitsForTheEngine(() => data.AsDictionary());
                Assert.AreEqual(1, dictionary[EmptyEngineData.VALUE_ONE_KEY]);
                Assert.AreEqual(2, dictionary[EmptyEngineData.VALUE_TWO_KEY]);
            }
        }
    }
}
