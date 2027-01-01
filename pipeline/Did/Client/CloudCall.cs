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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Did.Client
{
    /// <summary>
    /// The transport and the error handling the clients in this package,
    /// <see cref="DidClient"/> and <see cref="HumanConfidenceClient"/>,
    /// share for their calls to the cloud. The License Key, the sealed
    /// result, and the transaction are hidden in the message of an error the
    /// clients make: each value the call knows is hidden whole,
    /// as written or escaped, before the text is cut short. They are
    /// also hidden in the message of an exception from the caller's own
    /// transport, which stays the same object. Nothing else on it is changed.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#what-a-package-never-exposes">Specification</see>
    /// </summary>
    internal static class CloudCall
    {
        /// <summary>
        /// The text that takes the place of a hidden value.
        /// </summary>
        internal const string HiddenText = "[hidden]";

        /// <summary>
        /// The text with each value given replaced whole by
        /// <see cref="HiddenText"/>, whichever of its characters are URL
        /// encoded, percent encoded, or JSON escaped, and in any letter case,
        /// as <see cref="TextReading"/> finds it. Each is looked for in the
        /// text as it came. The License Keys' places are found first, and a
        /// match of another value that overlaps one is left out.
        /// </summary>
        /// <param name="text">The text, or null.</param>
        /// <param name="keys">The License Keys to hide.</param>
        /// <param name="others">The other values to hide, or null.</param>
        /// <returns>The text with the values hidden.</returns>
        internal static string Hide(
            string? text,
            IReadOnlyList<string> keys,
            IReadOnlyList<string?>? others = null)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }
            return TextReading.Replace(text, keys, others, HiddenText);
        }

        /// <summary>
        /// The answer to a call that worked, with each License Key replaced
        /// by <see cref="HiddenText"/> in every string in it, member names
        /// included, and a number that is a key replaced by
        /// <see cref="HiddenText"/> as a string. An answer without a key is
        /// returned as it came.
        /// </summary>
        /// <param name="json">The body of the answer.</param>
        /// <param name="keys">The License Keys to hide.</param>
        /// <param name="inReasons">
        /// The other values the call sent, hidden only in a null reason, or
        /// null.
        /// </param>
        /// <returns>The body with the values hidden.</returns>
        internal static string HideInJson(
            string? json,
            IReadOnlyList<string> keys,
            IReadOnlyList<string?>? inReasons = null) =>
            string.IsNullOrEmpty(json)
                ? string.Empty
                : TextReading.ReplaceInJson(json, keys, HiddenText, inReasons);

        /// <summary>
        /// Hides each value in text that can hold <see cref="HiddenText"/> in
        /// place of a value already, which is not searched again.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="keys">The License Keys to hide.</param>
        /// <param name="others">The other values to hide, or null.</param>
        /// <returns>The text with the values replaced.</returns>
        internal static string HideAgain(
            string text,
            IReadOnlyList<string> keys,
            IReadOnlyList<string?>? others) =>
            TextReading.Replace(
                text, keys.Concat(new[] { HiddenText }).ToList(), others, HiddenText);

        /// <summary>
        /// Hides each value in the message of an exception that did not come
        /// from this package, in place, so the caller gets the same object.
        /// Nothing else on it is read or changed. An exception whose message
        /// cannot be set is left as it is.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <param name="keys">The License Keys to hide.</param>
        /// <param name="others">The other values to hide, or null.</param>
        internal static void HideIn(
            Exception exception,
            IReadOnlyList<string> keys,
            IReadOnlyList<string?>? others)
        {
#pragma warning disable CA1031 // The caller's exception is the one to see.
            try
            {
                if (MessageField?.GetValue(exception) is string message)
                {
                    // One exception can come from many calls.
                    var hidden = HideAgain(message, keys, others);
                    if (hidden != message)
                    {
                        MessageField.SetValue(exception, hidden);
                    }
                }
            }
            catch (Exception)
            {
                // The message stays as it is.
            }
#pragma warning restore CA1031
        }

        /// <summary>
        /// The message an exception was made with, which
        /// <see cref="Exception.Message"/> has no way to set.
        /// </summary>
        private static readonly FieldInfo? MessageField =
            typeof(Exception).GetField(
                "_message", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>
        /// The values to hide for a License Key setting, being the whole
        /// setting and, where it has several keys joined with a comma, a
        /// vertical bar, or a semicolon, each key.
        /// </summary>
        /// <param name="setting">The setting, or null.</param>
        /// <returns>The values, none of them empty.</returns>
        internal static IReadOnlyList<string> LicenseKeys(string? setting) =>
            new[] { setting ?? string.Empty }
                .Concat((setting ?? string.Empty).Split(',', '|', ';')
                    .Select(k => k.Trim()))
                .Where(k => k.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .ToList();

        /// <summary>
        /// Text from an answer for an error message: the values hidden
        /// first, and then cut short where it is long, so the cut never
        /// leaves part of a value behind.
        /// </summary>
        /// <param name="text">The text, or null.</param>
        /// <param name="keys">The License Keys to hide.</param>
        /// <param name="others">The other values to hide, or null.</param>
        /// <returns>The text for the message.</returns>
        internal static string ForMessage(
            string? text,
            IReadOnlyList<string> keys,
            IReadOnlyList<string?>? others = null)
            => DidClient.Truncate(Hide(text, keys, others));

        /// <summary>
        /// The error for an answer with a status the call does not expect,
        /// naming the endpoint and the status and holding the body with
        /// the values hidden.
        /// </summary>
        /// <param name="endpoint">
        /// The endpoint's name for the message, such as <c>51Did redeem</c>
        /// or <c>hc/redeem</c>.
        /// </param>
        /// <param name="status">The status code.</param>
        /// <param name="body">The body of the answer.</param>
        /// <param name="keys">The License Keys to hide.</param>
        /// <param name="others">The other values to hide, or null.</param>
        /// <returns>The error to throw.</returns>
        internal static HttpRequestException Unexpected(
            string endpoint,
            HttpStatusCode status,
            string body,
            IReadOnlyList<string> keys,
            IReadOnlyList<string?>? others = null)
            => new HttpRequestException(
                $"The {endpoint} endpoint answered {(int)status} "
                + $"({status}): {ForMessage(body, keys, others)}",
                null,
                status);

        /// <summary>
        /// A request to the endpoint under the API base, carrying the
        /// package's <c>User-Agent</c>.
        /// </summary>
        /// <param name="endpointBase">The API base, ending in one slash.</param>
        /// <param name="method">The HTTP method.</param>
        /// <param name="path">The path under the API base.</param>
        /// <returns>The request.</returns>
        internal static HttpRequestMessage NewRequest(
            string endpointBase,
            HttpMethod method,
            string path)
        {
            var request = new HttpRequestMessage(
                method, new Uri(endpointBase + path));
            request.Headers.TryAddWithoutValidation(
                "User-Agent", DidClient.UserAgent);
            return request;
        }

        /// <summary>
        /// A transport whose handler does not follow a redirect, for a
        /// client given none.
        /// </summary>
        internal static HttpClient CreateHttpClient() =>
            new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false,
            });

        /// <summary>
        /// Sends the request, which is disposed of, and reads the answer.
        /// A call never follows a redirect: an answer from 300 to 399 is an
        /// error that names the endpoint and the status code and holds
        /// nothing else from the answer. A transport given by the caller
        /// whose handler follows redirects itself has followed one before
        /// this sees the answer, which is why a client made without one
        /// uses <see cref="CreateHttpClient"/>.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/did-specification/package-surface.md#calls-to-the-remote-server">Specification</see>
        /// </summary>
        /// <param name="http">The transport.</param>
        /// <param name="request">The request.</param>
        /// <param name="endpoint">
        /// The endpoint's name for an error, such as <c>hc/redeem</c>.
        /// </param>
        /// <param name="endpointBase">
        /// The API base the request was made under, for an error.
        /// </param>
        /// <param name="keys">The License Keys to hide.</param>
        /// <param name="others">The other values to hide, or null.</param>
        /// <param name="cancellationToken">Cancels the call.</param>
        /// <returns>The status code and the body as it came.</returns>
        /// <exception cref="HttpRequestException">
        /// Thrown when the answer is a redirect.
        /// </exception>
        internal static async Task<(HttpStatusCode Status, string Body)> SendAsync(
            HttpClient http,
            HttpRequestMessage request,
            string endpoint,
            string endpointBase,
            IReadOnlyList<string> keys,
            IReadOnlyList<string?>? others,
            CancellationToken cancellationToken)
        {
            using (request)
            using (var response = await SendAsync(
                http, request, keys, others, cancellationToken)
                .ConfigureAwait(false))
            {
                var status = (int)response.StatusCode;
                if (status >= 300 && status <= 399)
                {
                    throw new HttpRequestException(
                        $"The {endpoint} endpoint at {endpointBase} answered "
                        + $"{status} ({response.StatusCode}), a redirect, "
                        + "which is not followed.",
                        null,
                        response.StatusCode);
                }
                var body = await ReadAsync(
                    response, keys, others, cancellationToken).ConfigureAwait(false);
                return (response.StatusCode, body);
            }
        }

        /// <summary>
        /// Sends the request through a transport the caller may have given,
        /// with the values hidden in the message of an exception from it.
        /// </summary>
        internal static async Task<HttpResponseMessage> SendAsync(
            HttpClient http,
            HttpRequestMessage request,
            IReadOnlyList<string> keys,
            IReadOnlyList<string?>? others,
            CancellationToken cancellationToken)
        {
            try
            {
                return await http.SendAsync(request, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                HideIn(exception, keys, others);
                throw;
            }
        }

        /// <summary>
        /// Reads the body of an answer, with the values hidden in the message
        /// of an exception from the transport.
        /// </summary>
        internal static async Task<string> ReadAsync(
            HttpResponseMessage response,
            IReadOnlyList<string> keys,
            IReadOnlyList<string?>? others,
            CancellationToken cancellationToken)
        {
            try
            {
                return await response.Content.ReadAsStringAsync(
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                HideIn(exception, keys, others);
                throw;
            }
        }

        /// <summary>
        /// Checks the answer to a redeem call, which both redeem endpoints
        /// give in the same way. An answer of 200 or 503 is read by the
        /// caller. Any other status raises an error and reports no
        /// outcome: a 400 says an input was refused, with the cloud's
        /// <c>errors</c> or else the body, a 404 says the host does not
        /// offer the endpoint, and any other status names the status and
        /// holds the body. The values given are hidden in each.
        /// </summary>
        /// <param name="status">The status code.</param>
        /// <param name="body">The body of the answer.</param>
        /// <param name="endpoint">The endpoint's name for a message.</param>
        /// <param name="notOffered">The message for a 404.</param>
        /// <param name="paramName">The argument a 400 names.</param>
        /// <param name="keys">The License Keys to hide.</param>
        /// <param name="others">The other values to hide, or null.</param>
        /// <exception cref="ArgumentException">On a 400.</exception>
        /// <exception cref="NotSupportedException">On a 404.</exception>
        /// <exception cref="HttpRequestException">
        /// On any other status but 200 and 503.
        /// </exception>
        internal static void CheckRedeemAnswer(
            HttpStatusCode status,
            string body,
            string endpoint,
            string notOffered,
            string paramName,
            IReadOnlyList<string> keys,
            IReadOnlyList<string?> others)
        {
            switch (status)
            {
                case HttpStatusCode.OK:
                case HttpStatusCode.ServiceUnavailable:
                    return;
                case HttpStatusCode.BadRequest:
                    throw new ArgumentException(
                        ForMessage(
                            DidClient.ReadErrors(body) ?? body, keys, others),
                        paramName);
                case HttpStatusCode.NotFound:
                    throw new NotSupportedException(notOffered);
                default:
                    throw Unexpected(endpoint, status, body, keys, others);
            }
        }
    }
}
