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
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Caching;
using FiftyOne.Pipeline.Engines.Configuration;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using FiftyOne.Pipeline.Core.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Net;
using System.Net.Http;
using System.Threading;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The element writes IsCrawler into Device Detection's Element Data,
    /// so an engine under that key refuses a results cache that would give
    /// one Element Data instance to more than one request, as the Pipeline
    /// is built and when a cache is set after. A cache that gives each
    /// request a copy of its own is taken.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/fbed089ddd8f5c0be09e52ff87109333ffb5b5ff/pipeline-specification/features/caching.md?plain=1#L132-L146">Specification</see>
    /// </summary>
    [TestClass]
    public class ResultsCacheTests
    {
        /// <summary>
        /// The User-Agent of desktop Chrome.
        /// </summary>
        private const string Chrome =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36";

        #region Stand-ins

        /// <summary>
        /// Element Data of the stand-in device engine.
        /// </summary>
        public class DeviceData : AspectDataBase
        {
            /// <summary>
            /// Make the data.
            /// </summary>
            /// <param name="pipeline">The Pipeline.</param>
            /// <param name="engine">The engine.</param>
            public DeviceData(IPipeline pipeline, IAspectEngine engine)
                : base(NullLogger<AspectDataBase>.Instance, pipeline, engine)
            {
            }
        }

        /// <summary>
        /// An engine under a key that can be changed, which sets IsCrawler
        /// to false and counts the requests it processes.
        /// </summary>
        public class DeviceEngine
            : AspectEngineBase<DeviceData, IAspectPropertyMetaData>
        {
            private readonly IList<IAspectPropertyMetaData> _properties;

            /// <summary>
            /// The number of requests processed.
            /// </summary>
            public int Processed;

            /// <summary>
            /// The key the engine gives, read every time it is asked for.
            /// </summary>
            public string Key = "device";

            /// <summary>
            /// Make the engine.
            /// </summary>
            public DeviceEngine()
                : base(
                    NullLogger<AspectEngineBase<DeviceData,
                        IAspectPropertyMetaData>>.Instance,
                    (p, e) => new DeviceData(p, (IAspectEngine)e))
            {
                _properties = new List<IAspectPropertyMetaData>
                {
                    new AspectPropertyMetaData(this, "IsCrawler", typeof(bool),
                        string.Empty, new List<string>(), true)
                };
            }

            /// <inheritdoc/>
            public override IList<IAspectPropertyMetaData> Properties =>
                _properties;

            /// <inheritdoc/>
            public override string ElementDataKey => Key;

            /// <inheritdoc/>
            public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
                new EvidenceKeyFilterWhitelist(
                    new List<string> { "header.user-agent" });

            /// <inheritdoc/>
            public override string DataSourceTier => "test";

            /// <inheritdoc/>
            protected override void ProcessEngine(
                IFlowData data,
                DeviceData aspectData)
            {
                Interlocked.Increment(ref Processed);
                aspectData["IsCrawler"] = new AspectPropertyValue<bool>(false);
            }

            /// <inheritdoc/>
            protected override void ManagedResourcesCleanup()
            {
            }

            /// <inheritdoc/>
            protected override void UnmanagedResourcesCleanup()
            {
            }
        }

        /// <summary>
        /// An engine that keeps a cache it is given in a field of its own.
        /// </summary>
        public class OwnCacheEngine : DeviceEngine
        {
            /// <summary>
            /// The cache the engine was given.
            /// </summary>
            public IFlowCache Mine;

            /// <inheritdoc/>
            protected override void OnSetCache(IFlowCache cache)
            {
                Mine = cache;
            }
        }

        /// <summary>
        /// An engine that keeps no cache it is given, as the cloud device
        /// engine does.
        /// </summary>
        public class NoCacheEngine : DeviceEngine
        {
            /// <inheritdoc/>
            protected override void OnSetCache(IFlowCache cache)
            {
            }
        }

        /// <summary>
        /// An engine that overrides Process and serves results from a
        /// dictionary of its own, keyed by the User-Agent.
        /// </summary>
        public class OwnResultsEngine : DeviceEngine
        {
            private readonly ConcurrentDictionary<string, IElementData>
                _results = new ConcurrentDictionary<string, IElementData>();

            /// <inheritdoc/>
            public override void Process(IFlowData data)
            {
                var ua = (string)data.GetEvidence()["header.user-agent"];
                if (_results.TryGetValue(ua, out var hit))
                {
                    data.GetOrAdd(ElementDataKeyTyped, p => (DeviceData)hit);
                    return;
                }
                base.Process(data);
                _results.TryAdd(ua, data.GetFromElement(this));
            }
        }

        /// <summary>
        /// An engine that overrides Process, and says the override gives
        /// each request Element Data of its own.
        /// </summary>
        public class OwnDataEngine : DeviceEngine
        {
            /// <inheritdoc/>
            protected override bool ProcessGivesEachRequestItsOwnData => true;

            /// <inheritdoc/>
            public override void Process(IFlowData data)
            {
                base.Process(data);
            }
        }

        /// <summary>
        /// An engine derived from one that says its Process override gives
        /// each request its own data, which overrides Process again and
        /// says nothing.
        /// </summary>
        public class OverriddenAgainEngine : OwnDataEngine
        {
            /// <inheritdoc/>
            public override void Process(IFlowData data)
            {
                base.Process(data);
            }
        }

        /// <summary>
        /// The same, saying again that its override gives each request its
        /// own data.
        /// </summary>
        public class RestatedEngine : OverriddenAgainEngine
        {
            /// <inheritdoc/>
            protected override bool ProcessGivesEachRequestItsOwnData => true;
        }

        /// <summary>
        /// A builder of the stand-in engine, whose cache options are those
        /// every engine builder has.
        /// </summary>
        public class CachedDeviceEngineBuilder
            : AspectEngineBuilderBase<CachedDeviceEngineBuilder, DeviceEngine>
        {
            /// <summary>
            /// Make the builder.
            /// </summary>
            /// <param name="loggerFactory">Not used.</param>
            public CachedDeviceEngineBuilder(ILoggerFactory loggerFactory)
            {
            }

            /// <summary>
            /// Build the engine.
            /// </summary>
            /// <returns>The engine.</returns>
            public DeviceEngine Build() => BuildEngine();

            /// <inheritdoc/>
            protected override DeviceEngine NewEngine(List<string> properties) =>
                new DeviceEngine();
        }

        /// <summary>
        /// A cache that says it gives each request a copy of its own, and
        /// so gives no request a stored instance.
        /// </summary>
        public class CopyingCache : DefaultFlowCache, ICopyingFlowCache
        {
            /// <summary>
            /// Make the cache.
            /// </summary>
            public CopyingCache()
                : base(new CacheConfiguration { Size = 100 })
            {
            }

            /// <inheritdoc/>
            public override IElementData this[IFlowData data] => null;
        }

        /// <summary>
        /// A Flow Element that declares the keys it writes, which can be
        /// changed after the Pipeline is built, and writes nothing.
        /// </summary>
        public class DeclaringElement
            : FlowElementBase<IElementData, IElementPropertyMetaData>,
            IWritesElementData
        {
            /// <summary>
            /// The keys the element declares.
            /// </summary>
            public IReadOnlyCollection<string> Keys = new[] { "device" };

            /// <summary>
            /// Make the element.
            /// </summary>
            public DeclaringElement()
                : base(NullLogger<FlowElementBase<IElementData,
                    IElementPropertyMetaData>>.Instance)
            {
            }

            /// <inheritdoc/>
            public IReadOnlyCollection<string> WrittenElementDataKeys => Keys;

            /// <inheritdoc/>
            public override string ElementDataKey => "declaring";

            /// <inheritdoc/>
            public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
                new EvidenceKeyFilterWhitelist(new List<string>());

            /// <inheritdoc/>
            public override IList<IElementPropertyMetaData> Properties { get; } =
                new List<IElementPropertyMetaData>();

            /// <inheritdoc/>
            protected override void ProcessInternal(IFlowData data)
            {
            }

            /// <inheritdoc/>
            protected override void ManagedResourcesCleanup()
            {
            }

            /// <inheritdoc/>
            protected override void UnmanagedResourcesCleanup()
            {
            }
        }

        #endregion

        #region At Build

        /// <summary>
        /// A Pipeline with the element and an engine holding a cache that
        /// shares its Element Data does not build.
        /// </summary>
        [TestMethod]
        public void ACacheThatSharesWrittenDataIsRefusedAtBuild()
        {
            var engine = new DeviceEngine();
            engine.SetCache(Cache());
            AssertRefused(() => Build(engine, Writer()));
        }

        /// <summary>
        /// A subclass that overrides Process again counts as having a cache
        /// unless it says again that its override gives each request its
        /// own data, whatever the class above it said of its own override.
        /// </summary>
        [TestMethod]
        public void AProcessOverriddenAgainNeedsItsOwnAnswer()
        {
            AssertRefused(() => Build(new OverriddenAgainEngine(), Writer()));
            using (var pipeline = Build(new RestatedEngine(), Writer()))
            {
                AssertNotShared(pipeline);
            }
        }

        /// <summary>
        /// A Pipeline that is refused leaves nothing on the engine, so the
        /// same engine with its cache then builds in a Pipeline of its own.
        /// </summary>
        [TestMethod]
        public void ARefusedPipelineLeavesNothingOnTheEngine()
        {
            var engine = new DeviceEngine();
            engine.SetCache(Cache());
            AssertRefused(() => Build(engine, Writer()));
            using (new PipelineBuilder(NullLoggerFactory.Instance)
                .AddFlowElement(engine)
                .Build())
            {
            }
        }

        /// <summary>
        /// A cache given through an engine builder's cache option goes
        /// through SetCache, so the engine holds it, and the Pipeline with
        /// the element is refused.
        /// </summary>
        [TestMethod]
        public void ACacheFromTheEngineBuilderIsRefusedAtBuild()
        {
            var engine = new CachedDeviceEngineBuilder(NullLoggerFactory.Instance)
                .SetCacheSize(100)
                .Build();
            AssertRefused(() => Build(engine, Writer()));
        }

        /// <summary>
        /// A Pipeline built from a configuration file goes through the same
        /// check. The file names the stand-in engine's builder with a cache
        /// size, and the element.
        /// </summary>
        [TestMethod]
        public void APipelineFromAConfigurationFileIsRefused()
        {
            const string json = @"{ ""PipelineOptions"": { ""Elements"": [
                { ""BuilderName"": ""CachedDeviceEngineBuilder"",
                  ""BuildParameters"": { ""CacheSize"": ""100"" } },
                { ""BuilderName"": ""AgentSignatureElementBuilder"" } ] } }";
            PipelineOptions options;
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                options = new ConfigurationBuilder()
                    .AddJsonStream(stream)
                    .Build()
                    .GetSection("PipelineOptions")
                    .Get<PipelineOptions>();
            }
            Exception thrown = null;
            try
            {
                new PipelineBuilder(NullLoggerFactory.Instance)
                    .BuildFromConfiguration(options)
                    .Dispose();
            }
            catch (Exception e)
            {
                thrown = e;
            }
            Assert.IsNotNull(thrown, "Expected the Pipeline to be refused.");
            var refused = false;
            for (var e = thrown; e != null; e = e.InnerException)
            {
                refused |= e is PipelineConfigurationException &&
                    e.Message.Contains("'device'");
            }
            Assert.IsTrue(refused, thrown.ToString());
        }

        /// <summary>
        /// The same Pipeline does not build where the engine is in a group
        /// of parallel Flow Elements.
        /// </summary>
        [TestMethod]
        public void ACacheIsRefusedInAParallelGroup()
        {
            var engine = new DeviceEngine();
            engine.SetCache(Cache());
            AssertRefused(() => new PipelineBuilder(NullLoggerFactory.Instance)
                .AddFlowElementsParallel(engine, new DeclaringElement())
                .Build());
        }

        /// <summary>
        /// An engine whose Process override serves results of its own, and
        /// says nothing of them, counts as an engine with a cache.
        /// </summary>
        [TestMethod]
        public void AProcessOverrideIsRefusedAtBuild()
        {
            AssertRefused(() => Build(new OwnResultsEngine(), Writer()));
        }

        /// <summary>
        /// Each of these builds, and an unsigned request after a signed one
        /// reads IsCrawler false: an engine with no cache, one with a cache
        /// that gives each request a copy of its own, one that keeps no
        /// cache it is given, and one whose Process override says it gives
        /// each request its own data.
        /// </summary>
        /// <param name="kind">Which engine.</param>
        [TestMethod]
        [DataRow("no cache")]
        [DataRow("a copying cache")]
        [DataRow("an engine that keeps no cache")]
        [DataRow("a Process override that gives each request its own")]
        public void AnEngineThatSharesNoDataBuilds(string kind)
        {
            DeviceEngine engine;
            switch (kind)
            {
                case "a copying cache":
                    engine = new DeviceEngine();
                    engine.SetCache(new CopyingCache());
                    break;
                case "an engine that keeps no cache":
                    engine = new NoCacheEngine();
                    engine.SetCache(Cache());
                    break;
                case "a Process override that gives each request its own":
                    engine = new OwnDataEngine();
                    break;
                default:
                    engine = new DeviceEngine();
                    break;
            }
            using (var pipeline = Build(engine, Writer()))
            {
                AssertNotShared(pipeline);
            }
        }

        #endregion

        #region After Build

        /// <summary>
        /// A cache that shares the Element Data is refused after the
        /// Pipeline is built, so an unsigned request after a signed one
        /// still reads IsCrawler false.
        /// </summary>
        [TestMethod]
        public void ACacheSetAfterBuildIsRefused()
        {
            var engine = new DeviceEngine();
            using (var pipeline = Build(engine, Writer()))
            {
                AssertRefused(() => engine.SetCache(Cache()));
                AssertNotShared(pipeline);
            }
        }

        /// <summary>
        /// An engine that keeps the cache in a field of its own is given
        /// none after the Pipeline is built, because the check comes first.
        /// </summary>
        [TestMethod]
        public void ACacheKeptByTheEngineIsRefusedAfterBuild()
        {
            var engine = new OwnCacheEngine();
            using (Build(engine, Writer()))
            {
                AssertRefused(() => engine.SetCache(Cache()));
                Assert.IsNull(engine.Mine);
            }
        }

        /// <summary>
        /// A cache that gives each request a copy of its own is taken after
        /// the Pipeline is built.
        /// </summary>
        [TestMethod]
        public void ACopyingCacheIsTakenAfterBuild()
        {
            var engine = new OwnCacheEngine();
            using (Build(engine, Writer()))
            {
                var cache = new CopyingCache();
                engine.SetCache(cache);
                Assert.AreSame(cache, engine.Mine);
            }
        }

        /// <summary>
        /// The keys a Flow Element declares are read once, as the Pipeline
        /// is built, so declaring none after changes nothing.
        /// </summary>
        [TestMethod]
        public void TheWrittenKeysAreReadAtBuild()
        {
            var engine = new DeviceEngine();
            var writer = new DeclaringElement();
            using (new PipelineBuilder(NullLoggerFactory.Instance)
                .AddFlowElement(engine)
                .AddFlowElement(writer)
                .Build())
            {
                writer.Keys = new string[0];
                AssertRefused(() => engine.SetCache(Cache()));
            }
        }

        /// <summary>
        /// The engine's own key is read once, as the Pipeline is built, so
        /// its data stays under that key. A cache set after the key changes
        /// to the written one then shares nothing the element writes, and
        /// an unsigned request after a signed one reads no IsCrawler of
        /// true.
        /// </summary>
        [TestMethod]
        public void TheEngineKeyIsReadAtBuild()
        {
            var engine = new DeviceEngine { Key = "device-staging" };
            using (var pipeline = Build(engine, Writer()))
            {
                engine.Key = "device";
                engine.SetCache(Cache());
                Run(pipeline, Signed());
                Assert.AreNotEqual(true, Run(pipeline, Plain()));
            }
        }

        #endregion

        #region Helpers

        private static DefaultFlowCache Cache() =>
            new DefaultFlowCache(new CacheConfiguration { Size = 100 });

        /// <summary>
        /// The element, with a key directory that answers 500, so every
        /// signed request reads Unverified and still sets IsCrawler.
        /// </summary>
        private static AgentSignatureElement Writer()
        {
            var handler = new FakeHttpHandler();
            handler.AddStatus(
                Fixtures.SignatureAgentDirectoryUrl,
                HttpStatusCode.InternalServerError);
            return new AgentSignatureElementBuilder(NullLoggerFactory.Instance)
                .SetHttpClient(new HttpClient(handler, true))
                .SetClock(() => DateTimeOffset.FromUnixTimeSeconds(1735689700))
                .SetWaitBudget(TimeSpan.FromMilliseconds(2000))
                .Build();
        }

        private static IPipeline Build(
            IFlowElement engine,
            IFlowElement writer) =>
            new PipelineBuilder(NullLoggerFactory.Instance)
                .AddFlowElement(engine)
                .AddFlowElement(writer)
                .SetAutoDisposeElements(true)
                .Build();

        private static void AssertRefused(Action action)
        {
            var e = Assert.ThrowsException<PipelineConfigurationException>(
                action);
            StringAssert.Contains(e.Message, "'device'");
        }

        /// <summary>
        /// A signed request reads IsCrawler true, and an unsigned one after
        /// it reads false.
        /// </summary>
        private static void AssertNotShared(IPipeline pipeline)
        {
            Assert.AreEqual(true, Run(pipeline, Signed()));
            Assert.AreEqual(false, Run(pipeline, Plain()));
        }

        private static Dictionary<string, object> Plain() =>
            new Dictionary<string, object>
            {
                { "header.user-agent", Chrome },
                { "header.host", "example.com" },
                { "header.protocol", "https" },
            };

        private static Dictionary<string, object> Signed()
        {
            var signed = RequestSigner.Sign(new SigningOptions());
            var evidence = Plain();
            evidence["header.signature"] = signed.Signature;
            evidence["header.signature-input"] = signed.SignatureInput;
            if (signed.SignatureAgent != null)
            {
                evidence["header.signature-agent"] = signed.SignatureAgent;
            }
            return evidence;
        }

        /// <summary>
        /// IsCrawler from Device Detection's Element Data, or null where
        /// there is none.
        /// </summary>
        private static bool? Run(
            IPipeline pipeline,
            IDictionary<string, object> evidence)
        {
            using (var data = pipeline.CreateFlowData())
            {
                foreach (var e in evidence)
                {
                    data.AddEvidence(e.Key, e.Value);
                }
                data.Process();
                if (data.TryGetValue(
                    new FiftyOne.Pipeline.Core.TypedMap.TypedKey<IElementData>(
                        "device"),
                    out var device) == false)
                {
                    return null;
                }
                return device["IsCrawler"] is IAspectPropertyValue<bool> value &&
                    value.HasValue
                    ? value.Value
                    : (bool?)null;
            }
        }

        #endregion
    }
}
