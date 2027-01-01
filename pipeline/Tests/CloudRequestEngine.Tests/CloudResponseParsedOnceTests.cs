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

using FiftyOne.Pipeline.CloudRequestEngine.Data;
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Moq.Protected;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FiftyOne.Pipeline.CloudRequestEngine.Tests;

/// <summary>
/// Checks that the cloud response is parsed once and the parsed form is
/// shared by every cloud engine, rather than each engine parsing the text.
/// </summary>
[TestClass]
public class CloudResponseParsedOnceTests
{
    private const string Response =
        "{\"first\":{\"ismobile\":true,\"count\":3}," +
        "\"second\":{\"name\":\"value\"}}";

    /// <summary>
    /// Reading the parsed response twice gives the same object, and a new
    /// response is parsed when it is next read.
    /// </summary>
    [TestMethod]
    public void ParsedResponse_ParsedOncePerResponse()
    {
        var data = new CloudRequestData(
            new Logger<AspectDataBase>(new LoggerFactory()),
            new Mock<IPipeline>().Object,
            new Mock<IAspectEngine>().Object);
        data.JsonResponse = Response;

        var first = data.ParsedResponse;
        var second = data.ParsedResponse;

        Assert.AreSame(first, second,
            "The same response was parsed again.");
        Assert.AreEqual(3, first["first"]["count"].Value<int>());

        data.JsonResponse = "{\"third\":{}}";
        var third = data.ParsedResponse;

        Assert.AreNotSame(first, third);
        Assert.IsTrue(third.ContainsKey("third"),
            "The new response was not the one read.");
    }

    /// <summary>
    /// Text in the response stays the text it is, also where it has the form
    /// of a date, and in a list.
    /// </summary>
    [TestMethod]
    public void ParsedResponse_TextStaysText()
    {
        const string text = "2026-11-30T09:00:00+00:00";
        var engine = new RecordingEngine("first");

        Run(
            "{\"first\":{\"name\":\"" + text + "\",\"names\":[\"" +
            text + "\"]}}",
            engine);

        Assert.AreEqual(text, engine.Values["name"]);
        CollectionAssert.AreEqual(
            new[] { text },
            (System.Collections.ICollection)engine.Values["names"]);
    }

    /// <summary>
    /// A property that the engine gives the type of a date is a date. It's
    /// a DateTimeOffset only as an aspect property value, as it always was.
    /// </summary>
    [TestMethod]
    [DataRow(typeof(DateTime))]
    [DataRow(typeof(DateTime?))]
    [DataRow(typeof(DateTimeOffset))]
    [DataRow(typeof(DateTimeOffset?))]
    [DataRow(typeof(AspectPropertyValue<DateTime>))]
    [DataRow(typeof(AspectPropertyValue<DateTimeOffset>))]
    public void PropertyWithTheTypeOfADateIsADate(Type type)
    {
        var engine = new DateEngine(type);

        Run("{\"first\":{\"ismobile\":\"2026-11-30T09:00:00Z\"}}", engine);

        var time = new DateTime(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);
        var value = engine.Typed["ismobile"];
        if (value is IAspectPropertyValue wrapped)
        {
            value = wrapped.Value;
        }
        Assert.AreEqual(
            value is DateTimeOffset ?
                new DateTimeOffset(time) : (object)time,
            value);
        Assert.AreEqual(
            type == typeof(AspectPropertyValue<DateTimeOffset>),
            value is DateTimeOffset);
        if (value is DateTime read)
        {
            Assert.AreEqual(DateTimeKind.Utc, read.Kind);
        }
        // The values the engine passed are its own, and stay as they were.
        Assert.AreEqual("2026-11-30T09:00:00Z", engine.Values["ismobile"]);
    }

    /// <summary>
    /// Text after the response's object is an error.
    /// </summary>
    [TestMethod]
    public void ParsedResponse_TextAfterTheObject_Throws()
    {
        var data = new CloudRequestData(
            new Logger<AspectDataBase>(new LoggerFactory()),
            new Mock<IPipeline>().Object,
            new Mock<IAspectEngine>().Object);
        data.JsonResponse = Response + "{}";

        Assert.ThrowsExactly<JsonReaderException>(() => data.ParsedResponse);
    }

    /// <summary>
    /// With no response there is nothing to parse.
    /// </summary>
    [TestMethod]
    public void ParsedResponse_NullWithNoResponse()
    {
        var data = new CloudRequestData(
            new Logger<AspectDataBase>(new LoggerFactory()),
            new Mock<IPipeline>().Object,
            new Mock<IAspectEngine>().Object);

        Assert.IsNull(data.ParsedResponse);
    }

    /// <summary>
    /// Two cloud engines in one pipeline are given the same parsed
    /// response, which is the one the request data holds.
    /// </summary>
    [TestMethod]
    public void EveryCloudEngineIsGivenTheSameParsedResponse()
    {
        var properties = new Dictionary<string, ProductMetaData>
        {
            { "first", new ProductMetaData() { Properties = Property("ismobile", "Boolean") } },
            { "second", new ProductMetaData() { Properties = Property("name", "String") } },
        };
        var requestEngine = new Mock<
            CloudAspectEngineBaseTests.TestRequestEngine>()
        { CallBase = true };
        requestEngine.Object.PublicProperties = properties;
        requestEngine.Protected()
            .Setup(
                "ProcessEngine",
                ItExpr.IsAny<IFlowData>(),
                ItExpr.IsAny<CloudRequestData>())
            .Callback((IFlowData data, CloudRequestData aspectData) =>
                aspectData.JsonResponse = Response);
        var first = new RecordingEngine("first");
        var second = new RecordingEngine("second");

        using var pipeline = new PipelineBuilder(new LoggerFactory())
            .AddFlowElement(requestEngine.Object)
            .AddFlowElement(first)
            .AddFlowElement(second)
            .Build();
        using var flowData = pipeline.CreateFlowData();
        flowData.Process();

        Assert.IsNotNull(first.Response, "The first engine was given nothing.");
        Assert.AreSame(first.Response, second.Response,
            "Each engine was given its own parse of the response.");
        Assert.AreSame(
            flowData.GetFromElement(requestEngine.Object).ParsedResponse,
            first.Response,
            "The engines were not given the response the request data holds.");
        Assert.AreEqual(true, first.Values["ismobile"]);
        Assert.AreEqual("value", second.Values["name"]);
    }

    /// <summary>
    /// A section read from the parsed response holds the same values as
    /// the section read from its text, as each engine used to read it,
    /// including whole numbers, lists, nested objects, and nulls.
    /// </summary>
    [TestMethod]
    public void ReadSection_SameValuesAsReadingTheText()
    {
        const string json =
            "{\"device\":{\"count\":7,\"ratio\":1.5,\"name\":\"x\"," +
            "\"list\":[\"a\",\"b\"],\"objects\":[{\"k\":1}]," +
            "\"missing\":null,\"missingnullreason\":\"No match\"}}";
        var converters = new JsonConverter[] { new CloudJsonConverter() };

        var fromText = JsonConvert.DeserializeObject<Dictionary<string, object>>(
            JsonConvert.DeserializeObject<Dictionary<string, object>>(json)
                ["device"].ToString(),
            new JsonSerializerSettings() { Converters = converters });
        var fromParsed = RecordingEngine.Read(
            new System.Collections.ObjectModel.ReadOnlyDictionary<string, JToken>(
                JObject.Parse(json)),
            "device",
            converters);

        CollectionAssert.AreEquivalent(
            new List<string>(fromText.Keys), new List<string>(fromParsed.Keys));
        foreach (var entry in fromText)
        {
            Assert.AreEqual(
                JsonConvert.SerializeObject(entry.Value),
                JsonConvert.SerializeObject(fromParsed[entry.Key]),
                $"The value of '{entry.Key}' differs.");
            Assert.AreEqual(
                entry.Value?.GetType(),
                fromParsed[entry.Key]?.GetType(),
                $"The type of '{entry.Key}' differs.");
        }
    }

    /// <summary>
    /// A section that is missing or null reads as null.
    /// </summary>
    [TestMethod]
    public void ReadSection_NullWhenMissingOrNull()
    {
        var response = new System.Collections.ObjectModel
            .ReadOnlyDictionary<string, JToken>(
                JObject.Parse("{\"device\":null}"));

        Assert.IsNull(RecordingEngine.Read(response, "device"));
        Assert.IsNull(RecordingEngine.Read(response, "ip"));
    }

    /// <summary>
    /// An engine derived from one that reads the parsed response, with its
    /// own version of the overload that takes the text, has that one called,
    /// and can call its base.
    /// </summary>
    [TestMethod]
    public void TextOverloadOfADerivedEngineIsCalledAndCanCallItsBase()
    {
        var engine = new TextOverParsedEngine();

        Run(Response, engine);

        Assert.AreEqual(Response, engine.Json,
            "The engine's own version was not called.");
        Assert.AreEqual(true, engine.Values["ismobile"],
            "The base did not read the response.");
    }

    /// <summary>
    /// An engine that reads the text is given it as it is, though it could
    /// not be parsed.
    /// </summary>
    [TestMethod]
    [DataRow("[1,2]")]
    [DataRow("not JSON")]
    public void TextIsNotParsedForAnEngineThatReadsTheText(string json)
    {
        var engine = new TextEngine();

        Run(json, engine);

        Assert.AreEqual(json, engine.Json);
    }

    /// <summary>
    /// A mock of an engine that overrides the text overload calls that
    /// override, and its base from there.
    /// </summary>
    [TestMethod]
    public void TextOverloadOfAMockedEngineIsCalled()
    {
        var engine = new Mock<TextOverParsedEngine>() { CallBase = true };

        Run(Response, engine.Object);

        Assert.AreEqual(Response, engine.Object.Json);
        Assert.AreEqual(true, engine.Object.Values["ismobile"]);
    }

    /// <summary>
    /// A text overload set up on a mock of an engine that reads the parsed
    /// response is called.
    /// </summary>
    [TestMethod]
    public void TextOverloadSetUpOnAMockIsCalled()
    {
        string json = null;
        var engine = new Mock<RecordingEngine>("first") { CallBase = true };
        engine.Protected()
            .Setup(
                "ProcessCloudEngine",
                ItExpr.IsAny<IFlowData>(),
                ItExpr.IsAny<CloudAspectEngineBaseTests.TestData>(),
                ItExpr.IsAny<string>())
            .Callback((
                IFlowData data,
                CloudAspectEngineBaseTests.TestData aspectData,
                string text) => json = text);

        Run(Response, engine.Object);

        Assert.AreEqual(Response, json);
        Assert.IsNull(engine.Object.Response);
    }

    /// <summary>
    /// A mock of an engine that reads the parsed response is given it.
    /// </summary>
    [TestMethod]
    public void ParsedOverloadOfAMockedEngineIsCalled()
    {
        var engine = new Mock<RecordingEngine>("first") { CallBase = true };

        Run(Response, engine.Object);

        Assert.AreEqual(true, engine.Object.Values["ismobile"]);
    }

    /// <summary>
    /// An engine that reads the parsed response is given it, though the
    /// engine it derives from reads the text.
    /// </summary>
    [TestMethod]
    public void ParsedOverloadOfADerivedEngineIsCalled()
    {
        var engine = new ParsedOverTextEngine();

        Run(Response, engine);

        Assert.IsNull(engine.Json, "The base's version was called.");
        Assert.IsTrue(engine.Response.ContainsKey("first"));
    }

    /// <summary>
    /// An engine that has neither overload gives the error that says so,
    /// also when it is mocked, which gives it both.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NeitherOverloadThrows(bool mocked)
    {
        var engine = mocked ?
            new Mock<BareEngine>() { CallBase = true }.Object :
            new BareEngine();

        var error = Assert.ThrowsExactly<AggregateException>(
            () => Run(Response, engine));

        Assert.IsInstanceOfType<NotImplementedException>(
            error.InnerExceptions[0]);
    }

    /// <summary>
    /// Runs the engine after a request engine that gives the text.
    /// </summary>
    private static void Run(string json, IFlowElement engine)
    {
        var requestEngine = new Mock<
            CloudAspectEngineBaseTests.TestRequestEngine>()
        { CallBase = true };
        requestEngine.Object.PublicProperties =
            new Dictionary<string, ProductMetaData>
            {
                { "first", new ProductMetaData() { Properties = Property("ismobile", "Boolean") } },
            };
        requestEngine.Protected()
            .Setup(
                "ProcessEngine",
                ItExpr.IsAny<IFlowData>(),
                ItExpr.IsAny<CloudRequestData>())
            .Callback((IFlowData data, CloudRequestData aspectData) =>
                aspectData.JsonResponse = json);
        using var pipeline = new PipelineBuilder(new LoggerFactory())
            .AddFlowElement(requestEngine.Object)
            .AddFlowElement(engine)
            .Build();
        using var flowData = pipeline.CreateFlowData();
        flowData.Process();
    }

    private static List<PropertyMetaData> Property(string name, string type) =>
        new List<PropertyMetaData>()
        {
            new PropertyMetaData() { Name = name, Type = type },
        };

    /// <summary>
    /// A cloud engine that records the response it is given and the
    /// values of its own section.
    /// </summary>
    public class RecordingEngine :
        CloudAspectEngineBase<CloudAspectEngineBaseTests.TestData>
    {
        private readonly string _key;

        public RecordingEngine(string key)
            : base(
                new Logger<RecordingEngine>(new LoggerFactory()),
                (pipeline, element) =>
                    new CloudAspectEngineBaseTests.TestData(
                        null, pipeline, element as IAspectEngine))
        {
            _key = key;
        }

        public IReadOnlyDictionary<string, JToken> Response { get; private set; }

        public Dictionary<string, object> Values { get; private set; }

        public override string ElementDataKey => _key;

        public override IEvidenceKeyFilter EvidenceKeyFilter =>
            new EvidenceKeyFilterWhitelist(new List<string>());

        public static Dictionary<string, object> Read(
            IReadOnlyDictionary<string, JToken> response,
            string name,
            params JsonConverter[] converters) =>
            ReadSection(response, name, converters);

        protected override void ProcessCloudEngine(
            IFlowData data,
            CloudAspectEngineBaseTests.TestData aspectData,
            IReadOnlyDictionary<string, JToken> response)
        {
            Response = response;
            Values = ReadSection(response, _key, new CloudJsonConverter());
        }
    }

    /// <summary>
    /// An engine that gives its property a type of its own choice.
    /// </summary>
    private sealed class DateEngine : RecordingEngine
    {
        private readonly Type _type;

        public DateEngine(Type type) : base("first") => _type = type;

        public Dictionary<string, object> Typed { get; private set; }

        protected override Type GetPropertyType(
            PropertyMetaData propertyMetaData,
            Type parentObjectType) => _type;

        protected override void ProcessCloudEngine(
            IFlowData data,
            CloudAspectEngineBaseTests.TestData aspectData,
            IReadOnlyDictionary<string, JToken> response)
        {
            base.ProcessCloudEngine(data, aspectData, response);
            Typed = CreateAPVDictionary(Values, Properties.ToList());
        }
    }

    /// <summary>
    /// An engine written for the text, derived from one that reads the
    /// parsed response.
    /// </summary>
    public class TextOverParsedEngine : RecordingEngine
    {
        public TextOverParsedEngine() : base("first") { }

        public string Json { get; private set; }

#pragma warning disable CS0618, CS0672 // Written for the obsolete overload.
        protected override void ProcessCloudEngine(
            IFlowData data,
            CloudAspectEngineBaseTests.TestData aspectData,
            string json)
        {
            Json = json;
            base.ProcessCloudEngine(data, aspectData, json);
        }
#pragma warning restore CS0618, CS0672
    }

    /// <summary>
    /// An engine written for the text.
    /// </summary>
    private class TextEngine :
        CloudAspectEngineBase<CloudAspectEngineBaseTests.TestData>
    {
        public TextEngine()
            : base(
                new Logger<TextEngine>(new LoggerFactory()),
                (pipeline, element) =>
                    new CloudAspectEngineBaseTests.TestData(
                        null, pipeline, element as IAspectEngine))
        {
        }

        public string Json { get; private set; }

        public override string ElementDataKey => "first";

        public override IEvidenceKeyFilter EvidenceKeyFilter =>
            new EvidenceKeyFilterWhitelist(new List<string>());

#pragma warning disable CS0672 // Written for the obsolete overload.
        protected override void ProcessCloudEngine(
            IFlowData data,
            CloudAspectEngineBaseTests.TestData aspectData,
            string json) => Json = json;
#pragma warning restore CS0672
    }

    /// <summary>
    /// An engine that reads the parsed response, derived from one written
    /// for the text.
    /// </summary>
    private sealed class ParsedOverTextEngine : TextEngine
    {
        public IReadOnlyDictionary<string, JToken> Response { get; private set; }

        protected override void ProcessCloudEngine(
            IFlowData data,
            CloudAspectEngineBaseTests.TestData aspectData,
            IReadOnlyDictionary<string, JToken> response) =>
            Response = response;
    }

    /// <summary>
    /// An engine with neither overload.
    /// </summary>
    public class BareEngine :
        CloudAspectEngineBase<CloudAspectEngineBaseTests.TestData>
    {
        public BareEngine()
            : base(
                new Logger<BareEngine>(new LoggerFactory()),
                (pipeline, element) =>
                    new CloudAspectEngineBaseTests.TestData(
                        null, pipeline, element as IAspectEngine))
        {
        }

        public override string ElementDataKey => "first";

        public override IEvidenceKeyFilter EvidenceKeyFilter =>
            new EvidenceKeyFilterWhitelist(new List<string>());
    }
}
