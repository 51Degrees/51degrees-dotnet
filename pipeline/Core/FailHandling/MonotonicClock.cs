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

namespace FiftyOne.Pipeline.Core.FailHandling
{
    /// <summary>
    /// Measures how long ago something happened. The time of day moves when
    /// the clocks change for daylight saving, or when the computer's clock
    /// is corrected, and this does not. On some systems it stops while the
    /// computer sleeps, so a period can then last longer, never shorter.
    /// </summary>
    internal static class MonotonicClock
    {
        private static readonly Stopwatch _watch = Stopwatch.StartNew();

        /// <summary>
        /// The time since a fixed moment in the life of this process.
        /// </summary>
        internal static TimeSpan Now() => _watch.Elapsed;

        /// <summary>
        /// The moment that is a number of seconds after another, or the
        /// latest moment there is where the sum does not fit.
        /// </summary>
        internal static TimeSpan After(TimeSpan moment, double seconds)
        {
            return seconds >= (TimeSpan.MaxValue - moment).TotalSeconds
                ? TimeSpan.MaxValue
                : moment + TimeSpan.FromSeconds(seconds);
        }
    }
}
