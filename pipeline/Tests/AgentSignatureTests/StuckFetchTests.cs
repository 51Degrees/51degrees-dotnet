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
using System.Net.Http;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The time limit on a fetch holds for a client that takes no notice of
    /// the request's token.
    /// </summary>
    [TestClass]
    public class StuckFetchTests
    {
        /// <summary>
        /// The request reads that the key directory is not available, as it
        /// does for any other fetch that reaches the limit, and not Timeout.
        /// </summary>
        /// <param name="step">The step that does not finish.</param>
        [TestMethod]
        [DataRow(StuckStep.Response)]
        [DataRow(StuckStep.Call)]
        [DataRow(StuckStep.Body)]
        [DataRow(StuckStep.Read)]
        public void AFetchThatTakesNoNoticeEndsAtTheLimit(StuckStep step)
        {
            var handler = new StuckHandler(step);
            try
            {
                using (var client = new HttpClient(handler, false))
                using (var pipeline = new PipelineBuilder(
                    NullLoggerFactory.Instance)
                    .AddFlowElement(new AgentSignatureElementBuilder(
                        NullLoggerFactory.Instance)
                        .SetHttpClient(client)
                        .SetClock(() => RuleRequest.Now)
                        .SetFetchTimeout(TimeSpan.FromMilliseconds(100))
                        .SetWaitBudget(TimeSpan.FromSeconds(30))
                        .Build())
                    .Build())
                using (var data = pipeline.CreateFlowData())
                {
                    foreach (var entry in RuleRequest.Evidence(
                        new SigningOptions
                        {
                            SignatureAgent = RuleRequest.AgentOrigin,
                            Created = RuleRequest.Now,
                            Expires = RuleRequest.Now.AddMinutes(5),
                        }))
                    {
                        data.AddEvidence(entry.Key, entry.Value);
                    }
                    data.Process();
                    RuleRequest.AssertOutcome(
                        Constants.STATUS_UNVERIFIED,
                        Constants.REASON_DIRECTORY_UNAVAILABLE,
                        data.Get<IAgentSignatureData>());
                }
            }
            finally
            {
                handler.Settle(null);
            }
        }
    }
}
