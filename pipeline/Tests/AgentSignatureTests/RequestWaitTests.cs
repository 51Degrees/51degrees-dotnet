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

using FiftyOne.Pipeline.AgentSignature.FlowElement;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.Threading;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The one wait budget a request shares between every fetch it waits
    /// on.
    /// </summary>
    [TestClass]
    public class RequestWaitTests
    {
        private static readonly TimeSpan Budget = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan Part = TimeSpan.FromSeconds(4);

        private long _time = 5;

        /// <summary>
        /// An infinite budget stays infinite, so a request configured to
        /// wait without a limit still does. That's Timeout.InfiniteTimeSpan,
        /// or -1.5 ms, which a wait in whole milliseconds reads the same.
        /// </summary>
        /// <param name="ticks">The budget, in ticks.</param>
        [TestMethod]
        [DataRow(-10000L)]
        [DataRow(-15000L)]
        public void AnInfiniteBudgetStaysInfinite(long ticks)
        {
            var wait = new RequestWait(TimeSpan.FromTicks(ticks), () => _time);
            Assert.AreEqual(Timeout.InfiniteTimeSpan, wait.Remaining());
            Pass(Part);
            Assert.AreEqual(Timeout.InfiniteTimeSpan, wait.Remaining());
            Assert.IsNull(wait.Waited());
        }

        /// <summary>
        /// The clock starts when the request first waits, not when the
        /// wait is made, so time spent before the first fetch, such as
        /// parsing the headers, isn't taken from the budget.
        /// </summary>
        [TestMethod]
        public void TheClockStartsAtTheFirstWait()
        {
            var wait = new RequestWait(Budget, () => _time);
            Pass(Part);
            Assert.AreEqual(Budget, wait.Remaining());
        }

        /// <summary>
        /// What's left goes down as time passes, and never below zero once
        /// the budget is spent.
        /// </summary>
        [TestMethod]
        public void WhatIsLeftFallsToZeroAndNoFurther()
        {
            var wait = new RequestWait(Budget, () => _time);
            Assert.AreEqual(Budget, wait.Remaining());
            Pass(Part);
            Assert.AreEqual(Budget - Part, wait.Remaining());
            Pass(Budget - Part);
            Assert.AreEqual(TimeSpan.Zero, wait.Remaining());
            Pass(Part);
            Assert.AreEqual(TimeSpan.Zero, wait.Remaining());
        }

        /// <summary>
        /// The time a wait has taken is counted from when that wait was
        /// asked for, also where it goes past the budget.
        /// </summary>
        [TestMethod]
        public void EachWaitIsCountedFromItsOwnStart()
        {
            var wait = new RequestWait(Budget, () => _time);
            wait.Remaining();
            Pass(Part);
            Assert.AreEqual(Part, wait.Waited());
            wait.Remaining();
            Assert.AreEqual(TimeSpan.Zero, wait.Waited());
            Pass(Budget);
            Assert.AreEqual(Budget, wait.Waited());
        }

        /// <summary>
        /// Where no wait was asked for, none has taken any time.
        /// </summary>
        [TestMethod]
        public void NoWaitAskedForTookNoTime()
        {
            var wait = new RequestWait(Budget, () => _time);
            Pass(Part);
            Assert.AreEqual(TimeSpan.Zero, wait.Waited());
        }

        private void Pass(TimeSpan time) =>
            _time += (long)time.TotalSeconds * Stopwatch.Frequency;
    }
}
