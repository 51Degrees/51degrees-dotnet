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
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The messages of the properties with no value, which are those the
    /// specification lists.
    /// </summary>
    [TestClass]
    public class NoValueMessageTests
    {
        /// <summary>
        /// A signature that lists one component twice breaks the standard,
        /// as headers that cannot be read do, and has their message.
        /// </summary>
        [TestMethod]
        public void ARepeatedComponentHasTheMessageOfUnreadableHeaders()
        {
            var options = new SigningOptions
            {
                SignatureAgent = RuleRequest.AgentOrigin,
            };
            options.ExtraComponents.Add(new KeyValuePair<string, string>(
                "\"@authority\"", "example.com"));
            var result = RuleRequest.Run(RuleRequest.Evidence(options));

            RuleRequest.AssertOutcome(
                Constants.STATUS_INVALID,
                Constants.REASON_MALFORMED,
                result);
            const string message = "The signature headers could not be read";
            Assert.AreEqual(
                message, result.AgentSignatureCreated.NoValueMessage);
            Assert.AreEqual(
                message, result.AgentSignatureExpires.NoValueMessage);
            Assert.AreEqual(
                message, result.AgentSignatureNonce.NoValueMessage);
        }

        /// <summary>
        /// A signature whose base passes the limit was read, so a property
        /// with no value is one the signature did not carry.
        /// </summary>
        [TestMethod]
        public void ABaseOverTheLimitHasTheMessageOfAnAbsentValue()
        {
            var path = "/" + new string(
                'a', Constants.MAX_SIGNATURE_BASE_BYTES);
            var options = new SigningOptions
            {
                SignatureAgent = RuleRequest.AgentOrigin,
            };
            options.ExtraComponents.Add(new KeyValuePair<string, string>(
                "\"@path\"", path));
            var evidence = RuleRequest.Evidence(options);
            evidence["server.request-path"] = path;
            var result = RuleRequest.Run(evidence);

            RuleRequest.AssertOutcome(
                Constants.STATUS_UNVERIFIED,
                Constants.REASON_BASE_TOO_LARGE,
                result);
            Assert.AreEqual(
                "The signature did not carry this information",
                result.AgentSignatureNonce.NoValueMessage);
        }
    }
}
