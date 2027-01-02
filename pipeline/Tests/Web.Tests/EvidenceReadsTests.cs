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
using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using FiftyOne.Pipeline.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.Web.Tests;

/// <summary>
/// What the integration reads from a request, counted, and that the Evidence
/// is what it would be if every value was read and every key was asked for.
/// </summary>
[TestClass]
public class EvidenceReadsTests
{
    private const string FormType = "application/x-www-form-urlencoded";

    private static readonly LoggerFactory Loggers = new();

    private readonly WebRequestEvidenceService _service =
        new(Loggers.CreateLogger<WebRequestEvidenceService>());

    /// <summary>
    /// The filter is only asked about names under the prefix that it wants,
    /// and the form is only read where that is the prefix of its parameters.
    /// </summary>
    [TestMethod]
    [DataRow("header.wanted")]
    [DataRow("cookie.wanted")]
    [DataRow("query.wanted")]
    [DataRow("session.wanted")]
    public void PartOfTheRequest_AskedAboutOnlyWhereWanted(string key)
    {
        var parts = new CountedParts();
        var filter = new CountingFilter(key);

        var evidence = Add(filter, parts.Request());

        Assert.AreEqual(1, parts.CookieReads, "Cookies");
        Assert.AreEqual(1, parts.QueryReads, "Query string");
        Assert.AreEqual(
            key.StartsWith("query.") ? 1 : 0, parts.FormReads, "Form");
        Assert.AreEqual(1, parts.SessionReads, "Session");
        Assert.AreEqual(2, parts.SessionValueReads, "Values of the session");
        Assert.IsTrue(evidence.ContainsKey(key));
        Assert.AreEqual(
            key.Substring(0, key.IndexOf('.') + 1),
            filter.Prefixes.Distinct().Single());
    }

    /// <summary>
    /// A filter that has only the members of <see cref="IEvidenceKeyFilter"/>
    /// cannot say that it wants no form parameter, so it is asked about each
    /// one, and the parameter it includes is added.
    /// </summary>
    [TestMethod]
    public void FilterWithoutPrefixes_IsAskedAboutEachKey()
    {
        var filter = new Mock<IEvidenceKeyFilter>();
        filter.Setup(f => f.Include("query.wanted")).Returns(true);
        var parts = new CountedParts();

        var evidence = Add(filter.Object, parts.Request());

        Assert.AreEqual(1, parts.FormReads);
        Assert.AreEqual("form", evidence["query.wanted"]);
    }

    /// <summary>
    /// Usage sharing shares form parameters that start 51D_ whatever the
    /// Pipeline wants, so it reads the form for each request that it
    /// considers, and not for a request that its share leaves out.
    /// </summary>
    [TestMethod]
    [DataRow(1, 1, 2)]
    [DataRow(0, 0, 1)]
    public void UsageSharing_ReadsTheFormForARequestItConsiders(
        double sharePercentage,
        int formReads,
        int sessionReads)
    {
        using var http = new HttpClient(new Accepted());
        var element = new ShareUsageBuilder(Loggers, http)
            .SetSharePercentage(sharePercentage)
            .Build();
        using var pipeline = Build(new CountingFilter("header.wanted"), element);
        for (var request = 0; request < 2; request++)
        {
            var parts = new CountedParts();
            using var data = pipeline.CreateFlowData();

            _service.AddEvidenceFromRequest(data, parts.Request().Request);
            Assert.AreEqual(0, parts.FormReads, "Collecting the Evidence");
            data.Process();

            Assert.AreEqual(formReads, parts.FormReads, "Processing");
            Assert.AreEqual(sessionReads, parts.SessionReads, "Session");
        }
    }

    /// <summary>
    /// A filter that throws when it is asked about a prefix, and about any
    /// name under it, does not stop the rest of the Evidence from being
    /// collected where the request has no value under the prefix. The error
    /// is logged once, however many requests there are.
    /// </summary>
    [TestMethod]
    public void FilterThrowsForAPrefix_OtherEvidenceIsAdded()
    {
        var filter = new Mock<IEvidenceKeyPrefixFilter>();
        filter.Setup(f => f.MightIncludeAny(It.IsAny<string>()))
            .Throws<InvalidOperationException>();
        filter.Setup(f => f.MightInclude(
                It.IsAny<string>(), It.IsAny<string>()))
            .Throws<InvalidOperationException>();
        filter.Setup(f => f.Include("server.client-ip")).Returns(true);
        var logger = new Mock<ILogger<WebRequestEvidenceService>>();
        var service = new WebRequestEvidenceService(logger.Object);
        using var pipeline = Build(filter.Object);

        for (var request = 0; request < 2; request++)
        {
            var context = new DefaultHttpContext();
            context.Connection.RemoteIpAddress = IPAddress.Parse("1.2.3.4");
            using var data = pipeline.CreateFlowData();
            service.AddEvidenceFromRequest(data, context.Request);

            Assert.AreEqual(
                "1.2.3.4",
                data.GetEvidence().AsDictionary()["server.client-ip"]);
        }

        var logged = logger.Invocations
            .Where(i => i.Method.Name == nameof(ILogger.Log)).ToArray();
        Assert.HasCount(1, logged);
        Assert.AreEqual(LogLevel.Debug, logged[0].Arguments[0]);
        Assert.IsInstanceOfType<InvalidOperationException>(
            logged[0].Arguments[3]);
    }

    /// <summary>
    /// A filter is asked about a value with no name by an empty name, and
    /// never by null.
    /// </summary>
    [TestMethod]
    public void ValueWithNoName_AskedAboutByAnEmptyName()
    {
        var filter = new Mock<IEvidenceKeyPrefixFilter>();
        filter.Setup(f => f.MightIncludeAny("session.")).Returns(true);
        var session = new Mock<ISession>();
        session.SetupGet(s => s.Keys).Returns(new string[] { null });
        var feature = new Mock<ISessionFeature>();
        feature.SetupGet(f => f.Session).Returns(session.Object);
        var context = new DefaultHttpContext();
        context.Features.Set(feature.Object);

        Add(filter.Object, context);

        filter.Verify(f => f.MightInclude("session.", ""), Times.Once);
        filter.Verify(
            f => f.MightInclude(It.IsAny<string>(), null), Times.Never);
    }

    /// <summary>
    /// The view of the request that the usage sharing element reads has
    /// every value, whatever the Pipeline wants.
    /// </summary>
    [TestMethod]
    public void ViewOfTheRequest_HasEveryValue()
    {
        var evidence = Add(
            new CountingFilter("header.wanted"), new CountedParts().Request());

        var view = (IReadOnlyDictionary<string, object>)
            evidence["server.http-request"];
        Assert.AreEqual("header", view["header.wanted"]);
        Assert.AreEqual("cookie", view["cookie.wanted"]);
        Assert.AreEqual("form", view["query.wanted"]);
        Assert.AreEqual("other", view["query.unwanted"]);
        Assert.AreEqual("session", view["session.wanted"]);
        Assert.IsTrue(view.ContainsKey("session.session"));
    }

    /// <summary>
    /// Of a request with 20 headers of which three are wanted, three keys
    /// are built, and three values are read. Each header has two lines, so
    /// reading its value joins them into a new string, which the bytes
    /// allocated show.
    /// </summary>
    [TestMethod]
    public void Headers_OnlyTheWantedOnesAreRead()
    {
        const int headers = 20;
        const int lineLength = 10000;
        const int valueBytes = 2 * lineLength * sizeof(char);
        var line = new string('v', lineLength);
        var context = new DefaultHttpContext();
        for (var i = 0; i < headers; i++)
        {
            context.Request.Headers["h-" + i] =
                new StringValues(new[] { line, line });
        }
        var filter = new CountingFilter("header.h-1", "header.H-7", "header.h-19");
        using var pipeline = Build(filter);
        // The first request also allocates what is only made once.
        using (var first = pipeline.CreateFlowData())
        {
            _service.AddEvidenceFromRequest(first, context.Request);
        }
        filter.Asked.Clear();
        using var data = pipeline.CreateFlowData();

        var before = GC.GetAllocatedBytesForCurrentThread();
        _service.AddEvidenceFromRequest(data, context.Request);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        CollectionAssert.AreEquivalent(
            new[] { "header.h-1", "header.h-7", "header.h-19" },
            filter.Asked.Where(key => key.StartsWith("header.h-")).ToArray());
        Assert.AreEqual(3, allocated / valueBytes,
            $"{allocated} bytes were allocated.");
    }

    /// <summary>
    /// The Evidence of each Pipeline for each request is every value of the
    /// request whose whole key the Pipeline's filter includes.
    /// </summary>
    [TestMethod]
    public void Evidence_IsEveryValueThePipelineIncludes()
    {
        var added = 0;
        foreach (var filter in Filters())
        {
            foreach (var request in Requests())
            {
                var evidence = Add(filter.Value, request.Value);

                var expected = Included(filter.Value, request.Value.Request)
                    .Select(Text).OrderBy(e => e, StringComparer.Ordinal)
                    .ToArray();
                var actual = evidence
                    .Where(e => e.Key != "server.http-request")
                    .Select(Text).OrderBy(e => e, StringComparer.Ordinal)
                    .ToArray();

                CollectionAssert.AreEqual(expected, actual,
                    $"{filter.Key}, {request.Key}: expected " +
                    $"[{string.Join(", ", expected)}] and got " +
                    $"[{string.Join(", ", actual)}]");
                added += actual.Length;
            }
        }
        Assert.AreNotEqual(0, added, "No request gave any evidence.");
    }

    /// <summary>
    /// Reads every value of the request, builds its key, and keeps it where
    /// the filter includes the key. A later value replaces an earlier one
    /// with the same key.
    /// </summary>
    private static Dictionary<string, object> Included(
        IEvidenceKeyFilter filter,
        HttpRequest request)
    {
        var values = new Dictionary<string, object>(
            StringComparer.OrdinalIgnoreCase);
        void Keep(string key, object value)
        {
            if (filter.Include(key))
            {
                values[key] = value;
            }
        }
        foreach (var header in request.Headers)
        {
            Keep("header." + header.Key, header.Value.ToString());
        }
        foreach (var cookie in request.Cookies)
        {
            Keep("cookie." + cookie.Key, cookie.Value);
        }
        foreach (var parameter in request.Query)
        {
            Keep("query." + parameter.Key, parameter.Value.ToString());
        }
        if (request.HasFormContentType)
        {
            try
            {
                foreach (var field in request.Form)
                {
                    Keep("query." + field.Key, field.Value.ToString());
                }
            }
            catch (Exception e) when (
                e is IOException || e is InvalidDataException)
            {
                // A broken form gives no values.
            }
        }
        var session = request.HttpContext.Session;
        foreach (var key in session.Keys)
        {
            Keep("session." + key, session.GetString(key));
        }
        Keep("session.session", session);
        Keep("server.client-ip", "1.2.3.4");
        Keep("header.protocol", "https");
        Keep("server.request-method", request.Method);
        return values;
    }

    private static string Text(KeyValuePair<string, object> entry) =>
        entry.Key.ToUpperInvariant() + "=" +
        (entry.Key.Equals("session.session", StringComparison.OrdinalIgnoreCase)
            ? "session" : entry.Value);

    private static Dictionary<string, IEvidenceKeyFilter> Filters()
    {
        var keys = new List<string>
        {
            "Header.User-Agent", "header.dotted.name", "COOKIE.plain",
            "query.a.b", "query.Field", "query.", "query.\u017Fhort",
            "query.stra\u00DFe", "session.color", "session.session",
            "server.client-ip", "header.protocol", "server.request-method",
        };
        return new Dictionary<string, IEvidenceKeyFilter>
        {
            ["list"] = new EvidenceKeyFilterWhitelist(keys),
            ["case sensitive list"] =
                new EvidenceKeyFilterWhitelist(keys, StringComparer.Ordinal),
            ["list with a culture's comparer"] =
                new EvidenceKeyFilterWhitelist(
                    keys, StringComparer.InvariantCultureIgnoreCase),
            ["headers alone"] = new EvidenceKeyFilterWhitelist(
                new List<string> { "header.user-agent" }),
            ["nothing"] = new EvidenceKeyFilterWhitelist(new List<string>()),
            ["derived class"] = new StoredValuesFilter(),
        };
    }

    private static Dictionary<string, HttpContext> Requests() => new()
    {
        ["GET"] = Request("GET", null, null),
        ["form"] = Request("POST", FormType,
            "field=v&FIELD=w&a.B=2&=z&bare&51D_y=3"),
        ["form with a character set"] = Request(
            "POST", FormType + "; charset=utf-8", "Field=v&stra%C3%9Fe=1"),
        ["empty form"] = Request("POST", FormType, ""),
        ["broken form"] = Request(
            "POST", "multipart/form-data; boundary=x", "--x\r\nbroken"),
        ["JSON"] = Request("POST", "application/json", "{}"),
    };

    /// <summary>
    /// A request with keys in other letters, with separators in them, with
    /// no name, and with characters that some comparers find equal.
    /// </summary>
    private static HttpContext Request(string method, string type, string body)
    {
        var context = new DefaultHttpContext();
        var request = context.Request;
        request.Method = method;
        request.Path = "/a";
        context.Connection.RemoteIpAddress = IPAddress.Parse("1.2.3.4");
        request.Headers["USER-AGENT"] = "agent";
        request.Headers["User\u00AD-Agent"] = "soft hyphen";
        request.Headers["user-agent2"] = "longer";
        request.Headers["Dotted.Name"] =
            new StringValues(new[] { "one", "two" });
        request.Headers["X-Forwarded-Proto"] = "https";
        request.Headers.Cookie = "Plain=1; 51d_id=2; other=3";
        request.QueryString = new QueryString(
            "?A.B=1&FIELD=q&=e&short=s&%C5%BFHORT=l&strasse=1" +
            "&STRA%C3%9FE=2&51d_x=1&bare");
        if (body != null)
        {
            var bytes = Encoding.UTF8.GetBytes(body);
            request.ContentType = type;
            request.ContentLength = bytes.Length;
            request.Body = new MemoryStream(bytes);
        }
        var parts = new CountedParts();
        parts.Set("Color", Encoding.UTF8.GetBytes("blue"));
        parts.Set("other", Encoding.UTF8.GetBytes("x"));
        context.Features.Set<ISessionFeature>(parts);
        return context;
    }

    private IDictionary<string, object> Add(
        IEvidenceKeyFilter filter,
        HttpContext context)
    {
        using var pipeline = Build(filter);
        using var data = pipeline.CreateFlowData();
        _service.AddEvidenceFromRequest(data, context.Request);
        return data.GetEvidence().AsDictionary()
            .ToDictionary(e => e.Key, e => e.Value);
    }

    private static IPipeline Build(
        IEvidenceKeyFilter filter,
        params IFlowElement[] others)
    {
        var element = new Mock<IFlowElement>();
        element.SetupGet(e => e.ElementDataKey).Returns("element");
        element.SetupGet(e => e.Properties)
            .Returns(new List<IElementPropertyMetaData>());
        element.SetupGet(e => e.EvidenceKeyFilter).Returns(filter);
        var builder = new PipelineBuilder(Loggers)
            .AddFlowElement(element.Object);
        foreach (var other in others)
        {
            builder.AddFlowElement(other);
        }
        return builder.Build();
    }

    /// <summary>
    /// Accepts every usage sharing message without sending it anywhere.
    /// </summary>
    private sealed class Accepted : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }

    /// <summary>
    /// A list that also includes the values the page script stores.
    /// </summary>
    private sealed class StoredValuesFilter : EvidenceKeyFilterWhitelist
    {
        public StoredValuesFilter()
            : base(new List<string> { "header.user-agent" })
        {
        }

        public override bool Include(string key) =>
            base.Include(key) ||
            key.Contains(".51D_", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A list that keeps each key it is asked about, which is each key the
    /// integration has built.
    /// </summary>
    private sealed class CountingFilter : IEvidenceKeyPrefixFilter
    {
        private readonly EvidenceKeyFilterWhitelist _list;

        public CountingFilter(params string[] keys)
        {
            _list = new EvidenceKeyFilterWhitelist(keys.ToList());
        }

        public List<string> Asked { get; } = new();

        public List<string> Prefixes { get; } = new();

        public bool Include(string key)
        {
            Asked.Add(key);
            return _list.Include(key);
        }

        public int? Order(string key) => _list.Order(key);

        public bool MightIncludeAny(string prefix) =>
            _list.MightIncludeAny(prefix);

        public bool MightInclude(string prefix, string name)
        {
            Prefixes.Add(prefix);
            return _list.MightInclude(prefix, name);
        }
    }

    /// <summary>
    /// The parts of a request that take work to read, which count the
    /// reads.
    /// </summary>
    private sealed class CountedParts :
        IRequestCookiesFeature,
        IQueryFeature,
        IFormFeature,
        ISessionFeature,
        ISession
    {
        private readonly Dictionary<string, byte[]> _session = new();

        private readonly DefaultHttpContext _source = new();

        public int CookieReads { get; private set; }

        public int QueryReads { get; private set; }

        public int FormReads { get; private set; }

        public int SessionReads { get; private set; }

        public int SessionValueReads { get; private set; }

        /// <summary>
        /// A form POST with a wanted and an unwanted value in each part.
        /// </summary>
        public HttpContext Request()
        {
            _source.Request.Headers.Cookie = "wanted=cookie; unwanted=other";
            _source.Request.QueryString =
                new QueryString("?wanted=query&unwanted=other");
            Set("wanted", Encoding.UTF8.GetBytes("session"));
            Set("unwanted", Encoding.UTF8.GetBytes("other"));

            var context = new DefaultHttpContext();
            context.Request.Method = "POST";
            context.Request.ContentType = FormType;
            context.Request.Headers["wanted"] = "header";
            context.Request.Headers["unwanted"] = "other";
            context.Features.Set<IRequestCookiesFeature>(this);
            context.Features.Set<IQueryFeature>(this);
            context.Features.Set<IFormFeature>(this);
            context.Features.Set<ISessionFeature>(this);
            return context;
        }

        IRequestCookieCollection IRequestCookiesFeature.Cookies
        {
            get
            {
                CookieReads++;
                return _source.Request.Cookies;
            }
            set => throw new NotSupportedException();
        }

        IQueryCollection IQueryFeature.Query
        {
            get
            {
                QueryReads++;
                return _source.Request.Query;
            }
            set => throw new NotSupportedException();
        }

        public bool HasFormContentType => true;

        IFormCollection IFormFeature.Form
        {
            get => ReadForm();
            set => throw new NotSupportedException();
        }

        public IFormCollection ReadForm()
        {
            FormReads++;
            return new FormCollection(new Dictionary<string, StringValues>
            {
                ["wanted"] = "form",
                ["unwanted"] = "other",
            });
        }

        public Task<IFormCollection> ReadFormAsync(CancellationToken token) =>
            Task.FromResult(ReadForm());

        ISession ISessionFeature.Session
        {
            get
            {
                SessionReads++;
                return this;
            }
            set => throw new NotSupportedException();
        }

        public bool IsAvailable => true;

        public string Id => "session-id";

        public IEnumerable<string> Keys => _session.Keys;

        public void Set(string key, byte[] value) => _session[key] = value;

        public bool TryGetValue(string key, out byte[] value)
        {
            SessionValueReads++;
            return _session.TryGetValue(key, out value);
        }

        public void Remove(string key) => _session.Remove(key);

        public void Clear() => _session.Clear();

        public Task LoadAsync(CancellationToken token = default) =>
            Task.CompletedTask;

        public Task CommitAsync(CancellationToken token = default) =>
            Task.CompletedTask;
    }
}
