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
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines;
using FiftyOne.Pipeline.Engines.Configuration;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using FiftyOne.Pipeline.Engines.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Threading;
using Reasons =
    FiftyOne.Pipeline.Engines.Services.MissingPropertyServiceOnPremise;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The element sets IsCrawler only where Device Detection has loaded
    /// Property metadata that lists it as available. The cloud and Hash
    /// engines have tests of their own for this, beside them.
    /// </summary>
    [TestClass]
    public class IsCrawlerPropertyTests
    {
        /// <summary>
        /// Where the Property names leave IsCrawler out, an engine lists it
        /// as not available. Nothing is written, and a read gives the reason
        /// it gives with no agent signature element.
        /// </summary>
        [TestMethod]
        public void LeftOutOfThePropertyNamesIsNotWritten()
        {
            using (var device = new DeviceEngine())
            {
                device.List = new[] { Property(device, "IsCrawler", false) };
                var data = Request(device);
                Assert.AreEqual(
                    MissingPropertyReason
                        .PropertyExcludedFromEngineConfiguration,
                    Assert.ThrowsException<PropertyMissingException>(
                        () => data["IsCrawler"]).Reason);
            }
        }

        /// <summary>
        /// Where the list does not have IsCrawler, nothing is written.
        /// </summary>
        [TestMethod]
        public void NotInTheListIsNotWritten()
        {
            using (var device = new DeviceEngine())
            {
                device.List = new[] { Property(device, "IsMobile", true) };
                Assert.IsFalse(Holds(Request(device)));
            }
        }

        /// <summary>
        /// Where the list has it as available, IsCrawler is set. Letter
        /// case is ignored, as it is where a Property is read.
        /// </summary>
        /// <param name="name">The name in the list.</param>
        [TestMethod]
        [DataRow("IsCrawler")]
        [DataRow("iscrawler")]
        public void InTheListIsWritten(string name)
        {
            using (var device = new DeviceEngine())
            {
                device.List = new[]
                {
                    Property(device, "IsMobile", true),
                    Property(device, name, true),
                };
                Assert.IsTrue(Holds(Request(device)));
            }
        }

        /// <summary>
        /// While an engine says that its Properties are not loaded, nothing
        /// is written and the element does not ask for them. Once they are
        /// loaded, IsCrawler is set.
        /// </summary>
        [TestMethod]
        public void NotLoadedIsNotAskedForNorWritten()
        {
            using (var device = new DeviceEngine())
            using (var element = Element())
            using (var pipeline = Build(device, element))
            {
                device.List = new[] { Property(device, "IsCrawler", true) };
                device.Loaded = false;
                device.Reads = 0;
                Assert.IsFalse(Holds(Request(pipeline)));
                Assert.IsFalse(Holds(Request(pipeline)));
                Assert.AreEqual(0, device.Reads);

                device.Loaded = true;
                Assert.IsTrue(Holds(Request(pipeline)));
            }
        }

        /// <summary>
        /// An engine that loads lazily can load its Properties as it
        /// processes, on another thread. The element waits for the engine,
        /// and goes by the Properties it has then.
        /// </summary>
        /// <param name="has">Whether they include IsCrawler.</param>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void LoadedAsTheEngineProcessesIsFollowed(bool has)
        {
            using (var asked = new ManualResetEventSlim())
            using (var device = new DeviceEngine())
            using (var element = Element())
            {
                device.List = new[] { Property(device, "IsCrawler", has) };
                device.Loaded = false;
                device.Asked = asked;
                device.SetLazyLoading(new LazyLoadingConfiguration(60000));
                device.Processing = () =>
                {
                    // Not before the element has found them not loaded.
                    Assert.IsTrue(asked.Wait(TimeSpan.FromSeconds(30)));
                    device.Loaded = true;
                };
                using (var pipeline = Build(device, element))
                {
                    asked.Reset();
                    Assert.AreEqual(has, Holds(Request(pipeline)));
                }
            }
        }

        /// <summary>
        /// An engine that gives a new list, as an on-premise engine does
        /// after a new data file, is followed.
        /// </summary>
        [TestMethod]
        public void ANewListIsFollowed()
        {
            using (var device = new DeviceEngine())
            using (var element = Element())
            using (var pipeline = Build(device, element))
            {
                foreach (var has in new[] { true, false, true })
                {
                    device.List = new[] { Property(device, "IsCrawler", has) };
                    Assert.AreEqual(has, Holds(Request(pipeline)));
                }
            }
        }

        /// <summary>
        /// Where two engines share the Element Data, one that has the
        /// Property is enough.
        /// </summary>
        [TestMethod]
        public void OneOfTwoEnginesIsEnough()
        {
            using (var without = new DeviceEngine())
            using (var with = new DeviceEngine())
            using (var element = Element())
            {
                without.List = new[] { Property(without, "IsMobile", true) };
                with.List = new[] { Property(with, "IsCrawler", true) };
                using (var pipeline = Build(without, with, element))
                {
                    Assert.IsTrue(Holds(Request(pipeline)));
                }
            }
        }

        /// <summary>
        /// An engine whose Properties cannot be read, whatever it throws, is
        /// read as one that has not loaded them, with no error. Once they
        /// can be read, IsCrawler is set.
        /// </summary>
        /// <param name="exception">The type it throws.</param>
        [TestMethod]
        [DataRow(typeof(PropertiesNotYetLoadedException))]
        [DataRow(typeof(PipelineTemporarilyUnavailableException))]
        [DataRow(typeof(InvalidOperationException))]
        [DataRow(typeof(NullReferenceException))]
        public void PropertiesThatCannotBeReadAreNotAnError(Type exception)
        {
            using (var engine = new DeviceEngine())
            using (var element = Element())
            {
                engine.List = new[] { Property(engine, "IsCrawler", true) };
                using (var pipeline = Build(engine, element))
                {
                    engine.Fault = exception;
                    Assert.IsFalse(Holds(Request(pipeline)));
                    engine.Fault = null;
                    Assert.IsTrue(Holds(Request(pipeline)));
                }
            }
        }

        private static IAspectPropertyMetaData Property(
            IAspectEngine element,
            string name,
            bool available) =>
            new AspectPropertyMetaData(
                element,
                name,
                typeof(IAspectPropertyValue<bool>),
                string.Empty,
                new List<string> { "test" },
                available);

        private static bool Holds(IElementData data) =>
            data.AsDictionary().ContainsKey("IsCrawler");

        private static AgentSignatureElement Element() =>
            new AgentSignatureElementBuilder(NullLoggerFactory.Instance)
                .Build();

        private static IPipeline Build(params IFlowElement[] elements)
        {
            var builder = new PipelineBuilder(NullLoggerFactory.Instance);
            foreach (var element in elements)
            {
                builder.AddFlowElement(element);
            }
            return builder.Build();
        }

        private static IElementData Request(IFlowElement device)
        {
            using (var element = Element())
            using (var pipeline = Build(device, element))
            {
                return Request(pipeline);
            }
        }

        /// <summary>
        /// Runs a request that carries a Web Bot Auth signature, which
        /// expired, so it is answered with no fetch.
        /// </summary>
        private static IElementData Request(IPipeline pipeline)
        {
            using (var data = pipeline.CreateFlowData())
            {
                foreach (var entry in RuleRequest.Evidence(new SigningOptions
                {
                    Expires = DateTimeOffset.FromUnixTimeSeconds(1735689601),
                }))
                {
                    data.AddEvidence(entry.Key, entry.Value);
                }
                data.Process();
                Assert.AreEqual(0, data.Errors?.Count ?? 0);
                RuleRequest.AssertOutcome(
                    Constants.STATUS_INVALID,
                    Constants.REASON_EXPIRED,
                    data.Get<IAgentSignatureData>());
                return data.Get("device");
            }
        }

        private sealed class DeviceData : AspectDataBase
        {
            public DeviceData(IPipeline pipeline, IAspectEngine engine)
                : base(
                    NullLogger<AspectDataBase>.Instance,
                    pipeline,
                    engine,
                    Reasons.Instance)
            {
            }
        }

        /// <summary>
        /// A stand in for Device Detection that writes no value, whose
        /// Properties a test decides.
        /// </summary>
        private sealed class DeviceEngine
            : AspectEngineBase<DeviceData, IAspectPropertyMetaData>
        {
            public IList<IAspectPropertyMetaData> List { get; set; } =
                new List<IAspectPropertyMetaData>();

            private volatile bool _loaded = true;

            public bool Loaded
            {
                get => _loaded;
                set => _loaded = value;
            }

            public int Reads { get; set; }

            /// <summary>
            /// What reading the Properties throws, or null.
            /// </summary>
            public Type Fault { get; set; }

            public DeviceEngine()
                : base(
                    NullLogger<AspectEngineBase<
                        DeviceData, IAspectPropertyMetaData>>.Instance,
                    (pipeline, engine) => new DeviceData(
                        pipeline, (IAspectEngine)engine))
            {
            }

            public ManualResetEventSlim Asked { get; set; }

            public Action Processing { get; set; }

            public override bool HasLoadedProperties
            {
                get
                {
                    var loaded = Loaded;
                    Asked?.Set();
                    return loaded;
                }
            }

            public override IList<IAspectPropertyMetaData> Properties
            {
                get
                {
                    if (Fault != null)
                    {
                        throw (Exception)Activator.CreateInstance(Fault);
                    }
                    Reads++;
                    return List;
                }
            }

            public override string DataSourceTier => "test";

            public override string ElementDataKey => "device";

            public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
                new EvidenceKeyFilterWhitelist(new List<string>());

            protected override void ProcessEngine(
                IFlowData data, DeviceData aspectData)
            {
                Processing?.Invoke();
            }

            protected override void UnmanagedResourcesCleanup()
            {
            }
        }
    }
}
