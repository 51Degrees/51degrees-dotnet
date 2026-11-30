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
    /// including whole numbers, lists, nested objects, nulls and times.
    /// </summary>
    [TestMethod]
    public void ReadSection_SameValuesAsReadingTheText()
    {
        const string json =
            "{\"device\":{\"count\":7,\"ratio\":1.5,\"name\":\"x\"," +
            "\"list\":[\"a\",\"b\"],\"objects\":[{\"k\":1}]," +
            "\"missing\":null,\"missingnullreason\":\"No match\"," +
            "\"when\":\"2026-11-30T09:00:00Z\"}}";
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

    private static List<PropertyMetaData> Property(string name, string type) =>
        new List<PropertyMetaData>()
        {
            new PropertyMetaData() { Name = name, Type = type },
        };

    /// <summary>
    /// A cloud engine that records the response it is given and the
    /// values of its own section.
    /// </summary>
    private sealed class RecordingEngine :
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
            Values = ReadSection(response, _key);
        }
    }
}
