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
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace FiftyOne.Pipeline.CloudRequestEngine.FlowElements
{
    /// <summary>
    /// Reads one part of the cloud service's response that no other engine in
    /// this package reads, such as <c>browserderived</c>, and makes its
    /// values part of the Flow Data under the same name. The JSON and
    /// JavaScript builders then pass them on to the page.
    /// <para>
    /// This is how a server passes the cloud service's page scripts on to the
    /// browser. A script the cloud service hands out, such as a browser test,
    /// is a JavaScript Property of its element, so the JavaScript builder runs
    /// it in the page, and the page sends its answers back to the server. The
    /// specification names no Property of the element: the metadata type says
    /// which are JavaScript.
    /// </para>
    /// <para>
    /// The engine takes its Property metadata from the products the Cloud
    /// Request Engine reports for the resource key, matching its Element Data
    /// Key to a product without regard to case.
    /// </para>
    /// </summary>
    public class CloudPassThroughEngine
        : CloudAspectEngineBase<ICloudPassThroughData>
    {
        private readonly string _elementDataKey;

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="logger">The logger for this instance.</param>
        /// <param name="aspectDataFactory">
        /// Creates the Element Data this engine returns.
        /// </param>
        /// <param name="elementDataKey">
        /// The name of the part of the cloud response to read, which is also
        /// this engine's Element Data Key.
        /// </param>
        public CloudPassThroughEngine(
            ILogger<AspectEngineBase<
                ICloudPassThroughData, IAspectPropertyMetaData>> logger,
            Func<IPipeline, FlowElementBase<
                ICloudPassThroughData, IAspectPropertyMetaData>,
                ICloudPassThroughData> aspectDataFactory,
            string elementDataKey)
            : base(logger, aspectDataFactory)
        {
            if (string.IsNullOrWhiteSpace(elementDataKey))
            {
                throw new ArgumentException(
                    "The Element Data Key of a cloud pass through engine " +
                    "must name the part of the cloud response it reads.",
                    nameof(elementDataKey));
            }
            _elementDataKey = elementDataKey.Trim().ToLowerInvariant();
        }

        /// <summary>
        /// The part of the cloud response this engine reads, which is also its
        /// Element Data Key.
        /// </summary>
        public override string ElementDataKey => _elementDataKey;

        /// <summary>
        /// This engine needs no evidence. It works from the cloud response the
        /// Cloud Request Engine already fetched.
        /// </summary>
        public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
            new EvidenceKeyFilterWhitelist(new List<string>());

        /// <summary>
        /// Each Property's value is an
        /// <see cref="IAspectPropertyValue{T}"/>, as for every other cloud
        /// engine, so a JavaScript Property is an
        /// <see cref="IAspectPropertyValue{T}"/> of
        /// <see cref="Core.Data.Types.JavaScript"/>. This engine has no typed
        /// data class, so it wraps the type the response's metadata gives.
        /// </summary>
        /// <param name="propertyMetaData">The Property's metadata.</param>
        /// <param name="parentObjectType">The type that holds it.</param>
        /// <returns>The wrapped Property type.</returns>
        protected override Type GetPropertyType(
            PropertyMetaData propertyMetaData,
            Type parentObjectType)
        {
            var valueType = base.GetPropertyType(
                propertyMetaData, parentObjectType);
            return typeof(IAspectPropertyValue<>).MakeGenericType(valueType);
        }

        /// <summary>
        /// Reads the engine's element from the response and makes each of its
        /// values part of the Flow Data, with the type the accessible
        /// Properties give it, so a JavaScript Property reaches the page like
        /// any other. No Property is named here.
        /// </summary>
        /// <param name="data">The Flow Data being processed.</param>
        /// <param name="aspectData">The Element Data to populate.</param>
        /// <param name="json">The cloud response.</param>
        protected override void ProcessCloudEngine(
            IFlowData data,
            ICloudPassThroughData aspectData,
            string json)
        {
            if (aspectData == null)
            {
                throw new ArgumentNullException(nameof(aspectData));
            }
            // PropertiesForResponse, as every other cloud engine uses, gives
            // an empty list where the accessible Properties are not loaded
            // yet, so no type is known, the values pass through untyped and
            // the page gets Passive, rather than throwing.
            var metaData = PropertiesForResponse
                .Cast<IElementPropertyMetaData>()
                .ToList();
            var values = new Dictionary<string, object>(
                StringComparer.OrdinalIgnoreCase);
            using (var document = JsonDocument.Parse(json))
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    throw new JsonException(
                        "The cloud response is not a JSON object.");
                }
                if (TryGetMember(
                    document.RootElement,
                    _elementDataKey,
                    out var element) &&
                    element.ValueKind == JsonValueKind.Object)
                {
                    foreach (var property in element.EnumerateObject())
                    {
                        values[property.Name] = ValueText(property.Value);
                    }
                }
            }
            var result = CreateAPVDictionary(values, metaData);
            aspectData.PopulateFrom(result);
        }

        /// <summary>
        /// The member of a JSON object with the name, matched exactly where
        /// it can be and otherwise in any letter case.
        /// </summary>
        internal static bool TryGetMember(
            JsonElement obj,
            string name,
            out JsonElement value)
        {
            if (obj.TryGetProperty(name, out value))
            {
                return true;
            }
            foreach (var property in obj.EnumerateObject())
            {
                if (string.Equals(
                    property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
            value = default;
            return false;
        }

        /// <summary>
        /// A value as text: null for null, a string as it is, a number or
        /// true or false in the current culture, and an object or array as
        /// indented JSON.
        /// </summary>
        internal static string ValueText(JsonElement value)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Null:
                    return null;
                case JsonValueKind.String:
                    return value.GetString();
                case JsonValueKind.Number:
                    return value.TryGetInt64(out var integer) ?
                        integer.ToString(CultureInfo.CurrentCulture) :
                        value.GetDouble().ToString(
                            CultureInfo.CurrentCulture);
                case JsonValueKind.True:
                    return bool.TrueString;
                case JsonValueKind.False:
                    return bool.FalseString;
                default:
                    return JsonSerializer.Serialize(value, IndentedOptions);
            }
        }

        private static readonly JsonSerializerOptions IndentedOptions =
            new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            };
    }
}
