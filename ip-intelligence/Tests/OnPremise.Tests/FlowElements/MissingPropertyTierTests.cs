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
using FiftyOne.Pipeline.Engines;
using FiftyOne.Pipeline.Engines.FlowElements;
using FiftyOne.Pipeline.Engines.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace FiftyOne.IpIntelligence.OnPremise.Tests.FlowElements
{
    /// <summary>
    /// The reason a property has no value, over a real data file.
    /// </summary>
    [TestClass]
    [TestCategory("IpIntelligence")]
    [TestCategory("OnPremise")]
    public class MissingPropertyTierTests
    {
        /// <summary>
        /// A property of the data file that the engine was built without is
        /// excluded from its configuration. The data file has it, so the
        /// reason isn't that a bigger one is needed.
        /// </summary>
        /// <param name="fileName">
        /// The data file, or null for the paid Enterprise one.
        /// </param>
        /// <param name="kept">The property the engine is built with.</param>
        [TestMethod]
        [DataRow("51Degrees-LiteV41.ipi", "RegisteredName")]
        [DataRow("51Degrees-IPIV4AsnIpiV41.ipi", "AsnName")]
        [DataRow(null, "RegisteredName")]
        public void MissingProperty_LeftOutAtBuild_IsExcluded(
            string fileName, string kept)
        {
            var file = fileName == null ?
                TestHelpers.Utils.GetPaidFilePath(
                    TestHelpers.Constants.IPI_DATA_FILE_NAME) :
                TestHelpers.Utils.GetFilePath(fileName);
            using (var engine = new IpiOnPremiseEngineBuilder(
                new TestLoggerFactory(), null)
                .SetPerformanceProfile(PerformanceProfiles.LowMemory)
                .SetAutoUpdate(false)
                .SetDataFileSystemWatcher(false)
                .SetProperties(new List<string> { kept })
                .Build(file.FullName, false))
            {
                var tier = ((IDataTierEngine)engine).DataTier;
                var left = engine.Properties
                    .Where(p => p.Available == false).ToList();
                Assert.IsNotEmpty(left);
                foreach (var property in left)
                {
                    var tiers = string.Join(",", property.DataTiersWherePresent);
                    Assert.AreEqual(
                        MissingPropertyReason
                            .PropertyExcludedFromEngineConfiguration,
                        MissingPropertyServiceOnPremise.Instance
                            .GetMissingPropertyReason(property.Name, engine)
                            .Reason,
                        $"'{property.Name}' is in {tiers}, and the data " +
                        $"file is {tier}.");
                }
            }
        }
    }
}
