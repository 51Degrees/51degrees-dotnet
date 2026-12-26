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

using FiftyOne.Caching;
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace FiftyOne.Pipeline.CloudRequestEngine.Tests;

/// <summary>
/// On the server route a publisher's server passes the page's JavaScript to
/// the browser, and the browser's answers back to the cloud through this
/// engine. The page script posts the session id, the sequence and every
/// stored value whose name starts <c>51D_</c>, including the browser test
/// answers, whose names change with each script. The server may also supply
/// the visitor's address, JA4 and HTTP/2 settings as query evidence. Each
/// iteration has to reach the cloud with all of them.
/// </summary>
[TestClass]
public class CloudRequestEngineBrowserTestPassThroughTests
{
    private const string SessionId = "3f2a5c1e-8d4b-4a6f-9c2e-1b7d0e5f4a3c";

    /// <summary>
    /// A browser test answer name. The part after <c>51D_</c> changes with
    /// each script, so no list of evidence keys can name it.
    /// </summary>
    private const string AnswerName = "51D_k7Qz2";

    private const string AnswerValue = "3z|eyJ0IjoiYWJjIn0";

    private const string CookieAnswerName = "51D_m4Rt9";

    private const string Ja4 = "t13d1516h2_8daaf6152771_02713d6af862";

    private const string H2 = "1:65536;2:0;4:6291456;6:262144|15663105|0|m,a,s,p";

    private const string VisitorIp = "203.0.113.7";

    /// <summary>
    /// Answers the endpoints the engine calls, keeping the form of every
    /// json request. The evidence keys are a part of the list the cloud
    /// service gives, which names the JA4 and HTTP/2 keys and no browser
    /// test answer, session id or sequence.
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
                body = "[\"query.user-agent\", \"header.user-agent\", " +
                    "\"query.51D_ScreenPixelsWidth\", " +
                    "\"query.51D_ScreenPixelsHeight\", " +
                    "\"cookie.51D_ScreenPixelsWidth\", \"query.client-ip\", " +
                    "\"header.client-ip\", \"server.client-ip\", " +
                    "\"query.ja4\", \"header.ja4\", \"server.ja4\", " +
                    "\"query.h2\", \"header.h2\", \"server.h2\"]";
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

    private static FlowElements.CloudRequestEngine Engine(
        ILoggerFactory loggerFactory,
        HttpClient http,
        bool cache)
    {
        var builder = new CloudRequestEngineBuilder(loggerFactory, http)
            .SetResourceKey("resource_key");
        if (cache)
        {
            builder.SetCache(new CacheConfiguration()
            {
                Builder = new LruPutCacheBuilder(),
                Size = 10,
            });
        }
        return builder.Build();
    }

    /// <summary>
    /// One page iteration as a server passes it on: the request's headers,
    /// the session id and sequence the page script posted, and from the
    /// second iteration the browser test answers it posted, plus the
    /// visitor's address, JA4 and HTTP/2 settings the server supplies.
    /// </summary>
    private static void AddIteration(
        Core.Data.IFlowData data,
        int sequence)
    {
        data.AddEvidence("header.user-agent", "Mozilla/5.0");
        data.AddEvidence("query.session-id", SessionId);
        data.AddEvidence("query.sequence", sequence.ToString());
        if (sequence > 1)
        {
            data.AddEvidence("query." + AnswerName, AnswerValue + sequence);
            data.AddEvidence("cookie." + CookieAnswerName, AnswerValue);
        }
        data.AddEvidence("query.client-ip", VisitorIp);
        data.AddEvidence("query.ja4", Ja4);
        data.AddEvidence("query.h2", H2);
    }

    /// <summary>
    /// Every iteration reaches the cloud with the session id, its own
    /// sequence, the answers it carries and the values the server supplied,
    /// with and without the engine's cache. With the cache on, iterations
    /// that differ only in the sequence or the answers must not be answered
    /// from the cache, or the iteration carrying the answers never reaches
    /// the cloud.
    /// </summary>
    [DataTestMethod]
    [DataRow(false, DisplayName = "No cache")]
    [DataRow(true, DisplayName = "Cache")]
    public void CloudRequestEngine_ServerRoute_SendsEveryIteration(bool cache)
    {
        var loggerFactory = new LoggerFactory();
        var cloud = new Cloud();
        using var http = new HttpClient(cloud);
        var engine = Engine(loggerFactory, http, cache);

        // The session id and sequence are sent where a Flow Element in the
        // Pipeline accepts them, as the Sequence Element does in a web
        // Pipeline.
        using (var pipeline = new PipelineBuilder(loggerFactory)
            .AddFlowElement(new AcceptingElement(
                loggerFactory, "query.session-id", "query.sequence"))
            .AddFlowElement(engine)
            .Build())
        {
            for (var sequence = 1; sequence <= 3; sequence++)
            {
                using var data = pipeline.CreateFlowData();
                AddIteration(data, sequence);
                data.Process();
            }
        }

        var bodies = cloud.JsonBodies
            .Select(b => HttpUtility.ParseQueryString(b))
            .ToList();
        Assert.AreEqual(3, bodies.Count,
            "Each iteration must reach the cloud.");
        for (var i = 0; i < bodies.Count; i++)
        {
            var form = bodies[i];
            var sequence = i + 1;
            Assert.AreEqual(SessionId, form["session-id"]);
            Assert.AreEqual(sequence.ToString(), form["sequence"]);
            Assert.AreEqual(VisitorIp, form["client-ip"]);
            Assert.AreEqual(Ja4, form["ja4"]);
            Assert.AreEqual(H2, form["h2"]);
            if (sequence > 1)
            {
                Assert.AreEqual(AnswerValue + sequence, form[AnswerName]);
                Assert.AreEqual(AnswerValue, form[CookieAnswerName]);
            }
            else
            {
                Assert.IsNull(form[AnswerName]);
            }
        }
    }

    /// <summary>
    /// A web integration copies a request's values into evidence only for
    /// the keys its pipeline accepts, which for this engine are the keys
    /// the cloud lists. The browser test answers arrive under names no list
    /// can hold, as a posted field or a cookie, so the engine accepts every
    /// <c>query.51D_</c> and <c>cookie.51D_</c> key, as the cloud does. It
    /// still accepts every key the cloud lists, such as the JA4 and HTTP/2
    /// keys, and refuses any other key.
    /// </summary>
    [TestMethod]
    public void CloudRequestEngine_EvidenceKeyFilter_AcceptsBrowserTestAnswers()
    {
        var loggerFactory = new LoggerFactory();
        var cloud = new Cloud();
        using var http = new HttpClient(cloud);
        var engine = Engine(loggerFactory, http, false);

        var filter = engine.EvidenceKeyFilter;
        Assert.IsTrue(filter.Include("query." + AnswerName));
        Assert.IsTrue(filter.Include("cookie." + CookieAnswerName));
        Assert.IsTrue(filter.Include("QUERY.51d_k7Qz2"),
            "Evidence keys ignore letter case.");
        Assert.IsTrue(filter.Include("query.51D_ScreenPixelsWidth"),
            "A key the cloud lists is still accepted.");
        Assert.IsTrue(filter.Include("header.user-agent"));
        Assert.IsFalse(filter.Include("query.51D_"),
            "The prefix alone is no answer.");
        Assert.IsFalse(filter.Include("header.51D_k7Qz2"),
            "Answers arrive as posted fields or cookies only.");
        Assert.IsTrue(filter.Include("query.ja4"));
        Assert.IsTrue(filter.Include("server.h2"));
        Assert.IsFalse(filter.Include("query.unlisted"));
    }

    /// <summary>
    /// A web integration asks the flow data's filter, which is the
    /// pipeline's, so the answers are accepted there too.
    /// </summary>
    [TestMethod]
    public void CloudRequestEngine_PipelineFilter_AcceptsBrowserTestAnswers()
    {
        var loggerFactory = new LoggerFactory();
        var cloud = new Cloud();
        using var http = new HttpClient(cloud);
        var engine = Engine(loggerFactory, http, false);
        using var pipeline = new PipelineBuilder(loggerFactory)
            .AddFlowElement(engine)
            .Build();
        using var data = pipeline.CreateFlowData();

        Assert.IsTrue(data.EvidenceKeyFilter.Include("query." + AnswerName));
        Assert.IsTrue(data.EvidenceKeyFilter.Include("cookie." + CookieAnswerName));
        Assert.IsFalse(data.EvidenceKeyFilter.Include("query.unlisted"));
    }

    /// <summary>
    /// A request carrying a session id, a sequence, a JA4 or HTTP/2
    /// settings is made for one visitor, under any prefix and whether or
    /// not the cloud lists the key, so two such requests with the same
    /// evidence each go to the cloud.
    /// </summary>
    [TestMethod]
    [DataRow("query.session-id", SessionId)]
    [DataRow("query.sequence", "1")]
    [DataRow("query.ja4", Ja4)]
    [DataRow("header.ja4", Ja4)]
    [DataRow("server.ja4", Ja4)]
    [DataRow("query.h2", H2)]
    [DataRow("SERVER.H2", H2)]
    public void CloudRequestEngine_Cache_RequestMadeForOneVisitor_NeverCached(
        string key,
        string value)
    {
        var loggerFactory = new LoggerFactory();
        var cloud = new Cloud();
        using var http = new HttpClient(cloud);
        var engine = Engine(loggerFactory, http, true);
        using (var pipeline = new PipelineBuilder(loggerFactory)
            .AddFlowElement(engine)
            .Build())
        {
            for (var i = 0; i < 2; i++)
            {
                using var data = pipeline.CreateFlowData();
                data.AddEvidence("header.user-agent", "Mozilla/5.0");
                data.AddEvidence(key, value);
                data.Process();
            }
        }
        Assert.AreEqual(2, cloud.JsonBodies.Count,
            $"A request carrying '{key}' must not be answered from the " +
            "cache.");
    }

    /// <summary>
    /// Runs one request per entry through an engine with a results cache,
    /// each with the same User-Agent and the one extra evidence entry, and
    /// gives the number of requests that reached the cloud.
    /// </summary>
    private static int CloudCalls(params (string Key, string Value)[] extra)
    {
        var loggerFactory = new LoggerFactory();
        var cloud = new Cloud();
        using var http = new HttpClient(cloud);
        var engine = Engine(loggerFactory, http, true);
        using (var pipeline = new PipelineBuilder(loggerFactory)
            .AddFlowElement(engine)
            .Build())
        {
            foreach (var (key, value) in extra)
            {
                using var data = pipeline.CreateFlowData();
                data.AddEvidence("header.user-agent", "Mozilla/5.0");
                data.AddEvidence(key, value);
                data.Process();
            }
        }
        return cloud.JsonBodies.Count;
    }

    /// <summary>
    /// Every 51D_ value is part of the cache key, so two requests that
    /// differ only in a stored value the cloud doesn't list both reach the
    /// cloud.
    /// </summary>
    [TestMethod]
    public void CloudRequestEngine_Cache_UnlistedStoredValueIsPartOfTheKey()
    {
        Assert.AreEqual(2, CloudCalls(
            ("query." + AnswerName, "first"),
            ("query." + AnswerName, "second")));
    }

    /// <summary>
    /// Two requests carrying the same value under two different unlisted
    /// 51D_ names both reach the cloud, as the names are part of what the
    /// cloud is sent.
    /// </summary>
    [TestMethod]
    public void CloudRequestEngine_Cache_UnlistedStoredValueNameIsPartOfTheKey()
    {
        Assert.AreEqual(2, CloudCalls(
            ("cookie." + AnswerName, "1"),
            ("cookie." + CookieAnswerName, "1")));
    }

    /// <summary>
    /// A request carrying an unlisted 51D_ value is not answered from the
    /// cache even when the same request came before.
    /// </summary>
    [TestMethod]
    public void CloudRequestEngine_Cache_UnlistedStoredValueAlwaysReachesTheCloud()
    {
        Assert.AreEqual(2, CloudCalls(
            ("query." + AnswerName, "same"),
            ("query." + AnswerName, "same")));
    }

    /// <summary>
    /// A 51D_ key the cloud lists has its own place in the cache key, so a
    /// repeated request is answered from the cache and a different value
    /// reaches the cloud.
    /// </summary>
    [TestMethod]
    public void CloudRequestEngine_Cache_ListedStoredValueIsKeyedOnItsValue()
    {
        Assert.AreEqual(1, CloudCalls(
            ("cookie.51D_ScreenPixelsWidth", "1080"),
            ("cookie.51D_ScreenPixelsWidth", "1080")));
        Assert.AreEqual(2, CloudCalls(
            ("cookie.51D_ScreenPixelsWidth", "1080"),
            ("cookie.51D_ScreenPixelsWidth", "1920")));
    }

    /// <summary>
    /// The same value under two listed 51D_ keys of the same order gives two
    /// cache keys, as each key's name is part of the cache key. Both keys
    /// sort after the User-Agent, so without the names the two requests'
    /// values would line up.
    /// </summary>
    [TestMethod]
    public void CloudRequestEngine_Cache_ListedStoredValueNameIsPartOfTheKey()
    {
        Assert.AreEqual(2, CloudCalls(
            ("query.51D_ScreenPixelsWidth", "1080"),
            ("query.51D_ScreenPixelsHeight", "1080")));
    }
}
