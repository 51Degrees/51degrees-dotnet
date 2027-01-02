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
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using FiftyOne.Pipeline.JsonBuilder.FlowElement;
using FiftyOne.Pipeline.Web.Adapters;
using FiftyOne.Pipeline.Web.Services;
using FiftyOne.Pipeline.Web.Shared.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Xml.Linq;

namespace FiftyOne.Pipeline.Web.Tests;

/// <summary>
/// What the Cloud Request Engine and usage sharing send of the
/// Authorization, Proxy-Authorization, and Referer headers of a web
/// request, and what the client-side endpoint's ETag and Vary header hold
/// of them, in a Pipeline whose cloud lists all three and which shares
/// all evidence.
/// </summary>
[TestClass]
public class SentHeadersTests
{
    private const string Path = "https://example.com/a";

    private const string Referer = Path + "?b=c";

    private const string OtherPath = "https://example.com/f";

    /// <summary>
    /// Answers the cloud service's endpoints, and keeps the body of every
    /// json request and the XML of every usage sharing message.
    /// </summary>
    private sealed class Remote : HttpMessageHandler
    {
        public ConcurrentQueue<string> Json { get; } =
            new ConcurrentQueue<string>();

        public ConcurrentQueue<string> Usage { get; } =
            new ConcurrentQueue<string>();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri.AbsolutePath.ToLowerInvariant();
            var body = string.Empty;
            if (path.EndsWith("evidencekeys"))
            {
                body = "[\"header.user-agent\", \"header.referer\", " +
                    "\"header.authorization\", \"header.proxy-authorization\"]";
            }
            else if (path.EndsWith("accessibleproperties"))
            {
                body = "{\"Products\": {\"device\": {\"DataTier\": \"tier\"," +
                    "\"Properties\": [{\"Name\": \"value\",\"Type\": \"String\"," +
                    "\"Category\": \"Device\"}]}}}";
            }
            else if (path.EndsWith("json"))
            {
                Json.Enqueue(await request.Content.ReadAsStringAsync(
                    cancellationToken));
                body = "{\"device\":{\"value\":\"1\"}}";
            }
            else
            {
                using var gzip = new GZipStream(
                    await request.Content.ReadAsStreamAsync(
                        cancellationToken),
                    CompressionMode.Decompress);
                using var reader = new StreamReader(gzip);
                Usage.Enqueue(await reader.ReadToEndAsync(
                    cancellationToken));
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body),
            };
        }
    }

    /// <summary>
    /// Accepts the keys it is given and keeps the values it finds.
    /// </summary>
    private sealed class ReadingElement :
        FlowElementBase<IElementData, IElementPropertyMetaData>
    {
        private readonly List<string> _keys;

        public ReadingElement(params string[] keys)
            : base(NullLogger<ReadingElement>.Instance)
        {
            _keys = new List<string>(keys);
            EvidenceKeyFilter = new EvidenceKeyFilterWhitelist(_keys);
        }

        public Dictionary<string, object> Read { get; } =
            new Dictionary<string, object>();

        public override string ElementDataKey => "reading";

        public override IEvidenceKeyFilter EvidenceKeyFilter { get; }

        public override IList<IElementPropertyMetaData> Properties { get; } =
            new List<IElementPropertyMetaData>();

        protected override void ProcessInternal(IFlowData data)
        {
            foreach (var key in _keys)
            {
                if (data.TryGetEvidence(key, out object value))
                {
                    Read[key] = value;
                }
            }
        }

        protected override void ManagedResourcesCleanup() { }

        protected override void UnmanagedResourcesCleanup() { }
    }

    private LoggerFactory _loggerFactory;
    private Remote _remote;
    private HttpClient _http;

    [TestInitialize]
    public void Init()
    {
        _loggerFactory = new LoggerFactory();
        _remote = new Remote();
        _http = new HttpClient(_remote);
    }

    [TestCleanup]
    public void Cleanup()
    {
        _http.Dispose();
        _loggerFactory.Dispose();
    }

    /// <summary>
    /// A Pipeline that asks the cloud, builds JSON, and shares all
    /// evidence, with any other elements given placed first.
    /// </summary>
    private IPipeline NewPipeline(params IFlowElement[] others)
    {
        var builder = new PipelineBuilder(_loggerFactory);
        foreach (var element in others)
        {
            builder.AddFlowElement(element);
        }
        return builder
            .AddFlowElement(
                new SequenceElementBuilder(_loggerFactory).Build())
            .AddFlowElement(
                new CloudRequestEngineBuilder(_loggerFactory, _http)
                    .SetResourceKey("key")
                    .Build())
            .AddFlowElement(
                new JsonBuilderElementBuilder(_loggerFactory).Build())
            .AddFlowElement(
                new ShareUsageBuilder(_loggerFactory, _http)
                    .SetSharePercentage(1)
                    .SetMinimumEntriesPerMessage(1)
                    .SetShareAllEvidence(true)
                    .Build())
            .Build();
    }

    /// <summary>
    /// Serves the JSON for a request with the headers and returns the
    /// response.
    /// </summary>
    private HttpResponse Serve(
        IPipeline pipeline,
        StringValues referer,
        StringValues authorization)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/51dpipeline/json";
        context.Request.QueryString =
            new QueryString("?session-id=abc&sequence=1");
        context.Request.Headers["User-Agent"] = "iPhone";
        context.Request.Headers["Referer"] = referer;
        context.Request.Headers["Authorization"] = authorization;
        context.Request.Headers["Proxy-Authorization"] = authorization;
        context.Response.Body = new MemoryStream();
        using var data = pipeline.CreateFlowData();
        new WebRequestEvidenceService(
            _loggerFactory.CreateLogger<WebRequestEvidenceService>())
            .AddEvidenceFromRequest(data, context.Request);
        data.Process();
        new ClientsidePropertyService(
            pipeline, NullLogger<ClientsidePropertyService>.Instance)
            .ServeJson(new ContextAdapter(context), data);
        return context.Response;
    }

    private static string ETag(HttpResponse response)
    {
        var eTag = response.Headers.ETag.ToString();
        Assert.IsFalse(string.IsNullOrEmpty(eTag),
            "The response must carry an ETag.");
        return eTag;
    }

    /// <summary>
    /// The names in the Vary header, in lower case.
    /// </summary>
    private static List<string> Vary(HttpResponse response) =>
        response.Headers.Vary.ToString()
            .Split(',')
            .Select(name => name.Trim().ToLowerInvariant())
            .ToList();

    /// <summary>
    /// The value of Referer in a usage sharing message.
    /// </summary>
    private static string SharedReferer(string usage) =>
        XDocument.Parse(usage).Descendants()
            .Single(e => string.Equals(
                (string)e.Attribute("Name"),
                "referer",
                StringComparison.OrdinalIgnoreCase)).Value;

    /// <summary>
    /// Neither message carries Authorization or Proxy-Authorization, both
    /// carry Referer without its query string, and another flow element
    /// reads the whole values.
    /// </summary>
    [TestMethod]
    public void WebRequest_MessagesFollowTheHeaderRules()
    {
        var reading = new ReadingElement(
            "header.authorization",
            "header.proxy-authorization",
            "header.referer");
        using (var pipeline = NewPipeline(reading))
        {
            Serve(pipeline, Referer, "header-value");
        }

        var json = HttpUtility.ParseQueryString(_remote.Json.Single());
        Assert.AreEqual(Path, json["referer"]);
        Assert.AreEqual("iPhone", json["user-agent"]);
        Assert.IsFalse(json.AllKeys.Any(k => json[k] == "header-value"));

        var usage = _remote.Usage.Single();
        Assert.IsFalse(usage.Contains("header-value"));
        Assert.AreEqual(Path, SharedReferer(usage));

        Assert.AreEqual("header-value", reading.Read["header.authorization"]);
        Assert.AreEqual(
            "header-value", reading.Read["header.proxy-authorization"]);
        Assert.AreEqual(Referer, reading.Read["header.referer"]);
    }

    /// <summary>
    /// A header sent twice is one value, joined with a comma, so Referer is
    /// cut at the first '?' of the two, and neither value of Authorization
    /// is sent.
    /// </summary>
    [TestMethod]
    public void WebRequest_HeaderSentTwice_FollowsTheHeaderRules()
    {
        using (var pipeline = NewPipeline())
        {
            Serve(
                pipeline,
                new StringValues(new[] { Referer, OtherPath + "?d=e" }),
                new StringValues(new[] { "first-value", "second-value" }));
        }

        var json = HttpUtility.ParseQueryString(_remote.Json.Single());
        Assert.AreEqual(Path, json["referer"]);
        var usage = _remote.Usage.Single();
        Assert.AreEqual(Path, SharedReferer(usage));
        foreach (var message in new[] { json.ToString(), usage })
        {
            Assert.IsFalse(message.Contains("first-value"));
            Assert.IsFalse(message.Contains("second-value"));
        }
    }

    /// <summary>
    /// The ETag is made from the values as the request supplied them, so
    /// requests that differ only in Referer's query string get different
    /// ETags.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/web-integration.md#cache-header-detail">Specification</see>
    /// </summary>
    [TestMethod]
    public void ETag_HoldsTheWholeReferer()
    {
        using var pipeline = NewPipeline();

        var eTag = ETag(Serve(pipeline, Referer, "one"));

        Assert.AreEqual(eTag, ETag(Serve(pipeline, Referer, "one")));
        Assert.AreNotEqual(eTag, ETag(Serve(pipeline, Path + "?d=e", "one")));
        Assert.AreNotEqual(eTag, ETag(Serve(pipeline, Path, "one")));
    }

    /// <summary>
    /// Where no flow element accepts Authorization, though the cloud lists
    /// it, the ETag doesn't depend on it and Vary doesn't name it.
    /// </summary>
    [TestMethod]
    public void ETagAndVary_LeaveOutAuthorization()
    {
        using var pipeline = NewPipeline();

        var first = Serve(pipeline, Referer, "one");

        Assert.AreEqual(ETag(first), ETag(Serve(pipeline, Referer, "two")));
        CollectionAssert.Contains(Vary(first), "referer");
        CollectionAssert.DoesNotContain(Vary(first), "authorization");
        CollectionAssert.DoesNotContain(Vary(first), "proxy-authorization");
    }

    /// <summary>
    /// Where another flow element accepts Authorization, its result can
    /// depend on the value, so the ETag does and Vary names the header.
    /// </summary>
    [TestMethod]
    public void ETagAndVary_AnotherElementAcceptsAuthorization_HoldIt()
    {
        using var pipeline = NewPipeline(
            new ReadingElement("header.authorization"));

        var first = Serve(pipeline, Referer, "one");

        Assert.AreEqual(ETag(first), ETag(Serve(pipeline, Referer, "one")));
        Assert.AreNotEqual(
            ETag(first), ETag(Serve(pipeline, Referer, "two")));
        CollectionAssert.Contains(Vary(first), "authorization");
        CollectionAssert.DoesNotContain(Vary(first), "proxy-authorization");
    }
}
