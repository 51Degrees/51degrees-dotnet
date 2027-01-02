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

using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.CloudRequestEngine.Services;
using FiftyOne.Pipeline.Core.Exceptions;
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

namespace FiftyOne.Pipeline.CloudRequestEngine.Tests
{
    /// <summary>
    /// Tests for an engine that authenticates with a license key alone and
    /// names the properties it wants.
    /// </summary>
    [TestClass]
    public class CloudRequestEngineLicenseKeyTests
    {
        private const string LicenseKey = "LICENSE-KEY-0123456789";
        private const string ResourceKey = "resource_key";
        private const string Properties = "device.ismobile";
        private const string AnswerBody =
            "{\"device\":{\"ismobile\":true,\"iscrawler\":null}}";

        /// <summary>
        /// Records every request, with its body, and answers each endpoint
        /// with canned content.
        /// </summary>
        private sealed class RecordingHandler : HttpMessageHandler
        {
            public List<HttpRequestMessage> Requests { get; } =
                new List<HttpRequestMessage>();
            public List<string> Bodies { get; } = new List<string>();
            public string DataAnswer { get; set; } = AnswerBody;
            public HttpStatusCode DataStatus { get; set; } = HttpStatusCode.OK;
            public string EvidenceKeysAnswer { get; set; } =
                "[\"query.user-agent\"]";
            public HttpStatusCode EvidenceKeysStatus { get; set; } =
                HttpStatusCode.OK;
            public string PropertiesAnswer { get; set; } =
                "{\"Products\":{\"device\":{\"DataTier\":" +
                "\"CloudV4Free\",\"Properties\":[{\"Name\":" +
                "\"IsMobile\",\"Type\":\"Boolean\",\"Category\":" +
                "\"Device\",\"DelayExecution\":false}]}}}";
            public HttpStatusCode PropertiesStatus { get; set; } =
                HttpStatusCode.OK;
            public Dictionary<string, string> Headers { get; } =
                new Dictionary<string, string>();

            /// <summary>
            /// What every request fails with, or null for an answer.
            /// </summary>
            public Exception Failure { get; set; }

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
                    Requests.Add(request);
                    Bodies.Add(body);
                }
                if (Failure != null)
                {
                    throw Failure;
                }
                var last = request.RequestUri.Segments.Last()
                    .ToLowerInvariant();
                string content;
                var status = HttpStatusCode.OK;
                if (last == Constants.EVIDENCE_KEYS_FILENAME)
                {
                    content = EvidenceKeysAnswer;
                    status = EvidenceKeysStatus;
                }
                else if (last == Constants.PROPERTIES_FILENAME)
                {
                    content = PropertiesAnswer;
                    status = PropertiesStatus;
                }
                else
                {
                    content = DataAnswer;
                    status = DataStatus;
                }
                var response = new HttpResponseMessage(status)
                {
                    Content = new StringContent(content),
                };
                foreach (var header in Headers)
                {
                    response.Headers.TryAddWithoutValidation(
                        header.Key, header.Value);
                }
                return response;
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

        private readonly RecordingHandler _handler = new RecordingHandler();
        private readonly RecordingLoggerFactory _loggers =
            new RecordingLoggerFactory();

        [TestInitialize]
        public void Init()
        {
            Environment.SetEnvironmentVariable(
                Constants.CLOUD_ENDPOINT_ENV_VAR, null);
        }

        private CloudRequestEngineBuilder NewBuilder()
        {
            return new CloudRequestEngineBuilder(
                _loggers, new HttpClient(_handler));
        }

        /// <summary>
        /// Process one request in a pipeline of its own. The pipeline
        /// leaves the engine undisposed, so a test can process again with
        /// the same engine.
        /// </summary>
        private string ProcessOnce(FlowElements.CloudRequestEngine engine)
        {
            using (var pipeline = new PipelineBuilder(_loggers)
                .SetAutoDisposeElements(false)
                .AddFlowElement(engine).Build())
            {
                var data = pipeline.CreateFlowData();
                data.AddEvidence("query.User-Agent", "iPhone");
                data.Process();
                return data.GetFromElement(engine).JsonResponse;
            }
        }

        /// <summary>
        /// The License Key is hidden in each value and reason in the
        /// response, as written, in lower case, or escaped by JSON or for a
        /// URL.
        /// </summary>
        [DataTestMethod]
        [DataRow("SECRET+KEY123")]
        [DataRow("secret+key123")]
        [DataRow("SECRET\\u002BKEY123")]
        [DataRow("SECRET%2BKEY123")]
        public void Process_LicenseKey_Hidden(string sent)
        {
            const string answer = "{\"device\":{\"ismobile\":null," +
                "\"ismobilenullreason\":\"Not with KEY.\"," +
                "\"name\":\"Is KEY\",\"released\":\"2026-01-02T03:04:05Z\"}," +
                "\"hardware\":{\"profiles\":[{\"a\":[\"KEY\"]}]}}";
            _handler.DataAnswer = answer.Replace("KEY", sent);
            using (var engine = NewBuilder()
                .SetLicenseKey("SECRET+KEY123")
                .SetRequestedProperties(new List<string> { "device.ismobile" })
                .Build())
            {
                Assert.AreEqual(
                    answer.Replace("KEY", "(hidden)"), ProcessOnce(engine));
            }
        }

        /// <summary>
        /// Each License Key of several set as one string is hidden, on its
        /// own as well as joined.
        /// </summary>
        [DataTestMethod]
        [DataRow("KEY+ONE111,SECRETTWO22222", "KEY+ONE111")]
        [DataRow("KEY+ONE111, SECRETTWO22222", "secrettwo22222")]
        [DataRow("KEY+ONE111|SECRETTWO22222", "key\\u002bone111")]
        [DataRow("KEY+ONE111|SECRETTWO22222", "KEY+ONE111|SECRETTWO22222")]
        [DataRow("KEY+ONE111;SECRETTWO22222", "SECRETTWO22222")]
        public void Process_OneKeyOfSeveral_Hidden(
            string keys, string sent)
        {
            const string answer = "{\"device\":{\"ismobile\":null," +
                "\"ismobilenullreason\":\"Not with KEY.\"}}";
            _handler.DataAnswer = answer.Replace("KEY", sent);
            using (var engine = NewBuilder()
                .SetLicenseKey(keys)
                .SetRequestedProperties(new List<string> { "device.ismobile" })
                .Build())
            {
                Assert.AreEqual(
                    answer.Replace("KEY", "(hidden)"), ProcessOnce(engine));
            }
        }

        /// <summary>
        /// A License Key is hidden in the text of an error as JSON escapes
        /// it.
        /// </summary>
        [TestMethod]
        public void HiddenText_EscapedKey_Hidden()
        {
            Assert.AreEqual(
                "a (hidden) b (hidden) c",
                HiddenText.Hide(
                    "a SECRET\\u002BKEY123 b secret+key123 c",
                    HiddenText.LicenseKeys("SECRET+KEY123,OTHER")));
        }

        /// <summary>
        /// The License Key is hidden whole beside another value, and a match
        /// of that value is hidden where it is clear of the key.
        /// </summary>
        [DataTestMethod]
        [DataRow("4 for this account of yours, sorry", "Sorry, but this call was refused. The key is (hidden) for this account of yours, sorry")]
        [DataRow("Sorry, but this call was refused. The key is T", "Sorry, but this call was refused. The key is (hidden) for this account of yours, sorry")]
        [DataRow("NOTREAL", "Sorry, but this call was refused. The key is (hidden) for this account of yours, sorry")]
        [DataRow("SEALEDresult", "Sorry, but this call was refused. The key is (hidden) for this account of yours, sorry")]
        [DataRow(" for this account of yours, sorry", "Sorry, but this call was refused. The key is (hidden)")]
        public void HiddenText_ValueBesideTheKey_KeyHiddenWhole(
            string sealedResult, string expected)
        {
            const string key = "TESTKEYNOTREALABCDEFGH1234";
            var text = HiddenText.Hide(
                "Sorry, but this call was refused. The key is " + key + " for this account of yours, sorry",
                new[] { key }, new[] { sealedResult });

            AssertKeyHidden(key, text);
            Assert.AreEqual(expected, text);
        }

        /// <summary>
        /// The text is the same for every value that overlaps the key.
        /// </summary>
        [DataTestMethod]
        [DataRow("SECRET/A+B=KEY9")]
        [DataRow("\\u0053ECRET\\/A\\u002BB=KEY\\u0039")]
        [DataRow("%53ECRET%2fA%2BB\\u003dKEY9")]
        public void HiddenText_ValuesOverlapTheKey_SameText(string sent)
        {
            const string before = "The key is ";
            const string after = " for this account";
            var texts = new HashSet<string>();
            foreach (var value in OverlappingValues(before, after))
            {
                foreach (var form in new[]
                {
                    value,
                    Uri.EscapeDataString(value),
                    string.Concat(value.Select(c => $"\\u{(int)c:x4}")),
                })
                {
                    texts.Add(HiddenText.Hide(
                        "Refused. " + before + sent + after,
                        new[] { EscapedKey }, new[] { form }));
                }
            }
            foreach (var text in texts)
            {
                AssertKeyHidden(EscapedKey, text);
            }
            Assert.AreEqual(
                "Refused. The key is (hidden) for this account", texts.Single());
        }

        /// <summary>
        /// Values made of the words beside the key and characters in its
        /// place.
        /// </summary>
        private static IEnumerable<string> OverlappingValues(
            string before, string after)
        {
            for (var n = 1; n <= EscapedKey.Length; n++)
            {
                var start = EscapedKey.Substring(0, n);
                var end = EscapedKey.Substring(EscapedKey.Length - n);
                yield return before + start;
                yield return before + start.Substring(0, n - 1) + "?";
                yield return end + after;
                yield return "?" + end.Substring(1) + after;
            }
            yield return before + EscapedKey + after;
        }

        /// <summary>
        /// No four characters of the key that follow each other are in the
        /// text, in any letter case.
        /// </summary>
        private static void AssertKeyHidden(string key, string text)
        {
            for (var i = 0; i + 4 <= key.Length; i++)
            {
                Assert.IsFalse(text.Contains(
                    key.Substring(i, 4), StringComparison.OrdinalIgnoreCase),
                    text);
            }
        }

        /// <summary>
        /// A value that overlaps itself is hidden beside the key as far as
        /// it is clear of it, whatever the key starts and ends with.
        /// </summary>
        [DataTestMethod]
        [DataRow("aBCDa")]
        [DataRow("zBCDa")]
        [DataRow("zBCDz")]
        public void HiddenText_RepeatBesideTheKey_SameText(string key)
        {
            Assert.AreEqual("x(hidden)y", HiddenText.Hide(
                "xaaa" + key + "aaay", new[] { key }, new[] { "aa" }));
        }

        /// <summary>
        /// A value that overlaps itself is hidden whole.
        /// </summary>
        [TestMethod]
        public void HiddenText_ValueOverlapsItself_Hidden()
        {
            Assert.AreEqual("is (hidden).", HiddenText.Hide(
                "is abcabcabc.", new[] { "abcabc" }));
        }

        /// <summary>
        /// A sealed result of repeated characters is hidden with the key.
        /// </summary>
        [DataTestMethod]
        [DataRow("Ab1.", 250, "")]
        [DataRow("+", 1000, "")]
        [DataRow("a", 250, "b")]
        public void HiddenText_RepeatedCharacters_Hidden(
            string part, int count, string middle)
        {
            var half = string.Concat(Enumerable.Repeat(part, count));
            var sealedResult =
                middle.Length > 0 ? half + middle + half : half;
            var almost = " " + new string('a', 2000);

            var hidden = HiddenText.Hide(
                "Refused secret+key123 and " + sealedResult + almost,
                new[] { "SECRET+KEY123" }, new[] { sealedResult });

            Assert.AreEqual("Refused (hidden) and (hidden)" + almost, hidden);
        }

        /// <summary>
        /// A value of repeated letters is hidden with the key.
        /// </summary>
        [DataTestMethod]
        [DataRow("a", 100, "b", 100, 800)]
        [DataRow("a", 1, "b", 200, 800)]
        [DataRow("a", 200, "b", 0, 800)]
        [DataRow("ab", 100, "a", 0, 100)]
        public void HiddenText_RepeatedLetters_Hidden(
            string part, int before, string middle, int after, int run)
        {
            string Repeat(int count) =>
                string.Concat(Enumerable.Repeat(part, count));
            var value = Repeat(before) + middle + Repeat(after);
            var text = "Refused secret+key123 and " + value + " " + Repeat(run);

            var hidden = HiddenText.Hide(
                text, new[] { "SECRET+KEY123" }, new[] { value });

            Assert.AreEqual(
                "Refused (hidden) and (hidden) " + Repeat(run), hidden);
        }

        /// <summary>
        /// Strings with none of the values in them stay as they are.
        /// </summary>
        [DataTestMethod]
        [DataRow("entry 0")]
        [DataRow("entry 1")]
        public void HiddenText_ValueInNoString_SameText(string text)
        {
            Assert.AreEqual(text, HiddenText.Hide(
                text,
                new[] { "SECRET+KEY123" },
                new[] { new string('b', 100) }));
        }

        /// <summary>
        /// What replaces the key is not searched for the sealed result.
        /// </summary>
        [DataTestMethod]
        [DataRow("hidden")]
        [DataRow("(")]
        [DataRow("n)")]
        public void Process_SealedResultInTheReplacement_ReplacedOnce(
            string sealedResult)
        {
            var engine = BuildWithKey(EscapedKey);
            _handler.DataStatus = HttpStatusCode.Forbidden;
            _handler.DataAnswer =
                "{\"errors\":[\"Refused " + EscapedKey + " here\"]}";

            var error = ErrorWith(engine, sealedResult);

            AssertKeyHidden(EscapedKey, error);
            StringAssert.Contains(error, "Refused (hidden) here");
        }

        /// <summary>
        /// A response without the License Key is kept as it came, spaces and
        /// numbers included.
        /// </summary>
        [DataTestMethod]
        [DataRow("No match")]
        [DataRow("SECRET")]
        public void Process_AnswerWithoutLicenseKey_Unchanged(string name)
        {
            _handler.DataAnswer = "{ \"device\": {\"price\": 51.50, " +
                "\"name\": \"" + name + "\" } }";
            using (var engine = NewBuilder()
                .SetLicenseKey("SECRET+KEY")
                .SetRequestedProperties(new List<string> { "device.ismobile" })
                .Build())
            {
                Assert.AreEqual(_handler.DataAnswer, ProcessOnce(engine));
            }
        }

        private const string EscapedKey = "SECRET/A+B=KEY9";

        private FlowElements.CloudRequestEngine BuildWithKey(string key) =>
            NewBuilder()
                .SetLicenseKey(key)
                .SetRequestedProperties(new List<string> { "device.ismobile" })
                .Build();

        /// <summary>
        /// The key is hidden in the error, its causes, what each prints, and
        /// the log.
        /// </summary>
        private void AssertHoldNoKey(Exception error)
        {
            var texts = new List<string>(_loggers.Logger.Entries);
            void Add(Exception e)
            {
                texts.Add(e.Message);
                texts.Add(e.ToString());
                if (e is CloudRequestException cloud)
                {
                    texts.AddRange(cloud.ResponseHeaders.Keys);
                    texts.AddRange(cloud.ResponseHeaders.Values);
                }
                foreach (var inner in (e as AggregateException)?.InnerExceptions
                    ?? (e.InnerException == null
                        ? Enumerable.Empty<Exception>()
                        : new[] { e.InnerException }))
                {
                    Add(inner);
                }
            }
            if (error != null)
            {
                Add(error);
            }
            foreach (var text in texts)
            {
                foreach (var part in new[] { "ECRET", "KEY9", DigitsKey })
                {
                    Assert.IsFalse(text.Contains(
                        part, StringComparison.OrdinalIgnoreCase), text);
                }
            }
        }

        private const string DigitsKey = "1234567890123";

        /// <summary>
        /// The key is hidden in the response whichever of its characters
        /// are escaped, in a member name as in a value, and everything else
        /// keeps every byte.
        /// </summary>
        [DataTestMethod]
        [DataRow("SECRET/A+B=KEY9")]
        [DataRow("\\u0053ECRET/A+B=KEY9")]
        [DataRow("\\u0053\\u0045CRET/A+B=\\u004bEY\\u0039")]
        [DataRow("SECRET\\/A\\u002BB=KEY9")]
        [DataRow("SECRET%2fA+B\\u003dKEY9")]
        [DataRow("SECRET/A\\\\u002BB=KEY9")]
        public void Process_EscapedLicenseKey_Hidden(string sent)
        {
            const string answer = "{ \"device\": {\"ismobile\":null," +
                "\"ismobilenullreason\":\"Not \\u0061 KEY\\/.\"," +
                "\"KEY\":[51.50, \"2026-01-02T03:04:05.1230+01:00\"]} }";
            _handler.DataAnswer = answer.Replace("KEY", sent);
            using (var engine = BuildWithKey(EscapedKey))
            {
                Assert.AreEqual(
                    answer.Replace("KEY", "(hidden)"), ProcessOnce(engine));
            }
        }

        /// <summary>
        /// A key with no letter or digit is hidden too.
        /// </summary>
        [TestMethod]
        public void Process_LicenseKeyOfSymbols_KeyHidden()
        {
            _handler.DataAnswer = "{\"device\":{\"name\":\"Is +\\/=-+.\"}}";
            using (var engine = BuildWithKey("+/=-+"))
            {
                Assert.AreEqual("{\"device\":{\"name\":\"Is (hidden).\"}}",
                    ProcessOnce(engine));
            }
        }

        /// <summary>
        /// The message of the error of a request with a sealed result.
        /// </summary>
        private static string ErrorWith(
            FlowElements.CloudRequestEngine engine, string sealedResult) =>
            CauseWith(engine, sealedResult).Message;

        /// <summary>
        /// The error of a request with a sealed result.
        /// </summary>
        private static Exception CauseWith(
            FlowElements.CloudRequestEngine engine, string sealedResult)
        {
            using (var pipeline = new PipelineBuilder(new RecordingLoggerFactory())
                .SetAutoDisposeElements(false)
                .AddFlowElement(engine).Build())
            {
                var data = pipeline.CreateFlowData();
                data.AddEvidence("query.humanconfidence", sealedResult);
                return Assert.Throws<AggregateException>(
                    () => data.Process()).InnerException;
            }
        }

        /// <summary>
        /// The error is the same for every sealed result that overlaps the
        /// key.
        /// </summary>
        [DataTestMethod]
        [DataRow(HttpStatusCode.Forbidden, "Refused SECRET/A+B=KEY9 here")]
        [DataRow(HttpStatusCode.Forbidden,
            "{\"errors\":[\"Refused SECRET\\/A\\u002BB=KEY9 here\"]}")]
        public void Process_SealedResultsOverlapTheKey_SameError(
            HttpStatusCode status, string answer)
        {
            var engine = BuildWithKey(EscapedKey);
            _handler.DataStatus = status;
            _handler.DataAnswer = answer[0] == '{'
                ? answer
                : "{\"detail\":\"" + answer + "\"}";
            var errors = new HashSet<string>();
            foreach (var value in OverlappingValues("Refused ", " here"))
            {
                errors.Add(ErrorWith(engine, value));
            }

            foreach (var error in errors)
            {
                AssertKeyHidden(EscapedKey, error);
            }
            StringAssert.Contains(errors.Single(), "Refused (hidden) here");
        }

        /// <summary>
        /// Another key in a license parameter is masked where the sealed
        /// result is the parameter's name.
        /// </summary>
        [DataTestMethod]
        [DataRow("license")]
        [DataRow("icense=")]
        public void Process_SealedResultIsAParameterName_OtherKeyMasked(
            string sealedResult)
        {
            var engine = BuildWithKey(EscapedKey);
            _handler.DataStatus = HttpStatusCode.Forbidden;
            _handler.DataAnswer = "{\"errors\":[\"Refused " + EscapedKey +
                " at ?license=ANOTHERKEY1234\"]}";

            var error = ErrorWith(engine, sealedResult);

            StringAssert.Contains(error, "Refused (hidden) at ?");
            Assert.DoesNotContain("ANOTHERKEY", error);
        }

        /// <summary>
        /// A key of digits only is hidden where it is a whole number.
        /// </summary>
        [TestMethod]
        public void Process_LicenseKeyAsNumber_Hidden()
        {
            _handler.DataAnswer = "{\"device\":{\"id\": 1234567890123," +
                "\"other\":91234567890123,\"list\":[1234567890123]}}";
            using (var engine = BuildWithKey(DigitsKey))
            {
                Assert.AreEqual("{\"device\":{\"id\": \"(hidden)\"," +
                    "\"other\":91234567890123,\"list\":[\"(hidden)\"]}}",
                    ProcessOnce(engine));
            }
        }

        /// <summary>
        /// A text that is not JSON is searched as text.
        /// </summary>
        [DataTestMethod]
        [DataRow("Key 12 34 refused")]
        [DataRow("12 34")]
        [DataRow("[12 34]")]
        [DataRow("\"12 34")]
        [DataRow("{\"a\":1 /* 12 34 */}")]
        public void HiddenText_NotJson_KeyHidden(string text)
        {
            Assert.AreEqual(text.Replace("12 34", "(hidden)"),
                HiddenText.HideInJson(text, new[] { "12 34" }));
        }

        /// <summary>
        /// Every value is hidden in an answer that is not JSON.
        /// </summary>
        [TestMethod]
        [DataRow("{\"anullreason\":\"a-value 12 34\"")]
        [DataRow("{\"anullreason\":\"a-value\"")]
        [DataRow("{\"a\":1 /* 12 34 */,\"bnullreason\":\"a-value\"}")]
        public void HiddenText_NotJson_ValuesHidden(string text)
        {
            Assert.AreEqual(
                text.Replace("12 34", "(hidden)").Replace("a-value", "(hidden)"),
                HiddenText.HideInJson(
                    text,
                    new[] { "12 34" },
                    new[] { "a-value" },
                    new[] { "12 34" }));
        }

        /// <summary>
        /// A key with a quote mark and a backslash is hidden in a text that is
        /// not JSON.
        /// </summary>
        [DataTestMethod]
        [DataRow("KEY")]
        [DataRow("{\"a\":\"KEY")]
        [DataRow("\"KEY\"}")]
        [DataRow("'KEY")]
        public void HiddenText_KeyWithAQuote_KeyHidden(string text)
        {
            const string key = "AB12\"CD34\\";
            Assert.AreEqual(text.Replace("KEY", "(hidden)"),
                HiddenText.HideInJson(text.Replace("KEY", key), new[] { key }));
        }

        /// <summary>
        /// A key percent encoded as UTF-8, or as a form writes a space, is
        /// hidden whole.
        /// </summary>
        [DataTestMethod]
        [DataRow("a k\u00e9y %f0%9f%98%80z b")]
        [DataRow("a K%C3%A9Y+%F0%9f%98%80Z b")]
        [DataRow("a k\\u00e9y\\u0020\\ud83d\\ude00z b")]
        [DataRow("a k\\u0025C3%a9y\\u002B\ud83d\ude00z b")]
        public void HiddenText_OtherCharacters_KeyHidden(string text)
        {
            Assert.AreEqual("a (hidden) b", HiddenText.Hide(
                text, new[] { "k\u00e9y \ud83d\ude00z" }));
        }

        /// <summary>
        /// The License Key is hidden in the accessible properties, the
        /// evidence keys, and the discovery results.
        /// </summary>
        [DataTestMethod]
        [DataRow("SECRET/A+B=KEY9")]
        [DataRow("\\u0053ECRET\\/A\\u002BB=KEY9")]
        public void Discovery_LicenseKey_Hidden(string sent)
        {
            _handler.PropertiesAnswer = _handler.PropertiesAnswer
                .Replace("\"Device\"", "\"" + sent + "\"")
                .Replace("\"device\"", "\"" + sent + "\"");
            _handler.EvidenceKeysAnswer = "[\"query." + sent + "\"]";
            using (var engine = BuildWithKey(EscapedKey))
            {
                var results = engine.GetDiscoveryResults();

                Assert.AreEqual(
                    "(hidden)", engine.PublicProperties.Keys.Single());
                StringAssert.Contains(results, "\"query.(hidden)\"");
                StringAssert.Contains(results, "\"Category\":\"(hidden)\"");
                Assert.DoesNotContain("KEY9", results);
            }
        }

        /// <summary>
        /// Accessible properties that cannot be read give an error that
        /// does not hold the key.
        /// </summary>
        [TestMethod]
        public void Discovery_AnswerCannotBeRead_KeyInNoError()
        {
            _handler.PropertiesAnswer = "{\"Products\":{\"device\":" +
                "{\"Properties\":[{\"DelayExecution\":\"" + EscapedKey + "\"}]}}}";
            var engine = BuildWithKey(EscapedKey);

            var error = Assert.Throws<Exception>(() => engine.PublicProperties);

            AssertHoldNoKey(error);
        }

        /// <summary>
        /// The errors of each request, and the headers kept on them, hold
        /// no key.
        /// </summary>
        [DataTestMethod]
        [DataRow("{\"errors\":[\"Refused KEY.\"]}")]
        [DataRow("{\"errors\":[\"Refused KEY.\",\"Also KEY.\"]}")]
        [DataRow("{\"detail\":\"Refused KEY.\"}")]
        [DataRow("{\"KEY\":[Refused KEY.]}")]
        [DataRow("Refused KEY.")]
        public void ErrorAnswer_LicenseKey_Hidden(string answer)
        {
            const string key = "SECRET-KEY9";
            foreach (var sent in new[]
            {
                key, "\\u0053ECRET-KEY9", "SECRET\\u002DKEY9", "SECRET%2dKEY9",
            })
            {
                var body = answer.Replace("KEY", sent);
                _handler.Headers.Clear();
                _handler.DataStatus = HttpStatusCode.OK;
                _handler.PropertiesStatus = HttpStatusCode.OK;
                var engine = BuildWithKey(key);
                _handler.Headers.Add("X-One", "Key " + key + " refused");
                _handler.Headers.Add("X-" + key, "Yes");
                _handler.Headers.Add("X-SECRET%2DKEY9", "No");
                _handler.DataStatus = HttpStatusCode.Forbidden;
                _handler.DataAnswer = body;

                var error = (CloudRequestException)Assert
                    .ThrowsExactly<AggregateException>(() => ProcessOnce(engine))
                    .InnerException;

                Assert.AreEqual(403, error.HttpStatusCode);
                Assert.AreEqual(
                    "Key (hidden) refused", error.ResponseHeaders["X-One"]);
                Assert.AreEqual(
                    "Yes, No", error.ResponseHeaders["X-(hidden)"]);
                AssertHoldNoKey(error);

                _handler.PropertiesStatus = HttpStatusCode.Forbidden;
                _handler.PropertiesAnswer = body;

                error = Assert.ThrowsExactly<CloudRequestException>(
                    () => BuildWithKey(key));

                Assert.AreEqual(403, error.HttpStatusCode);
                AssertHoldNoKey(error);
            }
        }

        /// <summary>
        /// A number in a list of errors or warnings keeps its digits, and is
        /// hidden where it is the key.
        /// </summary>
        [TestMethod]
        public void Process_NumbersInErrorsAndWarnings_KeepTheirDigits()
        {
            const string key = "12345678901234567890.10";
            _handler.DataStatus = HttpStatusCode.Forbidden;
            _handler.DataAnswer = "{\"errors\":[" + key + ",1.50,1E+2]," +
                "\"warnings\":[2.50," + key + "]}";
            var engine = BuildWithKey(key);

            var error = Assert.ThrowsExactly<AggregateException>(
                () => ProcessOnce(engine)).ToString();

            StringAssert.Contains(error, "(hidden)");
            StringAssert.Contains(error, "1.50");
            StringAssert.Contains(error, "1E+2");
            Assert.DoesNotContain("1234567890", error);
            Assert.IsTrue(_loggers.Logger.Entries
                .Any(e => e.Contains("2.50")));
            Assert.IsTrue(_loggers.Logger.Entries
                .Any(e => e.Contains("(hidden)")));
            Assert.IsFalse(_loggers.Logger.Entries
                .Any(e => e.Contains("1234567890")));
        }

        /// <summary>
        /// A date in a list of errors is as it was sent, and a null is empty.
        /// </summary>
        [TestMethod]
        public void Process_DateAndNullInErrors_AsSent()
        {
            _handler.DataStatus = HttpStatusCode.Forbidden;
            _handler.DataAnswer =
                "{\"errors\":[\"2026-01-02T03:04:05.10+01:00\",null]}";
            var engine = BuildWithKey(EscapedKey);

            var error = Assert.ThrowsExactly<AggregateException>(
                () => ProcessOnce(engine));

            StringAssert.Contains(
                error.ToString(), "2026-01-02T03:04:05.10+01:00");
            Assert.HasCount(2, ((AggregateException)error.InnerException
                .InnerException).InnerExceptions);
        }

        /// <summary>
        /// The error of an answer that is not JSON is made from the text with
        /// the key hidden.
        /// </summary>
        [TestMethod]
        public void Process_AnswerNotJson_KeyHiddenInTheError()
        {
            _handler.DataAnswer = EscapedKey + " refused";
            var engine = BuildWithKey(EscapedKey);

            var error = Assert.ThrowsExactly<AggregateException>(
                () => ProcessOnce(engine)).InnerException;

            StringAssert.Contains(error.InnerException.Message, "'(' is an invalid start");
            AssertHoldNoKey(error);
        }

        /// <summary>
        /// Retry-After stays as the service sent it, whatever the request
        /// carried, and the License Key is hidden in every header.
        /// </summary>
        [TestMethod]
        public void ErrorAnswer_RetryAfterHeader_Kept()
        {
            var engine = BuildWithKey(EscapedKey);
            _handler.DataStatus = HttpStatusCode.ServiceUnavailable;
            _handler.DataAnswer = "{\"errors\":[\"Wait 60 seconds\"]}";
            _handler.Headers.Add("Retry-After", "60");
            _handler.Headers.Add("X-60", "60 " + EscapedKey);

            var error = CauseWith(engine, "60");

            StringAssert.Contains(error.Message, "Wait (hidden) seconds");
            var headers = ((CloudRequestException)error).ResponseHeaders;
            Assert.AreEqual("60", headers["Retry-After"]);
            Assert.AreEqual("60 (hidden)", headers["X-60"]);
        }

        /// <summary>
        /// An exception as an HTTP library gives one, with no constructor
        /// that takes a message and a cause.
        /// </summary>
        private sealed class LibraryException : Exception
        {
            public LibraryException(
                HttpRequestMessage request, string text, Exception cause)
                : base("Failed " + text, cause)
            {
                Request = request;
                Response = new HttpResponseMessage(HttpStatusCode.BadGateway)
                {
                    RequestMessage = request,
                };
                Data["body"] = "license=" + text;
                Data["status"] = 502;
                Data["request"] = request;
            }

            public HttpStatusCode StatusCode => Response.StatusCode;
            public int Code { get; } = 4;
            public HttpRequestMessage Request { get; }
            public HttpResponseMessage Response { get; }
        }

        /// <summary>
        /// An exception of the caller's transport is the same object in the
        /// error. The key and then the sealed result are hidden in its
        /// message, and everything else it holds is as it was.
        /// </summary>
        [DataTestMethod]
        [DataRow(EscapedKey, "SEALEDresult", "Failed (hidden)")]
        [DataRow(EscapedKey, "KEY9", "Failed (hidden)")]
        [DataRow(EscapedKey + " at 4", "KEY9 at", "Failed (hidden) at 4")]
        [DataRow(EscapedKey, "e", "Fail(hidden)d (hidden)")]
        [DataRow(EscapedKey, "Failed", "(hidden) (hidden)")]
        [DataRow("SEALEDresult", "SEALEDresult", "Failed (hidden)")]
        [DataRow("at 4", "e", "Fail(hidden)d at 4")]
        [DataRow("at 4", "4", "Failed at (hidden)")]
        public void TransportFailure_OfALibrary_IsTheSameObject(
            string text, string sealedResult, string message)
        {
            var engine = BuildWithKey(EscapedKey);
            using var request = new HttpRequestMessage(
                HttpMethod.Post, "https://cloud.example.test/4");
            var cause = new System.Net.Sockets.SocketException(10054);
            var code = cause.SocketErrorCode;
            var failure = new LibraryException(request, text, cause);
            _handler.Failure = failure;

            var error = CauseWith(engine, sealedResult);

            Assert.AreSame(failure,
                ((AggregateException)error.InnerException).InnerException);
            Assert.AreEqual(message, failure.Message);
            Assert.AreSame(cause, failure.InnerException);
            Assert.AreEqual(code, cause.SocketErrorCode);
            Assert.AreEqual(HttpStatusCode.BadGateway, failure.StatusCode);
            Assert.AreEqual(4, failure.Code);
            Assert.AreSame(request, failure.Request);
            Assert.AreSame(request, failure.Response.RequestMessage);
            Assert.AreSame(request, failure.Data["request"]);
            Assert.AreEqual(502, failure.Data["status"]);
            Assert.AreEqual("license=" + text, failure.Data["body"]);
            StringAssert.Contains(failure.StackTrace, nameof(RecordingHandler));
            AssertHoldNoKey(null);
        }

        /// <summary>
        /// A handler that fails before it gives a task, or gives an answer
        /// whose body cannot be read.
        /// </summary>
        private sealed class FailingHandler : DelegatingHandler
        {
            public FailingHandler(HttpMessageHandler inner) : base(inner)
            {
            }

            public Exception Failure { get; set; }

            public HttpContent Body { get; set; }

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (Failure != null)
                {
                    throw Failure;
                }
                return Body == null
                    ? base.SendAsync(request, cancellationToken)
                    : Task.FromResult(new HttpResponseMessage
                    {
                        Content = Body,
                    });
            }
        }

        private sealed class BrokenContent : HttpContent
        {
            private readonly Exception _failure;

            public BrokenContent(Exception failure) => _failure = failure;

            protected override Task SerializeToStreamAsync(
                System.IO.Stream stream, TransportContext context) =>
                Task.FromException(_failure);

            protected override bool TryComputeLength(out long length)
            {
                length = 0;
                return false;
            }
        }

        private static IEnumerable<Exception> Failures(string text)
        {
            var cause = new System.IO.IOException("Cause " + text);
            yield return new HttpRequestException(
                "Failed " + text, null, HttpStatusCode.BadGateway);
            yield return new HttpRequestException("Failed", cause);
            yield return new System.IO.IOException("Failed " + text, cause);
            yield return new TaskCanceledException(
                "Failed " + text, new TimeoutException("Slow " + text));
            yield return new OperationCanceledException("Failed", cause);
        }

        /// <summary>
        /// The message of an exception is in the field that is set to change
        /// it, on every version of .NET the tests run on.
        /// </summary>
        [TestMethod]
        public void MessageOfAnException_IsInTheFieldThatIsSet()
        {
            var field = typeof(Exception).GetField(
                "_message",
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic);

            Assert.IsNotNull(field);
            Assert.AreEqual("said", field.GetValue(new Exception("said")));
        }

        /// <summary>
        /// The key is hidden in the message of the cause of the error and in
        /// the log, for the request and for one in the recovery period after
        /// it, whether the transport throws at once, later, or while the body
        /// is read. A failure that is not a cancellation is the same object in
        /// the error where it is thrown at once or later.
        /// </summary>
        [DataTestMethod]
        [DataRow(EscapedKey)]
        [DataRow("SECRET%2FA%2BB%3DKEY9")]
        public void TransportFailure_LicenseKey_Hidden(string sent)
        {
            foreach (var way in new[] { "later", "at once", "body" })
            {
                foreach (var failure in Failures(sent))
                {
                    var inner = failure.InnerException;
                    var innerText = inner?.Message;
                    _handler.Failure = null;
                    var handler = new FailingHandler(_handler);
                    var engine = BuildToRecover(handler, EscapedKey);
                    _handler.Failure = way == "later" ? failure : null;
                    handler.Failure = way == "at once" ? failure : null;
                    handler.Body =
                        way == "body" ? new BrokenContent(failure) : null;

                    var error = Assert.ThrowsExactly<AggregateException>(
                        () => ProcessOnce(engine));

                    var cause = ((AggregateException)error.InnerException
                        .InnerException).InnerException;
                    if (failure is OperationCanceledException)
                    {
                        // The canceled task gives an exception of its own.
                        Assert.IsInstanceOfType<TaskCanceledException>(cause);
                    }
                    else if (way != "body")
                    {
                        Assert.AreSame(failure, cause);
                        StringAssert.StartsWith(cause.Message, "Failed");
                    }
                    Assert.DoesNotContain("KEY9", cause.Message);
                    Assert.AreSame(inner, failure.InnerException);
                    Assert.AreEqual(innerText, inner?.Message);
                    // The recovery period repeats the failure.
                    Assert.ThrowsExactly<AggregateException>(
                        () => ProcessOnce(engine));
                    AssertHoldNoKey(null);
                }
            }
        }

        /// <summary>
        /// The sealed result is hidden in the message of the exception the
        /// caller gets, whether the transport throws at once, later, or while
        /// the body is read.
        /// </summary>
        [DataTestMethod]
        [DataRow("SEALED/result+77")]
        [DataRow("SEALED%2Fresult%2B77")]
        public void TransportFailure_SealedResult_Hidden(string sent)
        {
            foreach (var way in new[] { "later", "at once", "body" })
            {
                foreach (var failure in Failures(sent))
                {
                    _handler.Failure = null;
                    var handler = new FailingHandler(_handler);
                    var engine = BuildToRecover(handler, EscapedKey);
                    _handler.Failure = way == "later" ? failure : null;
                    handler.Failure = way == "at once" ? failure : null;
                    handler.Body =
                        way == "body" ? new BrokenContent(failure) : null;

                    var error = CauseWith(engine, "SEALED/result+77");

                    var cause = ((AggregateException)error.InnerException)
                        .InnerException;
                    Assert.DoesNotContain("SEALED", cause.Message);
                    Assert.DoesNotContain("77", cause.Message);
                }
            }
        }

        /// <summary>
        /// An answer that arrives and whose text then cannot be read gives an
        /// exception of .NET's, with the sealed result hidden in its message.
        /// </summary>
        [TestMethod]
        public void AnswerCannotBeRead_SealedResultHidden()
        {
            var handler = new FailingHandler(_handler);
            var engine = BuildToRecover(handler, EscapedKey);
            var body = new StringContent("{}");
            body.Headers.Remove("Content-Type");
            body.Headers.TryAddWithoutValidation(
                "Content-Type", "application/json; charset=none-such");
            handler.Body = body;

            var error = CauseWith(engine, "character set");

            var cause = ((AggregateException)error).InnerExceptions.Single();
            Assert.IsInstanceOfType<InvalidOperationException>(cause);
            StringAssert.Contains(cause.Message, "(hidden)");
            Assert.DoesNotContain("character set", cause.Message);
        }

        private FlowElements.CloudRequestEngine BuildToRecover(
            HttpMessageHandler handler, string key) =>
            new CloudRequestEngineBuilder(_loggers, new HttpClient(handler))
                .SetLicenseKey(key)
                .SetRequestedProperties(new List<string> { Properties })
                .SetFailuresToEnterRecovery(1)
                .Build();

        /// <summary>
        /// A transport failure while an engine is built is logged without
        /// the key.
        /// </summary>
        [TestMethod]
        public void Build_TransportFailure_LoggedWithoutLicenseKey()
        {
            _handler.Failure = new HttpRequestException("Failed " + EscapedKey);

            BuildWithKey(EscapedKey);

            Assert.IsTrue(_loggers.Logger.Entries
                .Any(e => e.Contains("Failed (hidden)")));
            AssertHoldNoKey(null);
        }

        /// <summary>
        /// An exception of the caller's transport without the key is the
        /// same object in the error.
        /// </summary>
        [TestMethod]
        public void TransportFailure_WithoutLicenseKey_IsTheSameObject()
        {
            foreach (var failure in Failures("refused")
                .Where(f => f is OperationCanceledException == false))
            {
                _handler.Failure = null;
                var engine = BuildWithKey(EscapedKey);
                _handler.Failure = failure;

                var error = Assert.ThrowsExactly<AggregateException>(
                    () => ProcessOnce(engine));

                Assert.AreSame(failure, ((AggregateException)error
                    .InnerException.InnerException).InnerException);
            }
        }

        /// <summary>
        /// The warning about Evidence that conflicts holds no key, and
        /// neither does what the engine prints.
        /// </summary>
        [TestMethod]
        public void ConflictWarningAndPrinting_HoldNoLicenseKey()
        {
            using (var engine = BuildWithKey(EscapedKey))
            using (var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(engine).Build())
            {
                var data = pipeline.CreateFlowData();
                data.AddEvidence("server.x-name", EscapedKey);
                data.AddEvidence("header.x-name", EscapedKey);
                data.Process();

                Assert.DoesNotContain("KEY9", engine.ToString());
            }
            var warning = _loggers.Logger.Entries
                .Single(e => e.Contains("evidence conflicts"));
            StringAssert.Contains(
                warning,
                "'header.x-name' evidence conflicts with 'server.x-name'");
            Assert.DoesNotContain("KEY9", warning);
        }

        /// <summary>
        /// The License Key is left out of the warning's keys too.
        /// </summary>
        [TestMethod]
        public void ConflictWarning_KeyHiddenInAName()
        {
            using (var engine = BuildWithKey(EscapedKey))
            using (var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(engine).Build())
            {
                var data = pipeline.CreateFlowData();
                data.AddEvidence("cookie.51D_" + EscapedKey, "1");
                data.AddEvidence("header.51D_" + EscapedKey, "2");
                data.Process();
            }
            StringAssert.Contains(
                _loggers.Logger.Entries
                    .Single(e => e.Contains("evidence conflicts")),
                "'header.51D_(hidden)' evidence conflicts with " +
                "'cookie.51D_(hidden)'");
        }

        private static Dictionary<string, string> Fields(string body)
        {
            return body.Split('&')
                .Select(p => p.Split('=', 2))
                .ToDictionary(
                    p => WebUtility.UrlDecode(p[0]),
                    p => WebUtility.UrlDecode(p[1]));
        }

        private IEnumerable<string> DataBodies()
        {
            return _handler.Requests
                .Select((r, i) => new { r, b = _handler.Bodies[i] })
                .Where(x => x.r.Method == HttpMethod.Post &&
                    x.r.RequestUri.Segments.Last() == Constants.DATA_FILENAME)
                .Select(x => x.b);
        }

        /// <summary>
        /// The one accessible properties request, with its body.
        /// </summary>
        private (HttpRequestMessage Request, string Body) Discovery()
        {
            return _handler.Requests
                .Select((r, i) => (r, _handler.Bodies[i]))
                .Single(x => x.r.RequestUri.Segments.Last() ==
                    Constants.PROPERTIES_FILENAME);
        }

        /// <summary>
        /// The rows of the table in the specification, where a blank value
        /// counts as absent.
        /// </summary>
        [TestMethod]
        [DataRow(ResourceKey, null, null, true, DisplayName = "Resource key")]
        [DataRow(ResourceKey, LicenseKey, null, true,
            DisplayName = "Resource and license keys")]
        [DataRow(null, LicenseKey, Properties, true,
            DisplayName = "License key and properties")]
        [DataRow(null, LicenseKey, null, false,
            DisplayName = "License key alone")]
        [DataRow(ResourceKey, null, Properties, true,
            DisplayName = "Resource key and properties")]
        [DataRow(ResourceKey, LicenseKey, Properties, true,
            DisplayName = "All three")]
        [DataRow(null, null, Properties, false,
            DisplayName = "Properties alone")]
        [DataRow(null, null, null, false, DisplayName = "Nothing")]
        [DataRow("  ", " \n", Properties, false,
            DisplayName = "Blank keys count as absent")]
        public void Build_Combinations(
            string resourceKey,
            string licenseKey,
            string properties,
            bool valid)
        {
            var builder = NewBuilder()
                .SetResourceKey(resourceKey)
                .SetLicenseKey(licenseKey);
            if (properties != null)
            {
                builder.SetRequestedProperties(
                    new List<string> { properties });
            }

            if (valid)
            {
                Assert.IsNotNull(builder.Build());
            }
            else
            {
                Assert.ThrowsExactly<PipelineConfigurationException>(
                    () => builder.Build());
                Assert.IsEmpty(_handler.Requests,
                    "A refused build must send no request.");
            }
        }

        /// <summary>
        /// Each refusal explains why the combination cannot work, and no
        /// message holds a key.
        /// </summary>
        [TestMethod]
        public void Build_Refusals_ExplainWhy()
        {
            var none = Assert.ThrowsExactly<PipelineConfigurationException>(
                () => NewBuilder().Build());
            StringAssert.Contains(none.Message, "401");

            var noList = Assert.ThrowsExactly<PipelineConfigurationException>(
                () => NewBuilder().SetLicenseKey(LicenseKey).Build());
            StringAssert.Contains(noList.Message, "400");
            StringAssert.Contains(noList.Message, "SetRequestedProperties");

            foreach (var e in new[] { none, noList })
            {
                Assert.DoesNotContain(LicenseKey, e.Message);
                Assert.DoesNotContain(ResourceKey, e.Message);
            }
        }

        /// <summary>
        /// A license key alone posts the license key and the property list
        /// and no resource key. Discovery posts the license key in the body
        /// of the accessible properties request, and no URL holds a key.
        /// </summary>
        [TestMethod]
        public void Process_LicenseKeyAlone_SendsLicenseAndValues()
        {
            var engine = NewBuilder()
                .SetLicenseKey(LicenseKey)
                .SetRequestedProperties(new List<string>
                    { "Device.IsMobile", " device.iscrawler ", "" })
                .Build();

            Assert.IsNotEmpty(engine.PublicProperties);
            Assert.IsNotNull(engine.EvidenceKeyFilter);
            var discovery = Discovery();
            Assert.AreEqual(HttpMethod.Post, discovery.Request.Method);
            Assert.AreEqual(string.Empty, discovery.Request.RequestUri.Query);
            var discoveryFields = Fields(discovery.Body);
            Assert.AreEqual(LicenseKey, discoveryFields["license"]);
            Assert.IsFalse(discoveryFields.ContainsKey("resource"));
            Assert.AreEqual(1, _handler.Requests.Count(r =>
                r.RequestUri.Segments.Last() ==
                    Constants.EVIDENCE_KEYS_FILENAME));

            ProcessOnce(engine);

            var fields = Fields(DataBodies().Single());
            Assert.AreEqual(LicenseKey, fields["license"]);
            Assert.AreEqual("Device.IsMobile,device.iscrawler",
                fields["values"]);
            Assert.IsFalse(fields.ContainsKey("resource"));
            Assert.AreEqual("iPhone", fields["User-Agent"]);
            Assert.AreEqual(Constants.DATA_ENDPOINT_DEFAULT,
                _handler.Requests.Single(r =>
                    r.Method == HttpMethod.Post &&
                    r.RequestUri.Segments.Last() ==
                        Constants.DATA_FILENAME)
                .RequestUri.ToString());
            Assert.IsFalse(_handler.Requests.Any(r =>
                r.RequestUri.ToString().Contains(LicenseKey)),
                "The license key must never appear in a URL.");
        }

        /// <summary>
        /// The smallest cloud pipeline builder the base class allows.
        /// </summary>
        private sealed class TestCloudPipelineBuilder :
            CloudPipelineBuilderBase<TestCloudPipelineBuilder>
        {
            public TestCloudPipelineBuilder(
                ILoggerFactory loggerFactory,
                HttpClient httpClient)
                : base(loggerFactory, httpClient)
            {
            }
        }

        /// <summary>
        /// A cloud pipeline builder passes its license key and requested
        /// properties to the Cloud Request Engine it builds.
        /// </summary>
        [TestMethod]
        public void Process_PipelineBuilder_SendsLicenseAndValues()
        {
            using (var pipeline = new TestCloudPipelineBuilder(
                    _loggers, new HttpClient(_handler))
                .SetLicenseKey(LicenseKey)
                .SetRequestedProperties(new[] { "Device.IsMobile" })
                .SetRequestedProperties(new[] { "device.iscrawler" })
                .Build())
            {
                var data = pipeline.CreateFlowData();
                data.AddEvidence("query.User-Agent", "iPhone");
                data.Process();
            }

            var fields = Fields(DataBodies().Single());
            Assert.AreEqual(LicenseKey, fields["license"]);
            Assert.AreEqual("Device.IsMobile,device.iscrawler",
                fields["values"]);
            Assert.IsFalse(fields.ContainsKey("resource"));
        }

        /// <summary>
        /// A resource key with requested properties and no license key
        /// sends the list beside the resource key, because the cloud service
        /// adds the requested properties to those the resource key carries.
        /// Discovery is the same as for a resource key alone.
        /// </summary>
        [TestMethod]
        public void Process_ResourceKeyAndProperties_SendsResourceAndValues()
        {
            var engine = NewBuilder()
                .SetResourceKey(ResourceKey)
                .SetRequestedProperties(
                    new List<string> { "Device.HardwareVendor" })
                .Build();

            var discovery = Discovery();
            Assert.AreEqual(HttpMethod.Get, discovery.Request.Method);
            Assert.AreEqual("?resource=" + ResourceKey,
                discovery.Request.RequestUri.Query);

            ProcessOnce(engine);

            var fields = Fields(DataBodies().Single());
            Assert.AreEqual(ResourceKey, fields["resource"]);
            Assert.AreEqual("Device.HardwareVendor", fields["values"]);
            Assert.IsFalse(fields.ContainsKey("license"));
        }

        /// <summary>
        /// A license key that arrives with a trailing newline is trimmed.
        /// </summary>
        [TestMethod]
        public void Process_LicenseKeyWithNewline_Trimmed()
        {
            var engine = NewBuilder()
                .SetLicenseKey(LicenseKey + "\n")
                .SetRequestedProperties(new List<string> { Properties })
                .Build();

            ProcessOnce(engine);

            Assert.AreEqual(LicenseKey, Fields(DataBodies().Single())["license"]);
        }

        /// <summary>
        /// A license key beside a resource key is sent with it, on the
        /// data request and in the body of the accessible properties
        /// request, so discovery finds the products the license adds.
        /// </summary>
        [TestMethod]
        public void Process_ResourceAndLicenseKeys_BothSent()
        {
            var engine = NewBuilder()
                .SetResourceKey(ResourceKey)
                .SetLicenseKey(LicenseKey)
                .Build();

            var discovery = Discovery();
            Assert.AreEqual(HttpMethod.Post, discovery.Request.Method);
            Assert.AreEqual(string.Empty, discovery.Request.RequestUri.Query);
            var discoveryFields = Fields(discovery.Body);
            Assert.AreEqual(ResourceKey, discoveryFields["resource"]);
            Assert.AreEqual(LicenseKey, discoveryFields["license"]);

            ProcessOnce(engine);

            var fields = Fields(DataBodies().Single());
            Assert.AreEqual(ResourceKey, fields["resource"]);
            Assert.AreEqual(LicenseKey, fields["license"]);
            Assert.IsFalse(fields.ContainsKey("values"));
        }

        /// <summary>
        /// A resource key, a license key and requested properties are all
        /// sent, because the cloud service answers with what the resource
        /// key carries plus the requested properties the license grants.
        /// No URL holds the license key.
        /// </summary>
        [TestMethod]
        public void Process_AllThree_SendsResourceLicenseAndValues()
        {
            var engine = NewBuilder()
                .SetResourceKey(ResourceKey)
                .SetLicenseKey(LicenseKey)
                .SetRequestedProperties(
                    new List<string> { "IP.RegisteredName" })
                .Build();

            var discoveryFields = Fields(Discovery().Body);
            Assert.AreEqual(ResourceKey, discoveryFields["resource"]);
            Assert.AreEqual(LicenseKey, discoveryFields["license"]);

            ProcessOnce(engine);

            var fields = Fields(DataBodies().Single());
            Assert.AreEqual(ResourceKey, fields["resource"]);
            Assert.AreEqual(LicenseKey, fields["license"]);
            Assert.AreEqual("IP.RegisteredName", fields["values"]);
            Assert.IsFalse(_handler.Requests.Any(r =>
                r.RequestUri.ToString().Contains(LicenseKey)),
                "The license key must never appear in a URL.");
        }

        /// <summary>
        /// Properties set with SetProperties are not sent, as before, so a
        /// configuration that lists them keeps the answer it had. A license
        /// key with only those properties is refused.
        /// </summary>
        [TestMethod]
        public void Process_SetProperties_NotSent()
        {
            var engine = NewBuilder()
                .SetResourceKey(ResourceKey)
                .SetProperties(new List<string> { "IsMobile", "DeviceId" })
                .Build();

            ProcessOnce(engine);

            var fields = Fields(DataBodies().Single());
            Assert.AreEqual(ResourceKey, fields["resource"]);
            Assert.IsFalse(fields.ContainsKey("values"));
            Assert.IsFalse(_loggers.Logger.Entries
                .Any(e => e.Contains("did not return")));

            Assert.ThrowsExactly<PipelineConfigurationException>(
                () => NewBuilder()
                    .SetLicenseKey(LicenseKey)
                    .SetProperties(new List<string> { Properties })
                    .Build());
        }

        /// <summary>
        /// A resource key is sent as it always was, with no property list,
        /// and its accessible properties are requested.
        /// </summary>
        [TestMethod]
        public void Process_ResourceKey_Unchanged()
        {
            var engine = NewBuilder().SetResourceKey(ResourceKey).Build();

            Assert.IsNotEmpty(engine.PublicProperties);
            ProcessOnce(engine);

            var fields = Fields(DataBodies().Single());
            Assert.AreEqual(ResourceKey, fields["resource"]);
            Assert.IsFalse(fields.ContainsKey("license"));
            Assert.IsFalse(fields.ContainsKey("values"));
            Assert.IsTrue(_handler.Requests.Any(r =>
                r.Method == HttpMethod.Get &&
                r.RequestUri.Query == "?resource=" + ResourceKey));
        }

        /// <summary>
        /// A property missing from the answer is reported once, ignoring
        /// letter case, and a property present with a null value counts as
        /// answered. The request still succeeds.
        /// </summary>
        [TestMethod]
        public void Process_PropertyDropped_ReportedOnce()
        {
            var engine = NewBuilder()
                .SetLicenseKey(LicenseKey)
                .SetRequestedProperties(new List<string>
                {
                    "Device.IsMobile", "device.iscrawler", "device.hardwarename",
                })
                .Build();

            Assert.AreEqual(AnswerBody, ProcessOnce(engine));
            ProcessOnce(engine);

            var warnings = _loggers.Logger.Entries
                .Where(e => e.Contains("did not return")).ToList();
            Assert.HasCount(1, warnings);
            StringAssert.Contains(warnings[0], "device.hardwarename");
            StringAssert.Contains(warnings[0], "not covered by the keys");
            Assert.DoesNotContain("device.iscrawler", warnings[0]);
            Assert.DoesNotContain("device.ismobile", warnings[0]);
        }

        /// <summary>
        /// With a resource key, requested properties and no license key,
        /// a property no licence grants is answered as null, so a name
        /// the answer leaves out is not a property. The report says so,
        /// and names no license key, because none was given.
        /// </summary>
        [TestMethod]
        public void Process_ResourceKeyNameNotAnswered_ReportedAsNotAProperty()
        {
            var engine = NewBuilder()
                .SetResourceKey(ResourceKey)
                .SetRequestedProperties(new List<string>
                {
                    "Device.IsMobile", "device.notaproperty",
                })
                .Build();

            Assert.AreEqual(AnswerBody, ProcessOnce(engine));
            ProcessOnce(engine);

            var warnings = _loggers.Logger.Entries
                .Where(e => e.Contains("did not return")).ToList();
            Assert.HasCount(1, warnings);
            StringAssert.Contains(warnings[0], "device.notaproperty");
            StringAssert.Contains(warnings[0], "not properties");
            Assert.DoesNotContain("license", warnings[0]);
            Assert.DoesNotContain("not covered", warnings[0]);
        }

        /// <summary>
        /// A name given twice in different letter cases is sent once,
        /// as it was first given, because the cloud service reads
        /// property names without regard to case.
        /// </summary>
        [TestMethod]
        public void Process_NameGivenTwice_SentOnceAsFirstGiven()
        {
            var engine = NewBuilder()
                .SetLicenseKey(LicenseKey)
                .SetRequestedProperties(new List<string>
                {
                    "Device.IsMobile", "device.ismobile", "device.iscrawler",
                })
                .Build();

            ProcessOnce(engine);

            Assert.AreEqual("Device.IsMobile,device.iscrawler",
                Fields(DataBodies().Single())["values"]);
        }

        /// <summary>
        /// No log entry or exception message, from the build, a good
        /// request or a failed one, holds the license key.
        /// </summary>
        [TestMethod]
        public void Logs_NeverHoldLicenseKey()
        {
            var engine = NewBuilder()
                .SetLicenseKey(LicenseKey)
                .SetRequestedProperties(
                    new List<string> { Properties, "device.other" })
                .Build();
            ProcessOnce(engine);

            _handler.DataStatus = HttpStatusCode.InternalServerError;
            _handler.DataAnswer = "{\"status\":\"failure\"}";
            Exception failure = null;
            try
            {
                ProcessOnce(engine);
            }
            catch (Exception ex)
            {
                failure = ex;
            }

            Assert.IsNotNull(failure, "The failed request should throw.");
            StringAssert.Contains(failure.ToString(), "InternalServerError",
                "The failure should be the cloud service's answer.");
            Assert.DoesNotContain(LicenseKey, failure.ToString());
            Assert.IsNotEmpty(_loggers.Logger.Entries);
            foreach (var entry in _loggers.Logger.Entries)
            {
                Assert.DoesNotContain(LicenseKey, entry);
            }
        }
    }
}
