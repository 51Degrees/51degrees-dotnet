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
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace FiftyOne.Pipeline.CloudRequestEngine.Tests;

/// <summary>
/// The request to the cloud carries no Evidence that usage sharing never
/// shares, as the Processing section of the Cloud Request Engine
/// specification sets out. Every header but Cookie, Authorization,
/// Proxy-Authorization, Forwarded, X-Origin-Proto, and X-Forwarded-Proto,
/// and every 51D_ value, still goes when the cloud does not list it.
/// <see cref="CloudRequestEngineHeaderRulesTests"/> covers the headers with
/// rules of their own.
/// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/cloud-request-engine.md#processing">Specification</see>
/// </summary>
[TestClass]
public class CloudRequestEngineUsageSharingRulesTests
{
    /// <summary>
    /// The query key that the other Flow Element in the Pipeline accepts.
    /// </summary>
    private const string AcceptedKey = "query.accepted";

    /// <summary>
    /// Answers the three endpoints the engine calls, listing the
    /// User-Agent and query.id.email, and keeps the body of every json
    /// request.
    /// </summary>
    private sealed class Cloud : HttpMessageHandler
    {
        public ConcurrentQueue<string> JsonBodies { get; } =
            new ConcurrentQueue<string>();

        /// <summary>
        /// One more key to list, or null for none.
        /// </summary>
        public string AlsoListed { get; init; }

        /// <summary>
        /// True where a request for the list is answered with status 503.
        /// </summary>
        public bool ListFails { get; init; }

        /// <summary>
        /// How many times the list has been asked for.
        /// </summary>
        public int ListRequests => _listRequests;

        private int _listRequests;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri.AbsolutePath.ToLowerInvariant();
            string body;
            if (path.EndsWith("evidencekeys"))
            {
                Interlocked.Increment(ref _listRequests);
                if (ListFails)
                {
                    return new HttpResponseMessage(
                        HttpStatusCode.ServiceUnavailable)
                    {
                        Content = new StringContent(string.Empty),
                    };
                }
                body = "[\"query.user-agent\", \"header.user-agent\", " +
                    "\"query.id.email\"" + (AlsoListed == null
                        ? "]"
                        : ", \"" + AlsoListed + "\"]");
            }
            else if (path.EndsWith("accessibleproperties"))
            {
                body = "{\"Products\": {\"device\": {\"DataTier\": \"tier\"," +
                    "\"Properties\": [{\"Name\": \"value\",\"Type\": \"String\"," +
                    "\"Category\": \"Device\"}]}}}";
            }
            else
            {
                JsonBodies.Enqueue(await request.Content.ReadAsStringAsync(
                    cancellationToken));
                body = "{\"device\":{\"value\":\"1\"}}";
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body),
            };
        }
    }

    /// <summary>
    /// Processes the Evidence key with the value "value", beside a
    /// User-Agent, and returns the fields of the json request.
    /// </summary>
    /// <param name="key">The Evidence key.</param>
    /// <param name="accepted">
    /// More keys the other Flow Element in the Pipeline accepts.
    /// </param>
    /// <returns>The fields the request carried.</returns>
    private static System.Collections.Specialized.NameValueCollection Send(
        string key,
        params string[] accepted) =>
        SendWhereListed(null, key, accepted);

    /// <summary>
    /// Does the same where the cloud lists one more key.
    /// </summary>
    /// <param name="listed">The key, or null for none.</param>
    /// <param name="key">The Evidence key.</param>
    /// <param name="accepted">
    /// More keys the other Flow Element in the Pipeline accepts.
    /// </param>
    /// <returns>The fields the request carried.</returns>
    private static System.Collections.Specialized.NameValueCollection
        SendWhereListed(
            string listed,
            string key,
            params string[] accepted) =>
        SendAll(listed, [(key, "value")], accepted);

    /// <summary>
    /// As <see cref="SendWhereListed"/>, with more than one Evidence value,
    /// added in the order given.
    /// </summary>
    /// <param name="listed">The key, or null for none.</param>
    /// <param name="evidence">The keys and values.</param>
    /// <param name="accepted">
    /// More keys the other Flow Element in the Pipeline accepts.
    /// </param>
    /// <returns>The fields the request carried.</returns>
    private static System.Collections.Specialized.NameValueCollection SendAll(
        string listed,
        (string Key, string Value)[] evidence,
        params string[] accepted)
    {
        var loggerFactory = new LoggerFactory();
        var cloud = new Cloud { AlsoListed = listed };
        using var http = new HttpClient(cloud);
        var engine = new CloudRequestEngineBuilder(loggerFactory, http)
            .SetResourceKey("resource_key")
            .Build();
        var accepting = new AcceptingElement(
            loggerFactory, [AcceptedKey, .. accepted]);

        using (var pipeline = new PipelineBuilder(loggerFactory)
            .AddFlowElement(accepting)
            .AddFlowElement(engine)
            .Build())
        {
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("header.user-agent", "iPhone");
            foreach (var (key, value) in evidence)
            {
                data.AddEvidence(key, value);
            }
            data.Process();
        }

        Assert.AreEqual(1, cloud.JsonBodies.Count);
        cloud.JsonBodies.TryPeek(out var sent);
        return HttpUtility.ParseQueryString(sent);
    }

    /// <summary>
    /// Evidence that usage sharing never shares is not in the request.
    /// </summary>
    /// <param name="key">The Evidence key.</param>
    /// <param name="field">The field it would be sent as.</param>
    [TestMethod]
    [DataRow("query.field", "field")]
    [DataRow("Query.Field", "Field")]
    [DataRow("cookie.field", "field")]
    [DataRow("header.cookie", "cookie")]
    [DataRow("Header.Cookie", "Cookie")]
    [DataRow("request-query", "request-query")]
    [DataRow("server.request-query", "request-query")]
    [DataRow("request-path", "request-path")]
    [DataRow("server.request-path", "request-path")]
    public void CloudRequestEngine_Request_LeavesOutEvidenceNeverShared(
        string key,
        string field)
    {
        var sent = Send(key);
        Assert.IsNull(sent[field],
            $"'{key}' must not be in the request to the cloud.");
        Assert.AreEqual("iPhone", sent["user-agent"]);
    }

    /// <summary>
    /// The query keys that name a part of a request are not sent, even where
    /// a Flow Element accepts them. The value under the name is the one from
    /// the header or the request line, whichever comes first in the Evidence.
    /// </summary>
    /// <param name="key">The Evidence key that is left out.</param>
    /// <param name="real">The key of the value that is sent.</param>
    [TestMethod]
    [DataRow("query.signature", "header.signature")]
    [DataRow("query.signature-input", "header.signature-input")]
    [DataRow("query.signature-agent", "header.signature-agent")]
    [DataRow("query.host", "header.host")]
    [DataRow("Query.HOST", "header.host")]
    [DataRow("query.protocol", "header.protocol")]
    [DataRow("query.request-method", "server.request-method")]
    [DataRow("header.request-method", "server.request-method")]
    [DataRow("Header.Request-Method", "server.request-method")]
    public void CloudRequestEngine_Request_NamesTheRequestItReceived(
        string key,
        string real)
    {
        var field = real.Substring(real.IndexOf('.') + 1);
        Assert.IsNull(Send(key, key)[field], $"'{key}' alone.");
        foreach (var order in new[]
        {
            new[] { (key, "value"), (real, "real") },
            [(real, "real"), (key, "value")],
        })
        {
            Assert.AreEqual("real", SendAll(null, order, key)[field]);
        }
    }

    /// <summary>
    /// The path and the query string are sent under no key.
    /// </summary>
    /// <param name="key">The Evidence key.</param>
    [TestMethod]
    [DataRow("query.request-path")]
    [DataRow("query.request-query")]
    public void CloudRequestEngine_Request_LeavesOutTheQueryKeysOfTheAddress(
        string key)
    {
        Assert.IsNull(Send(key, key)[key.Substring(6)]);
    }

    /// <summary>
    /// A header other than Cookie and a 51D_ cookie or query value are in
    /// the request, though the cloud does not list them, and so is a
    /// query value that a Flow Element in the Pipeline accepts, which
    /// includes the keys the cloud lists.
    /// </summary>
    /// <param name="key">The Evidence key.</param>
    /// <param name="field">The field it is sent as.</param>
    [TestMethod]
    [DataRow("header.x-field", "x-field")]
    [DataRow("header.signature", "signature")]
    [DataRow("header.host", "host")]
    [DataRow("server.request-method", "request-method")]
    [DataRow("cookie.51D_field", "51D_field")]
    [DataRow("cookie.51d_field", "51d_field")]
    [DataRow("query.51D_field", "51D_field")]
    [DataRow(AcceptedKey, "accepted")]
    [DataRow("query.user-agent", "user-agent")]
    [DataRow("query.id.email", "id.email")]
    public void CloudRequestEngine_Request_KeepsEvidenceUsageSharingShares(
        string key,
        string field)
    {
        var sent = Send(key);
        Assert.AreEqual("value", sent[field],
            $"'{key}' must be in the request to the cloud.");
    }

    /// <summary>
    /// The scheme of the connection, Forwarded, X-Origin-Proto, and
    /// X-Forwarded-Proto are in the request only where the cloud lists the
    /// key, and not where another Flow Element in the Pipeline is all that
    /// accepts it, as the agent signature element does. Letter case is
    /// ignored.
    /// </summary>
    /// <param name="key">The Evidence key.</param>
    [TestMethod]
    [DataRow(Core.Constants.EVIDENCE_REQUEST_SCHEME_KEY)]
    [DataRow("header.forwarded")]
    [DataRow("header.x-origin-proto")]
    [DataRow("header.x-forwarded-proto")]
    [DataRow("Header.X-Forwarded-Proto")]
    public void CloudRequestEngine_Request_HasTheSchemeOnlyWhereListed(
        string key)
    {
        var field = key.Substring(key.IndexOf('.') + 1);
        foreach (var listed in new[] { key, key.ToUpperInvariant() })
        {
            Assert.AreEqual("value", SendWhereListed(listed, key)[field],
                $"'{key}' must be in the request to the cloud.");
        }
        foreach (var sent in new[] { Send(key), Send(key, key) })
        {
            Assert.IsNull(sent[field],
                $"'{key}' must not be in the request to the cloud.");
            Assert.AreEqual("iPhone", sent["user-agent"]);
        }
    }

    /// <summary>
    /// Where the list of keys could not be fetched, a request with the
    /// scheme of the connection, Forwarded, X-Origin-Proto, or
    /// X-Forwarded-Proto is answered. The key is left out, and the list is
    /// not asked for again.
    /// </summary>
    /// <param name="key">The Evidence key.</param>
    /// <param name="fetchedAtStart">
    /// True where the engine asks for the list when it is built, and false
    /// where it is made to ask on first use.
    /// </param>
    /// <param name="accepted">
    /// True where another Flow Element in the Pipeline accepts the key.
    /// </param>
    [TestMethod]
    [DataRow(Core.Constants.EVIDENCE_REQUEST_SCHEME_KEY, false, false)]
    [DataRow(Core.Constants.EVIDENCE_REQUEST_SCHEME_KEY, false, true)]
    [DataRow(Core.Constants.EVIDENCE_REQUEST_SCHEME_KEY, true, false)]
    [DataRow(Core.Constants.EVIDENCE_REQUEST_SCHEME_KEY, true, true)]
    [DataRow("header.forwarded", false, false)]
    [DataRow("header.forwarded", false, true)]
    [DataRow("header.forwarded", true, false)]
    [DataRow("header.forwarded", true, true)]
    [DataRow("header.x-origin-proto", false, false)]
    [DataRow("header.x-origin-proto", false, true)]
    [DataRow("header.x-origin-proto", true, false)]
    [DataRow("header.x-origin-proto", true, true)]
    [DataRow("header.x-forwarded-proto", false, false)]
    [DataRow("header.x-forwarded-proto", false, true)]
    [DataRow("header.x-forwarded-proto", true, false)]
    [DataRow("header.x-forwarded-proto", true, true)]
    public void CloudRequestEngine_Request_IsAnsweredWithoutTheList(
        string key,
        bool fetchedAtStart,
        bool accepted)
    {
        var loggerFactory = new LoggerFactory();
        var cloud = new Cloud { ListFails = true };
        using var http = new HttpClient(cloud);
        const string url = "https://cloud.example/";
        var engine = fetchedAtStart
            ? new CloudRequestEngineBuilder(loggerFactory, http)
                .SetResourceKey("resource_key")
                .Build()
            : new FlowElements.CloudRequestEngine(
                loggerFactory.CreateLogger<FlowElements.CloudRequestEngine>(),
                (pipeline, element) => new CloudRequestData(
                    loggerFactory.CreateLogger<CloudRequestData>(),
                    pipeline,
                    (IAspectEngine)element),
                http,
                url + "json",
                "resource_key",
                null,
                url + "accessibleproperties",
                url + "evidencekeys",
                0,
                null);
        var accepting = new AcceptingElement(
            loggerFactory, accepted ? [AcceptedKey, key] : [AcceptedKey]);

        using (var pipeline = new PipelineBuilder(loggerFactory)
            .AddFlowElement(accepting)
            .AddFlowElement(engine)
            .Build())
        {
            var asked = cloud.ListRequests;
            Assert.AreEqual(fetchedAtStart, asked > 0);
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("header.user-agent", "iPhone");
            data.AddEvidence(key, "value");
            data.Process();
            Assert.AreEqual(asked, cloud.ListRequests,
                "The request must not ask for the list.");
        }

        Assert.IsTrue(cloud.JsonBodies.TryPeek(out var body));
        var sent = HttpUtility.ParseQueryString(body);
        Assert.IsNull(sent[key.Substring(key.IndexOf('.') + 1)],
            $"'{key}' must not be in the request to the cloud.");
        Assert.AreEqual("iPhone", sent["user-agent"]);
    }

    /// <summary>
    /// The method and the protocol are in the request, though the cloud
    /// does not list them.
    /// </summary>
    /// <param name="key">The Evidence key.</param>
    /// <param name="field">The field it is sent as.</param>
    [TestMethod]
    [DataRow(Core.Constants.EVIDENCE_REQUEST_METHOD_KEY, "request-method")]
    [DataRow(Core.Constants.EVIDENCE_PROTOCOL, "protocol")]
    public void CloudRequestEngine_Request_HasTheMethodAndTheProtocol(
        string key,
        string field)
    {
        Assert.AreEqual("value", Send(key)[field],
            $"'{key}' must be in the request to the cloud.");
    }

    /// <summary>
    /// id.email and id.salt, as the whole key or after a separator, are
    /// not in the request when no Flow Element in the Pipeline accepts
    /// the key.
    /// </summary>
    /// <param name="key">The Evidence key.</param>
    [TestMethod]
    [DataRow("id.email")]
    [DataRow("ID.Salt")]
    [DataRow("header.id.email")]
    [DataRow("Header.ID.Salt")]
    [DataRow("query.id.salt")]
    [DataRow("server.id.email")]
    public void CloudRequestEngine_Request_LeavesOutIdEmailAndIdSaltNotAccepted(
        string key)
    {
        var sent = Send(key);
        foreach (var field in sent.AllKeys)
        {
            Assert.AreNotEqual("value", sent[field],
                $"'{key}' must not be in the request to the cloud.");
        }
        Assert.AreEqual("iPhone", sent["user-agent"]);
    }

    /// <summary>
    /// id.email and id.salt, as the whole key or after a separator, are in
    /// the request when a Flow Element in the Pipeline accepts the key, in
    /// any letter case. The cloud lists query.id.email, and the other Flow
    /// Element accepts the rest.
    /// </summary>
    /// <param name="key">The Evidence key.</param>
    /// <param name="field">The field it is sent as.</param>
    [TestMethod]
    [DataRow("Query.ID.Email", "ID.Email")]
    [DataRow("header.id.salt", "id.salt")]
    [DataRow("server.id.email", "id.email")]
    [DataRow("id.salt", "salt")]
    public void CloudRequestEngine_Request_KeepsIdEmailAndIdSaltAccepted(
        string key,
        string field)
    {
        var sent = Send(key, "header.id.salt", "server.id.email", "id.salt");
        Assert.AreEqual("value", sent[field],
            $"'{key}' must be in the request to the cloud.");
    }
}
