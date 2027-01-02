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
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging.Abstractions;
using System.Collections.Generic;
using System.Linq;

namespace FiftyOne.Pipeline.AgentSignature.Tests.Helpers
{
    /// <summary>
    /// The Element Data a <see cref="SourceElement"/> adds.
    /// </summary>
    public sealed class SourceData : AspectDataBase
    {
        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="pipeline">The pipeline the data belongs to.</param>
        /// <param name="engine">The engine that creates the data.</param>
        public SourceData(IPipeline pipeline, IAspectEngine engine)
            : base(NullLogger<AspectDataBase>.Instance, pipeline, engine)
        {
        }
    }

    /// <summary>
    /// Adds fixed values under an Element Data key on every request, as
    /// Device Detection and IP Intelligence would for one request, so a
    /// test can put the agent signature element in front of the Flow
    /// Elements that read them without a data file. It is an Engine, as they
    /// are.
    /// </summary>
    public sealed class SourceElement :
        AspectEngineBase<SourceData, IAspectPropertyMetaData>
    {
        private readonly string _elementDataKey;
        private readonly IReadOnlyDictionary<string, object> _values;
        private readonly IList<IAspectPropertyMetaData> _properties;

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="elementDataKey">
        /// The key the values are added under, such as 'device'.
        /// </param>
        /// <param name="values">
        /// The value of each property, keyed by its name.
        /// </param>
        public SourceElement(
            string elementDataKey,
            IReadOnlyDictionary<string, object> values)
            : base(
                NullLogger<AspectEngineBase<
                    SourceData, IAspectPropertyMetaData>>.Instance,
                (pipeline, element) =>
                    new SourceData(pipeline, (IAspectEngine)element))
        {
            _elementDataKey = elementDataKey;
            _values = values;
            _properties = values
                .Select(v => (IAspectPropertyMetaData)
                    new AspectPropertyMetaData(
                        this,
                        v.Key,
                        v.Value.GetType(),
                        string.Empty,
                        new List<string> { "test" },
                        true))
                .ToList();
        }

        /// <inheritdoc/>
        public override string DataSourceTier => "test";

        /// <inheritdoc/>
        public override string ElementDataKey => _elementDataKey;

        /// <inheritdoc/>
        public override IEvidenceKeyFilter EvidenceKeyFilter =>
            new EvidenceKeyFilterWhitelist(new List<string>());

        /// <inheritdoc/>
        public override IList<IAspectPropertyMetaData> Properties =>
            _properties;

        /// <inheritdoc/>
        protected override void ProcessEngine(
            IFlowData data,
            SourceData aspectData)
        {
            foreach (var value in _values)
            {
                aspectData[value.Key] = value.Value;
            }
        }

        /// <inheritdoc/>
        protected override void UnmanagedResourcesCleanup()
        {
        }
    }
}
