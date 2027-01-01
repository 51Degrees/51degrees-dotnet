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
using FiftyOne.Pipeline.AgentSignature.Keys;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// An answer that comes as the time limit does, or after it, is the time
    /// running out, however good it is.
    /// </summary>
    [TestClass]
    public class DeadlineTests
    {
        private const string Document = RuleRequest.AgentOrigin + "/doc";
        private const string Registry = "https://registry.example/list";
        private const string Card = "https://card.example/card";

        /// <summary>
        /// The client answers only once the token it was given has fired.
        /// The request does not use the answer, and there is one line that
        /// says the fetch failed.
        /// </summary>
        /// <param name="late">The address answered late.</param>
        /// <param name="type">The type of the Signature-Agent member.</param>
        /// <param name="inRead">
        /// True where the end of the body is late, and false where the
        /// response is.
        /// </param>
        [TestMethod]
        [DataRow(RuleRequest.DirectoryUrl, "directory", false)]
        [DataRow(RuleRequest.DirectoryUrl, "directory", true)]
        [DataRow(Document, "jwks_uri", false)]
        [DataRow(Document, "jwks_uri", true)]
        [DataRow(Document, "cimd", false)]
        [DataRow(Document, "cimd", true)]
        [DataRow(Registry, "directory", false)]
        [DataRow(Registry, "directory", true)]
        [DataRow(Card, "directory", false)]
        [DataRow(Card, "directory", true)]
        public void AnAnswerAfterTheTokenFiresIsNotUsed(
            string late,
            string type,
            bool inRead)
        {
            var ofRegistry = late == Registry || late == Card;
            var keys = "{\"keys\":[" +
                RequestSigner.PublicPart(Fixtures.Ed25519Key()) + "]}";
            const string directoryType =
                "application/http-message-signatures-directory+json";
            var handler = new LateHandler(late, inRead);
            handler.Served[RuleRequest.DirectoryUrl] =
                new[] { directoryType, keys };
            handler.Served[Document] = new[]
            {
                type == "cimd" ? "application/json" : directoryType,
                type == "cimd" ? CardJson(Document) : keys,
            };
            handler.Served[Registry] = new[] { "text/plain", Card };
            handler.Served[Card] =
                new[] { "application/json", CardJson(Card) };
            var parameters = type == "directory" ? "" : ";type=" + type;
            var lines = new Lines();
            bool Failed(string line) =>
                line.Contains("'" + late + "' could not be read because ");

            using (var client = new HttpClient(handler, false))
            using (var element = new AgentSignatureElementBuilder(lines)
                .SetHttpClient(client)
                .SetClock(() => RuleRequest.Now)
                .SetRegistry(ofRegistry ? Registry : null)
                // Where the registry or its card is late, the directory is
                // read under a limit of the same length.
                .SetFetchTimeout(TimeSpan.FromSeconds(ofRegistry ? 5 : 1))
                .SetWaitBudget(TimeSpan.FromSeconds(30))
                .Build())
            using (var pipeline = new PipelineBuilder(
                NullLoggerFactory.Instance)
                .AddFlowElement(element)
                .Build())
            using (var data = pipeline.CreateFlowData())
            {
                foreach (var entry in RuleRequest.Evidence(new SigningOptions
                {
                    SignatureAgent = parameters.Length == 0
                        ? RuleRequest.AgentOrigin
                        : Document,
                    SignatureAgentHeaderParameters = parameters,
                    SignatureAgentSignedParameters = parameters,
                    Created = RuleRequest.Now,
                    Expires = RuleRequest.Now.AddMinutes(5),
                }))
                {
                    data.AddEvidence(entry.Key, entry.Value);
                }
                data.Process();
                var result = data.Get<IAgentSignatureData>();
                RuleRequest.AssertOutcome(
                    ofRegistry
                        ? Constants.STATUS_VERIFIED
                        : Constants.STATUS_UNVERIFIED,
                    ofRegistry
                        ? Constants.REASON_VERIFIED
                        : Constants.REASON_DIRECTORY_UNAVAILABLE,
                    result);
                Assert.IsFalse(result.AgentSignatureName.HasValue);
                // The element is open until the late answer has been left and
                // every line of the fetches is written, as a line made after
                // that is no warning.
                Assert.IsTrue(
                    handler.LateDisposed.Wait(TimeSpan.FromSeconds(30)),
                    "The late answer was not disposed.");
                var work = element.Lines.LastWork;
                if (ofRegistry)
                {
                    var reads = element.Registries.Reads;
                    Assert.IsTrue(reads.Wait(TimeSpan.FromSeconds(30)));
                    work = Task.WhenAll(reads.Result);
                }
                Assert.IsTrue(work.Wait(TimeSpan.FromSeconds(30)));
            }

            Assert.AreEqual(
                1, lines.Warnings.Count(Failed), "The failed line.");
        }

        /// <summary>
        /// The time can also run out after the last byte has come, whilst
        /// the document is checked. The line about a time in milliseconds is
        /// written in that part, so it is where the token is fired here.
        /// </summary>
        [TestMethod]
        public void ALimitReachedWhilstCheckingCounts()
        {
            var key = RequestSigner.PublicPart(Fixtures.Ed25519Key());
            var handler = new LateHandler(null, false);
            handler.Served[RuleRequest.DirectoryUrl] = new[]
            {
                "application/http-message-signatures-directory+json",
                "{\"keys\":[" + key.Substring(0, key.LastIndexOf('}')) +
                    ",\"nbf\":1700000000000}]}",
            };
            using (var source = new CancellationTokenSource())
            using (var client = new HttpClient(handler, false))
            {
                var lines = new Lines { OnDebug = source.Cancel };
                var entry = new DirectoryFetcher(
                    client, lines, 100000)
                    .FetchAsync(
                        RuleRequest.DirectoryUrl,
                        Constants.AGENT_TYPE_DIRECTORY,
                        source.Token).Result;
                Assert.IsTrue(source.IsCancellationRequested);
                Assert.IsFalse(entry.Success);
                Assert.AreEqual(1, lines.Warnings.Length);
            }
        }

        private static string CardJson(string url) =>
            "{\"client_id\":\"" + url + "\"," +
            "\"client_name\":\"Example Bot\"," +
            "\"jwks_uri\":\"" + RuleRequest.DirectoryUrl + "\"}";

        /// <summary>
        /// Serves a table of addresses, and one of them only once the token
        /// has fired.
        /// </summary>
        private sealed class LateHandler : HttpMessageHandler
        {
            private readonly string _late;
            private readonly bool _inRead;

            public LateHandler(string late, bool inRead)
            {
                _late = late;
                _inRead = inRead;
            }

            /// <summary>The media type and the body, by address.</summary>
            public IDictionary<string, string[]> Served { get; } =
                new Dictionary<string, string[]>(StringComparer.Ordinal);

            /// <summary>Set once the late answer is disposed.</summary>
            public ManualResetEventSlim LateDisposed { get; } =
                new ManualResetEventSlim();

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                var url = request.RequestUri.AbsoluteUri;
                var isLate = url == _late;
                if (isLate && _inRead == false)
                {
                    await Fired(cancellationToken).ConfigureAwait(false);
                }
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = request,
                    Content = new Body(
                        Served[url][0],
                        Served[url][1],
                        isLate && _inRead,
                        () =>
                        {
                            if (isLate)
                            {
                                LateDisposed.Set();
                            }
                        }),
                };
            }

            /// <summary>
            /// Goes on inside the call that fires the token. What registers
            /// last is called first, so this comes before the element's own.
            /// </summary>
            private static async Task Fired(CancellationToken token)
            {
                await Task.Delay(100).ConfigureAwait(false);
                var fired = new TaskCompletionSource<bool>();
                using (token.Register(() => fired.TrySetResult(true)))
                {
                    await fired.Task.ConfigureAwait(false);
                }
            }

            private sealed class Body : HttpContent
            {
                private readonly byte[] _text;
                private readonly bool _late;
                private readonly Action _disposed;

                public Body(
                    string type,
                    string text,
                    bool late,
                    Action disposed)
                {
                    Headers.ContentType = new MediaTypeHeaderValue(type);
                    _text = Encoding.UTF8.GetBytes(text);
                    _late = late;
                    _disposed = disposed;
                }

                protected override Task<Stream>
                    CreateContentReadStreamAsync() =>
                        Task.FromResult<Stream>(new LateStream(_text, _late));

                protected override Task SerializeToStreamAsync(
                    Stream stream,
                    TransportContext context) =>
                    throw new NotSupportedException();

                protected override bool TryComputeLength(out long length)
                {
                    length = 0;
                    return false;
                }

                protected override void Dispose(bool disposing)
                {
                    _disposed();
                    base.Dispose(disposing);
                }
            }

            private sealed class LateStream : MemoryStream
            {
                private readonly bool _late;

                public LateStream(byte[] text, bool late) : base(text)
                {
                    _late = late;
                }

                public override async Task<int> ReadAsync(
                    byte[] buffer,
                    int offset,
                    int count,
                    CancellationToken cancellationToken)
                {
                    var read = Read(buffer, offset, count);
                    if (read == 0 && _late)
                    {
                        await Fired(cancellationToken).ConfigureAwait(false);
                    }
                    return read;
                }
            }
        }

        private sealed class Lines : ILoggerFactory, ILogger
        {
            private readonly List<string> _warnings = new List<string>();

            public Action OnDebug { get; set; }

            public string[] Warnings
            {
                get
                {
                    lock (_warnings)
                    {
                        return _warnings.ToArray();
                    }
                }
            }

            public void AddProvider(ILoggerProvider provider)
            {
            }

            public ILogger CreateLogger(string categoryName) => this;

            public IDisposable BeginScope<TState>(TState state) => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception exception,
                Func<TState, Exception, string> formatter)
            {
                if (logLevel == LogLevel.Debug)
                {
                    OnDebug?.Invoke();
                }
                if (logLevel == LogLevel.Warning)
                {
                    lock (_warnings)
                    {
                        _warnings.Add(formatter(state, exception));
                    }
                }
            }

            public void Dispose()
            {
            }
        }
    }
}
