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

using FiftyOne.Pipeline.JavaScriptBuilder.Data;
using FiftyOne.Pipeline.JavaScriptBuilder.TemplateData;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Core.Services;
using Microsoft.Extensions.Logging;
using NUglify;
using System;
using System.Collections.Generic;
using System.Text;
using System.Net;
using System.Linq;
using FiftyOne.Pipeline.JsonBuilder.Data;
using Stubble.Core.Builders;
using Stubble.Core;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Stubble.Core.Settings;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines;
using FiftyOne.Pipeline.JsonBuilder;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace FiftyOne.Pipeline.JavaScriptBuilder.FlowElement
{
    /// <summary>
    /// JavaScript Builder Element generates a JavaScript include to be run on 
    /// the client device.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/javascript-builder.md">Specification</see>
    /// </summary>
	public class JavaScriptBuilderElement : 
        FlowElementBase<IJavaScriptBuilderElementData, IElementPropertyMetaData>
	{
        /// <summary>
        /// Evidence filter containing required evidence.
        /// </summary>
		private IEvidenceKeyFilter _evidenceKeyFilter;

        /// <summary>
        /// Properties returned by the engine.
        /// </summary>
		private IList<IElementPropertyMetaData> _properties;

        /// <summary>
        /// The host name to use when creating a callback URL.
        /// </summary>
        protected string Host { get; private set; }
        /// <summary>
        /// The end point (i.e. the relative URL) to use when creating 
        /// a callback URL.
        /// </summary>
        protected string Endpoint { get; private set; }
        /// <summary>
        /// The protocol to use when creating a callback URL.
        /// </summary>
        protected string Protocol { get; private set; }
        /// <summary>
        /// The name of the JavaScript object that will be created.
        /// </summary>
        protected string ObjName { get; private set; }
        /// <summary>
        /// If set to false, the JavaScript will automatically delete
        /// any cookies prefixed with 51D_
        /// </summary>
        protected bool EnableCookies { get; private set; }

        private bool _minify;
        private StubbleVisitorRenderer _stubble;
        private Assembly _assembly;
        private string _template;
        private RenderSettings _renderSettings;

        /// <summary>
        /// Flag set if last request resulted in an error, stops processing if 
        /// true.
        /// </summary>
        private bool _lastRequestWasError;
        /// <summary>
        /// Flag used to remember if the promise property is available
        /// or not.
        /// Used to prevent performance-impacting internal exceptions.
        /// </summary>
        private bool _promisePropertyAvailable = true;

        /// <summary>
        /// Flag used to remember if the fetch property is available or not.
        /// Used to prevent performance-impacting internal exceptions.
        /// </summary>
        private bool _fetchPropertyAvailable = true;

        /// <summary>
        /// The Evidence key of a sealed Human Confidence result, which the
        /// script must never repeat.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#what-a-package-never-exposes">Specification</see>
        /// </summary>
        private const string EVIDENCE_HUMAN_CONFIDENCE = "query.humanconfidence";

        /// <summary>
        /// The Evidence key of the Human Confidence page id a page sends
        /// beside its sealed result. It only names the page the sealed
        /// result came from, so the script has no use for it.
        /// </summary>
        private const string EVIDENCE_HUMAN_CONFIDENCE_PAGE =
            "query.humanconfidencepage";

        /// <summary>
        /// These parameters are excluded from the parameters object used to 
        /// configure the JavaScript. The session id and the sequence are
        /// added explicitly, and a sealed Human Confidence result and the
        /// page id sent beside it are never written into the script. Keys
        /// are compared ignoring letter case.
        /// </summary>
        protected HashSet<string> ExcludedParameters { get; private set; } = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase)
        {
            Engines.FiftyOne.Constants.EVIDENCE_SEQUENCE,
            Engines.FiftyOne.Constants.EVIDENCE_SESSIONID,
            EVIDENCE_HUMAN_CONFIDENCE,
            EVIDENCE_HUMAN_CONFIDENCE_PAGE,
        };

        /// <summary>
        /// The shape of a JavaScript identifier that the object name must
        /// have. \z rather than $ so that a trailing new line is refused.
        /// </summary>
        private static readonly Regex _objectNamePattern = new Regex(
            @"\A[A-Za-z_$][A-Za-z0-9_$]*\z",
            RegexOptions.CultureInvariant);

        /// <summary>
        /// Words that match the identifier pattern but cannot be the name
        /// of the object. These are the reserved words of the language,
        /// including those reserved only in strict mode, the three global
        /// values a top level var cannot replace (undefined, NaN and
        /// Infinity), eval, and the properties of the browser's Window
        /// object that a top level var cannot replace or that navigate the
        /// page away, where the object would never be created. The last
        /// entry is the constructor the script defines and calls to create
        /// the object, so that name would clash with it. The other language
        /// builders use the same list.
        /// </summary>
        private static readonly HashSet<string> _objectNameReserved =
            new HashSet<string>(StringComparer.Ordinal)
        {
            "await", "break", "case", "catch", "class", "const",
            "continue", "debugger", "default", "delete", "do", "else",
            "enum", "export", "extends", "false", "finally", "for",
            "function", "if", "implements", "import", "in", "instanceof",
            "interface", "let", "new", "null", "package", "private",
            "protected", "public", "return", "static", "super", "switch",
            "this", "throw", "true", "try", "typeof", "var", "void",
            "while", "with", "yield", "Infinity", "NaN", "undefined",
            "eval", "arguments",
            "window", "document", "top", "name", "status", "history",
            "navigator", "closed", "location", "frameElement",
            "isSecureContext", "crossOriginIsolated", "trustedTypes",
            "crypto", "indexedDB", "localStorage", "sessionStorage",
            "caches", "cookieStore", "speechSynthesis", "styleMedia",
            "crashReport", "credentialless", "customElements",
            "documentPictureInPicture", "fence", "launchQueue",
            "originAgentCluster",
            "fiftyoneDegreesManager",
        };

        /// <summary>
        /// True if <paramref name="name"/> can be used as the name of the
        /// object the client script creates, meaning it is a JavaScript
        /// identifier made of ASCII letters, digits, underscores and
        /// dollar signs, does not start with a digit, and is not a
        /// reserved word.
        /// </summary>
        /// <param name="name">
        /// The name to check.
        /// </param>
        /// <returns>
        /// True if the name is valid, otherwise false.
        /// </returns>
        public static bool IsValidObjectName(string name)
        {
            return name != null &&
                _objectNamePattern.IsMatch(name) &&
                _objectNameReserved.Contains(name) == false;
        }

        /// <summary>
        /// The default element data key that will be used for this element. 
        /// </summary>
#pragma warning disable CA1707 // Identifiers should not contain underscores
        public const string DEFAULT_ELEMENT_DATA_KEY = "javascriptbuilderelement";

        /// <summary>
        /// The element data key that both 51Did engines return. It mirrors
        /// DidBaseEnginePropertiesBuilder.ComponentName in
        /// FiftyOne.Did.Core, which DidCloudEngine returns from its
        /// ElementDataKey and the on premise engine in the cloud
        /// repository returns as well. The value is copied here because
        /// this package must not take a dependency on the 51Did packages,
        /// and UserPromptHookTests asserts that the two are still equal.
        /// </summary>
        /// <remarks>
        /// This is an element data key and not a property component, so
        /// the section a page sees in the JSON payload is this value lower
        /// cased, which is "fodid". The identifier that the id endpoints
        /// take is called "51did" and is a different thing.
        /// </remarks>
        public const string FODID_ELEMENT_DATA_KEY = "FODid";
#pragma warning restore CA1707 // Identifiers should not contain underscores

        /// <summary>
        /// Remembers, per pipeline, that the pipeline offers at least one
        /// available 51Did property, so that RenderUserPrompt does not have
        /// to ask the pipeline again once the answer is known. Only a
        /// positive answer is stored, because a negative one can mean that
        /// an element's properties have not loaded yet, which is why
        /// Pipeline.ElementAvailableProperties refuses to remember its own
        /// answer whilst any element threw PropertiesNotYetLoadedException,
        /// and storing it here would switch the block off for the life of
        /// the process. One element can sit in several pipelines, so the
        /// key is the pipeline the request came through and never
        /// Pipelines[0]. The table refers to each pipeline weakly, so
        /// remembering an answer never keeps a pipeline alive.
        /// </summary>
        private readonly ConditionalWeakTable<IPipeline, object>
            _userPromptByPipeline = new ConditionalWeakTable<IPipeline, object>();

        /// <summary>
        /// The value stored against a pipeline in _userPromptByPipeline.
        /// Only a positive answer is ever stored, so what matters is that
        /// an entry exists and not what it holds.
        /// </summary>
        private static readonly object _userPromptRemembered = new object();

        /// <summary>
        /// The flow data of scripts that can lack a parameter, kept until
        /// the script's own data is there to say so in
        /// <see cref="JavaScriptBuilderElementData.ParametersIncomplete"/>.
        /// </summary>
        private readonly ConditionalWeakTable<IFlowData, object>
            _parametersIncomplete =
                new ConditionalWeakTable<IFlowData, object>();

        /// <summary>
        /// Key to identify engine.
        /// </summary>
        public override string ElementDataKey => DEFAULT_ELEMENT_DATA_KEY;

        /// <summary>
        /// Publicly accessible EvidenceKeyFilter
        /// </summary>
		public override IEvidenceKeyFilter EvidenceKeyFilter => 
			_evidenceKeyFilter;

        /// <summary>
        /// Publicly accessible Property list.
        /// </summary>
		public override IList<IElementPropertyMetaData> Properties => 
			_properties;

        /// <summary>
        /// 1 once an error has been logged about a callback URL that is not
        /// valid, which is reported the first time only.
        /// </summary>
        private int _invalidUrlLogged = 0;

        /// <summary>
        /// Default constructor.
        /// </summary>
        /// <param name="logger">
        /// The logger.
        /// </param>
        /// <param name="elementDataFactory">
        /// The element data factory.
        /// </param>
        /// <param name="endpoint">
        /// Set the endpoint which will be queried on the host. e.g /api/v4/json
        /// </param>
        /// <param name="objectName">
        /// The default name of the object instantiated by the client 
        /// JavaScript. Null means the default name, fod. Anything else
        /// must be a valid JavaScript identifier, see
        /// <see cref="IsValidObjectName(string)"/>.
        /// </param>
        /// <param name="enableCookies">
        /// Set whether the client JavaScript stored results of client side
        /// processing in cookies.
        /// </param>
        /// <param name="minify">
        /// If true, the resulting JavaScript will be minified
        /// </param>
        /// <param name="host">
        /// The host that the client JavaScript should query for updates.
        /// If null or empty then the host from the request will be used
        /// </param>
        /// <param name="protocol">
        /// The protocol, http or https, that the client JavaScript will use
        /// when querying for updates.
        /// If null or empty then the protocol from the request will be used
        /// </param>
        /// <exception cref="PipelineConfigurationException">
        /// Thrown if <paramref name="objectName"/> is not null and is not
        /// a valid JavaScript identifier, or if <paramref name="protocol"/>
        /// is set and is neither http nor https.
        /// </exception>
		public JavaScriptBuilderElement(
            ILogger<JavaScriptBuilderElement> logger,
            Func<IPipeline,
                FlowElementBase<IJavaScriptBuilderElementData, IElementPropertyMetaData>,
                IJavaScriptBuilderElementData> elementDataFactory,
            string endpoint,
            string objectName,
            bool enableCookies,
            bool minify,
            string host = null,
            string protocol = null)
            : base(logger, elementDataFactory)
        {
            // Set the evidence key filter for the flow data to use.
            _evidenceKeyFilter = new EvidenceKeyFilterWhitelist(
                new List<string>() {
                    Constants.EVIDENCE_HOST_KEY,
                    Core.Constants.EVIDENCE_PROTOCOL,
                    Constants.EVIDENCE_OBJECT_NAME,
                    Constants.EVIDENCE_ENABLE_COOKIES
                });

            _properties = new List<IElementPropertyMetaData>()
                {
                    new ElementPropertyMetaData(
                        this,
                        "javascript",
                        typeof(string),
                        true)
                };

            // Null keeps the default, so that callers which build the
            // element directly without a name still get a working script.
            // Any other name has to be a valid identifier, because it is
            // written into the script as it is.
            if (objectName == null)
            {
                objectName = Constants.BUILDER_DEFAULT_OBJECT_NAME;
            }
            else if (IsValidObjectName(objectName) == false)
            {
                throw new PipelineConfigurationException(
                    string.Format(CultureInfo.InvariantCulture,
                        Messages.ExceptionObjectNameInvalid,
                        objectName));
            }

            // A protocol given here is used for every request, so one the
            // script cannot send its request with is refused now rather than
            // logged on the first request.
            if (string.IsNullOrEmpty(protocol) == false &&
                CallbackUrl.IsScheme(protocol) == false)
            {
                throw new PipelineConfigurationException(
                    string.Format(CultureInfo.InvariantCulture,
                        Messages.ExceptionProtocolInvalid,
                        protocol));
            }

            Host = host;
            Endpoint = endpoint;
            Protocol = protocol;
            ObjName = objectName;
            EnableCookies = enableCookies;
            _minify = minify;

            _stubble = new StubbleBuilder().Build();
            _assembly = Assembly.GetExecutingAssembly();
            _renderSettings = new RenderSettings() { SkipHtmlEncoding = true };

            // The template ends each line with LF. A checkout that turns
            // LF into CRLF, as Git does on Windows by default, embeds CRLF,
            // so the line endings are put back as the template has them.
            using (Stream stream = _assembly.GetManifestResourceStream(Constants.TEMPLATE))
            using (StreamReader streamReader = new StreamReader(stream, Encoding.UTF8))
            {
                _template = streamReader.ReadToEnd().Replace("\r\n", "\n");
            }
        }

        /// <summary>
        /// Cleanup any managed resources.
        /// </summary>
		protected override void ManagedResourcesCleanup()
		{ }

        /// <summary>
        /// Default process method.
        /// </summary>
        /// <param name="data"></param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the supplied flow data is null.
        /// </exception>
        protected override void ProcessInternal(IFlowData data)
        {
            SetUp(data, GetJSONFromData(data), GetOrAddToData(data), true);
        }


        /// <summary>
        /// Default process method.
        /// </summary>
        /// <param name="data"></param>
        /// <param name="jsonData"></param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the supplied flow data is null.
        /// </exception>
        public IJavaScriptBuilderElementData GetFallbackResponse(IFlowData data, IJsonBuilderElementData jsonData)
        {
            if (jsonData == null)
            {
                throw new ArgumentNullException(nameof(jsonData));
            }
            IJavaScriptBuilderElementData result = CreateElementData(data.Pipeline);
            SetUp(data, () => jsonData, () => result, false);
            return result;
        }

        /// <summary>
        /// Attempts to extract <see cref="IJsonBuilderElementData"/> from `data`.
        /// </summary>
        /// <param name="flowData">
        /// <see cref="IFlowData"/> to extract <see cref="IJsonBuilderElementData"/> from.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the supplied flow data is null.
        /// </exception>
        /// <exception cref="PipelineConfigurationException">
        /// Wraps <see cref="KeyNotFoundException"/> if thrown.
        /// </exception>
        protected static Func<IJsonBuilderElementData> GetJSONFromData(IFlowData flowData) => () =>
        {
            if (flowData == null)
            {
                throw new ArgumentNullException(nameof(flowData));
            }
            try
            {
                return flowData.Get<IJsonBuilderElementData>();
            }
            catch (KeyNotFoundException ex)
            {
                throw new PipelineConfigurationException(
                    Messages.ExceptionJsonBuilderNotRun, ex);
            }
        };

        private void SetUp(
            IFlowData data, 
            Func<IJsonBuilderElementData> jsonDataProvider, 
            Func<IJavaScriptBuilderElementData> javascriptBuilderElementDataProvider,
            bool throwOnGetAsFailure)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            var host = Host;
            var protocol = Protocol;
            bool supportsPromises = false;
            bool supportsFetch = false;

            if (string.IsNullOrEmpty(host) &&
                // Try and get the request host name so it can be used to request
                // the Json refresh in the JavaScript code.
                data.TryGetEvidence(Constants.EVIDENCE_HOST_KEY, out object hostObj))
            {
                host = hostObj?.ToString() ?? String.Empty;
            }
            if (string.IsNullOrEmpty(protocol) &&
                // Try and get the request protocol so it can be used to request
                // the JSON refresh in the JavaScript code.
                data.TryGetEvidence(Core.Constants.EVIDENCE_PROTOCOL, out object protocolObj))
            {
                protocol = protocolObj?.ToString() ?? String.Empty;
            }
            // Couldn't get protocol from anywhere 
            if (string.IsNullOrEmpty(protocol))
            {
                protocol = Constants.FALLBACK_PROTOCOL;
            }

            const string errorFormat_GetAsFailed = "Failed to get property {propertyName}";

            // If device detection is in the Pipeline then we can check
            // if the client's browser supports promises.
            // This can be used to customize the JavaScript response. 
            if (_promisePropertyAvailable)
            {
                // Execute this action if one of our expected
                // exceptions occurs.
                Action promisesNotAvailable = () => {
                    // Short-circuit future calls, so we don't keep checking
                    // for this property.
                    _promisePropertyAvailable = false;
                    supportsPromises = false;
                };

                try
                {
                    IAspectPropertyValue<string> promise = null;
                    try
                    {
                        promise = data.GetAs<IAspectPropertyValue<string>>("Promise");
                    }
                    catch (Exception ex)
                    {
                        if (throwOnGetAsFailure)
                        {
                            throw;
                        }
                        ErrorLog.Write(
                            Logger, LogLevel.Error, ex, this, data,
                            errorFormat_GetAsFailed, "Promise");
                    }
                    supportsPromises = promise != null && promise.HasValue && promise.Value == "Full";
                }
                catch (PropertyMissingException) { promisesNotAvailable(); }
                catch (PipelineDataException) { promisesNotAvailable(); }
                catch (InvalidCastException) { promisesNotAvailable(); }
                catch (KeyNotFoundException) { promisesNotAvailable(); }
            }

            // If device detection is in the Pipeline then we can check
            // if the client's browser supports fetch.
            // This can be used to customize the JavaScript response. 
            if (_fetchPropertyAvailable)
            {
                // Execute this action if one of our expected
                // exceptions occurs.
                Action fetchNotAvailable = () => {
                    // Short-circuit future calls, so we don't keep checking
                    // for this property.
                    _fetchPropertyAvailable = false;
                    supportsFetch = false;
                };

                try
                {
                    IAspectPropertyValue<bool> fetch = null;
                    try
                    {
                        fetch = data.GetAs<IAspectPropertyValue<bool>>("Fetch");
                    }
                    catch (Exception ex)
                    {
                        if (throwOnGetAsFailure)
                        {
                            throw;
                        }
                        ErrorLog.Write(
                            Logger, LogLevel.Error, ex, this, data,
                            errorFormat_GetAsFailed, "Fetch");
                    }
                    supportsFetch = fetch != null && fetch.HasValue && fetch.Value;
                }
                catch (PropertyMissingException) { fetchNotAvailable(); }
                catch (PipelineDataException) { fetchNotAvailable(); }
                catch (InvalidCastException) { fetchNotAvailable(); }
                catch (KeyNotFoundException) { fetchNotAvailable(); }
            }

            // Get the JSON include to embed into the JavaScript include.
            string jsonObject = jsonDataProvider().Json;
            

            var parameters = GetParameters(data);
            var paramsObject = JsonText.Serialize(parameters);
            var sessionId = GetSessionId(data);
            var sequence = GetSequence(data);

            // With the gathered resources, build a new JavaScriptResource.
            BuildJavaScript(data, javascriptBuilderElementDataProvider,
                jsonObject, sessionId, sequence, supportsPromises,
                supportsFetch, protocol, host, Endpoint, paramsObject);
        }



        /// <summary>
        /// Generate any required parameters for the JSON request.
        /// Any query parameters from this request that were ingested by 
        /// the Pipeline are added to the request URL by the JavaScript,
        /// apart from those in <see cref="ExcludedParameters"/> and the ones
        /// that name a part of a request, such as 'host'.
        /// </summary>
        /// <remarks>
        /// Only a parameter whose Evidence key a Flow Element in the
        /// Pipeline accepts is included, and never one in
        /// <see cref="ExcludedParameters"/>.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/javascript-builder.md#process">Specification</see>
        /// </remarks>
        /// <param name="data"></param>
        /// <returns></returns>
        protected virtual Dictionary<string, string> GetParameters(IFlowData data)
        {
            if (data == null)
            {
                throw new ArgumentException(Messages.ExceptionFlowDataIsNull);
            }

            var query = data
                .GetEvidence()
                .AsDictionary()
                .Where(e => e.Key.StartsWith(Core.Constants.EVIDENCE_QUERY_PREFIX,
                    StringComparison.OrdinalIgnoreCase))
                .Where(e => ExcludedParameters.Contains(e.Key) == false &&
                    SentEvidence.IsRequestKey(e.Key) == false);

            var parameters = GetAccepted(data, query)
                .ToDictionary(k =>
                {
                    var dotPos = k.Key.IndexOf(Core.Constants.EVIDENCE_SEPERATOR,
                        StringComparison.OrdinalIgnoreCase);
                    return WebUtility.UrlEncode(k.Key.Remove(0, dotPos + 1));
                }, v => WebUtility.UrlEncode(v.Value.ToString()));

            return parameters;
        }

        /// <summary>
        /// Get the Evidence whose keys a Flow Element in the Pipeline
        /// accepts.
        /// </summary>
        /// <remarks>
        /// With no Pipeline there is no Flow Element to accept a key, so
        /// there is none. Each element is asked once, as one that cannot say
        /// what it accepts can make a request each time. That is so for a
        /// Cloud Request Engine that has not reached the cloud. It accepts
        /// nothing for now. An <see cref="IPipeline"/> of another type is
        /// asked for its own filter first, and its elements are asked only
        /// where that throws.
        /// </remarks>
        /// <param name="data">The Flow Data of the request.</param>
        /// <param name="evidence">The Evidence to choose from.</param>
        /// <returns>The accepted Evidence.</returns>
        private List<KeyValuePair<string, object>> GetAccepted(
            IFlowData data,
            IEnumerable<KeyValuePair<string, object>> evidence)
        {
            var pipeline = data.Pipeline;
            var candidates = evidence.ToList();
            if (pipeline == null || candidates.Count == 0)
            {
                return new List<KeyValuePair<string, object>>();
            }
            var incomplete = false;
#pragma warning disable CA1031 // Do not catch general exception types
            if (!(pipeline is Core.FlowElements.Pipeline))
            {
                try
                {
                    return GetIncluded(pipeline.EvidenceKeyFilter, candidates);
                }
                catch (Exception ex)
                {
                    incomplete = true;
                    SetIncomplete(data, ex);
                }
            }

            var accepted = new HashSet<string>(StringComparer.Ordinal);
            foreach (var element in GetElements(pipeline))
            {
                try
                {
                    accepted.UnionWith(
                        GetIncluded(element.EvidenceKeyFilter, candidates)
                            .Select(e => e.Key));
                }
                catch (Exception ex)
                {
                    // Logged once for the script.
                    if (incomplete == false)
                    {
                        incomplete = true;
                        SetIncomplete(data, ex);
                    }
                }
            }
#pragma warning restore CA1031 // Do not catch general exception types
            return candidates.Where(e => accepted.Contains(e.Key)).ToList();
        }

        /// <summary>
        /// Log that the script can lack a parameter, and keep that for the
        /// script's data.
        /// </summary>
        private void SetIncomplete(IFlowData data, Exception ex)
        {
            _parametersIncomplete.GetValue(data, _ => new object());
            if (Logger != null)
            {
                ErrorLog.Write(
                    Logger, LogLevel.Warning, ex, this, data,
                    "A Flow Element cannot say which Evidence keys it " +
                    "accepts, so the JavaScript has only the " +
                    "parameters that other elements accept");
            }
        }

        /// <summary>
        /// Get every Flow Element in the Pipeline, with those of a parallel
        /// group in place of the group. An <see cref="IPipeline"/> of another
        /// type gives the ones it lists.
        /// </summary>
        private static IEnumerable<IFlowElement> GetElements(
            IPipeline pipeline) =>
            pipeline is Core.FlowElements.Pipeline built ?
                built.EveryFlowElement :
                pipeline.FlowElements ?? Array.Empty<IFlowElement>();

        /// <summary>
        /// Get the Evidence whose keys the filter includes, which is none
        /// where there is no filter.
        /// </summary>
        private static List<KeyValuePair<string, object>> GetIncluded(
            IEvidenceKeyFilter filter,
            List<KeyValuePair<string, object>> evidence) =>
            evidence
                .Where(e => filter != null && filter.Include(e.Key))
                .ToList();

        /// <summary>
        /// Get the sequence from the Sequence Element's data.
        /// </summary>
        /// <remarks>
        /// With no Sequence Element in the pipeline there is no such data,
        /// and the sequence is 1 whatever the request asked for. The sequence
        /// is written into the script as a number, so anything other than a
        /// positive 32 bit integer, written as an integer or as a string of
        /// digits, gives 1 as well.
        /// </remarks>
        /// <param name="data"></param>
        /// <returns>The sequence, which is always at least 1.</returns>
        protected virtual int GetSequence(IFlowData data)
        {
            if(data == null)
            {
                throw new ArgumentException(Messages.ExceptionFlowDataIsNull);
            }

            int sequence = 1;
            if (TryGetSequenceValue(
                data,
                Engines.FiftyOne.Constants.EVIDENCE_SEQUENCE_SUFIX,
                out object sequenceObject))
            {
                if ((sequenceObject is int sequenceValue ||
                    (sequenceObject is string seq &&
                        int.TryParse(
                            seq,
                            NumberStyles.None,
                            CultureInfo.InvariantCulture,
                            out sequenceValue))) &&
                    sequenceValue > 0)
                {
                    sequence = sequenceValue;
                }
            }
            return sequence;
        }

        /// <summary>
        /// Get the session id from the Sequence Element's data.
        /// </summary>
        /// <remarks>
        /// With no Sequence Element in the pipeline there is no such data,
        /// and the session id is empty whatever the request asked for. The
        /// session id is written into the script inside quotes, so one that
        /// fails <see cref="JavaScriptResource.IsValidSessionId(string)"/>
        /// is empty as well.
        /// </remarks>
        /// <param name="data"></param>
        /// <returns>The session id, or an empty string.</returns>
        protected virtual string GetSessionId(IFlowData data)
        {
            if (data == null)
            {
                throw new ArgumentException(Messages.ExceptionFlowDataIsNull);
            }

            string sessionId = string.Empty;
            if (TryGetSequenceValue(
                data,
                Engines.FiftyOne.Constants.EVIDENCE_SESSIONID_SUFFIX,
                out object objSessionId))
            {
                sessionId = objSessionId?.ToString();
                if (JavaScriptResource.IsValidSessionId(sessionId) == false)
                {
                    sessionId = string.Empty;
                }
            }
            return sessionId;
        }

        /// <summary>
        /// Get one value from the Sequence Element's data.
        /// </summary>
        /// <remarks>
        /// The specification's step 5 takes both values from that data and
        /// not from Evidence, so a pipeline with no Sequence Element renders
        /// the defaults even when the request carried a session id or a
        /// sequence of its own.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/67ead6986f3118c68f0714325800b92d48ddc71f/pipeline-specification/pipeline-elements/javascript-builder.md#process">Specification</see>
        /// </remarks>
        /// <param name="data">The Flow Data to read.</param>
        /// <param name="key">The key of the value within that data.</param>
        /// <param name="value">The value, when there is one.</param>
        /// <returns>True when the value was there.</returns>
        private static bool TryGetSequenceValue(
            IFlowData data,
            string key,
            out object value)
        {
            value = null;
            return data.TryGet(
                    Engines.FiftyOne.FlowElements.SequenceElement
                        .DEFAULT_ELEMENT_DATA_KEY,
                    out IElementData sequenceData) &&
                sequenceData != null &&
                sequenceData.AsDictionary().TryGetValue(key, out value);
        }

        /// <summary>
        /// Decide whether the rendered script carries the block that asks
        /// the visitor's preference platform for an answer, which is what a
        /// 51Did is created from.
        /// </summary>
        /// <remarks>
        /// The base renders the block when the pipeline holds a 51Did
        /// element offering at least one available property, because a
        /// pipeline that cannot return a 51Did has no use for the answer.
        /// A host that serves many callers from one pipeline, the cloud
        /// being the one that does, overrides this and tests the caller's
        /// entitlement per request instead.
        /// </remarks>
        /// <param name="data">
        /// The <see cref="IFlowData"/> for the request being served.
        /// </param>
        /// <returns>
        /// True to render the block, false to leave it out.
        /// </returns>
        protected virtual bool RenderUserPrompt(IFlowData data)
        {
            if (data == null)
            {
                throw new ArgumentException(Messages.ExceptionFlowDataIsNull);
            }

            // A caller can build a script without a pipeline behind it, and
            // the mocked tests in this repository do exactly that, so a
            // missing pipeline means the block is left out rather than an
            // exception.
            var pipeline = data.Pipeline;
            if (pipeline == null)
            {
                return false;
            }

            if (_userPromptByPipeline.TryGetValue(pipeline, out _))
            {
                return true;
            }

            // The outer entry is created before the properties are
            // filtered, so an element offering nothing still has a key and
            // the inner dictionary has to be non empty as well.
            var available = pipeline.ElementAvailableProperties;
            var render = available != null &&
                available.TryGetValue(
                    FODID_ELEMENT_DATA_KEY,
                    out var properties) &&
                properties != null &&
                properties.Count > 0;

            if (render)
            {
                // GetValue rather than Add, because two requests can reach
                // this line for the same pipeline at once and Add throws
                // when the pipeline is already in the table.
                _userPromptByPipeline.GetValue(
                    pipeline, _ => _userPromptRemembered);
            }
            return render;
        }

        /// <summary>
        /// Build the JavaScript content and add it to the supplied
        /// <see cref="IFlowData"/> instance.
        /// </summary>
        /// <param name="data">
        /// The <see cref="IFlowData"/> instance to populate with the
        /// resulting <see cref="JavaScriptBuilderElementData"/> 
        /// and additional evidence source
        /// </param>
        /// <param name="javascriptBuilderElementDataProvider">
        /// Defines a destination for
        /// <see cref="JavaScriptBuilderElementData"/> 
        /// to be set into.
        /// Allows to store results outside of
        /// `data` (previous parameter).
        /// </param>
        /// <param name="jsonObject">
        /// The JSON data object to include in the JavaScript.
        /// </param>
        /// <param name="sessionId">
        /// The session Id to use in the JavaScript response.
        /// </param>
        /// <param name="sequence">
        /// The sequence value to use in the JavaScript response.
        /// </param>
        /// <param name="supportsPromises">
        /// True to build JavaScript that uses promises. False to
        /// build JavaScript that does not use promises.
        /// </param>
        /// <param name="supportsFetch">
        /// True to build JavaScript that makes use of the
        /// fetch API. Otherwise, the template will fall back to using 
        /// XMLHttpRequest.
        /// </param>
        /// <param name="url">
        /// The callback URL for the JavaScript to send a request to
        /// when it has new evidence values to supply.
        /// </param>
        /// <param name="parameters">The parameters to append to the URL</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the supplied flow data is null.
        /// </exception>
        [Obsolete("Nothing calls this overload. Use the overload that takes " +
            "a Uri, which is the one every path in this element reaches.")]
        protected void BuildJavaScript(
            IFlowData data,
            Func<IJavaScriptBuilderElementData> javascriptBuilderElementDataProvider,
            string jsonObject,
            string sessionId,
            int sequence,
            bool supportsPromises,
            bool supportsFetch,
            string url,
            string parameters)
        {
            BuildJavaScript(data, javascriptBuilderElementDataProvider, jsonObject, sessionId, sequence, supportsPromises, supportsFetch, new Uri(url), parameters);
        }

        /// <summary>
        /// Delegates to <see cref="IFlowData.GetOrAdd{T}(string, Func{IPipeline, T})"/>.
        /// </summary>
        /// <param name="data">Flow data to operate on.</param>
        /// <returns><see cref="IJavaScriptBuilderElementData"/> to set <see cref="IJavaScriptBuilderElementData.JavaScript"/> into.</returns>
        protected Func<IJavaScriptBuilderElementData> GetOrAddToData(IFlowData data)
        {
            return () =>
                data.GetOrAdd(
                ElementDataKeyTyped,
                CreateElementData);
        }

        /// <summary>
        /// Build the JavaScript content and add it to the supplied
        /// <see cref="IFlowData"/> instance.
        /// </summary>
        /// <param name="data">
        /// The <see cref="IFlowData"/> instance to populate with the
        /// resulting <see cref="JavaScriptBuilderElementData"/> 
        /// and additional evidence source
        /// </param>
        /// <param name="javascriptBuilderElementDataProvider">
        /// Defines a destination for
        /// <see cref="JavaScriptBuilderElementData"/> 
        /// to be set into.
        /// Allows to store results outside of
        /// `data` (previous parameter).
        /// </param>
        /// <param name="jsonObject">
        /// The JSON data object to include in the JavaScript.
        /// </param>
        /// <param name="sessionId">
        /// The session Id to use in the JavaScript response.
        /// </param>
        /// <param name="sequence">
        /// The sequence value to use in the JavaScript response.
        /// </param>
        /// <param name="supportsPromises">
        /// True to build JavaScript that uses promises. False to
        /// build JavaScript that does not use promises.
        /// </param>
        /// <param name="supportsFetch">
        /// True to build JavaScript that makes use of the
        /// fetch API. Otherwise, the template will fall back to using 
        /// XMLHttpRequest.
        /// </param>
        /// <param name="url">
        /// The callback URL for the JavaScript to send a request to
        /// when it has new evidence values to supply.
        /// </param>
        /// <param name="parameters">The parameters to append to the URL</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the supplied flow data is null.
        /// </exception>
        /// <remarks>
        /// The URL is written into the script as it is given, apart from
        /// percent-encoding each character that could end the string the
        /// script holds it in, and is not checked. A subclass that builds
        /// its URL from the request uses the overload that takes the
        /// protocol, host and endpoint instead.
        /// </remarks>
        protected void BuildJavaScript(
            IFlowData data, 
            Func<IJavaScriptBuilderElementData> javascriptBuilderElementDataProvider,
            string jsonObject,
            string sessionId,
            int sequence,
            bool supportsPromises,
            bool supportsFetch,
            Uri url,
            string parameters)
        {
            BuildJavaScript(data, javascriptBuilderElementDataProvider,
                jsonObject, sessionId, sequence, supportsPromises,
                supportsFetch, url, null, parameters);
        }

        /// <summary>
        /// Build the JavaScript content and add it to the supplied
        /// <see cref="IFlowData"/> instance, with a callback URL built from
        /// the protocol, host and endpoint.
        /// </summary>
        /// <remarks>
        /// The protocol and host usually come from the request, so the URL
        /// is checked against the rules in the
        /// <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/javascript-builder.md#callback-url">specification</see>
        /// before the script holds it. A URL that fails them is logged as an
        /// error the first time, and the script is built without callback
        /// functionality, as it is when the protocol, host or endpoint is not
        /// set.
        /// </remarks>
        /// <param name="data">
        /// The <see cref="IFlowData"/> instance to populate with the
        /// resulting <see cref="JavaScriptBuilderElementData"/>
        /// and additional evidence source
        /// </param>
        /// <param name="javascriptBuilderElementDataProvider">
        /// Defines a destination for
        /// <see cref="JavaScriptBuilderElementData"/>
        /// to be set into.
        /// </param>
        /// <param name="jsonObject">
        /// The JSON data object to include in the JavaScript.
        /// </param>
        /// <param name="sessionId">
        /// The session Id to use in the JavaScript response.
        /// </param>
        /// <param name="sequence">
        /// The sequence value to use in the JavaScript response.
        /// </param>
        /// <param name="supportsPromises">
        /// True to build JavaScript that uses promises. False to
        /// build JavaScript that does not use promises.
        /// </param>
        /// <param name="supportsFetch">
        /// True to build JavaScript that makes use of the
        /// fetch API. Otherwise, the template will fall back to using
        /// XMLHttpRequest.
        /// </param>
        /// <param name="protocol">
        /// The protocol of the callback URL, http or https in any case.
        /// </param>
        /// <param name="host">
        /// The host of the callback URL, which can start with user
        /// information and end with a port, a path, a query or a fragment.
        /// </param>
        /// <param name="endpoint">
        /// The endpoint of the callback URL, joined to the host with one
        /// '/'.
        /// </param>
        /// <param name="parameters">The parameters to append to the URL</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the supplied flow data is null.
        /// </exception>
        protected void BuildJavaScript(
            IFlowData data,
            Func<IJavaScriptBuilderElementData> javascriptBuilderElementDataProvider,
            string jsonObject,
            string sessionId,
            int sequence,
            bool supportsPromises,
            bool supportsFetch,
            string protocol,
            string host,
            string endpoint,
            string parameters)
        {
            BuildJavaScript(data, javascriptBuilderElementDataProvider,
                jsonObject, sessionId, sequence, supportsPromises,
                supportsFetch, null, CheckedUrl(protocol, host, endpoint),
                parameters);
        }

        /// <summary>
        /// The callback URL built from the protocol, host and endpoint when
        /// it passes the checks, and otherwise null. A URL that fails them
        /// is logged the first time only, quoted and escaped so that it
        /// cannot start a new log line.
        /// </summary>
        private string CheckedUrl(string protocol, string host, string endpoint)
        {
            var url = CallbackUrl.Of(protocol, host, endpoint);
            if (url == null)
            {
                return null;
            }
            if (url.Valid)
            {
                return url.Url;
            }
            if (Interlocked.Exchange(ref _invalidUrlLogged, 1) == 0)
            {
                Logger.LogError(string.Format(
                    CultureInfo.InvariantCulture,
                    Messages.ErrorCallbackUrlInvalid,
                    JsonText.Serialize(url.Url)));
            }
            return null;
        }

        /// <summary>
        /// Builds the script with the callback URL either as the
        /// <see cref="Uri"/> a subclass gave, or as the text
        /// <see cref="CheckedUrl"/> returned.
        /// </summary>
        private void BuildJavaScript(
            IFlowData data,
            Func<IJavaScriptBuilderElementData> javascriptBuilderElementDataProvider,
            string jsonObject,
            string sessionId,
            int sequence,
            bool supportsPromises,
            bool supportsFetch,
            Uri url,
            string checkedUrl,
            string parameters)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));

            IJavaScriptBuilderElementData elementData = javascriptBuilderElementDataProvider();
            if (elementData is JavaScriptBuilderElementData builderData &&
                _parametersIncomplete.Remove(data))
            {
                builderData.ParametersIncomplete = true;
            }

            string objectName = ObjName;
            // Try and get the requested object name from evidence. The name
            // is written into the script as it is, so a name that is not a
            // valid identifier is ignored in favour of the configured one.
            // The requested text is not logged because it comes from the
            // request.
            if (data.TryGetEvidence(Constants.EVIDENCE_OBJECT_NAME,
                out object objObjectName) &&
                objObjectName != null)
            {
                var requested = objObjectName.ToString();
                if (IsValidObjectName(requested))
                {
                    objectName = requested;
                }
                else
                {
                    Logger.LogWarning(string.Format(
                        CultureInfo.InvariantCulture,
                        Messages.WarningObjectNameInvalid,
                        ObjName));
                }
            }

            bool enableCookies = EnableCookies;
            // Try and get the requested enable cookies option from evidence.
            if (data.TryGetEvidence(Constants.EVIDENCE_ENABLE_COOKIES,
                out object objEnableCookies))
            {
                enableCookies = objEnableCookies != null &&
                    bool.TryParse(objEnableCookies.ToString(), out var boolEnableCookies) ?
                    boolEnableCookies : EnableCookies;
            }

            var updateEnabled = checkedUrl != null ||
                (url != null && url.AbsoluteUri.Length > 0);

            // This check won't be 100% fool-proof but it only needs to be 
            // reasonably accurate and not take too long.
            var hasDelayedProperties = jsonObject != null && 
                jsonObject.Contains("delayexecution");

            var userPrompt = RenderUserPrompt(data);

            JavaScriptResource javaScriptObj = new JavaScriptResource(
                objectName,
                jsonObject,
                sessionId,
                sequence,
                supportsPromises,
                supportsFetch,
                url,
                parameters,
                enableCookies,
                updateEnabled,
                hasDelayedProperties)
            {
                UserPrompt = userPrompt,
                CheckedUrl = checkedUrl,
            };

            string content = _stubble.Render(_template, javaScriptObj.AsDictionary());

            string minifiedContent = content;

            if (_minify)
            {
                // Minimize the script.
                var ugly = Uglify.Js(content);

                if (ugly.HasErrors)
                {
                    // If there were are errors then log them and
                    // return the non-minified response.

                    minifiedContent = content;

                    if (_lastRequestWasError == false)
                    {
                        StringBuilder errorText = new StringBuilder();
                        errorText.AppendLine("Errors occurred when minifying JavaScript.");
                        var logged = javaScriptObj.AsDictionary();
                        logged["_parameters"] = LoggedParameters(parameters);
                        var loggedContent = _stubble.Render(_template, logged);
                        foreach (var error in ugly.Errors)
                        {
                            errorText.AppendLine($"{error.ErrorCode}: {error.Message}. " +
                                $"Line(s) {error.StartLine}-{error.EndLine}. " +
                                $"Column(s) {error.StartColumn}-{error.EndColumn}");
                        }
                        errorText.AppendLine(loggedContent);
                        Logger.LogError(ErrorLog.TextOf(
                            this, errorText.ToString(), data));
                        _lastRequestWasError = true;
#pragma warning disable CS0618 // Type or member is obsolete
                        // This usage should be replaced with the 
                        // CancellationToken implementation once it 
                        // is available.
                        data.Stop = true;
#pragma warning restore CS0618 // Type or member is obsolete
                    }
                }
                else
                {
                    minifiedContent = ugly.Code;
                }
            }

            elementData.JavaScript = minifiedContent;
        }

        /// <summary>
        /// The parameters of the script as a log entry shows them, where a
        /// sealed Human Confidence result, a transaction, and a challenge are
        /// <see cref="EvidenceLogValue.NotLogged"/>.
        /// </summary>
        private static string LoggedParameters(string parameters)
        {
            if (string.IsNullOrEmpty(parameters))
            {
                return parameters;
            }
            try
            {
                var logged = JsonSerializer
                    .Deserialize<Dictionary<string, JsonElement>>(parameters);
                if (logged != null)
                {
                    return JsonText.Serialize(logged.ToDictionary(
                        p => p.Key,
                        p => EvidenceLogValue.Of(
                            Core.Constants.EVIDENCE_QUERY_PREFIX +
                                Core.Constants.EVIDENCE_SEPERATOR + p.Key,
                            null) == EvidenceLogValue.NotLogged ?
                            EvidenceLogValue.NotLogged :
                            JsonAsSent.ValueOf(p.Value)));
                }
            }
            catch (Exception e) when (e is JsonException ||
                e is ArgumentException || e is InvalidOperationException)
            {
                // A subclass can give text that is not JSON.
            }
            return JsonText.Serialize(EvidenceLogValue.NotLogged);
        }

        /// <summary>
        /// Build the JavaScript content and add it to the supplied
        /// <see cref="IFlowData"/> instance.
        /// </summary>
        /// <param name="data">
        /// The <see cref="IFlowData"/> instance to populate with the
        /// resulting <see cref="JavaScriptBuilderElementData"/> 
        /// and additional evidence source
        /// </param>
        /// <param name="jsonObject">
        /// The JSON data object to include in the JavaScript.
        /// </param>
        /// <param name="sessionId">
        /// The session Id to use in the JavaScript response.
        /// </param>
        /// <param name="sequence">
        /// The sequence value to use in the JavaScript response.
        /// </param>
        /// <param name="supportsPromises">
        /// True to build JavaScript that uses promises. False to
        /// build JavaScript that does not use promises.
        /// </param>
        /// <param name="supportsFetch">
        /// True to build JavaScript that makes use of the
        /// fetch API. Otherwise, the template will fall back to using 
        /// XMLHttpRequest.
        /// </param>
        /// <param name="url">
        /// The callback URL for the JavaScript to send a request to
        /// when it has new evidence values to supply.
        /// </param>
        /// <param name="parameters">The parameters to append to the URL</param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the supplied flow data is null.
        /// </exception>
        protected void BuildJavaScript(
            IFlowData data,
            string jsonObject,
            string sessionId,
            int sequence,
            bool supportsPromises,
            bool supportsFetch,
            Uri url,
            string parameters)
        {
            BuildJavaScript(data, GetOrAddToData(data), jsonObject, sessionId, sequence, supportsPromises, supportsFetch, url, parameters);
        }

        /// <summary>
        /// Cleanup any unmanaged resources.
        /// </summary>
        protected override void UnmanagedResourcesCleanup()
		{ }
	}
}
