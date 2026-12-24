# 51Did creator context example

Every 51Did the cloud issues carries a creator context, which binds the
identifier to the browser and connection it was created on. The
project in this folder shows the flow that checks that context against
the cloud, with a two-step verification where `verify-full` returns an
encrypted result and your own server redeems it. The creator context
only makes sense from a browser, because the cloud compares the
connection presenting the identifier with the one that created it, so
the example is a web demo rather than a console program.

| Example | Description |
| --- | --- |
| `CreatorContextWeb` | A demo web server that serves `page.html` and redeems the encrypted result server side, running the flow the way production does. ASP.NET Core minimal API using `DidClient` from the `FiftyOne.Did` package in this repository. |

## The flow

1. **Create** a 51Did by loading the 51Degrees client script, which runs
   the snippets the service asks for, sends what they collected, and
   hands the page the answer with the identifier in it, created for the
   browser's own connection. The service issues an identifier only once
   those values are in, so a page asking for one by itself is told the
   page has not finished and is given nothing.
2. **Verify** it with `verify-full`, which returns both the signature
   outcome and the creator context verdict only inside an encrypted
   `result` that the caller cannot read or forge. The page sends what
   the snippets collected with this call as well, because the service
   compares this browser against the creator from those values and
   gives no verdict without them.
3. **Redeem** the encrypted result with `redeem`, presenting the 51Did,
   the encrypted result and the account's licence key, and receive the
   true creator context verdict, when the verification happened
   (`verifiedAt`) and how long ago that was (`secondsSinceVerified`).

Step 2 runs in the visitor's browser (the page relays the encrypted
result to your server) and step 3 runs on your server, which is the
party holding the licence key. A verdict of mismatch is expected
mechanics rather than an error. So is `nocontext`, because
a self-hosted service can be configured not to emit the creator
context, and an identifier it issued then redeems as `nocontext`,
which the page shows the way it shows any verdict. A 404 from
`verify-full` or `redeem` means the host answering does not support
the creator context at all, and the page reports that
the feature is not supported by this host. The server makes a
single-use value for each page load and keeps it in the visitor's
session. The page sends it as `transaction` in the 51Degrees script
request, and with `verify-full` as `transaction` and again as
`challenge`, the name earlier cloud releases read, binding the
encrypted result to one transaction. The server sends its own copy
with the redeem.

## What to copy into your own server

The one server-side piece is the redeem call, which is where the
licence key is added, so the browser never sees it. The demo server
uses `DidClient` from the `FiftyOne.Did` package for it, one client for
the process, and the `/redeem` route in
`CreatorContextWeb/RedeemRoute.cs` does exactly this. Its essential
lines are:

```csharp
using var client = new DidClient(resource, licence);

// Per request. The page sends the 51Did in the URL-safe alphabet, which
// FromBase64 accepts.
var fodId = FodId.FromBase64(did);
var serverSignature = await client.VerifySignatureAsync(fodId)
    ? "verified" : "invalid";
var redeemed = await client.RedeemSealedResultAsync(fodId, result, transaction);
```

`did` and `result` arrive from the page as the query parameters
`51did` and `result` (the identifier parameter
is named `51did` because the value is a 51Did and OWID is only the
envelope format, and a C# parameter cannot start with a digit, so the
route binds it with `[FromQuery(Name = "51did")] string did`).
`transaction` is the value the server issued for the session, taken out
of the session so it is used once. `resource` and `licence` are the
account's resource key and License Key. The client reads the cloud base from `_51DEGREES_CLOUD_ENDPOINT` itself.
`VerifySignatureAsync` checks the signature offline against the
published signing keys, which the client fetches and caches, and
`RedeemSealedResultAsync` returns a typed `RedeemResult` with `Outcome`,
`Signature`, `Context`, `Factors` when the cloud sends them,
`HumanConfidence` or `HumanConfidenceNullReason` when the cloud sends
them, `VerifiedAt` and `SecondsSinceVerified`. It sends the sealed
result and the transaction as `sealedResult` and `transaction`, and
again as `result` and `challenge`, so it works against every cloud
release. The route answers the page with the cloud's
status and a JSON body in the cloud's own shape built from that result,
plus one extra field, `serverSignature`, carrying the offline outcome,
which the page ignores. `HumanConfidence` and `HumanConfidenceNullReason`
stay on the server and are never sent to the page. The page reads the
sealed result from `sealedResult`, and from `result` where an older cloud
release sends only that. A host without the feature makes `RedeemSealedResultAsync`
throw `NotSupportedException`, which the route turns into a 404 with a
text body, and an unreachable cloud makes it throw
`HttpRequestException`, which becomes a 502 with an `error` field, so
the page reports both readably.

## Human Confidence

The client script's answer also carries a sealed Human Confidence
value, which the page cannot read. The page hands it to its own server
with the 51Did as the `humanConfidence` query parameter. Before the
server answers the page, it redeems the value at `hc/redeem` with the
License Key and the session's transaction, and acts on the Value.

```csharp
using var humanConfidence = new HumanConfidenceClient(licence);
var value = await RedeemRoute.HumanConfidenceAsync(
    humanConfidence, sealedHumanConfidence, transaction);
```

`HumanConfidenceAsync` gives High, Medium or Low. Any outcome other
than success counts as Medium, as do a missing sealed value and a
server without a License Key. The demo writes the Value to the console,
where a real server would use it to decide what the session gets. The
Value stays on the server.

## Environment variables

| Variable | Meaning |
| --- | --- |
| `_51DEGREES_RESOURCE_KEY` | The resource key, public by nature. Required. |
| `_51DEGREES_LICENSE_KEY` | A licence key of the same account. Server side only. Optional, because only an account that holds licence keys needs one to redeem, and an account holding none redeems without it. |
| `_51DEGREES_CLOUD_ENDPOINT` | Optional. The API base including the `/api/v4/` segment, defaulting to `https://cloud.51degrees.com/api/v4/`. This is the same variable the cloud request engine honours, so a developer who has set it once points every 51Degrees example at the same place. A host other than `cloud.51degrees.com` would be used to (a) use an on premise web server, or (b) use a privately hosted version of the 51Degrees cloud for performance reasons. This is the private hosting option of the cloud service. Both run the same service, so the demo works unchanged against either. |
| `_51DEGREES_EXAMPLE_HTTP_PORTS` | The ports to listen on, comma separated, defaults to `5151`. |

## How to run

From `CreatorContextWeb`:

```
dotnet run
```

then open `http://localhost:5151/`. To demonstrate across two devices,
serve on an address both can reach and open the copied link on the
second device.

## What a run costs

Every call the demo makes to `cloud.51degrees.com` is one use against
the subscription behind the resource key. Checking a 51Did from the
browser makes two, verify-full from the page and redeem from the
server, so a browser-based context check is two uses every time.
Checking only the signature with `verify` is one use. The server's
offline signature check costs nothing per identifier, because the
signing keys it uses are fetched once, one use, and then cached. The
list is fetched again, one use each time, when it is a day old, when an
identifier comes from a key period the list does not cover yet, and
when a signature fails against every key held, the last two at most
once a minute.

## The web demo, and the copy-and-paste proof

The demo page runs the flow the way production does. The browser
creates the 51Did and calls `verify-full`, the first verification
step, so the cloud observes the browser's live connection, then the
page hands the encrypted result to its own server, which redeems it
with the License Key as the second step. A fresh transaction value is
issued per page load, kept in the visitor's session on the server, and
bound through both steps by the cloud. The server redeems with the
value it kept.

The creation call requests every 51Did identifier in one request, and
the page shows all six in a table so anyone opening the demo sees the
full range: the probabilistic pair (`IdProbGlobal` and `IdProbLic`)
derived from the connection, the deterministic hashed-email pair
(`IdHemGlobal` and `IdHemLic`) derived from email evidence supplied as
`id.email` (the demo sends `demo@51did.example`, so the pair is the
same on every device that email appears on), and the random pair
(`IdRandGlobal` and `IdRandLic`). Global identifiers are shared across
customers, licensed ones are scoped to the licence key. The
verification and creator context flow then carries the licensed
probabilistic identifier through both steps, or the global one where
the account holds no licence keys.

Once the 51Did has fully validated, the page shows a **copy-and-paste
section** with a link carrying the same 51Did, and an explanation of
what will happen next. Open that link in a **different browser** and
the same page loads with the same identifier: the signature still
verifies and the identifier unpacks, because it is genuine, but the
creator context does **not** validate, because the context binds the
identifier to the browser and connection it was created on. That
visible failure is the demonstration that matters, a copied or stolen
identifier caught at presentation with nothing stored server side.
Opening the link in the same browser is not the demonstration, since
the same browser presents the same context and may still verify.

## The stylesheet

The vendored `examples-main.min.css` beside the demo is the design
system build and is refreshed by common-ci's `update-example-assets`
step.

## Running against a server without TLS capture

A service that does not terminate TLS itself still runs the whole flow.
The transport factor then uses a default that can never be produced by
a real TLS handshake, so creation and verification on the same server
work end to end, and the server logs one warning saying it is not
capturing TLS probabilistic values. In that setup a different browser
is still caught by the device factor rather than by transport. Against
the real cloud the transport factor participates fully.
