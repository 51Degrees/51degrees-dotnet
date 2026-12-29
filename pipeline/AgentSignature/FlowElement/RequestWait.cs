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

using FiftyOne.Pipeline.AgentSignature.Keys;
using System;
using System.Diagnostics;
using System.Threading;

namespace FiftyOne.Pipeline.AgentSignature.FlowElement
{
    /// <summary>
    /// The one wait budget a request has for every fetch it waits on, the
    /// key directory, the agent card and each of its signatures. The clock
    /// starts at the request's first wait, and each wait is given what is
    /// left, so a request never waits longer than the budget in all.
    /// </summary>
    internal sealed class RequestWait
    {
        private readonly TimeSpan _budget;

        private readonly Func<long> _timestamp;

        private long? _started;

        private long? _asked;

        /// <summary>
        /// Make the wait for one request.
        /// </summary>
        /// <param name="budget">The request's whole wait budget.</param>
        /// <param name="timestamp">
        /// The clock, which the tests replace, or null for
        /// <see cref="Stopwatch.GetTimestamp"/>.
        /// </param>
        public RequestWait(TimeSpan budget, Func<long> timestamp = null)
        {
            _budget = budget;
            _timestamp = timestamp ?? Stopwatch.GetTimestamp;
        }

        /// <summary>
        /// What is left of the budget, starting the clock the first time it
        /// is asked, which is when the request starts to wait.
        /// </summary>
        /// <returns>
        /// The time left, never less than zero, or an infinite time where
        /// the budget is infinite.
        /// </returns>
        public TimeSpan Remaining()
        {
            if (NoLimit)
            {
                return Timeout.InfiniteTimeSpan;
            }
            var now = _timestamp();
            _asked = now;
            if (_started == null)
            {
                _started = now;
            }
            var left = _budget - ElapsedTime.Of(now - _started.Value);
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }

        /// <summary>
        /// How long the wait that <see cref="Remaining"/> was last asked for
        /// has taken.
        /// </summary>
        /// <returns>
        /// The time, which is zero where no wait was asked for, or null
        /// where the budget is infinite.
        /// </returns>
        public TimeSpan? Waited()
        {
            if (NoLimit)
            {
                return null;
            }
            return _asked == null
                ? TimeSpan.Zero
                : ElapsedTime.Of(_timestamp() - _asked.Value);
        }

        // The waits take whole milliseconds, and -1 there means no limit, so
        // -1.5 ms is as infinite as Timeout.InfiniteTimeSpan.
        private bool NoLimit =>
            (int)_budget.TotalMilliseconds == Timeout.Infinite;
    }
}
