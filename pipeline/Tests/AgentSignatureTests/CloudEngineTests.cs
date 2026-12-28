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

using FiftyOne.Pipeline.AgentSignature.Data;
using FiftyOne.Pipeline.AgentSignature.FlowElement;
using FiftyOne.Pipeline.CloudRequestEngine.Data;
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FiftyOne.Pipeline.AgentSignature.Tests;

/// <summary>
/// Checks that the agent signature properties in a cloud response are read
/// into <see cref="IAgentSignatureData"/>, typed as the on-premise element
/// gives them, with the reason the service gives for a property with no
/// value.
/// </summary>
[TestClass]
public class CloudEngineTests
{
    private const string NoAgentReason =
        "The signature named no agent, so there was nowhere to fetch a key from";

    private const string Response =
        "{\"agent-signature\":{" +
        "\"agentsignature\":\"Unverified\"," +
        "\"agentsignaturereason\":\"NoAgent\"," +
        "\"agentsignatureagent\":null," +
        "\"agentsignatureagentnullreason\":\"" + NoAgentReason + "\"," +
        "\"agentsignaturekeyid\":\"poqkLGiymh_W0uP6PZFw-dvez3QJT5SolqXBCW38r0U\"," +
        "\"agentsignaturealgorithm\":\"ed25519\"," +
        "\"agentsignaturecreated\":\"2026-11-30T09:00:00+00:00\"," +
        "\"agentsignatureexpires\":\"2026-11-30T10:30:00+01:00\"" +
        "}}";

    /// <summary>
    /// The engine's data is found by its element data key and by type, and
    /// each property reads as the service gave it.
    /// </summary>
    [TestMethod]
    public void CloudResponse_ReadAsAgentSignatureData()
    {
        using var pipeline = NewPipeline(Response);
        using var flowData = pipeline.CreateFlowData();
        flowData.Process();

        Assert.IsNotNull(
            flowData.Get(Constants.DEFAULT_ELEMENT_DATA_KEY),
            "The data should be found by its element data key.");
        var data = flowData.Get<IAgentSignatureData>();

        Assert.AreEqual("Unverified", data.AgentSignature.Value);
        Assert.AreEqual("NoAgent", data.AgentSignatureReason.Value);
        Assert.AreEqual("ed25519", data.AgentSignatureAlgorithm.Value);
        Assert.AreEqual(
            "poqkLGiymh_W0uP6PZFw-dvez3QJT5SolqXBCW38r0U",
            data.AgentSignatureKeyId.Value);
        Assert.AreEqual(
            new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.Zero),
            data.AgentSignatureCreated.Value);
        Assert.AreEqual(
            new DateTimeOffset(2026, 11, 30, 9, 30, 0, TimeSpan.Zero),
            data.AgentSignatureExpires.Value,
            "The time should be the instant the service gave, whatever " +
            "its offset.");
        Assert.AreEqual(
            TimeSpan.FromHours(1),
            data.AgentSignatureExpires.Value.Offset,
            "The time should keep the offset the service gave.");
        Assert.IsFalse(data.AgentSignatureAgent.HasValue);
        Assert.AreEqual(NoAgentReason, data.AgentSignatureAgent.NoValueMessage);
    }

    /// <summary>
    /// A response with no agent signature part leaves the data without
    /// values and does not stop the pipeline.
    /// </summary>
    [TestMethod]
    public void CloudResponse_WithoutThePart_NoValues()
    {
        using var pipeline = NewPipeline("{\"device\":{\"ismobile\":true}}");
        using var flowData = pipeline.CreateFlowData();
        flowData.Process();

        var data = (AgentSignatureCloudData)flowData.Get<IAgentSignatureData>();

        Assert.IsFalse(data.AsDictionary().ContainsKey(Constants.PROPERTY_STATUS));
        Assert.IsTrue(
            flowData.Errors == null || flowData.Errors.Count == 0,
            "The pipeline should record no error.");
    }

    /// <summary>
    /// Text in the response stays the text it is, whatever it looks like.
    /// </summary>
    [TestMethod]
    public void CloudResponse_TextStaysText()
    {
        const string text = "2026-11-30T09:00:00+00:00";
        using var pipeline = NewPipeline(
            "{\"agent-signature\":{" +
            "\"agentsignaturekeyid\":\"" + text + "\"}}");
        using var flowData = pipeline.CreateFlowData();
        flowData.Process();

        Assert.AreEqual(
            text,
            flowData.Get<IAgentSignatureData>().AgentSignatureKeyId.Value);
    }

    /// <summary>
    /// A time that is not one has no value and a reason, and a null keeps
    /// the reason the service gives. A time with no offset is UTC.
    /// </summary>
    [TestMethod]
    [DataRow("\"soon\"", AgentSignatureCloudEngine.TimeNotReadReason)]
    [DataRow("1795000000", AgentSignatureCloudEngine.TimeNotReadReason)]
    [DataRow("true", AgentSignatureCloudEngine.TimeNotReadReason)]
    [DataRow("null,\"agentsignaturecreatednullreason\":\"No time\"", "No time")]
    [DataRow("\"2026-11-30T09:00:00\"", null)]
    public void CloudResponse_Time(string created, string reason)
    {
        using var pipeline = NewPipeline(
            "{\"agent-signature\":{\"agentsignaturecreated\":" + created + "}}");
        using var flowData = pipeline.CreateFlowData();
        flowData.Process();

        var time = flowData.Get<IAgentSignatureData>().AgentSignatureCreated;
        Assert.AreEqual(reason == null, time.HasValue);
        if (reason == null)
        {
            Assert.AreEqual(
                new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.Zero),
                time.Value);
        }
        else
        {
            Assert.AreEqual(reason, time.NoValueMessage);
        }
    }

    /// <summary>
    /// The engine has no cache of its own, so a cache set on the builder is
    /// ignored and the builder says so.
    /// </summary>
    [TestMethod]
    public void Builder_CacheIgnored_Warns()
    {
        var warnings = new Warnings();
        using var engine = new AgentSignatureCloudEngineBuilder(warnings)
            .SetCacheSize(10)
            .Build();

        Assert.IsNotEmpty(warnings.Messages);
    }

    /// <summary>
    /// The engine reads only the cloud response, so it accepts no evidence.
    /// </summary>
    [TestMethod]
    public void Engine_AcceptsNoEvidence()
    {
        var engine = new AgentSignatureCloudEngineBuilder(
            NullLoggerFactory.Instance).Build();

        Assert.IsFalse(engine.EvidenceKeyFilter.Include("header.signature"));
        Assert.AreEqual(
            Constants.DEFAULT_ELEMENT_DATA_KEY,
            engine.ElementDataKey);
        engine.Dispose();
    }

    private static IPipeline NewPipeline(string response)
    {
        var properties = new Dictionary<string, ProductMetaData>
        {
            {
                Constants.DEFAULT_ELEMENT_DATA_KEY,
                new ProductMetaData()
                {
                    DataTier = "CloudV4Complete",
                    Properties = AgentSignatureCloudData.PropertyTypes
                        .Select(p => new PropertyMetaData()
                        {
                            Name = p.Key,
                            Type = p.Value.GetGenericArguments()[0].Name,
                            Category = "Agent signature",
                        })
                        .ToList(),
                }
            },
        };
        return new PipelineBuilder(new LoggerFactory())
            .AddFlowElement(new FakeRequestEngine(response, properties))
            .AddFlowElement(new AgentSignatureCloudEngineBuilder(
                new LoggerFactory()).Build())
            .Build();
    }

    /// <summary>
    /// Keeps the warnings logged to it.
    /// </summary>
    private sealed class Warnings : ILoggerFactory, ILogger
    {
        public List<string> Messages { get; } = new List<string>();

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable BeginScope<TState>(TState state) => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception exception,
            Func<TState, Exception, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Messages.Add(formatter(state, exception));
            }
        }

        public void Dispose()
        {
        }
    }

    /// <summary>
    /// Stands for the cloud request engine, giving a fixed response and the
    /// properties the service lists.
    /// </summary>
    private sealed class FakeRequestEngine :
        AspectEngineBase<CloudRequestData, IAspectPropertyMetaData>,
        ICloudRequestEngine
    {
        private readonly string _response;

        public FakeRequestEngine(
            string response,
            IReadOnlyDictionary<string, ProductMetaData> properties)
            : base(
                NullLogger<AspectEngineBase<CloudRequestData,
                    IAspectPropertyMetaData>>.Instance,
                (pipeline, engine) => new CloudRequestData(
                    NullLogger<AspectDataBase>.Instance,
                    pipeline,
                    (IAspectEngine)engine))
        {
            _response = response;
            PublicProperties = properties;
        }

        public IReadOnlyDictionary<string, ProductMetaData> PublicProperties { get; }

        public override string DataSourceTier => "";

        public override string ElementDataKey => "cloud-response";

        public override IEvidenceKeyFilter EvidenceKeyFilter =>
            new EvidenceKeyFilterWhitelist(new List<string>());

        public override IList<IAspectPropertyMetaData> Properties =>
            new List<IAspectPropertyMetaData>();

        protected override void ProcessEngine(
            IFlowData data,
            CloudRequestData aspectData)
        {
            aspectData.ProcessStarted = true;
            aspectData.JsonResponse = _response;
        }

        protected override void UnmanagedResourcesCleanup()
        {
        }
    }
}
