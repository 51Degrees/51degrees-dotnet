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

using FiftyOne.Pipeline.AgentSignature.Data;
using FiftyOne.Pipeline.AgentSignature.FlowElement;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using FiftyOne.Pipeline.JavaScriptBuilder.FlowElement;
using FiftyOne.Pipeline.JsonBuilder.FlowElement;
using FiftyOne.Pipeline.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.Web.Tests
{
    /// <summary>
    /// How the lines of a request reach the agent signature element. Each
    /// request is written to a socket as text, so that it holds exactly the
    /// lines a test gives, and is answered by Kestrel.
    /// </summary>
    [TestClass]
    public class HeaderLinesTests
    {
        private const string Host = "example.com";
        private const string Verified = "Verified Verified";
        private const string Malformed = "Invalid Malformed";
        private const string Mismatch = "Invalid SignatureMismatch";
        private const string Unavailable = "Unverified ComponentUnavailable";

        /// <summary>
        /// A header sent as several lines is their values with commas
        /// between. An empty line keeps its comma, and a Dictionary with
        /// nothing between two commas, or at either end, cannot be read.
        /// </summary>
        /// <param name="header">The header with more than one line.</param>
        /// <param name="lines">
        /// Its lines, where 'good' is the signed one, and 'other' is
        /// another that can be read.
        /// </param>
        /// <param name="expected">The status and reason.</param>
        [TestMethod]
        [DataRow("Signature", "good", Verified)]
        [DataRow("Signature", "good|other", Verified)]
        [DataRow("Signature", "|good", Malformed)]
        [DataRow("Signature", "other||good", Malformed)]
        [DataRow("Signature", "good|", Malformed)]
        [DataRow("Signature", " |good", Malformed)]
        [DataRow("sIGNATURE", "|good", Malformed)]
        [DataRow("Signature-Input", "good", Verified)]
        [DataRow("Signature-Input", "good|other", Verified)]
        [DataRow("Signature-Input", "|good", Malformed)]
        [DataRow("Signature-Input", "other||good", Malformed)]
        [DataRow("Signature-Input", "good|", Malformed)]
        [DataRow("signature-input", "|good", Malformed)]
        [DataRow("Signature-Agent", "good", Verified)]
        [DataRow("Signature-Agent", "good|other", Verified)]
        [DataRow("Signature-Agent", "|good", Malformed)]
        [DataRow("Signature-Agent", "other||good", Malformed)]
        [DataRow("Signature-Agent", "good|", Malformed)]
        [DataRow("SIGNATURE-AGENT", "|good", Malformed)]
        public async Task AnEmptyLineKeepsItsComma(
            string header,
            string lines,
            string expected)
        {
            var signed = Sign(Host);
            var others = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase)
            {
                { "Signature", "other=:AAAA:" },
                { "Signature-Input", "other=(\"@method\");tag=\"other\"" },
                { "Signature-Agent", "other=\"https://other.example\"" },
            };
            var request = new List<string>();
            foreach (var one in signed)
            {
                if (one.Key.Equals(
                    header, StringComparison.OrdinalIgnoreCase))
                {
                    request.AddRange(lines.Split('|').Select(line =>
                        header + ": " + line
                            .Replace("good", one.Value)
                            .Replace("other", others[header])));
                }
                else if (lines.Contains("other") &&
                    header.Equals("Signature-Agent",
                        StringComparison.OrdinalIgnoreCase) == false &&
                    one.Key != "Signature-Agent")
                {
                    // Another signature has to be in both of the headers, or
                    // they cannot be read whatever lines they have.
                    request.Add(one.Key + ": " + one.Value + ", " +
                        others[one.Key]);
                }
                else
                {
                    request.Add(one.Key + ": " + one.Value);
                }
            }
            Assert.AreEqual(
                "200 " + expected, await Send("/", Host, request, false));
        }

        /// <summary>
        /// Both signature headers sent with nothing in them are the same as
        /// neither, and sent as two such lines each have a comma for a value.
        /// </summary>
        /// <param name="lines">How many lines each has.</param>
        /// <param name="expected">The status and reason.</param>
        [TestMethod]
        [DataRow(0, "Absent NoSignature")]
        [DataRow(1, "Absent NoSignature")]
        [DataRow(2, Malformed)]
        public async Task EmptyHeadersAreNotSent(int lines, string expected)
        {
            var request = Enumerable.Repeat("Signature:", lines)
                .Concat(Enumerable.Repeat("Signature-Input:", lines));
            Assert.AreEqual(
                "200 " + expected, await Send("/", Host, request, false));
        }

        /// <summary>
        /// A signature can cover the whole of a Signature-Agent header sent
        /// as two lines. RFC 9421 section 2.1 has a comma and a space
        /// between the two values, whatever else is read from the header.
        /// </summary>
        /// <param name="separator">What was signed between them.</param>
        /// <param name="expected">The status and reason.</param>
        [TestMethod]
        [DataRow(", ", Verified)]
        [DataRow(",", Mismatch)]
        public async Task TheWholeOfTwoLinesIsSignedWithACommaAndASpace(
            string separator,
            string expected)
        {
            const string second = "other=\"https://other.example\"";
            var signed = Sign(
                Host,
                "agent1=\"" + Fixtures.SignatureAgentOrigin + "\"" +
                    separator + second);
            var request = signed.Select(h => h.Key + ": " + h.Value).ToList();
            request.Add("Signature-Agent: " + second);
            Assert.AreEqual(
                "200 " + expected, await Send("/", Host, request, false));
        }

        /// <summary>
        /// The text of any other header is the lines that have a value, with
        /// commas between.
        /// </summary>
        [TestMethod]
        public async Task TheTextOfAnotherHeaderLeavesOutEmptyLines()
        {
            Assert.AreEqual(
                "200 text/html,text/plain",
                await Send(
                    "/accept",
                    Host,
                    new[]
                    {
                        "Accept: text/html",
                        "Accept:",
                        "Accept: text/plain",
                    },
                    false));
        }

        /// <summary>
        /// Where the request line carries a whole address, that is what
        /// '@authority' is taken from, and never Host, as RFC 9421 section
        /// 2.2.3 and RFC 9112 section 3.2.2 have it. Kestrel refuses a
        /// request where the two differ, unless it is told to put the
        /// address's own in the place of Host.
        /// </summary>
        /// <param name="host">The Host header.</param>
        /// <param name="signedFor">The authority signed.</param>
        /// <param name="replaceHost">
        /// Whether Kestrel is told to replace Host.
        /// </param>
        /// <param name="expected">The start of the answer.</param>
        [TestMethod]
        [DataRow("target.example", "target.example", false, "200 " + Verified)]
        [DataRow("target.example", "target.example", true, "200 " + Verified)]
        [DataRow("host.example", "target.example", false, "400")]
        [DataRow("host.example", "host.example", false, "400")]
        [DataRow("host.example", "target.example", true, "200 " + Verified)]
        [DataRow("host.example", "host.example", true, "200 " + Mismatch)]
        public async Task TheAuthorityIsThatOfAWholeAddress(
            string host,
            string signedFor,
            bool replaceHost,
            string expected)
        {
            Assert.AreEqual(
                expected,
                (await Send(
                    "http://target.example/",
                    host,
                    Sign(signedFor).Select(h => h.Key + ": " + h.Value),
                    replaceHost)).Trim());
        }

        /// <summary>
        /// Which scheme a signature is checked with. It is that of the
        /// connection, which Kestrel gives for each request, and a header
        /// that names another changes it only where forwarded evidence is
        /// trusted, also where ASP.NET Core is told to take the request's
        /// scheme from the header, or something has read the client
        /// certificate. A fixed scheme decides alone.
        /// </summary>
        /// <param name="target">The request target.</param>
        /// <param name="header">
        /// The header lines to add, with '|' between, or null for none.
        /// </param>
        /// <param name="way">How the application is set up.</param>
        /// <param name="scheme">The scheme signed.</param>
        /// <param name="expected">The status and reason.</param>
        [TestMethod]
        [DataRow("/", null, "", "http", Verified)]
        [DataRow("/", null, "", "https", Mismatch)]
        [DataRow("https://example.com/", null, "", "http", Verified)]
        [DataRow("/", "X-Forwarded-Proto: https", "", "http", Verified)]
        [DataRow("/", "X-Forwarded-Proto: https", "", "https", Mismatch)]
        [DataRow("/", "X-Origin-Proto: https", "", "http", Verified)]
        [DataRow("/", "X-Origin-Proto: https", "", "https", Mismatch)]
        [DataRow("/", "Forwarded: proto=https", "", "http", Verified)]
        [DataRow("/", "Forwarded: proto=https", "", "https", Mismatch)]
        [DataRow("/", null, "trusted", "http", Verified)]
        [DataRow("/", "X-Forwarded-Proto: https", "trusted", "https",
            Verified)]
        [DataRow("/", "X-Forwarded-Proto: http|X-Forwarded-Proto: https",
            "trusted", "https", Verified)]
        [DataRow("/", "X-Origin-Proto: https", "trusted", "https", Verified)]
        [DataRow("/", "Forwarded: proto=https", "trusted", "https",
            Verified)]
        [DataRow("/", "Forwarded: proto=http|Forwarded: proto=https",
            "trusted", "https", Verified)]
        [DataRow("/", "Forwarded: proto=https|Forwarded: for=192.0.2.1",
            "trusted", "http", Verified)]
        [DataRow("/", "Forwarded: proto=https|X-Forwarded-Proto: http",
            "trusted", "https", Unavailable)]
        [DataRow("/", "X-Forwarded-Proto:", "trusted", "http", Unavailable)]
        [DataRow("/", "X-Forwarded-Proto: https", "middleware", "http",
            Verified)]
        [DataRow("/", "X-Forwarded-Proto: https", "middleware", "https",
            Mismatch)]
        [DataRow("/", null, "certificate", "http", Verified)]
        [DataRow("/", null, "certificate", "https", Mismatch)]
        [DataRow("/", null, "tls", "https", Verified)]
        [DataRow("/", null, "tls", "http", Mismatch)]
        [DataRow("/", "X-Forwarded-Proto: http", "tls middleware", "https",
            Verified)]
        [DataRow("/", "X-Forwarded-Proto: http", "tls middleware", "http",
            Mismatch)]
        [DataRow("/", "X-Forwarded-Proto: http", "tls trusted", "http",
            Verified)]
        [DataRow("/", null, "fixed", "https", Verified)]
        [DataRow("/", "X-Forwarded-Proto: http", "fixed", "https", Verified)]
        [DataRow("/", null, "fixed", "http", Mismatch)]
        public async Task TheSchemeIsThatOfTheConnection(
            string target,
            string header,
            string way,
            string scheme,
            string expected)
        {
            foreach (var component in new[]
            {
                new KeyValuePair<string, string>("\"@scheme\"", scheme),
                new KeyValuePair<string, string>(
                    "\"@target-uri\"", scheme + "://" + Host + "/"),
            })
            {
                var request = Sign(Host, null, component)
                    .Select(h => h.Key + ": " + h.Value).ToList();
                if (header != null)
                {
                    request.AddRange(header.Split('|'));
                }
                Assert.AreEqual(
                    "200 " + expected,
                    await Send(target, Host, request, false, way),
                    component.Key);
            }
        }

        /// <summary>
        /// The callback URL in the script has the scheme a header gives, as
        /// it did, and the Vary header names no header the scheme comes
        /// from. The ETag depends on what the header says.
        /// </summary>
        [TestMethod]
        public async Task TheScriptCallsBackWithTheSchemeOfTheHeader()
        {
            var plain = await SendForAll(
                "/51Degrees.core.js", Host, new string[0], false, "script");
            var forwarded = await SendForAll(
                "/51Degrees.core.js", Host,
                new[] { "X-Forwarded-Proto: https" }, false, "script");

            StringAssert.Contains(
                plain, "http://example.com/51dpipeline/json");
            StringAssert.Contains(
                forwarded, "https://example.com/51dpipeline/json");
            Assert.AreEqual(Line(plain, "Vary"), Line(forwarded, "Vary"));
            StringAssert.Contains(
                Line(plain, "Vary").ToLowerInvariant(), "signature-input");
            Assert.AreEqual(
                -1,
                Line(plain, "Vary").IndexOf(
                    "-proto", StringComparison.OrdinalIgnoreCase));
            Assert.AreNotEqual(string.Empty, Line(plain, "ETag"));
            Assert.AreNotEqual(Line(plain, "ETag"), Line(forwarded, "ETag"));
        }

        /// <summary>
        /// Where the scheme can come from one of the three headers, they're
        /// in Vary, whether or not the request has them.
        /// </summary>
        [TestMethod]
        [DataRow("script trusted", true)]
        [DataRow("script trusted fixed", false)]
        [DataRow("script fixed", false)]
        public async Task VaryNamesTheHeadersOfTheSchemeWhereTheyAreRead(
            string way,
            bool named)
        {
            foreach (var headers in new[]
            {
                new string[0], new[] { "X-Forwarded-Proto: https" },
            })
            {
                var vary = Line(
                    await SendForAll(
                        "/51Degrees.core.js", Host, headers, false, way),
                    "Vary").ToLowerInvariant();
                foreach (var name in new[]
                {
                    "forwarded", "x-origin-proto", "x-forwarded-proto",
                })
                {
                    Assert.AreEqual(
                        named,
                        vary.Substring(5).Split(',')
                            .Select(v => v.Trim()).Contains(name),
                        name + " in " + vary);
                }
                StringAssert.Contains(vary, "signature-input");
            }
        }

        private static string Line(string response, string header) =>
            string.Join(",", response
                .Substring(0, response.IndexOf(
                    "\r\n\r\n", StringComparison.Ordinal))
                .Split("\r\n")
                .Where(line => line.StartsWith(
                    header + ":", StringComparison.OrdinalIgnoreCase)));

        private static IDictionary<string, string> Sign(
            string authority,
            string wholeAgentHeader = null,
            params KeyValuePair<string, string>[] extra)
        {
            var options = new SigningOptions
            {
                Host = authority,
                SignatureAgent = Fixtures.SignatureAgentOrigin,
                Created = DateTimeOffset.UtcNow.AddMinutes(-1),
                Expires = DateTimeOffset.UtcNow.AddMinutes(30),
            };
            if (wholeAgentHeader != null)
            {
                options.ExtraComponents.Add(new KeyValuePair<string, string>(
                    "\"signature-agent\"", wholeAgentHeader));
            }
            foreach (var component in extra)
            {
                options.ExtraComponents.Add(component);
            }
            var signed = RequestSigner.Sign(options);
            return new Dictionary<string, string>
            {
                { "Signature", signed.Signature },
                { "Signature-Input", signed.SignatureInput },
                { "Signature-Agent", signed.SignatureAgent },
            };
        }

        /// <summary>
        /// Send one request to an application with the element in its
        /// pipeline.
        /// </summary>
        /// <returns>The response's status code and body.</returns>
        private static async Task<string> Send(
            string target,
            string host,
            IEnumerable<string> headers,
            bool replaceHost,
            string way = "")
        {
            var response = await SendForAll(
                target, host, headers, replaceHost, way);
            var body = response.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            return response.Split(' ')[1] + " " + response.Substring(body + 4);
        }

        /// <summary>
        /// Send one request to an application with the element in its
        /// pipeline.
        /// </summary>
        /// <param name="target">The request target.</param>
        /// <param name="host">The Host header.</param>
        /// <param name="headers">The other header lines.</param>
        /// <param name="replaceHost">
        /// Whether Kestrel is told to replace Host.
        /// </param>
        /// <param name="way">
        /// "trusted" to trust forwarded evidence, "fixed" to set https as
        /// the fixed scheme, "middleware" to have ASP.NET Core take the
        /// request's scheme from X-Forwarded-Proto, "certificate" to read
        /// the client certificate first, "script" to add the elements that
        /// build the script, "tls" to connect over TLS, several of them
        /// with spaces between, or nothing.
        /// </param>
        /// <returns>The whole response.</returns>
        private static async Task<string> SendForAll(
            string target,
            string host,
            IEnumerable<string> headers,
            bool replaceHost,
            string way)
        {
            var ways = way.Split(' ');
            var tls = ways.Contains("tls");
            using (var certificate = tls ? ServerCertificate() : null)
            {
                return await SendForAll(
                    target, host, headers, replaceHost, ways, certificate);
            }
        }

        private static async Task<string> SendForAll(
            string target,
            string host,
            IEnumerable<string> headers,
            bool replaceHost,
            string[] ways,
            X509Certificate2 certificate)
        {
            var directory = new FakeHttpHandler().AddDirectory(
                Fixtures.SignatureAgentDirectoryUrl,
                RequestSigner.PublicPart(Fixtures.Ed25519Key()));
            using (var client = new HttpClient(directory, true))
            {
                var web = WebApplication.CreateBuilder();
                web.Logging.ClearProviders();
                web.WebHost.ConfigureKestrel(options =>
                {
                    options.AllowHostHeaderOverride = replaceHost;
                    options.Listen(IPAddress.Loopback, 0, listen =>
                    {
                        if (certificate != null)
                        {
                            listen.UseHttps(certificate);
                        }
                    });
                });
                web.Services.AddFiftyOne(
                    web.Configuration,
                    (configuration, builder) =>
                    {
                        var elements = new PipelineBuilder(
                            NullLoggerFactory.Instance)
                            .AddFlowElement(new AgentSignatureElementBuilder(
                                NullLoggerFactory.Instance)
                                .SetHttpClient(client)
                                .SetWaitBudget(TimeSpan.FromSeconds(30))
                                .SetTrustForwardedEvidence(ways.Contains("trusted"))
                                .SetFixedScheme(
                                    ways.Contains("fixed") ? "https" : null)
                                .Build());
                        if (ways.Contains("script"))
                        {
                            elements = elements
                                .AddFlowElement(new SequenceElementBuilder(
                                    NullLoggerFactory.Instance).Build())
                                .AddFlowElement(new JsonBuilderElementBuilder(
                                    NullLoggerFactory.Instance).Build())
                                .AddFlowElement(
                                    new JavaScriptBuilderElementBuilder(
                                        NullLoggerFactory.Instance)
                                        .SetMinify(false)
                                        .SetEndpoint("/51dpipeline/json")
                                        .Build());
                        }
                        return elements.Build();
                    });
                await using (var app = web.Build())
                {
                    if (ways.Contains("middleware"))
                    {
                        app.UseForwardedHeaders(new ForwardedHeadersOptions
                        {
                            ForwardedHeaders =
                                ForwardedHeaders.XForwardedProto,
                        });
                    }
                    if (ways.Contains("certificate"))
                    {
                        app.Use((context, next) =>
                        {
                            Assert.IsNull(
                                context.Connection.ClientCertificate);
                            return next(context);
                        });
                    }
                    app.UseFiftyOne();
                    app.Run(Answer);
                    await app.StartAsync();
                    var port = new Uri(app.Urls.Single()).Port;
                    using (var socket = new TcpClient("127.0.0.1", port))
                    {
                        Stream stream = socket.GetStream();
                        if (certificate != null)
                        {
                            var secure = new SslStream(
                                stream, false, (_, _, _, _) => true);
                            await secure.AuthenticateAsClientAsync("localhost");
                            stream = secure;
                        }
                        await stream.WriteAsync(Encoding.ASCII.GetBytes(
                            "GET " + target + " HTTP/1.1\r\n" +
                            "Host: " + host + "\r\n" +
                            string.Concat(headers.Select(h => h + "\r\n")) +
                            "Connection: close\r\n\r\n"));
                        using (var reader = new StreamReader(stream))
                        {
                            return await reader.ReadToEndAsync();
                        }
                    }
                }
            }
        }

        /// <summary>
        /// A certificate for localhost, made for one test.
        /// </summary>
        private static X509Certificate2 ServerCertificate()
        {
            using (var key = RSA.Create(2048))
            {
                var request = new CertificateRequest(
                    "CN=localhost",
                    key,
                    HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pkcs1);
                using (var made = request.CreateSelfSigned(
                    DateTimeOffset.UtcNow.AddDays(-1),
                    DateTimeOffset.UtcNow.AddDays(1)))
                {
                    // Windows can't use the key for TLS until it is loaded
                    // from a file or its bytes.
                    return X509CertificateLoader.LoadPkcs12(
                        made.Export(X509ContentType.Pfx), null);
                }
            }
        }

        private static async Task Answer(HttpContext context)
        {
            var text = context.Request.Path == "/accept"
                ? AcceptEvidence(context)
                : Outcome(context.RequestServices
                    .GetRequiredService<IFlowDataProvider>()
                    .GetFlowData().Get<IAgentSignatureData>());
            context.Response.ContentLength = Encoding.UTF8.GetByteCount(text);
            await context.Response.WriteAsync(text);
        }

        private static string Outcome(IAgentSignatureData data) =>
            data.AgentSignature.Value + " " + data.AgentSignatureReason.Value;

        /// <summary>
        /// The evidence an element that reads Accept is given.
        /// </summary>
        private static string AcceptEvidence(HttpContext context)
        {
            const string key = "header.accept";
            string text = null;
            var data = new Mock<IFlowData>();
            data.Setup(d => d.EvidenceKeyFilter).Returns(
                new EvidenceKeyFilterWhitelist(
                    new List<string> { key },
                    StringComparer.OrdinalIgnoreCase));
            data.Setup(d => d.AddEvidence(
                    It.IsAny<string>(), It.IsAny<object>()))
                .Callback<string, object>((name, value) =>
                {
                    if (name.Equals(key, StringComparison.OrdinalIgnoreCase))
                    {
                        text = (string)value;
                    }
                });
            context.RequestServices
                .GetRequiredService<IWebRequestEvidenceService>()
                .AddEvidenceFromRequest(data.Object, context.Request);
            return text;
        }
    }
}
