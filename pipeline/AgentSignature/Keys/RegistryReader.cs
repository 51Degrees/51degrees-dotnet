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

using FiftyOne.Pipeline.AgentSignature.FlowElement;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Keys
{
    /// <summary>
    /// Reads one registry and the agent cards it lists, a document at a time.
    /// </summary>
    internal sealed class RegistryReader : IDisposable
    {
        private const string FetchRunning =
            "an earlier fetch was still running";
        private const string LookupsRunning =
            "earlier host name lookups were still running";

        private readonly string _url;
        private readonly DirectoryFetcher _fetcher;
        private readonly TimeSpan _fetchTimeout;
        private readonly Func<TimeSpan, CancellationTokenSource> _makeLimit;
        private readonly Func<Task> _grace;
        // Set where the element makes its own client. The registry then has
        // one of its own.
        private readonly HttpClient _client;

        /// <summary>
        /// The places for the name lookups of the registry's own client, or
        /// null where the site supplies the client.
        /// </summary>
        internal LookupPlaces Places { get; }

        /// <summary>
        /// What the last fetch left running at its limit, or null. The next
        /// read looks at it too.
        /// </summary>
        internal Task Running { get; private set; }

        /// <summary>
        /// Construct a reader.
        /// </summary>
        /// <param name="url">The registry.</param>
        /// <param name="fetcher">What fetches the documents.</param>
        /// <param name="configuration">The element's settings.</param>
        public RegistryReader(
            string url,
            DirectoryFetcher fetcher,
            AgentSignatureConfiguration configuration)
        {
            _url = url;
            _fetcher = fetcher;
            _fetchTimeout = configuration.FetchTimeoutUsed;
            _makeLimit = configuration.MakeLimit;
            _grace = configuration.FetchGrace;
            if (configuration.HttpClient == null)
            {
                Places = new LookupPlaces();
                _client = configuration.Connector.With(Places)
                    .CreateClient();
                _fetcher = fetcher.With(_client);
            }
        }

        /// <summary>
        /// Dispose of the client, where the registry has one of its own.
        /// </summary>
        public void Dispose() => _client?.Dispose();

        /// <summary>
        /// Read the registry and then its cards in the order listed, each
        /// within a fetch timeout of its own. The read can end early, and a
        /// line then says why, unless the element is disposed. A card that is
        /// listed again is fetched once and counts once.
        /// </summary>
        /// <param name="lines">What writes the lines.</param>
        /// <param name="fetched">
        /// Called as the fetch of the registry itself ends, however it does.
        /// </param>
        /// <param name="add">
        /// Called with each card that names the address of its keys, to give
        /// the card that stands for them.
        /// </param>
        /// <returns>A task that ends with the read.</returns>
        public async Task ReadAsync(
            LaterLines lines,
            Action fetched,
            Func<AgentCard, AgentCard> add)
        {
            var fetcher = _fetcher.With(lines);
            try
            {
                // A client the site supplies stays open once the element is
                // disposed, so the read ends itself then.
                if (lines.Closed)
                {
                    return;
                }
                var ended = await WhyItEndsAsync(lines).ConfigureAwait(false);
                if (ended != null)
                {
                    fetcher.LogRegistryFailure(_url, ended);
                    return;
                }
                IList<string> listed;
                try
                {
                    listed = await FetchAsync(
                        limit => fetcher.FetchRegistryAsync(_url, limit))
                        .ConfigureAwait(false);
                }
                finally
                {
                    fetched();
                }
                var cardUrls = listed.Distinct(StringComparer.Ordinal)
                    .ToList();
                var read = 0;
                foreach (var cardUrl in cardUrls)
                {
                    ended = await WhyItEndsAsync(lines).ConfigureAwait(false);
                    if (ended != null || lines.Closed)
                    {
                        break;
                    }
                    var card = await FetchAsync(
                        limit => fetcher.FetchCardAsync(cardUrl, limit))
                        .ConfigureAwait(false);
                    if (card != null)
                    {
                        read++;
                        Add(card, add, lines);
                    }
                    // The lines about a card do not wait for the next one.
                    _ = lines.WriteAll();
                }
                // The registry itself, or its last card, can be what goes
                // on past its limit.
                ended = ended ??
                    await WhyItEndsAsync(lines).ConfigureAwait(false);
                if (ended != null)
                {
                    lines.Write(LogLevel.Warning, string.Format(
                        CultureInfo.InvariantCulture,
                        Messages.LogRegistryReadEnded,
                        Shown(_url),
                        ended));
                }
                // A card that is left counts as one that could not be read,
                // and has no other line.
                if (read < cardUrls.Count)
                {
                    lines.Write(LogLevel.Warning, string.Format(
                        CultureInfo.InvariantCulture,
                        Messages.LogRegistryCardsNotRead,
                        cardUrls.Count - read,
                        cardUrls.Count,
                        Shown(_url)));
                }
            }
#pragma warning disable CA1031 // Do not catch general exception types
            catch (Exception exception)
#pragma warning restore CA1031
            {
                // The catch is deliberately broad, for the same reason as the
                // one in the directory cache. A card never changes whether a
                // signature is valid, so a registry that cannot be read must
                // cost a request nothing more than the card properties. The
                // fetcher returns every failure as a result. This is for a
                // failure outside the fetches, which ends the read.
                fetcher.LogRegistryFailure(
                    _url, DirectoryFetcher.KindOf(exception));
            }
        }

        private static void Add(
            AgentCard card,
            Func<AgentCard, AgentCard> add,
            GuardedLogger lines)
        {
            if (string.IsNullOrEmpty(card.JwksUri))
            {
                return;
            }
            var stands = add(card);
            if (ReferenceEquals(stands, card) == false)
            {
                lines.Write(LogLevel.Debug, string.Format(
                    CultureInfo.InvariantCulture,
                    Messages.LogRegistryCardIgnored,
                    Shown(card.ClientId),
                    Shown(stands.ClientId)));
            }
        }

        /// <summary>
        /// Why nothing more is fetched, or null where the read goes on. A
        /// client that stops at the limit by itself can do so a little after
        /// it, so there is some time for that, once for both reasons. Once the
        /// element is disposed there is no reason to give.
        /// </summary>
        private async Task<string> WhyItEndsAsync(GuardedLogger lines)
        {
            Task grace = null;
            async Task<bool> GoesOnAsync(Task running)
            {
                if (running == null || running.IsCompleted || lines.Closed)
                {
                    return false;
                }
                grace = grace ?? _grace();
                await Task.WhenAny(running, grace).ConfigureAwait(false);
                return running.IsCompleted == false && lines.Closed == false;
            }

            if (await GoesOnAsync(Running).ConfigureAwait(false))
            {
                return FetchRunning;
            }
            return await GoesOnAsync(Places?.UntilOneIsFree())
                .ConfigureAwait(false)
                ? LookupsRunning
                : null;
        }

        /// <summary>
        /// Fetch one document with the whole fetch timeout to itself.
        /// </summary>
        private async Task<T> FetchAsync<T>(Func<FetchLimit, Task<T>> fetch)
        {
            using (var source = _makeLimit(_fetchTimeout))
            {
                var limit = new FetchLimit(
                    source.Token, _fetchTimeout, _fetcher.Timestamp);
                try
                {
                    return await fetch(limit).ConfigureAwait(false);
                }
                finally
                {
                    Running = limit.LeftRunning;
                }
            }
        }

        /// <summary>
        /// What a line shows for the address of a registry or a card, which
        /// leaves out its query and fragment.
        /// </summary>
        private static string Shown(string url) =>
            LogText.CleanQuoted(DirectoryFetcher.WithoutQuery(url));
    }
}
