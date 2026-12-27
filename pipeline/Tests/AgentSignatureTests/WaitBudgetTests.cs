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
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// A request waits for its key directories for one wait budget in all,
    /// and the log gives the time it waited for each. The clock is the
    /// test's own but where a test says otherwise.
    /// </summary>
    [TestClass]
    public class WaitBudgetTests
    {
        private const string First = "https://first.example.com";
        private const string Second = "https://second.example.com";
        private const string Third = "https://third.example.com";

        /// <summary>
        /// A wait budget that no test waits out.
        /// </summary>
        private static readonly TimeSpan LongBudget = TimeSpan.FromMinutes(2);

        /// <summary>
        /// Ends a request that waits although nothing is left. It is a small
        /// part of the budget that such a wait would take.
        /// </summary>
        private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);

        private static readonly TimeSpan Part = TimeSpan.FromSeconds(10);

        /// <summary>
        /// A request waits for its fetches for one wait budget in all,
        /// however many signatures it carries. The first agent's directory
        /// answers as the budget runs out, and does not hold the key. The other
        /// two are held, and the request waits for neither.
        /// </summary>
        [TestMethod]
        public void ThreeSignaturesWaitOneBudgetInAll()
        {
            using (var requests = new Requests(LongBudget))
            {
                requests.Handler.AddDirectory(
                    Address(First),
                    RequestSigner.PublicPart(Fixtures.RsaKey()));
                requests.Handler.HoldOnCallingThread(Address(Second));
                requests.Handler.HoldOnCallingThread(Address(Third));
                requests.Handler.Asked = url =>
                {
                    if (url == Address(First))
                    {
                        requests.Pass(LongBudget);
                    }
                };

                var request = Task.Run(() => requests.Send(
                    CancellationToken.None, First, Second, Third));
                var ended = request.Wait(Guard);
                requests.Handler.Release();
                var reason = request.Result;

                Assert.IsTrue(
                    ended,
                    "The request still waited once its budget was spent.");
                Assert.AreEqual(Constants.REASON_UNKNOWN_KEY, reason);
                CollectionAssert.AreEqual(
                    new[] { Line(Second, 0), Line(Third, 0) },
                    requests.Lines());
            }
        }

        /// <summary>
        /// Where a request is canceled, the line gives the time it had
        /// waited, and not the time it could have. It does not wait for the
        /// second directory at all.
        /// </summary>
        [TestMethod]
        public void TheLogGivesTheTimeACanceledRequestWaited()
        {
            using (var source = new CancellationTokenSource())
            using (var requests = new Requests(LongBudget))
            {
                requests.Handler.Hold();
                requests.Handler.Asked = url =>
                {
                    requests.Pass(Part);
                    source.Cancel();
                };

                Assert.AreEqual(
                    Constants.REASON_DIRECTORY_PENDING,
                    requests.Send(source.Token, First, Second));

                CollectionAssert.AreEqual(
                    new[] { Line(First, 10000), Line(Second, 0) },
                    requests.Lines());
            }
        }

        /// <summary>
        /// Where the budget runs out, the line gives no less than about the
        /// budget. This waits on the computer's own clock, and one that is
        /// slow can only wait longer.
        /// </summary>
        [TestMethod]
        public void TheLogGivesTheTimeOfAWaitThatRanOut()
        {
            const int budget = 500;
            using (var requests = new Requests(
                TimeSpan.FromMilliseconds(budget), Stopwatch.GetTimestamp))
            {
                requests.Handler.Hold();

                Assert.AreEqual(
                    Constants.REASON_DIRECTORY_PENDING,
                    requests.Send(CancellationToken.None, First));

                var waited = int.Parse(
                    Regex.Match(
                        requests.Lines().Single(),
                        @"after (\d+)ms").Groups[1].Value,
                    CultureInfo.InvariantCulture);
                // A wait can end a few milliseconds before its time.
                Assert.IsTrue(waited > budget / 2, waited + " ms");
            }
        }

        /// <summary>
        /// A request with no limit to its wait that is canceled has a line
        /// that gives no time.
        /// </summary>
        [TestMethod]
        public void TheLogGivesNoTimeWhereThereIsNoLimit()
        {
            using (var source = new CancellationTokenSource())
            using (var requests = new Requests(Timeout.InfiniteTimeSpan))
            {
                requests.Handler.Hold();
                requests.Handler.Asked = url => source.Cancel();

                Assert.AreEqual(
                    Constants.REASON_DIRECTORY_PENDING,
                    requests.Send(source.Token, First));

                Assert.AreEqual(
                    "The key directory at '" + Address(First) + "' had not " +
                    "been fetched when the request stopped waiting for it, " +
                    "so this request reports the Timeout status. The fetch " +
                    "keeps running, so a later request from this agent " +
                    "finds the result.",
                    requests.Lines().Single());
            }
        }

        private static string Address(string origin) =>
            origin + Constants.DIRECTORY_PATH;

        private static string Line(string origin, int milliseconds) =>
            "The key directory at '" + Address(origin) + "' had not been " +
            "fetched after " + milliseconds + "ms, so this request reports " +
            "the Timeout status. The fetch keeps running, so a later " +
            "request from this agent finds the result.";

        /// <summary>
        /// One element, on a clock of its own.
        /// </summary>
        private sealed class Requests : IDisposable
        {
            private readonly WarningLoggerFactory _loggers =
                new WarningLoggerFactory();
            private readonly HttpClient _client;
            private readonly IPipeline _pipeline;
            private long _time = 5;

            public Requests(TimeSpan budget, Func<long> timestamp = null)
            {
                _client = new HttpClient(Handler, false);
                // The builder takes no budget without a limit, and the
                // configuration does.
                var element = new AgentSignatureElement(
                    _loggers.CreateLogger<AgentSignatureElement>(),
                    (pipeline, _) => new AgentSignatureData(
                        NullLogger<AgentSignatureData>.Instance, pipeline),
                    new AgentSignatureConfiguration
                    {
                        HttpClient = _client,
                        Clock = () => RuleRequest.Now,
                        Timestamp =
                            timestamp ?? (() => Interlocked.Read(ref _time)),
                        // A held fetch does not end before a wait for it.
                        FetchTimeout = TimeSpan.FromMinutes(10),
                        WaitBudget = budget,
                    });
                _pipeline = new PipelineBuilder(NullLoggerFactory.Instance)
                    .AddFlowElement(element)
                    .Build();
            }

            public FakeHttpHandler Handler { get; } = new FakeHttpHandler();

            /// <summary>
            /// Let time pass on the clock.
            /// </summary>
            public void Pass(TimeSpan time) => Interlocked.Add(
                ref _time, (long)time.TotalSeconds * Stopwatch.Frequency);

            /// <summary>
            /// Send one request with a signature from each agent.
            /// </summary>
            /// <returns>The reason it reports.</returns>
            public string Send(
                CancellationToken stopToken,
                params string[] origins)
            {
                using (var data = _pipeline.CreateFlowData(stopToken))
                {
                    var signed = origins.Select((origin, i) =>
                        RuleRequest.Evidence(new SigningOptions
                        {
                            Label = "sig" + i,
                            SignatureAgent = origin,
                            SignatureAgentLabel = "agent" + i,
                            Created = RuleRequest.Now,
                            Expires = RuleRequest.Now.AddMinutes(5),
                        })).ToList();
                    foreach (var name in signed[0].Keys)
                    {
                        // The three headers of a signature join as members
                        // of a dictionary, and the rest are the same in each.
                        data.AddEvidence(name, string.Join(
                            ", ", signed.Select(s => s[name]).Distinct()));
                    }
                    data.Process();
                    return data.Get<IAgentSignatureData>()
                        .AgentSignatureReason.Value;
                }
            }

            /// <summary>
            /// The lines about a directory that was not there in time.
            /// </summary>
            public List<string> Lines()
            {
                lock (_loggers.Warnings)
                {
                    return _loggers.Warnings
                        .Where(line => line.Contains("had not been fetched"))
                        .ToList();
                }
            }

            public void Dispose()
            {
                Handler.Release();
                _pipeline.Dispose();
                _client.Dispose();
                Handler.Dispose();
            }
        }
    }
}
