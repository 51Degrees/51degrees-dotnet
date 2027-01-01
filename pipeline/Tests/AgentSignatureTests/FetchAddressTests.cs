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
using FiftyOne.Pipeline.AgentSignature.Keys;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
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
    /// A fetch connects only to an address the IANA Special-Purpose
    /// Address Registries do not mark as not globally reachable, and to no
    /// multicast or site-local address. The element's own client resolves a
    /// name once, checks each address, and connects only to an address that
    /// passed.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/fbed089ddd8f5c0be09e52ff87109333ffb5b5ff/pipeline-specification/pipeline-elements/agent-signature-element.md?plain=1#L621-L633">Specification</see>
    /// </summary>
    [TestClass]
    public class FetchAddressTests
    {
        /// <summary>
        /// An address in a block the registries mark as not globally
        /// reachable, or a multicast or site-local address, is refused. Each
        /// row is in a refused block, or carries an IPv4 address in one. An
        /// IPv4-mapped address is in such a block whatever it carries, so a
        /// URL that writes one is refused. A name that resolves to one is
        /// read as the IPv4 address, as OnlyCheckedAddressesAreKept shows.
        /// </summary>
        /// <param name="address">The address.</param>
        [TestMethod]
        [DataRow("0.1.2.3")]
        [DataRow("10.0.0.1")]
        [DataRow("100.64.0.1")]
        [DataRow("127.0.0.1")]
        [DataRow("169.254.169.254")]
        [DataRow("172.16.0.1")]
        [DataRow("192.0.0.1")]
        [DataRow("192.0.2.1")]
        [DataRow("192.88.99.1")]
        [DataRow("192.168.1.1")]
        [DataRow("198.18.0.1")]
        [DataRow("198.51.100.1")]
        [DataRow("203.0.113.1")]
        [DataRow("240.0.0.1")]
        [DataRow("255.255.255.255")]
        [DataRow("224.0.0.1")]
        [DataRow("239.255.255.250")]
        [DataRow("::1")]
        [DataRow("::")]
        [DataRow("::ffff:10.0.0.1")]
        [DataRow("::ffff:8.8.8.8")]
        [DataRow("64:ff9b:1::1")]
        [DataRow("100::1")]
        [DataRow("100:0:0:1::1")]
        [DataRow("2001::1")]
        [DataRow("2001:2::1")]
        [DataRow("2001:10::1")]
        [DataRow("2001:db8::1")]
        [DataRow("2002:808:808::1")]
        [DataRow("3fff::1")]
        [DataRow("5f00::1")]
        [DataRow("fc00::1")]
        [DataRow("fd00::1")]
        [DataRow("fe80::1")]
        [DataRow("fec0::")]
        [DataRow("fec0::1")]
        [DataRow("feff:ffff:ffff:ffff:ffff:ffff:ffff:ffff")]
        [DataRow("ff02::1")]
        [DataRow("::10.0.0.1")]
        [DataRow("64:ff9b::a00:1")]
        [DataRow("64:ff9b::7f00:1")]
        public void AnAddressNotGloballyReachableIsRefused(string address)
        {
            Assert.IsTrue(FetchAddresses.IsRefused(IPAddress.Parse(address)));
        }

        /// <summary>
        /// A public address is fetched, as is an address the registries
        /// mark as globally reachable inside a block they refuse, and an
        /// IPv6 address that carries a public IPv4 address.
        /// </summary>
        /// <param name="address">The address.</param>
        [TestMethod]
        [DataRow("8.8.8.8")]
        [DataRow("1.1.1.1")]
        [DataRow("192.0.0.9")]
        [DataRow("192.0.0.10")]
        [DataRow("2606:4700:4700::1111")]
        [DataRow("2001:1::1")]
        [DataRow("2001:3::1")]
        [DataRow("2001:4:112::1")]
        [DataRow("2001:20::1")]
        [DataRow("2001:30::1")]
        [DataRow("::8.8.8.8")]
        [DataRow("64:ff9b::808:808")]
        public void AGloballyReachableAddressIsFetched(string address)
        {
            Assert.IsFalse(FetchAddresses.IsRefused(IPAddress.Parse(address)));
        }

        /// <summary>
        /// The IPv4 address an IPv6 address carries is read from where each
        /// form puts it.
        /// </summary>
        /// <param name="address">The IPv6 address.</param>
        /// <param name="carried">The IPv4 address it carries.</param>
        [TestMethod]
        [DataRow("::ffff:1.2.3.4", "1.2.3.4")]
        [DataRow("::1.2.3.4", "1.2.3.4")]
        [DataRow("64:ff9b::102:304", "1.2.3.4")]
        [DataRow("64:ff9b:1:102:3:400::", "1.2.3.4")]
        [DataRow("2002:102:304::1", "1.2.3.4")]
        public void TheCarriedIPv4AddressIsRead(string address, string carried)
        {
            var bytes = FetchAddresses.CarriedIPv4(
                IPAddress.Parse(address).GetAddressBytes());
            Assert.AreEqual(carried, new IPAddress(bytes).ToString());
        }

        /// <summary>
        /// The addresses a name resolves to are kept in the resolver's
        /// order, without those that are refused. An IPv4 address given in
        /// its mapped form is read as the IPv4 address.
        /// </summary>
        [TestMethod]
        public async Task OnlyCheckedAddressesAreKept()
        {
            var connector = new CheckedConnector(
                Resolves("10.0.0.1", "::ffff:8.8.4.4", "fe80::1", "1.1.1.1"),
                Refuses);
            var addresses = await connector.CheckedAddressesAsync(
                "directory.example", CancellationToken.None);
            CollectionAssert.AreEqual(
                new[] { "8.8.4.4", "1.1.1.1" },
                addresses.Select(a => a.ToString()).ToArray());
        }

        /// <summary>
        /// The connection goes to the first checked address that answers,
        /// and to no refused address.
        /// </summary>
        [TestMethod]
        public async Task TheConnectionGoesToACheckedAddress()
        {
            var tried = new List<IPEndPoint>();
            var connector = new CheckedConnector(
                Resolves("127.0.0.1", "9.9.9.9", "1.1.1.1"),
                (endPoint, token) =>
                {
                    tried.Add(endPoint);
                    if (endPoint.Address.Equals(IPAddress.Parse("9.9.9.9")))
                    {
                        throw new SocketException(
                            (int)SocketError.ConnectionRefused);
                    }
                    return Task.FromResult<Stream>(new MemoryStream());
                });
            using (await connector.ConnectAsync(
                "directory.example", 443, CancellationToken.None))
            {
            }
            CollectionAssert.AreEqual(
                new[] { "9.9.9.9:443", "1.1.1.1:443" },
                tried.Select(e => e.ToString()).ToArray());
        }

        /// <summary>
        /// Where no address of the name passes, nothing is connected to and
        /// the connection fails as a refused address.
        /// </summary>
        /// <param name="host">The name, or an address written in it.</param>
        [TestMethod]
        [DataRow("directory.example")]
        [DataRow("10.1.2.3")]
        [DataRow("[::1]")]
        public async Task ANameWithNoCheckedAddressIsRefused(string host)
        {
            var tried = 0;
            var connector = new CheckedConnector(
                Resolves("127.0.0.1", "192.168.0.1"),
                (endPoint, token) =>
                {
                    tried++;
                    return Task.FromResult<Stream>(new MemoryStream());
                });
            try
            {
                await connector.ConnectAsync(host, 443, CancellationToken.None);
                Assert.Fail("Expected the connection to be refused.");
            }
            catch (RefusedAddressException)
            {
            }
            Assert.AreEqual(0, tried);
        }

        /// <summary>
        /// An address written in place of a name is checked as it is, and
        /// the resolver is not asked.
        /// </summary>
        [TestMethod]
        public async Task AnAddressWrittenInTheUrlIsNotResolved()
        {
            var resolved = 0;
            var connector = new CheckedConnector(
                (host, token) =>
                {
                    resolved++;
                    return Task.FromResult(new IPAddress[0]);
                },
                Refuses);
            var addresses = await connector.CheckedAddressesAsync(
                "8.8.8.8", CancellationToken.None);
            Assert.AreEqual(0, resolved);
            Assert.AreEqual("8.8.8.8", addresses.Single().ToString());
        }

        /// <summary>
        /// The element's own client fails a request to a name with no
        /// checked address, with the refusal in the failure, and makes no
        /// connection. In the .NET Standard 2.0 build the client is the
        /// element's own handler, and in the other build the system's.
        /// </summary>
        [TestMethod]
        public async Task TheOwnClientRefusesANameWithNoCheckedAddress()
        {
            var tried = 0;
            var connector = new CheckedConnector(
                Resolves("10.0.0.1", "fe80::1"),
                (endPoint, token) =>
                {
                    tried++;
                    return Task.FromResult<Stream>(new MemoryStream());
                });
            using (var client = connector.CreateClient())
            {
                try
                {
                    await client.GetAsync("https://directory.example/keys");
                    Assert.Fail("Expected the request to be refused.");
                }
                catch (System.Exception exception)
                {
                    var refused = false;
                    for (var e = exception; e != null; e = e.InnerException)
                    {
                        refused |= e is RefusedAddressException;
                    }
                    Assert.IsTrue(refused, exception.ToString());
                }
            }
            Assert.AreEqual(0, tried);
        }

        /// <summary>
        /// The element's own client uses no proxy. In the .NET
        /// Standard 2.0 build its handler sends each request itself, and in
        /// the other build the system's handler is told to use none.
        /// </summary>
        [TestMethod]
        public void TheOwnClientUsesNoProxy()
        {
            using (var handler = CheckedConnector.Default.CreateHandler())
            {
#if NETCOREAPP && !STANDARD_TESTS
                Assert.IsFalse(((SocketsHttpHandler)handler).UseProxy);
#else
                Assert.IsInstanceOfType(handler, typeof(CheckedHttpHandler));
#endif
            }
        }

#if NETCOREAPP && !STANDARD_TESTS
        /// <summary>
        /// The element's own client closes a connection after its fetch.
        /// </summary>
        [TestMethod]
        public async Task TheOwnClientClosesAConnectionAfterItsFetch()
        {
            var connection = new AnsweringStream();
            var connector = new CheckedConnector(
                (host, token) => Task.FromResult(
                    new[] { IPAddress.Parse("8.8.8.8") }),
                (address, token) => Task.FromResult<Stream>(connection));
            using (var client = connector.CreateClient())
            {
                Assert.AreEqual("{}", await client.GetStringAsync(
                    "http://directory.example/"));
                await connection.Closed.WaitAsync(TimeSpan.FromSeconds(30));
            }
        }

        /// <summary>
        /// The element's own client closes a connection that was not used.
        /// </summary>
        [TestMethod]
        public async Task TheOwnClientClosesAConnectionThatWasNotUsed()
        {
            var connection = new AnsweringStream();
            var connecting = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var made = new TaskCompletionSource<Stream>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var connector = new CheckedConnector(
                (host, token) => Task.FromResult(
                    new[] { IPAddress.Parse("8.8.8.8") }),
                (address, token) =>
                {
                    connecting.TrySetResult(true);
                    return made.Task;
                });
            using (var client = connector.CreateClient())
            using (var end = new CancellationTokenSource())
            {
                var fetch = client.GetStringAsync(
                    "http://directory.example/", end.Token);
                await connecting.Task.WaitAsync(TimeSpan.FromSeconds(30));
                end.Cancel();
                await Assert.ThrowsAsync<TaskCanceledException>(() => fetch);
                made.SetResult(connection);
                await connection.Closed.WaitAsync(TimeSpan.FromSeconds(30));
            }
        }

        /// <summary>
        /// A connection to a server that gives one answer.
        /// </summary>
        private sealed class AnsweringStream : MemoryStream
        {
            private readonly TaskCompletionSource<bool> _asked =
                new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly TaskCompletionSource<bool> _closed =
                new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
            private bool _answered;

            public Task Closed => _closed.Task;

            public override async ValueTask<int> ReadAsync(
                Memory<byte> buffer, CancellationToken token = default)
            {
                // A read of no bytes waits for some to come.
                await (_answered ? _closed.Task : _asked.Task);
                if (_answered || buffer.Length == 0)
                {
                    return 0;
                }
                _answered = true;
                return System.Text.Encoding.ASCII.GetBytes(
                    "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\n{}",
                    buffer.Span);
            }

            public override ValueTask WriteAsync(
                ReadOnlyMemory<byte> buffer, CancellationToken token = default)
            {
                _asked.TrySetResult(true);
                return default;
            }

            protected override void Dispose(bool disposing)
            {
                _closed.TrySetResult(true);
                base.Dispose(disposing);
            }
        }
#endif

        /// <summary>
        /// The element's own client asks for TLS 1.2 and 1.3 in each build,
        /// and on .NET Framework for TLS 1.2 alone.
        /// </summary>
        [TestMethod]
        public void TheOwnClientAsksForTls12And13()
        {
            // The values of Tls12 and Tls13, so that nothing here follows
            // from what the element says of itself.
            const int tls12 = 3072;
#if !NETFRAMEWORK
            const int tls13 = 12288;
#endif
#if NETCOREAPP && !STANDARD_TESTS
            using (var handler = (SocketsHttpHandler)CheckedConnector.Default
                .CreateHandler())
            {
                Assert.AreEqual(
                    tls12 + tls13, (int)handler.SslOptions.EnabledSslProtocols);
            }
#elif NETFRAMEWORK
            Assert.AreEqual(tls12, (int)CheckedHttpHandler.Protocols);
#else
            Assert.AreEqual(tls12 + tls13, (int)CheckedHttpHandler.Protocols);
#endif
        }

        /// <summary>
        /// A URL that writes a refused address is refused before any
        /// request, and one that writes a name or a public address is not.
        /// </summary>
        /// <param name="url">The URL.</param>
        /// <param name="safe">Whether it may be fetched.</param>
        [TestMethod]
        [DataRow("https://198.18.0.1/keys", false)]
        [DataRow("https://[64:ff9b::a00:1]/keys", false)]
        [DataRow("https://[ff02::1]/keys", false)]
        [DataRow("https://8.8.8.8/keys", true)]
        [DataRow("https://directory.example/keys", true)]
        public void AUrlWritingARefusedAddressIsRefused(string url, bool safe)
        {
            Assert.AreEqual(safe, DirectoryFetcher.IsSafeUrl(url));
        }

        /// <summary>
        /// A host that writes an IPv4 address in another form is read as that
        /// address, and the same addresses are refused.
        /// </summary>
        /// <param name="host">The host.</param>
        /// <param name="address">The address it is read as.</param>
        [TestMethod]
        [DataRow("127.1", "127.0.0.1")]
        [DataRow("0x7f.1", "127.0.0.1")]
        [DataRow("0x7f000001", "127.0.0.1")]
        [DataRow("2130706433", "127.0.0.1")]
        [DataRow("0177.0.0.1", "127.0.0.1")]
        [DataRow("10.258", "10.0.1.2")]
        [DataRow("0x0a000102", "10.0.1.2")]
        public void AnAddressInAnotherFormIsRefused(string host, string address)
        {
            var url = "https://" + host + "/keys";
            Assert.AreEqual(address, new System.Uri(url).Host);
            Assert.IsFalse(DirectoryFetcher.IsSafeUrl(url));

            using (var handler = new FakeHttpHandler())
            using (var client = new HttpClient(handler, false))
            {
                AssertUnavailable(host, client);
                Assert.AreEqual(0, handler.CallCount);
            }
            var resolved = 0;
            var tried = 0;
            var connector = new CheckedConnector(
                (name, token) =>
                {
                    Interlocked.Increment(ref resolved);
                    return Task.FromResult(
                        new[] { IPAddress.Parse("8.8.8.8") });
                },
                (endPoint, token) =>
                {
                    Interlocked.Increment(ref tried);
                    throw new IOException("Not connected.");
                });
            using (var client = connector.CreateClient())
            {
                AssertUnavailable(host, client);
            }
            Assert.AreEqual(0, resolved);
            Assert.AreEqual(0, tried);
        }

        /// <summary>
        /// An IPv4 address with a dot at its end is read as a name. The
        /// element's own client resolves it and checks what it resolves to.
        /// </summary>
        [TestMethod]
        public void AnAddressWithADotAtItsEndIsCheckedAsAName()
        {
            const string host = "127.0.0.1.";
            var resolved = new ConcurrentBag<string>();
            var tried = 0;
            var connector = new CheckedConnector(
                (name, token) =>
                {
                    resolved.Add(name);
                    return Task.FromResult(new[] { IPAddress.Loopback });
                },
                (endPoint, token) =>
                {
                    Interlocked.Increment(ref tried);
                    throw new IOException("Not connected.");
                });
            using (var client = connector.CreateClient())
            {
                AssertUnavailable(host, client);
            }
            Assert.AreEqual(host, resolved.Single());
            Assert.AreEqual(0, tried);
        }

        /// <summary>
        /// Send a signed request that names a key set at the host, and check
        /// that the keys could not be had.
        /// </summary>
        private static void AssertUnavailable(string host, HttpClient client)
        {
            const string type = ";type=" + Constants.AGENT_TYPE_JWKS_URI;
            var element = new AgentSignatureElementBuilder(
                NullLoggerFactory.Instance)
                .SetHttpClient(client)
                .SetClock(() => RuleRequest.Now)
                .SetWaitBudget(System.TimeSpan.FromSeconds(30))
                .Build();
            using (var pipeline = new PipelineBuilder(
                NullLoggerFactory.Instance)
                .AddFlowElement(element)
                .Build())
            using (var data = pipeline.CreateFlowData())
            {
                foreach (var entry in RuleRequest.Evidence(new SigningOptions
                {
                    SignatureAgent = "https://" + host + "/keys",
                    SignatureAgentHeaderParameters = type,
                    SignatureAgentSignedParameters = type,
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

        private static System.Func<string, CancellationToken, Task<IPAddress[]>>
            Resolves(params string[] addresses) =>
            (host, token) => Task.FromResult(
                addresses.Select(IPAddress.Parse).ToArray());

        private static Task<Stream> Refuses(
            IPEndPoint endPoint,
            CancellationToken token) =>
            throw new SocketException((int)SocketError.ConnectionRefused);
    }
}
