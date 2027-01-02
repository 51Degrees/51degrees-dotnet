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

using FiftyOne.Pipeline.Core.Configuration;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Core.Services;
using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using FiftyOne.Pipeline.Engines.Services;
using FiftyOne.Pipeline.JavaScriptBuilder.FlowElement;
using FiftyOne.Pipeline.JsonBuilder.FlowElement;
using FiftyOne.Pipeline.Web.Framework.Configuration;
using FiftyOne.Pipeline.Web.Framework.Providers;
using FiftyOne.Pipeline.Web.Shared;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading;
using System.Web;
using System.Web.Hosting;

namespace FiftyOne.Pipeline.Web.Framework
{
    /// <summary>
    /// Singleton class which contains an IPipeline build from a configuration
    /// file, and some extra options which are available in a web environment.
    /// </summary>
    public class WebPipeline
    {
        private static WebPipeline _instance = null;

        /// <summary>
        /// Whether or not client-side properties are enabled. If they are,
        /// then a 51Degrees.core.js will be served by the server.
        /// </summary>
        public bool ClientSideEvidenceEnabled => _options.ClientSideEvidenceEnabled;

        /// <summary>
        /// Whether or not set header properties are enabled.
        /// </summary>
        public bool SetHeaderPropertiesEnabled => _options.UseSetHeaderProperties;

        /// <summary>
        /// The path of the request that is answered with the client-side
        /// JavaScript.
        /// </summary>
        public string JavaScriptPath => _options.JavaScriptPath;

        /// <summary>
        /// The path of the request that is answered with the client-side
        /// JSON.
        /// </summary>
        public string JsonPath => _options.JsonPath;

        /// <summary>
        /// Extra pipeline options which only apply to an implementation in a
        /// web server.
        /// </summary>
        private readonly PipelineWebIntegrationOptions _options;

        /// <summary>
        /// Lock used when constructing a pipeline.
        /// </summary>
        private static readonly object _lock = new object();

        /// <summary>
        /// The single IPipeline instance for a web server.
        /// </summary>
        public IPipeline Pipeline { get; private set; }

        /// <summary>
        /// Get the only instance of WebPipeline. If an instance does not
        /// already exist, one is created.
        /// </summary>
        /// <returns>
        /// The single instance of WebPipeline
        /// </returns>
        public static WebPipeline GetInstance()
        {
            if (_instance == null)
            {
                lock (_lock)
                {
                    if (_instance == null)
                    {
                        _instance = new WebPipeline();
                    }
                }
            }
            return _instance;
        }

        /// <summary>
        /// Private constructor used to construct the only instance which will
        /// exist of this class.
        /// </summary>
        private WebPipeline()
        {
            IConfiguration config = new ConfigurationBuilder()
                .AddPipelineConfig()
                .Build();
            _options = new PipelineWebIntegrationOptions();
            var section = config.GetRequiredSection("PipelineOptions");
            section.Bind(_options, (o) => { o.ErrorOnUnknownConfiguration = true; });

            if (_options == null ||
                _options.Elements == null)
            {
                throw new PipelineConfigurationException(Messages.ExceptionNoConfiguration);
            }

            // Add the sequence element.
            var sequenceConfig = _options.Elements.Where(e =>
                e.BuilderName.IndexOf(nameof(SequenceElement),
                    StringComparison.OrdinalIgnoreCase) >= 0);
            if (sequenceConfig.Any() == false)
            {
                if (_options.SequenceElementEnabled)
                {
                    // The sequence element is not included so add it.
                    // Make sure it's added as the first element.
                    _options.Elements.Insert(0, new ElementOptions()
                    {
                        BuilderName = nameof(SequenceElement)
                    });
                }
                else if (ClientSideEvidenceEnabled)
                {
                    // The JSON builder fails without a sequence number.
                    throw new PipelineConfigurationException(
                        Messages.ExceptionNoSequenceElement);
                }
            }

            if (ClientSideEvidenceEnabled)
            {
                // Client-side evidence is enabled so make sure the 
                // JsonBuilderElement and JavaScriptBuilderElement have been 
                // included.
                var jsonConfig = _options.Elements.Where(e =>
                    e.BuilderName.StartsWith(nameof(JsonBuilderElement),
                        StringComparison.OrdinalIgnoreCase));
                var javascriptConfig = _options.Elements.Where(e =>
                    e.BuilderName.StartsWith(nameof(JavaScriptBuilderElement),
                        StringComparison.OrdinalIgnoreCase));

                var jsIndex = javascriptConfig.Any() ?
                    _options.Elements.IndexOf(javascriptConfig.First()) : -1;

                if (jsonConfig.Any() == false)
                {
                    // The json builder is not included so add it.
                    var newElementOptions = new ElementOptions()
                    {
                        BuilderName = nameof(JsonBuilderElement)
                    };
                    if (jsIndex > -1)
                    {
                        // There is already a javascript builder element
                        // so insert the json builder before it.
                        _options.Elements.Insert(jsIndex, newElementOptions);
                    }
                    else
                    {
                        _options.Elements.Insert(
                            UsageSharingPlace.Before(_options.Elements),
                            newElementOptions);
                    }
                }

                if (jsIndex == -1)
                {
                    // The javascript builder is not included so add it.
                    var javaScriptOptions = new ElementOptions()
                    {
                        BuilderName = nameof(JavaScriptBuilderElement)
                    };
                    // The script must call back to the path that is
                    // intercepted.
                    if (JsonPath !=
                        PipelineWebIntegrationOptions.DefaultJsonPath)
                    {
                        javaScriptOptions.BuildParameters["Endpoint"] =
                            JsonPath;
                    }
                    _options.Elements.Insert(
                        UsageSharingPlace.Before(_options.Elements),
                        javaScriptOptions);
                }
            }

            // Add the set headers
            var setHeadersConfig = _options.Elements.Where(e =>
                e.BuilderName.IndexOf(nameof(SetHeadersElement),
                    StringComparison.OrdinalIgnoreCase) >= 0);
            if (setHeadersConfig.Any() == false &&
                _options.SetHeadersElementEnabled)
            {
                // The set headers element is not included, so add it after
                // every other element but usage sharing, which is last.
                _options.Elements.Insert(
                    UsageSharingPlace.Before(_options.Elements),
                    new ElementOptions()
                    {
                        BuilderName = nameof(SetHeadersElement)
                    });
            }

            ResolveApplicationRootPaths(_options, HostingEnvironment.MapPath);

            // Set up common services.
            var loggerFactory = new LoggerFactory();
            // The HTTP client the Pipeline's elements call the cloud with,
            // which does not follow redirects.
            var httpClient = new System.Net.Http.HttpClient(
                new System.Net.Http.HttpClientHandler
                {
                    AllowAutoRedirect = false,
                });
            // The data update service makes its own HTTP client, which
            // does not follow redirects.
            var updateService = new DataUpdateService(
                loggerFactory.CreateLogger<DataUpdateService>());
            var services = new FiftyOneServiceProvider();
            // Add data update and missing property services.
            services.AddService(loggerFactory);
            services.AddService(httpClient);
            services.AddService(updateService);
            services.AddService(MissingPropertyServiceOnPremise.Instance);

            Pipeline = new PipelineBuilder(
                loggerFactory,
                services)
                .BuildFromConfiguration(_options);
        }


        /// <summary>
        /// Replace each path parameter that starts with '~/' or '~\' with
        /// the path returned by <paramref name="mapPath"/>. Any other path
        /// is left as it is.
        /// </summary>
        /// <param name="options">
        /// Pipeline options to update in place.
        /// </param>
        /// <param name="mapPath">
        /// Maps a virtual path to a physical one, as
        /// <see cref="HostingEnvironment.MapPath(string)"/> does.
        /// </param>
        internal static void ResolveApplicationRootPaths(
            PipelineOptions options,
            Func<string, string> mapPath)
        {
            ApplicationRootPaths.ResolvePaths(
                options,
                p => mapPath(p.Replace('\\', '/')));
        }

        /// <summary>
        /// Populate a FlowData's evidence from the web request, and process
        /// using the Pipeline.
        /// </summary>
        /// <param name="request">
        /// Request containing the evidence to process
        /// </param>
        /// <returns>
        /// A processed FlowData
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown if a required parameter is null.
        /// </exception>
        /// <exception cref="AggregateException">
        /// Thrown if an error that should throw occurred during processing,
        /// unless underlying <see ref="IPipeline.SuppressProcessExceptions"/> is true.
        /// </exception>
        public static IFlowData Process(HttpRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            var clientDisconnectedToken = CancellationToken.None;
            try
            {
                clientDisconnectedToken = request.RequestContext.HttpContext.Response.ClientDisconnectedToken;
            }
            catch (PlatformNotSupportedException)
            {
                // Only available on IIS 7.5+ in integrated mode.
            }

            // Create a new FlowData instance.
            var flowData = GetInstance().Pipeline.CreateFlowData(clientDisconnectedToken);

            try
            {
                AddEvidenceFromRequest(flowData, request);

                // Process the evidence and return the result
                flowData.Process();

                if (GetInstance().SetHeaderPropertiesEnabled &&
                    request.RequestContext.HttpContext.ApplicationInstance != null)
                {
                    // Set HTTP headers in the response.
                    SetHeadersProvider.GetInstance().SetHeaders(flowData,
                        request.RequestContext.HttpContext.ApplicationInstance.Context);
                }
            } 
            catch (Exception ex)
            {
                var shouldSuppress 
                    // Suppress all ?
                    = GetInstance().Pipeline.SuppressProcessExceptions
                    // thrown by `EvidenceKeyFilter` ?
                    || ex is PipelineTemporarilyUnavailableException
                    // thrown by `Process` ?
                    || (ex is AggregateException 
                    && ex.InnerException is PipelineTemporarilyUnavailableException);
                if (!shouldSuppress)
                {
                    Exception ex2 = null;
                    try
                    {
                        flowData.Dispose();
                    }
                    catch (Exception ex3)
                    {
                        ex2 = ex3;
                    }
                    if (ex2 is null)
                    {
                        if (ex is AggregateException) { throw; }
                        throw new AggregateException(ex);
                    }
                    throw new AggregateException(new Exception[] { ex, ex2 });
                }
            }

            return flowData;
        }

        /// <summary>
        /// Add the evidence the pipeline accepts from the request, then the
        /// request itself for the usage sharing element, which accepts no
        /// evidence and reads the whole request instead, so the request is
        /// added whatever the pipeline accepts.
        /// </summary>
        /// <param name="flowData">The flow data to add the evidence to.</param>
        /// <param name="request">The request to read.</param>
        /// <exception cref="AggregateException">
        /// Thrown if any value could not be added, after every value has
        /// been tried and each error added to the flow data.
        /// </exception>
        /// <remarks>
        /// An error reading the flow data's evidence key filter is added to
        /// the flow data and thrown as it is.
        /// </remarks>
        internal static void AddEvidenceFromRequest(
            IFlowData flowData,
            HttpRequest request)
        {
            EvidenceFiller filler;
            try
            {
                filler = new EvidenceFiller(flowData);
            }
            catch (Exception ex)
            {
                flowData.AddError(ex, null);
                throw;
            }

            Fill(ref filler, request);

            flowData.AddEvidence(
                Core.Constants.EVIDENCE_HTTPREQUEST_KEY,
                new RequestView(request));

            if (filler.Errors is IList<Exception> errors)
            {
                foreach (var error in errors)
                {
                    flowData.AddError(error, null);
                }
                throw new AggregateException(errors);
            }
        }

        /// <summary>
        /// The start of the evidence key of each request header.
        /// </summary>
        private const string HeaderPrefix =
            Core.Constants.EVIDENCE_HTTPHEADER_PREFIX +
            Core.Constants.EVIDENCE_SEPERATOR;

        /// <summary>
        /// The start of the evidence key of each cookie.
        /// </summary>
        private const string CookiePrefix =
            Core.Constants.EVIDENCE_COOKIE_PREFIX +
            Core.Constants.EVIDENCE_SEPERATOR;

        /// <summary>
        /// The start of the evidence key of each query string or form
        /// parameter.
        /// </summary>
        private const string QueryPrefix =
            Core.Constants.EVIDENCE_QUERY_PREFIX +
            Core.Constants.EVIDENCE_SEPERATOR;

        /// <summary>
        /// Add the values of the request to the filler, being the evidence
        /// the pipeline accepts or every value for a
        /// <see cref="RequestView"/>.
        /// </summary>
        /// <param name="filler">Where the values go.</param>
        /// <param name="request">The request to read.</param>
        private static void Fill(ref EvidenceFiller filler, HttpRequest request)
        {
            filler.CheckAndAddAll(HeaderPrefix, request.Headers, (headers, k) => headers[k]);
            filler.CheckAndAddAll(CookiePrefix, request.Cookies, (cookies, k) => cookies[k].Value);
            filler.CheckAndAddParameters(QueryPrefix, request.QueryString);
            if (request.RequestContext.HttpContext.Session is HttpSessionStateBase session)
            {
                filler.AddSessionToEvidence(session);
            }

            // Add form parameters to the evidence, where one of their keys
            // might be wanted.
            if (request.HttpMethod == Shared.Constants.METHOD_POST &&
                FormContentType.IsForm(request.ContentType) &&
                filler.WantsAny(QueryPrefix))
            {
                filler.CheckAndAddParameters(QueryPrefix, request.Form);
            }

            // A request handed over with no client address has no client
            // IP to add.
            var clientIp = request.UserHostAddress;
            if (string.IsNullOrEmpty(clientIp) == false)
            {
                filler.CheckAndAdd(Core.Constants.EVIDENCE_CLIENTIP_KEY, clientIp);
            }
            filler.AddRequestProtocolToEvidence(request);
            filler.AddRequestLineToEvidence(request);
        }

        /// <summary>
        /// The request as evidence for the usage sharing element, read from
        /// the request the first time it is used.
        /// </summary>
        private sealed class RequestView : RequestEvidenceView
        {
            private readonly HttpRequest _request;

            public RequestView(HttpRequest request)
            {
                _request = request;
            }

            protected override void AddValues(
                IDictionary<string, object> values)
            {
                var filler = new EvidenceFiller(values);
                Fill(ref filler, _request);
            }
        }

        /// <summary>
        /// A convenience wrapper around IFlowData.
        /// Reduces amount of calls to `IFlowData.EvidenceKeyFilter`
        /// </summary>
        public struct EvidenceFiller
        {
            private readonly IFlowData _flowData;
            private readonly IEvidenceKeyFilter _evidenceKeyFilter;
            private readonly IDictionary<string, object> _values;
            private IList<Exception> _errors;

            /// <summary>
            /// A collection of exceptions thrown while trying to set data.
            /// </summary>
            public IList<Exception> Errors => _errors;

            /// <param name="flowData">
            /// The <see cref="IFlowData"/> to add the evidence to.
            /// </param>
            /// <exception cref="PipelineException">
            /// thrown if <see cref="IFlowData.EvidenceKeyFilter"/> is null
            /// or re-thrown from <see cref="IFlowData.EvidenceKeyFilter"/> itself
            /// </exception>
            public EvidenceFiller(IFlowData flowData)
            {
                _flowData = flowData;
                _evidenceKeyFilter = flowData.EvidenceKeyFilter;
                if (_evidenceKeyFilter is null)
                {
                    throw new PipelineException($"Failed to retrieve {nameof(flowData.EvidenceKeyFilter)} from {nameof(flowData)}");
                }
                _values = null;
                _errors = null;
            }

            /// <summary>
            /// A filler that keeps every value in the dictionary, for a
            /// <see cref="RequestView"/>.
            /// </summary>
            /// <param name="values">The dictionary to add values to.</param>
            internal EvidenceFiller(IDictionary<string, object> values)
            {
                _flowData = null;
                _evidenceKeyFilter = null;
                _values = values;
                _errors = null;
            }

            /// <summary>
            /// A filler that keeps every value in the dictionary.
            /// </summary>
            /// <param name="values">The dictionary to add values to.</param>
            /// <returns>The filler.</returns>
            public static EvidenceFiller ForValues(
                IDictionary<string, object> values) =>
                new EvidenceFiller(values);

            /// <summary>
            /// True if a value for the key would be kept.
            /// </summary>
            private bool Wants(string key) =>
                _values != null || _evidenceKeyFilter.Include(key);

            /// <summary>
            /// True if a value whose key starts with the prefix might be
            /// kept. An error from the filter gives true, so the filter is
            /// asked about each key instead.
            /// </summary>
            internal bool WantsAny(string prefix)
            {
                if (_values != null)
                {
                    return true;
                }
                try
                {
                    return _evidenceKeyFilter.MightIncludeAny(prefix);
                }
                catch (Exception)
                {
                    return true;
                }
            }

            /// <summary>
            /// True if a value for the key made of the prefix and the name
            /// would be kept. For a flow data, the key is only built where the
            /// filter has to see it. An error from the filter about the whole
            /// key is recorded, and the value is not kept.
            /// </summary>
            private bool Wants(string prefix, string name, out string key)
            {
                key = null;
                if (_values == null && MightWant(prefix, name) == false)
                {
                    return false;
                }
                key = prefix + name;
                return Accepts(key);
            }

            /// <summary>
            /// True if the key made of the prefix and the name might be
            /// kept. An error from the filter gives true, so the filter is
            /// asked about the whole key instead.
            /// </summary>
            private bool MightWant(string prefix, string name)
            {
                try
                {
                    return _evidenceKeyFilter.MightInclude(
                        prefix, name ?? string.Empty);
                }
                catch (Exception)
                {
                    return true;
                }
            }

            /// <summary>
            /// True if a value for the key would be kept, with an error from
            /// the filter recorded.
            /// </summary>
            private bool Accepts(string key)
            {
                try
                {
                    return Wants(key);
                }
                catch (Exception ex)
                {
                    AddError(ex);
                    return false;
                }
            }

            /// <summary>
            /// Keep the value of a key that is wanted.
            /// </summary>
            private void Add(string key, object value)
            {
                try
                {
                    if (_values != null)
                    {
                        _values[key] = value;
                    }
                    else
                    {
                        _flowData.AddEvidence(key, value);
                    }
                }
                catch (Exception ex)
                {
                    AddError(ex);
                }
            }

            /// <summary>
            /// Record an error, for the caller to add to the flow data.
            /// </summary>
            private void AddError(Exception ex)
            {
                if (_errors is null)
                {
                    _errors = new List<Exception>();
                }
                _errors.Add(ex);
            }

            /// <summary>
            /// Check if the given key is needed by the given flowdata.
            /// If it is then add it as evidence.
            /// </summary>
            /// <param name="key">
            /// The evidence key
            /// </param>
            /// <param name="value">
            /// The evidence value
            /// </param>
            public void CheckAndAdd(string key, object value)
            {
                if (Accepts(key))
                {
                    Add(key, value);
                }
            }

            /// <summary>
            /// Add the session object and each session value, named with
            /// the 'session' prefix so the usage sharing rule for session
            /// values applies to them.
            /// </summary>
            /// <param name="session">The session to read.</param>
            public void AddSessionToEvidence(HttpSessionStateBase session)
            {
                const string prefix =
                    Core.Constants.EVIDENCE_SESSION_PREFIX +
                    Core.Constants.EVIDENCE_SEPERATOR;
                CheckAndAdd(
                    Core.Constants.EVIDENCE_SESSION_KEY,
                    new AspFrameworkSession(session));
                var wantsSession = WantsAny(prefix);
                foreach (string name in session.Keys)
                {
                    // Each value is read whether or not it is wanted, as
                    // the session can take note that it was used.
                    var value = session[name];
                    if (wantsSession && Wants(prefix, name, out var key))
                    {
                        Add(key, value);
                    }
                }
            }

            /// <summary>
            /// Convenience loop wrapper for enumerable of keys. The value
            /// is only asked for where its key is wanted.
            /// </summary>
            public void CheckAndAddAll(string keyPrefix, System.Collections.IEnumerable keys, Func<string, object> valueGetter)
            {
                if (WantsAny(keyPrefix) == false)
                {
                    return;
                }
                foreach (string k in keys)
                {
                    if (Wants(keyPrefix, k, out var key))
                    {
                        Add(key, valueGetter(k));
                    }
                }
            }

            /// <summary>
            /// Convenience loop wrapper for NameObjectCollectionBase derivatives
            /// </summary>
            public void CheckAndAddAll<T>(string keyPrefix, T nameObjectCollection, Func<T, string, object> valueGetter) where T : NameObjectCollectionBase
                => CheckAndAddAll(keyPrefix, nameObjectCollection.Keys, (k) => valueGetter(nameObjectCollection, k));

            /// <summary>
            /// Add each parameter of a query string or a form. System.Web
            /// holds a parameter written with no '=' under a null name,
            /// with the parameter's text as its value, and each of those is
            /// added as a name with an empty value, as the URL standard
            /// parses it and as ASP.NET Core gives it.
            /// </summary>
            /// <param name="keyPrefix">The start of each evidence key.</param>
            /// <param name="parameters">The parameters to add.</param>
            internal void CheckAndAddParameters(
                string keyPrefix,
                NameValueCollection parameters)
            {
                if (WantsAny(keyPrefix) == false)
                {
                    return;
                }
                foreach (string name in parameters.Keys)
                {
                    if (name == null)
                    {
                        foreach (var bare in
                            parameters.GetValues(name) ?? new string[0])
                        {
                            if (Wants(keyPrefix, bare, out var bareKey))
                            {
                                Add(bareKey, string.Empty);
                            }
                        }
                    }
                    else if (Wants(keyPrefix, name, out var key))
                    {
                        Add(key, parameters[name]);
                    }
                }
            }

            /// <summary>
            /// Get the request protocol using .NET's Request object
            /// 'isHttps'. Fall back to non-standard headers.
            /// </summary>
            public void AddRequestProtocolToEvidence(HttpRequest request)
            {
                string protocol;
                if (request.IsSecureConnection)
                {
                    protocol = "https";
                }
                else if (request.Headers.AllKeys.Contains("X-Origin-Proto"))
                {
                    protocol = request.Headers["X-Origin-Proto"];
                }
                else if (request.Headers.AllKeys.Contains("X-Forwarded-Proto"))
                {
                    protocol = request.Headers["X-Forwarded-Proto"];
                }
                else
                {
                    protocol = "http";
                }

                // Add protocol to the evidence.
                CheckAndAdd(Core.Constants.EVIDENCE_PROTOCOL, protocol);
            }

            /// <summary>
            /// Add the method, the path and the whole query string of the
            /// request to the evidence, exactly as the request carried
            /// them, and the scheme of the connection it arrived on.
            /// </summary>
            /// <remarks>
            /// These are only added where an element in the pipeline has
            /// asked for them, and nothing is worked out at all where no
            /// element has, because this runs on every request.
            /// <para>
            /// The path and the query come from 'RawUrl' rather than from
            /// 'Url'. A 'Uri' canonicalises what it holds, taking out dot
            /// segments and decoding escapes, so a request for '/a%2Fb'
            /// would arrive here as '/a/b', and these values are used to
            /// rebuild the text an HTTP message signature was made over,
            /// where one changed byte makes a valid signature read as
            /// invalid. 'RawUrl' is what the request line carried. Where it
            /// cannot be read, or is not in the ordinary form that starts
            /// with a slash, the canonical form is used instead as the
            /// closest the framework can give.
            /// </para>
            /// <para>
            /// All are added together, with an empty query string
            /// where the request carried none, so that a missing key always
            /// means this integration did not supply the request line.
            /// </para>
            /// <para>
            /// The scheme is what 'IsSecureConnection' gives and never what
            /// a header says.
            /// </para>
            /// </remarks>
            public void AddRequestLineToEvidence(HttpRequest request)
            {
                if (Wants(Core.Constants.EVIDENCE_REQUEST_METHOD_KEY))
                {
                    CheckAndAdd(
                        Core.Constants.EVIDENCE_REQUEST_METHOD_KEY,
                        request.HttpMethod ?? string.Empty);
                }
                // A request object made by hand has no headers and came over
                // no connection, so it has no scheme either.
                if (Wants(Core.Constants.EVIDENCE_REQUEST_SCHEME_KEY) &&
                    request.Headers.Count > 0)
                {
                    CheckAndAdd(
                        Core.Constants.EVIDENCE_REQUEST_SCHEME_KEY,
                        request.IsSecureConnection ? "https" : "http");
                }

                // The path and the query are split out of the request
                // target together, so the one reading serves both and is
                // only done where at least one of them is wanted.
                if (Wants(Core.Constants.EVIDENCE_REQUEST_PATH_KEY) ||
                    Wants(Core.Constants.EVIDENCE_REQUEST_QUERY_KEY))
                {
                    SplitRequestTarget(request, out var path, out var query);

                    if (Wants(Core.Constants.EVIDENCE_REQUEST_PATH_KEY))
                    {
                        CheckAndAdd(
                            Core.Constants.EVIDENCE_REQUEST_PATH_KEY, path);
                    }

                    if (Wants(Core.Constants.EVIDENCE_REQUEST_QUERY_KEY))
                    {
                        CheckAndAdd(
                            Core.Constants.EVIDENCE_REQUEST_QUERY_KEY, query);
                    }
                }
            }

            /// <summary>
            /// Read the path and the query string as the request line
            /// carried them, without the leading question mark on the
            /// query.
            /// </summary>
            /// <param name="request">The request.</param>
            /// <param name="path">The path.</param>
            /// <param name="query">The query string.</param>
            private static void SplitRequestTarget(
                HttpRequest request,
                out string path,
                out string query)
            {
                var rawUrl = request.RawUrl;
                if (string.IsNullOrEmpty(rawUrl) == false &&
                    rawUrl[0] == '/')
                {
                    var mark = rawUrl.IndexOf('?');
                    path = mark < 0 ? rawUrl : rawUrl.Substring(0, mark);
                    query = mark < 0
                        ? string.Empty
                        : rawUrl.Substring(mark + 1);
                    return;
                }
                var url = request.Url;
                path = url == null ? string.Empty : url.AbsolutePath;
                query = url == null ? string.Empty : url.Query;
                if (query.Length > 0 && query[0] == '?')
                {
                    query = query.Substring(1);
                }
            }
        }
    }
}
