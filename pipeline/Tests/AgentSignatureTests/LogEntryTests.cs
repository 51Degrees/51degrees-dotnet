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
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// A log entry about an address or a key id of a request leaves out
    /// the License Key, the sealed Human Confidence result, and the
    /// transaction. The address fetched and the key id looked up are as the
    /// request sent them.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md">Specification</see>
    /// </summary>
    [TestClass]
    public class LogEntryTests
    {
        private const string Key = "SECRETaKEY9";
        private const string Sealed = "SEALEDresult77";
        private const string Origin = "https://agent.example/";
        private const string Hidden = "(hidden)/(hidden)/(hidden)";
        private const string ShownUrl = "'" + Origin + Hidden + "'";

        /// <summary>
        /// Keeps the text of each entry with its level.
        /// </summary>
        private sealed class Loggers : ILoggerFactory, ILogger
        {
            private readonly List<string> _entries = new List<string>();

            public List<string> About(string text)
            {
                lock (_entries)
                {
                    return _entries.Where(e => e.Contains(text)).ToList();
                }
            }

            public void AddProvider(ILoggerProvider provider) { }
            public ILogger CreateLogger(string categoryName) => this;
            public void Dispose() { }
            public IDisposable BeginScope<TState>(TState state) => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel, EventId eventId, TState state,
                Exception exception, Func<TState, Exception, string> formatter)
            {
                lock (_entries)
                {
                    _entries.Add(
                        $"{logLevel} {formatter(state, exception)} {exception}");
                }
            }
        }

        /// <summary>
        /// Answers the calls of the Cloud Request Engine.
        /// </summary>
        private sealed class Cloud : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken token)
            {
                var path = request.RequestUri.AbsolutePath;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        path.EndsWith("evidencekeys") ? "[]" :
                        path.EndsWith("accessibleproperties")
                            ? "{\"Products\":{}}"
                            : "{\"device\":{\"ismobile\":true}}"),
                });
            }
        }

        /// <summary>
        /// An element that does nothing, to make a parallel group with.
        /// </summary>
        private sealed class Other
            : FlowElementBase<IElementData, IElementPropertyMetaData>
        {
            public Other() : base(null) { }
            public override string ElementDataKey => "other";
            public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
                new EvidenceKeyFilterWhitelist(new List<string>());
            public override IList<IElementPropertyMetaData> Properties
                { get; } = new List<IElementPropertyMetaData>();
            protected override void ProcessInternal(IFlowData data) { }
            protected override void ManagedResourcesCleanup() { }
            protected override void UnmanagedResourcesCleanup() { }
        }

        /// <summary>
        /// Where the Cloud Request Engine is, if not before or after the
        /// element on its own.
        /// </summary>
        public enum Group
        {
            None,
            Engine,
            Both,
        }

        /// <summary>
        /// A Pipeline with the element, and a Cloud Request Engine before or
        /// after it.
        /// </summary>
        private sealed class Harness : IDisposable
        {
            private readonly bool _withSealed;

            public Loggers Loggers { get; } = new Loggers();
            public FakeHttpHandler Handler { get; } = new FakeHttpHandler();
            public DateTimeOffset Now { get; set; } =
                DateTimeOffset.FromUnixTimeSeconds(1735689700);
            public HumanConfidencePage Page { get; }
            public string Transaction { get; }
            public string Values => $"{Sealed}/{Transaction}/{Key}";
            public string Url => Origin + Values;
            private IPipeline Pipeline { get; }

            public Harness(
                bool engineFirst,
                int waitBudget = 10000,
                bool withSealed = true,
                Group group = Group.None)
            {
                _withSealed = withSealed;
                var engine = new CloudRequestEngineBuilder(
                    Loggers, new HttpClient(new Cloud()))
                    .SetLicenseKey(Key)
                    .SetRequestedProperties(
                        new List<string> { "device.ismobile" })
                    .Build();
                Page = engine.IssueHumanConfidencePage();
                var script = Page.ScriptUrl("https://cloud.example", "key");
                Transaction = script.Substring(script.IndexOf('=') + 1);
                var element = new AgentSignatureElementBuilder(Loggers)
                    .SetHttpClient(new HttpClient(Handler))
                    .SetClock(() => Now)
                    .SetWaitBudget(TimeSpan.FromMilliseconds(waitBudget))
                    .SetAllowInlineDirectory(true)
                    .Build();
                var engines = group == Group.Engine
                    ? new IFlowElement[] { engine, new Other() }
                    : new IFlowElement[] { engine };
                var elements = new IFlowElement[] { element };
                var builder = new PipelineBuilder(Loggers);
                if (group == Group.Both)
                {
                    builder.AddFlowElementsParallel(engineFirst
                        ? engines.Concat(elements).ToArray()
                        : elements.Concat(engines).ToArray());
                }
                else
                {
                    builder
                        .AddFlowElementsParallel(
                            engineFirst ? engines : elements)
                        .AddFlowElementsParallel(
                            engineFirst ? elements : engines);
                }
                Pipeline = builder.Build();
            }

            /// <summary>
            /// Processes a signed request that names the address. A transaction
            /// in the request is a piece of the License Key.
            /// </summary>
            public void Process(
                string url, string type, string keyId = null,
                string withTransaction = null)
            {
                var signed = RequestSigner.Sign(new SigningOptions
                {
                    SignatureAgent = url,
                    SignatureAgentHeaderParameters = ";type=" + type,
                    SignatureAgentSignedParameters = ";type=" + type,
                    KeyId = keyId ?? Fixtures.Ed25519Thumbprint,
                    Algorithm = null,
                });
                using var data = Pipeline.CreateFlowData();
                data.AddEvidence("header.signature", signed.Signature);
                data.AddEvidence(
                    "header.signature-input", signed.SignatureInput);
                data.AddEvidence(
                    "header.signature-agent", signed.SignatureAgent);
                data.AddEvidence("header.host", "example.com");
                data.AddEvidence("header.protocol", "https");
                if (withTransaction != string.Empty)
                {
                    data.AddEvidence(
                        "query.transaction", withTransaction ?? "aKEY");
                }
                if (_withSealed)
                {
                    data.AddEvidence("query.humanconfidence", Sealed);
                    data.AddEvidence(
                        "query.humanconfidencepage", Page.Id);
                }
                data.Process();
            }

            /// <summary>
            /// The one entry that has the text, once it is written.
            /// </summary>
            public string Entry(string text, int count = 1)
            {
                Assert.IsTrue(
                    SpinWait.SpinUntil(
                        () => Loggers.About(text).Count >= count,
                        TimeSpan.FromSeconds(20)),
                    $"No entry about '{text}'.");
                var entries = Loggers.About(text);
                Assert.AreEqual(count, entries.Count);
                return entries.Last();
            }

            /// <summary>
            /// No entry of the element has any of the values.
            /// </summary>
            public void AssertNoValues()
            {
                foreach (var value in new[] { Key, Sealed, Transaction })
                {
                    foreach (var entry in Loggers.About("key directory at")
                        .Concat(Loggers.About("agent card at"))
                        .Concat(Loggers.About("shared secret")))
                    {
                        Assert.IsFalse(
                            entry.Contains(
                                value, StringComparison.OrdinalIgnoreCase),
                            entry);
                    }
                }
            }

            public void Dispose()
            {
                Handler.Release();
                Pipeline.Dispose();
            }
        }

        /// <summary>
        /// The entry about keys that cannot be fetched, from the transport and
        /// from the status, for each type of address.
        /// </summary>
        [TestMethod]
        [DataRow(true, false, "jwks_uri")]
        [DataRow(false, false, "jwks_uri")]
        [DataRow(true, true, "jwks_uri")]
        [DataRow(false, true, "jwks_uri")]
        [DataRow(true, false, "cimd")]
        [DataRow(false, false, "cimd")]
        [DataRow(true, true, "cimd")]
        [DataRow(false, true, "cimd")]
        public void FetchFailed(bool engineFirst, bool answers, string type)
        {
            using var harness = new Harness(engineFirst);
            if (answers)
            {
                harness.Handler.AddStatus(
                    harness.Url, HttpStatusCode.NotFound);
            }

            harness.Process(harness.Url, type);

            var reason = answers
                ? "the response status was 404"
                : "the request failed with HttpRequestException";
            if (type == "cimd")
            {
                StringAssert.Contains(
                    harness.Entry("agent card at"),
                    $"at {ShownUrl} could not be read because {reason}.");
                reason = "the agent card could not be read";
            }
            StringAssert.Contains(
                harness.Entry("key directory at"),
                $"at {ShownUrl} could not be read because {reason}.");
            harness.AssertNoValues();
            CollectionAssert.AreEqual(
                new[] { harness.Url },
                harness.Handler.RequestedUrls.ToArray());
        }

        /// <summary>
        /// The entry about an address a card names shows the address of the
        /// card, and the one in the card is fetched as the card gives it.
        /// </summary>
        [TestMethod]
        [DataRow(true, true)]
        [DataRow(false, true)]
        [DataRow(true, false)]
        [DataRow(false, false)]
        public void AddressInACard(bool engineFirst, bool answers)
        {
            using var harness = new Harness(engineFirst);
            var card = Origin + "card";
            if (answers)
            {
                harness.Handler.AddStatus(
                    harness.Url, HttpStatusCode.NotFound);
            }
            harness.Handler.Add(
                card,
                $"{{\"client_id\":\"{card}\",\"jwks_uri\":\"{harness.Url}\"}}",
                "application/json");

            harness.Process(card, "cimd");

            StringAssert.Contains(
                harness.Entry("key directory at"), $"at '{card}' could not");
            harness.AssertNoValues();
            CollectionAssert.AreEquivalent(
                new[] { card, harness.Url },
                harness.Handler.RequestedUrls.ToArray());
        }

        /// <summary>
        /// The entry about a media type says that it was not one for keys.
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void MediaType(bool engineFirst)
        {
            using var harness = new Harness(engineFirst);
            harness.Handler.Add(harness.Url, "{}", "text/" + Sealed);

            harness.Process(harness.Url, "jwks_uri");

            StringAssert.Contains(
                harness.Entry("key directory at"),
                $"at {ShownUrl} could not be read because the media type was " +
                "not one for keys.");
            harness.AssertNoValues();
        }

        /// <summary>
        /// The entry about key times in milliseconds.
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void MillisecondTimes(bool engineFirst)
        {
            using var harness = new Harness(engineFirst);
            harness.Handler.Add(
                harness.Url, KeysWithMilliseconds, "application/json");

            harness.Process(harness.Url, "jwks_uri");

            StringAssert.Contains(
                harness.Entry("key times in milliseconds"),
                $"at {ShownUrl} carried");
            harness.AssertNoValues();
        }

        private const string KeysWithMilliseconds =
            "{\"keys\":[{\"kty\":\"oct\",\"k\":\"AAAA\"," +
            "\"nbf\":1735689600000}]}";

        /// <summary>
        /// The entries about keys carried in the header itself.
        /// </summary>
        [TestMethod]
        [DataRow(true, true)]
        [DataRow(false, true)]
        [DataRow(true, false)]
        [DataRow(false, false)]
        public void Inline(bool engineFirst, bool readable)
        {
            using var harness = new Harness(engineFirst);
            var head = "data:application/" +
                "http-message-signatures-directory+json;x=";
            var body = readable
                ? Uri.EscapeDataString(KeysWithMilliseconds) : "none";

            harness.Process(
                head + harness.Values + "," + body, "directory");

            StringAssert.Contains(
                harness.Entry("key directory at"),
                $"at '{head}{Hidden},{body}' c");
            harness.AssertNoValues();
        }

        /// <summary>
        /// The entries about keys still being fetched, the first a warning
        /// and the next for debugging, and the entry about the failure that
        /// is written after the requests have ended.
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void Pending_ThenFailedAfterTheRequest(bool engineFirst)
        {
            using var harness = new Harness(engineFirst, 50);
            harness.Handler.Hold();
            const string pending = "had not been fetched";

            harness.Process(harness.Url, "jwks_uri");
            var first = harness.Entry(pending);
            // The first request took the transaction kept for the page.
            harness.Process(
                harness.Url,
                "jwks_uri",
                withTransaction: harness.Transaction);
            var second = harness.Entry(pending, 2);

            StringAssert.StartsWith(first, "Warning ");
            StringAssert.Contains(first, $"at {ShownUrl} had");
            StringAssert.StartsWith(second, "Debug ");
            StringAssert.Contains(second, $"at {ShownUrl} had");
            Assert.AreEqual(
                0, harness.Loggers.About("could not be read").Count);

            harness.Handler.Release();

            StringAssert.Contains(
                harness.Entry("could not be read"), $"at {ShownUrl} could");
            harness.AssertNoValues();
        }

        /// <summary>
        /// The entry about a shared secret, which gives the key id.
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void SharedSecretKeyId(bool engineFirst)
        {
            using var harness = new Harness(engineFirst);
            var url = Origin + "keys";
            harness.Handler.Add(
                url,
                "{\"keys\":[{\"kty\":\"oct\",\"k\":\"AAAA\",\"kid\":\"" +
                    harness.Values + "\"}]}",
                "application/json");

            harness.Process(url, "jwks_uri", harness.Values);

            StringAssert.Contains(
                harness.Entry("shared secret algorithm"),
                $"using key id '{Hidden}'.");
            harness.AssertNoValues();
        }

        /// <summary>
        /// A later fetch of the same address leaves out the values of the
        /// request that starts it.
        /// </summary>
        [TestMethod]
        public void LaterFetch_LeavesOutValuesOfItsRequest()
        {
            using var harness = new Harness(true, withSealed: false);
            const string value = "later-transaction";
            var url = Origin + value;
            harness.Process(url, "jwks_uri", withTransaction: "another");
            StringAssert.Contains(
                harness.Entry("key directory at"), $"'{url}'");

            harness.Now += TimeSpan.FromHours(2);
            harness.Process(url, "jwks_uri", withTransaction: value);

            StringAssert.Contains(
                harness.Entry("key directory at", 2),
                $"'{Origin}(hidden)'");
        }

        /// <summary>
        /// The transaction kept for the page is left out of the entry written
        /// after the request has ended, for a media type, an error of the
        /// client, an address in a card, and the address itself. That is so
        /// with the engine in a parallel group too, on its own or with the
        /// element.
        /// </summary>
        [TestMethod]
        [DataRow(true, "type", Group.None)]
        [DataRow(false, "type", Group.None)]
        [DataRow(true, "error", Group.None)]
        [DataRow(false, "error", Group.None)]
        [DataRow(true, "card", Group.None)]
        [DataRow(false, "card", Group.None)]
        [DataRow(true, "address", Group.None)]
        [DataRow(false, "address", Group.None)]
        [DataRow(true, "type", Group.Engine)]
        [DataRow(false, "type", Group.Engine)]
        [DataRow(true, "error", Group.Engine)]
        [DataRow(false, "error", Group.Engine)]
        [DataRow(true, "card", Group.Engine)]
        [DataRow(false, "card", Group.Engine)]
        [DataRow(true, "address", Group.Engine)]
        [DataRow(false, "address", Group.Engine)]
        [DataRow(true, "type", Group.Both)]
        [DataRow(false, "type", Group.Both)]
        [DataRow(true, "error", Group.Both)]
        [DataRow(false, "error", Group.Both)]
        [DataRow(true, "card", Group.Both)]
        [DataRow(false, "card", Group.Both)]
        [DataRow(true, "address", Group.Both)]
        [DataRow(false, "address", Group.Both)]
        public void TransactionKept_LeftOutAfterTheRequest(
            bool engineFirst, string where, Group group)
        {
            using var harness = new Harness(engineFirst, 50, group: group);
            var url = where == "address"
                ? Origin + harness.Transaction : Origin + "agent";
            var shown = where == "address" ? Origin + "(hidden)" : url;
            if (where == "type")
            {
                harness.Handler.Add(
                    url, "{}", "text/" + harness.Transaction);
            }
            else if (where == "card")
            {
                harness.Handler.Add(
                    url,
                    $"{{\"client_id\":\"{url}\"," +
                        $"\"jwks_uri\":\"{Origin}{harness.Transaction}\"}}",
                    "application/json");
                harness.Handler.AddStatus(
                    Origin + harness.Transaction, HttpStatusCode.NotFound);
            }
            else if (where == "error")
            {
                harness.Handler.Failure = new HttpRequestException(
                    "Refused " + harness.Transaction);
            }
            harness.Handler.Hold();

            harness.Process(
                url,
                where == "card" ? "cimd" : "jwks_uri",
                withTransaction: string.Empty);

            Assert.AreEqual(
                0, harness.Loggers.About("could not be read").Count);
            harness.Handler.Release();
            StringAssert.Contains(
                harness.Entry("could not be read"),
                $"at '{shown}' could");
            harness.AssertNoValues();
        }
    }
}
