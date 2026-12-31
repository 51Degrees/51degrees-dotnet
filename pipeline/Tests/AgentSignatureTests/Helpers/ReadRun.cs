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
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests.Helpers
{
    /// <summary>
    /// An element, the registries it reads, and the requests made to it. The
    /// test holds the documents, runs the time limits out, and moves the
    /// clock, so nothing depends on how fast the computer is.
    /// </summary>
    internal sealed class ReadRun : IDisposable
    {
        public const string Registry = "https://registry.example/first";
        public const string NextRegistry = "https://registry.example/second";
        public const string Good = "https://card.example/good";
        public const string Other = "https://card.example/other";
        public const string OtherKeys = "https://other.example/keys";

        /// <summary>
        /// The fetch timeout, by the clock of the test.
        /// </summary>
        public static readonly TimeSpan Limit = TimeSpan.FromMinutes(5);

        /// <summary>
        /// Ends a hang. It is less than a request waits for a card.
        /// </summary>
        public static readonly TimeSpan Guard = TimeSpan.FromSeconds(60);

        private HttpClient _client;
        private IPipeline _pipeline;
        // Near the end of what a long holds, so that the clock goes past it.
        private long _now = long.MaxValue - Stopwatch.Frequency;

        /// <summary>
        /// Serve the agent's keys, a registry, and the card it lists.
        /// </summary>
        public ReadRun()
        {
            Handler.Serve(
                RuleRequest.DirectoryUrl, KeysText, Constants.DIRECTORY_MEDIA_TYPE);
            Card(Good, "Example Bot");
            Card(Other, "Other Bot", OtherKeys);
            List(Registry, Good);
        }

        public static string KeysText =>
            "{\"keys\":[" + RequestSigner.PublicPart(Fixtures.Ed25519Key()) +
            "]}";

        public ReadHandler Handler { get; } = new ReadHandler();

        public HandLimits Limits { get; } = new HandLimits();

        /// <summary>
        /// Set once a fetch past its limit has had its time to end.
        /// </summary>
        public TaskCompletionSource<bool> GraceOver { get; } =
            new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);

        public LineLog Log { get; } = new LineLog();

        public AgentSignatureElement Element { get; private set; }

        public AgentSignatureConfiguration Configuration { get; } =
            new AgentSignatureConfiguration
            {
                Clock = () => RuleRequest.Now,
                FetchTimeout = Limit,
                WaitBudget = TimeSpan.FromMinutes(10),
                // Enough for every request a test sends at once, however few
                // processors there are.
                MaxWaitingRequests = 100,
            };

        public bool IsReading =>
            Element.Registries.Reads.IsCompleted == false;

        public static string CardText(
            string url,
            string name,
            string keys = RuleRequest.DirectoryUrl) =>
            "{\"client_id\":\"" + url + "\",\"client_name\":\"" + name +
            "\",\"jwks_uri\":\"" + keys + "\"}";

        public void Card(
            string url,
            string name,
            string keys = RuleRequest.DirectoryUrl) =>
            Handler.Serve(
                url, CardText(url, name, keys), Constants.JSON_MEDIA_TYPE);

        public void List(string registry, params string[] cards) =>
            Handler.Serve(registry, string.Join("\n", cards), "text/plain");

        /// <summary>
        /// Build the element. Nothing is read yet.
        /// </summary>
        public void Build(params string[] registries)
        {
            // Where a test answers the name lookups, the client is the
            // element's own.
            if (Configuration.Connector == Keys.CheckedConnector.Default)
            {
                _client = new HttpClient(Handler, false);
                Configuration.HttpClient = _client;
            }
            Configuration.Timestamp = () => Interlocked.Read(ref _now);
            Configuration.MakeLimit = Limits.Make;
            Configuration.FetchGrace = () => GraceOver.Task;
            foreach (var registry in registries)
            {
                Configuration.Registries.Add(registry);
            }
            Element = new AgentSignatureElement(
                new Logger<AgentSignatureElement>(Log),
                (pipeline, element) => new AgentSignatureData(
                    NullLogger<AgentSignatureData>.Instance, pipeline),
                Configuration);
            _pipeline = new PipelineBuilder(NullLoggerFactory.Instance)
                .AddFlowElement(Element)
                .Build();
        }

        /// <summary>
        /// Start the reads that are due, as a signature does.
        /// </summary>
        public void StartReads() => Element.Registries.StartDue();

        /// <summary>
        /// Wait for the reads that were started to end.
        /// </summary>
        public Task[] WaitForReads()
        {
            var reads = Element.Registries.Reads;
            Assert.IsTrue(reads.Wait(Guard), "A read did not end.");
            return reads.Result;
        }

        /// <summary>
        /// Wait for that, and for every line of theirs to be written.
        /// </summary>
        /// <returns>The lines.</returns>
        public string[] LinesOfReads()
        {
            Assert.IsTrue(
                Task.WaitAll(WaitForReads(), Guard),
                "The lines were not written.");
            return Log.All;
        }

        /// <summary>
        /// Move the clock of the element.
        /// </summary>
        public void Pass(TimeSpan time) => Interlocked.Add(
            ref _now, (long)(time.TotalSeconds * Stopwatch.Frequency));

        public void PassMinutes(int minutes) =>
            Pass(TimeSpan.FromMinutes(minutes));

        public void WaitUntilAsked(string url, int times = 1) =>
            Assert.IsTrue(
                Handler.WaitUntilAsked(url, times, Guard),
                "There was no request for " + url);

        public void AssertAsked(string url, int times) =>
            Assert.AreEqual(times, Handler.Count(url), url);

        /// <summary>
        /// Start a request of the agent, which is to be Verified.
        /// </summary>
        /// <returns>A task for the name in its card, or null.</returns>
        public Task<string> StartRequest() => Task.Run(() =>
        {
            var result = Process(new SigningOptions
            {
                SignatureAgent = RuleRequest.AgentOrigin,
            });
            RuleRequest.AssertOutcome(
                Constants.STATUS_VERIFIED,
                Constants.REASON_VERIFIED,
                result);
            return result.AgentSignatureName.HasValue
                ? result.AgentSignatureName.Value
                : null;
        });

        /// <summary>
        /// Process a request whose signature names no agent, which starts no
        /// read.
        /// </summary>
        public void RequestWithNoAgent() => RuleRequest.AssertOutcome(
            Constants.STATUS_UNVERIFIED,
            Constants.REASON_NO_AGENT,
            Process(new SigningOptions { SignatureAgent = null }));

        /// <summary>
        /// The name in the card of the agent, or null for none, which a
        /// request has without waiting for anything that is held.
        /// </summary>
        public string Name() => NameOf(StartRequest());

        /// <summary>
        /// Whether a request that finds no card now would wait for one. It
        /// is given up before it starts, so a wait ends at once.
        /// </summary>
        public bool WouldWait()
        {
            try
            {
                Assert.IsNull(Element.Registries.Find(
                    RuleRequest.DirectoryUrl,
                    new CancellationToken(true),
                    new RequestWait(
                        Configuration.WaitBudget, Configuration.Timestamp)));
                return false;
            }
            catch (OperationCanceledException)
            {
                return true;
            }
        }

        public static string NameOf(Task<string> request)
        {
            Assert.IsTrue(request.Wait(Guard), "The request was held.");
            return request.Result;
        }

        /// <summary>
        /// Process a request.
        /// </summary>
        public IAgentSignatureData Process(SigningOptions options)
        {
            using (var data = _pipeline.CreateFlowData())
            {
                foreach (var entry in RuleRequest.Evidence(options))
                {
                    data.AddEvidence(entry.Key, entry.Value);
                }
                data.Process();
                return data.Get<IAgentSignatureData>();
            }
        }

        public void Dispose()
        {
            GraceOver.TrySetResult(true);
            Handler.LetAllGo();
            _pipeline?.Dispose();
            Element?.Dispose();
            _client?.Dispose();
        }
    }

    /// <summary>
    /// The time limits of the fetches of a read, which here run out when the
    /// test says so.
    /// </summary>
    internal sealed class HandLimits
    {
        private readonly List<TimeSpan> _times = new List<TimeSpan>();
        private readonly List<CancellationTokenSource> _made =
            new List<CancellationTokenSource>();

        /// <summary>
        /// Thrown in place of making a limit, or null.
        /// </summary>
        public Exception Failure { get; set; }

        /// <summary>
        /// The time each limit was made with.
        /// </summary>
        public TimeSpan[] Times
        {
            get
            {
                lock (_times)
                {
                    return _times.ToArray();
                }
            }
        }

        public CancellationTokenSource Make(TimeSpan time)
        {
            if (Failure != null)
            {
                throw Failure;
            }
            lock (_times)
            {
                _times.Add(time);
                _made.Add(new CancellationTokenSource());
                return _made[_made.Count - 1];
            }
        }

        /// <summary>
        /// Have the limit made last run out, on another thread, as a timer
        /// does.
        /// </summary>
        /// <returns>A task that ends once it has.</returns>
        public Task RunOut()
        {
            CancellationTokenSource current;
            lock (_times)
            {
                current = _made[_made.Count - 1];
            }
            return Task.Run(() => current.Cancel());
        }

        /// <summary>
        /// Have every limit run out, but those whose fetch has ended.
        /// </summary>
        public void RunAllOut()
        {
            CancellationTokenSource[] made;
            lock (_times)
            {
                made = _made.ToArray();
            }
            foreach (var limit in made)
            {
                try
                {
                    limit.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }
    }

    /// <summary>
    /// Keeps every line about a registry or a card, with its level.
    /// </summary>
    internal sealed class LineLog : ILoggerFactory, ILogger
    {
        private readonly List<string> _lines = new List<string>();

        public string[] All
        {
            get
            {
                lock (_lines)
                {
                    return _lines.ToArray();
                }
            }
        }

        /// <summary>
        /// Wait until there is a line with the text in it.
        /// </summary>
        public void WaitFor(string part)
        {
            lock (_lines)
            {
                while (_lines.Any(line => line.Contains(part)) == false)
                {
                    Assert.IsTrue(
                        Monitor.Wait(_lines, ReadRun.Guard),
                        "There was no line with " + part);
                }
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
            if (text.Contains("agent card") || text.Contains("registry"))
            {
                lock (_lines)
                {
                    _lines.Add(logLevel + ": " + text);
                    Monitor.PulseAll(_lines);
                }
            }
        }

        public void Dispose()
        {
        }
    }
}
