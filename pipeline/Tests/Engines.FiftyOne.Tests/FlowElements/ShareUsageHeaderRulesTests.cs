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

using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.FiftyOne.Data;
using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace FiftyOne.Pipeline.Engines.FiftyOne.Tests.FlowElements;

/// <summary>
/// Usage sharing never shares the Authorization or Proxy-Authorization
/// header, and shares Referer without its query string, in every
/// configuration and wherever it finds them, being the evidence or the web
/// request.
/// </summary>
[TestClass]
public class ShareUsageHeaderRulesTests
{
    private const string HttpRequestKey = "server.http-request";

    /// <summary>
    /// The configurations tested, the last being one that names the headers
    /// in the settings that take parameter names.
    /// </summary>
    private const string Default = "default";
    private const string ShareAll = "share all";
    private const string Named = "named";

    /// <summary>
    /// Longer than the longest value usage sharing sends whole.
    /// </summary>
    private const int LongQueryLength = 20000;

    /// <summary>
    /// Accepts the keys it is given and keeps the values it finds.
    /// </summary>
    private sealed class ReadingElement :
        FlowElementBase<IElementData, IElementPropertyMetaData>
    {
        public ReadingElement(ILoggerFactory loggerFactory, string key)
            : base(loggerFactory.CreateLogger<
                FlowElementBase<IElementData, IElementPropertyMetaData>>())
        {
            EvidenceKeyFilter = new EvidenceKeyFilterWhitelist(
                new List<string>() { key });
        }

        public override string ElementDataKey => "reading";

        public override IEvidenceKeyFilter EvidenceKeyFilter { get; }

        public override IList<IElementPropertyMetaData> Properties { get; } =
            new List<IElementPropertyMetaData>();

        protected override void ProcessInternal(IFlowData data) { }

        protected override void ManagedResourcesCleanup() { }

        protected override void UnmanagedResourcesCleanup() { }
    }

    /// <summary>
    /// A usage sharing element of another kind, which keeps what the base
    /// class gives it to send.
    /// </summary>
    private sealed class KeepingShareUsage : ShareUsageBase
    {
        public KeepingShareUsage(
            ILoggerFactory loggerFactory,
            HttpClient http)
            : base(
                loggerFactory.CreateLogger<ShareUsageBase>(),
                http,
                1,
                1,
                10,
                100,
                100,
                1,
                false,
                "https://example.com/usage",
                new List<string>(),
                new List<string>(),
                new List<KeyValuePair<string, string>>())
        {
        }

        public List<KeyValuePair<string, string>> Headers { get; } =
            new List<KeyValuePair<string, string>>();

        protected override Task BuildAndSendXmlAsync()
        {
            while (EvidenceCollection.TryTake(out var data))
            {
                if (data.EvidenceData.TryGetValue("header", out var headers))
                {
                    Headers.AddRange(headers);
                }
            }
            return Task.CompletedTask;
        }
    }

    private LoggerFactory _loggerFactory;
    private UsageMessageCapture _capture;
    private HttpClient _http;

    [TestInitialize]
    public void Init()
    {
        _loggerFactory = new LoggerFactory();
        _capture = new UsageMessageCapture();
        _http = new HttpClient(_capture);
    }

    [TestCleanup]
    public void Cleanup()
    {
        _http.Dispose();
        _loggerFactory.Dispose();
    }

    private ShareUsageBuilder NewBuilder(string configuration)
    {
        var builder = new ShareUsageBuilder(_loggerFactory, _http);
        builder.SetSharePercentage(1).SetMinimumEntriesPerMessage(1);
        if (configuration == ShareAll)
        {
            builder.SetShareAllEvidence(true);
        }
        else if (configuration == Named)
        {
            builder.SetShareAllQueryStringParameters(false);
            builder.SetIncludedQueryStringParameters(
                "authorization,proxy-authorization,referer");
        }
        return builder;
    }

    /// <summary>
    /// Processes each set of values in one Pipeline, as evidence or as the
    /// web request a web integration adds, and returns every message sent.
    /// </summary>
    private List<XElement> Share(
        IFlowElement shareUsage,
        string accepted,
        bool inRequest,
        params (string Key, object Value)[][] requests)
    {
        // Disposing the Pipeline sends every record in the queue.
        using (var pipeline = new PipelineBuilder(_loggerFactory)
            .AddFlowElement(new ReadingElement(_loggerFactory, accepted))
            .AddFlowElement(shareUsage)
            .Build())
        {
            foreach (var request in requests)
            {
                var values = request.ToDictionary(v => v.Key, v => v.Value);
                using var data = pipeline.CreateFlowData();
                if (inRequest)
                {
                    data.AddEvidence(HttpRequestKey, values);
                }
                else
                {
                    data.AddEvidence(values);
                }
                data.Process();
            }
        }
        return _capture.Xml
            .SelectMany(xml => XDocument.Parse(xml).Root.Elements("Device"))
            .ToList();
    }

    /// <summary>
    /// The value shared under a name, in any letter case, or null.
    /// </summary>
    private static string Shared(XElement device, string name) =>
        device.Elements().SingleOrDefault(e => string.Equals(
            (string)e.Attribute("Name") ?? e.Name.LocalName,
            name,
            StringComparison.OrdinalIgnoreCase))?.Value;

    /// <summary>
    /// Every configuration with the values in the evidence and in the web
    /// request.
    /// </summary>
    public static IEnumerable<object[]> Places =>
        from configuration in new[] { Default, ShareAll, Named }
        from inRequest in new[] { false, true }
        select new object[] { configuration, inRequest };

    /// <summary>
    /// Authorization and Proxy-Authorization are not shared, in any letter
    /// case, though a flow element accepts them.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Places))]
    public void Authorization_IsNeverShared(
        string configuration,
        bool inRequest)
    {
        foreach (var key in new[]
        {
            "header.authorization",
            "Header.Authorization",
            "header.proxy-authorization",
            "HEADER.PROXY-AUTHORIZATION",
            "query.header.authorization",
        })
        {
            _capture.Xml.Clear();
            var device = Share(
                NewBuilder(configuration).Build(),
                key,
                inRequest,
                new (string, object)[]
                {
                    ("header.user-agent", "iPhone"),
                    ("header.x-authorization", "similar"),
                    (key, "header-value"),
                }).Single();

            Assert.DoesNotContain("header-value", device.ToString(),
                $"'{key}' must not be shared.");
            Assert.AreEqual("iPhone", Shared(device, "user-agent"));
            Assert.AreEqual("similar", Shared(device, "x-authorization"));
        }
    }

    /// <summary>
    /// The query keys that name a part of a request are not shared, though
    /// a Flow Element accepts them. A header with one of the names is.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Places))]
    public void QueryKeysThatNameARequest_AreNeverShared(
        string configuration,
        bool inRequest)
    {
        foreach (var key in new[]
        {
            "query.signature",
            "query.signature-input",
            "query.signature-agent",
            "query.host",
            "Query.HOST",
            "query.protocol",
            "query.request-method",
            "query.request-path",
            "query.request-query",
        })
        {
            _capture.Xml.Clear();
            var device = Share(
                NewBuilder(configuration).Build(),
                key,
                inRequest,
                new (string, object)[]
                {
                    ("header.user-agent", "iPhone"),
                    ("header.host", "from-the-header"),
                    (key, "query-value"),
                }).Single();

            Assert.DoesNotContain("query-value", device.ToString(),
                $"'{key}' must not be shared.");
            Assert.AreEqual("from-the-header", Shared(device, "host"));
        }
    }

    /// <summary>
    /// A query parameter or a server value with one of the names is shared
    /// whole.
    /// </summary>
    [TestMethod]
    [DataRow("query.authorization")]
    [DataRow("server.proxy-authorization")]
    [DataRow("query.referer")]
    public void OtherPrefix_IsSharedWhole(string key)
    {
        var device = Share(
            NewBuilder(ShareAll).Build(),
            key,
            false,
            new (string, object)[]
            {
                ("header.user-agent", "iPhone"),
                (key, "https://example.com/a?b=c"),
            }).Single();

        StringAssert.Contains(
            device.ToString(), "https://example.com/a?b=c");
    }

    /// <summary>
    /// Referer is cut from its first '?'. A value without one is shared as it
    /// is, and a value with nothing before it is shared empty, as an empty
    /// Referer is.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Places))]
    public void Referer_IsSharedWithoutItsQueryString(
        string configuration,
        bool inRequest)
    {
        foreach (var (key, value, expected) in new[]
        {
            ("header.referer", "https://example.com/a/b?c=d&e=f?g", "https://example.com/a/b"),
            ("Header.Referer", "https://example.com/a/b?c=d", "https://example.com/a/b"),
            ("header.referer", "https://example.com/a#b", "https://example.com/a#b"),
            ("header.referer", "https://example.com/a?b=c#d", "https://example.com/a"),
            ("header.referer", "https://example.com/a#b?c=d", "https://example.com/a#b"),
            ("header.referer", "https://example.com/", "https://example.com/"),
            ("header.referer", "not an address", "not an address"),
            ("header.referer", "not an address?a=b", "not an address"),
            ("header.referer", "?a=b", ""),
            ("header.referer", "", ""),
        })
        {
            _capture.Xml.Clear();
            var device = Share(
                NewBuilder(configuration).Build(),
                key,
                inRequest,
                new (string, object)[]
                {
                    ("header.user-agent", "iPhone"),
                    (key, value),
                }).Single();

            Assert.AreEqual(expected, Shared(device, "referer"),
                $"The value given was '{value}'.");
        }
    }

    /// <summary>
    /// A value that is not a string is cut as its text is.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Places))]
    public void Referer_ThatIsNotAString_IsSharedWithoutItsQueryString(
        string configuration,
        bool inRequest)
    {
        var device = Share(
            NewBuilder(configuration).Build(),
            "header.referer",
            inRequest,
            new (string, object)[]
            {
                ("header.referer", new Uri("https://example.com/a?b=c")),
            }).Single();

        Assert.AreEqual("https://example.com/a", Shared(device, "referer"));
    }

    /// <summary>
    /// A request with no Referer shares none.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Places))]
    public void Referer_NotGiven_IsNotShared(
        string configuration,
        bool inRequest)
    {
        var device = Share(
            NewBuilder(configuration).Build(),
            "header.referer",
            inRequest,
            new (string, object)[] { ("header.user-agent", "iPhone") })
            .Single();

        Assert.IsNull(Shared(device, "referer"));
    }

    /// <summary>
    /// The query string is cut before the length of the value is checked,
    /// so a long one doesn't mark the rest as truncated.
    /// </summary>
    [TestMethod]
    public void Referer_LongQueryString_IsNotTruncated()
    {
        var device = Share(
            NewBuilder(ShareAll).Build(),
            "header.referer",
            false,
            new (string, object)[]
            {
                (
                    "header.referer",
                    "https://example.com/a?" + new string('b', LongQueryLength)
                ),
            }).Single();

        Assert.AreEqual("https://example.com/a", Shared(device, "referer"));
    }

    /// <summary>
    /// Requests that differ only in what is not shared are repeats, and
    /// requests that differ in what is shared are not.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Places))]
    public void Repeat_IsDecidedByWhatIsShared(
        string configuration,
        bool inRequest)
    {
        foreach (var (key, first, second, shared) in new[]
        {
            ("header.referer", "https://example.com/a?b=c", "https://example.com/a?b=d", 1),
            ("header.referer", "https://example.com/a?b=c", "https://example.com/a", 1),
            ("header.referer", "https://example.com/a?b=c", "https://example.com/e?b=c", 2),
            ("header.authorization", "one", "two", 1),
            ("header.proxy-authorization", "one", "two", 1),
        })
        {
            _capture.Xml.Clear();
            var devices = Share(
                NewBuilder(configuration).Build(),
                key,
                inRequest,
                new (string, object)[] { (key, first) },
                new (string, object)[] { (key, second) });

            Assert.HasCount(shared, devices,
                $"'{key}' was '{first}' and then '{second}'.");
        }
    }

    /// <summary>
    /// The setting that ignores requests by an evidence value compares the
    /// whole value.
    /// </summary>
    [TestMethod]
    [DataRow("header.authorization", "value")]
    [DataRow("header.referer", "https://example.com/a?b=c")]
    public void IgnoreFilter_ComparesTheWholeValue(string key, string value)
    {
        var builder = NewBuilder(ShareAll);
        builder.SetIgnoreFlowDataEvidenceFilter($"{key}:{value}");

        Assert.IsEmpty(Share(
            builder.Build(),
            key,
            false,
            new (string, object)[]
            {
                ("header.user-agent", "iPhone"),
                (key, value),
            }));
    }

    /// <summary>
    /// The rules are applied before a class that derives from the base
    /// class is given the data to send.
    /// </summary>
    [TestMethod]
    public void DerivedElement_IsGivenOnlyWhatIsShared()
    {
        var element = new KeepingShareUsage(_loggerFactory, _http);

        Share(
            element,
            "header.referer",
            false,
            new (string, object)[]
            {
                ("header.authorization", "one"),
                ("header.proxy-authorization", "two"),
                ("header.referer", "https://example.com/a?b=c"),
            });

        var header = element.Headers.Single();
        Assert.AreEqual("referer", header.Key);
        Assert.AreEqual("https://example.com/a", header.Value);
    }

    /// <summary>
    /// The filters that decide what is shared, and what a repeat is, leave
    /// the two headers out whether or not all evidence is shared.
    /// </summary>
    [TestMethod]
    public void Filters_LeaveOutTheHeadersNeverShared()
    {
        var none = new List<string>();
        foreach (var filter in new EvidenceKeyFilterShareUsage[]
        {
            new EvidenceKeyFilterShareUsage(),
            new EvidenceKeyFilterShareUsage(none, none, false, "session"),
            new EvidenceKeyFilterShareUsageTracker(),
            new EvidenceKeyFilterShareUsageTracker(
                none, none, false, "session"),
        })
        {
            Assert.IsFalse(filter.Include("header.authorization"));
            Assert.IsFalse(filter.Include("Header.Proxy-Authorization"));
            Assert.IsTrue(filter.Include("header.referer"));
            Assert.IsTrue(filter.Include("header.x-authorization"));
        }
    }
}
