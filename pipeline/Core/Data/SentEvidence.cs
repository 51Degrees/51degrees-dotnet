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

namespace FiftyOne.Pipeline.Core.Data
{
    /// <summary>
    /// What the Cloud Request Engine and usage sharing leave out of the
    /// headers they send, whatever their configuration. Authorization and
    /// Proxy-Authorization are never sent, and Referer is sent without its
    /// query string. The evidence itself is not changed, so every other
    /// element reads the whole values.
    /// </summary>
    /// <remarks>
    /// A key such as "header.referer" is matched whole, or after another
    /// prefix, because a header that one Pipeline sends to another can
    /// arrive as "query.header.referer". Letter case is ignored. Evidence
    /// with the same name under another prefix is sent as it is.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/usage-sharing-element.md#what-is-never-shared">Specification</see>
    /// </remarks>
    internal static class SentEvidence
    {
        /// <summary>
        /// The keys of the headers that are never sent.
        /// </summary>
        private static readonly string[] NeverSentKeys =
        {
            "header.authorization",
            "header.proxy-authorization",
        };

        /// <summary>
        /// The query keys that name a part of a request, which is what the
        /// agent signature element reads. Only the header or the request
        /// line is sent under one of these names.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/advertize-accepted-evidence.md#passing-evidence-on">Specification</see>
        /// </summary>
        private static readonly HashSet<string> RequestKeys =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "query.signature",
                "query.signature-input",
                "query.signature-agent",
                "query.host",
                "query.protocol",
                "query.request-method",
                "query.request-path",
                "query.request-query",
            };

        private const string RefererKey = "header.referer";

        /// <summary>
        /// The character that ends the part of Referer that is sent, being
        /// the start of its query string.
        /// </summary>
        private const char RefererEnd = '?';

        /// <summary>
        /// True if evidence with the key is never sent.
        /// </summary>
        /// <param name="key">The evidence key.</param>
        /// <returns>True if the evidence must not be sent.</returns>
        internal static bool IsNeverSent(string key)
        {
            foreach (var header in NeverSentKeys)
            {
                if (IsHeader(key, header))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// True if the whole key is one of the query keys that name a part
        /// of a request. The Cloud Request Engine, usage sharing, and the
        /// JavaScript Builder never pass these on, even where a Flow Element
        /// accepts them.
        /// </summary>
        /// <param name="key">The evidence key.</param>
        /// <returns>True if the evidence must not be passed on.</returns>
        internal static bool IsRequestKey(string key) =>
            RequestKeys.Contains(key);

        /// <summary>
        /// The value to send. Referer is cut from its first '?',
        /// whether or not it is a valid address, so one with nothing before
        /// it is sent empty. Any other value is returned as it is.
        /// </summary>
        /// <param name="key">The evidence key.</param>
        /// <param name="value">The evidence value.</param>
        /// <returns>The value to send.</returns>
        internal static object Value(string key, object value)
        {
            if (value == null || IsHeader(key, RefererKey) == false)
            {
                return value;
            }
            var text = value.ToString();
            var end = text.IndexOf(RefererEnd);
            return end < 0 ? text : text.Substring(0, end);
        }

        /// <summary>
        /// True if the key is the header's, or ends with a separator and the
        /// header's.
        /// </summary>
        private static bool IsHeader(string key, string header)
        {
            var start = key.Length - header.Length;
            return key.EndsWith(header, StringComparison.OrdinalIgnoreCase) &&
                (start == 0 || string.CompareOrdinal(
                    key,
                    start - Constants.EVIDENCE_SEPERATOR.Length,
                    Constants.EVIDENCE_SEPERATOR,
                    0,
                    Constants.EVIDENCE_SEPERATOR.Length) == 0);
        }
    }
}
