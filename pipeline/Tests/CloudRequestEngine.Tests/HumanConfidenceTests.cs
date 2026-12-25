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

using FiftyOne.Pipeline.CloudRequestEngine.Data;
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines;
using FiftyOne.Pipeline.Engines.Configuration;
using FiftyOne.Pipeline.Engines.Data;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.CloudRequestEngine.Tests
{
    /// <summary>
    /// The Cloud Request Engine redeems a sealed Human Confidence result
    /// through its own JSON call, and the Derived Cloud Engine gives the
    /// two Properties. The cloud service is a recorded stand-in, so no
    /// test touches the network.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#required-tests">Specification</see>
    /// </summary>
    [TestClass]
    public class HumanConfidenceTests
    {
        private const string LicenseKey = "LICENSEkeyZXCV98765";
        private const string ResourceKey = "resource_key";
        private const string SealedResult = "SEALEDresultQWERTY123456";
        private const string Page = "1b4e28ba-2fa1-11d2-883f-0016d3cca427";
        private const string OtherPage = "6fa459ea-ee8a-3ca4-894e-db77e160355e";
        private const string UserAgent = "Mozilla/5.0 (X11; Linux x86_64)";

        // The messages for a sealed result that is not redeemed, written
        // out character for character as the specification's table gives
        // them, so the tests check the package's wording against it.
        // See https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#where-the-sealed-result-is-not-redeemed

        private const string NothingRedeemsMessage =
            "No value: nothing in the Pipeline redeems the sealed result. Add a Cloud Request Engine with a License Key valid for Human Confidence, as the package documentation shows.";

        private const string NoLicenseKeyMessage =
            "No value: the Cloud Request Engine has no License Key. Give it a License Key valid for Human Confidence.";

        private const string NoTransactionMessage =
            "No value: no transaction is kept for this page. Send the sealed result once, with its page id, to the server that served the page.";

        private const string NoRequestMessage =
            "No value: the Cloud Request Engine made no request, because it is in a recovery period. Try again later.";

        private const string RequestFailedMessage =
            "No value: the request to the remote server failed or timed out. Check the connection to the remote server and try again.";

        private const string NotCoveredMessage =
            "No value: the License Key does not cover HumanConfidence. Use a License Key valid for Human Confidence.";

        private const string NoHumanConfidenceMessage =
            "No value: the remote server returned no HumanConfidence. Check that the cloud endpoint supports Human Confidence.";

        private const string NotAValueMessage =
            "No value: the remote server returned a HumanConfidence this package does not know. Update the package.";

        private const string NotASourceMessage =
            "No value: the remote server returned a HumanConfidenceSource this package does not know. Update the package.";

        /// <summary>
        /// The answer to a call that asks the cloud service for Human
        /// Confidence, before the browser tests.
        /// </summary>
        private const string PassiveAnswer =
            "{\"device\":{\"ismobile\":false},\"derived\":{" +
            "\"humanconfidence\":\"Low\"," +
            "\"humanconfidencesource\":\"Passive\"}}";

        /// <summary>
        /// Records every request, with its body, and answers the data
        /// endpoint with <see cref="Answer"/>.
        /// </summary>
        private sealed class RecordingHandler : HttpMessageHandler
        {
            public List<(HttpRequestMessage Request, string Body)> Requests
            { get; } = new List<(HttpRequestMessage, string)>();

            public Func<HttpResponseMessage> Answer { get; set; } =
                () => Json(PassiveAnswer);

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                var body = request.Content == null
                    ? string.Empty
                    : await request.Content.ReadAsStringAsync(
                        cancellationToken);
                lock (Requests)
                {
                    Requests.Add((request, body));
                }
                switch (request.RequestUri.Segments.Last())
                {
                    case Constants.EVIDENCE_KEYS_FILENAME:
                        return Json("[\"query.user-agent\"," +
                            "\"header.user-agent\"," +
                            "\"query.transaction\"]");
                    case Constants.PROPERTIES_FILENAME:
                        return Json("{\"Products\":{" +
                            "\"device\":{\"DataTier\":\"CloudV4\"," +
                            "\"Properties\":[{\"Name\":\"IsMobile\"," +
                            "\"Type\":\"Boolean\",\"Category\":\"Device\"}]}," +
                            "\"derived\":{\"DataTier\":\"CloudV4\"," +
                            "\"Properties\":[{\"Name\":\"HumanConfidence\"," +
                            "\"Type\":\"String\",\"Category\":\"Bot Detection\"}," +
                            "{\"Name\":\"HumanConfidenceSource\"," +
                            "\"Type\":\"String\",\"Category\":\"Bot Detection\"}]}}}");
                    default:
                        return Answer();
                }
            }

            /// <summary>
            /// The bodies of the calls to the data endpoint, as fields.
            /// </summary>
            public List<Dictionary<string, string>> DataCalls()
            {
                lock (Requests)
                {
                    return Requests
                        .Where(r => r.Request.RequestUri.Segments.Last() ==
                            Constants.DATA_FILENAME)
                        .Select(r => Fields(r.Body))
                        .ToList();
                }
            }

            /// <summary>
            /// The raw bodies of the calls to the data endpoint.
            /// </summary>
            public List<string> DataBodies()
            {
                lock (Requests)
                {
                    return Requests
                        .Where(r => r.Request.RequestUri.Segments.Last() ==
                            Constants.DATA_FILENAME)
                        .Select(r => r.Body)
                        .ToList();
                }
            }
        }

        private sealed class RecordingLogger : ILogger
        {
            public List<string> Entries { get; } = new List<string>();

            public IDisposable BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception exception,
                Func<TState, Exception, string> formatter)
            {
                lock (Entries)
                {
                    Entries.Add(logLevel + " " + formatter(state, exception) +
                        " " + exception);
                }
            }
        }

        private sealed class RecordingLoggerFactory : ILoggerFactory
        {
            public RecordingLogger Logger { get; } = new RecordingLogger();
            public void AddProvider(ILoggerProvider provider) { }
            public ILogger CreateLogger(string categoryName) => Logger;
            public void Dispose() { }
        }

        private RecordingHandler _handler;
        private RecordingLoggerFactory _loggers;
        private readonly List<IDisposable> _disposables =
            new List<IDisposable>();

        [TestInitialize]
        public void Init()
        {
            Environment.SetEnvironmentVariable(
                Constants.CLOUD_ENDPOINT_ENV_VAR, null);
            _handler = new RecordingHandler();
            _loggers = new RecordingLoggerFactory();
        }

        [TestCleanup]
        public void Cleanup()
        {
            foreach (var disposable in _disposables)
            {
                disposable.Dispose();
            }
        }

        private static HttpResponseMessage Json(
            string body,
            HttpStatusCode status = HttpStatusCode.OK) =>
            new HttpResponseMessage(status)
            {
                Content = new StringContent(body),
            };

        private static Dictionary<string, string> Fields(string body)
        {
            return body.Split('&')
                .Where(p => p.Length > 0)
                .Select(p => p.Split('=', 2))
                .ToDictionary(
                    p => WebUtility.UrlDecode(p[0]),
                    p => WebUtility.UrlDecode(p[1]),
                    StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The stand-in's answer to a call whose sealed result redeemed,
        /// giving the Value and the source the sealed result carries.
        /// </summary>
        private static string RedeemAnswer(
            string value,
            string source = "Active") =>
            "{\"device\":{\"ismobile\":false},\"derived\":{" +
            "\"humanconfidence\":" + value + "," +
            "\"humanconfidencesource\":\"" + source + "\"}}";

        /// <summary>
        /// The stand-in's answer to a call whose sealed result did not
        /// redeem: HumanConfidence Medium, and HumanConfidenceSource null
        /// with the null reason the remote server gives for the
        /// redemption's status.
        /// </summary>
        private static string NotRedeemedAnswer(string reason) =>
            "{\"device\":{\"ismobile\":false},\"derived\":{" +
            "\"humanconfidence\":\"Medium\"," +
            "\"humanconfidencesource\":null," +
            "\"humanconfidencesourcenullreason\":" +
            "\"" + reason + "\"}}";

        private CloudRequestEngineBuilder NewEngineBuilder(
            string licenseKey = LicenseKey)
        {
            return new CloudRequestEngineBuilder(
                _loggers, new HttpClient(_handler))
                .SetResourceKey(ResourceKey)
                .SetLicenseKey(licenseKey);
        }

        /// <summary>
        /// A Pipeline of a Cloud Request Engine and a Derived Cloud
        /// Engine, with exceptions suppressed so a test can read the Flow
        /// Data after a failed request.
        /// </summary>
        private IPipeline NewPipeline(
            CloudRequestEngineBuilder engineBuilder = null,
            Action<DerivedCloudEngineBuilder> configureDerived = null,
            bool suppress = true)
        {
            var engine = (engineBuilder ?? NewEngineBuilder()).Build();
            var derivedBuilder = new DerivedCloudEngineBuilder(_loggers);
            configureDerived?.Invoke(derivedBuilder);
            var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(engine)
                .AddFlowElement(derivedBuilder.Build())
                .SetSuppressProcessExceptions(suppress)
                .Build();
            _disposables.Add(pipeline);
            return pipeline;
        }

        private static IFlowData Process(
            IPipeline pipeline,
            params (string Key, object Value)[] evidence)
        {
            var data = pipeline.CreateFlowData();
            data.AddEvidence("header.User-Agent", UserAgent);
            foreach (var (key, value) in evidence)
            {
                data.AddEvidence(key, value);
            }
            data.Process();
            return data;
        }

        /// <summary>
        /// The session id every page's calls carry. Two tabs can share one,
        /// where the second is given the first's cached client script, so
        /// the tests give every page the same one.
        /// </summary>
        private const string SharedSession = "2c5ea4c0-4067-11e9-8bad-9b1deb4d3b7d";

        /// <summary>
        /// The page id each page was issued, by the page's name in a test.
        /// </summary>
        private readonly Dictionary<string, string> _pageIds =
            new Dictionary<string, string>();

        /// <summary>
        /// The client script address each page was given, by the page's
        /// name in a test.
        /// </summary>
        private readonly Dictionary<string, string> _scriptUrls =
            new Dictionary<string, string>();

        /// <summary>
        /// The transaction a client script address carries, as the page
        /// sends it to the cloud service when it loads the script.
        /// </summary>
        private static string TransactionIn(string scriptUrl)
        {
            var query = new Uri(scriptUrl).Query.TrimStart('?');
            return Fields(query)["transaction"];
        }

        /// <summary>
        /// The pages whose sealed result has been sent back, so a later
        /// call from the page is from a page rendered again.
        /// </summary>
        private readonly HashSet<string> _sent = new HashSet<string>();

        /// <summary>
        /// Renders the page named, so the server issues it a page, as a
        /// server does before it writes the client script's address and
        /// the page id into the page.
        /// </summary>
        private string RenderPage(IPipeline pipeline, string page = Page)
        {
            var issued = pipeline
                .GetElement<FlowElements.CloudRequestEngine>()
                .IssueHumanConfidencePage();
            _pageIds[page] = issued.Id;
            _scriptUrls[page] = issued.ScriptUrl(
                Constants.CLOUD_URI_DEFAULT, ResourceKey);
            _sent.Remove(page);
            return _pageIds[page];
        }

        /// <summary>
        /// A request from the page named that carries its page id and no
        /// sealed result, rendering the page first where it has not been
        /// or its sealed result was sent back. The call it makes carries
        /// no transaction, because the page sends the transaction to the
        /// cloud service itself, in the client script's address. Returns
        /// that transaction.
        /// </summary>
        private string CallFromPage(
            IPipeline pipeline,
            string page = Page,
            string userAgent = UserAgent)
        {
            if (_pageIds.ContainsKey(page) == false || _sent.Contains(page))
            {
                RenderPage(pipeline, page);
            }
            var before = _handler.DataCalls().Count;
            using (var data = Process(pipeline,
                ("query.session-id", SharedSession), ("query.sequence", 2),
                ("query.humanconfidencepage", _pageIds[page]),
                ("header.User-Agent", userAgent)))
            {
                // Waits for a lazy loaded result.
                _ = Derived(data).HumanConfidenceSource;
            }
            var call = _handler.DataCalls().Skip(before).SingleOrDefault();
            Assert.IsFalse(call?.ContainsKey("transaction") ?? false,
                "A call that redeems nothing carries no transaction.");
            return TransactionIn(_scriptUrls[page]);
        }

        /// <summary>
        /// The page's request that sends the sealed result back, with the
        /// page id the page was issued, where it was issued one.
        /// </summary>
        private IFlowData Redeem(
            IPipeline pipeline,
            string page = Page,
            params (string Key, object Value)[] more)
        {
            var evidence = new List<(string, object)>
            {
                ("query.humanconfidence", SealedResult),
            };
            if (_pageIds.TryGetValue(page, out var pageId))
            {
                evidence.Add(("query.humanconfidencepage", pageId));
                _sent.Add(page);
            }
            return Process(pipeline, evidence.Concat(more).ToArray());
        }

        /// <summary>
        /// The call to the cloud service made no redemption: it carried
        /// neither the sealed result nor a transaction.
        /// </summary>
        private void AssertNoRedeemingCall()
        {
            var call = _handler.DataCalls().Last();
            Assert.IsFalse(call.ContainsKey("humanconfidence"),
                "The sealed result is not sent.");
            Assert.IsFalse(call.ContainsKey("transaction"),
                "No transaction is sent.");
        }

        private static IDerivedCloudData Derived(IFlowData data) =>
            data.Get<IDerivedCloudData>();

        /// <summary>
        /// HumanConfidence is Medium, HumanConfidenceSource has no value
        /// and gives the message, the derived Element Data holds the two
        /// Properties and nothing else, and no error comes from the
        /// Derived Cloud Engine.
        /// </summary>
        private static void AssertNotRedeemed(IFlowData data, string message)
        {
            var derived = Derived(data);
            Assert.AreEqual("Medium", derived.HumanConfidence.Value);
            Assert.IsFalse(derived.HumanConfidenceSource.HasValue,
                "HumanConfidenceSource has no value where nothing redeemed.");
            Assert.AreEqual(message, derived.HumanConfidenceSource.NoValueMessage);
            CollectionAssert.AreEquivalent(
                new[] { "humanconfidence", "humanconfidencesource" },
                derived.AsDictionary().Keys
                    .Select(k => k.ToLowerInvariant()).ToList(),
                "No status Property is added.");
            Assert.IsFalse(
                data.Errors?.Any(e => e.FlowElement is DerivedCloudEngine) ?? false,
                "A read of the two Properties adds no error of its own.");
        }

        /// <summary>
        /// A sealed result that redeems gives the Value in the response as
        /// HumanConfidence, with HumanConfidenceSource Passive or Active as
        /// the response gives it. The call is the engine's one call to the
        /// json endpoint, holding the sealed result exactly as it arrived,
        /// the transaction kept for the page and the License Key from the
        /// configuration.
        /// </summary>
        [TestMethod]
        [DataRow("High", "Active")]
        [DataRow("Medium", "Active")]
        [DataRow("Low", "Active")]
        [DataRow("High", "Passive")]
        [DataRow("Medium", "Passive")]
        [DataRow("Low", "Passive")]
        public void Redeemed_GivesTheValueAndTheSource(string value, string source)
        {
            var pipeline = NewPipeline();
            var transaction = CallFromPage(pipeline);
            var callsBefore = _handler.Requests.Count;
            _handler.Answer = () =>
                Json(RedeemAnswer("\"" + value + "\"", source));

            using (var data = Redeem(pipeline))
            {
                Assert.AreEqual(value, Derived(data).HumanConfidence.Value);
                Assert.AreEqual(source,
                    Derived(data).HumanConfidenceSource.Value);
                Assert.AreEqual(0, data.Errors?.Count ?? 0);
            }

            var requests = _handler.Requests.Skip(callsBefore).ToList();
            Assert.HasCount(1, requests,
                "Redemption makes no request of its own.");
            Assert.AreEqual(Constants.DATA_ENDPOINT_DEFAULT,
                requests[0].Request.RequestUri.ToString(),
                "Redemption uses the json endpoint and no other.");
            var call = Fields(requests[0].Body);
            Assert.AreEqual(SealedResult, call["humanconfidence"]);
            Assert.AreEqual(transaction, call["transaction"]);
            Assert.AreEqual(LicenseKey, call["license"]);
            Assert.AreEqual(ResourceKey, call["resource"]);
            Assert.IsFalse(call.ContainsKey("humanconfidencepage"),
                "The page id stays on this server.");
        }

        /// <summary>
        /// Where the remote server did not redeem the sealed result, the
        /// response gives HumanConfidence Medium and HumanConfidenceSource
        /// null, with the null reason the remote server gives for the
        /// status. The null reason reaches HumanConfidenceSource unchanged,
        /// HumanConfidence is Medium, and no status Property is added.
        /// </summary>
        [TestMethod]
        [DataRow("expired",
            "No value: the sealed result expired. Redeem it within 10 seconds of it being made.")]
        [DataRow("replayed",
            "No value: the sealed result was replayed. Each one redeems once, so get a new one from the page.")]
        [DataRow("unreadable",
            "No value: the sealed result was unreadable. Send it exactly as the page received it, with its transaction.")]
        [DataRow("unconfirmed",
            "No value: the redemption was unconfirmed. Try again.")]
        public void NotRedeemed_SourceNull_TheServersReasonUnchanged(
            string status,
            string reason)
        {
            var pipeline = NewPipeline();
            CallFromPage(pipeline);
            _handler.Answer = () => Json(NotRedeemedAnswer(reason));

            using var data = Redeem(pipeline);

            AssertNotRedeemed(data, reason);
            Assert.AreEqual(SealedResult,
                _handler.DataCalls().Last()["humanconfidence"],
                "The sealed result was sent to be redeemed.");
        }

        /// <summary>
        /// In a Pipeline with no Cloud Request Engine, a request that
        /// carries a sealed result gives HumanConfidence Medium and
        /// HumanConfidenceSource no value with the reason, with no error
        /// and no request. The Pipeline is built, not refused.
        /// </summary>
        [TestMethod]
        public void NotRedeemed_NoCloudRequestEngine()
        {
            using var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(new DerivedCloudEngineBuilder(_loggers).Build())
                .Build();

            using (var data = Process(pipeline,
                ("query.humanconfidence", SealedResult),
                ("query.humanconfidencepage", "0123456789abcdef0123456789abcdef")))
            {
                AssertNotRedeemed(data,
                    NothingRedeemsMessage);
                Assert.AreEqual(0, data.Errors?.Count ?? 0);
            }

            Assert.IsEmpty(_handler.Requests);
            CollectionAssert.AreEquivalent(
                new[] { "HumanConfidence", "HumanConfidenceSource" },
                pipeline.ElementAvailableProperties[
                    Constants.DERIVED_ELEMENT_DATA_KEY].Keys.ToList());
        }

        /// <summary>
        /// In a Pipeline with no Cloud Request Engine, a request that
        /// carries no sealed result gives neither Property a value, and a
        /// read of either gives the reason, with no error and no request.
        /// </summary>
        [TestMethod]
        public void NoCloudRequestEngine_NoSealedResult_NoValueAndTheReason()
        {
            using var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(new DerivedCloudEngineBuilder(_loggers).Build())
                .Build();

            using (var data = Process(pipeline))
            {
                var derived = Derived(data);
                foreach (var value in new[] {
                    derived.HumanConfidence, derived.HumanConfidenceSource })
                {
                    Assert.IsFalse(value.HasValue);
                    Assert.AreEqual(
                        DerivedCloudEngine.NO_REQUEST_ENGINE_MESSAGE,
                        value.NoValueMessage);
                }
                Assert.AreEqual(0, data.Errors?.Count ?? 0);
            }

            Assert.IsEmpty(_handler.Requests);
        }
        /// <summary>
        /// Where more than one case applies, the message is for the first
        /// of them in the specification's order: with no License Key and
        /// no transaction kept for the page, it is the License Key's.
        /// </summary>
        [TestMethod]
        public void NotRedeemed_NoLicenseKeyAndNoTransaction_FirstCaseWins()
        {
            var pipeline = NewPipeline(NewEngineBuilder(licenseKey: null));
            _handler.Answer = () => Json(RedeemAnswer("\"High\""));

            using var data = Redeem(pipeline, OtherPage);

            AssertNotRedeemed(data, NoLicenseKeyMessage);
        }

        /// <summary>
        /// Redemption needs the License Key, so an engine without one
        /// redeems nothing, even for a page it issued with a transaction
        /// kept, and even where the Evidence offers a License Key. Its
        /// call carries neither the sealed result nor a transaction.
        /// </summary>
        [TestMethod]
        public void NotRedeemed_NoLicenseKey()
        {
            var pipeline = NewPipeline(NewEngineBuilder(licenseKey: null));
            CallFromPage(pipeline);
            _handler.Answer = () => Json(RedeemAnswer("\"High\""));

            using var data = Redeem(pipeline, Page,
                ("query.license", "EVIDENCELICENSE1234"),
                ("header.licence", "EVIDENCELICENSE5678"),
                ("query.licensekeys", "EVIDENCELICENSE9012"));

            AssertNotRedeemed(data, NoLicenseKeyMessage);
            foreach (var call in _handler.DataCalls())
            {
                Assert.IsFalse(call.ContainsKey("license"),
                    "The License Key is never taken from Evidence.");
                Assert.IsFalse(call.ContainsKey("licence"));
                Assert.IsFalse(call.ContainsKey("transaction"));
                Assert.IsFalse(call.ContainsKey("humanconfidence"));
            }
        }

        /// <summary>
        /// The License Key in the call is the configured one, whatever the
        /// Evidence holds.
        /// </summary>
        [TestMethod]
        public void Redeemed_LicenseKeyNeverFromEvidence()
        {
            var pipeline = NewPipeline();
            CallFromPage(pipeline);
            _handler.Answer = () => Json(RedeemAnswer("\"High\""));

            using var data = Redeem(pipeline, Page,
                ("query.license", "EVIDENCELICENSE1234"),
                ("cookie.licence", "EVIDENCELICENSE5678"));

            Assert.AreEqual(LicenseKey,
                _handler.DataCalls().Last()["license"]);
            Assert.IsFalse(_handler.DataCalls().Last().ContainsKey("licence"));
        }

        /// <summary>
        /// A page id the engine did not issue, or one it has dropped, has
        /// no transaction kept for it, so nothing is redeemed and the
        /// sealed result is not sent.
        /// </summary>
        [TestMethod]
        public void NotRedeemed_UnknownPageId()
        {
            var pipeline = NewPipeline();
            CallFromPage(pipeline);
            _handler.Answer = () => Json(RedeemAnswer("\"High\""));

            using var data = Process(pipeline,
                ("query.humanconfidence", SealedResult),
                ("query.humanconfidencepage", "0123456789abcdef0123456789abcdef"));

            AssertNotRedeemed(data, NoTransactionMessage);
            AssertNoRedeemingCall();
        }

        /// <summary>
        /// A request with a sealed result but no page id names no page, so
        /// nothing is redeemed, whatever transaction or session id it
        /// holds.
        /// </summary>
        [TestMethod]
        public void NotRedeemed_NoPageId()
        {
            var pipeline = NewPipeline();
            var transaction = CallFromPage(pipeline);
            _handler.Answer = () => Json(RedeemAnswer("\"High\""));

            using var data = Process(pipeline,
                ("query.humanconfidence", SealedResult),
                ("query.session-id", Page),
                ("query.transaction", transaction));

            AssertNotRedeemed(data, NoTransactionMessage);
            AssertNoRedeemingCall();
        }

        /// <summary>
        /// A transaction is used once, so a second sealed result from the
        /// same page is not redeemed and is not sent.
        /// </summary>
        [TestMethod]
        public void NotRedeemed_TransactionUsedBefore()
        {
            var pipeline = NewPipeline();
            CallFromPage(pipeline);
            _handler.Answer = () => Json(RedeemAnswer("\"High\""));
            using (var first = Redeem(pipeline))
            {
                Assert.AreEqual("High", Derived(first).HumanConfidence.Value);
            }

            using var second = Redeem(pipeline);

            AssertNotRedeemed(second, NoTransactionMessage);
            AssertNoRedeemingCall();
        }

        /// <summary>
        /// Each page has its own transaction, so two pages open at once, as
        /// in two tabs, both redeem, each with its own transaction, though
        /// their client scripts carry the same session id, as they do where
        /// the second tab is given the first's cached script.
        /// </summary>
        [TestMethod]
        public void TwoPagesOpenAtOnce_BothRedeem()
        {
            var pipeline = NewPipeline();
            // Both tabs are open before either calls.
            RenderPage(pipeline, Page);
            RenderPage(pipeline, OtherPage);
            var first = CallFromPage(pipeline, Page);
            var second = CallFromPage(pipeline, OtherPage);
            Assert.AreNotEqual(first, second);
            _handler.Answer = () => Json(RedeemAnswer("\"High\""));

            using (var data = Redeem(pipeline, Page))
            {
                Assert.AreEqual("High", Derived(data).HumanConfidence.Value);
                Assert.AreEqual(first, _handler.DataCalls().Last()["transaction"]);
            }
            using (var data = Redeem(pipeline, OtherPage))
            {
                Assert.AreEqual("High", Derived(data).HumanConfidence.Value);
                Assert.AreEqual(second, _handler.DataCalls().Last()["transaction"]);
            }
            Assert.AreNotEqual(_pageIds[Page], _pageIds[OtherPage]);
        }

        /// <summary>
        /// In a recovery period the engine makes no request, so nothing is
        /// redeemed, and the page's transaction stays kept. The engine's
        /// error is recorded once, as on any other request.
        /// </summary>
        [TestMethod]
        public void NotRedeemed_RecoveryPeriod()
        {
            var pipeline = NewPipeline(NewEngineBuilder()
                .SetUseExponentialBackoff(false)
                .SetRecoverySeconds(30)
                .SetFailuresToEnterRecovery(1));
            CallFromPage(pipeline);
            _handler.Answer = () => Json("{\"errors\":[\"Fault\"]}",
                HttpStatusCode.InternalServerError);
            using (var failed = Process(pipeline))
            {
            }
            var calls = _handler.DataCalls().Count;
            _handler.Answer = () => Json(RedeemAnswer("\"High\""));

            using var data = Redeem(pipeline);

            AssertNotRedeemed(data, NoRequestMessage);
            Assert.HasCount(calls, _handler.DataCalls(),
                "No request is made in a recovery period.");
            Assert.AreEqual(1, pipeline.GetElement<FlowElements.CloudRequestEngine>()
                .KeptTransactions,
                "The page's transaction is kept for a later request.");
            Assert.AreEqual(1, data.Errors.Count(e =>
                e.FlowElement is FlowElements.CloudRequestEngine));
        }

        /// <summary>
        /// In a recovery period, a sealed result that could not have been
        /// redeemed anyway gives the first reason in the specification's
        /// order: with no License Key, the License Key's, and with no
        /// transaction kept for the page, the transaction's.
        /// </summary>
        [TestMethod]
        [DataRow(false, DisplayName = "No License Key")]
        [DataRow(true, DisplayName = "No transaction kept")]
        public void NotRedeemed_RecoveryPeriod_EarlierCaseFirst(bool licensed)
        {
            var pipeline = NewPipeline((licensed
                    ? NewEngineBuilder()
                    : NewEngineBuilder(licenseKey: null))
                .SetUseExponentialBackoff(false)
                .SetRecoverySeconds(30)
                .SetFailuresToEnterRecovery(1));
            CallFromPage(pipeline);
            _handler.Answer = () => Json("{\"errors\":[\"Fault\"]}",
                HttpStatusCode.InternalServerError);
            using (var failed = Process(pipeline))
            {
            }
            _handler.Answer = () => Json(RedeemAnswer("\"High\""));

            using var data = Redeem(pipeline, licensed ? OtherPage : Page);

            AssertNotRedeemed(data,
                licensed ? NoTransactionMessage : NoLicenseKeyMessage);
        }

        /// <summary>
        /// A request that fails, or does not complete in time, redeems
        /// nothing. The engine's error is recorded once.
        /// </summary>
        [TestMethod]
        [DataRow("status")]
        [DataRow("timeout")]
        [DataRow("transport")]
        [DataRow("not json")]
        public void NotRedeemed_RequestFailed(string failure)
        {
            var pipeline = NewPipeline();
            CallFromPage(pipeline);
            _handler.Answer = () =>
            {
                switch (failure)
                {
                    case "status":
                        return Json(RedeemAnswer("\"High\""),
                            HttpStatusCode.InternalServerError);
                    case "timeout":
                        // What HttpClient throws when its Timeout passes.
                        throw new TaskCanceledException(
                            "The request was canceled due to the " +
                            "configured HttpClient.Timeout.");
                    case "transport":
                        throw new HttpRequestException("Connection refused");
                    default:
                        return Json("High");
                }
            };

            using var data = Redeem(pipeline);

            AssertNotRedeemed(data, RequestFailedMessage);
            Assert.AreEqual(1, data.Errors.Count(e =>
                e.FlowElement is FlowElements.CloudRequestEngine));
        }

        /// <summary>
        /// With exceptions not suppressed, the engine's failure is thrown
        /// from Process as on any other request, and the two Properties
        /// still read Medium and no source, with the message, afterwards.
        /// </summary>
        [TestMethod]
        public void NotRedeemed_RequestFailed_ExceptionsNotSuppressed()
        {
            var pipeline = NewPipeline(suppress: false);
            CallFromPage(pipeline);
            _handler.Answer = () => Json("{\"errors\":[\"Fault\"]}",
                HttpStatusCode.InternalServerError);
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.humanconfidence", SealedResult);
            data.AddEvidence("query.humanconfidencepage", _pageIds[Page]);

            Assert.ThrowsExactly<AggregateException>(() => data.Process());

            AssertNotRedeemed(data, RequestFailedMessage);
        }

        /// <summary>
        /// With lazy loading, a failure met after processing has finished
        /// would reach the reader from the read. For the two Properties on
        /// a request that carries a sealed result, the read gives Medium
        /// and HumanConfidenceSource no value, with the message.
        /// </summary>
        [TestMethod]
        public void NotRedeemed_RequestFailed_LazyLoading()
        {
            var pipeline = NewPipeline(
                NewEngineBuilder().SetLazyLoading(
                    new LazyLoadingConfiguration(5000)),
                d => d.SetLazyLoading(new LazyLoadingConfiguration(5000)));
            CallFromPage(pipeline);
            _handler.Answer = () => throw new HttpRequestException("Refused");

            using var data = Redeem(pipeline);

            var derived = Derived(data);
            Assert.AreEqual("Medium", derived.HumanConfidence.Value);
            Assert.IsFalse(derived.HumanConfidenceSource.HasValue);
            Assert.AreEqual(RequestFailedMessage,
                derived.HumanConfidenceSource.NoValueMessage);
        }

        /// <summary>
        /// A response whose errors list says HumanConfidence is not
        /// covered by the credential redeems nothing. The engine treats a
        /// response with any errors list as a failed request, and records
        /// the error once. HumanConfidenceSource's message says which case
        /// applied.
        /// </summary>
        [TestMethod]
        public void NotRedeemed_ErrorsSayNotCovered()
        {
            var pipeline = NewPipeline();
            CallFromPage(pipeline);
            _handler.Answer = () => Json(
                "{\"errors\":[\"HumanConfidence is not covered by the " +
                "credential.\"],\"derived\":{\"humanconfidence\":\"High\"}}");

            using var data = Redeem(pipeline);

            AssertNotRedeemed(data, NotCoveredMessage);
            var error = data.Errors.Single(e =>
                e.FlowElement is FlowElements.CloudRequestEngine);
            StringAssert.Contains(error.ExceptionData.Message,
                "HumanConfidence is not covered");
        }

        /// <summary>
        /// A response with no derived member, no Value a sealed result
        /// redeems to, or no source a sealed result carries, redeems
        /// nothing, and HumanConfidenceSource's message says which case
        /// applied.
        /// </summary>
        [TestMethod]
        [DataRow("{\"device\":{\"ismobile\":false}}",
            NoHumanConfidenceMessage,
            DisplayName = "No derived member")]
        [DataRow("{\"derived\":{\"humanconfidencesource\":\"Active\"}}",
            NoHumanConfidenceMessage,
            DisplayName = "No humanconfidence")]
        [DataRow("{\"derived\":\"High\"}",
            NoHumanConfidenceMessage,
            DisplayName = "Derived not an object")]
        [DataRow("{\"derived\":{\"humanconfidence\":null," +
            "\"humanconfidencenullreason\":\"Not in the key\"," +
            "\"humanconfidencesource\":\"Active\"}}",
            NotAValueMessage,
            DisplayName = "Null")]
        [DataRow("{\"derived\":{\"humanconfidence\":\"Unknown\"," +
            "\"humanconfidencesource\":\"Active\"}}",
            NotAValueMessage,
            DisplayName = "Unknown")]
        [DataRow("{\"derived\":{\"humanconfidence\":\"high\"," +
            "\"humanconfidencesource\":\"Passive\"}}",
            NotAValueMessage,
            DisplayName = "Wrong case")]
        [DataRow("{\"derived\":{\"humanconfidence\":\"SEALEDagain\"," +
            "\"humanconfidencesource\":\"Active\"}}",
            NotAValueMessage,
            DisplayName = "Another sealed result")]
        [DataRow("{\"derived\":{\"humanconfidence\":3," +
            "\"humanconfidencesource\":\"Active\"}}",
            NotAValueMessage,
            DisplayName = "A number")]
        [DataRow("{\"derived\":{\"humanconfidence\":\"High\"}}",
            NotASourceMessage,
            DisplayName = "No source")]
        [DataRow("{\"derived\":{\"humanconfidence\":\"High\"," +
            "\"humanconfidencesource\":\"active\"}}",
            NotASourceMessage,
            DisplayName = "Source in the wrong case")]
        [DataRow("{\"derived\":{\"humanconfidence\":\"High\"," +
            "\"humanconfidencesource\":\"Unknown\"}}",
            NotASourceMessage,
            DisplayName = "Another source")]
        [DataRow("{\"derived\":{\"humanconfidence\":\"Low\"," +
            "\"humanconfidencesource\":null}}",
            NotASourceMessage,
            DisplayName = "Null source with no reason")]
        [DataRow("{\"derived\":{\"humanconfidencesource\":null}}",
            NoHumanConfidenceMessage,
            DisplayName = "Null source with no reason, no humanconfidence")]
        [DataRow("{\"derived\":{\"humanconfidence\":\"Unknown\"," +
            "\"humanconfidencesource\":\"Other\"}}",
            NotAValueMessage,
            DisplayName = "Neither a value nor a source")]
        public void NotRedeemed_ResponseHoldsNoValue(
            string answer,
            string message)
        {
            var pipeline = NewPipeline();
            CallFromPage(pipeline);
            _handler.Answer = () => Json(answer);

            using var data = Redeem(pipeline);

            AssertNotRedeemed(data, message);
        }

        /// <summary>
        /// The sealed result is redeemed once for a request. Every read
        /// gives the same Value and makes no further request.
        /// </summary>
        [TestMethod]
        public void TwoReads_MakeOneRequest()
        {
            var pipeline = NewPipeline();
            CallFromPage(pipeline);
            _handler.Answer = () => Json(RedeemAnswer("\"High\""));
            var before = _handler.Requests.Count;

            using var data = Redeem(pipeline);
            var first = Derived(data).HumanConfidence.Value;
            var second = data.Get<IDerivedCloudData>().HumanConfidence.Value;
            var byName = ((IAspectPropertyValue<string>)
                data.Get(Constants.DERIVED_ELEMENT_DATA_KEY)
                [Constants.HUMAN_CONFIDENCE]).Value;

            Assert.AreEqual("High", first);
            Assert.AreEqual(first, second);
            Assert.AreEqual(first, byName);
            Assert.HasCount(before + 1, _handler.Requests);
        }

        /// <summary>
        /// A request that carries a sealed result is neither served from
        /// the results cache, though an earlier request with the same
        /// cached Evidence is in it, nor stored in it.
        /// </summary>
        [TestMethod]
        public void Cache_RequestWithSealedResult_NeverStoredOrServed()
        {
            var pipeline = NewPipeline(NewEngineBuilder()
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true));
            CallFromPage(pipeline);
            using (var cached = Process(pipeline))
            {
            }
            using (var hit = Process(pipeline))
            {
                Assert.IsTrue(hit.GetFromElement(
                    pipeline.GetElement<FlowElements.CloudRequestEngine>())
                    .CacheHit, "The cache is in use.");
            }
            _handler.Answer = () => Json(RedeemAnswer("\"High\""));
            var before = _handler.DataCalls().Count;

            using (var first = Redeem(pipeline))
            {
                Assert.AreEqual("High", Derived(first).HumanConfidence.Value);
            }
            // Another user agent, so the page's call is not answered from
            // the cache.
            CallFromPage(pipeline, Page, "Another user agent");
            _handler.Answer = () => Json(RedeemAnswer("\"Low\""));
            using (var second = Redeem(pipeline))
            {
                Assert.AreEqual("Low", Derived(second).HumanConfidence.Value);
            }

            Assert.HasCount(before + 3, _handler.DataCalls(),
                "Each redemption, and the call from the page between them, " +
                "goes to the cloud service.");

            // A redemption's response is not stored either, so a later
            // request with the same cached Evidence and no sealed result
            // goes to the cloud service and gets its own answer.
            CallFromPage(pipeline, OtherPage, "A third user agent");
            _handler.Answer = () => Json(RedeemAnswer("\"High\""));
            using (var redeemed = Redeem(pipeline, OtherPage,
                ("header.User-Agent", "Redeeming agent")))
            {
                Assert.AreEqual("High", Derived(redeemed).HumanConfidence.Value);
            }
            _handler.Answer = () => Json(PassiveAnswer);
            using (var later = Process(pipeline,
                ("header.User-Agent", "Redeeming agent")))
            {
                Assert.IsFalse(later.GetFromElement(
                    pipeline.GetElement<FlowElements.CloudRequestEngine>())
                    .CacheHit, "The redemption's response was not stored.");
                Assert.AreEqual("Passive",
                    Derived(later).HumanConfidenceSource.Value);
            }
        }

        /// <summary>
        /// A results cache given to the Derived Cloud Engine is ignored with
        /// one warning, as for every cloud aspect engine, because the engine
        /// reads the response the Cloud Request Engine gives for the
        /// request. The warning says to cache in the Cloud Request Engine.
        /// </summary>
        [TestMethod]
        public void Cache_IgnoredByTheEnginesThatReadTheResponse()
        {
            using var derived = new DerivedCloudEngineBuilder(_loggers)
                .SetCacheSize(10)
                .Build();

            List<string> warnings;
            lock (_loggers.Logger.Entries)
            {
                warnings = _loggers.Logger.Entries
                    .Where(e => e.StartsWith("Warning ", StringComparison.Ordinal))
                    .ToList();
            }
            Assert.HasCount(1, warnings);
            Assert.Contains(nameof(DerivedCloudEngineBuilder), warnings[0]);
            Assert.Contains(nameof(CloudRequestEngineBuilder), warnings[0]);
        }

        /// <summary>
        /// A call that redeems nothing carries no transaction, though the
        /// request carries the page id of a page the engine issued and
        /// still keeps. The page sends its transaction to the cloud service
        /// itself, so the engine adds it to no other call.
        /// </summary>
        [TestMethod]
        public void Transaction_NeverAddedToACallThatRedeemsNothing()
        {
            var pipeline = NewPipeline();
            var engine = pipeline.GetElement<FlowElements.CloudRequestEngine>();
            var pageId = RenderPage(pipeline);

            using (var data = Process(pipeline,
                ("query.humanconfidencepage", pageId),
                ("query.session-id", SharedSession),
                ("query.sequence", 2)))
            {
            }

            var call = _handler.DataCalls().Single();
            Assert.IsFalse(call.ContainsKey("transaction"));
            Assert.IsFalse(call.ContainsKey("humanconfidencepage"));
            Assert.AreEqual(1, engine.KeptTransactions,
                "The page's transaction is still kept for its sealed result.");
        }
        /// <summary>
        /// Each page served is issued a page whose client script address
        /// carries a new transaction, kept by the engine, whatever its
        /// License Key. The address is the cloud service's own client
        /// script for the Resource Key, and the page offers no other way
        /// to read the transaction.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#the-transaction">Specification</see>
        /// </summary>
        [TestMethod]
        [DataRow(LicenseKey)]
        [DataRow(null)]
        public void Page_ScriptUrlCarriesANewTransaction(string licenseKey)
        {
            var pipeline = NewPipeline(NewEngineBuilder(licenseKey));
            var engine = pipeline.GetElement<FlowElements.CloudRequestEngine>();

            var first = engine.IssueHumanConfidencePage();
            var second = engine.IssueHumanConfidencePage();

            Assert.AreEqual(2, engine.KeptTransactions);
            var url = first.ScriptUrl("https://cloud.example.test/api/v4", "my key");
            StringAssert.StartsWith(url,
                "https://cloud.example.test/api/v4/my%20key.js?transaction=");
            var transaction = TransactionIn(url);
            Assert.AreEqual(32, transaction.Length);
            Assert.AreNotEqual(first.Id, transaction);
            Assert.AreNotEqual(transaction, TransactionIn(
                second.ScriptUrl(Constants.CLOUD_URI_DEFAULT, ResourceKey)));
            Assert.AreEqual(transaction, TransactionIn(
                first.ScriptUrl(Constants.CLOUD_URI_DEFAULT, ResourceKey)),
                "A page's address always carries its own transaction.");
            Assert.DoesNotContain(transaction, first.ToString());
            StringAssert.Contains(first.ToString(), first.Id);
        }
        /// <summary>
        /// Without a Derived Cloud Engine, the Pipeline's Evidence filter
        /// takes neither the page id nor the sealed result from a request.
        /// With one, it takes both.
        /// </summary>
        [TestMethod]
        public void EvidenceFilter_NeedsADerivedCloudEngine()
        {
            var engine = NewEngineBuilder()
                .SetRequestedProperties(new List<string>
                    { "Derived.HumanConfidence" })
                .Build();
            using var without = new PipelineBuilder(_loggers)
                .AddFlowElement(engine)
                .Build();

            Assert.IsFalse(without.EvidenceKeyFilter.Include(
                "query.humanconfidencepage"));
            Assert.IsFalse(without.EvidenceKeyFilter.Include(
                "query.humanconfidence"));

            var with = NewPipeline();
            Assert.IsTrue(with.EvidenceKeyFilter.Include(
                "query.humanconfidencepage"));
            Assert.IsTrue(with.EvidenceKeyFilter.Include(
                "query.humanconfidence"));
        }
        /// <summary>
        /// The number of pages kept, and how long, can be set on the
        /// builder, and the oldest page gives way when every place is
        /// taken.
        /// </summary>
        [TestMethod]
        public void Builder_SetsHowManyPagesAreKept()
        {
            var pipeline = NewPipeline(NewEngineBuilder()
                .SetHumanConfidencePageCapacity(2)
                .SetHumanConfidencePageLifetimeSeconds(60));
            var engine = pipeline.GetElement<FlowElements.CloudRequestEngine>();

            var first = engine.IssueHumanConfidencePage();
            engine.IssueHumanConfidencePage();
            engine.IssueHumanConfidencePage();

            Assert.AreEqual(2, engine.HumanConfidencePageCapacity);
            Assert.AreEqual(2, engine.KeptTransactions);
            using (var data = Process(pipeline,
                ("query.humanconfidence", SealedResult),
                ("query.humanconfidencepage", first.Id)))
            {
                AssertNotRedeemed(data, NoTransactionMessage);
            }
            AssertNoRedeemingCall();
            Assert.AreEqual(Constants.HUMAN_CONFIDENCE_PAGE_CAPACITY_DEFAULT,
                NewEngineBuilder().Build().HumanConfidencePageCapacity);
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(
                () => NewEngineBuilder().SetHumanConfidencePageCapacity(0));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(
                () => NewEngineBuilder().SetHumanConfidencePageLifetimeSeconds(0));
        }

        /// <summary>
        /// A warning about two pieces of Evidence with the same name names
        /// only keys whose whole name matches, so the page id, whose name
        /// merely ends the same way, is not written to the log.
        /// </summary>
        [TestMethod]
        public void ConflictWarning_MatchesWholeNames_AndHoldsNoPageId()
        {
            var pipeline = NewPipeline();
            var pageId = RenderPage(pipeline);

            using (var data = Process(pipeline,
                ("server.page", "fromserver"),
                ("header.page", "fromheader"),
                ("query.humanconfidencepage", pageId)))
            {
            }

            string warning;
            lock (_loggers.Logger.Entries)
            {
                warning = _loggers.Logger.Entries.Single(e =>
                    e.Contains("evidence conflicts"));
            }
            StringAssert.Contains(warning, "server.page=fromserver");
            Assert.DoesNotContain("humanconfidencepage", warning);
            Assert.DoesNotContain(pageId, warning);
        }

        /// <summary>
        /// A sealed result redeems only with a page id the engine issued
        /// and still keeps. A page id in another form, however long, or one
        /// it never issued, looks up nothing.
        /// </summary>
        [TestMethod]
        [DataRow("0123456789abcdef0123456789abcdef")]
        [DataRow("0123456789ABCDEF0123456789ABCDEF")]
        [DataRow("not a page id")]
        public void Transaction_NoneForAPageIdNotIssued(string pageId)
        {
            var pipeline = NewPipeline();
            var engine = pipeline.GetElement<FlowElements.CloudRequestEngine>();
            RenderPage(pipeline);

            foreach (var id in new[] { pageId, new string('x', 5000) })
            {
                using (var data = Process(pipeline,
                    ("query.humanconfidence", SealedResult),
                    ("query.humanconfidencepage", id)))
                {
                    AssertNotRedeemed(data, NoTransactionMessage);
                }
                AssertNoRedeemingCall();
            }
            Assert.AreEqual(1, engine.KeptTransactions);
        }
        /// <summary>
        /// Ordinary traffic in a web Pipeline, where the Sequence Element
        /// gives every request a session id, issues no page and keeps
        /// nothing. A request carrying a session id is never stored in or
        /// served from the results cache, so each one goes to the cloud
        /// service.
        /// </summary>
        [TestMethod]
        public void OrdinaryTraffic_WithASequenceElement_KeepsNothingAndIsNotCached()
        {
            var engine = NewEngineBuilder()
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true)
                .Build();
            using var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(new Engines.FiftyOne.FlowElements.SequenceElementBuilder(
                    _loggers).Build())
                .AddFlowElement(engine)
                .AddFlowElement(new DerivedCloudEngineBuilder(_loggers).Build())
                .Build();

            for (var i = 0; i < 5; i++)
            {
                using var data = Process(pipeline);
                Assert.IsTrue(data.TryGetEvidence(
                    "query.session-id", out object session) &&
                    session is string text && text.Length == 36,
                    "The Sequence Element gave the request a session id.");
                Assert.IsFalse(data.GetFromElement(engine).CacheHit,
                    "A request carrying a session id is not served from the cache.");
            }

            Assert.HasCount(5, _handler.DataCalls());
            Assert.IsTrue(_handler.DataCalls().All(c => !c.ContainsKey("transaction")));
            Assert.AreEqual(0, engine.KeptTransactions);
        }

        /// <summary>
        /// The call holds one transaction, being the one the engine kept,
        /// sent as transaction, where the Evidence also holds transactions
        /// and challenges under any prefix and in any letter case.
        /// </summary>
        [TestMethod]
        public void Transaction_OnlyTheKeptOne()
        {
            var pipeline = NewPipeline();
            var transaction = CallFromPage(pipeline);
            _handler.Answer = () => Json(RedeemAnswer("\"High\""));

            using var data = Redeem(pipeline, Page,
                ("query.transaction", "fromquery"),
                ("header.Transaction", "fromheader"),
                ("cookie.TRANSACTION", "fromcookie"),
                ("query.challenge", "challengequery"),
                ("server.Challenge", "challengeserver"));

            Assert.AreEqual("High", Derived(data).HumanConfidence.Value,
                "The call was made and redeemed.");
            var body = _handler.DataBodies().Last();
            var names = body.Split('&')
                .Select(p => WebUtility.UrlDecode(p.Split('=')[0]))
                .ToList();
            Assert.AreEqual(1, names.Count(n => n.Equals(
                "transaction", StringComparison.OrdinalIgnoreCase)));
            Assert.AreEqual(0, names.Count(n => n.Equals(
                "challenge", StringComparison.OrdinalIgnoreCase)));
            Assert.AreEqual(transaction,
                _handler.DataCalls().Last()["transaction"]);
            foreach (var other in new[] { "fromquery", "fromheader",
                "fromcookie", "challengequery", "challengeserver" })
            {
                Assert.DoesNotContain(other, body);
            }
        }

        /// <summary>
        /// Each page has a transaction of its own, and its sealed result
        /// redeems with that one and not one from the Evidence.
        /// </summary>
        [TestMethod]
        public void Transaction_OnePerPage()
        {
            var pipeline = NewPipeline();

            var first = CallFromPage(pipeline);
            var again = CallFromPage(pipeline);
            var other = CallFromPage(pipeline, OtherPage);
            _handler.Answer = () => Json(RedeemAnswer("\"High\""));
            using (var data = Redeem(pipeline, Page,
                ("query.transaction", "fromquery")))
            {
            }

            Assert.AreEqual(first, again);
            Assert.AreNotEqual(first, other);
            Assert.AreEqual(first, _handler.DataCalls().Last()["transaction"]);
            Assert.AreEqual(32, first.Length);
        }
        /// <summary>
        /// A request that carries a page id and no sealed result makes the
        /// same call as one without it, so the results cache serves it.
        /// </summary>
        [TestMethod]
        public void Cache_RequestWithAPageIdAlone_IsServed()
        {
            var pipeline = NewPipeline(NewEngineBuilder()
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true));
            var engine = pipeline.GetElement<FlowElements.CloudRequestEngine>();
            using (var cached = Process(pipeline))
            {
            }

            var pageId = RenderPage(pipeline);
            using (var data = Process(pipeline,
                ("query.humanconfidencepage", pageId)))
            {
                Assert.IsTrue(data.GetFromElement(engine).CacheHit);
            }

            Assert.HasCount(1, _handler.DataCalls());
            Assert.IsFalse(_handler.DataCalls().Single().ContainsKey("transaction"));
        }
        /// <summary>
        /// A call that redeems names HumanConfidence where the configured
        /// Requested Properties do not, and the name it adds is left out
        /// of the report of properties the cloud service did not return.
        /// </summary>
        [TestMethod]
        public void RequestedProperties_HumanConfidenceAddedForRedemption()
        {
            var pipeline = NewPipeline(NewEngineBuilder()
                .SetRequestedProperties(new List<string> { "device.ismobile" }));
            CallFromPage(pipeline);
            Assert.AreEqual("device.ismobile",
                _handler.DataCalls().Last()["values"]);
            _handler.Answer = () => Json(
                "{\"device\":{\"ismobile\":false}}");

            using var data = Redeem(pipeline);

            Assert.AreEqual("device.ismobile,derived.HumanConfidence," +
                "derived.HumanConfidenceSource",
                _handler.DataCalls().Last()["values"]);
            Assert.IsFalse(_loggers.Logger.Entries.Any(e =>
                e.Contains("derived.HumanConfidence",
                    StringComparison.OrdinalIgnoreCase)),
                "The added name is not reported as missing.");
        }

        /// <summary>
        /// A call that redeems names HumanConfidence and
        /// HumanConfidenceSource where no Requested Properties are
        /// configured, so it sends values with those names alone. A call that redeems nothing sends no values, and nothing
        /// is reported as not returned. A License Key alone with no
        /// Requested Properties is still refused when the engine is built.
        /// </summary>
        [TestMethod]
        public void RequestedProperties_HumanConfidenceAddedWhereNoneAreConfigured()
        {
            var pipeline = NewPipeline();
            CallFromPage(pipeline);
            Assert.IsFalse(_handler.DataCalls().Last().ContainsKey("values"));
            _handler.Answer = () => Json(RedeemAnswer("\"High\""));

            using (var data = Redeem(pipeline))
            {
                Assert.AreEqual("High", Derived(data).HumanConfidence.Value);
            }

            Assert.AreEqual(
                "derived.HumanConfidence,derived.HumanConfidenceSource",
                _handler.DataCalls().Last()["values"]);
            Assert.IsFalse(_loggers.Logger.Entries.Any(e =>
                e.Contains("derived.HumanConfidence",
                    StringComparison.OrdinalIgnoreCase)),
                "The added name is not reported as missing.");
            Assert.ThrowsExactly<Core.Exceptions.PipelineConfigurationException>(
                () => new CloudRequestEngineBuilder(
                    _loggers, new HttpClient(_handler))
                    .SetLicenseKey(LicenseKey)
                    .Build());
        }

        /// <summary>
        /// No log entry and no error message holds the sealed result, the
        /// License Key, or the transaction, in whole or in part, even where
        /// the cloud service repeats them in its answer.
        /// </summary>
        [TestMethod]
        [DataRow(HttpStatusCode.BadRequest, true)]
        [DataRow(HttpStatusCode.OK, false)]
        public void NoLogOrErrorHoldsTheSecrets(
            HttpStatusCode status,
            bool error)
        {
            var pipeline = NewPipeline(suppress: false);
            var transaction = CallFromPage(pipeline);
            var pageId = _pageIds[Page];
            var echo = $"{SealedResult} {transaction} {LicenseKey} {pageId} " +
                WebUtility.UrlEncode(SealedResult + "=" + transaction);
            _handler.Answer = () => Json(error
                ? $"{{\"errors\":[\"Refused {echo}\"]}}"
                : $"{{\"warnings\":[\"Seen {echo}\"]," +
                    "\"derived\":{\"humanconfidence\":\"High\"}}",
                status);

            var text = new System.Text.StringBuilder();
            using (var data = pipeline.CreateFlowData())
            {
                data.AddEvidence("query.humanconfidence", SealedResult);
                data.AddEvidence("header.humanconfidence", SealedResult);
                data.AddEvidence("query.humanconfidencepage", pageId);
                try
                {
                    data.Process();
                }
                catch (AggregateException ex)
                {
                    text.AppendLine(ex.ToString());
                }
                foreach (var e in data.Errors ?? new List<IFlowError>())
                {
                    text.AppendLine(e.ExceptionData?.ToString());
                }
                _ = Derived(data).HumanConfidence;
            }
            lock (_loggers.Logger.Entries)
            {
                text.AppendLine(string.Join(Environment.NewLine,
                    _loggers.Logger.Entries));
            }

            var all = text.ToString();
            StringAssert.Contains(all, error ? "Refused" : "Seen",
                "The answer's text is in the log or the error.");
            foreach (var secret in new[]
                { SealedResult, LicenseKey, transaction, pageId })
            {
                foreach (var part in new[]
                {
                    secret,
                    secret.Substring(0, 8),
                    secret.Substring(secret.Length - 6),
                })
                {
                    Assert.DoesNotContain(part, all,
                        $"Part of a secret appears in:{Environment.NewLine}{all}");
                }
            }
        }

        /// <summary>
        /// Every four characters of a value, so a test can check that no
        /// part of it appears.
        /// </summary>
        private static IEnumerable<string> PartsOf(string value) =>
            Enumerable.Range(0, value.Length - 3)
                .Select(i => value.Substring(i, 4));

        /// <summary>
        /// On a request with no Human Confidence at all, a License Key the
        /// cloud service repeats in an error or a warning is hidden whole,
        /// so no four characters of it appear in the exception or the log.
        /// </summary>
        [TestMethod]
        [DataRow(HttpStatusCode.BadRequest, true)]
        [DataRow(HttpStatusCode.OK, false)]
        public void LicenseKey_NoPartInAnyMessage_WithoutHumanConfidence(
            HttpStatusCode status,
            bool error)
        {
            var pipeline = NewPipeline(suppress: false);
            var echo = $"{LicenseKey} license={LicenseKey} " +
                WebUtility.UrlEncode("license=" + LicenseKey);
            _handler.Answer = () => Json(error
                ? $"{{\"errors\":[\"Refused {echo}\"]}}"
                : $"{{\"warnings\":[\"Seen {echo}\"]," +
                    "\"derived\":{\"humanconfidence\":\"Low\"}}",
                status);

            var text = new System.Text.StringBuilder();
            using (var data = pipeline.CreateFlowData())
            {
                data.AddEvidence("header.user-agent", UserAgent);
                try
                {
                    data.Process();
                }
                catch (AggregateException ex)
                {
                    text.AppendLine(ex.ToString());
                }
            }
            lock (_loggers.Logger.Entries)
            {
                text.AppendLine(string.Join(Environment.NewLine,
                    _loggers.Logger.Entries));
            }

            var all = text.ToString();
            StringAssert.Contains(all, error ? "Refused" : "Seen");
            foreach (var part in PartsOf(LicenseKey))
            {
                Assert.DoesNotContain(part, all,
                    $"Part of the License Key appears in:{Environment.NewLine}{all}");
            }
        }

        /// <summary>
        /// A sealed result that is part of the License Key cannot leave the
        /// rest of the key in a message, because the longest value is
        /// hidden first.
        /// </summary>
        [TestMethod]
        public void LicenseKey_HiddenWhole_WhereTheSealedResultIsPartOfIt()
        {
            var pipeline = NewPipeline(suppress: false);
            var pageId = RenderPage(pipeline);
            CallFromPage(pipeline);
            var sealedResult = LicenseKey.Substring(0, 6);
            _handler.Answer = () => Json(
                $"{{\"errors\":[\"Refused {LicenseKey}\"]}}",
                HttpStatusCode.BadRequest);

            var text = new System.Text.StringBuilder();
            using (var data = pipeline.CreateFlowData())
            {
                data.AddEvidence("query.humanconfidence", sealedResult);
                data.AddEvidence("query.humanconfidencepage", pageId);
                try
                {
                    data.Process();
                }
                catch (AggregateException ex)
                {
                    text.AppendLine(ex.ToString());
                }
            }

            var all = text.ToString();
            StringAssert.Contains(all, "Refused");
            foreach (var part in PartsOf(LicenseKey))
            {
                Assert.DoesNotContain(part, all,
                    $"Part of the License Key appears in:{Environment.NewLine}{all}");
            }
        }

        /// <summary>
        /// A value named humanconfidence under any prefix but query, or
        /// none, is not a sealed result: it is never sent or redeemed, the
        /// request's own transaction is never sent beside it, and the
        /// request is neither stored in nor served from the results cache.
        /// </summary>
        [TestMethod]
        [DataRow("header.humanconfidence")]
        [DataRow("cookie.HumanConfidence")]
        [DataRow("server.humanconfidence")]
        [DataRow("humanconfidence")]
        public void HumanConfidenceUnderAnotherPrefix_NotSentAndNotCached(string key)
        {
            var pipeline = NewPipeline(NewEngineBuilder()
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true));
            var engine = pipeline.GetElement<FlowElements.CloudRequestEngine>();
            using (var cached = Process(pipeline))
            {
            }
            _handler.Answer = () => Json(RedeemAnswer("\"High\""));

            using (var data = Process(pipeline,
                (key, SealedResult),
                ("header.transaction", "fromheader"),
                ("query.challenge", "challengequery")))
            {
                Assert.IsFalse(data.GetFromElement(engine).CacheHit,
                    "It is not served from the cache.");
            }

            var body = _handler.DataBodies().Last();
            Assert.HasCount(2, _handler.DataCalls());
            Assert.DoesNotContain(SealedResult, body);
            Assert.DoesNotContain("fromheader", body);
            Assert.DoesNotContain("challengequery", body);
            _handler.Answer = () => Json(PassiveAnswer);
            using (var later = Process(pipeline))
            {
                Assert.IsTrue(later.GetFromElement(engine).CacheHit);
                Assert.AreEqual("Passive",
                    Derived(later).HumanConfidenceSource.Value,
                    "Its response was not stored in the cache.");
            }
        }

        /// <summary>
        /// No public member of the package hands out a transaction. The
        /// store and the call are internal, and a page issued gives its
        /// page id, and the transaction only within the client script's
        /// address.
        /// </summary>
        [TestMethod]
        public void NoPublicAccessorForTheTransaction()
        {
            Assert.IsFalse(typeof(CloudRequestEngine.Services.HumanConfidenceTransactions).IsPublic);
            Assert.IsFalse(typeof(CloudRequestEngine.Services.HumanConfidenceCall).IsPublic);
            var publicTypes = typeof(FlowElements.CloudRequestEngine).Assembly
                .GetExportedTypes();
            foreach (var type in publicTypes)
            {
                foreach (var member in type.GetMembers())
                {
                    Assert.DoesNotContain("Transaction", member.Name,
                        $"{type.Name}.{member.Name} could hand out a transaction.");
                }
            }
            var page = NewPipeline()
                .GetElement<FlowElements.CloudRequestEngine>()
                .IssueHumanConfidencePage();
            CollectionAssert.AreEquivalent(
                new[] { nameof(HumanConfidencePage.Id) },
                typeof(HumanConfidencePage).GetProperties()
                    .Select(m => m.Name).ToList(),
                "A page gives its id and nothing else as a property.");
            Assert.IsEmpty(typeof(HumanConfidencePage).GetFields());
            Assert.AreNotEqual(page.Id, TransactionIn(
                page.ScriptUrl(Constants.CLOUD_URI_DEFAULT, ResourceKey)));
        }

        /// <summary>
        /// A read of either Property with a credential that does not carry
        /// it gives no value and the cloud service's reason.
        /// </summary>
        [TestMethod]
        public void CredentialWithoutTheProperty_NoValueAndTheReason()
        {
            var pipeline = NewPipeline();
            _handler.Answer = () => Json("{\"derived\":{" +
                "\"humanconfidence\":null," +
                "\"humanconfidencenullreason\":\"HumanConfidence is a paid property.\"," +
                "\"humanconfidencesource\":null," +
                "\"humanconfidencesourcenullreason\":\"HumanConfidenceSource is a paid property.\"}}");

            using var data = Process(pipeline);

            var derived = Derived(data);
            Assert.IsFalse(derived.HumanConfidence.HasValue);
            Assert.AreEqual("HumanConfidence is a paid property.",
                derived.HumanConfidence.NoValueMessage);
            Assert.IsFalse(derived.HumanConfidenceSource.HasValue);
            Assert.AreEqual("HumanConfidenceSource is a paid property.",
                derived.HumanConfidenceSource.NoValueMessage);
        }

        /// <summary>
        /// A response that leaves the Properties out gives no value, and a
        /// read says why.
        /// </summary>
        [TestMethod]
        public void CredentialWithoutTheProperty_LeftOut_SaysWhy()
        {
            var pipeline = NewPipeline();
            _handler.Answer = () => Json("{\"device\":{\"ismobile\":false}}");

            using var data = Process(pipeline);

            var missing = Assert.ThrowsExactly<PropertyMissingException>(
                () => Derived(data).HumanConfidence);
            Assert.IsFalse(string.IsNullOrEmpty(missing.Message));
            StringAssert.Contains(missing.Message, Constants.HUMAN_CONFIDENCE);
        }

        /// <summary>
        /// A request that carries no sealed result gives the two Properties
        /// from the derived member of the response, as the Pipeline does
        /// without Human Confidence.
        /// </summary>
        [TestMethod]
        public void NoSealedResult_PropertiesFromTheResponse()
        {
            var pipeline = NewPipeline();

            using var data = Process(pipeline);

            Assert.AreEqual("Low", Derived(data).HumanConfidence.Value);
            Assert.AreEqual("Passive",
                Derived(data).HumanConfidenceSource.Value);
            Assert.IsFalse(_handler.DataCalls().Single()
                .ContainsKey("humanconfidence"));
        }

        /// <summary>
        /// The sealed result reaches no Element Data.
        /// </summary>
        [TestMethod]
        public void SealedResult_InNoElementData()
        {
            var pipeline = NewPipeline();
            CallFromPage(pipeline);
            _handler.Answer = () => Json(RedeemAnswer("\"High\""));

            using var data = Redeem(pipeline);

            foreach (var element in data.ElementDataAsDictionary().Values)
            {
                foreach (var value in ((IElementData)element)
                    .AsDictionary().Values)
                {
                    var text = value is IAspectPropertyValue apv && apv.HasValue
                        ? apv.Value?.ToString()
                        : value?.ToString();
                    Assert.IsFalse(text?.Contains(SealedResult) ?? false);
                }
            }
        }

        /// <summary>
        /// On a request that carries no sealed result, HumanConfidence is
        /// only ever High, Medium or Low. Any other text in the response,
        /// Unknown included, gives it no value and the reason, while
        /// HumanConfidenceSource and the stored response are unchanged.
        /// </summary>
        [TestMethod]
        [DataRow("\"" + SealedResult + "\"", DisplayName = "A sealed result")]
        [DataRow("\"high\"", DisplayName = "Wrong case")]
        [DataRow("\"Very High\"", DisplayName = "Another word")]
        [DataRow("\"Unknown\"", DisplayName = "Unknown")]
        [DataRow("\"\"", DisplayName = "Empty")]
        [DataRow("3", DisplayName = "A number")]
        public void NoSealedResult_NotOneOfItsValues_NoValueAndTheReason(
            string value)
        {
            var pipeline = NewPipeline();
            var answer = "{\"derived\":{" +
                "\"humanconfidence\":" + value + "," +
                "\"humanconfidencesource\":\"Passive\"}}";
            _handler.Answer = () => Json(answer);

            using var data = Process(pipeline);

            var derived = Derived(data);
            Assert.IsFalse(derived.HumanConfidence.HasValue);
            StringAssert.Contains(derived.HumanConfidence.NoValueMessage,
                Constants.HUMAN_CONFIDENCE);
            Assert.AreEqual("Passive", derived.HumanConfidenceSource.Value);
            Assert.AreEqual(answer, data.GetFromElement(
                pipeline.GetElement<ICloudRequestEngine>()).JsonResponse);
        }

        /// <summary>
        /// On a request that carries no sealed result, each of the three
        /// Values HumanConfidence can have is given as it is.
        /// </summary>
        [TestMethod]
        [DataRow("High")]
        [DataRow("Medium")]
        [DataRow("Low")]
        public void NoSealedResult_EachOfItsValues_Given(string value)
        {
            var pipeline = NewPipeline();
            _handler.Answer = () => Json("{\"derived\":{" +
                "\"humanconfidence\":\"" + value + "\"," +
                "\"humanconfidencesource\":\"Passive\"}}");

            using var data = Process(pipeline);

            Assert.AreEqual(value, Derived(data).HumanConfidence.Value);
        }

        /// <summary>
        /// A request with no sealed result is sent unchanged, so a
        /// transaction the caller issued reaches the cloud service on an
        /// ordinary call. The cloud service lists the transaction. A
        /// challenge is sent only where a Flow Element in the Pipeline
        /// accepts it, which none does here.
        /// </summary>
        [TestMethod]
        public void NoSealedResult_TransactionFromTheRequestSent()
        {
            var pipeline = NewPipeline();

            using var data = Process(pipeline,
                ("query.transaction", "issuedbythecaller"),
                ("query.challenge", "challengebythecaller"));

            var call = _handler.DataCalls().Single();
            Assert.AreEqual("issuedbythecaller", call["transaction"]);
            Assert.IsFalse(call.ContainsKey("challenge"));
            Assert.IsFalse(call.ContainsKey("humanconfidence"));
        }

        /// <summary>
        /// A request with a value named humanconfidence under a key other
        /// than query.humanconfidence sends neither that value nor a
        /// transaction or challenge from the request.
        /// </summary>
        [TestMethod]
        public void StrayHumanConfidence_NoTransactionFromTheRequestSent()
        {
            var pipeline = NewPipeline();

            using var data = Process(pipeline,
                ("header.humanconfidence", SealedResult),
                ("query.transaction", "issuedbythecaller"),
                ("query.challenge", "challengebythecaller"));

            var call = _handler.DataCalls().Single();
            Assert.IsFalse(call.ContainsKey("humanconfidence"));
            Assert.IsFalse(call.ContainsKey("transaction"));
            Assert.IsFalse(call.ContainsKey("challenge"));
        }

        /// <summary>
        /// A query.humanconfidence that is only white space is not a
        /// sealed result, as the cloud service tests it. It is not sent,
        /// it takes no transaction, so a sealed result the page sends
        /// later still redeems with the page's transaction, and the two
        /// Properties are the cloud service's answer, as on a request with
        /// no sealed result. A sealed result is sent with the page's
        /// transaction, redeems, and uses the transaction up.
        /// </summary>
        [TestMethod]
        [DataRow(" ", false, DisplayName = "One space")]
        [DataRow("\t ", false, DisplayName = "A tab and a space")]
        [DataRow(SealedResult, true, DisplayName = "A sealed result")]
        public void WhiteSpaceSealedResult_HandledAsNoSealedResult(
            string value,
            bool redeems)
        {
            var pipeline = NewPipeline();
            var transaction = CallFromPage(pipeline);
            // The stand-in redeems only a call that carries a sealed result.
            _handler.Answer = () => Json(
                _handler.DataCalls().Last().ContainsKey("humanconfidence")
                    ? RedeemAnswer("\"High\"")
                    : PassiveAnswer);

            using (var data = Process(pipeline,
                ("query.humanconfidence", value),
                ("query.humanconfidencepage", _pageIds[Page])))
            {
                Assert.AreEqual(redeems ? "High" : "Low",
                    Derived(data).HumanConfidence.Value);
                Assert.AreEqual(redeems ? "Active" : "Passive",
                    Derived(data).HumanConfidenceSource.Value);
                Assert.AreEqual(0, data.Errors?.Count ?? 0);
            }

            var call = _handler.DataCalls().Last();
            Assert.AreEqual(redeems, call.ContainsKey("humanconfidence"),
                "Only a sealed result is sent.");
            Assert.AreEqual(redeems, call.ContainsKey("transaction"),
                "Only a call that redeems carries the page's transaction.");
            if (redeems)
            {
                Assert.AreEqual(SealedResult, call["humanconfidence"]);
                Assert.AreEqual(transaction, call["transaction"]);
            }

            _handler.Answer = () => Json(RedeemAnswer("\"Low\""));
            using var later = Redeem(pipeline);
            if (redeems)
            {
                AssertNotRedeemed(later, NoTransactionMessage);
                AssertNoRedeemingCall();
            }
            else
            {
                Assert.AreEqual("Low", Derived(later).HumanConfidence.Value);
                Assert.AreEqual("Active",
                    Derived(later).HumanConfidenceSource.Value);
                Assert.AreEqual(transaction,
                    _handler.DataCalls().Last()["transaction"],
                    "The page's transaction was kept for its sealed result.");
            }
        }

        /// <summary>
        /// A request whose query.humanconfidence is only white space sends
        /// the transaction the caller issued, and is stored in and served
        /// from the results cache, as a request with no sealed result is.
        /// A request that carries a sealed result does neither. No Flow
        /// Element in the Pipeline accepts the challenge, so it is not
        /// sent.
        /// </summary>
        [TestMethod]
        [DataRow(" ", false, DisplayName = "One space")]
        [DataRow("\t ", false, DisplayName = "A tab and a space")]
        [DataRow(SealedResult, true, DisplayName = "A sealed result")]
        public void WhiteSpaceSealedResult_TransactionFromTheRequestSentAndCached(
            string value,
            bool isSealed)
        {
            var pipeline = NewPipeline(NewEngineBuilder()
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true));
            var engine = pipeline.GetElement<FlowElements.CloudRequestEngine>();

            foreach (var cacheHit in new[] { false, isSealed == false })
            {
                using var data = Process(pipeline,
                    ("query.humanconfidence", value),
                    ("query.transaction", "issuedbythecaller"),
                    ("query.challenge", "challengebythecaller"));
                Assert.AreEqual(cacheHit, data.GetFromElement(engine).CacheHit);
            }

            var calls = _handler.DataCalls();
            Assert.HasCount(isSealed ? 2 : 1, calls);
            foreach (var call in calls)
            {
                Assert.IsFalse(call.ContainsKey("humanconfidence"));
                Assert.AreEqual(isSealed == false, call.ContainsKey("transaction"));
                Assert.IsFalse(call.ContainsKey("challenge"));
            }
            if (isSealed == false)
            {
                Assert.AreEqual("issuedbythecaller", calls[0]["transaction"]);
            }
        }

        /// <summary>
        /// In a Pipeline with no Cloud Request Engine, a query.humanconfidence
        /// that is only white space gives neither Property a value, and a
        /// read of either gives the reason, as a request with no sealed
        /// result does. A sealed result gives Medium and no source.
        /// </summary>
        [TestMethod]
        [DataRow(" ", false, DisplayName = "One space")]
        [DataRow("\t ", false, DisplayName = "A tab and a space")]
        [DataRow(SealedResult, true, DisplayName = "A sealed result")]
        public void NoCloudRequestEngine_WhiteSpaceSealedResult_NoValueAndTheReason(
            string value,
            bool isSealed)
        {
            using var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(new DerivedCloudEngineBuilder(_loggers).Build())
                .Build();

            using (var data = Process(pipeline,
                ("query.humanconfidence", value)))
            {
                if (isSealed)
                {
                    AssertNotRedeemed(data, NothingRedeemsMessage);
                }
                else
                {
                    var derived = Derived(data);
                    foreach (var property in new[] {
                        derived.HumanConfidence, derived.HumanConfidenceSource })
                    {
                        Assert.IsFalse(property.HasValue);
                        Assert.AreEqual(
                            DerivedCloudEngine.NO_REQUEST_ENGINE_MESSAGE,
                            property.NoValueMessage);
                    }
                }
                Assert.AreEqual(0, data.Errors?.Count ?? 0);
            }

            Assert.IsEmpty(_handler.Requests);
        }

        /// <summary>
        /// The client relay's script and worker are beside the data
        /// endpoint, whichever way the endpoint was set.
        /// </summary>
        [TestMethod]
        [DataRow(null, null, Constants.CLOUD_URI_DEFAULT)]
        [DataRow("https://cloud.example.test/api/v4", null,
            "https://cloud.example.test/api/v4/")]
        [DataRow("https://cloud.example.test/api/v4/", null,
            "https://cloud.example.test/api/v4/")]
        [DataRow(null, "https://cloud.example.test/other/",
            "https://cloud.example.test/other/")]
        public void ClientRelay_AddressesAreBesideTheDataEndpoint(
            string endPoint, string dataEndpoint, string root)
        {
            var builder = NewEngineBuilder();
            if (endPoint != null) { builder.SetEndPoint(endPoint); }
            if (dataEndpoint != null) { builder.SetDataEndpoint(dataEndpoint); }
            var engine = NewPipeline(builder)
                .GetElement<FlowElements.CloudRequestEngine>();

            Assert.AreEqual(root + ResourceKey + ".js",
                engine.ClientRelayScriptUrl);
            Assert.AreEqual(root + "bt/worker.js",
                engine.ClientRelayWorkerUrl);
            Assert.AreEqual(0, engine.KeptTransactions,
                "Reading the addresses issues no page.");
        }

        /// <summary>
        /// With no License Key nothing can be redeemed, so no page is
        /// issued and the address is the plain one.
        /// </summary>
        [TestMethod]
        public void ClientRelay_NoLicenseKey_PlainAddressAndNoPage()
        {
            var engine = NewPipeline(NewEngineBuilder(licenseKey: null))
                .GetElement<FlowElements.CloudRequestEngine>();

            var url = engine.IssueClientRelayScriptUrl(out var pageId);

            Assert.AreEqual(engine.ClientRelayScriptUrl, url);
            Assert.IsNull(pageId);
            Assert.AreEqual(0, engine.KeptTransactions);
        }

        /// <summary>
        /// With a License Key each address is for a page of its own, and
        /// the sealed result sent back with that page's id is redeemed
        /// with the transaction in the address.
        /// </summary>
        [TestMethod]
        public void ClientRelay_LicenseKey_IssuesAPageThatRedeems()
        {
            var pipeline = NewPipeline();
            var engine = pipeline.GetElement<FlowElements.CloudRequestEngine>();

            var url = engine.IssueClientRelayScriptUrl(out var pageId);
            var second = engine.IssueClientRelayScriptUrl(out var secondId);

            StringAssert.StartsWith(url,
                engine.ClientRelayScriptUrl + "?transaction=");
            var transaction = TransactionIn(url);
            Assert.IsFalse(string.IsNullOrEmpty(pageId));
            Assert.AreNotEqual(pageId, transaction);
            Assert.AreNotEqual(pageId, secondId);
            Assert.AreNotEqual(transaction, TransactionIn(second));
            Assert.DoesNotContain(pageId, url);
            Assert.AreEqual(2, engine.KeptTransactions);

            _handler.Answer = () => Json(RedeemAnswer("\"High\"", "Active"));
            using (var data = Process(pipeline,
                ("query.humanconfidence", SealedResult),
                ("query.humanconfidencepage", pageId)))
            {
                Assert.AreEqual("High", Derived(data).HumanConfidence.Value);
                Assert.AreEqual("Active",
                    Derived(data).HumanConfidenceSource.Value);
            }
            var call = _handler.DataCalls().Last();
            Assert.AreEqual(SealedResult, call["humanconfidence"]);
            Assert.AreEqual(transaction, call["transaction"]);
        }

        private const string KeptCookie =
            "cookie." + Constants.HUMAN_CONFIDENCE_KEPT_RESULT_COOKIE;

        /// <summary>
        /// A Pipeline of a Cloud Request Engine, a Derived Cloud Engine
        /// and a Human Confidence Element whose clock the test moves.
        /// </summary>
        private IPipeline NewKeepingPipeline(
            Func<DateTimeOffset> now = null,
            string licenseKey = LicenseKey,
            bool derived = true)
        {
            var builder = new PipelineBuilder(_loggers)
                .AddFlowElement(NewEngineBuilder(licenseKey).Build());
            if (derived)
            {
                builder.AddFlowElement(
                    new DerivedCloudEngineBuilder(_loggers).Build());
            }
            var pipeline = builder
                .AddFlowElement(new HumanConfidenceElement(
                    _loggers.CreateLogger<HumanConfidenceElement>(),
                    (p, e) => new HumanConfidenceData(
                        _loggers.CreateLogger<HumanConfidenceData>(), p),
                    Constants.HUMAN_CONFIDENCE_KEPT_RESULT_LIFETIME_SECONDS_DEFAULT,
                    now ?? (() => DateTimeOffset.UtcNow)))
                .SetSuppressProcessExceptions(true)
                .Build();
            _disposables.Add(pipeline);
            return pipeline;
        }

        /// <summary>
        /// Redeems a sealed result as High, Active through the Pipeline
        /// and returns the kept result the element made.
        /// </summary>
        private string RedeemAndKeep(IPipeline pipeline)
        {
            var engine = pipeline.GetElement<FlowElements.CloudRequestEngine>();
            engine.IssueClientRelayScriptUrl(out var pageId);
            _handler.Answer = () => Json(RedeemAnswer("\"High\"", "Active"));
            try
            {
                using (var data = Process(pipeline,
                    ("query.humanconfidence", SealedResult),
                    ("query.humanconfidencepage", pageId)))
                {
                    var result = data.Get<IHumanConfidenceData>();
                    Assert.AreEqual("High", result.HumanConfidence.Value);
                    Assert.AreEqual("Active",
                        result.HumanConfidenceSource.Value);
                    return ((IKeptResultData)result).KeptResultCookieValue;
                }
            }
            finally
            {
                _handler.Answer = () => Json(PassiveAnswer);
            }
        }

        [TestMethod]
        public void Kept_RedeemedResult_IsKeptAndReadOnLaterRequests()
        {
            var pipeline = NewKeepingPipeline();

            var kept = RedeemAndKeep(pipeline);

            Assert.IsFalse(string.IsNullOrEmpty(kept));
            Assert.DoesNotContain("High", kept);
            Assert.DoesNotContain("Active", kept);
            Assert.AreNotEqual(kept, RedeemAndKeep(pipeline),
                "Two kept results are never the same text.");
            using (var data = Process(pipeline, (KeptCookie, kept)))
            {
                var result = data.Get<IHumanConfidenceData>();
                Assert.AreEqual("High", result.HumanConfidence.Value,
                    "The kept result comes before this request's own.");
                Assert.AreEqual("Active", result.HumanConfidenceSource.Value);
                Assert.IsNull(((IKeptResultData)result).KeptResultCookieValue,
                    "Nothing new is kept on a request that redeems nothing.");
                Assert.AreEqual("Low",
                    Derived(data).HumanConfidence.Value);
            }
        }

        [TestMethod]
        public void Kept_NoKeptResult_GivesWhatTheDerivedEngineGives()
        {
            var pipeline = NewKeepingPipeline();

            using (var data = Process(pipeline))
            {
                var result = data.Get<IHumanConfidenceData>();
                Assert.AreEqual("Low", result.HumanConfidence.Value);
                Assert.AreEqual("Passive",
                    result.HumanConfidenceSource.Value);
                Assert.IsNull(((IKeptResultData)result).KeptResultCookieValue);
            }
        }

        /// <summary>
        /// A kept result made for another User-Agent, changed, made with
        /// another License Key or past its time is not read.
        /// </summary>
        [TestMethod]
        [DataRow("other user agent")]
        [DataRow("changed")]
        [DataRow("other license key")]
        [DataRow("expired")]
        [DataRow("not a kept result")]
        public void Kept_NotValid_IsNotRead(string scenario)
        {
            var now = DateTimeOffset.UtcNow;
            var pipeline = NewKeepingPipeline(() => now);
            var kept = RedeemAndKeep(pipeline);
            var evidence = new List<(string, object)>();
            switch (scenario)
            {
                case "other user agent":
                    evidence.Add(("header.User-Agent", "Other/1.0"));
                    break;
                case "changed":
                    kept = (kept[0] == 'A' ? "B" : "A") + kept.Substring(1);
                    break;
                case "other license key":
                    pipeline = NewKeepingPipeline(() => now, "OTHERkey123");
                    break;
                case "expired":
                    now = now.AddSeconds(Constants
                        .HUMAN_CONFIDENCE_KEPT_RESULT_LIFETIME_SECONDS_DEFAULT);
                    break;
                default:
                    kept = "High";
                    break;
            }
            evidence.Add((KeptCookie, kept));

            using (var data = Process(pipeline, evidence.ToArray()))
            {
                var result = data.Get<IHumanConfidenceData>();
                Assert.AreEqual("Low", result.HumanConfidence.Value);
                Assert.AreEqual("Passive",
                    result.HumanConfidenceSource.Value);
            }
        }

        [TestMethod]
        public void Kept_JustBeforeItsTime_IsRead()
        {
            var now = DateTimeOffset.UtcNow;
            var pipeline = NewKeepingPipeline(() => now);
            var kept = RedeemAndKeep(pipeline);
            now = now.AddSeconds(Constants
                .HUMAN_CONFIDENCE_KEPT_RESULT_LIFETIME_SECONDS_DEFAULT - 1);

            using (var data = Process(pipeline, (KeptCookie, kept)))
            {
                Assert.AreEqual("High",
                    data.Get<IHumanConfidenceData>().HumanConfidence.Value);
            }
        }

        [TestMethod]
        public void Kept_NotRedeemed_NothingIsKept()
        {
            var pipeline = NewKeepingPipeline();
            _handler.Answer = () => Json(NotRedeemedAnswer("replayed"));

            using (var data = Process(pipeline,
                ("query.humanconfidence", SealedResult),
                ("query.humanconfidencepage", "0123456789abcdef0123456789abcdef")))
            {
                var result = data.Get<IHumanConfidenceData>();
                Assert.AreEqual("Medium", result.HumanConfidence.Value);
                Assert.IsFalse(result.HumanConfidenceSource.HasValue);
                Assert.IsNull(((IKeptResultData)result).KeptResultCookieValue);
            }
        }

        [TestMethod]
        public void Kept_NoDerivedEngine_NoValueAndTheReason()
        {
            var pipeline = NewKeepingPipeline(derived: false);

            using (var data = Process(pipeline))
            {
                var result = data.Get<IHumanConfidenceData>();
                Assert.IsFalse(result.HumanConfidence.HasValue);
                Assert.AreEqual(
                    HumanConfidenceElement.NO_DERIVED_ENGINE_MESSAGE,
                    result.HumanConfidenceSource.NoValueMessage);
            }
        }

        [TestMethod]
        public void Kept_Builder_SetsTheLifetime()
        {
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
                new HumanConfidenceElementBuilder(_loggers)
                    .SetKeptResultLifetimeSeconds(0).Build());
            var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(NewEngineBuilder().Build())
                .AddFlowElement(new DerivedCloudEngineBuilder(_loggers).Build())
                .AddFlowElement(new HumanConfidenceElementBuilder(_loggers)
                    .SetKeptResultLifetimeSeconds(60).Build())
                .Build();
            _disposables.Add(pipeline);
            pipeline.GetElement<FlowElements.CloudRequestEngine>()
                .IssueClientRelayScriptUrl(out var pageId);
            _handler.Answer = () => Json(RedeemAnswer("\"Low\"", "Passive"));

            using (var data = Process(pipeline,
                ("query.humanconfidence", SealedResult),
                ("query.humanconfidencepage", pageId)))
            {
                var kept = (IKeptResultData)data.Get<IHumanConfidenceData>();
                Assert.AreEqual(60, kept.KeptResultLifetimeSeconds);
                Assert.AreEqual(Constants.HUMAN_CONFIDENCE_KEPT_RESULT_COOKIE,
                    kept.KeptResultCookieName);
                Assert.IsFalse(string.IsNullOrEmpty(kept.KeptResultCookieValue));
            }
        }

        /// <summary>
        /// A kept result that came from work in the browser stays where a
        /// later request redeems a result that did not. A later result
        /// that also came from work in the browser replaces it. The data
        /// says whether the request carried a kept result.
        /// </summary>
        [TestMethod]
        [DataRow("Passive", "High", "Active", false)]
        [DataRow("Active", "Low", "Active", true)]
        public void Kept_Active_StaysUnlessALaterResultIsActive(
            string laterSource,
            string expectedValue,
            string expectedSource,
            bool keptAgain)
        {
            var pipeline = NewKeepingPipeline();
            var kept = RedeemAndKeep(pipeline);
            var engine = pipeline.GetElement<FlowElements.CloudRequestEngine>();
            engine.IssueClientRelayScriptUrl(out var pageId);
            _handler.Answer = () => Json(RedeemAnswer("\"Low\"", laterSource));
            try
            {
                using (var data = Process(pipeline,
                    (KeptCookie, kept),
                    ("query.humanconfidence", SealedResult),
                    ("query.humanconfidencepage", pageId)))
                {
                    var result = data.Get<IHumanConfidenceData>();
                    Assert.AreEqual(expectedValue, result.HumanConfidence.Value);
                    Assert.AreEqual(expectedSource,
                        result.HumanConfidenceSource.Value);
                    var keptData = (IKeptResultData)result;
                    Assert.IsTrue(keptData.HasKeptResult);
                    Assert.AreEqual(keptAgain,
                        keptData.KeptResultCookieValue != null);
                }
            }
            finally
            {
                _handler.Answer = () => Json(PassiveAnswer);
            }
            using (var data = Process(pipeline))
            {
                Assert.IsFalse(
                    ((IKeptResultData)data.Get<IHumanConfidenceData>())
                        .HasKeptResult,
                    "A request with no kept result says so.");
            }
        }
    }
}
