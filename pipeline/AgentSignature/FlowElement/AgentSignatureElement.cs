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
using FiftyOne.Pipeline.AgentSignature.Keys;
using FiftyOne.Pipeline.AgentSignature.Parsing;
using FiftyOne.Pipeline.AgentSignature.Verification;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Core.TypedMap;
using FiftyOne.Pipeline.Engines.Data;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.FlowElement
{
    /// <summary>
    /// Reads the three HTTP headers an automated agent sends when it signs
    /// its request under the IETF Web Bot Auth protocol, checks the
    /// signature against the public key the agent publishes, and reports
    /// what the signature proves.
    /// </summary>
    /// <remarks>
    /// A request with no signature reports the Absent status, which is the
    /// normal case, because only a handful of agents sign today. An absent
    /// signature is never evidence against a request.
    ///
    /// A request that carries a Web Bot Auth signature, verified or not,
    /// also has IsCrawler set to true in Device Detection's Element Data,
    /// where Device Detection's Properties include IsCrawler, so the element
    /// is added to the Pipeline after Device Detection and outside any
    /// parallel group.
    /// </remarks>
    public class AgentSignatureElement :
        FlowElementBase<IAgentSignatureData, IElementPropertyMetaData>
    {
        private readonly IEvidenceKeyFilter _evidenceKeyFilter;
        private readonly IList<IElementPropertyMetaData> _properties;
        private readonly AgentSignatureConfiguration _configuration;
        // The registries the element reads, leaving out any address it does
        // not fetch.
        private readonly IReadOnlyList<string> _registries;
        private readonly HttpClient _httpClient;
        private readonly bool _ownsHttpClient;
        private readonly DirectoryCache _cache;
        private readonly DirectoryFetcher _fetcher;
        private readonly Lazy<Task<IDictionary<string, AgentCard>>>
            _cardsByKeyUrl;
        private readonly WarnedItems _sharedSecretKeysWarned;
        private readonly WarnedItems _pendingDirectoriesWarned;

        /// <summary>
        /// What writes the lines about requests, fetches and registries.
        /// </summary>
        internal GuardedLogger Lines { get; }

        /// <summary>
        /// The number of signatures carrying the Web Bot Auth tag that one
        /// request has checked. The protocol draft's reverse proxy case
        /// sends two, so three leaves room for a longer chain whilst
        /// holding the worst case cost, which is one directory wait per
        /// signature, to a few wait budgets.
        /// </summary>
        private const int MAXIMUM_SIGNATURES_CHECKED = 3;

        /// <summary>
        /// The factory handed to the flow data's GetOrAdd. Writing
        /// the method name at the call site would build a fresh delegate on
        /// every request, spending an allocation before the no signature
        /// early return, so the one delegate is made here and reused.
        /// </summary>
        private readonly Func<IPipeline, IAgentSignatureData> _createData;

        /// <summary>
        /// Construct an element.
        /// </summary>
        /// <param name="logger">The logger.</param>
        /// <param name="elementDataFactory">
        /// The factory that makes the element data.
        /// </param>
        /// <param name="configuration">
        /// The settings the element runs with.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when the configuration is null.
        /// </exception>
        /// <exception cref="PipelineConfigurationException">
        /// Thrown when the fixed scheme is neither 'http' nor 'https'.
        /// </exception>
        /// <remarks>
        /// A period the element cannot work with is replaced, for the
        /// element only, with one warning. A WaitBudget or FetchTimeout
        /// below -1 ms, counted in whole milliseconds as .NET counts it,
        /// becomes its default, and a WaitBudget, FetchTimeout, CacheLifetime or
        /// ClockSkew beyond what .NET can work with becomes the furthest
        /// it can. A registry address that is not HTTPS, carries user
        /// information or is written as a private address is ignored with
        /// one warning. The configuration itself is not changed.
        /// </remarks>
        public AgentSignatureElement(
            ILogger<AgentSignatureElement> logger,
            Func<IPipeline,
                FlowElementBase<IAgentSignatureData, IElementPropertyMetaData>,
                IAgentSignatureData> elementDataFactory,
            AgentSignatureConfiguration configuration)
            : base(
                logger == null
                    ? null
                    : new GuardedLogger<AgentSignatureElement>(logger),
                elementDataFactory)
        {
            if (configuration == null)
            {
                throw new ArgumentNullException(nameof(configuration));
            }
            AgentSignatureConfiguration.CheckFixedScheme(
                configuration.FixedScheme);
            Lines = GuardedLogger.For(Logger);
            configuration.WarnOfPeriodsReplaced(Logger);
            _configuration = configuration;
            _registries = configuration.RegistriesToRead(Logger);
            _sharedSecretKeysWarned =
                new WarnedItems(configuration.Timestamp);
            _pendingDirectoriesWarned =
                new WarnedItems(configuration.Timestamp);

            _evidenceKeyFilter = new AgentSignatureEvidenceKeyFilter(
                configuration);

            _properties = new List<IElementPropertyMetaData>()
            {
                Text(Constants.PROPERTY_STATUS),
                Text(Constants.PROPERTY_REASON),
                Text(Constants.PROPERTY_AGENT),
                Text(Constants.PROPERTY_KEY_ID),
                Text(Constants.PROPERTY_ALGORITHM),
                Time(Constants.PROPERTY_CREATED),
                Time(Constants.PROPERTY_EXPIRES),
                Text(Constants.PROPERTY_NONCE),
                Text(Constants.PROPERTY_PURPOSE),
                Text(Constants.PROPERTY_NAME),
                Text(Constants.PROPERTY_PRODUCT_TOKEN),
                Text(Constants.PROPERTY_CARD_URL),
            };

            _ownsHttpClient = configuration.HttpClient == null;
            // A client the element makes for itself does not follow
            // redirects, and connects only to an address it has checked. A
            // client supplied through the builder is used as it was given,
            // so whoever supplies one decides that for themselves.
            _httpClient = configuration.HttpClient ??
                CheckedConnector.Default.CreateClient();
            _fetcher = new DirectoryFetcher(
                _httpClient,
                Lines,
                configuration.MaxResponseBytes,
                configuration.Timestamp);
            _cache = new DirectoryCache(
                _fetcher,
                configuration.CacheSize,
                configuration.CacheLifetimeUsed,
                configuration.NegativeCacheLifetime,
                configuration.WaitBudgetUsed,
                configuration.FetchTimeoutUsed,
                configuration.Concurrency);
            // The read is queued on the thread pool. Lazy runs this inside
            // its lock, and starting a network request can block, so the
            // read starts on another thread and no request waits on the
            // lock for it.
            _cardsByKeyUrl =
                new Lazy<Task<IDictionary<string, AgentCard>>>(
                    () => Lines.StartAndWriteAfter(LoadCards));
            _createData = CreateElementData;
            StartReachabilityCheck();
        }

        /// <summary>
        /// The check made in the background, or null where no address to
        /// check has been configured. This is here so that the tests can
        /// wait for it to end.
        /// </summary>
        internal Task ReachabilityCheck { get; private set; }

        /// <summary>
        /// Where an address to check has been configured, fetch it once in
        /// the background and say plainly in the log whether this
        /// deployment can reach an agent's keys at all.
        /// </summary>
        /// <remarks>
        /// A deployment with no outbound access answers every signed
        /// request Unverified, one request at a time, which looks like
        /// agents behaving oddly rather than like a deployment that cannot
        /// work. One line at start up says which it is.
        /// <para>
        /// The check runs in the background and its outcome changes
        /// nothing. Nothing is awaited, nothing is thrown and no request
        /// waits for it, because an element that reached the network
        /// whilst being built would stop a site starting at all when the
        /// network was down.
        /// </para>
        /// </remarks>
        private void StartReachabilityCheck()
        {
            if (string.IsNullOrEmpty(_configuration.ReachabilityCheckUrl))
            {
                return;
            }
            var url = _configuration.ReachabilityCheckUrl;
            // The check writes a line of its own, so its fetcher has no
            // logger, and takes none of the warnings requests have.
            var fetcher = new DirectoryFetcher(
                _httpClient,
                null,
                _configuration.MaxResponseBytes);
            ReachabilityCheck = Task.Run(async () =>
            {
                try
                {
                    using (var source = new CancellationTokenSource(
                        _configuration.FetchTimeoutUsed))
                    {
                        var entry = await fetcher.FetchAsync(
                            url,
                            Constants.AGENT_TYPE_DIRECTORY,
                            source.Token).ConfigureAwait(false);
                        if (entry.Success)
                        {
                            Lines.Write(LogLevel.Information, string.Format(
                                CultureInfo.InvariantCulture,
                                Messages.LogReachabilityGood,
                                url));
                        }
                        else
                        {
                            Lines.Write(LogLevel.Error, string.Format(
                                CultureInfo.InvariantCulture,
                                Messages.LogReachabilityBad,
                                url,
                                entry.FailureReason ??
                                    "no reason was given"));
                        }
                    }
                }
#pragma warning disable CA1031 // Do not catch general exception types
                catch (Exception exception)
#pragma warning restore CA1031
                {
                    // The catch is deliberately broad. This runs on a
                    // thread nobody is waiting on, so anything escaping it
                    // would be an unobserved failure rather than a message
                    // to whoever is reading the log.
                    //
                    // An element disposed whilst the check was still
                    // running takes the client with it, and that is an
                    // ordinary shutdown rather than a deployment that
                    // cannot reach the keys. The line is Debug then, as every
                    // line is once the element is disposed.
                    Lines.Write(LogLevel.Error, string.Format(
                        CultureInfo.InvariantCulture,
                        Messages.LogReachabilityBad,
                        url,
                        LogText.CleanMessage(exception)));
                }
            });
        }

        /// <inheritdoc/>
        public override string ElementDataKey =>
            Constants.DEFAULT_ELEMENT_DATA_KEY;

        /// <inheritdoc/>
        public override IEvidenceKeyFilter EvidenceKeyFilter =>
            _evidenceKeyFilter;

        /// <inheritdoc/>
        public override IList<IElementPropertyMetaData> Properties =>
            _properties;

        /// <summary>
        /// The number of key directory fetches that have been started. This
        /// is here so that the tests can check that a burst of requests from
        /// one agent causes one fetch.
        /// </summary>
        internal int FetchCount => _cache.FetchCount;

        /// <inheritdoc/>
        protected override void ProcessInternal(IFlowData data)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }
            // Nearly every request has no signature at all, so test for
            // the headers before anything is parsed or allocated, with keys
            // built once. That case is answered in the request's own
            // Element Data from values that never change.
            var fromQuery = FindSource(data);
            var hasSignature = HasSignatureHeaders(data, fromQuery);

            var elementData = data.GetOrAdd(
                ElementDataKeyTyped, _createData) as AgentSignatureData;
            if (elementData == null)
            {
                return;
            }
            if (hasSignature == false)
            {
                if (WasPassedOn(data))
                {
                    ApplyPassedOn(elementData);
                }
                else
                {
                    ApplyAbsent(elementData);
                }
                return;
            }

            // Where the signature came from decides where everything else
            // comes from. A caller's own Pipeline forwards its evidence
            // with the prefix taken off, so a forwarded signature sits
            // under 'query' whilst 'header' holds the call to this server,
            // and mixing the two would check part of one request against
            // part of another. Reading only the prefix the signature came
            // from means a forwarded request whose caller sent no host or
            // no request line reports that a component was unavailable,
            // which says the check could not be made, rather than
            // reporting a mismatch, which would say the agent was lying.
            var source = fromQuery
                ? Core.Constants.EVIDENCE_QUERY_PREFIX
                : Core.Constants.EVIDENCE_HTTPHEADER_PREFIX;
            TryGetBySource(
                data,
                source,
                Constants.EVIDENCE_SIGNATURE_NAME,
                out var signatureValue);
            TryGetBySource(
                data,
                source,
                Constants.EVIDENCE_SIGNATURE_INPUT_NAME,
                out var inputValue);

            var outcome = Evaluate(
                data,
                source,
                signatureValue,
                inputValue,
                out var webBotAuth);
            Apply(outcome, elementData);

            // A request that carries a Web Bot Auth signature says it comes
            // from an agent, whether or not the signature checks out and
            // whatever its User-Agent says. Setting IsCrawler where Device
            // Detection put it lets every Flow Element after this one,
            // Human Confidence among them, see that.
            if (webBotAuth)
            {
                SetIsCrawler(data);
            }
        }

        /// <summary>
        /// Settles, as the Pipeline is built, whether the element sets
        /// IsCrawler in it, and warns once where it does not. That is where
        /// Device Detection comes after it, where another Flow Element can
        /// run beside it in a parallel group, and where Device Detection
        /// could give one Element Data instance to more than one request,
        /// as with most results caches, or cannot say whether it could, as
        /// only an Engine can. Such a Pipeline is still built, and
        /// the element still gives its own properties. An engine that is
        /// given such a cache later is warned of by the next request the
        /// element would set IsCrawler for.
        /// </summary>
        /// <remarks>
        /// A parallel group is one step of the run order, at the place it
        /// was added, and holds the members of any group inside it, so the
        /// element runs on its own where its step holds nothing else. A
        /// Pipeline of another implementation that runs Flow Elements in
        /// parallel does not say in what order, so the element does not set
        /// IsCrawler there either. There is no warning where the Pipeline
        /// has no Device Detection.
        /// </remarks>
        /// <param name="pipeline">The Pipeline the element is added to.</param>
        public override void AddPipeline(IPipeline pipeline)
        {
            base.AddPipeline(pipeline);
            if (pipeline == null)
            {
                return;
            }
            var devices = pipeline.AllFlowElements()
                .Where(IsDeviceDetection)
                .ToList();
            if (devices.Count == 0)
            {
                return;
            }
            var warning = GetPlaceWarning(pipeline.RunSteps()) ??
                (devices.All(IsCrawlerTarget.CanSayWhetherItShares)
                    ? null
                    : Messages.MessageIsCrawlerNotEngine);
            var target = warning == null
                ? new IsCrawlerTarget(pipeline, devices)
                : null;
            if (target?.SharesElementData == true)
            {
                warning = Messages.MessageIsCrawlerShared;
            }
            if (warning != null)
            {
                Logger.LogWarning(warning);
                return;
            }
            lock (_targetsLock)
            {
                _targets = _targets
                    .Concat(new[] { target })
                    .ToArray();
            }
        }

        /// <summary>
        /// The warning for the element's place in a Pipeline that has Device
        /// Detection, or null where it sets IsCrawler there.
        /// </summary>
        /// <param name="steps">
        /// The steps the Pipeline runs, or null where they are not known.
        /// </param>
        private string GetPlaceWarning(
            IReadOnlyList<IReadOnlyList<IFlowElement>> steps)
        {
            if (steps == null)
            {
                return Messages.MessageIsCrawlerOrderUnknown;
            }
            IReadOnlyList<IFlowElement> own = null;
            foreach (var step in steps)
            {
                if (own != null)
                {
                    if (step.Any(IsDeviceDetection))
                    {
                        return Messages.MessageIsCrawlerPosition;
                    }
                }
                else if (step.Any(e => ReferenceEquals(e, this)))
                {
                    own = step;
                }
            }
            if (own == null || own.Count == 1)
            {
                return null;
            }
            return own.Any(IsDeviceDetection)
                ? Messages.MessageIsCrawlerBeside
                : Messages.MessageIsCrawlerInGroup;
        }

        private static bool IsDeviceDetection(IFlowElement element) =>
            string.Equals(
                element.ElementDataKey,
                Constants.DEVICE_ELEMENT_DATA_KEY,
                StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The key of Device Detection's Element Data, built once.
        /// </summary>
        private static readonly ITypedKey<IElementData> DeviceKey =
            new TypedKey<IElementData>(Constants.DEVICE_ELEMENT_DATA_KEY);

        /// <summary>
        /// The Pipelines the element sets IsCrawler in. A Pipeline is added
        /// as it is built, by a new array, so a request reads it with no
        /// lock.
        /// </summary>
        private volatile IsCrawlerTarget[] _targets = new IsCrawlerTarget[0];

        private readonly object _targetsLock = new object();

        /// <summary>
        /// Set IsCrawler to true in Device Detection's Element Data, where
        /// Device Detection's Properties include it. Where the Pipeline has
        /// no Device Detection, or the element is in a place it does not set
        /// IsCrawler from, there is nothing to set, and that is not an
        /// error.
        /// </summary>
        /// <remarks>
        /// Where Device Detection loads its data lazily, it may still be
        /// writing on another thread, so the element waits for it as reading
        /// a property does, and writes nothing where that wait does not end
        /// in time. A cloud engine can load its Properties as it processes,
        /// so they are looked at again after the wait where they were not
        /// known before it. Whether the data is shared is looked at again too,
        /// because the engine can have been given a cache in that time.
        /// An engine and its Element Data can be the application's own, so
        /// whatever they throw here is a warning, and the request goes on.
        /// </remarks>
        /// <param name="data">The flow data.</param>
        private void SetIsCrawler(IFlowData data)
        {
            var target = FindTarget(data.Pipeline);
            if (target == null)
            {
                return;
            }
            try
            {
                SetIsCrawler(data, target);
            }
#pragma warning disable CA1031 // Do not catch general exception types
            catch (Exception exception)
#pragma warning restore CA1031
            {
                if (target.TakeNotSetWarning())
                {
                    Lines.Write(LogLevel.Warning, string.Format(
                        CultureInfo.InvariantCulture,
                        Messages.MessageIsCrawlerNotSet,
                        exception.GetType().Name));
                }
            }
        }

        private void SetIsCrawler(IFlowData data, IsCrawlerTarget target)
        {
            if (IsShared(target))
            {
                return;
            }
            var included = target.IncludesIsCrawler();
            if (included != false &&
                data.TryGetValue(DeviceKey, out var device) &&
                device != null &&
                HasFinishedWriting(device) &&
                (included ?? target.IncludesIsCrawler()) == true &&
                IsShared(target) == false)
            {
                device[Constants.PROPERTY_IS_CRAWLER] =
                    new AspectPropertyValue<bool>(true);
            }
        }

        /// <summary>
        /// Whether Device Detection could give the request's Element Data to
        /// another, which is warned of once.
        /// </summary>
        private bool IsShared(IsCrawlerTarget target)
        {
            if (target.SharesElementData == false)
            {
                return false;
            }
            if (target.TakeWarning())
            {
                Lines.Write(LogLevel.Warning, Messages.MessageIsCrawlerShared);
            }
            return true;
        }

        private IsCrawlerTarget FindTarget(IPipeline pipeline)
        {
            foreach (var target in _targets)
            {
                if (ReferenceEquals(target.Pipeline, pipeline))
                {
                    return target;
                }
            }
            return null;
        }

        /// <summary>
        /// Whether the engines that write Device Detection's Element Data
        /// have finished, waiting for those that load lazily for as long
        /// as the longest of their own property timeouts.
        /// </summary>
        /// <param name="device">Device Detection's Element Data.</param>
        /// <returns>
        /// False where a lazily loading engine has not finished in that
        /// time, or failed.
        /// </returns>
        private static bool HasFinishedWriting(IElementData device)
        {
            var aspect = device as IAspectData;
            if (aspect == null || aspect.ProcessTask == null)
            {
                return true;
            }
            var lazy = aspect.Engines
                .Where(e => e?.LazyLoadingConfiguration != null)
                .Select(e => e.LazyLoadingConfiguration)
                .ToList();
            if (lazy.Count == 0)
            {
                return true;
            }
            // -1 waits without end, as a property read with that timeout
            // does. Anything lower is not a timeout, so the wait is taken
            // as not finished, where a property read would throw.
            var timeout = lazy.Max(c => c.PropertyTimeoutMs);
            if (timeout < -1)
            {
                return false;
            }
            var tokens = lazy
                .Where(c => c.CancellationToken.HasValue)
                .Select(c => c.CancellationToken.Value)
                .ToArray();
            try
            {
                if (tokens.Length == 0)
                {
                    return aspect.ProcessTask.Wait(timeout);
                }
                using (var cancel =
                    CancellationTokenSource.CreateLinkedTokenSource(tokens))
                {
                    return aspect.ProcessTask.Wait(timeout, cancel.Token);
                }
            }
            catch (AggregateException)
            {
                return false;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        /// <summary>
        /// Whether the two headers carry a Web Bot Auth signature, being a
        /// 'Signature-Input' member whose value is an Inner List tagged
        /// web-bot-auth, and whose label is also a member of 'Signature'
        /// whose value is a Byte Sequence. Section 4.1 of RFC 9421 has a
        /// signature input be an Inner List of the covered components with
        /// the signature's parameters on it, and section 5.2 of
        /// draft-ietf-webbotauth-httpsig-protocol-01 makes the tag one of
        /// those parameters, so a bare item with the tag is not a signature
        /// input. Section 4.2 of RFC 9421 has a signature be a Byte
        /// Sequence, so a member of another type is not the signature for
        /// its label. Whether that signature checks out does not matter.
        /// </summary>
        /// <param name="input">The parsed 'Signature-Input' header.</param>
        /// <param name="signature">The parsed 'Signature' header.</param>
        /// <returns>True where at least one signature is tagged.</returns>
        private static bool CarriesWebBotAuth(
            SfDictionary input,
            SfDictionary signature)
        {
            foreach (var entry in input.Members)
            {
                if (entry.Value.IsInnerList &&
                    string.Equals(
                        entry.Value.GetQuotedStringParameter("tag"),
                        Constants.TAG_WEB_BOT_AUTH,
                        StringComparison.Ordinal) &&
                    signature.TryGetValue(entry.Key, out var member) &&
                    member.IsInnerList == false &&
                    member.Item.Value is byte[])
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Decide which prefix this request's signature arrived under, so
        /// that every part of the request is read from the same place.
        /// </summary>
        /// <remarks>
        /// A signature under the query prefix was forwarded by a caller's
        /// own Pipeline, which takes the prefix off every key it sends on,
        /// and describes the request that reached the caller. Anything
        /// under the header prefix describes the call this server
        /// received. The two are different requests, so a base built from
        /// both would be a base no agent ever signed.
        /// </remarks>
        /// <param name="data">The flow data.</param>
        /// <returns>
        /// True to read this request from the query prefix, or false to
        /// read it from the header prefix.
        /// </returns>
        private bool FindSource(IFlowData data)
        {
            // Without this, a visitor could put a signature, a host and a
            // path in the address bar of an ordinary page, have the web
            // integration turn them into evidence under the query prefix,
            // and have those checked in place of the request that
            // actually arrived. A signature captured from a genuine agent
            // anywhere could then be replayed here and reported as
            // Verified, which is what covering the authority and the path
            // exists to prevent. Only a service that knows it receives
            // forwarded evidence may turn this on, because forwarded
            // evidence and a typed query string cannot be told apart once
            // they have arrived.
            // A value with nothing in it counts as not sent.
            if (_configuration.TrustForwardedEvidence &&
                HasSignatureHeaders(data, true))
            {
                return true;
            }
            return false;
        }

        /// <summary>
        /// Whether the prefix the signature would come from carries either
        /// of the two signature headers, read with keys built once so that
        /// the test allocates nothing.
        /// </summary>
        /// <param name="data">The flow data.</param>
        /// <param name="fromQuery">
        /// True to read the query prefix, false the header prefix.
        /// </param>
        /// <returns>True where either header is present.</returns>
        private static bool HasSignatureHeaders(IFlowData data, bool fromQuery)
        {
            return HasValue(data, fromQuery
                    ? QuerySignatureKey
                    : HeaderSignatureKey) ||
                HasValue(data, fromQuery
                    ? QuerySignatureInputKey
                    : HeaderSignatureInputKey);
        }

        /// <summary>
        /// Whether a request with no signature headers has a Web Bot Auth
        /// signature under the query prefix that is not checked. The values
        /// are only searched for the tag, and never parsed.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/agent-signature-element.md#a-signature-that-was-passed-on">Specification</see>
        /// </summary>
        /// <param name="data">The flow data.</param>
        /// <returns>True where there is one.</returns>
        private bool WasPassedOn(IFlowData data)
        {
            return _configuration.TrustForwardedEvidence == false &&
                data.TryGetEvidence(QuerySignatureInputKey, out object raw) &&
                raw?.ToString().IndexOf(
                    Constants.TAG_WEB_BOT_AUTH,
                    StringComparison.Ordinal) >= 0 &&
                HasValue(data, QuerySignatureKey);
        }

        private static bool HasValue(IFlowData data, string key)
        {
            return data.TryGetEvidence(key, out object raw) &&
                IsSent(raw?.ToString());
        }

        /// <summary>
        /// Whether a signature header with this value counts as sent. RFC
        /// 9651 section 3.2 gives an empty Dictionary no field at all, so a
        /// value of nothing but the spaces and tabs a field can have at its
        /// ends is read as though the header were not there.
        /// </summary>
        /// <param name="value">The value, or null for none.</param>
        /// <returns>True where there is anything else in it.</returns>
        private static bool IsSent(string value)
        {
            if (value != null)
            {
                foreach (var character in value)
                {
                    if (character != ' ' && character != '\t')
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// The keys of the two signature headers under each prefix, built
        /// once rather than on every request, because they are read
        /// whether or not a request carries a signature at all.
        /// </summary>
        private static readonly string HeaderSignatureKey =
            Core.Constants.EVIDENCE_HTTPHEADER_PREFIX +
            Core.Constants.EVIDENCE_SEPERATOR +
            Constants.EVIDENCE_SIGNATURE_NAME;

        private static readonly string HeaderSignatureInputKey =
            Core.Constants.EVIDENCE_HTTPHEADER_PREFIX +
            Core.Constants.EVIDENCE_SEPERATOR +
            Constants.EVIDENCE_SIGNATURE_INPUT_NAME;

        private static readonly string QuerySignatureKey =
            Core.Constants.EVIDENCE_QUERY_PREFIX +
            Core.Constants.EVIDENCE_SEPERATOR +
            Constants.EVIDENCE_SIGNATURE_NAME;

        private static readonly string QuerySignatureInputKey =
            Core.Constants.EVIDENCE_QUERY_PREFIX +
            Core.Constants.EVIDENCE_SEPERATOR +
            Constants.EVIDENCE_SIGNATURE_INPUT_NAME;

        /// <summary>
        /// Read a value by name from the prefix the signature came from.
        /// </summary>
        /// <param name="data">The flow data.</param>
        /// <param name="source">The prefix to read from.</param>
        /// <param name="name">The name, with no prefix.</param>
        /// <param name="value">The value found.</param>
        /// <returns>True where that prefix carried the name.</returns>
        private static bool TryGetBySource(
            IFlowData data,
            string source,
            string name,
            out string value)
        {
            value = null;
            if (data.TryGetEvidence(
                    source + Core.Constants.EVIDENCE_SEPERATOR + name,
                    out object raw) &&
                raw != null)
            {
                value = raw.ToString();
                return true;
            }
            return false;
        }

        /// <inheritdoc/>
        protected override void ManagedResourcesCleanup()
        {
            // Before anything is stopped, so that no fetch this stops can
            // write a warning.
            Lines.Close();
            _cache.Dispose();
            if (_ownsHttpClient)
            {
                _httpClient.Dispose();
            }
        }

        /// <inheritdoc/>
        protected override void UnmanagedResourcesCleanup()
        {
        }

        private AgentSignatureOutcome Evaluate(
            IFlowData data,
            string source,
            string signatureHeader,
            string inputHeader,
            out bool webBotAuth)
        {
            var outcome = new AgentSignatureOutcome
            {
                MissingDetailMessage = Messages.NoValueDetailNotSent,
            };

            webBotAuth = false;
            var comparer = StringComparer.Ordinal;
            if (signatureHeader == null ||
                inputHeader == null ||
                StructuredFieldParser.TryParseDictionary(
                    inputHeader, comparer, out var input) == false ||
                StructuredFieldParser.TryParseDictionary(
                    signatureHeader,
                    comparer,
                    out var signature) == false)
            {
                return Fail(
                    outcome,
                    Constants.STATUS_INVALID,
                    Constants.REASON_MALFORMED,
                    Messages.NoValueDetailMalformed);
            }
            webBotAuth = CarriesWebBotAuth(input, signature);
            if (SignatureCandidate.TryBuild(
                    input, signature, out var candidates) == false)
            {
                return Fail(
                    outcome,
                    Constants.STATUS_INVALID,
                    Constants.REASON_MALFORMED,
                    Messages.NoValueDetailMalformed);
            }

            IList<SignatureAgentEntry> agents = null;
            SfDictionary agentMembers = null;
            if (TryGetBySource(
                data,
                source,
                Constants.EVIDENCE_SIGNATURE_AGENT_NAME,
                out var agentValue) &&
                IsSent(agentValue))
            {
                if (SignatureAgentEntry.TryParse(
                    agentValue,
                    _configuration.AllowLegacySignatureAgent,
                    comparer,
                    out agents,
                    out agentMembers) == false)
                {
                    return Fail(
                        outcome,
                        Constants.STATUS_INVALID,
                        Constants.REASON_MALFORMED,
                        Messages.NoValueDetailMalformed);
                }
                if (agents.Count > 0)
                {
                    outcome.Agent = agents[0].Value;
                }
            }

            // What was read above, for this request alone.
            var headers = new SignatureHeaders(
                signature, input, agentMembers);

            // Every signature carrying the Web Bot Auth tag is checked,
            // because the protocol draft has a verifier validate each one
            // independently and its reverse proxy case sends two, the
            // agent's own and the proxy's. The first that verifies answers
            // the request, and where none does the first tagged
            // signature's outcome is reported, so a request carrying one
            // signature reads exactly as before. The number checked is
            // bounded, because each one can cost a directory wait and the
            // header is written by the sender, so an unbounded loop would
            // hand the sender a way to hold a request thread through one
            // long header.
            AgentSignatureOutcome firstTagged = null;
            var checked_ = 0;
            // One wait budget for the whole request, shared by all its
            // signatures.
            var wait = new RequestWait(
                _configuration.WaitBudgetUsed, _configuration.Timestamp);
            foreach (var possible in candidates)
            {
                if (string.Equals(
                    possible.Tag,
                    Constants.TAG_WEB_BOT_AUTH,
                    StringComparison.Ordinal) == false)
                {
                    continue;
                }
                if (checked_ >= MAXIMUM_SIGNATURES_CHECKED)
                {
                    break;
                }
                checked_++;
                var attempt = new AgentSignatureOutcome
                {
                    MissingDetailMessage = Messages.NoValueDetailNotSent,
                    Agent = outcome.Agent,
                };
                var result = EvaluateCandidate(
                    data,
                    source,
                    headers,
                    possible,
                    agents,
                    attempt,
                    wait);
                if (string.Equals(
                    result.Status,
                    Constants.STATUS_VERIFIED,
                    StringComparison.Ordinal))
                {
                    ApplyRegistryCard(result, data.GetStopToken(), wait);
                    return result;
                }
                if (firstTagged == null)
                {
                    firstTagged = result;
                }
            }
            if (firstTagged != null)
            {
                ApplyRegistryCard(firstTagged, data.GetStopToken(), wait);
                return firstTagged;
            }
            return Fail(
                outcome,
                Constants.STATUS_INVALID,
                Constants.REASON_TAG_MISMATCH,
                Messages.NoValueDetailWrongTag);
        }

        /// <summary>
        /// Take one signature through the checks of the decision table,
        /// from its parameters to the check against the key the agent
        /// publishes.
        /// </summary>
        /// <param name="data">The flow data the evidence is read from.</param>
        /// <param name="source">
        /// The evidence prefix this request's signature arrived under,
        /// which every other part of the request is read from too.
        /// </param>
        /// <param name="headers">
        /// The signature headers of this request, already read.
        /// </param>
        /// <param name="candidate">The signature being checked.</param>
        /// <param name="agents">
        /// The 'Signature-Agent' members the request carried, or null when
        /// the header was not sent.
        /// </param>
        /// <param name="outcome">The outcome being filled in.</param>
        /// <param name="wait">
        /// The request's one wait budget, shared by every signature it
        /// carries.
        /// </param>
        /// <returns>The outcome.</returns>
        private AgentSignatureOutcome EvaluateCandidate(
            IFlowData data,
            string source,
            in SignatureHeaders headers,
            SignatureCandidate candidate,
            IList<SignatureAgentEntry> agents,
            AgentSignatureOutcome outcome,
            RequestWait wait)
        {
            outcome.KeyId = candidate.KeyId;
            outcome.Nonce = candidate.Nonce;
            outcome.Algorithm = candidate.Algorithm;
            // RFC 9421 section 2 has each component identifier occur
            // only once in a list of covered components, so a list that
            // repeats one breaks the standard, and the signature is not
            // checked any further.
            if (SignatureBase.HasRepeatedIdentifier(
                candidate.CoveredComponents))
            {
                return Fail(
                    outcome,
                    Constants.STATUS_INVALID,
                    Constants.REASON_MALFORMED,
                    Messages.NoValueDetailMalformed);
            }
            // A 'created' or 'expires' outside the range of times the
            // framework can hold is not a time at all, so the signature
            // parameters cannot be read. Carrying such a value forward as
            // the earliest time there is would make a signature claiming a
            // created far in the future read as one made long ago, and it
            // would then pass the check below rather than failing it.
            if (candidate.Created.HasValue)
            {
                if (TryFromUnixSeconds(
                    candidate.Created.Value, out var created) == false)
                {
                    return Fail(
                        outcome,
                        Constants.STATUS_INVALID,
                        Constants.REASON_MALFORMED,
                        Messages.NoValueDetailMalformed);
                }
                outcome.Created = created;
            }
            if (candidate.Expires.HasValue)
            {
                if (TryFromUnixSeconds(
                    candidate.Expires.Value, out var expires) == false)
                {
                    return Fail(
                        outcome,
                        Constants.STATUS_INVALID,
                        Constants.REASON_MALFORMED,
                        Messages.NoValueDetailMalformed);
                }
                outcome.Expires = expires;
            }

            if (candidate.Created.HasValue == false ||
                candidate.Expires.HasValue == false ||
                string.IsNullOrEmpty(candidate.KeyId))
            {
                return Fail(
                    outcome,
                    Constants.STATUS_INVALID,
                    Constants.REASON_MISSING_PARAMETER,
                    Messages.NoValueDetailNotSent);
            }

            var timeFailure = CheckTimes(outcome);
            if (timeFailure != null)
            {
                return Fail(
                    outcome,
                    Constants.STATUS_INVALID,
                    timeFailure,
                    Messages.NoValueDetailNotSent);
            }

            var agent = FindAgent(candidate, agents);
            if (agent == null)
            {
                return Fail(
                    outcome,
                    Constants.STATUS_UNVERIFIED,
                    Constants.REASON_NO_AGENT,
                    Messages.NoValueDetailNoAgent);
            }
            outcome.Agent = agent.Value;

            // A key set carried in the header is chosen by whoever sent
            // the request, so a signature that checks out against it shows
            // only that the sender holds the matching private key. That is
            // not what this element reports, so the key set is refused
            // unless the caller has said their traffic is already trusted.
            if (agent.InlineDirectory != null &&
                _configuration.AllowInlineDirectory == false)
            {
                return Fail(
                    outcome,
                    Constants.STATUS_UNVERIFIED,
                    Constants.REASON_INLINE_DIRECTORY,
                    Messages.NoValueDetailInlineDirectory);
            }

            // The protocol draft has an agent cover '@authority' or
            // '@target-uri', so that the signature says something about
            // the request it arrived on. A signature covering neither
            // would check out just as well against a request to any other
            // site, so one captured anywhere could be replayed here.
            if (CoversTheRequest(candidate) == false)
            {
                return Fail(
                    outcome,
                    Constants.STATUS_INVALID,
                    Constants.REASON_UNBOUND_SIGNATURE,
                    Messages.NoValueDetailUnbound);
            }

            var resolver = new FlowDataComponentResolver(
                data, source, headers, _configuration);
            if (SignatureBase.TryBuild(
                candidate.CoveredComponents,
                candidate.SignatureParams,
                resolver,
                out var signatureBase,
                out var tooLarge) == false)
            {
                if (tooLarge)
                {
                    return Fail(
                        outcome,
                        Constants.STATUS_UNVERIFIED,
                        Constants.REASON_BASE_TOO_LARGE,
                        Messages.NoValueDetailNotSent);
                }
                return Fail(
                    outcome,
                    Constants.STATUS_UNVERIFIED,
                    Constants.REASON_COMPONENT_UNAVAILABLE,
                    Messages.NoValueDetailNotSent);
            }

            var lookup = _cache.Lookup(
                agent,
                data.GetStopToken(),
                wait.Remaining(),
                out var entry,
                text => ErrorLog.TextOf(this, text, data));
            if (lookup == DirectoryLookupOutcome.Pending)
            {
                LogDirectoryPending(agent.KeyUrl, wait.Waited(), data);
                return Fail(
                    outcome,
                    Constants.STATUS_TIMEOUT,
                    Constants.REASON_DIRECTORY_PENDING,
                    Messages.NoValueDetailNotSent);
            }
            if (entry.Success == false)
            {
                return Fail(
                    outcome,
                    Constants.STATUS_UNVERIFIED,
                    Constants.REASON_DIRECTORY_UNAVAILABLE,
                    Messages.NoValueDetailNotSent);
            }

            outcome.DirectoryWasRead = true;
            outcome.Purpose = entry.Directory.Purpose;
            if (entry.Card != null)
            {
                ApplyCard(outcome, entry.Card);
            }
            else if (_registries.Count > 0 && agent.KeyUrl != null)
            {
                // The registries start to load now, in the background, and
                // the request waits for them only once every signature has
                // had its key directory.
                outcome.RegistryKeyUrl = agent.KeyUrl;
                _ = _cardsByKeyUrl.Value;
            }

            var key = entry.Directory.FindKey(candidate.KeyId);
            if (key == null)
            {
                return Fail(
                    outcome,
                    Constants.STATUS_INVALID,
                    Constants.REASON_UNKNOWN_KEY,
                    Messages.NoValueDetailNotSent);
            }
            if (key.IsValidAt(outcome.Created.Value) == false)
            {
                return Fail(
                    outcome,
                    Constants.STATUS_INVALID,
                    Constants.REASON_KEY_EXPIRED,
                    Messages.NoValueDetailNotSent);
            }

            var algorithm = SignatureVerifier.ResolveAlgorithm(
                key, candidate.Algorithm);
            outcome.Algorithm = algorithm.Name;
            if (algorithm.Supported == false)
            {
                ReportUnsupportedAlgorithm(
                    algorithm.Name, candidate.KeyId, data);
                return Fail(
                    outcome,
                    Constants.STATUS_UNVERIFIED,
                    Constants.REASON_UNSUPPORTED_ALGORITHM,
                    Messages.NoValueDetailNotSent);
            }

            if (SignatureVerifier.Verify(
                algorithm.Name,
                key,
                Encoding.ASCII.GetBytes(signatureBase),
                candidate.Signature) == false)
            {
                // The evidence does not say whether a target with an empty
                // query ended in a '?', and RFC 3986 section 6.2.3 has the
                // two be different addresses. So a signature that matches
                // only with the '?' covers a part of the request that
                // cannot be rebuilt. A base that would pass the limit with
                // it is not built, so whether the signature matches then is
                // not known, and the answer is the same.
                if (resolver.QueryOfTargetUriIsEmpty)
                {
                    resolver.EndTargetUriWithQuestionMark = true;
                    if (SignatureBase.TryBuild(
                            candidate.CoveredComponents,
                            candidate.SignatureParams,
                            resolver,
                            out signatureBase) == false ||
                        SignatureVerifier.Verify(
                            algorithm.Name,
                            key,
                            Encoding.ASCII.GetBytes(signatureBase),
                            candidate.Signature))
                    {
                        return Fail(
                            outcome,
                            Constants.STATUS_UNVERIFIED,
                            Constants.REASON_COMPONENT_UNAVAILABLE,
                            Messages.NoValueDetailNotSent);
                    }
                }
                return Fail(
                    outcome,
                    Constants.STATUS_INVALID,
                    Constants.REASON_SIGNATURE_MISMATCH,
                    Messages.NoValueDetailNotSent);
            }

            outcome.Status = Constants.STATUS_VERIFIED;
            outcome.Reason = Constants.REASON_VERIFIED;
            return outcome;
        }

        private string CheckTimes(AgentSignatureOutcome outcome)
        {
            // The comparisons are made on ticks rather than on whole
            // DateTimeOffset values. A signature may claim a 'created' or
            // an 'expires' far outside the range the framework can hold,
            // which arrives here as the smallest or largest value it can
            // hold, and adding or subtracting the skew from either of
            // those throws. The skew used is held to a range that keeps
            // the arithmetic below inside what a long can carry, and the
            // difference of two times always fits.
            var now = _configuration.Clock().UtcTicks;
            var skew = _configuration.ClockSkewUsed.Ticks;
            var created = outcome.Created.Value.UtcTicks;
            var expires = outcome.Expires.Value.UtcTicks;
            if (created - skew > now)
            {
                return Constants.REASON_NOT_YET_VALID;
            }
            if (expires + skew < now)
            {
                return Constants.REASON_EXPIRED;
            }
            if (_configuration.MaxLifetime > TimeSpan.Zero &&
                expires - created > _configuration.MaxLifetime.Ticks)
            {
                return Constants.REASON_EXPIRED;
            }
            return null;
        }

        /// <summary>
        /// Whether the signature covers something that ties it to the
        /// request it arrived on. The protocol draft has an agent cover
        /// '\@authority' or '\@target-uri', and a signature covering neither
        /// would check out against a request sent to any other site, so
        /// one captured elsewhere could be replayed here.
        /// </summary>
        /// <param name="candidate">The signature being read.</param>
        /// <returns>True when the signature is tied to the request.</returns>
        private static bool CoversTheRequest(SignatureCandidate candidate)
        {
            foreach (var component in candidate.CoveredComponents)
            {
                if (component.Value is string name &&
                    (string.Equals(
                        name, "@authority", StringComparison.Ordinal) ||
                    string.Equals(
                        name, "@target-uri", StringComparison.Ordinal)))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Find the 'Signature-Agent' member that the signature covers. A
        /// member the signature does not cover says nothing about the agent,
        /// because anyone can add a header to a request, so a signature that
        /// covers none is treated as naming no agent at all.
        /// </summary>
        private static SignatureAgentEntry FindAgent(
            SignatureCandidate candidate,
            IList<SignatureAgentEntry> agents)
        {
            if (agents == null || agents.Count == 0)
            {
                return null;
            }
            foreach (var component in candidate.CoveredComponents)
            {
                if ((component.Value is string name) == false ||
                    string.Equals(
                        name,
                        "signature-agent",
                        StringComparison.Ordinal) == false)
                {
                    continue;
                }
                // RFC 9421 section 2.1.2 gives 'key' "as a String value",
                // so a key written as a Token names no agent.
                var label = component.GetQuotedStringParameter("key");
                if (label == null && component.TryGetParameter("key", out _))
                {
                    return null;
                }
                if (label == null)
                {
                    // The whole header is covered, so it has to name one
                    // agent for there to be no doubt which one signed.
                    return agents.Count == 1 ? agents[0] : null;
                }
                foreach (var agent in agents)
                {
                    if (string.Equals(
                        agent.Label, label, StringComparison.Ordinal))
                    {
                        return agent;
                    }
                }
                return null;
            }
            return null;
        }

        /// <summary>
        /// Look for the reported outcome's agent card in the configured
        /// registries, with what is left of the request's wait budget. The
        /// signature's status is already decided, and stands whether or not
        /// the card arrives.
        /// </summary>
        private void ApplyRegistryCard(
            AgentSignatureOutcome outcome,
            CancellationToken stopToken,
            RequestWait wait)
        {
            if (outcome.RegistryKeyUrl == null)
            {
                return;
            }
            var card = FindCardInRegistries(
                outcome.RegistryKeyUrl, stopToken, wait);
            if (card != null)
            {
                ApplyCard(outcome, card);
            }
        }

        private static void ApplyCard(
            AgentSignatureOutcome outcome,
            AgentCard card)
        {
            outcome.Name = card.ClientName;
            outcome.ProductToken = card.ProductToken;
            outcome.CardUrl = card.ClientId;
            if (string.IsNullOrEmpty(outcome.Purpose))
            {
                outcome.Purpose = card.Purpose;
            }
        }

        private AgentCard FindCardInRegistries(
            string keyUrl,
            CancellationToken stopToken,
            RequestWait wait)
        {
            try
            {
                var task = _cardsByKeyUrl.Value;
                // The registries are read once, in the background. A
                // request that arrives before that finishes simply gets no
                // agent card, because a card never changes whether a
                // signature is valid. The stop token is honoured here as
                // it is on the directory wait, so a request whose caller
                // has already gone does not sit out the budget.
                if (task.Wait(
                    (int)wait.Remaining().TotalMilliseconds,
                    stopToken) == false)
                {
                    return null;
                }
                return task.Result.TryGetValue(keyUrl, out var card)
                    ? card
                    : null;
            }
#pragma warning disable CA1031 // Do not catch general exception types
            catch (Exception)
#pragma warning restore CA1031
            {
                // An agent card only adds description to a result that is
                // already decided, so nothing here is worth failing a
                // request for, whether the wait was cancelled or the load
                // threw where it was not expected to.
                return null;
            }
        }

        private async Task<IDictionary<string, AgentCard>> LoadCards(
            LaterLines lines)
        {
            var fetcher = _fetcher.With(lines);
            var result = new Dictionary<string, AgentCard>(
                StringComparer.Ordinal);
            try
            {
                using (var source = new CancellationTokenSource(
                    _configuration.FetchTimeoutUsed))
                {
                    // The whole load shares one time limit, and the cards
                    // are fetched one after another, so both loops stop
                    // once it runs out. Without the checks every card left
                    // in a long registry would still be asked for with a
                    // token that has already fired, throwing and being
                    // logged once each for no result.
                    foreach (var registry in _registries)
                    {
                        if (source.Token.IsCancellationRequested)
                        {
                            fetcher.LogRegistryFailure(
                                registry,
                                "the time limit ran out before it was " +
                                    "reached");
                            continue;
                        }
                        var cardUrls = await fetcher
                            .FetchRegistryAsync(registry, source.Token)
                            .ConfigureAwait(false);
                        var read = 0;
                        foreach (var cardUrl in cardUrls)
                        {
                            if (source.Token.IsCancellationRequested)
                            {
                                break;
                            }
                            var card = await fetcher
                                .FetchCardAsync(cardUrl, source.Token)
                                .ConfigureAwait(false);
                            // One that came after the limit is left out,
                            // however well it was read.
                            if (card == null ||
                                source.Token.IsCancellationRequested)
                            {
                                continue;
                            }
                            read++;
                            if (string.IsNullOrEmpty(card.JwksUri) == false)
                            {
                                result[card.JwksUri] = card;
                            }
                        }
                        // A card there was no time left for counts as one
                        // that could not be read, and has no other line.
                        if (read < cardUrls.Count)
                        {
                            lines.Write(LogLevel.Warning, string.Format(
                                CultureInfo.InvariantCulture,
                                Messages.LogRegistryCardsNotRead,
                                cardUrls.Count - read,
                                cardUrls.Count,
                                Shown(registry)));
                        }
                        // The next registry can take all the time there is
                        // left, and its lines have nothing to do with these.
                        lines.WriteAll();
                    }
                }
            }
#pragma warning disable CA1031 // Do not catch general exception types
            catch (Exception exception)
#pragma warning restore CA1031
            {
                // The catch is deliberately broad, for the same reason as the
                // one in the directory cache. A request reads this task with
                // Result, and an agent card never changes whether a signature
                // is valid, so a registry that cannot be read must cost the
                // request nothing more than the card properties. The fetcher
                // returns every failure as a result. This is for a failure
                // outside the fetches, which ends the read.
                lines.Write(LogLevel.Warning, string.Format(
                    CultureInfo.InvariantCulture,
                    Messages.LogRegistryFetchFailed,
                    string.Join(", ", _registries.Select(Shown)),
                    DirectoryFetcher.KindOf(exception)));
            }
            return result;
        }

        private static AgentSignatureOutcome Fail(
            AgentSignatureOutcome outcome,
            string status,
            string reason,
            string missingDetailMessage)
        {
            outcome.Status = status;
            outcome.Reason = reason;
            outcome.MissingDetailMessage = missingDetailMessage;
            return outcome;
        }

        /// <summary>
        /// Read a signature time, given as a count of seconds since the
        /// start of 1970.
        /// </summary>
        /// <param name="seconds">The count of seconds.</param>
        /// <param name="value">The time.</param>
        /// <returns>
        /// False when the count names a time outside the range the
        /// framework can hold, which the caller reports as a signature it
        /// could not read.
        /// </returns>
        private static bool TryFromUnixSeconds(
            long seconds,
            out DateTimeOffset value)
        {
            try
            {
                value = DateTimeOffset.FromUnixTimeSeconds(seconds);
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                value = default;
                return false;
            }
        }

        private void ReportUnsupportedAlgorithm(
            string algorithm, string keyId, IFlowData data)
        {
            if (string.Equals(
                    algorithm,
                    Constants.ALGORITHM_HMAC_SHA256,
                    StringComparison.Ordinal) == false)
            {
                return;
            }
            // A shared secret arriving from an agent points at a
            // misconfigured agent, which is worth an operator's eye, but
            // only once for each key in a period rather than on every
            // request. The others are Debug.
            Lines.WriteOnce(
                _sharedSecretKeysWarned,
                keyId,
                () => string.Format(
                    CultureInfo.InvariantCulture,
                    Messages.LogSharedSecretAlgorithm,
                    algorithm,
                    Shown(keyId, data)));
        }

        /// <summary>
        /// What a line shows for text a request sent: the text as the Flow
        /// Elements of the Pipeline give it, then cleaned and shortened.
        /// </summary>
        private string Shown(string text, IFlowData data) =>
            LogText.CleanQuoted(ErrorLog.TextOf(this, text, data));

        /// <summary>
        /// What a line shows for the address of a registry, which leaves out
        /// its query and fragment.
        /// </summary>
        private static string Shown(string registry) =>
            LogText.CleanQuoted(DirectoryFetcher.WithoutQuery(registry));

        private void LogDirectoryPending(
            string keyUrl, TimeSpan? waited, IFlowData data)
        {
            // The first Timeout for each directory in a period is written at
            // Warning, and every one after that at Debug.
            Lines.WriteOnce(
                _pendingDirectoriesWarned,
                keyUrl,
                () => waited.HasValue
                    ? string.Format(
                        CultureInfo.InvariantCulture,
                        Messages.LogDirectoryPending,
                        Shown(keyUrl, data),
                        Math.Round(waited.Value.TotalMilliseconds))
                    : string.Format(
                        CultureInfo.InvariantCulture,
                        Messages.LogDirectoryPendingNoLimit,
                        Shown(keyUrl, data)));
        }

        private static void ApplyAbsent(AgentSignatureData elementData)
        {
            elementData.AgentSignature = SharedValues.StatusAbsent;
            elementData.AgentSignatureReason = SharedValues.ReasonNoSignature;
            elementData.AgentSignatureAgent = SharedValues.AbsentText;
            elementData.AgentSignatureKeyId = SharedValues.AbsentText;
            elementData.AgentSignatureAlgorithm = SharedValues.AbsentText;
            elementData.AgentSignatureCreated = SharedValues.AbsentTime;
            elementData.AgentSignatureExpires = SharedValues.AbsentTime;
            elementData.AgentSignatureNonce = SharedValues.AbsentText;
            elementData.AgentSignaturePurpose = SharedValues.PurposeNotRead;
            elementData.AgentSignatureName = SharedValues.NoCard;
            elementData.AgentSignatureProductToken = SharedValues.NoCard;
            elementData.AgentSignatureCardUrl = SharedValues.NoCard;
        }

        /// <summary>
        /// Fills the Element Data for a signature that was passed on and is
        /// not checked, from values that never change.
        /// </summary>
        /// <param name="elementData">The data to fill.</param>
        private static void ApplyPassedOn(AgentSignatureData elementData)
        {
            elementData.AgentSignature = SharedValues.StatusUnverified;
            elementData.AgentSignatureReason =
                SharedValues.ReasonForwardedNotTrusted;
            elementData.AgentSignatureAgent = SharedValues.PassedOnText;
            elementData.AgentSignatureKeyId = SharedValues.PassedOnText;
            elementData.AgentSignatureAlgorithm = SharedValues.PassedOnText;
            elementData.AgentSignatureCreated = SharedValues.PassedOnTime;
            elementData.AgentSignatureExpires = SharedValues.PassedOnTime;
            elementData.AgentSignatureNonce = SharedValues.PassedOnText;
            elementData.AgentSignaturePurpose = SharedValues.PurposeNotRead;
            elementData.AgentSignatureName = SharedValues.NoCard;
            elementData.AgentSignatureProductToken = SharedValues.NoCard;
            elementData.AgentSignatureCardUrl = SharedValues.NoCard;
        }

        private static void Apply(
            AgentSignatureOutcome outcome,
            AgentSignatureData elementData)
        {
            var missing = outcome.MissingDetailMessage;
            elementData.AgentSignature =
                new AspectPropertyValue<string>(outcome.Status);
            elementData.AgentSignatureReason =
                new AspectPropertyValue<string>(outcome.Reason);
            elementData.AgentSignatureAgent = Text(outcome.Agent, missing);
            elementData.AgentSignatureKeyId = Text(outcome.KeyId, missing);
            elementData.AgentSignatureAlgorithm =
                Text(outcome.Algorithm, missing);
            elementData.AgentSignatureCreated =
                Time(outcome.Created, missing);
            elementData.AgentSignatureExpires =
                Time(outcome.Expires, missing);
            elementData.AgentSignatureNonce = Text(outcome.Nonce, missing);
            elementData.AgentSignaturePurpose = string.IsNullOrEmpty(
                outcome.Purpose)
                ? (outcome.DirectoryWasRead
                    ? SharedValues.PurposeNotStated
                    : SharedValues.PurposeNotRead)
                : new AspectPropertyValue<string>(outcome.Purpose);
            elementData.AgentSignatureName = Card(outcome.Name);
            elementData.AgentSignatureProductToken =
                Card(outcome.ProductToken);
            elementData.AgentSignatureCardUrl = Card(outcome.CardUrl);
        }

        private static IAspectPropertyValue<string> Text(
            string value,
            string missingMessage)
        {
            return string.IsNullOrEmpty(value)
                ? SharedValues.NoText(missingMessage)
                : new AspectPropertyValue<string>(value);
        }

        private static IAspectPropertyValue<DateTimeOffset> Time(
            DateTimeOffset? value,
            string missingMessage)
        {
            return value.HasValue
                ? new AspectPropertyValue<DateTimeOffset>(value.Value)
                : SharedValues.NoTime(missingMessage);
        }

        private static IAspectPropertyValue<string> Card(string value)
        {
            return string.IsNullOrEmpty(value)
                ? SharedValues.NoCard
                : new AspectPropertyValue<string>(value);
        }

        private IElementPropertyMetaData Text(string name)
        {
            return new ElementPropertyMetaData(
                this, name, typeof(IAspectPropertyValue<string>), true);
        }

        private IElementPropertyMetaData Time(string name)
        {
            return new ElementPropertyMetaData(
                this,
                name,
                typeof(IAspectPropertyValue<DateTimeOffset>),
                true);
        }

        /// <summary>
        /// The three signature headers of one request as they were read.
        /// </summary>
        private readonly struct SignatureHeaders
        {
            /// <summary>
            /// Constructor
            /// </summary>
            /// <param name="signature">The 'Signature' header.</param>
            /// <param name="signatureInput">
            /// The 'Signature-Input' header.
            /// </param>
            /// <param name="signatureAgent">
            /// The 'Signature-Agent' header, or null where there is none or
            /// it is not a dictionary.
            /// </param>
            public SignatureHeaders(
                SfDictionary signature,
                SfDictionary signatureInput,
                SfDictionary signatureAgent)
            {
                Signature = signature;
                SignatureInput = signatureInput;
                SignatureAgent = signatureAgent;
            }

            public SfDictionary Signature { get; }

            public SfDictionary SignatureInput { get; }

            public SfDictionary SignatureAgent { get; }
        }

        /// <summary>
        /// Rebuilds the covered components of a request signature from the
        /// evidence the pipeline holds.
        /// </summary>
        /// <remarks>
        /// A header the element accepts is read from the evidence. A
        /// signature covering any other header cannot be rebuilt, and that
        /// header is not read from other evidence or from the web request
        /// a web integration adds as
        /// <see cref="Core.Constants.EVIDENCE_HTTPREQUEST_KEY"/>, because a
        /// header outside the accepted evidence is outside the cache keys,
        /// the ETag and the Vary header. The
        /// derived components are built from the accepted headers and from
        /// the request line, being the method, the path and the query
        /// string. Where an integration supplies no request line, a
        /// signature covering '\@target-uri', '\@method', '\@path' or
        /// '\@query' cannot be rebuilt and reads Unverified with the
        /// ComponentUnavailable reason.
        /// One scheme decides '\@scheme', the default port in '\@authority'
        /// and the start of '\@target-uri', see <see cref="ReadScheme"/>.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/agent-signature-element.md#rebuilding-the-signature-base">Specification</see>
        /// </remarks>
        private sealed class FlowDataComponentResolver : IComponentResolver
        {
            /// <summary>
            /// The headers the element accepts as evidence, being the
            /// header names among the eight published keys.
            /// </summary>
            private static readonly string[] AcceptedHeaderNames =
            {
                "signature",
                "signature-input",
                "signature-agent",
                "host",
                "protocol",
            };

            private const int SignatureHeader = 0;

            private const int SignatureInputHeader = 1;

            private const int SignatureAgentHeader = 2;

            /// <summary>
            /// How many of the accepted headers are dictionaries, which
            /// are the first ones.
            /// </summary>
            private const int DictionaryHeaders = 3;

            private readonly IFlowData _data;

            private readonly string _source;

            private readonly SignatureHeaders _headers;

            /// <summary>
            /// The value of each accepted header that a component covers
            /// whole, in the order of <see cref="AcceptedHeaderNames"/>,
            /// or null until there is one.
            /// </summary>
            private string[] _wholeHeaders;

            /// <summary>
            /// True once '\@target-uri' was built for a request whose query
            /// is empty in the evidence.
            /// </summary>
            public bool QueryOfTargetUriIsEmpty { get; private set; }

            /// <summary>
            /// True to end '\@target-uri' with a '?' where the query is
            /// empty.
            /// </summary>
            public bool EndTargetUriWithQuestionMark { get; set; }

            private readonly AgentSignatureConfiguration _configuration;

            private string _scheme;

            private bool _schemeRead;

            public FlowDataComponentResolver(
                IFlowData data,
                string source,
                in SignatureHeaders headers,
                AgentSignatureConfiguration configuration)
            {
                _data = data;
                _source = source;
                _headers = headers;
                _configuration = configuration;
            }

            public bool TryResolve(
                string name,
                SfItem component,
                out string value)
            {
                value = null;
                if (name.Length == 0)
                {
                    return false;
                }
                // RFC 9421 section 2.5 has a component with a parameter that
                // is not known, or does not apply to it, not be rebuilt.
                // The one parameter this element rebuilds a component with
                // is 'key', which applies to a header that is a dictionary.
                var header = IndexOfAcceptedHeader(name);
                if (SignatureBase.HasNoParameterBut(
                    component,
                    header < DictionaryHeaders && header >= 0
                        ? "key" : null) == false)
                {
                    return false;
                }
                if (name[0] == '@')
                {
                    return TryResolveDerived(name, out value);
                }
                if (header < 0)
                {
                    return false;
                }
                // RFC 9421 section 2.1.2 gives 'key' "as a String value",
                // so a key written as a Token names no member to rebuild.
                var label = component.GetQuotedStringParameter("key");
                if (label != null)
                {
                    return TryResolveDictionaryMember(
                        header, label, out value);
                }
                if (component.TryGetParameter("key", out _))
                {
                    return false;
                }
                return TryGetWholeHeader(header, out value);
            }

            /// <summary>
            /// The value of an accepted header without the white space
            /// around it.
            /// </summary>
            private bool TryGetWholeHeader(int header, out string value)
            {
                value = _wholeHeaders?[header];
                if (value == null)
                {
                    if (GetHeader(
                        AcceptedHeaderNames[header], out var sent) == false)
                    {
                        return false;
                    }
                    value = SignatureBase.TrimHeader(sent);
                    if (_wholeHeaders == null)
                    {
                        _wholeHeaders = new string[AcceptedHeaderNames.Length];
                    }
                    _wholeHeaders[header] = value;
                }
                // An empty 'Signature-Agent' counts as not sent. The other
                // two signature headers have a value here, or there would
                // be no signature to check.
                return header != SignatureAgentHeader || value.Length > 0;
            }

            private bool TryResolveDerived(
                string name,
                out string value)
            {
                value = null;
                switch (name)
                {
                    case "@authority":
                        return GetHeader("host", out var host) &&
                            TryBuildAuthority(host, out value);
                    case "@scheme":
                        return TryGetScheme(out value);
                    case "@method":
                        // RFC 9421 section 2.2.1 takes the method as the
                        // request carried it. The published text is
                        // explicit that "no transformation to the input
                        // method value's case is performed", where an
                        // earlier draft had said to upper case it, so a
                        // request whose method arrived in lower case is
                        // signed and checked in lower case.
                        if (GetRequestLineValue(
                            Core.Constants.EVIDENCE_REQUEST_METHOD_KEY,
                            out var method) == false)
                        {
                            return false;
                        }
                        value = method;
                        return value.Length > 0;
                    case "@path":
                        // RFC 9421 section 2.2.6. An empty path is the
                        // single slash.
                        if (GetRequestLineValue(
                            Core.Constants.EVIDENCE_REQUEST_PATH_KEY,
                            out var path) == false)
                        {
                            return false;
                        }
                        value = path.Length == 0 ? "/" : path;
                        return true;
                    case "@query":
                        // RFC 9421 section 2.2.7. The query carries its
                        // leading question mark, and a request with no
                        // query at all still has the question mark on its
                        // own, so the two cases cannot be confused.
                        if (GetRequestLineValue(
                            Core.Constants.EVIDENCE_REQUEST_QUERY_KEY,
                            out var query) == false)
                        {
                            return false;
                        }
                        value = "?" + query;
                        return true;
                    case "@target-uri":
                        // RFC 9421 section 2.2.2, being the whole address
                        // the request was made to, which is the scheme, the
                        // authority, the path and the query joined.
                        return TryResolveTargetUri(out value);
                    default:
                        return false;
                }
            }

            /// <summary>
            /// Read the scheme of the request, once for each signature.
            /// </summary>
            /// <param name="scheme">
            /// 'http' or 'https', or null where the scheme is not known.
            /// </param>
            /// <returns>True if the scheme is known.</returns>
            private bool TryGetScheme(out string scheme)
            {
                if (_schemeRead == false)
                {
                    _scheme = ReadScheme();
                    _schemeRead = true;
                }
                scheme = _scheme;
                return scheme != null;
            }

            /// <summary>
            /// Read the scheme of the request.
            /// </summary>
            /// <remarks>
            /// A forwarded request has the protocol its caller sent with it.
            /// Any other has the first of these that there is.
            /// <list type="number">
            /// <item><description>
            /// The fixed scheme the element is built with.
            /// </description></item>
            /// <item><description>
            /// Where forwarded evidence is trusted, the scheme a gateway
            /// gives in its headers. Where they do not agree, or one cannot
            /// be read, the scheme is not known.
            /// </description></item>
            /// <item><description>
            /// The scheme of the connection the request arrived on, which
            /// the web server gives.
            /// </description></item>
            /// <item><description>
            /// The protocol evidence, unless the evidence has a header of a
            /// gateway. A web integration can take the protocol from one, so
            /// the scheme is then not known.
            /// </description></item>
            /// </list>
            /// </remarks>
            /// <returns>
            /// 'http' or 'https', or null where the scheme is not known.
            /// </returns>
            private string ReadScheme()
            {
                if (string.Equals(
                    _source,
                    Core.Constants.EVIDENCE_HTTPHEADER_PREFIX,
                    StringComparison.Ordinal))
                {
                    if (_configuration.FixedScheme != null)
                    {
                        return _configuration.FixedScheme;
                    }
                    if (_configuration.TrustForwardedEvidence)
                    {
                        if (TryReadGateway(out var given) == false)
                        {
                            return null;
                        }
                        if (given != null)
                        {
                            return given;
                        }
                    }
                    if (GetEvidence(
                        Core.Constants.EVIDENCE_REQUEST_SCHEME_KEY,
                        out var connection))
                    {
                        return GatewayScheme.Read(connection);
                    }
                    if (GetEvidence(ForwardedKey, out _) ||
                        GetEvidence(OriginProtoKey, out _) ||
                        GetEvidence(ForwardedProtoKey, out _))
                    {
                        return null;
                    }
                }
                return GetHeader("protocol", out var protocol)
                    ? GatewayScheme.Read(protocol)
                    : null;
            }

            /// <summary>
            /// Read the scheme from the three headers a gateway can give it
            /// in.
            /// </summary>
            /// <param name="scheme">
            /// The scheme they give, or null where none of them gives one.
            /// </param>
            /// <returns>
            /// False where one of them is there but cannot be read as a
            /// scheme, or two give different ones.
            /// </returns>
            private bool TryReadGateway(out string scheme)
            {
                scheme = null;
                if (GetEvidence(ForwardedKey, out var forwarded) &&
                    GatewayScheme.TryReadForwarded(
                        forwarded, out scheme) == false)
                {
                    return false;
                }
                return (GetEvidence(OriginProtoKey, out var origin) == false ||
                        Agrees(GatewayScheme.Read(origin), ref scheme)) &&
                    (GetEvidence(ForwardedProtoKey, out var list) == false ||
                        Agrees(GatewayScheme.ReadLast(list), ref scheme));
            }

            private static bool Agrees(string given, ref string scheme)
            {
                scheme = scheme ?? given;
                return given != null && string.Equals(
                    given, scheme, StringComparison.Ordinal);
            }

            /// <summary>
            /// Build the '\@authority' component. Its default port is that
            /// of the scheme. Where the scheme is not known, only an
            /// authority that is the same for both schemes is built, being
            /// one with no port, an empty one, or any but 80 and 443.
            /// </summary>
            private bool TryBuildAuthority(string host, out string value)
            {
                if (TryGetScheme(out var scheme))
                {
                    value = SignatureBase.BuildAuthority(host, scheme);
                    return value != null;
                }
                value = SignatureBase.BuildAuthority(host, "http");
                if (value != SignatureBase.BuildAuthority(host, "https"))
                {
                    value = null;
                }
                return value != null;
            }

            /// <summary>
            /// Build the '\@target-uri' component from the parts that make
            /// it up. Every part has to be there, because a target address
            /// missing its path or its query is a different address and
            /// would produce a signature base the agent never signed.
            /// </summary>
            private bool TryResolveTargetUri(out string value)
            {
                value = null;
                if (TryGetScheme(out var scheme) == false ||
                    GetHeader("host", out var host) == false ||
                    GetRequestLineValue(
                        Core.Constants.EVIDENCE_REQUEST_PATH_KEY,
                        out var path) == false ||
                    GetRequestLineValue(
                        Core.Constants.EVIDENCE_REQUEST_QUERY_KEY,
                        out var query) == false ||
                    TryBuildAuthority(host, out var authority) == false)
                {
                    return false;
                }
                // The evidence keys hold the query without its leading '?',
                // so a request with no query and one whose target ends in a
                // bare '?' both arrive here with an empty one. The common
                // case by far is no query, whose address has no '?', so
                // that is what is built first. '\@query' is '?' for both,
                // as RFC 9421 section 2.2.7 has it.
                QueryOfTargetUriIsEmpty = query.Length == 0;
                value = scheme + "://" + authority +
                    (path.Length == 0 ? "/" : path) +
                    (query.Length > 0 || EndTargetUriWithQuestionMark
                        ? "?" + query
                        : string.Empty);
                return true;
            }

            private bool TryResolveDictionaryMember(
                int header,
                string label,
                out string value)
            {
                value = null;
                var dictionary = header == SignatureHeader
                    ? _headers.Signature
                    : header == SignatureInputHeader
                        ? _headers.SignatureInput
                        : _headers.SignatureAgent;
                if (dictionary == null ||
                    dictionary.TryGetValue(label, out var member) == false)
                {
                    return false;
                }
                // RFC 9421 section 2.1.2 puts the strict serialisation of
                // the member value on the signature base line, not the
                // text as the sender wrote it, so a member written
                // without a value goes out as '?1' and legal spacing
                // differences disappear.
                value = StructuredFieldSerializer.Serialize(member);
                return true;
            }

            /// <summary>
            /// The place of a header in <see cref="AcceptedHeaderNames"/>,
            /// or -1 for one the element does not accept, which cannot be
            /// rebuilt.
            /// </summary>
            private static int IndexOfAcceptedHeader(string name)
            {
                for (var i = 0; i < AcceptedHeaderNames.Length; i++)
                {
                    if (string.Equals(
                        AcceptedHeaderNames[i],
                        name,
                        StringComparison.OrdinalIgnoreCase))
                    {
                        return i;
                    }
                }
                return -1;
            }

            /// <summary>
            /// Read a header by name from the prefix the signature came
            /// from, and from no other.
            /// </summary>
            /// <remarks>
            /// A forwarded signature describes the request that reached
            /// the caller, and the headers under the header prefix
            /// describe the call the caller then made to this server.
            /// They are two different requests, so taking one part from
            /// each would build a base no agent ever signed, and the
            /// signature would read as a mismatch, which says the agent
            /// was lying. Reading only the one source means a forwarded
            /// request whose caller sent no host reports instead that a
            /// component was unavailable, which says only that the check
            /// could not be made.
            /// </remarks>
            private bool GetHeader(string name, out string value)
            {
                return GetEvidence(
                    _source + Core.Constants.EVIDENCE_SEPERATOR + name,
                    out value);
            }

            /// <summary>
            /// Read one of the request line values from the prefix the
            /// signature came from, for the same reason as a header. A
            /// request that arrived here directly carries them under the
            /// server prefix, and a forwarded one under the query prefix
            /// with the server prefix taken off.
            /// </summary>
            private bool GetRequestLineValue(string key, out string value)
            {
                if (string.Equals(
                    _source,
                    Core.Constants.EVIDENCE_HTTPHEADER_PREFIX,
                    StringComparison.Ordinal))
                {
                    return GetEvidence(key, out value);
                }
                var name = key.Substring(key.IndexOf(
                    Core.Constants.EVIDENCE_SEPERATOR,
                    StringComparison.Ordinal) + 1);
                return GetEvidence(
                    _source + Core.Constants.EVIDENCE_SEPERATOR + name,
                    out value);
            }

            private bool GetEvidence(string key, out string value)
            {
                value = null;
                if (_data.TryGetEvidence(key, out object raw) == false ||
                    raw == null)
                {
                    return false;
                }
                value = raw.ToString();
                return true;
            }
        }

        /// <summary>
        /// The Forwarded header of RFC 7239, which a gateway can say the
        /// scheme it was called with in, as in the two below.
        /// </summary>
        private const string ForwardedKey =
            Core.Constants.EVIDENCE_HTTPHEADER_PREFIX +
            Core.Constants.EVIDENCE_SEPERATOR + "forwarded";

        private const string OriginProtoKey =
            Core.Constants.EVIDENCE_HTTPHEADER_PREFIX +
            Core.Constants.EVIDENCE_SEPERATOR + "x-origin-proto";

        private const string ForwardedProtoKey =
            Core.Constants.EVIDENCE_HTTPHEADER_PREFIX +
            Core.Constants.EVIDENCE_SEPERATOR + "x-forwarded-proto";

        /// <summary>
        /// The evidence this element accepts.
        /// </summary>
        /// <remarks>
        /// The element accepts the three signature headers, the host and
        /// the protocol, which '\@authority', '\@scheme' and '\@target-uri'
        /// are built from, and the three request line values, which '\@method',
        /// '\@path', '\@query' and '\@target-uri' are built from. A
        /// pipeline's accepted evidence decides its cache keys and the ETag,
        /// and the headers its elements name decide the Vary header, so only
        /// evidence that can change the result is accepted. Any other header
        /// a signature covers is not read, see
        /// <see cref="FlowDataComponentResolver"/>.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/agent-signature-element.md#accepted-evidence">Specification</see>
        /// <para>
        /// Where the element is built with no fixed scheme, the scheme of
        /// the connection and the three headers a gateway can give the
        /// scheme in are accepted as well, whether or not forwarded evidence
        /// is trusted, because the scheme is worked out from them. They are
        /// not published. An integration that does not supply the scheme of
        /// the connection still supplies the headers, which say that its
        /// protocol evidence could have come from one of them.
        /// </para>
        /// <para>
        /// Where forwarded evidence is trusted, the same eight names under
        /// the 'query' prefix are accepted as well and no other 'query'
        /// key, because a caller's own Pipeline sends its evidence on to
        /// the cloud service with the prefix taken off, so a header that
        /// started as 'header.signature' reaches the cloud as
        /// 'query.signature'. Accepting both is what lets one element
        /// serve a request that arrived directly and one that was
        /// forwarded. Where it is not trusted, only 'query.signature' and
        /// 'query.signature-input' are accepted, to see whether a signature
        /// was passed on.
        /// </para>
        /// <para>
        /// The class derives from the whitelist filter, holding the keys
        /// this element cannot work without, so that anything reading the
        /// whitelist can say what to send. The cloud service builds the
        /// list of evidence it accepts that way, and a prefix rule alone
        /// cannot be written down in such a list, so a signature forwarded
        /// to the cloud would carry none of its headers.
        /// </para>
        /// </remarks>
        private sealed class AgentSignatureEvidenceKeyFilter
            : EvidenceKeyFilterWhitelist, IVaryHeaders
        {
            private static readonly string _headerPrefix =
                Core.Constants.EVIDENCE_HTTPHEADER_PREFIX +
                Core.Constants.EVIDENCE_SEPERATOR;

            private static readonly string _queryPrefix =
                Core.Constants.EVIDENCE_QUERY_PREFIX +
                Core.Constants.EVIDENCE_SEPERATOR;

            /// <summary>
            /// The keys carrying the request line, which '\@method',
            /// '\@path', '\@query' and '\@target-uri' are built from.
            /// </summary>
            private static readonly string[] RequestLineKeys = new[]
            {
                Core.Constants.EVIDENCE_REQUEST_METHOD_KEY,
                Core.Constants.EVIDENCE_REQUEST_PATH_KEY,
                Core.Constants.EVIDENCE_REQUEST_QUERY_KEY,
            };

            /// <summary>
            /// Every key that is accepted, being the named keys, the keys of
            /// the scheme where no fixed scheme is set, and the named keys
            /// under the query prefix where forwarded evidence is trusted.
            /// Where it isn't, the two signature keys are, to see whether a
            /// signature was passed on. Only the named keys are published. It
            /// answers for whole keys and for their parts, so the two answers
            /// always agree.
            /// </summary>
            private readonly EvidenceKeyFilterWhitelist _accepted;

            /// <summary>
            /// The keys the scheme is worked out from beside the protocol,
            /// which are accepted where no fixed scheme is set but never
            /// published.
            /// </summary>
            private static readonly string[] _schemeKeys = new[]
                {
                    Core.Constants.EVIDENCE_REQUEST_SCHEME_KEY,
                    ForwardedKey,
                    OriginProtoKey,
                    ForwardedProtoKey,
                };

            public AgentSignatureEvidenceKeyFilter(
                AgentSignatureConfiguration configuration)
                : base(NamedKeys())
            {
                var accepted = NamedKeys();
                if (configuration.FixedScheme == null)
                {
                    accepted.AddRange(_schemeKeys);
                }
                if (configuration.TrustForwardedEvidence)
                {
                    foreach (var key in Whitelist.Keys)
                    {
                        accepted.Add(
                            _queryPrefix + key.Substring(
                                key.IndexOf(
                                    Core.Constants.EVIDENCE_SEPERATOR,
                                    StringComparison.Ordinal) + 1));
                    }
                }
                else
                {
                    // Only to see whether a signature was passed on.
                    accepted.Add(QuerySignatureKey);
                    accepted.Add(QuerySignatureInputKey);
                }
                _accepted = new EvidenceKeyFilterWhitelist(accepted);
                VaryHeaders = configuration.FixedScheme == null &&
                    configuration.TrustForwardedEvidence
                    ? new[]
                    {
                        ForwardedKey.Substring(_headerPrefix.Length),
                        OriginProtoKey.Substring(_headerPrefix.Length),
                        ForwardedProtoKey.Substring(_headerPrefix.Length),
                    }
                    : new string[0];
            }

            /// <summary>
            /// The headers a gateway gives the scheme in, where they are
            /// read for it. They are not in the list, which says what
            /// callers send.
            /// </summary>
            public IEnumerable<string> VaryHeaders { get; }

            /// <summary>
            /// The keys this element cannot do without, named under the
            /// prefix a request carries them in when it arrives here
            /// directly, and never under the query prefix. The list is
            /// the same whether or not forwarded evidence is trusted,
            /// because what is published to callers must never depend on
            /// how this deployment reads what it receives.
            /// </summary>
            /// <remarks>
            /// Anything reading the whitelist, such as the cloud
            /// service's published list of accepted evidence, sees these
            /// and only these. That list decides what a caller's own
            /// Pipeline collects and forwards, and a caller collects a
            /// query string value only where the list names it. Naming
            /// the query forms here would therefore have every caller
            /// collect a signature typed into a visitor's address bar
            /// and forward it as though it were a header their site had
            /// received, which is how a visitor could have been reported
            /// as a verified agent. Naming only the header forms means a
            /// signature reaches the wire only where the site actually
            /// received one.
            /// <para>
            /// The request line keys carry a cost that the header keys do
            /// not, and it is worth writing down because it cannot be
            /// settled here. The published list is one list for the whole
            /// service, fetched with no resource key, so naming the path
            /// and the query in it has every caller collect and forward
            /// the address a visitor asked for on every request, whether
            /// or not that caller uses this element and whether or not it
            /// is entitled to. Leaving them out is not the answer either:
            /// a forwarded request would then arrive carrying no path and
            /// no query, and a signature covering '\@path', '\@query' or
            /// '\@target-uri' could not be rebuilt at all, which is the
            /// greater part of what this element is for on the cloud
            /// path. Narrowing what is sent is not open either, because
            /// '\@query' is defined as the whole query string.
            /// </para>
            /// <para>
            /// Holding the cost to the callers who need it therefore
            /// wants the published list to depend on what a caller is
            /// entitled to, which is a change to the service that
            /// publishes the list rather than to this element. Until that
            /// is done, a deployment that does not want a visitor's
            /// addresses leaving it should not send its evidence to the
            /// cloud. The change belongs to the cloud service and is
            /// tracked there rather than in this repository.
            /// </para>
            /// </remarks>
            private static List<string> NamedKeys()
            {
                var names = new[]
                {
                    Constants.EVIDENCE_SIGNATURE_NAME,
                    Constants.EVIDENCE_SIGNATURE_INPUT_NAME,
                    Constants.EVIDENCE_SIGNATURE_AGENT_NAME,
                };
                var keys = new List<string>();
                foreach (var name in names)
                {
                    keys.Add(_headerPrefix + name);
                }
                // Shared with other elements: use the Core keys, never re-spell them.
                keys.Add(Core.Constants.EVIDENCE_HOST_KEY);
                keys.Add(Core.Constants.EVIDENCE_PROTOCOL);
                foreach (var key in RequestLineKeys)
                {
                    keys.Add(key);
                }
                return keys;
            }

            /// <inheritdoc/>
            /// <remarks>
            /// The named keys are accepted, and where forwarded evidence is
            /// trusted, the same names under the query prefix as well. Where
            /// it isn't, only the two signature keys are under that prefix.
            /// Where no fixed scheme is set, so are the keys the scheme is
            /// worked out from.
            /// </remarks>
            public override bool Include(string key)
            {
                return key != null && _accepted.Include(key);
            }

            /// <inheritdoc/>
            public override bool MightIncludeAny(string prefix) =>
                _accepted.MightIncludeAny(prefix);

            /// <inheritdoc/>
            public override bool MightInclude(string prefix, string name) =>
                _accepted.MightInclude(prefix, name);

            /// <inheritdoc/>
            public override int? Order(string key)
            {
                return Include(key) ? 100 : (int?)null;
            }
        }
    }
}
