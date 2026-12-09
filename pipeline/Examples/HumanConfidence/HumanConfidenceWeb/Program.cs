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

// Human Confidence demo server. ASP.NET Core minimal API. Run:
//   dotnet run    then open http://localhost:5151/
//
// The server gates its page on Human Confidence, as a website gates a
// product page, an article or a form.
//
// 1. The first time a session asks for the page, the server makes a random
//    transaction value, keeps it in the session, and sends a holding page.
//    The holding page loads the 51Degrees script with the Resource Key and
//    that value, and posts the sealed value the script gives to
//    /human-check. The browser can't read the sealed value.
// 2. /human-check takes the transaction value out of the session and
//    redeems the sealed value at hc/redeem with the License Key, which only
//    this server holds. Only a JSON answer whose status is
//    success gives High, Medium or Low. Anything else counts as Medium.
// 3. The server keeps the answer in the session for 30 minutes and acts on
//    it. High gets the page, Medium goes to /challenge and Low goes to
//    /automated-access. The demo then shows the answer the server acted on.
//
// Environment variables:
//   _51DEGREES_RESOURCE_KEY    the Resource Key, required. It goes in the
//                              page. It has to carry HumanConfidence, which
//                              this server checks with accessibleproperties.
//   _51DEGREES_LICENSE_KEY     the License Key, which redeems. It stays on
//                              this server.
//   _51DEGREES_CLOUD_ENDPOINT  the API base including the /api/v4/
//                              segment, defaults to
//                              https://cloud.51degrees.com/api/v4/
//   _51DEGREES_EXAMPLE_HTTP_PORTS
//                              the ports to listen on, comma separated,
//                              defaults to 5151
//
// See ../README.md for the steps and what to expect.
using System.Net;
using System.Text;
using System.Text.Json;

var resource = Environment.GetEnvironmentVariable("_51DEGREES_RESOURCE_KEY");
if (string.IsNullOrWhiteSpace(resource))
{
    // A fresh clone has no key, so this says where to create one and
    // ends without a server.
    Console.WriteLine(
        "Set _51DEGREES_RESOURCE_KEY to the Resource Key of the page. "
        + "A resource key can be created at "
        + "https://51degrees.com/configure?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-humanconfidence-humanconfidenceweb-program.cs&utm_term=resource-key-required");
    return 0;
}
var license = Environment.GetEnvironmentVariable("_51DEGREES_LICENSE_KEY");
if (string.IsNullOrWhiteSpace(license))
{
    Console.WriteLine(
        "No _51DEGREES_LICENSE_KEY set. Nothing can be redeemed without "
        + "one, so every visitor counts as Medium.");
}
var endpoint = Environment.GetEnvironmentVariable("_51DEGREES_CLOUD_ENDPOINT");
var api = (string.IsNullOrWhiteSpace(endpoint)
    ? "https://cloud.51degrees.com/api/v4/"
    : endpoint).Trim().TrimEnd('/') + "/";
// The ports to listen on, read as the other 51Degrees web examples read
// them.
var portsSetting = Environment.GetEnvironmentVariable("_51DEGREES_EXAMPLE_HTTP_PORTS");
var ports = string.IsNullOrWhiteSpace(portsSetting)
    ? new[] { 5151 }
    : portsSetting.Split(',')
        .Select(p => int.Parse(
            p.Trim(), System.Globalization.CultureInfo.InvariantCulture))
        .ToArray();

// Check again after 30 minutes.
const int KeepMinutes = 30;
// A slow cloud can't hold up the website for longer than this.
const int CloudTimeoutSeconds = 2;
// Larger than any sealed value. A larger one is never sent to the cloud.
const int MaxSealedBytes = 16384;
// The bytes of random in each session's transaction value.
const int TransactionBytes = 32;
// What the session keeps.
const string TransactionKey = "transaction";
const string AnswerKey = "humanconfidence";
const string UntilKey = "until";
const string LetThroughKey = "letthrough";

var cloud = new HttpClient
{
    Timeout = TimeSpan.FromSeconds(CloudTimeoutSeconds),
};

// Whether the key carries HumanConfidence, from the cloud's
// accessibleproperties. A key without it gets no value, so the page says so.
// Only a Pro or Bespoke Resource Key has HumanConfidence, and a key's
// properties can't be changed after it's created, so it links to where to
// create one and to contact us. The page is told "yes", "no", or "unknown"
// when the cloud couldn't be asked.
const string Configure =
    "https://51degrees.com/configure?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-humanconfidence-humanconfidenceweb-program.cs&utm_term=create-key";
const string ContactUs =
    "https://51degrees.com/contact-us?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-humanconfidence-humanconfidenceweb-program.cs&utm_term=human-confidence-not-in-key";
var carries = await CarriesHumanConfidence();
if (carries == "unknown")
{
    Console.WriteLine($"Couldn't check the Resource Key with {api}accessibleproperties.");
}
if (carries == "no")
{
    Console.WriteLine(
        "The Resource Key doesn't carry HumanConfidence, so the page will "
        + "show no level. It needs a Pro or Bespoke Resource Key. Create one "
        + "that includes it at " + Configure + ", or contact us about which "
        + "key you need at " + ContactUs + ".");
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});
builder.WebHost.UseUrls(ports.Select(p => $"http://localhost:{p}").ToArray());
// Sessions held in this server's memory. Behind a load balancer, use a
// shared session store or sticky sessions.
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.IdleTimeout = TimeSpan.FromMinutes(KeepMinutes);
});
var app = builder.Build();
app.UseSession();

// Read per request, so an edit to the page shows on the next load.
string ReadPage() => File.ReadAllText(
    Path.Combine(AppContext.BaseDirectory, "page.html"));
byte[] ReadCss() => File.ReadAllBytes(
    Path.Combine(AppContext.BaseDirectory, "examples-main.min.css"));

// The page, as one of its views. No view may come from a cache, because the
// holding page carries this session's transaction value.
IResult Page(HttpResponse response, string view, string script)
{
    response.Headers.CacheControl = "no-store";
    return Results.Content(
        ReadPage()
            .Replace("__CARRIES__", carries)
            .Replace("__VIEW__", view)
            .Replace("\"__SCRIPT__\"", JsonSerializer.Serialize(script)),
        "text/html; charset=utf-8");
}

// The answer kept for this session, or null when there is none or it is
// more than 30 minutes old.
string? KeptAnswer(ISession session)
{
    var until = session.GetString(UntilKey);
    if (until == null || long.Parse(until) < DateTimeOffset.UtcNow.ToUnixTimeSeconds())
    {
        return null;
    }
    return session.GetString(AnswerKey);
}

// The protected page. The server decides what the session gets.
app.MapGet("/", (HttpContext context) =>
{
    var session = context.Session;
    // The cloud couldn't be reached on the last check, so this one page is
    // let through and the next request checks again.
    if (session.GetString(LetThroughKey) != null)
    {
        session.Remove(LetThroughKey);
        return Page(context.Response, "unchecked", "");
    }
    switch (KeptAnswer(session))
    {
        case "High":
            return Page(context.Response, "High", "");
        case "Low":
            return Results.Redirect("/automated-access");
        case "Medium":
            return Results.Redirect("/challenge");
    }
    // Not checked yet. A random value ties the sealed value the page gets
    // to this session.
    var transaction = session.GetString(TransactionKey);
    if (transaction == null)
    {
        transaction = Convert.ToHexString(
            System.Security.Cryptography.RandomNumberGenerator.GetBytes(
                TransactionBytes)).ToLowerInvariant();
        session.SetString(TransactionKey, transaction);
    }
    var script = api + Uri.EscapeDataString(resource) + ".js?transaction="
        + Uri.EscapeDataString(transaction);
    return Page(context.Response, "holding", script);
});

// Where the demo sends Medium. Replace it with your own challenge, such as
// a CAPTCHA or a sign-in, and keep High in the session when it's passed.
app.MapGet("/challenge", (HttpResponse response) =>
    Page(response, "Medium", ""));

// Where the demo sends Low. Replace it with a page that says how to
// license your content or data, and log the visit.
app.MapGet("/automated-access", (HttpResponse response) =>
    Page(response, "Low", ""));

app.MapGet("/examples-main.min.css", () => Results.Bytes(ReadCss(), "text/css"));

// The holding page posts the sealed value here.
app.MapPost("/human-check", async (HttpContext context) =>
{
    var form = await context.Request.ReadFormAsync();
    var sealedValue = form["humanconfidence"].ToString();
    var session = context.Session;
    // Take this session's transaction value out of the session for the
    // redeem.
    var transaction = session.GetString(TransactionKey);
    session.Remove(TransactionKey);
    var answer = await Redeem(sealedValue, transaction);
    if (answer == null)
    {
        session.SetString(LetThroughKey, "1");
    }
    else
    {
        session.SetString(AnswerKey, answer);
        session.SetString(UntilKey, DateTimeOffset.UtcNow
            .AddMinutes(KeepMinutes).ToUnixTimeSeconds().ToString());
    }
    return Results.NoContent();
});

Console.WriteLine($"Human Confidence demo on http://localhost:{ports[0]}/, using {api}");
app.Run();
return 0;

// Redeems a sealed value at hc/redeem for the session's transaction value.
// Returns High, Medium or Low, or null when the cloud couldn't be reached
// or took longer than 2 seconds.
async Task<string?> Redeem(string sealedValue, string? transaction)
{
    // An empty or oversized value is never sent, and neither is a value
    // from a session with no transaction, which can't be tied to it.
    if (string.IsNullOrEmpty(sealedValue)
        || Encoding.UTF8.GetByteCount(sealedValue) > MaxSealedBytes
        || string.IsNullOrEmpty(transaction)
        || string.IsNullOrWhiteSpace(license))
    {
        return "Medium";
    }
    using var request = new HttpRequestMessage(HttpMethod.Post, api + "hc/redeem")
    {
        // The cloud redeems the value only for the transaction it was made
        // for.
        Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["sealedResult"] = sealedValue,
            ["transaction"] = transaction,
        }),
    };
    // The License Key goes in a header, never in a URL or a page.
    request.Headers.Add("X-51D-License-Key", license);
    try
    {
        using var response = await cloud.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        // Only a value the cloud redeemed counts. Any other status counts
        // as Medium.
        if (json.RootElement.ValueKind == JsonValueKind.Object
            && json.RootElement.TryGetProperty("status", out var status)
            && status.ValueKind == JsonValueKind.String
            && status.GetString() == "success"
            && json.RootElement.TryGetProperty("humanConfidence", out var level)
            && level.ValueKind == JsonValueKind.String
            && level.GetString() is "High" or "Medium" or "Low")
        {
            return level.GetString();
        }
        return "Medium";
    }
    catch (JsonException)
    {
        // An answer that isn't JSON counts as Medium.
        return "Medium";
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
    {
        // No answer in time. Let the visitor through and check again.
        return null;
    }
}

// Whether the cloud lists HumanConfidence among the key's properties.
async Task<string> CarriesHumanConfidence()
{
    try
    {
        var body = await cloud.GetStringAsync(api
            + "accessibleproperties?resource=" + Uri.EscapeDataString(resource));
        using var json = JsonDocument.Parse(body);
        return Names(json.RootElement).Any(n => n.Equals(
            "HumanConfidence", StringComparison.OrdinalIgnoreCase))
            ? "yes" : "no";
    }
    catch (Exception e) when (e is HttpRequestException
        or TaskCanceledException or JsonException)
    {
        return "unknown";
    }
}

// Every property name in the accessibleproperties answer.
static IEnumerable<string> Names(JsonElement element)
{
    if (element.ValueKind == JsonValueKind.Object)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name == "Name"
                && property.Value.ValueKind == JsonValueKind.String)
            {
                yield return property.Value.GetString()!;
            }
            foreach (var name in Names(property.Value))
            {
                yield return name;
            }
        }
    }
    else if (element.ValueKind == JsonValueKind.Array)
    {
        foreach (var item in element.EnumerateArray())
        {
            foreach (var name in Names(item))
            {
                yield return name;
            }
        }
    }
}
