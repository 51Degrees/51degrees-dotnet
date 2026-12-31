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

using FiftyOne.Pipeline.AgentSignature.Data;
using FiftyOne.Pipeline.AgentSignature.FlowElement;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// Requests are answered, and the element is disposed, while a line is
    /// still being logged.
    /// </summary>
    [TestClass]
    public class BlockingLoggerTests
    {
        private const int Waiting = 4;
        private const string Missing = "could not be read because";
        private const string LimitReached =
            "because the request failed with TaskCanceledException";
        private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);

        /// <summary>
        /// Requests that wait for one fetch, and one that comes after it,
        /// are answered, and the element is disposed, whilst the logger
        /// holds the line that says the fetch failed. That line is written
        /// once the logger lets go, once only, and as a warning, because the
        /// fetch failed before the element was disposed. A fetch that ends at
        /// its time limit has its line then, and no other line after it.
        /// </summary>
        /// <param name="line">The line the fetch leads to.</param>
        /// <param name="inIsEnabled">
        /// True where IsEnabled blocks, and false where Log does.
        /// </param>
        [TestMethod]
        [DataRow(Missing, false)]
        [DataRow(Missing, true)]
        [DataRow(LimitReached, false)]
        [DataRow(LimitReached, true)]
        public void NoRequestWaitsForTheLogger(string line, bool inIsEnabled)
        {
            var waiting = new WaitingHandler(WaitingStep.Response);
            var loggers = new BlockingLoggers(inIsEnabled);
            try
            {
                var requests = Task.Run(() => Send(
                    loggers,
                    line == LimitReached
                        ? (HttpMessageHandler)waiting
                        : new FakeHttpHandler()));
                Assert.IsTrue(
                    requests.Wait(Guard), "Expected every request to be answered.");
                CollectionAssert.AreEqual(
                    Enumerable.Repeat(
                        "Unverified DirectoryUnavailable", Waiting + 1)
                        .ToArray(),
                    requests.Result);
                Assert.IsTrue(loggers.Entered.Wait(Guard));
                Assert.AreEqual(0, loggers.Written.Length);

                loggers.Release();
                Assert.IsTrue(SpinWait.SpinUntil(
                    () => loggers.Written.Length > 0, Guard));
                waiting.Settle(null);
                Thread.Sleep(100);
                var written = loggers.Written.Single();
                StringAssert.Contains(written, line);
                StringAssert.StartsWith(written, "Warning: ");
            }
            finally
            {
                loggers.Release();
                waiting.Settle(null);
            }
        }

        /// <summary>
        /// A registry is read to its end whilst the logger holds the line
        /// for its first card. The count of its cards, which waits behind
        /// that line, is a warning although the element was disposed before
        /// it could be written.
        /// </summary>
        [TestMethod]
        public void ARegistryIsNotHeldUp()
        {
            var loggers = new BlockingLoggers(false);
            try
            {
                var request = Task.Run(() => RegistryLogTests.Run(
                    loggers,
                    "https://card.example/missing\n" +
                        "https://card.example/good\n",
                    TimeSpan.FromSeconds(20),
                    waitForLines: false).AgentSignatureName.Value);
                Assert.IsTrue(request.Wait(Guard));
                Assert.AreEqual("Example Bot", request.Result);

                loggers.Release();
                Assert.IsTrue(SpinWait.SpinUntil(
                    () => loggers.Written.Length > 1, Guard));
                var written = loggers.Written;
                Assert.AreEqual(2, written.Length);
                StringAssert.StartsWith(
                    written[0], "Warning: The agent card at ");
                StringAssert.StartsWith(
                    written[1], "Warning: 1 of the 2 agent cards ");
            }
            finally
            {
                loggers.Release();
            }
        }

        private static string[] Send(
            ILoggerFactory loggers,
            HttpMessageHandler handler)
        {
            using (var client = new HttpClient(handler, false))
            using (var pipeline = new PipelineBuilder(
                NullLoggerFactory.Instance)
                .AddFlowElement(new AgentSignatureElementBuilder(loggers)
                    .SetHttpClient(client)
                    .SetClock(() => RuleRequest.Now)
                    .SetFetchTimeout(TimeSpan.FromMilliseconds(500))
                    .SetWaitBudget(TimeSpan.FromSeconds(20))
                    .SetMaxWaitingRequests(Waiting)
                    .Build())
                .Build())
            {
                string Read()
                {
                    using (var data = pipeline.CreateFlowData())
                    {
                        foreach (var entry in RuleRequest.Evidence(
                            new SigningOptions
                            {
                                SignatureAgent = RuleRequest.AgentOrigin,
                                Created = RuleRequest.Now,
                                Expires = RuleRequest.Now.AddMinutes(5),
                            }))
                        {
                            data.AddEvidence(entry.Key, entry.Value);
                        }
                        data.Process();
                        var result = data.Get<IAgentSignatureData>();
                        return result.AgentSignature.Value + " " +
                            result.AgentSignatureReason.Value;
                    }
                }

                // Threads of their own, so that they all wait at once.
                var waiting = Enumerable.Range(0, Waiting)
                    .Select(_ => Task.Factory.StartNew(
                        Read,
                        CancellationToken.None,
                        TaskCreationOptions.LongRunning,
                        TaskScheduler.Default))
                    .ToArray();
                Task.WaitAll(waiting);
                return waiting.Select(task => task.Result)
                    .Concat(new[] { Read() }).ToArray();
            }
        }

        /// <summary>
        /// Loggers that hold the element's own lines until told to let go.
        /// The lines of the base classes of every element and its data are
        /// let through.
        /// </summary>
        private sealed class BlockingLoggers : ILoggerFactory, ILogger
        {
            private readonly ManualResetEventSlim _released =
                new ManualResetEventSlim();
            private readonly List<string> _written = new List<string>();
            private readonly bool _inIsEnabled;

            public BlockingLoggers(bool inIsEnabled)
            {
                _inIsEnabled = inIsEnabled;
            }

            public ManualResetEventSlim Entered { get; } =
                new ManualResetEventSlim();

            public string[] Written
            {
                get
                {
                    lock (_written)
                    {
                        return _written.ToArray();
                    }
                }
            }

            public void Release() => _released.Set();

            public void AddProvider(ILoggerProvider provider)
            {
            }

            public ILogger CreateLogger(string categoryName) => this;

            public IDisposable BeginScope<TState>(TState state) => null;

            public bool IsEnabled(LogLevel logLevel)
            {
                if (_inIsEnabled && logLevel >= LogLevel.Warning)
                {
                    Block();
                }
                return true;
            }

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception exception,
                Func<TState, Exception, string> formatter)
            {
                var text = formatter(state, exception);
                if (text.StartsWith("FlowElement ", StringComparison.Ordinal) ||
                    text.StartsWith("Data '", StringComparison.Ordinal))
                {
                    return;
                }
                Block();
                lock (_written)
                {
                    _written.Add(logLevel + ": " + text);
                }
            }

            public void Dispose()
            {
            }

            private void Block()
            {
                Entered.Set();
                _released.Wait();
            }
        }
    }
}
