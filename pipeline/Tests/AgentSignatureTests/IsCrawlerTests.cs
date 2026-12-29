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
using FiftyOne.Pipeline.AgentSignature.FlowElement;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.DerivedProperty;
using FiftyOne.Pipeline.DerivedProperty.FlowElements;
using FiftyOne.Pipeline.Engines.Configuration;
using FiftyOne.Pipeline.Engines.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The element sets IsCrawler in Device Detection's Element Data where
    /// a request carries a Web Bot Auth signature, being a Signature and a
    /// Signature-Input header with at least one signature tagged
    /// web-bot-auth, whether or not the signature checks out, and Human
    /// Confidence then gives Low through its rule for IsCrawler. The
    /// specification's 'Setting IsCrawler' section says which requests
    /// count.
    /// </summary>
    /// <remarks>
    /// Device Detection and IP Intelligence are stood in for by Flow
    /// Elements that add the values the shared Human Confidence case
    /// 'every check passes' gives, which is what a desktop Chrome browser
    /// that has run the JavaScript gets, so the built in Human Confidence
    /// script gives High for the request without a signature.
    /// </remarks>
    [TestClass]
    public class IsCrawlerTests
    {
        /// <summary>
        /// A desktop Chrome user agent, sent with every request so that
        /// nothing but the signature headers tells the requests apart.
        /// </summary>
        private const string DesktopChrome =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " +
            "AppleWebKit/537.36 (KHTML, like Gecko) " +
            "Chrome/143.0.0.0 Safari/537.36";

        private const string HumanConfidence = "HumanConfidence";

        private const string IsCrawler = "IsCrawler";

        /// <summary>
        /// Each outcome a request with a Web Bot Auth signature can reach,
        /// with how the test brings it about.
        /// </summary>
        public enum Outcome
        {
            /// <summary>The signature expired before the request.</summary>
            Invalid,
            /// <summary>The key directory answers with an error.</summary>
            Unverified,
            /// <summary>The key directory has not answered yet.</summary>
            Timeout,
            /// <summary>The signature checks out.</summary>
            Verified,
        }

        /// <summary>
        /// A desktop Chrome request with a Web Bot Auth signature gives
        /// IsCrawler True and HumanConfidence Low, whatever the outcome.
        /// </summary>
        /// <param name="outcome">The outcome the request reaches.</param>
        [TestMethod]
        [DataRow(Outcome.Invalid)]
        [DataRow(Outcome.Unverified)]
        [DataRow(Outcome.Timeout)]
        [DataRow(Outcome.Verified)]
        public void SignedDesktopChromeIsCrawlerAndLow(Outcome outcome)
        {
            using (var fixture = new Fixture(outcome))
            {
                var options = new SigningOptions();
                if (outcome == Outcome.Invalid)
                {
                    options.Expires = options.Created.AddSeconds(10);
                }
                var data = fixture.Process(Signed(options));

                Assert.AreEqual(
                    outcome.ToString(),
                    data.Get<IAgentSignatureData>().AgentSignature.Value,
                    "The request was expected to reach the outcome the " +
                    "test is for.");
                AssertCrawler(data, true);
                Assert.AreEqual("Low", Value(data, HumanConfidence));
            }
        }

        /// <summary>
        /// A desktop Chrome request with no signature headers leaves the
        /// device Element Data as Device Detection left it, and gives the
        /// same HumanConfidence as a Pipeline without the element.
        /// </summary>
        [TestMethod]
        public void UnsignedDesktopChromeIsUnchanged()
        {
            using (var with = new Fixture(Outcome.Verified))
            using (var without = new Fixture(
                Outcome.Verified, withElement: false))
            {
                var evidence = Plain();
                var data = with.Process(evidence);
                var reference = without.Process(evidence);

                Assert.AreEqual(
                    Constants.STATUS_ABSENT,
                    data.Get<IAgentSignatureData>().AgentSignature.Value);
                AssertUnchanged(data, with);
                Assert.AreEqual("High", Value(reference, HumanConfidence));
                Assert.AreEqual(
                    Value(reference, HumanConfidence),
                    Value(data, HumanConfidence));
            }
        }

        /// <summary>
        /// Requests that do not carry a Web Bot Auth signature leave
        /// IsCrawler as Device Detection set it.
        /// </summary>
        /// <param name="name">What the request carries.</param>
        [TestMethod]
        [DataRow("Signature alone")]
        [DataRow("Signature-Input alone")]
        [DataRow("Signature-Agent alone")]
        [DataRow("another tag")]
        [DataRow("the tag as a Token")]
        [DataRow("no tag")]
        [DataRow("unreadable Signature-Input")]
        [DataRow("tagged label not in Signature")]
        public void NoWebBotAuthSignatureIsUnchanged(string name)
        {
            using (var fixture = new Fixture(Outcome.Verified))
            {
                var data = fixture.Process(NotWebBotAuth(name));

                AssertUnchanged(data, fixture);
                Assert.AreEqual("High", Value(data, HumanConfidence));
            }
        }

        /// <summary>
        /// A request with an empty signature header carries no signature,
        /// whether or not the other header is there, so IsCrawler is as
        /// Device Detection set it.
        /// </summary>
        /// <param name="signature">
        /// The Signature, or null for the signed one.
        /// </param>
        /// <param name="input">
        /// The Signature-Input, or null for the signed one.
        /// </param>
        [TestMethod]
        [DataRow("", "")]
        [DataRow("", null)]
        [DataRow(null, "")]
        [DataRow(", ", ", ")]
        public void AnEmptySignatureHeaderIsUnchanged(
            string signature,
            string input)
        {
            using (var fixture = new Fixture(Outcome.Verified))
            {
                var evidence = Signed(new SigningOptions());
                evidence["header.signature"] =
                    signature ?? evidence["header.signature"];
                evidence["header.signature-input"] =
                    input ?? evidence["header.signature-input"];
                AssertUnchanged(fixture.Process(evidence), fixture);
            }
        }

        /// <summary>
        /// A Signature-Input member is a signature input only where its
        /// value is an Inner List, because section 4.1 of RFC 9421 has the
        /// value be the covered components as an Inner List with the
        /// signature's parameters on it, and section 5.2 of
        /// draft-ietf-webbotauth-httpsig-protocol-01 makes the tag one of
        /// those parameters. A bare item with the tag is not one, so it
        /// does not set IsCrawler.
        /// </summary>
        /// <param name="value">The value of the sig1 member.</param>
        /// <param name="expected">Whether IsCrawler is set.</param>
        [TestMethod]
        [DataRow("?1;tag=\"web-bot-auth\"", false)]
        [DataRow("(\"@authority\");created=1;tag=\"web-bot-auth\"", true)]
        [DataRow("(\"@authority\");created=1", false)]
        public void OnlyAnInnerListIsASignatureInput(
            string value,
            bool expected)
        {
            using (var fixture = new Fixture(Outcome.Verified))
            {
                var evidence = Signed(new SigningOptions());
                evidence["header.signature-input"] = "sig1=" + value;
                var data = fixture.Process(evidence);

                if (expected)
                {
                    AssertCrawler(data, true);
                }
                else
                {
                    AssertUnchanged(data, fixture);
                }
            }
        }

        /// <summary>
        /// A Signature member is the signature for its label only where its
        /// value is a Byte Sequence, because section 4.2 of RFC 9421 has the
        /// value be "a Byte Sequence containing the signature value for the
        /// message signature identified by the label". A member of another
        /// type leaves the tagged signature input with no signature, so it
        /// does not set IsCrawler.
        /// </summary>
        /// <param name="value">
        /// The value of the sig1 member, or null for the signed one.
        /// </param>
        /// <param name="expected">Whether IsCrawler is set.</param>
        [TestMethod]
        [DataRow(null, true)]
        [DataRow("?1", false)]
        [DataRow("abc", false)]
        public void OnlyAByteSequenceIsASignature(
            string value,
            bool expected)
        {
            using (var fixture = new Fixture(Outcome.Verified))
            {
                var evidence = Signed(new SigningOptions());
                if (value != null)
                {
                    evidence["header.signature"] = "sig1=" + value;
                }
                var data = fixture.Process(evidence);

                if (expected)
                {
                    AssertCrawler(data, true);
                }
                else
                {
                    AssertUnchanged(data, fixture);
                }
            }
        }

        /// <summary>
        /// Section 2 of RFC 9421 has each component identifier occur only
        /// once in a list of covered components, so a signature that lists
        /// one twice is malformed and reads Invalid. It is still a Web Bot
        /// Auth signature, so IsCrawler is set.
        /// </summary>
        /// <param name="first">The identifier.</param>
        /// <param name="second">
        /// The same, or null for one the signature covers already.
        /// </param>
        [TestMethod]
        [DataRow("\"@authority\"", null)]
        [DataRow("\"signature-agent\";key=\"sig\";req",
            "\"signature-agent\";req;key=\"sig\"")]
        public void RepeatedComponentIsMalformedAndCrawler(
            string first,
            string second)
        {
            using (var fixture = new Fixture(Outcome.Verified))
            {
                var options = new SigningOptions();
                options.ExtraComponents.Add(
                    new KeyValuePair<string, string>(first, "example.com"));
                if (second != null)
                {
                    options.ExtraComponents.Add(
                        new KeyValuePair<string, string>(
                            second, "example.com"));
                }
                var data = fixture.Process(Signed(options));

                var signature = data.Get<IAgentSignatureData>();
                Assert.AreEqual(
                    Constants.STATUS_INVALID,
                    signature.AgentSignature.Value);
                Assert.AreEqual(
                    Constants.REASON_MALFORMED,
                    signature.AgentSignatureReason.Value);
                AssertCrawler(data, true);
            }
        }

        /// <summary>
        /// A signature whose base is longer than the limit reads
        /// Unverified, with a reason that says so. One under the limit
        /// reads Verified.
        /// Either way IsCrawler is set.
        /// </summary>
        /// <param name="length">
        /// The length of the query, which two components hold.
        /// </param>
        /// <param name="status">The status expected.</param>
        /// <param name="reason">The reason expected.</param>
        [TestMethod]
        [DataRow(1000, Constants.STATUS_VERIFIED, Constants.REASON_VERIFIED)]
        [DataRow(
            40000,
            Constants.STATUS_UNVERIFIED,
            Constants.REASON_BASE_TOO_LARGE)]
        public void BaseOverTheLimitIsUnverifiedAndCrawler(
            int length,
            string status,
            string reason)
        {
            using (var fixture = new Fixture(Outcome.Verified))
            {
                var options = new SigningOptions();
                var query = new string('q', length);
                options.ExtraComponents.Add(
                    new KeyValuePair<string, string>(
                        "\"@query\"", "?" + query));
                options.ExtraComponents.Add(
                    new KeyValuePair<string, string>(
                        "\"@target-uri\"",
                        "https://example.com/p?" + query));
                var evidence = Signed(options);
                evidence["server.request-path"] = "/p";
                evidence["server.request-query"] = query;
                var data = fixture.Process(evidence);

                var signature = data.Get<IAgentSignatureData>();
                Assert.AreEqual(status, signature.AgentSignature.Value);
                Assert.AreEqual(reason, signature.AgentSignatureReason.Value);
                AssertCrawler(data, true);
            }
        }

        /// <summary>
        /// The limit covers every component, whatever its 'key'. The request
        /// reads Verified where the base is within the limit, and Unverified
        /// where it is over. Either way IsCrawler is set.
        /// </summary>
        /// <param name="over">
        /// How many characters each key has too many.
        /// </param>
        /// <param name="status">The status expected.</param>
        /// <param name="reason">The reason expected.</param>
        [TestMethod]
        [DataRow(0, Constants.STATUS_VERIFIED, Constants.REASON_VERIFIED)]
        [DataRow(
            1,
            Constants.STATUS_UNVERIFIED,
            Constants.REASON_BASE_TOO_LARGE)]
        public void ComponentsThatDifferInTheirKeyShareTheLimit(
            int over,
            string status,
            string reason)
        {
            const string value = "\"https://a.b\"";

            string[] Keys(int length) => new[]
            {
                "a" + new string('k', length),
                "b" + new string('k', length),
            };

            SigningOptions Covering(int length)
            {
                var options = new SigningOptions();
                foreach (var key in Keys(length))
                {
                    options.ExtraComponents.Add(
                        new KeyValuePair<string, string>(
                            "\"signature-agent\";key=\"" + key + "\"",
                            value));
                }
                return options;
            }

            int Size(int length) =>
                RequestSigner.Sign(Covering(length)).SignatureBase.Length;

            var room = (Constants.MAX_SIGNATURE_BASE_BYTES - Size(0)) /
                (Size(1) - Size(0));
            Assert.IsTrue(Size(room) <= Constants.MAX_SIGNATURE_BASE_BYTES);
            Assert.IsTrue(
                Size(room + 1) > Constants.MAX_SIGNATURE_BASE_BYTES);

            using (var fixture = new Fixture(Outcome.Verified))
            {
                var evidence = Signed(Covering(room + over));
                evidence["header.signature-agent"] += string.Concat(
                    Keys(room + over).Select(k => ", " + k + "=" + value));
                var data = fixture.Process(evidence);

                var signature = data.Get<IAgentSignatureData>();
                Assert.AreEqual(status, signature.AgentSignature.Value);
                Assert.AreEqual(reason, signature.AgentSignatureReason.Value);
                AssertCrawler(data, true);
            }
        }

        /// <summary>
        /// A signature that names an RSA key over the limit reads Invalid,
        /// and one that names a key at the limit reads Verified.
        /// Either way IsCrawler is set.
        /// </summary>
        /// <param name="fixture">The test key's fixture file.</param>
        /// <param name="keyId">The key's 'kid'.</param>
        /// <param name="status">The status expected.</param>
        /// <param name="reason">The reason expected.</param>
        [TestMethod]
        [DataRow("rsapss-8192.json", "rsa-8192",
            Constants.STATUS_VERIFIED, Constants.REASON_VERIFIED)]
        [DataRow("rsapss-8256.json", "rsa-8256",
            Constants.STATUS_INVALID, Constants.REASON_SIGNATURE_MISMATCH)]
        public void RsaKeyOverTheLimitIsInvalidAndCrawler(
            string fixture,
            string keyId,
            string status,
            string reason)
        {
            using (var fixtureData = new Fixture(Outcome.Verified))
            {
                var key = Fixtures.ReadText(fixture);
                fixtureData.Handler.AddDirectory(
                    Fixtures.SignatureAgentDirectoryUrl,
                    RequestSigner.PublicPart(key));
                var data = fixtureData.Process(Signed(new SigningOptions
                {
                    KeyJson = key,
                    KeyId = keyId,
                    Algorithm = "rsa-pss-sha512",
                }));

                var signature = data.Get<IAgentSignatureData>();
                Assert.AreEqual(status, signature.AgentSignature.Value);
                Assert.AreEqual(reason, signature.AgentSignatureReason.Value);
                AssertCrawler(data, true);
            }
        }

        /// <summary>
        /// A key directory whose response is signed with an RSA key over
        /// the limit is not used, so the request reads Unverified, and
        /// IsCrawler is still set.
        /// </summary>
        [TestMethod]
        public void ADirectorySignedWithAKeyOverTheLimitIsCrawler()
        {
            var small = Fixtures.ReadText("rsapss-8192.json");
            var input = "sig1=();alg=\"rsa-pss-sha512\";keyid=\"rsa-8256\";tag=\"" +
                Constants.TAG_DIRECTORY + "\"";
            var response = new FakeResponse
            {
                Body = "{\"keys\":[" +
                    RequestSigner.PublicPart(small) + "," +
                    RequestSigner.PublicPart(
                        Fixtures.ReadText("rsapss-8256.json")) + "]}",
                MediaType = Constants.DIRECTORY_MEDIA_TYPE,
            };
            response.Headers["Signature-Input"] = input;
            response.Headers["Signature"] = "sig1=:" +
                Convert.ToBase64String(RequestSigner.SignBytes(
                    Fixtures.ReadText("rsapss-8256.json"),
                    Encoding.ASCII.GetBytes("\"@signature-params\": " +
                        input.Substring("sig1=".Length)))) + ":";
            using (var fixture = new Fixture(Outcome.Verified))
            {
                fixture.Handler.Add(
                    Fixtures.SignatureAgentDirectoryUrl, response);
                var data = fixture.Process(Signed(new SigningOptions
                {
                    KeyJson = small,
                    KeyId = "rsa-8192",
                    Algorithm = "rsa-pss-sha512",
                }));

                var signature = data.Get<IAgentSignatureData>();
                Assert.AreEqual(
                    Constants.STATUS_UNVERIFIED,
                    signature.AgentSignature.Value);
                Assert.AreEqual(
                    Constants.REASON_DIRECTORY_UNAVAILABLE,
                    signature.AgentSignatureReason.Value);
                AssertCrawler(data, true);
            }
        }

        /// <summary>
        /// The Signature-Agent header does not matter, so one that cannot
        /// be read does not stop IsCrawler being set.
        /// </summary>
        [TestMethod]
        public void UnreadableSignatureAgentIsCrawler()
        {
            using (var fixture = new Fixture(Outcome.Verified))
            {
                var evidence = Signed(new SigningOptions());
                evidence["header.signature-agent"] = "(";
                var data = fixture.Process(evidence);

                Assert.AreEqual(
                    Constants.STATUS_INVALID,
                    data.Get<IAgentSignatureData>().AgentSignature.Value);
                AssertCrawler(data, true);
                Assert.AreEqual("Low", Value(data, HumanConfidence));
            }
        }

        /// <summary>
        /// A signature forwarded under the query prefix, where forwarded
        /// evidence is trusted, is read as the process reads it.
        /// </summary>
        [TestMethod]
        public void ForwardedSignatureIsCrawler()
        {
            using (var fixture = new Fixture(
                Outcome.Verified, trustForwarded: true))
            {
                var evidence = new Dictionary<string, object>
                {
                    { "header.user-agent", DesktopChrome },
                };
                foreach (var entry in Signed(new SigningOptions()))
                {
                    evidence[entry.Key.Replace("header.", "query.")] =
                        entry.Value;
                }
                var data = fixture.Process(evidence);

                Assert.AreEqual(
                    Constants.STATUS_VERIFIED,
                    data.Get<IAgentSignatureData>().AgentSignature.Value);
                AssertCrawler(data, true);
            }
        }

        /// <summary>
        /// Where forwarded evidence isn't trusted, a signature under the
        /// query prefix leaves IsCrawler as Device Detection set it.
        /// </summary>
        [TestMethod]
        public void PassedOnSignatureLeavesIsCrawler()
        {
            using (var fixture = new Fixture(Outcome.Verified))
            {
                var evidence = new Dictionary<string, object>
                {
                    { "header.user-agent", DesktopChrome },
                };
                foreach (var entry in Signed(new SigningOptions()))
                {
                    evidence[entry.Key.Replace("header.", "query.")] =
                        entry.Value;
                }
                var data = fixture.Process(evidence);

                Assert.AreEqual(
                    Constants.REASON_FORWARDED_NOT_TRUSTED,
                    data.Get<IAgentSignatureData>()
                        .AgentSignatureReason.Value);
                AssertCrawler(data, false);
            }
        }

        /// <summary>
        /// Without Device Detection in the Pipeline the element writes
        /// nothing for it, adds no error, and its own Properties read as
        /// they would anyway.
        /// </summary>
        [TestMethod]
        public void NoDeviceDetectionIsNoError()
        {
            using (var fixture = new Fixture(
                Outcome.Verified, withSources: false))
            {
                var data = fixture.Process(Signed(new SigningOptions()));

                Assert.AreEqual(0, data.Errors?.Count ?? 0);
                Assert.IsFalse(data.TryGetValue(
                    new Core.TypedMap.TypedKey<IElementData>("device"),
                    out _));
                Assert.AreEqual(
                    Constants.STATUS_VERIFIED,
                    data.Get<IAgentSignatureData>().AgentSignature.Value);
            }
        }

        /// <summary>
        /// With Device Detection loading its data lazily, the element waits
        /// for it to finish before setting IsCrawler, so the value Device
        /// Detection writes on another thread does not replace it.
        /// </summary>
        [TestMethod]
        public void LazyDeviceDetectionIsCrawler()
        {
            var deviceDetection = new SlowDeviceEngine(
                TimeSpan.FromMilliseconds(300));
            deviceDetection.SetLazyLoading(
                new LazyLoadingConfiguration(10000));
            using (var fixture = new Fixture(
                Outcome.Verified,
                withSources: false,
                deviceDetection: deviceDetection))
            {
                var data = fixture.Process(Signed(new SigningOptions()));
                ((IAspectData)data.Get("device")).ProcessTask.Wait();

                AssertCrawler(data, true);
            }
        }

        /// <summary>
        /// Where Device Detection loading lazily does not finish within its
        /// own timeout, the element writes nothing, because Device Detection
        /// may still be writing the same Element Data. The stand in is held
        /// until the value is read, so a write the element made would show.
        /// </summary>
        [TestMethod]
        public void LazyDeviceDetectionThatTimesOutIsNotWritten()
        {
            using (var gate = new ManualResetEventSlim(false))
            {
                var deviceDetection = new SlowDeviceEngine(
                    TimeSpan.Zero, gate);
                deviceDetection.SetLazyLoading(
                    new LazyLoadingConfiguration(50));
                using (var fixture = new Fixture(
                    Outcome.Verified,
                    withSources: false,
                    deviceDetection: deviceDetection))
                {
                    var data = fixture.Process(
                        Signed(new SigningOptions()));
                    var device = (SlowDeviceData)data.Get("device");

                    var written = device.Holds(IsCrawler);

                    gate.Set();
                    device.ProcessTask.Wait();
                    Assert.IsFalse(written, "the element wrote IsCrawler");
                }
            }
        }

        /// <summary>
        /// Where Device Detection loading lazily fails, the element writes
        /// nothing.
        /// </summary>
        [TestMethod]
        public void LazyDeviceDetectionThatFailsIsNotWritten()
        {
            var deviceDetection = new SlowDeviceEngine(
                TimeSpan.Zero, fails: true);
            deviceDetection.SetLazyLoading(new LazyLoadingConfiguration(5000));
            using (var fixture = new Fixture(
                Outcome.Verified,
                withSources: false,
                deviceDetection: deviceDetection))
            {
                var data = fixture.Process(Signed(new SigningOptions()));
                var device = (SlowDeviceData)data.Get("device");

                Assert.IsFalse(
                    device.Holds(IsCrawler), "the element wrote IsCrawler");
            }
        }

        /// <summary>
        /// Where the wait for Device Detection loading lazily is canceled,
        /// or its timeout is below -1, which is no timeout, the element
        /// writes nothing. The stand in is held until the value is read.
        /// </summary>
        [TestMethod]
        [DataRow("canceled")]
        [DataRow("timeout below -1")]
        public void LazyDeviceDetectionNotWaitedForIsNotWritten(string why)
        {
            using (var gate = new ManualResetEventSlim(false))
            using (var cancel = new CancellationTokenSource())
            {
                var deviceDetection = new SlowDeviceEngine(
                    TimeSpan.Zero, gate);
                if (why == "canceled")
                {
                    cancel.Cancel();
                    deviceDetection.SetLazyLoading(
                        new LazyLoadingConfiguration(10000, cancel.Token));
                }
                else
                {
                    deviceDetection.SetLazyLoading(
                        new LazyLoadingConfiguration(-2));
                }
                using (var fixture = new Fixture(
                    Outcome.Verified,
                    withSources: false,
                    deviceDetection: deviceDetection))
                {
                    var data = fixture.Process(
                        Signed(new SigningOptions()));
                    var device = (SlowDeviceData)data.Get("device");

                    var written = device.Holds(IsCrawler);

                    gate.Set();
                    try
                    {
                        device.ProcessTask.Wait();
                    }
                    catch (AggregateException)
                    {
                        // A canceled engine's task ends canceled.
                    }
                    Assert.IsFalse(written, why + ": the element wrote IsCrawler");
                }
            }
        }

        /// <summary>
        /// Device Detection's data that is aspect data but not loaded
        /// lazily is written at once, as any other device data is.
        /// </summary>
        [TestMethod]
        public void DeviceDetectionNotLoadingLazilyIsCrawler()
        {
            using (var fixture = new Fixture(
                Outcome.Verified,
                withSources: false,
                deviceDetection: new SlowDeviceEngine(TimeSpan.Zero)))
            {
                var data = fixture.Process(Signed(new SigningOptions()));

                AssertCrawler(data, true);
            }
        }

        private static Dictionary<string, object> Plain() =>
            new Dictionary<string, object>
            {
                { "header.user-agent", DesktopChrome },
                { "header.host", "example.com" },
                { "header.protocol", "https" },
            };

        private static Dictionary<string, object> Signed(
            SigningOptions options)
        {
            var signed = RequestSigner.Sign(options);
            var evidence = Plain();
            evidence["header.signature"] = signed.Signature;
            evidence["header.signature-input"] = signed.SignatureInput;
            if (signed.SignatureAgent != null)
            {
                evidence["header.signature-agent"] = signed.SignatureAgent;
            }
            return evidence;
        }

        private static Dictionary<string, object> NotWebBotAuth(string name)
        {
            var signed = RequestSigner.Sign(new SigningOptions());
            switch (name)
            {
                case "Signature alone":
                    var signature = Plain();
                    signature["header.signature"] = signed.Signature;
                    return signature;
                case "Signature-Input alone":
                    var input = Plain();
                    input["header.signature-input"] = signed.SignatureInput;
                    return input;
                case "Signature-Agent alone":
                    var agent = Plain();
                    agent["header.signature-agent"] = signed.SignatureAgent;
                    return agent;
                case "another tag":
                    return Signed(new SigningOptions { Tag = "other" });
                case "the tag as a Token":
                    return Signed(new SigningOptions { TagAsToken = true });
                case "no tag":
                    return Signed(new SigningOptions { Tag = null });
                case "unreadable Signature-Input":
                    var unreadable = Signed(new SigningOptions());
                    unreadable["header.signature-input"] =
                        signed.SignatureInput + ",(";
                    return unreadable;
                case "tagged label not in Signature":
                    var other = Signed(new SigningOptions());
                    other["header.signature"] = signed.Signature.Replace(
                        "sig1=", "sig2=");
                    return other;
                default:
                    throw new ArgumentOutOfRangeException(nameof(name));
            }
        }

        private static void AssertCrawler(IFlowData data, bool expected)
        {
            var value = (IAspectPropertyValue)data.Get("device")[IsCrawler];
            Assert.IsTrue(value.HasValue, value.NoValueMessage);
            Assert.AreEqual(expected, (bool)value.Value);
        }

        /// <summary>
        /// Every Property of the device Element Data still holds the value
        /// Device Detection added, the same instance, so nothing was
        /// written there.
        /// </summary>
        private static void AssertUnchanged(IFlowData data, Fixture fixture)
        {
            var device = data.Get("device");
            foreach (var value in fixture.DeviceValues)
            {
                Assert.AreSame(
                    value.Value,
                    device[value.Key],
                    "'" + value.Key + "' was expected to be the value " +
                    "Device Detection added.");
            }
        }

        private static object Value(IFlowData data, string name)
        {
            var value = (IAspectPropertyValue)data.Get(
                DerivedPropertyElement.DerivedElementDataKey)[name];
            Assert.IsTrue(value.HasValue, value.NoValueMessage);
            return value.Value;
        }

        /// <summary>
        /// A Pipeline of the stand ins for Device Detection and IP
        /// Intelligence, the element, and the built in Human Confidence
        /// script, with a key directory that answers as the outcome needs.
        /// </summary>
        private sealed class Fixture : IDisposable
        {
            private readonly FakeHttpHandler _handler = new FakeHttpHandler();
            private readonly HttpClient _httpClient;
            private readonly IPipeline _pipeline;
            private readonly Outcome _outcome;
            private readonly List<IFlowData> _data = new List<IFlowData>();

            /// <summary>
            /// The handler that serves the key directory, so that a test
            /// can serve keys other than the Ed25519 test key.
            /// </summary>
            public FakeHttpHandler Handler => _handler;

            /// <summary>
            /// The values the stand in for Device Detection adds, a new
            /// instance of each for every Fixture.
            /// </summary>
            public IReadOnlyDictionary<string, object> DeviceValues { get; } =
                new Dictionary<string, object>
                {
                    { "IsCrawler", new AspectPropertyValue<bool>(false) },
                    { "HasWebDriver", new AspectPropertyValue<bool>(false) },
                    { "IsHeadless", new AspectPropertyValue<bool>(false) },
                    { "IsVisible", new AspectPropertyValue<bool>(true) },
                    { "BrowserReleaseYear", new AspectPropertyValue<int>(2026) },
                    { "BrowserReleaseAge", new AspectPropertyValue<int>(1) },
                    { "BrowserPreviewYear", new AspectPropertyValue<int>(2026) },
                    { "BrowserPreviewAge", new AspectPropertyValue<int>(2) },
                };

            public Fixture(
                Outcome outcome,
                bool withElement = true,
                bool withSources = true,
                bool trustForwarded = false,
                IFlowElement deviceDetection = null)
            {
                _outcome = outcome;
                _httpClient = new HttpClient(_handler, false);
                if (outcome == Outcome.Unverified)
                {
                    _handler.AddStatus(
                        Fixtures.SignatureAgentDirectoryUrl,
                        HttpStatusCode.InternalServerError);
                }
                else
                {
                    _handler.AddDirectory(
                        Fixtures.SignatureAgentDirectoryUrl,
                        RequestSigner.PublicPart(Fixtures.Ed25519Key()));
                }
                if (outcome == Outcome.Timeout)
                {
                    _handler.Hold();
                }

                var builder = new PipelineBuilder(NullLoggerFactory.Instance);
                if (deviceDetection != null)
                {
                    builder.AddFlowElement(deviceDetection);
                }
                if (withSources)
                {
                    builder
                        .AddFlowElement(new SourceElement(
                            "device", DeviceValues))
                        .AddFlowElement(new SourceElement(
                            "ip",
                            new Dictionary<string, object>
                            {
                                { "HumanProbability",
                                    new AspectPropertyValue<int>(9) },
                                { "ConnectionType",
                                    new AspectPropertyValue<string>(
                                        "Broadband") },
                            }));
                }
                if (withElement)
                {
                    builder.AddFlowElement(
                        new AgentSignatureElementBuilder(
                            NullLoggerFactory.Instance)
                        .SetHttpClient(_httpClient)
                        .SetClock(() =>
                            DateTimeOffset.FromUnixTimeSeconds(1735689700))
                        .SetWaitBudget(TimeSpan.FromMilliseconds(
                            outcome == Outcome.Timeout ? 200 : 30000))
                        .SetTrustForwardedEvidence(trustForwarded)
                        .Build());
                }
                if (withSources)
                {
                    builder.AddFlowElement(
                        new DerivedPropertyElementBuilder(
                            NullLoggerFactory.Instance)
                        .AddScript(BuiltInScript.HumanConfidence)
                        .Build());
                }
                _pipeline = builder.SetAutoDisposeElements(true).Build();
            }

            public IFlowData Process(IDictionary<string, object> evidence)
            {
                var data = _pipeline.CreateFlowData();
                _data.Add(data);
                foreach (var entry in evidence)
                {
                    data.AddEvidence(entry.Key, entry.Value);
                }
                data.Process();
                return data;
            }

            public void Dispose()
            {
                if (_outcome == Outcome.Timeout)
                {
                    _handler.Release();
                }
                foreach (var data in _data)
                {
                    data.Dispose();
                }
                _pipeline.Dispose();
                _httpClient.Dispose();
                _handler.Dispose();
            }
        }
    }
}
