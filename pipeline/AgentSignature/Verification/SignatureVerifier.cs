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

using FiftyOne.Pipeline.AgentSignature.Keys;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
#if NETSTANDARD2_0
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.EC;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Utilities;
#endif
using System;
using System.Security.Cryptography;

namespace FiftyOne.Pipeline.AgentSignature.Verification
{
    /// <summary>
    /// The algorithm a signature is to be checked with, together with
    /// whether this element can check it.
    /// </summary>
    internal sealed class AlgorithmResolution
    {
        /// <summary>
        /// The name to report through the AgentSignatureAlgorithm property.
        /// This is the RFC 9421 registry name when one was settled on, and
        /// otherwise whatever the signature or the key said.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// True when this element verifies signatures made with the
        /// algorithm.
        /// </summary>
        public bool Supported { get; }

        /// <summary>
        /// Construct a resolution.
        /// </summary>
        /// <param name="name">The algorithm name to report.</param>
        /// <param name="supported">
        /// True when this element verifies the algorithm.
        /// </param>
        public AlgorithmResolution(string name, bool supported)
        {
            Name = name;
            Supported = supported;
        }
    }

    /// <summary>
    /// Checks a signature against a public key.
    /// </summary>
    /// <remarks>
    /// Ed25519 is not in the .NET base library, so it comes from
    /// BouncyCastle. ECDSA and RSA-PSS use the base library, apart from in
    /// the netstandard2.0 build, which uses BouncyCastle for them too. That
    /// is because RSA.Create() on .NET Framework cannot verify PSS padding,
    /// and .NET Framework has a type for a curve only from 4.7.
    /// </remarks>
    internal static class SignatureVerifier
    {
        /// <summary>
        /// The bytes that x and y of a P-256 key, and r and s of a
        /// signature, have each.
        /// </summary>
        private const int P256_BYTES = 32;

        /// <summary>
        /// Settle which algorithm a signature is to be checked with.
        /// </summary>
        /// <param name="key">The key from the agent's directory.</param>
        /// <param name="signatureAlgorithm">
        /// The 'alg' signature parameter, which is optional and holds an
        /// RFC 9421 registry name.
        /// </param>
        /// <returns>
        /// The algorithm settled on, or an unsupported resolution when the
        /// key and the signature disagree, when neither says which
        /// algorithm to use, or when the algorithm is one this element does
        /// not verify.
        /// </returns>
        public static AlgorithmResolution ResolveAlgorithm(
            JsonWebKey key,
            string signatureAlgorithm)
        {
            var fromKey = FromKey(key);
            var fromSignature = string.IsNullOrEmpty(signatureAlgorithm)
                ? null
                : signatureAlgorithm.ToLowerInvariant();

            if (fromKey != null &&
                fromSignature != null &&
                string.Equals(
                    fromKey, fromSignature, StringComparison.Ordinal)
                    == false)
            {
                // The key says one thing and the signature says another, so
                // there is nothing safe to check with.
                return new AlgorithmResolution(fromSignature, false);
            }

            var chosen = fromSignature ?? fromKey;
            if (chosen == null)
            {
                return new AlgorithmResolution(
                    key?.Algorithm ?? key?.KeyType ?? string.Empty, false);
            }
            return new AlgorithmResolution(chosen, IsSupported(chosen));
        }

        /// <summary>
        /// Answer whether this element verifies signatures made with the
        /// named algorithm.
        /// </summary>
        /// <param name="algorithm">The RFC 9421 registry name.</param>
        /// <returns>True when the algorithm is one of the three.</returns>
        public static bool IsSupported(string algorithm)
        {
            return string.Equals(
                    algorithm, Constants.ALGORITHM_ED25519,
                    StringComparison.Ordinal) ||
                string.Equals(
                    algorithm, Constants.ALGORITHM_RSA_PSS_SHA512,
                    StringComparison.Ordinal) ||
                string.Equals(
                    algorithm, Constants.ALGORITHM_ECDSA_P256_SHA256,
                    StringComparison.Ordinal);
        }

        /// <summary>
        /// Check a signature against a key.
        /// </summary>
        /// <param name="algorithm">
        /// The RFC 9421 registry name of the algorithm.
        /// </param>
        /// <param name="key">The public key.</param>
        /// <param name="signatureBase">
        /// The bytes that were signed, being the ASCII of the signature
        /// base.
        /// </param>
        /// <param name="signature">The signature bytes.</param>
        /// <returns>
        /// True when the signature checks out. False for any failure,
        /// including a key this element cannot read, because a signature
        /// that cannot be checked has not been checked.
        /// </returns>
        public static bool Verify(
            string algorithm,
            JsonWebKey key,
            byte[] signatureBase,
            byte[] signature)
        {
            if (key == null || signatureBase == null || signature == null)
            {
                return false;
            }
            try
            {
                switch (algorithm)
                {
                    case Constants.ALGORITHM_ED25519:
                        return VerifyEd25519(key, signatureBase, signature);
                    case Constants.ALGORITHM_RSA_PSS_SHA512:
                        return VerifyRsaPss(key, signatureBase, signature);
                    case Constants.ALGORITHM_ECDSA_P256_SHA256:
                        return VerifyEcdsa(key, signatureBase, signature);
                    default:
                        return false;
                }
            }
            catch (CryptographicException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (NotSupportedException)
            {
                return false;
            }
            catch (CryptoException)
            {
                // BouncyCastle's report of a signature it cannot read, such
                // as one longer than the key.
                return false;
            }
        }

        /// <summary>
        /// The curve of a key the element does not verify with, or null
        /// where the key names none. An empty name is none.
        /// </summary>
        private static string OtherCurve(JsonWebKey key)
        {
            return string.IsNullOrEmpty(key.Curve)
                ? null
                : key.Curve.ToLowerInvariant();
        }

        private static string FromKey(JsonWebKey key)
        {
            if (key == null)
            {
                return null;
            }
            // A key that names its own algorithm does so in the JOSE names
            // that RFC 7518 and RFC 8037 register, which are not the
            // RFC 9421 registry names the signature uses.
            if (string.IsNullOrEmpty(key.Algorithm) == false)
            {
                switch (key.Algorithm.ToUpperInvariant())
                {
                    case "EDDSA":
                        return Constants.ALGORITHM_ED25519;
                    case "PS512":
                        return Constants.ALGORITHM_RSA_PSS_SHA512;
                    case "ES256":
                        return Constants.ALGORITHM_ECDSA_P256_SHA256;
                    case "HS256":
                        return Constants.ALGORITHM_HMAC_SHA256;
                    default:
                        // A JOSE algorithm with no RFC 9421 equivalent this
                        // element verifies. Report it as it was written.
                        return key.Algorithm.ToLowerInvariant();
                }
            }
            switch (key.KeyType)
            {
                case "OKP":
                    return string.Equals(
                        key.Curve, "Ed25519", StringComparison.Ordinal)
                        ? Constants.ALGORITHM_ED25519
                        : OtherCurve(key);
                case "EC":
                    // A P-256 in another case names no other algorithm. It
                    // is a key that cannot be read, which IsOfType finds as
                    // the signature is checked.
                    return string.Equals(
                        key.Curve, "P-256", StringComparison.OrdinalIgnoreCase)
                        ? Constants.ALGORITHM_ECDSA_P256_SHA256
                        : OtherCurve(key);
                case "oct":
                    // A shared secret, which the Web Bot Auth protocol
                    // forbids for signing requests.
                    return Constants.ALGORITHM_HMAC_SHA256;
                default:
                    // An RSA key on its own does not say which of the RSA
                    // algorithms it is for, so the signature has to.
                    return null;
            }
        }

        /// <summary>
        /// Whether a key has the type, and the curve where the type has one,
        /// that an algorithm needs. RFC 7517 section 4.1 and RFC 7518
        /// section 6.2.1.1 make both names case-sensitive, and RFC 8037
        /// section 2 has an Ed25519 key always name its curve.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <param name="type">The 'kty' needed.</param>
        /// <param name="curve">
        /// The 'crv' needed, or null where the type has none.
        /// </param>
        /// <returns>True where the key has them.</returns>
        private static bool IsOfType(
            JsonWebKey key,
            string type,
            string curve)
        {
            return string.Equals(
                    key.KeyType, type, StringComparison.Ordinal) &&
                (curve == null || string.Equals(
                    key.Curve, curve, StringComparison.Ordinal));
        }

        private static bool VerifyEd25519(
            JsonWebKey key,
            byte[] signatureBase,
            byte[] signature)
        {
            if (IsOfType(key, "OKP", "Ed25519") == false ||
                Base64Url.TryDecode(key.X, out var publicKey) == false ||
                publicKey.Length != Ed25519PublicKeyParameters.KeySize)
            {
                return false;
            }
            var parameters = new Ed25519PublicKeyParameters(publicKey, 0);
            var signer = new Ed25519Signer();
            signer.Init(false, parameters);
            signer.BlockUpdate(signatureBase, 0, signatureBase.Length);
            return signer.VerifySignature(signature);
        }

#if NETSTANDARD2_0
        /// <summary>
        /// Build the RSA public key BouncyCastle checks a signature with, or
        /// null where the key is outside the limits or BouncyCastle refuses
        /// it. The key keeps what this returns, as
        /// <see cref="JsonWebKey.RsaPublicKey"/>.
        /// </summary>
        /// <param name="key">The key from the directory.</param>
        /// <returns>The public key, or null.</returns>
        internal static RsaKeyParameters BuildRsaPublicKey(JsonWebKey key)
        {
            if (IsOfType(key, "RSA", null) == false ||
                Base64Url.TryDecode(key.Modulus, out var modulus) == false ||
                Base64Url.TryDecode(key.Exponent, out var exponent) == false ||
                IsUsableRsaKey(modulus, exponent) == false)
            {
                return null;
            }
            try
            {
                // The setting applies to this thread, while the key is made.
                return Properties.WithThreadProperty(
                    Properties.RsaMaxMRTests,
                    "0",
                    () => new RsaKeyParameters(
                        false,
                        new BigInteger(1, modulus),
                        new BigInteger(1, exponent)));
            }
            catch (ArgumentException)
            {
                // BouncyCastle refuses some keys, such as one with an even
                // modulus. The refusal is kept as a null key.
                return null;
            }
        }
#endif

        private static bool VerifyRsaPss(
            JsonWebKey key,
            byte[] signatureBase,
            byte[] signature)
        {
#if NETSTANDARD2_0
            // .NET Framework loads this build, and there RSA.Create() gives
            // RSACryptoServiceProvider, which cannot verify PSS padding.
            // RFC 9421 section 3.3.1 specifies SHA-512 for both the hash and
            // MGF1, and a salt of 64 bytes, the length of the hash.
            var publicKey = key.RsaPublicKey;
            if (publicKey == null)
            {
                return false;
            }
            var digest = new Sha512Digest();
            var signer = new PssSigner(
                new RsaEngine(), digest, digest.GetDigestSize());
            signer.Init(false, publicKey);
            signer.BlockUpdate(signatureBase, 0, signatureBase.Length);
            return signer.VerifySignature(signature);
#else
            if (IsOfType(key, "RSA", null) == false ||
                Base64Url.TryDecode(key.Modulus, out var modulus) == false ||
                Base64Url.TryDecode(key.Exponent, out var exponent) == false ||
                IsUsableRsaKey(modulus, exponent) == false)
            {
                return false;
            }
            using (var rsa = RSA.Create())
            {
                rsa.ImportParameters(new RSAParameters
                {
                    Modulus = modulus,
                    Exponent = exponent,
                });
                // RFC 9421 section 3.3.1 specifies a salt the same length
                // as the hash, which is what .NET uses for PSS.
                return rsa.VerifyData(
                    signatureBase,
                    signature,
                    HashAlgorithmName.SHA512,
                    RSASignaturePadding.Pss);
            }
#endif
        }

        /// <summary>
        /// Whether an RSA key is within the limits a signature is checked
        /// with: a modulus of <see cref="Constants.MIN_RSA_MODULUS_BITS"/> to
        /// <see cref="Constants.MAX_RSA_MODULUS_BITS"/> bits with no zero
        /// byte in front, and an exponent of 1 to
        /// <see cref="Constants.MAX_RSA_EXPONENT_BYTES"/> bytes with an odd
        /// value from 3 to 2^31 - 1.
        /// </summary>
        /// <param name="modulus">The modulus, most significant byte
        /// first.</param>
        /// <param name="exponent">The exponent, most significant byte
        /// first.</param>
        /// <returns>True where the key is within the limits.</returns>
        internal static bool IsUsableRsaKey(byte[] modulus, byte[] exponent)
        {
            var bits = BitLength(modulus);
            var exponentBits = BitLength(exponent);
            // RFC 7518 section 6.3.1.1 has a modulus take no more bytes than
            // it needs, so one with a zero byte in front is not read.
            return modulus.Length > 0 &&
                modulus[0] != 0 &&
                bits >= Constants.MIN_RSA_MODULUS_BITS &&
                bits <= Constants.MAX_RSA_MODULUS_BITS &&
                exponent.Length > 0 &&
                exponent.Length <= Constants.MAX_RSA_EXPONENT_BYTES &&
                (exponent[exponent.Length - 1] & 1) == 1 &&
                exponentBits > 1 &&
                exponentBits <= Constants.MAX_RSA_EXPONENT_BITS;
        }

        /// <summary>
        /// The number of bits in a big-endian unsigned integer, without its
        /// leading zero bits.
        /// </summary>
        /// <param name="value">The integer, most significant byte
        /// first.</param>
        /// <returns>The number of bits, or 0 where the value is
        /// zero or empty.</returns>
        internal static int BitLength(byte[] value)
        {
            for (var i = 0; i < value.Length; i++)
            {
                if (value[i] != 0)
                {
                    var bits = (value.Length - i - 1) * 8;
                    for (var top = value[i]; top != 0; top >>= 1)
                    {
                        bits++;
                    }
                    return bits;
                }
            }
            return 0;
        }

        private static bool VerifyEcdsa(
            JsonWebKey key,
            byte[] signatureBase,
            byte[] signature)
        {
            if (IsOfType(key, "EC", "P-256") == false ||
                Base64Url.TryDecode(key.X, out var x) == false ||
                Base64Url.TryDecode(key.Y, out var y) == false)
            {
                return false;
            }
            // RFC 7518 sections 6.2.1.2 and 6.2.1.3 have each coordinate be
            // the full size for the curve.
            if (x.Length != P256_BYTES || y.Length != P256_BYTES)
            {
                return false;
            }
#if NETSTANDARD2_0
            // RFC 9421 section 3.3.4 puts r and s side by side, 32 bytes
            // each.
            if (signature.Length != 2 * P256_BYTES)
            {
                return false;
            }
            var curve = new ECDomainParameters(
                CustomNamedCurves.GetByName("P-256"));
            // An ArgumentException here or below is BouncyCastle's report of
            // a point that is not on the curve.
            var point = curve.Curve.CreatePoint(
                new BigInteger(1, x), new BigInteger(1, y));
            var signer = new ECDsaSigner();
            signer.Init(false, new ECPublicKeyParameters(point, curve));
            var digest = new Sha256Digest();
            digest.BlockUpdate(signatureBase, 0, signatureBase.Length);
            var hash = new byte[digest.GetDigestSize()];
            digest.DoFinal(hash, 0);
            return signer.VerifySignature(
                hash,
                new BigInteger(1, signature, 0, P256_BYTES),
                new BigInteger(1, signature, P256_BYTES, P256_BYTES));
#else
            var parameters = new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = x, Y = y },
            };
            using (var ecdsa = ECDsa.Create())
            {
                if (ecdsa == null)
                {
                    return false;
                }
                ecdsa.ImportParameters(parameters);
                // RFC 9421 section 3.3.4 puts r and s side by side, which is
                // the format .NET expects by default.
                return ecdsa.VerifyData(
                    signatureBase, signature, HashAlgorithmName.SHA256);
            }
#endif
        }
    }
}
