# Human Confidence example

Human Confidence says how likely it is that a person is looking at a web
page. The project in this folder is a small web server that puts a gate in
front of one page, the way a website gates a product page, an article or a
form. It follows the steps in
[Deploy Human Confidence with the cloud](https://51degrees.com/documentation/_services__cloud__human_confidence.html?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-humanconfidence-readme.md&utm_term=deploy-with-the-cloud).

| Example | Description |
| --- | --- |
| `HumanConfidenceWeb` | A demo web server, ASP.NET Core minimal API, that serves `page.html`, redeems the sealed value at `hc/redeem` with its License Key, and decides what each session gets. It needs no 51Degrees package. |
| `HumanConfidenceGate` | A gate in front of product pages and a price API, in one `Program.cs`. An unchecked session gets a holding page that loads the 51Degrees script and posts the sealed value to `/human-check`, which redeems it. High gets the page, Medium goes to `/challenge` and Low to `/automated-access`. Run it with `dotnet run` and open `http://localhost:5151/products/1`. With `_51DEGREES_GA4_MEASUREMENT_ID` and `_51DEGREES_GA4_API_SECRET` set, the holding page sends its GA4 client ID and session ID with the sealed value, and the server sends the level to GA4 as `derived_humanconfidence` on the page's `fod` event, through the Measurement Protocol. |
| `HumanConfidenceJa4Gate` | The same gate for a host whose TLS terminator or load balancer puts the visitor's JA4 and HTTP/2 settings in request headers, named by `_51DEGREES_JA4_HEADER` and `_51DEGREES_H2_HEADER`. There is no holding page. The server sends those values, the request headers the cloud lists in `evidencekeys`, and the License Key to `json`. It leaves out a few of those headers, named in `dropped`, and sends `Referer` up to its first `?`. It reads `HumanConfidence` from the answer. |

Both gates read the variables below, without the Resource Key for the JA4 gate. Each keeps the answer for 30 minutes, for the IP address it was given for, and for the JA4 gate also the JA4 and HTTP/2 settings. A cloud that can't be reached, or doesn't answer in 2 seconds, gives Medium. `../../Tests/HumanConfidence.Examples.Tests` starts each gate against a stand-in for the cloud.

## The flow

1. The first time a session asks for the page, the server makes a random
   transaction value and keeps it in the session. It sends a holding page
   with `Cache-Control: no-store`, which loads the 51Degrees script from
   `https://cloud.51degrees.com/api/v4/RESOURCE_KEY.js?transaction=VALUE`.
2. When the script completes, the holding page posts
   `derived.humanconfidence` to `/human-check` as `humanconfidence` and
   reloads. That value is sealed, so the browser can't read it. If the
   script hasn't completed after 10 seconds, the page posts an empty
   value.
3. The server takes the transaction value out of the session. It posts the sealed value as `sealedResult` and the
   transaction value as `transaction` to
   `https://cloud.51degrees.com/api/v4/hc/redeem`, with the License Key in
   the `X-51D-License-Key` header. Only a JSON answer whose `status` is
   `success` gives `humanConfidence`, which is High, Medium or Low. Any
   other answer counts as Medium.
4. The server keeps the answer in the session for 30 minutes and acts on
   it. High gets the page, Medium goes to `/challenge` and Low goes to
   `/automated-access`. Replace those two pages with your own. The demo
   shows the answer the server acted on, and code you copy keeps it on the
   server.

The server never sends an empty value, a value larger than 16384 bytes, or
a value from a session with no transaction value to the cloud, and counts
each as Medium. When the cloud can't be reached, or takes more than 2
seconds, the answer is Medium with no source too, and the visitor goes to
the challenge.

## The page code you write

The page only passes the sealed value on to its own server.

```javascript
var sent = false;
fod.complete(function (data) {
  if (sent) return;
  sent = true;
  // The page only holds a sealed value. Send it to your own server.
  fetch("human-check", {
    method: "POST",
    body: new URLSearchParams({ humanconfidence: data.derived.humanconfidence })
  });
});
```

## What you need

- **A Resource Key** for an account on the Pro or Bespoke plan, which
  includes `HumanConfidence`.
  [Create one on the configuration page](https://51degrees.com/configure?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-humanconfidence-readme.md&utm_term=create-key).
  The key is in the holding page where anyone can read it, so limit it to
  your own domains. The server checks the key's properties at start with
  `accessibleproperties`. A key that doesn't carry `HumanConfidence` gets
  no value, so the page says so and links to
  [contact us](https://51degrees.com/contact-us?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-humanconfidence-readme.md&utm_term=human-confidence-not-in-key).
- **A License Key** of the same account. It redeems the sealed value,
  goes in a request header, and stays on the server. Without one nothing
  is redeemed, and every visitor counts as Medium.

## Environment variables

| Variable | Meaning |
| --- | --- |
| `_51DEGREES_RESOURCE_KEY` | The Resource Key. Required, and it has to carry `HumanConfidence`. |
| `_51DEGREES_LICENSE_KEY` | A License Key of the same account. Server side only. Needed to redeem. |
| `_51DEGREES_CLOUD_ENDPOINT` | Optional. The API base including the `/api/v4/` segment. It defaults to `https://cloud.51degrees.com/api/v4/`. |
| `_51DEGREES_EXAMPLE_HTTP_PORTS` | The ports to listen on, comma separated. It defaults to `5151`. |
| `_51DEGREES_GA4_MEASUREMENT_ID` | Optional, `HumanConfidenceGate` only. Your GA4 measurement ID, `G-...`, to send Human Confidence to Google Analytics. |
| `_51DEGREES_GA4_API_SECRET` | Optional, `HumanConfidenceGate` only. A Measurement Protocol API secret for that stream. Server side only. |
| `_51DEGREES_GA4_ENDPOINT` | Optional, `HumanConfidenceGate` only. GA4's collect address. It defaults to `https://www.google-analytics.com/mp/collect`. |

## How to run

From `HumanConfidenceWeb`, in PowerShell:

```
$env:_51DEGREES_RESOURCE_KEY = "your Resource Key"
$env:_51DEGREES_LICENSE_KEY = "your License Key"
dotnet run
```

Or in a bash shell:

```
export _51DEGREES_RESOURCE_KEY="your Resource Key"
export _51DEGREES_LICENSE_KEY="your License Key"
dotnet run
```

Then open `http://localhost:5151/` in a browser.

## What you should see

The holding page shows for a moment and reloads. In a current browser the
server then sends the protected page, saying it redeemed High, or sends you
to the challenge page for Medium or to the automated access page for Low.
Reloading within 30 minutes gives the same result without asking the cloud
again.

## Running more than one server

The session, and the transaction value in it, are kept in the memory of
the server that served the holding page. Behind a load balancer, use a
shared session store or sticky sessions, or the sealed value can't be
redeemed and the visitor counts as Medium.

The two gates keep the last 10,000 sessions, set by `MaxSessions`.

## What a run costs

Every call to the cloud is one use against the subscription behind the
keys. A first visit makes several, being the script and each request it
makes from the browser, and the redeem call from the server. The check of
the key at start is one more, made once.

## Tests

`../../Tests/HumanConfidence.Examples.Tests` runs the example with no
Resource Key, and reads these files for the rules every Human Confidence
web example keeps. With a key in `_51DEGREES_RESOURCE_KEY_BESPOKE`, it asks
the live cloud whether the key carries `HumanConfidence`.

## Find out more

- [Getting started with Human Confidence](https://51degrees.com/documentation/_human_confidence__quickstart.html?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-humanconfidence-readme.md&utm_term=find-out-more)
- [Talk to 51Degrees about using Human Confidence](https://51degrees.com/contact-us?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-humanconfidence-readme.md&utm_term=find-out-more)
