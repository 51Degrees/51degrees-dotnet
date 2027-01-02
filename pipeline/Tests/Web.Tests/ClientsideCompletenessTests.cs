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
using FiftyOne.Pipeline.JavaScriptBuilder.Data;
using FiftyOne.Pipeline.JavaScriptBuilder.FlowElement;
using FiftyOne.Pipeline.JsonBuilder.FlowElement;
using FiftyOne.Pipeline.Web.Services;
using FiftyOne.Pipeline.Web.Shared;
using FiftyOne.Pipeline.Web.Shared.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.Web.Tests;

/// <summary>
/// The JavaScript or JSON made for a request is cached only where it is
/// known to be complete, with every value of the request that the Pipeline
/// accepts. These go through the middleware with the built-in services and an element
/// that fails when each test says.
/// </summary>
[TestClass]
public class ClientsideCompletenessTests
{
    private const string JavaScriptPath =
        PipelineWebIntegrationOptions.DefaultJavaScriptPath;
    private const string JsonPath =
        PipelineWebIntegrationOptions.DefaultJsonPath;
    private const string Cached = "private,max-age=1800";
    private const string NotCached = "private, no-cache";
    private const string Query = "?mark=kept";

    /// <summary>
    /// Accepts the User-Agent and 'query.mark'. A test sets what happens
    /// when its filter is read and when the filter is asked about a key.
    /// </summary>
    private sealed class StubElement
        : FlowElementBase<IElementData, IElementPropertyMetaData>,
        IEvidenceKeyFilter
    {
        private readonly EvidenceKeyFilterWhitelist _accepted =
            new EvidenceKeyFilterWhitelist(
                new List<string>() { "header.user-agent", "query.mark" });

        public StubElement() : base(NullLogger<StubElement>.Instance)
        {
        }

        public Action OnRead { get; set; }

        public Action<string> OnInclude { get; set; }

        public int Processed { get; private set; }

        public override string ElementDataKey => "stub";

        public override IEvidenceKeyFilter EvidenceKeyFilter
        {
            get
            {
                OnRead?.Invoke();
                return this;
            }
        }

        public bool Include(string key)
        {
            OnInclude?.Invoke(key);
            return _accepted.Include(key);
        }

        public int? Order(string key) => _accepted.Order(key);

        public override IList<IElementPropertyMetaData> Properties { get; } =
            new List<IElementPropertyMetaData>();

        protected override void ProcessInternal(IFlowData data)
        {
            Processed++;
        }

        protected override void ManagedResourcesCleanup()
        {
        }

        protected override void UnmanagedResourcesCleanup()
        {
        }
    }

    /// <summary>
    /// Builder data that says when the script is read to be served.
    /// </summary>
    private sealed class ReadData
        : JavaScriptBuilderElementData, IJavaScriptBuilderElementData
    {
        private readonly Action _onRead;

        public ReadData(IPipeline pipeline, Action onRead) : base(
            NullLogger<JavaScriptBuilderElementData>.Instance, pipeline)
        {
            _onRead = onRead;
        }

        string IJavaScriptBuilderElementData.JavaScript
        {
            get
            {
                _onRead();
                return JavaScript;
            }
            set => JavaScript = value;
        }
    }

    /// <summary>
    /// The JavaScript builder, with actions that a test sets for when it
    /// asks what the Pipeline accepts.
    /// </summary>
    private sealed class AskingBuilder : JavaScriptBuilderElement
    {
        public AskingBuilder() : base(
            NullLogger<JavaScriptBuilderElement>.Instance,
            (pipeline, element) => new ReadData(
                pipeline, () => ((AskingBuilder)element).Served?.Invoke()),
            "/51dpipeline/json", null, true, false)
        {
        }

        /// <summary>Called as the script is built.</summary>
        public Action Building { get; set; }

        /// <summary>Called once the Pipeline has been asked.</summary>
        public Action Asked { get; set; }

        /// <summary>Called as the script is read to be served.</summary>
        public Action Served { get; set; }

        protected override Dictionary<string, string> GetParameters(
            IFlowData data)
        {
            Building?.Invoke();
            try
            {
                return base.GetParameters(data);
            }
            finally
            {
                Asked?.Invoke();
            }
        }
    }

    /// <summary>
    /// Keeps the warnings and errors the service logs.
    /// </summary>
    private sealed class ServiceLogger : ILogger<ClientsidePropertyService>
    {
        public List<string> Messages { get; } = new List<string>();

        public IDisposable BeginScope<TState>(TState state) => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception exception,
            Func<TState, Exception, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                Messages.Add(formatter(state, exception));
            }
        }
    }

    /// <summary>
    /// An evidence service that adds a dictionary of its own as the view of
    /// the request, and the values given as the evidence.
    /// </summary>
    private sealed class OwnEvidenceService : IWebRequestEvidenceService
    {
        private readonly string[] _supplied;

        public OwnEvidenceService(params string[] supplied)
        {
            _supplied = supplied;
        }

        public void AddEvidenceFromRequest(
            IFlowData flowData, HttpRequest httpRequest)
        {
            var values = new Dictionary<string, object>
            {
                ["header.user-agent"] = "Mozilla/5.0",
                ["query.mark"] = "kept",
            };
            flowData.AddEvidence("server.http-request",
                new ReadOnlyDictionary<string, object>(values));
            foreach (var key in _supplied)
            {
                flowData.AddEvidence(key, values[key]);
            }
        }
    }

    private ServiceLogger _logger;
    private StubElement _element;
    private AskingBuilder _builder;
    private IPipeline _pipeline;
    private HttpContextAccessor _accessor;
    private FiftyOneMiddleware _middleware;

    [TestInitialize]
    public void Init()
    {
        var loggers = NullLoggerFactory.Instance;
        _logger = new ServiceLogger();
        _element = new StubElement();
        _builder = new AskingBuilder();
        _pipeline = new PipelineBuilder(loggers)
            .SetSuppressProcessExceptions(true)
            .AddFlowElement(_element)
            .AddFlowElement(new SequenceElementBuilder(loggers).Build())
            .AddFlowElement(new JsonBuilderElementBuilder(loggers).Build())
            .AddFlowElement(_builder)
            .Build();
        _accessor = new HttpContextAccessor();
        UseEvidenceService(new WebRequestEvidenceService(
            NullLogger<WebRequestEvidenceService>.Instance));
    }

    private void UseEvidenceService(IWebRequestEvidenceService service)
    {
        var flowDataProvider = new FlowDataProvider(_accessor);
        _middleware = new FiftyOneMiddleware(
            context => Task.CompletedTask,
            new PipelineResultService(service, _pipeline),
            new FiftyOneJSService(
                new ClientsidePropertyService(
                    _pipeline,
                    _logger),
                Options.Create(new PipelineWebIntegrationOptions()),
                flowDataProvider),
            flowDataProvider,
            new Mock<ISetHeadersService>().Object);
    }

    [TestCleanup]
    public void Cleanup()
    {
        _pipeline.Dispose();
    }

    /// <summary>
    /// The filter cannot be read as the evidence is added, and can be from
    /// then on.
    /// </summary>
    [TestMethod]
    [DataRow(JavaScriptPath, false)]
    [DataRow(JavaScriptPath, true)]
    [DataRow(JsonPath, false)]
    [DataRow(JsonPath, true)]
    public void FirstReadThrows_NotCached(string path, bool ifNoneMatch)
    {
        var eTag = ifNoneMatch ? CompleteETag(path) : null;
        _element.OnRead = Once(() => _element.OnRead = null);

        var context = Send(path, Query, eTag);

        AssertNotCached(context);
    }

    /// <summary>
    /// The filter fails part way through adding the evidence. The values
    /// before that are kept and 'query.mark' is lost.
    /// </summary>
    [TestMethod]
    [DataRow(JavaScriptPath, false)]
    [DataRow(JavaScriptPath, true)]
    [DataRow(JsonPath, false)]
    [DataRow(JsonPath, true)]
    public void ThrowsPartWay_NotCached(string path, bool ifNoneMatch)
    {
        var eTag = ifNoneMatch ? CompleteETag(path) : null;
        FailOnceOnMark();

        var context = Send(path, Query, eTag);

        AssertNotCached(context);
    }

    /// <summary>
    /// The content is sent, and not a 304, whatever ETag the request has.
    /// </summary>
    [TestMethod]
    [DataRow(JavaScriptPath)]
    [DataRow(JsonPath)]
    public void ThrowsPartWay_ETagOfWhatIsLeft_IsNotConfirmed(string path)
    {
        var eTag = Header(Send(path, string.Empty), "ETag");
        Assert.AreNotEqual(string.Empty, eTag);
        FailOnceOnMark();

        var context = Send(path, Query, eTag);

        AssertNotCached(context);
    }

    /// <summary>
    /// The filter fails only while the script is built. The evidence is
    /// complete and the script can lack parameters.
    /// </summary>
    [TestMethod]
    [DataRow(JavaScriptPath)]
    [DataRow(JsonPath)]
    public void ThrowsWhileTheScriptIsBuilt_NotCached(string path)
    {
        FailWhileBuilding();

        AssertNotCached(Send(path, Query));
    }

    /// <summary>
    /// The ETag was sent only with a complete response, so a browser that
    /// has it keeps that response, and nothing is processed.
    /// </summary>
    [TestMethod]
    [DataRow(JavaScriptPath)]
    [DataRow(JsonPath)]
    public void ThrowsWhileTheScriptIsBuilt_CompleteETag_NotModified(
        string path)
    {
        var eTag = CompleteETag(path);
        var processed = _element.Processed;
        FailWhileBuilding();

        var context = Send(path, Query, eTag);

        Assert.AreEqual(304, context.Response.StatusCode);
        Assert.AreEqual(eTag, Header(context, "ETag"));
        Assert.AreEqual(processed, _element.Processed);
    }

    /// <summary>
    /// What the Pipeline accepts is never known, whether the filter cannot
    /// be read or cannot be asked.
    /// </summary>
    [TestMethod]
    [DataRow(JavaScriptPath, false, false)]
    [DataRow(JavaScriptPath, true, false)]
    [DataRow(JsonPath, false, false)]
    [DataRow(JsonPath, true, false)]
    [DataRow(JavaScriptPath, false, true)]
    [DataRow(JavaScriptPath, true, true)]
    [DataRow(JsonPath, false, true)]
    [DataRow(JsonPath, true, true)]
    public void ThrowsThroughout_NotCached(
        string path, bool ifNoneMatch, bool whenAsked)
    {
        var eTag = ifNoneMatch ? CompleteETag(path) : null;
        if (whenAsked)
        {
            _element.OnInclude = _ => throw NotReady();
        }
        else
        {
            _element.OnRead = () => throw NotReady();
        }

        AssertNotCached(Send(path, Query, eTag));
    }

    /// <summary>
    /// "*" matches any response, but not while what the Pipeline accepts is
    /// not known. The request is processed and gets the content.
    /// </summary>
    [TestMethod]
    [DataRow(JavaScriptPath, "GET", false)]
    [DataRow(JavaScriptPath, "POST", false)]
    [DataRow(JsonPath, "GET", false)]
    [DataRow(JsonPath, "POST", false)]
    [DataRow(JavaScriptPath, "GET", true)]
    [DataRow(JavaScriptPath, "POST", true)]
    [DataRow(JsonPath, "GET", true)]
    [DataRow(JsonPath, "POST", true)]
    public void Star_ThrowsThroughout_NotMatched(
        string path, string method, bool whenAsked)
    {
        if (whenAsked)
        {
            _element.OnInclude = _ => throw NotReady();
        }
        else
        {
            _element.OnRead = () => throw NotReady();
        }

        AssertNotCached(Send(path, Query, "*", method));
        Assert.AreEqual(1, _element.Processed);
    }

    /// <summary>
    /// "*" does not match where the evidence lacks a value of the request,
    /// though the filter answers again by then.
    /// </summary>
    [TestMethod]
    [DataRow(JavaScriptPath, "GET")]
    [DataRow(JavaScriptPath, "POST")]
    [DataRow(JsonPath, "GET")]
    [DataRow(JsonPath, "POST")]
    public void Star_ValueLost_NotMatched(string path, string method)
    {
        FailOnceOnMark();

        AssertNotCached(Send(path, Query, "*", method));
        Assert.AreEqual(1, _element.Processed);
    }

    /// <summary>
    /// "*" matches as before where the evidence is complete, and nothing is
    /// processed.
    /// </summary>
    [TestMethod]
    [DataRow(JavaScriptPath, "GET", 304)]
    [DataRow(JavaScriptPath, "POST", 412)]
    [DataRow(JsonPath, "GET", 304)]
    [DataRow(JsonPath, "POST", 412)]
    public void Star_NothingLost_Matched(
        string path, string method, int status)
    {
        var context = Send(path, Query, "*", method);

        Assert.AreEqual(status, context.Response.StatusCode);
        Assert.AreEqual(0, _element.Processed);
    }

    /// <summary>
    /// The filter works until the script has been built, and fails from then
    /// on.
    /// </summary>
    [TestMethod]
    [DataRow(JavaScriptPath)]
    [DataRow(JsonPath)]
    public void ThrowsAfterTheScriptIsBuilt_NotCached(string path)
    {
        _builder.Asked = () => _element.OnRead = () => throw NotReady();

        AssertNotCached(Send(path, Query));
    }

    /// <summary>
    /// The filter works until the content is read, so only asking again as
    /// the headers are set finds that it fails.
    /// </summary>
    [TestMethod]
    public void ThrowsAsTheHeadersAreSet_NotCached()
    {
        _builder.Served = () => _element.OnRead = () => throw NotReady();

        AssertNotCached(Send(JavaScriptPath, Query));
    }

    /// <summary>
    /// One response says once why it is not cached, although what the
    /// Pipeline accepts is asked for before the content is made and again as
    /// the headers are set.
    /// </summary>
    [TestMethod]
    [DataRow(JavaScriptPath, false, null)]
    [DataRow(JavaScriptPath, true, null)]
    [DataRow(JsonPath, false, null)]
    [DataRow(JsonPath, true, null)]
    [DataRow(JavaScriptPath, false, "*")]
    [DataRow(JavaScriptPath, true, "*")]
    [DataRow(JsonPath, false, "*")]
    [DataRow(JsonPath, true, "*")]
    public void NotCached_ReasonLoggedOnce(
        string path, bool valueLost, string ifNoneMatch)
    {
        if (valueLost)
        {
            FailOnceOnMark();
        }
        else
        {
            _element.OnInclude = _ => throw NotReady();
        }

        AssertNotCached(Send(path, Query, ifNoneMatch));

        Assert.HasCount(
            1, _logger.Messages, string.Join("; ", _logger.Messages));
    }

    /// <summary>
    /// The first time of asking has nothing to log, so the reason is logged
    /// where only the second finds it.
    /// </summary>
    [TestMethod]
    public void ThrowsAsTheHeadersAreSet_ReasonLoggedOnce()
    {
        _builder.Served = () => _element.OnInclude = _ => throw NotReady();

        AssertNotCached(Send(JavaScriptPath, Query));

        Assert.HasCount(
            1, _logger.Messages, string.Join("; ", _logger.Messages));
    }

    /// <summary>
    /// A request that lost nothing is cached as before. A value no element
    /// accepts is left out on purpose, so it is not lost.
    /// </summary>
    [TestMethod]
    [DataRow(JavaScriptPath)]
    [DataRow(JsonPath)]
    public void NothingLost_Cached(string path)
    {
        var context = Send(path, Query + "&stray=value");

        Assert.AreEqual(200, context.Response.StatusCode);
        Assert.AreEqual(Cached, Header(context, "Cache-Control"));
        var eTag = Header(context, "ETag");
        Assert.AreEqual(CompleteETag(path), eTag);

        var again = Send(path, Query + "&stray=value", eTag);

        Assert.AreEqual(304, again.Response.StatusCode);
        Assert.AreEqual(Cached, Header(again, "Cache-Control"));
        Assert.AreEqual(eTag, Header(again, "ETag"));
        Assert.AreEqual(Header(context, "Vary"), Header(again, "Vary"));
    }

    /// <summary>
    /// The evidence is checked against any read-only dictionary that is
    /// added as the view of the request.
    /// </summary>
    [TestMethod]
    [DataRow(JavaScriptPath, true)]
    [DataRow(JavaScriptPath, false)]
    [DataRow(JsonPath, true)]
    [DataRow(JsonPath, false)]
    public void OwnView_CachedOnlyWithEveryValue(string path, bool complete)
    {
        UseEvidenceService(complete ?
            new OwnEvidenceService("header.user-agent", "query.mark") :
            new OwnEvidenceService("header.user-agent"));

        var context = Send(path, Query);

        if (complete)
        {
            Assert.AreEqual(Cached, Header(context, "Cache-Control"));
            Assert.AreNotEqual(string.Empty, Header(context, "ETag"));
        }
        else
        {
            AssertNotCached(context);
        }
    }

    private static InvalidOperationException NotReady() =>
        new InvalidOperationException("Not ready.");

    /// <summary>
    /// An action that calls the one given, then throws.
    /// </summary>
    private static Action Once(Action stop) => () =>
    {
        stop();
        throw NotReady();
    };

    private void FailOnceOnMark()
    {
        var fail = Once(() => _element.OnInclude = null);
        _element.OnInclude = key =>
        {
            if (key == "query.mark")
            {
                fail();
            }
        };
    }

    private void FailWhileBuilding()
    {
        _builder.Building = () => _element.OnRead = () => throw NotReady();
        _builder.Asked = () => _element.OnRead = null;
    }

    /// <summary>
    /// The ETag of the response to the same request while nothing fails.
    /// </summary>
    private string CompleteETag(string path)
    {
        var context = Send(path, Query);
        Assert.AreEqual(Cached, Header(context, "Cache-Control"));
        var eTag = Header(context, "ETag");
        Assert.AreNotEqual(string.Empty, eTag);
        return eTag;
    }

    /// <summary>
    /// The response has content, and nothing to cache or confirm it by.
    /// </summary>
    private static void AssertNotCached(HttpContext context)
    {
        Assert.AreEqual(200, context.Response.StatusCode);
        Assert.AreNotEqual(0, context.Response.Body.Length);
        Assert.AreEqual(NotCached, Header(context, "Cache-Control"));
        Assert.IsFalse(context.Response.Headers.ContainsKey("ETag"));
    }

    private HttpContext Send(
        string path,
        string query,
        string ifNoneMatch = null,
        string method = "GET")
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Request.QueryString = new QueryString(query);
        context.Request.Headers["User-Agent"] = "Mozilla/5.0";
        if (ifNoneMatch != null)
        {
            context.Request.Headers["If-None-Match"] = ifNoneMatch;
        }
        context.Response.Body = new MemoryStream();
        _accessor.HttpContext = context;
        _middleware.Invoke(context).GetAwaiter().GetResult();
        return context;
    }

    private static string Header(HttpContext context, string name) =>
        context.Response.Headers[name].ToString();
}
