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
using FiftyOne.Pipeline.AgentSignature.Verification;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Org.BouncyCastle.Crypto.Agreement;
using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests.Standard
{
    /// <summary>
    /// The build .NET Framework loads builds the RSA public key it checks
    /// a signature with once for each key, and keeps it with the key, so a
    /// later signature that names the same cached key reuses it.
    /// </summary>
    [TestClass]
    public class RsaKeyCacheTests
    {
        /// <summary>
        /// How many times each test checks a signature.
        /// </summary>
        private const int Checks = 3;

        /// <summary>
        /// Every check of a signature made with the 8192 bit test key
        /// passes, and the key is built once for all of them.
        /// </summary>
        [TestMethod]
        public void AnRsaKeyIsBuiltOnceForEveryCheck()
        {
            var keyJson = Fixtures.ReadText("rsapss-8192.json");
            var key = ReadKey(RequestSigner.PublicPart(keyJson));
            var content = Encoding.ASCII.GetBytes("a signature base");
            var signature = RequestSigner.SignBytes(keyJson, content);

            for (var i = 0; i < Checks; i++)
            {
                Assert.IsTrue(
                    SignatureVerifier.Verify(
                        Constants.ALGORITHM_RSA_PSS_SHA512,
                        key,
                        content,
                        signature),
                    "Check " + (i + 1) + " should pass.");
            }
            Assert.AreEqual(1, key.RsaPublicKeyBuilds);
        }

        /// <summary>
        /// A key outside the limits fails every check, and is also read
        /// only once.
        /// </summary>
        [TestMethod]
        public void AnRsaKeyOutsideTheLimitsIsReadOnce()
        {
            var keyJson = Fixtures.ReadText("rsapss-8192.json");
            var key = ReadKey(RequestSigner.PublicPart(keyJson, "e", ""));
            var content = Encoding.ASCII.GetBytes("a signature base");
            var signature = RequestSigner.SignBytes(keyJson, content);

            for (var i = 0; i < Checks; i++)
            {
                Assert.IsFalse(
                    SignatureVerifier.Verify(
                        Constants.ALGORITHM_RSA_PSS_SHA512,
                        key,
                        content,
                        signature),
                    "Check " + (i + 1) + " should fail.");
            }
            Assert.AreEqual(1, key.RsaPublicKeyBuilds);
        }

        /// <summary>
        /// A directory gives the same key each time it is asked for one.
        /// </summary>
        [TestMethod]
        public void ADirectoryGivesTheSameKeyEachTime()
        {
            var body = "{\"keys\":[" + RequestSigner.PublicPart(
                Fixtures.ReadText("rsapss-8192.json")) + "]}";
            Assert.IsTrue(KeyDirectory.TryParse(body, out var directory));

            Assert.AreSame(
                directory.FindKey("rsa-8192"),
                directory.FindKey("rsa-8192"));
        }

        /// <summary>
        /// Eight checks that reach a new key at once build it once, and
        /// each check passes.
        /// </summary>
        [TestMethod]
        public void AKeyIsBuiltOnceUnderConcurrentFirstChecks()
        {
            const int threads = 8;
            var keyJson = Fixtures.ReadText("rsapss-8192.json");
            var key = ReadKey(RequestSigner.PublicPart(keyJson));
            var content = Encoding.ASCII.GetBytes("a signature base");
            var signature = RequestSigner.SignBytes(keyJson, content);
            var passed = 0;
            using (var start = new Barrier(threads))
            {
                var checks = new Task[threads];
                for (var i = 0; i < threads; i++)
                {
                    checks[i] = Task.Factory.StartNew(() =>
                    {
                        start.SignalAndWait();
                        if (SignatureVerifier.Verify(
                            Constants.ALGORITHM_RSA_PSS_SHA512,
                            key,
                            content,
                            signature))
                        {
                            Interlocked.Increment(ref passed);
                        }
                    }, TaskCreationOptions.LongRunning);
                }
                Task.WaitAll(checks);
            }
            Assert.AreEqual(threads, passed);
            Assert.AreEqual(1, key.RsaPublicKeyBuilds);
        }

        /// <summary>
        /// A key within the limits that BouncyCastle refuses, for an even
        /// exponent or a modulus that is prime, fails every check and is
        /// also read only once.
        /// </summary>
        /// <param name="kind">Which key.</param>
        [TestMethod]
        [DataRow("an even exponent")]
        [DataRow("a prime modulus")]
        public void AKeyBouncyCastleRefusesIsReadOnce(string kind)
        {
            var keyJson = Fixtures.ReadText("rsapss-8192.json");
            var served = kind == "an even exponent"
                ? RequestSigner.PublicPart(keyJson, "e", "AQAA")
                // A prime of 2048 bits, the shortest modulus that is read.
                : RequestSigner.PublicPart(keyJson, "n", Base64Url(
                    DHStandardGroups.rfc3526_2048.P.ToByteArrayUnsigned()));
            var key = ReadKey(served);
            var content = Encoding.ASCII.GetBytes("a signature base");
            var signature = RequestSigner.SignBytes(keyJson, content);

            for (var i = 0; i < Checks; i++)
            {
                Assert.IsFalse(
                    SignatureVerifier.Verify(
                        Constants.ALGORITHM_RSA_PSS_SHA512,
                        key,
                        content,
                        signature),
                    "Check " + (i + 1) + " should fail.");
            }
            Assert.AreEqual(1, key.RsaPublicKeyBuilds);
        }

        /// <summary>
        /// The key directory cache gives each lookup of a fetched directory
        /// the same key, so checks made through two lookups build it once,
        /// and the directory is fetched once.
        /// </summary>
        [TestMethod]
        public void ACachedDirectoryKeepsItsBuiltKey()
        {
            const string keysUrl = "https://directory.example/keys.json";
            var keyJson = Fixtures.ReadText("rsapss-8192.json");
            var content = Encoding.ASCII.GetBytes("a signature base");
            var signature = RequestSigner.SignBytes(keyJson, content);
            var now = DateTimeOffset.FromUnixTimeSeconds(1735689700);
            using (var handler = new FakeHttpHandler())
            using (var httpClient = new HttpClient(handler, false))
            {
                handler.Add(keysUrl, new FakeResponse
                {
                    Body = "{\"keys\":[" + RequestSigner.PublicPart(keyJson) + "]}",
                    MediaType = "application/json",
                });
                var fetcher = new DirectoryFetcher(
                    httpClient,
                    NullLogger.Instance,
                    () => now,
                    Constants.DEFAULT_MAX_RESPONSE_BYTES);
                using (var cache = new DirectoryCache(
                    fetcher,
                    () => now,
                    Constants.DEFAULT_CACHE_SIZE,
                    TimeSpan.FromMinutes(10),
                    TimeSpan.FromMinutes(5),
                    TimeSpan.FromSeconds(10),
                    TimeSpan.FromSeconds(10),
                    1))
                {
                    Assert.IsTrue(SignatureAgentEntry.TryParse(
                        "agent1=\"" + keysUrl + "\";type=jwks_uri",
                        true,
                        out var agents));
                    JsonWebKey first = null;
                    for (var i = 0; i < Checks; i++)
                    {
                        Assert.AreEqual(
                            DirectoryLookupOutcome.Resolved,
                            cache.Lookup(
                                agents[0], CancellationToken.None, out var entry));
                        var key = entry.Directory.FindKey("rsa-8192");
                        first = first ?? key;
                        Assert.AreSame(first, key);
                        Assert.IsTrue(SignatureVerifier.Verify(
                            Constants.ALGORITHM_RSA_PSS_SHA512,
                            key,
                            content,
                            signature));
                    }
                    Assert.AreEqual(1, cache.FetchCount);
                    Assert.AreEqual(1, first.RsaPublicKeyBuilds);
                }
            }
        }

        private static string Base64Url(byte[] value) =>
            Convert.ToBase64String(value)
                .TrimEnd('=').Replace('+', '-').Replace('/', '_');

        /// <summary>
        /// Read one key from its JSON.
        /// </summary>
        private static JsonWebKey ReadKey(string keyJson)
        {
            Assert.IsTrue(JsonReader.TryParseObject(keyJson, out var source));
            var key = JsonWebKey.Parse(source);
            Assert.IsNotNull(key);
            return key;
        }
    }
}
