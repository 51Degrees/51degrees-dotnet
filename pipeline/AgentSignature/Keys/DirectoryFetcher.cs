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

using FiftyOne.Pipeline.AgentSignature.Parsing;
using FiftyOne.Pipeline.AgentSignature.Verification;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Keys
{
    /// <summary>
    /// Fetches an agent's key directory, agent card or card registry over
    /// HTTPS.
    /// </summary>
    internal sealed class DirectoryFetcher
    {
        private HttpClient _httpClient;
        private readonly string _userAgent;
        private readonly int _maxResponseBytes;

        private const string RefusedReason = "the address may not be fetched";

        private readonly WarnedItems _directoriesWarned;
        private readonly WarnedItems _cardsWarned;
        private readonly WarnedItems _registryCardsWarned;

        /// <summary>
        /// The clock that how long an entry is kept, and the limit on
        /// warnings, are measured on. It counts
        /// <see cref="Stopwatch.Frequency"/> to the second, and setting the
        /// system time does not move it.
        /// </summary>
        internal Func<long> Timestamp { get; }

        /// <summary>
        /// What writes the lines.
        /// </summary>
        internal GuardedLogger Lines { get; private set; }

        /// <summary>
        /// This fetcher, with its limits on warnings, writing its lines
        /// through another logger.
        /// </summary>
        /// <param name="lines">What is to write the lines.</param>
        /// <returns>The fetcher.</returns>
        internal DirectoryFetcher With(GuardedLogger lines)
        {
            var fetcher = (DirectoryFetcher)MemberwiseClone();
            fetcher.Lines = lines;
            return fetcher;
        }

        /// <summary>
        /// This fetcher, with its limits on warnings, making its requests
        /// with another client.
        /// </summary>
        /// <param name="client">The client.</param>
        /// <returns>The fetcher.</returns>
        internal DirectoryFetcher With(HttpClient client)
        {
            var fetcher = (DirectoryFetcher)MemberwiseClone();
            fetcher._httpClient = client;
            return fetcher;
        }

        /// <summary>
        /// Construct a fetcher.
        /// </summary>
        /// <param name="httpClient">
        /// The client to make requests with.
        /// </param>
        /// <param name="logger">The logger.</param>
        /// <param name="maxResponseBytes">
        /// The number of bytes read from a response before it is abandoned.
        /// </param>
        /// <param name="timestamp">
        /// The clock for <see cref="Timestamp"/>, which the tests replace,
        /// or null for <see cref="Stopwatch.GetTimestamp"/>.
        /// </param>
        public DirectoryFetcher(
            HttpClient httpClient,
            ILogger logger,
            int maxResponseBytes,
            Func<long> timestamp = null)
        {
            _httpClient = httpClient;
            Lines = GuardedLogger.For(logger ?? NullLogger.Instance);
            Timestamp = timestamp ?? Stopwatch.GetTimestamp;
            _directoriesWarned = new WarnedItems(Timestamp);
            _cardsWarned = new WarnedItems(Timestamp);
            _registryCardsWarned = new WarnedItems(Timestamp);
            _maxResponseBytes = maxResponseBytes;
            var version = typeof(DirectoryFetcher)
                .GetTypeInfo().Assembly.GetName().Version;
            _userAgent = string.Format(
                CultureInfo.InvariantCulture,
                "51Degrees-Pipeline-AgentSignature/{0}",
                version == null ? "0.0.0" : version.ToString());
        }

        /// <summary>
        /// Obtain the keys the given URL leads to.
        /// </summary>
        /// <param name="url">
        /// The key URL that the 'Signature-Agent' member resolved to.
        /// </param>
        /// <param name="type">
        /// The 'Signature-Agent' member type, which decides what the URL
        /// leads to.
        /// </param>
        /// <param name="limit">The time limit of the fetch.</param>
        /// <param name="shown">
        /// What a log entry shows in place of the address, where a request
        /// named it, or null to show the address as it is. An entry about
        /// an address a request named gives the kind of the failure.
        /// </param>
        /// <returns>
        /// The keys, or an entry describing why they could not be obtained.
        /// Every failure this method expects, being a network failure, a
        /// timeout or a document it cannot read, comes back as an entry
        /// rather than as an exception. The caller in
        /// <see cref="DirectoryCache"/> catches anything else, so that
        /// nothing an agent sends can throw into the pipeline.
        /// </returns>
        public async Task<DirectoryEntry> FetchAsync(
            string url,
            string type,
            FetchLimit limit,
            string shown = null)
        {
            if (IsSafeUrl(url) == false)
            {
                return Refused(url, type, RefusedReason, shown);
            }
            if (string.Equals(
                type, Constants.AGENT_TYPE_CIMD,
                StringComparison.Ordinal))
            {
                return await FetchCardAndKeysAsync(url, limit, shown)
                    .ConfigureAwait(false);
            }
            return await FetchDirectoryAsync(url, type, null, limit, shown)
                .ConfigureAwait(false);
        }

        /// <summary>
        /// Whether a fetch failed because no address the name resolved to
        /// may be fetched, so nothing was asked for. A client can wrap the
        /// connection's own exception in others.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <returns>True where no connection was tried.</returns>
        private static bool IsRefusal(Exception exception)
        {
            for (var inner = exception; inner != null; inner = inner.InnerException)
            {
                if (inner is RefusedAddressException)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Why a fetch failed: that the address may not be fetched, or the
        /// exception's own message, cleaned for the log. Every exception is
        /// a failed fetch. Where its message cannot be read, the reason says so.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <returns>The reason.</returns>
        private static string Reason(Exception exception)
        {
            if (IsRefusal(exception))
            {
                return RefusedReason;
            }
            // What a handler that returns no task, or a response with no
            // content, comes to. The exception's own words say nothing of
            // that.
            if (exception is NullReferenceException)
            {
                return "the HTTP client gave no response that could be read";
            }
            return LogText.CleanMessage(
                exception,
                "the HTTP client gave an exception whose message could not " +
                    "be read");
        }

        /// <summary>
        /// The reason a line gives for an exception. Where the line shows
        /// another text for the address it is the element's own words or the
        /// kind of the error, and otherwise the reason itself.
        /// </summary>
        private static string ReasonShown(Exception exception, string shown) =>
            shown == null ? Reason(exception) : KindOf(exception);

        /// <summary>
        /// The address of a registry, or of a card it lists, as a log line
        /// gives it, which is without its query and fragment.
        /// </summary>
        internal static string WithoutQuery(string url)
        {
            var end = url == null ? -1 : url.IndexOfAny(new[] { '?', '#' });
            return end < 0 ? url : url.Substring(0, end);
        }

        /// <summary>
        /// The reason for an exception in the element's own words, or the
        /// kind of the error, which is a socket's error code or the type of
        /// the innermost exception.
        /// </summary>
        internal static string KindOf(Exception exception)
        {
            if (IsRefusal(exception) ||
                exception is NullReferenceException)
            {
                return Reason(exception);
            }
            var cause = exception;
            while (cause.InnerException != null)
            {
                cause = cause.InnerException;
            }
            return "the request failed with " +
                (cause is SocketException socket
                    ? socket.SocketErrorCode.ToString()
                    : cause.GetType().Name);
        }

        /// <summary>
        /// Read a key directory that was carried inline in a 'data:' URI, so
        /// that no request is made at all.
        /// </summary>
        /// <param name="url">
        /// The 'data:' URI, used only in the failure message.
        /// </param>
        /// <param name="content">The bytes the URI carried.</param>
        /// <param name="shown">
        /// Gives what a log entry shows in place of the URI, or null to show
        /// it as it is.
        /// </param>
        /// <returns>The keys, or a failure entry.</returns>
        public DirectoryEntry ReadInline(
            string url, byte[] content, Func<string, string> shown = null)
        {
            string json;
            try
            {
                json = Encoding.UTF8.GetString(content);
            }
            catch (ArgumentException exception)
            {
                return Refused(
                    url,
                    Constants.AGENT_TYPE_DIRECTORY,
                    LogText.CleanQuoted(exception.Message),
                    shown?.Invoke(url));
            }
            if (KeyDirectory.TryParse(json, out var directory) == false)
            {
                // Nothing was fetched, so this takes no warning.
                return Refused(
                    url,
                    Constants.AGENT_TYPE_DIRECTORY,
                    "the directory could not be read",
                    shown?.Invoke(url));
            }
            ReportMillisecondTimes(
                () => shown?.Invoke(url) ?? url, directory);
            return DirectoryEntry.Succeeded(directory, null, Timestamp(), null);
        }

        /// <summary>
        /// Fetch one agent card that a registry names.
        /// </summary>
        /// <param name="url">The card URL.</param>
        /// <param name="limit">The time limit of the fetch.</param>
        /// <returns>The card, or null when it could not be read.</returns>
        public async Task<AgentCard> FetchCardAsync(
            string url,
            FetchLimit limit)
        {
            return await FetchCardAsync(
                url,
                Messages.LogCardFetchFailed,
                _registryCardsWarned,
                limit,
                WithoutQuery(url))
                .ConfigureAwait(false);
        }

        /// <summary>
        /// Fetch one agent card, writing the message given where it could
        /// not be read. The message says what that means for the request,
        /// which depends on whether the card was to lead to the keys, and
        /// so does the set that limits how often it is a warning.
        /// </summary>
        private async Task<AgentCard> FetchCardAsync(
            string url,
            string message,
            WarnedItems warned,
            FetchLimit limit,
            string shown)
        {
            void Fail(string reason, bool refused = false) =>
                LogFetchFailure(
                    message,
                    warned,
                    Constants.AGENT_TYPE_CIMD,
                    url,
                    shown,
                    reason,
                    refused);

            try
            {
                AgentCard card;
                using (var response = await SendAsync(
                    url, Constants.JSON_MEDIA_TYPE, limit, shown)
                    .ConfigureAwait(false))
                {
                    if (response.StatusCode != HttpStatusCode.OK)
                    {
                        Fail(string.Format(
                            CultureInfo.InvariantCulture,
                            "the response status was {0}",
                            (int)response.StatusCode));
                        return null;
                    }
                    // The registry draft says a card is returned directly
                    // with a 200, so a card reached through a redirect is
                    // not the card that was asked for.
                    if (WasRedirected(response, url))
                    {
                        Fail("the request was redirected");
                        return null;
                    }
                    var bytes = await EndAtLimitAsync(
                        () => ReadBodyAsync(response, limit.Token),
                        limit)
                        .ConfigureAwait(false);
                    if (bytes == null)
                    {
                        Fail("the card was too long to read");
                        return null;
                    }
                    var body = Encoding.UTF8.GetString(bytes);
                    if (AgentCard.TryParse(body, url, out card) == false)
                    {
                        Fail("the card could not be read");
                        return null;
                    }
                }
                // Closing the response is part of the fetch.
                EndIfAtLimit(limit.Token);
                return card;
            }
#pragma warning disable CA1031 // Do not catch general exception types
            catch (Exception exception)
#pragma warning restore CA1031
            {
                Fail(ReasonShown(exception, shown), IsRefusal(exception));
                return null;
            }
        }

        /// <summary>
        /// Fetch the text of a registry, being a list of agent card URLs
        /// with one URL per line.
        /// </summary>
        /// <param name="url">The registry URL.</param>
        /// <param name="limit">The time limit of the fetch.</param>
        /// <returns>
        /// The card URLs the registry lists, which is empty when the
        /// registry could not be read.
        /// </returns>
        public async Task<IList<string>> FetchRegistryAsync(
            string url,
            FetchLimit limit)
        {
            try
            {
                if (IsSafeUrl(url) == false)
                {
                    LogRegistryFailure(url, "the address may not be fetched");
                    return new List<string>();
                }
                IList<string> cards;
                using (var response = await SendAsync(
                    url, "text/plain", limit, WithoutQuery(url))
                    .ConfigureAwait(false))
                {
                    if (response.StatusCode != HttpStatusCode.OK)
                    {
                        LogRegistryFailure(
                            url,
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "the response status was {0}",
                                (int)response.StatusCode));
                        return new List<string>();
                    }
                    var bytes = await EndAtLimitAsync(
                        () => ReadBodyAsync(response, limit.Token),
                        limit)
                        .ConfigureAwait(false);
                    if (bytes == null)
                    {
                        LogRegistryFailure(
                            url, "the registry was too long to read");
                        return new List<string>();
                    }
                    cards = ParseRegistry(Encoding.UTF8.GetString(bytes));
                }
                // Closing the response is part of the fetch.
                EndIfAtLimit(limit.Token);
                return cards;
            }
#pragma warning disable CA1031 // Do not catch general exception types
            catch (Exception exception)
#pragma warning restore CA1031
            {
                LogRegistryFailure(url, KindOf(exception));
                return new List<string>();
            }
        }

        /// <summary>
        /// Read the text of a registry into the card URLs it lists. Blank
        /// lines are skipped and everything after a '#' on a line is a
        /// comment. Each URL is checked the same way as an address from a
        /// header, because although the registry's own address is configured
        /// by the operator, the lines are whatever the registry served, so a
        /// registry that has been tampered with must not be able to point
        /// this element at an address inside the network.
        /// </summary>
        /// <param name="text">The registry text.</param>
        /// <returns>The card URLs.</returns>
        public static IList<string> ParseRegistry(string text)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(text))
            {
                return result;
            }
            foreach (var rawLine in text.Split('\n'))
            {
                var line = rawLine;
                var comment = line.IndexOf('#');
                if (comment >= 0)
                {
                    line = line.Substring(0, comment);
                }
                line = line.Trim();
                if (line.Length == 0)
                {
                    continue;
                }
                if (IsSafeUrl(line))
                {
                    result.Add(line);
                }
            }
            return result;
        }

        private async Task<DirectoryEntry> FetchCardAndKeysAsync(
            string url,
            FetchLimit limit,
            string shown)
        {
            var card = await FetchCardAsync(
                url,
                Messages.LogDirectoryFetchFailed,
                _cardsWarned,
                limit,
                shown)
                .ConfigureAwait(false);
            if (card == null)
            {
                // Why has already been logged.
                return DirectoryEntry.Failed(
                    Timestamp(), "the agent card could not be read");
            }
            if (card.Jwks != null)
            {
                return DirectoryEntry.Succeeded(
                    card.Jwks, card, Timestamp(), null);
            }
            if (string.IsNullOrEmpty(card.JwksUri))
            {
                return Failed(
                    url,
                    Constants.AGENT_TYPE_CIMD,
                    "the agent card names no keys",
                    shown);
            }
            // The card was fetched because of a header the sender wrote,
            // so the address it names is checked in the same way as the
            // header's own, rather than trusted because it arrived in a
            // document rather than in a header.
            if (AgentAddress.TryParse(card.JwksUri, out _) == false ||
                IsSafeUrl(card.JwksUri) == false)
            {
                return Refused(
                    url,
                    Constants.AGENT_TYPE_CIMD,
                    "the agent card names an address that may not be " +
                    "fetched",
                    shown);
            }
            // An entry shows the card's address.
            return await FetchDirectoryAsync(
                card.JwksUri,
                Constants.AGENT_TYPE_JWKS_URI,
                card,
                limit,
                shown)
                .ConfigureAwait(false);
        }

        private async Task<DirectoryEntry> FetchDirectoryAsync(
            string url,
            string type,
            AgentCard card,
            FetchLimit limit,
            string shown)
        {
            try
            {
                return await ReadDirectoryAsync(url, type, card, limit, shown)
                    .ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Do not catch general exception types
            catch (Exception exception)
#pragma warning restore CA1031
            {
                return IsRefusal(exception)
                    ? Refused(url, type, RefusedReason, shown)
                    : Failed(
                        url,
                        type,
                        Reason(exception),
                        shown,
                        ReasonShown(exception, shown));
            }
        }

        private async Task<DirectoryEntry> ReadDirectoryAsync(
            string url,
            string type,
            AgentCard card,
            FetchLimit limit,
            string shown)
        {
            using (var response = await SendAsync(
                url, Constants.DIRECTORY_MEDIA_TYPE, limit, shown)
                .ConfigureAwait(false))
            {
                if (response.StatusCode != HttpStatusCode.OK)
                {
                    return Failed(
                        url,
                        type,
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "the response status was {0}",
                            (int)response.StatusCode),
                        shown);
                }

                // The well known path is what ties a key set to a domain,
                // so a response that arrived somewhere else is not the
                // document that was asked for. The protocol draft says a
                // verifier must not follow a redirect here.
                if (WasRedirected(response, url))
                {
                    return Failed(
                        url, type, "the request was redirected", shown);
                }

                var mediaType = response.Content.Headers.ContentType?.MediaType;
                if (IsAcceptableMediaType(mediaType, type) == false)
                {
                    var reason = string.Format(
                        CultureInfo.InvariantCulture,
                        "the media type was '{0}'",
                        LogText.CleanQuoted(mediaType ?? "absent"));
                    return Failed(
                        url,
                        type,
                        reason,
                        shown,
                        shown == null || mediaType == null
                            ? reason
                            : "the media type was not one for keys");
                }

                var body = await EndAtLimitAsync(
                        () => ReadBodyAsync(response, limit.Token),
                        limit)
                    .ConfigureAwait(false);
                if (body == null)
                {
                    return Failed(
                        url, type, "the document was too long to read", shown);
                }
                var json = Encoding.UTF8.GetString(body);
                if (KeyDirectory.TryParse(json, out var directory) == false)
                {
                    return Failed(
                        url, type, "the directory could not be read", shown);
                }
                ReportMillisecondTimes(() => shown ?? url, directory);

                if (TryVerifyResponseSignature(
                    url, response, body, directory, out var failure) == false)
                {
                    return Failed(url, type, failure, shown);
                }

                EndIfAtLimit(limit.Token);
                return DirectoryEntry.Succeeded(
                    directory,
                    card,
                    Timestamp(),
                    response.Headers.CacheControl?.MaxAge);
            }
        }

        private static bool IsAcceptableMediaType(
            string mediaType,
            string type)
        {
            if (string.Equals(
                mediaType,
                Constants.DIRECTORY_MEDIA_TYPE,
                StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            // A JWKS the agent names directly is an ordinary JSON document,
            // so plain JSON is accepted for it.
            return string.Equals(
                    type,
                    Constants.AGENT_TYPE_JWKS_URI,
                    StringComparison.Ordinal) &&
                string.Equals(
                    mediaType,
                    Constants.JSON_MEDIA_TYPE,
                    StringComparison.OrdinalIgnoreCase);
        }

        private async Task<HttpResponseMessage> SendAsync(
            string url,
            string accept,
            FetchLimit limit,
            string shown)
        {
            var request = new FetchRequest(url, limit);
            request.Headers.TryAddWithoutValidation("Accept", accept);
            request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
            // The response is returned once the headers arrive, rather than
            // once the body has been read, because the default has the
            // client read the whole body into memory before handing the
            // response over. The limit on response bytes only limits what is
            // pulled from the network at all when the counting read in
            // ReadBodyAsync is the first read there is.
            try
            {
                return await EndAtLimitAsync(
                    () => _httpClient.SendAsync(
                        request,
                        HttpCompletionOption.ResponseHeadersRead,
                        limit.Token),
                    limit).ConfigureAwait(false);
            }
            finally
            {
                ReportAddressesLeftOut(shown ?? url, request.AddressCount);
            }
        }

        /// <summary>
        /// Wait for part of a fetch, and end the wait at its time limit.
        /// </summary>
        /// <typeparam name="T">What the part gives.</typeparam>
        /// <param name="start">
        /// Starts the part, on another thread.
        /// </param>
        /// <param name="fetchLimit">
        /// The time limit of the fetch, which is told of a part that is left
        /// running.
        /// </param>
        /// <returns>What the part gave.</returns>
        /// <exception cref="TaskCanceledException">
        /// Thrown when the part had not finished before the limit.
        /// </exception>
        private static async Task<T> EndAtLimitAsync<T>(
            Func<Task<T>> start,
            FetchLimit fetchLimit)
        {
            var token = fetchLimit.Token;
            var part = Task.Run(start);
            var limit = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            using (token.Register(() => limit.TrySetResult(true)))
            {
                var first = await Task.WhenAny(part, limit.Task)
                    .ConfigureAwait(false);
                // Both can be finished by now, and an answer that came as the
                // limit did, or after it, is not used.
                if (first != part || token.IsCancellationRequested)
                {
                    fetchLimit.LeftRunning = part;
                    _ = part.ContinueWith(
                        late => LeaveLate(late),
                        CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                    throw new TaskCanceledException();
                }
            }
            return await part.ConfigureAwait(false);
        }

        /// <summary>
        /// End a fetch whose limit was reached after its last part, such as
        /// whilst the document was checked.
        /// </summary>
        /// <param name="token">
        /// A token that cancels when the fetch reaches its time limit.
        /// </param>
        private static void EndIfAtLimit(CancellationToken token)
        {
            if (token.IsCancellationRequested)
            {
                throw new TaskCanceledException();
            }
        }

        /// <summary>
        /// Clear up after a part of a fetch that finished past the limit,
        /// when nothing waits for it. A response is disposed, and an
        /// exception is read so that it does not count as unobserved. The
        /// failure was logged at the limit, so nothing is logged here.
        /// </summary>
        private static void LeaveLate<T>(Task<T> part)
        {
            if (part.Status != TaskStatus.RanToCompletion)
            {
                _ = part.Exception;
                return;
            }
            try
            {
                (part.Result as IDisposable)?.Dispose();
            }
#pragma warning disable CA1031 // Do not catch general exception types
            catch (Exception)
#pragma warning restore CA1031
            {
                // The client's own response failed to close, and there is
                // no request left to tell.
            }
        }

        /// <summary>
        /// Whether the response came from somewhere other than the address
        /// that was asked for.
        /// </summary>
        /// <remarks>
        /// The two addresses are compared as URIs rather than as text.
        /// Comparing the text would report a redirect for an address that
        /// merely spells the host in capitals or writes the default port
        /// out in full, because those are the differences the framework
        /// takes out when it makes the request.
        /// </remarks>
        /// <param name="response">The response.</param>
        /// <param name="url">The address that was asked for.</param>
        /// <returns>True when the response came from somewhere else.</returns>
        private static bool WasRedirected(
            HttpResponseMessage response,
            string url)
        {
            var finalUri = response.RequestMessage?.RequestUri;
            if (finalUri == null)
            {
                return false;
            }
            return Uri.TryCreate(url, UriKind.Absolute, out var asked)
                ? finalUri.Equals(asked) == false
                : true;
        }

        /// <summary>
        /// Read a response body, giving up once more bytes have arrived
        /// than the limit allows. The address fetched is chosen by whoever
        /// sent the request, so the body cannot be read into memory whole
        /// on the promise that a well behaved server sends a small one.
        /// </summary>
        /// <param name="response">The response.</param>
        /// <param name="token">A token that cancels the read.</param>
        /// <returns>
        /// The bytes, or null when the body is longer than the limit.
        /// </returns>
        private async Task<byte[]> ReadBodyAsync(
            HttpResponseMessage response,
            CancellationToken token)
        {
            // A declared length over the limit is refused before anything
            // is read, and the read below still counts the bytes, because
            // a response may declare no length at all or declare one it
            // then exceeds.
            if (response.Content.Headers.ContentLength.HasValue &&
                response.Content.Headers.ContentLength.Value >
                    _maxResponseBytes)
            {
                return null;
            }
            using (var stream = await response.Content
                .ReadAsStreamAsync().ConfigureAwait(false))
            using (var held = new MemoryStream())
            {
                var buffer = new byte[8192];
                var total = 0;
                while (true)
                {
                    var read = await stream
                        .ReadAsync(buffer, 0, buffer.Length, token)
                        .ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }
                    total += read;
                    if (total > _maxResponseBytes)
                    {
                        return null;
                    }
                    held.Write(buffer, 0, read);
                }
                return held.ToArray();
            }
        }

        /// <summary>
        /// Whether a URL is one this element is willing to fetch. The
        /// address comes from a header the sender wrote, or from a
        /// document fetched because of one, so it is checked before a
        /// request is made rather than trusted.
        /// </summary>
        /// <remarks>
        /// The check refuses anything that is not HTTPS, anything with user
        /// information, and an IP address written in the URL that
        /// <see cref="FetchAddresses"/> refuses. The addresses a name
        /// resolves to are checked as the connection is made.
        /// </remarks>
        /// <param name="url">The URL.</param>
        /// <returns>True when the URL may be fetched.</returns>
        public static bool IsSafeUrl(string url)
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) == false ||
                string.Equals(
                    uri.Scheme,
                    Uri.UriSchemeHttps,
                    StringComparison.OrdinalIgnoreCase) == false)
            {
                return false;
            }
            // A URL with user information is not fetched, and nor is one
            // with an '@' and nothing before it.
            if (string.IsNullOrEmpty(uri.UserInfo) == false ||
                HasUserPart(url))
            {
                return false;
            }
            if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var address))
            {
                return FetchAddresses.IsRefused(address) == false;
            }
            return true;
        }

        /// <summary>
        /// Whether there is an '@' between the '//' of a URL and what
        /// follows its host.
        /// </summary>
        private static bool HasUserPart(string url)
        {
            var start = url.IndexOf("//", StringComparison.Ordinal) + 2;
            var end = url.IndexOfAny(new[] { '/', '\\', '?', '#' }, start);
            return url.IndexOf(
                '@', start, (end < 0 ? url.Length : end) - start) >= 0;
        }

        /// <summary>
        /// Check the content digest and the signature a key directory
        /// response carries over itself, which the directory draft says a
        /// server SHOULD send. The signature is optional.
        /// </summary>
        /// <remarks>
        /// As the specification's fetch section sets: a sha-256 digest is
        /// checked over the body whether or not the response is signed.
        /// Where Signature-Input carries the directory tag, the Signature
        /// member for that label must be read and check out.
        /// </remarks>
        internal bool TryVerifyResponseSignature(
            string url,
            HttpResponseMessage response,
            byte[] body,
            KeyDirectory directory,
            out string failure)
        {
            failure = null;
            var digestHeader = GetHeader(response, "content-digest");
            if (digestHeader != null &&
                DigestMatches(digestHeader, body) == false)
            {
                failure = "the content digest did not match the body";
                return false;
            }

            var inputHeader = GetHeader(response, "signature-input");
            if (inputHeader == null ||
                StructuredFieldParser.TryParseDictionary(
                    inputHeader, out var input) == false)
            {
                return true;
            }
            string label = null;
            SfMember signed = null;
            foreach (var entry in input.Members)
            {
                if (entry.Value.IsInnerList &&
                    string.Equals(
                        entry.Value.GetQuotedStringParameter("tag"),
                        Constants.TAG_DIRECTORY,
                        StringComparison.Ordinal))
                {
                    label = entry.Key;
                    signed = entry.Value;
                    break;
                }
            }
            if (label == null)
            {
                // The response is signed for some other purpose, which says
                // nothing about this directory either way.
                return true;
            }

            var signatureHeader = GetHeader(response, "signature");
            if (signatureHeader == null ||
                StructuredFieldParser.TryParseDictionary(
                    signatureHeader, out var signature) == false ||
                signature.TryGetValue(label, out var member) == false ||
                member.IsInnerList ||
                (member.Item.Value is byte[] bytes) == false)
            {
                failure = "the response signature for the directory could " +
                    "not be read";
                return false;
            }
            var candidate = new SignatureCandidate(label, signed, bytes);

            var resolver = new ResponseComponentResolver(url, response);
            if (SignatureBase.TryBuild(
                candidate.CoveredComponents,
                candidate.SignatureParams,
                resolver,
                out var signatureBase,
                out var tooLarge) == false)
            {
                failure = tooLarge
                    ? "the signature base of the response would be longer " +
                        "than the limit"
                    : "a covered component of the response signature could " +
                        "not be rebuilt";
                return false;
            }

            var key = directory.FindKey(candidate.KeyId);
            if (key == null)
            {
                failure = "the response signature named a key the " +
                    "directory does not hold";
                return false;
            }
            var algorithm = SignatureVerifier.ResolveAlgorithm(
                key, candidate.Algorithm);
            if (algorithm.Supported == false ||
                SignatureVerifier.Verify(
                    algorithm.Name,
                    key,
                    Encoding.ASCII.GetBytes(signatureBase),
                    candidate.Signature) == false)
            {
                failure = "the response signature did not check out";
                return false;
            }
            return true;
        }

        private static bool DigestMatches(string header, byte[] body)
        {
            if (StructuredFieldParser.TryParseDictionary(
                header, out var dictionary) == false)
            {
                // Only a sha-256 digest is compared.
                return true;
            }
            if (dictionary.TryGetValue("sha-256", out var member) == false ||
                member.IsInnerList ||
                (member.Item.Value is byte[] expected) == false)
            {
                // Only SHA-256 is checked, because that is what the
                // directory draft uses. A digest this element cannot check
                // is not evidence against the response.
                return true;
            }
            using (var hash = SHA256.Create())
            {
                var actual = hash.ComputeHash(body);
                if (actual.Length != expected.Length)
                {
                    return false;
                }
                var difference = 0;
                for (var i = 0; i < actual.Length; i++)
                {
                    difference |= actual[i] ^ expected[i];
                }
                return difference == 0;
            }
        }

        /// <summary>
        /// Read one header from a response, looking at both the message
        /// headers and the content headers because which collection a header
        /// lands in depends on whether the framework knows the header.
        /// </summary>
        internal static string GetHeader(
            HttpResponseMessage response,
            string name)
        {
            if (response.Headers.TryGetValues(name, out var values))
            {
                return string.Join(", ", values);
            }
            if (response.Content != null &&
                response.Content.Headers.TryGetValues(name, out var content))
            {
                return string.Join(", ", content);
            }
            return null;
        }

        /// <summary>
        /// Log that a document that leads to keys could not be read, and
        /// make the entry that says so.
        /// </summary>
        private DirectoryEntry Failed(
            string url,
            string type,
            string reason,
            string shown,
            string reasonShown = null)
        {
            LogFetchFailure(
                Messages.LogDirectoryFetchFailed,
                WarnedFor(type),
                type,
                url,
                shown,
                reasonShown ?? reason,
                false);
            return DirectoryEntry.Failed(Timestamp(), reason);
        }

        /// <summary>
        /// The same for a document that was not fetched.
        /// </summary>
        private DirectoryEntry Refused(
            string url, string type, string reason, string shown)
        {
            LogFetchFailure(
                Messages.LogDirectoryFetchFailed,
                WarnedFor(type),
                type,
                url,
                shown,
                reason,
                true);
            return DirectoryEntry.Failed(Timestamp(), reason);
        }

        private WarnedItems WarnedFor(string type) =>
            string.Equals(
                type, Constants.AGENT_TYPE_CIMD, StringComparison.Ordinal)
                ? _cardsWarned
                : _directoriesWarned;

        /// <summary>
        /// Write that a fetch failed. <see cref="WarnedItems"/> limits
        /// which are written at Warning. Every other line is Debug, and so is the
        /// line of an address that was refused and not fetched, which takes
        /// none of the warnings. The address is cleaned and shortened as it is
        /// written. The reason is the element's own words, and any other text
        /// in it was cleaned as it was put there.
        /// An address is warned of once for each type it is fetched as, as
        /// the cache holds it once for each. The cards that requests name,
        /// the cards that registries name, and the other documents have a
        /// limit each.
        /// </summary>
        private void LogFetchFailure(
            string message,
            WarnedItems warned,
            string type,
            string url,
            string shown,
            string reason,
            bool refused)
        {
            var text = string.Format(
                CultureInfo.InvariantCulture,
                message,
                LogText.CleanQuoted(shown ?? url),
                reason);
            if (refused)
            {
                Lines.Write(LogLevel.Debug, text);
                return;
            }
            // A type has no space in it, so the two read apart.
            Lines.WriteOnce(warned, type + " " + url, text);
        }

        /// <summary>
        /// Log that a registry could not be read. Its address is written
        /// without the query and fragment.
        /// </summary>
        /// <param name="url">The registry URL.</param>
        /// <param name="reason">Why not.</param>
        internal void LogRegistryFailure(string url, string reason)
        {
            Lines.Write(LogLevel.Warning, string.Format(
                CultureInfo.InvariantCulture,
                Messages.LogRegistryFetchFailed,
                LogText.CleanQuoted(WithoutQuery(url)),
                reason));
        }

        /// <summary>
        /// Log that a host has more addresses than are tried.
        /// </summary>
        private void ReportAddressesLeftOut(string url, int count)
        {
            if (count > CheckedConnector.MAXIMUM_ADDRESSES)
            {
                Lines.Write(LogLevel.Debug, string.Format(
                    CultureInfo.InvariantCulture,
                    Messages.LogAddressesLeftOut,
                    LogText.CleanQuoted(url),
                    count,
                    CheckedConnector.MAXIMUM_ADDRESSES));
            }
        }

        private void ReportMillisecondTimes(
            Func<string> url,
            KeyDirectory directory)
        {
            if (directory.TimesWereInMilliseconds)
            {
                Lines.Write(LogLevel.Debug, string.Format(
                    CultureInfo.InvariantCulture,
                    Messages.LogMillisecondKeyTimes,
                    LogText.CleanQuoted(url())));
            }
        }

        /// <summary>
        /// Resolves the covered components of the signature a key directory
        /// response carries over itself. The '\@authority;req' component
        /// refers to the request this element sent, and the other components
        /// are response headers.
        /// </summary>
        private sealed class ResponseComponentResolver : IComponentResolver
        {
            private readonly string _authority;
            private readonly HttpResponseMessage _response;

            public ResponseComponentResolver(
                string url,
                HttpResponseMessage response)
            {
                _authority = Uri.TryCreate(
                    url, UriKind.Absolute, out var uri)
                    ? SignatureBase.BuildAuthority(uri.Authority, uri.Scheme)
                    : null;
                _response = response;
            }

            public bool TryResolve(
                string name,
                SfItem component,
                out string value)
            {
                value = null;
                if (string.Equals(
                    name, "@authority", StringComparison.Ordinal))
                {
                    // The directory draft has the response signature cover
                    // the authority of the request, written ';req'. RFC 9421
                    // section 2.4 has that be a Boolean flag, so only true
                    // sets it.
                    if (component.TryGetParameter("req", out var req)
                            == false ||
                        (req is true) == false ||
                        SignatureBase.HasNoParameterBut(component, "req")
                            == false)
                    {
                        return false;
                    }
                    value = _authority;
                    return value != null;
                }
                if (name.Length > 0 && name[0] == '@')
                {
                    return false;
                }
                if (SignatureBase.HasNoParameterBut(component, null) == false)
                {
                    // A response header is rebuilt whole and as it was
                    // sent. With 'req' it is a header of the request, and
                    // with 'key' one member of the header, neither of which
                    // is rebuilt for a response.
                    return false;
                }
                value = SignatureBase.TrimHeader(
                    GetHeader(_response, name));
                return value != null;
            }
        }
    }
}
