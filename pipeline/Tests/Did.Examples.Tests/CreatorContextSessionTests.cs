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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace FiftyOne.Did.Examples.Tests;

/// <summary>
/// The sessions the creator context demo keeps, against its own build with
/// no cloud behind it.
/// </summary>
[TestClass]
public class CreatorContextSessionTests
{
    private const int Kept = 10000;
    private const string NoTransaction = "This session has no transaction";

    [TestMethod]
    public async Task Demo_KeepsTheLast10000Sessions()
    {
        var url = $"http://localhost:{FreePort()}";
        using var process = Start(new Uri(url).Port);
        try
        {
            using var client = new HttpClient(
                new HttpClientHandler { UseCookies = false });
            var first = await Load(client, url);
            var second = await Load(client, url);
            await Parallel.ForEachAsync(Enumerable.Range(0, Kept - 2),
                new ParallelOptions { MaxDegreeOfParallelism = 16 },
                async (_, stop) =>
                {
                    using var response = await client.GetAsync(url, stop);
                });
            // A reload, which takes the place of the first visitor's load,
            // and then a load that takes the place of the second's first.
            await Load(client, url, second);
            await Load(client, url);
            Assert.Contains(NoTransaction, await Redeem(client, url, first));
            // The second has one still. There is no cloud to redeem it at.
            Assert.DoesNotContain(NoTransaction,
                await Redeem(client, url, second));
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }
    }

    [TestMethod]
    public async Task Demo_GivesASessionItsOwnId()
    {
        var url = $"http://localhost:{FreePort()}";
        using var process = Start(new Uri(url).Port);
        try
        {
            using var client = new HttpClient(
                new HttpClientHandler { UseCookies = false });
            var cookie = await Load(client, url);
            Assert.IsNotNull(cookie);
            // It sets no other cookie while the visitor sends this one.
            Assert.IsNull(await Load(client, url, cookie));
            var name = cookie.Split('=')[0];
            Assert.IsNotNull(await Load(client, url, name + "=short"));
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }
    }

    /// <summary>
    /// Loads the page, trying again until the demo listens, and gives the
    /// session cookie it set, or null where it set none.
    /// </summary>
    private static async Task<string?> Load(
        HttpClient client, string url, string? cookie = null)
    {
        for (var tries = 0; ; tries++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (cookie != null)
            {
                request.Headers.Add("Cookie", cookie);
            }
            try
            {
                using var response = await client.SendAsync(request);
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
                return response.Headers.TryGetValues("Set-Cookie", out var set)
                    ? set.Single().Split(';')[0]
                    : null;
            }
            catch (HttpRequestException) when (tries < 300)
            {
                await Task.Delay(100);
            }
        }
    }

    private static async Task<string> Redeem(
        HttpClient client, string url, string? cookie)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get, url + "/redeem?51did=a&result=b");
        request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        return await response.Content.ReadAsStringAsync();
    }

    private static Process Start(int port)
    {
        var dll = ExampleWithoutKey.FindBuild(
            "pipeline/Examples/Did/CreatorContextWeb",
            "Examples.Did.CreatorContextWeb");
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(dll),
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(dll);
        start.ArgumentList.Add("--Logging:LogLevel:Default=None");
        start.Environment["_51DEGREES_RESOURCE_KEY"] = "test";
        start.Environment.Remove("_51DEGREES_LICENSE_KEY");
        start.Environment["_51DEGREES_CLOUD_ENDPOINT"] =
            $"http://localhost:{FreePort()}/api/v4/";
        start.Environment["_51DEGREES_EXAMPLE_HTTP_PORTS"] = port.ToString();
        return Process.Start(start)!;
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
