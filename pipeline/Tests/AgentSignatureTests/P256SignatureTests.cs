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
using FiftyOne.Pipeline.AgentSignature.Verification;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Math;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;
#if STANDARD_TESTS == false
using System.Security.Cryptography;
#endif

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The check of an ECDSA signature with P-256 and SHA-256, which the
    /// .NET Standard build makes with BouncyCastle and the other build with
    /// the base library. Both give the answers here.
    /// </summary>
    /// <remarks>
    /// The first key is the one of RFC 7515 Appendix A.3, with the text and
    /// the signature there. The private keys of the other two are the
    /// numbers 379 and 49350, the first whose public key has an x that
    /// starts with a zero byte, and an x and a y that both do. Their
    /// signatures are of the text 'text'. No test makes a key or a
    /// signature.
    /// </remarks>
    [TestClass]
    public class P256SignatureTests
    {
        private const string Name = "the-key";

        private static readonly BigInteger P = new BigInteger(
            "ffffffff00000001000000000000000000000000ffffffffffffffffffffffff",
            16);

        private static readonly BigInteger N = new BigInteger(
            "ffffffff00000000ffffffffffffffffbce6faada7179e84f3b9cac2fc632551",
            16);

        private static readonly Sample Published = new Sample(
            "f83OJ3D2xF1Bg8vub9tLe1gHMzV76e8Tus9uPHvRVEU",
            "x_FEzRu9m36HLN_tue659LNpXW6pCyStikYjKIWI5a0",
            "eyJhbGciOiJFUzI1NiJ9" +
                "." +
                "eyJpc3MiOiJqb2UiLA0KICJleHAiOjEzMDA4MTkzODAsDQogImh0dHA6" +
                "Ly9leGFtcGxlLmNvbS9pc19yb290Ijp0cnVlfQ",
            "DtEhU3ljbEg8L38VWAfUAqOyKAM6-Xx-F4GawxaepmXFCgfTjDxw5djx" +
                "La8ISlSApmWQxfKTUJqPP3-Kg6NU1Q");

        private static readonly Sample ZeroX = new Sample(
            "AFVDiUrz0A7X10Cr29dclrBod7eH219w7qeLkKjXwAo",
            "u0yFo9jqKe-q-iRAaRLdhNWxTcMr9lbvbGvVil2UP5I",
            "text",
            "4faO6uRCDIdabXYg_0uG0Pwx5drrY2EeXwWDA8rOBMBXPYIvDHlKirkge0zE" +
                "KcF1WutsGFw-uUV6RYN1jgVImw");

        private static readonly Sample ZeroXAndY = new Sample(
            "ACBiT32ylIIMMaIbEKJujhkFPYFHR6b3oOiRa-IpmbU",
            "AOon8vj6IRHZ23OPzZzn6Se6US8g_p8MWqQJnBvYUAI",
            "text",
            "CRheupBpD71jyR9OqOAmBXhPXyaeTjry-4CkBnYR3LNMxys455-BbDOAAlda" +
                "LO_kOCwNE_kp1J44pi3yzzNDTQ");

        /// <summary>
        /// A signature is the 32 bytes of r and the 32 bytes of s, and each
        /// is a number from 1 to the order of the curve less 1.
        /// </summary>
        /// <param name="form">What the signature is.</param>
        /// <param name="good">Whether it checks out.</param>
        [TestMethod]
        [DataRow("as signed", true)]
        [DataRow("n less s", true)]
        [DataRow("r and s swapped", false)]
        [DataRow("0 bytes", false)]
        [DataRow("1 byte", false)]
        [DataRow("32 bytes", false)]
        [DataRow("63 bytes", false)]
        [DataRow("65 bytes", false)]
        [DataRow("66 bytes", false)]
        [DataRow("128 bytes", false)]
        [DataRow("33 bytes each", false)]
        [DataRow("DER", false)]
        [DataRow("r is 0", false)]
        [DataRow("s is 0", false)]
        [DataRow("both are 0", false)]
        [DataRow("r is n", false)]
        [DataRow("s is n", false)]
        [DataRow("r is all ones", false)]
        [DataRow("s is all ones", false)]
        public void ASignatureIsRAndSOf32Bytes(string form, bool good)
        {
            var r = Published.Signature.Take(32).ToArray();
            var s = Published.Signature.Skip(32).ToArray();
            Assert.AreEqual(good, Verify(
                Published.X, Published.Y, Published.Text, Form(form, r, s)));
        }

        /// <summary>
        /// A key is a point on the curve, and x and y are written with as
        /// many bytes as each other.
        /// </summary>
        /// <param name="form">What the coordinates are.</param>
        [TestMethod]
        [DataRow("y off the curve")]
        [DataRow("both are 0")]
        [DataRow("both are all ones")]
        [DataRow("both are empty")]
        [DataRow("x and p")]
        [DataRow("x has a zero byte in front")]
        [DataRow("both are cut to 31 bytes")]
        public void AKeyThatIsNoPointIsNotUsed(string form)
        {
            var x = Published.X;
            var y = Published.Y;
            switch (form)
            {
                case "y off the curve":
                    y = (byte[])y.Clone();
                    y[31] ^= 1;
                    break;
                case "both are 0":
                    x = y = new byte[32];
                    break;
                case "both are all ones":
                    x = y = Ones();
                    break;
                case "both are empty":
                    x = y = new byte[0];
                    break;
                case "x and p":
                    x = Bytes(P.Add(new BigInteger(1, x)), 33);
                    y = Padded(y, 1);
                    break;
                case "x has a zero byte in front":
                    x = Padded(x, 1);
                    break;
                default:
                    x = x.Take(31).ToArray();
                    y = y.Take(31).ToArray();
                    break;
            }
            Assert.IsFalse(Verify(
                x, y, Published.Text, Published.Signature));
        }

        /// <summary>
        /// A coordinate that starts with a zero byte is written with it.
        /// </summary>
        [TestMethod]
        public void ACoordinateKeepsItsZeroByte()
        {
            Assert.IsTrue(Verify(
                ZeroX.X, ZeroX.Y, ZeroX.Text, ZeroX.Signature));
            Assert.IsFalse(Verify(
                ZeroX.X.Skip(1).ToArray(),
                ZeroX.Y,
                ZeroX.Text,
                ZeroX.Signature));
        }

        /// <summary>
        /// Where x and y both have zero bytes in front, or both lack the
        /// one they start with, BouncyCastle reads the number they write.
        /// In the other build the base library decides, and it is not the
        /// same on every operating system.
        /// </summary>
        /// <param name="form">What the coordinates are.</param>
        [TestMethod]
        [DataRow("1 zero byte in front")]
        [DataRow("34 zero bytes in front")]
        [DataRow("without the zero byte they start with")]
        public void CoordinatesOfOneLengthAreNumbers(string form)
        {
            var sample = Published;
            byte[] x, y;
            if (form == "without the zero byte they start with")
            {
                sample = ZeroXAndY;
                x = sample.X.Skip(1).ToArray();
                y = sample.Y.Skip(1).ToArray();
            }
            else
            {
                var zeros = form == "1 zero byte in front" ? 1 : 34;
                x = Padded(sample.X, zeros);
                y = Padded(sample.Y, zeros);
            }
            Assert.IsTrue(Verify(
                sample.X, sample.Y, sample.Text, sample.Signature));
#if STANDARD_TESTS
            const bool expected = true;
#else
            var expected = BaseLibrary(x, y, sample);
#endif
            Assert.AreEqual(
                expected, Verify(x, y, sample.Text, sample.Signature));
        }

        /// <summary>
        /// The library that finds a point off the curve is the one that
        /// makes the check, which is BouncyCastle in the .NET Standard build
        /// alone.
        /// </summary>
        [TestMethod]
        public void TheBuildUsesItsOwnLibrary()
        {
            var y = (byte[])Published.Y.Clone();
            y[31] ^= 1;
            var thread = Environment.CurrentManagedThreadId;
            var sources = new List<string>();
            EventHandler<FirstChanceExceptionEventArgs> seen = (_, e) =>
            {
                if (Environment.CurrentManagedThreadId == thread)
                {
                    sources.Add(e.Exception.Source);
                }
            };
            AppDomain.CurrentDomain.FirstChanceException += seen;
            try
            {
                Assert.IsFalse(Verify(
                    Published.X, y, Published.Text, Published.Signature));
            }
            finally
            {
                AppDomain.CurrentDomain.FirstChanceException -= seen;
            }
            Assert.AreNotEqual(0, sources.Count);
#if STANDARD_TESTS
            const bool expected = true;
#else
            const bool expected = false;
#endif
            Assert.AreEqual(
                expected,
                sources.Contains("BouncyCastle.Cryptography"),
                string.Join(", ", sources));
        }

        private static byte[] Form(string form, byte[] r, byte[] s)
        {
            var both = Join(r, s);
            switch (form)
            {
                case "as signed":
                    return both;
                case "n less s":
                    return Join(
                        r, Bytes(N.Subtract(new BigInteger(1, s)), 32));
                case "r and s swapped":
                    return Join(s, r);
                case "33 bytes each":
                    return Join(Padded(r, 1), Padded(s, 1));
                case "DER":
                    return StandardDsaEncoding.Instance.Encode(
                        N, new BigInteger(1, r), new BigInteger(1, s));
                case "r is 0":
                    return Join(new byte[32], s);
                case "s is 0":
                    return Join(r, new byte[32]);
                case "both are 0":
                    return new byte[64];
                case "r is n":
                    return Join(Bytes(N, 32), s);
                case "s is n":
                    return Join(r, Bytes(N, 32));
                case "r is all ones":
                    return Join(Ones(), s);
                case "s is all ones":
                    return Join(r, Ones());
                default:
                    // The signature cut to a length, or with zeros after it.
                    return Join(both, new byte[128])
                        .Take(int.Parse(
                            form.Split(' ')[0],
                            System.Globalization.CultureInfo.InvariantCulture))
                        .ToArray();
            }
        }

        private static bool Verify(
            byte[] x,
            byte[] y,
            string text,
            byte[] signature)
        {
            Assert.IsTrue(KeyDirectory.TryParse(
                "{\"keys\":[{\"kty\":\"EC\",\"crv\":\"P-256\",\"kid\":\"" +
                    Name + "\",\"x\":\"" + Encode(x) + "\",\"y\":\"" +
                    Encode(y) + "\"}]}",
                out var directory));
            var key = directory.FindKey(Name);
            Assert.IsNotNull(key);
            return SignatureVerifier.Verify(
                Constants.ALGORITHM_ECDSA_P256_SHA256,
                key,
                Encoding.ASCII.GetBytes(text),
                signature);
        }

#if STANDARD_TESTS == false
        private static bool BaseLibrary(byte[] x, byte[] y, Sample sample)
        {
            try
            {
                using (var ecdsa = ECDsa.Create(new ECParameters
                {
                    Curve = ECCurve.NamedCurves.nistP256,
                    Q = new ECPoint { X = x, Y = y },
                }))
                {
                    return ecdsa.VerifyData(
                        Encoding.ASCII.GetBytes(sample.Text),
                        sample.Signature,
                        HashAlgorithmName.SHA256);
                }
            }
            catch (CryptographicException)
            {
                return false;
            }
        }
#endif

        private static byte[] Ones() =>
            Enumerable.Repeat((byte)0xFF, 32).ToArray();

        private static byte[] Join(byte[] first, byte[] second) =>
            first.Concat(second).ToArray();

        private static byte[] Padded(byte[] value, int zeros) =>
            Join(new byte[zeros], value);

        private static byte[] Bytes(BigInteger value, int length)
        {
            var bytes = value.ToByteArrayUnsigned();
            return Padded(bytes, length - bytes.Length);
        }

        private static string Encode(byte[] value) =>
            Convert.ToBase64String(value)
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private static byte[] Decode(string value) =>
            Convert.FromBase64String(
                value.Replace('-', '+').Replace('_', '/') +
                    new string('=', (4 - value.Length % 4) % 4));

        private sealed class Sample
        {
            public Sample(string x, string y, string text, string signature)
            {
                X = Decode(x);
                Y = Decode(y);
                Text = text;
                Signature = Decode(signature);
            }

            public byte[] X { get; }

            public byte[] Y { get; }

            public string Text { get; }

            public byte[] Signature { get; }
        }
    }
}
