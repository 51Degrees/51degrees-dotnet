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

using FiftyOne.Common.TestHelpers;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.DerivedProperty.FlowElements;
using FiftyOne.Pipeline.Engines.Data;
using Microsoft.Extensions.Logging;
using System.Collections.Generic;

namespace FiftyOne.Pipeline.DerivedProperty.Tests;

/// <summary>
/// A request with a sealed Human Confidence result, being a
/// query.humanconfidence that is neither empty nor only white space, gives HumanConfidence Medium and
/// HumanConfidenceSource no value from an element that writes
/// HumanConfidence, and never the High or Low its script works out.
/// Every other request is unchanged.
/// </summary>
[TestClass]
public class SealedHumanConfidenceTests
{
    private const string Sealed = "sealed-result-0123456789";

    /// <summary>
    /// A script that creates HumanConfidence, giving High or Low from one
    /// source property.
    /// </summary>
    private const string HumanConfidenceScript =
        "Format: 1\n" +
        "Name: HumanConfidence\n" +
        "Version: 1.0.0\n" +
        "Output:\n" +
        "  Name: HumanConfidence\n" +
        "  Description: How far the signature supports a person.\n" +
        "  ValueType: string\n" +
        "  IsList: false\n" +
        "Rules:\n" +
        "  - When: { Property: signature.Verified, Eq: true }\n" +
        "    Then: High\n" +
        "  - Else: Low\n";

    /// <summary>
    /// A script that creates a property other than HumanConfidence.
    /// </summary>
    private const string OtherScript =
        "Format: 1\n" +
        "Name: Verified\n" +
        "Version: 1.0.0\n" +
        "Output:\n" +
        "  Name: IsVerified\n" +
        "  Description: Whether the signature is verified.\n" +
        "  ValueType: bool\n" +
        "  IsList: false\n" +
        "Rules:\n" +
        "  - When: { Property: signature.Verified, Eq: true }\n" +
        "    Then: true\n" +
        "  - Else: false\n";

    private TestLoggerFactory _loggerFactory;
    private readonly List<IPipeline> _pipelines = new List<IPipeline>();

    [TestInitialize]
    public void Initialize()
    {
        _loggerFactory = new TestLoggerFactory();
    }

    [TestCleanup]
    public void Cleanup()
    {
        foreach (var pipeline in _pipelines)
        {
            pipeline.Dispose();
        }
    }

    /// <summary>
    /// A sealed result gives HumanConfidence Medium, whether the script
    /// would give High or Low, and HumanConfidenceSource no value with the
    /// message that says why, and the evidence key's letter case does not
    /// matter. The element never gives a source of its own.
    /// </summary>
    [TestMethod]
    [DataRow(true, "query.humanconfidence")]
    [DataRow(false, "query.humanconfidence")]
    [DataRow(true, "query.HumanConfidence")]
    public void SealedResult_GivesMediumAndNoSource(bool verified, string key)
    {
        using var data = Process(
            "HumanConfidence", HumanConfidenceScript, verified, (key, Sealed));

        Assert.AreEqual("Medium", Value(data, "HumanConfidence"));
        var source = (IAspectPropertyValue)data.Get("derived")[
            "HumanConfidenceSource"];
        Assert.IsFalse(source.HasValue);
        Assert.AreEqual(
            "No value: nothing in the Pipeline redeems the sealed result. Add a Cloud Request Engine with a License Key valid for Human Confidence, as the package documentation shows.",
            source.NoValueMessage);
        Assert.IsEmpty(data.Errors ?? new List<IFlowError>());
    }

    /// <summary>
    /// In a Pipeline with a Cloud Request Engine, where this element
    /// writes HumanConfidence and so nothing redeems the sealed result,
    /// HumanConfidenceSource's message says nothing in the Pipeline
    /// redeems it, the same as with no Cloud Request Engine. An element
    /// with the Cloud Request Engine's Element Data key stands in for it.
    /// </summary>
    [TestMethod]
    public void SealedResult_WithCloudRequestEngine_NothingRedeemsMessage()
    {
        using var data = Process(
            "HumanConfidence",
            HumanConfidenceScript,
            true,
            withRequestEngine: true,
            ("query.humanconfidence", Sealed));

        Assert.AreEqual("Medium", Value(data, "HumanConfidence"));
        var source = (IAspectPropertyValue)data.Get("derived")[
            "HumanConfidenceSource"];
        Assert.IsFalse(source.HasValue);
        Assert.AreEqual(
            "No value: nothing in the Pipeline redeems the sealed result. Add a Cloud Request Engine with a License Key valid for Human Confidence, as the package documentation shows.",
            source.NoValueMessage);
        Assert.IsEmpty(data.Errors ?? new List<IFlowError>());
    }

    /// <summary>
    /// With no sealed result, a query.humanconfidence that is empty or
    /// only white space, or a value named humanconfidence under another
    /// key, the script's value stands and no HumanConfidenceSource is
    /// written.
    /// </summary>
    [TestMethod]
    [DataRow(true, null, null, "High")]
    [DataRow(false, null, null, "Low")]
    [DataRow(true, "query.humanconfidence", "", "High")]
    [DataRow(true, "query.humanconfidence", " ", "High")]
    [DataRow(false, "query.humanconfidence", "\t ", "Low")]
    [DataRow(true, "header.humanconfidence", Sealed, "High")]
    public void NoSealedResult_TheScriptsValueStands(
        bool verified,
        string key,
        string value,
        string expected)
    {
        using var data = key == null
            ? Process("HumanConfidence", HumanConfidenceScript, verified)
            : Process(
                "HumanConfidence", HumanConfidenceScript, verified, (key, value));

        Assert.AreEqual(expected, Value(data, "HumanConfidence"));
        Assert.IsFalse(data.Get("derived").AsDictionary()
            .ContainsKey("HumanConfidenceSource"));
    }

    /// <summary>
    /// An element that does not write HumanConfidence is unchanged by a
    /// sealed result, and writes neither Property.
    /// </summary>
    [TestMethod]
    public void SealedResult_ElementWithoutHumanConfidence_Unchanged()
    {
        using var data = Process(
            "Verified", OtherScript, true, ("query.humanconfidence", Sealed));

        var derived = data.Get("derived").AsDictionary();
        Assert.IsTrue(
            (bool)((IAspectPropertyValue)derived["IsVerified"]).Value);
        Assert.IsFalse(derived.ContainsKey("HumanConfidence"));
        Assert.IsFalse(derived.ContainsKey("HumanConfidenceSource"));
    }

    private IFlowData Process(
        string name,
        string script,
        bool verified,
        params (string Key, object Value)[] evidence) =>
        Process(name, script, verified, false, evidence);

    private IFlowData Process(
        string name,
        string script,
        bool verified,
        bool withRequestEngine,
        params (string Key, object Value)[] evidence)
    {
        var element = new DerivedPropertyElementBuilder(_loggerFactory)
            .AddScript(name, script)
            .Build();
        var builder = new PipelineBuilder(_loggerFactory);
        if (withRequestEngine)
        {
            builder.AddFlowElement(new StubSourceElement(
                _loggerFactory.CreateLogger<
                    FlowElementBase<StubSourceData, ElementPropertyMetaData>>(),
                "cloud-response",
                new Dictionary<string, object> { { "JsonResponse", "{}" } }));
        }
        var pipeline = builder
            .AddFlowElement(new StubSourceElement(
                _loggerFactory.CreateLogger<
                    FlowElementBase<StubSourceData, ElementPropertyMetaData>>(),
                "signature",
                new Dictionary<string, object> { { "Verified", verified } }))
            .AddFlowElement(element)
            .SetAutoDisposeElements(true)
            .Build();
        _pipelines.Add(pipeline);
        var data = pipeline.CreateFlowData();
        foreach (var (key, value) in evidence)
        {
            data.AddEvidence(key, value);
        }
        data.Process();
        return data;
    }

    private static object Value(IFlowData data, string name)
    {
        var value = (IAspectPropertyValue)data.Get("derived")[name];
        Assert.IsTrue(value.HasValue, value.NoValueMessage);
        return value.Value;
    }
}
