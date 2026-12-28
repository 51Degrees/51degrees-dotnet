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

using System.Text.Json;

namespace FiftyOne.Did.Client
{
    /// <summary>
    /// The typed answer from the cloud's verify endpoint, built by
    /// <see cref="DidClient.VerifyDetailedAsync(string, System.Threading.CancellationToken)"/>
    /// from the JSON body. <see cref="Raw"/> keeps the body as received and
    /// <see cref="StatusCode"/> the HTTP status, so nothing the cloud said
    /// is lost in the mapping.
    /// </summary>
    public sealed class DidVerification
    {
        /// <summary>
        /// Creates a verification from its parts. Callers normally get one
        /// from <see cref="DidClient"/> rather than building one.
        /// </summary>
        /// <param name="valid">Whether the signature is valid.</param>
        /// <param name="humanConfidence">The Human Confidence Value, or null.</param>
        /// <param name="humanConfidenceRaw">
        /// The raw <c>humanConfidence</c> string, or null.
        /// </param>
        /// <param name="humanConfidenceNullReason">Why there is no Value, or null.</param>
        /// <param name="statusCode">The HTTP status.</param>
        /// <param name="raw">The response body.</param>
        public DidVerification(
            bool valid,
            HumanConfidenceValue? humanConfidence,
            string? humanConfidenceRaw,
            string? humanConfidenceNullReason,
            int statusCode,
            string raw)
        {
            Valid = valid;
            HumanConfidence = humanConfidence;
            HumanConfidenceRaw = humanConfidenceRaw;
            HumanConfidenceNullReason = humanConfidenceNullReason;
            StatusCode = statusCode;
            Raw = raw ?? string.Empty;
        }

        /// <summary>
        /// Whether the cloud found the identifier well formed and its
        /// signature valid.
        /// </summary>
        public bool Valid { get; }

        /// <summary>
        /// The Human Confidence Value the 51Did carries, present when the
        /// signature is valid and the call presented a License Key valid
        /// for Human Confidence. Null when the cloud sent no
        /// <c>humanConfidence</c>, which a cloud release that predates the
        /// field never does, and null when the answer holds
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
        /// Why there is no Human Confidence Value for a valid signature.
        /// This is the cloud's reason, such as a call made without a License
        /// Key valid for Human Confidence. Where the answer carries neither
        /// the Value nor a reason, as from a cloud release that predates the
        /// Value, it says that the cloud returned no Value. Null where there
        /// is a Value, and for an invalid signature where the cloud sent no
        /// reason.
        /// </summary>
        public string? HumanConfidenceNullReason { get; }

        /// <summary>
        /// The HTTP status the cloud answered with, 200 for a valid
        /// signature and 400 for an invalid one.
        /// </summary>
        public int StatusCode { get; }

        /// <summary>
        /// The response body as received, except that a client hides its
        /// License Key in it.
        /// </summary>
        public string Raw { get; }
    }

    /// <summary>
    /// Reads the Human Confidence fields that the 51Did verify and redeem
    /// answers share.
    /// </summary>
    internal static class HumanConfidenceFields
    {
        /// <summary>The field holding the Value.</summary>
        internal const string Value = "humanConfidence";

        /// <summary>The field holding the reason there is no Value.</summary>
        internal const string NullReason = "humanConfidenceNullReason";

        /// <summary>
        /// The reason given where an answer that should carry the Value or
        /// a reason carries neither, as from a cloud release that predates
        /// the Value. The 51Did specification gives this wording, so every
        /// 51Did client gives the same message.
        /// </summary>
        internal const string NotReturned =
            "No value: the remote server returned no Human Confidence " +
            "Value. Check that the cloud endpoint supports Human Confidence.";

        /// <summary>
        /// Maps a <c>humanConfidence</c> string to its Value, in any case.
        /// Null is null. Any other word not recognised is
        /// <see cref="HumanConfidenceValue.Absent"/>, so an unexpected word
        /// never reads as a Value or as an answer without the field.
        /// </summary>
        internal static HumanConfidenceValue? Parse(string? value)
        {
            if (value is null)
            {
                return null;
            }
            switch (value.ToLowerInvariant())
            {
                case "high": return HumanConfidenceValue.High;
                case "medium": return HumanConfidenceValue.Medium;
                case "low": return HumanConfidenceValue.Low;
                default: return HumanConfidenceValue.Absent;
            }
        }

        /// <summary>
        /// The Value in an answer. Null when the answer has no
        /// <c>humanConfidence</c>, it is JSON null, or the answer holds a
        /// <c>humanConfidenceNullReason</c>, which the specification says
        /// gives no Value. A field that is there but is not a word this
        /// client knows, including one that is not a string, is
        /// <see cref="HumanConfidenceValue.Absent"/>.
        /// </summary>
        internal static HumanConfidenceValue? ReadValue(JsonElement root)
        {
            if (ReadString(root, NullReason) is not null
                || root.TryGetProperty(Value, out var element) == false
                || element.ValueKind == JsonValueKind.Null)
            {
                return null;
            }
            return element.ValueKind == JsonValueKind.String
                ? Parse(element.GetString())
                : HumanConfidenceValue.Absent;
        }

        /// <summary>
        /// The <c>humanConfidence</c> string as sent, or null where the
        /// answer has none or it is not a string.
        /// </summary>
        internal static string? ReadRaw(JsonElement root)
            => ReadString(root, Value);

        /// <summary>
        /// The reason in an answer. Where <paramref name="expected"/> is
        /// true, being a valid signature or a redeemed sealed result, and
        /// the answer has neither a Value nor a reason, it is
        /// <see cref="NotReturned"/>. Otherwise null where the answer has
        /// no reason.
        /// </summary>
        internal static string? ReadNullReason(JsonElement root, bool expected)
        {
            var reason = ReadString(root, NullReason);
            return reason is null && expected && ReadValue(root) is null
                ? NotReturned
                : reason;
        }

        private static string? ReadString(JsonElement element, string name)
            => element.TryGetProperty(name, out var value)
                && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
    }
}
