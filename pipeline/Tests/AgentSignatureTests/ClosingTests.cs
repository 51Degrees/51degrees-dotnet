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
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// What the element logs once it has been disposed. A shutdown says
    /// nothing about an address, so no line after it is more than Debug.
    /// </summary>
    [TestClass]
    public class ClosingTests
    {
        private const string Document = RuleRequest.AgentOrigin + "/doc";
        private const string First = "https://registry.example/first";
        private const string Second = "https://registry.example/second";
        private const string Card = "https://card.example/card";
        private const string Skipped = "https://card.example/skipped";
        // Long enough that the element is disposed before it is reached.
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);
        // Never reached unless something is wrong.
        private static readonly TimeSpan NoLimit = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);

        /// <summary>
        /// How a fetch in progress ends once the element is disposed.
        /// </summary>
        public enum Ending
        {
            /// <summary>
            /// The client is the element's own, so it is disposed too and
            /// cancels the fetch.
            /// </summary>
            Canceled,

            /// <summary>
            /// The client is the site's and never returns, so the time limit
            /// ends the fetch.
            /// </summary>
            AtTheLimit,

            /// <summary>
            /// The client is the site's, and the fetch fails on its own.
            /// </summary>
            Failed,
        }

        /// <summary>
        /// The element is disposed during each kind of fetch. It does not
        /// wait for the fetch, the line that says the fetch failed is at
        /// Debug, no other line is above that, and no exception is left
        /// unobserved.
        /// </summary>
        /// <param name="kind">What is being fetched.</param>
        /// <param name="ending">How the fetch ends.</param>
        [TestMethod]
        [DataRow("directory", Ending.Canceled)]
        [DataRow("directory", Ending.AtTheLimit)]
        [DataRow("directory", Ending.Failed)]
        [DataRow("jwks_uri", Ending.Canceled)]
        [DataRow("jwks_uri", Ending.AtTheLimit)]
        [DataRow("jwks_uri", Ending.Failed)]
        [DataRow("cimd", Ending.Canceled)]
        [DataRow("cimd", Ending.AtTheLimit)]
        [DataRow("cimd", Ending.Failed)]
        [DataRow("registry", Ending.Canceled)]
        [DataRow("registry", Ending.AtTheLimit)]
        [DataRow("registry", Ending.Failed)]
        [DataRow("card", Ending.Canceled)]
        [DataRow("card", Ending.AtTheLimit)]
        [DataRow("card", Ending.Failed)]
        [DataRow("reachability", Ending.Canceled)]
        [DataRow("reachability", Ending.AtTheLimit)]
        [DataRow("reachability", Ending.Failed)]
        public void AFetchStoppedByTheCloseIsNotWarnedOf(
            string kind,
            Ending ending)
        {
            var url = AddressOf(kind);
            var loggers = new LevelLoggers();
            var held = new HeldHandler(url, ending == Ending.Canceled);
            var unobserved = new List<string>();
            EventHandler<UnobservedTaskExceptionEventArgs> seen = (_, e) =>
            {
                lock (unobserved)
                {
                    unobserved.Add(e.Exception.ToString());
                }
            };
            TaskScheduler.UnobservedTaskException += seen;
            try
            {
                Run(kind, ending, held, loggers);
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
                held.Release();
            }

            Assert.AreEqual(
                string.Empty, string.Join("\n", loggers.AboveDebug));
            Assert.AreEqual(
                1, loggers.Debugs.Count(line => line.Contains(url + "'")));
            if (kind == "card")
            {
                Assert.IsTrue(loggers.Debugs.Any(line => line.StartsWith(
                    "2 of the 2 agent cards in the registry at '" + First,
                    StringComparison.Ordinal)));
            }
            if (ending == Ending.AtTheLimit &&
                (kind == "registry" || kind == "card"))
            {
                Assert.IsTrue(loggers.Debugs.Any(line =>
                    line.Contains(Second + "'") &&
                    line.Contains("before it was reached")));
            }
            Assert.IsFalse(unobserved.Any(e => e.Contains(url)));
        }

        // Not inlined, so that nothing still holds the tasks when the caller
        // collects them.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Run(
            string kind,
            Ending ending,
            HeldHandler held,
            LevelLoggers loggers)
        {
            using (var client = new HttpClient(held, false))
            {
                var element = Build(
                    kind,
                    client,
                    loggers,
                    Guard,
                    ending == Ending.AtTheLimit ? Limit : NoLimit);
                if (ending == Ending.Canceled)
                {
                    // As though the element had made the client itself.
                    typeof(AgentSignatureElement).GetField(
                        "_ownsHttpClient",
                        BindingFlags.Instance | BindingFlags.NonPublic)
                        .SetValue(element, true);
                }
                using (var pipeline = Pipeline(element))
                {
                    var request = Task.Run(() => Send(pipeline, kind));
                    Assert.IsTrue(held.Entered.Wait(Guard));
                    Assert.AreEqual(0, loggers.AboveDebug.Length);

                    // A fetch that is still held here ends only when it is
                    // released, below, or at the limit.
                    Assert.IsTrue(
                        Task.Run(() => element.Dispose()).Wait(Guard),
                        "Disposing the element waited for the fetch.");
                    if (ending == Ending.Failed)
                    {
                        held.Release();
                    }
                    Assert.IsTrue(request.Wait(Guard));
                    Assert.IsTrue(SpinWait.SpinUntil(
                        () => loggers.Debugs.Any(
                            line => line.Contains(held.Url + "'")),
                        Guard),
                        "There is no line about the fetch.");
                    // Time for the lines that follow it.
                    Thread.Sleep(200);
                }
            }
        }

        /// <summary>
        /// A request still waiting as the element is disposed does not warn
        /// that the directory was not there in time.
        /// </summary>
        [TestMethod]
        public void ATimeoutAfterTheCloseIsNotWarnedOf()
        {
            var loggers = new LevelLoggers();
            var held = new HeldHandler(RuleRequest.DirectoryUrl, false);
            using (var client = new HttpClient(held, false))
            {
                var element = Build(
                    "directory", client, loggers, Limit, NoLimit);
                using (var pipeline = Pipeline(element))
                {
                    var request = Task.Run(() => Send(pipeline, "directory"));
                    Assert.IsTrue(held.Entered.Wait(Guard));
                    element.Dispose();
                    Assert.IsTrue(request.Wait(Guard));
                    Assert.AreEqual(
                        Constants.REASON_DIRECTORY_PENDING, request.Result);
                }
                Assert.AreEqual(
                    string.Empty, string.Join("\n", loggers.AboveDebug));
                Assert.AreEqual(1, loggers.Debugs.Count(
                    line => line.Contains("had not been fetched after")));
                held.Release();
            }
        }

        /// <summary>
        /// A fetch that failed before the element was disposed is a
        /// warning, as ever, and disposing adds no line of its own.
        /// </summary>
        /// <param name="kind">What was fetched.</param>
        [TestMethod]
        [DataRow("directory")]
        [DataRow("jwks_uri")]
        [DataRow("cimd")]
        [DataRow("registry")]
        [DataRow("card")]
        [DataRow("reachability")]
        public void AFailureBeforeTheCloseIsWarnedOf(string kind)
        {
            var url = AddressOf(kind);
            var loggers = new LevelLoggers();
            var held = new HeldHandler(url, false);
            held.Release();
            using (var client = new HttpClient(held, false))
            {
                var element = Build(
                    kind, client, loggers, Guard, NoLimit);
                using (var pipeline = Pipeline(element))
                {
                    Send(pipeline, kind);
                    Assert.IsTrue(SpinWait.SpinUntil(
                        () => loggers.AboveDebug.Any(
                            line => line.Contains(url + "'")),
                        Guard));
                    element.Dispose();
                }
            }
            Thread.Sleep(100);
            Assert.AreEqual(1, loggers.AboveDebug.Count(
                line => line.Contains(url + "'")));
        }

        private static string AddressOf(string kind)
        {
            switch (kind)
            {
                case "directory": return RuleRequest.DirectoryUrl;
                case "registry": return First;
                case "card": return Card;
                case "reachability": return "https://check.example/keys";
                default: return Document;
            }
        }

        private static AgentSignatureElement Build(
            string kind,
            HttpClient client,
            ILoggerFactory loggers,
            TimeSpan waitBudget,
            TimeSpan fetchTimeout)
        {
            var builder = new AgentSignatureElementBuilder(loggers)
                .SetHttpClient(client)
                .SetClock(() => RuleRequest.Now)
                .SetFetchTimeout(fetchTimeout)
                .SetWaitBudget(waitBudget);
            if (kind == "registry" || kind == "card")
            {
                builder.SetRegistry(First).SetRegistry(Second);
            }
            if (kind == "reachability")
            {
                builder.SetReachabilityCheckUrl(AddressOf(kind));
            }
            return builder.Build();
        }

        private static IPipeline Pipeline(AgentSignatureElement element) =>
            new PipelineBuilder(NullLoggerFactory.Instance)
                .AddFlowElement(element)
                .Build();

        private static string Send(IPipeline pipeline, string kind)
        {
            if (kind == "reachability")
            {
                return null;
            }
            var parameters = kind == "jwks_uri" || kind == "cimd"
                ? ";type=" + kind
                : string.Empty;
            using (var data = pipeline.CreateFlowData())
            {
                foreach (var entry in RuleRequest.Evidence(new SigningOptions
                {
                    SignatureAgent = parameters.Length == 0
                        ? RuleRequest.AgentOrigin
                        : Document,
                    SignatureAgentHeaderParameters = parameters,
                    SignatureAgentSignedParameters = parameters,
                    Created = RuleRequest.Now,
                    Expires = RuleRequest.Now.AddMinutes(5),
                }))
                {
                    data.AddEvidence(entry.Key, entry.Value);
                }
                data.Process();
                return data.Get<IAgentSignatureData>()
                    .AgentSignatureReason.Value;
            }
        }

        /// <summary>
        /// Holds the request for one address, which then fails, and serves
        /// the others.
        /// </summary>
        private sealed class HeldHandler : DelegatingHandler
        {
            private readonly TaskCompletionSource<bool> _released =
                new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly bool _takesNotice;

            public HeldHandler(string url, bool takesNotice)
            {
                Url = url;
                _takesNotice = takesNotice;
                var served = new FakeHttpHandler();
                served.AddDirectory(
                    RuleRequest.DirectoryUrl,
                    RequestSigner.PublicPart(Fixtures.Ed25519Key()));
                served.Add(First, Card + "\n" + Skipped, "text/plain");
                served.Add(Second, "# none", "text/plain");
                served.AddStatus(Skipped, HttpStatusCode.NotFound);
                InnerHandler = served;
            }

            public string Url { get; }

            public ManualResetEventSlim Entered { get; } =
                new ManualResetEventSlim();

            public void Release() => _released.TrySetResult(true);

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                if (request.RequestUri.AbsoluteUri != Url)
                {
                    return await base.SendAsync(request, cancellationToken)
                        .ConfigureAwait(false);
                }
                Entered.Set();
                await Task.WhenAny(
                    _released.Task,
                    Task.Delay(
                        Timeout.Infinite,
                        _takesNotice
                            ? cancellationToken
                            : CancellationToken.None))
                    .ConfigureAwait(false);
                if (_takesNotice)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                throw new HttpRequestException("no answer from " + Url);
            }
        }

        private sealed class LevelLoggers : ILoggerFactory, ILogger
        {
            private readonly List<KeyValuePair<LogLevel, string>> _lines =
                new List<KeyValuePair<LogLevel, string>>();

            public string[] AboveDebug => Lines(l => l > LogLevel.Debug);

            public string[] Debugs => Lines(l => l == LogLevel.Debug);

            private string[] Lines(Func<LogLevel, bool> wanted)
            {
                lock (_lines)
                {
                    return _lines.Where(l => wanted(l.Key))
                        .Select(l => l.Value).ToArray();
                }
            }

            public void AddProvider(ILoggerProvider provider)
            {
            }

            public ILogger CreateLogger(string categoryName) => this;

            public IDisposable BeginScope<TState>(TState state) => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception exception,
                Func<TState, Exception, string> formatter)
            {
                var text = formatter(state, exception);
                // The lines of the base class of every element.
                if (text.StartsWith("FlowElement ", StringComparison.Ordinal))
                {
                    return;
                }
                lock (_lines)
                {
                    _lines.Add(new KeyValuePair<LogLevel, string>(
                        logLevel, text));
                }
            }

            public void Dispose()
            {
            }
        }
    }
}
