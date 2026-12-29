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
using FiftyOne.Pipeline.AgentSignature.Keys;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.AgentSignature.Verification;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Text;
using System.Text.Json;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// Which keys of a key directory a signature is checked with. Every
    /// signature here is good, so only the key's own text decides.
    /// </summary>
    [TestClass]
    public class KeyRuleTests
    {
        private const string Name = "the-key";

        /// <summary>
        /// The values of 'kty' and 'crv' are case-sensitive, and an Ed25519
        /// key names its curve. A key that does not is no key the signature
        /// can be checked with, and the algorithm is still reported.
        /// </summary>
        /// <param name="kty">The key type.</param>
        /// <param name="crv">
        /// The curve, with its member name, or nothing.
        /// </param>
        /// <param name="status">The status expected.</param>
        /// <param name="reason">The reason expected.</param>
        [TestMethod]
        [DataRow("OKP", ",\"crv\":\"Ed25519\"",
            Constants.STATUS_VERIFIED, Constants.REASON_VERIFIED)]
        [DataRow("OKP", "",
            Constants.STATUS_INVALID, Constants.REASON_SIGNATURE_MISMATCH)]
        [DataRow("OKP", ",\"crv\":\"\"",
            Constants.STATUS_INVALID, Constants.REASON_SIGNATURE_MISMATCH)]
        [DataRow("OKP", ",\"crv\":\"ed25519\"",
            Constants.STATUS_INVALID, Constants.REASON_SIGNATURE_MISMATCH)]
        [DataRow("OKP", ",\"crv\":\"ED25519\"",
            Constants.STATUS_INVALID, Constants.REASON_SIGNATURE_MISMATCH)]
        [DataRow("okp", ",\"crv\":\"Ed25519\"",
            Constants.STATUS_INVALID, Constants.REASON_SIGNATURE_MISMATCH)]
        [DataRow("EC", ",\"crv\":\"Ed25519\",\"alg\":\"EdDSA\"",
            Constants.STATUS_INVALID, Constants.REASON_SIGNATURE_MISMATCH)]
        public void AnEd25519KeyNamesItsTypeAndCurve(
            string kty,
            string crv,
            string status,
            string reason)
        {
            var result = Run(
                Fixtures.Ed25519Key(),
                "ed25519",
                "{\"kty\":\"" + kty + "\"" + crv + ",\"x\":\"" +
                    Member(Fixtures.Ed25519Key(), "x") + "\"");
            RuleRequest.AssertOutcome(status, reason, result);
            Assert.AreEqual(
                "ed25519", result.AgentSignatureAlgorithm.Value);
        }

        /// <summary>
        /// The type of an RSA key is case-sensitive, and its modulus has no
        /// zero byte in front, as RFC 7518 section 6.3.1.1 sets.
        /// </summary>
        /// <param name="kty">The key type.</param>
        /// <param name="zeros">
        /// How many zero bytes to put in front of the modulus.
        /// </param>
        /// <param name="status">The status expected.</param>
        /// <param name="reason">The reason expected.</param>
        [TestMethod]
        [DataRow("RSA", 0,
            Constants.STATUS_VERIFIED, Constants.REASON_VERIFIED)]
        [DataRow("RSA", 1,
            Constants.STATUS_INVALID, Constants.REASON_SIGNATURE_MISMATCH)]
        [DataRow("RSA", 3,
            Constants.STATUS_INVALID, Constants.REASON_SIGNATURE_MISMATCH)]
        [DataRow("rsa", 0,
            Constants.STATUS_INVALID, Constants.REASON_SIGNATURE_MISMATCH)]
        public void AnRsaKeyNamesItsTypeAndHasNoZeroInFront(
            string kty,
            int zeros,
            string status,
            string reason)
        {
            var modulus = Decode(Member(Fixtures.RsaKey(), "n"));
            var padded = new byte[modulus.Length + zeros];
            modulus.CopyTo(padded, zeros);
            var result = Run(
                Fixtures.RsaKey(),
                "rsa-pss-sha512",
                "{\"kty\":\"" + kty + "\",\"n\":\"" +
                    Encode(padded) + "\",\"e\":\"" +
                    Member(Fixtures.RsaKey(), "e") + "\"");
            RuleRequest.AssertOutcome(status, reason, result);
            Assert.AreEqual(
                "rsa-pss-sha512", result.AgentSignatureAlgorithm.Value);
        }

        /// <summary>
        /// The same for a P-256 key. The key, the text, and the signature
        /// are the example of RFC 7515 Appendix A.3, whose signature is of
        /// the kind the element checks, being ECDSA with P-256 and SHA-256
        /// and with R and S side by side. So the test makes no key, which
        /// .NET Framework has no curve to make one with before 4.7.
        /// </summary>
        /// <param name="kty">The key type.</param>
        /// <param name="crv">
        /// The curve, with its member name, or nothing.
        /// </param>
        /// <param name="good">Whether the signature checks out.</param>
        [TestMethod]
        [DataRow("EC", ",\"crv\":\"P-256\"", true)]
        [DataRow("EC", "", false)]
        [DataRow("EC", ",\"crv\":\"p-256\"", false)]
        [DataRow("EC", ",\"crv\":\"P-384\"", false)]
        [DataRow("ec", ",\"crv\":\"P-256\"", false)]
        [DataRow("OKP", ",\"crv\":\"P-256\"", false)]
        public void AP256KeyNamesItsTypeAndCurve(
            string kty,
            string crv,
            bool good)
        {
            const string x = "f83OJ3D2xF1Bg8vub9tLe1gHMzV76e8Tus9uPHvRVEU";
            const string y = "x_FEzRu9m36HLN_tue659LNpXW6pCyStikYjKIWI5a0";
            const string text =
                "eyJhbGciOiJFUzI1NiJ9" +
                "." +
                "eyJpc3MiOiJqb2UiLA0KICJleHAiOjEzMDA4MTkzODAsDQogImh0dHA6" +
                "Ly9leGFtcGxlLmNvbS9pc19yb290Ijp0cnVlfQ";
            const string signature =
                "DtEhU3ljbEg8L38VWAfUAqOyKAM6-Xx-F4GawxaepmXFCgfTjDxw5djx" +
                "La8ISlSApmWQxfKTUJqPP3-Kg6NU1Q";
            Assert.IsTrue(KeyDirectory.TryParse(
                "{\"keys\":[{\"kty\":\"" + kty + "\"" + crv +
                    ",\"kid\":\"" + Name + "\",\"x\":\"" + x +
                    "\",\"y\":\"" + y + "\"}]}",
                out var directory));
            Assert.AreEqual(good, SignatureVerifier.Verify(
                Constants.ALGORITHM_ECDSA_P256_SHA256,
                directory.FindKey(Name),
                Encoding.ASCII.GetBytes(text),
                Decode(signature)));
        }

        /// <summary>
        /// A curve that is P-256 but for its case is not another algorithm.
        /// The key cannot be read, so the signature did not check out. A
        /// curve the element does not verify with is still another
        /// algorithm.
        /// </summary>
        /// <param name="crv">The curve.</param>
        /// <param name="named">The 'alg' of the signature, or null.</param>
        /// <param name="status">The status expected.</param>
        /// <param name="reason">The reason expected.</param>
        /// <param name="reported">The algorithm reported.</param>
        [TestMethod]
        [DataRow("p-256", "ecdsa-p256-sha256", Constants.STATUS_INVALID,
            Constants.REASON_SIGNATURE_MISMATCH, "ecdsa-p256-sha256")]
        [DataRow("p-256", null, Constants.STATUS_INVALID,
            Constants.REASON_SIGNATURE_MISMATCH, "ecdsa-p256-sha256")]
        [DataRow("P-384", "ecdsa-p256-sha256", Constants.STATUS_UNVERIFIED,
            Constants.REASON_UNSUPPORTED_ALGORITHM, "ecdsa-p256-sha256")]
        [DataRow("P-384", null, Constants.STATUS_UNVERIFIED,
            Constants.REASON_UNSUPPORTED_ALGORITHM, "p-384")]
        [DataRow("p-256", "ed25519", Constants.STATUS_UNVERIFIED,
            Constants.REASON_UNSUPPORTED_ALGORITHM, "ed25519")]
        public void ACurveInAnotherCaseIsNotAnotherAlgorithm(
            string crv,
            string named,
            string status,
            string reason,
            string reported)
        {
            var coordinate = Encode(new byte[32]);
            var result = Run(
                Fixtures.Ed25519Key(),
                named,
                "{\"kty\":\"EC\",\"crv\":\"" + crv + "\",\"x\":\"" +
                    coordinate + "\",\"y\":\"" + coordinate + "\"");
            RuleRequest.AssertOutcome(status, reason, result);
            Assert.AreEqual(reported, result.AgentSignatureAlgorithm.Value);
        }

        private static IAgentSignatureData Run(
            string keyJson,
            string algorithm,
            string published)
        {
            return RuleRequest.Run(
                RuleRequest.Evidence(new SigningOptions
                {
                    SignatureAgent = RuleRequest.AgentOrigin,
                    KeyJson = keyJson,
                    KeyId = Name,
                    Algorithm = algorithm,
                }),
                new FakeResponse
                {
                    Body = "{\"keys\":[" + published + ",\"kid\":\"" +
                        Name + "\"}]}",
                });
        }

        private static string Member(string keyJson, string name)
        {
            using (var document = JsonDocument.Parse(keyJson))
            {
                return document.RootElement.GetProperty(name).GetString();
            }
        }

        private static byte[] Decode(string text)
        {
            Assert.IsTrue(Base64Url.TryDecode(text, out var value));
            return value;
        }

        private static string Encode(byte[] value)
        {
            return Convert.ToBase64String(value)
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
    }
}
