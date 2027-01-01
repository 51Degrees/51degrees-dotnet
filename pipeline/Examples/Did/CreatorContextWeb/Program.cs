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

// 51Did creator context demo server. ASP.NET Core minimal API using the
// FiftyOne.Did package's DidClient for the server side. Run:
//   dotnet run    then open http://localhost:5151/
//
// Every 51Did the cloud issues carries a creator context, which binds the
// identifier to the browser and connection it was created on. This demo
// runs the full flow the way production does, in three steps.
//
// 1. Create. The browser loads the 51Degrees client script, which runs
//    the snippets the service asks for, sends what they collected, and
//    hands the page the answer with the 51Did in it, created for the
//    browser's own connection. The service issues an identifier only
//    once those values are in, so a page asking for one by itself is
//    told the page has not finished and is given nothing.
// 2. Verify. The browser calls verify-full, which returns both the
//    signature outcome and the creator context verdict only inside an
//    encrypted result that the browser cannot read or forge. The cloud
//    observes the browser's live connection in this step, and the page
//    sends what the snippets collected with the call so that this
//    browser can be compared with the creator.
// 3. Redeem. The page hands the encrypted result to this server, which
//    parses the 51Did, checks its signature offline against the published
//    keys, then calls redeem with the 51Did, the encrypted result and the
//    account's licence key, and receives the true creator context verdict,
//    when the verification happened (verifiedAt) and how long ago that
//    was (secondsSinceVerified). This server is the only party holding
//    the licence key, which the browser never sees. See RedeemRoute.cs.
//
// This server makes a fresh transaction value for each page load and
// keeps it in the visitor's session. The page sends it in the 51Degrees
// script request and with verify-full, and the cloud binds the encrypted
// result to it. At redeem this server takes the value out of the session,
// so it is used once, and sends its own copy.
//
// The client script's answer also carries a sealed Human Confidence
// value, which the page cannot read. The page hands it to this server
// with the 51Did. Before answering the page, this server redeems it at
// hc/redeem with the License Key and the same transaction, treats any
// outcome other than success as Medium, and acts on the Value. The Value
// stays on the server.
//
// What a run costs. Every call to cloud.51degrees.com is one use against
// the subscription behind the resource key. A browser-based context check
// makes two calls, verify-full from the page and redeem from this server,
// so two uses every time, plus one use for the creation call. The
// signing keys the offline check uses are fetched once, one use, and
// then cached. The list is fetched again, one use each time, when it is
// a day old, when an identifier comes from a key period the list does
// not cover yet, and when a signature fails against every key held, the
// last two at most once a minute.
//
// Environment variables:
//   _51DEGREES_RESOURCE_KEY  the resource key, required
//   _51DEGREES_LICENSE_KEY   a licence key of the same account, optional
//   _51DEGREES_CLOUD_ENDPOINT        the API base including the /api/v4/ segment,
//                            defaults to https://cloud.51degrees.com/api/v4/
//                            and is the same variable the cloud request
//                            engine and DidClient honour
//   _51DEGREES_EXAMPLE_HTTP_PORTS
//                            the ports to listen on, comma separated,
//                            defaults to 5151
//
// See ../README.md for the flow and the copy-and-paste proof.
using System.Collections.Concurrent;
using System.Security.Cryptography;
using Examples.Did.CreatorContextWeb;
using FiftyOne.Did.Client;
using Microsoft.AspNetCore.Mvc;

// The cookie naming the visitor's session on this server.
const string SessionCookie = "creator-context-session";
// Random bytes in a session id and in a transaction value.
const int SessionIdBytes = 16;
const int TransactionBytes = 16;
const int MaxSessions = 10000; // the oldest goes first

var resource = Environment.GetEnvironmentVariable("_51DEGREES_RESOURCE_KEY");
if (string.IsNullOrEmpty(resource))
{
    // A fresh clone has no key, so this says where to create one and
    // ends without a server.
    Console.WriteLine(
        "Set _51DEGREES_RESOURCE_KEY to the resource key of the page. "
        + "A resource key can be created at "
        + "https://51degrees.com/configure?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-did-creatorcontextweb-program.cs&utm_term=resource-key-required");
    return 0;
}
var licence = Environment.GetEnvironmentVariable("_51DEGREES_LICENSE_KEY");
// The ports to listen on, read as the other 51Degrees web examples read
// them.
var portsSetting = Environment.GetEnvironmentVariable("_51DEGREES_EXAMPLE_HTTP_PORTS");
var ports = string.IsNullOrWhiteSpace(portsSetting)
    ? new[] { 5151 }
    : portsSetting.Split(',')
        .Select(p => int.Parse(
            p.Trim(), System.Globalization.CultureInfo.InvariantCulture))
        .ToArray();
if (string.IsNullOrEmpty(licence))
{
    // Only an account that holds licence keys needs one to redeem,
    // because the licence key is what keeps redemption to the acting
    // party's own servers. An account holding none has nothing to check
    // against, so the demo runs without it. Saying so here means an
    // account that DOES hold licence keys, run without one, is diagnosed
    // at start-up rather than by an unreadable verdict three steps later
    // that looks like a cryptographic failure.
    Console.WriteLine(
        "No _51DEGREES_LICENSE_KEY set. Redemption will work where the "
        + "account holds no licence keys, and will report the context "
        + "unreadable where it holds some.");
}

// One client for the process. It reads _51DEGREES_CLOUD_ENDPOINT itself and
// normalises the base to end in one slash, and the page is given the same
// base so every URL, here and in the browser, is base plus its path. A
// host other than cloud.51degrees.com would be used to (a) use an on
// premise web server, or (b) use a privately hosted version of the
// 51Degrees cloud for performance reasons. This is the private hosting
// option of the cloud service. Both run the same service, so this demo
// works unchanged against either.
using var client = new DidClient(resource, licence);
var api = client.Endpoint;
// Redeems the sealed Human Confidence value at hc/redeem. It needs the
// License Key, so without one every session counts as Medium.
using var humanConfidenceClient = string.IsNullOrEmpty(licence)
    ? null
    : new HumanConfidenceClient(licence, api);

// Both are read PER REQUEST, not once at start-up. A demo left running
// while its page is edited would otherwise keep serving the version it
// started with, which looks exactly like an edit that did not work. The
// cost is one small file read per request, which is nothing at demo
// scale. The stylesheet is the design system build, vendored beside this
// server exactly as the other 51Degrees web examples vendor it.
string ReadPage() => File.ReadAllText(
    Path.Combine(AppContext.BaseDirectory, "page.html"));
byte[] ReadCss() => File.ReadAllBytes(
    Path.Combine(AppContext.BaseDirectory, "examples-main.min.css"));

var builder = WebApplication.CreateBuilder(args);
// The wildcard binding lets a second device open the copied link, which
// is the demonstration that matters.
builder.WebHost.UseUrls(ports.Select(p => $"http://*:{p}").ToArray());
var app = builder.Build();

// The transaction value each session was last given. It lives in this
// process only, which is enough for a demo on one server.
var transactions = new ConcurrentDictionary<string, string>();
var loads = new ConcurrentQueue<KeyValuePair<string, string>>(); // the oldest first

// The session id from the visitor's cookie, or a new one set on the
// response. HttpOnly keeps it from the page's script.
string Session(HttpContext context)
{
    if (context.Request.Cookies.TryGetValue(SessionCookie, out var id)
        && id.Length == SessionIdBytes * 2)
    {
        return id;
    }
    id = Convert.ToHexString(RandomNumberGenerator.GetBytes(SessionIdBytes));
    context.Response.Cookies.Append(SessionCookie, id, new CookieOptions
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Lax,
    });
    return id;
}

app.MapGet("/", (HttpContext context) =>
{
    // A fresh transaction for this load, kept in the session. no-store
    // stops a cache giving one visitor's value to another.
    var transaction = Convert.ToHexString(
        RandomNumberGenerator.GetBytes(TransactionBytes));
    var session = Session(context);
    transactions[session] = transaction;
    loads.Enqueue(new(session, transaction));
    if (loads.Count > MaxSessions && loads.TryDequeue(out var oldest))
    {
        // Only if the session has not loaded the page since.
        transactions.TryRemove(oldest);
    }
    context.Response.Headers.CacheControl = "no-store";
    return Results.Content(
        ReadPage().Replace("__RESOURCE__", resource)
            .Replace("__CHALLENGE__", transaction)
            .Replace("__API__", api),
        "text/html; charset=utf-8");
});

app.MapGet("/examples-main.min.css", () =>
    Results.Bytes(ReadCss(), "text/css"));

// The identifier parameter is named 51did, because the value is a 51Did
// and OWID is only the envelope format. A C# parameter cannot start with
// a digit, so the query name is bound explicitly. The work is in
// RedeemRoute.HandleAsync, which is the part to copy into your own
// server.
app.MapGet("/redeem", async (
    HttpContext context,
    [FromQuery(Name = "51did")] string did,
    string result,
    string? humanConfidence = null) =>
{
    // The transaction comes out of this server's session, so it is used
    // once.
    var session = Session(context);
    if (!transactions.TryRemove(session, out var transaction))
    {
        // Nothing can redeem without it, so the session counts as Medium.
        Console.WriteLine(
            $"Human Confidence for this session: {HumanConfidenceRedeemResult.NotRedeemedValue}");
        return Results.Content(
            "{\"errors\":[\"This session has no transaction. Reload the page.\"]}",
            "application/json", statusCode: StatusCodes.Status400BadRequest);
    }
    // Human Confidence first. The server redeems the sealed value the
    // client script gave the page and acts on the Value before the page
    // gets any answer. This demo writes it to the console, where a real
    // server would use it to decide what the session gets. It is never
    // sent to the page.
    var value = await RedeemRoute.HumanConfidenceAsync(
        humanConfidenceClient, humanConfidence, transaction);
    Console.WriteLine($"Human Confidence for this session: {value}");
    var answer = await RedeemRoute.HandleAsync(client, did, result, transaction);
    return Results.Content(
        answer.Body, answer.ContentType, statusCode: answer.StatusCode);
});

Console.WriteLine($"51Did demo on http://localhost:{ports[0]}/");
app.Run();
return 0;
