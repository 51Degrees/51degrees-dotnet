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
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Did.Client
{
    /// <summary>
    /// The transport and the error handling the clients in this package,
    /// <see cref="DidClient"/> and <see cref="HumanConfidenceClient"/>,
    /// share for their calls to the cloud. An error message holds no
    /// License Key, sealed result or transaction: each value the call
    /// knows is hidden whole, in every form the cloud may repeat it in,
    /// before the text is cut short.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#what-a-package-never-exposes">Specification</see>
    /// </summary>
    internal static class CloudCall
    {
        /// <summary>
        /// The text that takes the place of a hidden value.
        /// </summary>
        internal const string HiddenText = "[hidden]";

        /// <summary>
        /// The characters other than letters and digits that a JSON writer
        /// may leave as they are. Every other character is also written as
        /// a <c>\u</c> escape by some writer.
        /// </summary>
        private const string JsonPlain = " !#$%()*,-./:;=?@[]^_{|}~";

        private static readonly JsonSerializerOptions RelaxedJson =
            new JsonSerializerOptions
            {
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            };

        /// <summary>
        /// The text with each value given replaced whole by
        /// <see cref="HiddenText"/>, as it is and in each form the cloud
        /// may repeat it in (URL encoded, percent encoded with either case
        /// of escape, and JSON escaped) and in any letter case. Each is looked
        /// for in the text as it came, and matches that overlap or touch
        /// are replaced as one, so hiding one value cannot leave part of
        /// another.
        /// </summary>
        /// <param name="text">The text, or null.</param>
        /// <param name="values">The values to hide. Empty ones are skipped.</param>
        /// <returns>The text with the values hidden.</returns>
        internal static string Hide(string? text, IEnumerable<string?> values)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }
            var forms = values
                .Where(v => string.IsNullOrEmpty(v) == false)
                .SelectMany(v => FormsOf(v!))
                .Where(f => f.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase);
            var matches = forms
                .SelectMany(f => Matches(text, f))
                .OrderBy(m => m.Start);
            var result = new StringBuilder(text.Length);
            var end = -1;
            foreach (var match in matches)
            {
                if (match.Start > end)
                {
                    var from = Math.Max(end, 0);
                    result.Append(text, from, match.Start - from)
                        .Append(HiddenText);
                }
                end = Math.Max(end, match.End);
            }
            return end < 0
                ? text
                : result.Append(text, end, text.Length - end).ToString();
        }

        /// <summary>
        /// The values to hide for a License Key setting, being the whole
        /// setting and, where it has several keys joined with a comma or a
        /// vertical bar, each key.
        /// </summary>
        /// <param name="setting">The setting, or null.</param>
        /// <returns>The values, none of them empty.</returns>
        internal static IReadOnlyList<string> LicenseKeys(string? setting) =>
            new[] { setting ?? string.Empty }
                .Concat((setting ?? string.Empty).Split(',', '|')
                    .Select(k => k.Trim()))
                .Where(k => k.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .ToList();

        /// <summary>
        /// Where the value is in the text, in any letter case, the matches
        /// that overlap included. A sealed result comes from the browser and
        /// can be any length, so no expression is made from a value, and the
        /// text is never gone back over after a part match, so no value can
        /// make this slow (the Knuth-Morris-Pratt search).
        /// </summary>
        private static IEnumerable<(int Start, int End)> Matches(
            string text, string value)
        {
            if (value.Length == 0 || value.Length > text.Length)
            {
                yield break;
            }
            // For each part match, the longest shorter one that ends at the
            // same place.
            var shorter = new int[value.Length];
            for (int i = 1, part = 0; i < value.Length; i++)
            {
                part = Next(value, shorter, part, value[i]);
                shorter[i] = part;
            }
            for (int i = 0, part = 0; i < text.Length; i++)
            {
                part = Next(value, shorter, part, text[i]);
                if (part == value.Length)
                {
                    yield return (i + 1 - part, i + 1);
                    part = shorter[part - 1];
                }
            }
        }

        /// <summary>
        /// How much of the value matches once the next character is read.
        /// </summary>
        private static int Next(string value, int[] shorter, int part, char next)
        {
            while (part > 0 && Same(value[part], next) == false)
            {
                part = shorter[part - 1];
            }
            return Same(value[part], next) ? part + 1 : part;
        }

        private static bool Same(char a, char b) =>
            a == b || char.ToUpperInvariant(a) == char.ToUpperInvariant(b);

        /// <summary>
        /// Text from an answer for an error message: the values hidden
        /// first, and then cut short where it is long, so the cut never
        /// leaves part of a value behind.
        /// </summary>
        /// <param name="text">The text, or null.</param>
        /// <param name="values">The values to hide.</param>
        /// <returns>The text for the message.</returns>
        internal static string ForMessage(string? text, IEnumerable<string?> values)
            => DidClient.Truncate(Hide(text, values));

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
        /// <param name="values">The values to hide.</param>
        /// <returns>The error to throw.</returns>
        internal static HttpRequestException Unexpected(
            string endpoint,
            HttpStatusCode status,
            string body,
            IEnumerable<string?> values)
            => new HttpRequestException(
                $"The {endpoint} endpoint answered {(int)status} "
                + $"({status}): {ForMessage(body, values)}",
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
        /// <param name="cancellationToken">Cancels the call.</param>
        /// <returns>The status code and the body.</returns>
        /// <exception cref="HttpRequestException">
        /// Thrown when the answer is a redirect.
        /// </exception>
        internal static async Task<(HttpStatusCode Status, string Body)> SendAsync(
            HttpClient http,
            HttpRequestMessage request,
            string endpoint,
            string endpointBase,
            CancellationToken cancellationToken)
        {
            using (request)
            using (var response = await http
                .SendAsync(request, cancellationToken).ConfigureAwait(false))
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
                var body = await response.Content
                    .ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                return (response.StatusCode, body);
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
        /// <param name="values">The values to hide.</param>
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
            IEnumerable<string?> values)
        {
            switch (status)
            {
                case HttpStatusCode.OK:
                case HttpStatusCode.ServiceUnavailable:
                    return;
                case HttpStatusCode.BadRequest:
                    throw new ArgumentException(
                        ForMessage(DidClient.ReadErrors(body) ?? body, values),
                        paramName);
                case HttpStatusCode.NotFound:
                    throw new NotSupportedException(notOffered);
                default:
                    throw Unexpected(endpoint, status, body, values);
            }
        }

        /// <summary>
        /// The forms a value may take in an answer.
        /// </summary>
        private static IEnumerable<string> FormsOf(string value)
        {
            yield return value;
            foreach (var url in new[]
            {
                Uri.EscapeDataString(value),
                WebUtility.UrlEncode(value),
            })
            {
                yield return url;
                yield return LowerCaseEscapes(url);
            }
            foreach (var json in new[]
            {
                Unquote(JsonSerializer.Serialize(value)),
                Unquote(JsonSerializer.Serialize(value, RelaxedJson)),
                JsonEscaped(value, true),
                JsonEscaped(value, false),
            })
            {
                yield return json;
                yield return json.Replace("/", "\\/", StringComparison.Ordinal);
                yield return LowerCaseJsonEscapes(json);
            }
        }

        private static string Unquote(string quoted)
            => quoted.Length >= 2 ? quoted.Substring(1, quoted.Length - 2) : quoted;

        /// <summary>
        /// URL encoded text with each <c>%</c> escape in lower case.
        /// </summary>
        private static string LowerCaseEscapes(string encoded)
        {
            var result = new StringBuilder(encoded.Length);
            for (var i = 0; i < encoded.Length; i++)
            {
                result.Append(encoded[i]);
                if (encoded[i] == '%' && i + 2 < encoded.Length)
                {
                    result.Append(char.ToLowerInvariant(encoded[i + 1]));
                    result.Append(char.ToLowerInvariant(encoded[i + 2]));
                    i += 2;
                }
            }
            return result.ToString();
        }

        /// <summary>
        /// JSON text with each <c>\u</c> escape in lower case.
        /// </summary>
        private static string LowerCaseJsonEscapes(string json)
        {
            var result = new StringBuilder(json.Length);
            for (var i = 0; i < json.Length; i++)
            {
                result.Append(json[i]);
                if (json[i] == '\\' && i + 1 < json.Length)
                {
                    result.Append(json[i + 1]);
                    if (json[i + 1] == 'u' && i + 5 < json.Length)
                    {
                        result.Append(json.Substring(i + 2, 4)
                            .ToLowerInvariant());
                        i += 4;
                    }
                    i += 1;
                }
            }
            return result.ToString();
        }

        /// <summary>
        /// The value with every character other than a letter, a digit or
        /// one of <see cref="JsonPlain"/> written as a <c>\u</c> escape.
        /// </summary>
        private static string JsonEscaped(string value, bool upperCase)
        {
            var result = new StringBuilder(value.Length);
            foreach (var c in value)
            {
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                    (c >= '0' && c <= '9') || JsonPlain.IndexOf(c) >= 0)
                {
                    result.Append(c);
                }
                else
                {
                    result.Append("\\u").Append(((int)c).ToString(
                        upperCase ? "X4" : "x4",
                        CultureInfo.InvariantCulture));
                }
            }
            return result.ToString();
        }
    }
}
