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

namespace FiftyOne.Example.Tests.Shared;

/// <summary>
/// Starts an <see cref="HttpListener"/> on a loopback port of its own.
/// </summary>
/// <remarks>
/// A port the system gives as free can be taken by another test or process
/// before the listener starts on it. So the listener is started on a free
/// port, and if that fails because the port is in use, on another, until
/// one starts. Off Windows the prefix names 127.0.0.1 rather than
/// localhost, so that stopping the listener needs no host name lookup to
/// find the address it bound. On Windows the listener uses the system's
/// HTTP service, which listens for localhost without administrator rights
/// where 127.0.0.1 would need them.
/// </remarks>
internal static class LoopbackHttpListener
{
    private const int Attempts = 20;

    /// <summary>
    /// The host the listener's prefix names, for the URLs a test gives.
    /// </summary>
    public static string Host { get; } =
        OperatingSystem.IsWindows() ? "localhost" : "127.0.0.1";

    /// <summary>
    /// The address the listener binds.
    /// </summary>
    public static IPAddress Address => IPAddress.Loopback;

    /// <summary>
    /// The listener's prefix for the port, http://{Host}:{port}/.
    /// </summary>
    /// <param name="port">The port.</param>
    public static string Url(int port) => $"http://{Host}:{port}/";

    /// <summary>
    /// A started listener for <see cref="Url"/> on a free port.
    /// </summary>
    /// <param name="port">The port it listens on.</param>
    public static HttpListener Start(out int port) => Start(FreePort, out port);

    /// <summary>
    /// A started listener for <see cref="Url"/>, trying the ports
    /// <paramref name="nextPort"/> gives in turn.
    /// </summary>
    /// <param name="nextPort">Gives the next port to try.</param>
    /// <param name="port">The port it listens on.</param>
    public static HttpListener Start(Func<int> nextPort, out int port)
    {
        HttpListenerException last = null;
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            port = nextPort();
            var listener = new HttpListener();
            listener.Prefixes.Add(Url(port));
            try
            {
                listener.Start();
                return listener;
            }
            catch (HttpListenerException exception)
            {
                listener.Close();
                last = exception;
            }
        }
        throw new InvalidOperationException(
            $"No loopback port could be listened on in {Attempts} attempts.",
            last);
    }

    /// <summary>
    /// A port that is free on <see cref="Address"/> when it is asked for.
    /// </summary>
    public static int FreePort()
    {
        var listener = new TcpListener(Address, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }
}
