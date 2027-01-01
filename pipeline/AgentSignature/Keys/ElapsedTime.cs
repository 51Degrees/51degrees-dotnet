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

using System;
using System.Diagnostics;

namespace FiftyOne.Pipeline.AgentSignature.Keys
{
    /// <summary>
    /// Reads the time between two readings of
    /// <see cref="Stopwatch.GetTimestamp"/>.
    /// </summary>
    internal static class ElapsedTime
    {
        /// <summary>
        /// The time a count of the clock's steps takes.
        /// </summary>
        /// <param name="steps">The later reading less the earlier.</param>
        /// <returns>The time.</returns>
        public static TimeSpan Of(long steps) =>
            Of(steps, Stopwatch.Frequency);

        /// <summary>
        /// The time a count of steps takes on a clock with the frequency.
        /// </summary>
        /// <param name="steps">The later reading less the earlier.</param>
        /// <param name="frequency">The steps in a second.</param>
        /// <returns>The time, less any part of a tick.</returns>
        public static TimeSpan Of(long steps, long frequency)
        {
            // The whole seconds and the rest are converted apart, as a
            // long time multiplied before the division does not fit.
            return TimeSpan.FromTicks(
                steps / frequency * TimeSpan.TicksPerSecond +
                steps % frequency * TimeSpan.TicksPerSecond / frequency);
        }
    }
}
