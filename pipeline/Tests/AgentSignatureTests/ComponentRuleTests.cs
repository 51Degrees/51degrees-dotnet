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
        /// and a 'key', which asks for one member of a header, is not
        /// rebuilt there either. A directory whose signature covers one is
        /// not used, whether it was made over the member or the whole
        /// header.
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
        [DataRow("\"x-parts\";key=\"a\"", "1")]
        [DataRow("\"x-parts\";key=\"a\"", "a=1, b=2")]
        [DataRow("\"x-parts\";key=\"c\"", "a=1, b=2")]
        [DataRow("\"x-parts\";key=a", "a=1, b=2")]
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

        /// <summary>
        /// A component whose value has a character outside ASCII cannot be
        /// rebuilt. The character is never replaced: each signature here is
        /// good over the text with '?' in its place, or with the letter its
        /// lower case or its trimming would give.
        /// </summary>
        /// <param name="key">The evidence to change.</param>
        /// <param name="text">The evidence value.</param>
        /// <param name="identifier">The component.</param>
        /// <param name="signed">The value signed.</param>
        [TestMethod]
        [DataRow("header.host", "ex\u00e4mple.com", "\"host\"",
            "ex?mple.com")]
        [DataRow("header.host", "example.com\u00a0", "\"host\"",
            "example.com")]
        [DataRow("header.host", "\u2003example.com", "\"host\"",
            "example.com")]
        [DataRow("header.protocol", "https\u00a0", "\"@scheme\"", "https")]
        [DataRow("header.protocol", "\u0085https", "\"@scheme\"", "https")]
        [DataRow("header.protocol", "http\u017f", "\"@scheme\"", "http?")]
        [DataRow("header.protocol", "\u212a", "\"@scheme\"", "k")]
        [DataRow("header.protocol", "https\u00a0", "\"@target-uri\"",
            "https://example.com/p?a=b")]
        [DataRow("server.request-method", "G\u00c9T", "\"@method\"",
            "G?T")]
        [DataRow("server.request-path", "/\u00e9", "\"@path\"", "/?")]
        [DataRow("server.request-path", "/\ud83d\ude00", "\"@path\"",
            "/??")]
        [DataRow("server.request-path", "/\u00e9", "\"@target-uri\"",
            "https://example.com/??a=b")]
        [DataRow("server.request-query", "a=\u00e9", "\"@query\"",
            "?a=?")]
        [DataRow("server.request-query", "a=\u0080", "\"@query\"",
            "?a=?")]
        public void AComponentWithACharacterOutsideAsciiIsUnavailable(
            string key,
            string text,
            string identifier,
            string signed)
        {
            // The authority is left out, because some of these change it.
            var options = new SigningOptions
            {
                SignatureAgent = RuleRequest.AgentOrigin,
                CoverAuthority = identifier != "\"host\"",
            };
            options.ExtraComponents.Add(
                new KeyValuePair<string, string>(identifier, signed));
            if (options.CoverAuthority == false)
            {
                options.ExtraComponents.Add(new KeyValuePair<string, string>(
                    "\"@target-uri\"", "https://example.com/p?a=b"));
            }
            var evidence = RuleRequest.Evidence(options);
            evidence[key] = text;
            RuleRequest.AssertOutcome(
                Constants.STATUS_UNVERIFIED,
                Constants.REASON_COMPONENT_UNAVAILABLE,
                RuleRequest.Run(evidence));
        }

        /// <summary>
        /// The same for the authority, which every request here covers. The
        /// letter K has a sign of its own in Unicode, whose lower case is
        /// the ASCII letter.
        /// </summary>
        /// <param name="host">The Host header.</param>
        /// <param name="signed">The authority signed.</param>
        [TestMethod]
        [DataRow("ex\u00e4mple.com", "ex?mple.com")]
        [DataRow("example.com\u00a0", "example.com")]
        [DataRow("\u212a.example.com", "k.example.com")]
        public void AnAuthorityWithACharacterOutsideAsciiIsUnavailable(
            string host,
            string signed)
        {
            AssertAuthority(
                host,
                signed,
                Constants.STATUS_UNVERIFIED,
                Constants.REASON_COMPONENT_UNAVAILABLE);
        }

        /// <summary>
        /// A Host header with nothing in it but spaces and tabs names no
        /// host, so there is no authority to rebuild.
        /// </summary>
        /// <param name="host">The Host header.</param>
        [TestMethod]
        [DataRow(" ")]
        [DataRow("\t")]
        [DataRow(" \t ")]
        public void AHostOfOnlySpacesIsUnavailable(string host)
        {
            AssertAuthority(
                host,
                string.Empty,
                Constants.STATUS_UNVERIFIED,
                Constants.REASON_COMPONENT_UNAVAILABLE);
        }

        /// <summary>
        /// A Host header that starts with a colon names no host, so neither
        /// the authority nor the target address can be rebuilt from it.
        /// </summary>
        /// <param name="host">The Host header.</param>
        /// <param name="signed">The authority signed.</param>
        [TestMethod]
        [DataRow(":443", "")]
        [DataRow(" \t:443", "")]
        [DataRow(":", ":")]
        [DataRow(":80", ":80")]
        [DataRow(":8443", ":8443")]
        [DataRow("::1", "::1")]
        public void AHostThatStartsWithAColonIsUnavailable(
            string host,
            string signed)
        {
            AssertAuthority(
                host,
                signed,
                Constants.STATUS_UNVERIFIED,
                Constants.REASON_COMPONENT_UNAVAILABLE);

            var options = new SigningOptions
            {
                SignatureAgent = RuleRequest.AgentOrigin,
                CoverAuthority = false,
            };
            options.ExtraComponents.Add(new KeyValuePair<string, string>(
                "\"@target-uri\"", "https://" + signed + "/p?a=b"));
            var evidence = RuleRequest.Evidence(options);
            evidence["header.host"] = host;
            RuleRequest.AssertOutcome(
                Constants.STATUS_UNVERIFIED,
                Constants.REASON_COMPONENT_UNAVAILABLE,
                RuleRequest.Run(evidence));
        }

        /// <summary>
        /// A colon with nothing after it is an empty port, which RFC 3986
        /// section 6.2.3 has dropped as the default port is, whatever the
        /// scheme. The Host header itself, where a signature covers it, is
        /// what was sent, colon and all.
        /// </summary>
        /// <param name="host">The Host header.</param>
        /// <param name="scheme">The scheme.</param>
        /// <param name="signed">The authority signed.</param>
        [TestMethod]
        [DataRow("example.com:", "https", "example.com")]
        [DataRow("example.com:", "http", "example.com")]
        [DataRow("Example.COM:", "https", "example.com")]
        [DataRow(" example.com:\t", "https", "example.com")]
        [DataRow("[::1]:", "https", "[::1]")]
        [DataRow("[::1]:", "http", "[::1]")]
        public void AnEmptyPortIsNotInTheAuthority(
            string host,
            string scheme,
            string signed)
        {
            foreach (var component in new[]
            {
                new KeyValuePair<string, string>("\"@authority\"", signed),
                new KeyValuePair<string, string>(
                    "\"@target-uri\"", scheme + "://" + signed + "/p?a=b"),
            })
            {
                foreach (var coverHost in new[] { false, true })
                {
                    var options = new SigningOptions
                    {
                        SignatureAgent = RuleRequest.AgentOrigin,
                        CoverAuthority = false,
                    };
                    options.ExtraComponents.Add(component);
                    if (coverHost)
                    {
                        options.ExtraComponents.Add(
                            new KeyValuePair<string, string>(
                                "\"host\"", host.Trim()));
                    }
                    var evidence = RuleRequest.Evidence(options);
                    evidence["header.host"] = host;
                    evidence["header.protocol"] = scheme;
                    RuleRequest.AssertOutcome(
                        Constants.STATUS_VERIFIED,
                        Constants.REASON_VERIFIED,
                        RuleRequest.Run(evidence));
                }
            }
        }

        /// <summary>
        /// A colon after the host's name is a port, as before, and the
        /// colons of an IPv6 address are in its brackets.
        /// </summary>
        /// <param name="host">The Host header.</param>
        /// <param name="signed">The authority signed.</param>
        [TestMethod]
        [DataRow("a:443", "a")]
        [DataRow("a:8443", "a:8443")]
        [DataRow("a::", "a::")]
        [DataRow("[::1]", "[::1]")]
        [DataRow("[::1]:443", "[::1]")]
        public void AHostWithANameIsRebuilt(string host, string signed)
        {
            AssertAuthority(
                host,
                signed,
                Constants.STATUS_VERIFIED,
                Constants.REASON_VERIFIED);
        }

        /// <summary>
        /// Spaces and tabs around a header's value are still not part of
        /// it.
        /// </summary>
        [TestMethod]
        public void SpacesAndTabsAroundAValueAreTrimmed()
        {
            var evidence = Covering("\"@scheme\"", "https");
            evidence["header.protocol"] = " \thttps\t ";
            evidence["header.host"] = "\t example.com \t";
            RuleRequest.AssertOutcome(
                Constants.STATUS_VERIFIED,
                Constants.REASON_VERIFIED,
                RuleRequest.Run(evidence));

            evidence = Covering("\"host\"", "example.com");
            evidence["header.host"] = "\t example.com \t";
            RuleRequest.AssertOutcome(
                Constants.STATUS_VERIFIED,
                Constants.REASON_VERIFIED,
                RuleRequest.Run(evidence));
        }

        /// <summary>
        /// Components are taken in the order written, and one that cannot be
        /// rebuilt decides before its length is looked at. A component that
        /// passes the limit decides before the ones after it.
        /// </summary>
        /// <param name="longFirst">
        /// Whether the component that passes the limit is written first.
        /// </param>
        /// <param name="reason">The reason expected.</param>
        [TestMethod]
        [DataRow(false, Constants.REASON_COMPONENT_UNAVAILABLE)]
        [DataRow(true, Constants.REASON_BASE_TOO_LARGE)]
        public void TheFirstComponentThatFailsDecides(
            bool longFirst,
            string reason)
        {
            var path = "/" + new string(
                '\u00e9', Constants.MAX_SIGNATURE_BASE_BYTES);
            var query = new string('a', Constants.MAX_SIGNATURE_BASE_BYTES);
            var options = new SigningOptions
            {
                SignatureAgent = RuleRequest.AgentOrigin,
            };
            foreach (var name in longFirst
                ? new[] { "\"@query\"", "\"@path\"" }
                : new[] { "\"@path\"", "\"@query\"" })
            {
                options.ExtraComponents.Add(
                    new KeyValuePair<string, string>(name, "x"));
            }
            var evidence = RuleRequest.Evidence(options);
            evidence["server.request-path"] = path;
            evidence["server.request-query"] = query;
            RuleRequest.AssertOutcome(
                Constants.STATUS_UNVERIFIED,
                reason,
                RuleRequest.Run(evidence));
        }

        /// <summary>
        /// A key directory response whose signature covers a header with a
        /// character outside ASCII is not used, even where the signature is
        /// good over the text with the character replaced or trimmed.
        /// </summary>
        /// <param name="header">The header's value.</param>
        /// <param name="signed">The value signed.</param>
        [TestMethod]
        [DataRow("caf\u00e9", "caf?")]
        [DataRow("cafe\u00a0", "cafe")]
        public void AResponseComponentOutsideAsciiIsUnavailable(
            string header,
            string signed)
        {
            AssertDirectory(false, "\"x-parts\"", signed, header);
        }

        /// <summary>
        /// Spaces and tabs around a response header's value are not part of
        /// it.
        /// </summary>
        [TestMethod]
        public void SpacesAndTabsAroundAResponseValueAreTrimmed()
        {
            AssertDirectory(true, "\"x-parts\"", "cafe", "\t cafe \t");
        }

        private static void AssertAuthority(
            string host,
            string signed,
            string status,
            string reason)
        {
            var evidence = RuleRequest.Evidence(new SigningOptions
            {
                SignatureAgent = RuleRequest.AgentOrigin,
                Host = signed,
            });
            evidence["header.host"] = host;
            RuleRequest.AssertOutcome(
                status, reason, RuleRequest.Run(evidence));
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
