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

using FiftyOne.DeviceDetection.Examples;
using FiftyOne.Example.Tests.Shared;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.DeviceDetection.Example.Tests.Cloud;

/// <summary>
/// How the stand-in for the cloud service answers.
/// </summary>
public enum StandInAnswer
{
    /// <summary>
    /// As for a resource key that does not include the hardware lookup.
    /// </summary>
    NoHardware,

    /// <summary>
    /// As for a key that does, where every lookup matches no device.
    /// </summary>
    NoDevices,

    /// <summary>
    /// With status 500 to every request, as a service that is failing.
    /// </summary>
    Failing,

    /// <summary>
    /// With status 500 to the first request for the key's properties, then
    /// as <see cref="NoHardware"/>.
    /// </summary>
    FailsOnceThenNoHardware,

    /// <summary>
    /// With status 500 to the first request for the key's properties, then
    /// as <see cref="NoDevices"/>.
    /// </summary>
    FailsOnceThenNoDevices,

    /// <summary>
    /// With status 403 to every request for the key's properties, as the
    /// service does for a key it refuses.
    /// </summary>
    RefusesTheKey,

    /// <summary>
    /// As <see cref="NoDevices"/> for the key's properties, then with
    /// status 500 to every lookup.
    /// </summary>
    LookupFails,

    /// <summary>
    /// As <see cref="NoDevices"/>, with one more profile property whose
    /// name and list type the SDK does not know.
    /// </summary>
    UnknownProfileProperty,

    /// <summary>
    /// As for a free Resource Key, which of the properties the examples
    /// show includes only IsMobile and DeviceType, answering every lookup
    /// with a mobile device.
    /// </summary>
    FreeKey,

    /// <summary>
    /// As for a Pro Resource Key, which also includes the platform,
    /// browser, and hardware properties and PriceBand, answering every
    /// lookup with no HardwareVendor, as for a device the data can't name.
    /// </summary>
    PaidKey,

    /// <summary>
    /// As <see cref="PaidKey"/>, for an Essentials Resource Key, which has
    /// the platform, browser, and hardware properties but not PriceBand.
    /// </summary>
    EssentialsKey,
}

/// <summary>
/// A stand-in for the cloud service on this machine. It answers as
/// <see cref="StandInAnswer"/> says, answers anything else with 404, and
/// records the path of every request so a test can check what an example
/// asked for.
/// </summary>
internal sealed class CloudStandIn : IDisposable
{
    /// <summary>
    /// The seconds a test gives a request to the stand-in. It answers at
    /// once, so the limit is only there to end a hang.
    /// </summary>
    public const int RequestTimeoutSeconds = 60;

    /// <summary>
    /// The service's answer for a key without the hardware element, cut
    /// down to one device property.
    /// </summary>
    private const string AccessibleProperties =
        "{\"Products\":{\"device\":{\"DataTier\":\"CloudV5Basic\"," +
        "\"Properties\":[{\"Name\":\"IsMobile\",\"Type\":\"Boolean\"," +
        "\"Category\":\"Device\",\"DelayExecution\":false}]}}}";

    /// <summary>
    /// The service's answer for a key with the hardware element, cut down
    /// to one device property and the profile properties the examples
    /// print.
    /// </summary>
    private const string AccessiblePropertiesWithHardware =
        "{\"Products\":{\"device\":{\"DataTier\":\"CloudV5Bespoke\"," +
        "\"Properties\":[{\"Name\":\"IsMobile\",\"Type\":\"Boolean\"," +
        "\"Category\":\"Device\",\"DelayExecution\":false}]}," +
        "\"hardware\":{\"DataTier\":\"CloudV5Bespoke\"," +
        "\"Properties\":[{\"Name\":\"Profiles\",\"Type\":\"Array\"," +
        "\"Category\":\"\",\"DelayExecution\":false," +
        "\"EvidenceProperties\":[],\"ItemProperties\":[" +
        "{\"Name\":\"HardwareVendor\",\"Type\":\"String\"," +
        "\"Category\":\"Name\",\"DelayExecution\":false}," +
        "{\"Name\":\"HardwareName\",\"Type\":\"Array\"," +
        "\"Category\":\"Name\",\"DelayExecution\":false}," +
        "{\"Name\":\"HardwareModel\",\"Type\":\"String\"," +
        "\"Category\":\"Name\",\"DelayExecution\":false}]}]}}}";

    /// <summary>
    /// <see cref="AccessiblePropertiesWithHardware"/> with one more profile
    /// property of a name the SDK does not know and a list type.
    /// </summary>
    private const string AccessiblePropertiesWithUnknownProperty =
        "{\"Products\":{\"hardware\":{\"DataTier\":\"CloudV5Bespoke\"," +
        "\"Properties\":[{\"Name\":\"Profiles\",\"Type\":\"Array\"," +
        "\"Category\":\"\",\"DelayExecution\":false," +
        "\"EvidenceProperties\":[],\"ItemProperties\":[" +
        "{\"Name\":\"HardwareVendor\",\"Type\":\"String\"," +
        "\"Category\":\"Name\",\"DelayExecution\":false}," +
        "{\"Name\":\"NoSuchListProperty\",\"Type\":\"Array\"," +
        "\"Category\":\"Name\",\"DelayExecution\":false}]}]}}}";

    /// <summary>
    /// The service's answer for <see cref="StandInAnswer.PaidKey"/>, being
    /// <see cref="AccessiblePropertiesEssentials"/> and PriceBand.
    /// </summary>
    private const string AccessiblePropertiesPaid =
        "{\"Products\":{\"device\":{\"DataTier\":\"CloudV5Pro\",\"Properties\":[" +
        "{\"Name\":\"PriceBand\",\"Type\":\"String\",\"Category\":\"Price\"," +
        "\"DelayExecution\":false}," + EssentialsPropertyList + "]}}}";

    /// <summary>
    /// The service's answer for <see cref="StandInAnswer.EssentialsKey"/>.
    /// </summary>
    private const string AccessiblePropertiesEssentials =
        "{\"Products\":{\"device\":{\"DataTier\":\"CloudV5Essentials\",\"Properties\":[" +
        EssentialsPropertyList + "]}}}";

    /// <summary>
    /// The properties the examples show that an Essentials key has.
    /// </summary>
    private const string EssentialsPropertyList =
        "{\"Name\":\"IsMobile\"," +
        "\"Type\":\"Boolean\",\"Category\":\"Device\",\"DelayExecution\":false}," +
        "{\"Name\":\"DeviceType\",\"Type\":\"String\",\"Category\":\"Device\"," +
        "\"DelayExecution\":false},{\"Name\":\"PlatformVendor\",\"Type\":\"String\"," +
        "\"Category\":\"Operating System\",\"DelayExecution\":false}," +
        "{\"Name\":\"PlatformName\",\"Type\":\"String\",\"Category\":\"Operating System\"," +
        "\"DelayExecution\":false},{\"Name\":\"PlatformVersion\",\"Type\":\"String\"," +
        "\"Category\":\"Operating System\",\"DelayExecution\":false}," +
        "{\"Name\":\"BrowserVendor\",\"Type\":\"String\",\"Category\":\"Browser\"," +
        "\"DelayExecution\":false},{\"Name\":\"BrowserName\",\"Type\":\"String\"," +
        "\"Category\":\"Browser\",\"DelayExecution\":false},{\"Name\":\"BrowserVersion\"," +
        "\"Type\":\"String\",\"Category\":\"Browser\",\"DelayExecution\":false}," +
        "{\"Name\":\"HardwareVendor\",\"Type\":\"String\",\"Category\":\"Name\"," +
        "\"DelayExecution\":false},{\"Name\":\"HardwareName\",\"Type\":\"Array\"," +
        "\"Category\":\"Name\",\"DelayExecution\":false}";

    /// <summary>
    /// The service's answer to a lookup for <see cref="StandInAnswer.PaidKey"/>.
    /// </summary>
    private const string MobileDeviceNoVendorWithPriceBand =
        "{\"device\":{" + FreeValues + "," + PlatformAndBrowserValues +
        ",\"priceband\":\"250-299\",\"hardwarevendor\":null," +
        "\"hardwarevendornullreason\":\"No matching profiles could be " +
        "found.\",\"hardwarename\":[\"Galaxy S9\"]}}";

    /// <summary>
    /// The service's answer to a lookup for
    /// <see cref="StandInAnswer.EssentialsKey"/>.
    /// </summary>
    private const string MobileDeviceNoVendor =
        "{\"device\":{" + FreeValues + "," + PlatformAndBrowserValues +
        ",\"hardwarevendor\":null," +
        "\"hardwarevendornullreason\":\"No matching profiles could be " +
        "found.\",\"hardwarename\":[\"Galaxy S9\"]}}";

    /// <summary>
    /// The service's answer to a lookup for <see cref="StandInAnswer.FreeKey"/>.
    /// </summary>
    private const string MobileDevice =
        "{\"device\":{" + FreeValues + "}}";

    /// <summary>
    /// The values of the free properties in a lookup's answer.
    /// </summary>
    private const string FreeValues =
        "\"ismobile\":true,\"devicetype\":\"SmartPhone\"";

    /// <summary>
    /// The values of the platform and browser properties, which need a
    /// paid key, in a lookup's answer.
    /// </summary>
    private const string PlatformAndBrowserValues =
        "\"platformvendor\":\"Google\",\"platformname\":\"Android\",\"platformversion\":\"9.0\",\"browservendor\":\"Samsung\",\"browsername\":\"Samsung Browser\",\"browserversion\":\"10.1\"";

    /// <summary>
    /// The service's answer for <see cref="StandInAnswer.FreeKey"/>, being
    /// the properties the examples show that a free key has.
    /// </summary>
    private const string AccessiblePropertiesFree =
        "{\"Products\":{\"device\":{\"DataTier\":\"CloudV5Basic\",\"Properties\":[{\"Name\":\"IsMobile\"," +
        "\"Type\":\"Boolean\",\"Category\":\"Device\",\"DelayExecution\":false}," +
        "{\"Name\":\"DeviceType\",\"Type\":\"String\",\"Category\":\"Device\"," +
        "\"DelayExecution\":false}]}}}";

    /// <summary>
    /// The service's answer to a lookup that matches no device.
    /// </summary>
    private const string NoDevices = "{\"hardware\":{\"profiles\":[]}}";

    /// <summary>
    /// The service's form of an error answer.
    /// </summary>
    private const string Failure =
        "{\"errors\":[\"The stand-in service is failing.\"]}";

    /// <summary>
    /// Part of the service's evidence key list, including the keys the
    /// hardware lookups use.
    /// </summary>
    private const string EvidenceKeys =
        "[\"query.tac\",\"query.nativemodel\",\"header.user-agent\"]";

    private readonly HttpListener _listener;

    private readonly List<string> _paths = new List<string>();

    private readonly Task _serving;

    private readonly StandInAnswer _answer;

    private int _propertyRequests;

    private readonly CancellationTokenSource _stopping =
        new CancellationTokenSource();

    /// <param name="answer">How the stand-in answers.</param>
    public CloudStandIn(StandInAnswer answer = StandInAnswer.NoHardware)
    {
        _answer = answer;
        _listener = LoopbackHttpListener.Start(out var port);
        EndPoint = LoopbackHttpListener.Url(port) + "api/v4/";
        _serving = Task.Run(Serve);
    }

    /// <summary>
    /// The endpoint to give an example in place of the cloud service's.
    /// </summary>
    public string EndPoint { get; }

    /// <summary>
    /// The environment an example runs in to call this stand-in with the
    /// key, and to wait <see cref="RequestTimeoutSeconds"/> for each
    /// request.
    /// </summary>
    public Dictionary<string, string> ExampleEnvironment(string key) =>
        new Dictionary<string, string>
        {
            [ExampleUtils.CLOUD_RESOURCE_KEY_ENV_VAR] = key,
            [ExampleUtils.CLOUD_ENDPOINT_ENV_VAR] = EndPoint,
            [ExampleUtils.CLOUD_TIMEOUT_ENV_VAR] =
                RequestTimeoutSeconds.ToString(CultureInfo.InvariantCulture),
        };

    /// <summary>
    /// The path of every request received so far.
    /// </summary>
    public IReadOnlyList<string> Paths
    {
        get
        {
            lock (_paths)
            {
                return _paths.ToArray();
            }
        }
    }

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
                // Stopping the listener ends the wait for a request.
                return;
            }
            try
            {
                await Answer(context);
            }
            catch (Exception exception) when (
                exception is HttpListenerException ||
                exception is IOException ||
                exception is ObjectDisposedException)
            {
                // An example that ends before its answer is written, or
                // a listener that is stopping, ends only this answer.
            }
        }
    }

    private async Task Answer(HttpListenerContext context)
    {
        var path = context.Request.Url.AbsolutePath;
        lock (_paths)
        {
            _paths.Add(path);
        }
        var isProperties = path.EndsWith("/accessibleproperties",
            StringComparison.Ordinal);
        var failsOnce =
            _answer == StandInAnswer.FailsOnceThenNoHardware ||
            _answer == StandInAnswer.FailsOnceThenNoDevices;
        var isLookup = path.EndsWith("/json", StringComparison.Ordinal);
        var refused = _answer == StandInAnswer.RefusesTheKey &&
            isProperties;
        var fail = _answer == StandInAnswer.Failing ||
            (_answer == StandInAnswer.LookupFails && isLookup) ||
            (failsOnce && isProperties &&
                Interlocked.Increment(ref _propertyRequests) == 1);
        var noDevices = _answer == StandInAnswer.NoDevices ||
            _answer == StandInAnswer.FailsOnceThenNoDevices ||
            _answer == StandInAnswer.LookupFails ||
            _answer == StandInAnswer.UnknownProfileProperty;
        var body =
            fail || refused ? Failure :
            isProperties ?
                (_answer == StandInAnswer.PaidKey ?
                    AccessiblePropertiesPaid :
                _answer == StandInAnswer.EssentialsKey ?
                    AccessiblePropertiesEssentials :
                _answer == StandInAnswer.FreeKey ?
                    AccessiblePropertiesFree :
                _answer == StandInAnswer.UnknownProfileProperty ?
                    AccessiblePropertiesWithUnknownProperty :
                noDevices ?
                    AccessiblePropertiesWithHardware :
                    AccessibleProperties) :
            path.EndsWith("/evidencekeys",
                StringComparison.Ordinal) ? EvidenceKeys :
            isLookup && noDevices ? NoDevices :
            isLookup && _answer == StandInAnswer.FreeKey ? MobileDevice :
            isLookup && _answer == StandInAnswer.PaidKey ?
                MobileDeviceNoVendorWithPriceBand :
            isLookup && _answer == StandInAnswer.EssentialsKey ?
                MobileDeviceNoVendor :
            null;
        if (body == null)
        {
            context.Response.StatusCode = 404;
        }
        else
        {
            if (fail || refused)
            {
                context.Response.StatusCode = refused ? 403 : 500;
            }
            var bytes = Encoding.UTF8.GetBytes(body);
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = bytes.Length;
            await context.Response.OutputStream.WriteAsync(bytes);
        }
        context.Response.Close();
    }
}
