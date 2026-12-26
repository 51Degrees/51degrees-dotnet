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

using FiftyOne.Pipeline.AgentSignature.Keys;
using FiftyOne.Pipeline.AgentSignature.Parsing;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// Which members of the 'Signature-Agent' header can be read. Each
    /// refused member is in a request whose signature is good, so nothing
    /// but the member makes the request Malformed.
    /// </summary>
    [TestClass]
    public class SignatureAgentMemberTests
    {
        /// <summary>
        /// A label of 63 characters, the longest a host name may have.
        /// </summary>
        private const string LongestLabel =
            "a123456789b123456789c123456789d123456789e123456789f123456789ghi";

        /// <summary>
        /// A 'type' that is there but is not a String or a Token names no
        /// type, so the header cannot be read. Only a member with no 'type'
        /// at all is of type directory by default.
        /// </summary>
        /// <param name="parameters">The member's parameters.</param>
        [TestMethod]
        [DataRow(";type")]
        [DataRow(";type=?0")]
        [DataRow(";type=1")]
        [DataRow(";type=-1")]
        [DataRow(";type=1798196400.5")]
        [DataRow(";type=:YWJj:")]
        [DataRow(";type=::")]
        public void ATypeThatIsNotANameIsMalformed(string parameters)
        {
            RuleRequest.AssertOutcome(
                Constants.STATUS_INVALID,
                Constants.REASON_MALFORMED,
                RuleRequest.Run(RuleRequest.Evidence(
                    Options(RuleRequest.AgentOrigin, parameters))));
        }

        /// <summary>
        /// A member with no 'type', or with the type directory written as a
        /// String or as a Token, is read as before.
        /// </summary>
        /// <param name="parameters">The member's parameters.</param>
        [TestMethod]
        [DataRow("")]
        [DataRow(";type=directory")]
        [DataRow(";type=\"directory\"")]
        [DataRow(";other=1")]
        public void ATypeOfDirectoryOrNoneIsRead(string parameters)
        {
            RuleRequest.AssertOutcome(
                Constants.STATUS_VERIFIED,
                Constants.REASON_VERIFIED,
                RuleRequest.Run(RuleRequest.Evidence(
                    Options(RuleRequest.AgentOrigin, parameters))));
        }

        /// <summary>
        /// An address holding a character that RFC 3986 does not allow where
        /// it is, or a '%' with no two hexadecimal digits after it, is not a
        /// URI, so the header cannot be read. The framework's own parser
        /// trims the space, takes a backslash as a slash, and escapes the
        /// rest.
        /// </summary>
        /// <param name="uri">The member's text.</param>
        /// <param name="parameters">The member's parameters.</param>
        [TestMethod]
        [DataRow(" https://agent.parity.test", "")]
        [DataRow("https://agent.parity.test ", "")]
        [DataRow("https://agent.parity.test/ ", "")]
        [DataRow("https://agent.parity.test/ ", ";type=cimd")]
        [DataRow("https:\\\\agent.parity.test", "")]
        [DataRow("https:\\\\agent.parity.test", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test\\", "")]
        [DataRow("https://agent.parity.test\\@x", ";type=cimd")]
        [DataRow("https://agent.parity.test/%", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test/%2", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test/%2g", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test/a|b", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test/a?b|c", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test/a#b|c", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test/a#b#c", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test/a[b]", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test/a?b[]=c", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test/a#[b]", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test/a]", ";type=cimd")]
        [DataRow("https://a[b]@agent.parity.test/a", ";type=cimd")]
        [DataRow("https://[2606:4700:4700::1111]/a[b]", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test/{a}", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test/<a>", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test/a^b", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test/a`b", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test/\"a\"", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test/a?b=%zz", ";type=cimd")]
        [DataRow("https://agent.parity.test/a|b", ";type=cimd")]
        [DataRow("https://a@b@agent.parity.test/a", ";type=jwks_uri")]
        [DataRow("https://a b@agent.parity.test/a", ";type=jwks_uri")]
        [DataRow("https:agent.parity.test", "")]
        [DataRow("https:/agent.parity.test", ";type=jwks_uri")]
        [DataRow("https://agent.parity.test/a\\b", ";type=jwks_uri")]
        public void AnAddressThatIsNotAUriIsMalformed(
            string uri,
            string parameters)
        {
            AssertMalformed(uri, parameters);
        }

        /// <summary>
        /// A member of type directory is a bare origin as it was written:
        /// at most the path '/', and no '?', '#' or '@', even with nothing
        /// after or before it. The framework's own parser removes the dots
        /// from a path, and gives an empty query, fragment or user part as
        /// though it was not there.
        /// </summary>
        /// <param name="uri">The member's text.</param>
        [TestMethod]
        [DataRow("https://agent.parity.test/.")]
        [DataRow("https://agent.parity.test/..")]
        [DataRow("https://agent.parity.test/a/..")]
        [DataRow("https://agent.parity.test/%2e")]
        [DataRow("https://agent.parity.test//")]
        [DataRow("https://agent.parity.test?")]
        [DataRow("https://agent.parity.test/#")]
        [DataRow("https://@agent.parity.test")]
        [DataRow("https://:@agent.parity.test")]
        public void ADirectoryMemberThatIsNotAnOriginAsWrittenIsMalformed(
            string uri)
        {
            AssertMalformed(uri, string.Empty);
        }

        /// <summary>
        /// Each spelling of the origin that RFC 3986 allows is read, and
        /// the signature is checked as before.
        /// </summary>
        /// <param name="uri">The member's text.</param>
        [TestMethod]
        [DataRow("https://agent.parity.test/")]
        [DataRow("https://AGENT.parity.test")]
        [DataRow("HTTPS://agent.parity.test")]
        [DataRow("https://agent.parity.test:443")]
        [DataRow("https://agent.parity.test:0443")]
        [DataRow("https://agent.parity.test:")]
        public void ASpellingOfTheOriginIsRead(string uri)
        {
            RuleRequest.AssertOutcome(
                Constants.STATUS_VERIFIED,
                Constants.REASON_VERIFIED,
                RuleRequest.Run(RuleRequest.Evidence(
                    Options(uri, string.Empty))));
        }

        /// <summary>
        /// Every character RFC 3986 allows in a path, a query and a
        /// fragment is read in an address the member names in full, and the
        /// address is fetched as it was given.
        /// </summary>
        [TestMethod]
        public void EveryCharacterAUriAllowsIsRead()
        {
            const string address = "https://agent.parity.test" +
                "/aZ09-._~!$&'()*+,;=:@%2F%af/?aZ09-._~!$&'()*+,;=:@/?%2F" +
                "#aZ09-._~!$&'()*+,;=:@/?%2F";
            Assert.IsTrue(SignatureAgentEntry.TryParse(
                "a=\"" + address + "\";type=jwks_uri",
                false,
                out var agents));
            Assert.AreEqual(address, agents[0].KeyUrl);
        }

        /// <summary>
        /// A host with a label that starts with a hyphen or has 64
        /// characters is not a name, so the header cannot be read, whatever
        /// the type and whichever form the header has.
        /// </summary>
        /// <param name="uri">The member's text.</param>
        /// <param name="parameters">
        /// The member's parameters, or null to send the older form of the
        /// header, which has no label.
        /// </param>
        [TestMethod]
        [DataRow("https://-a.parity.test", "")]
        [DataRow("https://-a.parity.test", ";type=directory")]
        [DataRow("https://-a.parity.test", ";type=\"directory\"")]
        [DataRow("https://-a.parity.test", ";type=jwks_uri")]
        [DataRow("https://-a.parity.test", ";type=cimd")]
        [DataRow("https://-a.parity.test", null)]
        [DataRow("https://" + LongestLabel + "j.test", "")]
        [DataRow("https://" + LongestLabel + "j.test", ";type=directory")]
        [DataRow("https://" + LongestLabel + "j.test", ";type=\"directory\"")]
        [DataRow("https://" + LongestLabel + "j.test", ";type=jwks_uri")]
        [DataRow("https://" + LongestLabel + "j.test", ";type=cimd")]
        [DataRow("https://" + LongestLabel + "j.test", null)]
        public void AMemberWithAHostThatIsNotANameIsMalformed(
            string uri,
            string parameters)
        {
            var options = Options(uri, parameters);
            if (parameters == null)
            {
                options.SignatureAgentLabel = null;
            }
            RuleRequest.AssertOutcome(
                Constants.STATUS_INVALID,
                Constants.REASON_MALFORMED,
                RuleRequest.Run(RuleRequest.Evidence(options)));
        }

        /// <summary>
        /// A host is one or more labels with a single dot between them and
        /// an optional one at the end, or an IPv6 address in square
        /// brackets, and may have a port of 0 to 65535 after it.
        /// </summary>
        /// <param name="host">The host, and any port.</param>
        [TestMethod]
        [DataRow("a")]
        [DataRow("a.")]
        [DataRow("a_b")]
        [DataRow("a-")]
        [DataRow("a_")]
        [DataRow("xn--a")]
        [DataRow("1.2.3.256")]
        [DataRow("8.8.8.8")]
        [DataRow("1")]
        [DataRow("0a1.2")]
        [DataRow("agent.parity.test.")]
        [DataRow(LongestLabel + ".test")]
        [DataRow("[::1]")]
        [DataRow("[::ffff:1.2.3.4]")]
        [DataRow("[1:2:3:4:5:6:7:8]")]
        [DataRow("[ABCD::]")]
        [DataRow("a:")]
        [DataRow("a:0")]
        [DataRow("a:443")]
        [DataRow("a:0443")]
        [DataRow("a:65535")]
        [DataRow("a:0000065535")]
        [DataRow("[::1]:443")]
        public void AHostTheRuleAllowsIsRead(string host)
        {
            AssertHost(host, true);
        }

        /// <summary>
        /// Any other host is not read.
        /// </summary>
        /// <param name="host">The host, and any port.</param>
        [TestMethod]
        [DataRow("")]
        [DataRow(".")]
        [DataRow(".a")]
        [DataRow("a..")]
        [DataRow("a..b")]
        [DataRow("-a")]
        [DataRow("_a")]
        [DataRow("a.-b")]
        [DataRow("a._b")]
        [DataRow("a.b.-c")]
        [DataRow("*")]
        [DataRow("a*b")]
        [DataRow("a%67ent")]
        [DataRow("%61")]
        [DataRow("a!b")]
        [DataRow("a~b")]
        [DataRow("a+b")]
        [DataRow(LongestLabel + "j")]
        [DataRow("a." + LongestLabel + "j")]
        [DataRow("[fe80::1%25eth0]")]
        [DataRow("[fe80::1%eth0]")]
        [DataRow("[fe80::1%251]")]
        [DataRow("[v1.a]")]
        [DataRow("[1.2.3.4]")]
        [DataRow("[::g]")]
        [DataRow("[]")]
        [DataRow("[::1")]
        [DataRow("::1")]
        [DataRow("[::1]a")]
        [DataRow("a[::1]")]
        [DataRow("[::1/64]")]
        [DataRow("a:65536")]
        [DataRow("a:99999999999")]
        [DataRow("a:-1")]
        [DataRow("a:+1")]
        [DataRow("a: 1")]
        [DataRow("a:1a")]
        [DataRow("a:1:2")]
        [DataRow(":")]
        [DataRow(":443")]
        public void AHostTheRuleDoesNotAllowIsNotRead(string host)
        {
            AssertHost(host, false);
        }

        /// <summary>
        /// The rule limits a label and not the whole name, and a name longer
        /// than any the DNS holds is read. Its directory cannot be fetched.
        /// </summary>
        [TestMethod]
        public void ALongNameIsRead()
        {
            var host = string.Concat(Enumerable.Repeat("a.", 400)) + "test";
            AssertHost(host, true);
            RuleRequest.AssertOutcome(
                Constants.STATUS_UNVERIFIED,
                Constants.REASON_DIRECTORY_UNAVAILABLE,
                RuleRequest.Run(RuleRequest.Evidence(
                    Options("https://" + host, string.Empty))));
        }

        /// <summary>
        /// An address with an '@' before its host is not fetched, even
        /// where nothing is before the '@'.
        /// </summary>
        /// <param name="url">The address.</param>
        /// <param name="safe">Whether it may be fetched.</param>
        [TestMethod]
        [DataRow("https://@agent.parity.test/keys", false)]
        [DataRow("https://user@agent.parity.test/keys", false)]
        [DataRow("https://@agent.parity.test", false)]
        [DataRow("https://agent.parity.test/@keys", true)]
        [DataRow("https://agent.parity.test?a=@", true)]
        public void AnAddressWithAUserPartIsNotFetched(string url, bool safe)
        {
            Assert.AreEqual(safe, DirectoryFetcher.IsSafeUrl(url));
        }

        /// <summary>
        /// A 'data:' member states the media type of a key directory
        /// exactly, with only a ';' and parameters after it, and base64 has
        /// no space in it. Otherwise the header cannot be read.
        /// </summary>
        /// <param name="rest">What follows 'data:'.</param>
        [TestMethod]
        [DataRow(Constants.DIRECTORY_MEDIA_TYPE + "x,a")]
        [DataRow(Constants.DIRECTORY_MEDIA_TYPE + " ,a")]
        [DataRow(Constants.DIRECTORY_MEDIA_TYPE + " ;charset=utf-8,a")]
        [DataRow(Constants.DIRECTORY_MEDIA_TYPE + "/x;base64,YQ==")]
        [DataRow(" " + Constants.DIRECTORY_MEDIA_TYPE + ",a")]
        [DataRow(Constants.DIRECTORY_MEDIA_TYPE + ";base64,Y Q==")]
        [DataRow(Constants.DIRECTORY_MEDIA_TYPE + ";base64, YQ==")]
        [DataRow(Constants.DIRECTORY_MEDIA_TYPE + ";base64,YQ== ")]
        [DataRow(Constants.DIRECTORY_MEDIA_TYPE + ";base64,YQ=")]
        public void ADataMemberThatIsNotADirectoryIsMalformed(string rest)
        {
            AssertMalformed("data:" + rest, string.Empty);
        }

        /// <summary>
        /// Every other spelling is read. A 'data:' member is not an address
        /// to fetch, so what follows its comma is not held to the
        /// characters of a URI.
        /// </summary>
        /// <param name="uri">The member's text.</param>
        [TestMethod]
        [DataRow("data:" + Constants.DIRECTORY_MEDIA_TYPE + ",a")]
        [DataRow("DATA:" + Constants.DIRECTORY_MEDIA_TYPE + ",a")]
        [DataRow("data:Application/HTTP-Message-Signatures-Directory+JSON,a")]
        [DataRow("data:" + Constants.DIRECTORY_MEDIA_TYPE + ",")]
        [DataRow("data:" + Constants.DIRECTORY_MEDIA_TYPE + ",%")]
        [DataRow("data:" + Constants.DIRECTORY_MEDIA_TYPE + ",{ \"a\": 1 }")]
        [DataRow("data:" + Constants.DIRECTORY_MEDIA_TYPE + ";base64,YQ==")]
        [DataRow("data:" + Constants.DIRECTORY_MEDIA_TYPE +
            ";charset=utf-8;base64,YQ==")]
        public void ADataMemberOfTheRightTypeIsRead(string uri)
        {
            RuleRequest.AssertOutcome(
                Constants.STATUS_UNVERIFIED,
                Constants.REASON_INLINE_DIRECTORY,
                RuleRequest.Run(RuleRequest.Evidence(
                    Options(uri, string.Empty))));
        }

        private static void AssertHost(string host, bool read)
        {
            foreach (var parameters in new[]
                { "", ";type=jwks_uri", ";type=cimd" })
            {
                Assert.AreEqual(
                    read,
                    SignatureAgentEntry.TryParse(
                        "a=\"https://" + host + "\"" + parameters,
                        false,
                        out _),
                    parameters);
            }
        }

        private static void AssertMalformed(string uri, string parameters)
        {
            RuleRequest.AssertOutcome(
                Constants.STATUS_INVALID,
                Constants.REASON_MALFORMED,
                RuleRequest.Run(RuleRequest.Evidence(
                    Options(uri, parameters))));
        }

        private static SigningOptions Options(string uri, string parameters)
        {
            return new SigningOptions
            {
                // A quoted string has a backslash before each backslash and
                // each quote.
                SignatureAgent = uri
                    .Replace("\\", "\\\\").Replace("\"", "\\\""),
                SignatureAgentHeaderParameters = parameters,
                SignatureAgentSignedParameters = parameters,
            };
        }
    }
}
