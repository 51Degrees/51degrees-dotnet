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
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// How the members and parameters of the signature headers are read.
    /// </summary>
    [TestClass]
    public class HeaderReadTests
    {
        /// <summary>
        /// A 'Signature-Agent' in the bare quoted string form has no
        /// members, so a component that names one cannot be rebuilt, also
        /// where another component covers the whole header.
        /// </summary>
        [TestMethod]
        public void TheBareQuotedStringFormHasNoMembers()
        {
            var evidence = Evidence(1);
            evidence["header.signature-agent"] =
                "\"" + RuleRequest.AgentOrigin + "\"";
            evidence["header.signature-input"] =
                evidence["header.signature-input"].Replace(
                    "\"signature-agent\"",
                    "\"signature-agent\" \"signature-agent\"");
            RuleRequest.AssertOutcome(
                Constants.STATUS_UNVERIFIED,
                Constants.REASON_COMPONENT_UNAVAILABLE,
                RuleRequest.Run(evidence));
        }

        /// <summary>
        /// A repeated key takes the last value and keeps the place of the
        /// first, as RFC 8941 sections 4.2.2 and 4.2.3.2 have it.
        /// </summary>
        /// <param name="count">How many different keys there are.</param>
        /// <param name="repeated">The one that is repeated.</param>
        [TestMethod]
        [DataRow(1, 0)]
        [DataRow(3, 1)]
        [DataRow(8, 0)]
        [DataRow(8, 7)]
        [DataRow(9, 0)]
        [DataRow(9, 8)]
        [DataRow(10, 9)]
        [DataRow(100, 0)]
        [DataRow(100, 57)]
        [DataRow(100, 99)]
        public void ARepeatedKeyTakesTheLastValueInTheFirstPlace(
            int count,
            int repeated)
        {
            var sent = Enumerable.Range(0, count)
                .Select(i => $"k{i}={i}")
                .Concat(new[] { $"k{repeated}=1000", $"k{repeated}=2000" })
                .ToList();
            var expected = Enumerable.Range(0, count)
                .Select(i => $"k{i}={(i == repeated ? 2000 : i)}")
                .ToList();

            Assert.IsTrue(StructuredFieldParser.TryParseDictionary(
                string.Join(", ", sent), out var members));
            Assert.AreEqual(
                string.Join(", ", expected),
                StructuredFieldSerializer.Serialize(members));
            Assert.AreEqual(count, members.Count);
            for (var i = 0; i < count; i++)
            {
                Assert.IsTrue(members.TryGetValue("k" + i, out var member));
                Assert.AreSame(members.Members[i].Value, member);
            }
            Assert.IsFalse(members.TryGetValue("k", out _));

            Assert.IsTrue(StructuredFieldParser.TryParseItem(
                "a;" + string.Join(";", sent), out var item));
            Assert.AreEqual(
                "a;" + string.Join(";", expected),
                StructuredFieldSerializer.Serialize(item));
        }

        /// <summary>
        /// A request whose signature covers the first member of its
        /// 'Signature-Agent'.
        /// </summary>
        private static Dictionary<string, string> Evidence(int members) =>
            new Dictionary<string, string>
            {
                { "header.host", "example.com" },
                { "header.protocol", "https" },
                { "header.signature-agent", string.Join(
                    ", ",
                    Enumerable.Range(0, members).Select(i =>
                        "k" + i + "=\"" + RuleRequest.AgentOrigin + "\"")) },
                { "header.signature-input",
                    "sig=(\"@authority\" \"signature-agent\";key=\"k0\")" +
                    ";created=" + RuleRequest.Now.ToUnixTimeSeconds() +
                    ";expires=" +
                    RuleRequest.Now.AddMinutes(5).ToUnixTimeSeconds() +
                    ";keyid=\"none\";tag=\"web-bot-auth\"" },
                { "header.signature", "sig=:AAAA:" },
            };
    }
}
