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

using FiftyOne.Pipeline.AgentSignature.FlowElement;
using FiftyOne.Pipeline.AgentSignature.Keys;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// A shared secret is warned of once for each key id, and a Timeout once
    /// for each key directory, for a limited number of each in 60 minutes.
    /// Every other one is a debug line.
    /// </summary>
    [TestClass]
    public class WarnedOnceTests
    {
        private const int Limit = 1000;
        private const string SharedSecret = "shared secret algorithm";
        private const string Timeout = "had not been fetched after";

        /// <summary>
        /// An item is warned of once inside the 60 minutes, and again after
        /// them.
        /// </summary>
        /// <param name="line">The line looked for.</param>
        [TestMethod]
        [DataRow(SharedSecret)]
        [DataRow(Timeout)]
        public void AnItemIsWarnedOfAgainAfterAnHour(string line)
        {
            using (var run = new Requests(line))
            {
                run.Send(0);
                run.AssertLines(1, 0);
                run.Time += Requests.Hour - 1;
                run.Send(0);
                run.AssertLines(1, 1);
                run.Send(1);
                run.AssertLines(2, 1);

                run.Time++;
                run.Send(0);
                run.Send(0);
                run.AssertLines(3, 2);
                run.Send(1);
                run.AssertLines(4, 2);
            }
        }

        /// <summary>
        /// The full number of warnings can be written again after the 60
        /// minutes, and the limit is the same in each period.
        /// </summary>
        /// <param name="line">The line looked for.</param>
        [TestMethod]
        [DataRow(SharedSecret)]
        [DataRow(Timeout)]
        public void AFullHoursWarningsAreFreeAgain(string line)
        {
            using (var run = new Requests(line))
            {
                // The first request alone, so the rest do not all wait for
                // the one directory.
                run.Send(0);
                for (var hour = 1; hour <= 3; hour++)
                {
                    Parallel.For(1, Limit * 2, run.Send);
                    run.AssertLines(
                        Limit * hour, Limit * hour);
                    run.Time += Requests.Hour;
                    run.Send(0);
                }
            }
        }

        /// <summary>
        /// The 60 minutes do not follow the system clock, so setting it back
        /// or forward changes nothing.
        /// </summary>
        /// <param name="line">The line looked for.</param>
        /// <param name="days">How far the clock is set.</param>
        [TestMethod]
        [DataRow(SharedSecret, -30)]
        [DataRow(SharedSecret, 30)]
        [DataRow(Timeout, -30)]
        [DataRow(Timeout, 30)]
        public void SettingTheSystemClockChangesNothing(string line, int days)
        {
            using (var run = new Requests(line))
            {
                run.Send(0);
                run.Now = run.Now.AddDays(days);
                run.Send(0);
                run.AssertLines(1, 1);
            }
        }

        /// <summary>
        /// One element, and requests that each make it write the line for
        /// an item of their own.
        /// </summary>
        private sealed class Requests : IDisposable
        {
            // An hour on the clock the element measures the period with.
            public static readonly long Hour = 3600 * Stopwatch.Frequency;

            private readonly WarningLoggerFactory _loggers =
                new WarningLoggerFactory();
            private readonly string _line;
            private readonly HttpClient _client;
            private readonly IPipeline _pipeline;

            public Requests(string line)
            {
                _line = line;
                HttpMessageHandler handler;
                if (line == SharedSecret)
                {
                    handler = new FakeHttpHandler().AddDirectory(
                        RuleRequest.DirectoryUrl,
                        Enumerable.Range(0, Limit * 2).Select(i =>
                            "{\"kty\":\"oct\",\"k\":\"YWJj\",\"kid\":" +
                            "\"k" + i + "\"}").ToArray());
                }
                else
                {
                    handler = new WaitsUntilCanceled();
                }
                _client = new HttpClient(handler, true)
                {
                    Timeout = System.Threading.Timeout.InfiniteTimeSpan,
                };
                Element = new AgentSignatureElementBuilder(_loggers)
                    .SetHttpClient(_client)
                    .SetClock(() => Now)
                    .SetTimestamp(() => Time)
                    .SetCacheSize(Limit * 10)
                    // Each item of a timeout has a fetch that never ends.
                    .SetMaxConcurrentFetches(Limit * 2)
                    .SetFetchTimeout(TimeSpan.FromMinutes(10))
                    .SetWaitBudget(line == SharedSecret
                        ? TimeSpan.FromSeconds(30)
                        : TimeSpan.FromMilliseconds(1))
                    .Build();
                _pipeline = new PipelineBuilder(_loggers)
                    .AddFlowElement(Element)
                    .Build();
            }

            public AgentSignatureElement Element { get; }

            public DateTimeOffset Now { get; set; } = RuleRequest.Now;

            public long Time { get; set; } = 5;

            public void Send(int item)
            {
                var options = new SigningOptions
                {
                    SignatureAgent = RuleRequest.AgentOrigin,
                    Created = Now,
                    Expires = Now.AddMinutes(5),
                    Algorithm = null,
                };
                if (_line == SharedSecret)
                {
                    options.KeyId = "k" + item;
                }
                else
                {
                    options.SignatureAgent =
                        "https://a" + item + ".parity.test";
                }
                using (var data = _pipeline.CreateFlowData())
                {
                    foreach (var entry in RuleRequest.Evidence(options))
                    {
                        data.AddEvidence(entry.Key, entry.Value);
                    }
                    data.Process();
                }
            }

            public void AssertLines(int warnings, int debugs)
            {
                Assert.AreEqual(
                    warnings + " warnings, " + debugs + " debug lines",
                    _loggers.Warnings.Count(l => l.Contains(_line)) +
                        " warnings, " +
                        _loggers.Debugs.Count(l => l.Contains(_line)) +
                        " debug lines");
            }

            public void Dispose()
            {
                _pipeline.Dispose();
                _client.Dispose();
            }
        }

        /// <summary>
        /// Waits until the request is canceled.
        /// </summary>
        private sealed class WaitsUntilCanceled : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                await Task.Delay(
                    System.Threading.Timeout.Infinite,
                    cancellationToken).ConfigureAwait(false);
                return null;
            }
        }
    }
}
