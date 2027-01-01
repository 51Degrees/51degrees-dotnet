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

// A Human Confidence gate for a host whose TLS terminator or load balancer
// reports the visitor's JA4 and HTTP/2 settings, using only ASP.NET Core.
// There is no holding page. The server sends what it measures to the
// cloud, and Human Confidence comes straight back. Run it, then open
// http://localhost:5151/products/1
//
//   _51DEGREES_LICENSE_KEY=... _51DEGREES_JA4_HEADER=x-ja4 \
//     _51DEGREES_H2_HEADER=x-h2 dotnet run
//
// Environment variables:
//   _51DEGREES_LICENSE_KEY         stays on the server
//   _51DEGREES_JA4_HEADER          the request header holding the JA4
//   _51DEGREES_H2_HEADER           the request header holding the HTTP/2
//                                  settings
//   _51DEGREES_CLOUD_ENDPOINT      the API base, ending /api/v4/
//   _51DEGREES_EXAMPLE_HTTP_PORTS  the port, 5151 unless set
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

var api = (Environment.GetEnvironmentVariable("_51DEGREES_CLOUD_ENDPOINT")
    is { Length: > 0 } endpoint ? endpoint
    : "https://cloud.51degrees.com/api/v4/").TrimEnd('/') + "/";
// Stays on the server.
var license = Environment.GetEnvironmentVariable("_51DEGREES_LICENSE_KEY") ?? "";
// The request headers your TLS terminator or load balancer puts the
// visitor's JA4 and HTTP/2 settings in. Without them the answer has no
// value.
var ja4Header = (Environment.GetEnvironmentVariable("_51DEGREES_JA4_HEADER")
    ?? "").ToLowerInvariant();
var h2Header = (Environment.GetEnvironmentVariable("_51DEGREES_H2_HEADER")
    ?? "").ToLowerInvariant();
var port = int.Parse((Environment.GetEnvironmentVariable(
    "_51DEGREES_EXAMPLE_HTTP_PORTS") is { Length: > 0 } ports ? ports
    : "5151").Split(',')[0]);
const string Values = "derived.humanconfidence,derived.humanconfidencesource";
const int KeepMinutes = 30; // ask the cloud again after 30 minutes
const int MaxSessions = 10000; // the oldest goes first
const int TimeoutSeconds = 2; // a slow cloud can't hold up the website longer
// Larger than any browser sends, never forwarded.
const int MaxBodyBytes = 16384;
// Headers on the cloud's list that a visitor can set to anything. They are
// never sent. protocol describes the connection, which only the server
// knows. Send the signature headers only if your server verifies Web Bot
// Auth.
string[] dropped = ["protocol", "id.usage", "id.email", "id.salt",
    "signature", "signature-input", "signature-agent",
    // Never sent, listed or not. The Cloud Request Engine doesn't send them
    // either.
    "cookie", "authorization", "proxy-authorization", "request-method",
    "request-path", "request-query"];

var cloud = new HttpClient { Timeout = TimeSpan.FromSeconds(TimeoutSeconds) };

// Calls the cloud, with a GET, or a POST of the form body when there is
// one. Returns the JSON answer, or null for an error status or an answer
// that isn't JSON. Throws only when the cloud can't be reached or doesn't
// answer in 2 seconds.
async Task<JsonElement?> Cloud(string path, string? body = null)
{
    using var response = body == null
        ? await cloud.GetAsync(api + path)
        : await cloud.PostAsync(api + path, new StringContent(body,
            Encoding.UTF8, "application/x-www-form-urlencoded"));
    var text = await response.Content.ReadAsStringAsync();
    if (response.IsSuccessStatusCode == false)
    {
        return null;
    }
    try
    {
        return JsonDocument.Parse(text).RootElement;
    }
    catch (JsonException)
    {
        return null;
    }
}

// The request headers the cloud uses, read on the first check and kept.
HashSet<string>? headerNames = null;

// The names of the request headers the cloud uses. Only these are sent.
// Null when the cloud gave no list.
async Task<HashSet<string>?> CloudHeaders()
{
    if (headerNames == null)
    {
        var keys = await Cloud("evidencekeys");
        if (keys is not { ValueKind: JsonValueKind.Array } list)
        {
            return null;
        }
        headerNames = list.EnumerateArray()
            .Where(k => k.ValueKind == JsonValueKind.String
                && k.GetString()!.StartsWith(
                    "header.", StringComparison.Ordinal))
            .Select(k => k.GetString()!.Substring(7).ToLowerInvariant())
            .ToHashSet();
    }
    return headerNames;
}

// The visitor's IP address, JA4 and HTTP/2 settings, as your server sees
// them. Behind a load balancer or CDN, take the address from the header
// yours sets instead.
Visitor VisitorOf(HttpContext context)
{
    var address = context.Connection.RemoteIpAddress ?? IPAddress.None;
    string? Header(string name) =>
        name.Length > 0 && context.Request.Headers[name].ToString()
            is { Length: > 0 } value ? value : null;
    return new Visitor(
        // An IPv4 visitor can arrive as an IPv6 address, ::ffff:a.b.c.d.
        (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString(),
        Header(ja4Header),
        Header(h2Header));
}

// Asks the cloud for the visitor's Human Confidence. Medium when the cloud
// can't be reached or doesn't answer in time.
async Task<Human> HumanCheck(HttpContext context)
{
    var (ip, ja4, h2) = VisitorOf(context);
    var answer = "Medium"; // for an error status or an answer that isn't JSON
    try
    {
        var headers = await CloudHeaders();
        if (headers != null)
        {
            var evidence = new List<KeyValuePair<string, string>>();
            foreach (var (name, value) in context.Request.Headers)
            {
                var lower = name.ToLowerInvariant();
                if (headers.Contains(lower)
                    && dropped.Contains(lower) == false
                    // Only your TLS terminator's values count, never ones
                    // the visitor sends, and the address is added below.
                    && lower != "ja4" && lower != "h2" && lower != "client-ip")
                {
                    var text = value.ToString();
                    // The page the visitor came from, without its query.
                    evidence.Add(new(lower,
                        lower == "referer" ? text.Split('?')[0] : text));
                }
            }
            if (ja4 != null) evidence.Add(new("ja4", ja4));
            if (h2 != null) evidence.Add(new("h2", h2));
            // The License Key goes in the body, never the URL.
            evidence.Add(new("license", license));
            evidence.Add(new("values", Values));
            // The connection's address, never one the visitor sends.
            evidence.Add(new("client-ip", ip));
            var body = string.Join("&", evidence.Select(p =>
                Uri.EscapeDataString(p.Key) + "="
                + Uri.EscapeDataString(p.Value)));
            // Larger than any browser sends. Never forwarded, treated as
            // Medium.
            var json = body.Length <= MaxBodyBytes
                ? await Cloud("json", body)
                : null;
            answer = json is { ValueKind: JsonValueKind.Object } root
                && root.TryGetProperty("derived", out var derived)
                && derived.ValueKind == JsonValueKind.Object
                && derived.TryGetProperty("humanconfidence", out var level)
                && level.ValueKind == JsonValueKind.String
                ? level.GetString()!
                : "Medium";
        }
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
    {
        // The cloud couldn't be reached in time, so the value is Medium.
        Console.Error.WriteLine($"51Degrees: {e.Message}");
        answer = "Medium";
    }
    if (answer == "Low")
    {
        Console.WriteLine($"Low: {ip} {context.Request.Headers.UserAgent}");
    }
    return new Human(answer, DateTimeOffset.UtcNow.AddMinutes(KeepMinutes),
        ip, ja4, h2);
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
    var fresh = Convert.ToHexString(RandomNumberGenerator.GetBytes(32))
        .ToLowerInvariant();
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

// The session's answer, if it's still fresh and was given for this IP
// address, JA4 and HTTP/2 settings. Otherwise null, and the session counts
// as unchecked.
Human? Checked(Session session, HttpContext context)
{
    var (ip, ja4, h2) = VisitorOf(context);
    return session.Human is { } human && human.Until > DateTimeOffset.UtcNow
        && human.Ip == ip && human.Ja4 == ja4 && human.H2 == h2
        ? human
        : null;
}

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

// Printed when the server starts, with links to follow up.
const string FindOutMore = """
Find out more:
	The Pipeline API: https://github.com/51Degrees/51degrees-dotnet/tree/main/pipeline
	This gate, explained: https://51degrees.com/documentation/_services__cloud__human_confidence.html?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-humanconfidence-humanconfidenceja4gate-program.cs&utm_term=find-out-more-guide
	Human Confidence quick start: https://51degrees.com/documentation/_human_confidence__quickstart.html?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-humanconfidence-humanconfidenceja4gate-program.cs&utm_term=find-out-more-quickstart
	Contact us: https://51degrees.com/contact-us?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-humanconfidence-humanconfidenceja4gate-program.cs&utm_term=find-out-more-contact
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

    // Pages for people. Unchecked sessions are checked first.
    if (HttpMethods.IsGet(request.Method)
        && Regex.IsMatch(path, "^/products/[^/]+$"))
    {
        var human = Checked(session, context);
        if (human == null)
        {
            human = await HumanCheck(context);
            session.Human = human;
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
    // The answer, once the session has been checked.
    public Human? Human { get; set; }
}

// What the server saw of the visitor.
record Visitor(string Ip, string? Ja4, string? H2);

// An answer, kept until a time, for the IP address, JA4 and HTTP/2
// settings it was given for.
record Human(string Answer, DateTimeOffset Until, string Ip, string? Ja4,
    string? H2);
