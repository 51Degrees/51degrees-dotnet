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
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Keys
{
    /// <summary>
    /// The places for requests that wait on a fetch. A request holds its
    /// thread while it waits, so the number of places is the number of
    /// threads the element can hold at once.
    /// </summary>
    internal sealed class WaitPlaces
    {
        /// <summary>
        /// The fewest places there are by default.
        /// </summary>
        internal const int MINIMUM_DEFAULT = 2;

        /// <summary>
        /// The number of places by default, which is half the processors, and
        /// at least <see cref="MINIMUM_DEFAULT"/>.
        /// </summary>
        internal static readonly int DefaultCount =
            Math.Max(MINIMUM_DEFAULT, Environment.ProcessorCount / 2);

        private readonly SemaphoreSlim _free;

        /// <summary>
        /// Construct the places.
        /// </summary>
        /// <param name="count">The number of places, at least one.</param>
        public WaitPlaces(int count)
        {
            _free = new SemaphoreSlim(count, count);
        }

        /// <summary>
        /// Wait for a task, as <see cref="Task.Wait(int, CancellationToken)"/>
        /// does, in a place of its own. Where no place is free this returns
        /// at once.
        /// </summary>
        /// <param name="task">The task.</param>
        /// <param name="milliseconds">
        /// The longest to wait, or -1 for no limit.
        /// </param>
        /// <param name="token">Cancels the wait.</param>
        /// <returns>
        /// True where the task has finished, or false where the time ran out
        /// or no place was free.
        /// </returns>
        public bool Wait(Task task, int milliseconds, CancellationToken token)
        {
            if (task.IsCompleted || milliseconds == 0)
            {
                // This holds no thread, so it needs no place.
                return task.Wait(milliseconds, token);
            }
            if (_free.Wait(0) == false)
            {
                return false;
            }
            try
            {
                return task.Wait(milliseconds, token);
            }
            finally
            {
                _free.Release();
            }
        }
    }
}
