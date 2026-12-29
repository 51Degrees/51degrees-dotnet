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

namespace FiftyOne.Pipeline.Core.Data
{
    /// <summary>
    /// An <see cref="IEvidenceKeyFilter"/> whose element uses only part of
    /// some of the values it accepts, so that a cache key made with the
    /// filter does not depend on the rest. A filter that is not one of
    /// these uses every value whole.
    /// </summary>
    internal interface IEvidenceValueFilter
    {
        /// <summary>
        /// The part of the value that is used.
        /// </summary>
        /// <param name="key">
        /// The evidence key, which the filter includes.
        /// </param>
        /// <param name="value">The evidence value.</param>
        /// <returns>The value, or the part of it that is used.</returns>
        object UsedValue(string key, object value);
    }
}
