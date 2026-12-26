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

        private static SigningOptions Options(string uri, string parameters)
        {
            return new SigningOptions
            {
                // A backslash is written as two in a quoted string.
                SignatureAgent = uri.Replace("\\", "\\\\"),
                SignatureAgentHeaderParameters = parameters,
                SignatureAgentSignedParameters = parameters,
            };
        }
    }
}
