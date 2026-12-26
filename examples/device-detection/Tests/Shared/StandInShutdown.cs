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

using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Example.Tests.Shared;

/// <summary>
/// Checks that a stand-in shuts down cleanly when another socket takes its
/// port as soon as the stand-in lets the port go, as another test or process
/// can.
/// </summary>
internal static class StandInShutdown
{
    /// <summary>
    /// The number of stand-ins started and shut down. The other socket
    /// tries for the port throughout each shutdown.
    /// </summary>
    private const int StandIns = 20;

    /// <summary>
    /// How long the other socket is given to take the port after the
    /// stand-in has shut down.
    /// </summary>
    private const int TakeMilliseconds = 5000;

    /// <summary>
    /// How long one stand-in is given to shut down. It takes milliseconds,
    /// so one still going after this is stuck.
    /// </summary>
    private const int ShutdownMilliseconds = 30000;

    /// <param name="start">Starts a stand-in.</param>
    /// <param name="address">Gets the address a stand-in listens on.</param>
    public static void Check<T>(Func<T> start, Func<T, string> address)
        where T : IDisposable
    {
        var taken = 0;
        for (var i = 0; i < StandIns; i++)
        {
            var standIn = start();
            var port = new Uri(address(standIn)).Port;
            using var trying = new ManualResetEventSlim();
            using var give = new CancellationTokenSource();
            var taker = Task.Run(() => Take(port, trying, give.Token));
            trying.Wait();
            try
            {
                Assert.IsTrue(
                    Task.Run(standIn.Dispose).Wait(ShutdownMilliseconds),
                    $"Stand-in {i + 1} of {StandIns} never shut down.");
            }
            finally
            {
                give.CancelAfter(TakeMilliseconds);
                var held = taker.Result;
                if (held != null)
                {
                    taken++;
                    held.Dispose();
                }
            }
        }
        if (taken == 0)
        {
            Assert.Inconclusive(
                "The other socket never took a stand-in's port, so no " +
                "shutdown ran with its port taken.");
        }
    }

    /// <summary>
    /// Binds the port on the address the stand-ins listen on as soon as
    /// it is free, or gives up when <paramref name="give"/> is cancelled.
    /// </summary>
    private static Socket Take(
        int port,
        ManualResetEventSlim trying,
        CancellationToken give)
    {
        var endPoint = new IPEndPoint(LoopbackHttpListener.Address, port);
        trying.Set();
        while (give.IsCancellationRequested == false)
        {
            var socket = new Socket(
                endPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                socket.Bind(endPoint);
                socket.Listen();
                return socket;
            }
            catch (SocketException)
            {
                socket.Dispose();
            }
        }
        return null;
    }
}
