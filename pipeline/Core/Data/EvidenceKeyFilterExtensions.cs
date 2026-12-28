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

namespace FiftyOne.Pipeline.Core.Data
{
    /// <summary>
    /// Asks any <see cref="IEvidenceKeyFilter"/> the questions of
    /// <see cref="IEvidenceKeyPrefixFilter"/>. The answer is true for a
    /// filter that does not implement it.
    /// </summary>
    public static class EvidenceKeyFilterExtensions
    {
        /// <summary>
        /// Check if the filter might include any key that starts with the
        /// prefix.
        /// </summary>
        /// <param name="filter">The filter to ask.</param>
        /// <param name="prefix">
        /// The start of the keys with its separator, such as 'query.'.
        /// </param>
        /// <returns>
        /// False if no key that starts with the prefix is included.
        /// </returns>
        public static bool MightIncludeAny(
            this IEvidenceKeyFilter filter,
            string prefix) =>
            !(filter is IEvidenceKeyPrefixFilter prefixFilter) ||
            prefixFilter.MightIncludeAny(prefix);

        /// <summary>
        /// Check if the filter might include the key made of the prefix
        /// followed by the name.
        /// </summary>
        /// <param name="filter">The filter to ask.</param>
        /// <param name="prefix">
        /// The start of the key with its separator, such as 'header.'.
        /// </param>
        /// <param name="name">
        /// The rest of the key, such as 'user-agent'. It must not be null,
        /// and is empty where the request's value has no name.
        /// </param>
        /// <returns>
        /// False if the key is not included.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the name is null.
        /// </exception>
        public static bool MightInclude(
            this IEvidenceKeyFilter filter,
            string prefix,
            string name)
        {
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }
            return !(filter is IEvidenceKeyPrefixFilter prefixFilter) ||
                prefixFilter.MightInclude(prefix, name);
        }
    }
}
