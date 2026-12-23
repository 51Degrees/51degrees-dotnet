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

using FiftyOne.Pipeline.AgentSignature.Verification;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The limits on the RSA keys a signature is checked with, at their
    /// edges.
    /// </summary>
    [TestClass]
    public class RsaKeyLimitTests
    {
        /// <summary>
        /// The exponent 65537, as a key holds it.
        /// </summary>
        private static readonly byte[] Exponent = { 1, 0, 1 };

        /// <summary>
        /// A modulus of the given number of bytes, whose first byte is the
        /// one given and whose other bytes are 0xFF. With no bytes, it is
        /// empty.
        /// </summary>
        private static byte[] Modulus(int bytes, byte first)
        {
            var modulus = new byte[bytes];
            for (var i = 1; i < bytes; i++)
            {
                modulus[i] = 0xFF;
            }
            if (bytes > 0)
            {
                modulus[0] = first;
            }
            return modulus;
        }

        /// <summary>
        /// The bit length counts from the first bit that is set, so leading
        /// zero bytes and bits are not counted.
        /// </summary>
        /// <param name="bytes">The number of bytes.</param>
        /// <param name="first">The first byte.</param>
        /// <param name="expected">The bit length expected.</param>
        [TestMethod]
        [DataRow(0, (byte)0, 0)]
        [DataRow(3, (byte)0, 16)]
        [DataRow(1024, (byte)0x80, 8192)]
        [DataRow(1025, (byte)0x01, 8193)]
        [DataRow(1032, (byte)0x40, 8255)]
        [DataRow(1032, (byte)0x80, 8256)]
        public void BitLengthCountsFromTheFirstBitSet(
            int bytes,
            byte first,
            int expected)
        {
            Assert.AreEqual(
                expected,
                SignatureVerifier.BitLength(Modulus(bytes, first)));
        }

        /// <summary>
        /// A value of only zero bytes has no bits set.
        /// </summary>
        [TestMethod]
        public void BitLengthOfZeroIsZero()
        {
            Assert.AreEqual(0, SignatureVerifier.BitLength(new byte[4]));
        }

        /// <summary>
        /// A modulus of 1 to 8192 bits is within the limit, counted without
        /// its leading zero bytes, and an empty, zero or longer one is not.
        /// </summary>
        /// <param name="bytes">The number of bytes.</param>
        /// <param name="first">The first byte.</param>
        /// <param name="usable">Whether the key is within the limits.</param>
        [TestMethod]
        [DataRow(1024, (byte)0x80, true)]
        [DataRow(1025, (byte)0x00, true)]
        [DataRow(1025, (byte)0x01, false)]
        [DataRow(1032, (byte)0x40, false)]
        [DataRow(1032, (byte)0x80, false)]
        [DataRow(0, (byte)0, false)]
        public void AModulusOverTheLimitIsNotUsable(
            int bytes,
            byte first,
            bool usable)
        {
            Assert.AreEqual(
                usable,
                SignatureVerifier.IsUsableRsaKey(
                    Modulus(bytes, first), Exponent));
        }

        /// <summary>
        /// A modulus of only zero bytes is not usable.
        /// </summary>
        [TestMethod]
        public void AZeroModulusIsNotUsable()
        {
            Assert.IsFalse(SignatureVerifier.IsUsableRsaKey(
                new byte[1024], Exponent));
        }

        /// <summary>
        /// An exponent of 1 to 4 bytes whose value is at least 2 is within
        /// the limits, leading zero bytes and all, and any other is not.
        /// </summary>
        /// <param name="exponent">The exponent.</param>
        /// <param name="usable">Whether the key is within the limits.</param>
        [TestMethod]
        [DataRow(new byte[] { 1, 0, 1 }, true)]
        [DataRow(new byte[] { 2 }, true)]
        [DataRow(new byte[] { 0, 0, 0, 3 }, true)]
        [DataRow(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, true)]
        [DataRow(new byte[] { 0, 0, 0, 0, 3 }, false)]
        [DataRow(new byte[] { 1, 0, 0, 0, 1 }, false)]
        [DataRow(new byte[] { 1 }, false)]
        [DataRow(new byte[] { 0 }, false)]
        [DataRow(new byte[0], false)]
        public void AnExponentOutsideTheLimitsIsNotUsable(
            byte[] exponent,
            bool usable)
        {
            Assert.AreEqual(
                usable,
                SignatureVerifier.IsUsableRsaKey(
                    Modulus(1024, 0x80), exponent));
        }
    }
}
