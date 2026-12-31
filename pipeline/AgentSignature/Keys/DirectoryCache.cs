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

using FiftyOne.Caching;
using FiftyOne.Pipeline.AgentSignature.Parsing;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Keys
{
    /// <summary>
    /// What a lookup in the key directory cache produced.
    /// </summary>
    internal enum DirectoryLookupOutcome
    {
        /// <summary>
        /// An entry was available, whether it holds keys or a failure.
        /// </summary>
        Resolved,

        /// <summary>
        /// The fetch had not finished when the wait budget ran out. The
        /// fetch keeps running, so a later request finds the result.
        /// </summary>
        Pending,

        /// <summary>
        /// A fetch was needed and as many as the element may run at once were
        /// already running, so none was started.
        /// </summary>
        NotStarted,
    }

    /// <summary>
    /// Holds the key directories that have been fetched, bounded so that an
    /// agent cannot fill memory by sending a different 'Signature-Agent'
    /// value on every request.
    /// </summary>
    /// <remarks>
    /// A request waits for a fetch only for the wait budget. When the budget
    /// runs out the request reports the Timeout status whilst the fetch
    /// keeps running, so that the next request from the same agent finds the
    /// result. The cloud ConfigurationElement resolves resource key
    /// entitlements with the same shape, a dictionary of lazily started
    /// tasks from the FiftyOne.Caching package, and describes the same
    /// intent, although the LoadingDictionary the cloud uses discards a
    /// load when its own time limit fires where this cache keeps the fetch
    /// running. LoadingDictionary also has no bound on its size, so this
    /// element wraps a least recently used cache around the same way of
    /// starting one fetch rather than using LoadingDictionary itself.
    /// <para>
    /// Where no fetch can start yet, the request reports the same status and
    /// the next one tries again.
    /// </para>
    /// </remarks>
    internal sealed class DirectoryCache : IDisposable
    {
        private readonly IPutCache<string, DirectorySlot> _cache;
        private readonly DirectoryFetcher _fetcher;
        private readonly TimeSpan _lifetime;
        private readonly TimeSpan _negativeLifetime;
        private readonly TimeSpan _waitBudget;
        private readonly TimeSpan _fetchTimeout;
        private readonly int _maxFetches;
        private readonly WaitPlaces _waits;
        private bool _disposed;

        /// <summary>
        /// The number of fetches that have been started. The tests read this
        /// to check that one agent causes one fetch.
        /// </summary>
        public int FetchCount => Volatile.Read(ref _fetchCount);

        private int _fetchCount;

        // The fetches that have started and not ended. Those that refresh
        // keys that are held are counted on their own.
        private readonly RunningCount _first = new RunningCount();
        private readonly RunningCount _refreshes = new RunningCount();

        /// <summary>
        /// Construct a cache.
        /// </summary>
        /// <param name="fetcher">
        /// The fetcher to obtain keys with. The age of an entry is measured
        /// on its clock.
        /// </param>
        /// <param name="size">The number of directories to hold.</param>
        /// <param name="lifetime">
        /// How long a fetched directory is reused for.
        /// </param>
        /// <param name="negativeLifetime">
        /// How long a failed fetch is remembered for.
        /// </param>
        /// <param name="waitBudget">
        /// How long a request waits for a fetch.
        /// </param>
        /// <param name="fetchTimeout">
        /// The time limit on a single fetch.
        /// </param>
        /// <param name="concurrency">
        /// The number of threads the cache is built to serve at once.
        /// </param>
        /// <param name="maxFetches">
        /// The number of fetches that may run at once, and also the number
        /// of refreshes. A value below one counts as one.
        /// </param>
        /// <param name="waits">
        /// The places for requests that wait, or null for places of the
        /// cache's own.
        /// </param>
        public DirectoryCache(
            DirectoryFetcher fetcher,
            int size,
            TimeSpan lifetime,
            TimeSpan negativeLifetime,
            TimeSpan waitBudget,
            TimeSpan fetchTimeout,
            int concurrency,
            int maxFetches = Constants.DEFAULT_MAX_CONCURRENT_FETCHES,
            WaitPlaces waits = null)
        {
            _fetcher = fetcher;
            _lifetime = lifetime;
            _negativeLifetime = negativeLifetime;
            _waitBudget = waitBudget;
            _fetchTimeout = fetchTimeout;
            _maxFetches = Math.Max(1, maxFetches);
            _waits = waits ?? new WaitPlaces(WaitPlaces.DefaultCount);
            // The lifetime is not handed to the cache builder, because an
            // entry the cache drops cannot be served whilst a fresh copy is
            // fetched. This class ages entries itself so that a stale
            // directory keeps working until its replacement arrives.
            //
            // The concurrency is held at or below the size because the cache
            // splits its room evenly across that many lists and never lets a
            // list hold nothing. A concurrency above the size would therefore
            // give one slot per list and hold more directories than the size
            // asks for, which would make SetCacheSize say something untrue.
            _cache = new LruPutCacheBuilder()
                .SetUpdateExisting(false)
                .SetConcurrency(Math.Max(1, Math.Min(concurrency, size)))
                .Build<string, DirectorySlot>(Math.Max(1, size));
        }

        /// <summary>
        /// Obtain the keys the given 'Signature-Agent' member leads to.
        /// </summary>
        /// <param name="agent">The 'Signature-Agent' member.</param>
        /// <param name="stopToken">
        /// The token that cancels when the request that is waiting has been
        /// abandoned.
        /// </param>
        /// <param name="entry">
        /// The entry found, which is null unless the outcome is Resolved.
        /// </param>
        /// <returns>Whether an entry was available.</returns>
        public DirectoryLookupOutcome Lookup(
            SignatureAgentEntry agent,
            CancellationToken stopToken,
            out DirectoryEntry entry) =>
            Lookup(agent, stopToken, _waitBudget, out entry);

        /// <summary>
        /// Find the directory for an agent, waiting for a fetch no longer
        /// than the time given, which is what is left of the request's own
        /// wait budget.
        /// </summary>
        /// <param name="agent">The agent the signature names.</param>
        /// <param name="stopToken">Cancelled when the request is given up.</param>
        /// <param name="waitBudget">The longest this lookup may wait.</param>
        /// <param name="entry">The directory, when one was available.</param>
        /// <param name="shown">
        /// Gives what a log entry shows in place of the address, or null to
        /// show it as it is. It is asked on the thread of the request, before
        /// the fetch it starts is queued.
        /// </param>
        /// <returns>Whether an entry was available.</returns>
        public DirectoryLookupOutcome Lookup(
            SignatureAgentEntry agent,
            CancellationToken stopToken,
            TimeSpan waitBudget,
            out DirectoryEntry entry,
            Func<string, string> shown = null)
        {
            if (agent.InlineDirectory != null)
            {
                // The agent carried the directory in the header itself, so
                // there is nothing to fetch and nothing to cache.
                entry = _fetcher.ReadInline(
                    agent.Value, agent.InlineDirectory, shown);
                return DirectoryLookupOutcome.Resolved;
            }

            var slot = GetSlot(agent.KeyUrl, agent.Type);
            if (slot == null)
            {
                entry = null;
                return DirectoryLookupOutcome.NotStarted;
            }
            entry = slot.Resolve(
                () => Start(
                    agent.KeyUrl,
                    agent.Type,
                    shown?.Invoke(agent.KeyUrl),
                    slot.HoldsKeys(_fetcher.Timestamp, _lifetime)
                        ? _refreshes
                        : _first),
                _fetcher.Timestamp,
                _lifetime,
                _negativeLifetime,
                waitBudget,
                stopToken);
            if (entry == DirectorySlot.NotStarted)
            {
                entry = null;
                return DirectoryLookupOutcome.NotStarted;
            }
            return entry == null
                ? DirectoryLookupOutcome.Pending
                : DirectoryLookupOutcome.Resolved;
        }

        /// <summary>
        /// The slot for a directory, or null where the cache has none and no
        /// fetch could start to fill one.
        /// </summary>
        private DirectorySlot GetSlot(string url, string type)
        {
            // The cache key carries the member type as well as the URL,
            // because what a fetch does with the URL depends on the type,
            // and the sender writes both. Keyed on the URL alone, a
            // request naming another agent's key URL under the wrong type
            // would cache a failure under that URL and hold the real
            // agent's requests to the failure for the negative lifetime.
            var key = type + " " + url;
            // The cache is built not to replace an entry that is already
            // there, so every thread that races here reads back the same
            // slot and only that slot's fetch is started. The entry put in
            // can also be evicted before the read back when more origins
            // are hot than the cache holds, which is why the read back is
            // checked and tried again rather than assumed. Without the
            // retry, every requester in that window would quietly run its
            // own fetch whose result nothing else could share.
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var slot = _cache[key];
                if (slot != null)
                {
                    return slot;
                }
                if (_first.Value >= _maxFetches)
                {
                    // A slot that nothing fills would only take the room of
                    // a directory that is held.
                    return null;
                }
                _cache.Put(key, new DirectorySlot(_waits));
                slot = _cache[key];
                if (slot != null)
                {
                    return slot;
                }
            }
            // Under this much pressure the entry cannot be kept in the
            // cache at all, so this request gets a slot of its own. The
            // fetch it starts serves only this request, which is the cost
            // of answering rather than a fault.
            return new DirectorySlot(_waits);
        }

        /// <summary>
        /// Counts the fetch and queues it on the thread pool. A slot calls
        /// this inside Lazy's lock, and starting a network request can
        /// block, so the request starts on another thread and no other
        /// request for the agent waits on the lock for it. The lines the
        /// fetch writes follow its result.
        /// </summary>
        /// <returns>
        /// The fetch, or null where as many as may run at once already are.
        /// </returns>
        private Task<DirectoryEntry> Start(
            string url, string type, string shown, RunningCount running)
        {
            if (running.TryAdd(_maxFetches) == false)
            {
                return null;
            }
            Interlocked.Increment(ref _fetchCount);
            return _fetcher.Lines.StartAndWriteAfter(
                lines => Load(
                    _fetcher.With(lines), url, type, shown, running));
        }

        private async Task<DirectoryEntry> Load(
            DirectoryFetcher fetcher,
            string url,
            string type,
            string shown,
            RunningCount running)
        {
            FetchLimit limit = null;
            try
            {
                using (var source = new CancellationTokenSource(_fetchTimeout))
                {
                    limit = new FetchLimit(
                        source.Token,
                        _fetchTimeout,
                        _fetcher.Timestamp,
                        running.Remove);
                    return await fetcher
                        .FetchAsync(url, type, limit, shown)
                        .ConfigureAwait(false);
                }
            }
#pragma warning disable CA1031 // Do not catch general exception types
            catch (Exception exception)
#pragma warning restore CA1031
            {
                // The catch is deliberately broad. A request reads this task
                // with Result, so a task that faulted would throw into the
                // pipeline and break the promise that the element never
                // throws whatever an agent sends. Any failure at all becomes
                // an entry saying the directory could not be obtained, which
                // reads as Unverified rather than as evidence against the
                // agent.
                return DirectoryEntry.Failed(
                    _fetcher.Timestamp(), LogText.CleanMessage(exception));
            }
            finally
            {
                End(limit, running);
            }
        }

        /// <summary>
        /// Stop counting a fetch as running, once any part of it that its
        /// time limit left running has ended.
        /// </summary>
        private static void End(FetchLimit limit, RunningCount running)
        {
            if (limit == null)
            {
                running.Remove();
            }
            else if (limit.LeftRunning == null)
            {
                limit.End();
            }
            else
            {
                _ = limit.LeftRunning.ContinueWith(
                    ended => limit.End(),
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed == false)
            {
                _disposed = true;
                _cache.Dispose();
            }
        }

        /// <summary>
        /// A number of fetches that are running.
        /// </summary>
        private sealed class RunningCount
        {
            private int _value;

            public int Value => Volatile.Read(ref _value);

            /// <summary>
            /// Count one more, where that is not above the most given.
            /// </summary>
            /// <returns>True where it was counted.</returns>
            public bool TryAdd(int most)
            {
                if (Interlocked.Increment(ref _value) <= most)
                {
                    return true;
                }
                Interlocked.Decrement(ref _value);
                return false;
            }

            public void Remove() => Interlocked.Decrement(ref _value);
        }

        /// <summary>
        /// One agent's key directory, together with whatever fetch of it is
        /// running or has finished.
        /// </summary>
        internal sealed class DirectorySlot
        {
            /// <summary>
            /// What <see cref="Resolve"/> gives where a fetch is needed and
            /// none could start.
            /// </summary>
            public static readonly DirectoryEntry NotStarted =
                DirectoryEntry.Failed(null, "no fetch could start");

            private Lazy<Task<DirectoryEntry>> _current;
            private DirectoryEntry _lastSuccess;
            private readonly WaitPlaces _waits;

            /// <summary>
            /// Construct a slot.
            /// </summary>
            /// <param name="waits">
            /// The places for requests that wait, or null for places of the
            /// slot's own.
            /// </param>
            public DirectorySlot(WaitPlaces waits = null)
            {
                _waits = waits ?? new WaitPlaces(WaitPlaces.DefaultCount);
            }

            /// <summary>
            /// Produce the entry to answer a request with, starting or
            /// refreshing the fetch when one is needed. The loader starts a
            /// fetch for this request, and is not kept once it has. It gives
            /// null where no fetch can start, and a later request then tries
            /// again.
            /// </summary>
            /// <returns>
            /// The entry, <see cref="NotStarted"/> when none could start, or
            /// null when the fetch had not finished within the wait budget.
            /// </returns>
            public DirectoryEntry Resolve(
                Func<Task<DirectoryEntry>> loader,
                Func<long> clock,
                TimeSpan lifetime,
                TimeSpan negativeLifetime,
                TimeSpan waitBudget,
                CancellationToken stopToken)
            {
                var current = Volatile.Read(ref _current);

                if ((current == null || current.IsValueCreated == false) &&
                    stopToken.IsCancellationRequested)
                {
                    // The request has already been abandoned, so starting a
                    // fetch for it would be work nobody is waiting for.
                    return null;
                }

                if (current == null)
                {
                    var first = new Lazy<Task<DirectoryEntry>>(loader);
                    current = Interlocked.CompareExchange(
                        ref _current, first, null) ?? first;
                }

                // A fetch that starts here is made for this request, so its
                // result answers the request however soon it finishes, and
                // however short a time it may be reused for.
                var started = current.IsValueCreated == false;
                var task = current.Value;
                if (task == null)
                {
                    Interlocked.CompareExchange(ref _current, null, current);
                    return Known(clock, lifetime) ?? NotStarted;
                }
                if (started || task.IsCompleted == false)
                {
                    return Wait(
                        current, clock, lifetime, waitBudget, stopToken);
                }

                var entry = ReadResult(task);
                Remember(entry);
                var limit = entry.Success
                    ? Shorter(lifetime, entry.MaxAge)
                    : negativeLifetime;
                if (Age(entry, clock) < limit)
                {
                    return Answer(entry, clock, lifetime);
                }

                var refresh = StartRefresh(current, loader);
                if (refresh == null)
                {
                    return Known(clock, lifetime) ?? NotStarted;
                }
                if (entry.Success)
                {
                    // Answer from what is already known whilst the fresh
                    // copy is fetched. The protocol draft is explicit that a
                    // directory that fails to resolve must not throw away a
                    // key that is already held.
                    return entry;
                }
                var known = Known(clock, lifetime);
                if (known != null)
                {
                    return known;
                }
                return Wait(
                    refresh,
                    clock,
                    lifetime,
                    waitBudget,
                    stopToken);
            }

            private DirectoryEntry Wait(
                Lazy<Task<DirectoryEntry>> lazy,
                Func<long> clock,
                TimeSpan lifetime,
                TimeSpan waitBudget,
                CancellationToken stopToken)
            {
                // A set of keys already held answers at once, without
                // waiting at all. This is what serves every request that
                // arrives whilst a refresh of a stale directory is still
                // running. Only the request that started the refresh would
                // otherwise see the copy held, and everyone else would sit
                // out the budget and report Timeout with a usable
                // directory to hand.
                var known = Volatile.Read(ref _lastSuccess);
                if (StillUsable(known, clock, lifetime))
                {
                    return known;
                }
                var task = lazy.Value;
                bool completed;
                try
                {
                    completed = _waits.Wait(
                        task,
                        (int)Math.Min(
                            waitBudget.TotalMilliseconds,
                            int.MaxValue),
                        stopToken);
                }
                catch (OperationCanceledException)
                {
                    completed = false;
                }
                catch (AggregateException)
                {
                    // Wait throws what a faulted task holds, before the
                    // result is ever read. The task is finished, so fall
                    // through and let ReadResult turn the fault into a
                    // failure entry rather than letting an exception out
                    // of a header decide a request.
                    completed = true;
                }
                if (completed == false)
                {
                    // The fetch is left running so that the next request
                    // from this agent finds the result.
                    return null;
                }
                var entry = ReadResult(task);
                Remember(entry);
                return Answer(entry, clock, lifetime);
            }

            /// <summary>
            /// Read the result of a fetch that has finished.
            /// </summary>
            /// <remarks>
            /// The loader turns every failure it can see into an entry, so
            /// a task that faulted means something threw where nothing was
            /// expected to, such as the clock or the logger inside the
            /// loader's own catch. Reading such a task through Result
            /// would throw an AggregateException into the pipeline, and
            /// the pipeline passes that on to the caller unless the host
            /// has turned that off, so the request would fail because of a
            /// header. Answering with a failure entry keeps the promise
            /// that whatever an agent sends, the request still completes.
            /// </remarks>
            /// <param name="task">The finished fetch.</param>
            /// <returns>The entry it produced, or a failure entry.</returns>
            private static DirectoryEntry ReadResult(
                Task<DirectoryEntry> task)
            {
                try
                {
                    return task.Result;
                }
#pragma warning disable CA1031 // Do not catch general exception types
                catch (Exception)
#pragma warning restore CA1031
                {
                    // The entry deliberately has no time, so it counts as
                    // old at once and the next request for this agent
                    // starts a fresh fetch rather than being held to the
                    // negative cache lifetime.
                    return DirectoryEntry.Failed(
                        null,
                        "the fetch did not complete");
                }
            }

            /// <summary>
            /// How long ago the entry was fetched. The longest time there
            /// is for one whose fetch did not finish.
            /// </summary>
            private static TimeSpan Age(
                DirectoryEntry entry,
                Func<long> clock)
            {
                if (entry.FetchedAt.HasValue == false)
                {
                    return TimeSpan.MaxValue;
                }
                return ElapsedTime.Of(clock() - entry.FetchedAt.Value);
            }

            /// <summary>
            /// Whether a set of keys obtained earlier may still answer a
            /// request. Keys held on to whilst a refresh keeps failing are
            /// given one further lifetime and no more. Taking a directory
            /// offline is how an agent withdraws a key that has been
            /// stolen, so keys that answer for ever after the directory
            /// stops responding would make that impossible.
            /// </summary>
            private static bool StillUsable(
                DirectoryEntry known,
                Func<long> clock,
                TimeSpan lifetime)
            {
                return known != null &&
                    Age(known, clock) < lifetime + lifetime;
            }

            /// <summary>
            /// Whether there are keys that may still answer a request.
            /// </summary>
            public bool HoldsKeys(Func<long> clock, TimeSpan lifetime) =>
                Known(clock, lifetime) != null;

            /// <summary>
            /// The last set of keys that was obtained, or null where there is
            /// none that may still answer a request.
            /// </summary>
            private DirectoryEntry Known(Func<long> clock, TimeSpan lifetime)
            {
                var known = Volatile.Read(ref _lastSuccess);
                return StillUsable(known, clock, lifetime) ? known : null;
            }

            /// <summary>
            /// Keep the last set of keys that was obtained, so that a later
            /// fetch which fails does not throw them away.
            /// </summary>
            private void Remember(DirectoryEntry entry)
            {
                if (entry.Success)
                {
                    Volatile.Write(ref _lastSuccess, entry);
                }
            }

            /// <summary>
            /// Answer a request with the entry given, falling back to the
            /// last set of keys that was obtained when the entry is a
            /// failure.
            /// </summary>
            private DirectoryEntry Answer(
                DirectoryEntry entry,
                Func<long> clock,
                TimeSpan lifetime)
            {
                if (entry.Success)
                {
                    return entry;
                }
                var known = Volatile.Read(ref _lastSuccess);
                return StillUsable(known, clock, lifetime) ? known : entry;
            }

            /// <summary>
            /// Start a fetch to take the place of the one that was observed,
            /// unless another request has.
            /// </summary>
            /// <returns>
            /// The fetch, or null where none could start. The one observed is
            /// then put back.
            /// </returns>
            private Lazy<Task<DirectoryEntry>> StartRefresh(
                Lazy<Task<DirectoryEntry>> observed,
                Func<Task<DirectoryEntry>> loader)
            {
                var replacement = new Lazy<Task<DirectoryEntry>>(loader);
                Interlocked.CompareExchange(
                    ref _current, replacement, observed);
                // Reading the value starts the fetch. Whichever thread won
                // the exchange, the current lazy is the one to start, and
                // starting one that is already running does nothing.
                var refresh = Volatile.Read(ref _current);
                if (refresh?.Value != null)
                {
                    return refresh;
                }
                Interlocked.CompareExchange(ref _current, observed, refresh);
                return null;
            }

            private static TimeSpan Shorter(
                TimeSpan lifetime,
                TimeSpan? maxAge)
            {
                if (maxAge.HasValue && maxAge.Value < lifetime)
                {
                    return maxAge.Value;
                }
                return lifetime;
            }
        }
    }
}
