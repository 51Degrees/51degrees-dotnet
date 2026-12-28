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

using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.Data;
using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.FlowElements;
using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.Interop;
using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.Wrappers;
using FiftyOne.Pipeline.Core.Data.Types;
using FiftyOne.Pipeline.Engines;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using FiftyOne.Pipeline.Engines.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace FiftyOne.DeviceDetection.Hash.Tests.FlowElements
{

    /// <summary>
    /// Covers the table from each property name to its required property index,
    /// being the place of the name in the list the engine was built with, which
    /// the reads through a native value object use.
    /// </summary>
    [TestClass]
    public class PropertyIndexTests
    {
        private const string UserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

        /// <summary>
        /// Names in an order that is not the data file's own, which lists its
        /// properties by name.
        /// </summary>
        private static readonly string[] BuildNames =
        {
            "PlatformName",
            "BrowserName",
            "IsMobile",
        };

        [TestMethod]
        public void PropertyIndex_FollowsBuildOrder()
        {
            using (var wrapper = NewWrapper(BuildNames))
            {
                var indexes = wrapper.Engine.PropertyIndexes;
                for (var i = 0; i < BuildNames.Length; i++)
                {
                    Assert.IsTrue(
                        indexes.TryGetValue(BuildNames[i], out var index),
                        $"'{BuildNames[i]}' was given at build.");
                    Assert.AreEqual(i, index, $"'{BuildNames[i]}' was name {i}.");
                }
                Assert.AreEqual(1, indexes["browsername"],
                    "Names are matched without regard to case.");
                Assert.HasCount(BuildNames.Length, indexes);
            }
        }

        /// <summary>
        /// An engine built with no names takes the names of its first data
        /// file, so it has a table once it is built.
        /// </summary>
        [TestMethod]
        public void PropertyIndex_NoNamesTakesFirstFileNames()
        {
            using (var wrapper = NewWrapper(null))
            {
                var indexes = wrapper.Engine.PropertyIndexes;
                Assert.IsTrue(indexes.ContainsKey("IsMobile"));
                Assert.IsTrue(indexes.ContainsKey("BrowserName"));
                CollectionAssert.AreEquivalent(
                    Enumerable.Range(0, indexes.Count).ToList(),
                    indexes.Values.ToList(),
                    "Each name has its own index, counting from 0.");
            }
        }

        /// <summary>
        /// A list read gives the same value as the typed read by name.
        /// </summary>
        [TestMethod]
        public void PropertyIndex_ListReadAgreesWithTypedRead()
        {
            using (var wrapper = NewWrapper(BuildNames))
            using (var flowData = wrapper.Pipeline.CreateFlowData())
            {
                flowData.AddEvidence("header.user-agent", UserAgent);
                flowData.Process();
                var device = (DeviceDataHash)flowData.GetFromElement(wrapper.Engine);

                Assert.AreEqual(
                    device.BrowserName.Value,
                    device.GetValues("BrowserName").Value.Single());
                Assert.AreEqual(
                    device.PlatformName.Value,
                    device.GetValues("PlatformName").Value.Single());
            }
        }

        /// <summary>
        /// Results are read at the positions of the engine that made them,
        /// also where another engine made the data they are in.
        /// </summary>
        [TestMethod]
        public void PropertyIndex_ResultsReadByTheirOwnEngine()
        {
            using (var first = NewWrapper(BuildNames))
            using (var second = NewWrapper(BuildNames.Reverse().ToArray()))
            using (var flowData = first.Pipeline.CreateFlowData())
            {
                var data = new DeviceDataHash(
                    NullLogger<AspectDataBase>.Instance,
                    flowData.Pipeline,
                    first.Engine,
                    new Mock<IMissingPropertyService>().Object);
                var results = NewResults();
                data.SetResults(results.Object, second.Engine);

                Assert.AreEqual(
                    "value",
                    data.GetValues("PlatformName").Value.Single());

                Assert.AreNotEqual(
                    first.Engine.PropertyIndexes["PlatformName"],
                    second.Engine.PropertyIndexes["PlatformName"],
                    "The test needs a property with two positions.");
                results.Verify(
                    r => r.getValues(
                        second.Engine.PropertyIndexes["PlatformName"]),
                    Times.Once);
                results.Verify(
                    r => r.getValues(It.IsAny<int>()), Times.Once);
            }
        }

        /// <summary>
        /// Results that come after the data has been read are refused, and
        /// the ones it has are still read at their own engine's positions.
        /// </summary>
        [TestMethod]
        public void PropertyIndex_RefusedResultsLeaveThePositions()
        {
            using (var first = NewWrapper(BuildNames))
            using (var second = NewWrapper(BuildNames.Reverse().ToArray()))
            using (var flowData = first.Pipeline.CreateFlowData())
            {
                var data = new DeviceDataHash(
                    NullLogger<AspectDataBase>.Instance,
                    flowData.Pipeline,
                    first.Engine,
                    new Mock<IMissingPropertyService>().Object);
                var results = NewResults();
                data.SetResults(results.Object, first.Engine);
                _ = data.GetValues("PlatformName").Value;

                Exception refused = null;
                try
                {
                    data.SetResults(NewResults().Object, second.Engine);
                }
                catch (Exception ex)
                {
                    refused = ex;
                }
                Assert.IsNotNull(refused, "The test needs results refused.");
                _ = data.GetValues("PlatformName").Value;

                results.Verify(
                    r => r.getValues(
                        first.Engine.PropertyIndexes["PlatformName"]),
                    Times.Exactly(2));
                results.Verify(
                    r => r.getValues(It.IsAny<int>()), Times.Exactly(2));
            }
        }

        /// <summary>
        /// Results that give one value for a list read at any position.
        /// </summary>
        private static Mock<IResultsSwigWrapper> NewResults()
        {
            var value = new Mock<IValueSwigWrapper<VectorStringSwig>>();
            value.Setup(v => v.hasValue()).Returns(true);
            value.Setup(v => v.getValue()).Returns(() =>
                new VectorStringSwig(new[] { "value" }));
            var results = new Mock<IResultsSwigWrapper>();
            results.Setup(r => r.getValues(It.IsAny<int>()))
                .Returns(value.Object);
            return results;
        }

        /// <summary>
        /// A list read goes by the index in the table. Swapping the indexes of
        /// two names makes a list read of one give the other's value, which
        /// happens only when the read goes by the index.
        /// </summary>
        [TestMethod]
        public void PropertyIndex_ListReadsGoByIndex()
        {
            using (var wrapper = NewWrapper(BuildNames))
            {
                var table = wrapper.Engine.PropertyIndexes;
                var swapped = new Dictionary<string, int>(
                    table.ToDictionary(e => e.Key, e => e.Value),
                    System.StringComparer.OrdinalIgnoreCase);
                swapped["BrowserName"] = table["PlatformName"];
                swapped["PlatformName"] = table["BrowserName"];
                wrapper.Engine.PropertyIndexes = swapped;

                using (var flowData = wrapper.Pipeline.CreateFlowData())
                {
                    flowData.AddEvidence("header.user-agent", UserAgent);
                    flowData.Process();
                    var device = (DeviceDataHash)flowData.GetFromElement(
                        wrapper.Engine);

                    Assert.AreNotEqual(
                        device.BrowserName.Value,
                        device.PlatformName.Value,
                        "The test needs two properties with different values.");
                    Assert.AreEqual(
                        device.PlatformName.Value,
                        device.GetValues("BrowserName").Value.Single(),
                        "A list read of BrowserName went to PlatformName's index.");
                }
            }
        }

        private static WrapperHash NewWrapper(string[] properties)
        {
            return new WrapperHash(
                FiftyOne.DeviceDetection.TestHelpers.Utils.GetFilePath(
                    FiftyOne.DeviceDetection.TestHelpers.Constants.LITE_HASH_DATA_FILE_NAME),
                PerformanceProfiles.MaxPerformance,
                properties);
        }
    }
}
