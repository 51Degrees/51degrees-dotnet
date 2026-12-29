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

using FiftyOne.IpIntelligence.Cloud.Data;
using FiftyOne.IpIntelligence.Cloud.FlowElements;
using FiftyOne.Pipeline.CloudRequestEngine.Data;
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FiftyOne.IpIntelligence.CloudTests;

/// <summary>
/// Text in the response is given as text, and as a date where an engine
/// derived from the IP Intelligence cloud engine gives a property the type of
/// one.
/// </summary>
[TestClass]
public class DatePropertyTests
{
    private const string Text = "2026-11-30T09:00:00Z";

    private static readonly DateTime Date =
        new DateTime(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);

    private const string Weighted =
        "[{\"rawweighting\":65535,\"value\":\"" + Text + "\"}]";

    [TestMethod]
    public void TextStaysText()
    {
        Assert.AreEqual(Text, Read<string>("\"" + Text + "\""));
    }

    [TestMethod]
    public void DatePropertyIsADate()
    {
        Assert.AreEqual(Date, Read<DateTime>("\"" + Text + "\""));
    }

    [TestMethod]
    public void WeightedTextStaysText()
    {
        var values = Read<IReadOnlyList<IWeightedValue<string>>>(Weighted);

        Assert.AreEqual(Text, values.Single().Value);
    }

    [TestMethod]
    public void WeightedDatePropertyIsADate()
    {
        var values = Read<IReadOnlyList<IWeightedValue<DateTime>>>(Weighted);

        Assert.AreEqual(Date, values.Single().Value);
        Assert.AreEqual((ushort)65535, values.Single().RawWeighting);
    }

    /// <summary>
    /// A type that is not an aspect property value gets a DateTime.
    /// </summary>
    [TestMethod]
    [DataRow(typeof(IReadOnlyList<IWeightedValue<DateTime>>))]
    [DataRow(typeof(IReadOnlyList<IWeightedValue<DateTimeOffset>>))]
    public void PlainWeightedDateIsADateTime(Type type)
    {
        var values = (List<object>)Read(Weighted, type);

        Assert.AreEqual(
            Date, ((Dictionary<string, object>)values.Single())["value"]);
    }

    [TestMethod]
    public void PropertyWithoutATypeStaysText()
    {
        Assert.AreEqual(Text, Read("\"" + Text + "\"", null));
    }

    private static T Read<T>(string json) => ((IAspectPropertyValue<T>)
        Read(json, typeof(AspectPropertyValue<T>))).Value;

    /// <summary>
    /// The value of the property 'Seen' where the engine gives it the type
    /// and the response has the JSON for it.
    /// </summary>
    private static object Read(string json, Type type)
    {
        using var pipeline = new PipelineBuilder(new LoggerFactory())
            .AddFlowElement(new StubRequestEngine(
                "{\"ip\":{\"seen\":" + json + "}}"))
            .AddFlowElement(new SeenEngine(type))
            .Build();
        using var data = pipeline.CreateFlowData();
        data.Process();
        return data.Get<IIpIntelligenceData>().AsDictionary()["seen"];
    }

    /// <summary>
    /// The IP Intelligence cloud engine with a type of its own for the
    /// property 'Seen'.
    /// </summary>
    private sealed class SeenEngine : IpiCloudEngine
    {
        private readonly Type _type;

        public SeenEngine(Type type)
            : base(
                new LoggerFactory().CreateLogger<IpiCloudEngine>(),
                (pipeline, engine) => new IpDataCloud(
                    null, pipeline, engine as IAspectEngine, null))
        {
            _type = type;
        }

        protected override Type GetPropertyType(
            PropertyMetaData propertyMetaData,
            Type parentObjectType) => _type;
    }

    /// <summary>
    /// A cloud request engine with a fixed response, and the property 'Seen'
    /// in its product list.
    /// </summary>
    private sealed class StubRequestEngine :
        AspectEngineBase<CloudRequestData, IAspectPropertyMetaData>,
        ICloudRequestEngine
    {
        private readonly string _json;

        public StubRequestEngine(string json)
            : base(
                new LoggerFactory().CreateLogger<StubRequestEngine>(),
                (pipeline, engine) => new CloudRequestData(
                    null, pipeline, engine as IAspectEngine))
        {
            _json = json;
        }

        public IReadOnlyDictionary<string, ProductMetaData> PublicProperties
        { get; } = new Dictionary<string, ProductMetaData>
        {
            {
                "ip",
                new ProductMetaData
                {
                    Properties = new List<PropertyMetaData>
                    {
                        new PropertyMetaData { Name = "Seen", Type = "String" },
                    },
                }
            },
        };

        public override string DataSourceTier => "";

        public override string ElementDataKey => "cloud";

        public override IEvidenceKeyFilter EvidenceKeyFilter =>
            new EvidenceKeyFilterWhitelist(new List<string>());

        public override IList<IAspectPropertyMetaData> Properties =>
            new List<IAspectPropertyMetaData>();

        protected override void ProcessEngine(
            IFlowData data,
            CloudRequestData aspectData) => aspectData.JsonResponse = _json;

        protected override void UnmanagedResourcesCleanup()
        {
        }
    }
}
