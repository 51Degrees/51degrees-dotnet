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
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace FiftyOne.Pipeline.AgentSignature.Keys
{
    /// <summary>
    /// The items a warning was written for in the current period, such as the
    /// addresses that could not be fetched. An item is warned of once in a
    /// period, and a limited number of them are. Both start again with the
    /// next period, so a fault that lasts does not go quiet for as long as
    /// the process runs.
    /// </summary>
    internal sealed class WarnedItems
    {
        /// <summary>
        /// The most items warned of in one period.
        /// </summary>
        internal const int MAXIMUM_ITEMS = 1000;

        /// <summary>
        /// The length of a period, in minutes.
        /// </summary>
        internal const int PERIOD_MINUTES = 60;

        private static readonly long Period =
            PERIOD_MINUTES * 60 * Stopwatch.Frequency;

        private readonly Func<long> _timestamp;
        private readonly HashSet<string> _items =
            new HashSet<string>(StringComparer.Ordinal);
        private long _started;

        /// <summary>
        /// Construct an empty set.
        /// </summary>
        /// <param name="timestamp">
        /// A clock that does not go backward and counts
        /// <see cref="Stopwatch.Frequency"/> to the second, or null for
        /// <see cref="Stopwatch.GetTimestamp"/>. Setting the system clock
        /// then neither ends a period nor makes one longer.
        /// </param>
        public WarnedItems(Func<long> timestamp)
        {
            _timestamp = timestamp ?? Stopwatch.GetTimestamp;
        }

        /// <summary>
        /// Take one of the period's warnings for an item.
        /// </summary>
        /// <param name="item">
        /// The item, of which no more than a short text is remembered.
        /// </param>
        /// <returns>
        /// True where the item is to be warned of. False where it was
        /// already in this period, or no warning is left in it.
        /// </returns>
        public bool TryTake(string item)
        {
            var kept = Shorten(item);
            lock (_items)
            {
                // Read inside the lock, so that no caller brings a time from
                // before the period another has just started.
                var now = _timestamp();
                // A period starts with the first item warned of in it.
                if (_items.Count == 0 || now - _started >= Period)
                {
                    _items.Clear();
                    _started = now;
                }
                return _items.Count < MAXIMUM_ITEMS &&
                    _items.Add(kept);
            }
        }

        /// <summary>
        /// The item itself where it is short, and otherwise its SHA-256
        /// hash. A request chooses the item, and one can be thousands of
        /// characters long. Two long ones that differ stay apart.
        /// </summary>
        private static string Shorten(string item)
        {
            if (item.Length <= LogText.MAXIMUM_CHARACTERS)
            {
                return item;
            }
            using (var hash = SHA256.Create())
            {
                return Convert.ToBase64String(
                    hash.ComputeHash(Encoding.UTF8.GetBytes(item)));
            }
        }
    }
}
