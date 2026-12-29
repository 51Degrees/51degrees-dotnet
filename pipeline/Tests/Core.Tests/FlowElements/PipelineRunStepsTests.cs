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

using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Core.Tests.HelperClasses;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System.Collections.Generic;
using System.Linq;

namespace FiftyOne.Pipeline.Core.Tests.FlowElements
{
    /// <summary>
    /// The steps a Pipeline runs, which the agent signature element reads
    /// to find where it is among the other Flow Elements.
    /// </summary>
    [TestClass]
    public class PipelineRunStepsTests
    {
        private readonly IFlowElement _a = new MultiplyByElement(2);
        private readonly IFlowElement _b = new MultiplyByElement(3);
        private readonly IFlowElement _c = new MultiplyByElement(4);
        private readonly IFlowElement _d = new MultiplyByElement(5);
        private readonly IFlowElement _e = new MultiplyByElement(6);

        /// <summary>
        /// Each Flow Element added on its own is a step, in the order they
        /// were added.
        /// </summary>
        [TestMethod]
        public void EachElementIsAStepInOrder()
        {
            using var pipeline = Builder()
                .AddFlowElement(_b)
                .AddFlowElement(_a)
                .AddFlowElement(_c)
                .Build();
            AssertSteps(pipeline, [_b], [_a], [_c]);
        }

        /// <summary>
        /// A group of parallel Flow Elements is one step with its members in
        /// the order they were given, between the steps either side of it.
        /// </summary>
        [TestMethod]
        public void AParallelGroupIsOneStep()
        {
            using var pipeline = Builder()
                .AddFlowElement(_a)
                .AddFlowElementsParallel(_c, _b)
                .AddFlowElement(_d)
                .Build();
            AssertSteps(pipeline, [_a], [_c, _b], [_d]);
        }

        /// <summary>
        /// A group inside a group belongs to the step of the outer one, and
        /// all their members are in it.
        /// </summary>
        [TestMethod]
        public void ANestedGroupIsPartOfTheOuterStep()
        {
            AssertSteps(
                Other(false, _a, Group(_b, Group(_c, _d)), _e),
                [_a], [_b, _c, _d], [_e]);
        }

        /// <summary>
        /// An empty group is a step with nothing in it, on its own and
        /// inside another group.
        /// </summary>
        [TestMethod]
        public void AnEmptyGroupIsAnEmptyStep()
        {
            AssertSteps(
                Other(false, _a, Group(), Group(Group(), _b)),
                [_a], [], [_b]);
        }

        /// <summary>
        /// A Pipeline with no Flow Elements has no steps, and so has none
        /// at all.
        /// </summary>
        [TestMethod]
        public void NoElementsGiveNoSteps()
        {
            AssertSteps(Other(false));
            AssertSteps(null);
        }

        /// <summary>
        /// Another implementation of a Pipeline that runs Flow Elements in
        /// parallel does not say in what order, so there are no steps to
        /// give.
        /// </summary>
        [TestMethod]
        public void AnotherConcurrentPipelineGivesNull()
        {
            Assert.IsNull(Other(true, _a, _b).RunSteps());
        }

        private static PipelineBuilder Builder() =>
            new(NullLoggerFactory.Instance);

        private static ParallelElements Group(params IFlowElement[] members) =>
            new(NullLogger<ParallelElements>.Instance, members);

        private static IPipeline Other(
            bool concurrent,
            params IFlowElement[] elements)
        {
            var pipeline = new Mock<IPipeline>();
            pipeline.SetupGet(p => p.IsConcurrent).Returns(concurrent);
            pipeline.SetupGet(p => p.FlowElements).Returns(elements);
            return pipeline.Object;
        }

        private static void AssertSteps(
            IPipeline pipeline,
            params IFlowElement[][] expected)
        {
            var steps = pipeline.RunSteps();
            Assert.AreEqual(expected.Length, steps.Count);
            for (var i = 0; i < expected.Length; i++)
            {
                CollectionAssert.AreEqual(expected[i], steps[i].ToArray());
            }
        }
    }
}
