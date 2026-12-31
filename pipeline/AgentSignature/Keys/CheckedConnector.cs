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
using System.Linq;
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
    /// resolver gave them, never resolving the name again. Each address
    /// has an equal share of the time left of the fetch among those still
    /// to try, so one that never answers leaves time for the next. Where
    /// none passes, it throws <see cref="RefusedAddressException"/>.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/fbed089ddd8f5c0be09e52ff87109333ffb5b5ff/pipeline-specification/pipeline-elements/agent-signature-element.md?plain=1#L621-L633">Specification</see>
    /// </summary>
    internal sealed class CheckedConnector
    {
        /// <summary>
        /// The most addresses of a host that are tried, being the first
        /// that pass the check, in the resolver's order.
        /// </summary>
        internal const int MAXIMUM_ADDRESSES = 8;

        private readonly Func<string, CancellationToken, Task<IPAddress[]>>
            _resolve;
        private readonly Func<IPEndPoint, CancellationToken, Task<Stream>>
            _connect;
        private readonly Action<CancellationTokenSource, TimeSpan>
            _cancelAfter;

        /// <summary>
        /// The connector the element's own client uses, with the system's
        /// resolver and a TCP connection.
        /// </summary>
        public static CheckedConnector Default { get; } = new CheckedConnector(
            LookUpAsync,
            ConnectTcpAsync);

        /// <summary>
        /// Make a connector.
        /// </summary>
        /// <param name="resolve">
        /// Resolves a name to its addresses, and ends only when the lookup
        /// has.
        /// </param>
        /// <param name="connect">Connects to one address.</param>
        /// <param name="cancelAfter">
        /// Cancels a source once a time is over, which the tests replace,
        /// or null for the source's own timer.
        /// </param>
        public CheckedConnector(
            Func<string, CancellationToken, Task<IPAddress[]>> resolve,
            Func<IPEndPoint, CancellationToken, Task<Stream>> connect,
            Action<CancellationTokenSource, TimeSpan> cancelAfter = null)
        {
            _resolve = resolve;
            _connect = connect;
            _cancelAfter = cancelAfter ??
                ((source, time) => source.CancelAfter(time));
        }

        /// <summary>
        /// This connector, with each name lookup in one of the places given.
        /// </summary>
        /// <param name="places">The places.</param>
        /// <returns>The connector.</returns>
        public CheckedConnector With(LookupPlaces places) =>
            new CheckedConnector(
                (host, token) => places.ResolveAsync(_resolve, host, token),
                _connect,
                _cancelAfter);

        /// <summary>
        /// A client that connects through this connector, follows no
        /// redirect and uses no proxy.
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
                // A connection is closed about a second after it was last used.
                PooledConnectionIdleTimeout = TimeSpan.FromSeconds(1),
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
                        token,
                        context.InitialRequestMessage as FetchRequest)),
            };
#endif

        /// <summary>
        /// The addresses of a name that may be fetched, in the resolver's
        /// order. An IPv4 address given in its IPv6-mapped form is read as
        /// the IPv4 address.
        /// </summary>
        /// <param name="host">The name, or an IP address.</param>
        /// <param name="token">
        /// Cancels the wait for the resolution.
        /// </param>
        /// <param name="limit">
        /// The limit of the fetch the lookup is part of, or null.
        /// </param>
        /// <returns>The addresses that passed.</returns>
        public async Task<IList<IPAddress>> CheckedAddressesAsync(
            string host,
            CancellationToken token,
            FetchLimit limit = null)
        {
            IPAddress[] resolved;
            if (IPAddress.TryParse(host.Trim('[', ']'), out var literal))
            {
                resolved = new[] { literal };
            }
            else
            {
                resolved = await ResolveAsync(
                        host,
                        token,
                        name => limit == null
                            ? _resolve(name, token)
                            : limit.LookUp(() => _resolve(name, token)))
                    .ConfigureAwait(false);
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
        /// Connect to the first checked address of the name that answers, of
        /// at most <see cref="MAXIMUM_ADDRESSES"/>.
        /// </summary>
        /// <param name="host">The name, or an IP address.</param>
        /// <param name="port">The port.</param>
        /// <param name="token">Cancels the connection.</param>
        /// <param name="request">
        /// The request the connection is for, whose fetch has the time
        /// several addresses share, or null where each has as long as the
        /// token gives it.
        /// </param>
        /// <returns>The connected stream.</returns>
        /// <exception cref="RefusedAddressException">
        /// Thrown where no address of the name may be fetched.
        /// </exception>
        public async Task<Stream> ConnectAsync(
            string host,
            int port,
            CancellationToken token,
            FetchRequest request = null)
        {
            var limit = request?.Limit;
            var addresses = await CheckedAddressesAsync(host, token, limit)
                .ConfigureAwait(false);
            if (addresses.Count == 0)
            {
                throw new RefusedAddressException(host);
            }
            if (request != null)
            {
                request.AddressCount = addresses.Count;
            }
            if (addresses.Count > MAXIMUM_ADDRESSES)
            {
                addresses = addresses.Take(MAXIMUM_ADDRESSES).ToList();
            }
            // The lookup can end after the fetch has, and then there is nothing
            // to connect for.
            limit?.Token.ThrowIfCancellationRequested();
            if (addresses.Count == 1 || limit == null)
            {
                return await ConnectInOrderAsync(addresses, port, null, token)
                    .ConfigureAwait(false);
            }
            // The system's handler lets a connection go on for a while after
            // the request it was for has ended, so the token of the fetch is
            // watched here as well, and no further address is tried.
            using (var either = CancellationTokenSource
                .CreateLinkedTokenSource(token, limit.Token))
            {
                try
                {
                    return await ConnectInOrderAsync(
                            addresses, port, limit, either.Token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                    when (token.IsCancellationRequested)
                {
                    throw new OperationCanceledException(token);
                }
            }
        }

        private async Task<Stream> ConnectInOrderAsync(
            IList<IPAddress> addresses,
            int port,
            FetchLimit limit,
            CancellationToken token)
        {
            Exception last = null;
            for (var i = 0; i < addresses.Count; i++)
            {
                if (i > 0)
                {
                    // A connect the token ended can fail as a socket does.
                    token.ThrowIfCancellationRequested();
                }
                try
                {
                    return await ConnectInShareAsync(
                            new IPEndPoint(addresses[i], port),
                            addresses.Count - i,
                            limit,
                            token)
                        .ConfigureAwait(false);
                }
                catch (SocketException exception)
                {
                    last = exception;
                }
            }
            throw last;
        }

        /// <summary>
        /// Connect to one address within its share of the time left. The
        /// share covers the TCP connection only, and the last address has
        /// all the time there is.
        /// </summary>
        /// <param name="endPoint">The address and port.</param>
        /// <param name="untried">
        /// The number of addresses still to try, with this one.
        /// </param>
        /// <param name="limit">The limit of the fetch, or null.</param>
        /// <param name="token">Cancels the connection.</param>
        /// <returns>The connected stream.</returns>
        /// <exception cref="SocketException">
        /// Thrown where the address took no connection, or its share ran
        /// out.
        /// </exception>
        private async Task<Stream> ConnectInShareAsync(
            IPEndPoint endPoint,
            int untried,
            FetchLimit limit,
            CancellationToken token)
        {
            var left = untried > 1 ? limit?.Left : null;
            if (left == null)
            {
                return await _connect(endPoint, token).ConfigureAwait(false);
            }
            using (var share = CancellationTokenSource
                .CreateLinkedTokenSource(token))
            {
                _cancelAfter(
                    share, TimeSpan.FromTicks(left.Value.Ticks / untried));
                try
                {
                    return await _connect(endPoint, share.Token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (
                    share.IsCancellationRequested &&
                    token.IsCancellationRequested == false)
                {
                    throw new SocketException((int)SocketError.TimedOut);
                }
            }
        }

        /// <summary>
        /// Resolve a name with the system's resolver, on a thread of the
        /// lookup's own. It does not watch the token, and ends only when the
        /// resolver does.
        /// </summary>
        private static Task<IPAddress[]> LookUpAsync(
            string host,
            CancellationToken token) =>
            Task.Factory.StartNew(
                () => Dns.GetHostAddresses(host),
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);

        /// <summary>
        /// Resolve a name with a lookup that need not end when the token is
        /// canceled, as the wait for it does.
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
            var canceled = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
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
