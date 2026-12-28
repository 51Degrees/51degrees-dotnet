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

using Castle.DynamicProxy;
using FiftyOne.Common.TestHelpers;
using FiftyOne.IpIntelligence.Engine.OnPremise.Data;
using FiftyOne.IpIntelligence.Engine.OnPremise.FlowElements;
using FiftyOne.IpIntelligence.Engine.OnPremise.Wrappers;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Reflection;

namespace FiftyOne.IpIntelligence.OnPremise.Tests.Data;

/// <summary>
/// A refresh can happen while a lookup is being processed. The results of
/// that lookup may come from either data file, so they must not take the
/// set of present properties, and must not add to the new data file's set.
/// </summary>
[TestClass]
[TestCategory("IpIntelligence")]
[TestCategory("OnPremise")]
public class PresentPropertiesRefreshTests
{
    private const string LiteDataFileName = "51Degrees-LiteV41.ipi";

    private const string AsnDataFileName = "51Degrees-IPIV4AsnIpiV41.ipi";

    private const string TestIp = "8.8.8.8";

    private static readonly TestLoggerFactory _logger =
        new TestLoggerFactory();

    /// <summary>
    /// The refresh runs just before the native process call, so the results
    /// come from the ASN data file.
    /// </summary>
    [TestMethod]
    public void Refresh_BeforeNativeProcess_ResultsTakeNoSet()
    {
        AssertRefreshDuringProcess(beforeNative: true);
    }

    /// <summary>
    /// The refresh runs just after the native process call, so the results
    /// come from the Lite data file but the engine's set is the ASN file's.
    /// </summary>
    [TestMethod]
    public void Refresh_AfterNativeProcess_ResultsTakeNoSet()
    {
        AssertRefreshDuringProcess(beforeNative: false);
    }

    /// <summary>
    /// Builds an engine on the Lite data file and reads a property the Lite
    /// file has and the ASN file does not, so the Lite file's set holds it.
    /// Then processes once more with a refresh to the ASN data file inside
    /// the native process call. The results of that lookup must have no
    /// set, the new set must not hold the property, and a later lookup must
    /// report it missing.
    /// </summary>
    private static void AssertRefreshDuringProcess(bool beforeNative)
    {
        var lite = TestHelpers.Utils.GetFilePath(LiteDataFileName).FullName;
        var asn = TestHelpers.Utils.GetFilePath(AsnDataFileName).FullName;
        string name;
        using (var asnEngine = Build(asn))
        using (var liteEngine = Build(lite))
        {
            var asnNames = asnEngine.Properties.Select(p => p.Name).ToList();
            name = liteEngine.Properties.Select(p => p.Name).First(n =>
                asnNames.Contains(n, StringComparer.OrdinalIgnoreCase) == false &&
                n != "Ip" && n != "IpV6");
        }
        using var engine = Build(lite);
        using var pipeline = new PipelineBuilder(_logger)
            .AddFlowElement(engine)
            .Build();

        using (var warm = pipeline.CreateFlowData())
        {
            warm.AddEvidence("query.client-ip", TestIp).Process();
            Assert.IsNotNull(warm.Get<IIpIntelligenceData>()[name]);
        }
        var liteSet = engine.PresentProperties;
        Assert.IsTrue(
            liteSet.ContainsKey(name),
            $"The Lite data file's set should hold '{name}'.");

        var interceptor = new RefreshInterceptor(engine, asn, beforeNative);
        var field = typeof(IpiOnPremiseEngine).GetField(
            "_engine",
            BindingFlags.Instance | BindingFlags.NonPublic);
        field.SetValue(
            engine,
            new ProxyGenerator().CreateInterfaceProxyWithTarget(
                (IEngineSwigWrapper)field.GetValue(engine),
                interceptor));

        using var during = pipeline.CreateFlowData();
        during.AddEvidence("query.client-ip", TestIp).Process();
        Assert.IsTrue(interceptor.Refreshed, "The refresh should have run.");

        var newSet = engine.PresentProperties;
        Assert.IsNotNull(newSet, "The ASN data file should have a set.");
        Assert.AreNotSame(liteSet, newSet);
        Assert.IsNull(
            GetResultsSet(during),
            "The results of a lookup a refresh ran inside should take no " +
            "set.");

        // A refresh before the native call gives results from the ASN data
        // file, and one after it gives results from the Lite data file.
        // Reading the property must not add it to the new data file's set
        // in either case.
        if (beforeNative)
        {
            Assert.Throws<PropertyMissingException>(
                () => during.Get<IIpIntelligenceData>()[name],
                $"Results from the ASN data file should report '{name}' " +
                "missing.");
        }
        else
        {
            Assert.IsNotNull(
                during.Get<IIpIntelligenceData>()[name],
                $"Results from the Lite data file should give '{name}'.");
        }
        Assert.IsFalse(
            newSet.ContainsKey(name),
            $"The ASN data file's set should not hold '{name}'.");

        using var later = pipeline.CreateFlowData();
        later.AddEvidence("query.client-ip", TestIp).Process();
        Assert.Throws<PropertyMissingException>(
            () => later.Get<IIpIntelligenceData>()[name],
            $"The results from after the refresh should report '{name}' " +
            "missing.");
    }

    private static ConcurrentDictionary<string, bool> GetResultsSet(
        IFlowData data)
    {
        var results = (IpDataOnPremise)data.Get<IIpIntelligenceData>();
        return (ConcurrentDictionary<string, bool>)typeof(IpDataOnPremise)
            .GetField(
                "_presentProperties",
                BindingFlags.Instance | BindingFlags.NonPublic)
            .GetValue(results);
    }

    private static IpiOnPremiseEngine Build(string file)
    {
        return new IpiOnPremiseEngineBuilder(_logger, null)
            .SetPerformanceProfile(PerformanceProfiles.LowMemory)
            .SetAutoUpdate(false)
            .SetDataFileSystemWatcher(false)
            .Build(file, false);
    }

    /// <summary>
    /// Refreshes the engine to another data file once, just before or just
    /// after the native process call.
    /// </summary>
    private class RefreshInterceptor : IInterceptor
    {
        private readonly IpiOnPremiseEngine _engine;

        private readonly string _file;

        private readonly bool _beforeNative;

        public bool Refreshed { get; private set; }

        public RefreshInterceptor(
            IpiOnPremiseEngine engine,
            string file,
            bool beforeNative)
        {
            _engine = engine;
            _file = file;
            _beforeNative = beforeNative;
        }

        public void Intercept(IInvocation invocation)
        {
            var hook = Refreshed == false &&
                invocation.Method.Name == nameof(IEngineSwigWrapper.process);
            if (hook && _beforeNative)
            {
                Refresh();
            }
            invocation.Proceed();
            if (hook && _beforeNative == false)
            {
                Refresh();
            }
        }

        private void Refresh()
        {
            Refreshed = true;
            using var stream = File.OpenRead(_file);
            _engine.RefreshData(_engine.DataFiles[0].Identifier, stream);
        }
    }
}
