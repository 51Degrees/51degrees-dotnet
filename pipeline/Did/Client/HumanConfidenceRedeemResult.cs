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
using System.Globalization;
using System.Text.Json;

namespace FiftyOne.Did.Client
{
    /// <summary>
    /// The typed answer from the cloud's <c>hc/redeem</c> endpoint, built by
    /// <see cref="HumanConfidenceClient.RedeemSealedResultAsync"/> from the
    /// JSON body. <see cref="Raw"/> keeps the body as received and
    /// <see cref="StatusCode"/> the HTTP status, so nothing the cloud said
    /// is lost in the mapping.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#the-human-confidence-class-library">Specification</see>
    /// </summary>
    public sealed class HumanConfidenceRedeemResult
    {
        /// <summary>
        /// HumanConfidence wherever the sealed result was not redeemed.
        /// </summary>
        public const string NotRedeemedValue = "Medium";

        /// <summary>
        /// The HTTP status the cloud answers with when it could not confirm
        /// first use of the sealed result. It gives
        /// <see cref="RedemptionOutcome.Unconfirmed"/> whatever the body
        /// says.
        /// </summary>
        private const int UnconfirmedStatusCode = 503;

        private static readonly string[] Values = { "High", "Medium", "Low" };

        private static readonly string[] Sources = { "Passive", "Active" };

        /// <summary>
        /// Creates a result from its parts. Callers normally get one from
        /// <see cref="FromResponse"/> rather than building one.
        /// </summary>
        /// <param name="outcome">What happened to the sealed result.</param>
        /// <param name="statusValue">The raw <c>status</c> string, or null.</param>
        /// <param name="humanConfidence">
        /// The Value, which is <see cref="NotRedeemedValue"/> unless the
        /// outcome is <see cref="RedemptionOutcome.Success"/>.
        /// </param>
        /// <param name="humanConfidenceSource">
        /// The source the sealed result carries, or null unless the outcome
        /// is <see cref="RedemptionOutcome.Success"/>.
        /// </param>
        /// <param name="verifiedAt">When the check was made, or null.</param>
        /// <param name="secondsSinceVerified">The result's age, or null.</param>
        /// <param name="statusCode">The HTTP status.</param>
        /// <param name="raw">The response body.</param>
        public HumanConfidenceRedeemResult(
            RedemptionOutcome outcome,
            string? statusValue,
            string humanConfidence,
            string? humanConfidenceSource,
            DateTime? verifiedAt,
            int? secondsSinceVerified,
            int statusCode,
            string raw)
        {
            Redemption = outcome;
            StatusValue = statusValue;
            HumanConfidence = humanConfidence;
            HumanConfidenceSource = humanConfidenceSource;
            VerifiedAt = verifiedAt;
            SecondsSinceVerified = secondsSinceVerified;
            StatusCode = statusCode;
            Raw = raw ?? string.Empty;
        }

        /// <summary>
        /// What happened to the sealed result, mapped from the
        /// <c>status</c> string, with the values a 51Did redemption gives.
        /// A <c>status</c> string this client does not recognize maps to
        /// <see cref="RedemptionOutcome.Unreadable"/>, so an unexpected
        /// answer never reads as a success. An HTTP 503 is
        /// <see cref="RedemptionOutcome.Unconfirmed"/> whatever the body
        /// says. Where it is not <see cref="RedemptionOutcome.Success"/>,
        /// HumanConfidence is <c>Medium</c> and HumanConfidenceSource has no
        /// value.
        /// </summary>
        public RedemptionOutcome Redemption { get; }

        /// <summary>
        /// The <c>status</c> string exactly as the cloud sent it, or null
        /// when the body carried none.
        /// </summary>
        public string? StatusValue { get; }

        /// <summary>
        /// HumanConfidence, being <c>High</c>, <c>Medium</c> or <c>Low</c>.
        /// </summary>
        public string HumanConfidence { get; }

        /// <summary>
        /// HumanConfidenceSource, being <c>Passive</c> or <c>Active</c> as
        /// the sealed result carries it.
        /// </summary>
        public string? HumanConfidenceSource { get; }

        /// <summary>
        /// When the check was made, in UTC to the second, or null when the
        /// answer carried no time.
        /// </summary>
        public DateTime? VerifiedAt { get; }

        /// <summary>
        /// The number of seconds since the check was made, or null when the
        /// answer carried none.
        /// </summary>
        public int? SecondsSinceVerified { get; }

        /// <summary>
        /// The HTTP status the cloud answered with, 200 for every outcome
        /// and 503 for <see cref="RedemptionOutcome.Unconfirmed"/>.
        /// </summary>
        public int StatusCode { get; }

        /// <summary>
        /// The response body as received, except that a client hides its
        /// License Key in it, and the sealed result and the transaction of
        /// the call in a null reason.
        /// </summary>
        public string Raw { get; }

        /// <summary>
        /// Builds a result from a redeem answer with status 200 or 503. A
        /// 503 gives <see cref="RedemptionOutcome.Unconfirmed"/> whatever
        /// the body holds, and nothing is read from its body. A body that
        /// is not a JSON object, or holds no <c>status</c>, gives
        /// <see cref="RedemptionOutcome.Unreadable"/>, as does a
        /// <c>success</c> whose <c>humanConfidence</c> or
        /// <c>humanConfidenceSource</c> is not one of its values, so the
        /// Value is never read from an answer this client cannot read.
        /// </summary>
        /// <param name="statusCode">The HTTP status.</param>
        /// <param name="body">The response body.</param>
        /// <returns>The typed result.</returns>
        public static HumanConfidenceRedeemResult FromResponse(
            int statusCode,
            string body)
        {
            body ??= string.Empty;
            if (statusCode == UnconfirmedStatusCode)
            {
                return NotRedeemed(
                    RedemptionOutcome.Unconfirmed, null, null, null,
                    statusCode, body);
            }
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(body);
            }
            catch (JsonException)
            {
                return NotRedeemed(
                    RedemptionOutcome.Unreadable, null, null, null,
                    statusCode, body);
            }
            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return NotRedeemed(
                        RedemptionOutcome.Unreadable, null, null, null,
                        statusCode, body);
                }
                var statusValue = ReadString(root, "status");
                var verifiedAt = ReadVerifiedAt(root);
                var seconds = ReadSeconds(root);
                var outcome = RedeemResult.ParseStatus(statusValue);
                if (outcome != RedemptionOutcome.Success)
                {
                    return NotRedeemed(
                        outcome, statusValue, verifiedAt, seconds,
                        statusCode, body);
                }
                var value = ReadString(root, "humanConfidence");
                var source = ReadString(root, "humanConfidenceSource");
                if (value is null || source is null ||
                    Array.IndexOf(Values, value) < 0 ||
                    Array.IndexOf(Sources, source) < 0)
                {
                    return NotRedeemed(
                        RedemptionOutcome.Unreadable, statusValue, verifiedAt,
                        seconds, statusCode, body);
                }
                return new HumanConfidenceRedeemResult(
                    outcome, statusValue, value, source, verifiedAt, seconds,
                    statusCode, body);
            }
        }

        private static HumanConfidenceRedeemResult NotRedeemed(
            RedemptionOutcome outcome,
            string? statusValue,
            DateTime? verifiedAt,
            int? secondsSinceVerified,
            int statusCode,
            string body)
            => new HumanConfidenceRedeemResult(
                outcome, statusValue, NotRedeemedValue, null, verifiedAt,
                secondsSinceVerified, statusCode, body);

        private static string? ReadString(JsonElement element, string name)
            => element.TryGetProperty(name, out var value)
                && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

        private static DateTime? ReadVerifiedAt(JsonElement root)
        {
            var text = ReadString(root, "verifiedAt");
            return text is not null && DateTime.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out var parsed)
                ? parsed
                : null;
        }

        private static int? ReadSeconds(JsonElement root)
            => root.TryGetProperty("secondsSinceVerified", out var value)
                && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt32(out var seconds)
                ? seconds
                : null;
    }
}
