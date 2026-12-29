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
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Did.Client
{
    /// <summary>
    /// Redeems a sealed Human Confidence result outside a Pipeline, as
    /// <see cref="DidClient"/> redeems a sealed 51Did creator context
    /// result. A server whose page sent it a sealed result, with the
    /// transaction it gave that page, redeems it here with one request to
    /// the cloud's <c>hc/redeem</c> endpoint, and reads HumanConfidence,
    /// HumanConfidenceSource and the <see cref="RedemptionOutcome"/>.
    /// <para>
    /// A server whose Pipeline holds a Cloud Request Engine does not need
    /// this client: the Cloud Request Engine redeems the sealed result and
    /// gives the two Properties.
    /// </para>
    /// <para>
    /// Every input travels in a POST form body, and none in the URL. The
    /// client shares <see cref="DidClient"/>'s transport, error handling
    /// and <see cref="RedemptionOutcome"/>, so the License Key, the sealed
    /// result, and the transaction are hidden in the message of every error
    /// the client makes, as <see cref="DidClient"/> hides its own values. No
    /// call follows a redirect.
    /// </para>
    /// <para>
    /// The client is safe to share across threads, so create one for the
    /// process and reuse it.
    /// </para>
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#the-human-confidence-class-library">Specification</see>
    /// </summary>
    public sealed class HumanConfidenceClient : IDisposable
    {
        /// <summary>
        /// The endpoint's name, under the API base.
        /// </summary>
        private const string RedeemPath = "hc/redeem";

        private readonly HttpClient _http;
        private readonly bool _ownsHttp;
        private readonly string _licenseKey;
        private bool _disposed;

        /// <summary>
        /// Creates a client.
        /// </summary>
        /// <param name="licenseKey">
        /// The License Key of the account the sealed result was made for,
        /// server side only, and sent only in the redeem form body.
        /// </param>
        /// <param name="endpoint">
        /// The API base including <c>/api/v4/</c>. When null the
        /// <see cref="DidClient.CloudEndpointEnvironmentVariable"/> is read.
        /// When that is unset or empty <see cref="DidClient.DefaultEndpoint"/>
        /// is used. A value with or without a trailing slash is accepted,
        /// and is normalized to end in exactly one.
        /// </param>
        /// <param name="httpClient">
        /// The transport to use, so a test can inject one. When null the
        /// client creates and owns one whose handler does not follow a
        /// redirect. A transport given here should not follow redirects
        /// either: one that does has followed a redirect before this client
        /// sees the answer.
        /// An exception it throws is given back as the same object, with the
        /// License Key, the sealed result, and the transaction hidden in its
        /// message where that can be set. Nothing else on it is changed.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="licenseKey"/> is empty or the
        /// endpoint is not an absolute URL.
        /// </exception>
        public HumanConfidenceClient(
            string licenseKey,
            string? endpoint = null,
            HttpClient? httpClient = null)
        {
            if (string.IsNullOrWhiteSpace(licenseKey))
            {
                throw new ArgumentException(
                    "A License Key is required.", nameof(licenseKey));
            }
            _licenseKey = licenseKey;
            Endpoint = DidClient.NormaliseEndpoint(
                endpoint ?? DidClient.EndpointFromEnvironment());
            _http = httpClient ?? CloudCall.CreateHttpClient();
            _ownsHttp = httpClient is null;
        }

        /// <summary>
        /// The API base every request is built on, ending in one slash.
        /// </summary>
        public string Endpoint { get; }

        /// <summary>
        /// Redeems a sealed Human Confidence result with one request, which
        /// is never repeated, because a sealed result redeems once.
        /// </summary>
        /// <param name="sealedResult">
        /// The sealed result the page sent, exactly as it was received.
        /// </param>
        /// <param name="transaction">
        /// The transaction the server gave the page, or null where it gave
        /// none. It is sent exactly as given, and an empty value where it
        /// is null.
        /// </param>
        /// <param name="cancellationToken">Cancels the call.</param>
        /// <returns>
        /// The typed answer. <see cref="HumanConfidenceRedeemResult.Redemption"/>
        /// says what happened. Where it is
        /// <see cref="RedemptionOutcome.Success"/>,
        /// <see cref="HumanConfidenceRedeemResult.HumanConfidence"/> is the
        /// Value and <see cref="HumanConfidenceRedeemResult.HumanConfidenceSource"/>
        /// its source. Otherwise HumanConfidence is <c>Medium</c> and the
        /// source is null.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="sealedResult"/> is empty or only
        /// white space, before any call is made, or with the cloud's
        /// message when the cloud answered 400.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// Thrown when the host answered 404, meaning it does not offer
        /// <c>hc/redeem</c>.
        /// </exception>
        /// <exception cref="HttpRequestException">
        /// Thrown when the cloud cannot be reached, answers with a
        /// redirect, or answers with any other unexpected status.
        /// </exception>
        public async Task<HumanConfidenceRedeemResult> RedeemSealedResultAsync(
            string sealedResult,
            string? transaction = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sealedResult))
            {
                throw new ArgumentException(
                    "A sealed result is required.", nameof(sealedResult));
            }
            var form = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("sealedResult", sealedResult),
                new KeyValuePair<string, string>(
                    "transaction", transaction ?? string.Empty),
                new KeyValuePair<string, string>("license", _licenseKey),
            };
            var request = CloudCall.NewRequest(
                Endpoint, HttpMethod.Post, RedeemPath);
            request.Content = new FormUrlEncodedContent(form);
            var keys = CloudCall.LicenseKeys(_licenseKey);
            var others = new[] { sealedResult, transaction };
            var (status, body) = await CloudCall.SendAsync(
                _http, request, RedeemPath, Endpoint, keys, others,
                cancellationToken).ConfigureAwait(false);
            CloudCall.CheckRedeemAnswer(
                status,
                body,
                RedeemPath,
                $"The service at {Endpoint} does not offer {RedeemPath}.",
                nameof(sealedResult),
                keys,
                others);
            return HumanConfidenceRedeemResult.FromResponse(
                (int)status, CloudCall.HideInJson(body, keys, others));
        }

        /// <summary>
        /// Releases the transport when this client created it.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            if (_ownsHttp)
            {
                _http.Dispose();
            }
        }
    }
}
