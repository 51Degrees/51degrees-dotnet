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

using FiftyOne.Pipeline.AgentSignature.Keys;
using FiftyOne.Pipeline.Core.Exceptions;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.FlowElement
{
    /// <summary>
    /// The settings the agent signature element runs with. The builder fills
    /// one of these in and hands it to the element.
    /// </summary>
    public class AgentSignatureConfiguration
    {
        /// <summary>
        /// The client the element fetches key directories and agent cards
        /// with. When this is null the element makes and owns a client of
        /// its own and disposes it with itself.
        /// </summary>
        public HttpClient HttpClient { get; set; }

        /// <summary>
        /// The number of key directories held in the cache.
        /// </summary>
        public int CacheSize { get; set; } = Constants.DEFAULT_CACHE_SIZE;

        /// <summary>
        /// How long a fetched key directory is reused for.
        /// </summary>
        public TimeSpan CacheLifetime { get; set; } =
            Constants.DEFAULT_CACHE_LIFETIME;

        /// <summary>
        /// How long a failed fetch is remembered for, so that an outage at
        /// one agent does not cause a fetch on every request.
        /// </summary>
        public TimeSpan NegativeCacheLifetime { get; set; } =
            Constants.DEFAULT_NEGATIVE_CACHE_LIFETIME;

        /// <summary>
        /// How long a request waits for a key directory fetch before it
        /// reports the Timeout status. Timeout.InfiniteTimeSpan waits with
        /// no limit.
        /// </summary>
        public TimeSpan WaitBudget { get; set; } =
            Constants.DEFAULT_WAIT_BUDGET;

        /// <summary>
        /// The number of key directory fetches the element runs at once. A
        /// request that needs another reports the Timeout status at once and
        /// starts none. A value below one counts as one.
        /// </summary>
        /// <remarks>
        /// A fetch counts until it has ended. With the element's own client
        /// it also counts until the lookup of its host name has ended, which
        /// can go on after FetchTimeout. Where FetchTimeout
        /// is Timeout.InfiniteTimeSpan, one that never ends always counts,
        /// and so does one whose HttpClient does not end a request when it is
        /// canceled. Fetches that refresh a directory the cache holds are
        /// counted on their own, up to the same number. Reads of the
        /// registries are not counted.
        /// </remarks>
        public int MaxConcurrentFetches { get; set; } =
            Constants.DEFAULT_MAX_CONCURRENT_FETCHES;

        /// <summary>
        /// The number of requests that wait at once for a key directory
        /// fetch, or for a card from a registry. Each holds its thread while
        /// it waits. Any other request goes on without waiting, as though its
        /// WaitBudget had run out, and the fetch keeps running. The default
        /// is half the number of processors, and at least two. A value below
        /// one counts as one.
        /// </summary>
        public int MaxWaitingRequests { get; set; } =
            WaitPlaces.DefaultCount;

        /// <summary>
        /// The time limit on a single fetch. Each key directory has the
        /// whole of it, as does each registry and each agent card a registry
        /// lists. An agent card that a request names shares it with the key
        /// set the card names. Within it the element's own client tries at
        /// most 8 of a host's addresses. Requests wait for a card from a
        /// registry only within this time from the start of its read.
        /// Timeout.InfiniteTimeSpan sets no limit, and then a request can use
        /// its whole WaitBudget as long as the read goes on. A registry whose
        /// fetch never ends is then not read again.
        /// </summary>
        public TimeSpan FetchTimeout { get; set; } =
            Constants.DEFAULT_FETCH_TIMEOUT;

        /// <summary>
        /// The tolerance on the 'created' and 'expires' signature
        /// parameters, which allows for clocks that differ a little.
        /// </summary>
        public TimeSpan ClockSkew { get; set; } =
            Constants.DEFAULT_CLOCK_SKEW;

        /// <summary>
        /// The longest a signature may be valid for. Zero, the default,
        /// places no limit, because the protocol draft only recommends one.
        /// </summary>
        public TimeSpan MaxLifetime { get; set; } =
            Constants.DEFAULT_MAX_LIFETIME;

        /// <summary>
        /// True when the bare quoted string form of the 'Signature-Agent'
        /// header, which the earlier drafts used, is accepted.
        /// </summary>
        public bool AllowLegacySignatureAgent { get; set; } =
            Constants.DEFAULT_ALLOW_LEGACY_SIGNATURE_AGENT;

        /// <summary>
        /// True when evidence under the 'query' prefix is trusted to
        /// describe the request that was signed. This is off by default
        /// and must stay off anywhere a request can reach this Pipeline
        /// from a browser.
        /// </summary>
        /// <remarks>
        /// A web integration turns query string parameters into evidence
        /// under the 'query' prefix, so with this on, a visitor could put
        /// a signature, a host and a path in the address bar and have the
        /// element check that instead of the request that actually
        /// arrived. A signature captured from a genuine agent on any site
        /// could then be replayed here and reported as Verified, which is
        /// exactly what covering the authority and the path is supposed to
        /// prevent.
        /// <para>
        /// The only place it belongs is a service that receives evidence
        /// a caller's own Pipeline collected and forwarded, where the
        /// prefix has been taken off every key on the way, being the
        /// 51Degrees cloud service. Such a service knows it is in that
        /// position; the element cannot work it out from the evidence,
        /// because forwarded evidence and a typed query string are
        /// indistinguishable once they arrive.
        /// </para>
        /// <para>
        /// With it on, the scheme a gateway gives in the Forwarded,
        /// X-Origin-Proto or X-Forwarded-Proto header also counts, unless
        /// <see cref="FixedScheme"/> is set. Turn it on only where the
        /// gateway sets each of the three on every request, or removes the
        /// one the sender wrote. With it off, or where no header gives a
        /// scheme, the scheme is that of the connection the request arrived
        /// on, which a web integration gives as
        /// <see cref="Core.Constants.EVIDENCE_REQUEST_SCHEME_KEY"/>.
        /// </para>
        /// </remarks>
        public bool TrustForwardedEvidence { get; set; } =
            Constants.DEFAULT_TRUST_FORWARDED_EVIDENCE;

        /// <summary>
        /// The scheme every request to the site is taken to have when a
        /// signature is checked, exactly 'http' or 'https'. Null, the
        /// default, means it is worked out for each request. The element is
        /// not built with any other value.
        /// </summary>
        /// <remarks>
        /// Set it where a gateway takes HTTPS and calls the site over HTTP,
        /// so that no header has to be trusted for the scheme. With it set,
        /// the element does not accept the scheme of the connection or the
        /// three headers a gateway can give the scheme in, because they
        /// cannot change the result. A signature that was forwarded is
        /// checked with the protocol that was forwarded with it.
        /// </remarks>
        public string FixedScheme { get; set; }

        /// <summary>
        /// The address of a key directory to fetch once at start up, so
        /// that the log says whether this deployment can reach the keys
        /// agents publish at all. Null, the default, means no check is
        /// made.
        /// </summary>
        /// <remarks>
        /// A deployment with no outbound access answers every signed
        /// request Unverified, one request at a time, which reads as
        /// agents behaving oddly rather than as a deployment that cannot
        /// do the work. The check is made in the background, changes
        /// nothing about how requests are answered and never stops the
        /// element being built.
        /// </remarks>
        public string ReachabilityCheckUrl { get; set; }

        /// <summary>
        /// True when a key set carried inline in a 'data:' URI is accepted.
        /// This is off by default, because such a key set is chosen by
        /// whoever sent the request rather than published at an address the
        /// agent controls.
        /// </summary>
        public bool AllowInlineDirectory { get; set; } =
            Constants.DEFAULT_ALLOW_INLINE_DIRECTORY;

        /// <summary>
        /// The number of bytes read from a fetched document before the
        /// fetch is abandoned.
        /// </summary>
        public int MaxResponseBytes { get; set; } =
            Constants.DEFAULT_MAX_RESPONSE_BYTES;

        /// <summary>
        /// The registries of agent cards to read, each being a text
        /// document listing agent card URLs. Each is kept for an hour and is
        /// then read again, as
        /// <see cref="AgentSignatureElementBuilder.SetRegistry"/> says.
        /// </summary>
        public IList<string> Registries { get; } = new List<string>();

        /// <summary>
        /// The number of threads the cache is built to serve at once.
        /// </summary>
        public int Concurrency { get; set; } = Environment.ProcessorCount;

        /// <summary>
        /// The source of the current time, which 'created' and 'expires' are
        /// compared with. The tests replace it so that the signatures in the
        /// standard's test vectors, whose times are fixed, can be checked
        /// whatever today's date is.
        /// </summary>
        internal Func<DateTimeOffset> Clock { get; set; } =
            () => DateTimeOffset.UtcNow;

        /// <summary>
        /// The clock that how long a key directory, an agent card, or a
        /// failed fetch is kept, and the limits on warnings, are measured
        /// on, as <see cref="WarnedItems"/> takes it. The tests replace it,
        /// on its own, so that they can move it without the current time.
        /// </summary>
        internal Func<long> Timestamp { get; set; }

        /// <summary>
        /// Makes the connections of a client the element makes for itself.
        /// The tests replace it, to answer the name lookups.
        /// </summary>
        internal CheckedConnector Connector { get; set; } =
            CheckedConnector.Default;

        /// <summary>
        /// Makes what ends a fetch of a registry or of a card it lists. The
        /// tests replace it, to have a limit run out when they say so.
        /// </summary>
        internal Func<TimeSpan, CancellationTokenSource> MakeLimit
        {
            get;
            set;
        } = time => new CancellationTokenSource(time);

        /// <summary>
        /// Starts the time that a fetch of a registry, or of a card it
        /// lists, has to end after its limit before the read ends there. The
        /// tests replace it, to have the time run out when they say so.
        /// </summary>
        internal Func<Task> FetchGrace { get; set; } =
            () => Task.Delay(TimeSpan.FromSeconds(1));

        /// <summary>
        /// Refuses a period the element cannot work with, being a negative
        /// one or one longer than a year, so that a bad setting given to a
        /// builder's setter fails there and not on the first request that
        /// reads it.
        /// </summary>
        /// <param name="value">The period.</param>
        /// <param name="name">The parameter name to report.</param>
        /// <returns>The period.</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when the period is negative or longer than a year.
        /// </exception>
        internal static TimeSpan CheckPeriod(TimeSpan value, string name)
        {
            if (value < TimeSpan.Zero ||
                value > Constants.MAXIMUM_PERIOD)
            {
                throw new ArgumentOutOfRangeException(
                    name,
                    value,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        Messages.ExceptionPeriodOutOfRange,
                        Constants.MAXIMUM_PERIOD));
            }
            return value;
        }

        /// <summary>
        /// Refuses a fixed scheme that is not exactly 'http' or 'https'.
        /// </summary>
        /// <param name="scheme">The scheme, or null for none.</param>
        /// <returns>The scheme.</returns>
        /// <exception cref="PipelineConfigurationException">
        /// Thrown when the scheme is anything else.
        /// </exception>
        internal static string CheckFixedScheme(string scheme)
        {
            if (scheme != null &&
                string.Equals(
                    scheme, "http", StringComparison.Ordinal) == false &&
                string.Equals(
                    scheme, "https", StringComparison.Ordinal) == false)
            {
                throw new PipelineConfigurationException(string.Format(
                    CultureInfo.InvariantCulture,
                    Messages.ExceptionFixedSchemeInvalid,
                    scheme));
            }
            return scheme;
        }

        /// <summary>
        /// The registry addresses the element reads, being every one that
        /// is HTTPS, carries no user information and is not written as a
        /// private address, as every address the element fetches must be.
        /// Any other is ignored with one warning, so that an element given
        /// one is still built and works as it does with no registry. An
        /// address that is there twice is read once.
        /// </summary>
        /// <param name="logger">The logger to warn through.</param>
        /// <returns>The addresses to read, in the order given.</returns>
        internal IReadOnlyList<string> RegistriesToRead(ILogger logger)
        {
            var result = new List<string>();
            foreach (var registry in Registries)
            {
                if (DirectoryFetcher.IsSafeUrl(registry))
                {
                    if (result.Contains(registry) == false)
                    {
                        result.Add(registry);
                    }
                }
                else
                {
                    logger.LogWarning(string.Format(
                        CultureInfo.InvariantCulture,
                        Messages.LogRegistryIgnored,
                        ShownAddress(registry)));
                }
            }
            return result;
        }

        /// <summary>
        /// The address as it is shown in a log, without any user
        /// information, query or fragment, which can hold credentials.
        /// </summary>
        /// <param name="url">The address as configured.</param>
        /// <returns>The address to show.</returns>
        internal static string ShownAddress(string url)
        {
            if (url == null)
            {
                return string.Empty;
            }
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp ||
                    uri.Scheme == Uri.UriSchemeHttps))
            {
                return uri.GetComponents(
                    UriComponents.SchemeAndServer | UriComponents.Path,
                    UriFormat.UriEscaped);
            }
            // Any other text is cut at the first '?' or '#'.
            // With an '@' in it, only the scheme is shown.
            if (url.IndexOf('@') >= 0)
            {
                var end = url.IndexOf("://", StringComparison.Ordinal);
                return end > 0 && Uri.CheckSchemeName(url.Substring(0, end))
                    ? url.Substring(0, end) + "://..."
                    : "...";
            }
            return DirectoryFetcher.WithoutQuery(url);
        }

        /// <summary>
        /// The longest wait Task.Wait accepts, being int.MaxValue
        /// milliseconds, about 24.8 days.
        /// </summary>
        internal static readonly TimeSpan LongestWait =
            TimeSpan.FromMilliseconds(int.MaxValue);

        /// <summary>
        /// The longest time limit a CancellationTokenSource accepts on the
        /// runtime in use. .NET 8 and later accept 4,294,967,294
        /// milliseconds, about 49.7 days. .NET Framework, which the
        /// netstandard2.0 build can run on, accepts int.MaxValue
        /// milliseconds.
        /// </summary>
        internal static readonly TimeSpan LongestFetchTimeout =
            FindLongestFetchTimeout();

        /// <summary>
        /// The largest clock skew whose ticks can be added to or taken from
        /// any time .NET holds without going past what a long holds.
        /// </summary>
        internal static readonly TimeSpan LongestClockSkew =
            TimeSpan.FromTicks(
                long.MaxValue - DateTimeOffset.MaxValue.UtcTicks);

        /// <summary>
        /// The longest cache lifetime that can be doubled, which the cache
        /// does to decide how long keys are kept whilst refreshes fail.
        /// </summary>
        internal static readonly TimeSpan LongestCacheLifetime =
            TimeSpan.FromTicks(TimeSpan.MaxValue.Ticks / 2);

        /// <summary>
        /// The cache lifetime the element uses, being
        /// <see cref="CacheLifetime"/> held to what can be doubled.
        /// </summary>
        internal TimeSpan CacheLifetimeUsed =>
            Within(CacheLifetime, LongestCacheLifetime);

        /// <summary>
        /// The wait budget the element uses. See <see cref="WaitUsed"/>.
        /// </summary>
        internal TimeSpan WaitBudgetUsed => WaitUsed(
            WaitBudget, Constants.DEFAULT_WAIT_BUDGET, LongestWait);

        /// <summary>
        /// The fetch time limit the element uses. See
        /// <see cref="WaitUsed"/>.
        /// </summary>
        internal TimeSpan FetchTimeoutUsed => WaitUsed(
            FetchTimeout, Constants.DEFAULT_FETCH_TIMEOUT, LongestFetchTimeout);

        /// <summary>
        /// The clock skew the element uses, being <see cref="ClockSkew"/>
        /// held to what the time checks can add and take away.
        /// </summary>
        internal TimeSpan ClockSkewUsed =>
            Within(ClockSkew, LongestClockSkew);

        /// <summary>
        /// Logs one warning for each period the element uses in place of
        /// the one given. Every other period is used as given. The
        /// configuration itself is not changed.
        /// </summary>
        /// <param name="logger">The logger to warn through.</param>
        internal void WarnOfPeriodsReplaced(ILogger logger)
        {
            WarnIfReplaced(
                logger, nameof(CacheLifetime), CacheLifetime, CacheLifetimeUsed);
            WarnIfReplaced(
                logger, nameof(WaitBudget), WaitBudget, WaitBudgetUsed);
            WarnIfReplaced(
                logger, nameof(FetchTimeout), FetchTimeout, FetchTimeoutUsed);
            WarnIfReplaced(
                logger, nameof(ClockSkew), ClockSkew, ClockSkewUsed);
        }

        /// <summary>
        /// A wait or time limit as the element uses it. .NET takes a wait in
        /// whole milliseconds, where -1 means no limit, so a period that is
        /// -1 ms or more once cut to whole milliseconds is used as given.
        /// One below that becomes the default, and one longer than .NET
        /// accepts becomes the longest it accepts.
        /// </summary>
        private static TimeSpan WaitUsed(
            TimeSpan value,
            TimeSpan defaultValue,
            TimeSpan longest)
        {
            if ((long)value.TotalMilliseconds < -1)
            {
                return defaultValue;
            }
            return value > longest ? longest : value;
        }

        /// <summary>
        /// The period held to between minus and plus the limit.
        /// </summary>
        private static TimeSpan Within(TimeSpan value, TimeSpan limit)
        {
            if (value > limit)
            {
                return limit;
            }
            return value < -limit ? -limit : value;
        }

        private static void WarnIfReplaced(
            ILogger logger,
            string name,
            TimeSpan value,
            TimeSpan used)
        {
            if (value == used)
            {
                return;
            }
            logger.LogWarning(string.Format(
                CultureInfo.InvariantCulture,
                value < TimeSpan.Zero && used >= TimeSpan.Zero ?
                    Messages.LogPeriodNegative :
                    Messages.LogPeriodBeyondLimit,
                name,
                value,
                used));
        }

        private static TimeSpan FindLongestFetchTimeout()
        {
            var longest = TimeSpan.FromMilliseconds(uint.MaxValue - 1.0);
            try
            {
                using (new CancellationTokenSource(longest))
                {
                    return longest;
                }
            }
            catch (ArgumentOutOfRangeException)
            {
                return LongestWait;
            }
        }
    }
}
