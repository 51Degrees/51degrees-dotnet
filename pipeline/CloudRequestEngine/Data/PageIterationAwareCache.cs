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

using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Caching;
using System;

namespace FiftyOne.Pipeline.CloudRequestEngine.Data
{
    /// <summary>
    /// The engine's results cache, which neither serves nor stores the
    /// answer to a request carrying a session id, a sequence, a JA4 or
    /// HTTP/2 settings, because the cloud's answer to such a request is
    /// made for one visitor.
    /// <para>
    /// A page iteration carries the session id and the sequence, and the
    /// iteration carrying the browser test answers has to reach the cloud,
    /// which waits for them before it makes a 51Did. A server supplies the
    /// visitor's JA4 and HTTP/2 settings. Such a request always goes to the
    /// cloud, whether or not the cloud lists the key, and every other
    /// request may be cached. <c>CloudRequestEngine.CanCache</c> leaves
    /// out a response made for one visitor.
    /// </para>
    /// </summary>
    internal sealed class PageIterationAwareCache : IFlowCache
    {
        /// <summary>
        /// Evidence names, under any prefix, that mark a request as made
        /// for one visitor. Letter case is ignored.
        /// </summary>
        private static readonly string[] UncachedNames =
        {
            "session-id",
            "sequence",
            "ja4",
            "h2",
        };

        private readonly IFlowCache _inner;

        /// <summary>
        /// Wraps the cache the engine was given.
        /// </summary>
        /// <param name="inner">The cache.</param>
        public PageIterationAwareCache(IFlowCache inner)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        /// <inheritdoc/>
        public IFlowElement FlowElement
        {
            get => _inner.FlowElement;
            set => _inner.FlowElement = value;
        }

        /// <summary>
        /// The cached answer, or null where the request must go to the
        /// cloud.
        /// </summary>
        /// <param name="key">The request.</param>
        /// <returns>The cached answer, or null.</returns>
        public IElementData this[IFlowData key]
            => IsUncached(key) ? null : _inner[key];

        /// <summary>
        /// Stores the answer, unless the request must go to the cloud.
        /// </summary>
        /// <param name="key">The request.</param>
        /// <param name="value">The answer.</param>
        public void Put(IFlowData key, IElementData value)
        {
            if (IsUncached(key) == false)
            {
                _inner.Put(key, value);
            }
        }

        /// <inheritdoc/>
        public void Dispose() => _inner.Dispose();

        /// <summary>
        /// True when the request carries a session id, a sequence, a JA4 or
        /// HTTP/2 settings, under any prefix.
        /// </summary>
        /// <param name="data">The request.</param>
        /// <returns>True if the cache must leave the request alone.</returns>
        internal static bool IsUncached(IFlowData data)
        {
            if (data == null)
            {
                return false;
            }
            foreach (var key in data.GetEvidence().AsDictionary().Keys)
            {
                var separator = key.IndexOf(
                    Core.Constants.EVIDENCE_SEPERATOR,
                    StringComparison.Ordinal);
                var name = separator >= 0 ? key.Substring(separator + 1) : key;
                foreach (var uncached in UncachedNames)
                {
                    if (name.Equals(uncached, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }
}
