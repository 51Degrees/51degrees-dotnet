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
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using FiftyOne.Pipeline.JavaScriptBuilder.Data;
using FiftyOne.Pipeline.JavaScriptBuilder.FlowElement;
using FiftyOne.Pipeline.JsonBuilder.Data;
using FiftyOne.Pipeline.JsonBuilder.FlowElement;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.HumanConfidence.Examples.Tests;

/// <summary>
/// The server route: a server makes the cloud call for a page, and the
/// package's own JavaScript Builder script, not the cloud's, runs the
/// browser tests in the page. The browser tests are JavaScript Properties of
/// the browserderived element, and the test names two made-up ones to show
/// any number run with no Property named.
/// </summary>
[TestClass]
public class ServerRoutePassThroughTests
{
    private const string Api = "https://cloud.example.test/api/v4/";
    private const string Resource = "resource-key";

    /// <summary>A JavaScript Property, as the stand-in hands it out.</summary>
    private const string Script1 = "window.__tests={token:1};";

    /// <summary>A second, to show any number run.</summary>
    private const string Script2 = "window.__more={token:2};";

    /// <summary>
    /// A stand-in for the cloud service that answers the discovery requests
    /// and a data request holding two JavaScript Properties of browserderived
    /// and the list that names them.
    /// </summary>
    private sealed class Cloud : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath.ToLowerInvariant();
            string body;
            if (path.EndsWith("evidencekeys"))
            {
                body = "['header.user-agent','query.client-ip']";
            }
            else if (path.EndsWith("accessibleproperties"))
            {
                body = "{'Products':{'browserderived':{'DataTier':'tier'," +
                    "'Properties':[" +
                    "{'Name':'SomeCheckJavaScript','Type':'JavaScript'," +
                    "'Category':'Browser'}," +
                    "{'Name':'AnotherCheckJavaScript','Type':'JavaScript'," +
                    "'Category':'Browser'}]}}}";
            }
            else
            {
                body = "{'browserderived':{" +
                    "'somecheckjavascript':'" + Script1 + "'," +
                    "'anothercheckjavascript':'" + Script2 + "'}," +
                    "'javascriptProperties':[" +
                    "'browserderived.somecheckjavascript'," +
                    "'browserderived.anothercheckjavascript']}";
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body.Replace('\'', '"')),
            });
        }
    }

    [TestMethod]
    public void ServerRoute_RunsEveryBrowserTestInThePageScript()
    {
        var loggers = NullLoggerFactory.Instance;
        using var pipeline = new PipelineBuilder(loggers)
            .AddFlowElement(new SequenceElementBuilder(loggers).Build())
            .AddFlowElement(new CloudRequestEngineBuilder(
                    loggers, new HttpClient(new Cloud()))
                .SetEndPoint(Api)
                .SetResourceKey(Resource)
                .Build())
            .AddFlowElement(new CloudPassThroughEngineBuilder(
                loggers, "browserderived").Build())
            .AddFlowElement(new JsonBuilderElementBuilder(loggers).Build())
            .AddFlowElement(new JavaScriptBuilderElementBuilder(loggers)
                .SetEndpoint("/51dpipeline/json")
                .SetMinify(false)
                .Build())
            .SetSuppressProcessExceptions(true)
            .Build();

        using var data = pipeline.CreateFlowData();
        data.AddEvidence("header.user-agent", "Mozilla/5.0");
        data.AddEvidence("query.client-ip", "192.0.2.10");
        data.Process();

        var json = data.Get<IJsonBuilderElementData>().Json;
        StringAssert.Contains(json, "browserderived.somecheckjavascript");
        StringAssert.Contains(json, "browserderived.anothercheckjavascript");

        var script = data.Get<IJavaScriptBuilderElementData>().JavaScript;
        StringAssert.Contains(script, "window.__tests",
            "The first browser test runs in the page's own script.");
        StringAssert.Contains(script, "window.__more",
            "The second runs too, so any number run with no Property named.");
    }
}
