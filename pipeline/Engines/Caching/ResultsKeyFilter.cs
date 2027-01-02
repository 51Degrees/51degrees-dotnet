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
using FiftyOne.Pipeline.Core.FlowElements;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FiftyOne.Pipeline.Engines.Caching
{
    /// <summary>
    /// Includes the evidence keys of every element that can have a part in an
    /// engine's results, where another element changes them after the engine
    /// has made them, as a derived property script does.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/caching.md">Specification</see>
    /// </summary>
    internal sealed class ResultsKeyFilter : IEvidenceKeyFilter
    {
        private readonly Func<IEvidenceKeyFilter> _own;
        private readonly IFlowElement[] _elements;
        private readonly HashSet<string> _otherEvidence;

        private ResultsKeyFilter(
            Func<IEvidenceKeyFilter> own,
            IReadOnlyCollection<IFlowElement> elements)
        {
            _own = own;
            _elements = elements.Distinct().ToArray();
            _otherEvidence = new HashSet<string>(
                elements.OfType<IChangesElementData>()
                    .SelectMany(e => e.OtherEvidence),
                StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The filter for an engine in a Pipeline.
        /// </summary>
        /// <param name="engine">The engine.</param>
        /// <param name="own">Gives the filter of the cache itself.</param>
        /// <param name="pipeline">The Pipeline.</param>
        /// <returns>
        /// The filter, or null where no other element changes the engine's
        /// results, so that its own filter is the one to use.
        /// </returns>
        public static ResultsKeyFilter For(
            IFlowElement engine,
            Func<IEvidenceKeyFilter> own,
            IPipeline pipeline)
        {
            var steps = pipeline.FlowElementSteps();
            var last = steps.Count - 1;
            while (last >= 0 &&
                steps[last].Any(e => Changes(e, engine)) == false)
            {
                last--;
            }

            // An element doesn't say which others it works from, so all those
            // up to the last one that changes the results are taken in. Those
            // after it can't have a part in them.
            return last < 0
                ? null
                : new ResultsKeyFilter(own, steps
                    .Take(last + 1)
                    .SelectMany(step => step)
                    .Where(e => e != engine)
                    .ToList());
        }

        /// <inheritdoc/>
        public bool Include(string key) =>
            _own().Include(key) ||
            _otherEvidence.Contains(key) ||
            _elements.Any(e => Includes(e, key));

        /// <inheritdoc/>
        /// <remarks>
        /// Always null, so the key has its evidence in the order of the
        /// names. The order doesn't change which keys are equal.
        /// </remarks>
        public int? Order(string key) => null;

        private static bool Changes(IFlowElement element, IFlowElement engine)
        {
            var key = engine.ElementDataKey;
            return element != engine && key != null &&
                (element is IChangesElementData changes
                    ? changes.Changes(key)
                    : string.Equals(
                        element.ElementDataKey,
                        key,
                        StringComparison.OrdinalIgnoreCase));
        }

        private static bool Includes(IFlowElement element, string key)
        {
            // The filter is asked for each time, because an element can have
            // a new one once its data has been refreshed.
#pragma warning disable CA1031 // Do not catch general exception types
            // An element that can't say what it accepts, such as a Cloud
            // Request Engine that hasn't reached the cloud service, mustn't
            // stop this engine. It may use any key, so all are included.
            try
            {
                return element.EvidenceKeyFilter.Include(key);
            }
            catch (Exception)
            {
                return true;
            }
#pragma warning restore CA1031 // Do not catch general exception types
        }
    }
}
