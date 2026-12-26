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
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;

namespace FiftyOne.Pipeline.AgentSignature.Data
{
    /// <summary>
    /// The agent signature properties as the 51Degrees cloud service gives
    /// them, read from its response by the
    /// <see cref="FlowElement.AgentSignatureCloudEngine"/>.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/agent-signature-element.md">Specification</see>
    /// </summary>
    public class AgentSignatureCloudData : AspectDataBase, IAgentSignatureData
    {
        /// <summary>
        /// The type of each property, by name, as
        /// <see cref="IAgentSignatureData"/> gives it.
        /// </summary>
        internal static readonly IReadOnlyDictionary<string, Type>
            PropertyTypes = new Dictionary<string, Type>(
                StringComparer.OrdinalIgnoreCase)
            {
                { Constants.PROPERTY_STATUS, typeof(IAspectPropertyValue<string>) },
                { Constants.PROPERTY_REASON, typeof(IAspectPropertyValue<string>) },
                { Constants.PROPERTY_AGENT, typeof(IAspectPropertyValue<string>) },
                { Constants.PROPERTY_KEY_ID, typeof(IAspectPropertyValue<string>) },
                { Constants.PROPERTY_ALGORITHM, typeof(IAspectPropertyValue<string>) },
                { Constants.PROPERTY_CREATED, typeof(IAspectPropertyValue<DateTimeOffset>) },
                { Constants.PROPERTY_EXPIRES, typeof(IAspectPropertyValue<DateTimeOffset>) },
                { Constants.PROPERTY_NONCE, typeof(IAspectPropertyValue<string>) },
                { Constants.PROPERTY_PURPOSE, typeof(IAspectPropertyValue<string>) },
                { Constants.PROPERTY_NAME, typeof(IAspectPropertyValue<string>) },
                { Constants.PROPERTY_PRODUCT_TOKEN, typeof(IAspectPropertyValue<string>) },
                { Constants.PROPERTY_CARD_URL, typeof(IAspectPropertyValue<string>) },
            };

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="logger">The logger for this instance.</param>
        /// <param name="pipeline">The pipeline this instance belongs to.</param>
        /// <param name="engine">The engine that made this instance.</param>
        public AgentSignatureCloudData(
            ILogger<AgentSignatureCloudData> logger,
            IPipeline pipeline,
            IAspectEngine engine)
            : base(logger, pipeline, engine)
        {
        }

        /// <inheritdoc/>
        public IAspectPropertyValue<string> AgentSignature =>
            GetAs<IAspectPropertyValue<string>>(Constants.PROPERTY_STATUS);

        /// <inheritdoc/>
        public IAspectPropertyValue<string> AgentSignatureReason =>
            GetAs<IAspectPropertyValue<string>>(Constants.PROPERTY_REASON);

        /// <inheritdoc/>
        public IAspectPropertyValue<string> AgentSignatureAgent =>
            GetAs<IAspectPropertyValue<string>>(Constants.PROPERTY_AGENT);

        /// <inheritdoc/>
        public IAspectPropertyValue<string> AgentSignatureKeyId =>
            GetAs<IAspectPropertyValue<string>>(Constants.PROPERTY_KEY_ID);

        /// <inheritdoc/>
        public IAspectPropertyValue<string> AgentSignatureAlgorithm =>
            GetAs<IAspectPropertyValue<string>>(Constants.PROPERTY_ALGORITHM);

        /// <inheritdoc/>
        public IAspectPropertyValue<DateTimeOffset> AgentSignatureCreated =>
            GetAs<IAspectPropertyValue<DateTimeOffset>>(
                Constants.PROPERTY_CREATED);

        /// <inheritdoc/>
        public IAspectPropertyValue<DateTimeOffset> AgentSignatureExpires =>
            GetAs<IAspectPropertyValue<DateTimeOffset>>(
                Constants.PROPERTY_EXPIRES);

        /// <inheritdoc/>
        public IAspectPropertyValue<string> AgentSignatureNonce =>
            GetAs<IAspectPropertyValue<string>>(Constants.PROPERTY_NONCE);

        /// <inheritdoc/>
        public IAspectPropertyValue<string> AgentSignaturePurpose =>
            GetAs<IAspectPropertyValue<string>>(Constants.PROPERTY_PURPOSE);

        /// <inheritdoc/>
        public IAspectPropertyValue<string> AgentSignatureName =>
            GetAs<IAspectPropertyValue<string>>(Constants.PROPERTY_NAME);

        /// <inheritdoc/>
        public IAspectPropertyValue<string> AgentSignatureProductToken =>
            GetAs<IAspectPropertyValue<string>>(
                Constants.PROPERTY_PRODUCT_TOKEN);

        /// <inheritdoc/>
        public IAspectPropertyValue<string> AgentSignatureCardUrl =>
            GetAs<IAspectPropertyValue<string>>(Constants.PROPERTY_CARD_URL);
    }
}
