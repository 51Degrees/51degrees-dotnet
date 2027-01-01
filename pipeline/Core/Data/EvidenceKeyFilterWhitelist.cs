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
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace FiftyOne.Pipeline.Core.Data
{
    /// <summary>
    /// This evidence filter will only include keys that are in a list
    /// that is specified at construction time.
    /// </summary>
    /// <remarks>
    /// Keys the comparer finds equal are one key. The lowest order among
    /// them is kept, and <see cref="Whitelist"/> reports the first spelling
    /// met. For a dictionary that is its enumeration order, which .NET does
    /// not guarantee.
    /// </remarks>
    public class EvidenceKeyFilterWhitelist : IEvidenceKeyPrefixFilter
    {
#pragma warning disable CA1051 // Do not declare visible instance fields
        // Extending classes can make direct use of these fields.

        /// <summary>
        /// The dictionary containing all keys to be included by the filter
        /// and the order of precedence.
        /// </summary>
        protected Dictionary<string, int> _inclusionList;
        /// <summary>
        /// The equality comparer that is used to determine if a supplied
        /// string key is in the inclusion list or not.
        /// By default, a case insensitive comparison is used.
        /// </summary>
        protected IEqualityComparer<string> _comparer = 
            StringComparer.OrdinalIgnoreCase;
#pragma warning restore CA1051 // Do not declare visible instance fields

        /// <summary>
        /// The names in the inclusion list, made the first time they are
        /// needed and again where a derived class has replaced the list or
        /// changed how many keys it has.
        /// </summary>
        private volatile Names _names;

        /// <summary>
        /// Get the keys in the inclusion list as a read only dictionary.
        /// </summary>
        public IReadOnlyDictionary<string, int> Whitelist
        {
            get
            {
                return new ReadOnlyDictionary<string, int>(_inclusionList);
            }
        }

        /// <summary>
        /// Get the equality comparer that is used to determine if a supplied
        /// string key is in the inclusion list or not.
        /// </summary>
        public IEqualityComparer<string> Comparer => _comparer;

        /// <summary>
        /// Constructor
        /// The filter will be case-insensitive. For a case-sensitive filter
        /// use the overload that takes an <see cref="IEqualityComparer{T}"/>.
        /// </summary>
        /// <param name="inclusionList">
        /// The list of evidence keys that is filter will include.
        /// By default, all keys will have the same order of precedence.
        /// </param>
        public EvidenceKeyFilterWhitelist(List<string> inclusionList)
        {
            PopulateFromList(inclusionList);
        }

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="inclusionList">
        /// The list of evidence keys that is filter will include.
        /// By default, all keys will have the same order of precedence.
        /// </param>
        /// <param name="comparer">
        /// Comparator to use when comparing the keys.
        /// </param>
        public EvidenceKeyFilterWhitelist(
            List<string> inclusionList,
            IEqualityComparer<string> comparer)
        {
            _comparer = comparer;
            PopulateFromList(inclusionList);
        }

        /// <summary>
        /// Constructor
        /// The filter will be case-insensitive. For a case-sensitive filter
        /// use the overload that takes an <see cref="IEqualityComparer{T}"/>.
        /// </summary>
        /// <param name="inclusionList">
        /// The dictionary of evidence keys that is filter will include.
        /// The order of precedence of each key is given by the value of
        /// the key/value pair.
        /// </param>
        public EvidenceKeyFilterWhitelist(Dictionary<string, int> inclusionList)
        {
            PopulateFromDictionary(inclusionList);
        }

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="inclusionList">
        /// The dictionary of evidence keys that is filter will include.
        /// The order of precedence of each key is given by the value of
        /// the key/value pair.
        /// </param>
        /// <param name="comparer">
        /// Comparator to use when comparing the keys.
        /// </param>
        public EvidenceKeyFilterWhitelist(
            Dictionary<string, int> inclusionList,
            IEqualityComparer<string> comparer)
        {
            _comparer = comparer;
            PopulateFromDictionary(inclusionList);
        }


        private void PopulateFromList(List<string> inclusionList)
        {
            PopulateFromEntries(inclusionList.Select(key =>
                new KeyValuePair<string, int>(key, 0)));
        }

        private void PopulateFromDictionary(Dictionary<string, int> inclusionList)
        {
            PopulateFromEntries(inclusionList);
        }

        /// <summary>
        /// Groups keys the comparer finds equal; see the class remarks.
        /// </summary>
        private void PopulateFromEntries(
            IEnumerable<KeyValuePair<string, int>> entries)
        {
            _inclusionList = entries
                .GroupBy(entry => entry.Key, _comparer)
                .ToDictionary(
                    group => group.First().Key,
                    group => group.Min(entry => entry.Value),
                    _comparer);
        }

        /// <summary>
        /// Check if the specified evidence key is included by this filter.
        /// </summary>
        /// <param name="key">
        /// The key to check
        /// </param>
        /// <returns>
        /// True if the key is included and false if not.
        /// </returns>
        public virtual bool Include(string key)
        {
            return _inclusionList.ContainsKey(key);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Answered from the inclusion list as
        /// <see cref="ListMightIncludeAny(string)"/> does. The answer is
        /// always true for a derived class that does not override this,
        /// because its <see cref="Include(string)"/> can include other keys.
        /// </remarks>
        public virtual bool MightIncludeAny(string prefix)
        {
            return IsDerived || ListMightIncludeAny(prefix);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Always true for a derived class that does not override this, as
        /// for <see cref="MightIncludeAny(string)"/>.
        /// </remarks>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the name is null.
        /// </exception>
        public virtual bool MightInclude(string prefix, string name)
        {
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }
            return IsDerived || ListMightInclude(prefix, name);
        }

        /// <summary>
        /// Check if the inclusion list might have a key that starts with the
        /// prefix. A derived class can answer
        /// <see cref="MightIncludeAny(string)"/> with this and the other
        /// keys that its <see cref="Include(string)"/> includes.
        /// </summary>
        /// <remarks>
        /// The answer is false where the list has no keys. Otherwise it is
        /// true where the list cannot tell, being for a comparer other than
        /// <see cref="StringComparer.OrdinalIgnoreCase"/>, which can find
        /// keys equal when their parts are not, and for a prefix that does
        /// not end at its first separator.
        /// <para>
        /// This knows only the list. A derived class that includes other
        /// keys has to answer true for their prefixes and names as well, in
        /// both methods, or a web integration can leave those keys out.
        /// </para>
        /// <para>
        /// A class derived from <see cref="EvidenceKeyFilterAggregator"/>
        /// cannot answer with this, because the filters added to it can
        /// include keys that its list does not have.
        /// </para>
        /// <para>
        /// Keys can be added to the list later, but one key must not be
        /// swapped for another after this is first called.
        /// </para>
        /// </remarks>
        /// <param name="prefix">
        /// The start of the keys with its separator, such as 'query.'.
        /// </param>
        /// <returns>
        /// False if no key in the list starts with the prefix.
        /// </returns>
        protected bool ListMightIncludeAny(string prefix)
        {
            return _inclusionList.Count > 0 &&
                (ListCanTell(prefix) == false ||
                NamesByPrefix().ContainsKey(prefix));
        }

        /// <summary>
        /// Check if the inclusion list might have the key made of the prefix
        /// followed by the name. A derived class can answer
        /// <see cref="MightInclude(string, string)"/> with this and the
        /// other keys that its <see cref="Include(string)"/> includes.
        /// </summary>
        /// <remarks>
        /// What <see cref="ListMightIncludeAny(string)"/> says of the list,
        /// and of the classes that can use it, is true of this as well.
        /// </remarks>
        /// <param name="prefix">
        /// The start of the key with its separator, such as 'header.'.
        /// </param>
        /// <param name="name">
        /// The rest of the key, such as 'user-agent'.
        /// </param>
        /// <returns>
        /// False if the key is not in the list.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the name is null.
        /// </exception>
        protected bool ListMightInclude(string prefix, string name)
        {
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }
            return _inclusionList.Count > 0 &&
                (ListCanTell(prefix) == false ||
                (NamesByPrefix().TryGetValue(prefix, out var names) &&
                names.Contains(name)));
        }

        /// <summary>
        /// True for a derived class, whose <see cref="Include(string)"/> can
        /// include keys that are not in the list.
        /// </summary>
        private bool IsDerived =>
            GetType() != typeof(EvidenceKeyFilterWhitelist);

        /// <summary>
        /// True where the inclusion list can tell whether it has a key from
        /// the parts of the key.
        /// </summary>
        private bool ListCanTell(string prefix) =>
            _inclusionList.Comparer == StringComparer.OrdinalIgnoreCase &&
            string.IsNullOrEmpty(prefix) == false &&
            PrefixLength(prefix) == prefix.Length;

        /// <summary>
        /// The length of the key's prefix with its separator, or zero if
        /// the key has no separator.
        /// </summary>
        private static int PrefixLength(string key)
        {
            var separator = key.IndexOf(
                Constants.EVIDENCE_SEPERATOR, StringComparison.Ordinal);
            return separator < 0 ?
                0 : separator + Constants.EVIDENCE_SEPERATOR.Length;
        }

        private Dictionary<string, HashSet<string>> NamesByPrefix()
        {
            var result = _names;
            if (result == null || result.AreOf(_inclusionList) == false)
            {
                result = new Names(_inclusionList);
                _names = result;
            }
            return result.ByPrefix;
        }

        /// <summary>
        /// The names in a list under each prefix with its separator. A key
        /// with no separator is left out, because no prefix starts it.
        /// </summary>
        private sealed class Names
        {
            private readonly Dictionary<string, int> _list;
            private readonly int _count;

            internal Names(Dictionary<string, int> list)
            {
                _list = list;
                _count = list.Count;
                ByPrefix = new Dictionary<string, HashSet<string>>(
                    list.Comparer);
                foreach (var key in list.Keys)
                {
                    var length = PrefixLength(key);
                    if (length > 0)
                    {
                        var prefix = key.Substring(0, length);
                        if (ByPrefix.TryGetValue(
                            prefix, out var names) == false)
                        {
                            names = new HashSet<string>(list.Comparer);
                            ByPrefix.Add(prefix, names);
                        }
                        names.Add(key.Substring(length));
                    }
                }
            }

            internal Dictionary<string, HashSet<string>> ByPrefix { get; }

            /// <summary>
            /// True if these are the names of the list as it is now.
            /// </summary>
            internal bool AreOf(Dictionary<string, int> list) =>
                ReferenceEquals(_list, list) && _count == list.Count;
        }

        /// <summary>
        /// Get the order of precedence of the specified key
        /// </summary>
        /// <param name="key">
        /// The key to check
        /// </param>
        /// <returns>
        /// The order, where lower values indicate a higher order of 
        /// precedence. 
        /// Null if the key is not in the inclusion list.
        /// </returns>
        public virtual int? Order(string key)
        {
            int? result = 0;
            int temp;
            if(_inclusionList.TryGetValue(key, out temp) == false)
            {
                result = null;
            }
            else
            {
                result = temp;
            }
            return result;
        }
    }
}
