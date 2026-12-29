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

using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using static FiftyOne.Pipeline.AgentSignature.Tests.Helpers.ReadRun;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// When a registry of agent cards is read again, and which card a request
    /// has before, during, and after that.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/agent-card-registries.md#test-cases">Specification</see>
    /// </summary>
    [TestClass]
    public class RegistryHourTests
    {
        private const string Document = RuleRequest.AgentOrigin + "/doc";
        private const string DocumentKeys = RuleRequest.AgentOrigin + "/keys";

        /// <summary>
        /// The registry and its card are read again after an hour, and only
        /// as a signature that names an agent arrives.
        /// </summary>
        [TestMethod]
        public void ARegistryIsReadAgainAfterAnHour()
        {
            using (var run = new ReadRun())
            {
                run.Build(Registry);
                run.PassMinutes(180);
                run.RequestWithNoAgent();
                Assert.AreEqual(0, run.WaitForReads().Length);
                run.AssertAsked(Registry, 0);
                Assert.AreEqual("Example Bot", run.Name());
                run.WaitForReads();
                run.AssertAsked(Registry, 1);
                run.AssertAsked(Good, 1);

                run.PassMinutes(59);
                Assert.AreEqual("Example Bot", run.Name());
                run.WaitForReads();
                run.AssertAsked(Registry, 1);
                run.AssertAsked(Good, 1);

                run.PassMinutes(1);
                Assert.AreEqual("Example Bot", run.Name());
                run.WaitForReads();
                run.AssertAsked(Registry, 2);
                run.AssertAsked(Good, 2);

                run.PassMinutes(180);
                run.RequestWithNoAgent();
                run.WaitForReads();
                run.AssertAsked(Registry, 2);
                run.AssertAsked(Good, 2);

                Assert.AreEqual("Example Bot", run.Name());
                run.WaitForReads();
                run.AssertAsked(Registry, 3);
                run.AssertAsked(Good, 3);
            }
        }

        /// <summary>
        /// A signature starts the read where it names a key address that a
        /// card could match. No other signature does.
        /// </summary>
        /// <param name="kind">The signature.</param>
        /// <param name="reads">Whether it starts the read.</param>
        [TestMethod]
        [DataRow("directory", true)]
        [DataRow("jwks_uri", true)]
        [DataRow("missing", true)]
        [DataRow("unbound", true)]
        [DataRow("cimd", false)]
        [DataRow("inline", false)]
        [DataRow("inline refused", false)]
        [DataRow("expired", false)]
        [DataRow("no agent", false)]
        public void OnlyASignatureACardCouldMatchStartsARead(
            string kind,
            bool reads)
        {
            var options = new SigningOptions
            {
                SignatureAgent = RuleRequest.AgentOrigin,
            };
            var expected =
                Constants.STATUS_VERIFIED + ", " + Constants.REASON_VERIFIED;
            using (var run = new ReadRun())
            {
                switch (kind)
                {
                    case "jwks_uri":
                    case "cimd":
                        options.SignatureAgent = Document;
                        options.SignatureAgentHeaderParameters =
                            options.SignatureAgentSignedParameters =
                                ";type=" + kind;
                        run.Handler.Serve(
                            kind == "cimd" ? DocumentKeys : Document,
                            KeysText,
                            Constants.JSON_MEDIA_TYPE);
                        if (kind == "cimd")
                        {
                            run.Card(Document, "Named Bot", DocumentKeys);
                        }
                        break;
                    case "missing":
                        options.SignatureAgent = "https://missing.example";
                        expected = Constants.STATUS_UNVERIFIED + ", " +
                            Constants.REASON_DIRECTORY_UNAVAILABLE;
                        break;
                    case "unbound":
                        options.CoverAuthority = false;
                        expected = Constants.STATUS_INVALID + ", " +
                            Constants.REASON_UNBOUND_SIGNATURE;
                        break;
                    case "inline":
                    case "inline refused":
                        options.SignatureAgent = "data:" +
                            Constants.DIRECTORY_MEDIA_TYPE + ";base64," +
                            Convert.ToBase64String(
                                System.Text.Encoding.UTF8.GetBytes(KeysText));
                        run.Configuration.AllowInlineDirectory =
                            kind == "inline";
                        if (kind != "inline")
                        {
                            expected = Constants.STATUS_UNVERIFIED + ", " +
                                Constants.REASON_INLINE_DIRECTORY;
                        }
                        break;
                    case "expired":
                        options.Expires = RuleRequest.Now.AddHours(-1);
                        expected = Constants.STATUS_INVALID + ", " +
                            Constants.REASON_EXPIRED;
                        break;
                    case "no agent":
                        options.SignatureAgent = null;
                        expected = Constants.STATUS_UNVERIFIED + ", " +
                            Constants.REASON_NO_AGENT;
                        break;
                }
                run.Build(Registry);
                run.StartReads();
                run.WaitForReads();
                run.PassMinutes(60);

                var request = Task.Run(() => run.Process(options));
                Assert.IsTrue(request.Wait(Guard));
                run.WaitForReads();

                Assert.AreEqual(
                    expected,
                    request.Result.AgentSignature.Value + ", " +
                        request.Result.AgentSignatureReason.Value);
                run.AssertAsked(Registry, reads ? 2 : 1);
                run.AssertAsked(Good, reads ? 2 : 1);
            }
        }

        /// <summary>
        /// The card of a member of type 'cimd' is kept with its keys for the
        /// cache lifetime, although a registry lists it too.
        /// </summary>
        [TestMethod]
        public void TheCardOfACimdMemberIsKeptForTheCacheLifetime()
        {
            using (var run = new ReadRun())
            {
                run.List(Registry, Document);
                run.Card(Document, "Named Bot", DocumentKeys);
                run.Handler.Serve(
                    DocumentKeys, KeysText, Constants.JSON_MEDIA_TYPE);
                run.Build(Registry);
                for (var i = 0; i < 2; i++)
                {
                    var result = run.Process(new SigningOptions
                    {
                        SignatureAgent = Document,
                        SignatureAgentHeaderParameters = ";type=cimd",
                        SignatureAgentSignedParameters = ";type=cimd",
                    });
                    Assert.AreEqual(
                        "Named Bot", result.AgentSignatureName.Value);
                    run.WaitForReads();
                    run.AssertAsked(Document, 1);
                    run.AssertAsked(Registry, 0);
                    run.PassMinutes(60);
                }
            }
        }

        /// <summary>
        /// However many signatures arrive at once, a registry has one read.
        /// </summary>
        [TestMethod]
        public void TenSignaturesAtOnceStartOneRead()
        {
            using (var run = new ReadRun())
            {
                run.Build(Registry);
                run.Name();
                run.WaitForReads();
                run.PassMinutes(60);
                run.Handler.Hold(Registry);
                using (var together = new Barrier(10))
                {
                    var starts = Enumerable.Range(0, 10).Select(
                        _ => Task.Factory.StartNew(
                            () =>
                            {
                                together.SignalAndWait();
                                run.StartReads();
                            },
                            TaskCreationOptions.LongRunning)).ToArray();
                    Assert.IsTrue(Task.WaitAll(starts, Guard));
                }
                var requests = Enumerable.Range(0, 10)
                    .Select(_ => run.StartRequest()).ToArray();
                run.WaitUntilAsked(Registry, 2);
                run.Handler.LetGo(Registry);

                foreach (var request in requests)
                {
                    Assert.AreEqual("Example Bot", NameOf(request));
                }
                run.WaitForReads();
                run.AssertAsked(Registry, 2);
                run.AssertAsked(Good, 2);
            }
        }

        /// <summary>
        /// Each registry has an hour of its own.
        /// </summary>
        [TestMethod]
        public void OnlyTheRegistryWhoseHourIsOverIsReadAgain()
        {
            using (var run = new ReadRun())
            {
                run.List(NextRegistry, Other);
                run.Handler.Hold(NextRegistry);
                run.Build(Registry, NextRegistry);
                Assert.AreEqual("Example Bot", run.Name());
                run.WaitUntilAsked(NextRegistry);
                run.PassMinutes(30);
                run.Handler.LetGo(NextRegistry);
                run.WaitForReads();

                run.PassMinutes(30);
                run.Name();
                run.WaitForReads();
                run.AssertAsked(Registry, 2);
                run.AssertAsked(NextRegistry, 1);
            }
        }

        /// <summary>
        /// While the registry is read again, a request has the card of the
        /// read before without waiting, and the new one as soon as that is
        /// there.
        /// </summary>
        [TestMethod]
        public void TheCardOfTheReadBeforeIsUsedUntilTheNewOneIsThere()
        {
            using (var run = new ReadRun())
            {
                run.Build(Registry);
                ReadWithTheCardAMinuteLater(run);
                run.PassMinutes(59);
                run.List(Registry, Good, Other);
                run.Card(Good, "New name");
                run.Handler.Hold(Registry, Good, Other);

                Assert.AreEqual("Example Bot", run.Name());
                run.WaitUntilAsked(Registry, 2);
                run.Handler.LetGo(Registry);
                run.WaitUntilAsked(Good, 2);
                Assert.AreEqual("Example Bot", run.Name());

                run.Handler.LetGo(Good);
                run.WaitUntilAsked(Other);
                Assert.AreEqual("New name", run.Name());
                Assert.IsTrue(run.IsReading);
                run.AssertAsked(Registry, 2);
            }
        }

        /// <summary>
        /// A card is not used once its own hour is over. Where signatures
        /// arrive two hours apart, each one starts a read and waits for the
        /// new card.
        /// </summary>
        [TestMethod]
        public void ARequestWaitsWhereTheHourOfTheCardIsOver()
        {
            using (var run = new ReadRun())
            {
                run.Build(Registry);
                run.Name();
                for (var i = 2; i < 5; i++)
                {
                    run.WaitForReads();
                    run.PassMinutes(120);
                    run.Card(Good, "Name " + i);
                    run.Handler.Hold(Good);
                    var request = run.StartRequest();
                    run.WaitUntilAsked(Good, i);
                    Assert.IsTrue(run.WouldWait());
                    run.Handler.LetGo(Good);
                    Assert.AreEqual("Name " + i, NameOf(request));
                    run.AssertAsked(Registry, i);
                }
            }
        }

        /// <summary>
        /// Where the hour of the card before is over and the new one has not
        /// come within the first fetch timeout of the read, there is no card.
        /// </summary>
        [TestMethod]
        public void ThereIsNoCardPastTheFirstLimitOfALaterRead()
        {
            using (var run = new ReadRun())
            {
                run.Build(Registry);
                run.Name();
                run.WaitForReads();
                run.PassMinutes(120);
                run.Handler.Hold(Good);
                run.StartReads();
                run.WaitUntilAsked(Good, 2);
                run.Pass(Limit);
                Assert.IsNull(run.Name());
                Assert.IsTrue(run.IsReading);
            }
        }

        /// <summary>
        /// Where two cards of a registry have the same keys, the later one is
        /// used while it is the only one there. The first one listed is used
        /// once that has been read.
        /// </summary>
        [TestMethod]
        public void TheFirstListedCardStandsOnceItIsRead()
        {
            using (var run = new ReadRun())
            {
                run.List(Registry, Other, Good);
                run.Handler.Remove(Other);
                run.Build(Registry);
                ReadWithTheCardAMinuteLater(run);
                run.PassMinutes(59);
                run.Card(Other, "First Bot");
                run.Handler.Hold(Other);
                Assert.AreEqual("Example Bot", run.Name());
                run.WaitUntilAsked(Other, 2);
                Assert.AreEqual("Example Bot", run.Name());

                run.Handler.LetGo(Other);
                run.WaitForReads();
                Assert.AreEqual("First Bot", run.Name());
            }
        }

        /// <summary>
        /// Where two registries have a card for the keys, the first one's is
        /// used, unless only the second has one in its hour. A request then
        /// has that one without waiting.
        /// </summary>
        [TestMethod]
        public void TheFirstRegistryWithACardInItsHourGivesIt()
        {
            using (var run = new ReadRun())
            {
                run.Card(Other, "Second Bot");
                run.List(NextRegistry, Other);
                run.Handler.Hold(NextRegistry);
                run.Build(Registry, NextRegistry);
                Assert.AreEqual("Example Bot", run.Name());
                run.WaitUntilAsked(NextRegistry);
                run.PassMinutes(30);
                run.Handler.LetGo(NextRegistry);
                run.WaitForReads();
                Assert.AreEqual("Example Bot", run.Name());

                run.PassMinutes(30);
                run.Handler.Hold(Registry);
                Assert.AreEqual("Second Bot", run.Name());
                run.WaitUntilAsked(Registry, 2);
                Assert.AreEqual("Second Bot", run.Name());
                run.Handler.LetGo(Registry);
                run.WaitForReads();
                Assert.AreEqual("Example Bot", run.Name());
            }
        }

        /// <summary>
        /// The registries are read at the same time, so in the first read the
        /// card of the second is used until the first has given its own.
        /// </summary>
        [TestMethod]
        public void ALaterRegistryIsNotHeldUpByAnEarlierOne()
        {
            using (var run = new ReadRun())
            {
                run.Card(Other, "Second Bot");
                run.List(NextRegistry, Other);
                run.Handler.Hold(Registry);
                run.Build(Registry, NextRegistry);
                Assert.AreEqual("Second Bot", run.Name());
                run.Handler.LetGo(Registry);
                run.WaitForReads();
                Assert.AreEqual("Example Bot", run.Name());
            }
        }

        /// <summary>
        /// A read that takes more than an hour goes on to the last card, and
        /// no other starts beside it. Each card is used in its own hour only.
        /// The next signature after the end starts the next read.
        /// </summary>
        [TestMethod]
        public void AReadOfMoreThanAnHourGoesOn()
        {
            const string last = "https://card.example/last";
            using (var run = new ReadRun())
            {
                run.List(Registry, Good, Other, last);
                run.Card(last, "Last Bot", "https://last.example/keys");
                run.Handler.Hold(Other);
                run.Build(Registry);
                Assert.AreEqual("Example Bot", run.Name());
                run.WaitUntilAsked(Other);
                run.PassMinutes(59);
                Assert.AreEqual("Example Bot", run.Name());

                run.PassMinutes(1);
                Assert.IsNull(run.Name());
                run.PassMinutes(180);
                Assert.IsNull(run.Name());
                run.AssertAsked(Registry, 1);
                run.AssertAsked(last, 0);

                run.Handler.LetGo(Other);
                run.WaitForReads();
                run.AssertAsked(last, 1);
                run.AssertAsked(Registry, 1);
                CollectionAssert.AreEqual(
                    new[] { Limit, Limit, Limit, Limit }, run.Limits.Times);

                Assert.AreEqual("Example Bot", run.Name());
                run.WaitForReads();
                run.AssertAsked(Registry, 2);
            }
        }

        /// <summary>
        /// A card that the second read does not give is used until that read
        /// has ended, and then no more. It is tried again only as the
        /// registry is read again.
        /// </summary>
        /// <param name="missing">
        /// What the second read does not find: the line of the card, the
        /// card, or the registry.
        /// </param>
        [TestMethod]
        [DataRow("line")]
        [DataRow("card")]
        [DataRow("registry")]
        public void ACardTheSecondReadDoesNotGiveIsUsedUntilItEnds(
            string missing)
        {
            using (var run = new ReadRun())
            {
                run.Build(Registry);
                ReadWithTheCardAMinuteLater(run);
                run.PassMinutes(59);
                switch (missing)
                {
                    case "line":
                        run.List(Registry, Other);
                        break;
                    case "card":
                        run.List(Registry, Good, Other);
                        run.Handler.Remove(Good);
                        break;
                    default:
                        run.Handler.Remove(Registry);
                        break;
                }
                run.Handler.Hold(Registry, Other);
                Assert.AreEqual("Example Bot", run.Name());
                run.WaitUntilAsked(Registry, 2);
                Assert.AreEqual("Example Bot", run.Name());
                run.Handler.LetGo(Registry);
                if (missing != "registry")
                {
                    run.WaitUntilAsked(Other);
                    Assert.AreEqual("Example Bot", run.Name());
                    run.Handler.LetGo(Other);
                }
                run.WaitForReads();
                Assert.IsNull(run.Name());

                run.List(Registry, Good);
                run.Card(Good, "Example Bot");
                var asked = run.Handler.Count(Good);
                run.PassMinutes(59);
                Assert.IsNull(run.Name());
                run.WaitForReads();
                run.AssertAsked(Registry, 2);
                run.AssertAsked(Good, asked);

                run.PassMinutes(1);
                Assert.AreEqual("Example Bot", run.Name());
                run.WaitForReads();
                run.AssertAsked(Registry, 3);
            }
        }

        /// <summary>
        /// A card that is no longer listed is not used past its hour, although
        /// the second read is still running.
        /// </summary>
        [TestMethod]
        public void ACardThatIsNoLongerListedEndsWithItsHour()
        {
            using (var run = new ReadRun())
            {
                run.Build(Registry);
                ReadWithTheCardAMinuteLater(run);
                run.PassMinutes(59);
                run.List(Registry, Other);
                run.Handler.Hold(Other);
                Assert.AreEqual("Example Bot", run.Name());
                run.WaitUntilAsked(Other);
                Assert.AreEqual("Example Bot", run.Name());

                // Past the time that requests wait, too.
                run.Pass(Limit);
                Assert.IsNull(run.Name());
                Assert.IsTrue(run.IsReading);
            }
        }

        /// <summary>
        /// A registry has one fetch at a time. A read that finds one running
        /// says so, and the registry is read again an hour later.
        /// </summary>
        [TestMethod]
        public void ARegistryHasOneFetchAtATime()
        {
            using (var run = new ReadRun())
            {
                run.Handler.IgnoresTokens = true;
                run.Handler.Hold(Good);
                run.GraceOver.SetResult(true);
                run.Build(Registry);
                run.StartReads();
                run.WaitUntilAsked(Good);
                run.Limits.RunOut();
                for (var i = 0; i < 3; i++)
                {
                    Assert.AreEqual(i, run.LinesOfReads().Count(line =>
                        line == "Warning: The agent card registry at '" +
                            Registry + "' could not be read because an " +
                            "earlier fetch was still running. The signature " +
                            "status is unaffected."));
                    run.PassMinutes(59);
                    run.StartReads();
                    Assert.IsFalse(run.IsReading);
                    run.PassMinutes(1);
                    run.StartReads();
                }
                run.WaitForReads();
                run.AssertAsked(Registry, 1);
                run.AssertAsked(Good, 1);

                run.Handler.LetGo(Good);
                run.PassMinutes(60);
                Assert.AreEqual("Example Bot", WaitForTheFetchToEnd(run));
            }
        }

        // The fetch that was let go can take a moment to end.
        private static string WaitForTheFetchToEnd(ReadRun run)
        {
            string name;
            do
            {
                name = run.Name();
                run.WaitForReads();
                run.PassMinutes(60);
            }
            while (name == null && run.Handler.Count(Registry) == 1);
            return name;
        }

        /// <summary>
        /// Where two registries are being read, a request waits within the
        /// first fetch timeout of the read that started last.
        /// </summary>
        [TestMethod]
        public void ARequestWaitsForTheNewestRead()
        {
            using (var run = new ReadRun())
            {
                run.Handler.Hold(Good, Other);
                run.Build(Registry, NextRegistry);
                run.StartReads();
                run.WaitUntilAsked(Good);
                // The second is not there, and its line is written once its
                // read has ended.
                run.Log.WaitFor(NextRegistry);
                run.Pass(Limit);
                Assert.IsNull(run.Name());

                run.PassMinutes(60);
                run.List(NextRegistry, Other);
                run.Card(Other, "Second Bot");
                run.StartReads();
                run.WaitUntilAsked(Other);
                Assert.IsTrue(run.WouldWait());
                var request = run.StartRequest();
                run.Handler.LetGo(Other);
                Assert.AreEqual("Second Bot", NameOf(request));
                run.AssertAsked(Registry, 1);
            }
        }

        /// <summary>
        /// A registry that is configured twice is read once.
        /// </summary>
        [TestMethod]
        public void ARegistryThatIsConfiguredTwiceIsReadOnce()
        {
            using (var run = new ReadRun())
            {
                run.Build(Registry, Registry);
                Assert.AreEqual("Example Bot", run.Name());
                run.WaitForReads();
                run.AssertAsked(Registry, 1);
            }
        }

        // The first read. The fetch of the card ends a minute after that of
        // the registry, so the card is still in its hour as the registry is
        // read again.
        private static void ReadWithTheCardAMinuteLater(ReadRun run)
        {
            run.Handler.Hold(Good);
            run.StartReads();
            run.WaitUntilAsked(Good);
            run.PassMinutes(1);
            run.Handler.LetGo(Good);
            run.WaitForReads();
            Assert.AreEqual("Example Bot", run.Name());
        }
    }
}
