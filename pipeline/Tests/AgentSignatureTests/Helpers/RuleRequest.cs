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

using FiftyOne.Pipeline.AgentSignature.Data;
using FiftyOne.Pipeline.AgentSignature.FlowElement;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Net.Http;

namespace FiftyOne.Pipeline.AgentSignature.Tests.Helpers
{
    /// <summary>
    /// Runs one request through an element of its own at a fixed time, for
    /// the tests that run against both the net10.0 and the .NET Standard 2.0
    /// build of the element.
    /// </summary>
    public static class RuleRequest
    {
        /// <summary>
        /// The origin the agent in these requests publishes its keys at.
        /// </summary>
        public const string AgentOrigin = "https://agent.parity.test";

        /// <summary>
        /// The address of that agent's key directory.
        /// </summary>
        public const string DirectoryUrl =
            AgentOrigin + Constants.DIRECTORY_PATH;

        /// <summary>
        /// The time the element believes it is.
        /// </summary>
        public static readonly DateTimeOffset Now =
            DateTimeOffset.FromUnixTimeSeconds(1798200000);

        /// <summary>
        /// The evidence of a signed request for
        /// 'https://example.com/p?a=b'.
        /// </summary>
        /// <param name="options">How to sign it.</param>
        /// <returns>The evidence.</returns>
        public static Dictionary<string, string> Evidence(
            SigningOptions options)
        {
            var signed = RequestSigner.Sign(options);
            var evidence = new Dictionary<string, string>
            {
                { "header.host", "example.com" },
                { "header.protocol", "https" },
                { "server.request-method", "GET" },
                { "server.request-path", "/p" },
                { "server.request-query", "a=b" },
                { "header.signature", signed.Signature },
                { "header.signature-input", signed.SignatureInput },
            };
            if (signed.SignatureAgent != null)
            {
                evidence["header.signature-agent"] = signed.SignatureAgent;
            }
            return evidence;
        }

        /// <summary>
        /// Run a request against an agent whose directory holds the Ed25519
        /// test key.
        /// </summary>
        /// <param name="evidence">The evidence.</param>
        /// <param name="trustForwarded">
        /// Whether forwarded evidence is trusted.
        /// </param>
        /// <param name="fixedScheme">
        /// The fixed scheme, or null for none.
        /// </param>
        /// <returns>What the element made of it.</returns>
        public static IAgentSignatureData Run(
            IDictionary<string, string> evidence,
            bool trustForwarded = false,
            string fixedScheme = null)
        {
            return Run(evidence, new FakeResponse
            {
                Body = "{\"keys\":[" + RequestSigner.PublicPart(
                    Fixtures.Ed25519Key()) + "]}",
            }, trustForwarded, fixedScheme);
        }

        /// <summary>
        /// Run a request against an agent whose directory is the response
        /// given.
        /// </summary>
        /// <param name="evidence">The evidence.</param>
        /// <param name="directory">The key directory response.</param>
        /// <param name="trustForwarded">
        /// Whether forwarded evidence is trusted.
        /// </param>
        /// <param name="fixedScheme">
        /// The fixed scheme, or null for none.
        /// </param>
        /// <returns>What the element made of it.</returns>
        public static IAgentSignatureData Run(
            IDictionary<string, string> evidence,
            FakeResponse directory,
            bool trustForwarded = false,
            string fixedScheme = null)
        {
            using (var handler = new FakeHttpHandler())
            using (var client = new HttpClient(handler, false))
            {
                handler.Add(DirectoryUrl, directory);
                var element = new AgentSignatureElementBuilder(
                    NullLoggerFactory.Instance)
                    .SetHttpClient(client)
                    .SetClock(() => Now)
                    // The handler answers at once, but the fetch still
                    // crosses threads, so a slow machine is given time.
                    .SetWaitBudget(TimeSpan.FromSeconds(30))
                    .SetTrustForwardedEvidence(trustForwarded)
                    .SetFixedScheme(fixedScheme)
                    .Build();
                using (var pipeline = new PipelineBuilder(
                    NullLoggerFactory.Instance)
                    .AddFlowElement(element)
                    .Build())
                using (var data = pipeline.CreateFlowData())
                {
                    foreach (var entry in evidence)
                    {
                        data.AddEvidence(entry.Key, entry.Value);
                    }
                    data.Process();
                    return data.Get<IAgentSignatureData>();
                }
            }
        }

        /// <summary>
        /// Check the status and the reason together, so a failure shows
        /// both.
        /// </summary>
        /// <param name="status">The status expected.</param>
        /// <param name="reason">The reason expected.</param>
        /// <param name="data">What the element made of the request.</param>
        public static void AssertOutcome(
            string status,
            string reason,
            IAgentSignatureData data)
        {
            Assert.AreEqual(
                status + ", " + reason,
                data.AgentSignature.Value + ", " +
                    data.AgentSignatureReason.Value);
        }
    }
}
