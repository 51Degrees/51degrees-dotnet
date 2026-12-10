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
using FiftyOne.Pipeline.CloudRequestEngine.Services;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FiftyOne.Pipeline.CloudRequestEngine.FlowElements
{
    /// <summary>
    /// Gives Human Confidence for a request in one place, whichever way
    /// it reached the server. Add it after the Derived Cloud Engine.
    /// <para>
    /// A sealed result is redeemed once, on the one request that carries
    /// it. Where that request redeemed it, this element makes a kept
    /// result, which the web integration puts in the browser, and on
    /// later requests this element reads the kept result back. With
    /// neither, it gives what the Derived Cloud Engine gives.
    /// </para>
    /// </summary>
    public class HumanConfidenceElement :
        FlowElementBase<IHumanConfidenceData, IElementPropertyMetaData>
    {
        internal const string NO_DERIVED_ENGINE_MESSAGE =
            "No value: the Pipeline has no Derived Cloud Engine. Add one " +
            "before the Human Confidence Element.";

        internal const string NO_DERIVED_VALUE_MESSAGE =
            "No value: the Derived Cloud Engine gave none for this request, " +
            "and the request carried no kept result.";

        private static readonly string COOKIE_EVIDENCE_KEY =
            Core.Constants.EVIDENCE_COOKIE_PREFIX +
            Core.Constants.EVIDENCE_SEPERATOR +
            Constants.HUMAN_CONFIDENCE_KEPT_RESULT_COOKIE;

        private readonly int _lifetimeSeconds;
        private readonly Func<DateTimeOffset> _now;
        private readonly IList<IElementPropertyMetaData> _properties;

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="logger">The logger.</param>
        /// <param name="elementDataFactory">
        /// Makes the element's data.
        /// </param>
        /// <param name="lifetimeSeconds">
        /// How long a kept result is valid for, in seconds.
        /// </param>
        public HumanConfidenceElement(
            ILogger<FlowElementBase<IHumanConfidenceData, IElementPropertyMetaData>> logger,
            Func<IPipeline,
                FlowElementBase<IHumanConfidenceData, IElementPropertyMetaData>,
                IHumanConfidenceData> elementDataFactory,
            int lifetimeSeconds)
            : this(logger, elementDataFactory, lifetimeSeconds,
                  () => DateTimeOffset.UtcNow)
        {
        }

        internal HumanConfidenceElement(
            ILogger<FlowElementBase<IHumanConfidenceData, IElementPropertyMetaData>> logger,
            Func<IPipeline,
                FlowElementBase<IHumanConfidenceData, IElementPropertyMetaData>,
                IHumanConfidenceData> elementDataFactory,
            int lifetimeSeconds,
            Func<DateTimeOffset> now)
            : base(logger, elementDataFactory)
        {
            if (lifetimeSeconds <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(lifetimeSeconds));
            }
            _lifetimeSeconds = lifetimeSeconds;
            _now = now;
            _properties = new[]
            {
                Constants.HUMAN_CONFIDENCE,
                Constants.HUMAN_CONFIDENCE_SOURCE,
            }
            .Select(name => (IElementPropertyMetaData)new ElementPropertyMetaData(
                this, name, typeof(IAspectPropertyValue<string>), true))
            .ToList();
        }

        /// <inheritdoc/>
        public override string ElementDataKey =>
            Constants.HUMAN_CONFIDENCE_ELEMENT_DATA_KEY;

        /// <inheritdoc/>
        public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
            new EvidenceKeyFilterWhitelist(new List<string>
            {
                COOKIE_EVIDENCE_KEY,
                Core.Constants.EVIDENCE_HEADER_USERAGENT_KEY,
            });

        /// <inheritdoc/>
        public override IList<IElementPropertyMetaData> Properties =>
            _properties;

        /// <inheritdoc/>
        protected override void ProcessInternal(IFlowData data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            var result = (HumanConfidenceData)data.GetOrAdd(
                ElementDataKey, CreateElementData);
            var licenseKey = data.Pipeline?
                .GetElement<CloudRequestEngine>()?.KeptResultKey;
            var userAgent = Evidence(
                data, Core.Constants.EVIDENCE_HEADER_USERAGENT_KEY);

            var derived = data.ElementDataAsEnumerable()
                .OfType<IDerivedCloudData>().FirstOrDefault();
            var value = Read(() => derived?.HumanConfidence, out var reason);
            var source = Read(
                () => derived?.HumanConfidenceSource, out var sourceReason);
            reason = sourceReason ?? reason;

            // A result kept from an earlier request, where this one
            // carries one that can be read.
            var hasKept = HumanConfidenceKeptResult.TryOpen(
                licenseKey,
                Evidence(data, COOKIE_EVIDENCE_KEY),
                userAgent,
                _now(),
                out var keptValue,
                out var keptSource);
            result.HasKeptResult = hasKept;

            // A sealed result redeemed on this request comes first, and
            // is kept, unless the kept result came from work in the
            // browser and this one did not.
            if (SealedResultFlowCache.HasSealedResult(data) &&
                value != null && value.HasValue &&
                source != null && source.HasValue &&
                KeptSaysMore(hasKept, keptSource, source.Value) == false)
            {
                result.HumanConfidence = value;
                result.HumanConfidenceSource = source;
                result.KeptResultLifetimeSeconds = _lifetimeSeconds;
                result.KeptResultCookieValue =
                    HumanConfidenceKeptResult.Seal(
                        licenseKey,
                        value.Value,
                        source.Value,
                        userAgent,
                        _now().AddSeconds(_lifetimeSeconds));
                return;
            }

            // Then a result kept from an earlier request, which came
            // from the browser and so says more than this request can.
            if (hasKept)
            {
                result.HumanConfidence =
                    new AspectPropertyValue<string>(keptValue);
                result.HumanConfidenceSource =
                    new AspectPropertyValue<string>(keptSource);
                return;
            }

            // Otherwise what the Derived Cloud Engine gives, with its
            // reasons.
            var message = derived == null
                ? NO_DERIVED_ENGINE_MESSAGE
                : reason ?? NO_DERIVED_VALUE_MESSAGE;
            result.HumanConfidence = value ?? NoValue(message);
            result.HumanConfidenceSource = source ?? NoValue(message);
        }

        // True where the kept result came from work in the browser and the
        // result redeemed on this request did not, so the kept one stays.
        private static bool KeptSaysMore(
            bool hasKept, string keptSource, string redeemedSource) =>
            hasKept &&
            string.Equals(keptSource, "Active", StringComparison.Ordinal) &&
            string.Equals(redeemedSource, "Active", StringComparison.Ordinal) == false;

        private static AspectPropertyValue<string> NoValue(string message) =>
            new AspectPropertyValue<string>
            {
                NoValueMessage = message,
            };

        private static string Evidence(IFlowData data, string key) =>
            data.TryGetEvidence(key, out object value) ?
                value?.ToString() : null;

        private static IAspectPropertyValue<string> Read(
            Func<IAspectPropertyValue<string>> read,
            out string reason)
        {
            reason = null;
            try
            {
                return read();
            }
            catch (PipelineException ex) { reason = ex.Message; }
            catch (KeyNotFoundException ex) { reason = ex.Message; }
            catch (PropertyMissingException ex) { reason = ex.Message; }
            catch (AggregateException ex) { reason = ex.Message; }
            catch (TimeoutException ex) { reason = ex.Message; }
            catch (OperationCanceledException ex) { reason = ex.Message; }
            return null;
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
}
