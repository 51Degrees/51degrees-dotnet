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

using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Caching;
using FiftyOne.Pipeline.Engines.Configuration;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FiftyOne.Data;
using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System.Collections.Generic;

namespace FiftyOne.Pipeline.Engines.FiftyOne.Tests.FlowElements
{
    /// <summary>
    /// A property keyed engine gives each request Element Data of its own,
    /// so it builds in a Pipeline with a Flow Element that writes into that
    /// Element Data, unless it is given a cache that would share it.
    /// </summary>
    [TestClass]
    public class PropertyKeyedEngineWriterTests
    {
        private const string Key = "keyed";
        private const string Property = "Name";
        private const string Written = "Written";

        public class KeyedData : AspectDataBase, IMultiProfileData<IAspectData>
        {
            private readonly List<IAspectData> _profiles = new();

            public KeyedData(IPipeline pipeline, IAspectEngine engine)
                : base(NullLogger<AspectDataBase>.Instance, pipeline, engine)
            {
            }

            public IReadOnlyList<IAspectData> Profiles => _profiles;

            public void AddProfile(IAspectData profile) =>
                _profiles.Add(profile);
        }

        /// <summary>
        /// The engine with a data set that needs no data file.
        /// </summary>
        public class KeyedEngine : PropertyKeyedEngine<KeyedData, IAspectData>
        {
            public KeyedEngine() : base(
                NullLoggerFactory.Instance, new[] { Property })
            {
                var property = new Mock<IFiftyOneAspectPropertyMetaData>();
                property.SetupGet(p => p.Name).Returns(Property);
                DataSet = new PropertyKeyedDataSet(
                    null,
                    Key,
                    "test",
                    this,
                    new List<PropertyKeyedIndex>
                    {
                        new PropertyKeyedIndex(property.Object),
                    },
                    (keys, engine) =>
                        new List<IFiftyOneAspectPropertyMetaData>());
            }

            public override string ElementDataKey => Key;

            protected override KeyedData CreateElementData(
                IPipeline pipeline) => new KeyedData(pipeline, this);

            protected override string GetKeyPropertyName() => Property;

            protected override bool Validate(
                string keyPropertyValue,
                IFlowData data) => true;

            protected override void ProcessProfileMatch(
                IFlowData data,
                KeyedData aspectData,
                uint profileId)
            {
            }
        }

        /// <summary>
        /// Writes into the engine's Element Data for a request that asks for
        /// it.
        /// </summary>
        private sealed class Writer :
            FlowElementBase<IElementData, IElementPropertyMetaData>,
            IWritesElementData
        {
            public Writer() : base(
                NullLogger<FlowElementBase<
                    IElementData, IElementPropertyMetaData>>.Instance)
            {
            }

            public IReadOnlyCollection<string> WrittenElementDataKeys { get; } =
                new[] { Key };

            public override string ElementDataKey => "writer";

            public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
                new EvidenceKeyFilterWhitelist(
                    new List<string> { "query.write" });

            public override IList<IElementPropertyMetaData> Properties { get; } =
                new List<IElementPropertyMetaData>();

            protected override void ProcessInternal(IFlowData data)
            {
                if (data.TryGetEvidence("query.write", out string _))
                {
                    data.Get<KeyedData>()[Written] = true;
                }
            }

            protected override void ManagedResourcesCleanup()
            {
            }

            protected override void UnmanagedResourcesCleanup()
            {
            }
        }

        /// <summary>
        /// The Pipeline builds, and what is written for one request is not
        /// in the Element Data of the next with the same property value.
        /// </summary>
        [TestMethod]
        public void EachRequestHasElementDataOfItsOwn()
        {
            using var pipeline = Build(new KeyedEngine());
            using var first = pipeline.CreateFlowData();
            first.AddEvidence("query.name", "a");
            first.AddEvidence("query.write", "yes");
            first.Process();
            using var second = pipeline.CreateFlowData();
            second.AddEvidence("query.name", "a");
            second.Process();

            Assert.IsTrue(
                first.Get<KeyedData>().AsDictionary().ContainsKey(Written));
            Assert.IsFalse(
                second.Get<KeyedData>().AsDictionary().ContainsKey(Written));
        }

        /// <summary>
        /// With a cache that shares the Element Data, the Pipeline does not
        /// build.
        /// </summary>
        [TestMethod]
        public void ACacheThatSharesElementDataIsRefused()
        {
            var engine = new KeyedEngine();
            engine.SetCache(new DefaultFlowCache(
                new CacheConfiguration { Size = 10 }));
            var refused = Assert.ThrowsExactly<PipelineConfigurationException>(
                () => Build(engine));
            StringAssert.Contains(refused.Message, "'" + Key + "'");
        }

        private static IPipeline Build(IFlowElement engine) =>
            new PipelineBuilder(NullLoggerFactory.Instance)
                .AddFlowElement(engine)
                .AddFlowElement(new Writer())
                .Build();
    }
}
