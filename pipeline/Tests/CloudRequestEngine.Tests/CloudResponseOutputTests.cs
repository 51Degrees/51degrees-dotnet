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
using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using FiftyOne.Pipeline.Engines.FlowElements;
using FiftyOne.Pipeline.JsonBuilder.FlowElement;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.CloudRequestEngine.Tests;

/// <summary>
/// The values of a cloud response are given, and written by the JSON builder,
/// character for character as they have always been.
/// </summary>
[TestClass]
public class CloudResponseOutputTests
{
    private const string Object =
        "{\"Upper\":\"A\",\"lower\":1.50,\"Exp\":1e2,\"Big\":3000000000," +
        "\"Deep\":{\"In\":[1,{\"Q\":\"\u00e9\"}]},\"E\":{},\"F\":[],\"N\":null}";

    /// <summary>
    /// A value a pass-through engine has no other type for is text. A number
    /// is in the current culture, and a list or an object is JSON.
    /// </summary>
    [TestMethod]
    [DataRow("\"a <b> '\\u00e9' \\ud83d\\ude00\"", "a <b> '\u00e9' \ud83d\ude00", "en-US")]
    [DataRow("\"half \\ud83d\"", "half \ufffd", "en-US")]
    [DataRow("\"\\\\ud83d\"", "\\ud83d", "en-US")]
    [DataRow("\"2026-11-30T09:00:00Z\"", "2026-11-30T09:00:00Z", "en-US")]
    [DataRow("5", "5", "en-US")]
    [DataRow("123456789012345678901234567890", "123456789012345678901234567890", "en-US")]
    [DataRow("1.50", "1.5", "en-US")]
    [DataRow("1.50", "1,5", "de-DE")]
    [DataRow("1e2", "100", "en-US")]
    [DataRow("2.0", "2", "en-US")]
    [DataRow("true", "True", "en-US")]
    [DataRow("[]", "[]", "en-US")]
    [DataRow("[\"A\\u2028\\\"\",1,2.50,2.0,true]",
        "[\n  \"A\\u2028\\\"\",\n  1,\n  2.5,\n  2.0,\n  true\n]", "de-DE")]
    [DataRow(Object,
        "{\n  \"Upper\": \"A\",\n  \"lower\": 1.5,\n  \"Exp\": 100.0,\n" +
        "  \"Big\": 3000000000,\n  \"Deep\": {\n    \"In\": [\n      1,\n" +
        "      {\n        \"Q\": \"\u00e9\"\n      }\n    ]\n  },\n" +
        "  \"E\": {},\n  \"F\": [],\n  \"N\": null\n}", "en-US")]
    public void PassThrough_TextUnchanged(
        string value, string expected, string culture)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(culture);
        try
        {
            var engine = new CloudPassThroughEngineBuilder(
                NullLoggerFactory.Instance, "thing").Build();
            using var pipeline = Build(value, engine);
            using var data = Process(pipeline);

            Assert.AreEqual(
                expected.Replace("\n", Environment.NewLine),
                data.GetFromElement(engine).AsDictionary()["a"]);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    /// <summary>
    /// The JSON builder writes an object in the response with the names and
    /// items it was sent with, where it writes the names of a list's objects
    /// in lower case.
    /// </summary>
    [TestMethod]
    [DataRow(Object, @"{
      ""Upper"": ""A"",
      ""lower"": 1.5,
      ""Exp"": 100.0,
      ""Big"": 3000000000,
      ""Deep"": {
        ""In"": [
          1,
          {
            ""Q"": """ + "\u00e9" + @"""
          }
        ]
      },
      ""E"": {},
      ""F"": [],
      ""N"": null
    }")]
    [DataRow("[{\"Name\":\"X\",\"Value\":1.0}]", @"[
      {
        ""name"": ""X"",
        ""value"": 1.0
      }
    ]")]
    [DataRow("\"half \\ud83d\"", "\"half \ufffd\"")]
    public void JsonBuilder_ResponseValuesUnchanged(
        string value, string expected)
    {
        var builder = new JsonBuilderElementBuilder(
            NullLoggerFactory.Instance).Build();
        using var pipeline = Build(value, new UntypedEngine(), builder);
        using var data = Process(pipeline);

        StringAssert.Contains(
            data.GetFromElement(builder).Json.Replace("\r\n", "\n"),
            ("\"thing\": {\n    \"a\": " + expected + "\n  }")
                .Replace("\r\n", "\n"));
    }

    /// <summary>
    /// Whether a response can be cached is decided in the same way where a
    /// value in it has half of a character.
    /// </summary>
    [TestMethod]
    [DataRow("{\"device\":{\"a\":\"\\ud83d\"},\"fodid\":{}}", true)]
    [DataRow("{\"derived\":{\"humanconfidence\":\"\\ud83d\"}}", true)]
    [DataRow("{\"browserderived\":{\"\\ud83d\":\"\"}}", false)]
    public void Cache_HalfOfACharacter_Decided(string json, bool expected) =>
        Assert.AreEqual(
            expected, FlowElements.CloudRequestEngine.MadeForOneVisitor(json));

    private static IFlowData Process(IPipeline pipeline)
    {
        var data = pipeline.CreateFlowData();
        data.AddEvidence("query.User-Agent", "x");
        data.Process();
        return data;
    }

    private static IPipeline Build(
        string value, params IFlowElement[] elements)
    {
        var builder = new PipelineBuilder(NullLoggerFactory.Instance)
            .AddFlowElement(new SequenceElementBuilder(
                NullLoggerFactory.Instance).Build())
            .AddFlowElement(new CloudRequestEngineBuilder(
                NullLoggerFactory.Instance,
                new HttpClient(new CannedHandler(
                    "{\"thing\":{\"a\":" + value + "}}")))
                .SetResourceKey("resource_key")
                .Build());
        foreach (var element in elements)
        {
            builder.AddFlowElement(element);
        }
        return builder.Build();
    }

    /// <summary>
    /// Gives the values of its section with no type of their own.
    /// </summary>
    private sealed class UntypedEngine : CloudAspectEngineBase<UntypedData>
    {
        public UntypedEngine() : base(
            NullLogger<AspectEngineBase<
                UntypedData, IAspectPropertyMetaData>>.Instance,
            (pipeline, _) => new UntypedData(pipeline))
        {
        }

        public override string ElementDataKey => "thing";

        public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
            new EvidenceKeyFilterWhitelist(new List<string>());

        protected override void ProcessCloudEngine(
            IFlowData data,
            UntypedData aspectData,
            IReadOnlyDictionary<string, JsonElement> response)
        {
            aspectData.PopulateFrom(CreateAPVDictionary(
                ReadSection(response, ElementDataKey),
                new List<IElementPropertyMetaData>()));
        }
    }

    private sealed class UntypedData : AspectDataBase
    {
        public UntypedData(IPipeline pipeline) : base(
            NullLogger<AspectDataBase>.Instance, pipeline, null)
        {
        }
    }

    private sealed class CannedHandler : HttpMessageHandler
    {
        private readonly string _answer;

        public CannedHandler(string answer)
        {
            _answer = answer;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri.AbsolutePath.ToLowerInvariant();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    path.EndsWith("evidencekeys") ? "[\"query.User-Agent\"]" :
                    path.EndsWith("accessibleproperties") ?
                        "{\"Products\":{\"thing\":{\"DataTier\":\"tier\"," +
                        "\"Properties\":[{\"Name\":\"Other\"," +
                        "\"Type\":\"String\",\"Category\":\"Thing\"}]}}}" :
                    _answer),
            });
        }
    }
}
