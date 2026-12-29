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

using FiftyOne.Pipeline.AgentSignature.Data;
using FiftyOne.Pipeline.AgentSignature.FlowElement;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The element sets IsCrawler where it comes after Device Detection and
    /// no other Flow Element can run beside it. In any other place it leaves
    /// Device Detection's Element Data alone, and warns once as the Pipeline
    /// is built.
    /// </summary>
    [TestClass]
    public class PositionTests
    {
        private const string After = "comes after it";
        private const string Beside = "in one parallel group";
        private const string InGroup =
            "in a parallel group that comes after Device Detection";
        private const string DoesNotSet =
            "the element does not set IsCrawler";

        /// <summary>
        /// After Device Detection and outside any parallel group, as it
        /// has to be, the element writes no warning.
        /// </summary>
        [TestMethod]
        public void AfterDeviceDetectionNoWarning()
        {
            Check("after", null, (builder, element, device) => builder
                .AddFlowElement(device)
                .AddFlowElement(element));
        }

        /// <summary>
        /// Before Device Detection, the element warns once.
        /// </summary>
        [TestMethod]
        public void BeforeDeviceDetectionWarns()
        {
            Check("before", After, (builder, element, device) => builder
                .AddFlowElement(element)
                .AddFlowElement(device));
        }

        /// <summary>
        /// A parallel group anywhere in the Pipeline does not hide the
        /// order its Flow Elements run in. Where Device Detection comes
        /// after the element there is one warning, where the two share a
        /// group there is one that says so, and where the element is in a
        /// group after Device Detection there is one that says that. Each
        /// says that the element does not set IsCrawler, which is so. The
        /// element gives its own Properties in every layout.
        /// </summary>
        [TestMethod]
        [DataRow("Device Detection in a group before the element", null)]
        [DataRow("both after an unrelated group, in order", null)]
        [DataRow("both before an unrelated group, in order", null)]
        [DataRow("the element alone in a group", null)]
        [DataRow("both alone in groups", null)]
        [DataRow("the element alone in a group in a group", null)]
        [DataRow("the element in a group before Device Detection", After)]
        [DataRow("Device Detection in a group after the element", After)]
        [DataRow("the two in groups of their own, wrong order", After)]
        [DataRow("an unrelated group first, wrong order", After)]
        [DataRow("an unrelated group last, wrong order", After)]
        [DataRow("the element between two of Device Detection", After)]
        [DataRow("both in one group", Beside)]
        [DataRow("both in one group, the element last", Beside)]
        [DataRow("both in one group, the element in one of its own", Beside)]
        [DataRow("the element in a group after Device Detection", InGroup)]
        [DataRow("the two in groups of their own, in order", InGroup)]
        [DataRow("alone in a group beside another element", InGroup)]
        public void WithAParallelGroup(string layout, string warning)
        {
            using (var one = Other("one"))
            using (var two = Other("two"))
            using (var second = Device())
            {
                Check(layout, warning, (builder, element, device) =>
                {
                    switch (layout)
                    {
                        case "both before an unrelated group, in order":
                            builder
                                .AddFlowElement(device)
                                .AddFlowElement(element)
                                .AddFlowElementsParallel(one, two);
                            break;
                        case "the element alone in a group":
                            builder
                                .AddFlowElement(device)
                                .AddFlowElement(Group(element));
                            break;
                        case "both alone in groups":
                            builder
                                .AddFlowElement(Group(device))
                                .AddFlowElement(Group(element));
                            break;
                        case "the element alone in a group in a group":
                            builder
                                .AddFlowElement(device)
                                .AddFlowElement(Group(Group(element)));
                            break;
                        case "the element between two of Device Detection":
                            builder
                                .AddFlowElement(device)
                                .AddFlowElement(element)
                                .AddFlowElement(second);
                            break;
                        case "both in one group, the element in one of its own":
                            builder.AddFlowElement(
                                Group(device, Group(element)));
                            break;
                        case "the element in a group after Device Detection":
                            builder
                                .AddFlowElement(device)
                                .AddFlowElementsParallel(one, element);
                            break;
                        case "the two in groups of their own, in order":
                            builder
                                .AddFlowElementsParallel(device, one)
                                .AddFlowElementsParallel(element, two);
                            break;
                        case "alone in a group beside another element":
                            builder
                                .AddFlowElement(device)
                                .AddFlowElement(Group(one, Group(element)));
                            break;
                        case "Device Detection in a group before the element":
                            builder
                                .AddFlowElementsParallel(device, one)
                                .AddFlowElement(element);
                            break;
                        case "both after an unrelated group, in order":
                            builder
                                .AddFlowElementsParallel(one, two)
                                .AddFlowElement(device)
                                .AddFlowElement(element);
                            break;
                        case "the element in a group before Device Detection":
                            builder
                                .AddFlowElementsParallel(element, one)
                                .AddFlowElement(device);
                            break;
                        case "Device Detection in a group after the element":
                            builder
                                .AddFlowElement(element)
                                .AddFlowElementsParallel(one, device);
                            break;
                        case "the two in groups of their own, wrong order":
                            builder
                                .AddFlowElementsParallel(one, element)
                                .AddFlowElementsParallel(device, two);
                            break;
                        case "an unrelated group first, wrong order":
                            builder
                                .AddFlowElementsParallel(one, two)
                                .AddFlowElement(element)
                                .AddFlowElement(device);
                            break;
                        case "an unrelated group last, wrong order":
                            builder
                                .AddFlowElement(element)
                                .AddFlowElement(device)
                                .AddFlowElementsParallel(one, two);
                            break;
                        case "both in one group":
                            builder.AddFlowElementsParallel(element, device);
                            break;
                        default:
                            builder.AddFlowElementsParallel(device, element);
                            break;
                    }
                });
            }
        }

        /// <summary>
        /// A Pipeline of another implementation that runs Flow Elements in
        /// parallel does not say in what order. The element leaves Device
        /// Detection's Element Data alone there, and one warning says so and
        /// names no layout. With no Device Detection there is no warning.
        /// </summary>
        /// <param name="withDevice">
        /// Whether the Pipeline has Device Detection.
        /// </param>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void WhereTheOrderIsNotKnown(bool withDevice)
        {
            var loggers = new WarningLoggerFactory();
            using (var element = new AgentSignatureElementBuilder(loggers)
                .Build())
            using (var device = Device())
            using (var inner = new PipelineBuilder(loggers)
                .AddFlowElement(withDevice ? device : Other("one"))
                .Build())
            using (var data = inner.CreateFlowData())
            {
                var pipeline = new Mock<IPipeline>();
                pipeline.SetupGet(p => p.IsConcurrent).Returns(true);
                pipeline.SetupGet(p => p.FlowElements).Returns(
                    withDevice
                        ? new IFlowElement[] { device, element }
                        : new IFlowElement[] { element });
                element.AddPipeline(pipeline.Object);
                AddSignature(data);
                data.Process();

                element.Process(InPipeline.Wrap(data, pipeline.Object));

                AssertOutcome(data, withDevice, false, "order not known");
                var warnings = Placement(loggers);
                Assert.AreEqual(withDevice ? 1 : 0, warnings.Count);
                foreach (var warning in warnings)
                {
                    StringAssert.Contains(warning, DoesNotSet);
                    foreach (var layout in new[] { After, Beside, InGroup })
                    {
                        Assert.IsFalse(warning.Contains(layout), warning);
                    }
                }
            }
        }

        /// <summary>
        /// An element in two Pipelines goes by its place in the one a
        /// request runs in.
        /// </summary>
        [TestMethod]
        public void EachPipelineHasAPlaceOfItsOwn()
        {
            var loggers = new WarningLoggerFactory();
            using (var element = new AgentSignatureElementBuilder(loggers)
                .Build())
            using (var one = Other("one"))
            using (var device = Device())
            using (var inGroup = new PipelineBuilder(loggers)
                .AddFlowElement(device)
                .AddFlowElementsParallel(one, element)
                .SetAutoDisposeElements(false)
                .Build())
            using (var onItsOwn = new PipelineBuilder(loggers)
                .AddFlowElement(device)
                .AddFlowElement(element)
                .SetAutoDisposeElements(false)
                .Build())
            {
                foreach (var pipeline in new[] { inGroup, onItsOwn, inGroup })
                {
                    using (var data = pipeline.CreateFlowData())
                    {
                        AddSignature(data);
                        data.Process();
                        AssertOutcome(
                            data, true, pipeline == onItsOwn, "two");
                    }
                }
                Assert.AreEqual(1, Placement(loggers).Count);
            }
        }

        /// <summary>
        /// With no Device Detection at all there is nothing to set, and
        /// that is not a warning, wherever the element is.
        /// </summary>
        /// <param name="inGroup">
        /// Whether the element is in a parallel group.
        /// </param>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void NoDeviceDetectionNoWarning(bool inGroup)
        {
            using (var one = Other("one"))
            {
                Check("none", null, (builder, element, device) =>
                {
                    if (inGroup)
                    {
                        builder.AddFlowElementsParallel(element, one);
                    }
                    else
                    {
                        builder.AddFlowElement(element);
                    }
                }, false);
            }
        }

        private static SourceElement Other(string key) =>
            new SourceElement(key, new Dictionary<string, object>());

        private static SourceElement Device() =>
            new SourceElement("device", new Dictionary<string, object>
            {
                { "IsCrawler", new AspectPropertyValue<bool>(false) },
            });

        /// <summary>
        /// A parallel group as the builder makes one, also of one member or
        /// inside another group, which the builder has no method for.
        /// </summary>
        private static IFlowElement Group(params IFlowElement[] members)
        {
            var type = typeof(PipelineBuilder).Assembly.GetType(
                "FiftyOne.Pipeline.Core.FlowElements.ParallelElements", true);
            var logger = typeof(NullLogger<>).MakeGenericType(type)
                .GetField("Instance").GetValue(null);
            return (IFlowElement)Activator.CreateInstance(
                type, logger, members);
        }

        /// <summary>
        /// Builds a Pipeline as <paramref name="arrange"/> places the
        /// element and a stand in for Device Detection, runs a request that
        /// carries a Web Bot Auth signature, and checks the warnings,
        /// IsCrawler, and the element's own Properties.
        /// </summary>
        private static void Check(
            string layout,
            string warning,
            Action<PipelineBuilder, IFlowElement, IFlowElement> arrange,
            bool withDevice = true)
        {
            var loggers = new WarningLoggerFactory();
            using (var element = new AgentSignatureElementBuilder(loggers)
                .Build())
            using (var device = Device())
            {
                var builder = new PipelineBuilder(loggers);
                arrange(builder, element, device);
                using (var pipeline = builder.Build())
                using (var data = pipeline.CreateFlowData())
                {
                    AddSignature(data);
                    data.Process();
                    AssertOutcome(data, withDevice, warning == null, layout);
                }
            }
            var warnings = Placement(loggers);
            Assert.AreEqual(warning == null ? 0 : 1, warnings.Count, layout);
            if (warning != null)
            {
                StringAssert.Contains(warnings[0], warning, layout);
                StringAssert.Contains(warnings[0], DoesNotSet, layout);
            }
        }

        private static IList<string> Placement(WarningLoggerFactory loggers) =>
            loggers.Warnings.Where(w => w.Contains("IsCrawler")).ToList();

        /// <summary>
        /// Adds the evidence of a request whose signature expired, which is
        /// answered with no fetch.
        /// </summary>
        private static void AddSignature(IFlowData data)
        {
            foreach (var entry in RuleRequest.Evidence(new SigningOptions
            {
                Expires = DateTimeOffset.FromUnixTimeSeconds(1735689601),
            }))
            {
                data.AddEvidence(entry.Key, entry.Value);
            }
        }

        private static void AssertOutcome(
            IFlowData data,
            bool withDevice,
            bool isCrawler,
            string layout)
        {
            Assert.AreEqual(0, data.Errors?.Count ?? 0, layout);
            RuleRequest.AssertOutcome(
                Constants.STATUS_INVALID,
                Constants.REASON_EXPIRED,
                data.Get<IAgentSignatureData>());
            if (withDevice)
            {
                Assert.AreEqual(
                    isCrawler,
                    ((IAspectPropertyValue<bool>)
                        data.Get("device")["IsCrawler"]).Value,
                    layout);
            }
        }

        /// <summary>
        /// Flow data that says it belongs to another Pipeline, and passes
        /// every other call on.
        /// </summary>
        public class InPipeline : DispatchProxy
        {
            private IFlowData _data;

            private IPipeline _pipeline;

            /// <summary>Wraps flow data.</summary>
            /// <param name="data">The flow data.</param>
            /// <param name="pipeline">The Pipeline to give.</param>
            /// <returns>The flow data to use.</returns>
            public static IFlowData Wrap(IFlowData data, IPipeline pipeline)
            {
                var proxy = Create<IFlowData, InPipeline>();
                ((InPipeline)(object)proxy)._data = data;
                ((InPipeline)(object)proxy)._pipeline = pipeline;
                return proxy;
            }

            /// <inheritdoc/>
            protected override object Invoke(
                MethodInfo targetMethod,
                object[] args) =>
                targetMethod.Name == "get_" + nameof(IFlowData.Pipeline)
                    ? _pipeline
                    : targetMethod.Invoke(_data, args);
        }
    }
}
