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
using FiftyOne.IpIntelligence.Engine.OnPremise.Data;
using FiftyOne.IpIntelligence.Engine.OnPremise.FlowElements;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.IpIntelligence.OnPremise.Tests.Data;

/// <summary>
/// The data of the IP Intelligence engine reads its native results with no
/// lock, as the thread safety specification requires, so a read finishes
/// while another thread holds every lock the data keeps.
/// </summary>
[TestClass]
[TestCategory("IpIntelligence")]
[TestCategory("OnPremise")]
public class ResultsReadTests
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

    /// <summary>
    /// The free data file, so that the tests need no licence.
    /// </summary>
    private const string AsnDataFileName = "51Degrees-IPIV4AsnIpiV41.ipi";

    private const string TestIp = "8.8.8.8";

    private static readonly TestLoggerFactory _logger =
        new TestLoggerFactory();

    /// <summary>
    /// Each way to read the data, given the name of a Property the data file
    /// holds.
    /// </summary>
    private static readonly
        Dictionary<string, Func<IIpIntelligenceData, string, object>> Reads =
        new()
        {
            { "Value", (d, name) => d[name] },
            { "GetValues",
                (d, name) => ((IIpDataOnPremise)d).GetValues(name) },
            { "GetWeighted", (d, name) => d.GetWeighted<string>(name) },
            { "AsDictionary", (d, name) => d.AsDictionary() },
        };

    /// <summary>
    /// Each way to read the data takes no lock.
    /// </summary>
    [TestMethod]
    [DataRow("Value")]
    [DataRow("GetValues")]
    [DataRow("GetWeighted")]
    [DataRow("AsDictionary")]
    public void Read_TakesNoLock(string read)
    {
        WithData((data, name) => AssertTakesNoLock(
            data, () => Assert.IsNotNull(Reads[read](data, name))));
    }

    /// <summary>
    /// A Property the results do not hold is looked for with no lock too.
    /// </summary>
    [TestMethod]
    public void MissingProperty_TakesNoLock()
    {
        WithData((data, name) => AssertTakesNoLock(
            data,
            () => Assert.ThrowsExactly<PropertyMissingException>(
                () => data["NotAPropertyAnyDataFileHas"])));
    }

    /// <summary>
    /// An engine that loads lazily adds its result on another thread, so a
    /// list a reader may already have is never changed.
    /// </summary>
    [TestMethod]
    public void AddResult_LeavesAPublishedListAsItWas()
    {
        WithData((data, name) =>
        {
            var results = Property(data, "Results");
            var manager = Activator.CreateInstance(results.GetType());
            var list = manager.GetType().GetField("_resultsList", Members);
            var published = (ICollection)list.GetValue(manager);
            manager.GetType().GetMethod("AddResult")
                .Invoke(manager, new object[] { null });
            Assert.IsEmpty(published);
            Assert.HasCount(1, (ICollection)list.GetValue(manager));
            ((IDisposable)manager).Dispose();
        });
    }

    /// <summary>
    /// Runs the test with the data of one request, and the name of a
    /// Property the data file holds.
    /// </summary>
    private static void WithData(Action<IIpIntelligenceData, string> test)
    {
        var file = TestHelpers.Utils.GetFilePath(AsnDataFileName);
        using var engine = new IpiOnPremiseEngineBuilder(_logger, null)
            .SetPerformanceProfile(PerformanceProfiles.LowMemory)
            .SetAutoUpdate(false)
            .SetDataFileSystemWatcher(false)
            .Build(file.FullName, false);
        using var pipeline = new PipelineBuilder(_logger)
            .AddFlowElement(engine)
            .Build();
        var name = engine.Properties
            .OfType<PropertyMetaDataIpi>()
            .First()
            .Name;
        using var flowData = pipeline.CreateFlowData();
        flowData.AddEvidence("query.client-ip", TestIp);
        flowData.Process();
        var data = flowData.Get<IIpIntelligenceData>();
        test(data, name);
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
