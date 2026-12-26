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

using System.Collections.Generic;

namespace FiftyOne.Pipeline.Core.FlowElements
{
    /// <summary>
    /// A Flow Element that writes into the Element Data of other Flow
    /// Elements. It names that Element Data by its keys, and an Engine
    /// whose Element Data is named refuses a results cache that would give
    /// one Element Data instance to more than one request. The keys are
    /// read once, when the Pipeline is built.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/fbed089ddd8f5c0be09e52ff87109333ffb5b5ff/pipeline-specification/features/caching.md?plain=1#L132-L146">Specification</see>
    /// </summary>
    public interface IWritesElementData
    {
        /// <summary>
        /// The keys of the Element Data this Flow Element writes into,
        /// other than its own.
        /// </summary>
        IReadOnlyCollection<string> WrittenElementDataKeys { get; }
    }
}
