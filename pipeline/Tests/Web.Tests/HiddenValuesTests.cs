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
using FiftyOne.Pipeline.JavaScriptBuilder.Data;
using FiftyOne.Pipeline.JavaScriptBuilder.FlowElement;
using FiftyOne.Pipeline.JsonBuilder.Data;
using FiftyOne.Pipeline.JsonBuilder.FlowElement;
using FiftyOne.Pipeline.Web.Services;
using FiftyOne.Pipeline.Web.Shared;
using FiftyOne.Pipeline.Web.Shared.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.Web.Tests;

/// <summary>
/// The web services and the builders read properties and Evidence keys that
/// come from the Cloud Request Engine. While it is in a recovery period each
/// read fails with its exception. The values are left out of the log entries
/// and the JSON.
/// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md">Specification</see>
/// </summary>
[TestClass]
public class HiddenValuesTests
{
    private const string Key = "SECRET/A+B=KEY9";
    private const string Earlier = "EARLIERsealed/+=77";

    /// <summary>
    /// An exception of a site's own, made with a text.
    /// </summary>
    private sealed class SiteException : Exception
    {
        private readonly string _body;

        public SiteException(string body)
            : base("Refused", new Exception("Cause " + body)) => _body = body;

        public override string ToString() => base.ToString() + _body;
    }

    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new SiteException(Key + " " + Earlier);
    }

    /// <summary>
    /// Keeps the text of each entry, and all its exception prints.
    /// </summary>
    private sealed class Loggers : ILoggerFactory, ILogger
    {
        public List<string> Entries { get; } = new();

        public void AddProvider(ILoggerProvider provider) { }
        public ILogger CreateLogger(string categoryName) => this;
        public void Dispose() { }
        public IDisposable BeginScope<TState>(TState state)
            where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state,
            Exception exception, Func<TState, Exception, string> formatter)
        {
            lock (Entries)
            {
                Entries.Add($"{formatter(state, exception)} {exception}");
            }
        }
    }

    /// <summary>
    /// Fails with the message given.
    /// </summary>
    private sealed class FailingElement
        : FlowElementBase<IElementData, IElementPropertyMetaData>
    {
        private readonly string _message;

        public FailingElement(string message) : base(null) =>
            _message = message;

        public override string ElementDataKey => "failing";
        public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
            new EvidenceKeyFilterWhitelist(new List<string>());
        public override IList<IElementPropertyMetaData> Properties { get; } =
            new List<IElementPropertyMetaData>();

        protected override void ProcessInternal(IFlowData data) =>
            throw new Exception(_message);
        protected override void ManagedResourcesCleanup() { }
        protected override void UnmanagedResourcesCleanup() { }
    }

    /// <summary>
    /// Accepts the Evidence keys given, and does nothing with them.
    /// </summary>
    private sealed class AcceptingElement
        : FlowElementBase<IElementData, IElementPropertyMetaData>
    {
        public AcceptingElement(params string[] keys) : base(null) =>
            EvidenceKeyFilter = new EvidenceKeyFilterWhitelist(keys.ToList());

        public override string ElementDataKey => "accepting";
        public override IEvidenceKeyFilter EvidenceKeyFilter { get; }
        public override IList<IElementPropertyMetaData> Properties { get; } =
            new List<IElementPropertyMetaData>();

        protected override void ProcessInternal(IFlowData data) { }
        protected override void ManagedResourcesCleanup() { }
        protected override void UnmanagedResourcesCleanup() { }
    }

    private readonly Loggers _loggers = new();
    private JsonBuilderElement _json;
    private JavaScriptBuilderElement _javaScript;
    private IPipeline _pipeline;

    private void Build(bool withDerived)
    {
        _json = new JsonBuilderElementBuilder(_loggers).Build();
        _javaScript = new JavaScriptBuilderElementBuilder(_loggers).Build();
        var builder = new PipelineBuilder(_loggers)
            .SetSuppressProcessExceptions(true)
            .AddFlowElement(new CloudRequestEngineBuilder(
                _loggers, new HttpClient(new FailingHandler()))
                .SetLicenseKey(Key)
                .SetRequestedProperties(
                    new List<string> { "derived.humanconfidence" })
                .SetFailuresToEnterRecovery(1)
                .Build());
        if (withDerived)
        {
            // Its properties come from the Cloud Request Engine.
            builder.AddFlowElement(
                new DerivedCloudEngineBuilder(_loggers).Build());
        }
        _pipeline = builder
            .AddFlowElement(new FailingElement("mine " + Key))
            .AddFlowElement(new SequenceElementBuilder(_loggers).Build())
            .AddFlowElement(_json)
            .AddFlowElement(_javaScript)
            .Build();
    }

    [TestCleanup]
    public void Cleanup() => _pipeline.Dispose();

    /// <summary>
    /// The entries that start with the text hold what failed and none of the
    /// values.
    /// </summary>
    private void AssertLogged(string start)
    {
        var entries = _loggers.Entries.Where(e => e.StartsWith(start)).ToList();
        Assert.IsNotEmpty(entries, start);
        foreach (var entry in entries)
        {
            StringAssert.Contains(entry, "temporarily restricted");
            AssertNoValue(entry);
        }
    }

    private static void AssertNoValue(string text)
    {
        Assert.DoesNotContain("KEY9", text);
        Assert.DoesNotContain("EARLIER", text);
    }

    /// <summary>
    /// The entries the web services write while a page asks for its JSON, and
    /// the JSON it is given.
    /// </summary>
    [TestMethod]
    public void EngineInRecovery_WebServices_ValuesLeftOut()
    {
        Build(false);
        var accessor = new HttpContextAccessor();
        var provider = new FlowDataProvider(accessor);
        var middleware = new FiftyOneMiddleware(
            _ => Task.CompletedTask,
            new PipelineResultService(
                new WebRequestEvidenceService(
                    _loggers.CreateLogger<WebRequestEvidenceService>()),
                _pipeline),
            new FiftyOneJSService(
                new ClientsidePropertyService(
                    _pipeline, _loggers.CreateLogger<ClientsidePropertyService>()),
                Options.Create(new PipelineWebIntegrationOptions()),
                provider),
            provider,
            new Mock<ISetHeadersService>().Object);
        var context = new DefaultHttpContext();
        accessor.HttpContext = context;
        context.Request.Method = "GET";
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("example.test");
        context.Request.Path = PipelineWebIntegrationOptions.DefaultJsonPath;
        context.Request.Headers["User-Agent"] = "Mozilla/5.0";
        using var body = new MemoryStream();
        context.Response.Body = body;

        middleware.Invoke(context).GetAwaiter().GetResult();

        AssertLogged("Problem retrieving evidence from request");
        AssertLogged("Failed to get EvidenceKeyFilter from CloudRequestEngine");
        AssertLogged("Failed to get EvidenceKeyFilter from _pipeline");
        AssertNoValue(Encoding.UTF8.GetString(body.ToArray()));
    }

    /// <summary>
    /// The JavaScript builder logs that it could not read a property.
    /// </summary>
    [TestMethod]
    [DataRow("Promise")]
    [DataRow("Fetch")]
    public void EngineInRecovery_JavaScriptBuilder_NoValueLogged(string name)
    {
        Build(true);
        var json = new Mock<IJsonBuilderElementData>();
        json.SetupGet(d => d.Json).Returns("{}");
        using var data = _pipeline.CreateFlowData();
        data.Process();

        _javaScript.GetFallbackResponse(data, json.Object);

        AssertLogged("Failed to get property " + name);
    }

    /// <summary>
    /// The JavaScript builder logs that an element cannot say which Evidence
    /// keys it accepts, and writes the parameters the others accept.
    /// </summary>
    [TestMethod]
    public void EngineInRecovery_AcceptedParameters_NoValueLogged()
    {
        Build(false);
        var json = new Mock<IJsonBuilderElementData>();
        json.SetupGet(d => d.Json).Returns("{}");
        using var data = _pipeline.CreateFlowData();
        data.AddEvidence("query.fod-js-object-name", "myObject");
        data.AddEvidence("query.other", "another-value");
        data.Process();

        var script = _javaScript.GetFallbackResponse(data, json.Object)
            .JavaScript;

        AssertLogged("A Flow Element cannot say which Evidence keys");
        StringAssert.Contains(script, "fod-js-object-name");
        Assert.DoesNotContain("another-value", script);
    }

    /// <summary>
    /// The License Key is hidden in the errors in the JSON, and the error in
    /// the Flow Data is as it was.
    /// </summary>
    [TestMethod]
    public void ElementFails_KeyHiddenInTheJsonErrors()
    {
        Build(false);
        using var data = _pipeline.CreateFlowData();
        data.Process();

        var json = _json.GetFallbackResponse(data).Json;

        StringAssert.Contains(json, "mine (hidden)");
        AssertNoValue(json);
        Assert.IsTrue(data.Errors.Any(
            e => e.ExceptionData.Message == "mine " + Key));
    }

    private CloudRequestEngine.FlowElements.CloudRequestEngine Engine(
        string key) =>
        new CloudRequestEngineBuilder(
            _loggers, new HttpClient(new FailingHandler()))
            .SetLicenseKey(key)
            .SetRequestedProperties(new List<string> { "device.ismobile" })
            .Build();

    /// <summary>
    /// With two engines in the Pipeline, both License Keys are hidden before
    /// the transaction of the request. That is so in the log entry, in the
    /// message of the error of the Pipeline, and in the errors in the JSON.
    /// </summary>
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void TwoEngines_KeysHiddenBeforeTheTransaction(
        bool swapped, bool parallel)
    {
        const string other = "OTHER/C+D=LOCK5";
        var keys = swapped ? new[] { other, Key } : new[] { Key, other };
        _json = new JsonBuilderElementBuilder(_loggers).Build();
        var builder = new PipelineBuilder(_loggers);
        if (parallel)
        {
            builder.AddFlowElementsParallel(Engine(keys[0]), Engine(keys[1]));
        }
        else
        {
            builder.AddFlowElement(Engine(keys[0]))
                .AddFlowElement(Engine(keys[1]));
        }
        _pipeline = builder
            .AddFlowElement(new FailingElement($"mine {Key} {other} end"))
            .AddFlowElement(new SequenceElementBuilder(_loggers).Build())
            .AddFlowElement(_json)
            .Build();
        // A warm-up is before the engines are in a Pipeline.
        _loggers.Entries.Clear();
        using var data = _pipeline.CreateFlowData();
        data.AddEvidence("query.transaction", "K");

        var error = Assert.Throws<AggregateException>(() => data.Process());

        const string expected = "mine (hidden) (hidden) end";
        StringAssert.Contains(
            _loggers.Entries.Single(e => e.Contains("mine")), expected);
        StringAssert.Contains(error.Message, expected);
        StringAssert.Contains(
            _json.GetFallbackResponse(data).Json, expected);
        foreach (var text in _loggers.Entries.Append(error.Message))
        {
            Assert.DoesNotContain("SECRET", text);
            Assert.DoesNotContain("OTHER", text);
        }
    }

    /// <summary>
    /// The entry about a script that cannot be made smaller holds the script,
    /// without the sealed result, transaction, or challenge the request came
    /// with. The script itself is not changed.
    /// </summary>
    [TestMethod]
    public void ScriptCannotBeMinified_EntryHoldsNoValueOfTheEvidence()
    {
        _json = new JsonBuilderElementBuilder(_loggers).Build();
        _javaScript = new JavaScriptBuilderElementBuilder(_loggers)
            .SetMinify(true).Build();
        _pipeline = new PipelineBuilder(_loggers)
            .AddFlowElement(new AcceptingElement(
                "query.humanconfidence",
                "query.transaction",
                "query.challenge",
                "query.other"))
            .AddFlowElement(new SequenceElementBuilder(_loggers).Build())
            .AddFlowElement(_json)
            .AddFlowElement(_javaScript)
            .Build();
        var broken = new Mock<IJsonBuilderElementData>();
        broken.SetupGet(d => d.Json).Returns("{,");
        using var data = _pipeline.CreateFlowData();
        data.AddEvidence("query.humanconfidence", "a-sealed-result");
        data.AddEvidence("query.Transaction", "a-transaction");
        data.AddEvidence("query.challenge", "a-challenge");
        data.AddEvidence("query.other", "another-value");
        data.Process();

        var script = _javaScript.GetFallbackResponse(data, broken.Object)
            .JavaScript;

        var entry = _loggers.Entries.Single(e => e.StartsWith("Errors occurred"));
        StringAssert.Contains(entry, "another-value");
        StringAssert.Contains(script, "a-transaction");
        foreach (var text in _loggers.Entries)
        {
            Assert.DoesNotContain("a-sealed-result", text);
            Assert.DoesNotContain("a-transaction", text);
            Assert.DoesNotContain("a-challenge", text);
        }
    }

    /// <summary>
    /// The entry leaves out a value of the request that a parameter of
    /// another name holds too.
    /// </summary>
    [TestMethod]
    public void ScriptCannotBeMinified_ValueUnderAnotherName_Hidden()
    {
        _json = new JsonBuilderElementBuilder(_loggers).Build();
        _javaScript = new JavaScriptBuilderElementBuilder(_loggers)
            .SetMinify(true).Build();
        _pipeline = new PipelineBuilder(_loggers)
            .AddFlowElement(new DerivedCloudEngineBuilder(_loggers).Build())
            .AddFlowElement(new AcceptingElement(
                "query.transaction", "query.other"))
            .AddFlowElement(new SequenceElementBuilder(_loggers).Build())
            .AddFlowElement(_json)
            .AddFlowElement(_javaScript)
            .Build();
        var broken = new Mock<IJsonBuilderElementData>();
        broken.SetupGet(d => d.Json).Returns("{,");
        using var data = _pipeline.CreateFlowData();
        data.AddEvidence("query.transaction", "a-transaction");
        data.AddEvidence("query.other", "with a-transaction");
        data.Process();

        _javaScript.GetFallbackResponse(data, broken.Object);

        var entry = _loggers.Entries.Single(e => e.StartsWith("Errors occurred"));
        StringAssert.Contains(entry, "(hidden)");
        Assert.DoesNotContain("a-transaction", entry);
    }

    /// <summary>
    /// Gives the script parameters that are not JSON.
    /// </summary>
    private sealed class TextParametersElement : JavaScriptBuilderElement
    {
        public TextParametersElement(ILoggerFactory loggers)
            : base(
                loggers.CreateLogger<JavaScriptBuilderElement>(),
                (pipeline, _) => new JavaScriptBuilderElementData(
                    loggers.CreateLogger<JavaScriptBuilderElementData>(),
                    pipeline),
                "/json", null, false, true)
        {
        }

        protected override void ProcessInternal(IFlowData data) =>
            BuildJavaScript(data, GetOrAddToData(data), "{,", null, 1,
                false, false, "https", "localhost", "/json",
                "{ transaction: a-transaction");
    }

    /// <summary>
    /// Parameters that are not JSON are left out of the entry whole.
    /// </summary>
    [TestMethod]
    public void ScriptCannotBeMinified_ParametersNotJson()
    {
        _pipeline = new PipelineBuilder(_loggers)
            .AddFlowElement(new TextParametersElement(_loggers))
            .Build();
        using var data = _pipeline.CreateFlowData();

        data.Process();

        var entry = _loggers.Entries.Single(e => e.StartsWith("Errors occurred"));
        StringAssert.Contains(entry, "(not logged)");
        Assert.DoesNotContain("a-transaction", entry);
    }
}
