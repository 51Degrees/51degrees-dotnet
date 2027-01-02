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

using FiftyOne.Common.TestHelpers;
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FailHandling.Facade;
using FiftyOne.Pipeline.Core.FailHandling.Recovery;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Moq.Protected;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.CloudRequestEngine.Tests
{
    [TestClass]
    public class CloudRequestEngineTests
    {
        HttpClient _httpClient;
        private static ILoggerFactory _loggerFactory = new LoggerFactory();
        private Mock<HttpMessageHandler> _handlerMock;

        private Uri expectedUri = new Uri("https://cloud.51degrees.com/api/v4/json");

        private string _jsonResponse = "{\"device\":{\"value\":\"1\"}}";
        private HttpStatusCode _jsonResponseStatus = HttpStatusCode.OK;
        // When set, the mocked JSON answer waits for it, so a test can
        // hold the cloud service's answer back.
        private ManualResetEventSlim _jsonResponseGate;
        // How long the tests that use the gate wait for a step before it
        // reads as a hang.
        private const int HangGuardSeconds = 60;
        private const int HangGuardMs = HangGuardSeconds * 1000;
        private string _evidenceKeysResponse = "[\"query.User-Agent\"]";
        private HttpStatusCode _evidenceKeysResponseStatus = HttpStatusCode.OK;
        private string _accessiblePropertiesResponse =
            "{\"Products\": {\"device\": {\"DataTier\": \"tier\",\"Properties\": [{\"Name\": \"value\",\"Type\": \"String\",\"Category\": \"Device\"}]}}}";
        private HttpStatusCode _accessiblePropertiesResponseStatus = HttpStatusCode.OK;

        /// <summary>
        /// Seconds a request to the cloud service may take. The default of
        /// 2 seconds is short for a first request from a machine that has
        /// not yet connected to the service.
        /// </summary>
        private const int _cloudTimeoutSeconds = 10;


        /// <summary>
        /// Test cloud request engine adds correct information to post request
        /// and returns the response in the ElementData
        /// </summary>
        [TestMethod]
        public void Process()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";
            ConfigureMockedClient(r =>
                r.Content.ReadAsStringAsync(TestContext.CancellationToken).Result.Contains($"resource={resourceKey}") // content contains resource key
                && r.Content.ReadAsStringAsync(TestContext.CancellationToken).Result.Contains($"User-Agent={userAgent}") // content contains licenseKey
            );

            var engine = new CloudRequestEngineBuilder(
                _loggerFactory, 
                _httpClient)
                .SetResourceKey(resourceKey)
                .Build();

            using (var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build())
            {
                var data = pipeline.CreateFlowData();
                data.AddEvidence("query.User-Agent", userAgent);

                data.Process();

                var result = data.GetFromElement(engine).JsonResponse;
                Assert.AreEqual("{\"device\":{\"value\":\"1\"}}", result);

                var obj = JsonNode.Parse(result);
                Assert.AreEqual(1, int.Parse(
                    (string)obj["device"]["value"],
                    CultureInfo.InvariantCulture));
            }

            _handlerMock.Protected().Verify(
               "SendAsync",
               Times.Exactly(1), // we expected a single external request
               ItExpr.Is<HttpRequestMessage>(req =>
                  req.Method == HttpMethod.Post  // we expected a POST request
                  && req.RequestUri == expectedUri // to this uri
               ),
               ItExpr.IsAny<CancellationToken>()
            );
        }

        /// <summary>
        /// The engine sends only the Evidence the cloud accepts, never
        /// 'resource', 'license', 'licence' or 'values' from Evidence, as the
        /// Processing section of cloud-request-engine.md says. Other
        /// Evidence is sent with the usual precedence.
        /// </summary>
        [TestMethod]
        public void Evidence_ResourceLicenseValuesLeftOut()
        {
            string resourceKey = "resource_key";
            string licenseKey = "license_key";
            string capturedContent = null;

            _handlerMock = new Mock<HttpMessageHandler>(MockBehavior.Strict);
            _handlerMock
               .Protected()
               .Setup<Task<HttpResponseMessage>>(
                  "SendAsync",
                  ItExpr.Is<HttpRequestMessage>(r =>
                      r.RequestUri.AbsolutePath.ToLower().EndsWith("json")),
                  ItExpr.IsAny<CancellationToken>())
               .ReturnsAsync((HttpRequestMessage req, CancellationToken ct) =>
               {
                   capturedContent = req.Content.ReadAsStringAsync(
                       TestContext.CancellationToken).Result;
                   return new HttpResponseMessage()
                   {
                       StatusCode = _jsonResponseStatus,
                       Content = new StringContent(_jsonResponse),
                   };
               });
            _handlerMock
               .Protected()
               .Setup<Task<HttpResponseMessage>>(
                  "SendAsync",
                  ItExpr.Is<HttpRequestMessage>(r =>
                      r.RequestUri.AbsolutePath.ToLower().EndsWith("evidencekeys")),
                  ItExpr.IsAny<CancellationToken>())
               .ReturnsAsync(() => new HttpResponseMessage()
               {
                   StatusCode = _evidenceKeysResponseStatus,
                   Content = new StringContent(_evidenceKeysResponse),
               });
            _handlerMock
               .Protected()
               .Setup<Task<HttpResponseMessage>>(
                  "SendAsync",
                  ItExpr.Is<HttpRequestMessage>(r =>
                      r.RequestUri.AbsolutePath.ToLower().EndsWith("accessibleproperties")),
                  ItExpr.IsAny<CancellationToken>())
               .ReturnsAsync(() => new HttpResponseMessage()
               {
                   StatusCode = _accessiblePropertiesResponseStatus,
                   Content = new StringContent(_accessiblePropertiesResponse),
               });

            _httpClient = new HttpClient(_handlerMock.Object);
            var engine = new CloudRequestEngineBuilder(
                _loggerFactory,
                _httpClient)
                .SetResourceKey(resourceKey)
                .SetLicenseKey(licenseKey)
                .Build();

            using (var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine).Build())
            {
                var data = pipeline.CreateFlowData();
                data.AddEvidence("query.Resource", "evidence_resource");
                data.AddEvidence("query.LICENSE", "evidence_license");
                data.AddEvidence("query.Licence", "evidence_licence");
                data.AddEvidence("query.Values", "evidence_values");
                data.AddEvidence("header.resource", "header_resource");
                data.AddEvidence("cookie.License", "cookie_license");
                data.AddEvidence("query.51D_other", "query_other");
                data.AddEvidence("header.51D_other", "header_other");
                data.AddEvidence("cookie.51D_cookie-only", "cookie_only");
                data.Process();
            }

            var fields = capturedContent.Split('&')
                .Select(p => p.Split(new[] { '=' }, 2))
                .ToList();
            var names = fields.Select(f => f[0]).ToList();

            Assert.AreEqual(1, names.Count(n => n == "resource"));
            Assert.AreEqual(1, names.Count(n => n == "license"));
            Assert.AreEqual(1, names.Count(n => n == "51D_other"));
            Assert.IsFalse(names.Any(n =>
                n.Equals("values", StringComparison.OrdinalIgnoreCase) ||
                n.Equals("licence", StringComparison.OrdinalIgnoreCase)));
            Assert.IsFalse(names.Any(n => n != "resource" &&
                n.Equals("resource", StringComparison.OrdinalIgnoreCase)));
            Assert.IsFalse(names.Any(n => n != "license" &&
                n.Equals("license", StringComparison.OrdinalIgnoreCase)));
            Assert.AreEqual(resourceKey,
                fields.Single(f => f[0] == "resource")[1]);
            Assert.AreEqual(licenseKey,
                fields.Single(f => f[0] == "license")[1]);
            Assert.DoesNotContain("evidence_", capturedContent);
            Assert.DoesNotContain("header_resource", capturedContent);
            Assert.DoesNotContain("cookie_license", capturedContent);
            Assert.AreEqual("query_other",
                fields.Single(f => f[0] == "51D_other")[1]);
            Assert.AreEqual("cookie_only",
                fields.Single(f => f[0] == "51D_cookie-only")[1]);
        }

        /// <summary>
        /// Verify that nested evidence keys like 'query.id.usage' preserve
        /// the full suffix 'id.usage' rather than just the last segment 'usage'.
        /// The cloud service lists the key, so the engine accepts it.
        /// </summary>
        [TestMethod]
        public void EvidenceNestedKey_PreservesFullSuffix()
        {
            string resourceKey = "resource_key";
            string nestedKey = "query.id.usage";
            string value = "test123";
            string capturedContent = null;
            _evidenceKeysResponse = "[\"query.id.usage\"]";

            // Set up mock to capture the request content
            _handlerMock = new Mock<HttpMessageHandler>(MockBehavior.Strict);
            
            // Set up the JSON response - capture content for later assertion
            _handlerMock
               .Protected()
               .Setup<Task<HttpResponseMessage>>(
                  "SendAsync",
                  ItExpr.Is<HttpRequestMessage>(r =>
                      r.RequestUri.AbsolutePath.ToLower().EndsWith("json")),
                  ItExpr.IsAny<CancellationToken>()
               )
               .ReturnsAsync((HttpRequestMessage req, CancellationToken ct) =>
               {
                   // Capture the content for assertion
                   capturedContent = req.Content.ReadAsStringAsync(TestContext.CancellationToken).Result;
                   return new HttpResponseMessage()
                   {
                       StatusCode = _jsonResponseStatus,
                       Content = new StringContent(_jsonResponse),
                   };
               })
               .Verifiable();

            // Set up the evidencekeys response
            _handlerMock
               .Protected()
               .Setup<Task<HttpResponseMessage>>(
                  "SendAsync",
                  ItExpr.Is<HttpRequestMessage>(r =>
                      r.RequestUri.AbsolutePath.ToLower().EndsWith("evidencekeys")),
                  ItExpr.IsAny<CancellationToken>()
               )
               .ReturnsAsync(() => new HttpResponseMessage()
               {
                   StatusCode = _evidenceKeysResponseStatus,
                   Content = new StringContent(_evidenceKeysResponse),
               })
               .Verifiable();

            // Set up the accessibleproperties response
            _handlerMock
               .Protected()
               .Setup<Task<HttpResponseMessage>>(
                  "SendAsync",
                  ItExpr.Is<HttpRequestMessage>(r =>
                      r.RequestUri.AbsolutePath.ToLower().EndsWith("accessibleproperties")),
                  ItExpr.IsAny<CancellationToken>()
               )
               .ReturnsAsync(() => new HttpResponseMessage()
               {
                   StatusCode = _accessiblePropertiesResponseStatus,
                   Content = new StringContent(_accessiblePropertiesResponse),
               })
               .Verifiable();

            _httpClient = new HttpClient(_handlerMock.Object);

            var engine = new CloudRequestEngineBuilder(
                _loggerFactory,
                _httpClient)
                .SetResourceKey(resourceKey)
                .Build();

            using (var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build())
            {
                var data = pipeline.CreateFlowData();
                data.AddEvidence(nestedKey, value);
                data.Process();
            }

            // The key should be "id.usage" (everything after the first dot), not just "usage"
            Assert.Contains(
                "id.usage=test123",
                capturedContent,
                $"The nested key 'query.id.usage' should produce suffix 'id.usage', not just 'usage'.");
        }

        /// <summary>
        /// The cloud service treats a request whose own HTTP User-Agent
        /// header names a browser as a browser page, and gives such a
        /// request no 51Did until the page has sent back the results of
        /// every snippet it was given. A server calling the cloud must
        /// therefore pass the end user's User-Agent as the 'user-agent'
        /// form parameter and never in its own User-Agent header, so that
        /// the 51Did is created on the first call. This test pins both
        /// halves for 'header.user-agent' and 'query.user-agent' evidence.
        /// </summary>
        [TestMethod]
        [DataRow("header.user-agent")]
        [DataRow("query.user-agent")]
        public void Process_EndUserAgent_NotSentInUserAgentHeader(
            string evidenceKey)
        {
            const string browserUserAgent =
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " +
                "AppleWebKit/537.36 (KHTML, like Gecko) " +
                "Chrome/139.0.0.0 Safari/537.36";
            HttpRequestMessage jsonRequest = null;
            string jsonContent = null;
            ConfigureMockedClient(r =>
            {
                if (r.RequestUri.AbsolutePath.ToLower().EndsWith("json"))
                {
                    jsonRequest = r;
                    jsonContent = r.Content.ReadAsStringAsync(
                        TestContext.CancellationToken).Result;
                }
                return true;
            });

            var engine = new CloudRequestEngineBuilder(
                _loggerFactory,
                _httpClient)
                .SetResourceKey("resource_key")
                .Build();

            using (var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine)
                .Build())
            {
                var data = pipeline.CreateFlowData();
                data.AddEvidence(evidenceKey, browserUserAgent);
                data.AddEvidence("query.id.usage", "non-marketing");
                data.Process();
            }

            Assert.IsNotNull(jsonRequest,
                "the engine must have sent a request to the json endpoint");
            var sentUserAgent = jsonRequest.Headers.TryGetValues(
                "User-Agent", out var values)
                ? string.Join(" ", values)
                : string.Empty;
            Assert.DoesNotContain(
                "Mozilla",
                sentUserAgent,
                "the end user's User-Agent must not be sent in the HTTP " +
                "User-Agent header, because the cloud then treats the " +
                "server as a browser page and creates no 51Did on the " +
                $"first call. The header sent was '{sentUserAgent}'.");
            var sentParameter = jsonContent
                .Split('&')
                .Select(p => p.Split('='))
                .Where(p => p[0] == "user-agent")
                .Select(p => WebUtility.UrlDecode(p[1]))
                .SingleOrDefault();
            Assert.AreEqual(
                browserUserAgent,
                sentParameter,
                "the end user's User-Agent must be sent as the " +
                "'user-agent' form parameter");
        }

        /// <summary>
        /// Evidence keys ignore letter case, so one name under two prefixes
        /// in two letter cases is one field. It is sent once, with the name
        /// and value of the key that wins by the precedence in evidence.md,
        /// being query, header, cookie, server, fiftyone and location, then
        /// any other prefix alphabetically. Two other prefixes are compared
        /// as prefixes, in lower case, so ab ranks before ab-c and _x before
        /// a.
        /// </summary>
        [TestMethod]
        [DataRow("header.User-Agent=A", "query.user-agent=B", "user-agent=B")]
        [DataRow("query.User-Agent=A", "header.user-agent=B", "User-Agent=A")]
        [DataRow("cookie.X-Thing=A", "header.x-thing=B", "x-thing=B")]
        [DataRow("location.Value=A", "server.value=B", "value=B")]
        [DataRow("location.Value=A", "fiftyone.value=B", "value=B")]
        [DataRow("fiftyone.Value=A", "server.value=B", "value=B")]
        [DataRow("server.Value=A", "a.value=B", "Value=A")]
        [DataRow("b.Value=A", "a.value=B", "value=B")]
        [DataRow("ab-c.Value=A", "ab.value=B", "value=B")]
        [DataRow("a.Value=A", "_x.value=B", "value=B")]
        public void Process_OneNameInTwoCases_SentOnceByPrecedence(
            string first,
            string second,
            string expected)
        {
            string content = null;
            ConfigureMockedClient(r =>
            {
                if (r.RequestUri.AbsolutePath.ToLower().EndsWith("json"))
                {
                    content = r.Content.ReadAsStringAsync(
                        TestContext.CancellationToken).Result;
                }
                return true;
            });

            var engine = new CloudRequestEngineBuilder(
                _loggerFactory,
                _httpClient)
                .SetResourceKey("resource_key")
                .Build();

            using (var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine)
                .Build())
            {
                var data = pipeline.CreateFlowData();
                foreach (var item in new[] { first, second })
                {
                    var parts = item.Split('=');
                    data.AddEvidence(parts[0], parts[1]);
                }
                data.Process();
            }

            Assert.IsNotNull(content,
                "the engine must have sent a request to the json endpoint");
            var name = expected.Split('=')[0];
            var fields = content
                .Split('&')
                .Select(f => WebUtility.UrlDecode(f))
                .Where(f => f.Split('=')[0].Equals(
                    name, StringComparison.OrdinalIgnoreCase))
                .ToList();
            Assert.HasCount(1, fields,
                $"'{name}' must be sent once, but the request held " +
                $"'{string.Join("', '", fields)}'");
            Assert.AreEqual(expected, fields[0]);
        }

        /// <summary>
        /// Test cloud request engine adds correct information to post request
        /// following the order of precedence when processing evidence and 
        /// returns the response in the ElementData. Evidence parameters 
        /// should be added in descending order of precedence.
        /// </summary>
        [TestMethod]
        [DataRow(false, "query.User-Agent=iPhone", "header.User-Agent=iPhone")]
        [DataRow(false, "query.51D_value=1", "cookie.51D_value=1")]
        [DataRow(true, "header.51D_value=1", "cookie.51D_value=1")]
        [DataRow(false, "query.value=1", "a.value=1")]
        [DataRow(true, "a.value=1", "b.value=1")]
        [DataRow(true, "e.value=1", "f.value=1")]
        public void EvidencePrecedence(bool warn, string evidence1, string evidence2)
        {
            var evidence1Parts = evidence1.Split("=");
            var evidence2Parts = evidence2.Split("=");

            string resourceKey = "resource_key";
            ConfigureMockedClient(r =>
                  r.Content.ReadAsStringAsync(TestContext.CancellationToken).Result.Contains(evidence1.Split('.').Last())
            );

            var loggerFactory = new TestLoggerFactory();

            var engine = new CloudRequestEngineBuilder(
                loggerFactory, 
                _httpClient)
                .SetResourceKey(resourceKey)
                .Build();

            using (var pipeline = new PipelineBuilder(loggerFactory).AddFlowElement(engine).Build())
            {
                var data = pipeline.CreateFlowData();

                data.AddEvidence(evidence1Parts[0], evidence1Parts[1]);
                data.AddEvidence(evidence2Parts[0], evidence2Parts[1]);

                data.Process();
            }

            // Get loggers.
            var loggers = loggerFactory.Loggers
                .Where(l => l.Category == typeof(FlowElements.CloudRequestEngine).FullName);
            var logger = loggers.First();

            // If warn is expected then check for warnings from cloud request 
            // engine.
            if (warn) 
            {
                logger.AssertMaxWarnings(1);
                logger.AssertMaxErrors(0);
                Assert.AreEqual(1, logger.WarningEntries.Count());
                var warning = logger.WarningEntries.Single();
                Assert.Contains($"'{evidence1Parts[0]}' evidence conflicts with '{evidence2Parts[0]}'", warning);
            } 
            else
            {
                logger.AssertMaxWarnings(0);
                logger.AssertMaxErrors(0);
            }

            _handlerMock.Protected().Verify(
               "SendAsync",
               Times.Exactly(1), // we expected a single external request
               ItExpr.Is<HttpRequestMessage>(req =>
                  req.Method == HttpMethod.Post  // we expected a POST request
                  && req.RequestUri == expectedUri // to this uri
               ),
               ItExpr.IsAny<CancellationToken>()
            );
        }

        /// <summary>
        /// Test cloud request engine adds correct information to post request
        /// following the order of precedence when processing multiple pieces of
        /// conflicting evidence and returns the response in the ElementData. 
        /// Evidence parameters should be added in descending order of precedence.
        /// </summary>
        [TestMethod]
        [DataRow("header.51D_value=1", "cookie.51D_value=1")]
        [DataRow("header.51D_value=1", "cookie.51D_value=1", "a.51D_value=2")]
        [DataRow("header.51D_value=1", "cookie.51D_value=1", "a.51D_value=2", "b.51D_value=2")]
        [DataRow("a.value=1", "b.value=1")]
        [DataRow("a.value=1", "b.value=2")]
        [DataRow("a.value=1", "b.value=2", "c.value=3")]
        [DataRow("a.value=1", "b.value=1", "c.value=1")]
        [DataRow("e.value=1", "f.value=1", "g.value=1", "h.value=1")]
        public void EvidencePrecedenceMultipleConflicts(params string[] evidence)
        {
            string resourceKey = "resource_key";

            // Get a list of evidence that should not be in the result.
            var excludedEvidence = evidence
                .Select(e => e.Split('.').Last())
                .Distinct()
                .Where(e => e != evidence[0].Split('.').Last());

            ConfigureMockedClient(r =>
            {
                var valid = true || excludedEvidence.Count() > 0;
                // Check that excluded evidence is not in the result.
                foreach(var item in excludedEvidence)
                {
                    valid = r.Content.ReadAsStringAsync(TestContext.CancellationToken).Result.Contains(item) == false;
                    if (valid == false)
                    {
                        break;
                    }
                }

                // Check that the expected evidence is in the result.
                return r.Content.ReadAsStringAsync(TestContext.CancellationToken).Result.Contains(evidence[0].Split('.').Last()) && valid;
            });

            var loggerFactory = new TestLoggerFactory();

            var engine = new CloudRequestEngineBuilder(
                loggerFactory, 
                _httpClient)
                .SetResourceKey(resourceKey)
                .Build();

            using (var pipeline = new PipelineBuilder(loggerFactory).AddFlowElement(engine).Build())
            {
                var data = pipeline.CreateFlowData();

                foreach (var item in evidence)
                {
                    var evidenceParts = item.Split("=");
                    data.AddEvidence(evidenceParts[0], evidenceParts[1]);
                }

                data.Process();
            }

            // Get loggers.
            var loggers = loggerFactory.Loggers
                .Where(l => l.Category == typeof(FlowElements.CloudRequestEngine).FullName);
            var logger = loggers.First();

            // Check that the expected number of warnings has been logged.
            logger.AssertMaxWarnings(evidence.Length - 1);
            logger.AssertMaxErrors(0);
            Assert.AreEqual(evidence.Length - 1, logger.WarningEntries.Count(), 
                $"The number of warnings logged ({logger.WarningEntries.Count()}) " +
                $"did not match what was expected ({evidence.Length - 1})");
            // Check that only conflict warnings have been logged.
            foreach (var warning in logger.WarningEntries)
            {
                Assert.Contains("evidence conflicts", warning);
            }

            _handlerMock.Protected().Verify(
               "SendAsync",
               Times.Exactly(1), // we expected a single external request
               ItExpr.Is<HttpRequestMessage>(req =>
                  req.Method == HttpMethod.Post  // we expected a POST request
                  && req.RequestUri == expectedUri // to this uri
               ),
               ItExpr.IsAny<CancellationToken>()
            );
        }

        /// <summary>
        /// A license key that the cloud service repeats in an answer never
        /// appears, in whole or in part, in the exception or the log
        /// entries. It is replaced whole.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#what-a-package-never-exposes">Specification</see>
        /// </summary>
        [TestMethod]
        [DataRow("{\"errors\":[\"The license key ABCDEFGH12345w78 is not valid\"]}", HttpStatusCode.BadRequest)]
        [DataRow("{\"detail\":\"License ABCDEFGH12345w78 refused\"}", HttpStatusCode.InternalServerError)]
        [DataRow("{\"warnings\":[\"Key ABCDEFGH12345w78 expires soon\"],\"device\":{\"value\":\"1\"}}", HttpStatusCode.OK)]
        [DataRow("{\"errors\":[\"The license key ABCDEFGH12345w78 is not valid\"]}", HttpStatusCode.BadRequest, "ABCDEFGH12345w78,OTHER-KEY-99")]
        [DataRow("{\"detail\":\"License ABCDEFGH12345w78 refused\"}", HttpStatusCode.InternalServerError, "ABCDEFGH12345w78,OTHER-KEY-99")]
        [DataRow("{\"warnings\":[\"Key ABCDEFGH12345w78 expires soon\"],\"device\":{\"value\":\"1\"}}", HttpStatusCode.OK, "ABCDEFGH12345w78,OTHER-KEY-99")]
        public void Process_LicenseKeyInAnswer_NoPartAppears(
            string answer,
            HttpStatusCode status,
            string setting = "ABCDEFGH12345w78")
        {
            const string licenseKey = "ABCDEFGH12345w78";
            const string hidden = "(hidden)";
            _jsonResponse = answer;
            _jsonResponseStatus = status;
            ConfigureMockedClient(r => true);
            var loggerFactory = new TestLoggerFactory();
            var engine = new CloudRequestEngineBuilder(
                loggerFactory,
                _httpClient)
                .SetResourceKey("resource_key")
                .SetLicenseKey(setting)
                .Build();

            var text = new System.Text.StringBuilder();
            using (var pipeline = new PipelineBuilder(loggerFactory)
                .AddFlowElement(engine).Build())
            {
                var data = pipeline.CreateFlowData();
                data.AddEvidence("query.User-Agent", "iPhone");
                try
                {
                    data.Process();
                }
                catch (Exception ex)
                {
                    text.AppendLine(ex.ToString());
                }
            }
            foreach (var logger in loggerFactory.Loggers)
            {
                foreach (var entry in logger.ExtendedEntries)
                {
                    text.AppendLine(entry.Message);
                    text.AppendLine(entry.Exception?.ToString());
                }
            }

            var all = text.ToString();
            Assert.IsFalse(all.Contains(licenseKey),
                "The key appears in full in:" + Environment.NewLine + all);
            Assert.IsFalse(all.Contains("ABCDEFGH"),
                "The start of the key appears in:" + Environment.NewLine + all);
            Assert.DoesNotContain("5w78", all,
                "The end of the key appears in:" + Environment.NewLine + all);
            Assert.Contains(hidden, all,
                "The hidden key is missing from:" + Environment.NewLine + all);
        }

        /// <summary>
        /// The parsed response a cloud engine reads holds what
        /// <see cref="CloudRequestData.JsonResponse"/> gives.
        /// </summary>
        [TestMethod]
        [DataRow("{\"device\":{\"value\":\"ABCDEFGH12345w78\"}}", "(hidden)")]
        [DataRow("{\"device\":{\"value\":\"1\"}}", "1")]
        public void Process_ParsedResponse_AgreesWithJsonResponse(
            string answer, string expected)
        {
            _jsonResponse = answer;
            ConfigureMockedClient(r => true);
            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey("resource_key")
                .SetLicenseKey("ABCDEFGH12345w78")
                .Build();

            using var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine).Build();
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.User-Agent", "iPhone");
            data.Process();

            var result = data.GetFromElement(engine);
            Assert.AreEqual(
                expected,
                result.ParsedResponse["device"].GetProperty("value").GetString());
            Assert.IsTrue(
                JsonNode.DeepEquals(
                    JsonNode.Parse(result.JsonResponse)["device"],
                    JsonNode.Parse(
                        result.ParsedResponse["device"].GetRawText())),
                "The parsed response differs from the text.");
        }

        /// <summary>
        /// Test cloud request engine adds correct information to post request
        /// and returns the response in the ElementData
        /// </summary>
        [TestMethod]
        public void Process_LicenseKey()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";
            string licenseKey = "ABCDEFG";
            ConfigureMockedClient(r =>
                  r.Content.ReadAsStringAsync(TestContext.CancellationToken).Result.Contains($"resource={resourceKey}") // content contains resource key
                  && r.Content.ReadAsStringAsync(TestContext.CancellationToken).Result.Contains($"license={licenseKey}") // content contains licenseKey
                  && r.Content.ReadAsStringAsync(TestContext.CancellationToken).Result.Contains($"User-Agent={userAgent}") // content contains user agent
            );

            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey(resourceKey)
                .SetLicenseKey(licenseKey)
                .Build();

            using (var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build())
            {
                var data = pipeline.CreateFlowData();
                data.AddEvidence("query.User-Agent", userAgent);

                data.Process();

                var result = data.GetFromElement(engine).JsonResponse;
                Assert.AreEqual("{\"device\":{\"value\":\"1\"}}", result);

                var obj = JsonNode.Parse(result);
                Assert.AreEqual(1, int.Parse(
                    (string)obj["device"]["value"],
                    CultureInfo.InvariantCulture));
            }

            _handlerMock.Protected().Verify(
               "SendAsync",
               Times.Exactly(1), // we expected a single external request
               ItExpr.Is<HttpRequestMessage>(req =>
                  req.Method == HttpMethod.Post  // we expected a POST request
                  && req.RequestUri == expectedUri // to this uri
               ),
               ItExpr.IsAny<CancellationToken>()
            );
        }

        /// <summary>
        /// Verify that the CloudRequestEngine can correctly parse a 
        /// response from the accessible properties endpoint that contains
        /// meta-data for sub-properties.
        /// </summary>
        [TestMethod]
        public void SubProperties()
        {
            _accessiblePropertiesResponse = @"
{
    ""Products"": {
        ""device"": {
            ""DataTier"": ""CloudV4TAC"",
            ""Properties"": [
                {
                    ""Name"": ""IsMobile"",
                    ""Type"": ""Boolean"",
                    ""Category"": ""Device""
                },
                {
                    ""Name"": ""IsTablet"",
                    ""Type"": ""Boolean"",
                    ""Category"": ""Device""
                }
            ]
        },
        ""devices"": {
            ""DataTier"": ""CloudV4TAC"",
            ""Properties"": [
                {
                    ""Name"": ""Devices"",
                    ""Type"": ""Array"",
                    ""Category"": ""Unspecified"",
                    ""ItemProperties"": [
                        {
                            ""Name"": ""IsMobile"",
                            ""Type"": ""Boolean"",
                            ""Category"": ""Device""
                        },
                        {
                            ""Name"": ""IsTablet"",
                            ""Type"": ""Boolean"",
                            ""Category"": ""Device""
                        }
                    ]
                }
            ]
        }
    }
}";
            ConfigureMockedClient(r => true);

            var engine = new CloudRequestEngineBuilder(
                _loggerFactory, 
                _httpClient)
                .SetResourceKey("key")
                .Build();

            Assert.HasCount(2, engine.PublicProperties);
            var deviceProperties = engine.PublicProperties["device"];
            Assert.HasCount(2, deviceProperties.Properties);
            Assert.IsTrue(deviceProperties.Properties.Any(p => p.Name.Equals("IsMobile")));
            Assert.IsTrue(deviceProperties.Properties.Any(p => p.Name.Equals("IsTablet")));
            var devicesProperties = engine.PublicProperties["devices"];
            Assert.HasCount(1, devicesProperties.Properties);
            Assert.AreEqual("Devices", devicesProperties.Properties[0].Name);
            Assert.IsTrue(devicesProperties.Properties[0].ItemProperties.Any(p => p.Name.Equals("IsMobile")));
            Assert.IsTrue(devicesProperties.Properties[0].ItemProperties.Any(p => p.Name.Equals("IsTablet")));
        }


        /// <summary>
        /// Evidence is sent to the cloud service with its prefix removed,
        /// so 'query.user-agent' and 'header.user-agent' arrive as the
        /// 'user-agent' field, and 'cookie.51D_user-agent' as the
        /// '51D_user-agent' field, and the prefixed name never appears in
        /// the request body.
        /// </summary>
        [TestMethod]
        [DataRow("query.user-agent", "user-agent")]
        [DataRow("header.user-agent", "user-agent")]
        [DataRow("cookie.51D_user-agent", "51D_user-agent")]
        public void Process_EvidencePrefixRemoved(
            string evidenceKey,
            string field)
        {
            string userAgent = "iPhone";
            string jsonContent = null;
            _evidenceKeysResponse =
                "[\"query.user-agent\", \"header.user-agent\", \"cookie.user-agent\"]";
            ConfigureMockedClient(r =>
            {
                if (r.RequestUri.AbsolutePath.ToLower().EndsWith("json"))
                {
                    jsonContent = r.Content.ReadAsStringAsync(
                        TestContext.CancellationToken).Result;
                }
                return true;
            });

            var engine = new CloudRequestEngineBuilder(
                _loggerFactory,
                _httpClient)
                .SetResourceKey("resource_key")
                .Build();

            using (var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine)
                .Build())
            {
                var data = pipeline.CreateFlowData();
                data.AddEvidence(evidenceKey, userAgent);
                data.Process();
            }

            Assert.IsNotNull(jsonContent,
                "the engine must have sent a request to the json endpoint");
            var fields = jsonContent
                .Split('&')
                .Select(p => p.Split('=')[0])
                .ToList();
            CollectionAssert.Contains(fields, field,
                $"'{evidenceKey}' must be sent as the '{field}' field");
            CollectionAssert.DoesNotContain(fields, evidenceKey,
                $"'{evidenceKey}' must not be sent with its prefix");
        }

        /// <summary>
        /// Every entry in the 'warnings' array of a json response is logged
        /// as a warning by the engine, and the request still succeeds with
        /// the response returned in the element data.
        /// </summary>
        [TestMethod]
        public void Process_ResponseWarnings_LoggedAsWarnings()
        {
            string resourceKey = "resource_key";
            string warning1 = "first warning from the cloud service";
            string warning2 = "second warning from the cloud service";
            _jsonResponse = "{\"device\":{\"value\":\"1\"}," +
                $"\"warnings\":[\"{warning1}\",\"{warning2}\"]}}";
            ConfigureMockedClient(r => true);

            var loggerFactory = new TestLoggerFactory();

            var engine = new CloudRequestEngineBuilder(
                loggerFactory,
                _httpClient)
                .SetResourceKey(resourceKey)
                .Build();

            using (var pipeline = new PipelineBuilder(loggerFactory).AddFlowElement(engine).Build())
            {
                var data = pipeline.CreateFlowData();
                data.AddEvidence("query.User-Agent", "iPhone");

                data.Process();

                Assert.AreEqual(
                    _jsonResponse,
                    data.GetFromElement(engine).JsonResponse,
                    "warnings in the response must not fail the request.");
            }

            var logger = loggerFactory.Loggers
                .Where(l => l.Category == typeof(FlowElements.CloudRequestEngine).FullName)
                .First();
            logger.AssertMaxErrors(0);
            Assert.IsTrue(logger.WarningEntries.Contains(warning1),
                $"'{warning1}' should have been logged as a warning.");
            Assert.IsTrue(logger.WarningEntries.Contains(warning2),
                $"'{warning2}' should have been logged as a warning.");
        }

        /// <summary>
        /// Test cloud request engine handles errors from the cloud service
        /// as expected.
        /// A PipelineException should be thrown by the cloud request engine
        /// and the pipeline is configured to throw any exceptions up
        /// the stack in an AggregateException.
        /// We also check that the exception message includes the content 
        /// from the JSON response.
        /// </summary>
        [TestMethod]
        public void ValidateErrorHandling()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";
            _jsonResponse = @"{ ""errors"": [ ""This resource key is not authorized for use with this domain: . Please visit https://configure.51degrees.com to update your resource key.""] }";

            ConfigureMockedClient(r =>
                r.Content.ReadAsStringAsync(TestContext.CancellationToken).Result.Contains($"resource={resourceKey}") // content contains resource key
                && r.Content.ReadAsStringAsync(TestContext.CancellationToken).Result.Contains($"User-Agent={userAgent}") // content contains licenseKey
            );

            var engine = new CloudRequestEngineBuilder(
                _loggerFactory, 
                _httpClient)
                .SetResourceKey(resourceKey)
                .Build();

            Exception exception = null;

            try
            {
                using var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build();
                var data = pipeline.CreateFlowData();
                data.AddEvidence("query.User-Agent", userAgent);

                data.Process();
            }
            catch(Exception ex)
            {
                exception = ex;
            }

            Assert.IsNotNull(exception, "Expected exception to occur");
            Assert.IsInstanceOfType(exception, typeof(AggregateException));
            var aggEx = exception as AggregateException;
            Assert.HasCount(1, aggEx.InnerExceptions);
            var realEx = aggEx.InnerExceptions[0];
            Assert.IsInstanceOfType(realEx, typeof(PipelineException));
            Assert.Contains("This resource key is not authorized for use with this domain",
                        realEx.Message, "Exception message did not contain the expected text.");
        }


        /// <summary>
        /// Test cloud request engine handles errors from the cloud service
        /// as expected.
        /// Build performs the discovery requests against the cloud service,
        /// so a CloudRequestException containing the errors from the cloud
        /// service should be thrown by Build.
        /// We also check that the exception message includes the content
        /// from the JSON response.
        /// </summary>
        [TestMethod]
        public void ValidateErrorHandling_InvalidResourceKey()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";
            _accessiblePropertiesResponse = @"{ ""errors"":[""resource_key not a valid resource key""]}";
            _accessiblePropertiesResponseStatus = HttpStatusCode.BadRequest;

            ConfigureMockedClient(r =>
                r.Content.ReadAsStringAsync(TestContext.CancellationToken).Result.Contains($"resource={resourceKey}") // content contains resource key
                && r.Content.ReadAsStringAsync(TestContext.CancellationToken).Result.Contains($"User-Agent={userAgent}") // content contains licenseKey
            );

            Exception exception = null;

            try
            {
                var engine = new CloudRequestEngineBuilder(
                    _loggerFactory,
                    _httpClient)
                    .SetResourceKey(resourceKey)
                    .Build();
            }
            catch (Exception ex)
            {
                exception = ex;
            }

            Assert.IsNotNull(exception, "Expected exception to occur");
            Assert.IsInstanceOfType(exception, typeof(CloudRequestException));
            var cloudEx = exception as CloudRequestException;
            Assert.Contains("resource_key not a valid resource key",
cloudEx.Message, "Exception message did not contain the expected text.");
        }


        /// <summary>
        /// Test cloud request engine handles multiple errors from the cloud 
        /// service as expected.
        /// An AggregateException should be thrown by the cloud request engine
        /// and the pipeline is configured to throw any exceptions up 
        /// the stack as another AggregateException.
        /// We also check that the exception messages include the content 
        /// from the JSON response.
        /// </summary>
        [TestMethod]
        public void ValidateErrorHandling_MultipleErrors()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";
            _jsonResponse = @"{ ""errors"": [""This resource key is not authorized for use with this domain: . Please visit https://configure.51degrees.com to update your resource key."",""Some other error""] }";

            ConfigureMockedClient(r =>
                r.Content.ReadAsStringAsync(TestContext.CancellationToken).Result
                .Contains($"resource={resourceKey}") 
                && r.Content.ReadAsStringAsync(TestContext.CancellationToken).Result
                .Contains($"User-Agent={userAgent}")
            );

            var engine = new CloudRequestEngineBuilder(
                _loggerFactory, 
                _httpClient)
                .SetResourceKey(resourceKey)
                .Build();

            Exception exception = null;

            try
            {
                using var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build();
                var data = pipeline.CreateFlowData();
                data.AddEvidence("query.User-Agent", userAgent);

                data.Process();
            }
            catch (Exception ex)
            {
                exception = ex;
            }

            Assert.IsNotNull(exception, "Expected exception to occur");
            Assert.IsInstanceOfType<AggregateException>(exception);
            Assert.IsInstanceOfType<CloudRequestException>(exception.InnerException);
            Assert.IsInstanceOfType<AggregateException>(exception.InnerException.InnerException);
            var aggEx = (exception.InnerException.InnerException as AggregateException).Flatten();
            Assert.HasCount(2, aggEx.InnerExceptions);
            Assert.IsInstanceOfType<CloudRequestException>(aggEx.InnerExceptions[0]);
            Assert.IsInstanceOfType<CloudRequestException>(aggEx.InnerExceptions[1]);
            Assert.IsTrue(aggEx.InnerExceptions.Any(e => e.Message.Contains(
                "This resource key is not authorized for use with this domain")),
                "Exception message did not contain the expected text.");
            Assert.IsTrue(aggEx.InnerExceptions.Any(e => e.Message.Contains(
                "Some other error")),
                "Exception message did not contain the expected text.");
        }

        /// <summary>
        /// Test cloud request engine handles a lack of data from the
        /// cloud service as expected.
        /// An exception should be thrown by the cloud request engine
        /// and the pipeline is configured to throw any exceptions up
        /// the stack as an AggregateException.
        /// </summary>
        [TestMethod]
        public void ValidateErrorHandling_NoData()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";
            _jsonResponse = @"{ }";

            ConfigureMockedClient(r =>
                r.Content.ReadAsStringAsync(TestContext.CancellationToken).Result
                .Contains($"resource={resourceKey}") && 
                r.Content.ReadAsStringAsync(TestContext.CancellationToken).Result
                .Contains($"User-Agent={userAgent}")
            );

            var engine = new CloudRequestEngineBuilder(
                _loggerFactory,
                _httpClient)
                .SetResourceKey(resourceKey)
                .Build();

            using var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build();
            var data = pipeline.CreateFlowData();
            data.AddEvidence("query.User-Agent", userAgent);

            Assert.ThrowsExactly<AggregateException>(() => data.Process());
        }

        /// <summary>
        /// Test cloud request engine handles a lack of data from the
        /// cloud service as expected.
        /// Build performs the discovery requests against the cloud service,
        /// so it should throw a CloudRequestException describing the
        /// failed properties request.
        /// </summary>
        [TestMethod]
        public void ValidateErrorHandling_NotJson()
        {
            string resourceKey = "resource_key";

            _jsonResponse = "Status code: 404, '*json' method not found";
            _jsonResponseStatus = HttpStatusCode.NotFound;

            _evidenceKeysResponse = "Status code: 404, '*evidencekeys' method not found";
            _evidenceKeysResponseStatus = HttpStatusCode.NotFound;

            _accessiblePropertiesResponse = "Status code: 404, '*accessibleproperties' method not found";
            _accessiblePropertiesResponseStatus = HttpStatusCode.NotFound;

            ConfigureMockedClient(_ => true);

            var ex = Assert.ThrowsExactly<CloudRequestException>(() =>
            {
                var engine = new CloudRequestEngineBuilder(
                    _loggerFactory,
                    _httpClient)
                    .SetResourceKey(resourceKey)
                    .Build();
            });

            Assert.AreEqual(404, ex.HttpStatusCode, "Status code should be 404");
            Assert.IsNotNull(ex.ResponseHeaders, "Response headers not populated");
            Assert.IsNotNull(ex.InnerException, "Inner exception not populated");
            Assert.IsInstanceOfType<JsonException>(ex.InnerException, $"Inner exception is not an instance of {nameof(JsonException)}");
        }

        /// <summary>
        /// Test cloud request engine handles a lack of data from the 
        /// cloud service as expected.
        /// An exception should be thrown by the cloud request engine
        /// and the pipeline is configured to throw any exceptions up 
        /// the stack as an AggregateException.
        /// </summary>
        [TestMethod]
        public void ValidateErrorHandling_RetryAfterNotJson()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";

            ConfigureMockedClient(_ => true);

            var engine = new CloudRequestEngineBuilder(
                _loggerFactory, 
                _httpClient)
                .SetResourceKey(resourceKey)
                .Build();

            using var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build();
            var defaultResponses = new string[]
            {
                    _jsonResponse,
                    _evidenceKeysResponse,
                    _accessiblePropertiesResponse,
            };

            _jsonResponse = "Status code: 404, '*json' method not found";
            _jsonResponseStatus = HttpStatusCode.NotFound;

            _evidenceKeysResponse = "Status code: 404, '*evidencekeys' method not found";
            _evidenceKeysResponseStatus = HttpStatusCode.NotFound;

            _accessiblePropertiesResponse = "Status code: 404, '*accessibleproperties' method not found";
            _accessiblePropertiesResponseStatus = HttpStatusCode.NotFound;

            using (var flowData = pipeline.CreateFlowData())
            {
                flowData.AddEvidence("query.User-Agent", userAgent);
                try
                {
                    flowData.Process();
                    Assert.Fail("Expected exception did not occur");
                }
                catch (AggregateException)
                {
                    // nop
                }
            }
            _jsonResponse = defaultResponses[0];
            _jsonResponseStatus = HttpStatusCode.OK;

            _evidenceKeysResponse = defaultResponses[1];
            _evidenceKeysResponseStatus = HttpStatusCode.OK;

            _accessiblePropertiesResponse = defaultResponses[2];
            _accessiblePropertiesResponseStatus = HttpStatusCode.OK;

            using (var flowData = pipeline.CreateFlowData())
            {
                flowData.AddEvidence("query.User-Agent", userAgent);
                flowData.Process();
                var result = flowData.GetFromElement(engine).JsonResponse;
                Assert.AreEqual("{\"device\":{\"value\":\"1\"}}", result);
            }
        }

        [TestMethod]
        public void ValidateErrorHandling_RetryAfterNotJson_WithinRecovery()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";

            ConfigureMockedClient(_ => true);

            var engine = new ClockedBuilder(
                () => _now,
                _loggerFactory,
                _httpClient)
                .SetResourceKey(resourceKey)
                .SetUseExponentialBackoff(false)
                .SetRecoverySeconds(0.1)
                .SetFailuresToEnterRecovery(1)
                .Build();

            using var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build();
            var defaultResponses = new string[]
            {
                    _jsonResponse,
                    _evidenceKeysResponse,
                    _accessiblePropertiesResponse,
            };

            _jsonResponse = "Status code: 500, '*json' method not found";
            _jsonResponseStatus = HttpStatusCode.InternalServerError;

            _evidenceKeysResponse = "Status code: 500, '*evidencekeys' method not found";
            _evidenceKeysResponseStatus = HttpStatusCode.InternalServerError;

            _accessiblePropertiesResponse = "Status code: 500, '*accessibleproperties' method not found";
            _accessiblePropertiesResponseStatus = HttpStatusCode.InternalServerError;

            using (var flowData = pipeline.CreateFlowData())
            {
                flowData.AddEvidence("query.User-Agent", userAgent);
                try
                {
                    flowData.Process();
                    Assert.Fail("Expected exception did not occur");
                }
                catch (AggregateException)
                {
                    // nop
                }
            }
            _jsonResponse = defaultResponses[0];
            _jsonResponseStatus = HttpStatusCode.OK;

            _evidenceKeysResponse = defaultResponses[1];
            _evidenceKeysResponseStatus = HttpStatusCode.OK;

            _accessiblePropertiesResponse = defaultResponses[2];
            _accessiblePropertiesResponseStatus = HttpStatusCode.OK;

            using (var flowData = pipeline.CreateFlowData())
            {
                flowData.AddEvidence("query.User-Agent", userAgent);
                try
                {
                    flowData.Process();
                    Assert.Fail($"{nameof(Process)} didn't throw.");
                }
                catch (AggregateException ex)
                {
                    Assert.IsInstanceOfType<PipelineTemporarilyUnavailableException>(
                        ex.InnerException);
                }
            }
        }

        /// <summary>
        /// Only an answer that says the cloud service is in trouble counts
        /// towards the recovery period, which every request shares. The
        /// next request after one of these answers is stopped.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/28a2a5045321cef51b49a9d3ac920a0528d06831/pipeline-specification/pipeline-elements/cloud-request-engine.md#failures-that-count">Specification</see>
        /// </summary>
        [TestMethod]
        [DataRow(HttpStatusCode.TooManyRequests, "{\"errors\":[\"Slow down\"]}")]
        [DataRow(HttpStatusCode.InternalServerError, "{\"errors\":[\"Fault\"]}")]
        [DataRow(HttpStatusCode.BadGateway, "Bad gateway")]
        [DataRow(HttpStatusCode.ServiceUnavailable, "{\"errors\":[\"Busy\"]}")]
        [DataRow(HttpStatusCode.OK, "this is not JSON")]
        public void RecoveryPeriod_ServiceTrouble_Counts(
            HttpStatusCode status, string body)
        {
            var second = ProcessTwiceWithOneFailureToEnterRecovery(status, body);

            Assert.IsInstanceOfType<PipelineTemporarilyUnavailableException>(
                second.InnerException,
                "The failure should have started the recovery period.");
        }

        /// <summary>
        /// An answer from 400 to 499, other than 429, is about the content
        /// of the one request, so it does not count and the next request
        /// reaches the cloud service.
        /// </summary>
        [TestMethod]
        [DataRow(HttpStatusCode.BadRequest)]
        [DataRow(HttpStatusCode.RequestTimeout)]
        [DataRow(HttpStatusCode.Unauthorized)]
        [DataRow(HttpStatusCode.Forbidden)]
        [DataRow(HttpStatusCode.NotFound)]
        [DataRow(HttpStatusCode.UnprocessableEntity)]
        [DataRow((HttpStatusCode)499)]
        public void RecoveryPeriod_AnswerAboutOneRequest_DoesNotCount(
            HttpStatusCode status)
        {
            var second = ProcessTwiceWithOneFailureToEnterRecovery(
                status, "{\"errors\":[\"Evidence not accepted\"]}");

            Assert.IsNull(second,
                "The second request should have reached the cloud service.");
        }

        /// <summary>
        /// Process one request that gets the given answer, then one that
        /// gets a good answer, with the engine set to enter recovery after
        /// one failure.
        /// </summary>
        /// <returns>
        /// The exception from the second request, or null if it worked.
        /// </returns>
        private AggregateException ProcessTwiceWithOneFailureToEnterRecovery(
            HttpStatusCode status, string body)
        {
            ConfigureMockedClient(_ => true);
            var engine = new CloudRequestEngineBuilder(
                _loggerFactory,
                _httpClient)
                .SetResourceKey("resource_key")
                .SetUseExponentialBackoff(false)
                .SetRecoverySeconds(30)
                .SetFailuresToEnterRecovery(1)
                .Build();
            using var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine).Build();
            var goodResponse = _jsonResponse;

            _jsonResponse = body;
            _jsonResponseStatus = status;
            using (var flowData = pipeline.CreateFlowData())
            {
                flowData.AddEvidence("query.User-Agent", "iPhone");
                Assert.ThrowsExactly<AggregateException>(() => flowData.Process());
            }

            _jsonResponse = goodResponse;
            _jsonResponseStatus = HttpStatusCode.OK;
            using (var flowData = pipeline.CreateFlowData())
            {
                flowData.AddEvidence("query.User-Agent", "iPhone");
                try
                {
                    flowData.Process();
                    return null;
                }
                catch (AggregateException ex)
                {
                    return ex;
                }
            }
        }

        [TestMethod]
        public void ValidateErrorHandling_RetryAfterNotJson_AfterRecovery()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";

            ConfigureMockedClient(_ => true);

            var engine = new ClockedBuilder(
                () => _now,
                _loggerFactory,
                _httpClient)
                .SetResourceKey(resourceKey)
                .SetUseExponentialBackoff(false)
                .SetRecoverySeconds(0.1)
                .SetFailuresToEnterRecovery(1)
                .Build();

            using var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build();
            var defaultResponses = new string[]
            {
                    _jsonResponse,
                    _evidenceKeysResponse,
                    _accessiblePropertiesResponse,
            };

            _jsonResponse = "Status code: 500, '*json' method not found";
            _jsonResponseStatus = HttpStatusCode.InternalServerError;

            _evidenceKeysResponse = "Status code: 500, '*evidencekeys' method not found";
            _evidenceKeysResponseStatus = HttpStatusCode.InternalServerError;

            _accessiblePropertiesResponse = "Status code: 500, '*accessibleproperties' method not found";
            _accessiblePropertiesResponseStatus = HttpStatusCode.InternalServerError;

            using (var flowData = pipeline.CreateFlowData())
            {
                flowData.AddEvidence("query.User-Agent", userAgent);
                try
                {
                    flowData.Process();
                    Assert.Fail("Expected exception did not occur");
                }
                catch (AggregateException)
                {
                    // nop
                }
            }

            _now += TimeSpan.FromSeconds(0.1) + Tick;

            _jsonResponse = defaultResponses[0];
            _jsonResponseStatus = HttpStatusCode.OK;

            _evidenceKeysResponse = defaultResponses[1];
            _evidenceKeysResponseStatus = HttpStatusCode.OK;

            _accessiblePropertiesResponse = defaultResponses[2];
            _accessiblePropertiesResponseStatus = HttpStatusCode.OK;

            using (var flowData = pipeline.CreateFlowData())
            {
                flowData.AddEvidence("query.User-Agent", userAgent);
                flowData.Process();
                var result = flowData.GetFromElement(engine).JsonResponse;
                Assert.AreEqual("{\"device\":{\"value\":\"1\"}}", result);
            }
        }

        [TestMethod]
        public void ValidateErrorHandling_RetryAfterNotJson_RetryWhileRecovering()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";

            ConfigureMockedClient(_ => true);

            var engine = new ClockedBuilder(
                () => _now,
                _loggerFactory,
                _httpClient)
                .SetResourceKey(resourceKey)
                .SetUseExponentialBackoff(false)
                .SetRecoverySeconds(0.3)
                .SetFailuresToEnterRecovery(1)
                .Build();

            using var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build();
            var defaultResponses = new string[]
            {
                    _jsonResponse,
                    _evidenceKeysResponse,
                    _accessiblePropertiesResponse,
            };

            _jsonResponse = "Status code: 500, '*json' method not found";
            _jsonResponseStatus = HttpStatusCode.InternalServerError;

            _evidenceKeysResponse = "Status code: 500, '*evidencekeys' method not found";
            _evidenceKeysResponseStatus = HttpStatusCode.InternalServerError;

            _accessiblePropertiesResponse = "Status code: 500, '*accessibleproperties' method not found";
            _accessiblePropertiesResponseStatus = HttpStatusCode.InternalServerError;

            using (var flowData = pipeline.CreateFlowData())
            {
                flowData.AddEvidence("query.User-Agent", userAgent);
                try
                {
                    flowData.Process();
                    Assert.Fail("Expected exception did not occur");
                }
                catch (AggregateException)
                {
                    // nop
                }
            }

            _jsonResponse = defaultResponses[0];
            _jsonResponseStatus = HttpStatusCode.OK;

            _evidenceKeysResponse = defaultResponses[1];
            _evidenceKeysResponseStatus = HttpStatusCode.OK;

            _accessiblePropertiesResponse = defaultResponses[2];
            _accessiblePropertiesResponseStatus = HttpStatusCode.OK;

            // Requests are refused up to and at the end of the period, and
            // the first one after it is made.
            var failed = _now;
            foreach (var seconds in new[] { 0, 0.1, 0.2, 0.3 })
            {
                _now = failed + TimeSpan.FromSeconds(seconds);
                using var flowData = pipeline.CreateFlowData();
                flowData.AddEvidence("query.User-Agent", userAgent);
                var ex = Assert.ThrowsExactly<AggregateException>(
                    () => flowData.Process(),
                    $"New request made {seconds}s into the recovery period.");
                Assert.IsInstanceOfType<PipelineTemporarilyUnavailableException>(
                    ex.InnerException,
                    "Unexpected error during RecoveryPeriod.");
            }

            _now += Tick;
            using (var flowData = pipeline.CreateFlowData())
            {
                flowData.AddEvidence("query.User-Agent", userAgent);
                flowData.Process();
                Assert.AreEqual(
                    "{\"device\":{\"value\":\"1\"}}",
                    flowData.GetFromElement(engine).JsonResponse);
            }
        }

        /// <summary>
        /// Reproduce the full circuit-breaker cycle on the per-request
        /// (Process) path with the exponential backoff recovery strategy
        /// enabled, which is the configuration a consumer turns on to
        /// shorten the recovery blackout.
        ///
        /// <para>
        /// Simulate a cloud failure, confirm one failure trips the
        /// breaker, confirm that a request made while the breaker is open
        /// is suppressed (throws without making any HTTP call, which is
        /// what stops a single trip flooding logs and parking threads),
        /// and confirm the engine comes back alive once the backoff delay
        /// has elapsed and the cloud is healthy again.
        /// </para>
        /// </summary>
        [TestMethod]
        public void ExponentialBackoff_TripsThenRecoversAfterDelay()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";
            const double initialDelaySeconds = 0.5;

            ConfigureMockedClient(_ => true);

            // Warmup discovery succeeds, so the engine builds cleanly and
            // only the per-request json call fails below.
            var engine = new ClockedBuilder(
                () => _now,
                _loggerFactory,
                _httpClient)
                .SetResourceKey(resourceKey)
                .SetUseExponentialBackoff(true)
                .SetExponentialBackoffInitialDelay(initialDelaySeconds)
                .SetExponentialBackoffMaxDelay(30)
                .SetExponentialBackoffMultiplier(2)
                .SetFailuresToEnterRecovery(1)
                .Build();

            using var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine).Build();

            void Process()
            {
                using var flowData = pipeline.CreateFlowData();
                flowData.AddEvidence("query.User-Agent", userAgent);
                flowData.Process();
            }

            // The cloud starts failing every per-request json call.
            _jsonResponse = "Status code: 503, service unavailable";
            _jsonResponseStatus = HttpStatusCode.ServiceUnavailable;

            // First request is attempted, fails, and trips the breaker.
            var firstError = Assert.ThrowsExactly<AggregateException>(Process);
            Assert.IsNotInstanceOfType<PipelineTemporarilyUnavailableException>(
                firstError.InnerException,
                "The first failure should be the real cloud error, not a " +
                "suppression, because the breaker is not open yet.");
            VerifyJsonPosts(Times.Exactly(1));

            // While the breaker is open, a request is short-circuited: it
            // throws PipelineTemporarilyUnavailableException and makes no
            // HTTP call (the json POST count stays at one).
            var suppressed = Assert.ThrowsExactly<AggregateException>(Process);
            Assert.IsInstanceOfType<PipelineTemporarilyUnavailableException>(
                suppressed.InnerException,
                "A request during the recovery window should be suppressed.");
            VerifyJsonPosts(Times.Exactly(1));

            // The cloud recovers, but the engine stays suppressed until the
            // backoff delay elapses.
            _jsonResponse = "{\"device\":{\"value\":\"1\"}}";
            _jsonResponseStatus = HttpStatusCode.OK;

            _now += TimeSpan.FromSeconds(initialDelaySeconds);
            Assert.ThrowsExactly<AggregateException>(Process);
            VerifyJsonPosts(Times.Exactly(1));
            _now += Tick;

            // After the delay the engine comes back alive: the request is
            // attempted again (a second json POST) and succeeds.
            Process();
            VerifyJsonPosts(Times.Exactly(2));
        }

        private void VerifyJsonPosts(Times times)
        {
            _handlerMock.Protected().Verify(
               "SendAsync",
               times,
               ItExpr.Is<HttpRequestMessage>(req =>
                  req.Method == HttpMethod.Post
                  && req.RequestUri.AbsolutePath.ToLower().EndsWith("json")
               ),
               ItExpr.IsAny<CancellationToken>()
            );
        }

        /// <summary>
        /// Verify that the 'DelayExecution' and 'EvidenceProperties'
        /// properties are populated correctly by the CloudRequestEngine.
        /// </summary>
        [TestMethod]
        public void ValidateDelayedExecutionProperties()
        {
            _accessiblePropertiesResponse =
                "{\"Products\": {\"location\": {\"DataTier\": \"tier\",\"Properties\": [" +
                    "{\"Name\": \"javascript\",\"Type\": \"JavaScript\",\"Category\": \"Unspecified\",\"DelayExecution\":true}," +
                    "{\"Name\": \"postcode\",\"Type\": \"String\",\"Category\": \"Unspecified\",\"EvidenceProperties\":[ \"location.javascript\" ]}]}}}";

            ConfigureMockedClient(r => true);

            var engine = new CloudRequestEngineBuilder(
                _loggerFactory, 
                _httpClient)
                .SetResourceKey("key")
                .Build();

            Assert.HasCount(1, engine.PublicProperties);
            var locationProperties = engine.PublicProperties["location"];
            Assert.HasCount(2, locationProperties.Properties);
            var javascript = locationProperties.Properties.Where(p => p.Name.Equals("javascript")).Single();
            var postcode = locationProperties.Properties.Where(p => p.Name.Equals("postcode")).Single();
            Assert.IsTrue(javascript.DelayExecution);
            Assert.HasCount(1, postcode.EvidenceProperties);
            Assert.AreEqual("location.javascript", postcode.EvidenceProperties.Single());
        }

        /// <summary>
        /// For a resource key with access only to device detection properties,
        /// test that two requests are made using the same user-agent and no 
        /// other device detection evidence results in a cache miss, followed 
        /// by a cache hit.
        /// </summary>
        [TestMethod]
        public void ValidateCacheHitOrMiss_SameUserAgent()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";
            
            _jsonResponse = @"{ ""device"": { ""ismobile"": true } }";
            ConfigureMockedClient(r => true);

            var engine = new CloudRequestEngineBuilder(
                _loggerFactory, 
                _httpClient)
            .SetResourceKey(resourceKey)
            .SetCacheSize(10)
            .SetCacheHitOrMiss(true)
            .Build();

            using var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build();
            var data1 = pipeline.CreateFlowData();
            data1.AddEvidence("query.User-Agent", userAgent);

            data1.Process();

            Assert.IsFalse(data1.GetFromElement(engine).CacheHit, "cache miss should occur.");

            var data2 = pipeline.CreateFlowData();
            data2.AddEvidence("query.User-Agent", userAgent);

            data2.Process();

            Assert.IsTrue(data2.GetFromElement(engine).CacheHit, "cache hit should occur.");
        }

        /// <summary>
        /// For a resource key with access only to device detection properties,
        /// test two requests made using the same user-agent. The second has a
        /// x-operamini-phone-ua header. Both requests should be cache misses.
        /// </summary>
        [TestMethod]
        public void ValidateCacheHitOrMiss_SameUserAgent_AdditionalHeaders()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";
            string xOperaMiniUA1 = "SonyEricsson/W810i";
            string xOperaMiniUA2 = "Nokia/3310";

            _evidenceKeysResponse = "[ \"query.User-Agent\", \"header.X-OperaMini-Phone-UA\" ]";

            _jsonResponse = @"{ ""device"": { ""ismobile"": true } }";
            ConfigureMockedClient(r => true);

            var engine = new CloudRequestEngineBuilder(
                _loggerFactory, 
                _httpClient)
            .SetResourceKey(resourceKey)
            .SetCacheSize(10)
            .SetCacheHitOrMiss(true)
            .Build();

            using var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build();
            var data1 = pipeline.CreateFlowData();
            data1.AddEvidence("query.User-Agent", userAgent);
            data1.AddEvidence("header.X-OperaMini-Phone-UA", xOperaMiniUA1);

            data1.Process();

            Assert.IsFalse(data1.GetFromElement(engine).CacheHit, "cache miss should occur.");

            var data2 = pipeline.CreateFlowData();
            data2.AddEvidence("query.User-Agent", userAgent);
            data2.AddEvidence("header.X-OperaMini-Phone-UA", xOperaMiniUA2);

            data2.Process();

            Assert.IsFalse(data2.GetFromElement(engine).CacheHit, "cache miss should occur.");
        }

        /// <summary>
        /// Whether three requests, one with a value, one without it, and one
        /// with another value, share an answer, by the key of the value.
        /// </summary>
        [TestMethod]
        [DataRow(false, "query.kept")]
        [DataRow(false, "header.kept")]
        [DataRow(false, "Header.KEPT")]
        [DataRow(false, "server.kept")]
        [DataRow(false, "kept")]
        [DataRow(false, "header.dotted.name")]
        [DataRow(false, "header.51D_x")]
        [DataRow(false, "server.51d_x")]
        [DataRow(true, "header.other")]
        [DataRow(true, "header.x51D_x")]
        public void ValidateCacheHitOrMiss_ByName(bool hit, string key)
        {
            _evidenceKeysResponse = "[ \"query.User-Agent\", \"query.kept\", \"query.dotted.name\" ]";
            _jsonResponse = @"{ ""device"": { ""ismobile"": true } }";
            ConfigureMockedClient(r => true);

            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey("resource_key")
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true)
                .Build();

            using var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build();
            var hits = new List<bool>();
            foreach (var value in new[] { "first", null, "second" })
            {
                using var data = pipeline.CreateFlowData();
                data.AddEvidence("query.User-Agent", "iPhone");
                if (value != null)
                {
                    data.AddEvidence(key, value);
                }
                data.Process();
                hits.Add(data.GetFromElement(engine).CacheHit);
            }

            CollectionAssert.AreEqual(new[] { false, hit, hit }, hits);
        }

        /// <summary>
        /// For a resource key with differing levels of access, test two 
        /// requests made using the same user-agent but with different lat/lon
        /// values. The lat/lon values are 51D_ values, which are part of the
        /// cache key whether or not the cloud lists them, so the second
        /// request is never answered from the cache.
        /// </summary>
        [TestMethod]
        // Access to device detection only
        [DataRow(false, "query.User-Agent")]
        // Access to device detection and geo-location
        [DataRow(false, "query.User-Agent", "query.51d_pos_latitude", "query.51d_pos_longitude")]
        // Access to geo-location only
        [DataRow(false, "query.51d_pos_latitude", "query.51d_pos_longitude")]
        public void ValidateCacheHitOrMiss_SameUserAgent_DifferentLocation(bool hit, params string[] evidenceKeys)
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";
            string latlon1 = "51";
            string latlon2 = "1";

            _evidenceKeysResponse = $"[ \"{string.Join("\", \"", evidenceKeys)}\" ]";

            _jsonResponse = @"{ ""device"": { ""ismobile"": true } }";
            ConfigureMockedClient(r => true);

            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
            .SetResourceKey(resourceKey)
            .SetCacheSize(10)
            .SetCacheHitOrMiss(true)
            .Build();

            using var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build();
            var data1 = pipeline.CreateFlowData();
            data1.AddEvidence("query.User-Agent", userAgent);
            data1.AddEvidence("query.51d_pos_latitude", latlon1);
            data1.AddEvidence("query.51d_pos_longitude", latlon1);
            data1.Process();

            Assert.IsFalse(data1.GetFromElement(engine).CacheHit, "cache miss should occur.");

            var data2 = pipeline.CreateFlowData();
            data2.AddEvidence("query.User-Agent", userAgent);
            data2.AddEvidence("query.51d_pos_latitude", latlon2);
            data2.AddEvidence("query.51d_pos_longitude", latlon2);

            data2.Process();

            Assert.AreEqual(hit, data2.GetFromElement(engine).CacheHit, $"cache hit {(hit ? "should" : "shouldn't")} occur.");
        }

        /// <summary>
        /// For a resource key with differing levels of access, test two 
        /// requests made using a different user-agent but the same lat/lon
        /// values.
        /// </summary>
        [TestMethod]
        // Access to device detection only
        [DataRow(false, "query.User-Agent")]
        // Access to device detection and geo-location
        [DataRow(false, "query.User-Agent", "query.51d_pos_latitude", "query.51d_pos_longitude")]
        // Access to geo-location only
        [DataRow(true, "query.51d_pos_latitude", "query.51d_pos_longitude")]
        public void ValidateCacheHitOrMiss_DifferentUserAgent_SameLocation(bool hit, params string[] evidenceKeys)
        {
            string resourceKey = "resource_key";
            string userAgent1 = "iPhone";
            string userAgent2 = "Samsung";
            string latlon = "51";

            _evidenceKeysResponse = $"[ \"{string.Join("\", \"", evidenceKeys)}\" ]";

            _jsonResponse = @"{ ""device"": { ""ismobile"": true } }";
            ConfigureMockedClient(r => true);

            var engine = new CloudRequestEngineBuilder(
                _loggerFactory, 
                _httpClient)
            .SetResourceKey(resourceKey)
            .SetCacheSize(10)
            .SetCacheHitOrMiss(true)
            .Build();

            using var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build();
            var data1 = pipeline.CreateFlowData();
            data1.AddEvidence("query.User-Agent", userAgent1);
            data1.AddEvidence("query.51d_pos_latitude", latlon);
            data1.AddEvidence("query.51d_pos_longitude", latlon);
            data1.Process();

            Assert.IsFalse(data1.GetFromElement(engine).CacheHit, "cache miss should occur.");

            var data2 = pipeline.CreateFlowData();
            data2.AddEvidence("query.User-Agent", userAgent2);
            data2.AddEvidence("query.51d_pos_latitude", latlon);
            data2.AddEvidence("query.51d_pos_longitude", latlon);

            data2.Process();

            Assert.AreEqual(hit, data2.GetFromElement(engine).CacheHit, $"cache hit {(hit ? "should" : "shouldn't")} occur.");
        }

        /// <summary>
        /// A response with a top-level fodid member holds a 51Did created for
        /// that one request, so it is never stored in the cache or served from
        /// it. Two requests with the same Evidence each go to the cloud service
        /// and each receive the 51Did it created.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/287d773def38f75d3dbb8ea544de197124d45462/pipeline-specification/features/caching.md#values-created-for-one-request">Specification</see>
        /// </summary>
        [TestMethod]
        [DataRow("fodid")]
        [DataRow("FODID")]
        [DataRow("Fodid")]
        public void Cache_ResponseWithFodid_NeverStoredOrServed(
            string member)
        {
            ConfigureMockedClient(r => true);
            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey("resource_key")
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true)
                .Build();
            using var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine).Build();

            _jsonResponse =
                $"{{\"device\":{{\"ismobile\":true}},\"{member}\":\"first\"}}";
            using (var first = pipeline.CreateFlowData())
            {
                first.AddEvidence("query.User-Agent", "iPhone");
                first.Process();
                Assert.IsFalse(first.GetFromElement(engine).CacheHit);
                StringAssert.Contains(
                    first.GetFromElement(engine).JsonResponse, "first");
            }

            _jsonResponse =
                $"{{\"device\":{{\"ismobile\":true}},\"{member}\":\"second\"}}";
            using (var second = pipeline.CreateFlowData())
            {
                second.AddEvidence("query.User-Agent", "iPhone");
                second.Process();
                Assert.IsFalse(second.GetFromElement(engine).CacheHit,
                    "A response with a 51Did must not be served from the cache.");
                var json = second.GetFromElement(engine).JsonResponse;
                StringAssert.Contains(json, "second");
                Assert.IsFalse(json.Contains("first"));
            }

            VerifyJsonRequests(Times.Exactly(2));
        }

        /// <summary>
        /// A response made for one visitor is never stored in the cache or
        /// served from it. That covers the browser tests' script and a
        /// sealed Human Confidence result, which is HumanConfidence text
        /// other than High, Medium or Low whatever HumanConfidenceSource
        /// says, as a sealed result can be Passive or Active. Unknown is not
        /// a HumanConfidence value, so it counts as sealed. Two requests
        /// with the same Evidence each go to the cloud service.
        /// </summary>
        [TestMethod]
        [DataRow("\"browserderived\":{{\"SomeCheckJavaScript\":\"run {0}\"}}",
            DisplayName = "A browserderived Property, no list or metadata")]
        [DataRow("\"BrowserDerived\":{{\"AnotherCheckJavaScript\":\"run {0}\"}}",
            DisplayName = "A browserderived Property, other element case")]
        [DataRow("\"derived\":{{\"humanconfidence\":\"sealed-{0}\"," +
            "\"humanconfidencesource\":\"Passive\"}}",
            DisplayName = "Sealed Passive result")]
        [DataRow("\"derived\":{{\"humanconfidence\":\"sealed-{0}\"," +
            "\"humanconfidencesource\":\"Active\"}}",
            DisplayName = "Sealed Active result")]
        [DataRow("\"Derived\":{{\"HumanConfidence\":\"sealed-{0}\"}}",
            DisplayName = "Sealed result with no source")]
        [DataRow("\"derived\":{{\"humanconfidence\":\"Unknown\"," +
            "\"humanconfidencesource\":\"Passive\"}},\"marker\":\"{0}\"",
            DisplayName = "Unknown, which is not a value")]
        [DataRow("\"derived\":{{\"humanconfidence\":\"UNKNOWN\"}},\"marker\":\"{0}\"",
            DisplayName = "Unknown, other letter case")]
        public void Cache_ResponseMadeForOneVisitor_NeverStoredOrServed(
            string part)
        {
            ConfigureMockedClient(r => true);
            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey("resource_key")
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true)
                .Build();
            using var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine).Build();

            foreach (var marker in new[] { "first", "second" })
            {
                _jsonResponse = "{\"device\":{\"ismobile\":true}," +
                    string.Format(
                        System.Globalization.CultureInfo.InvariantCulture,
                        part,
                        marker) +
                    "}";
                using var data = pipeline.CreateFlowData();
                data.AddEvidence("query.User-Agent", "iPhone");
                data.Process();
                Assert.IsFalse(data.GetFromElement(engine).CacheHit,
                    "A response made for one visitor must not be served " +
                    "from the cache.");
                StringAssert.Contains(
                    data.GetFromElement(engine).JsonResponse, marker);
            }

            VerifyJsonRequests(Times.Exactly(2));
        }

        /// <summary>
        /// A response that carries nothing made for one visitor is cached.
        /// That covers an unsealed HumanConfidence value, being High, Medium
        /// or Low, whether HumanConfidenceSource is Active or Passive, a
        /// null or blank HumanConfidence, an empty browser tests' script,
        /// and a fodid member that is not at the top level.
        /// </summary>
        [TestMethod]
        [DataRow("{\"device\":{\"ismobile\":true}}")]
        [DataRow("{\"device\":{\"fodid\":\"nested\"}}")]
        [DataRow("{\"derived\":{\"humanconfidence\":\"High\"," +
            "\"humanconfidencesource\":\"Active\"}}",
            DisplayName = "Unsealed Active value")]
        [DataRow("{\"derived\":{\"humanconfidence\":\"low\"," +
            "\"humanconfidencesource\":\"Passive\"}}",
            DisplayName = "Unsealed Passive value")]
        [DataRow("{\"derived\":{\"humanconfidence\":\"Medium\"}}",
            DisplayName = "Unsealed value with no source")]
        [DataRow("{\"derived\":{\"humanconfidence\":null," +
            "\"humanconfidencesource\":null}}",
            DisplayName = "Null value")]
        [DataRow("{\"derived\":{\"humanconfidence\":\"\"," +
            "\"humanconfidencesource\":\"Active\"}}",
            DisplayName = "Blank value")]
        [DataRow("{\"derived\":{\"humanconfidence\":\"   \"}}",
            DisplayName = "White space value")]
        [DataRow("{\"browserderived\":{\"SomeCheckJavaScript\":null}}",
            DisplayName = "A browserderived Property with no value")]
        [DataRow("{\"browserderived\":{\"SomeCheckJavaScript\":\"\"}}",
            DisplayName = "A browserderived Property that is empty")]
        public void Cache_ResponseForAnyVisitor_Cached(string response)
        {
            ConfigureMockedClient(r => true);
            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey("resource_key")
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true)
                .Build();
            using var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine).Build();

            _jsonResponse = response;
            for (int i = 0; i < 2; i++)
            {
                using (var data = pipeline.CreateFlowData())
                {
                    data.AddEvidence("query.User-Agent", "iPhone");
                    data.Process();
                    Assert.AreEqual(i == 1, data.GetFromElement(engine).CacheHit);
                }
            }

            VerifyJsonRequests(Times.Once());
        }

        /// <summary>
        /// A browserderived Property the response's javascriptProperties list
        /// names, as browserderived.&lt;name&gt; in any letter case, holds a
        /// JavaScript value, so the response is made for one visitor and is
        /// not stored. The made-up name is not written into the package. This
        /// covers the list route and its letter case.
        /// </summary>
        [TestMethod]
        [DataRow("browserderived.SomeCheckJavaScript",
            DisplayName = "list route")]
        [DataRow("BROWSERDERIVED.somecheckjavascript",
            DisplayName = "list route, other letter case")]
        public void Cache_ListedJavaScriptProperty_NeverStored(string entry)
        {
            ConfigureMockedClient(r => true);
            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey("resource_key")
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true)
                .Build();
            using var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine).Build();

            foreach (var marker in new[] { "first", "second" })
            {
                _jsonResponse = "{\"device\":{\"ismobile\":true}," +
                    "\"browserderived\":{\"SomeCheckJavaScript\":\"run " +
                    marker + "\"}," +
                    "\"javascriptProperties\":[\"" + entry + "\"]}";
                using var data = pipeline.CreateFlowData();
                data.AddEvidence("query.User-Agent", "iPhone");
                data.Process();
                Assert.IsFalse(data.GetFromElement(engine).CacheHit,
                    "A listed JavaScript Property must not be served from " +
                    "the cache.");
                StringAssert.Contains(
                    data.GetFromElement(engine).JsonResponse, marker);
            }

            VerifyJsonRequests(Times.Exactly(2));
        }

        /// <summary>
        /// A browserderived Property the accessible Properties give the
        /// JavaScript type, its name matched in a different letter case and
        /// the list not naming it, holds a JavaScript value, so the response
        /// is made for one visitor and is not stored.
        /// </summary>
        [TestMethod]
        public void Cache_AccessibleJavaScriptProperty_NeverStored()
        {
            _accessiblePropertiesResponse = "{\"Products\": {" +
                "\"browserderived\": {\"DataTier\": \"tier\",\"Properties\": [" +
                "{\"Name\": \"SomeCheckJavaScript\",\"Type\": \"JavaScript\"," +
                "\"Category\": \"Browser\"}]}," +
                "\"device\": {\"DataTier\": \"tier\",\"Properties\": [" +
                "{\"Name\": \"ismobile\",\"Type\": \"Boolean\"," +
                "\"Category\": \"Device\"}]}}}";
            ConfigureMockedClient(r => true);
            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey("resource_key")
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true)
                .Build();
            using var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine).Build();

            foreach (var marker in new[] { "first", "second" })
            {
                _jsonResponse = "{\"device\":{\"ismobile\":true}," +
                    "\"browserderived\":{\"somecheckjavascript\":\"run " +
                    marker + "\"}}";
                using var data = pipeline.CreateFlowData();
                data.AddEvidence("query.User-Agent", "iPhone");
                data.Process();
                Assert.IsFalse(data.GetFromElement(engine).CacheHit,
                    "An accessible JavaScript Property must not be served " +
                    "from the cache.");
                StringAssert.Contains(
                    data.GetFromElement(engine).JsonResponse, marker);
            }

            VerifyJsonRequests(Times.Exactly(2));
        }

        /// <summary>
        /// A browserderived Property the accessible Properties give another
        /// type, and which the list does not name, is not JavaScript, so a
        /// response that holds only it is cached.
        /// </summary>
        [TestMethod]
        public void Cache_NonJavaScriptBrowserDerivedProperty_Cached()
        {
            _accessiblePropertiesResponse = "{\"Products\": {" +
                "\"browserderived\": {\"DataTier\": \"tier\",\"Properties\": [" +
                "{\"Name\": \"SomeLabel\",\"Type\": \"String\"," +
                "\"Category\": \"Browser\"}]}," +
                "\"device\": {\"DataTier\": \"tier\",\"Properties\": [" +
                "{\"Name\": \"ismobile\",\"Type\": \"Boolean\"," +
                "\"Category\": \"Device\"}]}}}";
            ConfigureMockedClient(r => true);
            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey("resource_key")
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true)
                .Build();
            using var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine).Build();

            _jsonResponse = "{\"device\":{\"ismobile\":true}," +
                "\"browserderived\":{\"SomeLabel\":\"a label\"}}";
            for (int i = 0; i < 2; i++)
            {
                using (var data = pipeline.CreateFlowData())
                {
                    data.AddEvidence("query.User-Agent", "iPhone");
                    data.Process();
                    Assert.AreEqual(i == 1,
                        data.GetFromElement(engine).CacheHit,
                        "A non-JavaScript browserderived Property must not " +
                        "stop caching.");
                }
            }

            VerifyJsonRequests(Times.Once());
        }

        /// <summary>
        /// Only Properties of the browserderived element count. The same name
        /// under another element, even listed in javascriptProperties under
        /// that element, does not stop caching.
        /// </summary>
        [TestMethod]
        public void Cache_JavaScriptNameUnderAnotherElement_Cached()
        {
            ConfigureMockedClient(r => true);
            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey("resource_key")
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true)
                .Build();
            using var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine).Build();

            _jsonResponse = "{\"device\":{\"ismobile\":true," +
                "\"SomeCheckJavaScript\":\"run first\"}," +
                "\"javascriptProperties\":[\"device.SomeCheckJavaScript\"]}";
            for (int i = 0; i < 2; i++)
            {
                using (var data = pipeline.CreateFlowData())
                {
                    data.AddEvidence("query.User-Agent", "iPhone");
                    data.Process();
                    Assert.AreEqual(i == 1,
                        data.GetFromElement(engine).CacheHit,
                        "A JavaScript Property under another element must " +
                        "not stop caching.");
                }
            }

            VerifyJsonRequests(Times.Once());
        }

        /// <summary>
        /// The generic pass-through engine reads every Property of its
        /// element, with the type the accessible Properties give it, so more
        /// than one JavaScript Property reaches the Flow Data, and the engine
        /// names none of them. The made-up names stand for any browser test.
        /// </summary>
        [TestMethod]
        public void PassThrough_ReadsEveryJavaScriptProperty()
        {
            _accessiblePropertiesResponse = "{\"Products\": {" +
                "\"browserderived\": {\"DataTier\": \"tier\",\"Properties\": [" +
                "{\"Name\": \"SomeCheckJavaScript\",\"Type\": \"JavaScript\"," +
                "\"Category\": \"Browser\"}," +
                "{\"Name\": \"AnotherCheckJavaScript\",\"Type\": \"JavaScript\"," +
                "\"Category\": \"Browser\"}]}}}";
            _jsonResponse = "{\"browserderived\":{" +
                "\"somecheckjavascript\":\"window.__tests={token:1};\"," +
                "\"anothercheckjavascript\":\"window.__more={token:2};\"}," +
                "\"javascriptProperties\":[" +
                "\"browserderived.somecheckjavascript\"," +
                "\"browserderived.anothercheckjavascript\"]}";
            ConfigureMockedClient(r => true);
            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey("resource_key")
                .Build();
            var passThrough = new CloudPassThroughEngineBuilder(
                _loggerFactory, "browserderived").Build();
            using var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine)
                .AddFlowElement(passThrough)
                .Build();

            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.User-Agent", "iPhone");
            data.Process();

            var values = data.GetFromElement(passThrough).AsDictionary();
            foreach (var expected in new[]
            {
                ("somecheckjavascript", "window.__tests"),
                ("anothercheckjavascript", "window.__more"),
            })
            {
                Assert.IsTrue(values.ContainsKey(expected.Item1),
                    $"'{expected.Item1}' did not reach the Flow Data.");
                var value = values[expected.Item1]
                    as FiftyOne.Pipeline.Engines.Data.IAspectPropertyValue;
                Assert.IsTrue(value.HasValue,
                    $"'{expected.Item1}' had no value.");
                Assert.IsInstanceOfType(value.Value,
                    typeof(FiftyOne.Pipeline.Core.Data.Types.JavaScript));
                StringAssert.Contains(value.Value.ToString(), expected.Item2);
            }
        }

        /// <summary>
        /// A browser must not cache a page's script built from a pass-through
        /// element that holds a script to run. One whose scripts are empty
        /// does not stop it.
        /// </summary>
        [TestMethod]
        [DataRow("some script", true)]
        [DataRow("", false)]
        public void PassThrough_NoCache_OnlyWithAScript(
            string script, bool expected)
        {
            _accessiblePropertiesResponse = "{\"Products\": {" +
                "\"browserderived\": {\"DataTier\": \"tier\",\"Properties\": [" +
                "{\"Name\": \"SomeName\",\"Type\": \"String\",\"Category\": \"Browser\"}," +
                "{\"Name\": \"SomeCheckJavaScript\",\"Type\": \"JavaScript\"," +
                "\"Category\": \"Browser\"}]}}}";
            _jsonResponse = "{\"browserderived\":{\"somename\":\"a value\"," +
                "\"somecheckjavascript\":\"" + script + "\"}}";
            ConfigureMockedClient(r => true);
            var passThrough = new CloudPassThroughEngineBuilder(
                _loggerFactory, "browserderived").Build();
            using var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(
                    new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                        .SetResourceKey("resource_key")
                        .Build())
                .AddFlowElement(passThrough)
                .Build();

            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.User-Agent", "iPhone");
            data.Process();

            Assert.AreEqual(expected, ((FiftyOne.Pipeline.Engines.Data.INoCacheData)
                data.GetFromElement(passThrough)).NoCache);
        }

        /// <summary>
        /// With lazy loading and a results cache, Process returns before the
        /// cloud service answers, and whether the result is cached is decided
        /// once the answer has arrived. A response without a 51Did is then
        /// served from the cache, and one with a 51Did is not.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/287d773def38f75d3dbb8ea544de197124d45462/pipeline-specification/advanced-features/lazy-loading.md">Specification</see>
        /// </summary>
        [TestMethod]
        [DataRow("{\"device\":{\"ismobile\":true}}", true)]
        [DataRow("{\"device\":{\"ismobile\":true},\"fodid\":\"one\"}", false)]
        public void Cache_LazyLoading_ProcessReturnsBeforeTheAnswer(
            string response, bool hit)
        {
            ConfigureMockedClient(r => true);
            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey("resource_key")
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true)
                // The answer is held until Process has returned, so the
                // limit on the request is longer than the wait for that.
                .SetTimeOutSeconds(2 * HangGuardSeconds)
                .SetLazyLoading(new LazyLoadingConfiguration(HangGuardMs))
                .Build();
            using var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine).Build();

            _jsonResponse = response;
            using (var gate = new ManualResetEventSlim(false))
            using (var first = pipeline.CreateFlowData())
            {
                _jsonResponseGate = gate;
                first.AddEvidence("query.User-Agent", "iPhone");
                var process = Task.Run(() => first.Process());
                bool returned;
                try
                {
                    returned = process.Wait(HangGuardMs);
                }
                finally
                {
                    gate.Set();
                }
                Assert.IsTrue(returned,
                    "Process must return before the cloud service answers.");
                Assert.IsTrue(first.GetFromElement(engine).ProcessTask
                    .Wait(HangGuardMs));
                StringAssert.Contains(
                    first.GetFromElement(engine).JsonResponse, "ismobile");
            }
            _jsonResponseGate = null;

            using (var second = pipeline.CreateFlowData())
            {
                second.AddEvidence("query.User-Agent", "iPhone");
                second.Process();
                Assert.IsTrue(second.GetFromElement(engine).ProcessTask
                    .Wait(HangGuardMs));
                Assert.AreEqual(hit, second.GetFromElement(engine).CacheHit,
                    $"cache hit {(hit ? "should" : "shouldn't")} occur.");
            }

            VerifyJsonRequests(hit ? Times.Once() : Times.Exactly(2));
        }

        private void VerifyJsonRequests(Times times)
        {
            _handlerMock.Protected().Verify(
                "SendAsync",
                times,
                ItExpr.Is<HttpRequestMessage>(req =>
                    req.Method == HttpMethod.Post &&
                    req.RequestUri.AbsolutePath.ToLower().EndsWith("json")),
                ItExpr.IsAny<CancellationToken>());
        }

        /// <summary>
        /// Check that a cache hit must short-circuit the
        /// HTTP call entirely. Two identical Process() calls must result in
        /// exactly ONE request reaching the cloud json endpoint. A refactor that
        /// kept the flag but dropped the short-circuit would pass the existing
        /// tests but fail this one.
        /// </summary>
        [TestMethod]
        public void ValidateCacheHitOnly_NoHttpRequestOnRepeat()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";

            _jsonResponse = @"{ ""device"": { ""ismobile"": true } }";
            ConfigureMockedClient(r => true);

            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey(resourceKey)
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true)
                .Build();

            using (var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine).Build())
            {
                var data1 = pipeline.CreateFlowData();
                data1.AddEvidence("query.User-Agent", userAgent);
                data1.Process();
                Assert.IsFalse(
                    data1.GetFromElement(engine).CacheHit,
                    "first request should miss the cache.");

                var data2 = pipeline.CreateFlowData();
                data2.AddEvidence("query.User-Agent", userAgent);
                data2.Process();
                Assert.IsTrue(
                    data2.GetFromElement(engine).CacheHit,
                    "second request should hit the cache.");
            }

            // The cache hit must short-circuit the HTTP call: only the first
            // request reaches the cloud json endpoint.
            VerifyJsonRequestCount(1);
        }

        /// <summary>
        /// Check that Evidence key names are matched case-insensitively,
        /// so 'query.User-Agent' and 'query.user-agent' with the same value 
        /// must produce the same cache key. The second request should hit the 
        /// cache and make no HTTP call.
        /// </summary>
        [TestMethod]
        public void ValidateCacheKeyCaseInsensitive()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";

            _jsonResponse = @"{ ""device"": { ""ismobile"": true } }";
            ConfigureMockedClient(r => true);

            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey(resourceKey)
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true)
                .Build();

            using (var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine).Build())
            {
                var data1 = pipeline.CreateFlowData();
                data1.AddEvidence("query.User-Agent", userAgent);
                data1.Process();
                Assert.IsFalse(
                    data1.GetFromElement(engine).CacheHit, 
                    "first request should miss the cache.");

                var data2 = pipeline.CreateFlowData();
                // Same key, differing only in case.
                data2.AddEvidence("query.user-agent", userAgent);
                data2.Process();
                Assert.IsTrue(data2.GetFromElement(engine).CacheHit,
                    "evidence key differing only in case should hit the cache.");
            }

            VerifyJsonRequestCount(1);
        }

        /// <summary>
        /// Check that Evidence values are compared case-sensitively, so
        /// 'iPhone' and 'IPHONE' under the same key must produce two cache
        /// entries. Both requests should miss the cache and each should make
        /// its own HTTP call.
        /// </summary>
        [TestMethod]
        public void ValidateCacheKeyValueCaseSensitive()
        {
            string resourceKey = "resource_key";

            _jsonResponse = @"{ ""device"": { ""ismobile"": true } }";
            ConfigureMockedClient(r => true);

            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey(resourceKey)
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true)
                .Build();

            using (var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine).Build())
            {
                var data1 = pipeline.CreateFlowData();
                data1.AddEvidence("query.User-Agent", "iPhone");
                data1.Process();
                Assert.IsFalse(
                    data1.GetFromElement(engine).CacheHit,
                    "first request should miss the cache.");

                var data2 = pipeline.CreateFlowData();
                // Same key, value differing only in case.
                data2.AddEvidence("query.User-Agent", "IPHONE");
                data2.Process();
                Assert.IsFalse(data2.GetFromElement(engine).CacheHit,
                    "evidence value differing only in case should miss the cache.");
            }

            VerifyJsonRequestCount(2);
        }

        /// <summary>
        /// Check that the cache key is built from a sorted projection of the
        /// evidence (FlowData.GenerateKey orders by filter order, then key),
        /// so the insertion order of evidence must not change the key.
        /// Submitting the same two evidence values in opposite order should 
        /// hit the cache.
        /// </summary>
        [TestMethod]
        public void ValidateCacheKeyOrderInsensitive()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";
            string latitude = "51";

            _evidenceKeysResponse = "[ \"query.User-Agent\", \"query.51d_pos_latitude\" ]";
            _jsonResponse = @"{ ""device"": { ""ismobile"": true } }";
            ConfigureMockedClient(r => true);

            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey(resourceKey)
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true)
                .Build();

            using (var pipeline = new PipelineBuilder(_loggerFactory)
                .AddFlowElement(engine).Build())
            {
                var data1 = pipeline.CreateFlowData();
                data1.AddEvidence("query.User-Agent", userAgent);
                data1.AddEvidence("query.51d_pos_latitude", latitude);
                data1.Process();
                Assert.IsFalse(
                    data1.GetFromElement(engine).CacheHit,
                    "first request should miss the cache.");

                var data2 = pipeline.CreateFlowData();
                // Same values, reverse insertion order.
                data2.AddEvidence("query.51d_pos_latitude", latitude);
                data2.AddEvidence("query.User-Agent", userAgent);
                data2.Process();
                Assert.IsTrue(data2.GetFromElement(engine).CacheHit,
                    "evidence insertion order should not affect the cache key.");
            }

            VerifyJsonRequestCount(1);
        }

        /// <summary>
        /// Submitting far more distinct evidence sets than the 
        /// cache size must evict some of them, so re-submitting them all 
        /// cannot be all-hits and must generate fresh HTTP requests.
        /// Check that no regressions that disable eviction (unbounded cache)
        /// have been introduced.
        /// </summary>
        [TestMethod]
        public void ValidateCacheEviction()
        {
            string resourceKey = "resource_key";
            const int cacheSize = 2;
            // Far more distinct entries than the cache bound, so eviction is
            // guaranteed regardless of the approximate per-list behaviour.
            var userAgents = Enumerable.Range(0, 50).Select(i => $"UA-{i}").ToArray();

            _jsonResponse = @"{ ""device"": { ""ismobile"": true } }";
            ConfigureMockedClient(r => true);

            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey(resourceKey)
                .SetCacheSize(cacheSize)
                .SetCacheHitOrMiss(true)
                .Build();

            using (var pipeline = new PipelineBuilder(_loggerFactory)
                    .AddFlowElement(engine).Build())
            {
                // First pass: distinct evidence, all miss, overflowing the cache.
                foreach (var ua in userAgents)
                {
                    var data = pipeline.CreateFlowData();
                    data.AddEvidence("query.User-Agent", ua);
                    data.Process();
                    Assert.IsFalse(data.GetFromElement(engine).CacheHit,
                        $"first sighting of '{ua}' should miss the cache.");
                }

                // Second pass: count survivors. Some must have been evicted.
                int hits = 0;
                foreach (var ua in userAgents)
                {
                    var data = pipeline.CreateFlowData();
                    data.AddEvidence("query.User-Agent", ua);
                    data.Process();
                    if (data.GetFromElement(engine).CacheHit)
                    {
                        hits++;
                    }
                }

                Assert.IsLessThan(
                    userAgents.Length,
                    hits, 
                    $"cache retained all {userAgents.Length} entries with size " +
                    $"{cacheSize}; eviction did not occur.");
            }

            // First pass has 50 misses and the second pass adds at least one 
            // more miss, so the json endpoint should see more than 50 requests.
            VerifyJsonRequestCountAtLeast(userAgents.Length + 1);
        }

        /// <summary>
        /// Check that adding one extra evidence key to an otherwise-cached
        /// request changes the cache key, so it must miss and make a second 
        /// HTTP request.
        /// </summary>
        [TestMethod]
        public void ValidateCacheMiss_OneExtraEvidenceKey()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";
            string latitude = "51";

            _evidenceKeysResponse = "[ \"query.User-Agent\", \"query.51d_pos_latitude\" ]";
            _jsonResponse = @"{ ""device"": { ""ismobile"": true } }";
            ConfigureMockedClient(r => true);

            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey(resourceKey)
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true)
                .Build();

            using (var pipeline = new PipelineBuilder(_loggerFactory)
                    .AddFlowElement(engine).Build())
            {
                var data1 = pipeline.CreateFlowData();
                data1.AddEvidence("query.User-Agent", userAgent);
                data1.Process();
                Assert.IsFalse(data1.GetFromElement(engine)
                .CacheHit, "first request should miss the cache.");

                var data2 = pipeline.CreateFlowData();
                data2.AddEvidence("query.User-Agent", userAgent);
                // One additional whitelisted evidence key.
                data2.AddEvidence("query.51d_pos_latitude", latitude);
                data2.Process();
                Assert.IsFalse(data2.GetFromElement(engine).CacheHit,
                    "adding an extra evidence key should miss the cache.");
            }

            VerifyJsonRequestCount(2);
        }

        /// <summary>
        /// Check that the same evidence key with a different value misses 
        /// the cache and makes a second HTTP request.
        /// </summary>
        [TestMethod]
        public void ValidateCacheMiss_SameKeyDifferentValue()
        {
            string resourceKey = "resource_key";

            _jsonResponse = @"{ ""device"": { ""ismobile"": true } }";
            ConfigureMockedClient(r => true);

            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey(resourceKey)
                .SetCacheSize(10)
                .SetCacheHitOrMiss(true)
                .Build();

            using (var pipeline = new PipelineBuilder(_loggerFactory)
            .AddFlowElement(engine).Build())
            {
                var data1 = pipeline.CreateFlowData();
                data1.AddEvidence("query.User-Agent", "iPhone");
                data1.Process();
                Assert.IsFalse(data1.GetFromElement(engine)
                .CacheHit, "first request should miss the cache.");

                var data2 = pipeline.CreateFlowData();
                data2.AddEvidence("query.User-Agent", "Samsung");
                data2.Process();
                Assert.IsFalse(data2.GetFromElement(engine).CacheHit,
                    "same key with a different value should miss the cache.");
            }

            VerifyJsonRequestCount(2);
        }

        /// <summary>
        /// Verify that the cloud json endpoint received exactly
        /// <paramref name="times"/> POST requests. The mock distinguishes the
        /// three cloud endpoints by URL suffix; only '...json' requests are
        /// counted here, so the 'evidencekeys'/'accessibleproperties' calls
        /// made during Build() are excluded.
        /// </summary>
        private void VerifyJsonRequestCount(int times)
        {
            _handlerMock.Protected().Verify(
               "SendAsync",
               Times.Exactly(times),
               ItExpr.Is<HttpRequestMessage>(req =>
                  req.Method == HttpMethod.Post
                  && req.RequestUri.AbsolutePath.ToLower().EndsWith("json")),
               ItExpr.IsAny<CancellationToken>()
            );
        }

        /// <summary>
        /// As <see cref="VerifyJsonRequestCount(int)"/> but asserts a lower
        /// bound, for cases where the exact count is non-deterministic.
        /// </summary>
        private void VerifyJsonRequestCountAtLeast(int times)
        {
            _handlerMock.Protected().Verify(
               "SendAsync",
               Times.AtLeast(times),
               ItExpr.Is<HttpRequestMessage>(req =>
                  req.Method == HttpMethod.Post
                  && req.RequestUri.AbsolutePath.ToLower().EndsWith("json")),
               ItExpr.IsAny<CancellationToken>()
            );
        }

        /// <summary>
        /// Verify that the request to the cloud service will contain
        /// the configured origin header value.
        /// </summary>
        [TestMethod]
        public void OriginHeader()
        {
            string resourceKey = "resource_key";
            string origin = "51degrees.com";
            string userAgent = "test";

            ConfigureMockedClient(r => true);
            var engine = new CloudRequestEngineBuilder(_loggerFactory, _httpClient)
                .SetResourceKey(resourceKey)
                .SetCloudRequestOrigin(origin)
                .Build();

            using (var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build())
            {
                var data = pipeline.CreateFlowData();
                data.AddEvidence("query.User-Agent", userAgent);

                data.Process();
            }

            _handlerMock.Protected().Verify(
               "SendAsync",
               Times.Exactly(1), // we expected a single external request
               ItExpr.Is<HttpRequestMessage>(req =>
                  req.Method == HttpMethod.Post  // we expected a POST request
                  // The origin header must contain the expected value
                  && ((req.Content.Headers.Contains(Constants.ORIGIN_HEADER_NAME)
                      && req.Content.Headers.GetValues(Constants.ORIGIN_HEADER_NAME).Contains(origin)) ||
                      (req.Headers.Contains(Constants.ORIGIN_HEADER_NAME)
                      && req.Headers.GetValues(Constants.ORIGIN_HEADER_NAME).Contains(origin)))
               ),
               ItExpr.IsAny<CancellationToken>()
            );
        }

        /// <summary>
        /// Check that errors from the cloud service will cause the
        /// appropriate data to be set in the CloudRequestException.
        /// Build performs the discovery requests against the cloud
        /// service, so the exception is expected from Build.
        /// </summary>
        [TestMethod]
        public void ValidateErrorHandling_HttpDataSetInException()
        {
            string resourceKey = "resource_key";

            try
            {
                var engine = new CloudRequestEngineBuilder(
                    _loggerFactory,
                    new HttpClient())
                    .SetResourceKey(resourceKey)
                    .SetTimeOutSeconds(_cloudTimeoutSeconds)
                    .Build();
                Assert.Fail("Expected exception did not occur");
            }
            catch (CloudRequestException ex)
            {
                Assert.IsGreaterThan(0, ex.HttpStatusCode, "Status code should not be 0");
                Assert.IsNotNull(ex.ResponseHeaders, "Response headers not populated");
                Assert.IsNotEmpty(ex.ResponseHeaders, "Response headers not populated");
            }
        }

        /// <summary>
        /// Verify that an exception throw by the task that is returned by HttpClient.SendAsync
        /// will be handled and wrapped in nice informative CloudRequestException. 
        /// </summary>
        [TestMethod]
        public void ValidateErrorHandling_ExceptionInRequestTask()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";
            Exception exception = null;

            ConfigureMockedClient(r => true, true);
            var engine = new CloudRequestEngineBuilder(
                _loggerFactory,
                _httpClient)
                .SetResourceKey(resourceKey)
                .Build();

            try
            {
                using var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build();
                var data = pipeline.CreateFlowData();
                data.AddEvidence("query.User-Agent", userAgent);
                data.Process();
            }
            catch (Exception ex)
            {
                exception = ex;
            }

            Assert.IsNotNull(exception, "Expected exception to occur");
            Assert.IsInstanceOfType(exception, typeof(AggregateException));
            var aggEx = exception as AggregateException;
            Assert.HasCount(1, aggEx.InnerExceptions);
            var realEx = aggEx.InnerExceptions[0];
            Assert.IsInstanceOfType(realEx, typeof(CloudRequestException));
        }

        /// <summary>
        /// Verify that an exception throw by the task that is returned by HttpClient.SendAsync
        /// will be handled and wrapped in nice informative CloudRequestException. 
        /// </summary>
        [TestMethod]
        public void ValidateErrorHandling_ExceptionInRequestTaskSuppressed()
        {
            string resourceKey = "resource_key";
            string userAgent = "iPhone";

            ConfigureMockedClient(r => true, true);
            var engine = new CloudRequestEngineBuilder(
                _loggerFactory, 
                _httpClient)
                .SetResourceKey(resourceKey)
                .Build();


            using var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).SetSuppressProcessExceptions(true).Build();
            var data = pipeline.CreateFlowData();
            data.AddEvidence("query.User-Agent", userAgent);
            data.Process();

            Assert.IsNotNull(data.Errors);
            Assert.HasCount(1, data.Errors);
            var error = data.Errors[0];
            Assert.IsInstanceOfType<FlowElements.CloudRequestEngine>(error.FlowElement);
            var exception = error.ExceptionData;

            Assert.IsNotNull(exception, "Expected exception to occur");
            Assert.IsInstanceOfType<CloudRequestException>(exception);
        }

        /// <summary>
        /// Verify that Build fetches the accessible properties and evidence
        /// keys from the cloud service exactly once, and that processing
        /// does not trigger any further discovery requests.
        /// </summary>
        [TestMethod]
        public void Build_PerformsDiscovery_ProcessMakesNoFurtherDiscoveryRequests()
        {
            string resourceKey = "resource_key";
            ConfigureMockedClient(r => true);

            var engine = new CloudRequestEngineBuilder(
                _loggerFactory,
                _httpClient)
                .SetResourceKey(resourceKey)
                .Build();

            // Build must have called each discovery endpoint exactly once.
            VerifyDiscoveryRequests(Times.Exactly(1));

            using (var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build())
            {
                var data = pipeline.CreateFlowData();
                data.AddEvidence("query.User-Agent", "iPhone");

                data.Process();
            }

            // Processing must not have triggered any further discovery
            // requests.
            VerifyDiscoveryRequests(Times.Exactly(1));
            _handlerMock.Protected().Verify(
               "SendAsync",
               Times.Exactly(1),
               ItExpr.Is<HttpRequestMessage>(req =>
                  req.Method == HttpMethod.Post
                  && req.RequestUri == expectedUri
               ),
               ItExpr.IsAny<CancellationToken>()
            );
        }

        /// <summary>
        /// Verify that a transient failure (5xx) from the discovery
        /// endpoints does not cause Build to throw, and that the
        /// discovery requests are retried and succeed when the engine
        /// is used after the cloud service has recovered.
        /// </summary>
        [TestMethod]
        public void Build_TransientDiscoveryError_ReturnsEngine_AndRetriesOnFirstUse()
        {
            string resourceKey = "resource_key";

            _accessiblePropertiesResponseStatus = HttpStatusCode.ServiceUnavailable;
            _evidenceKeysResponseStatus = HttpStatusCode.ServiceUnavailable;

            ConfigureMockedClient(r => true);

            // Build must succeed despite the cloud service being
            // temporarily unavailable.
            var engine = new CloudRequestEngineBuilder(
                _loggerFactory,
                _httpClient)
                .SetResourceKey(resourceKey)
                .Build();

            Assert.IsNotNull(engine);
            Assert.IsFalse(engine.IsDisposed);
            VerifyDiscoveryRequests(Times.Exactly(1));

            // The cloud service comes back up.
            _accessiblePropertiesResponseStatus = HttpStatusCode.OK;
            _evidenceKeysResponseStatus = HttpStatusCode.OK;

            // First use must retry the discovery requests and succeed.
            // Note that Process does not use EvidenceKeyFilter itself
            // (GetContent sends all evidence), so access both values the
            // way a consumer such as the web integration would.
            Assert.IsTrue(engine.PublicProperties.Count > 0);
            Assert.IsNotNull(engine.EvidenceKeyFilter);
            using (var pipeline = new PipelineBuilder(_loggerFactory).AddFlowElement(engine).Build())
            {
                var data = pipeline.CreateFlowData();
                data.AddEvidence("query.User-Agent", "iPhone");

                data.Process();

                var result = data.GetFromElement(engine).JsonResponse;
                Assert.AreEqual("{\"device\":{\"value\":\"1\"}}", result);
            }

            // One failed attempt at Build plus one successful retry.
            VerifyDiscoveryRequests(Times.Exactly(2));
        }

        /// <summary>
        /// A 429 from either discovery endpoint means the cloud service is
        /// limiting the rate of requests for now (RFC 6585 section 4), so
        /// Build returns the engine rather than throwing, and first use
        /// retries discovery once the limit has passed.
        /// </summary>
        [TestMethod]
        [DataRow(true, false)]
        [DataRow(false, true)]
        [DataRow(true, true)]
        public void Build_RateLimitedDiscovery_ReturnsEngine_AndRetriesOnFirstUse(
            bool propertiesLimited, bool evidenceKeysLimited)
        {
            if (propertiesLimited)
            {
                _accessiblePropertiesResponseStatus =
                    HttpStatusCode.TooManyRequests;
            }
            if (evidenceKeysLimited)
            {
                _evidenceKeysResponseStatus = HttpStatusCode.TooManyRequests;
            }

            ConfigureMockedClient(r => true);

            var engine = new CloudRequestEngineBuilder(
                _loggerFactory,
                _httpClient)
                .SetResourceKey("resource_key")
                .Build();

            Assert.IsNotNull(engine);
            Assert.IsFalse(engine.IsDisposed);
            VerifyDiscoveryRequests(Times.Exactly(1));

            // The rate limit passes.
            _accessiblePropertiesResponseStatus = HttpStatusCode.OK;
            _evidenceKeysResponseStatus = HttpStatusCode.OK;

            Assert.IsTrue(engine.PublicProperties.Count > 0);
            Assert.IsNotNull(engine.EvidenceKeyFilter);

            // One rate limited attempt at Build plus one retry for each
            // endpoint that did not answer, and none for one that did.
            _handlerMock.Protected().Verify(
               "SendAsync",
               propertiesLimited ? Times.Exactly(2) : Times.Exactly(1),
               ItExpr.Is<HttpRequestMessage>(req =>
                  req.RequestUri.AbsolutePath.ToLower()
                    .EndsWith("accessibleproperties")),
               ItExpr.IsAny<CancellationToken>());
            _handlerMock.Protected().Verify(
               "SendAsync",
               evidenceKeysLimited ? Times.Exactly(2) : Times.Exactly(1),
               ItExpr.Is<HttpRequestMessage>(req =>
                  req.RequestUri.AbsolutePath.ToLower()
                    .EndsWith("evidencekeys")),
               ItExpr.IsAny<CancellationToken>());
        }

        /// <summary>
        /// A 4xx other than 429 from one discovery endpoint still makes
        /// Build throw when the other answers 429.
        /// </summary>
        [TestMethod]
        public void Build_DefinitiveErrorBesideRateLimit_Throws()
        {
            _accessiblePropertiesResponseStatus = HttpStatusCode.Unauthorized;
            _evidenceKeysResponseStatus = HttpStatusCode.TooManyRequests;

            ConfigureMockedClient(_ => true);

            var exception = Assert.ThrowsExactly<CloudRequestException>(() =>
            {
                new CloudRequestEngineBuilder(
                    _loggerFactory,
                    _httpClient)
                    .SetResourceKey("resource_key")
                    .Build();
            });
            Assert.AreEqual(401, exception.HttpStatusCode);
        }

        /// <summary>
        /// Verify that Build does not throw when the cloud service is
        /// unreachable at the network level (for example a DNS failure or
        /// connection refused - the scenario from issue #44), so that a
        /// temporary cloud outage cannot prevent application startup.
        /// </summary>
        [TestMethod]
        public void Build_CloudUnreachable_ReturnsEngine()
        {
            string resourceKey = "resource_key";

            _handlerMock = new Mock<HttpMessageHandler>(MockBehavior.Strict);
            _handlerMock
               .Protected()
               .Setup<Task<HttpResponseMessage>>(
                  "SendAsync",
                  ItExpr.Is<HttpRequestMessage>(r => r.Method == HttpMethod.Get),
                  ItExpr.IsAny<CancellationToken>()
               )
               .ThrowsAsync(new HttpRequestException(
                   "The remote name could not be resolved: 'cloud.51degrees.com'"));
            _httpClient = new HttpClient(_handlerMock.Object);

            var engine = new CloudRequestEngineBuilder(
                _loggerFactory,
                _httpClient)
                .SetResourceKey(resourceKey)
                .Build();

            Assert.IsNotNull(engine);
            Assert.IsFalse(engine.IsDisposed);
        }

        /// <summary>
        /// Document the interaction between a transient warmup failure and
        /// an aggressive recovery configuration: the failed warmup attempts
        /// count towards the failures-to-enter-recovery threshold, so first
        /// use within the recovery period throws
        /// <see cref="CloudRequestEngineTemporarilyUnavailableException"/>
        /// rather than retrying, and the engine heals once the recovery
        /// period has passed.
        /// </summary>
        [TestMethod]
        public void Build_TransientError_AggressiveRecovery_HealsAfterRecoveryPeriod()
        {
            string resourceKey = "resource_key";

            _accessiblePropertiesResponseStatus = HttpStatusCode.ServiceUnavailable;
            _evidenceKeysResponseStatus = HttpStatusCode.ServiceUnavailable;

            ConfigureMockedClient(r => true);

            var engine = new ClockedBuilder(
                () => _now,
                _loggerFactory,
                _httpClient)
                .SetResourceKey(resourceKey)
                .SetUseExponentialBackoff(false)
                .SetRecoverySeconds(0.2)
                .SetFailuresToEnterRecovery(1)
                .Build();

            // The cloud service comes back up immediately...
            _accessiblePropertiesResponseStatus = HttpStatusCode.OK;
            _evidenceKeysResponseStatus = HttpStatusCode.OK;

            // ...but the engine is still within the recovery period, so
            // use throws rather than retrying.
            Assert.ThrowsExactly<CloudRequestEngineTemporarilyUnavailableException>(() =>
            {
                var _ = engine.PublicProperties;
            });

            // Once the recovery period has passed, the engine heals.
            _now += TimeSpan.FromSeconds(0.2) + Tick;
            Assert.IsTrue(engine.PublicProperties.Count > 0);
        }

        /// <summary>
        /// Verify that a definitive failure (4xx) from the evidence keys
        /// endpoint also causes Build to throw, not just a failure from
        /// the accessible properties endpoint.
        /// </summary>
        [TestMethod]
        public void Build_EvidenceKeysError_Throws()
        {
            string resourceKey = "resource_key";

            _evidenceKeysResponse = "Status code: 404, '*evidencekeys' method not found";
            _evidenceKeysResponseStatus = HttpStatusCode.NotFound;

            ConfigureMockedClient(_ => true);

            Assert.ThrowsExactly<CloudRequestException>(() =>
            {
                var engine = new CloudRequestEngineBuilder(
                    _loggerFactory,
                    _httpClient)
                    .SetResourceKey(resourceKey)
                    .Build();
            });
        }

        /// <summary>
        /// Verify that when the discovery requests fail definitively (4xx),
        /// the engine that Build created internally is disposed before the
        /// exception is thrown to the caller.
        /// </summary>
        [TestMethod]
        public void Build_Failure_DisposesEngine()
        {
            string resourceKey = "resource_key";

            _accessiblePropertiesResponse = @"{ ""errors"":[""resource_key not a valid resource key""]}";
            _accessiblePropertiesResponseStatus = HttpStatusCode.BadRequest;

            ConfigureMockedClient(_ => true);

            var builder = new EngineCapturingBuilder(
                _loggerFactory,
                _httpClient);

            Assert.ThrowsExactly<CloudRequestException>(() =>
            {
                var engine = builder
                    .SetResourceKey(resourceKey)
                    .Build();
            });

            Assert.IsNotNull(builder.LastEngine,
                "The engine should have been created before warmup failed.");
            Assert.IsTrue(builder.LastEngine.IsDisposed,
                "The engine should have been disposed when warmup failed.");
        }

        /// <summary>
        /// The time on the clock a <see cref="ClockedBuilder"/> is given.
        /// It moves only when a test moves it.
        /// </summary>
        private TimeSpan _now = TimeSpan.FromHours(1);

        /// <summary>
        /// The smallest step the clock can take.
        /// </summary>
        private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

        /// <summary>
        /// Builds an engine that measures its recovery period, and the
        /// window its failures count in, with the clock of a test.
        /// </summary>
        private class ClockedBuilder : CloudRequestEngineBuilder
        {
            private readonly Func<TimeSpan> _clock;

            public ClockedBuilder(
                Func<TimeSpan> clock,
                ILoggerFactory loggerFactory,
                HttpClient httpClient)
                : base(loggerFactory, httpClient)
            {
                _clock = clock;
            }

            internal override WindowedFailHandler CreateFailHandler(
                IRecoveryStrategy strategy, ILogger logger)
            {
                if (strategy is SimpleRecoveryStrategy simple)
                {
                    simple.Clock = _clock;
                }
                else
                {
                    ((ExponentialBackoffRecoveryStrategy)strategy).Clock =
                        _clock;
                }
                var handler = base.CreateFailHandler(strategy, logger);
                handler.Clock = _clock;
                return handler;
            }
        }

        /// <summary>
        /// Builder that captures the engine instance it creates so that
        /// tests can inspect the engine even when Build throws.
        /// </summary>
        private class EngineCapturingBuilder : CloudRequestEngineBuilder
        {
            public FlowElements.CloudRequestEngine LastEngine { get; private set; }

            public EngineCapturingBuilder(
                ILoggerFactory loggerFactory,
                HttpClient httpClient)
                : base(loggerFactory, httpClient)
            {
            }

            protected override FlowElements.CloudRequestEngine NewEngine(
                List<string> properties)
            {
                LastEngine = base.NewEngine(properties);
                return LastEngine;
            }
        }

        /// <summary>
        /// Verify the number of requests made to each of the two
        /// discovery endpoints.
        /// </summary>
        private void VerifyDiscoveryRequests(Times times)
        {
            _handlerMock.Protected().Verify(
               "SendAsync",
               times,
               ItExpr.Is<HttpRequestMessage>(req =>
                  req.Method == HttpMethod.Get
                  && req.RequestUri.AbsolutePath.ToLower().EndsWith("accessibleproperties")
               ),
               ItExpr.IsAny<CancellationToken>()
            );
            _handlerMock.Protected().Verify(
               "SendAsync",
               times,
               ItExpr.Is<HttpRequestMessage>(req =>
                  req.Method == HttpMethod.Get
                  && req.RequestUri.AbsolutePath.ToLower().EndsWith("evidencekeys")
               ),
               ItExpr.IsAny<CancellationToken>()
            );
        }

        /// <summary>
        /// Setup _httpClient to respond with the configured messages.
        /// </summary>
        private void ConfigureMockedClient(
            Func<HttpRequestMessage, bool> expectedJsonParameters,
            bool throwExceptionOnJsonRequest = false)
        {
            // ARRANGE
            _handlerMock = new Mock<HttpMessageHandler>(MockBehavior.Strict);
            // Set up the JSON response.
            var setup = _handlerMock
               .Protected()
               // Setup the PROTECTED method to mock
               .Setup<Task<HttpResponseMessage>>(
                  "SendAsync",
                  ItExpr.Is<HttpRequestMessage>(r => expectedJsonParameters(r)
                      && r.RequestUri.AbsolutePath.ToLower().EndsWith("json")),
                  ItExpr.IsAny<CancellationToken>()
               );
                        
            if (throwExceptionOnJsonRequest)
            {
                // Configure the call to the json endpoint to throw an exception.
                var task = new Task<HttpResponseMessage>(() => throw new Exception("TEST"));
                // We have to start the task or it will never actually run!
                task.Start();
                setup.Returns(task);
            } 
            else 
            { 
               // Prepare the expected response of the mocked http call
               setup.ReturnsAsync(() =>
                {
                    _jsonResponseGate?.Wait();
                    return new HttpResponseMessage()
                    {
                        StatusCode = _jsonResponseStatus,
                        Content = new StringContent(_jsonResponse),
                    };
                })
               .Verifiable();
            }

            // Set up the evidencekeys response.
            _handlerMock
               .Protected()
               // Setup the PROTECTED method to mock
               .Setup<Task<HttpResponseMessage>>(
                  "SendAsync",
                  ItExpr.Is<HttpRequestMessage>(r =>
                      r.RequestUri.AbsolutePath.ToLower().EndsWith("evidencekeys")),
                  ItExpr.IsAny<CancellationToken>()
               )
               // prepare the expected response of the mocked http call
               .ReturnsAsync(() => new HttpResponseMessage()
               {
                   StatusCode = _evidenceKeysResponseStatus,
                   Content = new StringContent(_evidenceKeysResponse),
               })
               .Verifiable();
            // Set up the accessibleproperties response.
            _handlerMock
               .Protected()
               // Setup the PROTECTED method to mock
               .Setup<Task<HttpResponseMessage>>(
                  "SendAsync",
                  ItExpr.Is<HttpRequestMessage>(r =>
                      r.RequestUri.AbsolutePath.ToLower().EndsWith("accessibleproperties")),
                  ItExpr.IsAny<CancellationToken>()
               )
               // prepare the expected response of the mocked http call
               .ReturnsAsync(() => new HttpResponseMessage()
               {
                   StatusCode = _accessiblePropertiesResponseStatus,
                   Content = new StringContent(_accessiblePropertiesResponse),
               })
               .Verifiable();

            // use real http client with mocked handler here
            _httpClient = new HttpClient(_handlerMock.Object);
        }

        public TestContext TestContext { get; set; }
    }
}
