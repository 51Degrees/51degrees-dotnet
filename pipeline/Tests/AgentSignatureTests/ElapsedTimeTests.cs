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

using FiftyOne.Pipeline.AgentSignature.Keys;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The conversion of a count of a clock's steps to a time, which gives
    /// the age of a directory, a card, or a failed fetch.
    /// </summary>
    [TestClass]
    public class ElapsedTimeTests
    {
        private const long Year = 365L * 24 * 60 * 60;

        /// <summary>
        /// A very long time is converted whole, on a clock of each common
        /// frequency and on one whose steps are no whole number of ticks.
        /// </summary>
        /// <param name="frequency">The steps in a second.</param>
        /// <param name="years">The years that pass.</param>
        [TestMethod]
        [DataRow(1000000000L, 1)]
        [DataRow(1000000000L, 290)]
        [DataRow(10000000L, 290)]
        [DataRow(24000000L, 290)]
        [DataRow(3579545L, 1)]
        [DataRow(3579545L, 290)]
        [DataRow(14318180L, 290)]
        public void AVeryLongTimeIsConvertedWhole(long frequency, int years)
        {
            var seconds = years * Year;
            Assert.AreEqual(
                TimeSpan.FromTicks(seconds * TimeSpan.TicksPerSecond),
                ElapsedTime.Of(seconds * frequency, frequency));
        }

        /// <summary>
        /// The longest time a count can hold at a thousand million steps a
        /// second is converted, less the part of a tick at its end.
        /// </summary>
        [TestMethod]
        public void TheLongestCountIsConverted()
        {
            Assert.AreEqual(
                TimeSpan.FromTicks(long.MaxValue / 100),
                ElapsedTime.Of(long.MaxValue, 1000000000));
        }

        /// <summary>
        /// On a clock whose steps are no whole number of ticks, each time is
        /// the last whole tick before it.
        /// </summary>
        /// <param name="steps">The steps.</param>
        /// <param name="ticks">The ticks expected.</param>
        [TestMethod]
        [DataRow(0L, 0L)]
        [DataRow(1L, 2L)]
        [DataRow(2L, 5L)]
        [DataRow(3L, 8L)]
        [DataRow(3579544L, 9999997L)]
        [DataRow(3579545L, 10000000L)]
        [DataRow(3579546L, 10000002L)]
        [DataRow(7159089L, 19999997L)]
        public void APartOfATickIsLeftOut(long steps, long ticks)
        {
            Assert.AreEqual(
                TimeSpan.FromTicks(ticks), ElapsedTime.Of(steps, 3579545));
        }

        /// <summary>
        /// A count below zero is a time below zero, less the part of a tick
        /// at its end.
        /// </summary>
        /// <param name="steps">The steps.</param>
        /// <param name="ticks">The ticks expected.</param>
        [TestMethod]
        [DataRow(-1L, -2L)]
        [DataRow(-3579545L, -10000000L)]
        [DataRow(-3579546L, -10000002L)]
        public void ACountBelowZeroIsATimeBelowZero(long steps, long ticks)
        {
            Assert.AreEqual(
                TimeSpan.FromTicks(ticks), ElapsedTime.Of(steps, 3579545));
        }

        /// <summary>
        /// With no frequency given, the count is one of the computer's own
        /// clock.
        /// </summary>
        [TestMethod]
        public void TheClockOfTheComputerIsUsed()
        {
            Assert.AreEqual(
                TimeSpan.FromHours(1),
                ElapsedTime.Of(3600 * Stopwatch.Frequency));
        }
    }
}
