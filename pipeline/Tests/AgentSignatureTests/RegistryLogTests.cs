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

using FiftyOne.Pipeline.AgentSignature.Data;
using FiftyOne.Pipeline.AgentSignature.FlowElement;
using FiftyOne.Pipeline.AgentSignature.Keys;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// What a read of a registry of agent cards writes to the log.
    /// </summary>
    [TestClass]
    public class RegistryLogTests
    {
        private const string Registry = "https://registry.example/agents'.txt";
        private const string Good = "https://card.example/good";
        private const string Missing = "https://card.example/missing";
        private const string Refused = "https://refused.example/card";
        private const string Slow = "https://card.example/slow";
        private const string Closing = "agent cards in the registry";
        private const string First = "https://registry.example/first";
        private const string Second = "https://registry.example/second";
        private const string Third = "https://registry.example/third";
        private const string Other = "https://card.example/other";
        private const string Broken = "https://card.example/broken";
        private const string NotSupported =
            "the request failed with NotSupportedException";
        private const string Canceled =
            "the request failed with TaskCanceledException";

        /// <summary>
        /// A read ends with one warning that counts the cards that could
        /// not be read. The registry has a line of each kind there can be:
        /// a comment, a blank line, and an address that may not be fetched
        /// by its text, which are no cards, then one at a name that resolves
        /// to a refused address, one whose fetch fails as its time runs out,
        /// and one that is read.
        /// </summary>
        [TestMethod]
        public void AReadEndsWithTheCountOfCardsNotRead()
        {
            var loggers = new WarningLoggerFactory();
            Run(
                loggers,
                "# agents\n\nhttps://10.0.0.1/card\n" + Refused + "\n" +
                    Slow + "\n" + Good + "\n",
                TimeSpan.FromSeconds(5));
            Assert.AreEqual(
                "2 of the 3 agent cards in the registry at " +
                @"'https://registry.example/agents\x27.txt' " +
                "could not be read.",
                loggers.Warnings.Single(line => line.Contains(Closing)));
            Assert.AreEqual(
                1, loggers.Warnings.Count(line => line.Contains(Slow)));
            Assert.AreEqual(2, loggers.Warnings.Count);
            Assert.AreEqual(
                1, loggers.Debugs.Count(line => line.Contains(Refused)));
        }

        /// <summary>
        /// The line for a registry that could not be read writes its address
        /// as the line that ends a read does.
        /// </summary>
        [TestMethod]
        public void TheAddressOfAFailedRegistryIsCleaned()
        {
            var loggers = new WarningLoggerFactory();
            var handler = new AnswerHandler();
            handler.Served.AddStatus(
                new Uri(Registry).AbsoluteUri, HttpStatusCode.NotFound);
            Run(loggers, handler, TimeSpan.FromSeconds(30), Registry);
            AssertWarnings(
                loggers,
                RegistryLine(
                    @"https://registry.example/agents\x27.txt",
                    "the response status was 404"));
        }

        /// <summary>
        /// Where an exception's message cannot be read, the warning gives
        /// its type, and the next registry or card is read.
        /// </summary>
        [TestMethod]
        public void AnExceptionWithoutAReadableMessageIsWarnedOf()
        {
            var loggers = new WarningLoggerFactory();
            var handler = new AnswerHandler();
            var reason = handler.Fail(
                new Uri(Registry).AbsoluteUri,
                HandlerFailure.ThrowsWithNoMessage);
            handler.Fail(Broken, HandlerFailure.ThrowsWithNoMessage);
            handler.Served.Add(
                Second, Broken + "\n" + Good + "\n", "text/plain");
            var data = Run(
                loggers,
                handler,
                TimeSpan.FromSeconds(30),
                Registry,
                Second);
            Assert.AreEqual("Example Bot", data.AgentSignatureName.Value);
            AssertWarnings(
                loggers,
                RegistryLine(
                    @"https://registry.example/agents\x27.txt", reason),
                CardLine(Broken, reason),
                CountLine(1, 2, Second));
        }

        /// <summary>
        /// A card that is not there counts, and the read goes on to the
        /// next.
        /// </summary>
        [TestMethod]
        public void ACardThatIsNotThereCounts()
        {
            var loggers = new WarningLoggerFactory();
            var data = Run(
                loggers,
                Missing + "\n" + Good + "\n",
                TimeSpan.FromSeconds(30));
            Assert.AreEqual("Example Bot", data.AgentSignatureName.Value);
            StringAssert.StartsWith(
                loggers.Warnings.Single(line => line.Contains(Closing)),
                "1 of the 2 ");
        }

        /// <summary>
        /// A read where every card was read, or that lists none, writes
        /// nothing.
        /// </summary>
        /// <param name="lines">The registry.</param>
        [TestMethod]
        [DataRow(Good)]
        [DataRow("# none\n\nhttps://10.0.0.1/card\n")]
        public void AReadWithNothingMissingWritesNothing(string lines)
        {
            var loggers = new WarningLoggerFactory();
            Run(loggers, lines, TimeSpan.FromSeconds(30));
            Assert.AreEqual(0, loggers.Warnings.Count);
        }

        /// <summary>
        /// One registry that fails, in a way no check of the network's own
        /// exceptions expects, costs only itself, and one such card costs
        /// only that card. The next is still read. The count of a registry
        /// comes after the lines of its cards.
        /// </summary>
        [TestMethod]
        public void OneRegistryThatFailsCostsOnlyItself()
        {
            var loggers = new WarningLoggerFactory();
            var handler = new AnswerHandler();
            handler.Fail(Second, HandlerFailure.Throws);
            handler.Fail(Broken, HandlerFailure.Throws);
            handler.Served.Add(
                First, Other + "\n" + Missing + "\n", "text/plain");
            handler.Served.Add(
                Third, Broken + "\n" + Good + "\n", "text/plain");
            handler.Served.Add(
                Other,
                Card(Other, "Other Bot", "https://other.example/keys"),
                Constants.JSON_MEDIA_TYPE);
            handler.Served.AddStatus(Missing, HttpStatusCode.NotFound);

            var data = Run(
                loggers,
                handler,
                TimeSpan.FromSeconds(60),
                First,
                Second,
                Third);

            Assert.AreEqual("Example Bot", data.AgentSignatureName.Value);
            AssertWarnings(
                loggers,
                CardLine(Missing, "the response status was 404"),
                CountLine(1, 2, First),
                RegistryLine(Second, NotSupported),
                CardLine(Broken, NotSupported),
                CountLine(1, 2, Third));
            AssertInOrder(
                loggers,
                CardLine(Missing, "the response status was 404"),
                CountLine(1, 2, First));
            AssertInOrder(
                loggers,
                CardLine(Broken, NotSupported),
                CountLine(1, 2, Third));
        }

        /// <summary>
        /// Where the first of two registries fails, however the client does
        /// so, the second is read, its card is found, and the one line names
        /// the first alone and says why.
        /// </summary>
        /// <param name="failure">How the client fails.</param>
        [TestMethod]
        [DataRow(HandlerFailure.Throws)]
        [DataRow(HandlerFailure.NoResponse)]
        [DataRow(HandlerFailure.NoTask)]
        [DataRow(HandlerFailure.ThrowsWithNoMessage)]
        public void TheSecondOfTwoRegistriesIsRead(HandlerFailure failure)
        {
            var loggers = new WarningLoggerFactory();
            var handler = new AnswerHandler();
            var reason = handler.Fail(First, failure);
            handler.Served.Add(Second, Good, "text/plain");

            var data = Run(
                loggers, handler, TimeSpan.FromSeconds(60), First, Second);

            AssertWarnings(loggers, RegistryLine(First, reason));
            Assert.AreEqual("Example Bot", data.AgentSignatureName.Value);
        }

        /// <summary>
        /// A card that settles after its limit is left out, although it can
        /// be read, and counts as one that could not be. It has the line of
        /// a fetch that did not finish.
        /// </summary>
        /// <param name="read">
        /// True where the whole card has been read before the limit, and the
        /// fetch ends after it.
        /// </param>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void ACardThatSettlesAfterTheLimitIsLeftOut(bool read)
        {
            var loggers = new WarningLoggerFactory();
            var handler = new AnswerHandler();
            var content = new SlowToCloseContent(
                Card(Good, "Example Bot", RuleRequest.DirectoryUrl), read);
            handler.Answers[Good] = () =>
            {
                if (read == false)
                {
                    // The element stops waiting at the limit, and writes the
                    // count of the registry.
                    SpinWait.SpinUntil(
                        () => Has(loggers, CountLine(1, 1, First)),
                        TimeSpan.FromSeconds(30));
                }
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = content,
                    });
            };
            handler.Served.Add(First, Good, "text/plain");

            // The late answer comes, and is left, while the element is open.
            var data = Run(
                loggers,
                handler,
                TimeSpan.FromSeconds(5),
                new[] { First },
                () => Assert.IsTrue(
                    content.Closed.Wait(TimeSpan.FromSeconds(30))));

            Assert.IsFalse(data.AgentSignatureName.HasValue);
            var count = CountLine(1, 1, First);
            AssertWarnings(loggers, read
                ? new[] { CardLine(Good, Canceled), count }
                : new[]
                {
                    CardLine(Good, Canceled),
                    "The read of the agent card registry at '" + First +
                        "' ended early because an earlier fetch was still " +
                        "running.",
                    count,
                });
            AssertInOrder(loggers, CardLine(Good, Canceled), count);
        }

        /// <summary>
        /// The count of a registry is written as soon as that registry has
        /// been read, whilst the next is still being fetched.
        /// </summary>
        [TestMethod]
        public void TheCountIsWrittenStraightAfterItsRegistry()
        {
            var loggers = new WarningLoggerFactory();
            var written = false;
            var handler = new AnswerHandler();
            handler.Answers[Second] = () =>
            {
                written = SpinWait.SpinUntil(
                    () => Has(loggers, CountLine(1, 1, First)),
                    TimeSpan.FromSeconds(30));
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(Good),
                    });
            };
            handler.Served.Add(First, Missing, "text/plain");
            handler.Served.AddStatus(Missing, HttpStatusCode.NotFound);

            var data = Run(
                loggers, handler, TimeSpan.FromSeconds(60), First, Second);

            Assert.AreEqual("Example Bot", data.AgentSignatureName.Value);
            Assert.IsTrue(written);
        }

        /// <summary>
        /// Every line about a registry, or a card it lists, gives the address
        /// without its query and fragment, the text of an exception that
        /// names the address included. The whole address is asked for, and
        /// each of two cards that differ only there has its own warning.
        /// </summary>
        [TestMethod]
        public void ALineGivesAnAddressWithoutItsQueryAndFragment()
        {
            const string first = First + "?list=1#top";
            const string second = Second + "?list=2";
            const string third = Third + "?list=3";
            var loggers = new WarningLoggerFactory();
            var handler = new AnswerHandler();
            handler.Served.Add(
                first,
                Missing + "?part=1\n" + Missing + "?part=2\n" +
                    Broken + "?part=3\n" + Good + "\n",
                "text/plain");
            handler.Served.AddStatus(
                Missing + "?part=1", HttpStatusCode.NotFound);
            handler.Served.AddStatus(
                Missing + "?part=2", HttpStatusCode.NotFound);
            handler.Fail(Broken + "?part=3", HandlerFailure.Throws);
            handler.Fail(second, HandlerFailure.Throws);
            handler.Served.AddStatus(third, HttpStatusCode.NotFound);

            var data = Run(
                loggers,
                handler,
                TimeSpan.FromSeconds(60),
                first,
                second,
                third);

            Assert.AreEqual("Example Bot", data.AgentSignatureName.Value);
            const string notFound = "the response status was 404";
            AssertWarnings(
                loggers,
                CardLine(Missing, notFound),
                CardLine(Missing, notFound),
                CardLine(Broken, NotSupported),
                CountLine(3, 4, First),
                RegistryLine(Second, NotSupported),
                RegistryLine(Third, notFound));
        }

        private static string CountLine(int missing, int all, string url) =>
            missing + " of the " + all + " agent cards in the registry at '" +
            url + "' could not be read.";

        private static string CardLine(string url, string reason) =>
            "The agent card at '" + url + "' could not be read because " +
            reason + ". The signature status is unaffected.";

        private static string RegistryLine(string url, string reason) =>
            "The agent card registry at '" + url + "' could not be read " +
            "because " + reason + ". The signature status is unaffected.";

        private static string Card(string url, string name, string keys) =>
            "{\"client_id\":\"" + url + "\",\"client_name\":\"" + name +
            "\",\"jwks_uri\":\"" + keys + "\"}";

        private static bool Has(
            WarningLoggerFactory loggers,
            string warning)
        {
            lock (loggers.Warnings)
            {
                return loggers.Warnings.Contains(warning);
            }
        }

        private static void AssertInOrder(
            WarningLoggerFactory loggers,
            string first,
            string second)
        {
            lock (loggers.Warnings)
            {
                var warnings = loggers.Warnings.ToList();
                Assert.IsTrue(
                    warnings.IndexOf(first) < warnings.IndexOf(second));
            }
        }

        // The registries are read at the same time, so the order of the
        // lines of two is not known.
        private static void AssertWarnings(
            WarningLoggerFactory loggers,
            params string[] expected)
        {
            string[] Written()
            {
                lock (loggers.Warnings)
                {
                    return loggers.Warnings.ToArray();
                }
            }

            Assert.AreEqual(
                string.Join("\n", expected.OrderBy(
                    line => line, StringComparer.Ordinal)),
                string.Join("\n", Written().OrderBy(
                    line => line, StringComparer.Ordinal)));
        }

        /// <summary>
        /// Send a request to an element with one registry.
        /// </summary>
        /// <param name="loggers">What makes the loggers.</param>
        /// <param name="registry">The text of the registry.</param>
        /// <param name="fetchTimeout">The fetch timeout.</param>
        /// <param name="waitForLines">
        /// False where the logger holds the lines of the read.
        /// </param>
        /// <returns>What the request was given.</returns>
        internal static IAgentSignatureData Run(
            ILoggerFactory loggers,
            string registry,
            TimeSpan fetchTimeout,
            bool waitForLines = true)
        {
            var handler = new AnswerHandler();
            handler.Answers[Refused] =
                () => throw new RefusedAddressException("refused.example");
            handler.Served.Add(
                new Uri(Registry).AbsoluteUri, registry, "text/plain");
            return Run(
                loggers,
                handler,
                fetchTimeout,
                new[] { Registry },
                waitForLines: waitForLines);
        }

        private static IAgentSignatureData Run(
            ILoggerFactory loggers,
            AnswerHandler handler,
            TimeSpan fetchTimeout,
            params string[] registries) =>
            Run(loggers, handler, fetchTimeout, registries, null);

        private static IAgentSignatureData Run(
            ILoggerFactory loggers,
            AnswerHandler handler,
            TimeSpan fetchTimeout,
            string[] registries,
            Action whileOpen = null,
            bool waitForLines = true)
        {
            handler.Served.AddDirectory(
                RuleRequest.DirectoryUrl,
                RequestSigner.PublicPart(Fixtures.Ed25519Key()));
            handler.Served.Add(
                Good,
                Card(Good, "Example Bot", RuleRequest.DirectoryUrl),
                Constants.JSON_MEDIA_TYPE);
            handler.Served.Add(Slow, new FakeResponse
            {
                Delay = TimeSpan.FromMinutes(5),
            });
            using (var client = new HttpClient(handler, true))
            {
                var builder = new AgentSignatureElementBuilder(loggers)
                    .SetHttpClient(client)
                    .SetClock(() => RuleRequest.Now)
                    .SetFetchTimeout(fetchTimeout)
                    .SetWaitBudget(TimeSpan.FromSeconds(60));
                foreach (var registry in registries)
                {
                    builder.SetRegistry(registry);
                }
                return Send(builder.Build(), whileOpen, waitForLines);
            }
        }

        private static IAgentSignatureData Send(
            AgentSignatureElement element,
            Action whileOpen,
            bool waitForLines)
        {
            using (var pipeline = new PipelineBuilder(
                NullLoggerFactory.Instance)
                .AddFlowElement(element)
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
                var result = data.Get<IAgentSignatureData>();
                RuleRequest.AssertOutcome(
                    Constants.STATUS_VERIFIED,
                    Constants.REASON_VERIFIED,
                    result);
                // The request does not wait for the end of the reads, and a
                // line made after the element is disposed is no warning.
                whileOpen?.Invoke();
                var reads = element.Registries.Reads;
                Assert.IsTrue(reads.Wait(TimeSpan.FromSeconds(60)));
                Assert.IsTrue(waitForLines == false || Task.WaitAll(
                    reads.Result, TimeSpan.FromSeconds(60)));
                return result;
            }
        }

        /// <summary>
        /// Content that can be read at once, and where asked is not closed
        /// before the limit it was read under is reached.
        /// </summary>
        private sealed class SlowToCloseContent : HttpContent
        {
            private readonly byte[] _text;
            private readonly bool _slow;
            private readonly ManualResetEventSlim _limit =
                new ManualResetEventSlim();

            public SlowToCloseContent(string text, bool slow)
            {
                _text = Encoding.UTF8.GetBytes(text);
                _slow = slow;
            }

            public ManualResetEventSlim Closed { get; } =
                new ManualResetEventSlim();

            protected override Task<Stream> CreateContentReadStreamAsync() =>
                Task.FromResult<Stream>(new Watched(_text, _limit));

            protected override Task SerializeToStreamAsync(
                Stream stream,
                TransportContext context) =>
                throw new NotSupportedException();

            protected override bool TryComputeLength(out long length)
            {
                length = _text.Length;
                return true;
            }

            protected override void Dispose(bool disposing)
            {
                if (_slow)
                {
                    _limit.Wait(TimeSpan.FromSeconds(30));
                }
                Closed.Set();
                base.Dispose(disposing);
            }

            private sealed class Watched : MemoryStream
            {
                private readonly ManualResetEventSlim _limit;

                public Watched(byte[] text, ManualResetEventSlim limit)
                    : base(text)
                {
                    _limit = limit;
                }

                public override Task<int> ReadAsync(
                    byte[] buffer,
                    int offset,
                    int count,
                    CancellationToken cancellationToken)
                {
                    cancellationToken.Register(_limit.Set);
                    return Task.FromResult(Read(buffer, offset, count));
                }
            }
        }
    }
}
