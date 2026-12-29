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

using FiftyOne.DeviceDetection.Cloud.Data;
using FiftyOne.DeviceDetection.Cloud.FlowElements;
using FiftyOne.Pipeline.AgentSignature.Data;
using FiftyOne.Pipeline.AgentSignature.FlowElement;
using FiftyOne.Pipeline.CloudRequestEngine;
using FiftyOne.Pipeline.CloudRequestEngine.Data;
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.Services;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;

namespace FiftyOne.DeviceDetection.Cloud.Tests;

/// <summary>
/// After the cloud device detection engine, the agent signature element sets
/// IsCrawler for a signed request only where the Resource Key includes it.
/// </summary>
[TestClass]
public class AgentSignatureIsCrawlerTests
{
    private static readonly ILoggerFactory Loggers = new LoggerFactory();

    /// <summary>
    /// With a Resource Key that includes IsCrawler, it is set, whatever the
    /// response has for the engine, and where the request failed.
    /// </summary>
    /// <param name="json">The response, or null where it failed.</param>
    [TestMethod]
    [DataRow("{ \"device\": { \"iscrawler\": false } }")]
    [DataRow("{ \"device\": { } }")]
    [DataRow("{ \"other\": { } }")]
    [DataRow(null)]
    public void InTheResourceKey_IsSet(string json)
    {
        using var requests = new StubRequestEngine(json, "IsCrawler");
        using var pipeline = BuildPipeline(requests);
        // The engine reports the failed request itself.
        using var data = Process(pipeline, json == null ? 1 : 0);

        Assert.IsTrue(data.Get<DeviceDataCloud>().IsCrawler.Value);
    }

    /// <summary>
    /// The engine has its properties once the pipeline is built, so the
    /// first request already gets IsCrawler, and reads no list for it.
    /// </summary>
    [TestMethod]
    public void PropertiesAreLoadedAsThePipelineIsBuilt()
    {
        using var requests = new StubRequestEngine(
            "{ \"device\": { } }", "IsCrawler");
        using var pipeline = BuildPipeline(requests);

        Assert.IsTrue(pipeline.GetElement<DeviceDetectionCloudEngine>()
            .HasLoadedProperties);
        requests.Reads = 0;
        using var data = Process(pipeline);
        Assert.IsTrue(data.Get<DeviceDataCloud>().IsCrawler.Value);
        Assert.AreEqual(0, requests.Reads);
    }

    /// <summary>
    /// With a Resource Key that has no IsCrawler, the engine's data is as
    /// the engine wrote it, and a read gives the reason.
    /// </summary>
    [TestMethod]
    public void NotInTheResourceKey_IsNotSet()
    {
        using var requests = new StubRequestEngine(
            "{ \"device\": { \"ismobile\": true } }", "IsMobile");
        using var pipeline = BuildPipeline(requests);
        using var data = Process(pipeline);

        var device = data.Get<DeviceDataCloud>();
        Assert.IsTrue(device.IsMobile.Value);
        Assert.AreEqual(
            MissingPropertyReason.PropertyNotAccessibleWithResourceKey,
            Assert.ThrowsExactly<PropertyMissingException>(
                () => device.IsCrawler).Reason);
    }

    /// <summary>
    /// While the Resource Key's properties cannot be read, a read gives the
    /// value in the response, or the reason where it has none, and the
    /// agent signature element adds no request for the properties. Once the
    /// engine has read them, IsCrawler is set.
    /// </summary>
    /// <param name="json">The response.</param>
    /// <param name="inResponse">Whether it has a value.</param>
    [TestMethod]
    [DataRow("{ \"device\": { \"iscrawler\": false } }", true)]
    [DataRow("{ \"device\": { } }", false)]
    public void PropertiesNotLoaded_IsNotSetNorAskedFor(
        string json,
        bool inResponse)
    {
        using var requests = new StubRequestEngine(json, "IsCrawler")
            { Fails = true };
        using var without = BuildPipeline(requests, false);
        requests.Reads = 0;
        Process(without).Dispose();
        var expected = requests.Reads;

        using var others = new StubRequestEngine(json, "IsCrawler")
            { Fails = true };
        using var pipeline = BuildPipeline(others);
        Assert.IsFalse(pipeline.GetElement<DeviceDetectionCloudEngine>()
            .HasLoadedProperties);
        others.Reads = 0;
        using (var data = Process(pipeline))
        {
            Assert.AreEqual(expected, others.Reads);
            var device = data.Get<DeviceDataCloud>();
            if (inResponse)
            {
                var value = device["iscrawler"];
                Assert.IsFalse((bool)(value is IAspectPropertyValue wrapped
                    ? wrapped.Value : value));
            }
            else
            {
                Assert.AreEqual(
                    MissingPropertyReason.CloudRequestFailed,
                    Assert.ThrowsExactly<PropertyMissingException>(
                        () => device.IsCrawler).Reason);
            }
        }

        others.Fails = false;
        using var later = Process(pipeline);
        Assert.IsTrue(later.Get<DeviceDataCloud>().IsCrawler.Value);
    }

    /// <summary>
    /// Runs a request with a Web Bot Auth signature that names no key, so
    /// it is answered with no fetch.
    /// </summary>
    private static IFlowData Process(IPipeline pipeline, int errors = 0)
    {
        var data = pipeline.CreateFlowData();
        data.AddEvidence("header.host", "example.com");
        data.AddEvidence("header.signature", "sig1=:AAAA:");
        data.AddEvidence("header.signature-input",
            "sig1=(\"@authority\");tag=\"web-bot-auth\"");
        data.Process();
        Assert.HasCount(errors, data.Errors ?? new List<IFlowError>());
        if (pipeline.GetElement<AgentSignatureElement>() != null)
        {
            Assert.AreEqual(
                "Invalid", data.Get<IAgentSignatureData>().AgentSignature.Value);
        }
        return data;
    }

    private static IPipeline BuildPipeline(
        StubRequestEngine requests,
        bool withElement = true)
    {
        var builder = new PipelineBuilder(Loggers)
            .AddFlowElement(requests)
            .AddFlowElement(
                new DeviceDetectionCloudEngineBuilder(Loggers).Build());
        if (withElement)
        {
            builder.AddFlowElement(
                new AgentSignatureElementBuilder(Loggers).Build());
        }
        return builder.Build();
    }

    /// <summary>
    /// A cloud request engine with a fixed response and one property for the
    /// engine, so the engine under test runs without the cloud service.
    /// </summary>
    private class StubRequestEngine
        : AspectEngineBase<CloudRequestData, IAspectPropertyMetaData>,
            ICloudRequestEngine
    {
        private readonly string _json;

        private readonly IReadOnlyDictionary<string, ProductMetaData> _products;

        public bool Fails { get; set; }

        public int Reads { get; set; }

        public StubRequestEngine(string json, string property)
            : base(Loggers.CreateLogger<StubRequestEngine>(), CreateData)
        {
            _json = json;
            _products = new Dictionary<string, ProductMetaData>
            {
                {
                    "device",
                    new ProductMetaData
                    {
                        Properties = new List<PropertyMetaData>
                        {
                            new PropertyMetaData
                            {
                                Name = property,
                                Type = "Boolean",
                            },
                        },
                    }
                },
            };
        }

        private static CloudRequestData CreateData(
            IPipeline pipeline,
            FlowElementBase<CloudRequestData, IAspectPropertyMetaData> element) =>
            new CloudRequestData(null, pipeline, element as IAspectEngine);

        public IReadOnlyDictionary<string, ProductMetaData> PublicProperties
        {
            get
            {
                Reads++;
                return Fails
                    ? throw new CloudRequestException(
                        "The property list cannot be read.")
                    : _products;
            }
        }

        public override string DataSourceTier => "";
        public override string ElementDataKey => "cloud";
        public override IEvidenceKeyFilter EvidenceKeyFilter =>
            new EvidenceKeyFilterWhitelist(new List<string>());
        public override IList<IAspectPropertyMetaData> Properties =>
            new List<IAspectPropertyMetaData>();

        protected override void ProcessEngine(
            IFlowData data, CloudRequestData aspectData)
        {
            aspectData.ProcessStarted = true;
            aspectData.JsonResponse = _json;
        }

        protected override void UnmanagedResourcesCleanup() { }
    }
}
