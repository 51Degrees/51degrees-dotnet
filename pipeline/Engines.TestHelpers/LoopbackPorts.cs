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
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.Engines.TestHelpers
{
    /// <summary>
    /// Starts test servers on loopback ports of their own.
    /// </summary>
    /// <remarks>
    /// A port the system gives as free can be taken by another test or
    /// process before a server starts on it. A server for localhost can bind
    /// 127.0.0.1, ::1 or both, so a port is only used when it is free on
    /// both, and a server that still finds its port in use is started again
    /// on another port.
    /// </remarks>
    public static class LoopbackPorts
    {
        /// <summary>
        /// The number of ports tried before giving up.
        /// </summary>
        public const int Attempts = 20;

        /// <summary>
        /// A port that is free on 127.0.0.1, and on ::1 where the system has
        /// IPv6, when it is asked for. Another process can still take it
        /// before it is used, so a server is started with
        /// <see cref="Start{T}"/>, <see cref="StartAsync{T}"/> or
        /// <see cref="StartHttpListener"/>.
        /// </summary>
        public static int Find()
        {
            for (var attempt = 0; attempt < Attempts; attempt++)
            {
                var ipv4 = new TcpListener(IPAddress.Loopback, 0);
                ipv4.Start();
                try
                {
                    var port = ((IPEndPoint)ipv4.LocalEndpoint).Port;
                    if (Socket.OSSupportsIPv6 == false)
                    {
                        return port;
                    }
                    var ipv6 = new TcpListener(IPAddress.IPv6Loopback, port);
                    try
                    {
                        ipv6.Start();
                        return port;
                    }
                    catch (SocketException exception) when (
                        exception.SocketErrorCode ==
                            SocketError.AddressAlreadyInUse)
                    {
                        // In use on ::1, so another port is tried.
                    }
                    catch (SocketException)
                    {
                        // The system has no ::1, so no server can bind it.
                        return port;
                    }
                    finally
                    {
                        ipv6.Stop();
                    }
                }
                finally
                {
                    ipv4.Stop();
                }
            }
            throw new InvalidOperationException(
                $"No port free on both loopback addresses was found in " +
                $"{Attempts} attempts.");
        }

        /// <summary>
        /// True if the exception, or one inside it, says a port is in use.
        /// </summary>
        /// <param name="exception">The exception a server's start threw.</param>
        public static bool IsPortInUse(Exception exception)
        {
            for (var e = exception; e != null; e = e.InnerException)
            {
                if (e is SocketException socket &&
                    socket.SocketErrorCode == SocketError.AddressAlreadyInUse)
                {
                    return true;
                }
                // HttpListener reports a port in use as its own exception,
                // which it also uses for other failures, and Kestrel as an
                // AddressInUseException. Another failure then costs every
                // attempt before it is reported.
                if (e is HttpListenerException ||
                    e.GetType().Name == "AddressInUseException")
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Calls <paramref name="start"/> with a free port, and again with
        /// another if it throws because the port is in use. The function
        /// starts the server and releases whatever it made if it throws.
        /// </summary>
        /// <typeparam name="T">What the function returns.</typeparam>
        /// <param name="start">Starts a server on the port given.</param>
        /// <returns>What the function returned for the port it started on.</returns>
        public static T Start<T>(Func<int, T> start)
        {
            if (start == null) throw new ArgumentNullException(nameof(start));
            Exception last = null;
            for (var attempt = 0; attempt < Attempts; attempt++)
            {
                try
                {
                    return start(Find());
                }
                catch (Exception exception) when (IsPortInUse(exception))
                {
                    last = exception;
                }
            }
            throw new InvalidOperationException(
                $"No server could be started in {Attempts} attempts.", last);
        }

        /// <summary>
        /// Calls <paramref name="start"/> with a free port, and again with
        /// another if it throws because the port is in use. The function
        /// starts the server and releases whatever it made if it throws.
        /// </summary>
        /// <typeparam name="T">What the function returns.</typeparam>
        /// <param name="start">Starts a server on the port given.</param>
        /// <returns>What the function returned for the port it started on.</returns>
        public static async Task<T> StartAsync<T>(Func<int, Task<T>> start)
        {
            if (start == null) throw new ArgumentNullException(nameof(start));
            Exception last = null;
            for (var attempt = 0; attempt < Attempts; attempt++)
            {
                try
                {
                    return await start(Find()).ConfigureAwait(false);
                }
                catch (Exception exception) when (IsPortInUse(exception))
                {
                    last = exception;
                }
            }
            throw new InvalidOperationException(
                $"No server could be started in {Attempts} attempts.", last);
        }

        /// <summary>
        /// A started <see cref="HttpListener"/> for http://localhost:{port}/
        /// on a free port. A listener that fails to start is closed.
        /// </summary>
        /// <param name="port">The port it listens on.</param>
        public static HttpListener StartHttpListener(out int port)
        {
            var started = Start(p =>
            {
                var listener = new HttpListener();
                listener.Prefixes.Add($"http://localhost:{p}/");
                try
                {
                    listener.Start();
                    return Tuple.Create(listener, p);
                }
                catch
                {
                    listener.Close();
                    throw;
                }
            });
            port = started.Item2;
            return started.Item1;
        }
    }
}
