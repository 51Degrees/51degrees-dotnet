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
using FiftyOne.Pipeline.AgentSignature.Keys;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Org.BouncyCastle.Asn1.Pkcs;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests.Standard
{
    /// <summary>
    /// In the build .NET Framework loads, the element sends its own
    /// requests over a connection it makes to a checked address. It
    /// authenticates TLS against the host name, follows no redirect, reads
    /// each kind of body, and ends on the fetch's time limit.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/fbed089ddd8f5c0be09e52ff87109333ffb5b5ff/pipeline-specification/pipeline-elements/agent-signature-element.md?plain=1#L621-L633">Specification</see>
    /// </summary>
    [TestClass]
    public class CheckedHttpHandlerTests
    {
        private const string Host = "directory.example";
        private const string Url = "https://" + Host + "/keys?x=1";

        /// <summary>
        /// A body of a stated length is read, and the response's headers
        /// are given as they were sent.
        /// </summary>
        [TestMethod]
        public async Task ABodyOfAStatedLengthIsRead()
        {
            using (var server = new TlsServer("directory.example",
                "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n" +
                "Signature: sig1=:AA==:\r\nContent-Length: 11\r\n\r\n" +
                "{\"keys\":[]}"))
            using (var client = server.Client())
            using (var response = await client.GetAsync(Url))
            {
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
                Assert.AreEqual("{\"keys\":[]}",
                    await response.Content.ReadAsStringAsync());
                Assert.AreEqual("application/json",
                    response.Content.Headers.ContentType.MediaType);
                Assert.AreEqual("sig1=:AA==:",
                    string.Join(",", response.Headers.GetValues("Signature")));
            }
        }

        /// <summary>
        /// A chunked body is read whole, past its chunk extensions and its
        /// trailer.
        /// </summary>
        [TestMethod]
        public async Task AChunkedBodyIsRead()
        {
            using (var server = new TlsServer("directory.example",
                "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n" +
                "5;ext=1\r\n{\"key\r\n6\r\ns\":[]}\r\n0\r\nX-Trailer: y\r\n\r\n"))
            using (var client = server.Client())
            {
                Assert.AreEqual("{\"keys\":[]}", await client.GetStringAsync(Url));
            }
        }

        /// <summary>
        /// A body with no length is read to the end of the connection.
        /// </summary>
        [TestMethod]
        public async Task ABodyWithNoLengthIsReadToTheEnd()
        {
            using (var server = new TlsServer("directory.example",
                "HTTP/1.1 200 OK\r\n\r\n{\"keys\":[]}"))
            using (var client = server.Client())
            {
                Assert.AreEqual("{\"keys\":[]}", await client.GetStringAsync(Url));
            }
        }

        /// <summary>
        /// The request asks for the path and query of the URL, names the
        /// host, carries the request's headers, and closes the connection.
        /// </summary>
        [TestMethod]
        public async Task TheRequestIsWritten()
        {
            using (var server = new TlsServer("directory.example",
                "HTTP/1.1 204 No Content\r\n\r\n"))
            using (var client = server.Client())
            {
                var request = new HttpRequestMessage(HttpMethod.Get, Url);
                request.Headers.TryAddWithoutValidation(
                    "Accept", "application/http-message-signatures-directory+json");
                using (await client.SendAsync(request))
                {
                }
                var text = server.Request;
                StringAssert.StartsWith(text, "GET /keys?x=1 HTTP/1.1\r\n");
                StringAssert.Contains(text, "\r\nHost: directory.example\r\n");
                StringAssert.Contains(text,
                    "\r\nAccept: application/http-message-signatures-directory+json\r\n");
                StringAssert.Contains(text, "\r\nConnection: close\r\n");
            }
        }

        /// <summary>
        /// The Host header of a URL that writes an IPv6 address keeps the
        /// brackets.
        /// </summary>
        [TestMethod]
        public async Task AnIPv6HostKeepsItsBrackets()
        {
            using (var server = new TlsServer("directory.example",
                "HTTP/1.1 204 No Content\r\n\r\n"))
            using (var client = server.Client(acceptAnyName: true))
            using (await client.GetAsync("https://[2606:4700:4700::1111]/keys"))
            {
                StringAssert.Contains(server.Request,
                    "\r\nHost: [2606:4700:4700::1111]\r\n");
            }
        }

        /// <summary>
        /// A body that ends before its stated length, or a chunk whose size
        /// can't be read, fails the read rather than giving a short body.
        /// </summary>
        /// <param name="answer">The response.</param>
        [TestMethod]
        [DataRow("HTTP/1.1 200 OK\r\nContent-Length: 20\r\n\r\n{\"keys\":[]}")]
        [DataRow("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\nzz\r\n{}\r\n0\r\n\r\n")]
        public async Task ABrokenBodyFailsTheRead(string answer)
        {
            using (var server = new TlsServer("directory.example", answer))
            using (var client = server.Client())
            {
                var e = await AssertThrows<Exception>(
                    () => client.GetStringAsync(Url));
                Assert.IsTrue(
                    e is IOException || e is HttpRequestException,
                    "Expected the read to fail on the body, got " + e);
                Assert.AreEqual(1, server.Requests,
                    "Expected the request to reach the server.");
            }
        }

        /// <summary>
        /// Spaces and tabs around a header's value are not part of it, and
        /// a byte outside ASCII is.
        /// </summary>
        [TestMethod]
        public async Task OnlySpacesAndTabsAreTrimmedFromAHeader()
        {
            using (var server = new TlsServer("directory.example",
                "HTTP/1.1 204 No Content\r\nX-Plain: \t a \t\r\n" +
                "X-Marked: \u00a0a\u0085\r\n\r\n"))
            using (var client = server.Client())
            using (var response = await client.GetAsync(Url))
            {
                Assert.AreEqual(
                    "a", string.Join("|", response.Headers.GetValues("X-Plain")));
                Assert.AreEqual(
                    "\u00a0a\u0085",
                    string.Join("|", response.Headers.GetValues("X-Marked")));
            }
        }

        /// <summary>
        /// A redirect is given back as it is and not followed, so the
        /// server sees one request.
        /// </summary>
        [TestMethod]
        public async Task ARedirectIsNotFollowed()
        {
            using (var server = new TlsServer("directory.example",
                "HTTP/1.1 302 Found\r\nLocation: https://other.example/\r\n" +
                "Content-Length: 0\r\n\r\n"))
            using (var client = server.Client())
            using (var response = await client.GetAsync(Url))
            {
                Assert.AreEqual(HttpStatusCode.Found, response.StatusCode);
                Assert.AreEqual(1, server.Requests);
            }
        }

        /// <summary>
        /// Headers longer than the limit are refused.
        /// </summary>
        [TestMethod]
        public async Task HeadersOverTheLimitAreRefused()
        {
            var big = new string('a', CheckedHttpHandler.MaxResponseHeaderBytes);
            using (var server = new TlsServer("directory.example",
                "HTTP/1.1 200 OK\r\nX-Big: " + big + "\r\n\r\n"))
            using (var client = server.Client())
            {
                await AssertThrows<HttpRequestException>(
                    () => client.GetAsync(Url));
            }
        }

        /// <summary>
        /// A certificate for another name is refused, with the chain left
        /// out of the decision so the test certificate's own root counts.
        /// </summary>
        [TestMethod]
        public async Task ACertificateForAnotherNameIsRefused()
        {
            using (var server = new TlsServer("other.example",
                "HTTP/1.1 200 OK\r\nContent-Length: 0\r\n\r\n"))
            using (var client = server.Client())
            {
                var e = await AssertThrows<HttpRequestException>(
                    () => client.GetAsync(Url));
                Assert.IsInstanceOfType(
                    e.InnerException, typeof(AuthenticationException));
                Assert.AreEqual(0, server.Requests);
            }
        }

        /// <summary>
        /// The handler's own check takes a certificate only where the
        /// system found nothing wrong with it, so a certificate for another
        /// name, or one whose chain doesn't validate, is refused.
        /// </summary>
        /// <param name="errors">What the system found.</param>
        /// <param name="taken">Whether the certificate is taken.</param>
        [TestMethod]
        [DataRow(SslPolicyErrors.None, true)]
        [DataRow(SslPolicyErrors.RemoteCertificateNameMismatch, false)]
        [DataRow(SslPolicyErrors.RemoteCertificateChainErrors, false)]
        [DataRow(SslPolicyErrors.RemoteCertificateNotAvailable, false)]
        public void OnlyAValidCertificateIsTaken(
            SslPolicyErrors errors,
            bool taken)
        {
            Assert.AreEqual(taken,
                CheckedHttpHandler.AcceptsOnlyAValidCertificate(
                    null, null, null, errors));
        }

        /// <summary>
        /// The TLS versions the handler asks for are taken by the runtime
        /// it runs on, .NET Framework included, and none is older than
        /// TLS 1.2. Over a stream that fails, the handshake fails on the
        /// stream, never on the versions given.
        /// </summary>
        [TestMethod]
        public async Task TheTlsVersionsAreTakenByTheRuntime()
        {
            var protocols = CheckedHttpHandler.Protocols;
            Assert.IsTrue(
                (protocols & SslProtocols.Tls12) == SslProtocols.Tls12,
                "TLS 1.2 is offered.");
#pragma warning disable CS0618, SYSLIB0039
            var older = SslProtocols.Ssl2 | SslProtocols.Ssl3 |
                SslProtocols.Tls | SslProtocols.Tls11;
#pragma warning restore CS0618, SYSLIB0039
            Assert.AreEqual(SslProtocols.None, protocols & older,
                "Nothing older than TLS 1.2 is offered.");
            using (var tls = new SslStream(new FailingStream(), false))
            {
                try
                {
                    await tls.AuthenticateAsClientAsync(
                        Host, null, protocols, false);
                    Assert.Fail("Expected the handshake to fail.");
                }
                catch (ArgumentException e)
                {
                    Assert.Fail("The runtime refused the versions: " + e);
                }
                catch (Exception)
                {
                    // The stream failed, as it should.
                }
            }
        }

        /// <summary>
        /// A connection whose reads and writes ignore the tokens they are
        /// given, as a read on .NET Framework does once it has started.
        /// </summary>
        private sealed class TokenIgnoringStream : Stream
        {
            private readonly Stream _inner;

            public TokenIgnoringStream(Stream inner)
            {
                _inner = inner;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override void Flush() => _inner.Flush();

            public override int Read(byte[] buffer, int offset, int count) =>
                _inner.Read(buffer, offset, count);

            public override Task<int> ReadAsync(
                byte[] buffer, int offset, int count, CancellationToken token) =>
                _inner.ReadAsync(buffer, offset, count, CancellationToken.None);

#if NETCOREAPP
            public override ValueTask<int> ReadAsync(
                Memory<byte> buffer, CancellationToken token = default) =>
                _inner.ReadAsync(buffer, CancellationToken.None);
#endif

            public override void Write(byte[] buffer, int offset, int count) =>
                _inner.Write(buffer, offset, count);

            public override Task WriteAsync(
                byte[] buffer, int offset, int count, CancellationToken token) =>
                _inner.WriteAsync(buffer, offset, count, CancellationToken.None);

            public override long Seek(long offset, SeekOrigin origin) =>
                throw new NotSupportedException();

            public override void SetLength(long value) =>
                throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    _inner.Dispose();
                }
                base.Dispose(disposing);
            }
        }

        /// <summary>
        /// A stream whose every read and write fails.
        /// </summary>
        private sealed class FailingStream : MemoryStream
        {
            public override int Read(byte[] buffer, int offset, int count) =>
                throw new IOException("This stream fails.");

            public override void Write(byte[] buffer, int offset, int count) =>
                throw new IOException("This stream fails.");
        }

        /// <summary>
        /// With the handler's own check, the test certificate is refused,
        /// because no system trusts its root.
        /// </summary>
        [TestMethod]
        public async Task AnUntrustedCertificateIsRefused()
        {
            using (var server = new TlsServer("directory.example",
                "HTTP/1.1 200 OK\r\nContent-Length: 0\r\n\r\n"))
            using (var client = new HttpClient(new CheckedHttpHandler(
                server.Connector())))
            {
                await AssertThrows<HttpRequestException>(
                    () => client.GetAsync(Url));
            }
        }

        /// <summary>
        /// A name with no checked address is refused, and nothing is
        /// connected to.
        /// </summary>
        [TestMethod]
        public async Task ANameWithNoCheckedAddressIsRefused()
        {
            using (var server = new TlsServer("directory.example",
                "HTTP/1.1 200 OK\r\nContent-Length: 0\r\n\r\n",
                "10.0.0.1"))
            using (var client = server.Client())
            {
                await AssertThrows<RefusedAddressException>(
                    () => client.GetAsync(Url));
                Assert.AreEqual(0, server.Connections.Count);
            }
        }

        /// <summary>
        /// The connection goes to the checked address of the name.
        /// </summary>
        [TestMethod]
        public async Task TheConnectionGoesToTheCheckedAddress()
        {
            using (var server = new TlsServer("directory.example",
                "HTTP/1.1 204 No Content\r\n\r\n",
                "127.0.0.1", "8.8.8.8"))
            using (var client = server.Client())
            using (await client.GetAsync(Url))
            {
                CollectionAssert.AreEqual(
                    new[] { "8.8.8.8:443" },
                    server.Connections);
            }
        }

        /// <summary>
        /// The fetch's time limit ends the fetch at each stage: while the
        /// server never answers the TLS handshake, while it sends nothing
        /// after the handshake, and while it sends the body slowly. The
        /// connection ignores the tokens its reads are given, as a read on
        /// .NET Framework does once it has started, so only the handler's
        /// closing of the connection ends the fetch.
        /// </summary>
        /// <param name="stage">Where the server stops.</param>
        [TestMethod]
        [Timeout(30000)]
        [DataRow("handshake")]
        [DataRow("headers")]
        [DataRow("body")]
        public async Task TheTimeLimitEndsTheFetch(string stage)
        {
            using (var server = new TlsServer("directory.example",
                stage == "body"
                    ? "HTTP/1.1 200 OK\r\nContent-Length: 100\r\n\r\n{"
                    : stage == "handshake" ? NoHandshake : null))
            using (var client = server.Client(ignoreTokens: true))
            using (var source = new CancellationTokenSource(
                TimeSpan.FromMilliseconds(500)))
            {
                var started = DateTime.UtcNow;
                await AssertThrows<OperationCanceledException>(async () =>
                {
                    using (var response = await client.SendAsync(
                        new HttpRequestMessage(HttpMethod.Get, Url),
                        HttpCompletionOption.ResponseHeadersRead,
                        source.Token))
                    using (var body = await response.Content.ReadAsStreamAsync())
                    {
                        var buffer = new byte[100];
                        while (await body.ReadAsync(
                            buffer, 0, buffer.Length, source.Token) > 0)
                        {
                        }
                    }
                });
                Assert.IsTrue(
                    DateTime.UtcNow - started < TimeSpan.FromSeconds(10),
                    "The fetch went on past its time limit.");
            }
        }

        /// <summary>
        /// Where the wait for a lookup is canceled and the lookup fails
        /// afterwards, its exception is read, so it does not count as
        /// unobserved.
        /// </summary>
        [TestMethod]
        public void ALookupThatFailsAfterTheWaitIsObserved()
        {
            var late = "late " + Guid.NewGuid();
            var unobserved = 0;
            EventHandler<UnobservedTaskExceptionEventArgs> seen = (_, e) =>
            {
                if (e.Exception.ToString().Contains(late))
                {
                    Interlocked.Increment(ref unobserved);
                }
            };
            TaskScheduler.UnobservedTaskException += seen;
            try
            {
                CancelTheWaitThenFail(late);
                for (var i = 0; i < 10; i++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }
            }
            finally
            {
                TaskScheduler.UnobservedTaskException -= seen;
            }
            Assert.AreEqual(0, unobserved);
        }

        // Not inlined, so that nothing here still holds the lookup when the
        // caller collects it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CancelTheWaitThenFail(string late)
        {
            var lookup = new TaskCompletionSource<IPAddress[]>();
            using (var source = new CancellationTokenSource())
            {
                var waiting = CheckedConnector.ResolveAsync(
                    "directory.example", source.Token, _ => lookup.Task);
                Assert.IsFalse(waiting.IsCompleted);
                source.Cancel();
                AssertThrows<OperationCanceledException>(() => waiting)
                    .GetAwaiter().GetResult();
            }
            lookup.SetException(new InvalidOperationException(late));
        }

        /// <summary>
        /// A lookup that has finished leaves nothing registered on the
        /// token, and one that has not finished has its registration there.
        /// A canceled token runs each registration it holds in the context
        /// it was made in, and the test counts those.
        /// </summary>
        /// <param name="finished">Whether the lookup finishes.</param>
        /// <param name="waits">
        /// Whether it is waited for before that.
        /// </param>
        [TestMethod]
        [DataRow(true, false)]
        [DataRow(true, true)]
        [DataRow(false, true)]
        public void ALookupLeavesNothingOnTheToken(bool finished, bool waits)
        {
            var addresses = new[] { IPAddress.Parse("192.0.2.1") };
            var lookup = new TaskCompletionSource<IPAddress[]>();
            if (waits == false)
            {
                lookup.SetResult(addresses);
            }
            var ran = 0;
            var mark = new AsyncLocal<bool>(change =>
            {
                if (change.ThreadContextChanged && change.CurrentValue)
                {
                    Interlocked.Increment(ref ran);
                }
            });
            using (var source = new CancellationTokenSource())
            {
                mark.Value = true;
                var waiting = CheckedConnector.ResolveAsync(
                    "directory.example", source.Token, _ => lookup.Task);
                mark.Value = false;
                if (finished)
                {
                    lookup.TrySetResult(addresses);
                    Assert.AreSame(
                        addresses, waiting.GetAwaiter().GetResult());
                }
                Interlocked.Exchange(ref ran, 0);
                source.Cancel();
                Assert.AreEqual(finished, Volatile.Read(ref ran) == 0);
            }
        }

        private static async Task<T> AssertThrows<T>(Func<Task> action)
            where T : Exception
        {
            try
            {
                await action();
            }
            catch (T expected)
            {
                return expected;
            }
            catch (Exception other)
            {
                Assert.Fail("Expected " + typeof(T).Name + ", got " + other);
            }
            Assert.Fail("Expected " + typeof(T).Name + ".");
            return null;
        }

        /// <summary>
        /// A TLS server on the loopback address that answers each request
        /// with the text given, or with nothing, and counts them. The
        /// handler under test is given a connector that resolves the host
        /// to the addresses given and connects to this server whichever
        /// checked address it is handed.
        /// </summary>
        /// <summary>
        /// The answer of a server that takes the connection and never
        /// answers the TLS handshake.
        /// </summary>
        private const string NoHandshake = "no handshake";

        private sealed class TlsServer : IDisposable
        {
            private readonly TcpListener _listener;
            private readonly X509Certificate2 _certificate;
            private readonly string _answer;
            private readonly string[] _addresses;
            private readonly CancellationTokenSource _stop =
                new CancellationTokenSource();
            private readonly StringBuilder _request = new StringBuilder();
            private int _requests;

            public TlsServer(
                string name,
                string answer,
                params string[] addresses)
            {
                _certificate = Certificate(name);
                _answer = answer;
                _addresses = addresses.Length == 0
                    ? new[] { "8.8.8.8" }
                    : addresses;
                _listener = new TcpListener(IPAddress.Loopback, 0);
                _listener.Start();
                Task.Run(ServeAsync);
            }

            public List<string> Connections { get; } = new List<string>();

            public int Requests => Volatile.Read(ref _requests);

            public string Request
            {
                get
                {
                    lock (_request)
                    {
                        return _request.ToString();
                    }
                }
            }

            /// <summary>
            /// A connector that resolves to the server's addresses and
            /// connects to the server.
            /// </summary>
            public CheckedConnector Connector(bool ignoreTokens = false) =>
                new CheckedConnector(
                    (host, token) => Task.FromResult(
                        Array.ConvertAll(_addresses, IPAddress.Parse)),
                    async (endPoint, token) =>
                    {
                        lock (Connections)
                        {
                            Connections.Add(endPoint.ToString());
                        }
                        var tcp = new TcpClient();
                        await tcp.ConnectAsync(IPAddress.Loopback,
                            ((IPEndPoint)_listener.LocalEndpoint).Port);
                        return ignoreTokens
                            ? new TokenIgnoringStream(tcp.GetStream())
                            : (Stream)tcp.GetStream();
                    });

            /// <summary>
            /// A client whose certificate check leaves the chain out, since
            /// no system trusts the test certificates' roots, and keeps the
            /// check of the name.
            /// </summary>
            public HttpClient Client(
                bool ignoreTokens = false,
                bool acceptAnyName = false) =>
                new HttpClient(new CheckedHttpHandler(
                    Connector(ignoreTokens),
                    (sender, certificate, chain, errors) =>
                        acceptAnyName ||
                        (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) ==
                            SslPolicyErrors.None));

            private async Task ServeAsync()
            {
                while (_stop.IsCancellationRequested == false)
                {
                    TcpClient tcp;
                    try
                    {
                        tcp = await _listener.AcceptTcpClientAsync();
                    }
                    catch (Exception) when (_stop.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (ObjectDisposedException)
                    {
                        return;
                    }
                    _ = Task.Run(() => AnswerAsync(tcp));
                }
            }

            private async Task AnswerAsync(TcpClient tcp)
            {
                using (tcp)
                using (var tls = new SslStream(tcp.GetStream(), false))
                {
                    try
                    {
                        if (ReferenceEquals(_answer, NoHandshake))
                        {
                            await Task.Delay(Timeout.Infinite, _stop.Token);
                            return;
                        }
                        await tls.AuthenticateAsServerAsync(_certificate,
                            false, SslProtocols.Tls12, false);
                        var head = new StringBuilder();
                        var one = new byte[1];
                        while (head.ToString().EndsWith("\r\n\r\n",
                            StringComparison.Ordinal) == false)
                        {
                            if (await tls.ReadAsync(one, 0, 1) == 0)
                            {
                                return;
                            }
                            head.Append((char)one[0]);
                        }
                        lock (_request)
                        {
                            _request.Append(head);
                        }
                        Interlocked.Increment(ref _requests);
                        if (_answer == null)
                        {
                            await Task.Delay(Timeout.Infinite, _stop.Token);
                            return;
                        }
                        // Latin-1, so an answer can hold any byte.
                        var bytes = Encoding.GetEncoding(28591)
                            .GetBytes(_answer);
                        await tls.WriteAsync(bytes, 0, bytes.Length);
                        await tls.FlushAsync();
                        if (_answer.EndsWith("{", StringComparison.Ordinal))
                        {
                            await Task.Delay(Timeout.Infinite, _stop.Token);
                        }
                    }
                    catch (Exception)
                    {
                        // The client may close the connection at any point,
                        // as the refusal and time limit tests have it do.
                    }
                }
            }

            /// <summary>
            /// A self-signed certificate for the name, as its subject and
            /// its one subject alternative name, made for the test and
            /// held in memory only.
            /// </summary>
            private static X509Certificate2 Certificate(string name)
            {
                var random = new SecureRandom();
                var keys = new RsaKeyPairGenerator();
                keys.Init(new KeyGenerationParameters(random, 2048));
                var pair = keys.GenerateKeyPair();
                var subject = new X509Name("CN=" + name);
                var generator = new X509V3CertificateGenerator();
                generator.SetSerialNumber(BigInteger.ValueOf(1));
                generator.SetIssuerDN(subject);
                generator.SetSubjectDN(subject);
                generator.SetNotBefore(DateTime.UtcNow.AddDays(-1));
                generator.SetNotAfter(DateTime.UtcNow.AddDays(1));
                generator.SetPublicKey(pair.Public);
                generator.AddExtension(
                    X509Extensions.SubjectAlternativeName,
                    false,
                    new GeneralNames(new GeneralName(GeneralName.DnsName, name)));
                var certificate = generator.Generate(
                    new Asn1SignatureFactory("SHA256WITHRSA", pair.Private, random));
                // 3DES for both parts, which every runtime here reads.
                var store = new Pkcs12StoreBuilder()
                    .SetKeyAlgorithm(PkcsObjectIdentifiers.PbeWithShaAnd3KeyTripleDesCbc)
                    .SetCertAlgorithm(PkcsObjectIdentifiers.PbeWithShaAnd3KeyTripleDesCbc)
                    .Build();
                store.SetKeyEntry(
                    name,
                    new AsymmetricKeyEntry(pair.Private),
                    new[] { new X509CertificateEntry(certificate) });
                using (var bytes = new MemoryStream())
                {
                    store.Save(bytes, "test".ToCharArray(), random);
#if NET9_0_OR_GREATER
                    return X509CertificateLoader.LoadPkcs12(
                        bytes.ToArray(), "test", X509KeyStorageFlags.Exportable);
#else
                    return new X509Certificate2(
                        bytes.ToArray(), "test", X509KeyStorageFlags.Exportable);
#endif
                }
            }

            public void Dispose()
            {
                _stop.Cancel();
                _listener.Stop();
                _certificate.Dispose();
                _stop.Dispose();
            }
        }
    }
}
