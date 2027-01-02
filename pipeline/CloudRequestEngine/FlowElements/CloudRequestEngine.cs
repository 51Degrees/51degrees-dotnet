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

using FiftyOne.Pipeline.CloudRequestEngine.Data;
using FiftyOne.Pipeline.CloudRequestEngine.Services;
using FiftyOne.Pipeline.Core.FailHandling.Facade;
using FiftyOne.Pipeline.Core.FailHandling.Recovery;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Core.Services;
using FiftyOne.Pipeline.Engines.Caching;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using FiftyOne.Pipeline.Core.Exceptions;

namespace FiftyOne.Pipeline.CloudRequestEngine.FlowElements
{
    /// <summary>
    /// Engine that makes requests to the 51Degrees cloud service.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/cloud-request-engine.md">Specification</see> 
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming",
        "CA1724:Type names should not match namespaces",
        Justification = "This would be a breaking change so will be " +
        "addressed in a future version.")]
    public class CloudRequestEngine :
        AspectEngineBase<CloudRequestData, IAspectPropertyMetaData>,
        ICloudRequestEngine
    {
        /// <summary>
        /// The prefixes after query, header and cookie, highest
        /// precedence first, as evidence.md lists them.
        /// </summary>
        private static readonly string[] OTHER_PREFIX_PRECEDENCE =
        {
            Core.Constants.EVIDENCE_SERVER_PREFIX,
            "fiftyone",
            "location",
        };

        /// <summary>
        /// Separator as a character array.
        /// </summary>
        private static readonly char[] EVIDENCE_SEPARATOR_CHAR_ARRAY = 
            Core.Constants.EVIDENCE_SEPERATOR.ToCharArray();

        /// <summary>
        /// The Evidence keys that usage sharing never shares, besides the
        /// headers <see cref="SentEvidence"/> names, matched as the whole
        /// key or after a separator, so the request never carries them
        /// either.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/cloud-request-engine.md#processing">Specification</see>
        /// </summary>
        private static readonly string[] NEVER_SHARED_EVIDENCE =
        {
            Core.Constants.EVIDENCE_HTTPHEADER_PREFIX +
                Core.Constants.EVIDENCE_SEPERATOR + "cookie",
            "request-query",
            "request-path",
        };

        /// <summary>
        /// Each key in <see cref="NEVER_SHARED_EVIDENCE"/> after a
        /// separator, in the same order.
        /// </summary>
        private static readonly string[] NEVER_SHARED_EVIDENCE_SUFFIXES =
            NEVER_SHARED_EVIDENCE
                .Select(k => Core.Constants.EVIDENCE_SEPERATOR + k)
                .ToArray();

        /// <summary>
        /// The Evidence keys the request carries only when a Flow Element
        /// in the Pipeline accepts the key, matched as the whole key or
        /// after a separator. The cloud needs them to create a 51Did from
        /// a hashed email.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/cloud-request-engine.md#processing">Specification</see>
        /// </summary>
        private static readonly string[] ACCEPTED_ONLY_EVIDENCE =
        {
            "id.email",
            "id.salt",
        };

        /// <summary>
        /// Each key in <see cref="ACCEPTED_ONLY_EVIDENCE"/> after a
        /// separator, in the same order.
        /// </summary>
        private static readonly string[] ACCEPTED_ONLY_EVIDENCE_SUFFIXES =
            ACCEPTED_ONLY_EVIDENCE
                .Select(k => Core.Constants.EVIDENCE_SEPERATOR + k)
                .ToArray();

        /// <summary>
        /// The Evidence keys the request carries only where the cloud
        /// service lists the key, whether or not another Flow Element in
        /// the Pipeline accepts it. The agent signature element accepts
        /// them to work out the scheme of the request on this server.
        /// </summary>
        private static readonly string[] LISTED_ONLY_EVIDENCE =
        {
            Core.Constants.EVIDENCE_REQUEST_SCHEME_KEY,
            Core.Constants.EVIDENCE_HTTPHEADER_PREFIX +
                Core.Constants.EVIDENCE_SEPERATOR + "forwarded",
            Core.Constants.EVIDENCE_HTTPHEADER_PREFIX +
                Core.Constants.EVIDENCE_SEPERATOR + "x-origin-proto",
            Core.Constants.EVIDENCE_HTTPHEADER_PREFIX +
                Core.Constants.EVIDENCE_SEPERATOR + "x-forwarded-proto",
        };

        /// <summary>
        /// The prefix of every cookie's Evidence key, with its separator.
        /// </summary>
        private static readonly string COOKIE_KEY_PREFIX =
            Core.Constants.EVIDENCE_COOKIE_PREFIX +
            Core.Constants.EVIDENCE_SEPERATOR;

        /// <summary>
        /// The prefix of every query Evidence key, with its separator.
        /// </summary>
        private static readonly string QUERY_KEY_PREFIX =
            Core.Constants.EVIDENCE_QUERY_PREFIX +
            Core.Constants.EVIDENCE_SEPERATOR;

        /// <summary>
        /// The Evidence key of a header that would be sent under the name of
        /// the request line's method.
        /// </summary>
        private const string REQUEST_METHOD_HEADER_KEY =
            "header.request-method";

        /// <summary>
        /// The fully qualified names of HumanConfidence and
        /// HumanConfidenceSource, as Requested Properties name them.
        /// </summary>
        private static readonly string[] HUMAN_CONFIDENCE_PROPERTIES =
        {
            Constants.DERIVED_ELEMENT_DATA_KEY + "." +
                Constants.HUMAN_CONFIDENCE,
            Constants.DERIVED_ELEMENT_DATA_KEY + "." +
                Constants.HUMAN_CONFIDENCE_SOURCE,
        };

        /// <summary>
        /// The message for an answer that is a redirect, naming the
        /// endpoint and the status code.
        /// </summary>
        internal const string REDIRECT_MESSAGE =
            "The cloud service at '{0}' answered {1}, a redirect, which " +
            "the Cloud Request Engine does not follow.";

        private HttpClient _httpClient;

        /// <summary>
        /// The Human Confidence transactions given to pages, which only
        /// this engine reads.
        /// </summary>
        private HumanConfidenceTransactions _transactions =
            new HumanConfidenceTransactions();

        /// <summary>
        /// The number of Human Confidence transactions kept for pages.
        /// </summary>
        internal int KeptTransactions => _transactions.Count;

        /// <summary>
        /// The most pages a Human Confidence transaction is kept for.
        /// </summary>
        internal int HumanConfidencePageCapacity => _transactions.Capacity;

        /// <summary>
        /// Sets how many pages a Human Confidence transaction is kept for
        /// at once, and for how long. Called by the builder before the
        /// engine is used.
        /// </summary>
        /// <param name="capacity">The most pages kept at once.</param>
        /// <param name="lifetime">How long a page is kept.</param>
        internal void SetHumanConfidencePages(int capacity, TimeSpan lifetime)
        {
            var old = _transactions;
            _transactions = new HumanConfidenceTransactions(capacity, lifetime);
            old.Dispose();
        }

        /// <summary>
        /// Raw string properties that describe
        /// server destinations and query parameters.
        /// </summary>
        public struct EndpointsAndKeys
        {
            /// <summary>
            /// The URL for the cloud endpoint that will take the supplied
            /// evidence and return JSON formatted data.
            /// </summary>
            public string DataEndpoint;

            /// <summary>
            /// The resource key to use when making requests. Leave it
            /// empty to authenticate with <see cref="LicenseKey"/> alone,
            /// which also needs <see cref="RequestedProperties"/>.
            /// A resource key encapsulates details such as any license keys,
            /// the properties that should be returned and the domains that
            /// requests are permitted from. A new resource key can be
            /// generated for free at https://51degrees.com/configure?utm_source=code&amp;utm_medium=comment&amp;utm_campaign=51degrees-dotnet&amp;utm_content=fiftyone.pipeline.cloudrequestengine-flowelements-cloudrequestengine.cs&amp;utm_term=resourcekey
            /// </summary>
            public string ResourceKey;

            /// <summary>
            /// The license key to use when making requests, either alone
            /// with <see cref="RequestedProperties"/> or beside a resource
            /// key to add the requested properties the license grants.
            /// </summary>
            public string LicenseKey;

            /// <summary>
            /// The URL for the cloud endpoint that will return meta-data
            /// on properties that will be populated when the data endpoint 
            /// is called using the given resource key.
            /// </summary>
            public string PropertiesEndpoint;

            /// <summary>
            /// The URL for the cloud endpoint that will return meta-data
            /// on the evidence that will be used when the data endpoint 
            /// is called using the given resource key.
            /// </summary>
            public string EvidenceKeysEndpoint;

            /// <summary>
            /// The value to use for the Origin header when making requests 
            /// to cloud.
            /// </summary>
            public string CloudRequestOrigin;

            /// <summary>
            /// The fully qualified names of the properties to ask for,
            /// sent as 'values' when the list is not empty.
            /// </summary>
            public IList<string> RequestedProperties;
        }
        private readonly EndpointsAndKeys _endpointsAndKeys;

        /// <summary>
        /// The License Key setting and each key in it, which are hidden in
        /// results, in the engine's errors, and in log entries.
        /// </summary>
        private readonly IReadOnlyList<string> _licenseKeys;

        private bool HasRequestedProperties =>
            _endpointsAndKeys.RequestedProperties != null &&
            _endpointsAndKeys.RequestedProperties.Count > 0;

        /// <summary>
        /// Set once the requested properties have been compared with an
        /// answer, as the answer cannot change while the credential and
        /// the list stay the same.
        /// </summary>
        private int _requestedPropertiesChecked;

        private readonly IFailHandler _failHandler;

        /// <summary>
        /// Deprecated constructor.
        /// Use the one with
        /// <see cref="EndpointsAndKeys"/>
        /// and
        /// <see cref="IRecoveryStrategy"/>.
        /// </summary>
        /// <param name="logger">
        /// The logger for this instance
        /// </param>
        /// <param name="aspectDataFactory">
        /// A factory function to use when creating new 
        /// <see cref="CloudRequestData"/> instances.
        /// </param>
        /// <param name="httpClient">
        /// The HttpClient instance to use when making requests. The engine
        /// never follows a redirect, and an answer from 300 to 399 is a
        /// failure. Give a client whose handler does not follow redirects,
        /// as <c>new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })</c>
        /// does, because one that follows them has done so before the
        /// engine sees the answer.
        /// An exception it throws is given back as the same object, with the
        /// License Key, the sealed result, and the transaction hidden in its
        /// message where that can be set. Nothing else on it is changed.
        /// </param>
        /// <param name="licenseKey">
        /// The license key to use when making requests.
        /// </param>
        /// <param name="resourceKey">
        /// The resource key to use when making requests.
        /// A resource key encapsulates details such as any license keys,
        /// the properties that should be returned and the domains that
        /// requests are permitted from. A new resource key can be
        /// generated for free at https://51degrees.com/configure?utm_source=code&amp;utm_medium=comment&amp;utm_campaign=51degrees-dotnet&amp;utm_content=fiftyone.pipeline.cloudrequestengine-flowelements-cloudrequestengine.cs&amp;utm_term=cloudrequestengine
        /// </param>
        /// <param name="dataEndpoint">
        /// The URL for the cloud endpoint that will take the supplied
        /// evidence and return JSON formatted data.
        /// </param>
        /// <param name="propertiesEndpoint">
        /// The URL for the cloud endpoint that will return meta-data
        /// on properties that will be populated when the data endpoint 
        /// is called using the given resource key.
        /// </param>
        /// <param name="evidenceKeysEndpoint">
        /// The URL for the cloud endpoint that will return meta-data
        /// on the evidence that will be used when the data endpoint 
        /// is called using the given resource key.
        /// </param>
        /// <param name="timeout">
        /// The timeout for HTTP requests in seconds.
        /// </param>
        /// <param name="requestedProperties">
        /// The properties to ask for, sent as 'values'.
        /// </param>
        /// <param name="cloudRequestOrigin">
        /// The value to use for the Origin header when making requests 
        /// to cloud.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if a required parameter is null.
        /// </exception>
        public CloudRequestEngine(
            ILogger<AspectEngineBase<CloudRequestData, IAspectPropertyMetaData>> logger,
            Func<IPipeline, FlowElementBase<CloudRequestData, IAspectPropertyMetaData>,
                CloudRequestData> aspectDataFactory,
            HttpClient httpClient,
            string dataEndpoint,
            string resourceKey,
            string licenseKey,
            string propertiesEndpoint,
            string evidenceKeysEndpoint,
            int timeout,
            List<string> requestedProperties,
            string cloudRequestOrigin = null)
            : this(
                  logger, 
                  aspectDataFactory, 
                  httpClient,
                  new EndpointsAndKeys
                  {
                      DataEndpoint = dataEndpoint,
                      ResourceKey = resourceKey,
                      LicenseKey = licenseKey,
                      PropertiesEndpoint = propertiesEndpoint,
                      EvidenceKeysEndpoint = evidenceKeysEndpoint,
                      CloudRequestOrigin = cloudRequestOrigin,
                      RequestedProperties = requestedProperties,
                  },
                  timeout,
                  new SimpleFailHandler(new InstantRecoveryStrategy()))
        { }



        /// <summary>
        /// Default constructor.
        /// </summary>
        /// <param name="logger">
        /// The logger for this instance
        /// </param>
        /// <param name="aspectDataFactory">
        /// A factory function to use when creating new 
        /// <see cref="CloudRequestData"/> instances.
        /// </param>
        /// <param name="httpClient">
        /// The HttpClient instance to use when making requests. The engine
        /// never follows a redirect, and an answer from 300 to 399 is a
        /// failure. Give a client whose handler does not follow redirects,
        /// as <c>new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })</c>
        /// does, because one that follows them has done so before the
        /// engine sees the answer.
        /// An exception it throws is given back as the same object, with the
        /// License Key, the sealed result, and the transaction hidden in its
        /// message where that can be set. Nothing else on it is changed.
        /// </param>
        /// <param name="endpointsAndKeys">
        /// Raw string properties that describe
        /// server destinations and query parameters.
        /// </param>
        /// <param name="timeout">
        /// The timeout for HTTP requests in seconds.
        /// </param>
        /// <param name="failHandler">
        /// Controls when to suspend requests
        /// due to recent query failures.
        /// You can pick
        /// <see cref="InstantRecoveryStrategy"/>,
        /// <see cref="NoRecoveryStrategy"/>
        /// or
        /// <see cref="SimpleRecoveryStrategy"/>
        /// and wrap them in
        /// <see cref="SimpleFailHandler"/>
        /// or provide your own implementation of
        /// <see cref="IFailHandler"/>
        /// .
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if a required parameter is null.
        /// </exception>
        public CloudRequestEngine(
            ILogger<AspectEngineBase<CloudRequestData, IAspectPropertyMetaData>> logger,
            Func<IPipeline, FlowElementBase<CloudRequestData, IAspectPropertyMetaData>,
                CloudRequestData> aspectDataFactory,
            HttpClient httpClient,
            EndpointsAndKeys endpointsAndKeys,
            int timeout,
            IFailHandler failHandler)
            : base(logger, aspectDataFactory)
        {
            if (httpClient == null) throw new ArgumentNullException(nameof(httpClient));
            if ((_failHandler = failHandler) is null) 
                throw new ArgumentNullException(nameof(failHandler));

            _endpointsAndKeys = endpointsAndKeys;
            _licenseKeys = HiddenText.LicenseKeys(
                endpointsAndKeys.LicenseKey);

            try
            {
                _httpClient = httpClient;
                if (timeout > 0)
                {
                    _httpClient.Timeout = new TimeSpan(0, 0, timeout);
                }
                else
                {
                    _httpClient.Timeout = new TimeSpan(0, 0, 0, 0, -1);
                }

                _propertyMetaData = new List<IAspectPropertyMetaData>()
                {
                     new AspectPropertyMetaData(this, 
                         "json-response", 
                         typeof(string), 
                         "",
                         new List<string>(), 
                         true),
                     new AspectPropertyMetaData(
                         this, 
                         "process-started", 
                         typeof(bool), 
                         "", 
                         new List<string>(), 
                         true)
                };

                // Set up lazy initialization for the evidence keys and the
                // public properties. The values are fetched from the cloud
                // service on first access, or during WarmUp when the engine
                // is created through CloudRequestEngineBuilder.

                _lazyEvidenceKeyFilter
                    = new Lazy<IEvidenceKeyFilter>(
                        GetCloudEvidenceKeys,
                        LazyThreadSafetyMode.PublicationOnly);
                _lazyPublicProperties 
                    = new Lazy<IReadOnlyDictionary<string, ProductMetaData>>(
                        GetCloudProperties,
                        LazyThreadSafetyMode.PublicationOnly);
            }
            catch (Exception ex)
            {
                Logger?.LogCritical(
                    "Error creating {EngineType}. {Error}",
                    GetType().Name, ErrorText(ex));
                throw;
            }
        }

        private List<IAspectPropertyMetaData> _propertyMetaData;

        /// <summary>
        /// A collection of the properties available in the aspect
        /// data instance that is populated by this engine.
        /// </summary>
        public override IList<IAspectPropertyMetaData> Properties => 
            _propertyMetaData;

        /// <summary>
        /// The 'tier' of the source data used to service this request.
        /// </summary>
        public override string DataSourceTier => "cloud";

        /// <summary>
        /// The key for this element's data within an <see cref="IFlowData"/>
        /// instance.
        /// </summary>
        public override string ElementDataKey => "cloud-response";

        /// <summary>
        /// Responsible for initializing IEvidenceKeyFilter
        /// only once.
        /// </summary>
        private Lazy<IEvidenceKeyFilter> _lazyEvidenceKeyFilter;

        /// <summary>
        /// Responsible for initializing IReadOnlyDictionary{string, ProductMetaData}
        /// only once.
        /// </summary>
        private Lazy<IReadOnlyDictionary<string, ProductMetaData>>
            _lazyPublicProperties;

        /// <summary>
        /// A filter object that indicates the evidence keys that can be used 
        /// by this engine. This will vary based on the supplied resource key 
        /// so will be populated after a call to the cloud service as part of 
        /// object initialization.
        /// </summary>
        /// <exception cref="CloudRequestException">
        /// Thrown if there is an error from the cloud service or
        /// there is no data in the response.
        /// </exception>
        /// <exception cref="CloudRequestEngineTemporarilyUnavailableException">
        /// <see cref="IRecoveryStrategy"/> 
        /// temporarily suppresses further requests
        /// due to recent error.
        /// </exception>
        public override IEvidenceKeyFilter EvidenceKeyFilter 
        {
            get
            {
                try
                {
                    if (_lazyEvidenceKeyFilter.IsValueCreated)
                    {
                        return _lazyEvidenceKeyFilter.Value;
                    }
                    lock (_lazyEvidenceKeyFilter)
                    {
                        return _lazyEvidenceKeyFilter.Value;
                    }
                }
                catch (AggregateException ex)
                {
                    Logger?.LogWarning(
                        "Could not fetch evidence key filter from '{0}'",
                        _endpointsAndKeys.EvidenceKeysEndpoint);
                    if (ex.InnerException is CloudRequestException cloudException)
                    {
                        throw ResurfaceCloudException(cloudException, ex);
                    }
                    throw;
                }
            }
        }

        /// <summary>
        /// A collection of the properties that the cloud service can
        /// populate in the JSON response.
        /// Keyed on property name.
        /// </summary>
        /// <exception cref="CloudRequestException">
        /// Thrown if there is an error from the cloud service or
        /// there is no data in the response.
        /// </exception>
        /// <exception cref="CloudRequestEngineTemporarilyUnavailableException">
        /// <see cref="IRecoveryStrategy"/> 
        /// temporarily suppresses further requests
        /// due to recent error.
        /// </exception>
        public IReadOnlyDictionary<string, ProductMetaData> PublicProperties {
            get
            {
                try
                {
                    if (_lazyPublicProperties.IsValueCreated)
                    {
                        return _lazyPublicProperties.Value;
                    }
                    lock (_lazyPublicProperties)
                    {
                        return _lazyPublicProperties.Value;
                    }
                }
                catch (AggregateException ex)
                {
                    Logger?.LogWarning(
                        "Could not fetch public properties from '{0}'",
                        _endpointsAndKeys.PropertiesEndpoint);
                    if (ex.InnerException is CloudRequestException cloudException)
                    {
                        throw ResurfaceCloudException(cloudException, ex);
                    }
                    throw;
                }
            }
        }

        /// <summary>
        /// Fetch <see cref="PublicProperties"/> and
        /// <see cref="EvidenceKeyFilter"/> from the cloud service so that
        /// the first call to Process does not have to pay the cost of
        /// these requests.
        /// The two requests are made in parallel and this method blocks
        /// until both have completed.
        /// <see cref="CloudRequestEngineBuilder.Build"/> calls this before
        /// returning, so an engine created through the builder is ready
        /// to serve as soon as it is returned.
        /// A definitive configuration error from the cloud service (a 4xx
        /// response other than 429, such as an invalid resource key) is
        /// thrown, as retrying would never succeed. A transient failure (the
        /// service being unreachable, a timeout, a 429 or a 5xx response) is
        /// only logged as a warning, so a temporary cloud outage or rate
        /// limit does not prevent the engine from being constructed - the
        /// discovery requests will be retried
        /// on first use, subject to the configured
        /// <see cref="IRecoveryStrategy"/>. Note that the failed warmup
        /// attempts count towards the failures-to-enter-recovery threshold,
        /// so with an aggressive threshold (1 or 2) the engine may throw
        /// <see cref="CloudRequestEngineTemporarilyUnavailableException"/>
        /// on use until the recovery period has passed.
        /// </summary>
        /// <exception cref="CloudRequestException">
        /// Thrown if the cloud service definitively rejected a discovery
        /// request (a 4xx response other than 429), for example because the
        /// resource key is invalid.
        /// </exception>
        public void WarmUp()
        {
            var discoveryTasks = new[]
            {
                Task.Run(() => { var _ = PublicProperties; }),
                Task.Run(() => { var _ = EvidenceKeyFilter; }),
            };
            try
            {
                Task.WaitAll(discoveryTasks);
            }
            catch (AggregateException ex)
            {
                // Surface a definitive failure directly so that callers
                // get the same exception type that the PublicProperties and
                // EvidenceKeyFilter getters would have thrown.
                var definitive = ex.Flatten().InnerExceptions
                    .FirstOrDefault(IsDefinitiveConfigurationError);
                if (definitive != null)
                {
                    ExceptionDispatchInfo.Capture(definitive).Throw();
                }
                Logger?.LogWarning(
                    "Failed to warm up the cloud request engine due to a " +
                    "transient error. The engine will retry the discovery " +
                    "requests when it is first used. {Error}",
                    string.Join(Environment.NewLine,
                        ex.Flatten().InnerExceptions.Select(ErrorText)));
            }
        }

        /// <summary>
        /// The discovery results, being the accessible properties and the
        /// accepted Evidence keys, as JSON. They depend only on the keys and
        /// the endpoints, hold no key, and can be stored. Give them to
        /// <see cref="CloudRequestEngineBuilder.SetDiscoveryResults"/> to
        /// build an engine with the same keys and endpoints without asking
        /// the cloud service.
        /// </summary>
        /// <returns>
        /// The results, or null until both have been obtained.
        /// </returns>
        public string GetDiscoveryResults()
        {
            var keys = _lazyEvidenceKeyFilter.IsValueCreated
                ? _lazyEvidenceKeyFilter.Value as EvidenceKeyFilterWhitelist
                : null;
            if (keys == null ||
                _lazyPublicProperties.IsValueCreated == false ||
                _lazyPublicProperties.Value == null)
            {
                return null;
            }
            return JsonSerializer.Serialize(new DiscoveryResults
            {
                Credentials = CredentialsHash(),
                EvidenceKeys = keys.Whitelist.Keys
                    .OrderBy(k => k, StringComparer.Ordinal)
                    .ToList(),
                AccessibleProperties = _lazyPublicProperties.Value
                    .ToDictionary(p => p.Key, p => p.Value),
            }, WriteOptions);
        }

        /// <summary>
        /// Uses discovery results that <see cref="GetDiscoveryResults"/>
        /// gave, in place of asking the cloud service.
        /// </summary>
        /// <exception cref="PipelineConfigurationException">
        /// The results are not a copy of what
        /// <see cref="GetDiscoveryResults"/> gives, or were made for other
        /// keys or endpoints.
        /// </exception>
        internal void UseDiscoveryResults(string discoveryResults)
        {
            DiscoveryResults results;
            try
            {
                results = JsonSerializer.Deserialize<DiscoveryResults>(
                    discoveryResults,
                    ReadOptions);
            }
            catch (JsonException ex)
            {
                throw new PipelineConfigurationException(
                    DiscoveryResultsNotACopy, ex);
            }
            if (results?.Credentials == null ||
                results.EvidenceKeys == null ||
                results.AccessibleProperties == null)
            {
                throw new PipelineConfigurationException(
                    DiscoveryResultsNotACopy);
            }
            if (string.Equals(
                results.Credentials,
                CredentialsHash(),
                StringComparison.Ordinal) == false)
            {
                throw new PipelineConfigurationException(
                    "The discovery results were made for other keys or " +
                    "endpoints, so the engine cannot use them.");
            }
            IEvidenceKeyFilter filter =
                new CloudEvidenceKeyFilter(results.EvidenceKeys);
            IReadOnlyDictionary<string, ProductMetaData> properties =
                results.AccessibleProperties;
            _lazyEvidenceKeyFilter = new Lazy<IEvidenceKeyFilter>(
                () => filter);
            _lazyPublicProperties =
                new Lazy<IReadOnlyDictionary<string, ProductMetaData>>(
                    () => properties);
            _ = _lazyEvidenceKeyFilter.Value;
            _ = _lazyPublicProperties.Value;
        }

        /// <summary>
        /// Options for writing the discovery results, which keep HTML and
        /// most non-ASCII characters as they are.
        /// </summary>
        private static readonly JsonSerializerOptions WriteOptions =
            new JsonSerializerOptions
            {
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder
                    .UnsafeRelaxedJsonEscaping,
            };

        /// <summary>
        /// Options for reading the cloud service's JSON, and the discovery
        /// results, into types. Member names ignore letter case.
        /// </summary>
        private static readonly JsonSerializerOptions ReadOptions =
            new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
            };

        private const string DiscoveryResultsNotACopy =
            "The discovery results are not what GetDiscoveryResults gives, " +
            "so the engine cannot use them.";

        /// <summary>
        /// Stands for the endpoints and keys the discovery results were made
        /// with, so that results made for others are refused, without
        /// holding a key.
        /// </summary>
        private string CredentialsHash()
        {
            var text = string.Join("\n",
                _endpointsAndKeys.PropertiesEndpoint,
                _endpointsAndKeys.EvidenceKeysEndpoint,
                _endpointsAndKeys.ResourceKey,
                _endpointsAndKeys.LicenseKey);
            using (var sha256 = SHA256.Create())
            {
                var hex = new StringBuilder();
                foreach (var b in sha256.ComputeHash(
                    Encoding.UTF8.GetBytes(text)))
                {
                    hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                }
                return hex.ToString();
            }
        }

        /// <summary>
        /// The discovery results as they are stored.
        /// </summary>
        private sealed class DiscoveryResults
        {
            [JsonPropertyName("credentials")]
            public string Credentials { get; set; }

            [JsonPropertyName("evidenceKeys")]
            public List<string> EvidenceKeys { get; set; }

            [JsonPropertyName("accessibleProperties")]
            public Dictionary<string, ProductMetaData> AccessibleProperties
            { get; set; }
        }

        /// <summary>
        /// True if the exception indicates that the cloud service received
        /// the discovery request and definitively rejected it (4xx), so
        /// retrying with the same configuration can never succeed.
        /// Network failures, timeouts, 429 and 5xx responses are not
        /// definitive - they can resolve themselves, so the caller should
        /// fall back to retrying lazily rather than failing. A 429 means the
        /// service is limiting the rate of requests for now (RFC 6585
        /// section 4).
        /// </summary>
        private static bool IsDefinitiveConfigurationError(Exception ex)
        {
            return ex is CloudRequestException cloudEx &&
                cloudEx.HttpStatusCode >= 400 &&
                cloudEx.HttpStatusCode < 500 &&
                cloudEx.HttpStatusCode != TooManyRequestsStatusCode;
        }

        /// <summary>
        /// The status of a response that limits the rate of requests.
        /// </summary>
        private const int TooManyRequestsStatusCode = 429;

        /// <summary>
        /// Send evidence to the cloud and get back a JSON result.
        /// </summary>
        /// <param name="data"></param>
        /// <param name="aspectData"></param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if a required parameter is null.
        /// </exception>
        /// <exception cref="CloudRequestException">
        /// Thrown if there is an error from the cloud service or
        /// there is no data in the response.
        /// </exception>
        /// <exception cref="CloudRequestEngineTemporarilyUnavailableException">
        /// <see cref="IRecoveryStrategy"/> 
        /// temporarily suppresses further requests
        /// due to recent error.
        /// </exception>
        protected override void ProcessEngine(
            IFlowData data, 
            CloudRequestData aspectData)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }
            if (aspectData == null)
            {
                throw new ArgumentNullException(nameof(aspectData));
            }

            aspectData.ProcessStarted = true;

            try
            {
                Request(data, aspectData);
            }
            catch (Exception ex)
            {
                KeptFor(data).Failures.Enqueue(ex);
                throw;
            }
        }

        /// <summary>
        /// Makes the request for the evidence and keeps the JSON result.
        /// </summary>
        private void Request(IFlowData data, CloudRequestData aspectData)
        {
            string jsonResult = string.Empty;
            var kept = KeptFor(data);

            // Kept for the log entries before the call takes it.
            kept.Hide(HumanConfidenceCall.TransactionKept(data, _transactions));

            // A sealed result that could not be redeemed whether or not a
            // call is made gives the first reason that applies, no License
            // Key and then no transaction kept, even in a recovery period.
            // The kept transaction is taken only once a call is to be made.
            aspectData.SealedResultNotSentReason =
                HumanConfidenceCall.ReasonWithoutACall(
                    data,
                    _endpointsAndKeys.LicenseKey,
                    _transactions);
            IReadOnlyDictionary<string, JsonElement> parsed = null;
            ThrowIfStillRecovering();

            var call = HumanConfidenceCall.For(
                data,
                _endpointsAndKeys.LicenseKey,
                _transactions);
            aspectData.SealedResultSent = call.SealedResult != null;
            aspectData.SealedResultNotSentReason = call.NotSentReason;

            foreach (var value in call.Hidden)
            {
                kept.Hide(value);
            }
            call.AlsoHide(ValuesOf(data));

            using (var content = GetContent(data, call))
            using (var requestMessage =
                new HttpRequestMessage(HttpMethod.Post, _endpointsAndKeys.DataEndpoint))
            {
                if (Logger?.IsEnabled(LogLevel.Debug) == true)
                {
                    Logger?.LogDebug($"Sending request to cloud service at " +
                        $"'{_endpointsAndKeys.DataEndpoint}'. Content: {content}");
                }

                requestMessage.Content = content;
                jsonResult = AmendSendAndProcess(
                    requestMessage,
                    checkForErrorMessages: true,
                    out parsed,
                    call);
            }

            if (HasRequestedProperties)
            {
                ReportPropertiesNotCovered(jsonResult);
            }

            // The parse made to check the response for errors is kept, so
            // the cloud engines that read the response do not parse it
            // again.
            aspectData.SetResponse(jsonResult, parsed);
        }

        /// <summary>
        /// Warn once about requested properties missing from an answer.
        /// The cloud service leaves out a requested property it does not
        /// answer without naming it, so the engine compares names itself,
        /// ignoring letter case. A property that is present but null counts as
        /// answered, as it carries a reason beside it. The request is never
        /// failed because the covered properties came back. With no license
        /// key, a property the resource key does not carry is answered as
        /// null, so a name left out is not a property, and the message says
        /// so.
        /// </summary>
        private void ReportPropertiesNotCovered(string json)
        {
            if (Volatile.Read(ref _requestedPropertiesChecked) != 0)
            {
                return;
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(
                    JsonSurrogates.Replace(json));
            }
            catch (JsonException)
            {
                return;
            }

            var missing = new List<string>();
            using (document)
            {
                var answer = document.RootElement;
                if (answer.ValueKind != JsonValueKind.Object)
                {
                    return;
                }

                if (Interlocked.Exchange(
                    ref _requestedPropertiesChecked, 1) != 0)
                {
                    return;
                }

                foreach (var name in _endpointsAndKeys.RequestedProperties
                    .OrderBy(n => n, StringComparer.Ordinal))
                {
                    var split = name.Split(
                        EVIDENCE_SEPARATOR_CHAR_ARRAY, 2);
                    var covered = split.Length == 2 &&
                        TryGetMember(answer, split[0], out var section) &&
                        section.ValueKind == JsonValueKind.Object &&
                        TryGetMember(section, split[1], out _);
                    if (covered == false)
                    {
                        missing.Add(name);
                    }
                }
            }

            if (missing.Count > 0)
            {
                Logger?.LogWarning(
                    string.IsNullOrWhiteSpace(_endpointsAndKeys.LicenseKey)
                        ? Messages.WarningRequestedNamesNotProperties
                        : Messages.WarningPropertiesNotCovered,
                    string.Join(", ", missing));
            }
        }

        private void ThrowIfStillRecovering()
        {
            try
            {
                _failHandler.CheckIfRecovered(
                    (msg, ex) => new PipelineTemporarilyUnavailableException(msg, ex));
            }
            catch (Exception ex)
            {
                throw new CloudRequestEngineTemporarilyUnavailableException(
                    "Sending requests to cloud server"
                    + " is temporarily restricted"
                    + " due to recent failures.", ex);
            }
        }

        private string AmendSendAndProcess(
            HttpRequestMessage request,
            bool checkForErrorMessages,
            out IReadOnlyDictionary<string, JsonElement> parsed,
            HumanConfidenceCall call = null)
        {
            try
            {
                using (var requestScope = _failHandler.MakeAttemptScope())
                {
                    try
                    {
                        return ProcessResponse(
                            AddCommonHeadersAndSend(
                                request, call),
                            checkForErrorMessages,
                            out parsed,
                            call);
                    }
                    catch (Exception ex)
                    when (!(ex is CloudRequestEngineTemporarilyUnavailableException))
                    {
                        if (CountsTowardsRecovery(ex))
                        {
                            requestScope.RecordFailure(ex);
                        }
                        throw;
                    }
                }
            }
            catch (AggregateException ex)
            when (ex.InnerException is CloudRequestException originalCloudException)
            {
                throw ResurfaceCloudException(originalCloudException, ex);
            }
        }

        /// <summary>
        /// Whether a failure says the cloud service is in trouble, so that
        /// it counts towards the recovery period every request shares. A
        /// request that did not complete, a status of 500 or more, a 429
        /// and a success status with a body that could not be used all do.
        /// Any other status from 400 to 499 answers the content of that
        /// one request, so it does not.
        /// </summary>
        private static bool CountsTowardsRecovery(Exception exception)
        {
            return !(exception is CloudRequestException cloudException &&
                cloudException.HttpStatusCode >= 400 &&
                cloudException.HttpStatusCode <= 499 &&
                cloudException.HttpStatusCode != TooManyRequestsStatusCode);
        }

        private CloudRequestException ResurfaceCloudException(
            CloudRequestException cloudException,
            Exception newInnerException)
        {
            Dictionary<string, string> responseHeaders;
            if (cloudException.ResponseHeaders is IDictionary<string, string> oldHeaders)
            {
                if (oldHeaders is Dictionary<string, string> oldHeadersDic)
                {
                    responseHeaders = oldHeadersDic;
                } 
                else
                {
                    responseHeaders = new Dictionary<string, string>(oldHeaders);
                }
            } else
            {
                responseHeaders = null;
            }
            return new CloudRequestException(
                            cloudException.Message,
                            cloudException.HttpStatusCode,
                            responseHeaders,
                            newInnerException);
        }

        /// <summary>
        /// Validate the JSON response from the cloud service.
        /// An exception will be throw if any type of error has 
        /// occurred.
        /// </summary>
        /// <param name="response">
        /// The JSON content that is returned from the cloud service.
        /// </param>
        /// <param name="checkForErrorMessages">
        /// Set to false if the response will never contain error message
        /// text.
        /// </param>
        /// <param name="parsed">
        /// The response parsed to check it for errors, or null where it was
        /// not checked, or where the text returned is not the text parsed.
        /// </param>
        /// <param name="call">
        /// What the request carried for Human Confidence, or null.
        /// </param>
        /// <exception cref="CloudRequestException">
        /// Thrown if there is an error from the cloud service or
        /// there is no data in the response.
        /// </exception>
        private string ProcessResponse(
            HttpResponseMessage response, 
            bool checkForErrorMessages,
            out IReadOnlyDictionary<string, JsonElement> parsed,
            HumanConfidenceCall call = null)
        {
            parsed = null;
            // HttpClient reads the whole body into memory before SendAsync's
            // task completes, so this task has already completed.
            string jsonResult;
            try
            {
                jsonResult = response.Content.ReadAsStringAsync().Result;
            }
            catch (AggregateException ex)
            {
                HideIn(ex, call);
                throw;
            }
            var hasData = string.IsNullOrEmpty(jsonResult) == false;
            List<string> messages = new List<string>();

            Func<Dictionary<string, string>> GetHeaders = () =>
            {
                // Get the response headers, with the License Key hidden. The
                // values of names that are then the same are joined.
                return response.Headers
                    .GroupBy(kvp => Mask(kvp.Key, null))
                    .ToDictionary(
                        g => g.Key,
                        g => Mask(string.Join(
                            ", ", g.SelectMany(kvp => kvp.Value)), null));
            };

            if (hasData && checkForErrorMessages)
            {
                try
                {
                    parsed = CloudRequestData.Parse(jsonResult);
                }
                catch (JsonException)
                {
                    throw new CloudRequestException(
                        "Failed to parse server's response as JSON", 
                        (int)response.StatusCode, GetHeaders(),
                        ParseFailure(Mask(jsonResult, call)));
                }
                var hasErrors = parsed.TryGetValue("errors", out var errors);
                hasData = parsed.Count > (hasErrors ? 1 : 0);

                if (hasErrors)
                {
                    messages.AddRange(ReadTexts(errors)
                        .Select(t => Mask(t, call)));
                }

                // Log any warnings that were returned.
                if (parsed.TryGetValue("warnings", out var warnings))
                {
                    foreach (var warning in ReadTexts(warnings)
                        .Select(t => Mask(t, call)))
                    {
                        Logger?.LogWarning(warning);
                    }
                }
            }
            
            // If there were no errors but there was also no other data
            // in the response then add an explanation to the list of 
            // messages.
            if (messages.Count == 0 &&
                hasData == false)
            {
                var msg = string.Format(CultureInfo.InvariantCulture,
                    Messages.MessageNoDataInResponse,
                    _endpointsAndKeys.DataEndpoint);
                messages.Add(msg);
            }
            // If there is no detailed error message, but we got a
            // non-success status code, then add a message to the list
            else if (messages.Count == 0 && 
                response.IsSuccessStatusCode == false)
            {
                var msg = string.Format(CultureInfo.InvariantCulture,
                    Messages.MessageErrorCodeReturned,
                    _endpointsAndKeys.DataEndpoint,
                    response.StatusCode,
                    Mask(jsonResult, call));
                messages.Add(msg);
            }

            // If there are any errors returned from the cloud service 
            // then throw an exception
            if (messages.Count > 1)
            {
                var headers = GetHeaders();
                var aggregated = new AggregateException(
                    Messages.ExceptionCloudErrorsMultiple,
                    messages.Select(m => new CloudRequestException(m, 
                        (int)response.StatusCode, headers)));
                throw new CloudRequestException(
                    Messages.ExceptionCloudErrorsMultiple,
                    (int)response.StatusCode, GetHeaders(), aggregated);
            }
            else if (messages.Count == 1)
            {
                var msg = string.Format(CultureInfo.InvariantCulture,
                    Messages.ExceptionCloudError,
                    messages[0]);
                throw new CloudRequestException(msg, 
                    (int)response.StatusCode, GetHeaders());
            }

            var shown = HideKey(jsonResult, call);
            // The cloud engines read what JsonResponse gives, so an answer
            // that had something hidden is parsed again from that text.
            if (string.Equals(shown, jsonResult, StringComparison.Ordinal) ==
                false)
            {
                parsed = null;
            }
            return shown;
        }

        /// <summary>
        /// Sets the results cache, which never serves or stores the answer
        /// to a request carrying a session id, a sequence, a JA4 or HTTP/2
        /// settings, because that answer is made for one visitor, or a value
        /// whose name the cloud service lists, or starts <c>51D_</c>, under a
        /// key the service does not list. A Pipeline with the sequence
        /// element, which the web integration adds by default, gives every
        /// request a session id and a sequence, so there every request goes to
        /// the cloud service. See
        /// <see cref="PageIterationAwareCache"/>. Nor does it store or serve
        /// the result of a request that carries a sealed Human Confidence
        /// result, a transaction, a challenge, or a page id, as
        /// <see cref="SealedResultFlowCache"/> decides.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/caching.md#values-created-for-one-request">Specification</see>
        /// </summary>
        /// <param name="cache">The cache.</param>
        public override void SetCache(IFlowCache cache)
        {
            base.SetCache(new PageIterationAwareCache(
                new SealedResultFlowCache(
                    cache ?? throw new ArgumentNullException(nameof(cache)),
                    HasValueOfItsOwn),
                SkipsCacheFor));
        }

        /// <summary>
        /// True for a request with a value of its own, which does not use the
        /// results cache.
        /// </summary>
        private static bool HasValueOfItsOwn(IFlowData data) =>
            HumanConfidenceCall.IsForOneRequest(data) ||
            ValuesOf(data).Count > 0;

        /// <summary>
        /// True when the cloud service did not list the evidence key, and
        /// listed its name under another prefix or the name starts
        /// <c>51D_</c>.
        /// </summary>
        /// <param name="key">The evidence key.</param>
        /// <returns>True for such a key.</returns>
        private bool SkipsCacheFor(string key)
            => EvidenceKeyFilter is CloudEvidenceKeyFilter cloud
                ? cloud.Listed.Include(key) == false && cloud.HasListedName(key)
                : CloudEvidenceKeyFilter.IsStoredValue(key);

        /// <summary>
        /// A response made for one visitor is never stored in the results
        /// cache or served from it, as <see cref="MadeForOneVisitor(string, IReadOnlyDictionary{string, string})"/>
        /// decides. Every other response is cached. The response is read
        /// without waiting, because under lazy loading this runs inside
        /// the processing task.
        /// </summary>
        protected override bool CanCache(CloudRequestData aspectData) =>
            MadeForOneVisitor(
                aspectData?.JsonResponseIfSet,
                BrowserDerivedPropertyTypes()) == false;

        /// <summary>
        /// The top-level member that holds a 51Did.
        /// </summary>
        private const string FodIdMember = "fodid";

        /// <summary>
        /// The element whose JavaScript Properties the browser runs, such as
        /// the browser tests. The specification names no Property of it: the
        /// response's javascriptProperties list, or the accessible
        /// Properties' metadata type, says which are JavaScript.
        /// </summary>
        private const string BrowserDerivedMember = "browserderived";

        /// <summary>
        /// The top-level member that lists the response's JavaScript
        /// Properties, each as element.property.
        /// </summary>
        private const string JavaScriptPropertiesMember =
            "javascriptProperties";

        /// <summary>
        /// The member, in any element, that holds the HumanConfidence value.
        /// </summary>
        private const string HumanConfidenceMember = "humanconfidence";

        /// <summary>
        /// The HumanConfidence values that are not sealed. Any other text in
        /// the HumanConfidence member is a sealed result.
        /// </summary>
        private static readonly string[] UnsealedHumanConfidence =
        {
            "High",
            "Medium",
            "Low",
        };

        /// <summary>
        /// True when the response carries something made for one visitor,
        /// being a top-level fodid member, which holds a 51Did, the browser
        /// tests' script, or a sealed Human Confidence result. A sealed
        /// result is HumanConfidence text other than High, Medium or Low,
        /// whatever HumanConfidenceSource says, because a sealed result can
        /// be Passive or Active. Member names ignore letter case.
        /// </summary>
        /// <param name="json">The response, or null.</param>
        /// <returns>True if the response must not be cached.</returns>
        internal static bool MadeForOneVisitor(string json) =>
            MadeForOneVisitor(
                json,
                new Dictionary<string, string>());

        /// <summary>
        /// True when the response carries something made for one visitor,
        /// being a top-level fodid member, which holds a 51Did, a JavaScript
        /// Property of the browserderived element that holds a value, such as
        /// the browser tests' script, or a sealed Human Confidence result.
        /// A sealed result is HumanConfidence text other than High, Medium or
        /// Low, whatever HumanConfidenceSource says, because a sealed result
        /// can be Passive or Active. Member names ignore letter case.
        /// </summary>
        /// <param name="json">The response, or null.</param>
        /// <param name="browserDerivedTypes">The type of each browserderived
        /// Property the accessible Properties give, by lower case name, empty
        /// where they are not known.</param>
        /// <returns>True if the response must not be cached.</returns>
        internal static bool MadeForOneVisitor(
            string json,
            IReadOnlyDictionary<string, string> browserDerivedTypes)
        {
            if (string.IsNullOrEmpty(json) ||
                (Mentions(json, FodIdMember) == false &&
                Mentions(json, BrowserDerivedMember) == false &&
                Mentions(json, HumanConfidenceMember) == false))
            {
                return false;
            }
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(
                    JsonSurrogates.Replace(json));
            }
            catch (JsonException)
            {
                return false;
            }
            using (document)
            {
                var response = document.RootElement;
                if (response.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }
                foreach (var member in response.EnumerateObject())
                {
                    if (Named(member, FodIdMember))
                    {
                        return true;
                    }
                    if (member.Value.ValueKind == JsonValueKind.Object)
                    {
                        var element = member.Value;
                        if (Named(member, BrowserDerivedMember) &&
                            HoldsJavaScriptValue(
                                element, response, browserDerivedTypes))
                        {
                            return true;
                        }
                        if (element.EnumerateObject().Any(p =>
                            Named(p, HumanConfidenceMember) &&
                                IsSealed(p.Value)))
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// True where the browserderived element holds a value under a
        /// JavaScript Property. A Property is JavaScript where the response's
        /// javascriptProperties list names it as browserderived.&lt;name&gt;,
        /// in any letter case, or the accessible Properties give it the
        /// JavaScript type, the name matched in any letter case. Where
        /// neither names it, any non-empty browserderived Property counts,
        /// which can only refuse to cache. A Property the accessible
        /// Properties give another type, and which the list does not name, is
        /// not JavaScript, so it does not stop caching.
        /// </summary>
        private static bool HoldsJavaScriptValue(
            JsonElement browserDerived,
            JsonElement response,
            IReadOnlyDictionary<string, string> accessible)
        {
            var listed = JavaScriptPropertyNames(response);
            foreach (var property in browserDerived.EnumerateObject())
            {
                if (HasValue(property.Value) == false)
                {
                    continue;
                }
                var lower = property.Name.ToLowerInvariant();
                var knownOtherType =
                    accessible.TryGetValue(lower, out var type) &&
                    string.Equals(
                        type,
                        "JavaScript",
                        StringComparison.OrdinalIgnoreCase) == false;
                if (listed.Contains(lower) || knownOtherType == false)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The browserderived Property names the response's
        /// javascriptProperties list names, each lower case. An entry is
        /// browserderived.&lt;name&gt;, the element matched in any letter
        /// case.
        /// </summary>
        private static ISet<string> JavaScriptPropertyNames(
            JsonElement response)
        {
            var names = new HashSet<string>();
            if (TryGetMember(
                    response,
                    JavaScriptPropertiesMember,
                    out var array) &&
                array.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in array.EnumerateArray())
                {
                    if (entry.ValueKind == JsonValueKind.String)
                    {
                        var text = entry.GetString();
                        var dot = text.IndexOf('.');
                        if (dot > 0 && string.Equals(
                                text.Substring(0, dot),
                                BrowserDerivedMember,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            names.Add(text.Substring(dot + 1)
                                .ToLowerInvariant());
                        }
                    }
                }
            }
            return names;
        }

        /// <summary>
        /// True where a response value is present and not an empty or blank
        /// string.
        /// </summary>
        private static bool HasValue(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Undefined ||
                value.ValueKind == JsonValueKind.Null)
            {
                return false;
            }
            if (value.ValueKind == JsonValueKind.String)
            {
                return string.IsNullOrWhiteSpace(
                    value.GetString()) == false;
            }
            return true;
        }

        /// <summary>
        /// The type of each browserderived Property the accessible Properties
        /// give, by the Property's lower case name. Empty where the
        /// accessible Properties are not known yet or name no browserderived
        /// element.
        /// </summary>
        private IReadOnlyDictionary<string, string>
            BrowserDerivedPropertyTypes()
        {
            var types = new Dictionary<string, string>();
            IReadOnlyDictionary<string, ProductMetaData> products;
            try
            {
                products = PublicProperties;
            }
            catch
            {
                return types;
            }
            if (products != null)
            {
                foreach (var product in products)
                {
                    if (string.Equals(
                            product.Key,
                            BrowserDerivedMember,
                            StringComparison.OrdinalIgnoreCase) &&
                        product.Value?.Properties != null)
                    {
                        foreach (var property in product.Value.Properties)
                        {
                            if (property.Name != null &&
                                property.Type != null)
                            {
                                types[property.Name.ToLowerInvariant()] =
                                    property.Type;
                            }
                        }
                    }
                }
            }
            return types;
        }

        private static bool Mentions(string json, string name) =>
            json.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0;

        private static bool Named(JsonProperty property, string name) =>
            string.Equals(
                property.Name, name, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The member of a JSON object with the name, matched exactly where
        /// it can be and otherwise in any letter case.
        /// </summary>
        private static bool TryGetMember(
            JsonElement element,
            string name,
            out JsonElement value)
        {
            if (element.TryGetProperty(name, out value))
            {
                return true;
            }
            foreach (var property in element.EnumerateObject())
            {
                if (Named(property, name))
                {
                    value = property.Value;
                    return true;
                }
            }
            value = default;
            return false;
        }

        /// <summary>
        /// True for a string that is not blank.
        /// </summary>
        private static bool IsText(JsonElement value) =>
            value.ValueKind == JsonValueKind.String &&
            string.IsNullOrWhiteSpace(value.GetString()) == false;

        /// <summary>
        /// True for HumanConfidence text other than High, Medium or Low.
        /// </summary>
        private static bool IsSealed(JsonElement value) =>
            IsText(value) &&
            UnsealedHumanConfidence.Any(u => string.Equals(
                u,
                value.GetString().Trim(),
                StringComparison.OrdinalIgnoreCase)) == false;

        /// <summary>
        /// Issues a page for a page the server is about to render, and
        /// keeps a new transaction for it. The page loads the cloud
        /// service's client script from
        /// <see cref="HumanConfidencePage.ScriptUrl"/>, which carries the
        /// transaction, so the page sends the transaction to the cloud
        /// service itself. It sends <see cref="HumanConfidencePage.Id"/>
        /// back as humanconfidencepage beside its sealed result, and this
        /// engine redeems the sealed result with the transaction it kept,
        /// once. The transaction is never offered to the consumer.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#the-transaction">Specification</see>
        /// </summary>
        /// <returns>The page.</returns>
        public HumanConfidencePage IssueHumanConfidencePage() =>
            _transactions.Issue();

        /// <summary>
        /// Text from an answer, for a log entry or an error message. The
        /// License Key of every Cloud Request Engine in the Pipeline, each
        /// key of several joined in it, and the values the call holds for
        /// Human Confidence, are replaced whole on every call. The License
        /// Key's places are found first, and a match of another value that
        /// overlaps one is left out. Any other key in a license parameter is
        /// masked as <see cref="LicenseKeyMask"/> masks it.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md">Specification</see>
        /// </summary>
        private string Mask(string text, HumanConfidenceCall call)
        {
            var keys = LicenseKeysFor(null);
            var hidden = HiddenText.Hide(text, keys);
            var masked = LicenseKeyMask.MaskText(hidden);
            // Another key in a license parameter is masked first, and then
            // the values of the call are hidden in the masked text.
            return masked == hidden
                ? HiddenText.Hide(text, keys, call?.Hidden)
                : HiddenText.Hide(
                    masked, new[] { HiddenText.HIDDEN }, call?.Hidden);
        }

        /// <summary>
        /// Hides the License Key of every Cloud Request Engine in the
        /// Pipeline, and the values the call holds for Human Confidence, in
        /// the message of each exception a task failed with. Each stays the
        /// same object, and nothing else on it is read or changed.
        /// See <see cref="HiddenText.HideIn"/>.
        /// </summary>
        private void HideIn(
            AggregateException failure, HumanConfidenceCall call)
        {
            var keys = LicenseKeysFor(null);
            foreach (var exception in failure.InnerExceptions)
            {
                HiddenText.HideIn(exception, keys, call?.Hidden);
            }
        }

        /// <summary>
        /// The values of the calls this engine made for one flow data, and the
        /// errors it raised, to make the text of a log entry from.
        /// </summary>
        private sealed class Kept
        {
            public ConcurrentQueue<string> Values { get; } =
                new ConcurrentQueue<string>();

            public void Hide(string value)
            {
                if (value != null)
                {
                    Values.Enqueue(value);
                }
            }

            public ConcurrentQueue<Exception> Failures { get; } =
                new ConcurrentQueue<Exception>();
        }

        /// <summary>
        /// What is kept for each flow data, for as long as the flow data is
        /// held, and no longer.
        /// </summary>
        private readonly ConditionalWeakTable<IFlowData, Kept> _kept =
            new ConditionalWeakTable<IFlowData, Kept>();

        private Kept KeptFor(IFlowData data) =>
            _kept.GetValue(data, _ => new Kept());

        /// <summary>
        /// The text for an error that cannot be read.
        /// </summary>
        internal const string UNREADABLE_ERROR = "The error cannot be read.";

        /// <summary>
        /// The text of a log entry about an error, with the License Key of each
        /// Cloud Request Engine in the Pipeline, the sealed result, and the
        /// transaction left out, whichever element of the Pipeline reports
        /// it. The transaction kept for the page the request names is left
        /// out whether or not it is sent, and so is one the request came
        /// with. An error of this engine is always given as
        /// text, being one it reports, or one it raised that another element
        /// reports, on its own or as a cause. An error of the recovery period
        /// is given without the earlier failure that caused it, which has an
        /// entry of its own.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md">Specification</see>
        /// </summary>
        /// <param name="exception">The error.</param>
        /// <param name="text">The text to log.</param>
        /// <param name="element">The element that reports the error.</param>
        /// <param name="data">The flow data, or null.</param>
        /// <returns>
        /// The text with the values hidden, or null where the error is not
        /// this engine's own and the text has none of them.
        /// </returns>
        protected override string ErrorLogText(
            Exception exception,
            string text,
            IFlowElement element,
            IFlowData data)
        {
#pragma warning disable CA1031 // A log entry must not raise an error.
            try
            {
                return TextFor(exception, text, element, data);
            }
            catch (Exception)
            {
                return UNREADABLE_ERROR;
            }
#pragma warning restore CA1031
        }

        private string TextFor(
            Exception exception,
            string text,
            IFlowElement element,
            IFlowData data)
        {
            var keys = LicenseKeysFor(data);
            Kept kept = null;
            var values = new List<string>();
            if (data != null)
            {
                _kept.TryGetValue(data, out kept);
                values.AddRange(ValuesOf(data));
            }
            if (element != this && IsOwn(exception, kept) == false)
            {
                var hidden = HiddenText.HideAgain(text, keys, values);
                return hidden == text ? null : hidden;
            }
            // The text can hold what replaced a value already, and that is
            // not searched again.
            return HiddenText.Hide(
                LicenseKeyMask.MaskText(HiddenText.Hide(
                    WithoutEarlierFailure(exception, text), keys)),
                new[] { HiddenText.HIDDEN },
                values);
        }

        /// <summary>
        /// The License Keys of every Cloud Request Engine in the Pipelines,
        /// those in a parallel group included. An entry leaves out all of
        /// them before any value of the request, whichever engine makes its
        /// text.
        /// </summary>
        internal static IReadOnlyList<string> LicenseKeysOf(
            IEnumerable<IPipeline> pipelines) =>
            pipelines
                .SelectMany(EnginesOf)
                .SelectMany(e => e._licenseKeys)
                .Distinct()
                .ToList();

        /// <summary>
        /// Every Cloud Request Engine in the Pipeline.
        /// </summary>
        private static IEnumerable<CloudRequestEngine> EnginesOf(
            IPipeline pipeline) =>
            ((pipeline as Core.FlowElements.Pipeline)?.EveryFlowElement ??
                pipeline?.FlowElements ?? Enumerable.Empty<IFlowElement>())
                .OfType<CloudRequestEngine>();

        /// <summary>
        /// The values of the request to hide in entries and messages, being
        /// those in the Evidence, and the values of every Cloud Request Engine
        /// in the Pipeline, each of which has its own transactions.
        /// </summary>
        internal static IReadOnlyList<string> ValuesOf(IFlowData data) =>
            HumanConfidenceCall.ValuesSent(data)
                .Concat(EnginesOf(data.Pipeline)
                    .SelectMany(e => e.ValuesKept(data)))
                .ToList();

        /// <summary>
        /// The transaction this engine keeps for the page the request names,
        /// which stays kept, and the values of the calls it made.
        /// </summary>
        private List<string> ValuesKept(IFlowData data)
        {
            var values = new List<string>();
            // Read before the values kept, which have it once a call has
            // taken it.
            var transaction = HumanConfidenceCall.TransactionKept(
                data, _transactions);
            if (transaction != null)
            {
                values.Add(transaction);
            }
            if (_kept.TryGetValue(data, out var kept))
            {
                values.AddRange(kept.Values);
            }
            return values;
        }

        /// <summary>
        /// This engine's License Key, and that of every Cloud Request Engine
        /// in the Pipeline of the flow data, or, with no flow data, in the
        /// Pipelines this engine is in.
        /// </summary>
        private List<string> LicenseKeysFor(IFlowData data) =>
            LicenseKeysOf(
                data?.Pipeline == null ? Pipelines : new[] { data.Pipeline })
                .Concat(_licenseKeys)
                .ToList();

        /// <summary>
        /// True where the exception, or a cause of it, is of a type only a
        /// Cloud Request Engine raises, or is the same object as one this
        /// engine raised for the flow data, or a cause of that.
        /// </summary>
        private static bool IsOwn(Exception exception, Kept kept)
        {
            if (Causes(exception).Any(one => one is CloudRequestException ||
                one is CloudRequestEngineTemporarilyUnavailableException))
            {
                return true;
            }
            if (kept == null || kept.Failures.IsEmpty)
            {
                return false;
            }
            var raised = kept.Failures.SelectMany(Causes).ToList();
            return Causes(exception).Any(
                one => raised.Any(r => ReferenceEquals(r, one)));
        }

        /// <summary>
        /// The text of an error, or of the recovery period's own part of it
        /// where the error is one of the recovery period and the text has its
        /// cause.
        /// </summary>
        private static string WithoutEarlierFailure(
            Exception exception, string text)
        {
            const string cause = " ---> ";
            var recovering = Causes(exception)
                .OfType<CloudRequestEngineTemporarilyUnavailableException>()
                .FirstOrDefault();
            if (recovering == null || text.Contains(cause) == false)
            {
                return text;
            }
            var own = $"{recovering.GetType()}: {recovering.Message}";
            return recovering.InnerException is
                    PipelineTemporarilyUnavailableException since
                ? $"{own}{cause}{since.GetType()}: {since.Message}"
                : own;
        }

        /// <summary>
        /// An exception and all its causes.
        /// </summary>
        private static IEnumerable<Exception> Causes(Exception exception)
        {
            var next = new Stack<Exception>();
            next.Push(exception);
            while (next.Count > 0)
            {
                var one = next.Pop();
                yield return one;
                if (one is AggregateException several)
                {
                    foreach (var inner in several.InnerExceptions)
                    {
                        next.Push(inner);
                    }
                }
                else if (one.InnerException != null)
                {
                    next.Push(one.InnerException);
                }
            }
        }

        /// <summary>
        /// All an error outside a request prints, as a log entry holds it.
        /// </summary>
        internal string ErrorText(Exception exception)
        {
#pragma warning disable CA1031 // A log entry must not raise an error.
            try
            {
                return TextFor(
                    exception, exception.ToString(), this, null);
            }
            catch (Exception)
            {
                return UNREADABLE_ERROR;
            }
#pragma warning restore CA1031
        }

        /// <summary>
        /// The response with the License Key, and each key of several joined
        /// in it, left out of every string, member name, and number in it, at
        /// any depth and in any letter case. The reason a Property has no
        /// value leaves out the values a log entry of the request does, and
        /// nothing else in the response is changed.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#what-a-package-never-exposes">Specification</see>
        /// </summary>
        /// <param name="json">The response.</param>
        /// <param name="call">The call it answers, or null.</param>
        /// <returns>The response with the values hidden.</returns>
        private string HideKey(string json, HumanConfidenceCall call) =>
            HiddenText.HideInJson(
                json, _licenseKeys, call?.Hidden, LicenseKeysFor(null));

        /// <summary>
        /// The entries of a list in an answer, as text. A number and a date
        /// are as they were sent, and a null is empty. A text in place of the
        /// list is its only entry.
        /// </summary>
        private static IEnumerable<string> ReadTexts(JsonElement list)
        {
            if (list.ValueKind == JsonValueKind.String)
            {
                yield return list.GetString();
            }
            if (list.ValueKind != JsonValueKind.Array)
            {
                yield break;
            }
            foreach (var item in list.EnumerateArray())
            {
                switch (item.ValueKind)
                {
                    case JsonValueKind.Object:
                    case JsonValueKind.Array:
                        break;
                    case JsonValueKind.Number:
                        yield return item.GetRawText();
                        break;
                    default:
                        // A null is empty, and true or false is True or
                        // False.
                        yield return item.ToString();
                        break;
                }
            }
        }

        /// <summary>
        /// The error of reading a text that is not JSON, or null where it can
        /// be read.
        /// </summary>
        private static Exception ParseFailure(string text)
        {
            try
            {
                CloudRequestData.Parse(text);
                return null;
            }
            catch (JsonException ex)
            {
                return ex;
            }
        }

        /// <summary>
        /// Generate the Content to send in the POST request. Each Evidence
        /// value but those <see cref="IsNeverShared"/> and
        /// <see cref="IsLeftOutUnlessListed"/> leave out is sent
        /// under its key with the prefix removed, and Referer is sent
        /// without its query string (<see cref="SentEvidence"/>). Keys
        /// ignore letter case, so one name under two prefixes is one field,
        /// sent with the name and value of the key that wins by the
        /// precedence in evidence.md, being query, header, cookie, server,
        /// fiftyone and location, then any other prefix alphabetically. The
        /// groups are added lowest precedence first, so a later key replaces
        /// an earlier one, and a replacement by a key other than a query key
        /// is logged as a warning.
        /// </summary>
        /// <param name="data"></param>
        /// <param name="call">
        /// What the request carries for Human Confidence, which is added
        /// after the Evidence so that Evidence cannot replace it.
        /// </param>
        /// <returns>Evidence in a FormUrlEncodedContent object</returns>
        private FormUrlEncodedContent GetContent(
            IFlowData data,
            HumanConfidenceCall call)
        {
            var queryData = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);

            if (string.IsNullOrWhiteSpace(_endpointsAndKeys.ResourceKey) == false)
            {
                queryData.Add("resource", _endpointsAndKeys.ResourceKey);
            }

            if (string.IsNullOrWhiteSpace(_endpointsAndKeys.LicenseKey) == false)
            {
                queryData.Add("license", _endpointsAndKeys.LicenseKey);
            }

            // A call that redeems names HumanConfidence and
            // HumanConfidenceSource even where the configured list does
            // not, or where none is configured, and only the configured
            // list is compared with the answer.
            // See https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#redeeming-through-the-json-call
            var values = (HasRequestedProperties
                ? _endpointsAndKeys.RequestedProperties
                : Enumerable.Empty<string>()).ToList();
            if (call.SealedResult != null)
            {
                foreach (var name in HUMAN_CONFIDENCE_PROPERTIES)
                {
                    if (values.Contains(
                        name, StringComparer.OrdinalIgnoreCase) == false)
                    {
                        values.Add(name);
                    }
                }
            }
            if (values.Count > 0)
            {
                queryData.Add("values", string.Join(",", values));
            }

            // The request carries no Evidence that usage sharing never
            // shares, and each value as usage sharing shares it.
            // See https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/cloud-request-engine.md#processing
            var evidence = data.GetEvidence().AsDictionary()
                .Where(e => IsNeverShared(e.Key, data.Pipeline) == false)
                .Where(e => IsLeftOutUnlessListed(e.Key) == false)
                .ToDictionary(
                    e => e.Key,
                    e => SentEvidence.Value(e.Key, e.Value));

            // A transaction or challenge from the request is left out only
            // where the request carries a sealed result, or a value named
            // humanconfidence under another key, each tested by
            // SealedResultFlowCache.IsSealedResult. Any other request,
            // including one whose humanconfidence is empty or only white
            // space, sends them unchanged, as the cloud reads a transaction
            // the caller issued on an ordinary call.
            // See https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#redeeming-through-the-json-call
            var dropTransactions = HumanConfidenceCall.IsForOneRequest(data);

            // Add the other evidence lowest precedence first, being other
            // prefixes in reverse alphabetical order of the prefix in lower
            // case, then of the whole key, then location,
            // fiftyone and server, leaving out the web request a web
            // integration adds for usage sharing, which is an object rather
            // than a value to send.
            AddQueryData(data, call, queryData, evidence, dropTransactions, evidence
                .Where(e =>
                    KeyHasPrefix(e, Core.Constants.EVIDENCE_QUERY_PREFIX) == false &&
                    KeyHasPrefix(e, Core.Constants.EVIDENCE_HTTPHEADER_PREFIX) == false &&
                    KeyHasPrefix(e, Core.Constants.EVIDENCE_COOKIE_PREFIX) == false &&
                    string.Equals(e.Key, Core.Constants.EVIDENCE_HTTPREQUEST_KEY,
                        StringComparison.OrdinalIgnoreCase) == false)
                .OrderByDescending(e => OtherPrefixRank(e.Key))
                .ThenByDescending(e => PrefixOf(e.Key).ToLowerInvariant(),
                    StringComparer.Ordinal)
                .ThenByDescending(e => e.Key.ToLowerInvariant(),
                    StringComparer.Ordinal));
            // Add cookie evidence.
            AddQueryData(data, call, queryData, evidence, dropTransactions, evidence
                .Where(e => KeyHasPrefix(e, Core.Constants.EVIDENCE_COOKIE_PREFIX)));
            // Add header evidence.
            AddQueryData(data, call, queryData, evidence, dropTransactions, evidence
                .Where(e => KeyHasPrefix(e, Core.Constants.EVIDENCE_HTTPHEADER_PREFIX)));
            // Add query evidence.
            AddQueryData(data, call, queryData, evidence, dropTransactions, evidence
                .Where(e => KeyHasPrefix(e, Core.Constants.EVIDENCE_QUERY_PREFIX)));

            // The sealed result and the transaction come from the engine
            // alone, after the Evidence, as the Human Confidence
            // specification's section on redeeming through the JSON call
            // sets out.
            if (call.SealedResult != null)
            {
                queryData.Add(HumanConfidenceCall.SEALED_RESULT_FIELD,
                    call.SealedResult);
            }
            if (call.Transaction != null)
            {
                queryData.Add(HumanConfidenceCall.TRANSACTION_FIELD,
                    call.Transaction);
            }

            var content = new FormUrlEncodedContent(queryData);
            return content;
        }
        
        /// <summary>
        /// True for Evidence that usage sharing never shares, whatever its
        /// configuration, which the request never carries either. That is
        /// a header that <see cref="SentEvidence.IsNeverSent"/> names, a
        /// query key that <see cref="SentEvidence.IsRequestKey"/> names, a key
        /// in <see cref="NEVER_SHARED_EVIDENCE"/>, a key in
        /// <see cref="ACCEPTED_ONLY_EVIDENCE"/> that no Flow Element in the
        /// Pipeline accepts, a cookie whose name does not start 51D_, and a
        /// query key whose name does not start 51D_ and that no Flow
        /// Element in the Pipeline accepts. A header called Request-Method
        /// is left out as well, because 'request-method' in the request is
        /// always the method of the request line. Every other header but
        /// Cookie, Authorization, and Proxy-Authorization is sent, whether
        /// or not the cloud service lists it, except the three that
        /// <see cref="IsLeftOutUnlessListed"/> leaves out. Letter case is
        /// ignored.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/usage-sharing-element.md#what-is-never-shared">Specification</see>
        /// </summary>
        /// <param name="key">The Evidence key.</param>
        /// <param name="pipeline">
        /// The Pipeline whose Flow Elements decide which query keys are
        /// sent, or null.
        /// </param>
        /// <returns>True if the request must not carry the key.</returns>
        private static bool IsNeverShared(string key, IPipeline pipeline)
        {
            if (SentEvidence.IsNeverSent(key) ||
                SentEvidence.IsRequestKey(key) ||
                key.Equals(REQUEST_METHOD_HEADER_KEY,
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            for (int i = 0; i < NEVER_SHARED_EVIDENCE.Length; i++)
            {
                if (key.Equals(NEVER_SHARED_EVIDENCE[i],
                        StringComparison.OrdinalIgnoreCase) ||
                    key.EndsWith(NEVER_SHARED_EVIDENCE_SUFFIXES[i],
                        StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            for (int i = 0; i < ACCEPTED_ONLY_EVIDENCE.Length; i++)
            {
                if ((key.Equals(ACCEPTED_ONLY_EVIDENCE[i],
                        StringComparison.OrdinalIgnoreCase) ||
                    key.EndsWith(ACCEPTED_ONLY_EVIDENCE_SUFFIXES[i],
                        StringComparison.OrdinalIgnoreCase)) &&
                    pipeline?.EvidenceKeyFilter.Include(key) != true)
                {
                    return true;
                }
            }
            if (key.StartsWith(COOKIE_KEY_PREFIX,
                StringComparison.OrdinalIgnoreCase))
            {
                return IsStoredValueName(key, COOKIE_KEY_PREFIX) == false;
            }
            if (key.StartsWith(QUERY_KEY_PREFIX,
                StringComparison.OrdinalIgnoreCase))
            {
                return IsStoredValueName(key, QUERY_KEY_PREFIX) == false &&
                    pipeline?.EvidenceKeyFilter.Include(key) != true;
            }
            return false;
        }

        /// <summary>
        /// True for a key in <see cref="LISTED_ONLY_EVIDENCE"/> that the
        /// cloud service does not list, or while its list is not there.
        /// Letter case is ignored. This reads the list only where it has
        /// been fetched, so it never makes a request and never throws. The
        /// getter of <see cref="EvidenceKeyFilter"/> can do both.
        /// </summary>
        /// <param name="key">The Evidence key.</param>
        /// <returns>True if the request must not carry the key.</returns>
        private bool IsLeftOutUnlessListed(string key) =>
            LISTED_ONLY_EVIDENCE.Contains(
                key, StringComparer.OrdinalIgnoreCase) &&
            (_lazyEvidenceKeyFilter.IsValueCreated &&
            _lazyEvidenceKeyFilter.Value is CloudEvidenceKeyFilter cloud &&
            cloud.Listed.Include(key)) == false;

        /// <summary>
        /// True when the name after the prefix starts 51D_. Letter case is
        /// ignored.
        /// </summary>
        /// <param name="key">The Evidence key.</param>
        /// <param name="prefix">The key's prefix, with its separator.</param>
        /// <returns>True if the name starts 51D_.</returns>
        private static bool IsStoredValueName(string key, string prefix) =>
            string.Compare(
                key, prefix.Length,
                CloudEvidenceKeyFilter.StoredValuePrefix, 0,
                CloudEvidenceKeyFilter.StoredValuePrefix.Length,
                StringComparison.OrdinalIgnoreCase) == 0;

        /// <summary>
        /// The prefix of an Evidence key, being the part before its first
        /// separator, or the whole key where it has none.
        /// </summary>
        /// <param name="key">The Evidence key.</param>
        /// <returns>The prefix.</returns>
        private static string PrefixOf(string key)
        {
            int separatorIndex = key.IndexOfAny(EVIDENCE_SEPARATOR_CHAR_ARRAY);
            return separatorIndex >= 0
                ? key.Substring(0, separatorIndex)
                : key;
        }

        /// <summary>
        /// The name of an Evidence key after its prefix, being the part
        /// after its first separator, or the whole key where it has none.
        /// </summary>
        /// <param name="key">The Evidence key.</param>
        /// <returns>The name.</returns>
        private static string NameOf(string key)
        {
            int separatorIndex = key.IndexOfAny(EVIDENCE_SEPARATOR_CHAR_ARRAY);
            return separatorIndex >= 0
                ? key.Substring(separatorIndex + 1)
                : key;
        }

        /// <summary>
        /// The precedence of a key that is not a query, header or cookie
        /// key, lower first, being server, fiftyone and location as
        /// evidence.md lists them, then any other prefix.
        /// </summary>
        /// <param name="key">The Evidence key.</param>
        /// <returns>The rank, where a lower rank wins.</returns>
        private static int OtherPrefixRank(string key)
        {
            var prefix = PrefixOf(key);
            for (int i = 0; i < OTHER_PREFIX_PRECEDENCE.Length; i++)
            {
                if (prefix.Equals(OTHER_PREFIX_PRECEDENCE[i],
                    StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
            return OTHER_PREFIX_PRECEDENCE.Length;
        }

        /// <summary>
        /// Check that the key of a KeyValuePair has the given prefix.
        /// </summary>
        /// <param name="item">The KeyValuePair to check.</param>
        /// <param name="prefix">The prefix to check for.</param>
        /// <returns>True if the key has the prefix.</returns>
        private static bool KeyHasPrefix(
            KeyValuePair<string, object> item,
            string prefix)
        {
            // Compare the portion of the key before the first separator
            // in place, avoiding the string array that Split allocates
            // for every evidence entry.
            var key = item.Key;
            int separatorIndex = key.IndexOfAny(EVIDENCE_SEPARATOR_CHAR_ARRAY);
            int prefixLength = separatorIndex >= 0 ? separatorIndex : key.Length;
            return prefixLength == prefix.Length &&
                string.Compare(key, 0, prefix, 0, prefixLength,
                    StringComparison.InvariantCultureIgnoreCase) == 0;
        }

        /// <summary>
        /// Check whether a field name is one the engine sends from its own
        /// configuration, being the Resource Key and License Key, or one the
        /// cloud also reads as a key or a property list, or one of the Human
        /// Confidence fields that only the engine sends, being the sealed
        /// result, and, where <paramref name="dropTransactions"/> is true,
        /// the transaction and the transaction's older name challenge, or
        /// the page id, which stays on this server. Letter case is ignored.
        /// </summary>
        /// <param name="name">The field name, without any prefix.</param>
        /// <param name="dropTransactions">
        /// True where the request carries a sealed result, or a value
        /// named humanconfidence under another key.
        /// </param>
        /// <returns>True if Evidence must not supply the field.</returns>
        private static bool IsReservedField(string name, bool dropTransactions)
        {
            return name.Equals("resource",
                    StringComparison.OrdinalIgnoreCase) ||
                name.Equals("license",
                    StringComparison.OrdinalIgnoreCase) ||
                name.Equals("licence",
                    StringComparison.OrdinalIgnoreCase) ||
                name.Equals("values",
                    StringComparison.OrdinalIgnoreCase) ||
                name.Equals(HumanConfidenceCall.SEALED_RESULT_FIELD,
                    StringComparison.OrdinalIgnoreCase) ||
                (dropTransactions && (
                    name.Equals(HumanConfidenceCall.TRANSACTION_FIELD,
                        StringComparison.OrdinalIgnoreCase) ||
                    name.Equals(HumanConfidenceCall.CHALLENGE_FIELD,
                        StringComparison.OrdinalIgnoreCase))) ||
                name.Equals(HumanConfidenceCall.PAGE_FIELD,
                    StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Add query data to the evidence.
        /// </summary>
        /// <param name="data">
        /// The flow data.
        /// </param>
        /// <param name="call">
        /// The call, whose values a warning leaves out.
        /// </param>
        /// <param name="queryData">
        /// The destination dictionary to add query data to.
        /// </param>
        /// <param name="allEvidence">
        /// All evidence in the flow data. This is used to report which 
        /// evidence keys are conflicting.
        /// </param>
        /// <param name="dropTransactions">
        /// True where a transaction or challenge from the request is left
        /// out.
        /// </param>
        /// <param name="evidence">
        /// Evidence to add to the query Data.
        /// </param>
        private void AddQueryData(
            IFlowData data,
            HumanConfidenceCall call,
            Dictionary<string, string> queryData,
            IReadOnlyDictionary<string, object> allEvidence,
            bool dropTransactions,
            IEnumerable<KeyValuePair<string, object>> evidence)
        {
            foreach (var item in evidence)
            {
                // Get the key parts without allocating the string array
                // that Split would create for every evidence entry.
                int separatorIndex =
                    item.Key.IndexOfAny(EVIDENCE_SEPARATOR_CHAR_ARRAY);
                var prefix = separatorIndex >= 0
                    ? item.Key.Substring(0, separatorIndex)
                    : item.Key;
                var suffix = separatorIndex >= 0
                    ? item.Key.Substring(separatorIndex + 1)
                    : item.Key;

                // Evidence never supplies the request's own fields.
                if (IsReservedField(suffix, dropTransactions))
                {
                    continue;
                }

                // Check and add the evidence to the query parameters.
                if (queryData.ContainsKey(suffix) == false)
                {
                    queryData.Add(suffix, item.Value.ToString());
                }
                // If the queryParameter exists already...
                else
                {
                    // Get the conflicting pieces of evidence and then log a 
                    // warning, if the evidence prefix is not query. Otherwise
                    // a warning is not needed as query evidence is expected 
                    // to overwrite any existing evidence with the same suffix.
                    if (prefix.Equals(Core.Constants.EVIDENCE_QUERY_PREFIX, 
                        StringComparison.InvariantCultureIgnoreCase) == false)
                    {
                        // A conflict is another key whose whole name after
                        // its prefix is the same. The warning gives the keys.
                        var conflicts = allEvidence
                            .Where(e => e.Key != item.Key)
                            .Where(e => NameOf(e.Key).Equals(suffix,
                                StringComparison.OrdinalIgnoreCase))
                            .Select(e => e.Key);

                        Logger?.LogWarning(HiddenText.Hide(
                            $"'{item.Key}' evidence conflicts " +
                            $"with '{string.Join("', '", conflicts)}'",
                            LicenseKeysFor(data),
                            call.Hidden));
                    }
                    // Replace the existing field, name and value, so the
                    // name sent is the winning key's.
                    queryData.Remove(suffix);
                    queryData.Add(suffix, item.Value.ToString());
                }
            }
        }

        /// <summary>
        /// Cleanup any unmanaged resources
        /// </summary>
        protected override void UnmanagedResourcesCleanup()
        {
        }

        /// <summary>
        /// Cleanup the managed resources, the transactions among them.
        /// </summary>
        protected override void ManagedResourcesCleanup()
        {
            _transactions.Dispose();
            base.ManagedResourcesCleanup();
        }

        /// <summary>
        /// Get the properties that are available from the cloud service.
        /// </summary>
        /// <returns>
        /// The value to be saved into <see cref="PublicProperties"/>
        /// </returns>
        /// <exception cref="CloudRequestException">
        /// Thrown if there is an error from the cloud service or
        /// there is no data in the response.
        /// </exception>
        private IReadOnlyDictionary<string, ProductMetaData> GetCloudProperties()
        {
            ThrowIfStillRecovering();
            var jsonResult = string.Empty;
            Func<string> ErrorMessage = () => 
                "Failed to retrieve available properties " +
                $"from cloud service at {_endpointsAndKeys.PropertiesEndpoint}.";

            // A resource key alone goes in the query string as it always
            // has. A license key is posted in the body, with the resource
            // key if there is one, so it never appears in a URL. The cloud
            // service answers with everything the keys entitle.
            var hasLicenseKey =
                string.IsNullOrWhiteSpace(_endpointsAndKeys.LicenseKey) == false;
            var url = hasLicenseKey
                ? _endpointsAndKeys.PropertiesEndpoint
                : $"{_endpointsAndKeys.PropertiesEndpoint}?resource={_endpointsAndKeys.ResourceKey}";
            using (var requestMessage = new HttpRequestMessage(
                hasLicenseKey ? HttpMethod.Post : HttpMethod.Get, url))
            {
                if (hasLicenseKey)
                {
                    var credentials = new Dictionary<string, string>();
                    if (string.IsNullOrWhiteSpace(
                        _endpointsAndKeys.ResourceKey) == false)
                    {
                        credentials.Add(
                            "resource", _endpointsAndKeys.ResourceKey);
                    }
                    credentials.Add("license", _endpointsAndKeys.LicenseKey);
                    requestMessage.Content =
                        new FormUrlEncodedContent(credentials);
                }
                try
                {
                    jsonResult = AmendSendAndProcess(
                        requestMessage,
                        checkForErrorMessages: true,
                        out _);
                }
                catch (Exception)
                {
                    Logger?.LogError(ErrorMessage());
                    throw;
                }
            }

            if (string.IsNullOrEmpty(jsonResult) == false)
            {
                var accessiblePropertyData = JsonSerializer
                    .Deserialize<LicencedProducts>(jsonResult, ReadOptions);

                return accessiblePropertyData.Products;
            }
            else
            {
                throw new Exception(ErrorMessage());
            }
        }

        /// <summary>
        /// Get the evidence keys that can be consumed by the cloud service.
        /// </summary>
        /// <returns>
        /// The value to be saved into <see cref="EvidenceKeyFilter"/>.
        /// </returns>
        private IEvidenceKeyFilter GetCloudEvidenceKeys()
        {
            ThrowIfStillRecovering();
            var jsonResult = string.Empty;
            Func<string> ErrorMessage = () => 
                "Failed to retrieve evidence keys " +
                $"from cloud service at {_endpointsAndKeys.EvidenceKeysEndpoint}.";

            using (var requestMessage =
                new HttpRequestMessage(HttpMethod.Get, _endpointsAndKeys.EvidenceKeysEndpoint))
            {
                try
                {
                    // Note - Don't check for error messages in the response
                    // as it is a flat JSON array.
                    jsonResult = AmendSendAndProcess(
                        requestMessage,
                        checkForErrorMessages: false,
                        out _);
                }
                catch (Exception)
                {
                    Logger?.LogError(ErrorMessage());
                    throw;
                }
            }

            if (string.IsNullOrEmpty(jsonResult) == false)
            {
                var evidenceKeys = JsonSerializer
                    .Deserialize<List<string>>(jsonResult, ReadOptions);
                return new CloudEvidenceKeyFilter(evidenceKeys);
            }
            else
            {
                Logger?.LogWarning(ErrorMessage());
                return null;
            }
        }

        /// <summary>
        /// Add the common headers to the specified message and send it.
        /// </summary>
        /// <param name="request">
        /// The request to send
        /// </param>
        /// <param name="call">
        /// What the request carries for Human Confidence, or null.
        /// </param>
        /// <returns>
        /// The response
        /// </returns>
        private HttpResponseMessage AddCommonHeadersAndSend(
            HttpRequestMessage request,
            HumanConfidenceCall call)
        {
            ThrowIfStillRecovering();
            if (string.IsNullOrEmpty(_endpointsAndKeys.CloudRequestOrigin) == false &&
                (request.Headers.Contains(Constants.ORIGIN_HEADER_NAME) == false ||
                request.Headers.GetValues(Constants.ORIGIN_HEADER_NAME).Contains(
                    _endpointsAndKeys.CloudRequestOrigin) == false))
            {
                request.Headers.Add(Constants.ORIGIN_HEADER_NAME, _endpointsAndKeys.CloudRequestOrigin);
            }
            return Send(request, call);
        }

        /// <summary>
        /// Send a request and wait for the response. A failure is thrown as
        /// a <see cref="CloudRequestException"/> whose inner exception is an
        /// <see cref="AggregateException"/> holding the cause. A redirect is
        /// never followed: an answer from 300 to 399 is a failure whose
        /// message names the endpoint, without its query string, and the
        /// status code, and holds nothing else from the request or the
        /// answer.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/cloud-request-engine.md#http-requests">Specification</see>
        /// </summary>
        /// <param name="request">
        /// The request to send
        /// </param>
        /// <param name="call">
        /// What the request carries for Human Confidence, or null.
        /// </param>
        /// <returns>
        /// The response
        /// </returns>
        /// <exception cref="CloudRequestException">
        /// Thrown where the request does not complete, or the answer is a
        /// redirect.
        /// </exception>
        private HttpResponseMessage Send(
            HttpRequestMessage request,
            HumanConfidenceCall call)
        {
            HttpResponseMessage response;
            Task<HttpResponseMessage> task;
            try
            {
                task = StartSend(request);
            }
#pragma warning disable CA1031 // Reported through the task, as Task.Run did.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                // SendAsync can throw before it returns a task, for
                // example when the HttpClient has been disposed.
                task = Task.FromException<HttpResponseMessage>(ex);
            }
            try
            {
                task.Wait();
                response = task.Result;
            }
            catch (AggregateException httpException)
            {
                HideIn(httpException, call);
                throw new CloudRequestException(
                    Messages.ExceptionCloudResponseFailure,
                    httpException);
            }
            var status = (int)response.StatusCode;
            if (status >= 300 && status <= 399)
            {
                response.Dispose();
                throw new CloudRequestException(
                    string.Format(CultureInfo.InvariantCulture,
                        REDIRECT_MESSAGE,
                        request.RequestUri.GetLeftPart(UriPartial.Path),
                        status),
                    status,
                    new Dictionary<string, string>());
            }
            return response;
        }

        /// <summary>
        /// True on .NET 5 or later on Windows, where starting the request on
        /// the calling thread lets a burst of requests on a busy thread pool
        /// finish sooner. Elsewhere the request starts on a thread-pool
        /// thread. On Linux and macOS the end of a request waits behind
        /// work already queued to the thread pool whichever thread starts
        /// it, so starting it sooner would only start HttpClient's timeout
        /// sooner. On .NET Framework, HttpClientHandler starts the request
        /// on the thread pool itself.
        /// </summary>
        private static readonly bool StartOnCallingThread =
            Environment.Version.Major >= 5 &&
            RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

        /// <summary>
        /// Start the request. Where <see cref="StartOnCallingThread"/>
        /// allows, it starts on the calling thread, so the engine queues no
        /// work of its own to the thread pool while this thread waits. The
        /// synchronization context is removed while the request starts, so
        /// a handler's continuations never wait for the thread that is
        /// blocked on the response. Inside a task on a scheduler other than
        /// the default, the request starts on the thread pool for the same
        /// reason.
        /// </summary>
        private Task<HttpResponseMessage> StartSend(HttpRequestMessage request)
        {
            if (StartOnCallingThread == false ||
                TaskScheduler.Current != TaskScheduler.Default)
            {
                return Task.Run(() => _httpClient.SendAsync(request));
            }
            var context = SynchronizationContext.Current;
            if (context == null)
            {
                return _httpClient.SendAsync(request);
            }
            SynchronizationContext.SetSynchronizationContext(null);
            try
            {
                return _httpClient.SendAsync(request);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(context);
            }
        }
    }
}
