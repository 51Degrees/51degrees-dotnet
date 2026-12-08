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
using FiftyOne.IpIntelligence.Engine.OnPremise.FlowElements;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;

namespace FiftyOne.IpIntelligence.OnPremise.Tests.Data;

/// <summary>
/// The engine remembers which properties the results of a data file hold.
/// Results from before a refresh and results from after it come from
/// different data files, so what one of them finds present must not change
/// what the other gives.
/// </summary>
[TestClass]
[TestCategory("IpIntelligence")]
[TestCategory("OnPremise")]
public class PresentPropertiesTests
{
    private const string LiteDataFileName = "51Degrees-LiteV41.ipi";

    private const string AsnDataFileName = "51Degrees-IPIV4AsnIpiV41.ipi";

    private const string TestIp = "8.8.8.8";

    private static readonly TestLoggerFactory _logger =
        new TestLoggerFactory();

    /// <summary>
    /// The results from after the refresh are read first.
    /// </summary>
    [TestMethod]
    public void Refresh_LaterResultsReadFirst_EachKeepsItsOwnProperties()
    {
        AssertEachKeepsItsOwnProperties(laterFirst: true);
    }

    /// <summary>
    /// The results from before the refresh are read first.
    /// </summary>
    [TestMethod]
    public void Refresh_EarlierResultsReadFirst_EachKeepsItsOwnProperties()
    {
        AssertEachKeepsItsOwnProperties(laterFirst: false);
    }

    /// <summary>
    /// Processes once on the Lite data file, refreshes to the ASN data file,
    /// and processes again. A property the Lite file has and the ASN file
    /// does not is read from both results: the earlier results give it, and
    /// the later results report it missing.
    /// </summary>
    private static void AssertEachKeepsItsOwnProperties(bool laterFirst)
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
        using var earlier = pipeline.CreateFlowData();
        earlier.AddEvidence("query.client-ip", TestIp).Process();
        using (var stream = File.OpenRead(asn))
        {
            engine.RefreshData(engine.DataFiles[0].Identifier, stream);
        }
        using var later = pipeline.CreateFlowData();
        later.AddEvidence("query.client-ip", TestIp).Process();

        if (laterFirst)
        {
            AssertMissing(later, name);
            AssertPresent(earlier, name);
        }
        else
        {
            AssertPresent(earlier, name);
            AssertMissing(later, name);
        }
    }

    private static void AssertPresent(IFlowData data, string name)
    {
        Assert.IsNotNull(
            data.Get<IIpIntelligenceData>()[name],
            $"The results from before the refresh should give '{name}'.");
    }

    private static void AssertMissing(IFlowData data, string name)
    {
        Assert.Throws<PropertyMissingException>(
            () => data.Get<IIpIntelligenceData>()[name],
            $"The results from after the refresh should report '{name}' " +
            "missing.");
    }

    private static IpiOnPremiseEngine Build(string file)
    {
        return new IpiOnPremiseEngineBuilder(_logger, null)
            .SetPerformanceProfile(PerformanceProfiles.LowMemory)
            .SetAutoUpdate(false)
            .SetDataFileSystemWatcher(false)
            .Build(file, false);
    }
}
