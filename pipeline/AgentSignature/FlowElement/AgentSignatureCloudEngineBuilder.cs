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
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;

namespace FiftyOne.Pipeline.AgentSignature.FlowElement
{
    /// <summary>
    /// Builder for the <see cref="AgentSignatureCloudEngine"/>. The engine
    /// goes after a <see cref="CloudRequestEngine.FlowElements.CloudRequestEngine"/> in the pipeline.
    /// </summary>
    public class AgentSignatureCloudEngineBuilder :
        CloudAspectEngineBuilderBase<
            AgentSignatureCloudEngineBuilder,
            AgentSignatureCloudEngine>
    {
        private readonly ILoggerFactory _loggerFactory;

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="loggerFactory">
        /// The factory to make the engine's and its data's loggers with.
        /// </param>
        public AgentSignatureCloudEngineBuilder(ILoggerFactory loggerFactory)
            : base(loggerFactory)
        {
            _loggerFactory = loggerFactory ??
                throw new ArgumentNullException(nameof(loggerFactory));
        }

        /// <summary>
        /// Build the engine.
        /// </summary>
        /// <returns>The engine.</returns>
        public AgentSignatureCloudEngine Build()
        {
            return BuildEngine();
        }

        /// <inheritdoc/>
        protected override AgentSignatureCloudEngine NewEngine(
            List<string> properties)
        {
            return new AgentSignatureCloudEngine(
                _loggerFactory.CreateLogger<AgentSignatureCloudEngine>(),
                CreateData);
        }

        private AgentSignatureCloudData CreateData(
            IPipeline pipeline,
            FlowElementBase<
                AgentSignatureCloudData,
                IAspectPropertyMetaData> engine)
        {
            return new AgentSignatureCloudData(
                _loggerFactory.CreateLogger<AgentSignatureCloudData>(),
                pipeline,
                (IAspectEngine)engine);
        }
    }
}
