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

using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.Data;
using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.Interop;
using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.Wrappers;
using FiftyOne.Pipeline.Engines;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace FiftyOne.DeviceDetection.Hash.Tests.FlowElements
{
    /// <summary>
    /// Times each way the Hash engine can read a value from its native
    /// results, by name and by the property's position, and writes the time
    /// per read to the test's output. The engine reads by name only where
    /// that is the faster way, so the figures are the record of which is.
    /// It checks that each way gives the same value, and nothing about the
    /// times, as the load of the machine moves them.
    /// </summary>
    [TestClass]
    public class ReadCostTests : TestsBase
    {
        private const string UserAgent =
            "Mozilla/5.0 (iPhone; CPU iPhone OS 17_1 like Mac OS X) " +
            "AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.1 " +
            "Mobile/15E148 Safari/604.1";

        /// <summary>The five names the engine is built with.</summary>
        private static readonly string[] BuildNames =
        {
            "IsMobile",
            "BrowserName",
            "PlatformName",
            "ScreenPixelsWidth",
            "HardwareName",
        };

        /// <summary>Reads timed in each round.</summary>
        private const int ReadsPerRound = 20000;

        /// <summary>Rounds timed for each read, after one that isn't.</summary>
        private const int Rounds = 15;

        private const double NanosecondsPerSecond = 1e9;

        public TestContext TestContext { get; set; }

        [TestMethod]
        public void ReadCost_ByNameAndByPosition()
        {
            const PerformanceProfiles profile = PerformanceProfiles.MaxPerformance;
            var file = TestHelpers.Utils.GetPaidFilePath(
                TestHelpers.Constants.TAC_HASH_DATA_FILE_NAME);
            using (var wrapper = new WrapperHash(file, profile, BuildNames))
            using (var flowData = wrapper.Pipeline.CreateFlowData())
            {
                flowData.AddEvidence("header.user-agent", UserAgent);
                flowData.Process();
                var device = (DeviceDataHash)flowData.GetFromElement(
                    wrapper.Engine);
                var results = SingleResults(device);
                var indexes = wrapper.Engine.PropertyIndexes;
                var isMobile = indexes["IsMobile"];
                var browserName = indexes["BrowserName"];
                var hardwareName = indexes["HardwareName"];

                Assert.IsTrue(results.TryGetBoolFast("IsMobile", out var mobile));
                Assert.AreEqual(mobile, Value(results.getValueAsBool("IsMobile")));
                Assert.AreEqual(mobile, Value(results.getValueAsBool(isMobile)));
                Assert.IsTrue(results.TryGetStringFast("BrowserName", out var browser));
                Assert.AreEqual(browser, Value(results.getValueAsString("BrowserName")));
                Assert.AreEqual(browser, Value(results.getValueAsString(browserName)));
                CollectionAssert.AreEqual(
                    List(results.getValues("HardwareName")),
                    List(results.getValues(hardwareName)));

                var reads = new Dictionary<string, Action>
                {
                    [BoolTryGetByName] = () =>
                        results.TryGetBoolFast("IsMobile", out _),
                    [BoolValueByName] = () =>
                        ReadValue(results.getValueAsBool("IsMobile")),
                    [BoolValueByPosition] = () =>
                        ReadValue(results.getValueAsBool(isMobile)),
                    [StringTryGetByName] = () =>
                        results.TryGetStringFast("BrowserName", out _),
                    [StringValueByName] = () =>
                        ReadValue(results.getValueAsString("BrowserName")),
                    [StringValueByPosition] = () =>
                        ReadValue(results.getValueAsString(browserName)),
                    [ListByName] = () =>
                        ReadList(results.getValues("HardwareName")),
                    [ListByPosition] = () =>
                        ReadList(results.getValues(hardwareName)),
                };

                TestContext.WriteLine(
                    "TAC file, built with {0} names, {1}, ns per read, " +
                    "median (least to most) of {2} rounds of {3} reads",
                    BuildNames.Length,
                    profile,
                    Rounds,
                    ReadsPerRound);
                var times = new Dictionary<string, List<double>>();
                foreach (var read in reads)
                {
                    times[read.Key] = Time(read.Value);
                    TestContext.WriteLine(
                        "{0}: {1} ({2} to {3})",
                        read.Key,
                        Format(Median(times[read.Key])),
                        Format(times[read.Key].Min()),
                        Format(times[read.Key].Max()));
                }
            }
        }

        private const string BoolTryGetByName = "IsMobile as bool, TryGet by name";
        private const string BoolValueByName = "IsMobile as bool, Value<T> by name";
        private const string BoolValueByPosition = "IsMobile as bool, Value<T> by position";
        private const string StringTryGetByName = "BrowserName as string, TryGet by name";
        private const string StringValueByName = "BrowserName as string, Value<T> by name";
        private const string StringValueByPosition = "BrowserName as string, Value<T> by position";
        private const string ListByName = "HardwareName as list, by name";
        private const string ListByPosition = "HardwareName as list, by position";

        /// <summary>
        /// The time of one read in nanoseconds, for each round timed.
        /// </summary>
        private static List<double> Time(Action read)
        {
            var times = new List<double>(Rounds);
            for (var round = 0; round <= Rounds; round++)
            {
                var watch = Stopwatch.StartNew();
                for (var i = 0; i < ReadsPerRound; i++)
                {
                    read();
                }
                watch.Stop();
                if (round > 0)
                {
                    times.Add(
                        watch.Elapsed.TotalSeconds * NanosecondsPerSecond /
                        ReadsPerRound);
                }
            }
            return times;
        }

        private static T Value<T>(IValueSwigWrapper<T> value)
        {
            using (value)
            {
                Assert.IsTrue(value.hasValue(), value.getNoValueMessage());
                return value.getValue();
            }
        }

        private static List<string> List(IValueSwigWrapper<VectorStringSwig> value)
        {
            using (value)
            {
                Assert.IsTrue(value.hasValue(), value.getNoValueMessage());
                using (var vector = value.getValue())
                {
                    return vector.ToList();
                }
            }
        }

        private static void ReadValue<T>(IValueSwigWrapper<T> value)
        {
            using (value)
            {
                if (value.hasValue())
                {
                    value.getValue();
                }
            }
        }

        private static void ReadList(IValueSwigWrapper<VectorStringSwig> value)
        {
            using (value)
            {
                if (value.hasValue())
                {
                    using (var vector = value.getValue())
                    {
                        vector.ToList();
                    }
                }
            }
        }

        private static double Median(List<double> times)
        {
            var sorted = times.OrderBy(t => t).ToList();
            var middle = sorted.Count / 2;
            return sorted.Count % 2 == 1 ?
                sorted[middle] :
                (sorted[middle - 1] + sorted[middle]) / 2;
        }

        private static string Format(double nanoseconds) =>
            nanoseconds.ToString("N1", CultureInfo.InvariantCulture);

        /// <summary>
        /// The one set of native results the engine gave the device data,
        /// which its base class holds out of a test's reach.
        /// </summary>
        private static IResultsSwigWrapper SingleResults(DeviceDataHash device)
        {
            var property = device.GetType()
                .BaseType
                .GetProperty(
                    "Results",
                    BindingFlags.Instance | BindingFlags.NonPublic);
            var manager = property.GetValue(device);
            var list = (IReadOnlyList<IResultsSwigWrapper>)manager.GetType()
                .GetProperty("ResultsList")
                .GetValue(manager);
            Assert.HasCount(1, list, "The test reads one set of results.");
            return list[0];
        }
    }
}
