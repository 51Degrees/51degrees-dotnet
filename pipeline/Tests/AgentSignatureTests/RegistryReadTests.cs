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

using FiftyOne.Pipeline.AgentSignature.FlowElement;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using static FiftyOne.Pipeline.AgentSignature.Tests.Helpers.ReadRun;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// How one read of a registry goes, and what the requests that come
    /// during it are given.
    /// </summary>
    [TestClass]
    public class RegistryReadTests
    {
        private const string FetchRunning =
            "an earlier fetch was still running";
        private const string Canceled =
            "the request failed with TaskCanceledException";

        /// <summary>
        /// A card is used as soon as it has been read. A request that waited
        /// for it, and one that comes later, have it while the read is held
        /// at a document after it. A card that uses all of its limit costs
        /// only itself.
        /// </summary>
        /// <param name="before">
        /// How many cards that never answer come before the good one.
        /// </param>
        [TestMethod]
        [DataRow(0)]
        [DataRow(1)]
        [DataRow(10)]
        public void ACardIsUsedWhileTheReadGoesOn(int before)
        {
            using (var run = new ReadRun())
            {
                var dead = Dead(before + 10);
                run.Handler.Hold(dead);
                run.Handler.Asking = url =>
                {
                    var at = Array.IndexOf(dead, url);
                    if (at >= 0 && at < before)
                    {
                        run.Limits.RunOut();
                    }
                };
                run.List(
                    Registry,
                    dead.Take(before).Concat(new[] { Good })
                        .Concat(dead.Skip(before)).ToArray());
                run.Build(Registry);

                Assert.AreEqual("Example Bot", run.Name());
                run.WaitUntilAsked(dead[before]);
                Assert.AreEqual("Example Bot", run.Name());
                Assert.AreEqual(
                    1 + before + 1 + 1,
                    run.Handler.Asked.Count(
                        url => url != RuleRequest.DirectoryUrl));
                Assert.IsTrue(run.IsReading);
            }
        }

        /// <summary>
        /// A request that is waiting goes on when its own card has been read,
        /// and not before.
        /// </summary>
        [TestMethod]
        public void AWaitingRequestGoesOnWithItsOwnCard()
        {
            const string last = "https://card.example/last";
            using (var run = new ReadRun())
            {
                run.List(Registry, Other, Good, last);
                run.Handler.Hold(Good, last);
                run.Build(Registry);
                var request = run.StartRequest();
                run.WaitUntilAsked(Good);
                Assert.IsTrue(run.WouldWait());

                run.Handler.LetGo(Good);

                Assert.AreEqual("Example Bot", NameOf(request));
                Assert.IsTrue(run.IsReading);
            }
        }

        /// <summary>
        /// A card whose fetch ends after its limit is left out, although all
        /// of it had been read before. It has the line of a fetch that did
        /// not finish, and is in the count.
        /// </summary>
        [TestMethod]
        public void ACardThatEndsAfterItsLimitIsLeftOut()
        {
            using (var run = new ReadRun())
            {
                run.Handler.Serve(Good, () => new ClosingContent(
                    CardText(Good, "Example Bot"),
                    Constants.JSON_MEDIA_TYPE,
                    () => run.Limits.RunOut().Wait()));
                run.Build(Registry);

                Assert.IsNull(run.Name());
                CollectionAssert.AreEqual(
                    new[]
                    {
                        CardLine(Good, Canceled),
                        CountLine(1, 1, Registry),
                    },
                    run.LinesOfReads());
                Assert.IsNull(run.Name());
            }
        }

        /// <summary>
        /// Requests wait for a card only within the first fetch timeout of
        /// the read. One that comes after that has what has been read so far,
        /// and is not held for the rest.
        /// </summary>
        [TestMethod]
        public void ARequestAfterTheFirstLimitIsNotHeld()
        {
            using (var run = new ReadRun())
            {
                run.Handler.Hold(Good);
                run.Build(Registry);
                run.StartReads();
                run.WaitUntilAsked(Good);
                run.Pass(Limit - TimeSpan.FromSeconds(1));
                Assert.IsTrue(run.WouldWait());

                run.Pass(TimeSpan.FromSeconds(1));
                Assert.IsFalse(run.WouldWait());
                Assert.IsNull(run.Name());
                Assert.IsTrue(run.IsReading);
            }
        }

        /// <summary>
        /// A request with no wait budget does not wait for a card, and has it
        /// once it is there.
        /// </summary>
        [TestMethod]
        public void ARequestWaitsNoLongerThanItsBudget()
        {
            using (var run = new ReadRun())
            {
                run.Handler.Hold(Good);
                run.Build(Registry);
                run.StartReads();
                run.WaitUntilAsked(Good);
                Assert.IsNull(run.Element.Registries.Find(
                    RuleRequest.DirectoryUrl,
                    CancellationToken.None,
                    new RequestWait(TimeSpan.Zero, () => 0)));
                using (var stopped = new CancellationTokenSource())
                {
                    stopped.Cancel();
                    Assert.ThrowsException<OperationCanceledException>(
                        () => run.Element.Registries.Find(
                            RuleRequest.DirectoryUrl,
                            stopped.Token,
                            new RequestWait(Limit, () => 0)));
                }
                run.Handler.LetGo(Good);
                run.WaitForReads();
                Assert.AreEqual(
                    "Example Bot",
                    run.Element.Registries.Find(
                        RuleRequest.DirectoryUrl,
                        CancellationToken.None,
                        new RequestWait(TimeSpan.Zero, () => 0)).ClientName);
            }
        }

        /// <summary>
        /// Where two cards of a registry name the same keys, the first one
        /// listed is used, and the other has a debug line. There is none
        /// where the two are in different registries.
        /// </summary>
        /// <param name="twoRegistries">
        /// True where each is in a registry of its own.
        /// </param>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void TheFirstOfTwoCardsWithTheSameKeysIsUsed(bool twoRegistries)
        {
            using (var run = new ReadRun())
            {
                run.Card(Other, "Second Bot");
                run.List(
                    Registry,
                    twoRegistries ? new[] { Good } : new[] { Good, Other });
                run.List(NextRegistry, Other);
                run.Build(twoRegistries
                    ? new[] { Registry, NextRegistry }
                    : new[] { Registry });
                run.StartReads();
                var lines = run.LinesOfReads();
                Assert.AreEqual("Example Bot", run.Name());
                CollectionAssert.AreEqual(
                    twoRegistries
                        ? new string[0]
                        : new[]
                        {
                            "Debug: The agent card at '" + Other + "' is " +
                            "ignored, because the agent card at '" + Good +
                            "' names the same keys and comes first in the " +
                            "registry.",
                        },
                    lines);
            }
        }

        /// <summary>
        /// A read that ends early says so, and the cards that are left are in
        /// the count. Another registry is read all the same.
        /// </summary>
        /// <param name="holdsThreads">
        /// Whether the client also holds the thread that calls it.
        /// </param>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void AReadThatEndsEarlyCountsWhatIsLeft(bool holdsThreads)
        {
            using (var run = new ReadRun())
            {
                var dead = Dead(80);
                run.Handler.IgnoresTokens = true;
                run.Handler.HoldsThreads = holdsThreads;
                run.Handler.Hold(dead);
                run.GraceOver.SetResult(true);
                run.List(Registry, dead);
                run.List(NextRegistry, Good);
                run.Build(Registry, NextRegistry);
                Assert.AreEqual("Example Bot", run.Name());
                run.WaitUntilAsked(dead[0]);
                // The limit made last can be one of the other registry.
                run.Limits.RunAllOut();

                CollectionAssert.AreEqual(
                    new[]
                    {
                        CardLine(dead[0], Canceled),
                        EndedLine(Registry, FetchRunning),
                        CountLine(80, 80, Registry),
                    },
                    run.LinesOfReads()
                        .Where(line => line.Contains(NextRegistry) == false &&
                            line.Contains(Good) == false)
                        .ToArray());
                Assert.AreEqual(1, run.Handler.Asked.Count(dead.Contains));
            }
        }

        /// <summary>
        /// The read also says so where it ends at its last fetch, or at that
        /// of the registry itself.
        /// </summary>
        /// <param name="held">What is being fetched.</param>
        [TestMethod]
        [DataRow(Good)]
        [DataRow(Registry)]
        public void AReadThatEndsAtItsLastFetchSaysSo(string held)
        {
            using (var run = new ReadRun())
            {
                run.Handler.IgnoresTokens = true;
                run.Handler.Hold(held);
                run.GraceOver.SetResult(true);
                run.Build(Registry);
                run.StartReads();
                run.WaitUntilAsked(held);
                run.Limits.RunOut();
                CollectionAssert.AreEqual(
                    held == Good
                        ? new[]
                        {
                            CardLine(Good, Canceled),
                            EndedLine(Registry, FetchRunning),
                            CountLine(1, 1, Registry),
                        }
                        : new[]
                        {
                            RegistryLine(Registry, Canceled),
                            EndedLine(Registry, FetchRunning),
                        },
                    run.LinesOfReads());
            }
        }

        /// <summary>
        /// A fetch that ends a little after its limit does not end the read.
        /// </summary>
        [TestMethod]
        public void AFetchThatEndsSoonAfterItsLimitDoesNotEndTheRead()
        {
            using (var run = new ReadRun())
            {
                run.Handler.IgnoresTokens = true;
                run.Handler.Hold(Other);
                run.List(Registry, Other, Good);
                run.Build(Registry);
                var request = run.StartRequest();
                run.WaitUntilAsked(Other);

                run.Limits.RunOut();
                run.Log.WaitFor(Other);
                run.AssertAsked(Good, 0);
                run.Handler.LetGo(Other);

                Assert.AreEqual("Example Bot", NameOf(request));
            }
        }

        /// <summary>
        /// A read that fails outside a fetch ends with a line, and the
        /// registry is read again an hour later.
        /// </summary>
        [TestMethod]
        public void AReadThatFailsOutsideAFetchEnds()
        {
            using (var run = new ReadRun())
            {
                run.Limits.Failure = new InvalidOperationException();
                run.Build(Registry);
                Assert.IsNull(run.Name());
                CollectionAssert.AreEqual(
                    new[]
                    {
                        RegistryLine(
                            Registry,
                            "the request failed with " +
                                "InvalidOperationException"),
                    },
                    run.LinesOfReads());

                run.Limits.Failure = null;
                run.PassMinutes(60);
                Assert.AreEqual("Example Bot", run.Name());
            }
        }

        /// <summary>
        /// The registry and each card have the whole fetch timeout, and where
        /// it sets no limit they have none.
        /// </summary>
        /// <param name="noLimit">Whether there is no limit.</param>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void EachFetchHasTheWholeTimeout(bool noLimit)
        {
            using (var run = new ReadRun())
            {
                var timeout = noLimit ? Timeout.InfiniteTimeSpan : Limit;
                run.Configuration.FetchTimeout = timeout;
                run.List(Registry, Other, Good);
                run.Handler.Asking = url => run.PassMinutes(4);
                run.Build(Registry);
                run.StartReads();
                run.WaitForReads();
                CollectionAssert.AreEqual(
                    new[] { timeout, timeout, timeout }, run.Limits.Times);
                Assert.AreEqual("Example Bot", run.Name());
            }
        }

        /// <summary>
        /// With no limit on a fetch, a request waits for its card while the
        /// read goes on, within its own budget.
        /// </summary>
        [TestMethod]
        public void WithNoLimitARequestWaitsWhileTheReadGoesOn()
        {
            using (var run = new ReadRun())
            {
                run.Configuration.FetchTimeout = Timeout.InfiniteTimeSpan;
                run.Handler.Hold(Good);
                run.Build(Registry);
                run.StartReads();
                run.WaitUntilAsked(Good);
                run.PassMinutes(600);
                Assert.IsTrue(run.WouldWait());
                var request = run.StartRequest();
                run.Handler.LetGo(Good);
                Assert.AreEqual("Example Bot", NameOf(request));
            }
        }

        /// <summary>
        /// The read starts no fetch once the element is closed, whether that
        /// is before the first one, during one, or between two. Nothing is
        /// then logged above debug, and nothing about time.
        /// </summary>
        /// <param name="at">
        /// The document that is asked for as the element is closed, or null
        /// for a close before the first.
        /// </param>
        /// <param name="between">
        /// True where that document is read before the element is closed.
        /// </param>
        /// <param name="asked">How many documents are asked for.</param>
        [TestMethod]
        [DataRow(null, false, 0)]
        [DataRow(Registry, false, 1)]
        [DataRow(Registry, true, 1)]
        [DataRow(Good, false, 2)]
        [DataRow(Good, true, 2)]
        public void NoFetchStartsAfterTheClose(
            string at,
            bool between,
            int asked)
        {
            using (var run = new ReadRun())
            {
                run.List(Registry, Good, Other);
                // What the element does first as it is disposed.
                void Close() => run.Element.Lines.Close();
                run.Handler.Asking = url =>
                {
                    if (url == at && between == false)
                    {
                        Close();
                    }
                };
                if (between)
                {
                    run.Handler.Serve(at, () => new ClosingContent(
                        at == Registry
                            ? Good + "\n" + Other
                            : CardText(Good, "Bot"),
                        at == Registry
                            ? "text/plain"
                            : Constants.JSON_MEDIA_TYPE,
                        Close));
                }
                run.Build(Registry);
                if (at == null)
                {
                    Close();
                }
                run.StartReads();

                var lines = run.LinesOfReads();
                Assert.AreEqual(asked, run.Handler.Asked.Length);
                foreach (var line in lines)
                {
                    StringAssert.StartsWith(line, "Debug: ");
                    Assert.IsFalse(line.Contains("running"), line);
                    Assert.IsFalse(line.Contains("Canceled"), line);
                }
            }
        }

        /// <summary>
        /// A card that is listed again in a registry is not fetched again,
        /// whether or not the first fetch worked. It is not counted, and has
        /// no line. Another registry that lists it fetches it for itself.
        /// </summary>
        [TestMethod]
        public void ACardThatIsListedAgainIsFetchedOnce()
        {
            const string missing = "https://card.example/missing";
            using (var run = new ReadRun())
            {
                run.List(Registry, missing, Good, Good, missing);
                run.List(NextRegistry, Good);
                run.Build(Registry, NextRegistry);
                run.StartReads();
                var lines = run.LinesOfReads();

                CollectionAssert.AreEqual(
                    new[]
                    {
                        CardLine(missing, "the response status was 404"),
                        CountLine(1, 2, Registry),
                    },
                    lines);
                run.AssertAsked(missing, 1);
                run.AssertAsked(Good, 2);
            }
        }

        /// <summary>
        /// Two registries that list a card that cannot be read have one
        /// warning for it, and a count each.
        /// </summary>
        [TestMethod]
        public void ACardOfTwoRegistriesHasOneWarning()
        {
            using (var run = new ReadRun())
            {
                run.Handler.Remove(Good);
                run.List(NextRegistry, Good);
                run.Build(Registry, NextRegistry);
                run.StartReads();
                CollectionAssert.AreEquivalent(
                    new[]
                    {
                        CardLine(Good, "the response status was 404"),
                        CardLine(Good, "the response status was 404")
                            .Replace("Warning: ", "Debug: "),
                        CountLine(1, 1, Registry),
                        CountLine(1, 1, NextRegistry),
                    },
                    run.LinesOfReads());
            }
        }

        /// <summary>
        /// Addresses are compared as they are written, so two that are not
        /// written alike are two cards.
        /// </summary>
        [TestMethod]
        [DataRow("https://card.example:443/good")]
        [DataRow("https://Card.Example/good")]
        [DataRow("https://card.example/Good")]
        [DataRow("https://card.example/good?a=1")]
        [DataRow("https://card.example:8443/good")]
        [DataRow("https://www.card.example/good")]
        public void ACardAtAnotherAddressIsFetched(string other)
        {
            using (var run = new ReadRun())
            {
                run.List(Registry, Good, other);
                run.Build(Registry);
                run.StartReads();
                CollectionAssert.Contains(
                    run.LinesOfReads(), CountLine(1, 2, Registry));
                Assert.AreEqual(3, run.Handler.Asked.Length);
            }
        }

        /// <summary>
        /// The limit that the tests above put another in the place of.
        /// </summary>
        [TestMethod]
        public void TheLimitOfAFetchEndsByItself()
        {
            using (var ended = new ManualResetEventSlim())
            using (var limit = new AgentSignatureConfiguration()
                .MakeLimit(TimeSpan.FromMilliseconds(1)))
            using (limit.Token.Register(ended.Set))
            {
                Assert.IsTrue(ended.Wait(Guard));
            }
        }

        private static string[] Dead(int count) =>
            Enumerable.Range(0, count)
                .Select(i => "https://dead" + i + ".example/card")
                .ToArray();

        private static string CardLine(string url, string reason) =>
            "Warning: The agent card at '" + url + "' could not be read " +
            "because " + reason + ". The signature status is unaffected.";

        private static string CountLine(int left, int all, string url) =>
            "Warning: " + left + " of the " + all + " agent cards in the " +
            "registry at '" + url + "' could not be read.";

        private static string EndedLine(string url, string reason) =>
            "Warning: The read of the agent card registry at '" + url +
            "' ended early because " + reason + ".";

        private static string RegistryLine(string url, string reason) =>
            "Warning: The agent card registry at '" + url + "' could not " +
            "be read because " + reason + ". The signature status is " +
            "unaffected.";

        /// <summary>
        /// Content that calls back once, as it is closed after it was read.
        /// </summary>
        private sealed class ClosingContent : StringContent
        {
            private Action _closed;

            public ClosingContent(string text, string type, Action closed)
                : base(text, System.Text.Encoding.UTF8, type)
            {
                _closed = closed;
            }

            protected override void Dispose(bool disposing)
            {
                Interlocked.Exchange(ref _closed, null)?.Invoke();
                base.Dispose(disposing);
            }
        }
    }
}
