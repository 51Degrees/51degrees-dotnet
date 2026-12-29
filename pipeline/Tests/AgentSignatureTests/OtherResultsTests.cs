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
using FiftyOne.Pipeline.Engines.Caching;
using FiftyOne.Pipeline.Engines.Configuration;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The element gives Properties of its own and writes nothing into the
    /// results of another Flow Element, so a results cache never gives one
    /// request what the element found for another.
    /// </summary>
    [TestClass]
    public class OtherResultsTests
    {
        /// <summary>
        /// Element Data of the stand-in device engine, which counts what is
        /// written to it.
        /// </summary>
        public class DeviceData : AspectDataBase
        {
            /// <summary>
            /// The number of values written.
            /// </summary>
            public int Written { get; private set; }

            /// <summary>
            /// Make the data.
            /// </summary>
            /// <param name="pipeline">The Pipeline.</param>
            /// <param name="engine">The engine.</param>
            public DeviceData(IPipeline pipeline, IAspectEngine engine)
                : base(NullLogger<AspectDataBase>.Instance, pipeline, engine)
            {
            }

            /// <inheritdoc/>
            public override object this[string key]
            {
                get => base[key];
                set
                {
                    Written++;
                    base[key] = value;
                }
            }
        }

        /// <summary>
        /// A stand-in device engine, which goes by the User-Agent and says
        /// that no request is from a crawler.
        /// </summary>
        public class DeviceEngine
            : AspectEngineBase<DeviceData, IAspectPropertyMetaData>
        {
            /// <summary>
            /// The number of requests processed.
            /// </summary>
            public int Processed { get; private set; }

            /// <summary>
            /// Make the engine.
            /// </summary>
            public DeviceEngine()
                : base(
                    NullLogger<AspectEngineBase<DeviceData,
                        IAspectPropertyMetaData>>.Instance,
                    (p, e) => new DeviceData(p, (IAspectEngine)e))
            {
                Properties = new List<IAspectPropertyMetaData>
                {
                    new AspectPropertyMetaData(this, "IsCrawler", typeof(bool),
                        string.Empty, new List<string>(), true)
                };
            }

            /// <inheritdoc/>
            public override IList<IAspectPropertyMetaData> Properties { get; }

            /// <inheritdoc/>
            public override string ElementDataKey => "device";

            /// <inheritdoc/>
            public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
                new EvidenceKeyFilterWhitelist(
                    new List<string> { "header.user-agent" });

            /// <inheritdoc/>
            public override string DataSourceTier => "test";

            /// <inheritdoc/>
            protected override void ProcessEngine(
                IFlowData data,
                DeviceData aspectData)
            {
                Processed++;
                aspectData["IsCrawler"] = new AspectPropertyValue<bool>(false);
            }

            /// <inheritdoc/>
            protected override void ManagedResourcesCleanup()
            {
            }

            /// <inheritdoc/>
            protected override void UnmanagedResourcesCleanup()
            {
            }
        }

        /// <summary>
        /// Two requests with different signatures, one that isn't a
        /// signature, and one with none, twice each. All have the same
        /// User-Agent. Each gets its own signature result, IsCrawler is what
        /// the engine gave, only the engine has written to its data, and
        /// nothing is logged. With a cache, the engine runs once.
        /// </summary>
        /// <param name="cached">Whether the engine has a cache.</param>
        /// <param name="signedFirst">
        /// Whether the signed requests come before the others.
        /// </param>
        [TestMethod]
        [DataRow(false, true)]
        [DataRow(false, false)]
        [DataRow(true, true)]
        [DataRow(true, false)]
        public void EachRequestGetsItsOwnResultsOnly(
            bool cached, bool signedFirst)
        {
            const string other = "https://other.example.com";
            var requests = new List<(string Agent, string Status,
                Dictionary<string, object> Evidence)>
            {
                (Fixtures.SignatureAgentOrigin, "Unverified",
                    Signed(Fixtures.SignatureAgentOrigin)),
                (other, "Unverified", Signed(other)),
                (null, "Invalid", With("not a signature", "at all")),
                (null, "Absent", Plain()),
            };
            if (signedFirst == false)
            {
                requests.Reverse();
            }

            var engine = new DeviceEngine();
            if (cached)
            {
                engine.SetCache(new DefaultFlowCache(
                    new CacheConfiguration { Size = 100 }));
            }
            var loggers = new WarningLoggerFactory();
            using (var pipeline = Build(engine, loggers))
            {
                foreach (var request in requests.Concat(requests))
                {
                    using (var data = pipeline.CreateFlowData())
                    {
                        foreach (var evidence in request.Evidence)
                        {
                            data.AddEvidence(evidence.Key, evidence.Value);
                        }
                        data.Process();

                        var device = data.Get<DeviceData>();
                        Assert.IsFalse(((IAspectPropertyValue<bool>)
                            device["IsCrawler"]).Value);
                        Assert.AreEqual(1, device.Written);
                        var signature = data.Get<IAgentSignatureData>();
                        Assert.AreEqual(
                            request.Status, signature.AgentSignature.Value);
                        Assert.AreEqual(
                            request.Agent,
                            signature.AgentSignatureAgent.HasValue
                                ? signature.AgentSignatureAgent.Value
                                : null);
                    }
                }
            }
            Assert.AreEqual(cached ? 1 : 8, engine.Processed);
            Assert.AreEqual(0, loggers.Warnings.Count(
                w => w.Contains("IsCrawler")));
        }

        /// <summary>
        /// The element can go anywhere in the Pipeline, as it needs nothing
        /// from Device Detection and gives nothing to it.
        /// </summary>
        [TestMethod]
        public void TheElementCanComeFirst()
        {
            var loggers = new WarningLoggerFactory();
            using (var pipeline = new PipelineBuilder(
                    NullLoggerFactory.Instance)
                .AddFlowElement(Element(loggers))
                .AddFlowElement(new DeviceEngine())
                .SetAutoDisposeElements(true)
                .Build())
            {
                Assert.AreEqual(0, loggers.Warnings.Count);
            }
        }

        private static IPipeline Build(
            DeviceEngine engine, WarningLoggerFactory loggers) =>
            new PipelineBuilder(NullLoggerFactory.Instance)
                .AddFlowElement(engine)
                .AddFlowElement(Element(loggers))
                .SetAutoDisposeElements(true)
                .Build();

        /// <summary>
        /// The element, with key directories that answer 500, so every
        /// signature is Unverified.
        /// </summary>
        private static AgentSignatureElement Element(
            WarningLoggerFactory loggers) =>
            new AgentSignatureElementBuilder(loggers)
                .SetHttpClient(new HttpClient(new ErrorHandler(), true))
                .SetClock(() => DateTimeOffset.FromUnixTimeSeconds(1735689700))
                .Build();

        private sealed class ErrorHandler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage>
                SendAsync(
                    HttpRequestMessage request,
                    CancellationToken cancellationToken) =>
                Task.FromResult(
                    new HttpResponseMessage(
                        HttpStatusCode.InternalServerError));
        }

        private static Dictionary<string, object> Plain() =>
            new Dictionary<string, object>
            {
                { "header.user-agent", "Mozilla/5.0" },
                { "header.host", "example.com" },
                { "header.protocol", "https" },
            };

        private static Dictionary<string, object> With(
            string signature, string input)
        {
            var evidence = Plain();
            evidence["header.signature"] = signature;
            evidence["header.signature-input"] = input;
            return evidence;
        }

        private static Dictionary<string, object> Signed(string agent)
        {
            var signed = RequestSigner.Sign(
                new SigningOptions { SignatureAgent = agent });
            var evidence = With(signed.Signature, signed.SignatureInput);
            evidence["header.signature-agent"] = signed.SignatureAgent;
            return evidence;
        }
    }
}
