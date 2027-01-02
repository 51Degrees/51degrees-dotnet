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

using FiftyOne.Pipeline.Engines.TestHelpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace FiftyOne.Pipeline.Engines.Tests.TestHelpers
{
    /// <summary>
    /// A test server started with <see cref="LoopbackPorts"/> starts on
    /// another port when the one it is given is already in use.
    /// </summary>
    [TestClass]
    public class LoopbackPortsTests
    {
        /// <summary>
        /// Off Windows, a listener asked to start on a port a socket already
        /// holds, on both loopback addresses, is started again on the next
        /// port given. The managed listener binds a socket itself, so the
        /// clash is the operating system's, as with another process.
        /// </summary>
        [TestMethod]
        [OSCondition(OperatingSystems.Linux | OperatingSystems.OSX)]
        public void Start_PortHeldBySocket_StartsOnAnother()
        {
            var heldPort = 0;
            var held = LoopbackPorts.Start(port =>
            {
                heldPort = port;
                return HoldWithSockets(port);
            });
            try
            {
                var tried = new List<int>();
                var listener = LoopbackPorts.Start(port =>
                {
                    var use = tried.Count == 0 ? heldPort : port;
                    tried.Add(use);
                    var attempt = new HttpListener();
                    attempt.Prefixes.Add($"http://localhost:{use}/");
                    try
                    {
                        attempt.Start();
                        return attempt;
                    }
                    catch
                    {
                        attempt.Close();
                        throw;
                    }
                });
                try
                {
                    Assert.IsTrue(listener.IsListening);
                    // Another process can take the next port as well, so
                    // there can be more than two.
                    Assert.IsGreaterThan(1, tried.Count);
                    Assert.AreEqual(heldPort, tried[0]);
                    Assert.AreNotEqual(heldPort, tried[tried.Count - 1]);
                }
                finally
                {
                    listener.Close();
                }
            }
            finally
            {
                foreach (var socket in held)
                {
                    socket.Stop();
                }
            }
        }

        /// <summary>
        /// Holds the port with a socket on each loopback address. If one
        /// can't be held, none is.
        /// </summary>
        private static List<TcpListener> HoldWithSockets(int port)
        {
            var held = new List<TcpListener>();
            try
            {
                held.Add(new TcpListener(IPAddress.Loopback, port));
                held[0].Start();
                if (Socket.OSSupportsIPv6)
                {
                    held.Add(new TcpListener(IPAddress.IPv6Loopback, port));
                    held[1].Start();
                }
                return held;
            }
            catch
            {
                foreach (var socket in held)
                {
                    socket.Stop();
                }
                throw;
            }
        }

        /// <summary>
        /// A listener asked to start on a port another listener already
        /// holds is started again on the next port given.
        /// </summary>
        [TestMethod]
        public void Start_PortHeld_StartsOnAnother()
        {
            var held = LoopbackPorts.StartHttpListener(out var heldPort);
            try
            {
                var tried = new List<int>();
                var listener = LoopbackPorts.Start(port =>
                {
                    var use = tried.Count == 0 ? heldPort : port;
                    tried.Add(use);
                    var attempt = new HttpListener();
                    attempt.Prefixes.Add($"http://localhost:{use}/");
                    try
                    {
                        attempt.Start();
                        return attempt;
                    }
                    catch
                    {
                        attempt.Close();
                        throw;
                    }
                });
                try
                {
                    Assert.IsTrue(listener.IsListening);
                    // Another process can take the next port as well, so
                    // there can be more than two.
                    Assert.IsGreaterThan(1, tried.Count);
                    Assert.AreEqual(heldPort, tried[0]);
                    Assert.AreNotEqual(heldPort, tried[tried.Count - 1]);
                }
                finally
                {
                    listener.Close();
                }
            }
            finally
            {
                held.Close();
            }
        }

        /// <summary>
        /// A failure that is not a port in use is not retried.
        /// </summary>
        [TestMethod]
        public void Start_OtherFailure_NotRetried()
        {
            var calls = 0;
            Assert.ThrowsExactly<InvalidOperationException>(() =>
                LoopbackPorts.Start<int>(port =>
                {
                    calls++;
                    throw new InvalidOperationException("not a port");
                }));
            Assert.AreEqual(1, calls);
        }

        /// <summary>
        /// Kestrel's and the sockets' ways of saying a port is in use are
        /// recognised, inside other exceptions too.
        /// </summary>
        [TestMethod]
        public void IsPortInUse_RecognisesPortInUse()
        {
            Assert.IsTrue(LoopbackPorts.IsPortInUse(new System.IO.IOException(
                "Failed to bind",
                new SocketException((int)SocketError.AddressAlreadyInUse))));
            Assert.IsFalse(LoopbackPorts.IsPortInUse(
                new SocketException((int)SocketError.ConnectionRefused)));
            Assert.IsFalse(LoopbackPorts.IsPortInUse(
                new InvalidOperationException()));
        }
    }
}
