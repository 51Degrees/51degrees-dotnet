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
using FiftyOne.Pipeline.Core.Attributes;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;

namespace FiftyOne.Pipeline.AgentSignature.FlowElement
{
    /// <summary>
    /// Builder for the <see cref="AgentSignatureElement"/>.
    /// </summary>
    /// <remarks>
    /// Most options can also be set from a pipeline configuration file, by
    /// naming the method without its 'Set' prefix as a build parameter, in
    /// the same way as the other elements in this repository. The client
    /// is the exception, because a configuration file holds text and there
    /// is no way to write an <see cref="HttpClient"/> as text, so
    /// <see cref="SetHttpClient(HttpClient)"/> is marked as code only.
    /// </remarks>
    public class AgentSignatureElementBuilder
    {
        private readonly ILogger<AgentSignatureData> _dataLogger;

        /// <summary>
        /// The settings being built up.
        /// </summary>
        protected AgentSignatureConfiguration Configuration { get; } =
            new AgentSignatureConfiguration();

        /// <summary>
        /// The logger factory, so that a builder deriving from this one
        /// can make the loggers the element it builds needs.
        /// </summary>
        protected ILoggerFactory LoggerFactory { get; }

        /// <summary>
        /// Construct a builder.
        /// </summary>
        /// <param name="loggerFactory">The logger factory.</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when the logger factory is null.
        /// </exception>
        public AgentSignatureElementBuilder(ILoggerFactory loggerFactory)
        {
            if (loggerFactory == null)
            {
                throw new ArgumentNullException(nameof(loggerFactory));
            }
            LoggerFactory = loggerFactory;
            _dataLogger = loggerFactory.CreateLogger<AgentSignatureData>();
        }

        /// <summary>
        /// Set the client the element fetches key directories and agent
        /// cards with. By default the element makes a client of its own and
        /// disposes it with itself. A client set here is not disposed by the
        /// element, because whoever supplied it owns it.
        /// </summary>
        /// <param name="httpClient">The client.</param>
        /// <returns>This builder.</returns>
        [CodeConfigOnly]
        public AgentSignatureElementBuilder SetHttpClient(
            HttpClient httpClient)
        {
            Configuration.HttpClient = httpClient;
            return this;
        }

        /// <summary>
        /// Set the number of key directories held in the cache.
        /// </summary>
        /// <param name="size">The number of directories.</param>
        /// <returns>This builder.</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when the size is less than one.
        /// </exception>
        [DefaultValue(Constants.DEFAULT_CACHE_SIZE)]
        public AgentSignatureElementBuilder SetCacheSize(int size)
        {
            if (size < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(size), size, Messages.ExceptionCacheSizeTooSmall);
            }
            Configuration.CacheSize = size;
            return this;
        }

        /// <summary>
        /// Set how long a fetched key directory is reused for. Once a
        /// directory is older than this, the next request that needs it
        /// starts a fresh fetch and is answered from the copy already held
        /// whilst that runs.
        /// </summary>
        /// <param name="lifetime">The period.</param>
        /// <returns>This builder.</returns>
        [DefaultValue("1.00:00:00")]
        public AgentSignatureElementBuilder SetCacheLifetime(
            TimeSpan lifetime)
        {
            Configuration.CacheLifetime =
                AgentSignatureConfiguration.CheckPeriod(
                    lifetime, nameof(lifetime));
            return this;
        }

        /// <summary>
        /// Set how long a failed fetch is remembered for, so that an outage
        /// at one agent does not cause a fetch on every request.
        /// </summary>
        /// <param name="lifetime">The period.</param>
        /// <returns>This builder.</returns>
        [DefaultValue("00:05:00")]
        public AgentSignatureElementBuilder SetNegativeCacheLifetime(
            TimeSpan lifetime)
        {
            Configuration.NegativeCacheLifetime =
                AgentSignatureConfiguration.CheckPeriod(
                    lifetime, nameof(lifetime));
            return this;
        }

        /// <summary>
        /// Set how long a request waits for a key directory fetch before it
        /// reports the Timeout status. The fetch keeps running when the
        /// budget runs out, so the next request from that agent finds the
        /// result.
        /// </summary>
        /// <param name="waitBudget">The period.</param>
        /// <returns>This builder.</returns>
        [DefaultValue("00:00:00.350")]
        public AgentSignatureElementBuilder SetWaitBudget(
            TimeSpan waitBudget)
        {
            Configuration.WaitBudget =
                AgentSignatureConfiguration.CheckPeriod(
                    waitBudget, nameof(waitBudget));
            return this;
        }

        /// <summary>
        /// Set the time limit on a single key directory fetch.
        /// </summary>
        /// <param name="fetchTimeout">The period.</param>
        /// <returns>This builder.</returns>
        [DefaultValue("00:00:05")]
        public AgentSignatureElementBuilder SetFetchTimeout(
            TimeSpan fetchTimeout)
        {
            Configuration.FetchTimeout =
                AgentSignatureConfiguration.CheckPeriod(
                    fetchTimeout, nameof(fetchTimeout));
            return this;
        }

        /// <summary>
        /// Set the tolerance on the 'created' and 'expires' signature
        /// parameters, which allows for clocks that differ a little.
        /// </summary>
        /// <param name="clockSkew">The tolerance.</param>
        /// <returns>This builder.</returns>
        [DefaultValue("00:01:00")]
        public AgentSignatureElementBuilder SetClockSkew(TimeSpan clockSkew)
        {
            Configuration.ClockSkew =
                AgentSignatureConfiguration.CheckPeriod(
                    clockSkew, nameof(clockSkew));
            return this;
        }

        /// <summary>
        /// Set the longest a signature may be valid for. A signature valid
        /// for longer than this reports Invalid with the Expired reason.
        /// Zero, the default, places no limit, because the protocol draft
        /// only recommends one.
        /// </summary>
        /// <param name="maxLifetime">The limit, or zero for no limit.</param>
        /// <returns>This builder.</returns>
        [DefaultValue("00:00:00")]
        public AgentSignatureElementBuilder SetMaxLifetime(
            TimeSpan maxLifetime)
        {
            Configuration.MaxLifetime =
                AgentSignatureConfiguration.CheckPeriod(
                    maxLifetime, nameof(maxLifetime));
            return this;
        }

        /// <summary>
        /// Add a registry of agent cards, being a text document that lists
        /// one agent card URL per line. Call this more than once to add more
        /// than one registry. No registry is read by default.
        /// </summary>
        /// <remarks>
        /// The registries are read once for the life of the process, so a
        /// registry or card that cannot be fetched at that read, for any
        /// reason including a network fault, is not tried again until the
        /// process restarts. This is unlike a key directory fetch, which is
        /// retried and recovers on its own. A missing card never changes a
        /// signature status, only the card properties reported alongside
        /// one.
        /// </remarks>
        /// <param name="url">The registry URL.</param>
        /// <returns>This builder.</returns>
        /// <exception cref="ArgumentException">
        /// Thrown when the URL is not HTTPS, carries user information or is
        /// written as a private address, which the element may not fetch.
        /// </exception>
        public AgentSignatureElementBuilder SetRegistry(string url)
        {
            if (string.IsNullOrEmpty(url) == false)
            {
                Configuration.Registries.Add(
                    AgentSignatureConfiguration.CheckRegistry(
                        url, nameof(url)));
            }
            return this;
        }

        /// <summary>
        /// Set whether evidence under the 'query' prefix is trusted to
        /// describe the request that was signed. This is off by default
        /// and MUST stay off anywhere a request can reach this Pipeline
        /// from a browser.
        /// </summary>
        /// <remarks>
        /// A web integration turns query string parameters into evidence
        /// under the 'query' prefix, so with this on, a visitor could put
        /// a signature, a host and a path in the address bar and have the
        /// element check those instead of the request that actually
        /// arrived. A signature captured from a genuine agent on any site
        /// could then be replayed and reported as Verified, which is
        /// exactly what covering the authority and the path is meant to
        /// prevent.
        /// <para>
        /// The only place this belongs is a service that receives
        /// evidence a caller's own Pipeline collected and forwarded, with
        /// the prefix taken off every key on the way, being the 51Degrees
        /// cloud service. Such a service knows it is in that position.
        /// The element cannot work it out for itself, because forwarded
        /// evidence and a typed query string look the same once they have
        /// arrived.
        /// </para>
        /// </remarks>
        /// <param name="trust">True to trust forwarded evidence.</param>
        /// <returns>This builder.</returns>
        [DefaultValue(Constants.DEFAULT_TRUST_FORWARDED_EVIDENCE)]
        public AgentSignatureElementBuilder SetTrustForwardedEvidence(
            bool trust)
        {
            Configuration.TrustForwardedEvidence = trust;
            return this;
        }

        /// <summary>
        /// Set the address of a key directory to fetch once at start up,
        /// so that the log says whether this deployment can reach the keys
        /// agents publish at all. No check is made by default.
        /// </summary>
        /// <remarks>
        /// A deployment with no outbound access answers every signed
        /// request Unverified, one request at a time, which reads as
        /// agents behaving oddly rather than as a deployment that cannot
        /// do the work. Point this at a directory that is expected to be
        /// reachable, and one line at start up says which it is. The check
        /// is made in the background, changes nothing about how requests
        /// are answered, and never stops the element being built, because
        /// an element that reached the network whilst being built would
        /// stop a site starting at all when the network was down.
        /// </remarks>
        /// <param name="url">The address, or null for no check.</param>
        /// <returns>This builder.</returns>
        public AgentSignatureElementBuilder SetReachabilityCheckUrl(
            string url)
        {
            Configuration.ReachabilityCheckUrl = url;
            return this;
        }

        /// <summary>
        /// Set whether the bare quoted string form of the 'Signature-Agent'
        /// header, which the earlier drafts used, is accepted.
        /// </summary>
        /// <param name="allow">True to accept it.</param>
        /// <returns>This builder.</returns>
        [DefaultValue(Constants.DEFAULT_ALLOW_LEGACY_SIGNATURE_AGENT)]
        public AgentSignatureElementBuilder SetAllowLegacySignatureAgent(
            bool allow)
        {
            Configuration.AllowLegacySignatureAgent = allow;
            return this;
        }

        /// <summary>
        /// Set whether a key set carried inline in a 'data:' URI is
        /// accepted. This is off by default and should stay off wherever
        /// requests arrive from the public internet. A key set sent in the
        /// header is chosen by whoever sent the request, so a signature
        /// that checks out against it shows only that the sender holds the
        /// matching private key and says nothing about which agent sent
        /// the request. Turn it on only where every caller is already
        /// trusted, such as a test harness.
        /// </summary>
        /// <param name="allow">True to accept an inline key set.</param>
        /// <returns>This builder.</returns>
        [DefaultValue(Constants.DEFAULT_ALLOW_INLINE_DIRECTORY)]
        public AgentSignatureElementBuilder SetAllowInlineDirectory(
            bool allow)
        {
            Configuration.AllowInlineDirectory = allow;
            return this;
        }

        /// <summary>
        /// Set whether keys are fetched for 'Signature-Agent' members of type
        /// 'jwks_uri' and 'cimd'. This is on by default. Turn it off so that
        /// only the well known directory address of an origin is fetched,
        /// which is the 'directory' type that agents signing today use.
        /// </summary>
        /// <remarks>
        /// A 'jwks_uri' or 'cimd' member names any HTTPS address, path and
        /// query included, chosen by whoever sent the request. A host name
        /// that resolves to an internal address passes the address checks,
        /// because the name is resolved only when the connection is made.
        /// A request of either type that is refused reads Unverified with
        /// the DirectoryUnavailable reason, and nothing is fetched.
        /// </remarks>
        /// <param name="allow">True to fetch keys for both types.</param>
        /// <returns>This builder.</returns>
        [DefaultValue(Constants.DEFAULT_ALLOW_JWKS_URI_AND_CIMD)]
        public AgentSignatureElementBuilder SetAllowJwksUriAndCimd(
            bool allow)
        {
            Configuration.AllowJwksUriAndCimd = allow;
            return this;
        }

        /// <summary>
        /// Add hosts that addresses may be fetched from, such as
        /// 'example.com'. Call this more than once to add more hosts. With
        /// no hosts added, the default, any host that passes the address
        /// checks may be fetched from.
        /// </summary>
        /// <remarks>
        /// Once a host is added, every address the element fetches must be
        /// on a host in the list, being each key directory, agent card and
        /// the 'jwks_uri' a card names, each registry and the cards it
        /// lists, and the reachability check address. So add the hosts of
        /// any registry and of the reachability check too. A host matches
        /// only exactly, ignoring case, so 'example.com' does not allow
        /// 'keys.example.com'. A request whose agent's address is on
        /// another host reads Unverified with the DirectoryUnavailable
        /// reason, and nothing is fetched. A configuration file gives the
        /// hosts as one value, separated by commas.
        /// </remarks>
        /// <param name="hosts">The host names or IP addresses.</param>
        /// <returns>This builder.</returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when the list is null.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when an entry is not a host name or IP address on its
        /// own, for example because it has a scheme, a port or a path.
        /// </exception>
        public AgentSignatureElementBuilder SetAllowedHosts(
            IList<string> hosts)
        {
            if (hosts == null)
            {
                throw new ArgumentNullException(nameof(hosts));
            }
            foreach (var host in hosts)
            {
                Configuration.AllowedHosts.Add(
                    AgentSignatureConfiguration.CheckHost(
                        host, nameof(hosts)));
            }
            return this;
        }

        /// <summary>
        /// Set how many bytes are read from a key directory, an agent card
        /// or a registry before the fetch is abandoned. The address fetched
        /// is chosen by whoever sent the request, so the limit stops one
        /// request asking the element to read an endless document.
        /// </summary>
        /// <param name="bytes">The limit.</param>
        /// <returns>This builder.</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when the limit is less than one.
        /// </exception>
        [DefaultValue(Constants.DEFAULT_MAX_RESPONSE_BYTES)]
        public AgentSignatureElementBuilder SetMaxResponseBytes(int bytes)
        {
            if (bytes < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(bytes),
                    bytes,
                    Messages.ExceptionMaxResponseBytesTooSmall);
            }
            Configuration.MaxResponseBytes = bytes;
            return this;
        }

        /// <summary>
        /// Set the source of the current time, so that a test can check
        /// signatures whose times are fixed.
        /// </summary>
        /// <param name="clock">The source of the current time.</param>
        /// <returns>This builder.</returns>
        internal AgentSignatureElementBuilder SetClock(
            Func<DateTimeOffset> clock)
        {
            Configuration.Clock = clock;
            return this;
        }

        /// <summary>
        /// Build the element.
        /// </summary>
        /// <returns>The element.</returns>
        public virtual AgentSignatureElement Build()
        {
            return new AgentSignatureElement(
                LoggerFactory.CreateLogger<AgentSignatureElement>(),
                CreateData,
                Configuration);
        }

        /// <summary>
        /// Make this element's data. A builder deriving from this one
        /// hands the same factory to whatever element it builds, so that
        /// the data type does not have to be repeated.
        /// </summary>
        /// <param name="pipeline">The pipeline the element sits in.</param>
        /// <param name="element">The element.</param>
        /// <returns>The element data.</returns>
        protected IAgentSignatureData CreateData(
            IPipeline pipeline,
            FlowElementBase<IAgentSignatureData, IElementPropertyMetaData>
                element)
        {
            return new AgentSignatureData(_dataLogger, pipeline);
        }
    }
}
