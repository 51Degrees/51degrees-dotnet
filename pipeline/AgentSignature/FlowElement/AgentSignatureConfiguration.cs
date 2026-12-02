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

using FiftyOne.Pipeline.AgentSignature.Keys;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;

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
        /// reports the Timeout status.
        /// </summary>
        public TimeSpan WaitBudget { get; set; } =
            Constants.DEFAULT_WAIT_BUDGET;

        /// <summary>
        /// The time limit on a single key directory fetch.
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
        /// </remarks>
        public bool TrustForwardedEvidence { get; set; } =
            Constants.DEFAULT_TRUST_FORWARDED_EVIDENCE;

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
        /// document listing agent card URLs.
        /// </summary>
        public IList<string> Registries { get; } = new List<string>();

        /// <summary>
        /// The number of threads the cache is built to serve at once.
        /// </summary>
        public int Concurrency { get; set; } = Environment.ProcessorCount;

        /// <summary>
        /// The source of the current time. The tests replace it so that the
        /// signatures in the standard's test vectors, whose times are fixed,
        /// can be checked whatever today's date is.
        /// </summary>
        internal Func<DateTimeOffset> Clock { get; set; } =
            () => DateTimeOffset.UtcNow;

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
        /// The registry addresses the element reads, being every one that
        /// is HTTPS, carries no user information and is not written as a
        /// private address, as every address the element fetches must be.
        /// Any other is ignored with one warning, so that an element given
        /// one is still built and works as it does with no registry.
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
                    result.Add(registry);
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
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                return uri.GetComponents(
                    UriComponents.SchemeAndServer | UriComponents.Path,
                    UriFormat.UriEscaped);
            }
            // Text that is not an address is cut the same way, at the last
            // '@' of the authority and at the first '?' or '#'.
            var end = url.IndexOfAny(new[] { '?', '#' });
            var shown = end < 0 ? url : url.Substring(0, end);
            var authority = shown.IndexOf("://", StringComparison.Ordinal);
            var start = authority < 0 ? 0 : authority + 3;
            var path = shown.IndexOf('/', start);
            var at = shown.LastIndexOf(
                '@', path < 0 ? shown.Length - 1 : path);
            if (at >= start)
            {
                shown = shown.Substring(0, start) + shown.Substring(at + 1);
            }
            return shown;
        }

        /// <summary>
        /// Replaces each period the element cannot work with, logging one
        /// warning for each. A negative period becomes its default and one
        /// longer than a year becomes a year, the longest the element
        /// allows. A configuration given straight to the element is then
        /// built, and no request reads a bad period.
        /// </summary>
        /// <param name="logger">The logger to warn through.</param>
        internal void UseAllowedPeriods(ILogger logger)
        {
            CacheLifetime = AllowedPeriod(
                CacheLifetime,
                Constants.DEFAULT_CACHE_LIFETIME,
                nameof(CacheLifetime),
                logger);
            NegativeCacheLifetime = AllowedPeriod(
                NegativeCacheLifetime,
                Constants.DEFAULT_NEGATIVE_CACHE_LIFETIME,
                nameof(NegativeCacheLifetime),
                logger);
            WaitBudget = AllowedPeriod(
                WaitBudget,
                Constants.DEFAULT_WAIT_BUDGET,
                nameof(WaitBudget),
                logger);
            FetchTimeout = AllowedPeriod(
                FetchTimeout,
                Constants.DEFAULT_FETCH_TIMEOUT,
                nameof(FetchTimeout),
                logger);
            ClockSkew = AllowedPeriod(
                ClockSkew,
                Constants.DEFAULT_CLOCK_SKEW,
                nameof(ClockSkew),
                logger);
            MaxLifetime = AllowedPeriod(
                MaxLifetime,
                Constants.DEFAULT_MAX_LIFETIME,
                nameof(MaxLifetime),
                logger);
        }

        /// <summary>
        /// The period, or with one warning the default when the period is
        /// negative and the longest allowed when it is longer than that.
        /// </summary>
        private static TimeSpan AllowedPeriod(
            TimeSpan value,
            TimeSpan defaultValue,
            string name,
            ILogger logger)
        {
            if (value >= TimeSpan.Zero && value <= Constants.MAXIMUM_PERIOD)
            {
                return value;
            }
            var used = value < TimeSpan.Zero ?
                defaultValue :
                Constants.MAXIMUM_PERIOD;
            logger.LogWarning(string.Format(
                CultureInfo.InvariantCulture,
                Messages.LogPeriodIgnored,
                name,
                value,
                Constants.MAXIMUM_PERIOD,
                used));
            return used;
        }
    }
}
