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
using System.Linq;

namespace FiftyOne.Pipeline.Core.FlowElements
{
    /// <summary>
    /// Helpers for reading the Flow Elements of a Pipeline.
    /// </summary>
    public static class PipelineFlowElementsExtensions
    {
        /// <summary>
        /// Every Flow Element in the Pipeline, the members of each group of
        /// parallel Flow Elements included, at any depth, in the order they
        /// were added, whatever the visibility of their types. A group
        /// itself is not given.
        /// </summary>
        /// <param name="pipeline">The Pipeline.</param>
        /// <returns>The Flow Elements.</returns>
        public static IEnumerable<IFlowElement> AllFlowElements(
            this IPipeline pipeline) =>
            pipeline.FlowElementSteps().SelectMany(step => step);

        /// <summary>
        /// The Flow Elements as <see cref="AllFlowElements"/> gives them, in
        /// the steps the Pipeline takes. A step is one Flow Element, or all
        /// those of a group of parallel Flow Elements.
        /// </summary>
        /// <param name="pipeline">The Pipeline.</param>
        /// <returns>The steps.</returns>
        internal static IReadOnlyList<IReadOnlyList<IFlowElement>>
            FlowElementSteps(this IPipeline pipeline)
        {
            // FlowElements leaves out a member of a parallel group whose
            // type is not public, so a Pipeline built here is read from the
            // elements as they were added.
            var elements = pipeline is Pipeline built
                ? built.AddedFlowElements
                : pipeline?.FlowElements;
            if (elements == null)
            {
                return new IReadOnlyList<IFlowElement>[0];
            }
            var steps = new List<IReadOnlyList<IFlowElement>>();
            foreach (var element in elements)
            {
                var step = new List<IFlowElement>();
                Add(new[] { element }, step);
                steps.Add(step);
            }
            return steps;
        }

        private static void Add(
            IReadOnlyList<IFlowElement> elements,
            List<IFlowElement> all)
        {
            foreach (var element in elements)
            {
                if (element is ParallelElements parallel)
                {
                    Add(parallel.FlowElements, all);
                }
                else
                {
                    all.Add(element);
                }
            }
        }
    }
}
