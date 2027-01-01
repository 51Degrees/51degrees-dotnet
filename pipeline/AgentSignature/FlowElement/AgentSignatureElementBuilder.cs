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

using FiftyOne.Pipeline.AgentSignature.Data;
using FiftyOne.Pipeline.AgentSignature.Keys;
using FiftyOne.Pipeline.Core.Attributes;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging;
using System;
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
            _dataLogger = new GuardedLogger<AgentSignatureData>(
                loggerFactory.CreateLogger<AgentSignatureData>());
        }

        /// <summary>
        /// Set the client the element fetches key directories and agent
        /// cards with. By default the element makes a client of its own and
        /// disposes it with itself. That client resolves each name once,
        /// connects only to an address the IANA Special-Purpose Address
        /// Registries do not mark as not globally reachable, follows no
        /// redirect and uses no proxy. A client set here is used as it is
        /// given, and the element still refuses such an address written in
        /// a URL before calling it. Such a client resolves names itself, so
        /// it resolves each name once, checks every address against the
        /// same rule, and connects only to a checked address, or it sends
        /// the fetches through a proxy that does. Such a client cannot
        /// tell the element that it refused a name's addresses, so the
        /// element logs that refusal as a warning, as it does an outage. A
        /// client set here is not disposed by the element, because whoever
        /// supplied it owns it.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/fbed089ddd8f5c0be09e52ff87109333ffb5b5ff/pipeline-specification/pipeline-elements/agent-signature-element.md?plain=1#L621-L633">Specification</see>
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
        /// Set the number of key directory fetches the element runs at once.
        /// A request that needs another reports the Timeout status at once
        /// and starts none, so a later request from that agent can start it.
        /// Fetches that refresh a directory the cache holds are counted on
        /// their own, up to the same number. A directory whose refresh cannot
        /// start yet still answers requests until it is twice the cache
        /// lifetime old, and then reads as one the cache does not hold.
        /// </summary>
        /// <param name="fetches">The number of fetches.</param>
        /// <returns>This builder.</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when the number is less than one.
        /// </exception>
        [DefaultValue(Constants.DEFAULT_MAX_CONCURRENT_FETCHES)]
        public AgentSignatureElementBuilder SetMaxConcurrentFetches(
            int fetches)
        {
            if (fetches < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(fetches),
                    fetches,
                    Messages.ExceptionMaxConcurrentFetchesTooSmall);
            }
            Configuration.MaxConcurrentFetches = fetches;
            return this;
        }

        /// <summary>
        /// Set the number of requests that wait at once for a key directory
        /// fetch, or for a card from a registry. Each holds its thread while
        /// it waits. Any other request goes on without waiting, as though its
        /// wait budget had run out, and the fetch keeps running. So the first
        /// request from an agent can report the Timeout status, and a later
        /// one finds the result. The default is half the number of
        /// processors, and at least two.
        /// </summary>
        /// <param name="requests">The number of requests.</param>
        /// <returns>This builder.</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when the number is less than one.
        /// </exception>
        public AgentSignatureElementBuilder SetMaxWaitingRequests(
            int requests)
        {
            if (requests < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(requests),
                    requests,
                    Messages.ExceptionMaxWaitingRequestsTooSmall);
            }
            Configuration.MaxWaitingRequests = requests;
            return this;
        }

        /// <summary>
        /// Set the time limit on a single fetch. Each key directory has the
        /// whole of it, as does each registry and each agent card a registry
        /// lists. An agent card that a request names shares it with the key
        /// set the card names. Within it the element's own client tries at
        /// most 8 of a host's addresses. Requests wait for a card from a
        /// registry only within this time from the start of its read.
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
        /// A registry and each card it lists are kept for one hour from the
        /// end of their own fetch. The registry and its cards are then read
        /// again, once a signature arrives that names a key directory or a
        /// 'jwks_uri'. One that could not be fetched is not tried again
        /// before that. A missing card never changes a signature status, only
        /// the card properties reported alongside one.
        /// <para>
        /// The read runs in the background, and a card is used as soon as it
        /// has been read. Until then the one from the read before is used. A
        /// request with neither waits within its wait budget, but only in the
        /// first fetch timeout of the read. Where two cards name the same
        /// keys, the first one listed is used, and the first registry added
        /// comes first. A read can end early, and a warning then says so.
        /// </para>
        /// <para>
        /// A URL that is not HTTPS, carries user information or is written
        /// as a private address is not read. The element is built without
        /// it and logs one warning naming it.
        /// </para>
        /// </remarks>
        /// <param name="url">The registry URL.</param>
        /// <returns>This builder.</returns>
        public AgentSignatureElementBuilder SetRegistry(string url)
        {
            if (string.IsNullOrEmpty(url) == false)
            {
                Configuration.Registries.Add(url);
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
        /// <para>
        /// With it on, the scheme a gateway gives in the Forwarded,
        /// X-Origin-Proto or X-Forwarded-Proto header also counts, unless
        /// <see cref="SetFixedScheme"/> is used. Turn it on only where the
        /// gateway sets each of the three on every request, or removes the
        /// one the sender wrote. With it off, or where no header gives a
        /// scheme, the scheme is that of the connection the request arrived
        /// on, which a web integration gives as
        /// <see cref="Core.Constants.EVIDENCE_REQUEST_SCHEME_KEY"/>.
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
        /// Set the scheme every request to the site is taken to have when a
        /// signature is checked, exactly 'http' or 'https'. None is set by
        /// default, and the scheme is worked out for each request.
        /// </summary>
        /// <remarks>
        /// Set it where a gateway takes HTTPS and calls the site over HTTP,
        /// so that no header has to be trusted for the scheme. A signature
        /// that was forwarded is checked with the protocol that was
        /// forwarded with it.
        /// </remarks>
        /// <param name="scheme">The scheme, or null for none.</param>
        /// <returns>This builder.</returns>
        /// <exception cref="PipelineConfigurationException">
        /// Thrown when the scheme is neither 'http' nor 'https'.
        /// </exception>
        public AgentSignatureElementBuilder SetFixedScheme(string scheme)
        {
            Configuration.FixedScheme =
                AgentSignatureConfiguration.CheckFixedScheme(scheme);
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
        /// signatures whose times are fixed. It does not move the clock
        /// <see cref="SetTimestamp"/> sets.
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
        /// Set the clock that how long a key directory, an agent card, or a
        /// failed fetch is kept, and the limits on warnings, are measured
        /// on, so that a test can move it.
        /// </summary>
        /// <param name="timestamp">
        /// The clock, as <see cref="Keys.WarnedItems"/> takes it.
        /// </param>
        /// <returns>This builder.</returns>
        internal AgentSignatureElementBuilder SetTimestamp(
            Func<long> timestamp)
        {
            Configuration.Timestamp = timestamp;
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
