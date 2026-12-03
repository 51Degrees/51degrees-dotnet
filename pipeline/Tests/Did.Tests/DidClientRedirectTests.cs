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

using FiftyOne.Did.Client;
using FiftyOne.Did.Model;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using static FiftyOne.Did.Tests.FodIdTestFactory;

namespace FiftyOne.Did.Tests
{
    /// <summary>
    /// The transport the client creates for itself does not follow a
    /// redirect, so a redirect answer is a failure and nothing is sent to
    /// the address it names. A server on the loopback address answers the
    /// first request with a redirect and any later one with a success, so
    /// a client that followed the redirect would succeed.
    /// </summary>
    [TestClass]
    public class DidClientRedirectTests
    {
        private const string Resource = "AQAAAresourcekey";
        private const string Licence = "AQAAAlicencekey";
        private const int ServerStopMilliseconds = 5000;

        private static readonly DateTime Created =
            new DateTime(2026, 11, 24, 9, 0, 0, DateTimeKind.Utc);

        private FodIdTestFactory _factory = null!;

        [TestInitialize]
        public void TestInitialize()
        {
            _factory = new FodIdTestFactory();
        }

        private FodId Signed() =>
            new FodId(_factory.SignedOwid(CanonicalPayload(), Created));

        [TestMethod]
        [DataRow(307)]
        [DataRow(308)]
        public async Task VerifyDetailed_ARedirect_IsAFailureAndIsNotFollowed(
            int status)
        {
            using var server = new RedirectingServer(status);
            using var client = new DidClient(Resource, Licence, server.Endpoint);

            var e = await Assert.ThrowsExactlyAsync<HttpRequestException>(
                () => client.VerifyDetailedAsync(Signed()));

            Assert.AreEqual((HttpStatusCode)status, e.StatusCode);
            StringAssert.Contains(e.Message, "verify");
            Assert.IsFalse(e.Message.Contains(Licence));
            Assert.IsFalse(e.Message.Contains(Resource));
            CollectionAssert.AreEqual(
                new[] { "POST /api/v4/id/verify" },
                server.Requests.ToArray());
        }

        [TestMethod]
        public async Task RedeemSealedResult_ARedirect_IsAFailureAndIsNotFollowed()
        {
            using var server = new RedirectingServer(307);
            using var client = new DidClient(Resource, Licence, server.Endpoint);

            var e = await Assert.ThrowsExactlyAsync<HttpRequestException>(
                () => client.RedeemSealedResultAsync(Signed(), "sealed"));

            Assert.AreEqual(HttpStatusCode.TemporaryRedirect, e.StatusCode);
            StringAssert.Contains(e.Message, "redeem");
            Assert.IsFalse(e.Message.Contains(Licence));
            CollectionAssert.AreEqual(
                new[] { "POST /api/v4/id/redeem" },
                server.Requests.ToArray());
        }

        /// <summary>
        /// An HTTP server on the loopback address that answers the first
        /// request with a redirect to another path and every later request
        /// with a 200 holding an answer each call accepts. Each connection
        /// takes one request and is closed.
        /// </summary>
        private sealed class RedirectingServer : IDisposable
        {
            private const string Success =
                "{\"valid\":true,\"status\":\"success\",\"signature\":\"verified\","
                + "\"context\":\"verified\"}";

            private readonly TcpListener _listener =
                new TcpListener(IPAddress.Loopback, 0);
            private readonly CancellationTokenSource _stop =
                new CancellationTokenSource();
            private readonly Task _serving;
            private readonly int _status;
            private readonly int _port;

            public RedirectingServer(int status)
            {
                _status = status;
                _listener.Start();
                _port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                _serving = Task.Run(ServeAsync);
            }

            /// <summary>The API base the client is given.</summary>
            public string Endpoint => $"http://127.0.0.1:{_port}/api/v4/";

            /// <summary>
            /// The method and path of every request, in the order received.
            /// </summary>
            public ConcurrentQueue<string> Requests { get; } =
                new ConcurrentQueue<string>();

            private async Task ServeAsync()
            {
                while (_stop.IsCancellationRequested == false)
                {
                    TcpClient connection;
                    try
                    {
                        connection = await _listener
                            .AcceptTcpClientAsync(_stop.Token);
                    }
                    catch (Exception e) when (
                        e is OperationCanceledException
                        || e is SocketException
                        || e is ObjectDisposedException)
                    {
                        return;
                    }
                    using (connection)
                    {
                        try
                        {
                            await AnswerAsync(connection.GetStream());
                        }
                        catch (Exception e) when (
                            e is IOException
                            || e is SocketException
                            || e is OperationCanceledException)
                        {
                            // The client closed the connection, or the
                            // server is stopping.
                        }
                    }
                }
            }

            // Answers the first request with the redirect and every later one
            // with the success.
            private async Task AnswerAsync(NetworkStream stream)
            {
                var request = await ReadRequestAsync(stream);
                var first = Requests.IsEmpty;
                Requests.Enqueue(request);
                var response = first
                    ? $"HTTP/1.1 {_status} Redirect\r\n"
                        + $"Location: http://127.0.0.1:{_port}/elsewhere\r\n"
                        + "Content-Length: 0\r\nConnection: close\r\n\r\n"
                    : "HTTP/1.1 200 OK\r\n"
                        + "Content-Type: application/json\r\n"
                        + $"Content-Length: {Success.Length}\r\n"
                        + "Connection: close\r\n\r\n" + Success;
                var bytes = Encoding.ASCII.GetBytes(response);
                await stream.WriteAsync(bytes, _stop.Token);
            }

            /// <summary>
            /// Reads one request, headers and body, and returns its method
            /// and path.
            /// </summary>
            private async Task<string> ReadRequestAsync(NetworkStream stream)
            {
                var received = new StringBuilder();
                var buffer = new byte[4096];
                int headerEnd;
                while ((headerEnd = received.ToString()
                    .IndexOf("\r\n\r\n", StringComparison.Ordinal)) < 0)
                {
                    var read = await stream.ReadAsync(buffer, _stop.Token);
                    if (read == 0)
                    {
                        break;
                    }
                    received.Append(Encoding.ASCII.GetString(buffer, 0, read));
                }
                var text = received.ToString();
                var headers = headerEnd < 0 ? text : text.Substring(0, headerEnd);
                var length = headers.Split("\r\n")
                    .Where(h => h.StartsWith(
                        "Content-Length:", StringComparison.OrdinalIgnoreCase))
                    .Select(h => int.Parse(h.Substring("Content-Length:".Length)))
                    .FirstOrDefault();
                var bodyRead = headerEnd < 0 ? 0 : text.Length - headerEnd - 4;
                while (bodyRead < length)
                {
                    var read = await stream.ReadAsync(buffer, _stop.Token);
                    if (read == 0)
                    {
                        break;
                    }
                    bodyRead += read;
                }
                var line = headers.Split("\r\n")[0].Split(' ');
                return line.Length >= 2 ? line[0] + " " + line[1] : headers;
            }

            public void Dispose()
            {
                _stop.Cancel();
                _listener.Stop();
                try
                {
                    _serving.Wait(ServerStopMilliseconds);
                }
                catch (AggregateException)
                {
                    // The server stopped while it was answering.
                }
                _stop.Dispose();
            }
        }
    }
}
