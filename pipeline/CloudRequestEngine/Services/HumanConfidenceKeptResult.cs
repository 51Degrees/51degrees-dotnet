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

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace FiftyOne.Pipeline.CloudRequestEngine.Services
{
    /// <summary>
    /// The kept result: a redeemed HumanConfidence and its source, made
    /// into text that only a server with the same License Key can read
    /// or make. A sealed result is redeemed once, so the server keeps
    /// what it redeemed in the browser and reads it back on later
    /// requests. The text holds the time it stops being valid and is
    /// tied to the User-Agent it was made for. It is encrypted, so the
    /// browser never sees the value, and authenticated, so the browser
    /// cannot change it.
    /// </summary>
    internal static class HumanConfidenceKeptResult
    {
        private const byte VERSION = 1;
        private const int IV_LENGTH = 16;
        private const int MAC_LENGTH = 32;
        private const int AGENT_LENGTH = 8;

        private static readonly string[] VALUES = { "High", "Medium", "Low" };
        private static readonly string[] SOURCES = { "Passive", "Active" };

        /// <summary>
        /// Make the kept result, or null where the value or the source
        /// is not one this package knows.
        /// </summary>
        internal static string Seal(
            string licenseKey,
            string value,
            string source,
            string userAgent,
            DateTimeOffset expires)
        {
            var valueIndex = Array.IndexOf(VALUES, value);
            var sourceIndex = Array.IndexOf(SOURCES, source);
            if (string.IsNullOrWhiteSpace(licenseKey) ||
                valueIndex < 0 || sourceIndex < 0)
            {
                return null;
            }
            var plain = new byte[1 + 8 + 1 + 1 + AGENT_LENGTH];
            plain[0] = VERSION;
            var seconds = expires.ToUnixTimeSeconds();
            for (var i = 0; i < 8; i++)
            {
                plain[1 + i] = (byte)(seconds >> (8 * (7 - i)));
            }
            plain[9] = (byte)valueIndex;
            plain[10] = (byte)sourceIndex;
            Array.Copy(AgentHash(userAgent), 0, plain, 11, AGENT_LENGTH);

            byte[] iv;
            byte[] cipher;
            using (var aes = Aes.Create())
            {
                aes.Key = Key(licenseKey, "encrypt");
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.GenerateIV();
                iv = aes.IV;
                using (var encryptor = aes.CreateEncryptor())
                {
                    cipher = encryptor.TransformFinalBlock(
                        plain, 0, plain.Length);
                }
            }
            var body = new byte[iv.Length + cipher.Length];
            Array.Copy(iv, body, iv.Length);
            Array.Copy(cipher, 0, body, iv.Length, cipher.Length);
            var mac = Mac(licenseKey, body);
            var all = new byte[body.Length + mac.Length];
            Array.Copy(body, all, body.Length);
            Array.Copy(mac, 0, all, body.Length, mac.Length);
            return Convert.ToBase64String(all)
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        /// <summary>
        /// Read a kept result. False where the text was not made with
        /// this License Key, was changed, has run out, or was made for
        /// another User-Agent.
        /// </summary>
        internal static bool TryOpen(
            string licenseKey,
            string text,
            string userAgent,
            DateTimeOffset now,
            out string value,
            out string source)
        {
            value = null;
            source = null;
            if (string.IsNullOrWhiteSpace(licenseKey) ||
                string.IsNullOrEmpty(text) || text.Length > 512)
            {
                return false;
            }
            byte[] all;
            try
            {
                var padded = text.Replace('-', '+').Replace('_', '/');
                padded = padded.PadRight(
                    padded.Length + (4 - padded.Length % 4) % 4, '=');
                all = Convert.FromBase64String(padded);
            }
            catch (FormatException)
            {
                return false;
            }
            var bodyLength = all.Length - MAC_LENGTH;
            if (bodyLength <= IV_LENGTH ||
                (bodyLength - IV_LENGTH) % 16 != 0)
            {
                return false;
            }
            var body = new byte[bodyLength];
            Array.Copy(all, body, bodyLength);
            var expected = Mac(licenseKey, body);
            var different = 0;
            for (var i = 0; i < MAC_LENGTH; i++)
            {
                different |= expected[i] ^ all[bodyLength + i];
            }
            if (different != 0)
            {
                return false;
            }
            byte[] plain;
            try
            {
                using (var aes = Aes.Create())
                {
                    aes.Key = Key(licenseKey, "encrypt");
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    var iv = new byte[IV_LENGTH];
                    Array.Copy(body, iv, IV_LENGTH);
                    aes.IV = iv;
                    using (var decryptor = aes.CreateDecryptor())
                    {
                        plain = decryptor.TransformFinalBlock(
                            body, IV_LENGTH, bodyLength - IV_LENGTH);
                    }
                }
            }
            catch (CryptographicException)
            {
                return false;
            }
            if (plain.Length != 1 + 8 + 1 + 1 + AGENT_LENGTH ||
                plain[0] != VERSION ||
                plain[9] >= VALUES.Length ||
                plain[10] >= SOURCES.Length)
            {
                return false;
            }
            long seconds = 0;
            for (var i = 0; i < 8; i++)
            {
                seconds = (seconds << 8) | plain[1 + i];
            }
            if (now.ToUnixTimeSeconds() >= seconds)
            {
                return false;
            }
            var agent = AgentHash(userAgent);
            for (var i = 0; i < AGENT_LENGTH; i++)
            {
                if (plain[11 + i] != agent[i])
                {
                    return false;
                }
            }
            value = VALUES[plain[9]];
            source = SOURCES[plain[10]];
            return true;
        }

        private static byte[] Key(string licenseKey, string purpose)
        {
            using (var hmac = new HMACSHA256(
                Encoding.UTF8.GetBytes(licenseKey.Trim())))
            {
                return hmac.ComputeHash(Encoding.UTF8.GetBytes(
                    "51Degrees kept result 1 " + purpose));
            }
        }

        private static byte[] Mac(string licenseKey, byte[] body)
        {
            using (var hmac = new HMACSHA256(Key(licenseKey, "authenticate")))
            {
                return hmac.ComputeHash(body);
            }
        }

        private static byte[] AgentHash(string userAgent)
        {
            using (var sha = SHA256.Create())
            {
                return sha.ComputeHash(
                    Encoding.UTF8.GetBytes(userAgent ?? string.Empty));
            }
        }
    }
}
