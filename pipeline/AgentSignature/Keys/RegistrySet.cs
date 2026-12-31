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

using FiftyOne.Pipeline.AgentSignature.Data;
using FiftyOne.Pipeline.AgentSignature.FlowElement;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Keys
{
    /// <summary>
    /// The registries of agent cards, in the order they were configured, and
    /// the cards they gave. Each registry is read on its own, in the
    /// background, and is read again once an hour has passed and a signature
    /// asks for it.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/agent-card-registries.md">Specification</see>
    /// </summary>
    internal sealed class RegistrySet : IDisposable
    {
        /// <summary>
        /// How long a registry and a card are kept, each from the end of its
        /// own fetch, in minutes.
        /// </summary>
        internal const int LIFETIME_MINUTES = 60;

        private static readonly long Lifetime =
            LIFETIME_MINUTES * 60 * Stopwatch.Frequency;

        private readonly GuardedLogger _lines;
        private readonly Func<long> _timestamp;
        private readonly TimeSpan _fetchTimeout;
        private readonly WaitPlaces _waits;
        private readonly Registry[] _all;
        // Guards the signal and what can change in a registry.
        private readonly object _lock = new object();
        // Set as a card is there to be used, or a read ends.
        private TaskCompletionSource<bool> _changed = NewSignal();

        /// <summary>
        /// Construct a set. Nothing is read until <see cref="StartDue"/>.
        /// </summary>
        /// <param name="urls">The registries, in order.</param>
        /// <param name="fetcher">What fetches the documents.</param>
        /// <param name="configuration">The element's settings.</param>
        /// <param name="waits">The places for requests that wait.</param>
        public RegistrySet(
            IEnumerable<string> urls,
            DirectoryFetcher fetcher,
            AgentSignatureConfiguration configuration,
            WaitPlaces waits)
        {
            _lines = fetcher.Lines;
            _timestamp = fetcher.Timestamp;
            _fetchTimeout = configuration.FetchTimeoutUsed;
            _waits = waits;
            _all = urls.Select(url => new Registry(
                new RegistryReader(url, fetcher, configuration))).ToArray();
        }

        /// <summary>
        /// The newest read of each registry that has had one. The task ends
        /// once they have, and gives the tasks that end as their lines are
        /// written. This is here so that the tests can wait for them.
        /// </summary>
        internal Task<Task[]> Reads
        {
            get
            {
                lock (_lock)
                {
                    return Task.WhenAll(_all
                        .Where(registry => registry.Read != null)
                        .Select(registry => registry.Read));
                }
            }
        }

        /// <summary>
        /// Dispose of the clients the registries have of their own.
        /// </summary>
        public void Dispose()
        {
            foreach (var registry in _all)
            {
                registry.Reader.Dispose();
            }
        }

        /// <summary>
        /// Start a read of each registry that was never read, or whose last
        /// fetch ended an hour ago, unless one is running. This waits for
        /// none of them.
        /// </summary>
        public void StartDue()
        {
            if (_all.Length == 0)
            {
                return;
            }
            lock (_lock)
            {
                var now = _timestamp();
                foreach (var registry in _all)
                {
                    if (registry.IsRead ||
                        (registry.Read != null &&
                            IsInItsHour(registry.Fetched, now)))
                    {
                        continue;
                    }
                    // The read runs on another thread, and changes nothing
                    // here before this lets go of the lock.
                    registry.Read = _lines.StartAndWriteAfter(
                        lines => ReadAsync(registry, lines));
                    registry.IsRead = true;
                    registry.Started = now;
                    // Where the read makes no fetch, the hour is from its
                    // start.
                    registry.Fetched = now;
                    registry.Before = registry.Cards;
                    registry.Cards = NewCards();
                }
            }
        }

        /// <summary>
        /// The card that names the keys at an address, from the first
        /// registry that has one in its hour. Where none has and a registry
        /// is being read, the request waits for the card, but only within
        /// the first fetch timeout of the read that started last, and never
        /// past its own wait budget.
        /// </summary>
        /// <param name="keyUrl">The address of the keys.</param>
        /// <param name="stopToken">
        /// Canceled when the request is given up.
        /// </param>
        /// <param name="wait">The request's wait budget.</param>
        /// <returns>The card, or null where there is none.</returns>
        public AgentCard Find(
            string keyUrl,
            CancellationToken stopToken,
            RequestWait wait)
        {
            if (_all.Length == 0)
            {
                return null;
            }
            // Of the reads running as the request starts to wait.
            long? started = null;
            while (true)
            {
                Task changed;
                lock (_lock)
                {
                    var card = Kept(keyUrl);
                    if (card != null)
                    {
                        return card;
                    }
                    var running = _all.Where(registry => registry.IsRead)
                        .ToList();
                    if (running.Count == 0)
                    {
                        return null;
                    }
                    if (started == null)
                    {
                        // By how long ago, as the clock can go past the end
                        // of what a long holds.
                        var now = _timestamp();
                        started = now -
                            running.Min(registry => now - registry.Started);
                    }
                    // Taken with the lock held, so that a card added after it
                    // was looked for wakes this request.
                    changed = _changed.Task;
                }
                var time = Shorter(wait.Remaining(), LeftToWait(started.Value));
                if (time == TimeSpan.Zero ||
                    _waits.Wait(
                        changed,
                        (int)Math.Min(
                            Math.Ceiling(time.TotalMilliseconds),
                            int.MaxValue),
                        stopToken) == false)
                {
                    return null;
                }
            }
        }

        private async Task<Task> ReadAsync(Registry registry, LaterLines lines)
        {
            try
            {
                await registry.Reader.ReadAsync(
                    lines,
                    () => SetFetched(registry),
                    card => Add(registry, card)).ConfigureAwait(false);
            }
            finally
            {
                End(registry);
            }
            return lines.WriteAll();
        }

        /// <summary>
        /// Start the hour of a registry, as its own fetch has ended.
        /// </summary>
        private void SetFetched(Registry registry)
        {
            lock (_lock)
            {
                registry.Fetched = _timestamp();
            }
        }

        /// <summary>
        /// Let a card be used, whose fetch has just ended. Where one listed
        /// before it in the registry names the same keys, that one stands.
        /// </summary>
        /// <returns>The card that stands.</returns>
        private AgentCard Add(Registry registry, AgentCard card)
        {
            lock (_lock)
            {
                if (registry.Cards.TryGetValue(card.JwksUri, out var first))
                {
                    return first.Card;
                }
                registry.Cards[card.JwksUri] =
                    new KeptCard(card, _timestamp());
                Signal();
                return card;
            }
        }

        /// <summary>
        /// End a read, after which only the cards it gave are used.
        /// </summary>
        private void End(Registry registry)
        {
            lock (_lock)
            {
                registry.IsRead = false;
                registry.Before = NewCards();
                Signal();
            }
        }

        private AgentCard Kept(string keyUrl)
        {
            var now = _timestamp();
            foreach (var registry in _all)
            {
                if ((registry.Cards.TryGetValue(keyUrl, out var kept) ||
                        registry.Before.TryGetValue(keyUrl, out kept)) &&
                    IsInItsHour(kept.Fetched, now))
                {
                    return kept.Card;
                }
            }
            return null;
        }

        private void Signal()
        {
            var changed = _changed;
            _changed = NewSignal();
            changed.TrySetResult(true);
        }

        /// <summary>
        /// What is left of the first fetch timeout of a read. It is never
        /// less than zero, and is infinite where there is no limit.
        /// </summary>
        private TimeSpan LeftToWait(long started)
        {
            if (IsInfinite(_fetchTimeout))
            {
                return Timeout.InfiniteTimeSpan;
            }
            var left = _fetchTimeout - ElapsedTime.Of(_timestamp() - started);
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }

        private static TimeSpan Shorter(TimeSpan one, TimeSpan other) =>
            IsInfinite(one) || (IsInfinite(other) == false && other < one)
                ? other
                : one;

        // Counted in whole milliseconds, as .NET counts a wait.
        private static bool IsInfinite(TimeSpan time) =>
            (long)time.TotalMilliseconds < 0;

        private static bool IsInItsHour(long fetched, long now) =>
            now - fetched < Lifetime;

        private static Dictionary<string, KeptCard> NewCards() =>
            new Dictionary<string, KeptCard>(StringComparer.Ordinal);

        private static TaskCompletionSource<bool> NewSignal() =>
            new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// One registry, and the cards it gave by the address of their keys.
        /// </summary>
        private sealed class Registry
        {
            public Registry(RegistryReader reader)
            {
                Reader = reader;
            }

            public RegistryReader Reader { get; }

            /// <summary>The newest read, or null before the first.</summary>
            public Task<Task> Read { get; set; }

            /// <summary>Whether that read is running.</summary>
            public bool IsRead { get; set; }

            /// <summary>When that read started.</summary>
            public long Started { get; set; }

            /// <summary>
            /// When the last fetch of the registry itself ended.
            /// </summary>
            public long Fetched { get; set; }

            /// <summary>The cards of the newest read.</summary>
            public Dictionary<string, KeptCard> Cards { get; set; } =
                NewCards();

            /// <summary>
            /// The cards of the read before, while the newest is running.
            /// </summary>
            public Dictionary<string, KeptCard> Before { get; set; } =
                NewCards();
        }

        /// <summary>
        /// A card, and when its fetch ended.
        /// </summary>
        private sealed class KeptCard
        {
            public KeptCard(AgentCard card, long fetched)
            {
                Card = card;
                Fetched = fetched;
            }

            public AgentCard Card { get; }

            public long Fetched { get; }
        }
    }
}
