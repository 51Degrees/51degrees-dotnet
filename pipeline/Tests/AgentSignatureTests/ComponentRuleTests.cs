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

using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Text;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// Which covered components can be rebuilt, and with which value, for a
    /// request and for a key directory response that signs itself. Every
    /// signature here is good over the value the test gives, so a component
    /// rebuilt with that value makes the request Verified.
    /// </summary>
    [TestClass]
    public class ComponentRuleTests
    {
        /// <summary>
        /// A component with the parameter 'sf', 'bs' or 'tr' names a form of
        /// the value the element does not rebuild, whichever component it is
        /// and whatever else it carries.
        /// </summary>
        /// <param name="identifier">The component.</param>
        /// <param name="value">Its plain value.</param>
        [TestMethod]
        [DataRow("\"@authority\";sf", "example.com")]
        [DataRow("\"@method\";tr", "GET")]
        [DataRow("\"@path\";sf", "/p")]
        [DataRow("\"@path\";bs", "/p")]
        [DataRow("\"@path\";tr", "/p")]
        [DataRow("\"@path\";sf=?0", "/p")]
        [DataRow("\"@query\";bs", "?a=b")]
        [DataRow("\"@scheme\";tr", "https")]
        [DataRow("\"@target-uri\";sf", "https://example.com/p?a=b")]
        [DataRow("\"host\";sf", "example.com")]
        [DataRow("\"host\";bs", "example.com")]
        [DataRow("\"host\";tr", "example.com")]
        [DataRow("\"signature-agent\";key=\"agent1\";sf",
            "\"https://agent.parity.test\"")]
        [DataRow("\"signature-agent\";key=\"agent1\";bs",
            "\"https://agent.parity.test\"")]
        [DataRow("\"signature-agent\";key=\"agent1\";tr",
            "\"https://agent.parity.test\"")]
        [DataRow("\"signature-agent\";sf;key=\"agent1\"",
            "\"https://agent.parity.test\"")]
        public void AComponentInAnotherFormIsUnavailable(
            string identifier,
            string value)
        {
            RuleRequest.AssertOutcome(
                Constants.STATUS_UNVERIFIED,
                Constants.REASON_COMPONENT_UNAVAILABLE,
                RuleRequest.Run(Covering(identifier, value)));
        }

        /// <summary>
        /// The same components without those parameters are rebuilt as
        /// before, and a parameter with no meaning here changes nothing.
        /// </summary>
        /// <param name="identifier">The component.</param>
        /// <param name="value">Its value.</param>
        [TestMethod]
        [DataRow("\"@method\"", "GET")]
        [DataRow("\"@path\"", "/p")]
        [DataRow("\"@path\";other", "/p")]
        [DataRow("\"@query\"", "?a=b")]
        [DataRow("\"@scheme\"", "https")]
        [DataRow("\"@target-uri\"", "https://example.com/p?a=b")]
        [DataRow("\"host\"", "example.com")]
        public void APlainComponentIsRebuilt(string identifier, string value)
        {
            RuleRequest.AssertOutcome(
                Constants.STATUS_VERIFIED,
                Constants.REASON_VERIFIED,
                RuleRequest.Run(Covering(identifier, value)));
        }

        /// <summary>
        /// A key directory response's own components follow the same rule,
        /// and a directory whose signature covers one is not used.
        /// </summary>
        /// <param name="identifier">The component.</param>
        /// <param name="value">Its plain value.</param>
        [TestMethod]
        [DataRow("\"@authority\";req;sf", "agent.parity.test")]
        [DataRow("\"@authority\";req;bs", "agent.parity.test")]
        [DataRow("\"@authority\";req;tr", "agent.parity.test")]
        [DataRow("\"x-parts\";sf", "a=1, b=2")]
        [DataRow("\"x-parts\";bs", "a=1, b=2")]
        [DataRow("\"x-parts\";tr", "a=1, b=2")]
        public void AResponseComponentInAnotherFormIsUnavailable(
            string identifier,
            string value)
        {
            AssertDirectory(false, identifier, value, "a=1, b=2");
        }

        /// <summary>
        /// The plain components of a key directory response are rebuilt as
        /// before.
        /// </summary>
        /// <param name="identifier">The component.</param>
        /// <param name="value">Its value.</param>
        [TestMethod]
        [DataRow("\"@authority\";req", "agent.parity.test")]
        [DataRow("\"x-parts\"", "a=1, b=2")]
        public void APlainResponseComponentIsRebuilt(
            string identifier,
            string value)
        {
            AssertDirectory(true, identifier, value, "a=1, b=2");
        }

        private static Dictionary<string, string> Covering(
            string identifier,
            string value)
        {
            var options = new SigningOptions
            {
                SignatureAgent = RuleRequest.AgentOrigin,
                // A component listed twice is refused for that alone.
                CoverAuthority =
                    identifier.StartsWith(
                        "\"@authority\"", StringComparison.Ordinal)
                        == false,
            };
            options.ExtraComponents.Add(
                new KeyValuePair<string, string>(identifier, value));
            return RuleRequest.Evidence(options);
        }

        /// <summary>
        /// Check whether a key directory response that signs one component
        /// is used, by the outcome of a good request whose agent publishes
        /// it.
        /// </summary>
        private static void AssertDirectory(
            bool used,
            string identifier,
            string value,
            string header)
        {
            var parameters = "(" + identifier + ");created=1798196400" +
                ";keyid=\"" + Fixtures.Ed25519Thumbprint + "\"" +
                ";alg=\"ed25519\";tag=\"" + Constants.TAG_DIRECTORY + "\"";
            var signature = RequestSigner.SignBytes(
                Fixtures.Ed25519Key(),
                Encoding.ASCII.GetBytes(RequestSigner.BuildBase(
                    new[]
                    {
                        new KeyValuePair<string, string>(identifier, value),
                    },
                    parameters)));
            var directory = new FakeResponse
            {
                Body = "{\"keys\":[" + RequestSigner.PublicPart(
                    Fixtures.Ed25519Key()) + "]}",
            };
            directory.Headers["X-Parts"] = header;
            directory.Headers["Signature-Input"] = "dir=" + parameters;
            directory.Headers["Signature"] = "dir=:" +
                Convert.ToBase64String(signature) + ":";

            RuleRequest.AssertOutcome(
                used
                    ? Constants.STATUS_VERIFIED
                    : Constants.STATUS_UNVERIFIED,
                used
                    ? Constants.REASON_VERIFIED
                    : Constants.REASON_DIRECTORY_UNAVAILABLE,
                RuleRequest.Run(
                    RuleRequest.Evidence(new SigningOptions
                    {
                        SignatureAgent = RuleRequest.AgentOrigin,
                    }),
                    directory));
        }
    }
}
