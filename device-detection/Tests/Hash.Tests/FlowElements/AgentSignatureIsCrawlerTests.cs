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

using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.FlowElements;
using FiftyOne.Pipeline.AgentSignature.Data;
using FiftyOne.Pipeline.AgentSignature.FlowElement;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.Services;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace FiftyOne.DeviceDetection.Hash.Tests.FlowElements
{
    /// <summary>
    /// After the on-premise engine, the agent signature element does not set
    /// IsCrawler for a signed request where the data file does not have it.
    /// </summary>
    [TestClass]
    public class AgentSignatureIsCrawlerTests : TestsBase
    {
        /// <summary>
        /// The Lite data file has no IsCrawler, so a read gives the reason
        /// for that.
        /// </summary>
        [TestMethod]
        public void NotInTheDataFile_IsNotSet()
        {
            var loggers = new LoggerFactory();
            using (var engine = Engine(loggers))
            using (var element = new AgentSignatureElementBuilder(loggers)
                .Build())
            using (var pipeline = new PipelineBuilder(loggers)
                .AddFlowElement(engine)
                .AddFlowElement(element)
                .Build())
            using (var data = pipeline.CreateFlowData())
            {
                Assert.IsFalse(
                    engine.Properties.Any(p => p.Name == "IsCrawler"),
                    "The Lite data file has IsCrawler, so it cannot test " +
                    "this.");
                data.AddEvidence("header.host", "example.com");
                data.AddEvidence("header.signature", "sig1=:AAAA:");
                data.AddEvidence("header.signature-input",
                    "sig1=(\"@authority\");tag=\"web-bot-auth\"");
                data.Process();

                Assert.AreEqual(0, data.Errors?.Count ?? 0);
                Assert.AreEqual(
                    "Invalid",
                    data.Get<IAgentSignatureData>().AgentSignature.Value);
                Assert.AreEqual(
                    MissingPropertyReason.DataFileUpgradeRequired,
                    Assert.ThrowsExactly<PropertyMissingException>(
                        () => data.Get<IDeviceData>().IsCrawler).Reason);
            }
        }

        /// <summary>
        /// The engine lists a property that the Property names leave out,
        /// and says that it is not available, which is what the agent
        /// signature element goes by.
        /// </summary>
        [TestMethod]
        public void LeftOutOfThePropertyNames_IsNotAvailable()
        {
            using (var engine = Engine(new LoggerFactory()))
            {
                Assert.IsTrue(
                    engine.Properties.Single(p => p.Name == "IsMobile")
                        .Available);
                Assert.IsFalse(
                    engine.Properties.Single(p => p.Name == "BrowserName")
                        .Available);
            }
        }

        private static DeviceDetectionHashEngine Engine(
            ILoggerFactory loggers) =>
            new DeviceDetectionHashEngineBuilder(loggers)
                .SetPerformanceProfile(PerformanceProfiles.LowMemory)
                .SetAutoUpdate(false)
                .SetDataFileSystemWatcher(false)
                .SetDataUpdateOnStartup(false)
                .SetProperty("IsMobile")
                .Build(
                    TestHelpers.Utils.GetFilePath(TestHelpers.Constants
                        .LITE_HASH_DATA_FILE_NAME).FullName,
                    false);
    }
}
