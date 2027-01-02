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
using FiftyOne.Pipeline.AgentSignature.Parsing;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The checked addresses of a name are tried in order within the one
    /// fetch timeout. Each has an equal share of the time left among those
    /// still to try, for its TCP connection only, and the last has all that
    /// is left. No more than <see cref="CheckedConnector.MAXIMUM_ADDRESSES"/>
    /// are tried. The fetches run on a clock that moves only when something
    /// waits for it, so no time passes and the times are exact.
    /// </summary>
    [TestClass]
    public class AddressShareTests
    {
        private const string Url = "https://directory.example/keys";
        private const string A = "8.8.8.8";
        private const string B = "1.1.1.1";
        private const string C = "9.9.9.9";
        private const string Private = "10.0.0.1";
        private const int TestLimit = 60000;

        private static readonly TimeSpan FetchTimeout =
            TimeSpan.FromSeconds(12);

        /// <summary>What an address does with a connection.</summary>
        private enum Does
        {
            /// <summary>Never answers.</summary>
            Silent,

            /// <summary>Refuses the connection at once.</summary>
            Refuses,

            /// <summary>
            /// Takes the connection and ends it in the TLS handshake.
            /// </summary>
            Answers,

            /// <summary>
            /// Takes the connection and never answers the TLS handshake.
            /// </summary>
            SilentInTls,

            /// <summary>
            /// Takes the connection and answers the TLS handshake with
            /// something else.
            /// </summary>
            AnswersWithoutTls,

            /// <summary>Takes the connection and resets it.</summary>
            Resets,

            /// <summary>
            /// Takes the connection just as the next timer fires.
            /// </summary>
            AnswersAsATimerFires,

            /// <summary>
            /// Takes the connection and answers the request with the status
            /// 503.
            /// </summary>
            AnswersWithAnError,
        }

        /// <summary>
        /// So many addresses that may be fetched from, each different.
        /// </summary>
        private static string[] Addresses(int count) =>
            Enumerable.Range(1, count).Select(i => "8.8.8." + i).ToArray();

        /// <summary>
        /// Addresses that all do one thing but the last.
        /// </summary>
        private static (string, Does)[] AllButTheLast(
            int count,
            Does all,
            Does last) =>
            Addresses(count)
                .Select((a, i) => (a, i == count - 1 ? last : all))
                .ToArray();

        /// <summary>
        /// The second address is tried once the share of a silent first
        /// address is over, and the request goes to it.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task ASilentAddressLeavesTimeForTheNext()
        {
            using (var fetch = new Fetch(
                (A, Does.Silent), (B, Does.Answers)))
            {
                await fetch.RunAsync();
                fetch.AssertTried(A + " at 0", B + " at 6");
                Assert.IsTrue(
                    fetch.Streams.Single().Written > 0,
                    "The request was expected to go to the second address.");
            }
        }

        /// <summary>
        /// The connection made is the one the answering address gave, and it
        /// is left open.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task TheConnectionIsThatOfTheAddressThatAnswers()
        {
            using (var fetch = new Fetch(
                (A, Does.Silent), (B, Does.Answers)))
            using (var source = new CancellationTokenSource())
            {
                var stream = await fetch.Connector.ConnectAsync(
                    "directory.example",
                    443,
                    source.Token,
                    fetch.Request(source.Token));
                Assert.AreSame(fetch.Streams.Single(), stream);
                Assert.IsFalse(fetch.Streams.Single().Closed);
            }
        }

        /// <summary>
        /// Where every address is silent the fetch ends at its timeout, not
        /// before or after, with the message and the log line of any fetch
        /// that takes too long.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task SilentAddressesEndAtTheTimeout()
        {
            using (var fetch = new Fetch(
                (A, Does.Silent), (B, Does.Silent), (C, Does.Silent)))
            {
                var entry = await fetch.RunAsync();
                fetch.AssertTried(A + " at 0", B + " at 4", C + " at 8");
                fetch.AssertTimedOut(entry);
            }
        }

        /// <summary>
        /// Two silent addresses leave the third its time.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task TwoSilentAddressesLeaveTimeForTheThird()
        {
            using (var fetch = new Fetch(
                (A, Does.Silent), (B, Does.Silent), (C, Does.Answers)))
            {
                await fetch.RunAsync();
                fetch.AssertTried(A + " at 0", B + " at 4", C + " at 8");
                Assert.IsTrue(fetch.Streams.Single().Written > 0);
            }
        }

        /// <summary>
        /// The time the name took to resolve comes out of the same timeout,
        /// so the addresses share what is left of it.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task ResolvingTheNameTakesFromTheTimeout()
        {
            using (var fetch = new Fetch(
                (A, Does.Silent), (B, Does.Silent), (C, Does.Silent)))
            {
                fetch.Resolving = TimeSpan.FromSeconds(3);
                var entry = await fetch.RunAsync();
                fetch.AssertTried(A + " at 3", B + " at 6", C + " at 9");
                fetch.AssertTimedOut(entry);
            }
        }

        /// <summary>
        /// An address that may not be fetched is not tried, and takes no
        /// share of the time.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task ARefusedAddressTakesNoShare()
        {
            using (var fetch = new Fetch(
                (Private, Does.Answers),
                (A, Does.Silent),
                (B, Does.Answers)))
            {
                await fetch.RunAsync();
                fetch.AssertTried(A + " at 0", B + " at 6");
            }
        }

        /// <summary>
        /// An address that refuses the connection at once leaves its time to
        /// those after it.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task AnAddressThatRefusesAtOnceGivesItsTimeToTheNext()
        {
            using (var fetch = new Fetch(
                (A, Does.Refuses), (B, Does.Silent), (C, Does.Answers)))
            {
                await fetch.RunAsync();
                fetch.AssertTried(A + " at 0", B + " at 0", C + " at 6");
            }
        }

        /// <summary>
        /// The last address has all the time left, and only the timeout of
        /// the fetch ends its connection.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task TheLastAddressHasAllTheTimeLeft()
        {
            using (var fetch = new Fetch(
                (A, Does.Refuses), (B, Does.Silent)))
            {
                var entry = await fetch.RunAsync();
                fetch.AssertTried(A + " at 0", B + " at 0");
                fetch.AssertTimedOut(entry);
                Assert.AreEqual(
                    1,
                    fetch.Clock.Shares.Count,
                    "Only the first address was expected to have a share.");
            }
        }

        /// <summary>
        /// A name with one address gives it the whole timeout, with no share
        /// and the token the connection was asked for with.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task OneAddressHasTheWholeTimeout()
        {
            using (var fetch = new Fetch((A, Does.Silent)))
            {
                var entry = await fetch.RunAsync();
                fetch.AssertTried(A + " at 0");
                fetch.AssertTimedOut(entry);
                Assert.AreEqual(0, fetch.Clock.Shares.Count);
            }
            using (var fetch = new Fetch((A, Does.Answers)))
            using (var source = new CancellationTokenSource())
            {
                using (await fetch.Connector.ConnectAsync(
                    "directory.example",
                    443,
                    source.Token,
                    fetch.Request(source.Token)))
                {
                }
                Assert.AreEqual(source.Token, fetch.Tokens.Single());
            }
        }

        /// <summary>
        /// A cancel during a share ends the connection there and then. It is
        /// never taken for a share that ran out, so the next address is not
        /// tried, not even where both happen before the connect ends.
        /// </summary>
        /// <param name="ofFetch">
        /// True to cancel the token of the fetch, and false the token the
        /// connection was asked for with.
        /// </param>
        /// <param name="afterShare">
        /// True to cancel just after the share ran out.
        /// </param>
        /// <param name="asSocketError">
        /// True where the canceled connect fails as a socket does.
        /// </param>
        [TestMethod]
        [Timeout(TestLimit)]
        [DataRow(false, false, false)]
        [DataRow(false, false, true)]
        [DataRow(false, true, false)]
        [DataRow(true, false, false)]
        [DataRow(true, false, true)]
        [DataRow(true, true, false)]
        public async Task ACancelDuringAShareEndsTheConnection(
            bool ofFetch,
            bool afterShare,
            bool asSocketError)
        {
            using (var asked = new CancellationTokenSource())
            using (var ofTheFetch = new CancellationTokenSource())
            using (var fetch = new Fetch(
                (A, Does.Silent), (B, Does.Answers)))
            {
                fetch.OnConnect = token =>
                {
                    if (afterShare)
                    {
                        Assert.IsTrue(fetch.Clock.RunToNextTimer());
                        Assert.IsTrue(token.IsCancellationRequested);
                    }
                    (ofFetch ? ofTheFetch : asked).Cancel();
                    if (asSocketError)
                    {
                        throw new SocketException(
                            (int)SocketError.OperationAborted);
                    }
                };
                try
                {
                    await fetch.Connector.ConnectAsync(
                        "directory.example",
                        443,
                        asked.Token,
                        fetch.Request(ofTheFetch.Token));
                    Assert.Fail("The connection was expected to be canceled.");
                }
                catch (OperationCanceledException exception)
                {
                    if (ofFetch == false)
                    {
                        Assert.AreEqual(
                            asked.Token, exception.CancellationToken);
                    }
                }
                fetch.AssertTried(A + " at 0");
            }
        }

        /// <summary>
        /// A fetch canceled during a share ends, and no other address is
        /// tried for it.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task ACancelDuringAShareEndsTheFetch()
        {
            using (var fetch = new Fetch(
                (A, Does.Silent), (B, Does.Answers)))
            {
                fetch.OnConnect = token => fetch.Source.Cancel();
                var entry = await fetch.RunAsync();
                Assert.IsFalse(entry.Success);
                Assert.AreEqual(
                    new TaskCanceledException().Message, entry.FailureReason);
                Assert.AreEqual(TimeSpan.Zero, fetch.Clock.Now);
                fetch.AssertTried(A + " at 0");
            }
        }

        /// <summary>
        /// A share is over once the address takes the connection. A TLS
        /// handshake can go on past it, to the timeout of the fetch, and no
        /// other address is tried.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task AShareDoesNotCoverTls()
        {
            using (var fetch = new Fetch(
                (A, Does.SilentInTls), (B, Does.Answers)))
            {
                var entry = await fetch.RunAsync();
                fetch.AssertTried(A + " at 0");
                fetch.AssertTimedOut(entry);
            }
        }

        /// <summary>
        /// Fetches that share a client each have a limit of their own.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task FetchesOfOneClientShareNoLimit()
        {
            using (var fetch = new Fetch(
                (A, Does.Silent), (B, Does.Answers)))
            {
                await fetch.RunAsync();
                await fetch.RunAsync(TimeSpan.FromSeconds(4));
                await fetch.RunAsync(TimeSpan.FromSeconds(20));
                fetch.AssertTried(
                    A + " at 0", B + " at 6",
                    A + " at 6", B + " at 8",
                    A + " at 8", B + " at 18");
            }
        }

        /// <summary>
        /// A fetch with no timeout has no time to share, so an address has as
        /// long as the token gives it.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task WithNoTimeoutThereAreNoShares()
        {
            using (var fetch = new Fetch(
                (A, Does.Refuses), (B, Does.Answers)))
            {
                await fetch.RunAsync(Timeout.InfiniteTimeSpan);
                fetch.AssertTried(A + " at 0", B + " at 0");
                Assert.AreEqual(0, fetch.Clock.Shares.Count);
            }
        }

        /// <summary>
        /// An address beyond the limit is never connected to, even where it
        /// is the only one that would answer, and one line says that there
        /// are more. The time is shared among those that are tried.
        /// </summary>
        /// <param name="silent">
        /// True where the others never answer, and false where they refuse
        /// at once.
        /// </param>
        [TestMethod]
        [Timeout(TestLimit)]
        [DataRow(false)]
        [DataRow(true)]
        public async Task AnAddressBeyondTheLimitIsNotTried(bool silent)
        {
            const int limit = CheckedConnector.MAXIMUM_ADDRESSES;
            using (var fetch = new Fetch(AllButTheLast(
                limit + 1,
                silent ? Does.Silent : Does.Refuses,
                Does.Answers)))
            {
                // A second for each address tried.
                var timeout = TimeSpan.FromSeconds(limit);
                var entry = await fetch.RunAsync(timeout);
                Assert.IsFalse(entry.Success);
                fetch.AssertTried(Addresses(limit)
                    .Select((a, i) => a + " at " + (silent ? i : 0))
                    .ToArray());
                Assert.AreEqual(0, fetch.Streams.Count);
                Assert.AreEqual(
                    silent ? timeout : TimeSpan.Zero, fetch.Clock.Now);
                fetch.AssertLeftOut(limit + 1);
            }
        }

        /// <summary>
        /// The line about the addresses left out shows the address of the
        /// fetch as the other log lines do.
        /// </summary>
        /// <param name="kind">What is fetched.</param>
        [TestMethod]
        [Timeout(TestLimit)]
        [DataRow(Constants.AGENT_TYPE_DIRECTORY)]
        [DataRow(Constants.AGENT_TYPE_JWKS_URI)]
        [DataRow(Constants.AGENT_TYPE_CIMD)]
        [DataRow("registry")]
        [DataRow("registry card")]
        public async Task TheLineOfAddressesLeftOutShowsTheAddress(string kind)
        {
            const int count = CheckedConnector.MAXIMUM_ADDRESSES + 1;
            using (var fetch = new Fetch(
                AllButTheLast(count, Does.Refuses, Does.Answers)))
            using (var source = new CancellationTokenSource())
            {
                var limit = new FetchLimit(
                    source.Token, FetchTimeout, fetch.Clock.Timestamp);
                var fetcher = fetch.Fetcher();
                var expected = Url;
                if (kind == "registry")
                {
                    await fetcher.FetchRegistryAsync(Url + "?a=b", limit);
                }
                else if (kind == "registry card")
                {
                    await fetcher.FetchCardAsync(Url + "?a=b", limit);
                }
                else
                {
                    expected = "shown";
                    await fetcher.FetchAsync(
                        Url + "?a=b", kind, limit, expected);
                }
                fetch.AssertLeftOut(count, expected);
            }
        }

        /// <summary>
        /// With no timeout the limit is the same.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task TheLimitHoldsWithNoTimeout()
        {
            const int limit = CheckedConnector.MAXIMUM_ADDRESSES;
            using (var fetch = new Fetch(
                AllButTheLast(limit + 1, Does.Refuses, Does.Answers)))
            {
                await fetch.RunAsync(Timeout.InfiniteTimeSpan);
                fetch.AssertTried(
                    Addresses(limit).Select(a => a + " at 0").ToArray());
            }
        }

        /// <summary>
        /// The last address within the limit is tried. Addresses that may
        /// not be fetched, before and among the others, do not count toward
        /// the limit.
        /// </summary>
        /// <param name="refused">Whether there are such addresses.</param>
        [TestMethod]
        [Timeout(TestLimit)]
        [DataRow(false)]
        [DataRow(true)]
        public async Task TheLastAddressWithinTheLimitIsTried(bool refused)
        {
            const int limit = CheckedConnector.MAXIMUM_ADDRESSES;
            var addresses = AllButTheLast(limit, Does.Silent, Does.Answers)
                .ToList();
            if (refused)
            {
                addresses.Insert(limit - 1, ("192.168.0.1", Does.Answers));
                addresses.Insert(1, ("127.0.0.1", Does.Answers));
                addresses.Insert(0, (Private, Does.Answers));
            }
            using (var fetch = new Fetch(addresses.ToArray()))
            {
                await fetch.RunAsync(TimeSpan.FromSeconds(limit));
                fetch.AssertTried(Addresses(limit)
                    .Select((a, i) => a + " at " + i).ToArray());
                Assert.IsTrue(fetch.Streams.Single().Written > 0);
                fetch.AssertLeftOut(0);
            }
        }

        /// <summary>
        /// Once an address has taken the connection no other is tried,
        /// however the fetch goes on: the connection ends in the TLS
        /// handshake, is answered with something else, or is reset.
        /// </summary>
        /// <param name="does">What the second address does.</param>
        [TestMethod]
        [Timeout(TestLimit)]
        [DataRow((int)Does.Answers)]
        [DataRow((int)Does.AnswersWithoutTls)]
        [DataRow((int)Does.Resets)]
        public async Task AFailureAfterTheConnectionTriesNoOther(int does)
        {
            using (var fetch = new Fetch(
                (A, Does.Refuses), (B, (Does)does), (C, Does.Answers)))
            {
                var entry = await fetch.RunAsync();
                Assert.IsFalse(entry.Success);
                Assert.IsTrue(fetch.Streams.Single().Written > 0);
                await fetch.Streams.Single().WhenClosed;
                fetch.AssertTried(A + " at 0", B + " at 0");
            }
        }

#if NETCOREAPP
        /// <summary>
        /// The same where the address answers the request with an error
        /// status.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task AnErrorStatusTriesNoOther()
        {
            using (var fetch = new Fetch(
                (A, Does.Refuses),
                (B, Does.AnswersWithAnError),
                (C, Does.Answers)))
            {
                var entry = await fetch.RunAsync();
                Assert.AreEqual(
                    "the response status was 503", entry.FailureReason);
                fetch.AssertTried(A + " at 0", B + " at 0");
            }
        }
#endif

        /// <summary>
        /// A connection an address takes just as its share ends is used. It
        /// is left open, and the next address is not tried.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task AConnectionTakenAsTheShareEndsIsUsed()
        {
            using (var fetch = new Fetch(
                (A, Does.AnswersAsATimerFires), (B, Does.Answers)))
            using (var source = new CancellationTokenSource())
            {
                var stream = await fetch.Connector.ConnectAsync(
                    "directory.example",
                    443,
                    source.Token,
                    fetch.Request(source.Token));
                Assert.AreEqual(TimeSpan.FromSeconds(6), fetch.Clock.Now);
                Assert.AreSame(fetch.Streams.Single(), stream);
                Assert.IsFalse(fetch.Streams.Single().Closed);
                fetch.AssertTried(A + " at 0");
            }
        }

        /// <summary>
        /// A connection an address takes just as the fetch ends is closed.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task AConnectionTakenAsTheFetchEndsIsClosed()
        {
            using (var fetch = new Fetch(
                (A, Does.Refuses), (B, Does.AnswersAsATimerFires)))
            {
                var entry = await fetch.RunAsync();
                fetch.AssertTimedOut(entry);
                await fetch.Connected;
                await fetch.Streams.Single().WhenClosed;
                fetch.AssertTried(A + " at 0", B + " at 0");
            }
        }

#if NETCOREAPP && !STANDARD_TESTS
        /// <summary>
        /// The system's handler can go on with a connection after the fetch
        /// it was for has ended, when the source of the fetch's token has
        /// been disposed. The addresses are still tried in turn.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public async Task AConnectionCanOutliveItsFetch()
        {
            using (var fetch = new Fetch(
                (A, Does.Silent), (B, Does.Answers)))
            {
                FetchRequest request;
                using (var source = new CancellationTokenSource())
                {
                    request = fetch.Request(source.Token);
                }
                using (await fetch.Connector.ConnectAsync(
                    "directory.example", 443, CancellationToken.None, request))
                {
                }
                fetch.AssertTried(A + " at 0", B + " at 6");
            }
        }
#endif

        /// <summary>
        /// Each request the element makes carries the limit of its fetch:
        /// for a key directory, a registry, an agent card and the
        /// reachability check.
        /// </summary>
        [TestMethod]
        [Timeout(TestLimit)]
        public void EveryRequestCarriesItsLimit()
        {
            const string registry = "https://registry.example/list";
            const string card = "https://card.example/card";
            const string check = "https://check.example/keys";
            var timeout = TimeSpan.FromMinutes(30);
            var handler = new LimitHandler();
            handler.Served[registry] = new[] { "text/plain", card };
            handler.Served[card] = new[]
            {
                "application/json",
                "{\"client_id\":\"" + card + "\"}",
            };
            handler.Served[RuleRequest.DirectoryUrl] = new[]
            {
                Constants.DIRECTORY_MEDIA_TYPE,
                "{\"keys\":[" + RequestSigner.PublicPart(
                    Fixtures.Ed25519Key()) + "]}",
            };
            using (var client = new HttpClient(handler, false))
            using (var pipeline = new PipelineBuilder(
                NullLoggerFactory.Instance)
                .AddFlowElement(new AgentSignatureElementBuilder(
                    NullLoggerFactory.Instance)
                    .SetHttpClient(client)
                    .SetClock(() => RuleRequest.Now)
                    .SetRegistry(registry)
                    .SetReachabilityCheckUrl(check)
                    .SetFetchTimeout(timeout)
                    .SetWaitBudget(TimeSpan.FromSeconds(30))
                    .Build())
                .Build())
            using (var data = pipeline.CreateFlowData())
            {
                foreach (var entry in RuleRequest.Evidence(new SigningOptions
                {
                    SignatureAgent = RuleRequest.AgentOrigin,
                    Created = RuleRequest.Now,
                    Expires = RuleRequest.Now.AddMinutes(5),
                }))
                {
                    data.AddEvidence(entry.Key, entry.Value);
                }
                data.Process();
                var expected = new[]
                {
                    registry, card, check, RuleRequest.DirectoryUrl,
                };
                SpinWait.SpinUntil(
                    () => expected.All(handler.Left.ContainsKey),
                    TimeSpan.FromSeconds(30));
                foreach (var url in expected)
                {
                    Assert.IsTrue(
                        handler.Left.TryGetValue(url, out var left),
                        "No request was made for " + url);
                    Assert.IsTrue(
                        left.HasValue &&
                            left.Value > TimeSpan.Zero &&
                            left.Value <= timeout,
                        "The time left for " + url + " was " + left);
                }
            }
        }

        /// <summary>
        /// A client whose name resolves to the addresses given, and the
        /// fetches made with it.
        /// </summary>
        private sealed class Fetch : IDisposable
        {
            private readonly (string Address, Does Does)[] _addresses;
            private readonly HttpClient _client;
            private readonly Lines _lines = new Lines();
            private readonly TaskCompletionSource<bool> _connected =
                new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously);

            public Fetch(params (string Address, Does Does)[] addresses)
            {
                _addresses = addresses;
                Connector = new CheckedConnector(
                    ResolveAsync, ConnectAsync, Clock.StartShare);
                _client = Client(Connector);
            }

            /// <summary>
            /// The element's own client, which here takes any certificate.
            /// </summary>
            private static HttpClient Client(CheckedConnector connector)
            {
#if NETCOREAPP && !STANDARD_TESTS
                var handler = (SocketsHttpHandler)connector.CreateHandler();
                handler.SslOptions.RemoteCertificateValidationCallback =
                    (sender, certificate, chain, errors) => true;
                return new HttpClient(handler);
#else
                return new HttpClient(new CheckedHttpHandler(
                    connector, (sender, certificate, chain, errors) => true));
#endif
            }

            /// <summary>Ends once an address has taken a connection.</summary>
            public Task Connected => _connected.Task;

            public ManualClock Clock { get; } = new ManualClock();

            public CheckedConnector Connector { get; }

            /// <summary>How long resolving the name takes.</summary>
            public TimeSpan Resolving { get; set; }

            /// <summary>
            /// What happens as a silent address is connected to.
            /// </summary>
            public Action<CancellationToken> OnConnect { get; set; }

            /// <summary>What ends the fetch that is running.</summary>
            public CancellationTokenSource Source { get; private set; }

            /// <summary>The connections taken.</summary>
            public ConcurrentQueue<TlsStream> Streams { get; } =
                new ConcurrentQueue<TlsStream>();

            /// <summary>The token of each connect.</summary>
            public ConcurrentQueue<CancellationToken> Tokens { get; } =
                new ConcurrentQueue<CancellationToken>();

            private ConcurrentQueue<string> Tried { get; } =
                new ConcurrentQueue<string>();

            public FetchRequest Request(CancellationToken token) =>
                new FetchRequest(Url, new FetchLimit(
                    token, FetchTimeout, Clock.Timestamp));

            public Task<DirectoryEntry> RunAsync() => RunAsync(FetchTimeout);

            public async Task<DirectoryEntry> RunAsync(TimeSpan timeout)
            {
                using (Source = new CancellationTokenSource())
                {
                    if (timeout != Timeout.InfiniteTimeSpan)
                    {
                        Clock.CancelAfter(Source, timeout);
                    }
                    return await Fetcher().FetchAsync(
                        Url,
                        Constants.AGENT_TYPE_JWKS_URI,
                        new FetchLimit(
                            Source.Token, timeout, Clock.Timestamp));
                }
            }

            public DirectoryFetcher Fetcher() => new DirectoryFetcher(
                _client,
                _lines,
                Constants.DEFAULT_MAX_RESPONSE_BYTES,
                Clock.Timestamp);

            /// <summary>
            /// Check which addresses were tried, and at which second of the
            /// clock.
            /// </summary>
            public void AssertTried(params string[] expected) =>
                Assert.AreEqual(
                    string.Join(", ", expected), string.Join(", ", Tried));

            /// <summary>
            /// Check that the fetch ended at its timeout, as one that takes
            /// too long does.
            /// </summary>
            public void AssertTimedOut(DirectoryEntry entry)
            {
                var reason = new TaskCanceledException().Message;
                Assert.IsFalse(entry.Success);
                Assert.AreEqual(reason, entry.FailureReason);
                Assert.AreEqual(FetchTimeout, Clock.Now);
                Assert.AreEqual(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        Messages.LogDirectoryFetchFailed,
                        Url,
                        reason),
                    _lines.Warnings.Single());
            }

            /// <summary>
            /// Check that one line gives the number of addresses, or that
            /// there is no such line where the number is zero.
            /// </summary>
            public void AssertLeftOut(int count, string shown = Url)
            {
                var expected = count == 0
                    ? new string[0]
                    : new[]
                    {
                        string.Format(
                            CultureInfo.InvariantCulture,
                            Messages.LogAddressesLeftOut,
                            shown,
                            count,
                            CheckedConnector.MAXIMUM_ADDRESSES),
                    };
                CollectionAssert.AreEqual(expected, _lines.Debugs);
            }

            private Task<IPAddress[]> ResolveAsync(
                string host,
                CancellationToken token)
            {
                Clock.Advance(Resolving);
                return Task.FromResult(_addresses
                    .Select(a => IPAddress.Parse(a.Address)).ToArray());
            }

            private async Task<Stream> ConnectAsync(
                IPEndPoint endPoint,
                CancellationToken token)
            {
                var address = endPoint.Address.ToString();
                Tried.Enqueue(address + " at " +
                    Clock.Now.TotalSeconds.ToString(
                        CultureInfo.InvariantCulture));
                Tokens.Enqueue(token);
                var does = _addresses.Single(a => a.Address == address).Does;
                if (does == Does.Refuses)
                {
                    throw new SocketException(
                        (int)SocketError.ConnectionRefused);
                }
                if (does == Does.Silent)
                {
                    OnConnect?.Invoke(token);
                    Clock.RunUntil(() => token.IsCancellationRequested);
                    await Task.Delay(Timeout.Infinite, token);
                }
#if NETCOREAPP
                if (does == Does.AnswersWithAnError)
                {
                    return await ErrorServer.ConnectAsync();
                }
#endif
                if (does == Does.AnswersAsATimerFires)
                {
                    Clock.RunToNextTimer();
                }
                var stream = new TlsStream(does, Clock);
                Streams.Enqueue(stream);
                _connected.TrySetResult(true);
                return stream;
            }

            public void Dispose() => _client.Dispose();
        }

        /// <summary>
        /// A clock that stands still until a test, or something that waits,
        /// moves it to the next timer.
        /// </summary>
        private sealed class ManualClock
        {
            private readonly object _lock = new object();
            private readonly List<(TimeSpan At, CancellationTokenSource Source)>
                _timers = new List<(TimeSpan, CancellationTokenSource)>();
            private TimeSpan _now;

            /// <summary>The length of each share.</summary>
            public ConcurrentQueue<TimeSpan> Shares { get; } =
                new ConcurrentQueue<TimeSpan>();

            public TimeSpan Now
            {
                get
                {
                    lock (_lock)
                    {
                        return _now;
                    }
                }
            }

            public long Timestamp() =>
                (long)(Now.TotalSeconds * Stopwatch.Frequency);

            public void Advance(TimeSpan by)
            {
                lock (_lock)
                {
                    _now += by;
                }
            }

            public void StartShare(
                CancellationTokenSource source,
                TimeSpan time)
            {
                Shares.Enqueue(time);
                CancelAfter(source, time);
            }

            public void CancelAfter(
                CancellationTokenSource source,
                TimeSpan time)
            {
                lock (_lock)
                {
                    _timers.Add((_now + time, source));
                }
            }

            /// <summary>
            /// Move to the next timer and cancel its source.
            /// </summary>
            /// <returns>False where there is no timer.</returns>
            public bool RunToNextTimer()
            {
                CancellationTokenSource source;
                lock (_lock)
                {
                    _timers.RemoveAll(t => IsDisposed(t.Source));
                    if (_timers.Count == 0)
                    {
                        return false;
                    }
                    var next = _timers.OrderBy(t => t.At).First();
                    _timers.Remove(next);
                    _now = next.At > _now ? next.At : _now;
                    source = next.Source;
                }
                source.Cancel();
                return true;
            }

            /// <summary>
            /// Move from timer to timer until the condition holds or there
            /// is no timer left.
            /// </summary>
            public void RunUntil(Func<bool> condition)
            {
                while (condition() == false && RunToNextTimer())
                {
                }
            }

            private static bool IsDisposed(CancellationTokenSource source)
            {
                try
                {
                    _ = source.Token;
                    return false;
                }
                catch (ObjectDisposedException)
                {
                    return true;
                }
            }
        }

        /// <summary>
        /// The connection of an address that takes one. At the first read it
        /// does what the address does, which is to end where nothing else is
        /// said. A silent one lets the clock run until it is closed.
        /// </summary>
        private sealed class TlsStream : Stream
        {
            private readonly Does _does;
            private readonly ManualClock _clock;
            private readonly TaskCompletionSource<int> _closed =
                new TaskCompletionSource<int>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
            private int _written;

            public TlsStream(Does does, ManualClock clock)
            {
                _does = does;
                _clock = clock;
            }

            public int Written => Volatile.Read(ref _written);

            public bool Closed => _closed.Task.IsCompleted;

            public Task WhenClosed => _closed.Task;

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override void Flush()
            {
            }

            public override int Read(byte[] buffer, int offset, int count) =>
                ReadAsync(buffer, offset, count, CancellationToken.None)
                    .GetAwaiter().GetResult();

            public override Task<int> ReadAsync(
                byte[] buffer, int offset, int count, CancellationToken token)
            {
                if (_does == Does.SilentInTls)
                {
                    _clock.RunUntil(() => Closed);
                    return _closed.Task;
                }
                if (_does == Does.Resets)
                {
                    throw new IOException(
                        "The connection was reset.",
                        new SocketException((int)SocketError.ConnectionReset));
                }
                if (_does == Does.AnswersWithoutTls)
                {
                    var text = Encoding.ASCII.GetBytes("HTTP/1.1 400 ");
                    var length = Math.Min(count, text.Length);
                    Array.Copy(text, 0, buffer, offset, length);
                    return Task.FromResult(length);
                }
                return Task.FromResult(0);
            }

            public override void Write(byte[] buffer, int offset, int count) =>
                Interlocked.Add(ref _written, count);

            public override long Seek(long offset, SeekOrigin origin) =>
                throw new NotSupportedException();

            public override void SetLength(long value) =>
                throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                _closed.TrySetResult(0);
                base.Dispose(disposing);
            }
        }

#if NETCOREAPP
        /// <summary>
        /// Answers one request over TLS with the status 503.
        /// </summary>
        private static class ErrorServer
        {
            /// <summary>Connect to a new server.</summary>
            public static async Task<Stream> ConnectAsync()
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                try
                {
                    var client = new TcpClient();
                    var accepted = listener.AcceptTcpClientAsync();
                    await client.ConnectAsync(
                        IPAddress.Loopback,
                        ((IPEndPoint)listener.LocalEndpoint).Port);
                    var server = await accepted;
                    _ = Task.Run(() => ServeAsync(server));
                    return client.GetStream();
                }
                finally
                {
                    listener.Stop();
                }
            }

            private static async Task ServeAsync(TcpClient client)
            {
                using (client)
                using (var certificate = Certificate())
                using (var tls = new SslStream(client.GetStream(), false))
                {
                    await tls.AuthenticateAsServerAsync(
                        certificate, false, SslProtocols.Tls12, false);
                    var head = new StringBuilder();
                    var one = new byte[1];
                    while (head.ToString().EndsWith(
                        "\r\n\r\n", StringComparison.Ordinal) == false &&
                        await tls.ReadAsync(one, 0, 1) > 0)
                    {
                        head.Append((char)one[0]);
                    }
                    var answer = Encoding.ASCII.GetBytes(
                        "HTTP/1.1 503 Service Unavailable\r\n" +
                        "Content-Length: 0\r\nConnection: close\r\n\r\n");
                    await tls.WriteAsync(answer, 0, answer.Length);
                }
            }

            private static X509Certificate2 Certificate()
            {
                using (var key = RSA.Create(2048))
                {
                    var request = new CertificateRequest(
                        "CN=directory.example",
                        key,
                        HashAlgorithmName.SHA256,
                        RSASignaturePadding.Pkcs1);
                    using (var made = request.CreateSelfSigned(
                        DateTimeOffset.UtcNow.AddDays(-1),
                        DateTimeOffset.UtcNow.AddDays(1)))
                    {
                        return X509CertificateLoader.LoadPkcs12(
                            made.Export(X509ContentType.Pfx), null);
                    }
                }
            }
        }
#endif

        /// <summary>
        /// Serves a table of addresses, and keeps the time left of the fetch
        /// each request is part of.
        /// </summary>
        private sealed class LimitHandler : HttpMessageHandler
        {
            /// <summary>The media type and the body, by address.</summary>
            public IDictionary<string, string[]> Served { get; } =
                new Dictionary<string, string[]>(StringComparer.Ordinal);

            public ConcurrentDictionary<string, TimeSpan?> Left { get; } =
                new ConcurrentDictionary<string, TimeSpan?>(
                    StringComparer.Ordinal);

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                var url = request.RequestUri.AbsoluteUri;
                Left[url] = (request as FetchRequest)?.Limit?.Left;
                var found = Served.TryGetValue(url, out var served);
                var response = new HttpResponseMessage(
                    found ? HttpStatusCode.OK : HttpStatusCode.NotFound)
                {
                    RequestMessage = request,
                    Content = new ByteArrayContent(
                        Encoding.UTF8.GetBytes(found ? served[1] : "")),
                };
                if (found)
                {
                    response.Content.Headers.ContentType =
                        new MediaTypeHeaderValue(served[0]);
                }
                return Task.FromResult(response);
            }
        }

        /// <summary>Keeps the warnings and the debug lines.</summary>
        private sealed class Lines : ILogger
        {
            private readonly ConcurrentQueue<string> _warnings =
                new ConcurrentQueue<string>();

            private readonly ConcurrentQueue<string> _debugs =
                new ConcurrentQueue<string>();

            public string[] Warnings => _warnings.ToArray();

            public string[] Debugs => _debugs.ToArray();

            public IDisposable BeginScope<TState>(TState state) => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception exception,
                Func<TState, Exception, string> formatter)
            {
                if (logLevel == LogLevel.Warning)
                {
                    _warnings.Enqueue(formatter(state, exception));
                }
                if (logLevel == LogLevel.Debug)
                {
                    _debugs.Enqueue(formatter(state, exception));
                }
            }
        }
    }
}
