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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace FiftyOne.HumanConfidence.Examples.Tests;

/// <summary>
/// The two Human Confidence gate examples, each started as its own
/// process, as a person starts it, with _51DEGREES_CLOUD_ENDPOINT naming a
/// stand-in for the cloud on this machine. No real cloud service is called.
/// </summary>
[TestClass]
public class GateExamplesTests
{
    private const string Step1Folder =
        "pipeline/Examples/HumanConfidence/HumanConfidenceGate";
    private const string Step1Assembly =
        "Examples.HumanConfidence.HumanConfidenceGate";
    private const string Ja4Folder =
        "pipeline/Examples/HumanConfidence/HumanConfidenceJa4Gate";
    private const string Ja4Assembly =
        "Examples.HumanConfidence.HumanConfidenceJa4Gate";

    private const string License = "AQTestLicenseKey";
    private const string Resource = "AQTestResourceKey";
    private const string Sealed = "sealedResultNotReal_0123456789";
    private const string Ga4Id = "G-TEST123";
    private const string Ga4Secret = "NotARealGa4ApiSecret";

    /// <summary>
    /// How long an example may take to start listening.
    /// </summary>
    private const int StartTimeoutMilliseconds = 60000;

    /// <summary>
    /// The longest a call to an unreachable cloud may hold a request up,
    /// being the examples' 2 second limit with time to spare.
    /// </summary>
    private const int UnreachableLimitMilliseconds = 4000;

    private static readonly string[] Keys =
    {
        "header.user-agent", "header.accept-language", "header.protocol",
        "header.signature", "header.ja4", "header.h2", "header.client-ip",
        "header.referer", "header.cookie", "header.authorization",
        "header.proxy-authorization", "header.request-method",
        "header.request-path", "header.request-query",
        "query.user-agent",
    };

    private const string MeasuredJa4 = "t13d1516h2_8daaf6152771_02713d6af862";
    private const string MeasuredH2 =
        "1:65536;2:0;4:6291456;6:262144|15663105|0|m,a,s,p";

    private static readonly (string, string)[] Measured =
    {
        ("x-ja4", MeasuredJa4),
        ("x-h2", MeasuredH2),
    };

    private static readonly (string, string)[] Ja4Environment =
    {
        ("_51DEGREES_JA4_HEADER", "x-ja4"),
        ("_51DEGREES_H2_HEADER", "x-h2"),
    };

    private readonly Stack<IDisposable> _running = new();
    private readonly List<Example> _examples = new();

    /// <summary>
    /// Stops everything the test started, and fails it if an example
    /// wrote an error it did not handle.
    /// </summary>
    [TestCleanup]
    public void StopEverything()
    {
        var printed = _examples.Select(e => e.Printed).ToList();
        while (_running.Count > 0)
        {
            _running.Pop().Dispose();
        }
        foreach (var output in printed)
        {
            Assert.DoesNotContain("unhandled exception", output.ToLowerInvariant(),
                "An example wrote an error it did not handle:\n" + output);
        }
    }

    // ---------------------------------------------------------------------
    // Both gates
    // ---------------------------------------------------------------------

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Gate_KeepsTheLast10000Sessions(bool ja4)
    {
        const int kept = 10000;
        var (cloud, visit) = ja4
            ? SetUp(Ja4Folder, Ja4Assembly, Ja4Answer("High"), Ja4Environment,
                Measured)
            : SetUp(Step1Folder, Step1Assembly, Redeemed("success", "High"));
        async Task LetIn()
        {
            await visit.Get("/products/1");
            if (ja4 == false)
            {
                await visit.PostSealed(Sealed);
            }
        }
        async Task<HttpStatusCode> Prices() =>
            (await visit.Get("/api/prices/1")).StatusCode;
        async Task Others(int count)
        {
            using var client = new HttpClient(
                new HttpClientHandler { UseCookies = false });
            await Parallel.ForEachAsync(Enumerable.Range(0, count),
                new ParallelOptions { MaxDegreeOfParallelism = 16 },
                async (_, stop) =>
                {
                    using var response = await client.GetAsync(
                        _examples.Single().Url + "/api/prices/1", stop);
                });
        }
        await LetIn();
        await Others(kept - 1);
        Assert.AreEqual(HttpStatusCode.OK, await Prices());
        await Others(1);
        Assert.AreEqual(HttpStatusCode.Forbidden, await Prices());
        // The visitor is let in again as a new session.
        await LetIn();
        Assert.AreEqual(HttpStatusCode.OK, await Prices());
    }

    // ---------------------------------------------------------------------
    // The step 1 gate
    // ---------------------------------------------------------------------

    [TestMethod]
    public async Task Step1_SendsTheHoldingPageWithItsTransaction()
    {
        var (_, visit) = SetUp(Step1Folder, Step1Assembly,
            Redeemed("success", "High"));
        var page = await visit.Get("/products/1");
        Assert.AreEqual("no-store",
            page.Headers.CacheControl?.ToString());
        var html = await page.Content.ReadAsStringAsync();
        var transaction = Regex.Match(html,
            @"\.js\?transaction=([0-9a-f]{64})""");
        Assert.IsTrue(transaction.Success, html);
        StringAssert.Contains(html, $"/api/v4/{Resource}.js");
        StringAssert.Contains(html, "10000");
        // A reload keeps the same transaction until it is used.
        StringAssert.Contains(
            await (await visit.Get("/products/1")).Content.ReadAsStringAsync(),
            transaction.Groups[1].Value);
    }

    [TestMethod]
    public async Task Step1_RedeemsWithTheLicenseKeyInAHeaderAndTheTransactionOnce()
    {
        var (cloud, visit) = SetUp(Step1Folder, Step1Assembly,
            Redeemed("success", "High"));
        var html = await (await visit.Get("/products/1"))
            .Content.ReadAsStringAsync();
        var transaction = Regex.Match(html, "transaction=([0-9a-f]{64})")
            .Groups[1].Value;
        Assert.AreEqual(HttpStatusCode.NoContent,
            (await visit.PostSealed(Sealed)).StatusCode);
        var call = cloud.Calls.Single();
        Assert.AreEqual("/api/v4/hc/redeem", call.Path);
        Assert.AreEqual(License, call.Headers["X-51D-License-Key"]);
        Assert.AreEqual(Sealed, call.Form["sealedResult"]);
        Assert.AreEqual(transaction, call.Form["transaction"]);
        Assert.DoesNotContain(License, call.Path);
        Assert.AreEqual(HttpStatusCode.OK,
            (await visit.Get("/products/1")).StatusCode);
        Assert.AreEqual("{\"price\":19.99}",
            await (await visit.Get("/api/prices/1")).Content.ReadAsStringAsync());
        // The transaction was used, so a second value has none and is not
        // sent.
        await visit.PostSealed(Sealed);
        Assert.HasCount(1, cloud.Calls);
    }

    [TestMethod]
    [DataRow("Low", "/automated-access", 200, "success", "Low")]
    [DataRow("Medium", "/challenge", 200, "success", "Medium")]
    [DataRow("a status other than success", "/challenge", 200, "replayed", "High")]
    [DataRow("an error status", "/challenge", 500, "success", "High")]
    [DataRow("an answer that is not JSON", "/challenge", 200, null, null)]
    public async Task Step1_SendsTheAnswerWhereItBelongs(string name,
        string location, int status, string? state, string? level)
    {
        var (_, visit) = SetUp(Step1Folder, Step1Assembly, _ =>
            new Reply(status, state == null
                ? "not json"
                : JsonSerializer.Serialize(new
                {
                    status = state,
                    humanConfidence = level,
                })));
        await visit.Get("/products/1");
        await visit.PostSealed(Sealed);
        var page = await visit.Get("/products/1");
        Assert.AreEqual(HttpStatusCode.Found, page.StatusCode, name);
        Assert.AreEqual(location, page.Headers.Location?.ToString(), name);
        Assert.AreEqual(HttpStatusCode.Forbidden,
            (await visit.Get("/api/prices/1")).StatusCode, name);
    }

    [TestMethod]
    public async Task Step1_CountsACloudThatDoesNotAnswerInTimeAsMedium()
    {
        var (_, visit) = SetUp(Step1Folder, Step1Assembly, _ => null);
        await visit.Get("/products/1");
        var timer = Stopwatch.StartNew();
        await visit.PostSealed(Sealed);
        Assert.IsLessThan(UnreachableLimitMilliseconds,
            timer.ElapsedMilliseconds);
        Assert.AreEqual("/challenge",
            (await visit.Get("/products/1")).Headers.Location?.ToString());
        Assert.AreEqual(HttpStatusCode.Forbidden,
            (await visit.Get("/api/prices/1")).StatusCode);
    }

    [TestMethod]
    public async Task Step1_CountsACloudThatCannotBeReachedAsMedium()
    {
        // Nothing listens on a port just closed, so the call is refused.
        var example = Start(Step1Folder, Step1Assembly,
            $"http://127.0.0.1:{FreePort()}/api/v4/");
        var visit = new Browser(example.Url);
        _running.Push(visit);
        await visit.Get("/products/1");
        Assert.AreEqual(HttpStatusCode.NoContent,
            (await visit.PostSealed(Sealed)).StatusCode);
        Assert.AreEqual("/challenge",
            (await visit.Get("/products/1")).Headers.Location?.ToString());
        Assert.AreEqual(HttpStatusCode.Forbidden,
            (await visit.Get("/api/prices/1")).StatusCode);
    }

    [TestMethod]
    [DataRow("an empty value", 0)]
    [DataRow("an oversized value", 16385)]
    public async Task Step1_NeverSendsAValueOutsideTheLimits_AndCountsItAsMedium(
        string name, int length)
    {
        var (cloud, visit) = SetUp(Step1Folder, Step1Assembly,
            Redeemed("success", "High"));
        await visit.Get("/products/1");
        await visit.PostSealed(new string('x', length));
        Assert.IsEmpty(cloud.Calls, name);
        Assert.AreEqual("/challenge",
            (await visit.Get("/products/1")).Headers.Location?.ToString(), name);
    }

    [TestMethod]
    [DataRow("High", "High")]
    [DataRow("Medium when the cloud does not answer", null)]
    public async Task Step1_SendsTheLevelToGa4AsThePageEvent_WithItsClientAndSessionIds(
        string name, string? level)
    {
        var (cloud, visit) = SetUp(Step1Folder, Step1Assembly, call =>
            call.Path.StartsWith("/mp/collect", StringComparison.Ordinal)
                ? new Reply(204, "")
                : level == null ? null : Redeemed("success", level)(call),
            ga4: true);
        var html = await (await visit.Get("/products/1"))
            .Content.ReadAsStringAsync();
        StringAssert.Contains(html, $"googletagmanager.com/gtag/js?id={Ga4Id}");
        StringAssert.Contains(html, "send_page_view: false");
        Assert.DoesNotContain(Ga4Secret, html);
        await visit.PostSealed(Sealed,
            ("ga_client_id", "1234567890.1765380000"),
            ("ga_session_id", "1765380000"));
        var sent = cloud.Calls.Where(c =>
            c.Path.StartsWith("/mp/collect", StringComparison.Ordinal)).ToList();
        Assert.HasCount(1, sent, name);
        Assert.AreEqual(Ga4Id, sent[0].Query["measurement_id"]);
        Assert.AreEqual(Ga4Secret, sent[0].Query["api_secret"]);
        Assert.AreEqual("application/json", sent[0].Headers["Content-Type"]);
        Assert.AreEqual(
            "{\"client_id\":\"1234567890.1765380000\",\"events\":[{\"name\":\"fod\","
            + "\"params\":{\"derived_humanconfidence\":\"" + name.Split(' ')[0]
            + "\",\"session_id\":1765380000}}]}",
            sent[0].Body, name);
    }

    [TestMethod]
    [DataRow("without the GA4 settings", false, "1.2")]
    [DataRow("without a client ID", true, null)]
    [DataRow("with a client ID that is not one", true, "x\"><script>")]
    public async Task Step1_SendsNothingToGa4(string name, bool ga4,
        string? clientId)
    {
        var (cloud, visit) = SetUp(Step1Folder, Step1Assembly, call =>
            call.Path.StartsWith("/mp/collect", StringComparison.Ordinal)
                ? new Reply(204, "")
                : Redeemed("success", "High")(call),
            ga4: ga4);
        var html = await (await visit.Get("/products/1"))
            .Content.ReadAsStringAsync();
        if (ga4 == false)
        {
            Assert.DoesNotContain("googletagmanager", html, name);
        }
        await visit.PostSealed(Sealed, clientId == null
            ? Array.Empty<(string, string)>()
            : new[] { ("ga_client_id", clientId) });
        Assert.IsFalse(cloud.Calls.Any(c =>
            c.Path.StartsWith("/mp/collect", StringComparison.Ordinal)), name);
        Assert.AreEqual(HttpStatusCode.OK,
            (await visit.Get("/products/1")).StatusCode, name);
    }

    [TestMethod]
    public async Task Step1_NeverSendsAValueFromASessionWithNoTransaction()
    {
        var (cloud, visit) = SetUp(Step1Folder, Step1Assembly,
            Redeemed("success", "High"));
        await visit.PostSealed(Sealed);
        Assert.IsEmpty(cloud.Calls);
    }

    // ---------------------------------------------------------------------
    // The JA4 gate
    // ---------------------------------------------------------------------

    [TestMethod]
    public async Task Ja4_SendsOnlyTheListedHeaders_TheMeasuredValues_AndClientIpLast()
    {
        var (cloud, visit) = SetUp(Ja4Folder, Ja4Assembly,
            Ja4Answer("High"), Ja4Environment, Measured.Concat(new[]
            {
                ("User-Agent", "A browser"),
                ("Accept-Language", "en-GB"),
                ("protocol", "forged"),
                ("signature", "forged"),
                ("ja4", "forged"),
                ("Referer", "https://shop.example/list?page=2"),
                ("Cookie", "basket=1"),
                ("Authorization", "Basic dTpw"),
                ("Proxy-Authorization", "Basic dTpw"),
                ("Request-Method", "GET"),
                ("Request-Path", "/"),
                ("Request-Query", "?page=2"),
                ("X-Not-Listed", "1"),
                ("Client-IP", "203.0.113.9"),
            }).ToArray());
        Assert.AreEqual(HttpStatusCode.OK,
            (await visit.Get("/products/1")).StatusCode);
        var call = cloud.Calls.Single(c => c.Path.EndsWith("/json"));
        Assert.AreEqual("A browser", call.Form["user-agent"]);
        Assert.AreEqual("en-GB", call.Form["accept-language"]);
        Assert.AreEqual(MeasuredJa4, call.Form["ja4"]);
        Assert.AreEqual(MeasuredH2, call.Form["h2"]);
        Assert.AreEqual(License, call.Form["license"]);
        Assert.AreEqual(
            "derived.humanconfidence,derived.humanconfidencesource",
            call.Form["values"]);
        Assert.AreEqual("https://shop.example/list", call.Form["referer"]);
        foreach (var dropped in new[] { "protocol", "signature", "cookie",
            "authorization", "proxy-authorization", "request-method",
            "request-path", "request-query", "x-not-listed" })
        {
            Assert.IsNull(call.Form[dropped], dropped);
        }
        // Sent once, as the connection's address, never the visitor's.
        Assert.AreEqual("client-ip", call.Form.AllKeys.Last());
        Assert.AreEqual("127.0.0.1", call.Form["client-ip"]);
        Assert.DoesNotContain(License, call.Path);
    }

    [TestMethod]
    public async Task Ja4_KeepsTheAnswerForTheSameVisitor_AndAsksAgainForAnother()
    {
        var (cloud, visit) = SetUp(Ja4Folder, Ja4Assembly,
            Ja4Answer("High"), Ja4Environment, Measured);
        await visit.Get("/products/1");
        await visit.Get("/products/1");
        Assert.AreEqual(HttpStatusCode.OK,
            (await visit.Get("/api/prices/1")).StatusCode);
        int Asked() => cloud.Calls.Count(c => c.Path.EndsWith("/json"));
        Assert.AreEqual(1, Asked());
        await visit.Get("/products/1", ("x-ja4", "another"));
        Assert.AreEqual(2, Asked());
        await visit.Get("/products/1", ("x-h2", "another"));
        Assert.AreEqual(3, Asked());
    }

    [TestMethod]
    [DataRow("Low", "/automated-access", 200, "Low")]
    [DataRow("no value", "/challenge", 200, null)]
    [DataRow("an error status", "/challenge", 500, "High")]
    public async Task Ja4_SendsTheAnswerWhereItBelongs(string name,
        string location, int status, string? level)
    {
        var (_, visit) = SetUp(Ja4Folder, Ja4Assembly, call =>
            call.Path.EndsWith("evidencekeys")
                ? new Reply(200, JsonSerializer.Serialize(Keys))
                : new Reply(status, JsonSerializer.Serialize(new
                {
                    derived = new { humanconfidence = level },
                })), Ja4Environment, Measured);
        var page = await visit.Get("/products/1");
        Assert.AreEqual(location, page.Headers.Location?.ToString(), name);
        Assert.AreEqual(HttpStatusCode.Forbidden,
            (await visit.Get("/api/prices/1")).StatusCode, name);
    }

    [TestMethod]
    public async Task Ja4_CountsACloudThatDoesNotAnswerInTimeAsMedium()
    {
        var (_, visit) = SetUp(Ja4Folder, Ja4Assembly, _ => null,
            Ja4Environment, Measured);
        var timer = Stopwatch.StartNew();
        Assert.AreEqual("/challenge",
            (await visit.Get("/products/1")).Headers.Location?.ToString());
        Assert.IsLessThan(UnreachableLimitMilliseconds,
            timer.ElapsedMilliseconds);
        Assert.AreEqual(HttpStatusCode.Forbidden,
            (await visit.Get("/api/prices/1")).StatusCode);
    }

    [TestMethod]
    public async Task Ja4_CountsACloudThatCannotBeReachedAsMedium()
    {
        var example = Start(Ja4Folder, Ja4Assembly,
            $"http://127.0.0.1:{FreePort()}/api/v4/", Ja4Environment);
        var visit = new Browser(example.Url, Measured);
        _running.Push(visit);
        Assert.AreEqual("/challenge",
            (await visit.Get("/products/1")).Headers.Location?.ToString());
        Assert.AreEqual(HttpStatusCode.Forbidden,
            (await visit.Get("/api/prices/1")).StatusCode);
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private static Func<Call, Reply?> Redeemed(string status, string level) =>
        _ => new Reply(200, JsonSerializer.Serialize(new
        {
            status,
            humanConfidence = level,
        }));

    private static Func<Call, Reply?> Ja4Answer(string level) =>
        call => call.Path.EndsWith("evidencekeys")
            ? new Reply(200, JsonSerializer.Serialize(Keys))
            : new Reply(200, JsonSerializer.Serialize(new
            {
                derived = new { humanconfidence = level },
            }));

    /// <summary>
    /// Starts a stand-in and an example using it, and a browser for it,
    /// all stopped after the test. With ga4, the example's GA4 settings
    /// point it at the stand-in's /mp/collect.
    /// </summary>
    private (StandIn Cloud, Browser Visit) SetUp(
        string folder,
        string assembly,
        Func<Call, Reply?> answer,
        (string, string)[]? environment = null,
        (string, string)[]? headers = null,
        bool ga4 = false)
    {
        var cloud = new StandIn(answer);
        _running.Push(cloud);
        if (ga4)
        {
            environment = (environment ?? Array.Empty<(string, string)>())
                .Concat(new[]
                {
                    ("_51DEGREES_GA4_MEASUREMENT_ID", Ga4Id),
                    ("_51DEGREES_GA4_API_SECRET", Ga4Secret),
                    ("_51DEGREES_GA4_ENDPOINT",
                        cloud.Base.Replace("/api/v4/", "/mp/collect",
                            StringComparison.Ordinal)),
                }).ToArray();
        }
        var example = Start(folder, assembly, cloud.Base, environment);
        var visit = new Browser(example.Url, headers);
        _running.Push(visit);
        return (cloud, visit);
    }

    /// <summary>
    /// Starts the example's build with the cloud endpoint given, on a free
    /// port, and waits until it says where to open it.
    /// </summary>
    private Example Start(
        string folder,
        string assembly,
        string endpoint,
        (string, string)[]? environment = null)
    {
        var dll = ExampleWithoutKey.FindBuild(folder, assembly);
        var port = FreePort();
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(dll)!,
        };
        start.ArgumentList.Add(dll);
        foreach (var name in start.Environment.Keys
            .Where(k => k.StartsWith("_51DEGREES_", StringComparison.Ordinal))
            .ToList())
        {
            start.Environment.Remove(name);
        }
        start.Environment["_51DEGREES_CLOUD_ENDPOINT"] = endpoint;
        start.Environment["_51DEGREES_LICENSE_KEY"] = License;
        start.Environment["_51DEGREES_RESOURCE_KEY"] = Resource;
        start.Environment["_51DEGREES_EXAMPLE_HTTP_PORTS"] =
            port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var (name, value) in environment ?? Array.Empty<(string, string)>())
        {
            start.Environment[name] = value;
        }
        var example = new Example(Process.Start(start)!, port);
        _running.Push(example);
        _examples.Add(example);
        if (example.Started.Wait(StartTimeoutMilliseconds) == false)
        {
            Assert.Fail($"{assembly} did not start. It wrote:\n" +
                example.Printed);
        }
        return example;
    }

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    /// <summary>
    /// A call the stand-in received.
    /// </summary>
    private sealed record Call(
        string Path,
        System.Collections.Specialized.NameValueCollection Query,
        Dictionary<string, string> Headers,
        string Body,
        System.Collections.Specialized.NameValueCollection Form);

    /// <summary>
    /// What the stand-in sends back.
    /// </summary>
    private sealed record Reply(int Status, string Body);

    /// <summary>
    /// A running example, stopped when disposed.
    /// </summary>
    private sealed class Example : IDisposable
    {
        private readonly Process _process;
        private readonly StringBuilder _printed = new();

        public Example(Process process, int port)
        {
            _process = process;
            Url = $"http://127.0.0.1:{port}";
            process.OutputDataReceived += (_, e) => Read(e.Data);
            process.ErrorDataReceived += (_, e) => Read(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }

        public string Url { get; }

        public ManualResetEventSlim Started { get; } = new();

        public string Printed
        {
            get
            {
                lock (_printed)
                {
                    return _printed.ToString();
                }
            }
        }

        private void Read(string? line)
        {
            if (line == null)
            {
                return;
            }
            lock (_printed)
            {
                _printed.AppendLine(line);
            }
            if (line.StartsWith("Open http://localhost:", StringComparison.Ordinal))
            {
                Started.Set();
            }
        }

        public void Dispose()
        {
            if (_process.HasExited == false)
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit();
            }
            _process.Dispose();
            Started.Dispose();
        }
    }

    /// <summary>
    /// A stand-in for the cloud that records each call and answers it, or
    /// sends nothing at all when the answer is null, so the caller's limit
    /// runs out.
    /// </summary>
    private sealed class StandIn : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly Func<Call, Reply?> _answer;
        private readonly ConcurrentQueue<Call> _calls = new();

        public StandIn(Func<Call, Reply?> answer)
        {
            _answer = answer;
            var port = FreePort();
            Base = $"http://127.0.0.1:{port}/api/v4/";
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _listener.Start();
            _ = Task.Run(Listen);
        }

        public string Base { get; }

        public List<Call> Calls => _calls.ToList();

        private async Task Listen()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (Exception e) when (e is HttpListenerException
                    or ObjectDisposedException or InvalidOperationException)
                {
                    return;
                }
                string body;
                using (var reader = new StreamReader(context.Request.InputStream))
                {
                    body = await reader.ReadToEndAsync();
                }
                var call = new Call(
                    context.Request.Url!.AbsolutePath,
                    HttpUtility.ParseQueryString(context.Request.Url.Query),
                    context.Request.Headers.AllKeys.ToDictionary(
                        k => k!, k => context.Request.Headers[k]!,
                        StringComparer.OrdinalIgnoreCase),
                    body,
                    HttpUtility.ParseQueryString(body));
                _calls.Enqueue(call);
                var reply = _answer(call);
                if (reply == null)
                {
                    continue;
                }
                var bytes = Encoding.UTF8.GetBytes(reply.Body);
                context.Response.StatusCode = reply.Status;
                context.Response.ContentType = "application/json";
                context.Response.ContentLength64 = bytes.Length;
                await context.Response.OutputStream.WriteAsync(bytes);
                context.Response.Close();
            }
        }

        public void Dispose()
        {
            _listener.Abort();
        }
    }

    /// <summary>
    /// A browser stand-in that keeps the session cookie between requests
    /// and follows no redirect.
    /// </summary>
    private sealed class Browser : IDisposable
    {
        private readonly HttpClient _client;
        private readonly (string, string)[] _headers;
        private string _cookie = "";

        public Browser(string url, (string, string)[]? headers = null)
        {
            _client = new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
            })
            {
                BaseAddress = new Uri(url),
                Timeout = TimeSpan.FromSeconds(30),
            };
            _headers = headers ?? Array.Empty<(string, string)>();
        }

        public Task<HttpResponseMessage> Get(string route,
            params (string, string)[] more) =>
            Send(new HttpRequestMessage(HttpMethod.Get, route), more);

        /// <summary>
        /// Posts a sealed value to /human-check, as the holding page does,
        /// with any more fields given.
        /// </summary>
        public Task<HttpResponseMessage> PostSealed(string value,
            params (string Name, string Value)[] more) =>
            Send(new HttpRequestMessage(HttpMethod.Post, "/human-check")
            {
                Content = new FormUrlEncodedContent(
                    new[] { ("humanconfidence", value) }.Concat(more)
                        .Select(f => new KeyValuePair<string, string>(
                            f.Item1, f.Item2))),
            });

        private async Task<HttpResponseMessage> Send(
            HttpRequestMessage request,
            params (string, string)[] more)
        {
            // A header given for this request replaces the one given for
            // every request.
            var names = more.Select(h => h.Item1)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, value) in _headers
                .Where(h => names.Contains(h.Item1) == false).Concat(more))
            {
                request.Headers.TryAddWithoutValidation(name, value);
            }
            if (_cookie.Length > 0)
            {
                request.Headers.TryAddWithoutValidation("Cookie", _cookie);
            }
            var response = await _client.SendAsync(request);
            if (response.Headers.TryGetValues("Set-Cookie", out var set))
            {
                _cookie = set.First().Split(';')[0];
            }
            return response;
        }

        public void Dispose() => _client.Dispose();
    }
}
