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

using FiftyOne.DeviceDetection.Example.Tests.Cloud;
using FiftyOne.DeviceDetection.Examples;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using GettingStartedWeb =
    FiftyOne.DeviceDetection.Examples.Cloud.GettingStartedWeb.Program;
using CloudUach = Cloud_Client_Hints.Program;

namespace FiftyOne.DeviceDetection.Example.Tests.Web.Cloud;

/// <summary>
/// Renders each cloud web page against a stand-in for the cloud service.
/// A free key, which lacks HardwareVendor and the platform and browser
/// properties, must get the box saying how to get a paid key. A paid key,
/// whose lookup leaves HardwareVendor empty for the device, must not. The examples read the key and the cloud
/// service's address from the process environment, so the tests run apart
/// from the others. No real key or network is needed.
/// </summary>
[TestClass]
[DoNotParallelize]
public class PaidPropertyBoxTests
{
    /// <summary>
    /// Any value, because the stand-in accepts every key.
    /// </summary>
    private const string StandInKey = "stand-in-key";

    /// <summary>
    /// The start of the box, which every page gives this id.
    /// </summary>
    private const string Box = "id=\"paid-properties\"";

    private string _previousKey;

    private string _previousEndPoint;

    [TestInitialize]
    public void Init()
    {
        _previousKey = Environment.GetEnvironmentVariable(
            ExampleUtils.CLOUD_RESOURCE_KEY_ENV_VAR);
        _previousEndPoint = Environment.GetEnvironmentVariable(
            ExampleUtils.CLOUD_ENDPOINT_ENV_VAR);
    }

    [TestCleanup]
    public void Cleanup()
    {
        Environment.SetEnvironmentVariable(
            ExampleUtils.CLOUD_RESOURCE_KEY_ENV_VAR, _previousKey);
        Environment.SetEnvironmentVariable(
            ExampleUtils.CLOUD_ENDPOINT_ENV_VAR, _previousEndPoint);
    }

    /// <summary>
    /// Hosts an example with the stand-in's key and address also given as
    /// configuration, for an example that reads them from its settings
    /// rather than the environment when it is hosted by a test, and with a
    /// longer limit on each request than the example's own.
    /// </summary>
    private sealed class StandInFactory<T> : WebApplicationFactory<T>
        where T : class
    {
        private readonly string _endPoint;

        public StandInFactory(string endPoint)
        {
            _endPoint = endPoint;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // The cloud request engine is the first element in each
            // example's settings.
            const string parameters =
                "PipelineOptions:Elements:0:BuildParameters:";
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(
                    new Dictionary<string, string>
                    {
                        [parameters + "ResourceKey"] = StandInKey,
                        [parameters + "EndPoint"] = _endPoint,
                        [parameters + "TimeOutSeconds"] =
                            CloudStandIn.RequestTimeoutSeconds.ToString(),
                    }));
        }
    }

    /// <summary>
    /// Points the examples at the stand-in, then renders the page.
    /// </summary>
    private static async Task<string> Render<T>(CloudStandIn standIn)
        where T : class
    {
        Environment.SetEnvironmentVariable(
            ExampleUtils.CLOUD_RESOURCE_KEY_ENV_VAR, StandInKey);
        Environment.SetEnvironmentVariable(
            ExampleUtils.CLOUD_ENDPOINT_ENV_VAR, standIn.EndPoint);
        await using var factory = new StandInFactory<T>(standIn.EndPoint);
        using var http = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Add("User-Agent",
            "Mozilla/5.0 (Linux; Android 9; SAMSUNG SM-G960U) " +
            "AppleWebKit/537.36 (KHTML, like Gecko) SamsungBrowser/10.1 " +
            "Chrome/71.0.3578.99 Mobile Safari/537.36");
        var response = await http.SendAsync(request);
        var html = await response.Content.ReadAsStringAsync();
        Assert.IsTrue(response.IsSuccessStatusCode,
            $"The page should render. It answered {response.StatusCode}: " +
            html);
        return html;
    }

    private static void AssertBox(
        string html,
        string content,
        string tier = "a paid Resource Key")
    {
        StringAssert.Contains(html, Box,
            "A key without a paid property the page shows should get the " +
            "box.");
        StringAssert.Contains(html, "Some of the properties this example " +
            $"uses are not in the Resource Key in use. They need {tier}: " +
            "create one that includes them on the <a href=\"" +
            WebUtility.HtmlEncode(ExampleUtils.TaggedLink("configure",
                content, ExampleUtils.CREATE_KEY_TERM)) + "\">");
        Assert.IsFalse(
            html.Contains("If yours is paid, add", StringComparison.Ordinal),
            "A Resource Key's properties cannot be changed after it is " +
            "created, so the box must not say to add them to it.");
    }

    [TestMethod]
    public async Task GettingStartedWeb_FreeKey_ShowsTheBox()
    {
        using var standIn = new CloudStandIn(StandInAnswer.FreeKey);
        var html = await Render<GettingStartedWeb>(standIn);
        // The page shows PriceBand, which only a Pro or Bespoke key has, so
        // that's the key that has every property the page shows.
        AssertBox(html,
            "examples-cloud-gettingstarted-web-views-home-index.cshtml",
            "a Pro or Bespoke Resource Key");
    }

    /// <summary>
    /// An Essentials key has HardwareVendor and not PriceBand, which the
    /// page shows, so it must still get the box, naming a Pro or Bespoke
    /// key.
    /// </summary>
    [TestMethod]
    public async Task GettingStartedWeb_EssentialsKey_ShowsTheBoxForPriceBand()
    {
        using var standIn = new CloudStandIn(StandInAnswer.EssentialsKey);
        var html = await Render<GettingStartedWeb>(standIn);
        AssertBox(html,
            "examples-cloud-gettingstarted-web-views-home-index.cshtml",
            "a Pro or Bespoke Resource Key");
    }

    /// <summary>
    /// The other pages don't show PriceBand, so an Essentials key has every
    /// property they show and gets no box.
    /// </summary>
    [TestMethod]
    public async Task CloudUach_EssentialsKey_HasNoBox()
    {
        using var standIn = new CloudStandIn(StandInAnswer.EssentialsKey);
        var html = await Render<CloudUach>(standIn);
        Assert.IsFalse(html.Contains(Box, StringComparison.Ordinal),
            "A key with HardwareVendor should not get the box.");
    }

    [TestMethod]
    public async Task GettingStartedWeb_PaidKeyWithAnEmptyValue_HasNoBox()
    {
        using var standIn = new CloudStandIn(StandInAnswer.PaidKey);
        var html = await Render<GettingStartedWeb>(standIn);
        Assert.IsFalse(html.Contains(Box, StringComparison.Ordinal),
            "A key with HardwareVendor should not get the box.");
    }

    [TestMethod]
    public async Task CloudUach_FreeKey_ShowsTheBox()
    {
        using var standIn = new CloudStandIn(StandInAnswer.FreeKey);
        var html = await Render<CloudUach>(standIn);
        AssertBox(html,
            "examples-legacy-web-cloud-uach-views-home-index.cshtml");
        // A free key has none of the hardware, platform or browser
        // properties, so each row says so rather than the page failing.
        foreach (var name in new[]
        {
            "Hardware Vendor", "Hardware Name", "Platform Vendor",
            "Platform Name", "Platform Version", "Browser Vendor",
            "Browser Name", "Browser Version",
        })
        {
            StringAssert.Contains(html,
                $"{name}:</td><td class=\"c-eg-table__cell\">" +
                "Needs a paid Resource Key</td>");
        }
    }

    [TestMethod]
    public async Task CloudUach_PaidKeyWithAnEmptyValue_HasNoBox()
    {
        using var standIn = new CloudStandIn(StandInAnswer.PaidKey);
        var html = await Render<CloudUach>(standIn);
        Assert.IsFalse(html.Contains(Box, StringComparison.Ordinal),
            "A key with HardwareVendor should not get the box.");
    }
}
