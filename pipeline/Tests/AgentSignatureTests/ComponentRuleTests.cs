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

using FiftyOne.Pipeline.AgentSignature.Parsing;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.AgentSignature.Verification;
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
        /// The same components without those parameters are rebuilt.
        /// </summary>
        /// <param name="identifier">The component.</param>
        /// <param name="value">Its value.</param>
        [TestMethod]
        [DataRow("\"@method\"", "GET")]
        [DataRow("\"@path\"", "/p")]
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
        /// A component with a parameter the element does not know, or one
        /// that does not apply to that component, cannot be rebuilt, as RFC
        /// 9421 section 2.5 has it. Only a header that is a dictionary has a
        /// member for 'key' to name.
        /// </summary>
        /// <param name="identifier">The component.</param>
        /// <param name="value">The value signed.</param>
        [TestMethod]
        [DataRow("\"@authority\";x=1", "example.com")]
        [DataRow("\"@authority\";req", "example.com")]
        [DataRow("\"@authority\";key=\"a\"", "example.com")]
        [DataRow("\"@method\";key=\"a\"", "GET")]
        [DataRow("\"@path\";other", "/p")]
        [DataRow("\"@path\";other=?0", "/p")]
        [DataRow("\"@query\";name=\"a\"", "?a=b")]
        [DataRow("\"@scheme\";x=y", "https")]
        [DataRow("\"@target-uri\";x", "https://example.com/p?a=b")]
        [DataRow("\"host\";x=1", "example.com")]
        [DataRow("\"host\";req", "example.com")]
        [DataRow("\"host\";key=\"example.com\"", "?1")]
        [DataRow("\"signature-agent\";key=\"agent1\";x=1",
            "\"https://agent.parity.test\"")]
        [DataRow("\"signature-agent\";x=1;key=\"agent1\"",
            "\"https://agent.parity.test\"")]
        [DataRow("\"signature-agent\";x",
            "agent1=\"https://agent.parity.test\"")]
        public void AParameterThatIsNotKnownOrDoesNotApplyIsUnavailable(
            string identifier,
            string value)
        {
            RuleRequest.AssertOutcome(
                Constants.STATUS_UNVERIFIED,
                Constants.REASON_COMPONENT_UNAVAILABLE,
                RuleRequest.Run(Covering(identifier, value)));
        }

        /// <summary>
        /// The parameters of a component are judged as the base is rebuilt,
        /// and not where the element looks for the agent or for a component
        /// that ties the signature to the request.
        /// </summary>
        /// <param name="agent">The signature agent component.</param>
        /// <param name="authority">The authority component.</param>
        [TestMethod]
        [DataRow("\"signature-agent\";key=\"sig\"", "\"@authority\";x=1")]
        [DataRow("\"signature-agent\";key=\"sig\";x=1", "\"@authority\"")]
        public void AParameterIsJudgedAsTheBaseIsRebuilt(
            string agent,
            string authority)
        {
            var options = new SigningOptions
            {
                SignatureAgent = null,
                CoverAuthority = false,
            };
            options.ExtraComponents.Add(new KeyValuePair<string, string>(
                agent, "\"" + RuleRequest.AgentOrigin + "\""));
            options.ExtraComponents.Add(new KeyValuePair<string, string>(
                authority, "example.com"));
            var evidence = RuleRequest.Evidence(options);
            evidence["header.signature-agent"] =
                "sig=\"" + RuleRequest.AgentOrigin + "\"";
            RuleRequest.AssertOutcome(
                Constants.STATUS_UNVERIFIED,
                Constants.REASON_COMPONENT_UNAVAILABLE,
                RuleRequest.Run(evidence));
        }

        /// <summary>
        /// Two identifiers with the same name and the same parameters are
        /// one, whatever order the parameters are in, as RFC 9421 section 2
        /// has it. A signature that lists both is malformed, and no base is
        /// built from the list.
        /// </summary>
        /// <param name="first">One identifier.</param>
        /// <param name="second">The other.</param>
        /// <param name="same">Whether they are the same.</param>
        [TestMethod]
        [DataRow("\"a\"", "\"a\"", true)]
        [DataRow("\"a\";key=\"k\";req", "\"a\";req;key=\"k\"", true)]
        [DataRow("\"a\";key=\"k\";req", "\"a\"; req=?1; key=\"k\"", true)]
        [DataRow("\"a\";x=1;y=2;z=3", "\"a\";z=3;x=1;y=2", true)]
        [DataRow("\"a\"", "\"b\"", false)]
        [DataRow("\"a\"", "\"a\";req", false)]
        [DataRow("\"a\";key=\"k\"", "\"a\";key=\"l\"", false)]
        [DataRow("\"a\";key=\"k\"", "\"a\";key=k", false)]
        [DataRow("\"a\";x=1;y=2", "\"a\";x=2;y=1", false)]
        [DataRow("\"a\";x=\"1;y\"", "\"a\";x=\"1\";y", false)]
        [DataRow("\"a;x\"", "\"a\";x", false)]
        public void TheOrderOfParametersDoesNotTellIdentifiersApart(
            string first,
            string second,
            bool same)
        {
            Assert.IsTrue(StructuredFieldParser.TryParseItem(
                first, out var one));
            Assert.IsTrue(StructuredFieldParser.TryParseItem(
                second, out var two));
            var components = new List<SfItem> { one, two };

            Assert.AreEqual(
                same, SignatureBase.HasRepeatedIdentifier(components));
            Assert.AreEqual(
                same == false,
                SignatureBase.TryBuild(
                    components, "()", new AnyValue(), out var text));
            if (same == false)
            {
                // The base keeps the order the signer sent.
                Assert.AreEqual(
                    StructuredFieldSerializer.Serialize(one) + ": v\n" +
                        StructuredFieldSerializer.Serialize(two) + ": v\n" +
                        "\"@signature-params\": ()",
                    text);
            }
        }

        /// <summary>
        /// A signature that lists one identifier twice, with its parameters
        /// in another order, reports Malformed.
        /// </summary>
        [TestMethod]
        public void AnIdentifierRepeatedInAnotherOrderIsMalformed()
        {
            var options = new SigningOptions
            {
                SignatureAgent = RuleRequest.AgentOrigin,
            };
            foreach (var identifier in new[]
            {
                "\"signature-agent\";key=\"sig\";req",
                "\"signature-agent\";req;key=\"sig\"",
            })
            {
                options.ExtraComponents.Add(new KeyValuePair<string, string>(
                    identifier, "v"));
            }
            RuleRequest.AssertOutcome(
                Constants.STATUS_INVALID,
                Constants.REASON_MALFORMED,
                RuleRequest.Run(RuleRequest.Evidence(options)));
        }

        private sealed class AnyValue : IComponentResolver
        {
            public bool TryResolve(
                string name,
                SfItem component,
                out string value)
            {
                value = "v";
                return true;
            }
        }

        /// <summary>
        /// A key directory response's own components follow the same rule,
        /// and a 'key', which asks for one member of a header, is not
        /// rebuilt there either. RFC 9421 section 2.4 has 'req' be a Boolean
        /// flag, so it counts only as true. A directory whose signature
        /// covers a component in another form is not used.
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
        [DataRow("\"x-parts\";x=1", "a=1, b=2")]
        [DataRow("\"x-parts\";req", "a=1, b=2")]
        [DataRow("\"@authority\"", "agent.parity.test")]
        [DataRow("\"@authority\";req;x=1", "agent.parity.test")]
        [DataRow("\"@authority\";key=\"a\";req", "agent.parity.test")]
        [DataRow("\"@authority\";req=?0", "agent.parity.test")]
        [DataRow("\"@authority\";req=1", "agent.parity.test")]
        [DataRow("\"@authority\";req=\"x\"", "agent.parity.test")]
        public void AResponseComponentInAnotherFormIsUnavailable(
            string identifier,
            string value)
        {
            AssertDirectory(false, identifier, value, "a=1, b=2");
        }

        /// <summary>
        /// The plain components of a key directory response are rebuilt.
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
        /// rebuilt, so the request reads Unverified.
        /// </summary>
        /// <param name="key">The evidence to change.</param>
        /// <param name="text">The evidence value.</param>
        /// <param name="identifier">The component.</param>
        /// <param name="signed">The value signed.</param>
        [TestMethod]
        [DataRow("header.host", "ex\u00e4mple.com", "\"host\"",
        "ex\u00e4mple.com")]
        [DataRow("header.host", "example.com\u00a0", "\"host\"",
            "example.com\u00a0")]
        [DataRow("header.host", "\u2003example.com", "\"host\"",
            "\u2003example.com")]
        [DataRow("header.protocol", "https\u00a0", "\"@scheme\"",
            "https\u00a0")]
        [DataRow("header.protocol", "\u0085https", "\"@scheme\"",
            "\u0085https")]
        [DataRow("header.protocol", "http\u017f", "\"@scheme\"",
            "http\u017f")]
        [DataRow("header.protocol", "\u212a", "\"@scheme\"", "\u212a")]
        [DataRow("header.protocol", "https\u00a0", "\"@target-uri\"",
            "https\u00a0://example.com/p?a=b")]
        [DataRow("server.request-method", "G\u00c9T", "\"@method\"",
            "G\u00c9T")]
        [DataRow("server.request-path", "/\u00e9", "\"@path\"", "/\u00e9")]
        [DataRow("server.request-path", "/\ud83d\ude00", "\"@path\"",
            "/\ud83d\ude00")]
        [DataRow("server.request-path", "/\u00e9", "\"@target-uri\"",
            "https://example.com/\u00e9?a=b")]
        [DataRow("server.request-query", "a=\u00e9", "\"@query\"",
            "?a=\u00e9")]
        [DataRow("server.request-query", "a=\u0080", "\"@query\"",
            "?a=\u0080")]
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
        /// The same for the authority, which every request here covers.
        /// </summary>
        /// <param name="host">The Host header.</param>
        /// <param name="signed">The authority signed.</param>
        [TestMethod]
        [DataRow("ex\u00e4mple.com", "ex\u00e4mple.com")]
        [DataRow("example.com\u00a0", "example.com\u00a0")]
        [DataRow("\u212a.example.com", "\u212a.example.com")]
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
        /// A colon after the host's name is a port, and the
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
        /// Spaces and tabs around a header's value are not part of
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
        /// character outside ASCII is not used.
        /// </summary>
        /// <param name="header">The header's value.</param>
        /// <param name="signed">The value signed.</param>
        [TestMethod]
        [DataRow("caf\u00e9", "caf\u00e9")]
        [DataRow("cafe\u00a0", "cafe\u00a0")]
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
