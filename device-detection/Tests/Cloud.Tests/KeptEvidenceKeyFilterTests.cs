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

using FiftyOne.DeviceDetection.Cloud.FlowElements;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FiftyOne.DeviceDetection.Cloud.Tests;

/// <summary>
/// A Flow Element's filter is asked for several times on each request, so
/// each engine keeps one.
/// </summary>
[TestClass]
public class KeptEvidenceKeyFilterTests
{
    [TestMethod]
    public void DeviceDetectionCloudEngine_KeepsItsEvidenceKeyFilter()
    {
        var engine = new DeviceDetectionCloudEngineBuilder(
            NullLoggerFactory.Instance).Build();

        Assert.AreSame(engine.EvidenceKeyFilter, engine.EvidenceKeyFilter);
    }

    [TestMethod]
    public void HardwareProfileCloudEngine_KeepsItsEvidenceKeyFilter()
    {
        var engine = new HardwareProfileCloudEngineBuilder(
            NullLoggerFactory.Instance).Build();

        Assert.AreSame(engine.EvidenceKeyFilter, engine.EvidenceKeyFilter);
    }
}
