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

using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Web.Services;
using FiftyOne.Pipeline.Web.Shared.Data;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.Web.Tests
{

    [TestClass]
    public class WebRequestEvidenceServiceTest
    {
        private class MockCookieCollection : IRequestCookieCollection
        {
            private Dictionary<string, string> _dict;

            public MockCookieCollection(Dictionary<string, string> values)
            {
                _dict = values;
            }

            public string this[string key] => _dict[key];

            public int Count => _dict.Count;

            public ICollection<string> Keys => _dict.Keys;

            public bool ContainsKey(string key)
            {
                return _dict.ContainsKey(key);
            }

            public IEnumerator<KeyValuePair<string, string>> GetEnumerator()
            {
                return _dict.GetEnumerator();
            }

            public bool TryGetValue(string key, out string value)
            {
                return _dict.TryGetValue(key, out value);
            }

            IEnumerator IEnumerable.GetEnumerator()
            {
                return _dict.GetEnumerator();
            }
        }


        private static string EXPECTED_VALUE = "expected";

        private static string REQUIRED_KEY = "requiredkey";
        private static string NOT_REQUIRED_KEY = "notrequiredkey";
        private static string FORM_KEY = "formValueKey";
        private static string FORM_VALUE = "formValueValue";

        private static IPAddress IP = new IPAddress(123321);

        private Mock<IFlowData> _flowData;
        private WebRequestEvidenceService _service;
        private Mock<HttpRequest> _request;

        /// <summary>
        /// Set up the test by creating a new service and initialising any
        /// required objects and keys.
        /// </summary>
        [TestInitialize]
        public void StartUp()
        {
            var values = new Dictionary<string, string>() {
                { REQUIRED_KEY, EXPECTED_VALUE },
                { "null", null } };
            var valuesV = new Dictionary<string, StringValues>() {
                { REQUIRED_KEY, new StringValues(EXPECTED_VALUE) },
                { "null", new StringValues((string)null) } };

            var headers = new HeaderDictionary(valuesV);
            var query = new QueryCollection(valuesV);
            var cookies = new MockCookieCollection(values);
            var formValues = new FormCollection(
                new Dictionary<string, StringValues>() {
                    { FORM_KEY, new StringValues(FORM_VALUE) }
                });

            _request = new Mock<HttpRequest>();
            _flowData = new Mock<IFlowData>();
            LoggerFactory factory = new LoggerFactory();
            _service = new WebRequestEvidenceService(factory.CreateLogger<WebRequestEvidenceService>());

            _request.SetupGet(r => r.Headers).Returns(headers);
            _request.SetupGet(r => r.Cookies).Returns(cookies);
            _request.SetupGet(r => r.Query).Returns(query);
            _request.SetupGet(r => r.Form).Returns(formValues);

            _request.SetupGet(r => r.HttpContext.Connection.RemoteIpAddress)
                .Returns(IP);
            _request.SetupGet(r => r.IsHttps).Returns(true);
            _request.SetupGet(r => r.ContentType)
                .Returns(Shared.Constants.CONTENT_TYPE_FORM[0]);
            _request.SetupGet(r => r.Method)
                .Returns(Shared.Constants.METHOD_POST);
        }

        /// <summary>
        /// Set a single required key in the flow data.
        /// </summary>
        /// <param name="key">required key to set</param>
        private void SetRequiredKey(string key)
        {
            _flowData.SetupGet(f => f.EvidenceKeyFilter)
                .Returns(new EvidenceKeyFilterWhitelist(
                    new List<string>() { key }));
        }

        /// <summary>
        /// Check that a null client IP will not cause any failures 
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_IpNull()
        {
            SetRequiredKey(Core.Constants.EVIDENCE_CLIENTIP_KEY);
            _request.SetupGet(r => r.HttpContext.Connection.RemoteIpAddress)
                .Returns((IPAddress)null);

            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);
            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_CLIENTIP_KEY, It.IsAny<object>()),
                Times.Never);
        }

        /// <summary>
        /// Check that the client IP value is set in the evidence as expected. 
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_IpVerify()
        {
            SetRequiredKey(Core.Constants.EVIDENCE_CLIENTIP_KEY);

            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);
            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_CLIENTIP_KEY, IP.ToString()),
                Times.Once);
        }

        /// <summary>
        /// Check thhat the request protocol is always added to the
        /// evidence.
        /// </summary>
        [TestMethod]

        public void WebRequestEvidenceService_ContainsProtocol()
        {
            SetRequiredKey(Core.Constants.EVIDENCE_PROTOCOL);
            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);
            _flowData.Verify(f => f.AddEvidence(
                It.IsAny<string>(), It.IsAny<string>()),
                Times.Once);
            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_PROTOCOL, "https"),
                Times.Once);
        }

        /// <summary>
        /// The method, the path and the whole query string are added where
        /// an element asks for them, exactly as the request carried them.
        /// The values rebuild the text an HTTP message signature was made
        /// over, so a changed byte here makes a valid signature read as
        /// invalid.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_RequestLine()
        {
            _request.SetupGet(r => r.Method).Returns("GET");
            _request.SetupGet(r => r.Path)
                .Returns(new PathString("/products/compare"));
            _request.SetupGet(r => r.QueryString)
                .Returns(new QueryString("?id=7&sort=name"));

            SetRequiredKeys(new List<string>()
            {
                Core.Constants.EVIDENCE_REQUEST_METHOD_KEY,
                Core.Constants.EVIDENCE_REQUEST_PATH_KEY,
                Core.Constants.EVIDENCE_REQUEST_QUERY_KEY,
            });
            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);

            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_METHOD_KEY, "GET"),
                Times.Once);
            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_PATH_KEY,
                "/products/compare"),
                Times.Once);
            // The query string goes into evidence without its leading
            // question mark, which whatever needs it puts back.
            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_QUERY_KEY, "id=7&sort=name"),
                Times.Once);
        }

        /// <summary>
        /// The path and the query are taken from the raw request target,
        /// so percent escapes survive. 'Path' and 'QueryString' hand back
        /// the decoded forms, where '/a%2Fb' reads as '/a/b', and these
        /// values rebuild the text an HTTP message signature was made
        /// over, so a decoded byte makes a valid signature read as
        /// invalid.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_RequestLineKeepsEscapes()
        {
            const string rawTarget = "/a%2Fb/c%20d?q=%2Fx%20y&r=1";
            var features = new FeatureCollection();
            features.Set<IHttpRequestFeature>(new HttpRequestFeature()
            {
                RawTarget = rawTarget,
            });
            _request.SetupGet(r => r.Method).Returns("GET");
            _request.SetupGet(r => r.HttpContext.Features).Returns(features);
            // The decoded forms the framework would otherwise be read
            // from, which the assertions below must not see.
            _request.SetupGet(r => r.Path)
                .Returns(new PathString("/a/b/c d"));
            _request.SetupGet(r => r.QueryString)
                .Returns(new QueryString("?q=/x y&r=1"));

            SetRequiredKeys(new List<string>()
            {
                Core.Constants.EVIDENCE_REQUEST_PATH_KEY,
                Core.Constants.EVIDENCE_REQUEST_QUERY_KEY,
            });
            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);

            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_PATH_KEY, "/a%2Fb/c%20d"),
                Times.Once);
            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_QUERY_KEY,
                "q=%2Fx%20y&r=1"),
                Times.Once);
        }

        /// <summary>
        /// Where the raw request target cannot be read, the escaped forms
        /// of the framework's own path and query are used, which are as
        /// close to the request line as it can give. A raw target in the
        /// absolute form a proxy may send, or the asterisk form of an
        /// OPTIONS request, takes the same route.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_RequestLineWithoutARawTarget()
        {
            _request.SetupGet(r => r.Method).Returns("GET");
            _request.SetupGet(r => r.HttpContext.Features)
                .Returns(new FeatureCollection());
            _request.SetupGet(r => r.Path)
                .Returns(new PathString("/a b"));
            _request.SetupGet(r => r.QueryString)
                .Returns(new QueryString("?q=1"));

            SetRequiredKeys(new List<string>()
            {
                Core.Constants.EVIDENCE_REQUEST_PATH_KEY,
                Core.Constants.EVIDENCE_REQUEST_QUERY_KEY,
            });
            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);

            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_PATH_KEY, "/a%20b"),
                Times.Once);
            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_QUERY_KEY, "q=1"),
                Times.Once);
        }

        /// <summary>
        /// An application mounted under a path base signs the whole path,
        /// because that is what the request line carried, so the base goes
        /// back on the front of the framework's own path.
        /// </summary>
        /// <remarks>
        /// 'UsePathBase' takes the mounted part off 'Path' before the
        /// application sees it, so reading 'Path' alone builds a path
        /// shorter than the one that was signed. A signature covering
        /// '@path' or '@target-uri' would then read as a mismatch, which
        /// says the agent was lying, rather than as a value this
        /// integration could not supply. This only arises where the raw
        /// target cannot be read, because the raw target already carries
        /// the whole path.
        /// </remarks>
        [TestMethod]
        public void WebRequestEvidenceService_RequestLineKeepsThePathBase()
        {
            _request.SetupGet(r => r.Method).Returns("GET");
            _request.SetupGet(r => r.HttpContext.Features)
                .Returns(new FeatureCollection());
            _request.SetupGet(r => r.PathBase)
                .Returns(new PathString("/app"));
            _request.SetupGet(r => r.Path)
                .Returns(new PathString("/search"));
            _request.SetupGet(r => r.QueryString)
                .Returns(new QueryString("?q=1"));

            SetRequiredKeys(new List<string>()
            {
                Core.Constants.EVIDENCE_REQUEST_PATH_KEY,
                Core.Constants.EVIDENCE_REQUEST_QUERY_KEY,
            });
            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);

            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_PATH_KEY, "/app/search"),
                Times.Once);
        }

        /// <summary>
        /// A request with no query string still adds the query key, empty,
        /// so that a missing key always means this integration does not
        /// supply the request line rather than that the request carried no
        /// query.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_RequestLineEmptyQuery()
        {
            _request.SetupGet(r => r.Method).Returns("GET");
            _request.SetupGet(r => r.Path).Returns(new PathString("/"));
            _request.SetupGet(r => r.QueryString).Returns(new QueryString());

            SetRequiredKey(Core.Constants.EVIDENCE_REQUEST_QUERY_KEY);
            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);

            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_QUERY_KEY, ""),
                Times.Once);
        }

        /// <summary>
        /// Where no element asks for the request line, none of it is added.
        /// This is what keeps the new values out of every pipeline that
        /// holds no element needing them, which is nearly all of them.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_RequestLineNotRequired()
        {
            _request.SetupGet(r => r.Method).Returns("GET");
            _request.SetupGet(r => r.Path)
                .Returns(new PathString("/products/compare"));
            _request.SetupGet(r => r.QueryString)
                .Returns(new QueryString("?id=7"));

            SetRequiredKey(Core.Constants.EVIDENCE_CLIENTIP_KEY);
            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);

            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_METHOD_KEY,
                It.IsAny<object>()),
                Times.Never);
            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_PATH_KEY,
                It.IsAny<object>()),
                Times.Never);
            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_QUERY_KEY,
                It.IsAny<object>()),
                Times.Never);
        }

        /// <summary>
        /// Set several required keys in the flow data.
        /// </summary>
        /// <param name="keys">the required keys</param>
        private void SetRequiredKeys(List<string> keys)
        {
            _flowData.SetupGet(f => f.EvidenceKeyFilter)
                .Returns(new EvidenceKeyFilterWhitelist(keys));
        }

        /// <summary>
        /// Set the required key in the flow data to "prefix.requiredkey" where
        /// prefix is supplied, and the required key is a constant which exists
        /// in headers, cookies and query parameters.
        /// 
        /// Then test that the evidence for the required key (and only the
        /// required key) is added to the flow data evidence collection.
        /// </summary>
        /// <param name="prefix">prefix to test</param>
        private void CheckRequired(string prefix, string key, string expectedValue)
        {
            SetRequiredKey(prefix + "." + key);
            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);
            _flowData.Verify(f => f.AddEvidence(
                It.IsAny<string>(), It.IsAny<string>()),
                Times.Once);
            _flowData.Verify(f => f.AddEvidence(
                prefix + "." + key, expectedValue),
                Times.Once);
        }

        /// <summary>
        /// Set the required key in the flow data to "prefix.notrequiredkey"
        /// where prefix is supplied, and the not required key is a constant
        /// which does not exist anywhere in the request.
        /// 
        /// Then test that no evidence is added to the flow data evidence
        /// collection.
        /// </summary>
        /// <param name="prefix"></param>
        private void CheckNotRequired(string prefix)
        {
            SetRequiredKey(prefix + "." + NOT_REQUIRED_KEY);
            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);
            _flowData.Verify(f => f.AddEvidence(
                It.IsAny<string>(), It.IsAny<string>()),
                Times.Never);
        }

        /// <summary>
        /// Test that a client IP address required by a flow data is correctly
        /// added to its evidence collection.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_AddClientIp()
        {
            var key = "server.client-ip";
            SetRequiredKey(key);
            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);
            _flowData.Verify(f => f.AddEvidence(
                It.IsAny<string>(), It.IsAny<string>()),
                Times.Once);
            _flowData.Verify(f => f.AddEvidence(key, IP.ToString()), Times.Once);
        }

        /// <summary>
        /// Test that an existing header required by a flow data is correctly
        /// added to its evidence collection.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_AddRequiredHeader()
        {
            CheckRequired("header", REQUIRED_KEY, EXPECTED_VALUE);
        }

        /// <summary>
        /// Test that a non-existent header required by a flow data is not
        /// added to its evidence collection (and neither is anything else).
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_AddNotRequiredHeader()
        {
            CheckNotRequired("header");
        }

        /// <summary>
        /// Test that an existing cookie required by a flow data is correctly
        /// added to its evidence collection.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_AddRequiredCookie()
        {
            CheckRequired("cookie", REQUIRED_KEY, EXPECTED_VALUE);
        }

        /// <summary>
        /// Test that a non-existent cookie required by a flow data is not
        /// added to its evidence collection (and neither is anything else).
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_AddNotRequiredCookie()
        {
            CheckNotRequired("cookie");
        }

        /// <summary>
        /// Test that an existing query parameter required by a flow data is
        /// correctly added to its evidence collection.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_AddRequiredParam()
        {
            CheckRequired("query", REQUIRED_KEY, EXPECTED_VALUE);
        }

        /// <summary>
        /// Test that a non-existent query parameter  required by a flow data
        /// is not added to its evidence collection (and neither is anything
        /// else).
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_AddNotRequiredParam()
        {
            CheckNotRequired("query");
        }

        public static IEnumerable<object[]> GetContentTypes
        {
            get
            {
                foreach (var entry in Shared.Constants.CONTENT_TYPE_FORM)
                {
                    yield return new object[] { entry };
                }
            }
        }
        /// <summary>
        /// Test that evidence is added from form parameters for each 
        /// valid content type.
        /// </summary>
        [DataTestMethod]
        [DynamicData(nameof(GetContentTypes))]
        public void WebRequestEvidenceService_AddFormParam(string contentType)
        {
            _request.SetupGet(r => r.ContentType).Returns(contentType);
            CheckRequired("query", FORM_KEY, FORM_VALUE);
        }

        /// <summary>
        /// Test that form parameters will not be read if type is not post
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_AddFormParam_NotPost()
        {
            _request.SetupGet(r => r.Method).Returns("TEST");
            _request.SetupGet(r => r.Form).Throws(new System.Exception(
                "This test should not be trying to access form values"));
            CheckNotRequired("query");
        }

        /// <summary>
        /// Test that form parameters will not be read if content type
        /// is not url encoded form
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_AddFormParam_NotForm()
        {
            _request.SetupGet(r => r.ContentType).Returns("TEST");
            _request.SetupGet(r => r.Form).Throws(new System.Exception(
                "This test should not be trying to access form values"));
            CheckNotRequired("query");
        }

        /// <summary>
        /// A form isn't read where nothing wants a 'query' key, which is
        /// what its parameters are added under.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_AddFormParam_NoQueryKeyWanted()
        {
            SetRequiredKey("header." + REQUIRED_KEY);
            _request.Invocations.Clear();

            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);

            _request.VerifyGet(r => r.Form, Times.Never());
            _flowData.Verify(f => f.AddEvidence(
                "header." + REQUIRED_KEY, EXPECTED_VALUE), Times.Once);
        }

        [TestMethod]
        public void WebRequestEvidenceService_InvalidForm()
        {
            _request.SetupGet(r => r.Form).Throws(new InvalidDataException());
            // Check that this does not throw an exception.
            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);

        }

        /// <summary>
        /// Regression test for issue #298.
        ///
        /// When the client disconnects mid-POST, the access to
        /// <see cref="HttpRequest.Form"/> throws an
        /// <see cref="IOException"/> -- Kestrel's
        /// <c>BadHttpRequestException</c> inherits from it. Pre-fix, the
        /// inner catch only handled <see cref="InvalidDataException"/>
        /// so the IOException escaped to the outer general catch and
        /// was logged at Warning level, surfacing as
        /// ExceptionTelemetry in App Insights. Post-fix the inner
        /// catch covers IOException too and the service swallows it
        /// silently.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_BenignClientDisconnect_DoesNotThrow()
        {
            _request.SetupGet(r => r.Form).Throws(
                new IOException("Unexpected end of request content."));
            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);
        }

        /// <summary>
        /// As above but for the <c>MinRequestBodyDataRate</c> abort,
        /// which Kestrel surfaces with the same exception shape but a
        /// different message string.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_BenignSlowUpload_DoesNotThrow()
        {
            _request.SetupGet(r => r.Form).Throws(
                new IOException(
                    "Reading the request body timed out due to data " +
                    "arriving too slowly. See MinRequestBodyDataRate."));
            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);
        }

        /// <summary>
        /// Set the required key in the flow data to "prefix.null" where prefix
        /// if provided, and null is a null value which exists in headers,
        /// cookies and query parameters.
        /// 
        /// Then test that the evidence for the required key (and only the
        /// required key) is added to the flow data evidence collection as an
        /// empty string, and that a null reference exception does not occur.
        /// </summary>
        /// <param name="prefix">prefix to test</param>
        private void CheckNullValue(string prefix)
        {
            SetRequiredKey(prefix + ".null");
            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);
            _flowData.Verify(f => f.AddEvidence(
                It.IsAny<string>(), It.IsAny<string>()),
                Times.Once);
            _flowData.Verify(f => f.AddEvidence(
                prefix + ".null", ""),
                Times.Once);
        }

        /// <summary>
        /// Test that a null header value is added to the flow data evidence
        /// collection as an empty string, and that a null reference exception
        /// does not occur.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_NullHeaderValue()
        {
            CheckNullValue("header");
        }

        /// <summary>
        /// Test that a null cookie value is added to the flow data evidence
        /// collection as an empty string, and that a null reference exception
        /// does not occur.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_NullCookieValue()
        {
            CheckNullValue("cookie");
        }
        /// <summary>
        /// Test that a null query parameter value is added to the flow data
        /// evidence collection as an empty string, and that a null reference
        /// exception does not occur.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_NullParamValue()
        {
            CheckNullValue("query");
        }

        /// <summary>
        /// A session that holds values in memory.
        /// </summary>
        private class MemorySession : ISession
        {
            private readonly Dictionary<string, byte[]> _values =
                new Dictionary<string, byte[]>();

            public bool IsAvailable => true;

            public string Id => "session-id";

            public IEnumerable<string> Keys => _values.Keys;

            public void Clear() => _values.Clear();

            public Task CommitAsync(CancellationToken cancellationToken = default) =>
                Task.CompletedTask;

            public Task LoadAsync(CancellationToken cancellationToken = default) =>
                Task.CompletedTask;

            public void Remove(string key) => _values.Remove(key);

            public void Set(string key, byte[] value) => _values[key] = value;

            public bool TryGetValue(string key, out byte[] value) =>
                _values.TryGetValue(key, out value);
        }

        /// <summary>
        /// Each session value is added under the session prefix, and the
        /// session itself under session.session, as the web integration
        /// section of the specification names them.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_Session()
        {
            var sessionValueKey = Core.Constants.EVIDENCE_SESSION_PREFIX +
                Core.Constants.EVIDENCE_SEPERATOR + "colour";
            _flowData.SetupGet(f => f.EvidenceKeyFilter)
                .Returns(new EvidenceKeyFilterWhitelist(new List<string>() {
                    sessionValueKey,
                    Core.Constants.EVIDENCE_SESSION_KEY }));
            var session = new MemorySession();
            session.SetString("colour", "blue");
            SetSession(session);

            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);

            _flowData.Verify(f => f.AddEvidence(sessionValueKey, "blue"),
                Times.Once);
            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_SESSION_KEY,
                It.Is<object>(o => o is IAspSession)),
                Times.Once);
        }

        /// <summary>
        /// With no session, nothing is added under the session prefix,
        /// neither the session itself nor any value.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_NoSession()
        {
            _flowData.SetupGet(f => f.EvidenceKeyFilter)
                .Returns(new EvidenceKeyFilterWhitelist(new List<string>() {
                    Core.Constants.EVIDENCE_SESSION_KEY }));
            SetNoSession();

            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);

            _flowData.Verify(f => f.AddEvidence(
                It.Is<string>(k => k.StartsWith(
                    Core.Constants.EVIDENCE_SESSION_PREFIX +
                        Core.Constants.EVIDENCE_SEPERATOR,
                    System.StringComparison.OrdinalIgnoreCase)),
                It.IsAny<object>()),
                Times.Never);
        }

        /// <summary>
        /// The session feature that session middleware adds to a request.
        /// </summary>
        private sealed class SessionFeature : ISessionFeature
        {
            public ISession Session { get; set; }
        }

        /// <summary>
        /// Give the request a session, as session middleware does, through
        /// both the session feature and HttpContext.Session.
        /// </summary>
        private void SetSession(ISession session)
        {
            var features = new FeatureCollection();
            features.Set<ISessionFeature>(new SessionFeature
            {
                Session = session
            });
            _request.SetupGet(r => r.HttpContext.Features).Returns(features);
            _request.SetupGet(r => r.HttpContext.Session).Returns(session);
        }

        /// <summary>
        /// Leave the request without a session, as a request that session
        /// middleware has not handled is. HttpContext.Session then throws,
        /// as it does in ASP.NET Core.
        /// </summary>
        private void SetNoSession()
        {
            _request.SetupGet(r => r.HttpContext.Features)
                .Returns(new FeatureCollection());
            _request.SetupGet(r => r.HttpContext.Session)
                .Throws(new System.InvalidOperationException(
                    "Session has not been configured for this application " +
                    "or request."));
        }

        /// <summary>
        /// Whether a request has a session is decided for each request, so
        /// a first request without one does not stop the session values of
        /// a later request from being added, as happens where session
        /// middleware runs for some paths only.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_SessionDecidedForEachRequest()
        {
            var sessionValueKey = Core.Constants.EVIDENCE_SESSION_PREFIX +
                Core.Constants.EVIDENCE_SEPERATOR + "colour";
            _flowData.SetupGet(f => f.EvidenceKeyFilter)
                .Returns(new EvidenceKeyFilterWhitelist(new List<string>() {
                    sessionValueKey }));
            SetNoSession();
            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);

            var session = new MemorySession();
            session.SetString("colour", "blue");
            SetSession(session);
            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);

            _flowData.Verify(f => f.AddEvidence(sessionValueKey, "blue"),
                Times.Once);
        }

        /// <summary>
        /// The protocol comes from the request when it is secure, then
        /// from X-Origin-Proto, then from X-Forwarded-Proto, and is http
        /// otherwise. Each header holds a different value, so the value
        /// added shows which one was read.
        /// </summary>
        [DataTestMethod]
        [DataRow(true, "origin-value", "forwarded-value", "https")]
        [DataRow(false, "origin-value", "forwarded-value", "origin-value")]
        [DataRow(false, null, "forwarded-value", "forwarded-value")]
        [DataRow(false, null, null, "http")]
        public void WebRequestEvidenceService_ProtocolSource(
            bool isHttps,
            string originProto,
            string forwardedProto,
            string expected)
        {
            SetRequiredKey(Core.Constants.EVIDENCE_PROTOCOL);
            var headers = new HeaderDictionary();
            if (originProto != null)
            {
                headers["X-Origin-Proto"] = originProto;
            }
            if (forwardedProto != null)
            {
                headers["X-Forwarded-Proto"] = forwardedProto;
            }
            _request.SetupGet(r => r.Headers).Returns(headers);
            _request.SetupGet(r => r.IsHttps).Returns(isHttps);

            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);

            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_PROTOCOL, expected),
                Times.Once);
        }

        /// <summary>
        /// The scheme of the connection is added where an element asks for
        /// it, and is never what a header, the request's own scheme, or the
        /// client certificate says.
        /// </summary>
        [DataTestMethod]
        [DataRow(true, "HTTP/1.1", "http", "http", "https")]
        [DataRow(true, "HTTP/2", null, "http", "https")]
        [DataRow(true, "HTTP/1.1", null, null, "https")]
        [DataRow(false, "HTTP/3", null, "http", "https")]
        [DataRow(false, "HTTP/1.1", "https", "https", "http")]
        [DataRow(false, "HTTP/2", null, "https", "http")]
        [DataRow(false, "HTTP/1.1", null, null, "http")]
        [DataRow(false, null, null, null, "http")]
        [DataRow(false, null, "https", "https", null)]
        [DataRow(false, "HTTP/1.1", null, null, null)]
        public void WebRequestEvidenceService_SchemeOfTheConnection(
            bool isTls,
            string protocol,
            string originProto,
            string forwardedProto,
            string expected)
        {
            SetRequiredKey(Core.Constants.EVIDENCE_REQUEST_SCHEME_KEY);
            var headers = new HeaderDictionary();
            if (originProto != null)
            {
                headers["X-Origin-Proto"] = originProto;
            }
            if (forwardedProto != null)
            {
                headers["X-Forwarded-Proto"] = forwardedProto;
            }
            _request.SetupGet(r => r.Headers).Returns(headers);
            var features = new FeatureCollection();
            features.Set(new Mock<ITlsConnectionFeature>().Object);
            if (isTls)
            {
                features.Set(new Mock<ITlsHandshakeFeature>().Object);
            }
            _request.SetupGet(r => r.HttpContext.Features).Returns(features);
            _request.SetupGet(r => r.Protocol).Returns(protocol);
            _request.SetupGet(r => r.IsHttps).Returns(expected != "https");
            // No method is a request object that came over no connection,
            // which has no scheme.
            var times = expected == null ? Times.Never() : Times.Once();
            _request.SetupGet(r => r.Method)
                .Returns(expected == null ? string.Empty : "GET");

            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);

            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_SCHEME_KEY, expected),
                times);
            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_SCHEME_KEY,
                It.IsAny<object>()),
                times);
        }

        /// <summary>
        /// Where no element asks for the scheme of the connection, it is
        /// not added.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_SchemeNotRequired()
        {
            SetRequiredKeys(new List<string>()
            {
                Core.Constants.EVIDENCE_PROTOCOL,
                Core.Constants.EVIDENCE_REQUEST_METHOD_KEY,
            });

            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);

            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_REQUEST_SCHEME_KEY,
                It.IsAny<object>()),
                Times.Never);
        }

        /// <summary>
        /// Where no element asks for the protocol, it is not added.
        /// </summary>
        [TestMethod]
        public void WebRequestEvidenceService_ProtocolNotRequired()
        {
            SetRequiredKey(NOT_REQUIRED_KEY);

            _service.AddEvidenceFromRequest(_flowData.Object, _request.Object);

            _flowData.Verify(f => f.AddEvidence(
                Core.Constants.EVIDENCE_PROTOCOL, It.IsAny<object>()),
                Times.Never);
        }

        /// <summary>
        /// A content type can carry parameters after a semicolon, such as
        /// the boundary of a multipart form or the character set of a URL
        /// encoded one, and its type and subtype can be in any case. The
        /// form is read for each.
        /// </summary>
        [DataTestMethod]
        [DataRow("multipart/form-data; boundary=----boundary")]
        [DataRow("application/x-www-form-urlencoded; charset=UTF-8")]
        [DataRow("Application/X-WWW-Form-Urlencoded")]
        public void WebRequestEvidenceService_AddFormParam_TypeWithParameters(
            string contentType)
        {
            _request.SetupGet(r => r.ContentType).Returns(contentType);
            CheckRequired("query", FORM_KEY, FORM_VALUE);
        }
    }
}
