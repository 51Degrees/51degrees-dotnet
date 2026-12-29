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

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Keys
{
    /// <summary>
    /// The time limit of one fetch: the token that ends the fetch, and when
    /// that token fires.
    /// </summary>
    internal sealed class FetchLimit
    {
        private readonly TimeSpan _timeout;
        private readonly Func<long> _timestamp;
        private readonly long _started;

        /// <summary>
        /// The token that ends the fetch.
        /// </summary>
        public CancellationToken Token { get; }

        /// <summary>
        /// The part of the fetch that was still running as the token fired,
        /// or null where none was. It can have ended since.
        /// </summary>
        public Task LeftRunning { get; set; }

        /// <summary>
        /// A limit that starts now.
        /// </summary>
        /// <param name="token">
        /// The token that ends the fetch, which fires once the timeout is
        /// over.
        /// </param>
        /// <param name="timeout">
        /// The fetch timeout, or <see cref="Timeout.InfiniteTimeSpan"/> for
        /// none.
        /// </param>
        /// <param name="timestamp">
        /// The clock the limit is measured on, which counts
        /// <see cref="Stopwatch.Frequency"/> to the second.
        /// </param>
        public FetchLimit(
            CancellationToken token,
            TimeSpan timeout,
            Func<long> timestamp)
        {
            Token = token;
            // A CancellationTokenSource counts a timeout in whole
            // milliseconds, and reads -1 as no limit.
            _timeout = (long)timeout.TotalMilliseconds < 0
                ? Timeout.InfiniteTimeSpan
                : timeout;
            _timestamp = timestamp;
            _started = timestamp();
        }

        private FetchLimit(CancellationToken token)
            : this(token, Timeout.InfiniteTimeSpan, Stopwatch.GetTimestamp)
        {
        }

        /// <summary>
        /// The time left of the fetch, which is zero once it is over, or
        /// null where when the token fires is not known.
        /// </summary>
        public TimeSpan? Left
        {
            get
            {
                if (_timeout == Timeout.InfiniteTimeSpan)
                {
                    return null;
                }
                var left = _timeout - ElapsedTime.Of(_timestamp() - _started);
                return left > TimeSpan.Zero ? left : TimeSpan.Zero;
            }
        }

        /// <summary>
        /// The limit of a fetch that only a token ends.
        /// </summary>
        /// <param name="token">The token.</param>
        public static implicit operator FetchLimit(CancellationToken token) =>
            new FetchLimit(token);
    }
}
