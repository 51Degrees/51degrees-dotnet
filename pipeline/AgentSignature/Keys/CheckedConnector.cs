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
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Keys
{
    /// <summary>
    /// Makes the connections of the element's own client. It resolves the
    /// name once, checks each address against <see cref="FetchAddresses"/>,
    /// and connects only to an address that passed, in the order the
    /// resolver gave them, never resolving the name again. Where none
    /// passes, it throws <see cref="RefusedAddressException"/>.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/fbed089ddd8f5c0be09e52ff87109333ffb5b5ff/pipeline-specification/pipeline-elements/agent-signature-element.md?plain=1#L621-L633">Specification</see>
    /// </summary>
    internal sealed class CheckedConnector
    {
        private readonly Func<string, CancellationToken, Task<IPAddress[]>>
            _resolve;
        private readonly Func<IPEndPoint, CancellationToken, Task<Stream>>
            _connect;

        /// <summary>
        /// The connector the element's own client uses, with the system's
        /// resolver and a TCP connection.
        /// </summary>
        public static CheckedConnector Default { get; } = new CheckedConnector(
            ResolveAsync,
            ConnectTcpAsync);

        /// <summary>
        /// Make a connector.
        /// </summary>
        /// <param name="resolve">Resolves a name to its addresses.</param>
        /// <param name="connect">Connects to one address.</param>
        public CheckedConnector(
            Func<string, CancellationToken, Task<IPAddress[]>> resolve,
            Func<IPEndPoint, CancellationToken, Task<Stream>> connect)
        {
            _resolve = resolve;
            _connect = connect;
        }

        /// <summary>
        /// A client that connects through this connector, follows no
        /// redirect and uses no proxy, since through a proxy the element
        /// would never see the address it connects to.
        /// </summary>
        /// <returns>The client.</returns>
        public HttpClient CreateClient() => new HttpClient(CreateHandler());

        /// <summary>
        /// The handler of <see cref="CreateClient"/>.
        /// </summary>
        /// <returns>The handler.</returns>
#if NETSTANDARD2_0
        // HttpClientHandler in this build has no way to choose the address
        // it connects to, so the element sends its requests itself.
        internal HttpMessageHandler CreateHandler() =>
            new CheckedHttpHandler(this);
#else
        internal HttpMessageHandler CreateHandler() =>
            new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false,
                // TLS 1.2 and 1.3, as the handler of the other build asks
                // for where the runtime takes both.
                SslOptions = new System.Net.Security.SslClientAuthenticationOptions
                {
                    EnabledSslProtocols =
                        System.Security.Authentication.SslProtocols.Tls12 |
                        System.Security.Authentication.SslProtocols.Tls13,
                },
                ConnectCallback = (context, token) =>
                    new ValueTask<Stream>(ConnectAsync(
                        context.DnsEndPoint.Host,
                        context.DnsEndPoint.Port,
                        token)),
            };
#endif

        /// <summary>
        /// The addresses of a name that may be fetched, in the resolver's
        /// order. An IPv4 address given in its IPv6-mapped form is read as
        /// the IPv4 address.
        /// </summary>
        /// <param name="host">The name, or an IP address.</param>
        /// <param name="token">Cancels the resolution.</param>
        /// <returns>The addresses that passed.</returns>
        public async Task<IList<IPAddress>> CheckedAddressesAsync(
            string host,
            CancellationToken token)
        {
            IPAddress[] resolved;
            if (IPAddress.TryParse(host.Trim('[', ']'), out var literal))
            {
                resolved = new[] { literal };
            }
            else
            {
                resolved = await _resolve(host, token).ConfigureAwait(false);
            }
            var passed = new List<IPAddress>();
            foreach (var address in resolved)
            {
                var read = address.IsIPv4MappedToIPv6
                    ? address.MapToIPv4()
                    : address;
                if (FetchAddresses.IsRefused(read) == false)
                {
                    passed.Add(read);
                }
            }
            return passed;
        }

        /// <summary>
        /// Connect to the first checked address of the name that answers.
        /// </summary>
        /// <param name="host">The name, or an IP address.</param>
        /// <param name="port">The port.</param>
        /// <param name="token">Cancels the connection.</param>
        /// <returns>The connected stream.</returns>
        /// <exception cref="RefusedAddressException">
        /// Thrown where no address of the name may be fetched.
        /// </exception>
        public async Task<Stream> ConnectAsync(
            string host,
            int port,
            CancellationToken token)
        {
            var addresses = await CheckedAddressesAsync(host, token)
                .ConfigureAwait(false);
            if (addresses.Count == 0)
            {
                throw new RefusedAddressException(host);
            }
            Exception last = null;
            foreach (var address in addresses)
            {
                try
                {
                    return await _connect(new IPEndPoint(address, port), token)
                        .ConfigureAwait(false);
                }
                catch (SocketException exception)
                {
                    last = exception;
                }
            }
            throw last;
        }

#if NETSTANDARD2_0
        private static Task<IPAddress[]> ResolveAsync(
            string host,
            CancellationToken token) =>
            ResolveAsync(host, token, Dns.GetHostAddressesAsync);

        /// <summary>
        /// Resolve a name with a lookup that takes no token, so the wait
        /// for it does.
        /// </summary>
        /// <param name="host">The name.</param>
        /// <param name="token">Ends the wait.</param>
        /// <param name="lookup">Looks the name up.</param>
        /// <returns>The addresses.</returns>
        internal static async Task<IPAddress[]> ResolveAsync(
            string host,
            CancellationToken token,
            Func<string, Task<IPAddress[]>> lookup)
        {
            var resolving = lookup(host);
            var canceled = new TaskCompletionSource<bool>();
            using (token.Register(() => canceled.TrySetResult(true)))
            {
                if (await Task.WhenAny(resolving, canceled.Task)
                    .ConfigureAwait(false) == canceled.Task)
                {
                    // Nothing waits for the lookup any longer, so where it
                    // fails later its exception is read here, and does not
                    // count as unobserved.
                    _ = resolving.ContinueWith(
                        late => _ = late.Exception,
                        CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted |
                            TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                    token.ThrowIfCancellationRequested();
                }
            }
            return await resolving.ConfigureAwait(false);
        }
#else
        private static async Task<IPAddress[]> ResolveAsync(
            string host,
            CancellationToken token)
        {
            return await Dns.GetHostAddressesAsync(host, token)
                .ConfigureAwait(false);
        }
#endif

        private static async Task<Stream> ConnectTcpAsync(
            IPEndPoint endPoint,
            CancellationToken token)
        {
            var socket = new Socket(
                endPoint.AddressFamily,
                SocketType.Stream,
                ProtocolType.Tcp)
            {
                NoDelay = true,
            };
            try
            {
#if NETSTANDARD2_0
                // The connect here takes no token, so closing the socket
                // ends it when the token is canceled.
                using (token.Register(socket.Dispose))
                {
                    await socket.ConnectAsync(endPoint).ConfigureAwait(false);
                }
                token.ThrowIfCancellationRequested();
#else
                await socket.ConnectAsync(endPoint, token).ConfigureAwait(false);
#endif
                return new NetworkStream(socket, true);
            }
            catch (ObjectDisposedException) when (token.IsCancellationRequested)
            {
                throw new OperationCanceledException(token);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    }
}
