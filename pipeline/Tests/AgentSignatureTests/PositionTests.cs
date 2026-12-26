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

using FiftyOne.Pipeline.AgentSignature.FlowElement;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The element warns once, as the Pipeline is built, where Device
    /// Detection comes after it, and keeps quiet where it does not.
    /// </summary>
    [TestClass]
    public class PositionTests
    {
        /// <summary>
        /// After Device Detection and outside any parallel group, as it
        /// has to be, the element writes no warning.
        /// </summary>
        [TestMethod]
        public void AfterDeviceDetectionNoWarning()
        {
            Assert.AreEqual(0, WarningCount(
                (builder, element, device) => builder
                    .AddFlowElement(device)
                    .AddFlowElement(element)));
        }

        /// <summary>
        /// Before Device Detection, the element warns once.
        /// </summary>
        [TestMethod]
        public void BeforeDeviceDetectionWarns()
        {
            Assert.AreEqual(1, WarningCount(
                (builder, element, device) => builder
                    .AddFlowElement(element)
                    .AddFlowElement(device)));
        }

        /// <summary>
        /// A parallel group anywhere in the Pipeline does not hide the
        /// order its Flow Elements run in. Where Device Detection comes
        /// after the element there is one warning, and where the two share
        /// a group there is one that says so.
        /// </summary>
        [TestMethod]
        [DataRow("Device Detection in a group before the element", 0, 0)]
        [DataRow("both after an unrelated group, in order", 0, 0)]
        [DataRow("the element in a group before Device Detection", 1, 0)]
        [DataRow("Device Detection in a group after the element", 1, 0)]
        [DataRow("the two in groups of their own, wrong order", 1, 0)]
        [DataRow("an unrelated group first, wrong order", 1, 0)]
        [DataRow("an unrelated group last, wrong order", 1, 0)]
        [DataRow("both in one group", 0, 1)]
        [DataRow("both in one group, the element last", 0, 1)]
        public void WithAParallelGroup(string layout, int after, int beside)
        {
            using (var one = Other("one"))
            using (var two = Other("two"))
            {
                var warnings = Warnings((builder, element, device) =>
                {
                    switch (layout)
                    {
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
                Assert.AreEqual(
                    after,
                    warnings.Count(w => w.Contains("comes after it")),
                    layout + ", Device Detection after the element");
                Assert.AreEqual(
                    beside,
                    warnings.Count(w => w.Contains("in one parallel group")),
                    layout + ", the two in one group");
                Assert.AreEqual(after + beside, warnings.Count, layout);
            }
        }

        /// <summary>
        /// With no Device Detection at all there is nothing to set, and
        /// that is not a warning.
        /// </summary>
        [TestMethod]
        public void NoDeviceDetectionNoWarning()
        {
            Assert.AreEqual(0, WarningCount(
                (builder, element, device) => builder
                    .AddFlowElement(element)));
        }

        private static SourceElement Other(string key) =>
            new SourceElement(key, new Dictionary<string, object>());

        private static int WarningCount(
            Action<PipelineBuilder, IFlowElement, IFlowElement> arrange) =>
            Warnings(arrange).Count;

        /// <summary>
        /// Builds a Pipeline as <paramref name="arrange"/> places the
        /// element and a stand in for Device Detection, and gives the
        /// element's placement warnings.
        /// </summary>
        private static IList<string> Warnings(
            Action<PipelineBuilder, IFlowElement, IFlowElement> arrange)
        {
            var loggers = new WarningLoggerFactory();
            using (var element = new AgentSignatureElementBuilder(loggers)
                .Build())
            using (var device = new SourceElement(
                "device", new Dictionary<string, object>()))
            {
                var builder = new PipelineBuilder(loggers);
                arrange(builder, element, device);
                using (builder.Build())
                {
                    return loggers.Warnings
                        .Where(w => w.Contains("IsCrawler"))
                        .ToList();
                }
            }
        }

        /// <summary>
        /// Keeps the warnings and the debug lines written to the log.
        /// </summary>
        internal sealed class WarningLoggerFactory : ILoggerFactory
        {
            public IList<string> Warnings { get; } = new List<string>();

            public IList<string> Debugs { get; } = new List<string>();

            public void AddProvider(ILoggerProvider provider)
            {
            }

            public ILogger CreateLogger(string categoryName) =>
                new WarningLogger(this);

            public void Dispose()
            {
            }

            private sealed class WarningLogger : ILogger
            {
                private readonly WarningLoggerFactory _factory;

                public WarningLogger(WarningLoggerFactory factory)
                {
                    _factory = factory;
                }

                public IDisposable BeginScope<TState>(TState state) => null;

                public bool IsEnabled(LogLevel logLevel) => true;

                public void Log<TState>(
                    LogLevel logLevel,
                    EventId eventId,
                    TState state,
                    Exception exception,
                    Func<TState, Exception, string> formatter)
                {
                    var kept = logLevel == LogLevel.Warning
                        ? _factory.Warnings
                        : logLevel == LogLevel.Debug ? _factory.Debugs : null;
                    if (kept != null)
                    {
                        lock (kept)
                        {
                            kept.Add(formatter(state, exception));
                        }
                    }
                }
            }
        }
    }
}
