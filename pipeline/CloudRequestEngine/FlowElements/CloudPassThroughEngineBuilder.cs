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

using FiftyOne.Pipeline.CloudRequestEngine.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using System.Collections.Generic;

namespace FiftyOne.Pipeline.CloudRequestEngine.FlowElements
{
    /// <summary>
    /// Builds a <see cref="CloudPassThroughEngine"/> for one part of the cloud
    /// service's response. Add one after the Cloud Request Engine for each
    /// part no other engine reads, for example <c>browserderived</c>, whose
    /// JavaScript Properties the browser runs. The device detection cloud
    /// pipeline builder adds the <c>browserderived</c> one, so its Properties
    /// reach the Flow Data without a package naming any of them.
    /// </summary>
    public class CloudPassThroughEngineBuilder
        : CloudAspectEngineBuilderBase<
            CloudPassThroughEngineBuilder, CloudPassThroughEngine>
    {
        private readonly ILoggerFactory _loggerFactory;
        private readonly string _elementDataKey;

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="loggerFactory">Creates the engine's loggers.</param>
        /// <param name="elementDataKey">
        /// The name of the part of the cloud response the engine reads, which
        /// is also its Element Data Key.
        /// </param>
        public CloudPassThroughEngineBuilder(
            ILoggerFactory loggerFactory,
            string elementDataKey)
            : base(loggerFactory)
        {
            _loggerFactory = loggerFactory;
            _elementDataKey = elementDataKey;
        }

        /// <summary>
        /// Build the engine.
        /// </summary>
        /// <returns>The engine.</returns>
        public CloudPassThroughEngine Build()
        {
            return BuildEngine();
        }

        /// <summary>
        /// Create a new instance of the engine.
        /// </summary>
        /// <param name="properties">
        /// The requested Properties, which this engine does not use because it
        /// reads every Property of its element.
        /// </param>
        /// <returns>The engine.</returns>
        protected override CloudPassThroughEngine NewEngine(
            List<string> properties)
        {
            return new CloudPassThroughEngine(
                _loggerFactory.CreateLogger<CloudPassThroughEngine>(),
                CreateData,
                _elementDataKey);
        }

        private ICloudPassThroughData CreateData(
            IPipeline pipeline,
            FlowElementBase<
                ICloudPassThroughData, IAspectPropertyMetaData> engine)
        {
            return new CloudPassThroughData(
                _loggerFactory.CreateLogger<CloudPassThroughData>(),
                pipeline,
                engine as IAspectEngine);
        }
    }
}
