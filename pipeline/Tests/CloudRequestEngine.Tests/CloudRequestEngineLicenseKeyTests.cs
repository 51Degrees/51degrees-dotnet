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
                var last = request.RequestUri.Segments.Last()
                    .ToLowerInvariant();
                string content;
                var status = HttpStatusCode.OK;
                if (last == Constants.EVIDENCE_KEYS_FILENAME)
                {
                    content = "[\"query.user-agent\"]";
                }
                else if (last == Constants.PROPERTIES_FILENAME)
                {
                    content = "{\"Products\":{\"device\":{\"DataTier\":" +
                        "\"CloudV4Free\",\"Properties\":[{\"Name\":" +
                        "\"IsMobile\",\"Type\":\"Boolean\",\"Category\":" +
                        "\"Device\",\"DelayExecution\":false}]}}}";
                }
                else
                {
                    content = DataAnswer;
                    status = DataStatus;
                }
                return new HttpResponseMessage(status)
                {
                    Content = new StringContent(content),
                };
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
        /// No value and no reason in the response holds any part of a
        /// License Key the cloud repeats, as written, in lower case or
        /// escaped by JSON or for a URL.
        /// </summary>
        [DataTestMethod]
        [DataRow("SECRET+KEY123")]
        [DataRow("secret+key123")]
        [DataRow("SECRET\\u002BKEY123")]
        [DataRow("SECRET%2BKEY123")]
        public void Process_AnswerRepeatsLicenseKey_KeyHidden(string sent)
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
        public void Process_AnswerRepeatsOneKeyOfSeveral_KeyHidden(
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
        /// A page can guess the words around the License Key in an answer
        /// and send them with part of the key as its sealed result. No part
        /// of the key is left where the two overlap or touch.
        /// </summary>
        [DataTestMethod]
        [DataRow("4 for this account of yours, sorry", "The license key (hidden)")]
        [DataRow("The license key T", "(hidden) for this account of yours, sorry")]
        [DataRow("NOTREAL", "The license key (hidden) for this account of yours, sorry")]
        [DataRow(" for this account of yours, sorry", "The license key (hidden)")]
        public void HiddenText_ValueOverlapsKey_NoPartLeft(
            string sealedResult, string expected)
        {
            const string key = "TESTKEYNOTREALABCDEFGH1234";
            Assert.AreEqual(expected, HiddenText.Hide(
                "The license key " + key + " for this account of yours, sorry",
                new[] { sealedResult, key }));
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
        /// A sealed result comes from the browser, so it can be anything. A
        /// million characters are hidden with the key, in good time. The
        /// limit leaves room for a busy machine.
        /// </summary>
        [DataTestMethod]
        [DataRow("Ab1.", 250000, "")]
        [DataRow("+", 1000000, "")]
        [DataRow("a", 500000, "b")]
        public void HiddenText_MillionCharacters_HiddenSoon(
            string part, int count, string middle)
        {
            var half = string.Concat(Enumerable.Repeat(part, count));
            var sealedResult =
                middle.Length > 0 ? half + middle + half : half;
            var almost = " " + new string('a', 1000000);
            var watch = System.Diagnostics.Stopwatch.StartNew();

            var hidden = HiddenText.Hide(
                "Refused secret+key123 and " + sealedResult + almost,
                new[] { sealedResult, "SECRET+KEY123" });

            Assert.IsTrue(
                watch.Elapsed < TimeSpan.FromSeconds(5), $"{watch.Elapsed}");
            // Compared first, so a failure does not print the whole text.
            Assert.IsTrue(
                hidden == "Refused (hidden) and (hidden)" + almost);
        }

        /// <summary>
        /// A response without the License Key is kept as it came, spaces and
        /// numbers included, even where it has the longest part of it.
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
