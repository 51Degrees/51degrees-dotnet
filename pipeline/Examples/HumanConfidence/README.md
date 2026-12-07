# Human Confidence example

Human Confidence says how likely it is that a person is looking at a web
page. The project in this folder is a small web server and one page that
show it working, the way a publisher's website would use it. It's a web
demo rather than a console program, because the browser tests only run in a
browser.

| Example | Description |
| --- | --- |
| `HumanConfidenceWeb` | A demo web server that serves `page.html` and runs the 51Degrees Pipeline, whose Cloud Request Engine asks the cloud and redeems the sealed level. The server only reads the two Properties. ASP.NET Core minimal API, with the `FiftyOne.Pipeline.Web` and `FiftyOne.Pipeline.CloudRequestEngine` packages. |

## The flow

The page shows three rows, one for each step. At every step the cloud
gives the level, the server's 51Degrees Pipeline asks for it, and the
server reads two Properties, `HumanConfidence` and
`HumanConfidenceSource`. The server never redeems a sealed value itself,
because the Pipeline's Cloud Request Engine does.

1. **Passive.** The page asks the server, whose Pipeline asks the cloud
   with the visitor's request. `HumanConfidenceSource` is `Passive` and
   `HumanConfidence` is a plain level, `High`, `Medium`, or `Low`, for the
   request alone. The server asks the cloud for it itself, rather than
   reading a level the page sends.
2. **Active.** As the server serves the page, it asks its Pipeline for a
   new page, with `IssueHumanConfidencePage` on the Cloud Request Engine,
   and the Cloud Request Engine keeps a new transaction for that page. The page it
   gives has an `Id` and a `ScriptUrl(endpoint, resourceKey)`, the address
   of the cloud's own 51Degrees client script with the page's transaction
   added as `?transaction=`. The server writes that address and the page
   id into the page, and offers no way to read the transaction itself.
   The page loads the client script from the cloud, so the page sends the
   transaction to the cloud itself. The script runs the browser tests,
   which take a few seconds, and sends the answers to the cloud. When the
   script completes, `HumanConfidence` holds a sealed value bound to the
   page's transaction, whether the tests ran or not, because a result
   that comes through the browser is always sealed. The browser can't
   read it or change it.
3. **Redeemed.** The page always sends the sealed value back to the
   server as `humanconfidence`, with its page id as
   `humanconfidencepage`, and never looks at `HumanConfidenceSource` to
   decide. The Pipeline's Cloud Request Engine redeems it with the
   transaction it kept for that page, which it then forgets, and the account's
   License Key, through the same call to the cloud that asks for
   everything else, and the server reads `HumanConfidence` as the level
   and `HumanConfidenceSource` as `Passive` or `Active`, as the sealed
   value carries it. A sealed value redeems once, within ten seconds of
   the tests, and only for the page it was made for. Whenever it isn't
   redeemed, as for a page id the Cloud Request Engine doesn't know or one already
   used, `HumanConfidence` is `Medium` and `HumanConfidenceSource` has no
   value, with a message that says why. The page then offers to send the
   same value again, which gives `Medium` and the reason.

This is the same two-step pattern as the 51Did creator context check in
`../Did`: the browser carries a result it can't read, and the Cloud
Request Engine in your server's Pipeline redeems it. A server without a
Pipeline can redeem the sealed
value with `HumanConfidenceClient` in the `FiftyOne.Did` package, which
gives the Redemption outcome as well.

## The page code you write

The page code carries the sealed value and the page id. Nothing does this
for you. The server writes the client script's address and the page id
into the page, and the page sends both back once the client script
completes, every time, whatever the source:

```javascript
// SCRIPT_URL and PAGE are written into the page by the server, from the
// page that IssueHumanConfidencePage() gave it.
var script = document.createElement("script");
script.src = SCRIPT_URL;
script.onload = function () {
  fod.complete(function (data) {
    var sealed = data && data.derived && data.derived.humanconfidence;
    if (!sealed) {
      return;
    }
    var body = new URLSearchParams();
    body.set("humanconfidence", sealed);
    body.set("humanconfidencepage", PAGE);
    fetch("humanconfidence", { method: "POST", body: body });
  });
};
document.head.appendChild(script);
```

The server's Pipeline adds `humanconfidence` and `humanconfidencepage`
to the Evidence as `query.humanconfidence` and
`query.humanconfidencepage`. Its Cloud Request Engine redeems the sealed
value, and the Pipeline gives the two Properties.

## What you need

- **A Resource Key** for an account on the Pro or Bespoke plan (CloudV5Pro
  or CloudV5Bespoke), with the properties `HumanConfidence` and
  `HumanConfidenceSource`. The browser tests script comes with
  `HumanConfidence` by itself, so you don't select it. The Pipeline reads
  the key's properties from the cloud's `accessibleproperties` when it
  starts, and the server checks that list. A key
  that doesn't carry `HumanConfidence` gets no level, so the page says so
  and links to [contact us](https://51degrees.com/contact-us?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=examples-humanconfidence-readme.md&utm_term=human-confidence-not-in-key)
  rather than asking the cloud for what the key doesn't carry.
- **Leave the Resource Key's domain list empty,** or include `localhost`
  and the server's own address. The server calls the cloud with the same
  key, and a call from a server has no `Origin` header, so a key limited to
  domains is refused. The Resource Key is also in the client script's
  address in the page, as it is on any page that loads the cloud's client
  script.
- **A License Key** of the same account. The Cloud Request Engine uses
  it to redeem.
  It never goes in the page. Without one nothing is redeemed, and the
  third row shows the reason and `Medium`.

## Environment variables

| Variable | Meaning |
| --- | --- |
| `_51DEGREES_RESOURCE_KEY` | The Resource Key. Required, and it has to carry `HumanConfidence`. |
| `_51DEGREES_LICENSE_KEY` | A License Key of the same account. Server side only. Needed to redeem. |
| `_51DEGREES_CLOUD_ENDPOINT` | Optional. The API base including the `/api/v4/` segment. It defaults to `https://cloud.51degrees.com/api/v4/`. |
| `_51DEGREES_EXAMPLE_HTTP_PORTS` | The ports to listen on, comma separated. It defaults to `5151`. |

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

Then open `http://localhost:5151/` in a browser. To use another copy of the
cloud service, also set `_51DEGREES_CLOUD_ENDPOINT` to its API base before
`dotnet run`.

## What you should see

In a current browser:

1. The first row shows `Passive` and a level, `Medium` at most.
2. After a few seconds, the second row shows a sealed value.
3. The third row shows the source the sealed value carries, `Active`
   where the browser ran the tests and `Passive` where it couldn't, and
   the level the Cloud Request Engine redeemed.
4. **Send the same sealed value again** shows `Medium` and the reason,
   because a sealed value redeems once.

If the third row shows `Passive`, the browser tests didn't run. The cloud
you're using may not have the tests yet, or the page's policy may block
them. If it shows a reason and `Medium`, the sealed value wasn't
redeemed, and the reason says why.

If the page says the Resource Key doesn't carry Human Confidence, the
cloud lists no such property for the key. Only a Pro or Bespoke Resource
Key includes Human Confidence, and a key's properties cannot be changed
after it is created, so the page links to the configuration page to create
one that includes it, and to contact us about which key you need.

## Waiting for the browser tests

Naming HumanConfidence holds back the client script's complete handlers,
which this page uses, until the response to the request that carries the
browser test answers. That's the time the tests take and one more
request. A page can read the first response's Properties sooner through
the client script's change handlers.

## What a page's policy must allow

The browser tests run in the visitor's browser. A page that sets a
Content Security Policy has to allow these, or it runs no tests and its
sealed value carries `Passive`. The cloud's host is the one in `_51DEGREES_CLOUD_ENDPOINT`. The
page loads its client script from the cloud, and also sends the sealed
value to this server.

| Directive | Must allow |
| --- | --- |
| `script-src` | The cloud's host, and `'unsafe-eval'` |
| `connect-src` | The cloud's host, and this server |
| `worker-src` | `blob:` |

## Running more than one server

The Cloud Request Engine keeps the transaction it gives each page in the memory of
the server that gave it, for ten minutes, and keeps at most 10,000 pages,
the oldest giving way. `SetHumanConfidencePageLifetimeSeconds` and
`SetHumanConfidencePageCapacity` on the Cloud Request Engine's builder
change both. The request that sends the sealed value back has to reach
the server that served the page, so behind a load balancer use
sticky sessions. A sealed value sent to another server isn't redeemed,
and gives `Medium` and no source.

Every view of the page takes one of those places, so set the capacity for
the number of pages your site serves within the lifetime.

## What a run costs

Every call to the cloud is one use against the subscription behind the
keys. A page load makes several: the passive call from the server's
Pipeline, the client script and each request it makes from the browser,
and the call that redeems, from the Cloud Request Engine in the server's
Pipeline. The Pipeline's check of the key at start-up is one
more, made once.

## Tests

`../../Tests/HumanConfidence.Examples.Tests` runs the example with no
Resource Key, reads these files for the rules every Human Confidence web
example keeps, reads the two Properties through the example's Pipeline
against a stand-in for the cloud, and, with a key in
`_51DEGREES_RESOURCE_KEY_BESPOKE`, asks the live cloud whether the key
carries `HumanConfidence`.

The tests of the passive level, and of a key outside the Bespoke product
getting a null source with a reason, need a cloud that serves
`HumanConfidenceSource`, which the production cloud does not yet. They call
the staging cloud in `CLOUD_STAGING_ENDPOINT` with the key in
`RESOURCE_KEY_BESPOKE_STAGING` and `_51DEGREES_RESOURCE_KEY_BASIC`. Only CI
holds the first two names, and
`.github/workflows/cloud-human-confidence.yml` runs these tests. Without a
name it needs, a live test skips and names it.
