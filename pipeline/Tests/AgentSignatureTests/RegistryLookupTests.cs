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
using FiftyOne.Pipeline.AgentSignature.Keys;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The name lookups of the reads of a registry, made by the element's own
    /// client. Each registry has a few places of its own for them.
    /// </summary>
    [TestClass]
    public class RegistryLookupTests
    {
        private const string First = "https://first.example/list";
        private const string Second = "https://second.example/list";

        /// <summary>
        /// A registry is fetched where there is a place for its lookup. Where
        /// there is none, the line says why, and the registry is fetched once
        /// a place is free.
        /// </summary>
        /// <param name="running">How many are running.</param>
        [TestMethod]
        [DataRow(0)]
        [DataRow(LookupPlaces.PLACES - 1)]
        [DataRow(LookupPlaces.PLACES)]
        public void ARegistryIsFetchedWhereThereIsAPlace(int running)
        {
            using (var run = new LookupRun())
            using (var reader = run.Reader(First))
            {
                var taken = running == LookupPlaces.PLACES;
                var held = run.Take(reader, running);
                run.Read(reader);
                Assert.AreEqual(taken ? 0 : 1, run.Count(First));
                CollectionAssert.AreEqual(
                    new[]
                    {
                        "Warning: The agent card registry at '" + First +
                        "' could not be read because " + (taken
                            ? "earlier host name lookups were still running"
                            : "the request failed with HostNotFound") +
                        ". The signature status is unaffected.",
                    },
                    run.Log.All);

                if (taken)
                {
                    var free = reader.Places.UntilOneIsFree();
                    held[2].SetResult(new IPAddress[0]);
                    Assert.IsTrue(free.Wait(ReadRun.Guard));
                    run.Read(reader);
                    Assert.AreEqual(1, run.Count(First));
                }
            }
        }

        /// <summary>
        /// The places belong to one registry, so the lookups for another
        /// registry and for a key directory go on.
        /// </summary>
        [TestMethod]
        public void EachRegistryHasPlacesOfItsOwn()
        {
            using (var run = new LookupRun())
            using (var first = run.Reader(First))
            using (var second = run.Reader(Second))
            {
                run.Take(first, LookupPlaces.PLACES);
                run.Read(second);
                Assert.AreEqual(1, run.Count(Second));
                Assert.IsFalse(run.Fetcher.FetchAsync(
                    RuleRequest.DirectoryUrl,
                    Constants.AGENT_TYPE_DIRECTORY,
                    CancellationToken.None).GetAwaiter().GetResult().Success);
                Assert.AreEqual(1, run.Count(RuleRequest.DirectoryUrl));
            }
        }

        /// <summary>
        /// A read that ends early at a lookup says so.
        /// </summary>
        [TestMethod]
        public void AReadThatEndsAtALookupSaysSo()
        {
            using (var run = new LookupRun())
            using (var reader = run.Reader(First))
            {
                run.Take(reader, LookupPlaces.PLACES - 1);
                run.Held = First;
                run.Read(reader);
                Assert.AreEqual(1, run.Count(First));
                Assert.IsNotNull(reader.Places.UntilOneIsFree());
                Assert.AreEqual(
                    "Warning: The read of the agent card registry at '" +
                        First + "' ended early because earlier host name " +
                        "lookups were still running.",
                    run.Log.All.Single(line => line.Contains("ended early")));
            }
        }

        /// <summary>
        /// An element with a client of its own looks up the names of its
        /// registries.
        /// </summary>
        [TestMethod]
        public void AnElementLooksUpItsRegistries()
        {
            using (var lookups = new LookupRun())
            using (var run = new ReadRun())
            {
                run.Configuration.Connector = lookups.Connector;
                run.Build(First, Second);
                run.StartReads();
                run.WaitForReads();
                Assert.AreEqual(1, lookups.Count(First));
                Assert.AreEqual(1, lookups.Count(Second));
            }
        }

        /// <summary>
        /// Readers of registries whose names no lookup finds.
        /// </summary>
        private sealed class LookupRun : IDisposable
        {
            private readonly List<string> _asked = new List<string>();
            private readonly List<TaskCompletionSource<IPAddress[]>> _held =
                new List<TaskCompletionSource<IPAddress[]>>();
            private readonly HandLimits _limits = new HandLimits();
            private readonly HttpClient _client;

            public LookupRun()
            {
                Connector = new CheckedConnector(
                    LookUp,
                    (point, token) => throw new IOException("not reached"));
                _client = Connector.CreateClient();
                Fetcher = new DirectoryFetcher(_client, Log, 100000);
            }

            public LineLog Log { get; } = new LineLog();

            public CheckedConnector Connector { get; }

            public DirectoryFetcher Fetcher { get; }

            /// <summary>
            /// The address whose lookup does not end, and whose fetch then
            /// reaches its limit.
            /// </summary>
            public string Held { get; set; }

            public int Count(string url)
            {
                lock (_asked)
                {
                    return _asked.Count(host => host == new Uri(url).Host);
                }
            }

            /// <summary>
            /// Make a reader, which gives a fetch past its limit the time it
            /// takes to end, and a lookup none.
            /// </summary>
            public RegistryReader Reader(string url)
            {
                RegistryReader reader = null;
                reader = new RegistryReader(
                    url,
                    Fetcher,
                    new AgentSignatureConfiguration
                    {
                        Connector = Connector,
                        MakeLimit = _limits.Make,
                        FetchGrace = () =>
                            reader.Running ?? Task.CompletedTask,
                    });
                return reader;
            }

            /// <summary>
            /// Take some places, with lookups that the test ends.
            /// </summary>
            public List<TaskCompletionSource<IPAddress[]>> Take(
                RegistryReader reader,
                int count)
            {
                var held = Enumerable.Range(0, count)
                    .Select(_ => new TaskCompletionSource<IPAddress[]>())
                    .ToList();
                _held.AddRange(held);
                foreach (var one in held)
                {
                    _ = reader.Places.ResolveAsync(
                        (host, token) => one.Task,
                        "held.example",
                        CancellationToken.None);
                }
                return held;
            }

            public void Read(RegistryReader reader)
            {
                var lines = new LaterLines(Fetcher.Lines);
                Assert.IsTrue(reader.ReadAsync(lines, () => { }, card => card)
                    .Wait(ReadRun.Guard));
                Assert.IsTrue(lines.WriteAll().Wait(ReadRun.Guard));
            }

            private Task<IPAddress[]> LookUp(
                string host, CancellationToken token)
            {
                lock (_asked)
                {
                    _asked.Add(host);
                }
                var answer = new TaskCompletionSource<IPAddress[]>();
                if (Held != null && host == new Uri(Held).Host)
                {
                    _held.Add(answer);
                    _limits.RunOut();
                }
                else
                {
                    answer.SetException(
                        new SocketException((int)SocketError.HostNotFound));
                }
                return answer.Task;
            }

            public void Dispose()
            {
                foreach (var held in _held)
                {
                    held.TrySetResult(new IPAddress[0]);
                }
                _client.Dispose();
            }
        }
    }
}
