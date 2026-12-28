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
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// A client a site supplies can fail in ways the network does not.
    /// </summary>
    [TestClass]
    public class ClientFailureTests
    {
        private const string Address = RuleRequest.AgentOrigin + "/doc";

        /// <summary>
        /// The fetch of each kind of document fails with one warning that
        /// says how, and is over: neither request waits for it, and it is
        /// tried again once the failure has been kept for its time.
        /// </summary>
        /// <param name="type">
        /// The type of the document, or null for a key directory.
        /// </param>
        /// <param name="failure">How the client fails.</param>
        [TestMethod]
        [DataRow(null, HandlerFailure.Throws)]
        [DataRow(null, HandlerFailure.NoResponse)]
        [DataRow(null, HandlerFailure.NoTask)]
        [DataRow(null, HandlerFailure.ThrowsWithNoMessage)]
        [DataRow("jwks_uri", HandlerFailure.Throws)]
        [DataRow("jwks_uri", HandlerFailure.NoResponse)]
        [DataRow("jwks_uri", HandlerFailure.NoTask)]
        [DataRow("jwks_uri", HandlerFailure.ThrowsWithNoMessage)]
        [DataRow("cimd", HandlerFailure.Throws)]
        [DataRow("cimd", HandlerFailure.NoResponse)]
        [DataRow("cimd", HandlerFailure.NoTask)]
        [DataRow("cimd", HandlerFailure.ThrowsWithNoMessage)]
        public void TheFetchFailsWithOneWarning(
            string type,
            HandlerFailure failure)
        {
            var url = type == null ? RuleRequest.DirectoryUrl : Address;
            var parameters = type == null ? string.Empty : ";type=" + type;
            var evidence = RuleRequest.Evidence(new SigningOptions
            {
                SignatureAgent =
                    type == null ? RuleRequest.AgentOrigin : Address,
                SignatureAgentHeaderParameters = parameters,
                SignatureAgentSignedParameters = parameters,
                Created = RuleRequest.Now,
                Expires = RuleRequest.Now.AddHours(1),
            });
            var time = 5L;
            var loggers = new WarningLoggerFactory();
            var handler = new AnswerHandler();
            var reason = handler.Fail(url, failure);
            // For an address a request named, the line gives the kind of an
            // exception and not its message.
            if (failure != HandlerFailure.NoTask)
            {
                reason = "the request failed with " +
                    (failure == HandlerFailure.NoResponse
                        ? nameof(InvalidOperationException)
                        : failure == HandlerFailure.ThrowsWithNoMessage
                            ? nameof(AnswerHandler.UnreadableException)
                            : nameof(NotSupportedException));
            }
            using (var client = new HttpClient(handler, true))
            {
                var element = new AgentSignatureElementBuilder(loggers)
                    .SetHttpClient(client)
                    .SetClock(() => RuleRequest.Now)
                    .SetTimestamp(() => time)
                    .SetWaitBudget(TimeSpan.FromSeconds(30))
                    .Build();
                using (var pipeline = new PipelineBuilder(
                    NullLoggerFactory.Instance)
                    .AddFlowElement(element)
                    .Build())
                {
                    void Send(int fetches)
                    {
                        using (var data = pipeline.CreateFlowData())
                        {
                            foreach (var entry in evidence)
                            {
                                data.AddEvidence(entry.Key, entry.Value);
                            }
                            data.Process();
                            RuleRequest.AssertOutcome(
                                Constants.STATUS_UNVERIFIED,
                                Constants.REASON_DIRECTORY_UNAVAILABLE,
                                data.Get<IAgentSignatureData>());
                        }
                        Assert.AreEqual(fetches, element.FetchCount);
                    }

                    Send(1);
                    Send(1);
                    time += 30 * 60 * Stopwatch.Frequency;
                    Send(2);
                }
            }
            // The lines are written by a thread no request waits for.
            string[] Written()
            {
                lock (loggers.Warnings)
                {
                    return loggers.Warnings.ToArray();
                }
            }

            SpinWait.SpinUntil(
                () => Written().Length > 0, TimeSpan.FromSeconds(30));
            Thread.Sleep(100);
            Assert.AreEqual(
                "The key directory at '" + url + "' could not be read " +
                "because " + reason + ". The request reports the Unverified " +
                "status, which is not evidence against the agent.",
                string.Join("\n", Written()));
        }
    }
}
