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

using FiftyOne.Common.TestHelpers;
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using FiftyOne.Pipeline.JavaScriptBuilder.Data;
using FiftyOne.Pipeline.JavaScriptBuilder.FlowElement;
using FiftyOne.Pipeline.JsonBuilder.Data;
using FiftyOne.Pipeline.JsonBuilder.FlowElement;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.JavaScript.Tests
{
    /// <summary>
    /// A page's script and the three requests it makes afterwards, through a
    /// Pipeline with a Cloud Request Engine over a stand-in for the cloud
    /// service. Everything the page needs still reaches the service, whether
    /// or not it is one of the script's parameters.
    /// </summary>
    [TestClass]
    public class PageFlowTests
    {
        private const string SealedResult = "a-made-up-sealed-value";

        /// <summary>
        /// What the page's address gives every request.
        /// </summary>
        private static readonly (string Key, object Value)[] _request =
        {
            ("query.client-ip", "203.0.113.7"),
            ("query.ja4", "t13d1516h2_8daaf6152771_b186095e22b6"),
            ("query.h2", "1:65536;4:6291456|15663105|0|m,a,s,p"),
            ("query.51D_field", "a-51d-value"),
        };

        /// <summary>
        /// Answers discovery, and records the fields of each data request.
        /// </summary>
        private sealed class Cloud : HttpMessageHandler
        {
            public List<Dictionary<string, string>> Calls { get; } =
                new List<Dictionary<string, string>>();

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                var path = request.RequestUri.AbsolutePath.ToLowerInvariant();
                string body;
                if (path.EndsWith("evidencekeys"))
                {
                    body = "['header.user-agent','query.user-agent'," +
                        "'query.client-ip','query.ja4','query.h2'," +
                        "'query.humanconfidence','query.transaction']";
                }
                else if (path.EndsWith("accessibleproperties"))
                {
                    body = "{'Products':{'derived':{'DataTier':'CloudV4'," +
                        "'Properties':[" +
                        "{'Name':'HumanConfidence','Type':'String'," +
                        "'Category':'Bot Detection'}," +
                        "{'Name':'HumanConfidenceSource','Type':'String'," +
                        "'Category':'Bot Detection'}]}}}";
                }
                else
                {
                    var sent = await request.Content.ReadAsStringAsync(
                        cancellationToken);
                    Calls.Add(sent.Split('&')
                        .Select(p => p.Split('=', 2))
                        .ToDictionary(
                            p => WebUtility.UrlDecode(p[0]),
                            p => WebUtility.UrlDecode(p[1]),
                            StringComparer.OrdinalIgnoreCase));
                    body = "{'derived':{'humanconfidence':'Low'," +
                        "'humanconfidencesource':'Passive'}}";
                }
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body.Replace('\'', '"')),
                };
            }
        }

        [TestMethod]
        public void ScriptThenThreeRounds_TheCloudGetsWhatThePageSends()
        {
            var loggers = new TestLoggerFactory();
            var cloud = new Cloud();
            using var client = new HttpClient(cloud);
            var engine = new CloudRequestEngineBuilder(loggers, client)
                .SetEndPoint("https://cloud.example.test/api/v4/")
                .SetResourceKey("a-made-up-resource")
                .SetLicenseKey("a-made-up-license")
                .Build();
            using var pipeline = new PipelineBuilder(loggers)
                .AddFlowElement(new SequenceElementBuilder(loggers).Build())
                .AddFlowElement(engine)
                .AddFlowElement(new DerivedCloudEngineBuilder(loggers).Build())
                .AddFlowElement(new JsonBuilderElementBuilder(loggers).Build())
                .AddFlowElement(new JavaScriptBuilderElementBuilder(loggers)
                    .SetHost("localhost")
                    .SetEndpoint("/51dpipeline/json")
                    .SetMinify(false)
                    .Build())
                .Build();

            var page = engine.IssueHumanConfidencePage();
            var transaction = page.ScriptUrl(
                    "https://cloud.example.test/api/v4/", "a-made-up-resource")
                .Split("transaction=")[1];

            // The script. Its Evidence is added directly, as the web
            // integration would not add the value nothing accepts.
            var script = Process(pipeline,
                d => d.Get<IJavaScriptBuilderElementData>().JavaScript,
                _request.Append(("query.field", "left-out")));

            var parameters = AcceptedParametersTests.Parameters(script);
            CollectionAssert.AreEquivalent(
                _request.ToDictionary(
                    r => r.Key.Substring("query.".Length),
                    r => WebUtility.UrlEncode((string)r.Value)),
                parameters);
            Assert.DoesNotContain("left-out", script);
            Assert.HasCount(1, cloud.Calls);
            var session = cloud.Calls[0]["session-id"];

            for (var round = 1; round <= 3; round++)
            {
                var evidence = _request.Concat(new (string, object)[]
                {
                    ("query.51D_posted", "posted-answer"),
                    ("cookie.51D_stored", "stored-answer"),
                    ("query.session-id", session),
                    ("query.sequence", round.ToString()),
                });
                if (round == 2)
                {
                    evidence = evidence.Concat(new (string, object)[]
                    {
                        ("query.humanconfidence", SealedResult),
                        ("query.humanconfidencepage", page.Id),
                    });
                }

                var json = Process(pipeline,
                    d => d.Get<IJsonBuilderElementData>().Json, evidence);

                Assert.IsNotNull(json);
                Assert.HasCount(round + 1, cloud.Calls);
                var call = cloud.Calls[round];
                foreach (var (key, value) in _request)
                {
                    Assert.AreEqual(
                        value, call[key.Substring("query.".Length)], key);
                }
                Assert.AreEqual("posted-answer", call["51D_posted"]);
                Assert.AreEqual("stored-answer", call["51D_stored"]);
                Assert.AreEqual(session, call["session-id"]);
                Assert.AreEqual((round + 1).ToString(), call["sequence"]);
                Assert.IsFalse(call.ContainsKey("humanconfidencepage"));
                Assert.AreEqual(
                    round == 2 ? SealedResult : null,
                    call.GetValueOrDefault("humanconfidence"));
                Assert.AreEqual(
                    round == 2 ? transaction : null,
                    call.GetValueOrDefault("transaction"));
            }
        }

        private static string Process(
            IPipeline pipeline,
            Func<Core.Data.IFlowData, string> read,
            IEnumerable<(string Key, object Value)> evidence)
        {
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("header.user-agent", "Mozilla/5.0");
            foreach (var (key, value) in evidence)
            {
                data.AddEvidence(key, value);
            }
            data.Process();
            return read(data);
        }
    }
}
