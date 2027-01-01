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

using FiftyOne.Pipeline.Core.Data;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FiftyOne.Pipeline.CloudRequestEngine.Data
{
    /// <summary>
    /// The evidence keys the cloud service lists, but for the headers the
    /// engine never sends, plus every query and cookie key whose name
    /// starts <c>51D_</c>.
    /// <para>
    /// The page script stores what its snippets work out under names that
    /// start <c>51D_</c>, and posts them back with the session id and the
    /// sequence on the next iteration. Some snippets, such as the browser
    /// tests, pick a new name after the prefix each time they are served,
    /// so no list the cloud gives can hold every name. The cloud service
    /// reads any such name, so the engine accepts them all, and a web
    /// integration then copies them from the request into evidence.
    /// </para>
    /// <para>
    /// <see cref="EvidenceKeyFilterWhitelist.Whitelist"/> holds only the keys
    /// the cloud listed and the engine sends, so the discovery results hold
    /// those keys alone. The results cache key holds the name of every key
    /// this filter accepts, and the value as the engine sends it, and the
    /// cache leaves alone a request carrying a key that is not listed and has
    /// a listed or <c>51D_</c> name (see <c>PageIterationAwareCache</c>).
    /// </para>
    /// </summary>
    internal sealed class CloudEvidenceKeyFilter :
        EvidenceKeyFilterWhitelist, IEvidenceValueFilter
    {
        /// <summary>
        /// The start of the name of every value the page script stores.
        /// </summary>
        internal const string StoredValuePrefix = "51D_";

        /// <summary>
        /// The prefixes the page script's values arrive under: posted
        /// fields as query, and stored values the browser sends as cookies.
        /// </summary>
        private static readonly string[] StoredValueSources =
        {
            Core.Constants.EVIDENCE_QUERY_PREFIX
                + Core.Constants.EVIDENCE_SEPERATOR,
            Core.Constants.EVIDENCE_COOKIE_PREFIX
                + Core.Constants.EVIDENCE_SEPERATOR,
        };

        /// <summary>
        /// Creates the filter from the keys the cloud service listed.
        /// </summary>
        /// <param name="cloudKeys">The listed keys.</param>
        public CloudEvidenceKeyFilter(List<string> cloudKeys)
            : base(Sent(cloudKeys), StringComparer.OrdinalIgnoreCase)
        {
            Listed = new EvidenceKeyFilterWhitelist(
                cloudKeys, StringComparer.OrdinalIgnoreCase);
            _listedNames = new HashSet<string>(
                cloudKeys.Select(NameOf), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The keys without those the engine never sends.
        /// </summary>
        private static List<string> Sent(List<string> keys) =>
            keys.Where(key => SentEvidence.IsNeverSent(key) == false)
                .ToList();

        /// <summary>
        /// The keys the cloud service listed, and no others.
        /// </summary>
        public EvidenceKeyFilterWhitelist Listed { get; }

        /// <summary>
        /// The names of the listed keys, without their prefixes.
        /// </summary>
        private readonly HashSet<string> _listedNames;

        /// <summary>
        /// True when the cloud listed the key's name under any prefix, or the
        /// name starts <c>51D_</c>. Letter case is ignored.
        /// </summary>
        /// <param name="key">The evidence key.</param>
        /// <returns>True for such a name.</returns>
        internal bool HasListedName(string key)
        {
            var name = NameOf(key);
            return _listedNames.Contains(name) || name.StartsWith(
                StoredValuePrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static string NameOf(string key) =>
            key.Substring(key.IndexOf(
                Core.Constants.EVIDENCE_SEPERATOR,
                StringComparison.Ordinal) + 1);

        /// <summary>
        /// True for a listed key or a page script's stored value.
        /// </summary>
        /// <param name="key">The evidence key.</param>
        /// <returns>True if the engine accepts the key.</returns>
        public override bool Include(string key)
            => base.Include(key) || IsStoredValue(key);

        /// <inheritdoc/>
        /// <remarks>
        /// True for the prefixes of the listed keys and of the page
        /// script's stored values.
        /// </remarks>
        public override bool MightIncludeAny(string prefix)
            => ListMightIncludeAny(prefix) || IsStoredValueSource(prefix);

        /// <inheritdoc/>
        /// <remarks>
        /// True for a listed key, and for any query or cookie name that
        /// starts <c>51D_</c>. That takes in the bare name <c>51D_</c>, which
        /// <see cref="Include(string)"/> then leaves out. A null name throws
        /// an <see cref="ArgumentNullException"/>.
        /// </remarks>
        public override bool MightInclude(string prefix, string name)
            => ListMightInclude(prefix, name) ||
                (IsStoredValueSource(prefix) &&
                name.StartsWith(
                    StoredValuePrefix, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// True for a prefix that a page script's values arrive under.
        /// </summary>
        private static bool IsStoredValueSource(string prefix)
        {
            foreach (var source in StoredValueSources)
            {
                if (source.Equals(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The listed key's order, or for a stored value that is not listed,
        /// one after the last listed key.
        /// </summary>
        /// <param name="key">The evidence key.</param>
        /// <returns>The order, or null if the key is not accepted.</returns>
        public override int? Order(string key)
        {
            var order = base.Order(key);
            if (order.HasValue == false && IsStoredValue(key))
            {
                order = Whitelist.Count;
            }
            return order;
        }

        /// <inheritdoc/>
        public object UsedValue(string key, object value) =>
            SentEvidence.Value(key, value);

        /// <summary>
        /// True when the key is a query or cookie key whose name starts
        /// <c>51D_</c> and goes on after it. Letter case is ignored.
        /// </summary>
        /// <param name="key">The evidence key.</param>
        /// <returns>True for a page script's stored value.</returns>
        internal static bool IsStoredValue(string key)
        {
            if (key == null)
            {
                return false;
            }
            foreach (var source in StoredValueSources)
            {
                if (key.Length > source.Length + StoredValuePrefix.Length &&
                    key.StartsWith(source, StringComparison.OrdinalIgnoreCase) &&
                    string.Compare(
                        key, source.Length,
                        StoredValuePrefix, 0, StoredValuePrefix.Length,
                        StringComparison.OrdinalIgnoreCase) == 0)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
