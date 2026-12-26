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
using FiftyOne.Pipeline.AgentSignature.Keys;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// What a read of a registry of agent cards writes to the log.
    /// </summary>
    [TestClass]
    public class RegistryLogTests
    {
        private const string Registry = "https://registry.example/agents'.txt";
        private const string Good = "https://card.example/good";
        private const string Missing = "https://card.example/missing";
        private const string Refused = "https://refused.example/card";
        private const string Slow = "https://card.example/slow";
        private const string Skipped = "https://card.example/skipped";
        private const string Closing = "agent cards in the registry";

        /// <summary>
        /// A read ends with one warning that counts the cards that could
        /// not be read. The registry has a line of each kind there can be:
        /// a comment, a blank line, and an address that may not be fetched
        /// by its text, which are no cards, then a card that is read, one
        /// at a name that resolves to a refused address, one whose fetch
        /// fails as the registry's time runs out, and one there is no time
        /// left for. A fetch that cannot start because too many are running
        /// has no line here, because the element does not limit how many
        /// run and reads the cards one after another.
        /// </summary>
        [TestMethod]
        public void AReadEndsWithTheCountOfCardsNotRead()
        {
            var loggers = new PositionTests.WarningLoggerFactory();
            Run(
                loggers,
                "# agents\n\nhttps://10.0.0.1/card\n" + Good + "\n" +
                    Refused + "\n" + Slow + "\n" + Skipped + "\n",
                TimeSpan.FromSeconds(5));
            WaitForClosing(loggers);
            Assert.AreEqual(
                "3 of the 4 agent cards in the registry at " +
                @"'https://registry.example/agents\x27.txt' " +
                "could not be read.",
                loggers.Warnings.Single(line => line.Contains(Closing)));
            Assert.AreEqual(
                1, loggers.Warnings.Count(line => line.Contains(Slow)));
            Assert.AreEqual(2, loggers.Warnings.Count);
            Assert.AreEqual(
                1, loggers.Debugs.Count(line => line.Contains(Refused)));
        }

        /// <summary>
        /// A card that is not there counts, and the read goes on to the
        /// next.
        /// </summary>
        [TestMethod]
        public void ACardThatIsNotThereCounts()
        {
            var loggers = new PositionTests.WarningLoggerFactory();
            var data = Run(
                loggers,
                Missing + "\n" + Good + "\n",
                TimeSpan.FromSeconds(30));
            Assert.AreEqual("Example Bot", data.AgentSignatureName.Value);
            WaitForClosing(loggers);
            StringAssert.StartsWith(
                loggers.Warnings.Single(line => line.Contains(Closing)),
                "1 of the 2 ");
        }

        /// <summary>
        /// A read where every card was read, or that lists none, writes
        /// nothing.
        /// </summary>
        /// <param name="lines">The registry.</param>
        [TestMethod]
        [DataRow(Good)]
        [DataRow("# none\n\nhttps://10.0.0.1/card\n")]
        public void AReadWithNothingMissingWritesNothing(string lines)
        {
            var loggers = new PositionTests.WarningLoggerFactory();
            Run(loggers, lines, TimeSpan.FromSeconds(30));
            // Time for a line that ought not to be there.
            Thread.Sleep(100);
            Assert.AreEqual(0, loggers.Warnings.Count);
        }

        // The lines of a read follow its result, and this one is the last.
        private static void WaitForClosing(
            PositionTests.WarningLoggerFactory loggers)
        {
            Assert.IsTrue(SpinWait.SpinUntil(
                () =>
                {
                    lock (loggers.Warnings)
                    {
                        return loggers.Warnings.Any(
                            line => line.Contains(Closing));
                    }
                },
                TimeSpan.FromSeconds(30)));
        }

        internal static IAgentSignatureData Run(
            ILoggerFactory loggers,
            string registry,
            TimeSpan fetchTimeout)
        {
            var handler = new FakeHttpHandler();
            handler.AddDirectory(
                RuleRequest.DirectoryUrl,
                RequestSigner.PublicPart(Fixtures.Ed25519Key()));
            handler.Add(
                new Uri(Registry).AbsoluteUri, registry, "text/plain");
            handler.Add(
                Good,
                "{\"client_id\":\"" + Good + "\"," +
                "\"client_name\":\"Example Bot\"," +
                "\"jwks_uri\":\"" + RuleRequest.DirectoryUrl + "\"}",
                Constants.JSON_MEDIA_TYPE);
            handler.Add(Slow, new FakeResponse
            {
                Delay = TimeSpan.FromMinutes(5),
            });
            using (var client = new HttpClient(
                new RefusingHandler { InnerHandler = handler }, true))
            using (var pipeline = new PipelineBuilder(
                NullLoggerFactory.Instance)
                .AddFlowElement(new AgentSignatureElementBuilder(loggers)
                    .SetHttpClient(client)
                    .SetClock(() => RuleRequest.Now)
                    .SetRegistry(Registry)
                    .SetFetchTimeout(fetchTimeout)
                    .SetWaitBudget(TimeSpan.FromSeconds(60))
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
                var result = data.Get<IAgentSignatureData>();
                RuleRequest.AssertOutcome(
                    Constants.STATUS_VERIFIED,
                    Constants.REASON_VERIFIED,
                    result);
                return result;
            }
        }

        private sealed class RefusingHandler : DelegatingHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                if (request.RequestUri.Host == "refused.example")
                {
                    throw new RefusedAddressException("refused.example");
                }
                return base.SendAsync(request, cancellationToken);
            }
        }
    }
}
