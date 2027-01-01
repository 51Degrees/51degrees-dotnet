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

using FiftyOne.Pipeline.AgentSignature.Keys;
using FiftyOne.Pipeline.AgentSignature.Parsing;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.AgentSignature.Verification;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The signature base is built only where it holds no more than
    /// <see cref="Constants.MAX_SIGNATURE_BASE_BYTES"/>.
    /// </summary>
    [TestClass]
    public class SignatureBaseLimitTests
    {
        private const string Params = "(\"a\");created=1";

        private const string ParamsLine = "\"@signature-params\": ";

        /// <summary>
        /// A base of exactly the limit is built, and one a byte longer is
        /// not, and is reported as too large.
        /// </summary>
        /// <param name="over">How many bytes over the limit.</param>
        /// <param name="built">Whether the base is built.</param>
        [TestMethod]
        [DataRow(0, true)]
        [DataRow(1, false)]
        public void BaseIsBuiltUpToTheLimit(int over, bool built)
        {
            Assert.IsTrue(StructuredFieldParser.TryParseItem(
                "\"a\"", out var component));
            // "a": <value>\n"@signature-params": <params>
            var fixedBytes = "\"a\": \n\"@signature-params\": ".Length +
                Params.Length;
            var value = new string(
                'v', Constants.MAX_SIGNATURE_BASE_BYTES - fixedBytes + over);

            var result = SignatureBase.TryBuild(
                new List<SfItem>() { component },
                Params,
                new ValueResolver(value),
                out var text,
                out var tooLarge);

            Assert.AreEqual(built, result);
            Assert.AreEqual(built == false, tooLarge);
            if (built)
            {
                Assert.AreEqual(
                    Constants.MAX_SIGNATURE_BASE_BYTES,
                    Encoding.UTF8.GetByteCount(text));
            }
            else
            {
                Assert.IsNull(text);
            }
        }

        /// <summary>
        /// The line of the signature's parameters counts toward the limit
        /// also where the signature covers no component, and is then the
        /// whole base, as RFC 9421 section 2.5 has it.
        /// </summary>
        /// <param name="over">How many bytes over the limit.</param>
        /// <param name="built">Whether the base is built.</param>
        [TestMethod]
        [DataRow(0, true)]
        [DataRow(1, false)]
        public void ABaseWithNoComponentIsBuiltUpToTheLimit(
            int over,
            bool built)
        {
            var parameters = LongParameters(over);

            var result = SignatureBase.TryBuild(
                new List<SfItem>(),
                parameters,
                new ValueResolver(null),
                out var text,
                out var tooLarge);

            Assert.AreEqual(built, result);
            Assert.AreEqual(built == false, tooLarge);
            Assert.AreEqual(built ? ParamsLine + parameters : null, text);
            if (built)
            {
                Assert.AreEqual(
                    Constants.MAX_SIGNATURE_BASE_BYTES,
                    Encoding.UTF8.GetByteCount(text));
            }
        }

        /// <summary>
        /// The response of a key directory may be signed with no component
        /// covered. The directory is used where the signature's base is
        /// within the limit, and not where it is over.
        /// </summary>
        /// <param name="over">How many bytes over the limit.</param>
        /// <param name="used">Whether the directory is used.</param>
        [TestMethod]
        [DataRow(0, true)]
        [DataRow(1, false)]
        public void ADirectorySignedOverNoComponentHasTheLimit(
            int over,
            bool used)
        {
            var parameters = LongParameters(over);
            var directory = new FakeResponse
            {
                Body = "{\"keys\":[" + RequestSigner.PublicPart(
                    Fixtures.Ed25519Key()) + "]}",
            };
            directory.Headers["Signature-Input"] = "sig1=" + parameters;
            directory.Headers["Signature"] =
                "sig1=:" + Convert.ToBase64String(RequestSigner.SignBytes(
                    Fixtures.Ed25519Key(),
                    Encoding.ASCII.GetBytes(ParamsLine + parameters))) + ":";
            var data = RuleRequest.Run(
                RuleRequest.Evidence(Request()), directory);
            if (used)
            {
                Assert.AreEqual(
                    Constants.STATUS_VERIFIED, data.AgentSignature.Value);
            }
            else
            {
                RuleRequest.AssertOutcome(
                    Constants.STATUS_UNVERIFIED,
                    Constants.REASON_DIRECTORY_UNAVAILABLE,
                    data);
            }
        }

        /// <summary>
        /// The reason logged for a directory whose response signature has no
        /// base says whether the base would be longer than the limit or a
        /// covered component could not be rebuilt.
        /// </summary>
        /// <param name="covered">The covered components.</param>
        /// <param name="longLine">
        /// Whether the parameters alone pass the limit.
        /// </param>
        /// <param name="longHeader">
        /// Whether the header 'x-long' passes the limit.
        /// </param>
        /// <param name="expected">The reason.</param>
        [TestMethod]
        [DataRow("", true, false,
            "the signature base of the response would be longer than the " +
            "limit")]
        [DataRow("\"x-long\"", false, true,
            "the signature base of the response would be longer than the " +
            "limit")]
        [DataRow("\"x-long\"", false, false,
            "a covered component of the response signature could not be " +
            "rebuilt")]
        [DataRow("\"x-long\"", true, false,
            "a covered component of the response signature could not be " +
            "rebuilt")]
        public void TheReasonForNoBaseIsLogged(
            string covered,
            bool longLine,
            bool longHeader,
            string expected)
        {
            var tooLong = new string('v', Constants.MAX_SIGNATURE_BASE_BYTES);
            var directory = new FakeResponse
            {
                Body = "{\"keys\":[" + RequestSigner.PublicPart(
                    Fixtures.Ed25519Key()) + "]}",
            };
            directory.Headers["Signature-Input"] =
                "sig1=(" + covered + ");tag=\"" + Constants.TAG_DIRECTORY +
                    "\"" + (longLine ? ";long=\"" + tooLong + "\"" : "");
            directory.Headers["Signature"] = "sig1=:AAAA:";
            if (longHeader)
            {
                directory.Headers["x-long"] = tooLong;
            }
            var loggers = new WarningLoggerFactory();
            using (var handler = new FakeHttpHandler())
            using (var client = new HttpClient(handler, false))
            {
                handler.Add(RuleRequest.DirectoryUrl, directory);
                Assert.IsFalse(new DirectoryFetcher(
                    client,
                    loggers.CreateLogger(string.Empty),
                    Constants.DEFAULT_MAX_RESPONSE_BYTES)
                    .FetchAsync(
                        RuleRequest.DirectoryUrl,
                        Constants.AGENT_TYPE_DIRECTORY,
                        CancellationToken.None)
                    .Result.Success);
            }
            Assert.AreEqual(
                "The key directory at '" + RuleRequest.DirectoryUrl + "' " +
                "could not be read because " + expected + ". The request " +
                "reports the Unverified status, which is not evidence " +
                "against the agent.",
                loggers.Warnings.Single());
        }

        /// <summary>
        /// A request's signature that covers no component names no agent, so
        /// it reads NoAgent.
        /// </summary>
        /// <param name="over">How many bytes over the limit.</param>
        [TestMethod]
        [DataRow(0)]
        [DataRow(1)]
        public void ARequestSignedOverNoComponentNamesNoAgent(int over)
        {
            var evidence = RuleRequest.Evidence(Request());
            var input = evidence["header.signature-input"];
            evidence["header.signature-input"] = "sig1=" + LongParameters(
                over, input.Substring(input.IndexOf(')') + 1));
            RuleRequest.AssertOutcome(
                Constants.STATUS_UNVERIFIED,
                Constants.REASON_NO_AGENT,
                RuleRequest.Run(evidence));
        }

        /// <summary>
        /// A value with a character outside ASCII cannot be rebuilt, which
        /// is found before its length is looked at.
        /// </summary>
        /// <param name="length">How many characters it has.</param>
        [TestMethod]
        [DataRow(1)]
        [DataRow(Constants.MAX_SIGNATURE_BASE_BYTES)]
        public void AValueOutsideAsciiIsNotBuilt(int length)
        {
            Assert.IsTrue(StructuredFieldParser.TryParseItem(
                "\"a\"", out var component));
            var value = new string('é', length);

            var result = SignatureBase.TryBuild(
                new List<SfItem>() { component },
                Params,
                new ValueResolver(value),
                out var text,
                out var tooLarge);

            Assert.IsFalse(result);
            Assert.IsFalse(tooLarge);
            Assert.IsNull(text);
        }

        /// <summary>
        /// The components are taken in the order the signature lists them,
        /// so the first that passes the limit or cannot be rebuilt decides
        /// the reason. The line of the parameters is counted first, so a
        /// long 'nonce' makes the first component pass the limit.
        /// </summary>
        /// <param name="query">The length of the query.</param>
        /// <param name="nonce">The length of the nonce.</param>
        /// <param name="unknownFirst">
        /// Whether a header the element does not accept is listed before
        /// the others, or after them.
        /// </param>
        /// <param name="reason">The reason expected.</param>
        [TestMethod]
        [DataRow(70000, 1, false, Constants.REASON_BASE_TOO_LARGE)]
        [DataRow(70000, 1, true, Constants.REASON_COMPONENT_UNAVAILABLE)]
        [DataRow(1, 66000, false, Constants.REASON_BASE_TOO_LARGE)]
        [DataRow(1, 66000, true, Constants.REASON_COMPONENT_UNAVAILABLE)]
        [DataRow(1, 1, false, Constants.REASON_COMPONENT_UNAVAILABLE)]
        public void TheFirstComponentThatCannotBeUsedDecides(
            int query,
            int nonce,
            bool unknownFirst,
            string reason)
        {
            var text = new string('q', query);
            var options = Request();
            options.Nonce = new string('n', nonce);
            options.CoverAuthority = unknownFirst == false;
            options.ExtraComponents.Add(new KeyValuePair<string, string>(
                unknownFirst ? "\"x-other\"" : "\"@query\"",
                unknownFirst ? "v" : "?" + text));
            options.ExtraComponents.Add(new KeyValuePair<string, string>(
                unknownFirst ? "\"@query\"" : "\"x-other\"",
                unknownFirst ? "?" + text : "v"));
            if (unknownFirst)
            {
                options.ExtraComponents.Add(new KeyValuePair<string, string>(
                    "\"@authority\"", "example.com"));
                // The signature agent component comes first, and passes a
                // limit the nonce has filled, so it is listed last here.
                options.SignatureAgent = null;
                options.ExtraComponents.Add(new KeyValuePair<string, string>(
                    "\"signature-agent\";key=\"agent1\"",
                    "\"" + RuleRequest.AgentOrigin + "\""));
            }
            var evidence = RuleRequest.Evidence(options);
            evidence["server.request-query"] = text;
            evidence["header.x-other"] = "v";
            evidence["header.signature-agent"] =
                "agent1=\"" + RuleRequest.AgentOrigin + "\"";
            RuleRequest.AssertOutcome(
                Constants.STATUS_UNVERIFIED,
                reason,
                RuleRequest.Run(evidence));
        }

        private static SigningOptions Request()
        {
            return new SigningOptions
            {
                SignatureAgent = RuleRequest.AgentOrigin,
                Created = RuleRequest.Now,
                Expires = RuleRequest.Now.AddMinutes(5),
            };
        }

        /// <summary>
        /// The parameters of a signature that covers no component, as long
        /// as makes its base the limit and so many bytes over.
        /// </summary>
        private static string LongParameters(
            int over,
            string others = ";created=1;keyid=\"" +
                Fixtures.Ed25519Thumbprint + "\";alg=\"ed25519\";tag=\"" +
                Constants.TAG_DIRECTORY + "\"")
        {
            var start = "()" + others + ";long=\"";
            return start + new string(
                'v',
                Constants.MAX_SIGNATURE_BASE_BYTES + over -
                    ParamsLine.Length - start.Length - 1) + "\"";
        }

        private sealed class ValueResolver : IComponentResolver
        {
            private readonly string _value;

            public ValueResolver(string value)
            {
                _value = value;
            }

            public bool TryResolve(
                string name,
                SfItem component,
                out string value)
            {
                value = _value;
                return true;
            }
        }
    }
}
