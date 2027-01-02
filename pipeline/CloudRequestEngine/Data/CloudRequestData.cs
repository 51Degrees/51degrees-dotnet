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
using FiftyOne.Pipeline.CloudRequestEngine.Services;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace FiftyOne.Pipeline.CloudRequestEngine.Data
{
    /// <summary>
    /// The <see cref="IElementData"/> class for 
    /// <see cref="FlowElements.CloudRequestEngine"/>.
    /// </summary>
    public class CloudRequestData : AspectDataBase
    {
        private const string JSON_RESPONSE_KEY = "json-response";
        private const string PROCESS_STARTED_KEY = "process-started";

        /// <summary>
        /// The JSON response of the 51Degrees cloud service. <c>(hidden)</c>
        /// is written for the License Key and, in the reason a Property has no
        /// value, for the request's sealed Human Confidence result,
        /// transaction, challenge, and page id. Everything else is as the
        /// service sent it.
        /// </summary>
        public string JsonResponse
        {
            get { return base[JSON_RESPONSE_KEY]?.ToString(); }
            set { base[JSON_RESPONSE_KEY] = value; }
        }

        /// <summary>
        /// <see cref="JsonResponse"/> if processing has set it, or null. This
        /// never waits for lazy loading.
        /// </summary>
        internal string JsonResponseIfSet =>
            TryGet(JSON_RESPONSE_KEY, out var value) ? value?.ToString() : null;

        /// <summary>
        /// The JSON response keyed by its top level members, such as
        /// 'device' or 'ip', parsed once and shared by every cloud engine
        /// that reads it. Null when there is no response.
        /// </summary>
        /// <remarks>
        /// Where a member is given more than once, the last one counts.
        /// Setting <see cref="JsonResponse"/> to other text means the next
        /// read parses that text.
        /// </remarks>
        /// <exception cref="JsonException">
        /// Thrown when the response is not a JSON object.
        /// </exception>
        public IReadOnlyDictionary<string, JsonElement> ParsedResponse
        {
            get
            {
                var json = JsonResponse;
                if (string.IsNullOrEmpty(json))
                {
                    return null;
                }
                var parsed = Volatile.Read(ref _parsed);
                if (parsed == null || ReferenceEquals(parsed.Json, json) == false)
                {
                    // Two readers that get here at once each parse the
                    // same text, and either result is right.
                    parsed = new ParsedJson(json, Parse(json));
                    Volatile.Write(ref _parsed, parsed);
                }
                return parsed.Response;
            }
        }

        /// <summary>
        /// Parse a cloud response into its top level members.
        /// </summary>
        /// <exception cref="JsonException">
        /// Thrown when the text is not a JSON object.
        /// </exception>
        internal static IReadOnlyDictionary<string, JsonElement> Parse(
            string json)
        {
            // Read this way, the elements need no document kept or disposed.
            var root = JsonSerializer.Deserialize<JsonElement>(
                JsonSurrogates.Replace(json));
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException("The response is not a JSON object.");
            }
            return new ReadOnlyDictionary<string, JsonElement>(Members(root));
        }

        /// <summary>
        /// The members of a JSON object by name. Where a name is there more
        /// than once, the last one counts.
        /// </summary>
        internal static Dictionary<string, JsonElement> Members(
            JsonElement element)
        {
            var members = new Dictionary<string, JsonElement>();
            foreach (var member in element.EnumerateObject())
            {
                members[member.Name] = member.Value;
            }
            return members;
        }

        /// <summary>
        /// The value under a name, matched exactly where it can be and
        /// otherwise in any letter case. Its kind is
        /// <see cref="JsonValueKind.Undefined"/> where there is none.
        /// </summary>
        internal static JsonElement ValueIn(
            IReadOnlyDictionary<string, JsonElement> members,
            string name) =>
            members.TryGetValue(name, out var exact) ?
                exact :
                members.FirstOrDefault(p => p.Key.Equals(
                    name, StringComparison.OrdinalIgnoreCase)).Value;

        private ParsedJson _parsed;

        /// <summary>
        /// Set the response, together with the object the engine has
        /// already parsed it into, so that it is not parsed again.
        /// </summary>
        /// <param name="json">The response.</param>
        /// <param name="parsed">
        /// The response parsed, or null to parse it when it is first read.
        /// </param>
        internal void SetResponse(
            string json, IReadOnlyDictionary<string, JsonElement> parsed)
        {
            JsonResponse = json;
            Volatile.Write(
                ref _parsed,
                parsed == null ? null : new ParsedJson(json, parsed));
        }

        /// <summary>
        /// A response and its parsed form, kept together so that a reader
        /// can tell the parsed form belongs to the response it read.
        /// </summary>
        private sealed class ParsedJson
        {
            public ParsedJson(
                string json, IReadOnlyDictionary<string, JsonElement> parsed)
            {
                Json = json;
                Response = parsed;
            }

            public string Json { get; }

            public IReadOnlyDictionary<string, JsonElement> Response { get; }
        }

        /// <summary>
        /// Flag to confirm that the CloudRequestEngine has started processing.
        /// </summary>
        public bool? ProcessStarted
        {
            get { return base[PROCESS_STARTED_KEY] as bool?; }
            set { base[PROCESS_STARTED_KEY] = value; }
        }

        /// <summary>
        /// True when the request to the cloud service carried a sealed
        /// Human Confidence result to redeem, with the License Key, and
        /// with the transaction kept for its page where there was one. Set
        /// before the request is sent, so it holds even when the request
        /// fails. It is not an Element Data value, so it never reaches the
        /// JSON Builder.
        /// </summary>
        internal bool SealedResultSent { get; set; }

        /// <summary>
        /// Why the request did not carry the sealed result it arrived
        /// with, or null where it carried it or arrived with none. Set
        /// with <see cref="SealedResultSent"/>, and likewise never an
        /// Element Data value.
        /// </summary>
        internal string SealedResultNotSentReason { get; set; }

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="logger">
        /// The logger for this instance
        /// </param>
        /// <param name="pipeline">
        /// The pipeline this instance was created by.
        /// </param>
        /// <param name="engine">
        /// The engine that created this instance.
        /// </param>
        public CloudRequestData(
            ILogger<AspectDataBase> logger,
            IPipeline pipeline,
            IAspectEngine engine) : base(logger, pipeline, engine)
        {
        }
    }
}
