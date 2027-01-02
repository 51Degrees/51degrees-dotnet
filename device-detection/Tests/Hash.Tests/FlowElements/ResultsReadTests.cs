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
using FiftyOne.Pipeline.Engines;
using FiftyOne.Pipeline.Engines.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.DeviceDetection.Hash.Tests.FlowElements
{
    /// <summary>
    /// The data of the Device Detection engine reads its native results with
    /// no lock, as the thread safety specification requires, so a read
    /// finishes while another thread holds every lock the data keeps.
    /// </summary>
    [TestClass]
    public class ResultsReadTests : TestsBase
    {
        /// <summary>
        /// How long the other thread holds the locks where the read does
        /// not finish. A read that takes no lock never waits for this.
        /// </summary>
        private const int GiveUpMilliseconds = 20000;

        private const BindingFlags Members =
            BindingFlags.NonPublic |
            BindingFlags.Public |
            BindingFlags.Instance;

        private static readonly Dictionary<string, Func<IDeviceData, object>>
            Reads = new Dictionary<string, Func<IDeviceData, object>>()
        {
            { "Value", d => d["BrowserName"] },
            { "TypedValue", d => d.IsMobile },
            { "DeviceId", d => d.DeviceId },
            { "UserAgents", d => d.UserAgents },
            { "GetValues",
                d => ((DeviceDataHash)d).GetValues("BrowserName") },
            { "GetValueAsString",
                d => ((IProvidesValuesAsString)d)
                    .GetValueAsString("BrowserName") },
            { "GetAllValuesJson",
                d => ((DeviceDataHash)d).GetAllValuesJson() },
            { "AsDictionary", d => d.AsDictionary() },
        };

        /// <summary>
        /// Each way to read the data takes no lock.
        /// </summary>
        [TestMethod]
        [DataRow("Value")]
        [DataRow("TypedValue")]
        [DataRow("DeviceId")]
        [DataRow("UserAgents")]
        [DataRow("GetValues")]
        [DataRow("GetValueAsString")]
        [DataRow("GetAllValuesJson")]
        [DataRow("AsDictionary")]
        public void Read_TakesNoLock(string name)
        {
            InitWrapperAndUserAgents(PerformanceProfiles.MaxPerformance);
            using (var flowData = Wrapper.Pipeline.CreateFlowData())
            {
                flowData.AddEvidence(
                    "header.user-agent",
                    TestHelpers.Constants.MobileUserAgent);
                flowData.Process();
                var data = flowData.Get<IDeviceData>();
                AssertTakesNoLock(
                    data, () => Assert.IsNotNull(Reads[name](data)));
            }
        }

        /// <summary>
        /// An engine that loads lazily adds its result on another thread, so
        /// a list a reader may already have is never changed.
        /// </summary>
        [TestMethod]
        public void AddResult_LeavesAPublishedListAsItWas()
        {
            InitWrapperAndUserAgents(PerformanceProfiles.MaxPerformance);
            using (var flowData = Wrapper.Pipeline.CreateFlowData())
            {
                flowData.AddEvidence(
                    "header.user-agent",
                    TestHelpers.Constants.MobileUserAgent);
                flowData.Process();
                var data = flowData.Get<IDeviceData>();
                var results = Property(data, "Results");
                var manager = Activator.CreateInstance(results.GetType());
                var list = manager.GetType().GetField("_resultsList", Members);
                var published = (ICollection)list.GetValue(manager);
                manager.GetType().GetMethod("AddResult")
                    .Invoke(manager, new object[] { null });
                Assert.IsEmpty(published);
                Assert.HasCount(1, (ICollection)list.GetValue(manager));
                ((IDisposable)manager).Dispose();
            }
        }

        /// <summary>
        /// Holds every lock the data keeps, and the data itself, on another
        /// thread for as long as the read takes, and checks that the read
        /// finishes. A read that waits for one of them gets it only when
        /// the holder gives up.
        /// </summary>
        private static void AssertTakesNoLock(object data, Action read)
        {
            var locks = LocksOf(data);
            using (var held = new ManualResetEventSlim())
            using (var finished = new ManualResetEventSlim())
            {
                var holder = Task.Run(() =>
                {
                    locks.ForEach(Monitor.Enter);
                    try
                    {
                        held.Set();
                        return finished.Wait(GiveUpMilliseconds);
                    }
                    finally
                    {
                        locks.ForEach(Monitor.Exit);
                    }
                });
                held.Wait();
                try
                {
                    read();
                }
                finally
                {
                    finished.Set();
                }
                Assert.IsTrue(holder.Result,
                    "The read waited for a lock that another thread held.");
            }
        }

        /// <summary>
        /// The data, and each object in a field of the data or of its
        /// results whose name ends with 'Lock'.
        /// </summary>
        private static List<object> LocksOf(object data)
        {
            var locks = new List<object> { data };
            AddLocks(data, locks);
            AddLocks(Property(data, "Results"), locks);
            Assert.IsGreaterThan(1, locks.Count, "No lock was found to hold.");
            return locks;
        }

        private static object Property(object owner, string name) =>
            owner.GetType().GetProperty(name, Members).GetValue(owner);

        private static void AddLocks(object owner, List<object> locks)
        {
            for (var type = owner.GetType();
                type != null;
                type = type.BaseType)
            {
                locks.AddRange(type
                    .GetFields(Members | BindingFlags.DeclaredOnly)
                    .Where(f => f.FieldType == typeof(object) &&
                        f.Name.EndsWith("Lock"))
                    .Select(f => f.GetValue(owner)));
            }
        }
    }
}
