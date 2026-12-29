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
            this IPipeline pipeline)
        {
            // FlowElements leaves out a member of a parallel group whose
            // type is not public, so a Pipeline built here is read from the
            // elements as they were added.
            var elements = pipeline is Pipeline built
                ? built.AddedFlowElements
                : pipeline?.FlowElements;
            if (elements == null)
            {
                return new IFlowElement[0];
            }
            var all = new List<IFlowElement>();
            Add(elements, all);
            return all;
        }

        /// <summary>
        /// The steps the Pipeline runs, in the order it runs them. A Flow
        /// Element added on its own is a step of one, and a group of
        /// parallel Flow Elements is one step that holds all its members.
        /// </summary>
        /// <remarks>
        /// The FiftyOne.Pipeline.AgentSignature package calls this method,
        /// and an application can load a version of this package later than
        /// the one it was built with. Keep the name, the parameter, and the
        /// return type for as long as a released version calls it.
        /// </remarks>
        /// <param name="pipeline">The Pipeline.</param>
        /// <returns>
        /// The steps, or null where the Pipeline is another implementation
        /// that runs Flow Elements in parallel, whose order is not known.
        /// </returns>
        internal static IReadOnlyList<IReadOnlyList<IFlowElement>> RunSteps(
            this IPipeline pipeline)
        {
            var built = pipeline as Pipeline;
            if (built == null && pipeline?.IsConcurrent == true)
            {
                return null;
            }
            var steps = new List<IReadOnlyList<IFlowElement>>();
            var elements = built?.AddedFlowElements ?? pipeline?.FlowElements;
            if (elements != null)
            {
                foreach (var element in elements)
                {
                    var step = new List<IFlowElement>();
                    Add(new[] { element }, step);
                    steps.Add(step);
                }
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
