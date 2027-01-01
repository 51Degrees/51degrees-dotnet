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

using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.IpIntelligence.Engine.OnPremise.FlowElements;
using FiftyOne.Common.TestHelpers;
using FiftyOne.IpIntelligence.Shared;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Engines;
using FiftyOne.Pipeline.Engines.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Constants = FiftyOne.IpIntelligence.TestHelpers.Constants;

namespace FiftyOne.IpIntelligence.OnPremise.Tests.Core.Data;

/// <summary>
/// The IP Intelligence data model says each property is also exposed as a
/// weighted value, whether or not the data file stores it as one.
/// </summary>
[TestClass]
[TestCategory("Core")]
[TestCategory("Values")]
public class WeightedReadTests : TestsBase
{
    public static IEnumerable<object[]> Addresses => new[]
    {
        new object[] { Constants.Ipv4Address },
        new object[] { Constants.Ipv6Address },
        new object[] { "0.0.0.0" }
    };

    /// <summary>
    /// Every property reads as weighted values, before and after the whole
    /// of the data has been read as a dictionary. The values are those the
    /// property already gives, and a single one has all of the weighting.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Addresses))]
    public void GetWeighted_EveryProperty_HasTheValuesItAlreadyGives(
        string address)
    {
        TestInitialize(PerformanceProfiles.LowMemory);
        using var data = Wrapper.Pipeline.CreateFlowData();
        data.AddEvidence("query.client-ip-51d", address).Process();
        var ip = data.Get<IIpIntelligenceData>();
        var properties = Wrapper.GetEngine().Properties
            .Where(p => p.Available).ToList();

        Assert.IsNotEmpty(properties);
        foreach (var property in properties)
        {
            AssertSame(ip, property.Name, property.Type);
        }
        ip.AsDictionary();
        foreach (var property in properties)
        {
            AssertSame(ip, property.Name.ToUpperInvariant(), property.Type);
        }
    }

    /// <summary>
    /// The same over the free Lite data file, and a type that isn't the
    /// property's throws instead of being converted.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Addresses))]
    public void GetWeighted_LiteFile_ReadsOnlyThePropertysType(string address)
    {
        using var engine = new IpiOnPremiseEngineBuilder(
            new TestLoggerFactory(), null)
            .SetPerformanceProfile(PerformanceProfiles.LowMemory)
            .SetAutoUpdate(false)
            .SetDataFileSystemWatcher(false)
            .Build(
                TestHelpers.Utils.GetFilePath("51Degrees-LiteV41.ipi").FullName,
                false);
        using var pipeline = new PipelineBuilder(new TestLoggerFactory())
            .AddFlowElement(engine)
            .Build();
        using var data = pipeline.CreateFlowData();
        data.AddEvidence("query.client-ip-51d", address).Process();
        var ip = data.Get<IIpIntelligenceData>();
        var properties = engine.Properties.Where(p => p.Available).ToList();

        Assert.IsNotEmpty(properties);
        foreach (var property in properties)
        {
            AssertSame(ip, property.Name, property.Type);
        }
        Assert.ThrowsExactly<PipelineException>(
            () => ip.GetWeighted<int>("RegisteredName"));
        Assert.ThrowsExactly<PipelineException>(
            () => ip.GetWeighted<bool>("RegisteredCountry"));
    }

    /// <summary>
    /// A coordinate isn't given as text, which would leave it unrounded.
    /// </summary>
    [TestMethod]
    [DataRow("Latitude")]
    [DataRow("Longitude")]
    public void GetWeighted_CoordinateAsText_Throws(string name)
    {
        TestInitialize(PerformanceProfiles.LowMemory);
        using var data = Wrapper.Pipeline.CreateFlowData();
        data.AddEvidence("query.client-ip-51d", Constants.Ipv4Address)
            .Process();
        var ip = data.Get<IIpIntelligenceData>();

        Assert.ThrowsExactly<PipelineException>(
            () => ip.GetWeighted<string>(name));
    }

    /// <summary>
    /// A name that is no property gives what its own read gives.
    /// </summary>
    [TestMethod]
    public void GetWeighted_NoSuchProperty_ThrowsAsItsOwnReadDoes()
    {
        TestInitialize(PerformanceProfiles.LowMemory);
        using var data = Wrapper.Pipeline.CreateFlowData();
        data.AddEvidence("query.client-ip-51d", Constants.Ipv4Address)
            .Process();
        var ip = data.Get<IIpIntelligenceData>();

        var single = Assert.ThrowsExactly<PropertyMissingException>(
            () => ip["NotAProperty"]);
        var weighted = Assert.ThrowsExactly<PropertyMissingException>(
            () => ip.GetWeighted<string>("NotAProperty"));

        Assert.AreEqual(single.Message, weighted.Message);
        Assert.ThrowsExactly<PipelineException>(
            () => ip.GetWeighted<DateTime>("RegisteredName"));
        Assert.ThrowsExactly<ArgumentNullException>(
            () => ip.GetWeighted<string>(null));
    }

    /// <summary>
    /// A value another element sets in place of the engine's is given by the
    /// property, and the weighted read still gives the engine's own.
    /// </summary>
    [TestMethod]
    public void GetWeighted_ValueReplaced_GivesTheEnginesOwn()
    {
        TestInitialize(PerformanceProfiles.LowMemory);
        using var data = Wrapper.Pipeline.CreateFlowData();
        data.AddEvidence("query.client-ip-51d", Constants.Ipv4Address)
            .Process();
        var ip = data.Get<IIpIntelligenceData>();
        var own = ip.GetWeighted<string>("RegisteredCountry").Value[0].Value;

        ((IpIntelligenceData)ip).PopulateFrom(new Dictionary<string, object>
        {
            { "RegisteredCountry", new AspectPropertyValue<string>("Other") }
        });

        Assert.AreEqual("Other", ip.RegisteredCountry.Value);
        Assert.AreEqual(
            own, ip.GetWeighted<string>("RegisteredCountry").Value[0].Value);
    }

    /// <summary>
    /// Data that isn't this package's own is read through its own values.
    /// </summary>
    [TestMethod]
    public void GetWeighted_OtherData_ReadsItsValue()
    {
        var other = new Mock<IIpIntelligenceData>();
        other.Setup(d => d["HumanProbability"])
            .Returns(new AspectPropertyValue<int>(7));

        var value = other.Object.GetWeighted<int>("HumanProbability").Value;

        Assert.HasCount(1, value);
        Assert.AreEqual(7, value[0].Value);
        Assert.AreEqual(1f, value[0].Weighting());
    }

    private static void AssertSame(
        IIpIntelligenceData ip, string name, Type type)
    {
        if (type == typeof(string) ||
            type == typeof(IReadOnlyList<IWeightedValue<string>>))
        {
            AssertSame<string>(ip, name);
        }
        else if (type == typeof(int))
        {
            AssertSame<int>(ip, name);
        }
        else if (type == typeof(bool))
        {
            AssertSame<bool>(ip, name);
        }
        else if (type == typeof(float))
        {
            AssertSame<float>(ip, name);
        }
        else if (type == typeof(IPAddress))
        {
            AssertSame<IPAddress>(ip, name);
        }
        else if (type == typeof(WktString))
        {
            AssertSame<WktString>(ip, name);
        }
        else
        {
            Assert.Fail($"'{name}' is a {type}, which this test doesn't read.");
        }
    }

    private static void AssertSame<T>(IIpIntelligenceData ip, string name)
    {
        var own = (IAspectPropertyValue)ip[name];
        var weighted = ip.GetWeighted<T>(name);

        Assert.AreEqual(own.HasValue, weighted.HasValue, name);
        if (own.HasValue == false)
        {
            Assert.AreEqual(own.NoValueMessage, weighted.NoValueMessage, name);
        }
        else if (own.Value is IReadOnlyList<IWeightedValue<T>> list)
        {
            CollectionAssert.AreEqual(
                list.Select(v => (v.RawWeighting, v.Value)).ToList(),
                weighted.Value.Select(v => (v.RawWeighting, v.Value)).ToList(),
                name);
        }
        else
        {
            Assert.HasCount(1, weighted.Value, name);
            Assert.AreEqual(
                own.Value.ToString(), weighted.Value[0].Value.ToString(), name);
            Assert.AreEqual(
                ushort.MaxValue, weighted.Value[0].RawWeighting, name);
        }
    }
}
