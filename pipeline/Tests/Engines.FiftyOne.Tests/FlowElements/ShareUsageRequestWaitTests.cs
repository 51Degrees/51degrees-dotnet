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
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using FiftyOne.Pipeline.Tests.Shared;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.Engines.FiftyOne.Tests.FlowElements
{
    /// <summary>
    /// A request does not wait for usage sharing. Each test but the last
    /// holds something up until the requests have finished, so a request
    /// that waited for it would not finish.
    /// <para>
    /// These cover a send that does not end, a send that keeps its locks, a
    /// full queue, and another request that stops part way. They do not see
    /// a wait that ends by itself, such as a sleep in the request's own
    /// path. The last test counts those, on Linux only. The overhead tests
    /// do not see one on any system, as they measure processor time.
    /// </para>
    /// <para>
    /// Two waits are in the code and are not tested. Requests take turns to
    /// check whether evidence was shared before, which is work in memory.
    /// When requests take the last places in the queue at the same moment,
    /// one can wait for a place for up to the add timeout.
    /// </para>
    /// </summary>
    [TestClass]
    public class ShareUsageRequestWaitTests
    {
        /// <summary>
        /// Only ends a test that hangs.
        /// </summary>
        private static readonly TimeSpan HangGuard = TimeSpan.FromMinutes(1);

        /// <summary>
        /// Something a test holds up until it says otherwise.
        /// </summary>
        private sealed class Gate
        {
            public ManualResetEventSlim Reached { get; } =
                new ManualResetEventSlim(false);

            public ManualResetEventSlim Open { get; } =
                new ManualResetEventSlim(false);

            public void Pass()
            {
                Reached.Set();
                Open.Wait();
            }
        }

        /// <summary>
        /// Keeps the thread that sends until the gate is open.
        /// </summary>
        private sealed class HeldHandler : HttpMessageHandler
        {
            private readonly Gate _gate;

            public HeldHandler(Gate gate)
            {
                _gate = gate;
            }

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                _gate.Pass();
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("")
                    });
            }
        }

        /// <summary>
        /// An element that sends each entry as soon as it can, and waits
        /// without end for a place in the queue, if it waits for one at all.
        /// Its sends look up the address of this machine by a gate, while
        /// they have the locks of the values that every message shares.
        /// </summary>
        private sealed class TestedElement : ShareUsageElement
        {
            private readonly HostAddressLookup _address;

            public TestedElement(
                ILogger<ShareUsageElement> logger,
                HttpClient httpClient,
                int maximumQueueSize,
                Gate address)
                : base(logger, httpClient, 1, 1, maximumQueueSize,
                      Timeout.Infinite, 100, 1, false,
                      "http://localhost/usage",
                      new List<string>(), new List<string>(),
                      new List<KeyValuePair<string, string>>(),
                      Engines.Constants.DEFAULT_ASP_COOKIE_NAME, null, false)
            {
                _address = new HostAddressLookup(() =>
                {
                    address.Pass();
                    return "192.0.2.1";
                });
            }

            public int Queued => EvidenceCollection.Count;

            internal override HostAddressLookup HostAddressSource => _address;

            internal override int HostAddressWaitMilliseconds =>
                Timeout.Infinite;
        }

        /// <summary>
        /// A value that is held at the gate when the request's thread reads
        /// it as text. The pipeline's log reads it as evidence is added, on
        /// the test's thread, which is let past.
        /// </summary>
        private sealed class HeldValue
        {
            private readonly Gate _gate;
            private readonly Thread _test = Thread.CurrentThread;

            public HeldValue(Gate gate)
            {
                _gate = gate;
            }

            public override string ToString()
            {
                if (Thread.CurrentThread != _test)
                {
                    _gate.Pass();
                }
                return "held";
            }
        }

        private Gate _send;
        private Gate _address;
        private Gate _value;
        private TestedElement _element;
        private IPipeline _pipeline;
        private int _requests;

        [TestInitialize]
        public void Init()
        {
            _send = new Gate();
            _address = new Gate();
            _value = new Gate();
            _requests = 0;
        }

        [TestCleanup]
        public void Cleanup()
        {
            _send.Open.Set();
            _address.Open.Set();
            _value.Open.Set();
            _pipeline?.Dispose();
        }

        private void Build(int maximumQueueSize)
        {
            var loggerFactory = new TestLoggerFactory();
            _element = new TestedElement(
                loggerFactory.CreateLogger<ShareUsageElement>(),
                new HttpClient(new HeldHandler(_send)),
                maximumQueueSize,
                _address);
            _pipeline = new PipelineBuilder(loggerFactory)
                .AddFlowElement(_element)
                .Build();
        }

        /// <summary>
        /// A request whose evidence no other request has, so that usage
        /// sharing does not leave it out.
        /// </summary>
        private IFlowData Request(object extra = null)
        {
            var data = _pipeline.CreateFlowData();
            data.AddEvidence("header.user-agent", $"agent {_requests++}");
            if (extra != null)
            {
                data.AddEvidence("header.extra", extra);
            }
            return data;
        }

        private static Thread Start(IFlowData request)
        {
            var thread = new Thread(() =>
            {
                using (request)
                {
                    request.Process();
                }
            }) { IsBackground = true };
            thread.Start();
            return thread;
        }

        private void AssertFinishes(int requests, string message)
        {
            for (int i = 0; i < requests; i++)
            {
                Assert.IsTrue(Start(Request()).Join(HangGuard), message);
            }
        }

        private static void AssertReached(Gate gate, string message)
        {
            Assert.IsTrue(gate.Reached.Wait(HangGuard), message);
        }

        /// <summary>
        /// Requests finish while a send waits for its reply, the one that
        /// started the send among them.
        /// </summary>
        [TestMethod]
        public void ShareUsage_SendHeld_RequestsFinish()
        {
            _address.Open.Set();
            Build(100);

            AssertFinishes(1, "The request that started a send waited for it.");
            AssertReached(_send, "No send was started.");
            AssertFinishes(5, "A request waited for the send in progress.");
        }

        /// <summary>
        /// Requests finish while a send that is writing its message has the
        /// locks it takes for that.
        /// </summary>
        [TestMethod]
        public void ShareUsage_MessageHeld_RequestsFinish()
        {
            Build(100);

            AssertFinishes(1, "The request that started a send waited for it.");
            AssertReached(_address, "No message was started.");
            AssertFinishes(5,
                "A request waited for the message being written.");
            Assert.IsFalse(_send.Reached.IsSet,
                "The message should not have been finished.");
        }

        /// <summary>
        /// Requests finish when the queue is full and nothing is taken from
        /// it. An element that waited for a place would wait without end.
        /// </summary>
        [TestMethod]
        public void ShareUsage_QueueFull_RequestsFinish()
        {
            const int size = 4;
            _address.Open.Set();
            Build(size);
            AssertFinishes(1, "The request that started a send waited for it.");
            AssertReached(_send, "No send was started.");

            AssertFinishes(size, "A request waited before the queue was full.");
            Assert.AreEqual(size, _element.Queued,
                "The queue should be full.");
            AssertFinishes(5, "A request waited for a place in the queue.");
            Assert.AreEqual(size, _element.Queued,
                "Nothing should have been taken from the queue.");
        }

        /// <summary>
        /// Requests finish while another request is held as its evidence is
        /// copied for sharing.
        /// </summary>
        [TestMethod]
        public void ShareUsage_RequestHeld_OtherRequestsFinish()
        {
            _address.Open.Set();
            _send.Open.Set();
            Build(100);

            var held = Start(Request(new HeldValue(_value)));
            AssertReached(_value, "The first request was not held.");
            AssertFinishes(5, "A request waited for another request.");
            Assert.IsTrue(held.IsAlive, "The first request was not held.");

            _value.Open.Set();
            Assert.IsTrue(held.Join(HangGuard),
                "The first request did not finish once it was let go.");
        }

        /// <summary>
        /// The thread of a request does not stop to wait, with places in the
        /// queue and without. A wait in the path of a request, however
        /// short, is counted once for each request. The few that are allowed
        /// are for the runtime's own work, such as collecting garbage. It does
        /// not run alongside other tests, because the garbage they make is
        /// collected in this process too, and this thread waits for that.
        /// </summary>
        [TestMethod]
        [DoNotParallelize]
        [OSCondition(OperatingSystems.Linux)]
        [DataRow(20000)]
        [DataRow(10)]
        public void ShareUsage_RequestThreadDoesNotWait(int maximumQueueSize)
        {
            const int requests = 10000;
            _address.Open.Set();
            Build(maximumQueueSize);
            AssertFinishes(1, "The request that started a send waited for it.");
            AssertReached(_send, "No send was started.");
            var data = Enumerable.Range(0, requests)
                .Select(i => Request()).ToList();

            var before = ThreadWaits.Count;
            foreach (var request in data)
            {
                request.Process();
            }
            var waits = ThreadWaits.Count - before;

            data.ForEach(request => request.Dispose());
            Console.WriteLine($"{waits} waits in {requests} requests");
            Assert.IsLessThan(requests / 10, waits,
                $"The thread waited {waits} times in {requests} requests.");
        }
    }
}
