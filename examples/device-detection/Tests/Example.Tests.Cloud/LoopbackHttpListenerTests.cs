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

using FiftyOne.Example.Tests.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace FiftyOne.DeviceDetection.Example.Tests.Cloud;

/// <summary>
/// A stand-in's listener starts even when the port it first tries is
/// already in use, as happens when another test or process takes the port
/// the system gave.
/// </summary>
[TestClass]
public class LoopbackHttpListenerTests
{
    [TestMethod]
    public void Start_PortInUse_TriesAnother()
    {
        // The port is held by a socket on the address the listener binds,
        // as another process holding it would.
        var held = new TcpListener(LoopbackHttpListener.Address, 0);
        held.Start();
        try
        {
            var heldPort = ((IPEndPoint)held.LocalEndpoint).Port;
            var tried = new List<int>();
            using var listener = LoopbackHttpListener.Start(
                () =>
                {
                    var next = tried.Count == 0 ?
                        heldPort : LoopbackHttpListener.FreePort();
                    tried.Add(next);
                    return next;
                },
                out var port);

            Assert.IsTrue(listener.IsListening);
            Assert.AreEqual(heldPort, tried[0]);
            Assert.AreNotEqual(heldPort, port);
        }
        finally
        {
            held.Stop();
        }
    }

    /// <summary>
    /// Off Windows the prefix names an address, so that stopping the
    /// listener needs no host name lookup to find the address it bound.
    /// </summary>
    [TestMethod]
    public void Host_IsAddressOffWindows_LocalhostOnWindows()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.AreEqual("localhost", LoopbackHttpListener.Host);
            return;
        }
        Assert.IsTrue(
            IPAddress.TryParse(LoopbackHttpListener.Host, out var address));
        Assert.AreEqual(LoopbackHttpListener.Address, address);
    }

    [TestMethod]
    public void Start_Listens()
    {
        using var listener = LoopbackHttpListener.Start(out var port);
        Assert.IsTrue(listener.IsListening);
        CollectionAssert.Contains(
            new List<string>(listener.Prefixes), LoopbackHttpListener.Url(port));
    }
}
