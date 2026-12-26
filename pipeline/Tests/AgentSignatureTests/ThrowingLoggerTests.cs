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
using FiftyOne.Pipeline.AgentSignature.Keys;
using FiftyOne.Pipeline.AgentSignature.Parsing;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Data;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// A logger that throws does not change what a request, a fetch, a read
    /// of a registry, or the reachability check comes to.
    /// </summary>
    [TestClass]
    public class ThrowingLoggerTests
    {
        /// <summary>
        /// A directory that is read, and has a line to write, is read. One
        /// that is not there is a failure, at once and for the next
        /// request, and is not left pending.
        /// </summary>
        /// <param name="fromIsEnabled">
        /// True where IsEnabled throws, and false where Log does.
        /// </param>
        /// <param name="found">Whether the directory is there.</param>
        [TestMethod]
        [DataRow(false, true)]
        [DataRow(true, true)]
        [DataRow(false, false)]
        [DataRow(true, false)]
        public void AFetchCompletes(bool fromIsEnabled, bool found)
        {
            var marker = "log " + Guid.NewGuid();
            var logger = new ThrowingLoggers(
                marker, fromIsEnabled, LogLevel.Debug);
            AssertNoneUnobserved(marker, () =>
            {
                using (var handler = new FakeHttpHandler())
                using (var client = new HttpClient(handler, false))
                {
                    if (found)
                    {
                        // A time in milliseconds has a line of its own.
                        handler.AddDirectory(
                            RuleRequest.DirectoryUrl,
                            RequestSigner.PublicPart(Fixtures.Ed25519Key())
                                .Replace("{", "{\"exp\":4889289600000,"));
                    }
                    using (var cache = new DirectoryCache(
                        new DirectoryFetcher(
                            client,
                            logger.CreateLogger(""),
                            () => RuleRequest.Now,
                            Constants.DEFAULT_MAX_RESPONSE_BYTES),
                        () => RuleRequest.Now,
                        10,
                        TimeSpan.FromHours(1),
                        TimeSpan.FromMinutes(5),
                        TimeSpan.FromSeconds(30),
                        TimeSpan.FromSeconds(30),
                        1))
                    {
                        Assert.IsTrue(SignatureAgentEntry.TryParse(
                            "a=\"" + RuleRequest.AgentOrigin + "\"",
                            true,
                            out var agents));
                        for (var i = 0; i < 2; i++)
                        {
                            Assert.AreEqual(
                                DirectoryLookupOutcome.Resolved,
                                cache.Lookup(
                                    agents[0],
                                    CancellationToken.None,
                                    out var entry));
                            Assert.AreEqual(found, entry.Success);
                            if (found == false)
                            {
                                Assert.IsFalse(
                                    entry.FailureReason.Contains(marker),
                                    entry.FailureReason);
                            }
                        }
                        Assert.AreEqual(1, cache.FetchCount);
                    }
                }
            });
        }

        /// <summary>
        /// A card in a registry that cannot be read has a line to write,
        /// and the cards after it are still read.
        /// </summary>
        /// <param name="fromIsEnabled">
        /// True where IsEnabled throws, and false where Log does.
        /// </param>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void ARegistryIsReadToItsEnd(bool fromIsEnabled)
        {
            var marker = "log " + Guid.NewGuid();
            AssertNoneUnobserved(marker, () => Assert.AreEqual(
                "Example Bot",
                RegistryLogTests.Run(
                    new ThrowingLoggers(
                        marker, fromIsEnabled, LogLevel.Warning),
                    "https://card.example/missing\n" +
                        "https://card.example/good\n",
                    TimeSpan.FromSeconds(30)).AgentSignatureName.Value));
        }

        /// <summary>
        /// A registry that fails after the request has stopped waiting for
        /// it leaves no exception that nobody reads.
        /// </summary>
        [TestMethod]
        public void ALateRegistryFailureIsObserved()
        {
            const string registry = "https://registry.example/agents.txt";
            var marker = "log " + Guid.NewGuid();
            AssertNoneUnobserved(marker, () =>
            {
                var handler = new FakeHttpHandler();
                handler.AddDirectory(
                    RuleRequest.DirectoryUrl,
                    RequestSigner.PublicPart(Fixtures.Ed25519Key()));
                handler.HoldOnCallingThread(registry);
                try
                {
                    using (var client = new HttpClient(handler, false))
                    using (var pipeline = new PipelineBuilder(
                        NullLoggerFactory.Instance)
                        .AddFlowElement(new AgentSignatureElementBuilder(
                            new ThrowingLoggers(
                                marker, false, LogLevel.Warning))
                            .SetHttpClient(client)
                            .SetClock(() => RuleRequest.Now)
                            .SetRegistry(registry)
                            .SetWaitBudget(TimeSpan.FromSeconds(5))
                            .Build())
                        .Build())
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
                        // The read starts on a thread of its own, which can
                        // be later than the request ends.
                        Assert.IsTrue(SpinWait.SpinUntil(
                            () => handler.RequestedUrls.Contains(registry),
                            TimeSpan.FromSeconds(30)));
                    }
                }
                finally
                {
                    handler.Release();
                }
            });
        }

        /// <summary>
        /// The reachability check runs with nothing waiting for it, so an
        /// exception from its line would be one that nobody reads.
        /// </summary>
        /// <param name="found">Whether the directory is there.</param>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void TheReachabilityCheckEnds(bool found)
        {
            var marker = "log " + Guid.NewGuid();
            AssertNoneUnobserved(marker, () =>
            {
                var handler = new FakeHttpHandler();
                if (found)
                {
                    handler.AddDirectory(
                        RuleRequest.DirectoryUrl,
                        RequestSigner.PublicPart(Fixtures.Ed25519Key()));
                }
                var loggers = new ThrowingLoggers(
                    marker, false, LogLevel.Information);
                using (var client = new HttpClient(handler, false))
                using (new AgentSignatureElementBuilder(loggers)
                    .SetHttpClient(client)
                    .SetReachabilityCheckUrl(RuleRequest.DirectoryUrl)
                    .Build())
                {
                    Assert.IsTrue(SpinWait.SpinUntil(
                        () => loggers.Thrown > 0, TimeSpan.FromSeconds(30)));
                }
                // One that is there is not then said to be missing.
                Assert.AreEqual(1, loggers.Thrown);
            });
        }

        /// <summary>
        /// A request that writes a line on its own thread reads the same
        /// with a logger that throws as with one that does not.
        /// </summary>
        /// <param name="line">The line the request writes.</param>
        /// <param name="fromIsEnabled">
        /// True where IsEnabled throws, and false where Log does.
        /// </param>
        [TestMethod]
        [DataRow(SharedSecret, false)]
        [DataRow(SharedSecret, true)]
        [DataRow(DirectoryPending, false)]
        [DataRow(DirectoryPending, true)]
        [DataRow(InlineUnread, false)]
        [DataRow(InlineUnread, true)]
        [DataRow(InlineMilliseconds, false)]
        public void ARequestReadsTheSame(string line, bool fromIsEnabled)
        {
            var written = new PositionTests.WarningLoggerFactory();
            var expected = Read(line, written);
            StringAssert.Contains(
                string.Join(" ", written.Warnings.Concat(written.Debugs)),
                line);
            Assert.AreEqual(expected, Read(
                line,
                new ThrowingLoggers("log", fromIsEnabled, line == SharedSecret
                    ? LogLevel.Warning : LogLevel.Debug)));
        }

        /// <summary>
        /// An element is built, answers and is disposed with a logger that
        /// throws for every line there is, those of its base class and of
        /// its settings among them.
        /// </summary>
        /// <param name="fromIsEnabled">
        /// True where IsEnabled throws, and false where Log does.
        /// </param>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void AnElementWorksWhereEveryLineThrows(bool fromIsEnabled)
        {
            StringAssert.StartsWith(
                Read(
                    SharedSecret,
                    new ThrowingLoggers(
                        "log", fromIsEnabled, LogLevel.Trace, true),
                    builder => builder
                        .SetRegistry("https://10.0.0.1/agents.txt")
                        .SetReachabilityCheckUrl(RuleRequest.DirectoryUrl)),
                Constants.STATUS_UNVERIFIED + "|" +
                    Constants.REASON_UNSUPPORTED_ALGORITHM + "|");
        }

        private const string SharedSecret = "shared secret algorithm";
        private const string DirectoryPending = "had not been fetched after";
        private const string InlineUnread = "could not be read because";
        private const string InlineMilliseconds = "in milliseconds";

        /// <summary>
        /// Everything a request reads that writes the line, as one text.
        /// </summary>
        private static string Read(
            string line,
            ILoggerFactory loggers,
            Action<AgentSignatureElementBuilder> configure = null)
        {
            var options = new SigningOptions
            {
                SignatureAgent = RuleRequest.AgentOrigin,
                Created = RuleRequest.Now,
                Expires = RuleRequest.Now.AddMinutes(5),
            };
            var handler = new FakeHttpHandler();
            switch (line)
            {
                case SharedSecret:
                    handler.AddDirectory(
                        RuleRequest.DirectoryUrl,
                        "{\"kty\":\"oct\",\"k\":\"YWJj\",\"kid\":\"k\"}");
                    options.KeyId = "k";
                    options.Algorithm = null;
                    break;
                case DirectoryPending:
                    handler.Hold();
                    break;
                case InlineUnread:
                    options.SignatureAgent = Inline("a");
                    break;
                default:
                    options.SignatureAgent = Inline(
                        "{\"keys\":[" + RequestSigner
                            .PublicPart(Fixtures.Ed25519Key())
                            .Replace("{", "{\"exp\":4889289600000,") + "]}");
                    break;
            }
            try
            {
                using (var client = new HttpClient(handler, false))
                {
                    var builder = new AgentSignatureElementBuilder(loggers)
                        .SetHttpClient(client)
                        .SetClock(() => RuleRequest.Now)
                        .SetAllowInlineDirectory(true)
                        .SetWaitBudget(line == DirectoryPending
                            ? TimeSpan.FromMilliseconds(50)
                            : TimeSpan.FromSeconds(30));
                    configure?.Invoke(builder);
                    using (var pipeline = new PipelineBuilder(
                        NullLoggerFactory.Instance)
                        .AddFlowElement(builder.Build())
                        .Build())
                    using (var data = pipeline.CreateFlowData())
                    {
                        foreach (var entry in RuleRequest.Evidence(options))
                        {
                            data.AddEvidence(entry.Key, entry.Value);
                        }
                        data.Process();
                        var read = data.Get<IAgentSignatureData>();
                        return string.Join("|", new[]
                        {
                            Text(read.AgentSignature),
                            Text(read.AgentSignatureReason),
                            Text(read.AgentSignatureAgent),
                            Text(read.AgentSignatureKeyId),
                            Text(read.AgentSignatureAlgorithm),
                            Text(read.AgentSignatureCreated),
                            Text(read.AgentSignatureExpires),
                            Text(read.AgentSignatureNonce),
                            Text(read.AgentSignaturePurpose),
                            Text(read.AgentSignatureName),
                            Text(read.AgentSignatureProductToken),
                            Text(read.AgentSignatureCardUrl),
                            "errors " + (data.Errors?.Count ?? 0),
                        });
                    }
                }
            }
            finally
            {
                handler.Release();
            }
        }

        private static string Inline(string json) =>
            "data:application/http-message-signatures-directory+json;base64," +
            Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

        private static string Text<T>(IAspectPropertyValue<T> value) =>
            value.HasValue
                ? Convert.ToString(value.Value, CultureInfo.InvariantCulture)
                : "none: " + value.NoValueMessage;

        private static void AssertNoneUnobserved(string marker, Action run)
        {
            var unobserved = 0;
            EventHandler<UnobservedTaskExceptionEventArgs> seen = (_, e) =>
            {
                if (e.Exception.ToString().Contains(marker))
                {
                    Interlocked.Increment(ref unobserved);
                }
            };
            TaskScheduler.UnobservedTaskException += seen;
            try
            {
                RunAlone(run);
                for (var i = 0; i < 10; i++)
                {
                    Thread.Sleep(20);
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }
            }
            finally
            {
                TaskScheduler.UnobservedTaskException -= seen;
            }
            Assert.AreEqual(0, unobserved);
        }

        // Not inlined, so that nothing still holds the tasks when the caller
        // collects them.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunAlone(Action run) => run();

        /// <summary>
        /// Loggers that throw for the element's own lines. The base class of
        /// every element writes lines too, as it is built and as a request
        /// starts and ends, and those are let through unless every line is
        /// to throw.
        /// </summary>
        private sealed class ThrowingLoggers : ILoggerFactory, ILogger
        {
            private readonly string _marker;
            private readonly bool _fromIsEnabled;
            private readonly LogLevel _from;
            private readonly bool _every;
            private int _thrown;

            public ThrowingLoggers(
                string marker,
                bool fromIsEnabled,
                LogLevel from,
                bool every = false)
            {
                _every = every;
                _marker = marker;
                _fromIsEnabled = fromIsEnabled;
                _from = from;
            }

            public int Thrown => Volatile.Read(ref _thrown);

            public void AddProvider(ILoggerProvider provider)
            {
            }

            public ILogger CreateLogger(string categoryName) => this;

            public IDisposable BeginScope<TState>(TState state) => null;

            public bool IsEnabled(LogLevel logLevel)
            {
                if (_fromIsEnabled && logLevel >= _from)
                {
                    Throw();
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
                if (_fromIsEnabled == false &&
                    logLevel >= _from &&
                    (_every || formatter(state, exception).StartsWith(
                        "FlowElement ", StringComparison.Ordinal) == false))
                {
                    Throw();
                }
            }

            public void Dispose()
            {
            }

            private void Throw()
            {
                Interlocked.Increment(ref _thrown);
                throw new InvalidOperationException(_marker);
            }
        }
    }
}
