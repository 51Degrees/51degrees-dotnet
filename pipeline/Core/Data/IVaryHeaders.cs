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

using System.Collections.Generic;

namespace FiftyOne.Pipeline.Core.Data
{
    /// <summary>
    /// An <see cref="IEvidenceKeyFilter"/> can implement this to name
    /// headers for the Vary header of the client-side JavaScript and JSON.
    /// </summary>
    /// <remarks>
    /// The headers in the list of an
    /// <see cref="EvidenceKeyFilterWhitelist"/> are in Vary already. This is
    /// for a filter with no such list, or for a header that can change the
    /// element's result and isn't in the list.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/advertize-accepted-evidence.md#vary-header">Specification</see>
    /// </remarks>
    public interface IVaryHeaders
    {
        /// <summary>
        /// The names of the headers, such as 'User-Agent', without the
        /// 'header.' that their evidence keys start with, or null for none.
        /// They're read once, with the first response, so give all that can
        /// apply. Letter case doesn't matter, and a name that's already in
        /// Vary isn't added again.
        /// </summary>
        IEnumerable<string> VaryHeaders { get; }
    }
}
