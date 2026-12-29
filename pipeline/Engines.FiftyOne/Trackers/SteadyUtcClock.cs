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

using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using System;

namespace FiftyOne.Pipeline.Engines.FiftyOne.Trackers
{
    /// <summary>
    /// Gives the UTC time it was when the clock was made plus the time that
    /// has passed since, so that an interval between two times is right
    /// even if the computer's clock is set back or forward in between. On
    /// some systems the time a computer sleeps is not counted, so an
    /// interval can then be longer than it should be, never shorter.
    /// </summary>
    internal sealed class SteadyUtcClock
    {
        /// <summary>
        /// The clock to use outside tests.
        /// </summary>
        internal static readonly SteadyUtcClock Default =
            new SteadyUtcClock(
                () => DateTime.UtcNow,
                () => ShareUsageBackOff.Now);

        private readonly Func<TimeSpan> _elapsed;
        private readonly TimeSpan _startElapsed;
        private readonly DateTime _startUtc;

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="utcNow">
        /// Gives the time on the computer's clock. Read once, here.
        /// </param>
        /// <param name="elapsed">
        /// Gives the time that has passed since some fixed moment.
        /// </param>
        internal SteadyUtcClock(
            Func<DateTime> utcNow,
            Func<TimeSpan> elapsed)
        {
            _elapsed = elapsed;
            _startUtc = utcNow();
            _startElapsed = elapsed();
        }

        /// <summary>
        /// The UTC time now.
        /// </summary>
        internal DateTime UtcNow => _startUtc + (_elapsed() - _startElapsed);
    }
}
