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

using FiftyOne.Common.TestHelpers;
using Microsoft.Extensions.Logging;
using System.Linq;
using System.Threading;

namespace FiftyOne.Common.Tests;

/// <summary>
/// An element can log from a thread of its own, such as the one lazy loading
/// starts, while a test reads the log or checks it when the test ends. So a
/// <see cref="TestLogger"/> is read and written on more than one thread.
/// </summary>
[TestClass]
public class TestLoggerTests
{
    /// <summary>
    /// How many logs are read while they are written. Each is a short one, as
    /// the entry to look at is the one being added.
    /// </summary>
    private const int Logs = 200000;

    private const int EntriesInALog = 4;

    [TestMethod]
    public void TestLogger_ReadWhileItIsWrittenTo()
    {
        var loggers = Enumerable.Range(0, Logs)
            .Select(_ => new TestLogger()).ToArray();
        // The log being read, which the writer waits for so that both are at
        // the same one.
        int reading = -1;
        var writer = new Thread(() =>
        {
            for (int i = 0; i < Logs; i++)
            {
                while (Volatile.Read(ref reading) < i)
                {
                    Thread.Yield();
                }
                for (int entry = 0; entry < EntriesInALog; entry++)
                {
                    loggers[i].LogDebug("entry");
                }
            }
        }) { IsBackground = true };
        writer.Start();

        for (int i = 0; i < Logs; i++)
        {
            Volatile.Write(ref reading, i);
            int count;
            do
            {
                var entries = loggers[i].ExtendedEntries;
                count = entries.Count;
                if (count == 0)
                {
                    // The writer hasn't started on this log, and can need
                    // this core to do so.
                    Thread.Yield();
                }
                Assert.IsTrue(entries.All(e => e?.Message == "entry"),
                    "Every entry read is a whole one.");
            }
            while (count < EntriesInALog);
        }
    }

    [TestMethod]
    public void TestLogger_LaterEntriesDoNotChangeWhatWasRead()
    {
        var logger = new TestLogger();
        logger.LogWarning("first");
        var entries = logger.ExtendedEntries;
        var warnings = logger.WarningEntries;
        logger.LogWarning("second");

        Assert.HasCount(1, entries);
        Assert.AreEqual("first", warnings.Single());
        Assert.HasCount(2, logger.ExtendedEntries);
    }
}
