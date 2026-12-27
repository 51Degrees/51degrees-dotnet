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

using FiftyOne.DeviceDetection.RobotsTxt.FlowElements;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Caching;
using FiftyOne.Pipeline.Engines.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace FiftyOne.DeviceDetection.RobotsTxt.Tests
{
    /// <summary>
    /// The robots.txt engine gives each request Element Data of its own, so
    /// it is taken in a Pipeline with a Flow Element that writes into that
    /// Element Data, unless it is given a cache that would share it. The
    /// check comes before the engine looks for the Hash engine, so neither
    /// test needs a data file.
    /// </summary>
    [TestClass]
    public class RobotsTxtEngineWriterTests
    {
        /// <summary>
        /// The engine passes the check and goes on to ask for the Hash
        /// engine, which this Pipeline does not have.
        /// </summary>
        [TestMethod]
        public void AWriterIsTaken()
        {
            using var engine = Engine();
            StringAssert.Contains(
                AddWithAWriter(engine).Message, "DeviceDetectionHashEngine");
        }

        /// <summary>
        /// With a cache that shares the Element Data, the engine refuses the
        /// Pipeline.
        /// </summary>
        [TestMethod]
        public void ACacheThatSharesElementDataIsRefused()
        {
            using var engine = Engine();
            engine.SetCache(new DefaultFlowCache(
                new CacheConfiguration { Size = 10 }));
            StringAssert.Contains(
                AddWithAWriter(engine).Message, "'robotstxt'");
        }

        private static RobotsTxtEngine Engine() =>
            new(null, NullLoggerFactory.Instance);

        private static PipelineConfigurationException AddWithAWriter(
            RobotsTxtEngine engine)
        {
            var writer = new Mock<IFlowElement>();
            writer.As<IWritesElementData>()
                .SetupGet(w => w.WrittenElementDataKeys)
                .Returns(["robotstxt"]);
            var pipeline = new Mock<IPipeline>();
            pipeline.SetupGet(p => p.FlowElements)
                .Returns([engine, writer.Object]);
            return Assert.ThrowsExactly<PipelineConfigurationException>(
                () => engine.AddPipeline(pipeline.Object));
        }
    }
}
