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
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.CloudRequestEngine.Tests
{
    /// <summary>
    /// The Cloud Request Engine never follows a redirect, on the json,
    /// accessibleproperties and evidencekeys calls alike. A redirect
    /// answer is a failure whose message names the endpoint and the status
    /// code and holds no credential.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/cloud-request-engine.md#http-requests">Specification</see>
    /// </summary>
    [TestClass]
    public class CloudRequestEngineRedirectTests
    {
        private const string LicenseKey = "LICENSEkeyZXCV98765";
        private const string ResourceKey = "RESOURCEkeyASDF4321";
        private const string SealedResult = "SEALEDresultQWERTY123456";

        [TestInitialize]
        public void Init()
        {
            Environment.SetEnvironmentVariable(
                Constants.CLOUD_ENDPOINT_ENV_VAR, null);
        }

        /// <summary>
        /// Answers the three endpoints, with a redirect on the one named,
        /// and records every address asked for.
        /// </summary>
        private sealed class Cloud : HttpMessageHandler
        {
            private readonly string _redirect;
            private readonly HttpStatusCode _status;

            public Cloud(string redirect, HttpStatusCode status)
            {
                _redirect = redirect;
                _status = status;
            }

            public List<string> Paths { get; } = new List<string>();

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                var path = request.RequestUri.Segments.Last();
                lock (Paths)
                {
                    Paths.Add(path);
                }
                if (path == _redirect)
                {
                    var redirect = new HttpResponseMessage(_status);
                    redirect.Headers.Location = new Uri(
                        "https://elsewhere.example.test/api/v4/" + path);
                    return Task.FromResult(redirect);
                }
                string body;
                switch (path)
                {
                    case Constants.EVIDENCE_KEYS_FILENAME:
                        body = "[\"header.user-agent\"]";
                        break;
                    case Constants.PROPERTIES_FILENAME:
                        body = "{\"Products\":{\"device\":{\"DataTier\":\"tier\"," +
                            "\"Properties\":[{\"Name\":\"IsMobile\"," +
                            "\"Type\":\"Boolean\",\"Category\":\"Device\"}]}," +
                            "\"derived\":{\"DataTier\":\"tier\"," +
                            "\"Properties\":[{\"Name\":\"HumanConfidence\"," +
                            "\"Type\":\"String\",\"Category\":\"Bot Detection\"}," +
                            "{\"Name\":\"HumanConfidenceSource\"," +
                            "\"Type\":\"String\",\"Category\":\"Bot Detection\"}]}}}";
                        break;
                    default:
                        body = "{\"device\":{\"ismobile\":false}}";
                        break;
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json"),
                });
            }
        }

        /// <summary>
        /// Builds a Pipeline of the engine and a Derived Cloud Engine over
        /// the transport given, processes one request that carries a sealed
        /// result for a page the engine issued, and gives every message the
        /// request produced, thrown or recorded, with the Flow Data's
        /// derived values where it got that far.
        /// </summary>
        private static (string Text, IDerivedCloudData Derived) Run(
            HttpClient http,
            string endpoint = null)
        {
            var text = new StringBuilder();
            IDerivedCloudData derived = null;
            var loggers = new RecordingLoggerFactory();
            try
            {
                var builder = new CloudRequestEngineBuilder(loggers, http)
                    .SetResourceKey(ResourceKey)
                    .SetLicenseKey(LicenseKey)
                    .SetRequestedProperties(new List<string> { "device.ismobile" });
                if (endpoint != null)
                {
                    builder.SetEndPoint(endpoint);
                }
                var engine = builder.Build();
                using var pipeline = new PipelineBuilder(loggers)
                    .AddFlowElement(engine)
                    .AddFlowElement(new DerivedCloudEngineBuilder(loggers).Build())
                    .SetSuppressProcessExceptions(true)
                    .Build();
                var page = engine.IssueHumanConfidencePage();
                using var data = pipeline.CreateFlowData();
                data.AddEvidence("header.user-agent", "Mozilla/5.0");
                data.AddEvidence("query.humanconfidence", SealedResult);
                data.AddEvidence("query.humanconfidencepage", page.Id);
                data.Process();
                foreach (var error in data.Errors ?? new List<IFlowError>())
                {
                    text.AppendLine(error.ExceptionData?.ToString());
                }
                derived = data.Get<IDerivedCloudData>();
                _ = derived.HumanConfidence;
                _ = derived.HumanConfidenceSource;
            }
            catch (Exception ex)
            {
                text.AppendLine(ex.ToString());
            }
            lock (loggers.Entries)
            {
                text.AppendLine(string.Join(Environment.NewLine, loggers.Entries));
            }
            return (text.ToString(), derived);
        }

        /// <summary>
        /// Keeps every log entry, with its exception, as text.
        /// </summary>
        private sealed class RecordingLoggerFactory : ILoggerFactory, ILogger
        {
            public List<string> Entries { get; } = new List<string>();

            public void AddProvider(ILoggerProvider provider) { }

            public ILogger CreateLogger(string categoryName) => this;

            public void Dispose() { }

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
                    Entries.Add(formatter(state, exception) + " " + exception);
                }
            }
        }

        private static void AssertNoCredential(string text)
        {
            foreach (var secret in new[] { LicenseKey, ResourceKey, SealedResult })
            {
                Assert.DoesNotContain(secret, text,
                    $"A credential appears in:{Environment.NewLine}{text}");
            }
        }

        /// <summary>
        /// A redirect answer to any of the three calls is a failure whose
        /// message names the endpoint and the status, and holds no
        /// credential. The engine makes no request to the address in the
        /// Location, and a redirected json call redeems nothing.
        /// </summary>
        [TestMethod]
        [DataRow(Constants.DATA_FILENAME, HttpStatusCode.Found)]
        [DataRow(Constants.DATA_FILENAME, HttpStatusCode.TemporaryRedirect)]
        [DataRow(Constants.PROPERTIES_FILENAME, HttpStatusCode.Found)]
        [DataRow(Constants.PROPERTIES_FILENAME, HttpStatusCode.TemporaryRedirect)]
        [DataRow(Constants.EVIDENCE_KEYS_FILENAME, HttpStatusCode.Found)]
        [DataRow(Constants.EVIDENCE_KEYS_FILENAME, HttpStatusCode.TemporaryRedirect)]
        public void Redirect_IsAFailure_NamingTheEndpointAndStatus(
            string endpoint,
            HttpStatusCode status)
        {
            var cloud = new Cloud(endpoint, status);
            using var http = new HttpClient(cloud);

            var (text, derived) = Run(http);

            StringAssert.Contains(text, "a redirect");
            StringAssert.Contains(text, Constants.CLOUD_URI_DEFAULT + endpoint + "'");
            StringAssert.Contains(text, ((int)status).ToString());
            AssertNoCredential(text);
            CollectionAssert.Contains(cloud.Paths, endpoint);
            if (endpoint == Constants.DATA_FILENAME)
            {
                Assert.AreEqual("Medium", derived.HumanConfidence.Value);
                Assert.IsFalse(derived.HumanConfidenceSource.HasValue);
                Assert.AreEqual(DerivedCloudEngine.NOT_REDEEMED_REQUEST_FAILED,
                    derived.HumanConfidenceSource.NoValueMessage);
            }
        }

        /// <summary>
        /// A stand-in answers 302 or 307 with a Location on a second
        /// stand-in's port, through a transport whose handler does not
        /// follow redirects, as the package's own builders and web
        /// integration make it. Nothing reaches the second port.
        /// </summary>
        [TestMethod]
        [DataRow(302)]
        [DataRow(307)]
        public void Redirect_RealStandIn_NothingReachesTheLocation(int status)
        {
            using var target = new LoopbackServer(200, "", "{}");
            using var redirecting = new LoopbackServer(
                status, $"Location: {target.Endpoint}json\r\n");
            using var http = new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false,
            });

            var (text, _) = Run(http, redirecting.Endpoint);

            Assert.IsTrue(redirecting.Requests > 0);
            Assert.AreEqual(0, target.Requests, "The redirect is not followed.");
            StringAssert.Contains(text, "a redirect");
            StringAssert.Contains(text, status.ToString());
            AssertNoCredential(text);
        }
    }
}
