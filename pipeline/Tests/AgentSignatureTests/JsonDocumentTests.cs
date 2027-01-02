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

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// Which texts are read as the JSON of a key directory. Each build of
    /// the element has its own copy of System.Text.Json, and both must give
    /// the same answer.
    /// </summary>
    [TestClass]
    public class JsonDocumentTests
    {
        private const string Read = Constants.REASON_VERIFIED;
        private const string NotRead = Constants.REASON_DIRECTORY_UNAVAILABLE;

        /// <summary>
        /// The text around a directory that is valid.
        /// </summary>
        /// <param name="before">What comes before it.</param>
        /// <param name="after">What comes after it.</param>
        /// <param name="reason">The reason the request reads.</param>
        [TestMethod]
        [DataRow(" \r\n\t", "\t\n\r ", Read)]
        [DataRow("", "x", NotRead)]
        [DataRow("", "{}", NotRead)]
        [DataRow("", ",", NotRead)]
        [DataRow("", "]", NotRead)]
        [DataRow("", "//x", NotRead)]
        [DataRow("", "/*x*/", NotRead)]
        [DataRow("/*x*/", "", NotRead)]
        [DataRow("\u00A0", "", NotRead)]
        public void NothingButWhiteSpaceIsAroundADocument(
            string before,
            string after,
            string reason)
        {
            AssertReason(reason, before + Directory("", "") + after);
        }

        /// <summary>
        /// A member the element has no use for still has to be JSON.
        /// </summary>
        /// <param name="value">The member's value.</param>
        /// <param name="reason">The reason the request reads.</param>
        [TestMethod]
        [DataRow("null", Read)]
        [DataRow("true", Read)]
        [DataRow("-0", Read)]
        [DataRow("-1.5e+3", Read)]
        [DataRow("[ ]", Read)]
        [DataRow("[ 1 , { } , [ false ] ]", Read)]
        [DataRow("{ \"b\" : \"\\u00e9\\/\\\\\\\"\" }", Read)]
        [DataRow("\"\u00e9\u007f\"", Read)]
        [DataRow("[1,]", NotRead)]
        [DataRow("[,1]", NotRead)]
        [DataRow("[1,,2]", NotRead)]
        [DataRow("[1 2]", NotRead)]
        [DataRow("[1}", NotRead)]
        [DataRow("{\"b\":1,}", NotRead)]
        [DataRow("{\"b\" 1}", NotRead)]
        [DataRow("{\"b\"}", NotRead)]
        [DataRow("{b:1}", NotRead)]
        [DataRow("{'b':1}", NotRead)]
        [DataRow("'b'", NotRead)]
        [DataRow("\"\t\"", NotRead)]
        [DataRow("\"\\x\"", NotRead)]
        [DataRow("\"\\u00g0\"", NotRead)]
        [DataRow("\"\\ud83d\\ude00\"", Read)]
        [DataRow("\"\\ud83d\"", NotRead)]
        [DataRow("01", NotRead)]
        [DataRow("+1", NotRead)]
        [DataRow("1.", NotRead)]
        [DataRow(".5", NotRead)]
        [DataRow("1e", NotRead)]
        [DataRow("0x1", NotRead)]
        [DataRow("NaN", NotRead)]
        [DataRow("-Infinity", NotRead)]
        [DataRow("undefined", NotRead)]
        [DataRow("True", NotRead)]
        [DataRow("/*x*/1", NotRead)]
        [DataRow("", NotRead)]
        public void AMemberIsJson(string value, string reason)
        {
            AssertReason(reason, Directory("\"a\":" + value + ",", ""));
        }

        /// <summary>
        /// A comma after the last key, or after the last member, is not
        /// JSON.
        /// </summary>
        [TestMethod]
        public void ACommaAfterTheLastIsNotRead()
        {
            var valid = Directory("", "");
            AssertReason(NotRead, valid.Replace("]", ",]"));
            AssertReason(NotRead, valid.Replace("]}", "],}"));
        }

        /// <summary>
        /// A time too large for a 64 bit number is still a number, as far
        /// away as can be told, and does not cost the directory's keys.
        /// </summary>
        /// <param name="exp">The time.</param>
        [TestMethod]
        [DataRow("9223372036854775807")]
        [DataRow("9223372036854775808")]
        [DataRow("1000000000000000000000000000000")]
        [DataRow("1e30")]
        public void ATimePastTheRangeIsFarAway(string exp)
        {
            AssertReason(Read, Directory("", ",\"exp\":" + exp));
        }

        private static string Directory(string member, string keyMember)
        {
            var key = RequestSigner.PublicPart(Fixtures.Ed25519Key());
            return "{" + member + "\"keys\":[" +
                key.Substring(0, key.LastIndexOf('}')) + keyMember + "}]}";
        }

        private static void AssertReason(string reason, string body)
        {
            var data = RuleRequest.Run(
                RuleRequest.Evidence(new SigningOptions
                {
                    SignatureAgent = RuleRequest.AgentOrigin,
                    Created = RuleRequest.Now,
                    Expires = RuleRequest.Now.AddMinutes(5),
                }),
                new FakeResponse { Body = body });
            RuleRequest.AssertOutcome(
                reason == Read
                    ? Constants.STATUS_VERIFIED
                    : Constants.STATUS_UNVERIFIED,
                reason,
                data);
        }
    }
}
