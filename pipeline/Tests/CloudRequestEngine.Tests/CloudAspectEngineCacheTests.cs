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
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Caching;
using FiftyOne.Pipeline.Engines.Configuration;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.CloudRequestEngine.Tests;

/// <summary>
/// A cloud aspect engine takes its results from the Cloud Request Engine,
/// so the cache goes on the Cloud Request Engine. A cache or cache size
/// given to the cloud aspect engine or its builder is ignored with a
/// warning, and each request gets the result made for its own
/// Evidence. See the configuration options of the cloud aspect engine
/// specification.
/// </summary>
[TestClass]
public class CloudAspectEngineCacheTests
{
    /// <summary>
    /// The product, and element data key, of the engine under test.
    /// </summary>
    private const string Product = "echo";

    /// <summary>
    /// The cache size the sample configuration gives each builder.
    /// </summary>
    private const int CacheSize = 1000;

    /// <summary>
    /// The form field the Cloud Request Engine sends the User-Agent in.
    /// </summary>
    private const string UserAgentField = "User-Agent";

    private const string UserAgentEvidence = "query.User-Agent";

    private const string FirstUserAgent = "first";

    private const string SecondUserAgent = "second";

    private const string AccessibleProperties =
        "{ \"Products\": { \"echo\": { \"DataTier\": \"tier\", " +
        "\"Properties\": [ { \"Name\": \"value\", \"Type\": \"String\", " +
        "\"Category\": \"Test\" } ] } } }";

    private const string EvidenceKeys = "[ \"query.User-Agent\" ]";

    /// <summary>
    /// Aspect data holding the value the engine read from the response.
    /// </summary>
    private sealed class EchoData : AspectDataBase
    {
        public EchoData(IPipeline pipeline, IAspectEngine engine)
            : base(null, pipeline, engine)
        {
        }

        public string Value { get; set; }
    }

    /// <summary>
    /// A cloud aspect engine whose result is the value the cloud returned
    /// for its product, so a test can tell whose result a request got.
    /// </summary>
    private sealed class EchoEngine : CloudAspectEngineBase<EchoData>
    {
        public EchoEngine(ILoggerFactory loggerFactory)
            : base(loggerFactory.CreateLogger<EchoEngine>(), CreateData)
        {
        }

        public override string ElementDataKey => Product;

        public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
            new EvidenceKeyFilterWhitelist(new List<string>());

        private static EchoData CreateData(
            IPipeline pipeline,
            FlowElementBase<EchoData, IAspectPropertyMetaData> engine)
            => new EchoData(pipeline, (IAspectEngine)engine);

        protected override void ProcessCloudEngine(
            IFlowData data, EchoData aspectData, string json)
        {
            aspectData.Value = (string)JsonNode.Parse(json)[Product]["value"];
        }
    }

    private sealed class EchoEngineBuilder
        : CloudAspectEngineBuilderBase<EchoEngineBuilder, EchoEngine>
    {
        private readonly ILoggerFactory _loggerFactory;

        public EchoEngineBuilder(ILoggerFactory loggerFactory)
            : base(loggerFactory)
        {
            _loggerFactory = loggerFactory;
        }

        public EchoEngine Build() => BuildEngine();

        protected override EchoEngine NewEngine(List<string> properties)
            => new EchoEngine(_loggerFactory);
    }

    /// <summary>
    /// Stands in for the cloud service. Each response to a data request
    /// gives the User-Agent the request carried as the engine's value.
    /// </summary>
    private sealed class EchoCloud : HttpMessageHandler
    {
        private int _dataRequests;

        public int DataRequests => _dataRequests;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri.AbsolutePath.ToLowerInvariant();
            string body;
            if (path.EndsWith("accessibleproperties",
                StringComparison.Ordinal))
            {
                body = AccessibleProperties;
            }
            else if (path.EndsWith("evidencekeys", StringComparison.Ordinal))
            {
                body = EvidenceKeys;
            }
            else
            {
                Interlocked.Increment(ref _dataRequests);
                var form = await request.Content
                    .ReadAsStringAsync(cancellationToken)
                    .ConfigureAwait(false);
                var userAgent = form.Split('&')
                    .Select(p => p.Split('='))
                    .Where(p => p.Length == 2 &&
                        WebUtility.UrlDecode(p[0]) == UserAgentField)
                    .Select(p => WebUtility.UrlDecode(p[1]))
                    .Single();
                body = new JsonObject
                {
                    [Product] = new JsonObject { ["value"] = userAgent },
                }.ToJsonString();
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body),
            };
        }
    }

    /// <summary>
    /// A cache given to a cloud engine builder is ignored with a warning,
    /// and the engine built gives each request its own result.
    /// </summary>
    [TestMethod]
    public void SetCache_OnCloudEngineBuilder_IsIgnoredWithAWarning()
    {
        var loggerFactory = new TestLoggerFactory();
        using var cloud = new EchoCloud();
        using var httpClient = new HttpClient(cloud);
        var builder = new EchoEngineBuilder(loggerFactory);

        Assert.AreSame(builder, builder.SetCache(new CacheConfiguration()));

        AssertOneCacheWarning(loggerFactory, nameof(EchoEngineBuilder));
        using var pipeline = BuildPipeline(
            loggerFactory, httpClient, builder.Build());
        Assert.AreEqual(FirstUserAgent, Process(pipeline, FirstUserAgent));
        Assert.AreEqual(SecondUserAgent, Process(pipeline, SecondUserAgent));
    }

    /// <summary>
    /// A cache given to a cloud engine is ignored with one warning however
    /// often it is given, the engine never reads from or stores in it, and
    /// each request gets its own result.
    /// </summary>
    [TestMethod]
    public void SetCache_OnCloudEngine_IsIgnoredWithOneWarning()
    {
        var loggerFactory = new TestLoggerFactory();
        using var cloud = new EchoCloud();
        using var httpClient = new HttpClient(cloud);
        var engine = new EchoEngineBuilder(loggerFactory).Build();
        var cache = new Mock<IFlowCache>(MockBehavior.Strict);

        engine.SetCache(cache.Object);
        engine.SetCache(cache.Object);

        AssertOneCacheWarning(loggerFactory, nameof(EchoEngine));
        using var pipeline = BuildPipeline(loggerFactory, httpClient, engine);
        Assert.AreEqual(FirstUserAgent, Process(pipeline, FirstUserAgent));
        Assert.AreEqual(SecondUserAgent, Process(pipeline, SecondUserAgent));
        cache.VerifyNoOtherCalls();
    }

    [TestMethod]
    public void SetCacheSize_OnCloudEngineBuilder_IsIgnoredWithAWarning()
    {
        var loggerFactory = new TestLoggerFactory();

        _ = new EchoEngineBuilder(loggerFactory)
            .SetCacheSize(CacheSize)
            .Build();

        AssertOneCacheWarning(loggerFactory, nameof(EchoEngineBuilder));
    }

    /// <summary>
    /// A negative size is refused, as no cache could have it.
    /// </summary>
    [TestMethod]
    public void SetCacheSize_Negative_IsRefused()
    {
        var builder = new EchoEngineBuilder(new TestLoggerFactory());

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => builder.SetCacheSize(-1));
    }

    /// <summary>
    /// With a cache size given to every builder, as the sample
    /// configuration once did, two requests with different Evidence each
    /// get their own result.
    /// </summary>
    [TestMethod]
    public void DifferentRequests_CacheSizeOnEveryBuilder_EachGetTheirOwnResult()
    {
        var loggerFactory = new TestLoggerFactory();
        using var cloud = new EchoCloud();
        using var httpClient = new HttpClient(cloud);
        using var pipeline = BuildPipeline(
            loggerFactory,
            httpClient,
            new EchoEngineBuilder(loggerFactory).SetCacheSize(CacheSize)
                .Build());

        Assert.AreEqual(FirstUserAgent, Process(pipeline, FirstUserAgent));
        Assert.AreEqual(SecondUserAgent, Process(pipeline, SecondUserAgent));
    }

    /// <summary>
    /// The cache on the Cloud Request Engine serves a repeated request
    /// without asking the cloud service again, and a request with
    /// different Evidence still gets its own result.
    /// </summary>
    [TestMethod]
    public void RepeatedRequest_CacheOnCloudRequestEngine_IsServedFromIt()
    {
        var loggerFactory = new TestLoggerFactory();
        using var cloud = new EchoCloud();
        using var httpClient = new HttpClient(cloud);
        using var pipeline = BuildPipeline(
            loggerFactory,
            httpClient,
            new EchoEngineBuilder(loggerFactory).Build());

        Assert.AreEqual(FirstUserAgent, Process(pipeline, FirstUserAgent));
        Assert.AreEqual(SecondUserAgent, Process(pipeline, SecondUserAgent));
        Assert.AreEqual(FirstUserAgent, Process(pipeline, FirstUserAgent));
        Assert.AreEqual(2, cloud.DataRequests,
            "The repeated request is served from the cache.");
    }

    private static IPipeline BuildPipeline(
        ILoggerFactory loggerFactory,
        HttpClient httpClient,
        EchoEngine engine)
    {
        var requestEngine = new CloudRequestEngineBuilder(
                loggerFactory, httpClient)
            .SetResourceKey("key")
            .SetCacheSize(CacheSize)
            .Build();
        return new PipelineBuilder(loggerFactory)
            .AddFlowElement(requestEngine)
            .AddFlowElement(engine)
            .Build();
    }

    /// <summary>
    /// Exactly one warning was logged, naming the class the cache was given
    /// to and saying where the cache goes.
    /// </summary>
    private static void AssertOneCacheWarning(
        TestLoggerFactory loggerFactory,
        string className)
    {
        var warnings = loggerFactory.Loggers
            .SelectMany(l => l.WarningEntries)
            .ToList();
        Assert.HasCount(1, warnings);
        Assert.Contains(className, warnings[0],
            "The warning names the class the cache was given to.");
        Assert.Contains(nameof(CloudRequestEngineBuilder), warnings[0],
            "The warning says where the cache goes.");
    }

    private static string Process(IPipeline pipeline, string userAgent)
    {
        using var data = pipeline.CreateFlowData();
        data.AddEvidence(UserAgentEvidence, userAgent);
        data.Process();
        return data.Get<EchoData>().Value;
    }
}
