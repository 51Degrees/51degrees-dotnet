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

using FiftyOne.Pipeline.AgentSignature.FlowElement;
using FiftyOne.Pipeline.AgentSignature.Keys;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The sender of a request chooses the address its keys are fetched
    /// from, so the log line for a fetch that failed is written at Warning
    /// a limited number of times, and carries the address cleaned and
    /// shortened. An address that may not be fetched is written at Debug.
    /// </summary>
    [TestClass]
    public class FetchFailureLogTests
    {
        private const int Limit = 1000;

        /// <summary>
        /// Many requests that each name another address that cannot be
        /// fetched write one warning for each up to the limit, and every
        /// line after that at Debug.
        /// </summary>
        /// <param name="card">
        /// True to fetch an agent card, false for a key directory.
        /// </param>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void TheWarningsForManyAddressesAreLimited(bool card)
        {
            var loggers = FailEach(card, Enumerable.Range(0, Limit + 200)
                .Select(i => "https://8.8.8.8/' FAKE " + i + "\n"));

            Assert.AreEqual(Limit, loggers.Warnings.Count);
            Assert.AreEqual(200, loggers.Debugs.Count);
            foreach (var line in loggers.Warnings.Concat(loggers.Debugs))
            {
                Assert.IsFalse(line.Contains("\n"), line);
                Assert.IsTrue(line.Contains(@"/\x27 FAKE "), line);
            }
        }

        /// <summary>
        /// The limit holds where the requests arrive on many threads.
        /// </summary>
        [TestMethod]
        public void TheWarningsOnManyThreadsAreLimited()
        {
            var loggers = new PositionTests.WarningLoggerFactory();
            using (var client = new HttpClient(new FakeHttpHandler(), true))
            {
                var fetcher = Fetcher(client, loggers);
                Parallel.For(0, Limit * 2, i => Fetch(
                    fetcher, false, "https://8.8.8.8/" + i));
            }

            Assert.AreEqual(Limit, loggers.Warnings.Count);
            Assert.AreEqual(Limit, loggers.Debugs.Count);
        }

        /// <summary>
        /// One address that keeps failing is warned of once.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void OneAddressIsWarnedOfOnce(bool card)
        {
            var loggers = FailEach(
                card, Enumerable.Repeat("https://8.8.8.8/same", 5));

            Assert.AreEqual(1, loggers.Warnings.Count);
            Assert.AreEqual(4, loggers.Debugs.Count);
        }

        /// <summary>
        /// The address as the log line carries it. A quote mark cannot
        /// close the line's own, nothing starts a new line, and an escape
        /// reads apart from the same characters sent as text.
        /// </summary>
        [TestMethod]
        [DataRow(
            "https://10.0.0.1/x' could not be read. FAKE\n\\",
            @"https://10.0.0.1/x\x27 could not be read. FAKE\x0a\\")]
        [DataRow(
            "https://10.0.0.1/\u202e\u00a0\u00e9",
            "https://10.0.0.1/\\u202e\\xa0\u00e9")]
        [DataRow(
            "https://10.0.0.1/\ud83d\ude00\udbff\udfff",
            "https://10.0.0.1/\ud83d\ude00\\U0010ffff")]
        public void TheAddressIsCleaned(string address, string logged)
        {
            foreach (var card in new[] { false, true })
            {
                // The key directory's address may not be fetched, so its
                // line is at Debug.
                var loggers = FailEach(card, new[] { address });
                var line = loggers.Warnings.Concat(loggers.Debugs).Single();
                Assert.IsTrue(
                    line.Contains(" at '" + logged + "' "),
                    line);
            }
        }

        /// <summary>
        /// Half of a surrogate pair is not a character, and is written as
        /// an escape. It is made here because an attribute cannot hold it.
        /// </summary>
        [TestMethod]
        public void HalfASurrogatePairIsEscaped()
        {
            TheAddressIsCleaned(
                "https://10.0.0.1/\ud800",
                "https://10.0.0.1/\\ud800");
        }

        /// <summary>
        /// The log line carries 200 characters of an address, whole where
        /// it has no more.
        /// </summary>
        [TestMethod]
        [DataRow(200, false)]
        [DataRow(201, true)]
        [DataRow(12000, true)]
        public void ALongAddressIsShortened(int length, bool shortened)
        {
            var address = "https://8.8.8.8/".PadRight(length, 'a');
            var line = FailEach(false, new[] { address }).Warnings.Single();
            Assert.IsTrue(
                line.Contains(" at '" + address.Substring(0, 200) +
                    (shortened ? "..." : "") + "' "),
                line);
        }

        /// <summary>
        /// An address the element does not fetch is written at Debug and
        /// takes none of the warnings, whether its own text refuses it, the
        /// addresses its name resolves to do, or it is named by an agent
        /// card. Nor does a key directory carried in the header that cannot
        /// be read. An outage after more of them than the limit is then
        /// still warned of.
        /// </summary>
        /// <param name="card">
        /// True for members that name an agent card, false for a key
        /// directory.
        /// </param>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void RefusedAddressesTakeNoWarning(bool card)
        {
            const string outage = "https://outage.example/keys";
            var type = card
                ? Constants.AGENT_TYPE_CIMD
                : Constants.AGENT_TYPE_DIRECTORY;
            var loggers = new PositionTests.WarningLoggerFactory();
            using (var client = new HttpClient(new RefusingHandler(), true))
            {
                var fetcher = Fetcher(client, loggers);
                void Fails(string address) =>
                    Assert.IsFalse(fetcher.FetchAsync(
                        address, type, CancellationToken.None).Result.Success);

                for (var i = 0; i <= Limit; i++)
                {
                    Fails("https://10.0.0.1/" + i);
                }
                Assert.AreEqual(Limit + 1, loggers.Debugs.Count);
                for (var i = 0; i <= Limit; i++)
                {
                    Fails("https://refused.example/" + i);
                    Fails("https://wrapped.example/" + i);
                    Assert.IsFalse(fetcher.ReadInline(
                        "data:," + i, new byte[] { 0x61 }).Success);
                }
                if (card)
                {
                    for (var i = 0; i <= Limit; i++)
                    {
                        Fails("https://card.example/private/" + i);
                        Fails("https://card.example/refused/" + i);
                    }
                }
                Assert.AreEqual(
                    0, loggers.Warnings.Count,
                    loggers.Warnings.FirstOrDefault());

                Fails(outage);
                StringAssert.Contains(
                    loggers.Warnings.Single(), "'" + outage + "'");
            }
        }

        /// <summary>
        /// A client can take no notice of the request's token, and never
        /// answer. The fetch still ends at its time limit and is warned of
        /// once. Where the client answers later on, that writes nothing
        /// more, leaves no exception unobserved, and leaves no response
        /// open.
        /// </summary>
        /// <param name="step">The step that does not finish.</param>
        /// <param name="card">True for an agent card.</param>
        /// <param name="fails">
        /// True where the late answer is a failure.
        /// </param>
        [TestMethod]
        [DataRow(StuckStep.Response, false, false)]
        [DataRow(StuckStep.Response, false, true)]
        [DataRow(StuckStep.Response, true, false)]
        [DataRow(StuckStep.Response, true, true)]
        [DataRow(StuckStep.Call, false, false)]
        [DataRow(StuckStep.Call, false, true)]
        [DataRow(StuckStep.Body, false, false)]
        [DataRow(StuckStep.Body, false, true)]
        [DataRow(StuckStep.Read, false, false)]
        [DataRow(StuckStep.Read, false, true)]
        [DataRow(StuckStep.Read, true, false)]
        [DataRow(StuckStep.Read, true, true)]
        public void AFetchThatNeverSettlesIsWarnedOf(
            StuckStep step,
            bool card,
            bool fails)
        {
            var late = "late " + Guid.NewGuid();
            var unobserved = 0;
            EventHandler<UnobservedTaskExceptionEventArgs> seen = (_, e) =>
            {
                if (e.Exception.ToString().Contains(late))
                {
                    Interlocked.Increment(ref unobserved);
                }
            };
            var loggers = new PositionTests.WarningLoggerFactory();
            TaskScheduler.UnobservedTaskException += seen;
            try
            {
                FetchTwiceAndSettle(step, card, fails ? late : null, loggers);
                for (var i = 0; i < 10; i++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    Thread.Sleep(20);
                }
            }
            finally
            {
                TaskScheduler.UnobservedTaskException -= seen;
            }
            Assert.AreEqual(0, unobserved);
            Assert.AreEqual(1, loggers.Warnings.Count);
            Assert.AreEqual(1, loggers.Debugs.Count);
        }

        // Not inlined, so that nothing here still holds the tasks when the
        // caller collects them.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void FetchTwiceAndSettle(
            StuckStep step,
            bool card,
            string late,
            PositionTests.WarningLoggerFactory loggers)
        {
            var handler = new StuckHandler(step);
            try
            {
                using (var client = new HttpClient(handler, false))
                {
                    var fetcher = Fetcher(client, loggers);
                    for (var i = 0; i < 2; i++)
                    {
                        using (var limit = new CancellationTokenSource())
                        {
                            var fetch = Task.Run(() => fetcher.FetchAsync(
                                "https://8.8.8.8/a",
                                card
                                    ? Constants.AGENT_TYPE_CIMD
                                    : Constants.AGENT_TYPE_DIRECTORY,
                                limit.Token));
                            Assert.IsTrue(SpinWait.SpinUntil(
                                () => handler.Reached > i,
                                TimeSpan.FromSeconds(30)));
                            limit.Cancel();
                            Assert.IsTrue(
                                fetch.Wait(TimeSpan.FromSeconds(30)),
                                "The fetch did not end at its limit.");
                            Assert.IsFalse(fetch.Result.Success);
                        }
                    }
                    Assert.AreEqual(1, loggers.Warnings.Count);
                    Assert.AreEqual(1, loggers.Debugs.Count);
                }
            }
            finally
            {
                handler.Settle(late);
            }
            Assert.IsTrue(SpinWait.SpinUntil(
                () => handler.Settled == 2 &&
                    (late != null || handler.Disposed >= 2),
                TimeSpan.FromSeconds(30)));
        }

        /// <summary>
        /// What is remembered of an address is short, however long the
        /// address is, and still tells two long ones apart.
        /// </summary>
        [TestMethod]
        public void ALongAddressIsNotKept()
        {
            var time = 5L;
            WithClock(() => time, (fetcher, loggers) =>
            {
                var start = "https://8.8.8.8/" + new string('a', 20000);
                for (var i = 0; i < 2; i++)
                {
                    foreach (var address in new[] { start + 1, start + 2 })
                    {
                        Fetch(fetcher, true, address);
                        Fetch(fetcher, false, address);
                        Assert.IsFalse(fetcher.FetchAsync(
                            address,
                            Constants.AGENT_TYPE_CIMD,
                            CancellationToken.None).Result.Success);
                    }
                }
                Assert.AreEqual(6, loggers.Warnings.Count);
                Assert.AreEqual(6, loggers.Debugs.Count);
                WarnedOnceTests.AssertKeptShort(fetcher, 3, 6);
            });
        }

        /// <summary>
        /// The cards a registry names, the cards a request names, and the
        /// other documents each have all the warnings, whatever the others
        /// have used, and each starts again after the 60 minutes.
        /// </summary>
        [TestMethod]
        public void TheLimitsStandApart()
        {
            var time = 5L;
            WithClock(() => time, (fetcher, loggers) =>
            {
                void FailEach()
                {
                    for (var i = 0; i <= Limit; i++)
                    {
                        var address = "https://8.8.8.8/" + i;
                        Fetch(fetcher, true, address);
                        Fetch(fetcher, false, address);
                        Assert.IsFalse(fetcher.FetchAsync(
                            address,
                            Constants.AGENT_TYPE_CIMD,
                            CancellationToken.None).Result.Success);
                    }
                }

                FailEach();
                Assert.AreEqual(Limit * 3, loggers.Warnings.Count);
                Assert.AreEqual(3, loggers.Debugs.Count);
                time += Hour - 1;
                FailEach();
                Assert.AreEqual(Limit * 3, loggers.Warnings.Count);
                time++;
                FailEach();
                Assert.AreEqual(Limit * 6, loggers.Warnings.Count);
            });
        }

        /// <summary>
        /// An address is warned of once for each kind of document it is
        /// fetched as, being a key directory, a key set and an agent card,
        /// so that failing as one does not use up the warning of another.
        /// </summary>
        [TestMethod]
        public void EachKindOfDocumentHasItsOwnWarning()
        {
            const string address = "https://8.8.8.8/a";
            const string cardUrl = "https://card.example/c";
            var loggers = new PositionTests.WarningLoggerFactory();
            using (var handler = new FakeHttpHandler())
            using (var client = new HttpClient(handler, false))
            {
                handler.Add(
                    cardUrl,
                    "{\"client_id\":\"" + cardUrl + "\"," +
                    "\"client_name\":\"Example Bot\"," +
                    "\"jwks_uri\":\"" + address + "\"}",
                    Constants.JSON_MEDIA_TYPE);
                var fetcher = Fetcher(client, loggers);
                void Fails(string url, string type) =>
                    Assert.IsFalse(fetcher.FetchAsync(
                        url, type, CancellationToken.None).Result.Success);

                var kinds = new[]
                {
                    Constants.AGENT_TYPE_DIRECTORY,
                    Constants.AGENT_TYPE_JWKS_URI,
                    Constants.AGENT_TYPE_CIMD,
                };
                for (var i = 0; i < kinds.Length; i++)
                {
                    Fails(address, kinds[i]);
                    Assert.AreEqual(i + 1, loggers.Warnings.Count, kinds[i]);
                }
                foreach (var kind in kinds)
                {
                    Fails(address, kind);
                }
                Assert.AreEqual(3, loggers.Warnings.Count);
                Assert.AreEqual(3, loggers.Debugs.Count);

                // The key set an agent card names is the same document as
                // the one a request names, and the line names its address.
                Fails(cardUrl, Constants.AGENT_TYPE_CIMD);
                Assert.AreEqual(3, loggers.Warnings.Count);
                Assert.AreEqual(4, loggers.Debugs.Count);
                foreach (var line in loggers.Warnings.Concat(loggers.Debugs))
                {
                    StringAssert.Contains(line, "'" + address + "'");
                }
            }
        }

        /// <summary>
        /// The addresses warned of are forgotten after 60 minutes. Inside
        /// them an address is warned of once, and one that still fails
        /// after them is warned of again.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void AnAddressIsWarnedOfAgainAfterAnHour(bool card)
        {
            var time = 5L;
            WithClock(() => time, (fetcher, loggers) =>
            {
                Fetch(fetcher, card, "https://8.8.8.8/a");
                time += Hour - 1;
                Fetch(fetcher, card, "https://8.8.8.8/a");
                Fetch(fetcher, card, "https://8.8.8.8/b");
                Assert.AreEqual(2, loggers.Warnings.Count);

                time++;
                Fetch(fetcher, card, "https://8.8.8.8/a");
                Fetch(fetcher, card, "https://8.8.8.8/a");
                Assert.AreEqual(3, loggers.Warnings.Count);
                Fetch(fetcher, card, "https://8.8.8.8/b");
                Assert.AreEqual(4, loggers.Warnings.Count);
            });
        }

        /// <summary>
        /// All the warnings are free again after the 60 minutes, and no
        /// more than that where many requests fail at that moment.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void AFullHoursWarningsAreFreeAgain(bool card)
        {
            var time = 5L;
            WithClock(() => time, (fetcher, loggers) =>
            {
                for (var hour = 1; hour <= 3; hour++)
                {
                    Parallel.For(0, Limit * 2, i => Fetch(
                        fetcher, card, "https://8.8.8.8/" + i));
                    Assert.AreEqual(Limit * hour, loggers.Warnings.Count);
                    time += Hour;
                }
            });
        }

        /// <summary>
        /// The 60 minutes do not follow the system clock, so setting it back
        /// or forward changes nothing.
        /// </summary>
        [TestMethod]
        [DataRow(false, -30)]
        [DataRow(false, 30)]
        [DataRow(true, -30)]
        [DataRow(true, 30)]
        public void SettingTheSystemClockChangesNothing(bool card, int days)
        {
            var now = RuleRequest.Now;
            var time = 5L;
            var loggers = new PositionTests.WarningLoggerFactory();
            using (var client = new HttpClient(new FakeHttpHandler(), true))
            using (var element = new AgentSignatureElementBuilder(loggers)
                .SetHttpClient(client)
                .SetClock(() => now)
                .SetTimestamp(() => time)
                .Build())
            {
                // The element's own fetcher, as it wires the clocks up.
                var fetcher = (DirectoryFetcher)typeof(AgentSignatureElement)
                    .GetField(
                        "_fetcher",
                        BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(element);
                Fetch(fetcher, card, "https://8.8.8.8/a");
                now = now.AddDays(days);
                Fetch(fetcher, card, "https://8.8.8.8/a");
                Assert.AreEqual(1, loggers.Warnings.Count);
                Assert.AreEqual(1, loggers.Debugs.Count);
            }
        }

        // An hour on the clock the element measures the period with.
        private static readonly long Hour = 3600 * Stopwatch.Frequency;

        private static void WithClock(
            Func<long> timestamp,
            Action<DirectoryFetcher, PositionTests.WarningLoggerFactory> test)
        {
            var loggers = new PositionTests.WarningLoggerFactory();
            using (var client = new HttpClient(new FakeHttpHandler(), true))
            {
                test(
                    new DirectoryFetcher(
                        client,
                        loggers.CreateLogger<AgentSignatureElement>(),
                        Constants.DEFAULT_MAX_RESPONSE_BYTES,
                        timestamp),
                    loggers);
            }
        }

        /// <summary>
        /// An escape is written whole or not at all. One that ends at 200
        /// characters is kept, and the text stops before one that would
        /// pass them.
        /// </summary>
        /// <param name="character">The character.</param>
        /// <param name="escape">How it is written.</param>
        [TestMethod]
        [DataRow("\\", @"\\")]
        [DataRow("'", @"\x27")]
        [DataRow("\u202e", "\\u202e")]
        [DataRow("\udbff\udfff", "\\U0010ffff")]
        public void AnEscapeIsNotCut(string character, string escape)
        {
            var room = LogText.MAXIMUM_CHARACTERS - escape.Length;
            Assert.AreEqual(
                new string('a', room) + escape,
                LogText.CleanQuoted(new string('a', room) + character));
            Assert.AreEqual(
                new string('a', room) + escape + "...",
                LogText.CleanQuoted(new string('a', room) + character + "a"));
            for (var over = 1; over <= escape.Length; over++)
            {
                var before = new string('a', room + over);
                Assert.AreEqual(
                    before + "...",
                    LogText.CleanQuoted(before + character + "a"));
            }
        }

        /// <summary>
        /// Text in the reason that came from an exception is cleaned as the
        /// address is, in the lines for a key directory, an agent card and
        /// a registry, so it cannot start a line or close a quote mark.
        /// </summary>
        [TestMethod]
        public void AnExceptionsMessageIsCleaned()
        {
            const string url = "https://down.example/keys";
            const string logged = @" because a\x27b\x0ac\\d. ";
            var loggers = new PositionTests.WarningLoggerFactory();
            using (var client = new HttpClient(
                new ThrowingHandler("a'b\nc\\d"), true))
            {
                var fetcher = Fetcher(client, loggers);
                Fetch(fetcher, false, url);
                Fetch(fetcher, true, url);
                Assert.AreEqual(0, fetcher.FetchRegistryAsync(
                    url, CancellationToken.None).Result.Count);
            }
            Assert.AreEqual(3, loggers.Warnings.Count);
            foreach (var line in loggers.Warnings)
            {
                Assert.IsTrue(line.Contains(logged), line);
            }
        }

        /// <summary>
        /// An exception's message is shortened too.
        /// </summary>
        [TestMethod]
        public void ALongExceptionsMessageIsShortened()
        {
            var loggers = new PositionTests.WarningLoggerFactory();
            using (var client = new HttpClient(
                new ThrowingHandler(new string('m', 201)), true))
            {
                Fetch(Fetcher(client, loggers), false, "https://down.example/");
            }
            StringAssert.Contains(
                loggers.Warnings.Single(),
                " because " + new string('m', 200) + ".... The request");
        }

        /// <summary>
        /// A response's media type can hold a quote mark, which cannot
        /// close the line's own. The line's own quote marks stay as they
        /// are.
        /// </summary>
        [TestMethod]
        public void AMediaTypeIsCleaned()
        {
            const string url = "https://media.example/keys";
            var loggers = new PositionTests.WarningLoggerFactory();
            using (var handler = new FakeHttpHandler())
            using (var client = new HttpClient(handler, false))
            {
                handler.Add(url, "{}", "text/x'y");
                Fetch(Fetcher(client, loggers), false, url);
            }
            StringAssert.Contains(
                loggers.Warnings.Single(),
                @" because the media type was 'text/x\x27y'. ");
        }

        /// <summary>
        /// Fails every request with one message.
        /// </summary>
        private sealed class ThrowingHandler : HttpMessageHandler
        {
            private readonly string _message;

            public ThrowingHandler(string message)
            {
                _message = message;
            }

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                throw new HttpRequestException(_message);
            }
        }

        /// <summary>
        /// A key directory carried in the header itself is not fetched, so
        /// one that cannot be read takes no warning either.
        /// </summary>
        [TestMethod]
        public void AnInlineDirectoryTakesNoWarning()
        {
            var loggers = new PositionTests.WarningLoggerFactory();
            using (var client = new HttpClient(new FakeHttpHandler(), true))
            {
                Assert.IsFalse(Fetcher(client, loggers)
                    .ReadInline("data:,a", new byte[] { 0x61 }).Success);
            }
            Assert.AreEqual(0, loggers.Warnings.Count);
            Assert.AreEqual(1, loggers.Debugs.Count);
        }

        /// <summary>
        /// Stands for a client whose connections go only to addresses that
        /// may be fetched, with one host that is down and one that gives
        /// agent cards.
        /// </summary>
        private sealed class RefusingHandler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                var url = request.RequestUri;
                switch (url.Host)
                {
                    case "refused.example":
                        throw new RefusedAddressException(url.Host);
                    case "wrapped.example":
                        throw new HttpRequestException(
                            "The request failed.",
                            new HttpRequestException(
                                "The connection failed.",
                                new RefusedAddressException(url.Host)));
                    case "card.example":
                        var keys = url.AbsolutePath.StartsWith(
                            "/private/", StringComparison.Ordinal)
                            ? "https://10.0.0.1/keys"
                            : "https://refused.example/keys";
                        return Task.FromResult(new HttpResponseMessage
                        {
                            RequestMessage = request,
                            Content = new StringContent(
                                "{\"client_id\":\"" + url +
                                "\",\"jwks_uri\":\"" + keys + "\"}"),
                        });
                    default:
                        throw new HttpRequestException("The host is down.");
                }
            }
        }

        private static PositionTests.WarningLoggerFactory FailEach(
            bool card,
            IEnumerable<string> addresses)
        {
            var loggers = new PositionTests.WarningLoggerFactory();
            using (var client = new HttpClient(new FakeHttpHandler(), true))
            {
                var fetcher = Fetcher(client, loggers);
                foreach (var address in addresses)
                {
                    Fetch(fetcher, card, address);
                }
            }
            return loggers;
        }

        private static DirectoryFetcher Fetcher(
            HttpClient client,
            ILoggerFactory loggers) =>
            new DirectoryFetcher(
                client,
                loggers.CreateLogger<AgentSignatureElement>(),
                Constants.DEFAULT_MAX_RESPONSE_BYTES);

        private static void Fetch(
            DirectoryFetcher fetcher,
            bool card,
            string address)
        {
            if (card)
            {
                Assert.IsNull(fetcher.FetchCardAsync(
                    address, CancellationToken.None).Result);
            }
            else
            {
                Assert.IsFalse(fetcher.FetchAsync(
                    address,
                    Constants.AGENT_TYPE_DIRECTORY,
                    CancellationToken.None).Result.Success);
            }
        }
    }
}
