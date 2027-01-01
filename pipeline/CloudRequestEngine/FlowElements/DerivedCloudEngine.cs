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

using FiftyOne.Pipeline.CloudRequestEngine.Data;
using FiftyOne.Pipeline.CloudRequestEngine.Services;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines;
using FiftyOne.Pipeline.Engines.Caching;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FiftyOne.Pipeline.CloudRequestEngine.FlowElements
{
    /// <summary>
    /// Cloud engine for the <c>derived</c> Element Data, which gives the
    /// Human Confidence Properties HumanConfidence and
    /// HumanConfidenceSource.
    /// <para>
    /// On a request that carries no sealed result, both are read from the
    /// <c>derived</c> member of the cloud service's response, and any text
    /// there other than High, Medium or Low gives HumanConfidence no value,
    /// with the reason. On a request
    /// that carries one, the <see cref="CloudRequestEngine"/> redeems it
    /// through its own call, and the two Properties are the Value and the
    /// source, <c>Passive</c> or <c>Active</c>, that the response gives.
    /// Where nothing was redeemed, HumanConfidence is <c>Medium</c> and
    /// HumanConfidenceSource has no value, with a message that says why.
    /// A consumer only reads the two Properties.
    /// </para>
    /// <para>
    /// In a Pipeline with no Cloud Request Engine nothing is redeemed, so
    /// this engine gives HumanConfidence <c>Medium</c> and
    /// HumanConfidenceSource no value, with the reason, on a request that
    /// carries a sealed result, and neither Property a value, with the
    /// reason, on any other request.
    /// </para>
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md">Specification</see>
    /// </summary>
    public class DerivedCloudEngine : CloudAspectEngineBase<IDerivedCloudData>
    {
        /// <summary>
        /// The Values a redeemed sealed result can have. Any other value,
        /// <c>Unknown</c> included, means it was not redeemed.
        /// </summary>
        private static readonly string[] REDEEMED_VALUES =
        {
            "High",
            "Medium",
            "Low",
        };

        /// <summary>
        /// The sources a redeemed sealed result can carry.
        /// </summary>
        private static readonly string[] SOURCE_VALUES =
        {
            "Passive",
            "Active",
        };

        /// <summary>
        /// The Values HumanConfidence can have. Any other text in a
        /// response, such as a sealed result or Unknown, is never its value.
        /// </summary>
        private static readonly string[] PROPERTY_VALUES =
        {
            "High",
            "Medium",
            "Low",
        };

        /// <summary>
        /// The two Properties described locally, so the values in a cloud
        /// response are given their types before the cloud's property
        /// list has been fetched.
        /// </summary>
        private readonly List<IElementPropertyMetaData> _propertyTypes;

        /// <summary>
        /// Why neither Property has a value on a request with no sealed
        /// result in a Pipeline with no Cloud Request Engine.
        /// </summary>
        internal const string NO_REQUEST_ENGINE_MESSAGE =
            "The Pipeline has no Cloud Request Engine, so HumanConfidence " +
            "and HumanConfidenceSource have a value only on a request that " +
            "carries a sealed result. Add a Cloud Request Engine before the " +
            "DerivedCloudEngine for other requests.";

        // Why HumanConfidenceSource has no value on a request that carries
        // a sealed result the package did not redeem, one message for each
        // case, worded exactly as the specification's table gives it in
        // every language. Where more than one case is true, the message is
        // for the first of them in the table's order. Where the response
        // gives the source as null, the remote server's reason is used
        // instead.
        // See https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#where-the-sealed-result-is-not-redeemed

        internal const string NOT_REDEEMED_NOTHING_REDEEMS =
            "No value: nothing in the Pipeline redeems the sealed result. Add a Cloud Request Engine with a License Key valid for Human Confidence, as the package documentation shows.";

        internal const string NOT_REDEEMED_NO_LICENSE_KEY =
            "No value: the Cloud Request Engine has no License Key. Give it a License Key valid for Human Confidence.";

        internal const string NOT_REDEEMED_NO_TRANSACTION =
            "No value: no transaction is kept for this page. Send the sealed result once, with its page id, to the server that served the page.";

        internal const string NOT_REDEEMED_NO_REQUEST =
            "No value: the Cloud Request Engine made no request, because it is in a recovery period. Try again later.";

        internal const string NOT_REDEEMED_REQUEST_FAILED =
            "No value: the request to the remote server failed or timed out. Check the connection to the remote server and try again.";

        internal const string NOT_REDEEMED_NOT_COVERED =
            "No value: the License Key does not cover HumanConfidence. Use a License Key valid for Human Confidence.";

        internal const string NOT_REDEEMED_NO_DERIVED =
            "No value: the remote server returned no HumanConfidence. Check that the cloud endpoint supports Human Confidence.";

        internal const string NOT_REDEEMED_NOT_A_VALUE =
            "No value: the remote server returned a HumanConfidence this package does not know. Update the package.";

        internal const string NOT_REDEEMED_NOT_A_SOURCE =
            "No value: the remote server returned a HumanConfidenceSource this package does not know. Update the package.";

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="logger">
        /// The logger to use.
        /// </param>
        /// <param name="aspectDataFactory">
        /// The factory function to use when the engine creates an
        /// <see cref="IDerivedCloudData"/> instance.
        /// </param>
        public DerivedCloudEngine(
            ILogger<AspectEngineBase<IDerivedCloudData, IAspectPropertyMetaData>> logger,
            Func<IPipeline,
                FlowElementBase<IDerivedCloudData, IAspectPropertyMetaData>,
                IDerivedCloudData> aspectDataFactory)
            : base(logger, aspectDataFactory)
        {
            _propertyTypes = new[]
            {
                Constants.HUMAN_CONFIDENCE,
                Constants.HUMAN_CONFIDENCE_SOURCE,
            }
            .Select(name => (IElementPropertyMetaData)new AspectPropertyMetaData(
                this,
                name,
                typeof(IAspectPropertyValue<string>),
                "Bot Detection",
                new List<string>(),
                true))
            .ToList();
        }

        /// <inheritdoc/>
        public override string ElementDataKey =>
            Constants.DERIVED_ELEMENT_DATA_KEY;

        /// <summary>
        /// The Properties the Cloud Request Engine's property list gives
        /// for this engine, or in a Pipeline with no Cloud Request Engine,
        /// the two Properties described locally, so that Pipeline is built.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#where-the-sealed-result-is-not-redeemed">Specification</see>
        /// </summary>
        public override IList<IAspectPropertyMetaData> Properties =>
            HasNoRequestEngine()
                ? _propertyTypes.Cast<IAspectPropertyMetaData>().ToList()
                : base.Properties;

        /// <summary>
        /// True where the engine is in one Pipeline and it holds no Cloud
        /// Request Engine.
        /// </summary>
        private bool HasNoRequestEngine()
        {
            var pipelines = Pipelines;
            return pipelines.Count == 1 &&
                pipelines[0].GetElement<ICloudRequestEngine>() == null;
        }

        /// <summary>
        /// The sealed result and the page id beside it, so a web
        /// integration adds them to the Evidence. The sealed result is
        /// never written to the Element Data.
        /// </summary>
        public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
            new EvidenceKeyFilterWhitelist(new List<string>
            {
                Constants.EVIDENCE_HUMAN_CONFIDENCE,
                Constants.EVIDENCE_HUMAN_CONFIDENCE_PAGE,
            });

        /// <summary>
        /// On a request that carries a sealed result, gives the two
        /// Properties as
        /// <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#when-humanconfidence-arrives-sealed">the specification</see>
        /// sets out, without throwing and without adding an error of its
        /// own. Any failure of the request is the
        /// <see cref="CloudRequestEngine"/>'s error alone. Every other
        /// request is processed as any cloud engine processes it.
        /// </summary>
        /// <param name="data">The Flow Data to process.</param>
        /// <param name="aspectData">The data to populate.</param>
        protected override void ProcessEngine(
            IFlowData data,
            IDerivedCloudData aspectData)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (aspectData == null)
            {
                throw new ArgumentNullException(nameof(aspectData));
            }
            if (SealedResultFlowCache.HasSealedResult(data) == false)
            {
                if (HasNoRequestEngine())
                {
                    aspectData.PopulateFrom(new Dictionary<string, object>
                    {
                        [Constants.HUMAN_CONFIDENCE] = NoValue(),
                        [Constants.HUMAN_CONFIDENCE_SOURCE] = NoValue(),
                    });
                    return;
                }
                base.ProcessEngine(data, aspectData);
                return;
            }
            var (value, source) = Redemption(data);
            aspectData.PopulateFrom(new Dictionary<string, object>
            {
                [Constants.HUMAN_CONFIDENCE] =
                    new AspectPropertyValue<string>(value),
                [Constants.HUMAN_CONFIDENCE_SOURCE] = source,
            });
        }

        /// <summary>
        /// The text of a log entry about an error of any element, with every
        /// sealed result, transaction, and challenge in the Evidence left
        /// out, in a Pipeline with no Cloud Request Engine too. The License
        /// Keys of any the Pipeline has are left out first, and the
        /// transactions they keep are left out too.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md">Specification</see>
        /// </summary>
        /// <param name="exception">The error.</param>
        /// <param name="text">The text to log.</param>
        /// <param name="element">The element that reports the error.</param>
        /// <param name="data">The flow data, or null.</param>
        /// <returns>
        /// The text with the values hidden, or null where it has none.
        /// </returns>
        protected override string ErrorLogText(
            Exception exception,
            string text,
            IFlowElement element,
            IFlowData data)
        {
            if (data == null)
            {
                return null;
            }
#pragma warning disable CA1031 // A log entry must not raise an error.
            try
            {
                var hidden = HiddenText.HideAgain(
                    text,
                    data.Pipeline == null
                        ? Array.Empty<string>()
                        : CloudRequestEngine.LicenseKeysOf(
                            new[] { data.Pipeline }),
                    CloudRequestEngine.ValuesOf(data));
                return hidden == text ? null : hidden;
            }
            catch (Exception)
            {
                return CloudRequestEngine.UNREADABLE_ERROR;
            }
#pragma warning restore CA1031
        }

        /// <summary>
        /// A value of one of the two Properties with no value, and the
        /// reason, in a Pipeline with no Cloud Request Engine.
        /// </summary>
        private static AspectPropertyValue<string> NoValue() =>
            new AspectPropertyValue<string>
            {
                NoValueMessage = NO_REQUEST_ENGINE_MESSAGE,
            };

        /// <inheritdoc/>
        protected override void ProcessCloudEngine(
            IFlowData data,
            IDerivedCloudData aspectData,
            IReadOnlyDictionary<string, JToken> response)
        {
            if (aspectData == null)
            {
                throw new ArgumentNullException(nameof(aspectData));
            }
            var derived = ObjectIn(
                response, Constants.DERIVED_ELEMENT_DATA_KEY);
            if (derived == null)
            {
                return;
            }
            // Only the two Properties, with the reason beside each where
            // the cloud service gives it as null.
            var values = derived.Properties()
                .Where(p => _propertyTypes.Any(t =>
                    p.Name.StartsWith(t.Name, StringComparison.OrdinalIgnoreCase) &&
                    (p.Name.Length == t.Name.Length ||
                    p.Name.Substring(t.Name.Length).Equals(
                        "nullreason", StringComparison.OrdinalIgnoreCase))))
                .ToDictionary(
                    p => p.Name,
                    p => p.Value.Type == JTokenType.Null
                        ? null
                        : (object)p.Value.ToString(),
                    StringComparer.OrdinalIgnoreCase);
            // HumanConfidence is only ever one of its own values, so other
            // text reads as a missing value.
            var notAValue =
                values.TryGetValue(Constants.HUMAN_CONFIDENCE, out var text) &&
                text != null &&
                PROPERTY_VALUES.Contains((string)text, StringComparer.Ordinal) == false;
            if (notAValue)
            {
                values.Remove(Constants.HUMAN_CONFIDENCE);
                values.Remove(Constants.HUMAN_CONFIDENCE + "nullreason");
            }
            var result = CreateAPVDictionary(values, _propertyTypes);
            if (notAValue)
            {
                result[Constants.HUMAN_CONFIDENCE] = new AspectPropertyValue<string>
                {
                    NoValueMessage = MissingPropertyServiceCloud.Instance
                        .GetMissingPropertyReason(
                            Constants.HUMAN_CONFIDENCE,
                            new IAspectEngine[] { this },
                            aspectData)
                        .Description,
                };
            }
            aspectData.PopulateFrom(result);
        }

        /// <summary>
        /// HumanConfidence and HumanConfidenceSource for a request that
        /// carries a sealed result. Where the <see cref="CloudRequestEngine"/>
        /// redeemed it, they are the Value and the source in the response.
        /// Where it did not, HumanConfidence is <c>Medium</c> and
        /// HumanConfidenceSource has no value, with the remote server's
        /// null reason where the response gives the source as null, and
        /// otherwise the message for the case that applied.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#where-the-sealed-result-is-not-redeemed">Specification</see>
        /// </summary>
        private (string Value, AspectPropertyValue<string> Source) Redemption(
            IFlowData data)
        {
            if (HasNoRequestEngine())
            {
                return NotRedeemed(NOT_REDEEMED_NOTHING_REDEEMS);
            }
            if (TryRead(
                () => data.GetFromElement(RequestEngine.GetInstance()),
                out var requestData,
                out var failure) == false ||
                requestData == null)
            {
                return NotRedeemed(FailureReason(data, failure));
            }
            // Waits for a lazy loaded result, so the request has been
            // worked out before the reason it was not sent is read.
            var hasResponse = TryRead(
                () => requestData.JsonResponse,
                out var json,
                out failure);
            if (requestData.SealedResultSent == false)
            {
                return NotRedeemed(requestData.SealedResultNotSentReason ??
                    FailureReason(data, failure));
            }
            if (hasResponse == false || string.IsNullOrEmpty(json))
            {
                return NotRedeemed(FailureReason(data, failure));
            }
            JObject response;
            try
            {
                response = CloudRequestData.Parse(json);
            }
            catch (JsonReaderException)
            {
                return NotRedeemed(NOT_REDEEMED_REQUEST_FAILED);
            }
            var derived = Derived(response);
            if (derived == null)
            {
                return NotRedeemed(NOT_REDEEMED_NO_DERIVED);
            }
            var source = derived.GetValue(
                Constants.HUMAN_CONFIDENCE_SOURCE,
                StringComparison.OrdinalIgnoreCase);
            if (source?.Type == JTokenType.Null)
            {
                // The remote server's reason names the redemption's
                // status, and is given unchanged. Without one, the cases
                // below are taken in order.
                var reason = derived.GetValue(
                    Constants.HUMAN_CONFIDENCE_SOURCE + "nullreason",
                    StringComparison.OrdinalIgnoreCase);
                if (reason?.Type == JTokenType.String &&
                    string.IsNullOrEmpty(reason.Value<string>()) == false)
                {
                    return NotRedeemed(reason.Value<string>());
                }
            }
            var value = derived.GetValue(
                Constants.HUMAN_CONFIDENCE,
                StringComparison.OrdinalIgnoreCase);
            if (value == null)
            {
                return NotRedeemed(NOT_REDEEMED_NO_DERIVED);
            }
            var text = Text(value);
            if (REDEEMED_VALUES.Contains(text, StringComparer.Ordinal) == false)
            {
                return NotRedeemed(NOT_REDEEMED_NOT_A_VALUE);
            }
            var sourceText = Text(source);
            if (SOURCE_VALUES.Contains(sourceText, StringComparer.Ordinal) == false)
            {
                return NotRedeemed(NOT_REDEEMED_NOT_A_SOURCE);
            }
            return (text, new AspectPropertyValue<string>(sourceText));
        }

        /// <summary>
        /// HumanConfidence <c>Medium</c>, and HumanConfidenceSource with no
        /// value and the message given.
        /// </summary>
        private static (string, AspectPropertyValue<string>) NotRedeemed(
            string message) =>
            (Constants.HUMAN_CONFIDENCE_NOT_REDEEMED,
                new AspectPropertyValue<string> { NoValueMessage = message });

        /// <summary>
        /// The text of a JSON string, or null for any other token.
        /// </summary>
        private static string Text(JToken token) =>
            token?.Type == JTokenType.String ? token.Value<string>() : null;

        /// <summary>
        /// Which case applied where the Cloud Request Engine gave no
        /// response to read, from the failure met reading it and the
        /// Cloud Request Engine's errors in the Flow Data: nothing redeems
        /// where no request was made and nothing failed, no request in a
        /// recovery period, an errors list that names HumanConfidence in a
        /// response with a success status, or a failed request.
        /// </summary>
        private static string FailureReason(IFlowData data, Exception failure)
        {
            var exceptions = new List<Exception>();
            if (failure != null)
            {
                exceptions.Add(failure);
            }
            exceptions.AddRange((data.Errors ?? new List<IFlowError>())
                .Where(e => e.FlowElement is ICloudRequestEngine &&
                    e.ExceptionData != null)
                .Select(e => e.ExceptionData));
            var all = exceptions.SelectMany(Flatten).ToList();
            if (all.Count == 0)
            {
                return NOT_REDEEMED_NOTHING_REDEEMS;
            }
            if (all.Any(e => e is CloudRequestEngineTemporarilyUnavailableException))
            {
                return NOT_REDEEMED_NO_REQUEST;
            }
            if (all.OfType<CloudRequestException>().Any(e =>
                e.HttpStatusCode >= 200 && e.HttpStatusCode <= 299 &&
                e.Message.IndexOf(
                    Constants.HUMAN_CONFIDENCE,
                    StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return NOT_REDEEMED_NOT_COVERED;
            }
            return NOT_REDEEMED_REQUEST_FAILED;
        }

        /// <summary>
        /// An exception and every exception inside it.
        /// </summary>
        private static IEnumerable<Exception> Flatten(Exception exception)
        {
            var pending = new Stack<Exception>();
            pending.Push(exception);
            while (pending.Count > 0)
            {
                var current = pending.Pop();
                yield return current;
                if (current is AggregateException aggregate)
                {
                    foreach (var inner in aggregate.InnerExceptions)
                    {
                        pending.Push(inner);
                    }
                }
                else if (current.InnerException != null)
                {
                    pending.Push(current.InnerException);
                }
            }
        }

        /// <summary>
        /// Reads a value from the Cloud Request Engine's data. False, with
        /// the failure, where the read failed. A failed request is already
        /// recorded as the Cloud Request Engine's error, so nothing is
        /// recorded or thrown here.
        /// </summary>
        private static bool TryRead<T>(
            Func<T> read,
            out T value,
            out Exception failure)
        {
            value = default;
            failure = null;
            try
            {
                value = read();
                return true;
            }
            catch (PipelineException ex)
            {
                // No Cloud Request Engine, or a failure met while waiting
                // for its lazy loaded result.
                failure = ex;
            }
            catch (KeyNotFoundException ex)
            {
                failure = ex;
            }
            catch (PropertyMissingException ex)
            {
                failure = ex;
            }
            catch (AggregateException ex)
            {
                failure = ex;
            }
            catch (TimeoutException ex)
            {
                failure = ex;
            }
            catch (OperationCanceledException ex)
            {
                failure = ex;
            }
            return false;
        }

        /// <summary>
        /// The <c>derived</c> member of a response, in any letter case, or
        /// null where there is none.
        /// </summary>
        private static JObject Derived(JObject response) =>
            response.GetValue(
                Constants.DERIVED_ELEMENT_DATA_KEY,
                StringComparison.OrdinalIgnoreCase) as JObject;
    }
}
