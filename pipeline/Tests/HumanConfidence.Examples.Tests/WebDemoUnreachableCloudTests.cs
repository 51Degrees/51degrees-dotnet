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


#nullable disable

using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.HumanConfidence.Examples.Tests;

/// <summary>
/// Runs the Human Confidence web demo's own build with the cloud's address
/// on a closed port, and checks that a cloud it can't reach gives Medium,
/// so the session goes to the challenge, never through to the page.
/// </summary>
[TestClass]
public class WebDemoUnreachableCloudTests
{
    private const string Folder =
        "pipeline/Examples/HumanConfidence/HumanConfidenceWeb";
    private const string Assembly =
        "Examples.HumanConfidence.HumanConfidenceWeb";

    /// <summary>
    /// A port on this machine that nothing listens on.
    /// </summary>
    private static int ClosedPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    [TestMethod]
    public async Task AnUnreachableCloud_GivesMedium_NotThePage()
    {
        var dll = ExampleWithoutKey.FindBuild(Folder, Assembly);
        var folder = Path.GetDirectoryName(dll);
        var host = Path.Combine(folder,
            Assembly + (OperatingSystem.IsWindows() ? ".exe" : ""));
        var port = ClosedPort();
        var start = new ProcessStartInfo(File.Exists(host) ? host : "dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = folder,
            CreateNoWindow = true,
        };
        if (File.Exists(host) == false)
        {
            start.ArgumentList.Add(dll);
        }
        start.Environment["_51DEGREES_RESOURCE_KEY"] = "NotARealResourceKey";
        start.Environment["_51DEGREES_LICENSE_KEY"] = "NotARealLicenseKey";
        start.Environment["_51DEGREES_CLOUD_ENDPOINT"] =
            $"http://127.0.0.1:{ClosedPort()}/api/v4/";
        start.Environment["_51DEGREES_EXAMPLE_HTTP_PORTS"] = port.ToString();

        var output = new StringBuilder();
        // The demo can still be writing while a message is made.
        string Log() { lock (output) { return output.ToString(); } }
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => { lock (output) { output.AppendLine(e.Data); } };
        process.ErrorDataReceived += (_, e) => { lock (output) { output.AppendLine(e.Data); } };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            using var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                CookieContainer = new CookieContainer(),
            };
            using var client = new HttpClient(handler)
            {
                BaseAddress = new Uri($"http://localhost:{port}"),
            };
            HttpResponseMessage holding = null;
            for (var i = 0; i < 100 && holding == null; i++)
            {
                try
                {
                    holding = await client.GetAsync("/");
                }
                catch (HttpRequestException)
                {
                    Assert.IsFalse(process.HasExited,
                        "The demo ended before it served: " + Log());
                    Thread.Sleep(200);
                }
            }
            Assert.IsNotNull(holding, "The demo never served: " + Log());
            Assert.AreEqual(HttpStatusCode.OK, holding.StatusCode);

            var check = await client.PostAsync("/human-check",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["humanconfidence"] = "not-a-real-sealed-value",
                }));
            Assert.AreEqual(HttpStatusCode.NoContent, check.StatusCode);

            // Medium goes to the challenge, never through to the page.
            var page = await client.GetAsync("/");
            Assert.AreEqual(HttpStatusCode.Redirect, page.StatusCode,
                "The demo should not let the page through: " + Log());
            Assert.AreEqual("/challenge", page.Headers.Location.ToString());
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }
    }
}
