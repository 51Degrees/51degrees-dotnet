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
            Assert.AreEqual(0, Warnings(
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
            Assert.AreEqual(1, Warnings(
                (builder, element, device) => builder
                    .AddFlowElement(element)
                    .AddFlowElement(device)));
        }

        /// <summary>
        /// Where the Pipeline has a parallel group, the order its Flow
        /// Elements run in cannot be told from the list the Pipeline gives,
        /// so the element writes no warning, whether Device Detection is in
        /// a group before it, it is in a group before Device Detection, or
        /// both are in one group.
        /// </summary>
        [TestMethod]
        [DataRow("Device Detection in a group before the element")]
        [DataRow("the element in a group before Device Detection")]
        [DataRow("both in one group")]
        public void WithAParallelGroupNoWarning(string layout)
        {
            var other = new SourceElement(
                "other", new Dictionary<string, object>());
            Assert.AreEqual(0, Warnings(
                (builder, element, device) =>
                {
                    switch (layout)
                    {
                        case "Device Detection in a group before the element":
                            builder
                                .AddFlowElementsParallel(device, other)
                                .AddFlowElement(element);
                            break;
                        case "the element in a group before Device Detection":
                            builder
                                .AddFlowElementsParallel(element, other)
                                .AddFlowElement(device);
                            break;
                        default:
                            builder.AddFlowElementsParallel(element, device);
                            break;
                    }
                }), layout);
            other.Dispose();
        }

        /// <summary>
        /// With no Device Detection at all there is nothing to set, and
        /// that is not a warning.
        /// </summary>
        [TestMethod]
        public void NoDeviceDetectionNoWarning()
        {
            Assert.AreEqual(0, Warnings(
                (builder, element, device) => builder
                    .AddFlowElement(element)));
        }

        /// <summary>
        /// Builds a Pipeline as <paramref name="arrange"/> places the
        /// element and a stand in for Device Detection, and counts the
        /// element's placement warnings.
        /// </summary>
        private static int Warnings(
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
                    return loggers.Warnings.Count(w =>
                        w.Contains("IsCrawler"));
                }
            }
        }

        /// <summary>
        /// Keeps the warnings written to the log.
        /// </summary>
        private sealed class WarningLoggerFactory : ILoggerFactory
        {
            public IList<string> Warnings { get; } = new List<string>();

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
                    if (logLevel == LogLevel.Warning)
                    {
                        lock (_factory.Warnings)
                        {
                            _factory.Warnings.Add(formatter(state, exception));
                        }
                    }
                }
            }
        }
    }
}
