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

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace FiftyOne.Did.Client
{
    /// <summary>
    /// The typed answer from the cloud's redeem endpoint, built by
    /// <see cref="DidClient.RedeemSealedResultAsync(string, string, string, System.Threading.CancellationToken)"/>
    /// from the JSON body. <see cref="Raw"/> keeps the body as received and
    /// <see cref="StatusCode"/> the HTTP status, so nothing the cloud said
    /// is lost in the mapping.
    /// </summary>
    public sealed class RedeemResult
    {
        /// <summary>
        /// The format the cloud writes <c>verifiedAt</c> in, ISO 8601 UTC to
        /// the second.
        /// </summary>
        public const string VerifiedAtFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

        /// <summary>
        /// The HTTP status the cloud answers with when it could not confirm
        /// first use of the sealed result. It gives
        /// <see cref="RedemptionOutcome.Unconfirmed"/> whatever the body
        /// says.
        /// </summary>
        private const int UnconfirmedStatusCode = 503;

        /// <summary>
        /// Creates a result from its parts, for an answer without
        /// <c>status</c> or <c>humanConfidence</c>. <see cref="Outcome"/> is
        /// taken from <paramref name="context"/>, and
        /// <see cref="HumanConfidence"/> is null. Callers normally get one
        /// from <see cref="FromResponse"/> rather than building one.
        /// </summary>
        /// <param name="context">The mapped context verdict.</param>
        /// <param name="contextValue">The raw <c>context</c> string.</param>
        /// <param name="signature">The mapped signature outcome.</param>
        /// <param name="factors">The per-factor outcomes, or null.</param>
        /// <param name="verifiedAt">When the result was sealed, or null.</param>
        /// <param name="secondsSinceVerified">The result's age, or null.</param>
        /// <param name="statusCode">The HTTP status.</param>
        /// <param name="raw">The response body.</param>
        public RedeemResult(
            ContextOutcome context,
            string? contextValue,
            SignatureOutcome signature,
            IReadOnlyDictionary<string, FactorOutcome>? factors,
            DateTime? verifiedAt,
            int? secondsSinceVerified,
            int statusCode,
            string raw)
            : this(
                context, contextValue, signature, factors, verifiedAt,
                secondsSinceVerified, statusCode, raw,
                OutcomeFromContext(context), null, null, null, null)
        {
        }

        /// <summary>
        /// Creates a result from its parts. Callers normally get one from
        /// <see cref="FromResponse"/> rather than building one.
        /// </summary>
        /// <param name="context">The mapped context verdict.</param>
        /// <param name="contextValue">The raw <c>context</c> string.</param>
        /// <param name="signature">The mapped signature outcome.</param>
        /// <param name="factors">The per-factor outcomes, or null.</param>
        /// <param name="verifiedAt">When the result was sealed, or null.</param>
        /// <param name="secondsSinceVerified">The result's age, or null.</param>
        /// <param name="statusCode">The HTTP status.</param>
        /// <param name="raw">The response body.</param>
        /// <param name="outcome">What happened to the sealed result.</param>
        /// <param name="statusValue">The raw <c>status</c> string, or null.</param>
        /// <param name="humanConfidence">The Human Confidence Value, or null.</param>
        /// <param name="humanConfidenceRaw">
        /// The raw <c>humanConfidence</c> string, or null.
        /// </param>
        /// <param name="humanConfidenceNullReason">Why there is no Value, or null.</param>
        public RedeemResult(
            ContextOutcome context,
            string? contextValue,
            SignatureOutcome signature,
            IReadOnlyDictionary<string, FactorOutcome>? factors,
            DateTime? verifiedAt,
            int? secondsSinceVerified,
            int statusCode,
            string raw,
            RedemptionOutcome outcome,
            string? statusValue,
            HumanConfidenceValue? humanConfidence,
            string? humanConfidenceRaw,
            string? humanConfidenceNullReason)
        {
            Context = context;
            ContextValue = contextValue;
            Signature = signature;
            Factors = factors;
            VerifiedAt = verifiedAt;
            SecondsSinceVerified = secondsSinceVerified;
            StatusCode = statusCode;
            Raw = raw ?? string.Empty;
            Outcome = outcome;
            StatusValue = statusValue;
            HumanConfidence = humanConfidence;
            HumanConfidenceRaw = humanConfidenceRaw;
            HumanConfidenceNullReason = humanConfidenceNullReason;
        }

        /// <summary>
        /// What happened to the sealed result, mapped from the
        /// <c>status</c> string. Only <see cref="RedemptionOutcome.Success"/>
        /// carries a verdict in <see cref="Context"/>. A <c>status</c>
        /// string this client does not recognise maps to
        /// <see cref="RedemptionOutcome.Unreadable"/>, so an unexpected
        /// answer never reads as a success. An HTTP 503 is
        /// <see cref="RedemptionOutcome.Unconfirmed"/> whatever the body
        /// says.
        /// <para>
        /// A cloud release that predates <c>status</c> writes the same word
        /// to <c>context</c> instead, so where the answer carries no
        /// <c>status</c> this is taken from <c>context</c>. A failure word
        /// gives that outcome, a verdict the check reached (verified,
        /// mismatch, nocontext, misconfigured or invaliddate) gives
        /// <see cref="RedemptionOutcome.Success"/>, and anything else,
        /// notcheckable included, gives
        /// <see cref="RedemptionOutcome.Unreadable"/>. Read this rather than
        /// the failure members of <see cref="ContextOutcome"/>, which are
        /// obsolete.
        /// </para>
        /// </summary>
        public RedemptionOutcome Outcome { get; }

        /// <summary>
        /// The <c>status</c> string exactly as the cloud sent it, or null
        /// when the body carried none.
        /// </summary>
        public string? StatusValue { get; }

        /// <summary>
        /// The Human Confidence Value the 51Did carries, returned beside the
        /// verdict whatever the verdict is. Present only on
        /// <see cref="RedemptionOutcome.Success"/> for a call that presented
        /// a License Key valid for Human Confidence. Null when the cloud
        /// sent no <c>humanConfidence</c>, which a cloud release that
        /// predates the field never does, and null when the answer holds
        /// <c>humanConfidenceNullReason</c>, whatever
        /// <c>humanConfidence</c> holds. A word this client does not
        /// recognise reads as <see cref="HumanConfidenceValue.Absent"/>.
        /// <see cref="HumanConfidenceRaw"/> keeps the word the cloud sent in
        /// every case.
        /// </summary>
        public HumanConfidenceValue? HumanConfidence { get; }

        /// <summary>
        /// The <c>humanConfidence</c> string exactly as the cloud sent it,
        /// or null when the body carried none.
        /// </summary>
        public string? HumanConfidenceRaw { get; }

        /// <summary>
        /// Why there is no Human Confidence Value on a success. This is the
        /// cloud's reason, such as a call made without a License Key valid
        /// for Human Confidence. Where a success carries neither the Value
        /// nor a reason, as from a cloud release that predates the Value,
        /// it says that the cloud returned no Value. Null where there is a
        /// Value, and on any other outcome where the cloud sent no reason.
        /// <c>[hidden]</c> takes the place of the License Key, the sealed
        /// result, and the transaction of the call.
        /// </summary>
        public string? HumanConfidenceNullReason { get; }

        /// <summary>
        /// The creator context verdict, mapped from the <c>context</c>
        /// string. A string this client does not recognise maps to
        /// <see cref="ContextOutcome.Unreadable"/>, so an unexpected answer
        /// never reads as a pass. On an outcome other than
        /// <see cref="RedemptionOutcome.Success"/> the cloud writes the
        /// reason here too, as it always has, so read
        /// <see cref="Outcome"/> first.
        /// </summary>
        public ContextOutcome Context { get; }

        /// <summary>
        /// The <c>context</c> string exactly as the cloud sent it, or null
        /// when the body carried none.
        /// </summary>
        public string? ContextValue { get; }

        /// <summary>
        /// The signature outcome, mapped from the <c>signature</c> string.
        /// <see cref="SignatureOutcome.Unknown"/> when the field is absent,
        /// which it is on every outcome other than a redeemed verdict.
        /// </summary>
        public SignatureOutcome Signature { get; }

        /// <summary>
        /// The outcome of each creator context factor by name
        /// (<c>transport</c>, <c>device</c>, <c>browserip</c>,
        /// <c>connectionip</c>, <c>asn</c>, <c>platformname</c>,
        /// <c>platformversion</c>, <c>browsername</c>,
        /// <c>browserversion</c>, see <see cref="FactorName"/>), present
        /// only when the cloud sent <c>factors</c>, which it does where
        /// there is something to diagnose, such as a
        /// <see cref="ContextOutcome.Mismatch"/>. Every name the cloud sent
        /// is kept, so a name this package does not list still appears.
        /// </summary>
        public IReadOnlyDictionary<string, FactorOutcome>? Factors { get; }

        /// <summary>
        /// When the verify endpoint checked the context and sealed the
        /// result, UTC. Present on the redeemed and expired outcomes.
        /// </summary>
        public DateTime? VerifiedAt { get; }

        /// <summary>
        /// How long before this redemption the verification happened, in
        /// whole seconds by the cloud's clock. Present on the redeemed and
        /// expired outcomes.
        /// </summary>
        public int? SecondsSinceVerified { get; }

        /// <summary>
        /// The HTTP status the cloud answered with, 200 for every verdict
        /// and 503 for <see cref="RedemptionOutcome.Unconfirmed"/>.
        /// </summary>
        public int StatusCode { get; }

        /// <summary>
        /// The response body as received, except that a client hides its
        /// License Key in it, and the sealed result and the transaction of
        /// the call in <see cref="HumanConfidenceNullReason"/>.
        /// </summary>
        public string Raw { get; }

        /// <summary>
        /// Builds a result from a redeem response. A body that is not a
        /// JSON object, or carries neither <c>status</c> nor
        /// <c>context</c>, gives <see cref="RedemptionOutcome.Unreadable"/>
        /// and <see cref="ContextOutcome.Unreadable"/> with
        /// <see cref="SignatureOutcome.Unknown"/>, and nothing else is read
        /// from it. A body that carries <c>status</c> but no
        /// <c>context</c> gives <see cref="ContextOutcome.Unreadable"/>.
        /// The body is always kept in <see cref="Raw"/>. Fields this client
        /// does not read, such as <c>obsolete</c>, are ignored and kept in
        /// <see cref="Raw"/>.
        /// <para>
        /// A 503 gives Unconfirmed in both <see cref="Outcome"/> and
        /// <see cref="Context"/> whatever the body says, because the status
        /// is the service's own statement that it could not confirm first
        /// use. Nothing else is read from a 503
        /// body, so it carries no signature, factors, times or Human
        /// Confidence fields, and the body is kept in <see cref="Raw"/>.
        /// </para>
        /// </summary>
        /// <param name="statusCode">The HTTP status.</param>
        /// <param name="body">The response body.</param>
        /// <returns>The typed result.</returns>
        public static RedeemResult FromResponse(int statusCode, string body)
        {
            body ??= string.Empty;
            if (statusCode == UnconfirmedStatusCode)
            {
                return Unconfirmed(body);
            }
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(body);
            }
            catch (JsonException)
            {
                return Unreadable(statusCode, body);
            }
            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || (HasValue(root, "status") == false
                        && HasValue(root, "context") == false))
                {
                    return Unreadable(statusCode, body);
                }
                var contextValue = ReadString(root, "context");
                int? seconds = null;
                if (root.TryGetProperty("secondsSinceVerified", out var age)
                    && age.ValueKind == JsonValueKind.Number
                    && age.TryGetInt32(out var parsedAge))
                {
                    seconds = parsedAge;
                }
                var context = ParseContext(contextValue);
                var statusValue = ReadString(root, "status");
                var outcome = statusValue is null
                    ? OutcomeFromContext(context)
                    : ParseStatus(statusValue);
                return new RedeemResult(
                    context,
                    contextValue,
                    ParseSignature(ReadString(root, "signature")),
                    ReadFactors(root),
                    ReadVerifiedAt(root),
                    seconds,
                    statusCode,
                    body,
                    outcome,
                    statusValue,
                    HumanConfidenceFields.ReadValue(root),
                    HumanConfidenceFields.ReadRaw(root),
                    HumanConfidenceFields.ReadNullReason(
                        root, outcome == RedemptionOutcome.Success));
            }
        }

        /// <summary>
        /// True where the object has the member and it is not JSON null.
        /// </summary>
        private static bool HasValue(JsonElement root, string name)
            => root.TryGetProperty(name, out var value)
                && value.ValueKind != JsonValueKind.Null;

        /// <summary>
        /// Maps a <c>status</c> string to its outcome, in any case. Anything
        /// not recognised, including null, is
        /// <see cref="RedemptionOutcome.Unreadable"/>.
        /// </summary>
        /// <param name="value">The <c>status</c> string.</param>
        /// <returns>The outcome.</returns>
        public static RedemptionOutcome ParseStatus(string? value)
        {
            switch (value?.ToLowerInvariant())
            {
                case "success": return RedemptionOutcome.Success;
                case "expired": return RedemptionOutcome.Expired;
                case "replayed": return RedemptionOutcome.Replayed;
                case "unconfirmed": return RedemptionOutcome.Unconfirmed;
                default: return RedemptionOutcome.Unreadable;
            }
        }

        /// <summary>
        /// The <c>status</c> string the cloud uses for an outcome, the
        /// inverse of <see cref="ParseStatus"/>.
        /// </summary>
        /// <param name="outcome">The outcome.</param>
        /// <returns>The cloud's word for it.</returns>
        public static string ToStatusValue(RedemptionOutcome outcome)
        {
            switch (outcome)
            {
                case RedemptionOutcome.Success: return "success";
                case RedemptionOutcome.Expired: return "expired";
                case RedemptionOutcome.Replayed: return "replayed";
                case RedemptionOutcome.Unconfirmed: return "unconfirmed";
                default: return "unreadable";
            }
        }

        // The failure members of ContextOutcome are obsolete for callers,
        // but the cloud still writes those words to context, so this class
        // still reads and writes them.
#pragma warning disable CS0618

        /// <summary>
        /// The outcome an answer without <c>status</c> gives, from the word
        /// in <c>context</c>. A verdict the check reached is a success and
        /// one of the failure words is that failure. Anything else,
        /// <see cref="ContextOutcome.NotCheckable"/> included, is
        /// <see cref="RedemptionOutcome.Unreadable"/>, so a word that is not
        /// a verdict never reads as a success.
        /// </summary>
        private static RedemptionOutcome OutcomeFromContext(ContextOutcome context)
        {
            switch (context)
            {
                case ContextOutcome.Verified:
                case ContextOutcome.Mismatch:
                case ContextOutcome.NoContext:
                case ContextOutcome.Misconfigured:
                case ContextOutcome.InvalidDate:
                    return RedemptionOutcome.Success;
                case ContextOutcome.Expired: return RedemptionOutcome.Expired;
                case ContextOutcome.Replayed: return RedemptionOutcome.Replayed;
                case ContextOutcome.Unconfirmed: return RedemptionOutcome.Unconfirmed;
                default: return RedemptionOutcome.Unreadable;
            }
        }

        /// <summary>
        /// Maps a <c>context</c> string to its outcome. Anything not
        /// recognised, including null, is
        /// <see cref="ContextOutcome.Unreadable"/>.
        /// </summary>
        /// <param name="value">The <c>context</c> string.</param>
        /// <returns>The outcome.</returns>
        public static ContextOutcome ParseContext(string? value)
        {
            switch (value?.ToLowerInvariant())
            {
                case "verified": return ContextOutcome.Verified;
                case "mismatch": return ContextOutcome.Mismatch;
                case "nocontext": return ContextOutcome.NoContext;
                case "notcheckable": return ContextOutcome.NotCheckable;
                case "misconfigured": return ContextOutcome.Misconfigured;
                case "invaliddate": return ContextOutcome.InvalidDate;
                case "expired": return ContextOutcome.Expired;
                case "replayed": return ContextOutcome.Replayed;
                case "unconfirmed": return ContextOutcome.Unconfirmed;
                default: return ContextOutcome.Unreadable;
            }
        }

        /// <summary>
        /// The <c>context</c> string the cloud uses for an outcome, the
        /// inverse of <see cref="ParseContext"/>.
        /// </summary>
        /// <param name="outcome">The outcome.</param>
        /// <returns>The cloud's word for it.</returns>
        public static string ToContextValue(ContextOutcome outcome)
        {
            switch (outcome)
            {
                case ContextOutcome.Verified: return "verified";
                case ContextOutcome.Mismatch: return "mismatch";
                case ContextOutcome.NoContext: return "nocontext";
                case ContextOutcome.NotCheckable: return "notcheckable";
                case ContextOutcome.Misconfigured: return "misconfigured";
                case ContextOutcome.InvalidDate: return "invaliddate";
                case ContextOutcome.Expired: return "expired";
                case ContextOutcome.Replayed: return "replayed";
                case ContextOutcome.Unconfirmed: return "unconfirmed";
                default: return "unreadable";
            }
        }

        /// <summary>
        /// Maps a <c>signature</c> string to its outcome. Anything not
        /// recognised, including null, is
        /// <see cref="SignatureOutcome.Unknown"/>.
        /// </summary>
        /// <param name="value">The <c>signature</c> string.</param>
        /// <returns>The outcome.</returns>
        public static SignatureOutcome ParseSignature(string? value)
        {
            switch (value?.ToLowerInvariant())
            {
                case "verified": return SignatureOutcome.Verified;
                case "invalid": return SignatureOutcome.Invalid;
                default: return SignatureOutcome.Unknown;
            }
        }

        private static RedeemResult Unreadable(int statusCode, string body)
            => WithoutFields(ContextOutcome.Unreadable, statusCode, body);

        private static RedeemResult Unconfirmed(string body)
            => WithoutFields(
                ContextOutcome.Unconfirmed, UnconfirmedStatusCode, body);

        /// <summary>
        /// A result that reads nothing from the body but keeps it, for a 503
        /// or a body that is not a JSON object or carries neither
        /// <c>status</c> nor <c>context</c>.
        /// </summary>
        private static RedeemResult WithoutFields(
            ContextOutcome context, int statusCode, string body)
            => new RedeemResult(
                context, null, SignatureOutcome.Unknown,
                null, null, null, statusCode, body,
                OutcomeFromContext(context), null, null, null, null);

#pragma warning restore CS0618

        private static IReadOnlyDictionary<string, FactorOutcome>? ReadFactors(
            JsonElement root)
        {
            if (root.TryGetProperty("factors", out var element) == false
                || element.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            var factors = new Dictionary<string, FactorOutcome>(
                StringComparer.Ordinal);
            foreach (var factor in element.EnumerateObject())
            {
                var value = factor.Value.ValueKind == JsonValueKind.String
                    ? factor.Value.GetString()
                    : null;
                factors[factor.Name] = ParseFactor(value);
            }
            return factors;
        }

        // Verified, misconfigured and notrecorded are each read on their
        // own, because none of them is a mismatch. Anything else, including
        // a word this client does not know, is a mismatch, so an unexpected
        // value never reads as a pass.
        private static FactorOutcome ParseFactor(string? value)
        {
            switch (value?.ToLowerInvariant())
            {
                case "verified": return FactorOutcome.Verified;
                case "misconfigured": return FactorOutcome.Misconfigured;
                case "notrecorded": return FactorOutcome.NotRecorded;
                default: return FactorOutcome.Mismatch;
            }
        }

        private static DateTime? ReadVerifiedAt(JsonElement root)
        {
            var value = ReadString(root, "verifiedAt");
            if (value is null)
            {
                return null;
            }
            return DateTime.TryParse(
                value, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out var parsed)
                ? parsed
                : null;
        }

        private static string? ReadString(JsonElement element, string name)
            => element.TryGetProperty(name, out var value)
                && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
    }
}
