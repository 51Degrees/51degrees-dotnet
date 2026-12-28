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
using System;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.IpIntelligence.Example.Tests.Cloud;

/// <summary>
/// The kind of Resource Key the stand-in answers as.
/// </summary>
internal enum IpiKey
{
    /// <summary>
    /// A free key, which includes Country and IsMobile only.
    /// </summary>
    Free,

    /// <summary>
    /// A paid key of the lowest tier, which also includes Town,
    /// HardwareVendor and HardwareName, and not RegisteredName.
    /// </summary>
    Essentials,

    /// <summary>
    /// A paid key of a higher tier, which also includes RegisteredName, and
    /// answers Town with no value, as for an address the data can't place.
    /// </summary>
    Pro,

    /// <summary>
    /// A key with the IP Intelligence properties of <see cref="Pro"/> and
    /// the device properties of <see cref="Free"/>. Of the paid properties
    /// the Mixed examples look for, it lacks only HardwareVendor, which is
    /// in every paid key.
    /// </summary>
    ProIpFreeDevice,
}

/// <summary>
/// A stand-in for the cloud service on this machine, answering as for the
/// <see cref="IpiKey"/> it is given. Every lookup gets the same answer,
/// and anything else gets 404.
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

    private const string EssentialsProperties =
        "{\"Products\":{" +
        "\"ip\":{\"DataTier\":\"CloudV5Essentials\",\"Properties\":[" +
        "{\"Name\":\"Country\",\"Type\":\"String\"," +
        "\"Category\":\"Location\",\"DelayExecution\":false}," +
        "{\"Name\":\"Town\",\"Type\":\"String\"," +
        "\"Category\":\"Location\",\"DelayExecution\":false}]}," +
        "\"device\":{\"DataTier\":\"CloudV5Essentials\",\"Properties\":[" +
        "{\"Name\":\"IsMobile\",\"Type\":\"Boolean\"," +
        "\"Category\":\"Device\",\"DelayExecution\":false}," +
        "{\"Name\":\"HardwareVendor\",\"Type\":\"String\"," +
        "\"Category\":\"Name\",\"DelayExecution\":false}," +
        "{\"Name\":\"HardwareName\",\"Type\":\"Array\"," +
        "\"Category\":\"Name\",\"DelayExecution\":false}]}}}";

    private const string ProIpFreeDeviceProperties =
        "{\"Products\":{" +
        "\"ip\":{\"DataTier\":\"CloudV5Pro\",\"Properties\":[" +
        "{\"Name\":\"Country\",\"Type\":\"String\"," +
        "\"Category\":\"Location\",\"DelayExecution\":false}," +
        "{\"Name\":\"Town\",\"Type\":\"String\"," +
        "\"Category\":\"Location\",\"DelayExecution\":false}," +
        "{\"Name\":\"RegisteredName\",\"Type\":\"String\"," +
        "\"Category\":\"Network\",\"DelayExecution\":false}]}," +
        "\"device\":{\"DataTier\":\"CloudV5Basic\",\"Properties\":[" +
        "{\"Name\":\"IsMobile\",\"Type\":\"Boolean\"," +
        "\"Category\":\"Device\",\"DelayExecution\":false}]}}}";

    private const string ProIpFreeDeviceLookup =
        "{\"ip\":{\"country\":\"United Kingdom\",\"town\":\"Reading\"," +
        "\"registeredname\":\"VMCBBUK\"}," +
        "\"device\":{\"ismobile\":false}}";

    private const string EssentialsLookup =
        "{\"ip\":{\"country\":\"United Kingdom\",\"town\":\"Reading\"}," +
        "\"device\":{\"ismobile\":false,\"hardwarevendor\":\"Samsung\"," +
        "\"hardwarename\":[\"Galaxy S9\"]}}";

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

    private readonly HttpListener _listener;

    private readonly Task _serving;

    private readonly IpiKey _key;

    private readonly CancellationTokenSource _stopping =
        new CancellationTokenSource();

    /// <param name="key">The kind of key to answer as.</param>
    public IpiStandIn(IpiKey key)
    {
        _key = key;
        _listener = LoopbackHttpListener.Start(out var port);
        EndPoint = LoopbackHttpListener.Url(port) + "api/v4/";
        _serving = Task.Run(Serve);
    }

    /// <summary>
    /// The endpoint to give an example in place of the cloud service's.
    /// </summary>
    public string EndPoint { get; }

    public void Dispose()
    {
        // Set first, because closing the listener ends the wait for a
        // request with an exception.
        _stopping.Cancel();
        // Close alone, because off Windows a close after a stop binds the
        // port again, which fails if another socket has taken it.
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
                // A request asked for while the listener closes can wait
                // forever, so stopping ends the wait as well.
                context = await _listener.GetContextAsync()
                    .WaitAsync(_stopping.Token);
            }
            catch (Exception) when (_stopping.IsCancellationRequested)
            {
                return;
            }
            var path = context.Request.Url.AbsolutePath;
            var body =
                path.EndsWith("/accessibleproperties",
                    StringComparison.Ordinal) ?
                    (_key == IpiKey.Pro ? PaidProperties :
                        _key == IpiKey.ProIpFreeDevice ?
                            ProIpFreeDeviceProperties :
                        _key == IpiKey.Essentials ?
                            EssentialsProperties : FreeProperties) :
                path.EndsWith("/evidencekeys",
                    StringComparison.Ordinal) ? EvidenceKeys :
                path.EndsWith("/json", StringComparison.Ordinal) ?
                    (_key == IpiKey.Pro ? PaidLookup :
                        _key == IpiKey.ProIpFreeDevice ?
                            ProIpFreeDeviceLookup :
                        _key == IpiKey.Essentials ?
                            EssentialsLookup : FreeLookup) :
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
}
