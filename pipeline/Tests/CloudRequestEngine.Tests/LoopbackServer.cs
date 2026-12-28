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

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.CloudRequestEngine.Tests
{
    /// <summary>
    /// A stand-in for the cloud on a port of the loopback address, so a
    /// test can send real HTTP through a client's own transport. It answers
    /// every request with the status and headers it was given, and counts
    /// the requests it received.
    /// </summary>
    internal sealed class LoopbackServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _stop =
            new CancellationTokenSource();
        private readonly Task _accepting;
        private int _requests;

        /// <summary>
        /// Starts a stand-in on a free port.
        /// </summary>
        /// <param name="status">The status code of every answer.</param>
        /// <param name="headers">
        /// Extra header lines for every answer, such as a Location.
        /// </param>
        /// <param name="body">The body of every answer.</param>
        public LoopbackServer(
            int status = 200,
            string headers = "",
            string body = "{}")
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            _accepting = AcceptAsync(status, headers, body);
        }

        /// <summary>The port the stand-in listens on.</summary>
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        /// <summary>The API base under the stand-in.</summary>
        public string Endpoint => $"http://127.0.0.1:{Port}/api/v4/";

        /// <summary>The number of requests received.</summary>
        public int Requests => Volatile.Read(ref _requests);

        private async Task AcceptAsync(int status, string headers, string body)
        {
            while (_stop.IsCancellationRequested == false)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_stop.Token);
                }
                catch (Exception) when (_stop.IsCancellationRequested)
                {
                    return;
                }
                using (client)
                using (var stream = client.GetStream())
                {
                    await ReadRequestAsync(stream);
                    Interlocked.Increment(ref _requests);
                    var bytes = Encoding.UTF8.GetBytes(body);
                    var answer =
                        $"HTTP/1.1 {status} Status\r\n" +
                        headers +
                        "Content-Type: application/json\r\n" +
                        $"Content-Length: {bytes.Length}\r\n" +
                        "Connection: close\r\n\r\n";
                    var head = Encoding.ASCII.GetBytes(answer);
                    await stream.WriteAsync(head);
                    await stream.WriteAsync(bytes);
                }
            }
        }

        /// <summary>
        /// Reads the request line, the headers and a body of the length
        /// the headers give.
        /// </summary>
        private static async Task ReadRequestAsync(NetworkStream stream)
        {
            var buffer = new MemoryStream();
            var one = new byte[1];
            while (buffer.Length < 4 ||
                Encoding.ASCII.GetString(buffer.ToArray(),
                    (int)buffer.Length - 4, 4) != "\r\n\r\n")
            {
                if (await stream.ReadAsync(one) == 0)
                {
                    return;
                }
                buffer.WriteByte(one[0]);
            }
            var head = Encoding.ASCII.GetString(buffer.ToArray());
            var length = 0;
            foreach (var line in head.Split("\r\n"))
            {
                if (line.StartsWith("Content-Length:",
                    StringComparison.OrdinalIgnoreCase))
                {
                    length = int.Parse(line.Substring(15).Trim());
                }
            }
            var body = new byte[length];
            var read = 0;
            while (read < length)
            {
                var count = await stream.ReadAsync(body.AsMemory(read));
                if (count == 0)
                {
                    return;
                }
                read += count;
            }
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
            try
            {
                _accepting.Wait(TimeSpan.FromSeconds(5));
            }
            catch (AggregateException)
            {
            }
            _stop.Dispose();
        }
    }
}
