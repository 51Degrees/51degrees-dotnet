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
using System.Text;
using System.Threading.Tasks;

namespace FiftyOne.IpIntelligence.Example.Tests.Cloud;

/// <summary>
/// A stand-in for the cloud service on this machine. As a free resource
/// key it includes Country and IsMobile only. As a paid key it also
/// includes Town, RegisteredName, HardwareVendor and HardwareName, and
/// answers Town with no value, as for an address the data cannot place.
/// Every lookup gets the same answer, and anything else gets 404.
/// </summary>
internal sealed class IpiStandIn : IDisposable
{
    private const string FreeProperties =
        "{\"Products\":{" +
        "\"ip\":{\"DataTier\":\"CloudV5Basic\",\"Properties\":[" +
        "{\"Name\":\"Country\",\"Type\":\"String\"," +
        "\"Category\":\"Location\",\"DelayExecution\":false}]}," +
        "\"device\":{\"DataTier\":\"CloudV5Basic\",\"Properties\":[" +
        "{\"Name\":\"IsMobile\",\"Type\":\"Boolean\"," +
        "\"Category\":\"Device\",\"DelayExecution\":false}]}}}";

    private const string PaidProperties =
        "{\"Products\":{" +
        "\"ip\":{\"DataTier\":\"CloudV5Pro\",\"Properties\":[" +
        "{\"Name\":\"Country\",\"Type\":\"String\"," +
        "\"Category\":\"Location\",\"DelayExecution\":false}," +
        "{\"Name\":\"Town\",\"Type\":\"String\"," +
        "\"Category\":\"Location\",\"DelayExecution\":false}," +
        "{\"Name\":\"RegisteredName\",\"Type\":\"String\"," +
        "\"Category\":\"Network\",\"DelayExecution\":false}]}," +
        "\"device\":{\"DataTier\":\"CloudV5Pro\",\"Properties\":[" +
        "{\"Name\":\"IsMobile\",\"Type\":\"Boolean\"," +
        "\"Category\":\"Device\",\"DelayExecution\":false}," +
        "{\"Name\":\"HardwareVendor\",\"Type\":\"String\"," +
        "\"Category\":\"Name\",\"DelayExecution\":false}," +
        "{\"Name\":\"HardwareName\",\"Type\":\"Array\"," +
        "\"Category\":\"Name\",\"DelayExecution\":false}]}}}";

    private const string FreeLookup =
        "{\"ip\":{\"country\":\"United Kingdom\"}," +
        "\"device\":{\"ismobile\":false}}";

    private const string PaidLookup =
        "{\"ip\":{\"country\":\"United Kingdom\",\"town\":null," +
        "\"townnullreason\":\"No town is known for this address.\"," +
        "\"registeredname\":\"VMCBBUK\"}," +
        "\"device\":{\"ismobile\":false,\"hardwarevendor\":\"Samsung\"," +
        "\"hardwarename\":[\"Galaxy S9\"]}}";

    private const string EvidenceKeys =
        "[\"query.client-ip\",\"header.user-agent\"]";

    private readonly HttpListener _listener = new HttpListener();

    private readonly Task _serving;

    private readonly bool _paid;

    private volatile bool _stopping;

    /// <param name="paid">True to answer as a paid key.</param>
    public IpiStandIn(bool paid)
    {
        _paid = paid;
        var port = FreePort();
        EndPoint = $"http://localhost:{port}/api/v4/";
        _listener.Prefixes.Add($"http://localhost:{port}/");
        _listener.Start();
        _serving = Task.Run(Serve);
    }

    /// <summary>
    /// The endpoint to give an example in place of the cloud service's.
    /// </summary>
    public string EndPoint { get; }

    public void Dispose()
    {
        // Set first, because stopping the listener can end the wait for a
        // request before the listener reports it has stopped.
        _stopping = true;
        _listener.Stop();
        _listener.Close();
        _serving.Wait();
    }

    private async Task Serve()
    {
        while (true)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception) when (_stopping)
            {
                return;
            }
            var path = context.Request.Url.AbsolutePath;
            var body =
                path.EndsWith("/accessibleproperties",
                    StringComparison.Ordinal) ?
                    (_paid ? PaidProperties : FreeProperties) :
                path.EndsWith("/evidencekeys",
                    StringComparison.Ordinal) ? EvidenceKeys :
                path.EndsWith("/json", StringComparison.Ordinal) ?
                    (_paid ? PaidLookup : FreeLookup) :
                null;
            try
            {
                if (body == null)
                {
                    context.Response.StatusCode = 404;
                }
                else
                {
                    var bytes = Encoding.UTF8.GetBytes(body);
                    context.Response.ContentType = "application/json";
                    context.Response.ContentLength64 = bytes.Length;
                    await context.Response.OutputStream.WriteAsync(bytes);
                }
                context.Response.Close();
            }
            catch (Exception exception) when (
                exception is HttpListenerException ||
                exception is ObjectDisposedException)
            {
                // An example that ends before its answer is written ends
                // only this answer.
            }
        }
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
