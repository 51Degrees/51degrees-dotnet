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
using FiftyOne.Pipeline.CloudRequestEngine.Data;
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Data;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FiftyOne.Pipeline.AgentSignature.FlowElement
{
    /// <summary>
    /// Reads the agent signature properties from the response of the
    /// 51Degrees cloud service, which the <see cref="CloudRequestEngine.FlowElements.CloudRequestEngine"/>
    /// before it in the pipeline fetched, into
    /// <see cref="IAgentSignatureData"/>.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/agent-signature-element.md">Specification</see>
    /// </summary>
    /// <remarks>
    /// The cloud service checks the signature the request carried, which the
    /// cloud request engine forwards as evidence. A server that receives an
    /// agent's requests itself can check the signature on premise with the
    /// <see cref="AgentSignatureElement"/> instead.
    /// </remarks>
    public class AgentSignatureCloudEngine :
        CloudAspectEngineBase<AgentSignatureCloudData>
    {
        // Text stays the text the service sent. The two times are made times
        // by name in ReadTime.
        private static readonly JsonSerializerSettings ResponseSettings =
            new JsonSerializerSettings()
            {
                DateParseHandling = DateParseHandling.None,
            };

        private static readonly JsonSerializerSettings SectionSettings =
            new JsonSerializerSettings()
            {
                Converters = new JsonConverter[] { new CloudJsonConverter() },
                DateParseHandling = DateParseHandling.None,
            };

        /// <summary>
        /// The reason a time has no value where the response has something
        /// there that is not a time.
        /// </summary>
        internal const string TimeNotReadReason =
            "The cloud service gave a time that could not be read";

        private readonly IEvidenceKeyFilter _evidenceKeyFilter =
            new EvidenceKeyFilterWhitelist(new List<string>());

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="logger">The logger for this engine.</param>
        /// <param name="dataFactory">
        /// Makes the data this engine populates.
        /// </param>
        public AgentSignatureCloudEngine(
            ILogger<AgentSignatureCloudEngine> logger,
            Func<IPipeline,
                FlowElementBase<
                    AgentSignatureCloudData,
                    IAspectPropertyMetaData>,
                AgentSignatureCloudData> dataFactory)
            : base(logger, dataFactory)
        {
        }

        /// <summary>
        /// The key of this engine's data, and of its part of the cloud
        /// response, which is the same as the on-premise element's.
        /// </summary>
        public override string ElementDataKey =>
            Constants.DEFAULT_ELEMENT_DATA_KEY;

        /// <summary>
        /// The engine reads the cloud response rather than evidence, so it
        /// accepts none. The cloud request engine sends the signature
        /// headers.
        /// </summary>
        public override IEvidenceKeyFilter EvidenceKeyFilter =>
            _evidenceKeyFilter;

        /// <summary>
        /// Populate the data from this engine's part of the cloud response.
        /// </summary>
        /// <param name="data">The flow data being processed.</param>
        /// <param name="aspectData">The data to populate.</param>
        /// <param name="json">The response of the cloud service.</param>
        protected override void ProcessCloudEngine(
            IFlowData data,
            AgentSignatureCloudData aspectData,
            string json)
        {
            if (aspectData == null)
            {
                throw new ArgumentNullException(nameof(aspectData));
            }
            var dictionary = JsonConvert
                .DeserializeObject<Dictionary<string, object>>(json, ResponseSettings);
            // A response with no part for this engine leaves its data
            // without values.
            if (dictionary.TryGetValue(ElementDataKey, out var section) == false ||
                section == null)
            {
                return;
            }
            var values = JsonConvert.DeserializeObject<Dictionary<string, object>>(
                section.ToString(), SectionSettings);
            ReadTime(values, Constants.PROPERTY_CREATED);
            ReadTime(values, Constants.PROPERTY_EXPIRES);
            aspectData.PopulateFrom(
                CreateAPVDictionary(values, PropertiesForResponse.ToList()));
        }

        /// <summary>
        /// The type of each property, as <see cref="IAgentSignatureData"/>
        /// gives it, whatever type name the service lists.
        /// </summary>
        protected override Type GetPropertyType(
            PropertyMetaData propertyMetaData,
            Type parentObjectType)
        {
            if (propertyMetaData == null)
            {
                throw new ArgumentNullException(nameof(propertyMetaData));
            }
            return AgentSignatureCloudData.PropertyTypes.TryGetValue(
                propertyMetaData.Name, out var type) ?
                type :
                base.GetPropertyType(propertyMetaData, parentObjectType);
        }

        /// <summary>
        /// Make the time the response gives for a property a
        /// <see cref="DateTimeOffset"/> with the offset it has there, or
        /// UTC where it has none. A null stays null, so its reason is kept.
        /// Anything else is no value, with a reason that says so.
        /// </summary>
        private static void ReadTime(
            Dictionary<string, object> values,
            string name)
        {
            var key = values.Keys.FirstOrDefault(k => string.Equals(
                k, name, StringComparison.OrdinalIgnoreCase));
            if (key == null || values[key] == null)
            {
                return;
            }
            if (values[key] is string text && DateTimeOffset.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out var time))
            {
                values[key] = time;
            }
            else
            {
                values[key] = null;
                values[key + "nullreason"] = TimeNotReadReason;
            }
        }
    }
}
