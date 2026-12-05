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

namespace FiftyOne.GeoLocation.Example.Tests;

/// <summary>
/// A stand-in for the cloud service on this machine that answers as it
/// does for a free resource key, which includes Country, Town and IsMobile
/// and not Road. Every lookup gets the same answer, and anything else gets
/// 404.
/// </summary>
internal sealed class FreeKeyStandIn : IDisposable
{
    /// <summary>
    /// The service's answer for the key's properties.
    /// </summary>
    private const string AccessibleProperties =
        "{\"Products\":{" +
        "\"location\":{\"DataTier\":\"CloudV5Basic\",\"Properties\":[" +
        "{\"Name\":\"Country\",\"Type\":\"String\"," +
        "\"Category\":\"Location\",\"DelayExecution\":false}," +
        "{\"Name\":\"Town\",\"Type\":\"String\"," +
        "\"Category\":\"Location\",\"DelayExecution\":false}]}," +
        "\"device\":{\"DataTier\":\"CloudV5Basic\",\"Properties\":[" +
        "{\"Name\":\"IsMobile\",\"Type\":\"Boolean\"," +
        "\"Category\":\"Device\",\"DelayExecution\":false}]}}}";

    /// <summary>
    /// The service's answer to every lookup.
    /// </summary>
    private const string Lookup =
        "{\"location\":{\"country\":\"United Kingdom\",\"town\":\"Reading\"}," +
        "\"device\":{\"ismobile\":true}}";

    /// <summary>
    /// Part of the service's evidence key list.
    /// </summary>
    private const string EvidenceKeys =
        "[\"query.51D_Pos_latitude\",\"query.51D_Pos_longitude\"," +
        "\"header.user-agent\"]";

    private readonly HttpListener _listener = new HttpListener();

    private readonly Task _serving;

    private volatile bool _stopping;

    public FreeKeyStandIn()
    {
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
                    StringComparison.Ordinal) ? AccessibleProperties :
                path.EndsWith("/evidencekeys",
                    StringComparison.Ordinal) ? EvidenceKeys :
                path.EndsWith("/json", StringComparison.Ordinal) ? Lookup :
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
