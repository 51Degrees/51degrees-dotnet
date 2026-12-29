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

using FiftyOne.Caching;
using FiftyOne.Pipeline.CloudRequestEngine.Data;
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.CloudRequestEngine.Services;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Configuration;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.CloudRequestEngine.Tests
{
    /// <summary>
    /// A log entry about an error of the engine is text, with the License
    /// Key, the sealed result, and the transaction left out, and the
    /// exception that reaches the caller is the transport's own.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md">Specification</see>
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class CloudRequestEngineErrorLogTests
    {
        private const string Key = "SECRET/A+B=KEY9";
        private const string Sealed = "SEALEDresult/+=77";

        /// <summary>
        /// An exception of a site's own, made with a text.
        /// </summary>
        private sealed class SiteException : Exception
        {
            public SiteException(string body)
                : base("Refused " + body, new Exception("Cause " + body))
            {
                Body = body;
                Data["body"] = body;
            }

            public string Body { get; }

            public override string ToString() => base.ToString() + Body;
        }

        /// <summary>
        /// Answers discovery, and fails any other request, or every request,
        /// with the exception <see cref="Make"/> gives.
        /// </summary>
        private sealed class Transport : HttpMessageHandler
        {
            public bool FailAll { get; set; }
            public bool Fails { get; set; } = true;
            public int Answers { get; private set; }
            public string Json { get; set; } =
                "{\"device\":{\"ismobile\":true}}";
            public Func<string, Exception> Make { get; set; } =
                body => new SiteException(body);
            public List<SiteException> Failures { get; } =
                new List<SiteException>();

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                var last = request.RequestUri.Segments.Last();
                if (FailAll == false &&
                    last == Constants.EVIDENCE_KEYS_FILENAME)
                {
                    return Answer("[\"query.user-agent\"]");
                }
                if (FailAll == false && last == Constants.PROPERTIES_FILENAME)
                {
                    return Answer("{\"Products\":{}}");
                }
                if (FailAll == false && Fails == false)
                {
                    Answers++;
                    return Answer(Json);
                }
                var failure = Make(request.Content == null
                    ? Key
                    : await request.Content.ReadAsStringAsync(
                        cancellationToken));
                lock (Failures)
                {
                    if (failure is SiteException one)
                    {
                        Failures.Add(one);
                    }
                }
                throw failure;
            }

            private static HttpResponseMessage Answer(string json) =>
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json),
                };
        }

        /// <summary>
        /// Keeps each entry, the values in it, and any exception given.
        /// </summary>
        private sealed class Loggers : ILoggerFactory, ILogger
        {
            public LogLevel Least { get; set; } = LogLevel.Debug;
            public List<string> Entries { get; } = new List<string>();
            public List<object> Objects { get; } = new List<object>();

            public void AddProvider(ILoggerProvider provider) { }
            public ILogger CreateLogger(string categoryName) => this;
            public void Dispose() { }
            public IDisposable BeginScope<TState>(TState state)
                where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => logLevel >= Least;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception exception,
                Func<TState, Exception, string> formatter)
            {
                lock (Entries)
                {
                    Entries.Add(logLevel + " " + formatter(state, exception));
                    if (exception != null)
                    {
                        Objects.Add(exception);
                    }
                    if (state is IEnumerable<KeyValuePair<string, object>> all)
                    {
                        Objects.AddRange(all.Select(v => v.Value)
                            .Where(v => v is Exception));
                    }
                }
            }
        }

        private readonly Transport _transport = new Transport();
        private readonly Loggers _loggers = new Loggers();

        private FlowElements.CloudRequestEngine Build() =>
            new CloudRequestEngineBuilder(_loggers, new HttpClient(_transport))
                .SetLicenseKey(Key)
                .SetRequestedProperties(new List<string> { "device.ismobile" })
                .SetFailuresToEnterRecovery(1)
                .Build();

        /// <summary>
        /// A request that carries a sealed result and the id of a page the
        /// engine issued. Gives the exception of the pipeline and the
        /// transaction and page id of the page.
        /// </summary>
        private static (Exception Error, string[] Values) Redeem(
            IPipeline pipeline, FlowElements.CloudRequestEngine engine)
        {
            var page = engine.IssueHumanConfidencePage();
            var url = page.ScriptUrl("https://cloud.example.test", "key");
            var transaction = url.Substring(url.IndexOf('=') + 1);
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.humanconfidence", Sealed);
            data.AddEvidence("query.humanconfidencepage", page.Id);
            Exception error = null;
            try
            {
                data.Process();
            }
            catch (AggregateException e)
            {
                error = e;
            }
            return (error ?? data.Errors.Single().ExceptionData,
                new[] { transaction, page.Id });
        }

        private static void AssertNoValue(
            string text, params string[] more)
        {
            foreach (var value in new[] { Key, Sealed }.Concat(more))
            {
                Assert.DoesNotContain(value, text);
                Assert.DoesNotContain(Uri.EscapeDataString(value), text);
                for (var i = 0; i + 8 <= value.Length; i++)
                {
                    Assert.DoesNotContain(
                        value.Substring(i, 8), text,
                        StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        private static IEnumerable<Exception> All(Exception error)
        {
            yield return error;
            var causes = error is AggregateException several
                ? several.InnerExceptions
                : (IEnumerable<Exception>)new[] { error.InnerException };
            foreach (var one in causes.Where(c => c != null).SelectMany(All))
            {
                yield return one;
            }
        }

        /// <summary>
        /// The site's exception reaches the caller as the same object, with
        /// every value hidden in its message. The log holds its text
        /// with every value left out, for the request and for the one in the
        /// recovery period, which carries values of its own.
        /// </summary>
        [TestMethod]
        [DataRow(false, false)]
        [DataRow(true, false)]
        [DataRow(false, true)]
        [DataRow(true, true)]
        public void Request_LogHoldsTextWithNoValue(
            bool suppressed, bool parallel)
        {
            var engine = Build();
            var builder = new PipelineBuilder(_loggers)
                .SetSuppressProcessExceptions(suppressed);
            using var pipeline = parallel
                ? builder.AddFlowElementsParallel(
                    engine, new FailingElement(_ => null)).Build()
                : builder.AddFlowElement(engine).Build();

            var (first, one) = Redeem(pipeline, engine);
            var (second, two) = Redeem(pipeline, engine);

            var failure = _transport.Failures.Single();
            foreach (var error in new[] { first, second })
            {
                Assert.AreEqual(1, All(error).Count(e => e == failure));
            }
            StringAssert.Contains(failure.Body, one[0]);
            Assert.AreEqual(
                "Refused " + new[] { Key, Sealed, one[0] }.Aggregate(
                    failure.Body, (body, value) => body.Replace(
                        Uri.EscapeDataString(value), "(hidden)")),
                failure.Message);
            AssertNoValue(failure.Message, one);
            Assert.AreEqual("Cause " + failure.Body,
                failure.InnerException.Message);
            Assert.AreEqual(failure.Body, failure.Data["body"]);

            var entries = _loggers.Entries.Where(e => e.Contains(
                "during processing of")).ToList();
            Assert.HasCount(2, entries);
            foreach (var entry in entries)
            {
                StringAssert.StartsWith(entry, suppressed ? "Debug" : "Error");
            }
            StringAssert.Contains(entries[0], nameof(SiteException));
            StringAssert.Contains(entries[0], "Refused ");
            StringAssert.Contains(
                entries[1], "temporarily restricted due to recent failures");
            Assert.DoesNotContain(nameof(SiteException), entries[1]);
            foreach (var entry in _loggers.Entries)
            {
                AssertNoValue(entry, one.Concat(two).ToArray());
            }
            Assert.IsEmpty(_loggers.Objects);
        }

        /// <summary>
        /// The value is replaced once in the site's exception, and once in the
        /// entry about it.
        /// </summary>
        [TestMethod]
        public void Request_SealedResultInTheReplacement_ReplacedOnce()
        {
            var engine = Build();
            using var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(engine).Build();
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.humanconfidence", "hidden");
            data.AddEvidence("query.user-agent", Key);

            Assert.ThrowsExactly<AggregateException>(() => data.Process());

            StringAssert.Contains(
                _transport.Failures.Single().Message, "=(hidden)");
            Assert.DoesNotContain(
                "((hidden)", _transport.Failures.Single().Message);
            var entry = _loggers.Entries.Single(e => e.StartsWith("Error"));
            StringAssert.Contains(entry, "=(hidden)");
            Assert.DoesNotContain("((hidden)", entry);
            AssertNoValue(entry);
        }

        /// <summary>
        /// An element that fails with an exception it is given.
        /// </summary>
        private sealed class FailingElement :
            FlowElementBase<IElementData, IElementPropertyMetaData>
        {
            private readonly Func<IFlowData, Exception> _failure;
            private readonly bool _textFails;

            public FailingElement(
                Func<IFlowData, Exception> failure, bool textFails = false)
                : base(null)
            {
                _failure = failure;
                _textFails = textFails;
            }

            public override string ElementDataKey => "failing";
            public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
                new EvidenceKeyFilterWhitelist(new List<string>());
            public override IList<IElementPropertyMetaData> Properties
                { get; } = new List<IElementPropertyMetaData>();

            protected override void ProcessInternal(IFlowData data)
            {
                var failure = _failure(data);
                if (failure != null)
                {
                    throw failure;
                }
            }

            protected override string ErrorLogText(
                Exception exception, string text, IFlowElement element,
                IFlowData data) =>
                _textFails ? throw new Exception("No text") : null;

            protected override void ManagedResourcesCleanup() { }
            protected override void UnmanagedResourcesCleanup() { }
        }

        /// <summary>
        /// A value of the Evidence that gives no text.
        /// </summary>
        private sealed class NoText
        {
            public override string ToString() => throw new Exception("No text");
        }

        /// <summary>
        /// Where the values of the request cannot be read, the entry about an
        /// error and the message of the error say so in place of the text.
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void ValuesCannotBeRead_EntryHoldsTheFixedText(bool derived)
        {
            using var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(new FailingElement(
                    _ => new Exception("mine " + Key)))
                .AddFlowElement(derived
                    ? (IFlowElement)new DerivedCloudEngineBuilder(_loggers)
                        .Build()
                    : Build())
                .Build();
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.transaction", new NoText());

            var error = Assert.Throws<AggregateException>(() => data.Process());

            Assert.AreEqual("The error cannot be read.", error.Message);
            Assert.IsTrue(_loggers.Entries.Any(
                e => e.EndsWith("The error cannot be read.")));
            foreach (var entry in _loggers.Entries)
            {
                AssertNoValue(entry);
            }
        }

        /// <summary>
        /// How another element throws the engine's exception again.
        /// </summary>
        public enum Again
        {
            Same,
            Cause,
            InAggregate,
            InPipelineException,
            CauseInPipelineException,
        }

        private static Exception Rethrown(Again way, Exception engines)
        {
            var cause = All(engines).OfType<SiteException>().Single();
            switch (way)
            {
                case Again.Same: return engines;
                case Again.Cause: return cause;
                case Again.InAggregate:
                    return new AggregateException(new Exception("One"), engines);
                case Again.InPipelineException:
                    return new PipelineException("Two " + cause.Body, engines);
                default:
                    return new PipelineException("Two " + cause.Body, cause);
            }
        }

        /// <summary>
        /// Another element throws the engine's exception again, or one around
        /// it. The entry about it holds none of the values the engine sent,
        /// even where an element has a failure of its own while the text is
        /// made.
        /// </summary>
        [TestMethod]
        [DataRow(Again.Same, false)]
        [DataRow(Again.Cause, false)]
        [DataRow(Again.InAggregate, false)]
        [DataRow(Again.InPipelineException, false)]
        [DataRow(Again.CauseInPipelineException, true)]
        public void EnginesExceptionThrownAgain_LogHoldsTextWithNoValue(
            Again way, bool textFails)
        {
            var engine = Build();
            using var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(new FailingElement(_ => null, textFails))
                .AddFlowElement(engine)
                .AddFlowElement(new FailingElement(
                    d => Rethrown(way, d.Errors.Single().ExceptionData)))
                .Build();

            var (_, values) = Redeem(pipeline, engine);

            var entries = _loggers.Entries.Where(
                e => e.StartsWith("Error")).ToList();
            Assert.HasCount(2, entries);
            StringAssert.Contains(entries[1], nameof(FailingElement));
            foreach (var entry in entries)
            {
                StringAssert.Contains(entry, nameof(SiteException));
                AssertNoValue(entry, values);
            }
            Assert.IsEmpty(_loggers.Objects);
        }

        /// <summary>
        /// An element's own error that holds none of the values is in its
        /// entry as it is, with and without a License Key, and whether or not
        /// the engine failed too.
        /// </summary>
        [TestMethod]
        [DataRow(false, false)]
        [DataRow(true, false)]
        [DataRow(false, true)]
        [DataRow(true, true)]
        public void OtherElementsOwnError_EntryUnchanged(
            bool withKey, bool engineFails)
        {
            _transport.Fails = engineFails;
            var builder = new CloudRequestEngineBuilder(
                _loggers, new HttpClient(_transport))
                .SetResourceKey("resource");
            if (withKey)
            {
                builder.SetLicenseKey(Key);
            }
            var engine = builder.Build();
            var failure = new Exception("no route");
            using var pipeline = new PipelineBuilder(_loggers)
                .SetSuppressProcessExceptions(false)
                .AddFlowElement(engine)
                .AddFlowElement(new FailingElement(_ => failure))
                .Build();
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.humanconfidence", Sealed);
            data.AddEvidence("query.humanconfidencepage",
                engine.IssueHumanConfidencePage().Id);

            Assert.ThrowsExactly<AggregateException>(() => data.Process());

            Assert.HasCount(engineFails ? 2 : 1, data.Errors);
            Assert.AreEqual(
                "Error Error occurred during processing of FailingElement",
                _loggers.Entries.Single(
                    e => e.Contains(nameof(FailingElement)) &&
                        e.StartsWith("Error")));
            Assert.AreSame(failure, _loggers.Objects.Single());
        }

        /// <summary>
        /// The License Key, the sealed result, and the transaction are hidden
        /// in the entry about an element's own error, and the rest of the text
        /// stays. The error itself stays as it was.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void OtherElementsOwnError_ValuesHidden(bool parallel)
        {
            _transport.Fails = false;
            var engine = Build();
            var page = engine.IssueHumanConfidencePage();
            var url = page.ScriptUrl("https://cloud.example.test", "key");
            var transaction = url.Substring(url.IndexOf('=') + 1);
            var message = $"no route for {Key}, {Sealed}, {transaction}, " +
                Uri.EscapeDataString(Sealed);
            var failure = new Exception(message);
            var builder = new PipelineBuilder(_loggers).AddFlowElement(engine);
            using var pipeline = (parallel
                ? builder.AddFlowElementsParallel(
                    new FailingElement(_ => failure))
                : builder.AddFlowElement(new FailingElement(_ => failure)))
                .Build();
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.humanconfidence", Sealed);
            data.AddEvidence("query.humanconfidencepage", page.Id);

            Assert.Throws<AggregateException>(() => data.Process());

            var entry = _loggers.Entries.Single(e => e.StartsWith("Error"));
            StringAssert.StartsWith(entry, "Error Error occurred during " +
                "processing of FailingElement System.Exception: no route " +
                "for (hidden), (hidden), (hidden), (hidden)");
            AssertNoValue(entry, transaction, page.Id);
            Assert.IsEmpty(_loggers.Objects);
            Assert.AreSame(failure, data.Errors.Single().ExceptionData);
            Assert.AreEqual(message, failure.Message);
        }

        /// <summary>
        /// The License Key's place is found first in the entry about an
        /// element's own error, so a sealed result that overlaps the key
        /// changes nothing.
        /// </summary>
        [TestMethod]
        public void OtherElementsOwnError_KeyHiddenWhole()
        {
            _transport.Fails = false;
            var engine = Build();
            using var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(engine)
                .AddFlowElement(new FailingElement(
                    _ => new Exception("no route for " + Key + " at 4")))
                .Build();
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.humanconfidence", "KEY9 at");

            Assert.Throws<AggregateException>(() => data.Process());

            var entry = _loggers.Entries.Single(e => e.StartsWith("Error"));
            StringAssert.StartsWith(entry, "Error Error occurred during " +
                "processing of FailingElement System.Exception: " +
                "no route for (hidden) at 4");
            AssertNoValue(entry);
            Assert.IsEmpty(_loggers.Objects);
        }

        /// <summary>
        /// The message of an exception given again is the same, and what
        /// replaced a value stays as it is.
        /// </summary>
        [TestMethod]
        public void SameExceptionAgain_MessageStays()
        {
            var shared = new Exception($"Refused e {Key}e");
            _transport.Make = _ => shared;
            var engine = new CloudRequestEngineBuilder(
                _loggers, new HttpClient(_transport))
                .SetLicenseKey(Key)
                .SetRequestedProperties(new List<string> { "device.ismobile" })
                .SetFailuresToEnterRecovery(100)
                .Build();
            using var pipeline = new PipelineBuilder(_loggers)
                .SetSuppressProcessExceptions(true)
                .AddFlowElement(engine).Build();

            for (var i = 0; i < 3; i++)
            {
                using var data = pipeline.CreateFlowData();
                data.AddEvidence("query.humanconfidence", "e");
                data.Process();

                Assert.IsTrue(All(data.Errors.Single().ExceptionData)
                    .Any(e => e == shared));
                Assert.AreEqual(
                    "R(hidden)fus(hidden)d (hidden) (hidden)", shared.Message);
            }
        }

        /// <summary>
        /// Where the engine is when another element fails.
        /// </summary>
        public enum When
        {
            NotReached,
            InRecovery,
            NoLicenseKey,
            Stopped,
        }

        /// <summary>
        /// The transaction kept for the page is left out of the entry about
        /// another element's error, whether or not the engine sends it, and
        /// stays kept until it does.
        /// </summary>
        [TestMethod]
        [DataRow(When.NotReached)]
        [DataRow(When.InRecovery)]
        [DataRow(When.NoLicenseKey)]
        [DataRow(When.Stopped)]
        public void TransactionKept_NotInAnotherElementsEntry(When when)
        {
            var builder = new CloudRequestEngineBuilder(
                _loggers, new HttpClient(_transport))
                .SetResourceKey("resource")
                .SetFailuresToEnterRecovery(1);
            if (when != When.NoLicenseKey)
            {
                builder.SetLicenseKey(Key);
            }
            var engine = builder.Build();
            var page = engine.IssueHumanConfidencePage();
            var transaction = TransactionOf(page);
            var failing = new FailingElement(d =>
            {
                if (when == When.Stopped)
                {
#pragma warning disable CS0618 // Type or member is obsolete
                    d.Stop = true;
#pragma warning restore CS0618 // Type or member is obsolete
                }
                return new Exception("mine " + transaction);
            });
            var first = when == When.NotReached || when == When.Stopped;
            var pipelineBuilder = new PipelineBuilder(_loggers)
                .SetSuppressProcessExceptions(true);
            using var pipeline = (first
                ? pipelineBuilder.AddFlowElement(failing).AddFlowElement(engine)
                : pipelineBuilder.AddFlowElement(engine).AddFlowElement(failing))
                .Build();
            if (when == When.InRecovery)
            {
                using var earlier = pipeline.CreateFlowData();
                earlier.Process();
            }
            _loggers.Entries.Clear();
            _transport.Failures.Clear();

            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.humanconfidence", Sealed);
            data.AddEvidence("query.humanconfidencepage", page.Id);
            data.Process();

            StringAssert.Contains(
                _loggers.Entries.Single(e => e.Contains("mine")),
                "mine (hidden)");
            foreach (var entry in _loggers.Entries)
            {
                AssertNoValue(entry, transaction, page.Id);
            }
            Assert.AreEqual(when == When.NotReached ? 0 : 1,
                engine.KeptTransactions);
            Assert.AreEqual(when == When.NotReached,
                _transport.Failures.Any(f => f.Body.Contains(transaction)));
        }

        private static string TransactionOf(HumanConfidencePage page)
        {
            var url = page.ScriptUrl("https://cloud.example.test", "key");
            return url.Substring(url.IndexOf('=') + 1);
        }

        /// <summary>
        /// A member of a parallel group fails before the engine in the same
        /// group has made its call. The status of its activity, which is set
        /// at once, and its entry do not hold the transaction.
        /// </summary>
        [TestMethod]
        public void MemberFailsBeforeTheCall_TransactionNotInStatusOrEntry()
        {
            var engine = Build();
            var page = engine.IssueHumanConfidencePage();
            var transaction = TransactionOf(page);
            using var pipeline = new PipelineBuilder(_loggers)
                .SetSuppressProcessExceptions(true)
                .AddFlowElementsParallel(engine, new FailingElement(
                    _ => new Exception("mine " + transaction)))
                .Build();
            using var failed = new ManualResetEventSlim();
            string status = null;
            var kept = 0;
            using var root = new Activity("root").Start();
            using var listener = new ActivityListener
            {
                ShouldListenTo = s =>
                    s.Name == Core.Constants.TRACING_SOURCE_NAME,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                    ActivitySamplingResult.AllData,
                ActivityStarted = a =>
                {
                    if (a.TraceId == root.TraceId && Equals(
                        a.GetTagItem("element.type"),
                        nameof(FlowElements.CloudRequestEngine)))
                    {
                        Assert.IsTrue(failed.Wait(TimeSpan.FromSeconds(60)));
                    }
                },
                ActivityStopped = a =>
                {
                    if (a.TraceId == root.TraceId && Equals(
                        a.GetTagItem("element.type"), nameof(FailingElement)))
                    {
                        status = a.StatusDescription;
                        kept = engine.KeptTransactions;
                        failed.Set();
                    }
                },
            };
            ActivitySource.AddActivityListener(listener);
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.humanconfidence", Sealed);
            data.AddEvidence("query.humanconfidencepage", page.Id);

            data.Process();

            Assert.AreEqual(1, kept);
            Assert.AreEqual("mine (hidden)", status);
            Assert.IsTrue(_loggers.Entries.Any(e => e.Contains("mine")));
            foreach (var entry in _loggers.Entries)
            {
                AssertNoValue(entry, transaction, page.Id);
            }
        }

        /// <summary>
        /// A transaction the request came with is left out of the engine's
        /// error, the site's exception, and the entry about another
        /// element's error, whatever its prefix and letter case.
        /// </summary>
        [TestMethod]
        [DataRow("query.transaction")]
        [DataRow("header.Transaction")]
        [DataRow("cookie.CHALLENGE")]
        [DataRow("challenge")]
        public void TransactionInTheEvidence_NotInAnyMessageOrEntry(string key)
        {
            const string value = "from-the-visitor/+77";
            _transport.Make = _ => new SiteException(value);
            var engine = Build();
            using var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(engine)
                .AddFlowElement(new FailingElement(
                    _ => new Exception("mine " + value)))
                .Build();
            using var data = pipeline.CreateFlowData();
            data.AddEvidence(key, value);

            var error = Assert.Throws<AggregateException>(
                () => data.Process());

            Assert.AreEqual(
                "Refused (hidden)", _transport.Failures.Single().Message);
            AssertNoValue(error.Message, value);
            Assert.IsTrue(_loggers.Entries.Any(
                e => e.Contains("mine (hidden)")));
            foreach (var entry in _loggers.Entries)
            {
                AssertNoValue(entry, value);
            }
        }

        /// <summary>
        /// The message of the error of the Pipeline has none of the values,
        /// and the exception of the element in it is as it was.
        /// </summary>
        [TestMethod]
        public void ErrorOfThePipeline_MessageHasNoValue()
        {
            _transport.Fails = false;
            var engine = Build();
            var page = engine.IssueHumanConfidencePage();
            var message = $"mine {Key} {Sealed} {TransactionOf(page)}";
            var failure = new Exception(message);
            using var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(engine)
                .AddFlowElement(new FailingElement(_ => failure)).Build();
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.humanconfidence", Sealed);
            data.AddEvidence("query.humanconfidencepage", page.Id);

            var error = Assert.Throws<AggregateException>(
                () => data.Process());

            StringAssert.Contains(
                error.Message, "(mine (hidden) (hidden) (hidden))");
            Assert.AreSame(failure, error.InnerExceptions.Single());
            Assert.AreEqual(message, failure.Message);
        }

        /// <summary>
        /// With two engines in the Pipeline, an entry holds the transaction
        /// and the License Key of neither, whichever engine issued the page.
        /// </summary>
        [TestMethod]
        [DataRow(0, false)]
        [DataRow(1, false)]
        [DataRow(0, true)]
        [DataRow(1, true)]
        public void TwoEngines_EntryHoldsNoValueOfEither(int whose, bool first)
        {
            const string otherKey = "OTHER/C+D=LOCK5";
            _transport.Fails = false;
            var engines = new[] { Key, otherKey }.Select(key =>
                new CloudRequestEngineBuilder(
                    _loggers, new HttpClient(_transport))
                    .SetLicenseKey(key)
                    .SetRequestedProperties(
                        new List<string> { "device.ismobile" })
                    .Build()).ToArray();
            var page = engines[whose].IssueHumanConfidencePage();
            var transaction = TransactionOf(page);
            var failing = new FailingElement(_ => new Exception(
                $"mine {transaction} {Key} {otherKey} {Sealed}"));
            var builder = new PipelineBuilder(_loggers)
                .SetSuppressProcessExceptions(true);
            if (first)
            {
                builder.AddFlowElement(failing);
            }
            builder.AddFlowElement(engines[0]).AddFlowElement(engines[1]);
            if (first == false)
            {
                builder.AddFlowElement(failing);
            }
            using var pipeline = builder.Build();
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.humanconfidence", Sealed);
            data.AddEvidence("query.humanconfidencepage", page.Id);

            data.Process();

            StringAssert.Contains(
                _loggers.Entries.Single(e => e.Contains("mine")),
                "mine (hidden) (hidden) (hidden) (hidden)");
        }

        /// <summary>
        /// The warning about Evidence that conflicts holds no sealed result,
        /// transaction, or challenge the request came with, whether or not it
        /// is sent, and no transaction kept for the page, where another key
        /// has the same value.
        /// </summary>
        [TestMethod]
        [DataRow("query.humanconfidence", false, false)]
        [DataRow("cookie.HumanConfidence", false, false)]
        [DataRow("query.transaction", false, false)]
        [DataRow("query.transaction", true, false)]
        [DataRow("query.challenge", true, false)]
        [DataRow(null, false, true)]
        [DataRow(null, true, true)]
        public void ConflictWarning_HoldsNoValueOfTheRequest(
            string key, bool withSealed, bool ofPage)
        {
            _transport.Fails = false;
            var engine = Build();
            var page = engine.IssueHumanConfidencePage();
            var value = ofPage ? TransactionOf(page) : "a-value/+=5";
            using var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(engine).Build();
            using var data = pipeline.CreateFlowData();
            if (withSealed)
            {
                data.AddEvidence("query.humanconfidence", Sealed);
            }
            if (ofPage)
            {
                data.AddEvidence("query.humanconfidencepage", page.Id);
            }
            else
            {
                data.AddEvidence(key, value);
            }
            data.AddEvidence("cookie.51D_x", value);
            data.AddEvidence("header.51D_x", value);

            data.Process();

            StringAssert.Contains(
                _loggers.Entries.Single(e => e.Contains("evidence conflicts")),
                "'header.51D_x=(hidden)' evidence conflicts with " +
                "'cookie.51D_x=(hidden)'");
        }

        /// <summary>
        /// The warning about Evidence that conflicts leaves out the License
        /// Key of every engine before the values of the request.
        /// </summary>
        [TestMethod]
        public void TwoEngines_ConflictWarning_KeysHiddenWhole()
        {
            const string otherKey = "OTHER/C+D=LOCK5";
            _transport.Fails = false;
            using var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(Build())
                .AddFlowElement(new SiteEngine(
                    _loggers, new HttpClient(_transport), otherKey))
                .Build();
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.transaction", "Y9");
            data.AddEvidence("cookie.challenge", "K5");
            data.AddEvidence("cookie.51D_x", Key);
            data.AddEvidence("header.51D_x", otherKey);

            data.Process();

            var warnings = _loggers.Entries
                .Where(e => e.Contains("evidence conflicts")).ToList();
            Assert.HasCount(2, warnings);
            foreach (var warning in warnings)
            {
                StringAssert.Contains(
                    warning,
                    "'header.51D_x=(hidden)' evidence conflicts with " +
                    "'cookie.51D_x=(hidden)'");
            }
        }

        /// <summary>
        /// Adds a transaction and a challenge that are each two characters of
        /// the transaction kept for the page the request names.
        /// </summary>
        private static void AddPieces(
            IFlowData data, HumanConfidencePage page, bool withSealed)
        {
            var transaction = TransactionOf(page);
            data.AddEvidence("query.humanconfidencepage", page.Id);
            data.AddEvidence("query.transaction", transaction.Substring(2, 2));
            data.AddEvidence("cookie.challenge", transaction.Substring(9, 2));
            if (withSealed)
            {
                data.AddEvidence("query.humanconfidence", Sealed);
            }
        }

        /// <summary>
        /// Each engine has its own transactions. The one either keeps for the
        /// page is hidden whole in the entry about another element's error,
        /// where the request has pieces of it, with a sealed result or
        /// without, and with the derived engine asked first too.
        /// </summary>
        [TestMethod]
        [DataRow(0, false, false, false)]
        [DataRow(1, false, false, false)]
        [DataRow(0, true, false, false)]
        [DataRow(1, true, false, false)]
        [DataRow(0, false, true, false)]
        [DataRow(1, false, true, false)]
        [DataRow(0, true, true, false)]
        [DataRow(1, true, true, false)]
        [DataRow(0, false, false, true)]
        [DataRow(1, true, false, true)]
        public void TwoEngines_TransactionHiddenWhole(
            int whose, bool withSealed, bool first, bool derived)
        {
            _transport.Fails = false;
            var engines = new[]
            {
                Build(),
                new SiteEngine(
                    _loggers, new HttpClient(_transport), "OTHER/C+D=LOCK5"),
            };
            var page = engines[whose].IssueHumanConfidencePage();
            var failing = new FailingElement(
                _ => new Exception($"### {TransactionOf(page)} ###"));
            var builder = new PipelineBuilder(_loggers)
                .SetSuppressProcessExceptions(true);
            if (derived)
            {
                builder.AddFlowElement(
                    new DerivedCloudEngineBuilder(_loggers).Build());
            }
            if (first)
            {
                builder.AddFlowElement(failing);
            }
            builder.AddFlowElement(engines[0]).AddFlowElement(engines[1]);
            if (first == false)
            {
                builder.AddFlowElement(failing);
            }
            using var pipeline = builder.Build();
            using var data = pipeline.CreateFlowData();
            AddPieces(data, page, withSealed);

            data.Process();

            StringAssert.Contains(
                _loggers.Entries.Single(e => e.Contains("###")),
                "### (hidden) ###");
        }

        /// <summary>
        /// An error of one engine's own call, from the transport or from the
        /// cloud service, has the transaction and License Key of the other
        /// hidden whole, where the request has pieces of them.
        /// </summary>
        [TestMethod]
        [DataRow(0, false)]
        [DataRow(1, false)]
        [DataRow(0, true)]
        [DataRow(1, true)]
        public void TwoEngines_OwnErrorHidesValuesOfTheOther(
            int whose, bool fromCloud)
        {
            const string otherKey = "OTHER/C+D=LOCK5";
            var engines = new[]
            {
                Build(),
                new SiteEngine(
                    _loggers, new HttpClient(_transport), otherKey),
            };
            var page = engines[whose].IssueHumanConfidencePage();
            var text = $"### {TransactionOf(page)} # {Key} # {otherKey} ###";
            var raised = new List<Exception>();
            _transport.Fails = fromCloud == false;
            _transport.Json = "{\"errors\":[\"" + text + "\"]}";
            _transport.Make = _ =>
            {
                raised.Add(new Exception(text));
                return raised.Last();
            };
            using var pipeline = new PipelineBuilder(_loggers)
                .SetSuppressProcessExceptions(true)
                .AddFlowElement(engines[0])
                .AddFlowElement(engines[1])
                .Build();
            using var data = pipeline.CreateFlowData();
            AddPieces(data, page, false);
            data.AddEvidence("header.challenge", "K");

            data.Process();

            const string expected = "### (hidden) # (hidden) # (hidden) ###";
            var entries = _loggers.Entries
                .Where(e => e.Contains("###")).ToList();
            Assert.HasCount(2, entries);
            foreach (var entry in entries)
            {
                StringAssert.Contains(entry, expected);
            }
            Assert.HasCount(fromCloud ? 0 : 2, raised);
            foreach (var exception in raised)
            {
                Assert.AreEqual(expected, exception.Message);
            }
        }

        /// <summary>
        /// The reason a Property has no value holds neither the sealed result
        /// nor the transaction of the request, and no License Key. The
        /// Properties are as the cloud service sent them.
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void NullReason_HoldsNoValueOfTheRequest(bool withSealed)
        {
            _transport.Fails = false;
            var engine = Build();
            var page = engine.IssueHumanConfidencePage();
            var transaction = withSealed
                ? TransactionOf(page) : "sent-transaction";
            var value = withSealed ? $"{Sealed} # {transaction}" : transaction;
            string Answer(string reason) =>
                "{\"device\":{\"ismobile\":null,\"ismobilenullreason\":\"" +
                $"# {reason} #\",\"IsTabletNullRe\\u0061son\":\"{reason}\"," +
                "\"nullreasons\":\"" + value + "\",\"list\":[\"" + value +
                "\"],\"url\":\"https://example.com/?license=abc\"}}";
            _transport.Json = Answer(value + " # " + Key);
            using var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(engine).Build();
            using var data = pipeline.CreateFlowData();
            if (withSealed)
            {
                data.AddEvidence("query.humanconfidence", Sealed);
                data.AddEvidence("query.humanconfidencepage", page.Id);
            }
            else
            {
                data.AddEvidence("query.transaction", transaction);
            }

            data.Process();

            Assert.AreEqual(
                Answer((withSealed ? "(hidden) # " : string.Empty) +
                    "(hidden) # (hidden)"),
                data.Get<CloudRequestData>().JsonResponse);
        }

        /// <summary>
        /// Values of repeated letters are hidden, in a text as written and in
        /// one that is all escapes.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void Search_RepeatedLetters(bool escapes)
        {
            var text = escapes
                ? string.Concat(Enumerable.Repeat("%61", 700))
                : new string('a', 1000) + "\\%+";
            var values = new List<string> { "b c" };
            foreach (var prefix in new[] { "query", "header", "cookie" })
            {
                values.AddRange(new[] { "a", "A", "a", "aa" });
            }

            var hidden = HiddenText.Hide(
                text, new[] { "b" }, values);

            Assert.AreEqual(escapes ? "(hidden)" : "(hidden)\\%+", hidden);
        }

        /// <summary>
        /// A value is hidden after an escape that is cut short.
        /// </summary>
        [TestMethod]
        public void Search_ValueAfterAShortEscape()
        {
            Assert.AreEqual("\\u(hidden)", HiddenText.Hide(
                "\\u\\u0061b", new[] { "ab" }, new List<string>()));
        }

        /// <summary>
        /// A text made of values that overlap is hidden whole.
        /// </summary>
        [TestMethod]
        public void Search_OverlappingValues()
        {
            const string letters = "abcdefghijab";
            var text = string.Concat(
                Enumerable.Repeat(letters.Substring(0, 10), 100));
            var values = Enumerable.Range(0, 9)
                .Select(i => letters.Substring(i, 3)).ToList();

            var hidden = HiddenText.Hide(
                text, new[] { "0" }, values);

            Assert.AreEqual("(hidden)", hidden);
        }

        /// <summary>
        /// In one license parameter, the License Key is hidden and another key
        /// is masked.
        /// </summary>
        [TestMethod]
        public void OtherKeyBesideTheLicenseKey_IsMasked()
        {
            _transport.Fails = false;
            _transport.Json =
                "{\"errors\":[\"Refused license=" + Key + ",SECONDKEY\"]}";
            using var pipeline = new PipelineBuilder(_loggers)
                .SetSuppressProcessExceptions(true)
                .AddFlowElement(Build()).Build();
            using var data = pipeline.CreateFlowData();

            data.Process();

            var entry = _loggers.Entries.Single(e => e.Contains("Refused"));
            StringAssert.Contains(
                entry, "Refused license=(hidden),*****DKEY");
            Assert.DoesNotContain("SECOND", entry);
        }

        /// <summary>
        /// A request with only a transaction or a challenge, which redeems
        /// nothing, has it left out of a null reason. So is the License Key
        /// of another engine, whole. Everything else stays.
        /// </summary>
        [TestMethod]
        [DataRow("query.transaction")]
        [DataRow("cookie.challenge")]
        public void NullReason_NothingRedeemed(string key)
        {
            const string otherKey = "OTHER/C+D=LOCK5";
            _transport.Fails = false;
            string Answer(string reason) =>
                "{\"device\":{\"ismobile\":null,\"ismobilenullreason\":\"" +
                reason + "\",\"name\":\"K5 " + otherKey + "\"}}";
            _transport.Json = Answer($"# K5 # {otherKey} # {Sealed} #");
            using var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(Build())
                .AddFlowElement(new SiteEngine(
                    _loggers, new HttpClient(_transport), "UNUSED/KEY=1"))
                .AddFlowElement(new SiteEngine(
                    _loggers, new HttpClient(new Transport()), otherKey))
                .SetSuppressProcessExceptions(true)
                .Build();
            using var data = pipeline.CreateFlowData();
            data.AddEvidence(key, "K5");

            data.Process();

            Assert.AreEqual(
                Answer($"# (hidden) # (hidden) # {Sealed} #"),
                data.Get<CloudRequestData>().JsonResponse);
        }

        /// <summary>
        /// A request with a value of its own goes around the results cache,
        /// whichever request comes first. The answer to a request with no such
        /// value is stored and served.
        /// </summary>
        [TestMethod]
        [DataRow("query.humanconfidence", false)]
        [DataRow("query.humanconfidence", true)]
        [DataRow("query.transaction", false)]
        [DataRow("query.transaction", true)]
        [DataRow("cookie.challenge", false)]
        [DataRow("cookie.challenge", true)]
        [DataRow(Constants.EVIDENCE_HUMAN_CONFIDENCE_PAGE, false)]
        [DataRow(Constants.EVIDENCE_HUMAN_CONFIDENCE_PAGE, true)]
        public void Cache_RequestWithAValueOfItsOwn_NotUsed(
            string key, bool withValueFirst)
        {
            _transport.Fails = false;
            var engine = new CloudRequestEngineBuilder(
                _loggers, new HttpClient(_transport))
                .SetLicenseKey(Key)
                .SetRequestedProperties(new List<string> { "device.ismobile" })
                .SetCache(new CacheConfiguration
                {
                    Builder = new LruPutCacheBuilder(),
                    Size = 10,
                })
                .Build();
            var page = engine.IssueHumanConfidencePage();
            var ofPage = key == Constants.EVIDENCE_HUMAN_CONFIDENCE_PAGE;
            var value = ofPage ? TransactionOf(page) : "a-value/+=5";
            string Answer(string reason) =>
                "{\"device\":{\"ismobile\":null,\"ismobilenullreason\":\"# " +
                reason + " #\"}}";
            _transport.Json = Answer(value);
            using var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(engine).Build();
            string Process(bool withValue, string userAgent = "one")
            {
                using var data = pipeline.CreateFlowData();
                data.AddEvidence("query.user-agent", userAgent);
                if (withValue)
                {
                    data.AddEvidence(key, ofPage ? page.Id : value);
                }
                data.Process();
                return data.Get<CloudRequestData>().JsonResponse;
            }

            foreach (var withValue in new[] { withValueFirst, !withValueFirst })
            {
                Assert.AreEqual(
                    Answer(withValue ? "(hidden)" : value), Process(withValue));
            }
            Assert.AreEqual(2, _transport.Answers);
            Assert.AreEqual(Answer(value), Process(false));
            Assert.AreEqual(2, _transport.Answers);

            // The same with another answer.
            _transport.Json = Answer("plain");
            foreach (var (withValue, answers) in new[]
            {
                (true, 3), (true, 4), (false, 5), (false, 5), (true, 6),
            })
            {
                Assert.AreEqual(Answer("plain"), Process(withValue, "two"));
                Assert.AreEqual(answers, _transport.Answers);
            }
        }

        /// <summary>
        /// A run of matches up to a value that is hidden already is hidden
        /// whole.
        /// </summary>
        [TestMethod]
        public void Search_RunBeforeAHiddenValue()
        {
            var text = new string('(', 1000) + "hidden)";
            var values = Enumerable.Range(1, 8)
                .Select(length => new string('(', length)).ToList();

            var hidden = HiddenText.HideAgain(text, new[] { "0" }, values);

            Assert.AreEqual("(hidden)", hidden);
        }

        /// <summary>
        /// Values that start at the same places are hidden.
        /// </summary>
        [TestMethod]
        public void Search_ValuesStartAtTheSamePlaces()
        {
            const string letters = "abcdefghijklmnopqrstuvwxyz";
            string Repeat(string part) =>
                string.Concat(Enumerable.Repeat(part, 37));
            var values = Enumerable.Range(1, letters.Length)
                .Select(length => letters.Substring(0, length)).ToList();

            var hidden = HiddenText.Hide(
                Repeat(letters + "-"), new[] { "0" }, values);

            Assert.AreEqual(Repeat("(hidden)-"), hidden);
        }

        /// <summary>
        /// The transaction kept for the page is hidden for a request with no
        /// sealed result, and stays kept for the one that has it.
        /// </summary>
        [TestMethod]
        public void NoSealedResult_TransactionHiddenAndStaysKept()
        {
            _transport.Fails = false;
            var engine = Build();
            var page = engine.IssueHumanConfidencePage();
            using var pipeline = new PipelineBuilder(_loggers)
                .SetSuppressProcessExceptions(true)
                .AddFlowElement(engine)
                .AddFlowElement(new FailingElement(
                    _ => new Exception($"### {TransactionOf(page)} ###")))
                .Build();
            foreach (var withSealed in new[] { false, true })
            {
                _loggers.Entries.Clear();
                using var data = pipeline.CreateFlowData();
                AddPieces(data, page, withSealed);

                data.Process();

                StringAssert.Contains(
                    _loggers.Entries.Single(e => e.Contains("###")),
                    "### (hidden) ###");
                Assert.AreEqual(
                    withSealed, data.Get<CloudRequestData>().SealedResultSent);
            }
        }

        /// <summary>
        /// An engine of a site's own that is not public.
        /// </summary>
        private sealed class SiteEngine : FlowElements.CloudRequestEngine
        {
            public SiteEngine(Loggers loggers, HttpClient client, string key)
                : base(
                    loggers.CreateLogger<AspectEngineBase<
                        CloudRequestData, IAspectPropertyMetaData>>(),
                    (pipeline, engine) => new CloudRequestData(
                        loggers.CreateLogger<CloudRequestData>(),
                        pipeline,
                        (IAspectEngine)engine),
                    client,
                    "https://localhost/json",
                    null,
                    key,
                    "https://localhost/" + Constants.PROPERTIES_FILENAME,
                    "https://localhost/" + Constants.EVIDENCE_KEYS_FILENAME,
                    10,
                    new List<string> { "device.ismobile" })
            {
            }

            public string Text(string text) =>
                ErrorLogText(new Exception(text), text, null, null);
        }

        /// <summary>
        /// An entry with no flow data leaves out the engine's own License Key
        /// before the engine is in a Pipeline, and then that of every Cloud
        /// Request Engine in it. One that is not public, in a parallel group,
        /// counts.
        /// </summary>
        [TestMethod]
        public void EngineNotPublic_KeyHiddenWhole()
        {
            const string otherKey = "OTHER/C+D=LOCK5";
            _transport.Fails = false;
            var own = new SiteEngine(
                _loggers, new HttpClient(_transport), otherKey);
            Assert.AreEqual("a (hidden)", own.Text("a " + otherKey));
            using var pipeline = new PipelineBuilder(_loggers)
                .SetSuppressProcessExceptions(true)
                .AddFlowElementsParallel(Build(), own)
                .AddFlowElement(new FailingElement(
                    _ => new Exception($"mine {Key} {otherKey} end")))
                .Build();
            Assert.AreEqual(
                "a (hidden) (hidden)", own.Text($"a {Key} {otherKey}"));
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.transaction", "K");

            data.Process();

            StringAssert.Contains(
                _loggers.Entries.Single(e => e.Contains("mine")),
                "mine (hidden) (hidden) end");
        }

        /// <summary>
        /// The derived engine leaves out the License Key before the values of
        /// the request where it is asked before the Cloud Request Engine.
        /// </summary>
        [TestMethod]
        public void DerivedEngineFirst_KeyHiddenWhole()
        {
            _transport.Fails = false;
            using var pipeline = new PipelineBuilder(_loggers)
                .SetSuppressProcessExceptions(true)
                .AddFlowElement(
                    new DerivedCloudEngineBuilder(_loggers).Build())
                .AddFlowElement(Build())
                .AddFlowElement(new FailingElement(
                    _ => new Exception($"mine {Key} end")))
                .Build();
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.transaction", "K");

            data.Process();

            StringAssert.Contains(
                _loggers.Entries.Single(e => e.Contains("mine")),
                "mine (hidden) end");
        }

        /// <summary>
        /// In a Pipeline with the derived engine and no Cloud Request Engine,
        /// the entry about another element's error holds no sealed result,
        /// transaction, or challenge the request came with, whichever element
        /// is first.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void NoCloudRequestEngine_EntryHoldsNoValueOfTheEvidence(
            bool first)
        {
            var failing = new FailingElement(_ => new Exception(
                $"mine {Sealed} other-sealed a-transaction a-challenge"));
            var derived = new DerivedCloudEngineBuilder(_loggers).Build();
            var builder = new PipelineBuilder(_loggers)
                .SetSuppressProcessExceptions(true);
            using var pipeline = (first
                ? builder.AddFlowElement(failing).AddFlowElement(derived)
                : builder.AddFlowElement(derived).AddFlowElement(failing))
                .Build();
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("query.humanconfidence", Sealed);
            data.AddEvidence("header.HumanConfidence", "other-sealed");
            data.AddEvidence("query.Transaction", "a-transaction");
            data.AddEvidence("cookie.challenge", "a-challenge");

            data.Process();

            StringAssert.Contains(
                _loggers.Entries.Single(e => e.Contains("mine")),
                "mine (hidden) (hidden) (hidden) (hidden)");
            Assert.IsEmpty(_loggers.Objects);
        }

        /// <summary>
        /// Two engines with a License Key each fail with the same exception
        /// of the site's. No entry holds a value of either.
        /// </summary>
        [TestMethod]
        public void SecondEngineFails_LogHoldsNoValueOfEither()
        {
            const string otherKey = "OTHER/C+D=LOCK5";
            var engine = Build();
            var second = new CloudRequestEngineBuilder(
                _loggers, new HttpClient(_transport))
                .SetLicenseKey(otherKey)
                .SetRequestedProperties(new List<string> { "device.ismobile" })
                .Build();
            SiteException shared = null;
            _transport.Make = body =>
                shared = shared ?? new SiteException(body + " " + otherKey);
            using var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(engine)
                .AddFlowElement(second)
                .Build();

            var (error, values) = Redeem(pipeline, engine);

            Assert.HasCount(2, _transport.Failures);
            Assert.AreEqual(2, All(error).Count(e => e == shared));
            var entries = _loggers.Entries.Where(
                e => e.StartsWith("Error")).ToList();
            Assert.HasCount(2, entries);
            foreach (var entry in entries)
            {
                StringAssert.Contains(entry, nameof(SiteException));
                AssertNoValue(entry, values.Append(otherKey).ToArray());
            }
            Assert.IsEmpty(_loggers.Objects);
        }

        /// <summary>
        /// An exception with a message and a text of its own, which raise an
        /// error when they are read.
        /// </summary>
        private sealed class UnreadableException : Exception
        {
            public override string Message =>
                throw new InvalidOperationException("Message was read");

            public override string ToString() =>
                throw new InvalidOperationException("ToString was called");
        }

        /// <summary>
        /// An exception of the site's that cannot be read reaches the caller
        /// as the same object, from a request and from discovery, and each
        /// entry about it has a fixed text.
        /// </summary>
        [TestMethod]
        public void UnreadableException_SameObjectAndFixedText()
        {
            var failure = new UnreadableException();
            _transport.Make = _ => failure;
            var engine = Build();
            using var pipeline = new PipelineBuilder(_loggers)
                .AddFlowElement(engine).Build();
            using var data = pipeline.CreateFlowData();

            Exception error = null;
            try
            {
                data.Process();
            }
            catch (AggregateException e)
            {
                error = e;
            }

            Assert.IsTrue(All(error).Any(e => ReferenceEquals(e, failure)));
            _transport.FailAll = true;
            Build();
            Assert.IsTrue(_loggers.Entries.Any(e =>
                e.StartsWith("Error Error occurred during processing of") &&
                e.EndsWith("The error cannot be read.")));
            Assert.IsTrue(_loggers.Entries.Any(e =>
                e.StartsWith("Warning Failed to warm up") &&
                e.Contains("The error cannot be read.")));
            Assert.IsEmpty(_loggers.Objects);
        }

        /// <summary>
        /// A flow data is collected while the engine stays.
        /// </summary>
        [TestMethod]
        public void FlowData_CollectedWhileTheEngineStays()
        {
            var engine = Build();
            using var pipeline = new PipelineBuilder(_loggers)
                .SetSuppressProcessExceptions(true)
                .AddFlowElement(engine).Build();
            _transport.Make = _ => new Exception("Refused");

            var data = ProcessAndLeave(pipeline, engine);
            for (var i = 0; i < 10 && data.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.IsFalse(data.IsAlive);
            GC.KeepAlive(engine);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference ProcessAndLeave(
            IPipeline pipeline, FlowElements.CloudRequestEngine engine)
        {
            var data = pipeline.CreateFlowData();
            data.AddEvidence("query.humanconfidence", Sealed);
            data.AddEvidence("query.humanconfidencepage",
                engine.IssueHumanConfidencePage().Id);
            data.Process();
            return new WeakReference(data);
        }

        /// <summary>
        /// Discovery that fails is logged as text without the License Key,
        /// when the engine is built and when it is asked again.
        /// </summary>
        [TestMethod]
        public void Discovery_LogHoldsTextWithNoValue()
        {
            _transport.FailAll = true;
            var engine = Build();

            var error = Assert.Throws<Exception>(
                () => engine.PublicProperties);

            Assert.IsTrue(All(error).Any(
                e => _transport.Failures.Contains(e)));
            foreach (var failure in _transport.Failures)
            {
                Assert.AreEqual("Refused " + failure.Body
                    .Replace(Key, "(hidden)")
                    .Replace(Uri.EscapeDataString(Key), "(hidden)"),
                    failure.Message);
                Assert.AreEqual(failure.Body, failure.Data["body"]);
            }
            Assert.IsTrue(_loggers.Entries.Any(e =>
                e.StartsWith("Warning Failed to warm up") &&
                e.Contains(nameof(SiteException))));
            foreach (var entry in _loggers.Entries)
            {
                AssertNoValue(entry);
            }
            Assert.IsEmpty(_loggers.Objects);
        }

        /// <summary>
        /// The status of the element's activity holds none of the values.
        /// </summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void Request_ActivityStatusHoldsNoValue(bool parallel)
        {
            var statuses = new System.Collections.Concurrent
                .ConcurrentBag<string>();
            using var listener = new ActivityListener
            {
                ShouldListenTo = source =>
                    source.Name.StartsWith("FiftyOne", StringComparison.Ordinal),
                Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                    ActivitySamplingResult.AllData,
                ActivityStopped = a => statuses.Add(a.StatusDescription),
            };
            ActivitySource.AddActivityListener(listener);
            var engine = Build();
            var builder = new PipelineBuilder(_loggers);
            using var pipeline = parallel
                ? builder.AddFlowElementsParallel(
                    engine, new FailingElement(_ => null)).Build()
                : builder.AddFlowElement(engine).Build();
            using var root = new Activity("root").Start();

            var (_, values) = Redeem(pipeline, engine);

            var status = statuses.Single(s => s != null);
            Assert.AreNotEqual(string.Empty, status);
            AssertNoValue(status, values);
        }
    }
}
