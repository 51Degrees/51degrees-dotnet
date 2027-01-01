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

using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The evidence holds the query without its '?', so an empty one does
    /// not say whether the target ended in a bare '?'. A signature over
    /// '&#64;target-uri' that matches only with the '?' is Unverified.
    /// </summary>
    [TestClass]
    public class EmptyQueryTests
    {
        private const string Address = "https://example.com";

        private const string Verified = "Verified, Verified";

        private const string Unavailable = "Unverified, ComponentUnavailable";

        private const string Mismatch = "Invalid, SignatureMismatch";

        /// <summary>
        /// One signature over each part of the address.
        /// </summary>
        /// <param name="component">What the signature covers.</param>
        /// <param name="signed">The value that was signed.</param>
        /// <param name="query">The query in the evidence.</param>
        /// <param name="expected">The status and reason.</param>
        [TestMethod]
        [DataRow("@target-uri", Address + "/search", "", Verified)]
        [DataRow("@target-uri", Address + "/search?", "", Unavailable)]
        [DataRow("@target-uri", Address + "/other", "", Mismatch)]
        [DataRow("@target-uri", Address + "/other?", "", Mismatch)]
        [DataRow("@target-uri", Address + "/search??", "", Mismatch)]
        [DataRow("@target-uri", Address + "/search??", "?", Verified)]
        [DataRow("@target-uri", Address + "/search?", "?", Mismatch)]
        [DataRow("@target-uri", Address + "/search?a=1", "a=1", Verified)]
        [DataRow("@target-uri", Address + "/search", "a=1", Mismatch)]
        [DataRow("@target-uri", Address + "/search?", "a=1", Mismatch)]
        [DataRow("@target-uri", Address + "/search?a=1?", "a=1", Mismatch)]
        [DataRow("@query", "?", "", Verified)]
        [DataRow("@query", "??", "", Mismatch)]
        [DataRow("@path", "/search?", "", Mismatch)]
        public void TheQuestionMarkIsTriedOnlyForAnEmptyQuery(
            string component,
            string signed,
            string query,
            string expected)
        {
            Check(
                Evidence(query, "/search", Sign("a", component, signed)),
                expected);
        }

        /// <summary>
        /// Where '&#64;query' is covered too, it is '?' in both, as RFC 9421
        /// section 2.2.7 has it.
        /// </summary>
        [TestMethod]
        public void TheQueryComponentIsTheSameInBoth()
        {
            var options = Options("a", "@target-uri", Address + "/search?");
            options.ExtraComponents.Add(
                new KeyValuePair<string, string>("\"@query\"", "?"));
            Check(
                Evidence("", "/search", RequestSigner.Sign(options)),
                Unavailable);
        }

        /// <summary>
        /// The first signature that verifies answers the request, and where
        /// none does the first one's outcome is reported, so the outcome of
        /// one that matches only with the '?' has the same place as any
        /// other. The key directory is fetched once for them all.
        /// </summary>
        /// <param name="paths">What each signature was made for.</param>
        /// <param name="expected">The status and reason.</param>
        [TestMethod]
        [DataRow("/search?|/search", Verified)]
        [DataRow("/search|/search?", Verified)]
        [DataRow("/search?|/other", Unavailable)]
        [DataRow("/other|/search?", Mismatch)]
        [DataRow("/other|/search?|/search", Verified)]
        [DataRow("/other|/other|/other|/search", Mismatch)]
        public void SeveralSignaturesKeepTheirOrder(
            string paths,
            string expected)
        {
            Check(
                Evidence("", "/search", paths.Split('|')
                    .Select((path, i) => Sign(
                        "s" + i, "@target-uri", Address + path))
                    .ToArray()),
                expected);
        }

        /// <summary>
        /// A base that holds more than the limit only because of the '?' is
        /// not built. Whether the signature matches with the '?' is then not
        /// known, so it is Unverified. Where the query is not empty there is
        /// no '?' to try, and the first check decides at any length.
        /// </summary>
        /// <param name="query">The query in the evidence.</param>
        /// <param name="ending">What the target that was signed ends in.</param>
        /// <param name="over">
        /// How many bytes the base that was signed is over the limit.
        /// </param>
        /// <param name="expected">The status and reason.</param>
        [TestMethod]
        [DataRow("", "?", 0, Unavailable)]
        [DataRow("", "?", 1, Unavailable)]
        [DataRow("", "!", 0, Mismatch)]
        [DataRow("", "!", 1, Unavailable)]
        [DataRow("a=1", "?a=2", 0, Mismatch)]
        public void ABaseOverTheLimitWithTheQuestionMarkIsNotBuilt(
            string query,
            string ending,
            int over,
            string expected)
        {
            var rest = Sign("a", "@target-uri", Address + "/" + ending)
                .SignatureBase.Length;
            var path = "/" + new string(
                'p', Constants.MAX_SIGNATURE_BASE_BYTES - rest + over);
            var signed = Sign("a", "@target-uri", Address + path + ending);
            Assert.AreEqual(
                Constants.MAX_SIGNATURE_BASE_BYTES + over,
                signed.SignatureBase.Length);
            Check(Evidence(query, path, signed), expected);
        }

        private static void Check(
            IDictionary<string, string> evidence,
            string expected)
        {
            using (var harness = ElementHarness.CreateWithTestKey(
                // The fetch crosses threads, so a slow machine is given time.
                builder => builder.SetWaitBudget(TimeSpan.FromSeconds(30))))
            {
                var result = harness.Process(evidence);
                Assert.AreEqual(
                    expected,
                    result.AgentSignature.Value + ", " +
                        result.AgentSignatureReason.Value);
                Assert.AreEqual(
                    1, harness.Handler.CallCount, "Directories fetched.");
            }
        }

        private static SigningOptions Options(
            string label,
            string component,
            string value)
        {
            var options = new SigningOptions { Label = label };
            options.ExtraComponents.Add(new KeyValuePair<string, string>(
                "\"" + component + "\"", value));
            return options;
        }

        private static SignedRequest Sign(
            string label,
            string component,
            string value) =>
            RequestSigner.Sign(Options(label, component, value));

        private static Dictionary<string, string> Evidence(
            string query,
            string path,
            params SignedRequest[] signed) =>
            new Dictionary<string, string>
            {
                { "header.host", "example.com" },
                { "header.protocol", "https" },
                { "server.request-method", "GET" },
                { "server.request-path", path },
                { "server.request-query", query },
                { "header.signature",
                    string.Join(", ", signed.Select(s => s.Signature)) },
                { "header.signature-input",
                    string.Join(", ", signed.Select(s => s.SignatureInput)) },
                { "header.signature-agent", signed[0].SignatureAgent },
            };
    }
}
