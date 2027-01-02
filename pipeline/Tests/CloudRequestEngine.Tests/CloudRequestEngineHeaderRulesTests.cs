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
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace FiftyOne.Pipeline.CloudRequestEngine.Tests;

/// <summary>
/// The request to the cloud never carries the Authorization or
/// Proxy-Authorization header, and carries Referer without its query
/// string, whatever the cloud lists and the Pipeline accepts. The Evidence
/// itself is unchanged, so other flow elements read the whole values.
/// </summary>
[TestClass]
public class CloudRequestEngineHeaderRulesTests
{
    /// <summary>
    /// The keys the stand-in for the cloud lists, which include every
    /// header the rules are about.
    /// </summary>
    private static readonly string[] CloudKeys =
    {
        "header.user-agent",
        "header.authorization",
        "Header.Proxy-Authorization",
        "query.authorization",
        "query.proxy-authorization",
        "header.referer",
        "query.referer",
    };

    /// <summary>
    /// The longest a lazily loaded value is waited for, which only ends a
    /// hang.
    /// </summary>
    private const int LazyTimeoutMilliseconds = 60000;

    private const int CacheSize = 10;

    /// <summary>
    /// Answers the three endpoints the engine calls and keeps the body of
    /// every json request.
    /// </summary>
    private sealed class Cloud : HttpMessageHandler
    {
        public ConcurrentQueue<string> JsonBodies { get; } =
            new ConcurrentQueue<string>();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri.AbsolutePath.ToLowerInvariant();
            string body;
            if (path.EndsWith("evidencekeys"))
            {
                body = JsonSerializer.Serialize(CloudKeys);
            }
            else if (path.EndsWith("accessibleproperties"))
            {
                body = "{\"Products\": {\"device\": {\"DataTier\": \"tier\"," +
                    "\"Properties\": [{\"Name\": \"value\",\"Type\": \"String\"," +
                    "\"Category\": \"Device\"}]}}}";
            }
            else
            {
                JsonBodies.Enqueue(await request.Content.ReadAsStringAsync(
                    cancellationToken));
                body = "{\"device\":{\"value\":\"1\"}}";
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body),
            };
        }
    }

    /// <summary>
    /// Accepts the Evidence keys it is given and keeps the values it
    /// finds under them.
    /// </summary>
    private sealed class ReadingElement :
        FlowElementBase<IElementData, IElementPropertyMetaData>
    {
        private readonly List<string> _keys;

        public ReadingElement(
            ILoggerFactory loggerFactory,
            string elementDataKey,
            params string[] keys)
            : base(loggerFactory.CreateLogger<
                FlowElementBase<IElementData, IElementPropertyMetaData>>())
        {
            ElementDataKey = elementDataKey;
            _keys = new List<string>(keys);
            EvidenceKeyFilter = new EvidenceKeyFilterWhitelist(_keys);
        }

        public Dictionary<string, object> Read { get; } =
            new Dictionary<string, object>();

        public override string ElementDataKey { get; }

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
    private Cloud _cloud;

    [TestInitialize]
    public void Init()
    {
        _loggerFactory = new LoggerFactory();
        _cloud = new Cloud();
    }

    [TestCleanup]
    public void Cleanup()
    {
        _cloud.Dispose();
        _loggerFactory.Dispose();
    }

    // Each engine gets its own client, as an engine sets the timeout of its
    // client, which can't be changed after the first request.
    private CloudRequestEngineBuilder NewBuilder() =>
        new CloudRequestEngineBuilder(
                _loggerFactory,
                new HttpClient(_cloud, disposeHandler: false))
            .SetResourceKey("resource_key");

    /// <summary>
    /// Processes the Evidence beside a User-Agent, and waits for the
    /// answer where it is lazily loaded.
    /// </summary>
    private static void Process(
        IPipeline pipeline,
        FlowElements.CloudRequestEngine engine,
        params (string Key, object Value)[] evidence)
    {
        using var data = pipeline.CreateFlowData();
        data.AddEvidence("header.user-agent", "iPhone");
        foreach (var (key, value) in evidence)
        {
            data.AddEvidence(key, value);
        }
        data.Process();
        Assert.IsNotNull(data.GetFromElement(engine).JsonResponse);
    }

    /// <summary>
    /// Processes one Evidence value in a Pipeline whose other flow element
    /// accepts its key, and returns the fields of the json request.
    /// </summary>
    private NameValueCollection Send(string key, object value, bool lazy)
    {
        var builder = NewBuilder();
        if (lazy)
        {
            builder.SetLazyLoading(
                new LazyLoadingConfiguration(LazyTimeoutMilliseconds));
        }
        var engine = builder.Build();
        using (var pipeline = new PipelineBuilder(_loggerFactory)
            .AddFlowElement(new AcceptingElement(_loggerFactory, key))
            .AddFlowElement(engine)
            .Build())
        {
            Process(pipeline, engine, (key, value));
        }
        Assert.HasCount(1, _cloud.JsonBodies);
        _cloud.JsonBodies.TryPeek(out var sent);
        return HttpUtility.ParseQueryString(sent);
    }

    /// <summary>
    /// Authorization and Proxy-Authorization are not in the request, in any
    /// letter case, though the cloud lists them and another flow element
    /// accepts them.
    /// </summary>
    [TestMethod]
    [DataRow("header.authorization", false)]
    [DataRow("header.authorization", true)]
    [DataRow("Header.Authorization", false)]
    [DataRow("header.proxy-authorization", false)]
    [DataRow("HEADER.PROXY-AUTHORIZATION", true)]
    [DataRow("query.header.authorization", false)]
    public void Request_NeverCarriesAuthorization(string key, bool lazy)
    {
        var sent = Send(key, "header-value", lazy);

        foreach (var field in sent.AllKeys)
        {
            Assert.AreNotEqual("header-value", sent[field],
                $"'{key}' must not be in the request to the cloud.");
        }
        Assert.AreEqual("iPhone", sent["user-agent"]);
    }

    /// <summary>
    /// A header whose name only contains one of the names is sent whole, and
    /// so is a query parameter that has one of the names.
    /// </summary>
    [TestMethod]
    [DataRow("query.authorization", "authorization")]
    [DataRow("Query.Proxy-Authorization", "proxy-authorization")]
    [DataRow("query.referer", "referer")]
    [DataRow("header.x-authorization", "x-authorization")]
    [DataRow("header.authorization-info", "authorization-info")]
    [DataRow("header.x-referer", "x-referer")]
    public void Request_CarriesHeadersWithSimilarNamesWhole(
        string key,
        string field)
    {
        Assert.AreEqual("a?b", Send(key, "a?b", false)[field]);
    }

    /// <summary>
    /// Referer is cut from its first '?'. A value without one is sent as it
    /// is, and a value with nothing before it is sent empty, as an empty
    /// Referer is.
    /// </summary>
    [TestMethod]
    [DataRow("header.referer", "https://example.com/a/b?c=d&e=f?g", "https://example.com/a/b")]
    [DataRow("Header.Referer", "https://example.com/a/b?c=d", "https://example.com/a/b")]
    [DataRow("header.referer", "https://example.com/a#b", "https://example.com/a#b")]
    [DataRow("header.referer", "https://example.com/a?b=c#d", "https://example.com/a")]
    [DataRow("header.referer", "https://example.com/a#b?c=d", "https://example.com/a#b")]
    [DataRow("header.referer", "https://example.com/a%3Fb", "https://example.com/a%3Fb")]
    [DataRow("header.referer", "https://example.com/", "https://example.com/")]
    [DataRow("header.referer", "android-app://com.example/", "android-app://com.example/")]
    [DataRow("header.referer", "not an address", "not an address")]
    [DataRow("header.referer", "not an address?a=b", "not an address")]
    [DataRow("header.referer", "?a=b", "")]
    [DataRow("header.referer", "#a", "#a")]
    [DataRow("header.referer", "", "")]
    public void Request_CarriesRefererWithoutItsQueryString(
        string key,
        string value,
        string expected)
    {
        Assert.AreEqual(expected, Send(key, value, false)["referer"]);
        Assert.AreEqual(expected, ResendLazily(key, value));
    }

    /// <summary>
    /// A value that is not a string is cut as its text is.
    /// </summary>
    [TestMethod]
    public void Request_CarriesRefererThatIsNotAStringWithoutItsQueryString()
    {
        Assert.AreEqual(
            "https://example.com/a",
            Send(
                "header.referer",
                new System.Uri("https://example.com/a?b=c"),
                false)["referer"]);
    }

    /// <summary>
    /// Where two prefixes give the same name, the warning names both keys,
    /// and there is none for a header that is not sent.
    /// </summary>
    [TestMethod]
    public void ConflictWarning_NamesOnlyWhatIsSent()
    {
        var loggers = new TestLoggerFactory();
        var engine = new CloudRequestEngineBuilder(
                loggers,
                new HttpClient(_cloud, disposeHandler: false))
            .SetResourceKey("resource_key")
            .Build();
        using (var pipeline = new PipelineBuilder(loggers)
            .AddFlowElement(engine)
            .Build())
        {
            Process(
                pipeline,
                engine,
                ("header.referer", "https://example.com/a?b=c"),
                ("server.referer", "https://example.com/d?e=f"),
                ("header.authorization", "one"),
                ("server.authorization", "two"));
        }

        var warning = loggers.Loggers
            .Where(l => l.Category ==
                typeof(FlowElements.CloudRequestEngine).FullName)
            .SelectMany(l => l.WarningEntries)
            .Single();
        Assert.AreEqual(
            "'header.referer' evidence conflicts with 'server.referer'",
            warning);
    }

    private string ResendLazily(string key, string value)
    {
        _cloud.JsonBodies.Clear();
        return Send(key, value, true)["referer"];
    }

    /// <summary>
    /// Flow Elements before and after the engine read the whole values.
    /// </summary>
    [TestMethod]
    public void OtherElements_ReadTheWholeValues()
    {
        const string referer = "https://example.com/a?b=c#d";
        var keys = new[]
        {
            "header.authorization",
            "header.proxy-authorization",
            "header.referer",
        };
        var before = new ReadingElement(_loggerFactory, "before", keys);
        var after = new ReadingElement(_loggerFactory, "after", keys);
        var engine = NewBuilder().Build();
        using var pipeline = new PipelineBuilder(_loggerFactory)
            .AddFlowElement(before)
            .AddFlowElement(engine)
            .AddFlowElement(after)
            .Build();

        Process(
            pipeline,
            engine,
            (keys[0], "one"),
            (keys[1], "two"),
            (keys[2], referer));

        foreach (var element in new[] { before, after })
        {
            Assert.AreEqual("one", element.Read[keys[0]]);
            Assert.AreEqual("two", element.Read[keys[1]]);
            Assert.AreEqual(referer, element.Read[keys[2]]);
        }
    }

    /// <summary>
    /// The engine accepts Referer where the cloud lists it, and never
    /// accepts a header it does not send.
    /// </summary>
    [TestMethod]
    public void EvidenceKeyFilter_LeavesOutTheHeadersNeverSent()
    {
        using var engine = NewBuilder().Build();

        AssertAccepted(engine);
    }

    /// <summary>
    /// The same is so of an engine built from discovery results that name
    /// the headers.
    /// </summary>
    [TestMethod]
    public void DiscoveryResults_LeaveOutTheHeadersNeverSent()
    {
        string stored;
        using (var engine = NewBuilder().Build())
        {
            stored = engine.GetDiscoveryResults();
        }
        var results = JsonNode.Parse(stored);
        results["evidenceKeys"] = JsonSerializer.SerializeToNode(CloudKeys);

        using var rebuilt = NewBuilder()
            .SetDiscoveryResults(results.ToJsonString())
            .Build();

        AssertAccepted(rebuilt);
        StringAssert.DoesNotMatch(
            rebuilt.GetDiscoveryResults(),
            new System.Text.RegularExpressions.Regex("(?i)header\\.(proxy-)?authorization"));
    }

    private static void AssertAccepted(FlowElements.CloudRequestEngine engine)
    {
        var filter = engine.EvidenceKeyFilter;
        Assert.IsTrue(filter.Include("header.referer"));
        Assert.IsTrue(filter.Include("header.user-agent"));
        Assert.IsFalse(filter.Include("header.authorization"));
        Assert.IsFalse(filter.Include("Header.Authorization"));
        Assert.IsFalse(filter.Include("header.proxy-authorization"));
        Assert.IsTrue(filter.Include("query.authorization"));
        foreach (var key in
            ((EvidenceKeyFilterWhitelist)filter).Whitelist.Keys)
        {
            Assert.IsFalse(
                key.EndsWith(
                    "header.authorization",
                    System.StringComparison.OrdinalIgnoreCase),
                $"'{key}' must not be among the keys the engine accepts.");
        }
    }

    /// <summary>
    /// Two requests that differ only in what is not sent share one answer
    /// in the results cache, and two that differ in what is sent do not.
    /// </summary>
    [TestMethod]
    [DataRow("header.referer", "https://example.com/a?b=c", "https://example.com/a?b=d", 1)]
    [DataRow("header.referer", "https://example.com/a?b=c", "https://example.com/a", 1)]
    [DataRow("header.referer", "https://example.com/a?b=c", "https://example.com/e?b=c", 2)]
    [DataRow("header.authorization", "one", "two", 1)]
    [DataRow("header.proxy-authorization", "one", "two", 1)]
    [DataRow("header.user-agent", "one", "two", 2)]
    public void Cache_KeyHoldsOnlyWhatIsSent(
        string key,
        string first,
        string second,
        int requests)
    {
        var engine = NewBuilder().SetCacheSize(CacheSize).Build();
        using var pipeline = new PipelineBuilder(_loggerFactory)
            .AddFlowElement(engine)
            .Build();

        Process(pipeline, engine, (key, first));
        Process(pipeline, engine, (key, second));

        Assert.HasCount(requests, _cloud.JsonBodies);
    }
}
