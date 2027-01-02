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

using FiftyOne.Did.Client;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace FiftyOne.Did.Tests
{
    /// <summary>
    /// The Human Confidence class library redeems a sealed result with one
    /// POST to hc/redeem, reports each Redemption outcome, reports a 503 as
    /// Unconfirmed, treats a redirect as a failure, and holds no License
    /// Key, sealed result or transaction in an error. The cloud is a
    /// stand-in, so nothing here touches the network.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#required-tests">Specification</see>
    /// </summary>
    [TestClass]
    public class HumanConfidenceClientTests
    {
        private const string License = "LICENSEkeyZXCV98765";
        private const string Sealed = "SEALEDresultQWERTY123456";
        private const string Transaction = "TRANSACTIONabcdef7890";
        private const string Api = "https://cloud.example.test/api/v4/";

        private FakeHttpHandler _handler = null!;
        private string? _previous;

        [TestInitialize]
        public void TestInitialize()
        {
            _handler = new FakeHttpHandler();
            _previous = Environment.GetEnvironmentVariable(
                DidClient.CloudEndpointEnvironmentVariable);
            Environment.SetEnvironmentVariable(
                DidClient.CloudEndpointEnvironmentVariable, null);
        }

        [TestCleanup]
        public void TestCleanup()
        {
            Environment.SetEnvironmentVariable(
                DidClient.CloudEndpointEnvironmentVariable, _previous);
        }

        private HumanConfidenceClient NewClient(string? endpoint = Api) =>
            new HumanConfidenceClient(License, endpoint, _handler.Client);

        private static string Answer(
            string status,
            string value = "Medium",
            string? source = null) =>
            "{\"status\":\"" + status + "\"," +
            "\"humanConfidence\":\"" + value + "\"," +
            (source is null
                ? ""
                : "\"humanConfidenceSource\":\"" + source + "\",") +
            "\"verifiedAt\":\"2026-11-29T21:00:00Z\"," +
            "\"secondsSinceVerified\":3}";

        private static Dictionary<string, string> Fields(string? body) =>
            (body ?? string.Empty).Split('&')
                .Where(p => p.Length > 0)
                .Select(p => p.Split('=', 2))
                .ToDictionary(
                    p => WebUtility.UrlDecode(p[0]),
                    p => WebUtility.UrlDecode(p[1]));

        /// <summary>
        /// A sealed result that redeems makes one POST to hc/redeem, with
        /// every input in the form body and none in the URL, and gives the
        /// Value and the source the answer holds.
        /// </summary>
        [TestMethod]
        [DataRow("High", "Active")]
        [DataRow("Low", "Passive")]
        [DataRow("Medium", "Passive")]
        public async Task Success_OnePostToHcRedeem_GivesTheValueAndSource(
            string value,
            string source)
        {
            _handler.Enqueue(HttpStatusCode.OK, Answer("success", value, source));
            using var client = NewClient();

            var result = await client.RedeemSealedResultAsync(Sealed, Transaction);

            Assert.AreEqual(RedemptionOutcome.Success, result.Redemption);
            Assert.AreEqual(value, result.HumanConfidence);
            Assert.AreEqual(source, result.HumanConfidenceSource);
            Assert.AreEqual("success", result.StatusValue);
            Assert.AreEqual(3, result.SecondsSinceVerified);
            Assert.AreEqual(
                new DateTime(2026, 11, 29, 21, 0, 0, DateTimeKind.Utc),
                result.VerifiedAt);
            var request = _handler.Requests.Single();
            Assert.AreEqual(HttpMethod.Post, request.Method);
            Assert.AreEqual(Api + "hc/redeem", request.Uri.ToString());
            Assert.AreEqual(string.Empty, request.Uri.Query);
            var fields = Fields(request.Body);
            CollectionAssert.AreEquivalent(
                new[] { "sealedResult", "transaction", "license" },
                fields.Keys.ToList());
            Assert.AreEqual(Sealed, fields["sealedResult"]);
            Assert.AreEqual(Transaction, fields["transaction"]);
            Assert.AreEqual(License, fields["license"]);
            Assert.AreEqual(DidClient.UserAgent, request.UserAgent,
                "The request goes through the 51Did client's transport.");
        }

        /// <summary>
        /// A transaction that was not given is sent empty, and none is made
        /// up.
        /// </summary>
        [TestMethod]
        public async Task NoTransaction_SentEmpty()
        {
            _handler.Enqueue(HttpStatusCode.OK, Answer("success", "High", "Active"));
            using var client = NewClient();

            await client.RedeemSealedResultAsync(Sealed);

            Assert.AreEqual(string.Empty,
                Fields(_handler.Requests.Single().Body)["transaction"]);
        }

        /// <summary>
        /// Each Redemption outcome other than Success gives HumanConfidence
        /// Medium and no source, whatever the answer holds, and a status
        /// word the client does not know is Unreadable.
        /// </summary>
        [TestMethod]
        [DataRow("expired", RedemptionOutcome.Expired)]
        [DataRow("replayed", RedemptionOutcome.Replayed)]
        [DataRow("unreadable", RedemptionOutcome.Unreadable)]
        [DataRow("unconfirmed", RedemptionOutcome.Unconfirmed)]
        [DataRow("EXPIRED", RedemptionOutcome.Expired)]
        [DataRow("something new", RedemptionOutcome.Unreadable)]
        public async Task EachOutcome_NotSuccess_MediumAndNoSource(
            string status,
            RedemptionOutcome outcome)
        {
            _handler.Enqueue(HttpStatusCode.OK, Answer(status, "High", "Active"));
            using var client = NewClient();

            var result = await client.RedeemSealedResultAsync(Sealed, Transaction);

            Assert.AreEqual(outcome, result.Redemption);
            Assert.AreEqual("Medium", result.HumanConfidence);
            Assert.IsNull(result.HumanConfidenceSource);
            Assert.AreEqual(status, result.StatusValue);
            Assert.HasCount(1, _handler.Requests);
        }

        /// <summary>
        /// A 503 is Unconfirmed whatever its body holds.
        /// </summary>
        [TestMethod]
        [DataRow("")]
        [DataRow("not json")]
        public async Task Status503_Unconfirmed(string extra)
        {
            _handler.Enqueue(HttpStatusCode.ServiceUnavailable,
                extra.Length == 0 ? Answer("success", "High", "Active") : extra);
            using var client = NewClient();

            var result = await client.RedeemSealedResultAsync(Sealed, Transaction);

            Assert.AreEqual(RedemptionOutcome.Unconfirmed, result.Redemption);
            Assert.AreEqual("Medium", result.HumanConfidence);
            Assert.IsNull(result.HumanConfidenceSource);
            Assert.AreEqual(503, result.StatusCode);
        }

        /// <summary>
        /// A 200 whose body is not a JSON object, or holds no status, is
        /// Unreadable, as is a success that does not hold a Value and a
        /// source the client knows.
        /// </summary>
        [TestMethod]
        [DataRow("not json")]
        [DataRow("[\"success\"]")]
        [DataRow("{\"humanConfidence\":\"High\",\"humanConfidenceSource\":\"Active\"}")]
        [DataRow("{\"status\":\"success\",\"humanConfidence\":\"Very High\"," +
            "\"humanConfidenceSource\":\"Active\"}")]
        [DataRow("{\"status\":\"success\",\"humanConfidence\":\"High\"}")]
        [DataRow("{\"status\":\"success\",\"humanConfidence\":\"High\"," +
            "\"humanConfidenceSource\":\"active\"}")]
        public async Task Unreadable_Answers(string body)
        {
            _handler.Enqueue(HttpStatusCode.OK, body);
            using var client = NewClient();

            var result = await client.RedeemSealedResultAsync(Sealed, Transaction);

            Assert.AreEqual(RedemptionOutcome.Unreadable, result.Redemption);
            Assert.AreEqual("Medium", result.HumanConfidence);
            Assert.IsNull(result.HumanConfidenceSource);
        }

        /// <summary>
        /// Any other status, and a request that does not complete, raise an
        /// error and report no outcome, after one request. No error holds
        /// the License Key, the sealed result or the transaction, though
        /// the cloud repeats them, whole or URL encoded.
        /// </summary>
        [TestMethod]
        [DataRow(HttpStatusCode.BadRequest)]
        [DataRow(HttpStatusCode.Unauthorized)]
        [DataRow(HttpStatusCode.InternalServerError)]
        public async Task OtherStatus_RaisesAnErrorThatHoldsNoSecret(
            HttpStatusCode status)
        {
            var echo = $"{License} {Sealed} {Transaction} " +
                Uri.EscapeDataString(Sealed + "=" + Transaction);
            _handler.Enqueue(status, "{\"errors\":[\"Refused " + echo + "\"]}");
            using var client = NewClient();

            var error = await Assert.ThrowsAsync<Exception>(
                () => client.RedeemSealedResultAsync(Sealed, Transaction));

            Assert.IsTrue(error is ArgumentException || error is HttpRequestException);
            StringAssert.Contains(error.Message, "Refused");
            AssertHoldsNoSecret(error.ToString());
            Assert.HasCount(1, _handler.Requests);
        }

        /// <summary>
        /// The License Key is hidden whole beside a sealed result, which is
        /// hidden where it is clear of the key.
        /// </summary>
        [TestMethod]
        [DataRow("5 for this account, sorry", "Sorry, but this call was refused. The key is [hidden] for this account, sorry")]
        [DataRow("Sorry, but this call was refused. The key is L", "Sorry, but this call was refused. The key is [hidden] for this account, sorry")]
        [DataRow(" for this account, sorry", "Sorry, but this call was refused. The key is [hidden]")]
        [DataRow("Sorry, but this call was refused. The key is ", "[hidden] for this account, sorry")]
        public async Task SealedResultBesideLicenseKey_KeyHiddenWhole(
            string sealedResult, string expected)
        {
            _handler.Enqueue(HttpStatusCode.InternalServerError,
                "Sorry, but this call was refused. The key is " + License + " for this account, sorry");
            using var client = NewClient();

            var error = await Assert.ThrowsAsync<Exception>(
                () => client.RedeemSealedResultAsync(sealedResult, Transaction));

            ClientLicenseKeyTests.AssertKeyHidden(License, error.Message);
            StringAssert.EndsWith(error.Message, ": " + expected);
        }

        /// <summary>
        /// A sealed result that overlaps itself, or that starts again after
        /// a part match, is hidden whole.
        /// </summary>
        [TestMethod]
        [DataRow("abcabc", "is abcabcabc.", "is [hidden].")]
        [DataRow("aab", "is aaab.", "is a[hidden].")]
        public async Task SealedResultRepeats_Hidden(
            string sealedResult, string body, string expected)
        {
            _handler.Enqueue(HttpStatusCode.InternalServerError, body);
            using var client = NewClient();

            var error = await Assert.ThrowsAsync<Exception>(
                () => client.RedeemSealedResultAsync(sealedResult, Transaction));

            StringAssert.EndsWith(error.Message, ": " + expected);
        }

        /// <summary>
        /// A sealed result of repeated characters is hidden with the key.
        /// </summary>
        [TestMethod]
        [DataRow("+", 1000, "")]
        [DataRow("a", 250, "b")]
        public async Task SealedResultOfRepeatedCharacters_Hidden(
            string part, int count, string middle)
        {
            var half = string.Concat(Enumerable.Repeat(part, count));
            var sealedResult =
                middle.Length > 0 ? half + middle + half : half;
            _handler.Enqueue(HttpStatusCode.InternalServerError,
                $"Refused {License} and {sealedResult} "
                + new string('a', 2000));
            using var client = NewClient();

            var error = await Assert.ThrowsAsync<Exception>(
                () => client.RedeemSealedResultAsync(sealedResult, Transaction));

            StringAssert.Contains(
                error.Message, "Refused [hidden] and [hidden] a");
        }

        /// <summary>
        /// Each License Key of several set as one string is hidden in an
        /// error.
        /// </summary>
        [TestMethod]
        [DataRow("KEYONE111,SECRETTWO22222")]
        [DataRow("KEYONE111|SECRETTWO22222")]
        [DataRow("KEYONE111;SECRETTWO22222")]
        public async Task OneLicenseKeyOfSeveral_IsInNoError(string keys)
        {
            _handler.Enqueue(
                HttpStatusCode.InternalServerError, "Refused secrettwo22222.");
            using var client = new HumanConfidenceClient(
                keys, Api, _handler.Client);

            var error = await Assert.ThrowsAsync<Exception>(
                () => client.RedeemSealedResultAsync(Sealed, Transaction));

            StringAssert.Contains(error.Message, "Refused [hidden].");
        }

        /// <summary>
        /// The License Key is hidden in an error in any letter case.
        /// </summary>
        [TestMethod]
        [DataRow(HttpStatusCode.BadRequest)]
        [DataRow(HttpStatusCode.InternalServerError)]
        public async Task LicenseKeyInLowerCase_IsInNoError(HttpStatusCode status)
        {
            _handler.Enqueue(status,
                "{\"errors\":[\"Refused " + License.ToLowerInvariant() + "\"]}");
            using var client = NewClient();

            var error = await Assert.ThrowsAsync<Exception>(
                () => client.RedeemSealedResultAsync(Sealed, Transaction));

            StringAssert.Contains(error.Message, "Refused [hidden]");
        }

        /// <summary>
        /// A 404 says the host does not offer hc/redeem.
        /// </summary>
        [TestMethod]
        public async Task NotFound_NotSupported()
        {
            _handler.Enqueue(HttpStatusCode.NotFound, "{}");
            using var client = NewClient();

            var error = await Assert.ThrowsExactlyAsync<NotSupportedException>(
                () => client.RedeemSealedResultAsync(Sealed, Transaction));

            StringAssert.Contains(error.Message, "hc/redeem");
        }

        /// <summary>
        /// A request that does not complete raises an error and is not
        /// repeated.
        /// </summary>
        [TestMethod]
        public async Task TransportFailure_RaisesAnError_NoRetry()
        {
            _handler.EnqueueFailure(new HttpRequestException("Connection refused"));
            using var client = NewClient();

            await Assert.ThrowsExactlyAsync<HttpRequestException>(
                () => client.RedeemSealedResultAsync(Sealed, Transaction));

            Assert.HasCount(1, _handler.Requests);
        }

        /// <summary>
        /// A redirect answer through a transport that does not follow it is
        /// a failure that names the endpoint and the status, holds no
        /// secret, and is not followed.
        /// </summary>
        [TestMethod]
        [DataRow(HttpStatusCode.Found)]
        [DataRow(HttpStatusCode.TemporaryRedirect)]
        public async Task Redirect_GivenTransport_IsAFailure(HttpStatusCode status)
        {
            _handler.Enqueue(status, "{\"to\":\"" + Sealed + "\"}");
            using var client = NewClient();

            var error = await Assert.ThrowsExactlyAsync<HttpRequestException>(
                () => client.RedeemSealedResultAsync(Sealed, Transaction));

            StringAssert.Contains(error.Message, "hc/redeem");
            StringAssert.Contains(error.Message, ((int)status).ToString());
            Assert.AreEqual(status, error.StatusCode);
            AssertHoldsNoSecret(error.ToString());
            Assert.HasCount(1, _handler.Requests);
        }

        /// <summary>
        /// The client's own transport does not follow a redirect. A
        /// stand-in answers 302 or 307 with a Location on a second
        /// stand-in's port, and nothing reaches the second port.
        /// </summary>
        [TestMethod]
        [DataRow(302)]
        [DataRow(307)]
        public async Task Redirect_OwnTransport_NothingReachesTheLocation(int status)
        {
            using var target = new LoopbackServer(
                200, "", Answer("success", "High", "Active"));
            using var redirecting = new LoopbackServer(
                status, $"Location: {target.Endpoint}hc/redeem\r\n");
            using var client = new HumanConfidenceClient(
                License, redirecting.Endpoint);

            var error = await Assert.ThrowsExactlyAsync<HttpRequestException>(
                () => client.RedeemSealedResultAsync(Sealed, Transaction));

            Assert.AreEqual(1, redirecting.Requests);
            Assert.AreEqual(0, target.Requests,
                "The redirect is not followed.");
            StringAssert.Contains(error.Message, "hc/redeem");
            StringAssert.Contains(error.Message, status.ToString());
            AssertHoldsNoSecret(error.ToString());
        }

        /// <summary>
        /// The endpoint is taken from the environment variable where none
        /// is given, and from the default where neither is.
        /// </summary>
        [TestMethod]
        public void Endpoint_FromTheEnvironmentOrTheDefault()
        {
            using (var client = new HumanConfidenceClient(License, null, _handler.Client))
            {
                Assert.AreEqual(DidClient.DefaultEndpoint, client.Endpoint);
            }
            Environment.SetEnvironmentVariable(
                DidClient.CloudEndpointEnvironmentVariable,
                "https://new.example/api/v4");
            using (var client = new HumanConfidenceClient(License, null, _handler.Client))
            {
                Assert.AreEqual("https://new.example/api/v4/", client.Endpoint);
            }
        }

        /// <summary>
        /// A License Key and a sealed result are required, and nothing is
        /// sent without them.
        /// </summary>
        [TestMethod]
        public async Task Inputs_Required()
        {
            Assert.ThrowsExactly<ArgumentException>(
                () => new HumanConfidenceClient(" ", Api, _handler.Client));
            using var client = NewClient();
            await Assert.ThrowsExactlyAsync<ArgumentException>(
                () => client.RedeemSealedResultAsync(" ", Transaction));
            Assert.IsEmpty(_handler.Requests);
        }

        // Longer values, one with characters that are escaped in a URL and
        // in JSON, for the test that no part of any of them is left.
        private const string LongLicense = "LkQ7zX2wP9vR4jT6mN8bY3cH5gF1dS0aEu";
        private const string LongSealed = "Sv+Kq3/Wz8Jx1=Rn5Hb7Mc0Tf4Gy6Pd2Lk9Ue+Qa/";
        private const string LongTransaction = "Tx8Gm3Vb6Nq1Zr4Wk7Yp2Hs5Jc0Fd9Xe";

        /// <summary>
        /// The class library shares the 51Did client's error handling, so
        /// a redeem answered 400, 401, 404 and 500 by a cloud that repeats
        /// the License Key, the sealed result and the transaction, as they
        /// are, URL encoded with either case of escape, and JSON escaped,
        /// in its errors list and its body, gives an error with no 4
        /// characters in a row of any of them.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#what-a-package-never-exposes">Specification</see>
        /// </summary>
        [TestMethod]
        [DataRow(400)]
        [DataRow(401)]
        [DataRow(404)]
        [DataRow(500)]
        public async Task Errors_HoldNoPartOfTheKeySealedResultOrTransaction(
            int status)
        {
            var values = new[] { LongLicense, LongSealed, LongTransaction };
            var errors = new List<string>();
            foreach (var value in values)
            {
                var encoded = Uri.EscapeDataString(value);
                foreach (var form in new[]
                {
                    value,
                    encoded,
                    System.Text.RegularExpressions.Regex.Replace(encoded, "%[0-9A-F]{2}", m => m.Value.ToLowerInvariant()),
                    value.Replace("+", "\\u002B"),
                })
                {
                    errors.Add("\"Not valid: " + form + ".\"");
                }
            }
            var body = "{\"errors\":[" + string.Join(",", errors) + "],"
                + "\"license\":\"" + LongLicense + "\","
                + "\"sealedResult\":\"" + LongSealed + "\","
                + "\"transaction\":\"" + LongTransaction + "\"}";
            _handler.Enqueue((HttpStatusCode)status, body);
            using var client = new HumanConfidenceClient(
                LongLicense, Api, _handler.Client);

            var error = await Assert.ThrowsAsync<Exception>(
                () => client.RedeemSealedResultAsync(LongSealed, LongTransaction));

            for (var e = error; e is not null; e = e.InnerException)
            {
                foreach (var text in new[] { e.ToString(), e.Message })
                {
                    foreach (var value in values)
                    {
                        for (var i = 0; i + 4 <= value.Length; i++)
                        {
                            Assert.DoesNotContain(
                                value.Substring(i, 4), text,
                                $"HTTP {status}: {text}");
                        }
                    }
                }
            }
        }

        /// <summary>
        /// A null reason in the body has every value of the call left out.
        /// Everything else in the body stays as it came.
        /// </summary>
        [TestMethod]
        [DataRow(HttpStatusCode.OK)]
        [DataRow(HttpStatusCode.ServiceUnavailable)]
        public async Task ValuesOfTheCall_NotInTheNullReason(HttpStatusCode status)
        {
            const string answer = "{\"status\":\"expired\",\"other\":\"" + Sealed
                + "\",\"humanConfidenceNullReason\":\"No REASON.\"}";
            _handler.Enqueue(status, answer.Replace(
                "REASON", Sealed + ", " + Transaction + ", " + License));
            using var client = NewClient();

            var redeemed = await client.RedeemSealedResultAsync(
                Sealed, Transaction);

            Assert.AreEqual(
                answer.Replace("REASON", "[hidden], [hidden], [hidden]"),
                redeemed.Raw);
        }

        private static void AssertHoldsNoSecret(string text)
        {
            foreach (var secret in new[] { License, Sealed, Transaction })
            {
                Assert.DoesNotContain(secret, text,
                    $"A secret appears in:{Environment.NewLine}{text}");
            }
        }
    }
}
