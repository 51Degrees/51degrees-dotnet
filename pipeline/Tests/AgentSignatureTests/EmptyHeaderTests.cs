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
using FiftyOne.Pipeline.AgentSignature.FlowElement;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// A Signature, Signature-Input, or Signature-Agent value with nothing
    /// in it but spaces and tabs is read as if it had not been sent, because
    /// RFC 9651 section 3.2 gives an empty Dictionary no field at all.
    /// </summary>
    [TestClass]
    public class EmptyHeaderTests
    {
        private const string Good = "good";
        private const string Absent = "Absent, NoSignature";
        private const string Malformed = "Invalid, Malformed";
        private const string Verified = "Verified, Verified";
        private const string PassedOn = "Unverified, ForwardedNotTrusted";

        /// <summary>
        /// Each pair of values the two signature headers can have, under
        /// each prefix a signature is read from. Only spaces and tabs are
        /// taken off, so any other character is a value.
        /// </summary>
        /// <param name="signature">
        /// The Signature, where 'good' is the signed one, and null is none.
        /// </param>
        /// <param name="input">The Signature-Input, given the same way.</param>
        /// <param name="expected">The status and reason.</param>
        [TestMethod]
        [DataRow("", "", Absent)]
        [DataRow("", null, Absent)]
        [DataRow(null, "", Absent)]
        [DataRow(" ", "\t", Absent)]
        [DataRow(" \t ", null, Absent)]
        [DataRow(null, "\t \t", Absent)]
        [DataRow("", Good, Malformed)]
        [DataRow(Good, "", Malformed)]
        [DataRow(" \t", Good, Malformed)]
        [DataRow(Good, " \t", Malformed)]
        [DataRow(null, Good, Malformed)]
        [DataRow(Good, null, Malformed)]
        [DataRow(",", ",", Malformed)]
        [DataRow(", ", ", ", Malformed)]
        [DataRow(", ", null, Malformed)]
        [DataRow(", ", "", Malformed)]
        [DataRow("", ", ", Malformed)]
        [DataRow(", ", Good, Malformed)]
        [DataRow(Good, ", ", Malformed)]
        [DataRow("\u00A0", null, Malformed)]
        [DataRow("\n", null, Malformed)]
        [DataRow(null, "\u3000", Malformed)]
        [DataRow(Good, Good, Verified)]
        public void AnEmptySignatureHeaderIsNotSent(
            string signature,
            string input,
            string expected)
        {
            foreach (var prefix in new[] { "header.", "query." })
            {
                var evidence = Request(prefix);
                Set(evidence, prefix + "signature", signature);
                Set(evidence, prefix + "signature-input", input);
                AssertRun(expected, evidence, prefix == "query.");
            }
        }

        /// <summary>
        /// Every property of a request whose signature headers are empty
        /// has the value, or the message, of a request with none.
        /// </summary>
        [TestMethod]
        public void EveryPropertyIsThatOfARequestWithNoSignature()
        {
            var evidence = Request("header.");
            evidence["header.signature"] = string.Empty;
            evidence["header.signature-input"] = " ";
            var empty = Properties(evidence);
            evidence.Remove("header.signature");
            evidence.Remove("header.signature-input");
            Assert.AreEqual(Properties(evidence), empty);
        }

        /// <summary>
        /// Where forwarded evidence is trusted, an empty value under the
        /// query prefix is read as not sent, so the request's header is used,
        /// and one that is not empty is used in its place.
        /// </summary>
        /// <param name="signature">The query prefix's Signature.</param>
        /// <param name="input">Its Signature-Input.</param>
        /// <param name="expected">The status and reason.</param>
        [TestMethod]
        [DataRow("", "", Verified)]
        [DataRow(" \t", null, Verified)]
        [DataRow(null, "", Verified)]
        [DataRow(", ", null, Malformed)]
        [DataRow("", ", ", Malformed)]
        public void AnEmptyForwardedValueIsReadAsNotSent(
            string signature,
            string input,
            string expected)
        {
            var evidence = Request("header.");
            Set(evidence, "query.signature", signature);
            Set(evidence, "query.signature-input", input);
            AssertRun(expected, evidence, true);
        }

        /// <summary>
        /// Where forwarded evidence isn't trusted, a signature under the
        /// query prefix is only searched for the tag. The rows are those of
        /// the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/agent-signature-element.md#a-signature-that-was-passed-on">Specification</see>.
        /// Nothing is fetched, and no other property has a value.
        /// </summary>
        /// <param name="header">
        /// Both signature headers, or null for none.
        /// </param>
        /// <param name="signature">The query prefix's Signature.</param>
        /// <param name="input">Its Signature-Input.</param>
        /// <param name="expected">The status and reason.</param>
        [TestMethod]
        [DataRow(null, Good, null, Absent)]
        [DataRow(null, null, Good, Absent)]
        [DataRow(null, Good, "sig=();tag=\"other\"", Absent)]
        [DataRow(null, "", Good, Absent)]
        [DataRow(null, " \t", Good, Absent)]
        [DataRow(null, Good, "  ", Absent)]
        [DataRow(null, Good, Good, PassedOn)]
        [DataRow("", Good, Good, PassedOn)]
        [DataRow(" ", Good, Good, PassedOn)]
        [DataRow(null, "x", "not readable web-bot-auth", PassedOn)]
        [DataRow(null, Good, "sig=();tag=\"Web-Bot-Auth\"", Absent)]
        [DataRow(null, Good, "a=(), b=();tag=\"web-bot-auth\"", PassedOn)]
        [DataRow(Good, Good, Good, Verified)]
        [DataRow(",", Good, Good, Malformed)]
        public void ASignatureThatWasPassedOnIsNotChecked(
            string header,
            string signature,
            string input,
            string expected)
        {
            foreach (var upper in new[] { false, true })
            {
                var evidence = Request("query.");
                Set(evidence, "query.signature", signature);
                Set(evidence, "query.signature-input", input);
                if (upper)
                {
                    evidence = evidence.ToDictionary(
                        e => e.Key.ToUpperInvariant(), e => e.Value);
                }
                if (header != null)
                {
                    foreach (var entry in Request("header."))
                    {
                        evidence[entry.Key] = entry.Value;
                    }
                    Set(evidence, "header.signature", header);
                    Set(evidence, "header.signature-input", header);
                }
                AssertRun(expected, evidence, false);
                if (expected == PassedOn)
                {
                    Assert.AreEqual(
                        PassedOn + Properties(new Dictionary<string, string>())
                            .Substring(Absent.Length)
                            .Replace(
                                "No signature headers were present in the " +
                                "request",
                                "The signature was not in the request " +
                                "headers, so this element did not check it."),
                        Properties(evidence));
                }
            }
        }

        /// <summary>
        /// One signature header on its own is still wrong, whatever the
        /// query prefix holds.
        /// </summary>
        [TestMethod]
        [DataRow("header.signature")]
        [DataRow("header.signature-input")]
        public void OneHeaderBesideASignatureThatWasPassedOnIsMalformed(
            string key)
        {
            var evidence = Request("query.");
            evidence[key] = Request("header.")[key];
            AssertRun(Malformed, evidence, false);
        }

        /// <summary>
        /// An empty Signature-Agent is the same as none, both as the header
        /// that says where the keys are and as a component a signature
        /// covers.
        /// </summary>
        /// <param name="value">The Signature-Agent.</param>
        /// <param name="covered">Whether the signature covers it.</param>
        [TestMethod]
        [DataRow("", false)]
        [DataRow(" \t", false)]
        [DataRow("", true)]
        [DataRow(" \t", true)]
        public void AnEmptySignatureAgentIsNotSent(string value, bool covered)
        {
            foreach (var prefix in new[] { "header.", "query." })
            {
                var options = new SigningOptions();
                if (covered)
                {
                    options.ExtraComponents.Add(
                        new KeyValuePair<string, string>(
                            "\"signature-agent\"", string.Empty));
                }
                var evidence = Request(prefix, options);
                evidence.Remove(prefix + "signature-agent");
                var none = Run(evidence, prefix == "query.", Outcome);
                evidence[prefix + "signature-agent"] = value;
                AssertRun(none, evidence, prefix == "query.");
                AssertRun("Unverified, NoAgent", evidence, prefix == "query.");
            }
        }

        private static Dictionary<string, string> Request(
            string prefix,
            SigningOptions options = null)
        {
            return RuleRequest.Evidence(options ?? new SigningOptions
            {
                SignatureAgent = RuleRequest.AgentOrigin,
            }).ToDictionary(
                e => e.Key.Replace("header.", prefix), e => e.Value);
        }

        private static void Set(
            IDictionary<string, string> evidence,
            string key,
            string value)
        {
            if (value == null)
            {
                evidence.Remove(key);
            }
            else if (value != Good)
            {
                evidence[key] = value;
            }
        }

        private static void AssertRun(
            string expected,
            IDictionary<string, string> evidence,
            bool trustForwarded)
        {
            Assert.AreEqual(expected, Run(evidence, trustForwarded, Outcome));
        }

        private static string Outcome(IAgentSignatureData data) =>
            data.AgentSignature.Value + ", " + data.AgentSignatureReason.Value;

        private static string Properties(
            IDictionary<string, string> evidence)
        {
            return Run(evidence, false, data => string.Join("\n", new[]
            {
                Outcome(data),
                data.AgentSignatureAgent.NoValueMessage,
                data.AgentSignatureKeyId.NoValueMessage,
                data.AgentSignatureAlgorithm.NoValueMessage,
                data.AgentSignatureCreated.NoValueMessage,
                data.AgentSignatureExpires.NoValueMessage,
                data.AgentSignatureNonce.NoValueMessage,
                data.AgentSignaturePurpose.NoValueMessage,
                data.AgentSignatureName.NoValueMessage,
                data.AgentSignatureProductToken.NoValueMessage,
                data.AgentSignatureCardUrl.NoValueMessage,
            }));
        }

        private static string Run(
            IDictionary<string, string> evidence,
            bool trustForwarded,
            Func<IAgentSignatureData, string> read)
        {
            using (var handler = new FakeHttpHandler())
            using (var client = new HttpClient(handler, false))
            {
                handler.AddDirectory(
                    RuleRequest.DirectoryUrl,
                    RequestSigner.PublicPart(Fixtures.Ed25519Key()));
                using (var pipeline = new PipelineBuilder(
                    NullLoggerFactory.Instance)
                    .AddFlowElement(new AgentSignatureElementBuilder(
                        NullLoggerFactory.Instance)
                        .SetHttpClient(client)
                        .SetClock(() => RuleRequest.Now)
                        .SetWaitBudget(TimeSpan.FromSeconds(30))
                        .SetTrustForwardedEvidence(trustForwarded)
                        .Build())
                    .Build())
                using (var data = pipeline.CreateFlowData())
                {
                    foreach (var entry in evidence)
                    {
                        data.AddEvidence(entry.Key, entry.Value);
                    }
                    data.Process();
                    return read(data.Get<IAgentSignatureData>());
                }
            }
        }
    }
}
