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

// A Human Confidence gate in front of a retailer's product pages and price
// API, using only ASP.NET Core. Run it, then open
// http://localhost:5151/products/1
//
//   _51DEGREES_RESOURCE_KEY=... _51DEGREES_LICENSE_KEY=... dotnet run
//
// Environment variables:
//   _51DEGREES_RESOURCE_KEY        goes in the holding page
//   _51DEGREES_LICENSE_KEY         stays on the server, and redeems
//   _51DEGREES_CLOUD_ENDPOINT      the API base, ending /api/v4/
//   _51DEGREES_EXAMPLE_HTTP_PORTS  the port, 5151 unless set
//   _51DEGREES_GA4_MEASUREMENT_ID  your GA4 measurement ID, G-..., to send
//                                  Human Confidence to Google Analytics
//   _51DEGREES_GA4_API_SECRET      a Measurement Protocol API secret for
//                                  that stream, which stays on the server
//   _51DEGREES_GA4_ENDPOINT        GA4's collect address, unless set
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;

var api = (Environment.GetEnvironmentVariable("_51DEGREES_CLOUD_ENDPOINT")
    is { Length: > 0 } endpoint ? endpoint
    : "https://cloud.51degrees.com/api/v4/").TrimEnd('/') + "/";
// Stays on the server.
var license = Environment.GetEnvironmentVariable("_51DEGREES_LICENSE_KEY") ?? "";
// Goes in the page.
var resource = Environment.GetEnvironmentVariable("_51DEGREES_RESOURCE_KEY") ?? "";
var port = int.Parse((Environment.GetEnvironmentVariable(
    "_51DEGREES_EXAMPLE_HTTP_PORTS") is { Length: > 0 } ports ? ports
    : "5151").Split(',')[0]);
const int KeepMinutes = 30; // check again after 30 minutes
const int MaxSessions = 10000; // the oldest goes first
const int TimeoutSeconds = 2; // a slow cloud can't hold up the website longer
const int MaxSealedBytes = 16384; // larger than any sealed value, never sent
const int MaxFormBytes = 65536; // the most of a form body that is read
var ga4Id = Environment.GetEnvironmentVariable(
    "_51DEGREES_GA4_MEASUREMENT_ID") ?? "";
// Stays on the server.
var ga4Secret = Environment.GetEnvironmentVariable(
    "_51DEGREES_GA4_API_SECRET") ?? "";
// Google's validation server, /debug/mp/collect, answers with what is wrong
// with an event and collects nothing.
var ga4Endpoint = Environment.GetEnvironmentVariable("_51DEGREES_GA4_ENDPOINT")
    is { Length: > 0 } collect ? collect
    : "https://www.google-analytics.com/mp/collect";

var cloud = new HttpClient { Timeout = TimeSpan.FromSeconds(TimeoutSeconds) };

// Redeems a sealed value with the cloud, for the session's transaction.
// Returns High, Medium or Low. Medium when the cloud can't be reached or
// doesn't answer in 2 seconds.
async Task<string> Redeem(string sealedValue, string? transaction)
{
    // An empty or oversized value is never sent, and counts as Medium. So is
    // a value from a session with no transaction, which can't be tied to it.
    if (sealedValue.Length == 0
        || Encoding.UTF8.GetByteCount(sealedValue) > MaxSealedBytes
        || string.IsNullOrEmpty(transaction))
    {
        return "Medium";
    }
    using var request = new HttpRequestMessage(
        HttpMethod.Post, api + "hc/redeem")
    {
        // The cloud redeems the value only for the transaction it was made
        // for.
        Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["sealedResult"] = sealedValue,
            ["transaction"] = transaction,
        }),
    };
    // The License Key goes in a header, never the URL or the page.
    request.Headers.Add("X-51D-License-Key", license);
    HttpResponseMessage response;
    try
    {
        response = await cloud.SendAsync(request);
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
    {
        // The cloud couldn't be reached in time, so the value is Medium.
        return "Medium";
    }
    using (response)
    {
        // An error status counts as Medium.
        if (response.IsSuccessStatusCode == false)
        {
            return "Medium";
        }
        try
        {
            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());
            var root = json.RootElement;
            // Any status other than success counts as Medium.
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("status", out var status)
                && status.ValueKind == JsonValueKind.String
                && status.GetString() == "success"
                && root.TryGetProperty("humanConfidence", out var level)
                && level.ValueKind == JsonValueKind.String
                && level.GetString() is "High" or "Medium" or "Low"
                ? level.GetString()!
                : "Medium";
        }
        catch (JsonException)
        {
            // An answer that isn't JSON counts as Medium.
            return "Medium";
        }
    }
}

// Sends the level to GA4 as the page's own event, fod, through the
// Measurement Protocol, so it joins the visitor's visit. It sends only when
// both GA4 settings are set and the page sent its GA4 client ID.
async Task SendToGa4(string answer, string? clientId, string? sessionId)
{
    if (ga4Id.Length == 0 || ga4Secret.Length == 0
        || Regex.IsMatch(clientId ?? "", @"^[A-Za-z0-9_.-]{1,100}\z") == false)
    {
        return;
    }
    var parameters = new Dictionary<string, object>
    {
        ["derived_humanconfidence"] = answer,
    };
    // The session ID joins the event to the visit the page's tag started.
    if (Regex.IsMatch(sessionId ?? "", @"^[0-9]{1,15}\z"))
    {
        parameters["session_id"] =
            long.Parse(sessionId!, CultureInfo.InvariantCulture);
    }
    using var request = new HttpRequestMessage(HttpMethod.Post, ga4Endpoint
        + "?measurement_id=" + Uri.EscapeDataString(ga4Id)
        + "&api_secret=" + Uri.EscapeDataString(ga4Secret))
    {
        Content = new StringContent(JsonSerializer.Serialize(new
        {
            client_id = clientId,
            events = new[] { new { name = "fod", @params = parameters } },
        })),
    };
    request.Content.Headers.ContentType =
        new MediaTypeHeaderValue("application/json");
    HttpResponseMessage response;
    try
    {
        response = await cloud.SendAsync(request);
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
    {
        // The error's text can hold the URL, and so the API secret, so only
        // its kind is logged.
        Console.Error.WriteLine($"GA4: {e.GetType().Name}");
        return;
    }
    using (response)
    {
        // GA4 answers with no body. Its validation server answers with what
        // is wrong with the event, if anything.
        var text = await response.Content.ReadAsStringAsync();
        if (response.IsSuccessStatusCode == false || text.Length > 0)
        {
            Console.WriteLine($"GA4: {(int)response.StatusCode} {text}");
        }
    }
}

// The page an unchecked session gets. It loads the 51Degrees script with
// the Resource Key and the session's transaction value, posts the sealed
// value to /human-check, with the page's GA4 client ID and session ID when
// GA4 is set up, and reloads.
string HoldingPage(string transaction)
{
    // Your Google tag, with no page view for this holding page.
    var tag = ga4Id.Length > 0 ? $$"""
<script async src="https://www.googletagmanager.com/gtag/js?id={{Uri.EscapeDataString(ga4Id)}}"></script>
<script>
window.dataLayer = window.dataLayer || [];
function gtag() { dataLayer.push(arguments); }
gtag('js', new Date());
gtag('config', {{JsonSerializer.Serialize(ga4Id)}}, { send_page_view: false });
</script>

""" : "";
    return $$"""
<!doctype html>
<html lang="en"><head><meta charset="utf-8"><title>One moment</title></head>
<body><p>One moment, please.</p>
{{tag}}<script src="{{api}}{{Uri.EscapeDataString(resource)}}.js?transaction={{Uri.EscapeDataString(transaction)}}"></script>
<script>
var GA4 = {{JsonSerializer.Serialize(ga4Id)}};
var sent = false;
function send(value) {
  if (sent) return;
  sent = true;
  var body = 'humanconfidence=' + encodeURIComponent(value || '');
  var posted = false;
  function post() {
    if (posted) return;
    posted = true;
    fetch('/human-check', {
      method: 'POST',
      headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
      body: body
    }).finally(function () { location.reload(); });
  }
  if (!GA4 || typeof gtag === 'undefined') return post();
  // The GA4 client ID and session ID go with the sealed value, so the
  // server's event joins this visit. A blocked tag never answers, so the
  // page posts without them after a second.
  var asked = 0;
  function got(name) {
    return function (id) {
      if (id) body += '&' + name + '=' + encodeURIComponent(id);
      if (++asked === 2) post();
    };
  }
  gtag('get', GA4, 'client_id', got('ga_client_id'));
  gtag('get', GA4, 'session_id', got('ga_session_id'));
  setTimeout(post, 1000);
}
// If the script hasn't completed after 10 seconds, carry on without it.
setTimeout(function () { send(''); }, 10000);
if (typeof fod !== 'undefined') {
  fod.complete(function (data) {
    send(data.derived && data.derived.humanconfidence);
  });
}
</script></body></html>
""";
}

// Each session is kept on the server, under a random id in its cookie.
var sessions = new ConcurrentDictionary<string, Session>();
var sessionIds = new ConcurrentQueue<string>(); // the oldest first

// The request's session, or a new one with a cookie set on the response.
Session SessionOf(HttpContext context)
{
    if (context.Request.Cookies.TryGetValue("sid", out var id)
        && sessions.TryGetValue(id, out var known))
    {
        return known;
    }
    var fresh = RandomHex();
    var session = new Session();
    sessions[fresh] = session;
    sessionIds.Enqueue(fresh);
    if (sessionIds.Count > MaxSessions && sessionIds.TryDequeue(out var oldest))
    {
        sessions.TryRemove(oldest, out _);
    }
    context.Response.Cookies.Append("sid", fresh, new CookieOptions
    {
        Path = "/",
        HttpOnly = true,
        SameSite = SameSiteMode.Lax,
    });
    return session;
}

// 32 random bytes, as hex.
static string RandomHex() =>
    Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

// The visitor's IP address. Behind a load balancer or CDN, take it from the
// header yours sets instead.
static string IpOf(HttpContext context) =>
    context.Connection.RemoteIpAddress?.ToString() ?? "";

// The session's answer, if it's still fresh and was given for this IP
// address. Otherwise null, and the session counts as unchecked.
static Human? Checked(Session session, HttpContext context) =>
    session.Human is { } human && human.Until > DateTimeOffset.UtcNow
        && human.Ip == IpOf(context)
        ? human
        : null;

// Sends an answer.
static Task Send(HttpResponse response, int status, string body,
    params (string Name, string Value)[] headers)
{
    response.StatusCode = status;
    response.ContentType = "text/html; charset=utf-8";
    foreach (var (name, value) in headers)
    {
        response.Headers[name] = value;
    }
    // A 204 answer has no body, so nothing is written for an empty one.
    return body.Length == 0 ? Task.CompletedTask : response.WriteAsync(body);
}

// Reads a form body of up to 64 KB. Anything else reads as an empty form.
static async Task<IFormCollection> FormOf(HttpRequest request)
{
    try
    {
        return request.HasFormContentType
            ? await request.ReadFormAsync(
                new FormOptions { ValueLengthLimit = MaxFormBytes })
            : FormCollection.Empty;
    }
    catch (InvalidDataException)
    {
        return FormCollection.Empty;
    }
}

// Printed when the server starts, with links to follow up.
const string FindOutMore = """
Find out more:
	The Pipeline API: https://github.com/51Degrees/51degrees-dotnet/tree/main/pipeline
	This gate, explained: https://51degrees.com/documentation/_services__cloud__human_confidence.html?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-humanconfidence-humanconfidencegate-program.cs&utm_term=find-out-more-guide
	Human Confidence quick start: https://51degrees.com/documentation/_human_confidence__quickstart.html?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-humanconfidence-humanconfidencegate-program.cs&utm_term=find-out-more-quickstart
	Contact us: https://51degrees.com/contact-us?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-humanconfidence-humanconfidencegate-program.cs&utm_term=find-out-more-contact
""";

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls($"http://localhost:{port}");
// Only warnings and errors from ASP.NET Core, so the gate's own lines show.
builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
var app = builder.Build();

app.Run(async context =>
{
    var session = SessionOf(context);
    var request = context.Request;
    var path = request.Path.Value ?? "";

    // The holding page posts the sealed value here.
    if (HttpMethods.IsPost(request.Method) && path == "/human-check")
    {
        var form = await FormOf(request);
        var sealedValue = form["humanconfidence"].ToString();
        // Take the transaction value out of the session, so it's used once.
        var transaction = session.Transaction;
        session.Transaction = null;
        var answer = await Redeem(sealedValue, transaction);
        if (answer == "Low")
        {
            Console.WriteLine($"Low: {IpOf(context)} {request.Headers.UserAgent}");
        }
        session.Human = new Human(answer,
            DateTimeOffset.UtcNow.AddMinutes(KeepMinutes), IpOf(context));
        await SendToGa4(answer, form["ga_client_id"].FirstOrDefault(),
            form["ga_session_id"].FirstOrDefault());
        await Send(context.Response, 204, "");
        return;
    }

    // Pages for people. Unchecked sessions get the holding page first.
    if (HttpMethods.IsGet(request.Method)
        && Regex.IsMatch(path, "^/products/[^/]+$"))
    {
        var human = Checked(session, context);
        if (human == null)
        {
            // A random value ties the sealed value the page gets to this
            // session.
            session.Transaction ??= RandomHex();
            await Send(context.Response, 200, HoldingPage(session.Transaction),
                ("Cache-Control", "no-store"));
            return;
        }
        if (human.Answer == "High")
        {
            await Send(context.Response, 200, "Product page with prices");
            return;
        }
        await Send(context.Response, 302, "", ("Location",
            human.Answer == "Low" ? "/automated-access" : "/challenge"));
        return;
    }

    // APIs answer only sessions the gate has let in.
    if (HttpMethods.IsGet(request.Method)
        && Regex.IsMatch(path, "^/api/prices/[^/]+$"))
    {
        if (Checked(session, context)?.Answer != "High")
        {
            await Send(context.Response, 403, "");
            return;
        }
        await Send(context.Response, 200,
            JsonSerializer.Serialize(new { price = 19.99 }),
            ("Content-Type", "application/json"));
        return;
    }
    if (HttpMethods.IsGet(request.Method) && path == "/challenge")
    {
        await Send(context.Response, 200,
            "Your CAPTCHA, sign-in, or notice goes here.");
        return;
    }
    if (HttpMethods.IsGet(request.Method) && path == "/automated-access")
    {
        await Send(context.Response, 200, "This page is for people. To use "
            + "our prices in software, ask us about a data license.");
        return;
    }
    await Send(context.Response, 404, "Not found");
});

app.Lifetime.ApplicationStarted.Register(() =>
{
    Console.WriteLine($"Open http://localhost:{port}/products/1");
    Console.WriteLine(FindOutMore);
});
app.Run();

// What the server keeps for each session.
class Session
{
    // The transaction value the holding page was given, until it's used.
    public string? Transaction { get; set; }
    // The answer, once the session has been checked.
    public Human? Human { get; set; }
}

// An answer, kept until a time, for the IP address it was given for.
record Human(string Answer, DateTimeOffset Until, string Ip);
