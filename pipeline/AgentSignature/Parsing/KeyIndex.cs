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

namespace FiftyOne.Pipeline.AgentSignature.Parsing
{
    /// <summary>
    /// Finds an entry of a list by its key. A short list is read through,
    /// and a longer one has an index.
    /// </summary>
    /// <remarks>
    /// This changes as entries are added, so it is held in a field or a
    /// local variable and never copied.
    /// </remarks>
    /// <typeparam name="T">The type of an entry.</typeparam>
    internal struct KeyIndex<T>
    {
        /// <summary>
        /// The most entries that are read through.
        /// </summary>
        private const int ReadThrough = 8;

        private Dictionary<string, int> _places;

        /// <summary>
        /// Find where a key is in a list. Every entry of the list was added
        /// through <see cref="Add"/>, so no two have the same key.
        /// </summary>
        /// <param name="entries">The list.</param>
        /// <param name="keyOf">Gives the key of an entry.</param>
        /// <param name="key">The key to find.</param>
        /// <param name="comparer">What compares the keys.</param>
        /// <returns>The place of the entry, or -1 for none.</returns>
        public int Find(
            List<T> entries,
            Func<T, string> keyOf,
            string key,
            IEqualityComparer<string> comparer)
        {
            if (entries.Count <= ReadThrough)
            {
                for (var i = 0; i < entries.Count; i++)
                {
                    if (comparer.Equals(keyOf(entries[i]), key))
                    {
                        return i;
                    }
                }
                return -1;
            }
            if (_places == null)
            {
                _places = new Dictionary<string, int>(comparer);
                for (var i = 0; i < entries.Count; i++)
                {
                    _places.Add(keyOf(entries[i]), i);
                }
            }
            return _places.TryGetValue(key, out var place) ? place : -1;
        }

        /// <summary>
        /// Add an entry at the end of a list, or in the place of the one
        /// with the same key, which RFC 8941 sections 4.2.2 and 4.2.3.2 ask
        /// for in a Dictionary and in Parameters.
        /// </summary>
        /// <param name="entries">The list.</param>
        /// <param name="keyOf">Gives the key of an entry.</param>
        /// <param name="entry">The entry.</param>
        /// <param name="comparer">What compares the keys.</param>
        public void Add(
            List<T> entries,
            Func<T, string> keyOf,
            T entry,
            IEqualityComparer<string> comparer)
        {
            var key = keyOf(entry);
            var place = Find(entries, keyOf, key, comparer);
            if (place >= 0)
            {
                entries[place] = entry;
                return;
            }
            _places?.Add(key, entries.Count);
            entries.Add(entry);
        }
    }
}
