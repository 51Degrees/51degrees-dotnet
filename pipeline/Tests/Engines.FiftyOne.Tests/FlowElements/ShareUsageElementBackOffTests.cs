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

using FiftyOne.Common.TestHelpers;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using FiftyOne.Pipeline.Engines.TestHelpers;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.Engines.FiftyOne.Tests.FlowElements
{
    /// <summary>
    /// Usage sharing pauses sending after repeated failed sends, keeps
    /// queueing evidence while paused, and drains the queue once a send
    /// succeeds. The tests that depend on how long a pause lasts set the
    /// clock it is measured with.
    /// </summary>
    [TestClass]
    public class ShareUsageElementBackOffTests
    {
        /// <summary>
        /// The longest a test waits for something it expects to happen.
        /// </summary>
        private static readonly TimeSpan WaitLimit = TimeSpan.FromMinutes(1);

        /// <summary>
        /// Answers every request with the status the test sets, and
        /// records how many requests arrived and the client IPs of the
        /// requests it accepted.
        /// </summary>
        private class RecordingHandler : HttpMessageHandler
        {
            private readonly object _lock = new object();
            private int _count;
            private readonly List<string> _accepted = new List<string>();
            private volatile int _status = (int)HttpStatusCode.InternalServerError;

            public HttpStatusCode Status
            {
                get => (HttpStatusCode)_status;
                set => _status = (int)value;
            }

            public int Count { get { lock (_lock) { return _count; } } }

            public string[] Accepted
            {
                get { lock (_lock) { return _accepted.ToArray(); } }
            }

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                var status = Status;
                var body = await request.Content.ReadAsByteArrayAsync()
                    .ConfigureAwait(false);
                lock (_lock)
                {
                    _count++;
                    if (status == HttpStatusCode.OK)
                    {
                        _accepted.AddRange(ClientIps(body));
                    }
                }
                return new HttpResponseMessage(status)
                {
                    Content = new StringContent("")
                };
            }

            private static IEnumerable<string> ClientIps(byte[] body)
            {
                using (var input = new MemoryStream(body))
                using (var gzip = new GZipStream(
                    input, CompressionMode.Decompress))
                using (var reader = new StreamReader(gzip))
                {
                    return System.Text.RegularExpressions.Regex.Matches(
                            reader.ReadToEnd(),
                            "<ClientIP>([^<]*)</ClientIP>")
                        .Cast<System.Text.RegularExpressions.Match>()
                        .Select(m => m.Groups[1].Value)
                        .ToList();
                }
            }
        }

        /// <summary>
        /// A clock that moves only when a test moves it, and the waits an
        /// element makes on it. A wait ends when the test ends it or the
        /// element closes, never because time passed.
        /// </summary>
        private class PauseClock
        {
            private readonly object _lock = new object();
            private readonly List<TimeSpan> _waits = new List<TimeSpan>();
            private TimeSpan _now = TimeSpan.FromHours(1);
            private TaskCompletionSource<bool> _waiting;

            public TimeSpan Now { get { lock (_lock) { return _now; } } }

            /// <summary>
            /// How long each wait asked for, oldest first.
            /// </summary>
            public TimeSpan[] Waits
            {
                get { lock (_lock) { return _waits.ToArray(); } }
            }

            public Task WaitAsync(TimeSpan delay, CancellationToken cancel)
            {
                var waiting = new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                lock (_lock)
                {
                    _waits.Add(delay);
                    _waiting = waiting;
                }
                cancel.Register(() => waiting.TrySetCanceled(cancel));
                return waiting.Task;
            }

            /// <summary>
            /// Moves the clock on and ends the wait in progress.
            /// </summary>
            public void Advance(TimeSpan by)
            {
                TaskCompletionSource<bool> waiting;
                lock (_lock)
                {
                    _now += by;
                    waiting = _waiting;
                }
                waiting?.TrySetResult(true);
            }
        }

        /// <summary>
        /// The element a user builds, with its pauses on the test's clock.
        /// Disposal has no time bound, so what it does cannot depend on
        /// how fast the machine is.
        /// </summary>
        private class ClockedElement : ShareUsageElement
        {
            private readonly PauseClock _clock;

            public ClockedElement(
                ILogger<ShareUsageElement> logger,
                HttpClient httpClient,
                PauseClock clock,
                int maximumQueueSize,
                int failuresToEnterRecovery,
                double initialDelaySeconds,
                double maxDelaySeconds)
                : base(logger, httpClient, 1, 1, maximumQueueSize, 100, 100,
                      1, false, "http://localhost/usage",
                      new List<string>(), new List<string>(),
                      new List<KeyValuePair<string, string>>(),
                      Engines.Constants.DEFAULT_ASP_COOKIE_NAME, null, false,
                      failuresToEnterRecovery: failuresToEnterRecovery,
                      failuresWindowSeconds: 100,
                      initialRecoveryDelaySeconds: initialDelaySeconds,
                      maxRecoveryDelaySeconds: maxDelaySeconds,
                      recoveryMultiplier: 2)
            {
                _clock = clock;
            }

            internal override TimeSpan ClockNow => _clock.Now;

            internal override Task DelayAsync(
                TimeSpan delay, CancellationToken cancel) =>
                _clock.WaitAsync(delay, cancel);

            internal override int DisposeTimeoutMilliseconds =>
                Timeout.Infinite;
        }

        private RecordingHandler _handler;
        private PauseClock _clock;
        private TestLoggerFactory _loggerFactory;
        private ShareUsageElement _element;
        private int _requests;

        [TestInitialize]
        public void Init()
        {
            _handler = new RecordingHandler();
            _clock = new PauseClock();
            _loggerFactory = new TestLoggerFactory();
            _requests = 0;
        }

        /// <summary>
        /// Closes the element. One that waits for its pause to end fails
        /// the test, and has the pause ended so that the run goes on.
        /// </summary>
        [TestCleanup]
        public void Cleanup()
        {
            if (_element == null)
            {
                return;
            }
            var close = Task.Factory.StartNew(
                _element.Dispose, TaskCreationOptions.LongRunning);
            if (close.Wait(WaitLimit) == false)
            {
                _handler.Status = HttpStatusCode.OK;
                _clock.Advance(TimeSpan.FromDays(1));
                Assert.Fail("Closing waited for the pause to end.");
            }
        }

        /// <summary>
        /// Builds the element the way a user does, sending each entry on
        /// its own. The failures window is long enough that every failure
        /// in a test counts.
        /// </summary>
        private ShareUsageElement Build(
            int failuresToEnterRecovery,
            double initialDelaySeconds,
            double maxDelaySeconds,
            int maximumQueueSize = 100)
        {
            var element = new ShareUsageBuilder(
                    _loggerFactory,
                    new HttpClient(_handler))
                .SetMinimumEntriesPerMessage(1)
                .SetMaximumQueueSize(maximumQueueSize)
                .SetFailuresToEnterRecovery(failuresToEnterRecovery)
                .SetFailuresWindowSeconds(100)
                .SetInitialRecoveryDelaySeconds(initialDelaySeconds)
                .SetMaxRecoveryDelaySeconds(maxDelaySeconds)
                .SetRecoveryMultiplier(2)
                .SetShareUsageUrl("http://localhost/usage")
                .Build();
            return InPipeline(element);
        }

        /// <summary>
        /// Builds the same element with its pauses on the test's clock.
        /// </summary>
        private ShareUsageElement BuildOnClock(
            int failuresToEnterRecovery,
            double initialDelaySeconds,
            double maxDelaySeconds,
            int maximumQueueSize = 100)
        {
            return InPipeline(new ClockedElement(
                _loggerFactory.CreateLogger<ShareUsageElement>(),
                new HttpClient(_handler),
                _clock,
                maximumQueueSize,
                failuresToEnterRecovery,
                initialDelaySeconds,
                maxDelaySeconds));
        }

        private static ShareUsageElement InPipeline(ShareUsageElement element)
        {
            var pipeline = new Mock<IPipeline>();
            pipeline.Setup(p => p.FlowElements).Returns(
                new ReadOnlyCollection<IFlowElement>(
                    new List<IFlowElement>()));
            element.AddPipeline(pipeline.Object);
            return element;
        }

        /// <summary>
        /// Waits until the element has started a number of waits, and
        /// checks how long the last one is.
        /// </summary>
        private void AssertWaits(int count, TimeSpan expected)
        {
            WaitFor(() => _clock.Waits.Length >= count,
                $"The element did not start wait {count}.");
            var waits = _clock.Waits;
            Assert.AreEqual(count, waits.Length,
                "More waits were made than expected.");
            Assert.AreEqual(expected, waits[count - 1],
                $"Wait {count} was not as long as expected.");
        }

        /// <summary>
        /// Processes a request whose evidence no other request has, so
        /// the element shares it, and returns its client IP.
        /// </summary>
        private string Process()
        {
            var number = _requests++;
            var ip = $"10.0.{number / 250}.{number % 250 + 1}";
            var data = MockFlowData.CreateFromEvidence(
                new Dictionary<string, object>()
                {
                    { Core.Constants.EVIDENCE_CLIENTIP_KEY, ip },
                    {
                        Core.Constants.EVIDENCE_HTTPHEADER_PREFIX +
                            Core.Constants.EVIDENCE_SEPERATOR +
                            "user-agent",
                        $"Test agent {ip}"
                    },
                },
                true);
            _element.Process(data.Object);
            return ip;
        }

        private static void WaitFor(Func<bool> condition, string message)
        {
            var timer = Stopwatch.StartNew();
            while (condition() == false)
            {
                if (timer.Elapsed > WaitLimit)
                {
                    Assert.Fail(message);
                }
                Thread.Sleep(20);
            }
        }

        /// <summary>
        /// Two failed sends pause sending. Nothing is sent during the
        /// pause, the evidence processed during it is queued, and all of
        /// it is sent once the pause ends and the service answers, with
        /// no more requests processed to start the sending.
        /// </summary>
        [TestMethod]
        public void ShareUsageElement_BackOff_PausesThenDrainsQueue()
        {
            var pause = TimeSpan.FromSeconds(3);
            var tick = TimeSpan.FromTicks(1);
            _element = BuildOnClock(2, 3, 3);

            Process();
            WaitFor(() => _handler.Count == 1 && _element.IsRunning == false,
                "The first send was not made.");
            Process();
            WaitFor(() => _handler.Count == 2 && _element.IsRunning == false,
                "The second send was not made.");
            _handler.Status = HttpStatusCode.OK;

            var queued = Enumerable.Range(0, 5).Select(i => Process()).ToList();
            AssertWaits(1, pause);

            // A wait that ends too soon is followed by one for what is
            // left of the pause, and not by a send.
            _clock.Advance(pause - tick);
            AssertWaits(2, tick);
            Assert.AreEqual(2, _handler.Count,
                "Sends were made during the pause that two failed sends " +
                "should have started.");

            _clock.Advance(tick);
            WaitFor(() => queued.All(ip => _handler.Accepted.Contains(ip)),
                "The evidence processed during the pause was not all sent " +
                "once the pause ended. Sent: " +
                string.Join(", ", _handler.Accepted));
            AssertWaits(2, tick);
        }

        /// <summary>
        /// A pause, and a pause lengthened, are logged as warnings giving
        /// the delay, and sending again is logged as information.
        /// </summary>
        [TestMethod]
        public void ShareUsageElement_BackOff_PausesAndResumeLogged()
        {
            _element = Build(1, 0.5, 1.0);

            Process();
            WaitFor(() => _handler.Count == 1 && _element.IsRunning == false,
                "The first send was not made.");
            Process();
            WaitFor(() => _handler.Count == 2 && _element.IsRunning == false,
                "The send after the first pause was not made.");
            _handler.Status = HttpStatusCode.OK;
            Process();
            WaitFor(() => Logged(l => l.InfoEntries).Any(
                    i => i.StartsWith("Usage sharing resumed")),
                "Sending again was not logged as information.");

            var warnings = Logged(l => l.WarningEntries).ToList();
            Assert.IsTrue(
                warnings.Any(w => w.StartsWith("Usage sharing paused for 0.5 seconds")),
                "The pause was not logged with its delay. Warnings: " +
                string.Join(" | ", warnings));
            Assert.IsTrue(
                warnings.Any(w => w.StartsWith("Usage sharing paused for 1 seconds")),
                "The lengthened pause was not logged with its delay. " +
                "Warnings: " + string.Join(" | ", warnings));
        }

        private IEnumerable<string> Logged(
            Func<TestLogger, IEnumerable<string>> entries)
        {
            return _loggerFactory.Loggers.SelectMany(entries).ToList();
        }

        /// <summary>
        /// Each failed send after a pause multiplies the delay, and the
        /// delay stops growing at the maximum.
        /// </summary>
        [TestMethod]
        public void ShareUsageElement_BackOff_DelayGrowsToMaximum()
        {
            _element = BuildOnClock(1, 0.5, 2.0);
            Process();
            WaitFor(() => _handler.Count == 1 && _element.IsRunning == false,
                "The first send was not made.");
            for (int i = 0; i < 10; i++)
            {
                Process();
            }

            var expected = new[] { 0.5, 1, 2, 2 };
            for (int i = 0; i < expected.Length; i++)
            {
                var pause = TimeSpan.FromSeconds(expected[i]);
                AssertWaits(i + 1, pause);
                Assert.AreEqual(i + 1, _handler.Count,
                    "Each pause should follow one failed send.");
                _clock.Advance(pause);
            }
        }

        /// <summary>
        /// Closing while paused does not wait for the pause to end, and
        /// sends nothing.
        /// </summary>
        [TestMethod]
        public void ShareUsageElement_BackOff_CloseWhilePausedDoesNotWaitOrSend()
        {
            _element = BuildOnClock(1, 60, 60);
            Process();
            WaitFor(() => _handler.Count == 1 && _element.IsRunning == false,
                "The first send was not made.");
            Process();
            Process();
            AssertWaits(1, TimeSpan.FromSeconds(60));

            // Nothing ends the pause but closing, so an element that
            // waited for it would not close.
            var close = new Thread(_element.Dispose) { IsBackground = true };
            close.Start();

            Assert.IsTrue(close.Join(WaitLimit),
                "Closing waited for the pause to end.");
            Assert.AreEqual(1, _handler.Count,
                "A send was made during the pause or when closing.");
        }

        /// <summary>
        /// When the queue fills during a pause, new evidence is dropped
        /// and what was queued first is sent once sending resumes. No
        /// warning is logged for each entry dropped.
        /// </summary>
        [TestMethod]
        public void ShareUsageElement_BackOff_FullQueueDropsNewEvidence()
        {
            _element = BuildOnClock(1, 2, 2, 4);
            Process();
            WaitFor(() => _handler.Count == 1 && _element.IsRunning == false,
                "The first send was not made.");

            var kept = Enumerable.Range(0, 4).Select(i => Process()).ToList();
            var dropped = Enumerable.Range(0, 6).Select(i => Process()).ToList();
            AssertWaits(1, TimeSpan.FromSeconds(2));
            _handler.Status = HttpStatusCode.OK;
            _clock.Advance(TimeSpan.FromSeconds(2));

            WaitFor(() => kept.All(ip => _handler.Accepted.Contains(ip)),
                "The evidence queued during the pause was not all sent. " +
                "Sent: " + string.Join(", ", _handler.Accepted));
            WaitFor(() => _element.IsRunning == false,
                "Sending did not end once the queue was empty.");
            Assert.IsFalse(
                dropped.Any(ip => _handler.Accepted.Contains(ip)),
                "Evidence processed when the queue was full was sent.");
            _loggerFactory.AssertMaxWarnings(3);
        }

        /// <summary>
        /// Evidence discarded because the queue is full is logged, but not
        /// with a message for each entry discarded.
        /// </summary>
        [TestMethod]
        public void ShareUsageElement_FullQueue_LogsWithoutAMessagePerEntry()
        {
            _element = BuildOnClock(1, 2, 2, 4);
            Process();
            WaitFor(() => _handler.Count == 1 && _element.IsRunning == false,
                "The first send was not made.");

            foreach (var i in Enumerable.Range(0, 14))
            {
                Process();
            }

            var full = _loggerFactory.Loggers
                .SelectMany(l => l.WarningEntries)
                .Where(w => w.Contains("full"))
                .ToList();
            Assert.IsGreaterThanOrEqualTo(1, full.Count,
                "Discarding evidence was not logged.");
            Assert.IsLessThan(6, full.Count,
                "A message was logged for each entry discarded.");
        }

        /// <summary>
        /// Closing sends the queue a message at a time, and a send that
        /// fails and starts a pause ends it. The entries still queued are
        /// logged and not sent.
        /// </summary>
        [TestMethod]
        public void ShareUsageElement_BackOff_CloseStopsWhenASendStartsAPause()
        {
            var element = new QueueOpenElement(
                _loggerFactory.CreateLogger<ShareUsageBase>(),
                new HttpClient(_handler));
            _element = element;
            foreach (var i in Enumerable.Range(1, 7))
            {
                element.Enqueue($"10.4.0.{i}");
            }

            element.Dispose();

            Assert.AreEqual(1, _handler.Count,
                "A send was made after a failed send started a pause.");
            var notSent = _loggerFactory.Loggers
                .SelectMany(l => l.Entries)
                .Where(e => e.Key == LogLevel.Information &&
                    e.Value.Contains("paused"))
                .Select(e => e.Value)
                .ToList();
            Assert.AreEqual(1, notSent.Count,
                "Expected one message that entries were not sent while " +
                "paused.");
            StringAssert.StartsWith(notSent[0], "3 ",
                "The message should count the 3 entries left after the " +
                "first message of 4.");
        }

        /// <summary>
        /// Opens the queue, so a test can fill it with more than one
        /// message without a send starting. A message holds at most 4
        /// entries, and one failed send pauses sending for 60 seconds.
        /// Disposal has no time bound, so what it sends does not depend on
        /// how fast the machine is.
        /// </summary>
        private class QueueOpenElement : ShareUsageElement
        {
            public QueueOpenElement(
                ILogger<ShareUsageBase> logger,
                HttpClient httpClient)
                : base(logger, httpClient, 1, 2, 100, 100, 100, 1, false,
                      "http://localhost/usage", new List<string>(),
                      new List<string>(),
                      new List<KeyValuePair<string, string>>(),
                      Engines.Constants.DEFAULT_ASP_COOKIE_NAME, null, false,
                      failuresToEnterRecovery: 1,
                      failuresWindowSeconds: 100,
                      initialRecoveryDelaySeconds: 60,
                      maxRecoveryDelaySeconds: 60,
                      recoveryMultiplier: 2)
            {
            }

            internal override int DisposeTimeoutMilliseconds =>
                Timeout.Infinite;

            public void Enqueue(string clientIp) =>
                EvidenceCollection.Add(
                    new ShareUsageData() { ClientIP = clientIp });
        }
    }
}
