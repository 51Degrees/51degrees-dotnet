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

using FiftyOne.Pipeline.AgentSignature.Data;
using FiftyOne.Pipeline.AgentSignature.FlowElement;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Threading;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// How long a key directory, an agent card, or a failed fetch is kept is
    /// measured on a clock that setting the system time does not move. The
    /// 'created' and 'expires' of a signature are compared with the system
    /// time.
    /// </summary>
    [TestClass]
    public class KeptTimeTests
    {
        private const string Directory = "directory";
        private const string KeySet = "key set";
        private const string Card = "card";
        private const string CardWithKeys = "card with keys";

        private static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);
        private static readonly TimeSpan FailureLifetime =
            TimeSpan.FromMinutes(5);
        private static readonly TimeSpan Moment = TimeSpan.FromSeconds(1);

        /// <summary>
        /// A failed fetch is tried again after its normal time, wherever the
        /// system clock has been set to.
        /// </summary>
        /// <param name="document">What the request names.</param>
        /// <param name="hours">How far the system clock is set.</param>
        [TestMethod]
        [DataRow(Directory, -1)]
        [DataRow(Directory, 1)]
        [DataRow(KeySet, -1)]
        [DataRow(KeySet, 1)]
        [DataRow(Card, -1)]
        [DataRow(Card, 1)]
        public void AFailureIsFetchedAgainAfterItsTime(
            string document,
            int hours)
        {
            using (var run = new Requests(document))
            {
                run.Fail();
                run.AssertUnavailable(1);

                run.SystemTime += TimeSpan.FromHours(hours);
                run.AssertUnavailable(1);
                run.Pass(FailureLifetime - Moment);
                run.AssertUnavailable(1);
                run.Pass(Moment);
                run.AssertUnavailable(2);
            }
        }

        /// <summary>
        /// A document that was read is used for its lifetime with no second
        /// fetch, wherever the system clock has been set to.
        /// </summary>
        /// <param name="document">What the request names.</param>
        /// <param name="hours">How far the system clock is set.</param>
        [TestMethod]
        [DataRow(Directory, -48)]
        [DataRow(Directory, 48)]
        [DataRow(KeySet, -48)]
        [DataRow(KeySet, 48)]
        [DataRow(Card, -48)]
        [DataRow(Card, 48)]
        [DataRow(CardWithKeys, -48)]
        [DataRow(CardWithKeys, 48)]
        public void ADocumentIsUsedForItsLifetime(string document, int hours)
        {
            using (var run = new Requests(document))
            {
                run.AssertVerified(1);

                run.SystemTime += TimeSpan.FromHours(hours);
                run.AssertVerified(1);
                run.Pass(Lifetime - Moment);
                run.AssertVerified(1);
                run.Pass(Moment);
                run.AssertVerified(2);
            }
        }

        /// <summary>
        /// The 'max-age' of a response is counted from its fetch on the same
        /// clock.
        /// </summary>
        /// <param name="hours">How far the system clock is set.</param>
        [TestMethod]
        [DataRow(-1)]
        [DataRow(1)]
        public void ADirectoryIsUsedForItsMaxAge(int hours)
        {
            var maxAge = TimeSpan.FromMinutes(10);
            using (var run = new Requests(Directory, maxAge))
            {
                run.AssertVerified(1);

                run.SystemTime += TimeSpan.FromHours(hours);
                run.AssertVerified(1);
                run.Pass(maxAge - Moment);
                run.AssertVerified(1);
                run.Pass(Moment);
                run.AssertVerified(2);
            }
        }

        /// <summary>
        /// Where no fetch after the first works, the keys are used for twice
        /// their lifetime, wherever the system clock has been set to.
        /// </summary>
        /// <param name="document">What the request names.</param>
        /// <param name="days">How far the system clock is set.</param>
        [TestMethod]
        [DataRow(Directory, -10)]
        [DataRow(Directory, 10)]
        [DataRow(Card, -10)]
        [DataRow(Card, 10)]
        public void KeysAreUsedForTwiceTheirLifetime(
            string document,
            int days)
        {
            using (var run = new Requests(document))
            {
                run.AssertVerified(1);

                run.Fail();
                run.SystemTime += TimeSpan.FromDays(days);
                run.Pass(Lifetime);
                run.AssertVerified(2);
                run.Pass(Lifetime - Moment);
                run.AssertVerified();
                run.Pass(Moment);
                run.AssertUnavailable();
            }
        }

        /// <summary>
        /// The 'created' and 'expires' of a signature are compared with the
        /// system time, however long the directory has been held.
        /// </summary>
        [TestMethod]
        public void TheTimesOfASignatureFollowTheSystemClock()
        {
            using (var run = new Requests(Directory))
            {
                var signedAt = run.SystemTime;
                run.AssertVerified(1);

                run.Pass(TimeSpan.FromHours(2));
                run.AssertOutcome(
                    signedAt,
                    Constants.STATUS_VERIFIED,
                    Constants.REASON_VERIFIED);
                run.SystemTime = signedAt.AddHours(1);
                run.AssertOutcome(
                    signedAt,
                    Constants.STATUS_INVALID,
                    Constants.REASON_EXPIRED);
                run.SystemTime = signedAt.AddHours(-1);
                run.AssertOutcome(
                    signedAt,
                    Constants.STATUS_INVALID,
                    Constants.REASON_NOT_YET_VALID);
            }
        }

        /// <summary>
        /// One element with both of its clocks in the test's hands, and
        /// signed requests that name one document.
        /// </summary>
        private sealed class Requests : IDisposable
        {
            private const string Address = RuleRequest.AgentOrigin + "/doc";
            private const string KeysAddress =
                RuleRequest.AgentOrigin + "/keys";

            private readonly FakeHttpHandler _handler = new FakeHttpHandler();
            private readonly HttpClient _client;
            private readonly AgentSignatureElement _element;
            private readonly IPipeline _pipeline;
            private readonly string _type;
            private readonly string _url;
            private long _time = 5;

            public Requests(string document, TimeSpan? maxAge = null)
            {
                var keys = "\"keys\":[" + RequestSigner.PublicPart(
                    Fixtures.Ed25519Key()) + "]";
                var card = "{\"client_id\":\"" + Address + "\"," +
                    "\"client_name\":\"Example Bot\",";
                switch (document)
                {
                    case Directory:
                        _url = RuleRequest.DirectoryUrl;
                        _handler.Add(_url, new FakeResponse
                        {
                            Body = "{" + keys + "}",
                            MaxAge = maxAge,
                        });
                        break;
                    case KeySet:
                        _type = Constants.AGENT_TYPE_JWKS_URI;
                        _url = Address;
                        _handler.Add(
                            _url,
                            "{" + keys + "}",
                            Constants.JSON_MEDIA_TYPE);
                        break;
                    case Card:
                        _type = Constants.AGENT_TYPE_CIMD;
                        _url = Address;
                        _handler.Add(
                            _url,
                            card + "\"jwks_uri\":\"" + KeysAddress + "\"}",
                            Constants.JSON_MEDIA_TYPE);
                        _handler.Add(
                            KeysAddress,
                            "{" + keys + "}",
                            Constants.JSON_MEDIA_TYPE);
                        break;
                    default:
                        _type = Constants.AGENT_TYPE_CIMD;
                        _url = Address;
                        _handler.Add(
                            _url,
                            card + "\"jwks\":{" + keys + "}}",
                            Constants.JSON_MEDIA_TYPE);
                        break;
                }
                _client = new HttpClient(_handler, false);
                _element = new AgentSignatureElementBuilder(
                    NullLoggerFactory.Instance)
                    .SetHttpClient(_client)
                    .SetClock(() => SystemTime)
                    .SetTimestamp(() => Interlocked.Read(ref _time))
                    .SetCacheLifetime(Lifetime)
                    .SetNegativeCacheLifetime(FailureLifetime)
                    .SetWaitBudget(TimeSpan.FromSeconds(30))
                    .Build();
                _pipeline = new PipelineBuilder(NullLoggerFactory.Instance)
                    .AddFlowElement(_element)
                    .Build();
            }

            /// <summary>
            /// The system time as the element reads it.
            /// </summary>
            public DateTimeOffset SystemTime { get; set; } = RuleRequest.Now;

            /// <summary>
            /// Let time pass on the other clock.
            /// </summary>
            public void Pass(TimeSpan time) => Interlocked.Add(
                ref _time, (long)time.TotalSeconds * Stopwatch.Frequency);

            /// <summary>
            /// Every fetch from here on fails.
            /// </summary>
            public void Fail() => _handler.AddStatus(
                _url, HttpStatusCode.InternalServerError);

            public void AssertVerified() => AssertOutcome(
                SystemTime,
                Constants.STATUS_VERIFIED,
                Constants.REASON_VERIFIED);

            public void AssertVerified(int fetches)
            {
                AssertVerified();
                Assert.AreEqual(fetches, _element.FetchCount);
            }

            public void AssertUnavailable(int fetches)
            {
                AssertUnavailable();
                Assert.AreEqual(fetches, _element.FetchCount);
            }

            public void AssertUnavailable() => AssertOutcome(
                SystemTime,
                Constants.STATUS_UNVERIFIED,
                Constants.REASON_DIRECTORY_UNAVAILABLE);

            /// <summary>
            /// Send a request signed at the time given.
            /// </summary>
            public void AssertOutcome(
                DateTimeOffset signedAt,
                string status,
                string reason)
            {
                var parameters = _type == null
                    ? string.Empty
                    : ";type=" + _type;
                var evidence = RuleRequest.Evidence(new SigningOptions
                {
                    SignatureAgent =
                        _type == null ? RuleRequest.AgentOrigin : _url,
                    SignatureAgentHeaderParameters = parameters,
                    SignatureAgentSignedParameters = parameters,
                    Created = signedAt,
                    Expires = signedAt.AddMinutes(5),
                });
                using (var data = _pipeline.CreateFlowData())
                {
                    foreach (var entry in evidence)
                    {
                        data.AddEvidence(entry.Key, entry.Value);
                    }
                    data.Process();
                    RuleRequest.AssertOutcome(
                        status, reason, data.Get<IAgentSignatureData>());
                }
            }

            public void Dispose()
            {
                _pipeline.Dispose();
                _client.Dispose();
                _handler.Dispose();
            }
        }
    }
}
