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

using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.CloudRequestEngine.Tests;

/// <summary>
/// On Windows with .NET 5 or later the engine starts a request on the
/// calling thread, so it queues no work of its own to the thread pool while
/// that thread waits for the answer. Elsewhere it starts the request on a
/// thread-pool thread. The burst tests hold the thread pool to a few
/// threads and send requests to a handler that answers on the thread that
/// calls it, so the only use of the thread pool is the engine's own. The
/// other tests check that handlers, synchronization contexts and failures
/// are dealt with as they were.
/// </summary>
[TestClass]
[DoNotParallelize]
public class CloudRequestEngineThreadPoolTests
{
    /// <summary>
    /// The worker threads the thread pool is held to.
    /// </summary>
    private const int PoolThreads = 4;

    /// <summary>
    /// The requests sent at once, many more than the pool's threads.
    /// </summary>
    private const int Burst = 50;

    /// <summary>
    /// How long the handler takes to answer a data request.
    /// </summary>
    private const int AnswerMilliseconds = 5;

    /// <summary>
    /// The time a burst has to finish. The handler's own time for a burst
    /// is Burst x AnswerMilliseconds / PoolThreads, about 63 ms, and about
    /// three times that on Windows, where a 5 ms sleep takes about 15 ms.
    /// A regression waits until the limit, so a long limit costs nothing
    /// when the test passes and leaves a wide margin for a slow runner.
    /// </summary>
    private const int BurstLimitMilliseconds = 30000;

    /// <summary>
    /// How long the control waits for its burst. Its requests wait for
    /// thread-pool threads that are all busy waiting for them.
    /// </summary>
    private const int ControlMilliseconds = 5000;

    /// <summary>
    /// The engine's HttpClient timeout, long enough that a busy runner
    /// cannot turn a test's request into a timeout.
    /// </summary>
    private const int TimeoutSeconds = 60;

    /// <summary>
    /// The time requests still waiting after a burst have to finish once
    /// the thread pool is set back, before the next test starts.
    /// </summary>
    private const int RecoveryMilliseconds = 60000;

    public TestContext TestContext { get; set; }

    private readonly ILoggerFactory _loggerFactory = new LoggerFactory();

    /// <summary>
    /// A burst of Process calls on a thread pool held to a few threads
    /// finishes in about the handler's time.
    /// </summary>
    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void Process_BurstOnThrottledThreadPool_FinishesInAboutTheHandlerTime()
    {
        using var http = new HttpClient(new SlowCloud());
        using var pipeline = BuildPipeline(http);

        var burst = OnOwnThread(() => RunThrottledBurst(
            () => Process(pipeline), BurstLimitMilliseconds));

        TestContext.WriteLine(
            $"{Environment.Version}: {burst.Completed} of {Burst} Process " +
            $"calls on {PoolThreads} threads finished in " +
            $"{burst.Milliseconds} ms. {burst.Describe()}");
        Assert.IsEmpty(burst.Failures,
            string.Join(Environment.NewLine, burst.Failures));
        AssertPoolHeld(burst);
        Assert.IsTrue(burst.Finished,
            $"{burst.Completed} of {Burst} Process calls finished within " +
            $"{BurstLimitMilliseconds} ms on a thread pool of " +
            $"{PoolThreads} threads.");
        Assert.IsTrue(burst.Recovered);
        Assert.IsTrue(burst.Restored,
            "The thread pool's settings should have been put back.");
    }

    /// <summary>
    /// The control for the test above. Sends that each start a request on
    /// another thread-pool thread, behind the sends still to start, and
    /// wait for it do not finish the same burst. That shows the pool is
    /// held, so the burst test would fail if Process waited for work queued
    /// behind the burst. The test that the handler sees the request on the
    /// calling thread checks the engine's own route. The thread pool is
    /// held the same way on every system, so the control runs on all of
    /// them.
    /// </summary>
    [TestMethod]
    public void SendOnAnotherPoolThread_BurstOnThrottledThreadPool_DoesNotFinish()
    {
        using var http = new HttpClient(new SlowCloud());

        var burst = OnOwnThread(() => RunThrottledBurst(
            () => SendOnAnotherPoolThread(http), ControlMilliseconds));

        TestContext.WriteLine(
            $"{Environment.Version}: {burst.Completed} of {Burst} requests " +
            $"started on another thread finished within " +
            $"{ControlMilliseconds} ms. {burst.Describe()}");
        AssertPoolHeld(burst);
        Assert.IsGreaterThanOrEqualTo(1, burst.MostAtOnce,
            "No send started, so the control shows nothing.");
        Assert.IsFalse(burst.Finished,
            "The requests should wait for thread-pool threads that are " +
            "all busy waiting for them.");
        Assert.IsTrue(burst.Recovered,
            "Once the thread pool is set back the requests should finish.");
        Assert.IsTrue(burst.Restored,
            "The thread pool's settings should have been put back.");
    }

    /// <summary>
    /// A handler that only implements SendAsync, as a DelegatingHandler
    /// usually does, sees the request on the thread that called Process.
    /// </summary>
    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    public void Process_DelegatingHandler_SeesTheRequestOnTheCallingThread()
    {
        var handler = new RecordingHandler(new SlowCloud());
        using var http = new HttpClient(handler);
        using var pipeline = BuildPipeline(http);

        var thread = OnOwnThread(() =>
        {
            Process(pipeline);
            return Environment.CurrentManagedThreadId;
        });

        Assert.HasCount(1, handler.JsonThreads,
            "The handler should see the one data request.");
        Assert.AreEqual(thread, handler.JsonThreads.Single(),
            "The request should start on the thread that called Process.");
    }

    /// <summary>
    /// Other than on Windows, a handler that only implements SendAsync
    /// sees the request on a thread-pool thread.
    /// </summary>
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void Process_DelegatingHandler_SeesTheRequestOnAPoolThread()
    {
        var handler = new RecordingHandler(new SlowCloud());
        using var http = new HttpClient(handler);
        using var pipeline = BuildPipeline(http);

        OnOwnThread(() =>
        {
            Process(pipeline);
            return true;
        });

        Assert.HasCount(1, handler.JsonOnPoolThread,
            "The handler should see the one data request.");
        Assert.IsTrue(handler.JsonOnPoolThread.Single(),
            "The request should start on a thread-pool thread.");
    }

    /// <summary>
    /// A handler's continuations would be posted to the caller's
    /// synchronization context, which cannot run them while the caller
    /// waits for the response. Process removes the context while the
    /// request starts, finishes, and puts the context back.
    /// </summary>
    [TestMethod]
    public void Process_SynchronizationContextThatNeverRuns_Completes()
    {
        using var http = new HttpClient(new YieldingCloud());
        using var pipeline = BuildPipeline(http);
        var context = new NeverRunsContext();
        SynchronizationContext after = null;

        var completed = OnOwnThread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(context);
            Process(pipeline);
            after = SynchronizationContext.Current;
        }, BurstLimitMilliseconds);

        Assert.IsTrue(completed,
            "Process waited for a continuation posted to a context that " +
            "could not run it.");
        Assert.AreSame(context, after,
            "Process should put the caller's context back.");
    }

    /// <summary>
    /// A handler's continuations would be queued to the scheduler of the
    /// task that calls Process, which cannot run them while that task
    /// waits for the response. Process still completes.
    /// </summary>
    [TestMethod]
    public void Process_InsideTaskOnExclusiveScheduler_Completes()
    {
        using var http = new HttpClient(new YieldingCloud());
        using var pipeline = BuildPipeline(http);
        var schedulers = new ConcurrentExclusiveSchedulerPair();

        var task = Task.Factory.StartNew(
            () => Process(pipeline),
            CancellationToken.None,
            TaskCreationOptions.None,
            schedulers.ExclusiveScheduler);

        Assert.IsTrue(task.Wait(BurstLimitMilliseconds),
            "Process waited for a continuation queued to the scheduler of " +
            "the task that was waiting.");
    }

    /// <summary>
    /// SendAsync throws before it returns a task when the HttpClient has
    /// been disposed. That is a CloudRequestException holding an
    /// AggregateException with the cause, as any other failure to send is.
    /// </summary>
    [TestMethod]
    public void Process_DisposedHttpClient_ThrowsCloudRequestException()
    {
        var http = new HttpClient(new SlowCloud());
        using var pipeline = BuildPipeline(http);
        http.Dispose();

        var cause = ProcessAndGetCause(pipeline);

        Assert.IsInstanceOfType<ObjectDisposedException>(cause);
    }

    /// <summary>
    /// A connection closed without an answer is a CloudRequestException
    /// holding an AggregateException with the HttpRequestException.
    /// </summary>
    [TestMethod]
    public void Process_ConnectionClosedWithoutAnswer_ThrowsCloudRequestException()
    {
        using var cloud = new LocalCloud();
        using var http = new HttpClient();
        var engine = new CloudRequestEngineBuilder(_loggerFactory, http)
            .SetEndPoint(cloud.EndPoint)
            .SetResourceKey("resource_key")
            .SetTimeOutSeconds(TimeoutSeconds)
            .Build();
        using var pipeline = new PipelineBuilder(_loggerFactory)
            .AddFlowElement(engine)
            .Build();

        var cause = ProcessAndGetCause(pipeline);

        Assert.IsInstanceOfType<HttpRequestException>(cause);
    }

    private IPipeline BuildPipeline(HttpClient http)
    {
        var engine = new CloudRequestEngineBuilder(_loggerFactory, http)
            .SetResourceKey("resource_key")
            .SetTimeOutSeconds(TimeoutSeconds)
            .Build();
        return new PipelineBuilder(_loggerFactory)
            .AddFlowElement(engine)
            .Build();
    }

    private static void Process(IPipeline pipeline)
    {
        using var data = pipeline.CreateFlowData();
        data.AddEvidence("header.user-agent", "iPhone");
        data.Process();
    }

    /// <summary>
    /// Process, expecting the request to fail, and return the cause that
    /// the CloudRequestException holds in its AggregateException.
    /// </summary>
    private static Exception ProcessAndGetCause(IPipeline pipeline)
    {
        var exception = Assert.ThrowsExactly<AggregateException>(
            () => Process(pipeline));
        var cloudException = exception.InnerExceptions
            .OfType<CloudRequestException>()
            .Single();
        StringAssert.Contains(cloudException.Message,
            "Error waiting for response from the cloud service.");
        var inner = cloudException.InnerException as AggregateException;
        Assert.IsNotNull(inner,
            "The cause should be held in an AggregateException.");
        return inner.InnerExceptions.Single();
    }

    /// <summary>
    /// Start a data request on another thread-pool thread and wait for it.
    /// The request is queued from a thread outside the pool, which always
    /// puts it on the pool's shared queue, behind the sends still to start.
    /// Queued from a pool thread it can go on a queue that pool threads
    /// read before the shared queue, as .NET 10 does with this thread's
    /// own queue when this thread waits, and as .NET does where it sees
    /// more than 32 processors.
    /// </summary>
    private static void SendOnAnotherPoolThread(HttpClient http)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post, "http://localhost/api/v4/json");
        Task<HttpResponseMessage> task = null;
        var starter = new Thread(
            () => task = Task.Run(() => http.SendAsync(request)))
        { IsBackground = true };
        starter.Start();
        starter.Join();
        task.Wait();
        using var response = task.Result;
        _ = response.Content.ReadAsStringAsync().Result;
    }

    /// <summary>
    /// What happened to a burst.
    /// </summary>
    private sealed class BurstResult
    {
        public bool Finished;
        public int Completed;
        public long Milliseconds;
        public bool Recovered;
        public bool Restored;
        public List<Exception> Failures;

        /// <summary>
        /// The most sends that were running at once while the thread pool
        /// was held to PoolThreads threads.
        /// </summary>
        public int MostAtOnce;

        /// <summary>
        /// The thread pool's threads, busy or idle, when the wait for the
        /// burst ended.
        /// </summary>
        public int ThreadCount;

        public string Describe() =>
            $"At most {MostAtOnce} sends ran at once, and {ThreadCount} " +
            "thread-pool threads existed, busy or idle, when the wait ended.";
    }

    /// <summary>
    /// A burst only shows something if the thread pool ran no more sends
    /// at once than the threads it was held to.
    /// </summary>
    private static void AssertPoolHeld(BurstResult burst)
    {
        Assert.IsLessThanOrEqualTo(PoolThreads, burst.MostAtOnce,
            $"The thread pool ran {burst.MostAtOnce} sends at once while " +
            $"it was held to {PoolThreads} threads.");
    }

    /// <summary>
    /// Raise the highest value seen to the value given, if that is higher.
    /// </summary>
    private static void RaiseTo(ref int highest, int value)
    {
        var seen = Volatile.Read(ref highest);
        while (value > seen)
        {
            var was = Interlocked.CompareExchange(ref highest, value, seen);
            if (was == seen)
            {
                return;
            }
            seen = was;
        }
    }

    /// <summary>
    /// Run Burst sends at once on the thread pool while it is held to
    /// PoolThreads threads, and wait up to the time given for them. No send
    /// starts until all are queued, so work that a send puts on the pool's
    /// shared queue waits behind every send still to start, however fast
    /// the sends are queued. The pool is then set back, and any sends
    /// still waiting are given time to finish, so that nothing carries on
    /// into the next test.
    /// </summary>
    private static BurstResult RunThrottledBurst(
        Action send,
        int milliseconds)
    {
        var failures = new ConcurrentQueue<Exception>();
        // Neither is disposed if a send could still use it.
        var done = new CountdownEvent(Burst);
        var allQueued = new ManualResetEventSlim(false);
        var queued = 0;
        var running = 0;
        var mostAtOnce = 0;
        var result = new BurstResult();
        ThreadPool.GetMinThreads(out var minWorkers, out var minIo);
        ThreadPool.GetMaxThreads(out var maxWorkers, out var maxIo);
        try
        {
            Assert.IsTrue(ThreadPool.SetMinThreads(PoolThreads, minIo));
            Assert.IsTrue(ThreadPool.SetMaxThreads(PoolThreads, maxIo));
            for (var i = 0; i < Burst; i++)
            {
                ThreadPool.UnsafeQueueUserWorkItem(_ =>
                {
                    allQueued.Wait();
                    RaiseTo(ref mostAtOnce, Interlocked.Increment(ref running));
                    try
                    {
                        send();
                    }
                    catch (Exception ex)
                    {
                        failures.Enqueue(ex);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref running);
                        done.Signal();
                    }
                }, null);
                queued++;
            }
            allQueued.Set();
            var timer = Stopwatch.StartNew();
            result.Finished = done.Wait(milliseconds);
            result.Milliseconds = timer.ElapsedMilliseconds;
            result.Completed = Burst - done.CurrentCount;
            // Read before the thread pool is set back, after which the
            // sends still waiting can run on more threads.
            result.MostAtOnce = Volatile.Read(ref mostAtOnce);
            result.ThreadCount = ThreadPool.ThreadCount;
        }
        finally
        {
            // Lets any queued send go, even if queuing failed part way, and
            // counts the sends never queued as done.
            allQueued.Set();
            if (queued < Burst)
            {
                done.Signal(Burst - queued);
            }
            result.Restored =
                ThreadPool.SetMaxThreads(maxWorkers, maxIo) &&
                ThreadPool.SetMinThreads(minWorkers, minIo);
            result.Recovered = done.Wait(RecoveryMilliseconds);
            if (result.Recovered)
            {
                done.Dispose();
                allQueued.Dispose();
            }
        }
        result.Failures = failures.ToList();
        return result;
    }

    /// <summary>
    /// Run a function on a thread that is not from the thread pool, so it
    /// takes none of the pool's threads.
    /// </summary>
    private static T OnOwnThread<T>(Func<T> function)
    {
        T result = default;
        Exception failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = function();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        })
        { IsBackground = true };
        thread.Start();
        thread.Join();
        if (failure != null)
        {
            throw new AssertFailedException(failure.ToString(), failure);
        }
        return result;
    }

    /// <summary>
    /// Run an action on a thread that is not from the thread pool, and
    /// return whether it finished within the time given.
    /// </summary>
    private static bool OnOwnThread(Action action, int milliseconds)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        })
        { IsBackground = true };
        thread.Start();
        var finished = thread.Join(milliseconds);
        if (failure != null)
        {
            throw new AssertFailedException(failure.ToString(), failure);
        }
        return finished;
    }

    /// <summary>
    /// The answers to the engine's three requests.
    /// </summary>
    private static string Answer(string path)
    {
        if (path.EndsWith("evidencekeys", StringComparison.OrdinalIgnoreCase))
        {
            return "[\"header.user-agent\"]";
        }
        if (path.EndsWith("accessibleproperties",
            StringComparison.OrdinalIgnoreCase))
        {
            return "{\"Products\":{\"device\":{\"DataTier\":\"tier\"," +
                "\"Properties\":[{\"Name\":\"value\",\"Type\":\"String\"," +
                "\"Category\":\"Device\"}]}}}";
        }
        return "{\"device\":{\"value\":\"1\"}}";
    }

    private static bool IsData(HttpRequestMessage request) =>
        request.RequestUri.AbsolutePath.EndsWith(
            "json", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Answers the engine's requests on the thread that calls it, taking
    /// AnswerMilliseconds over a data request, so it needs no thread-pool
    /// thread of its own.
    /// </summary>
    private sealed class SlowCloud : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (IsData(request))
            {
                Thread.Sleep(AnswerMilliseconds);
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    Answer(request.RequestUri.AbsolutePath)),
            });
        }
    }

    /// <summary>
    /// Answers the engine's requests after yielding, so the answer
    /// continues on the caller's synchronization context if it has one.
    /// </summary>
    private sealed class YieldingCloud : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            await Task.Yield();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    Answer(request.RequestUri.AbsolutePath)),
            };
        }
    }

    /// <summary>
    /// A handler that overrides only SendAsync, and records the thread
    /// each data request starts on.
    /// </summary>
    private sealed class RecordingHandler : DelegatingHandler
    {
        public ConcurrentQueue<int> JsonThreads { get; } =
            new ConcurrentQueue<int>();

        public ConcurrentQueue<bool> JsonOnPoolThread { get; } =
            new ConcurrentQueue<bool>();

        public RecordingHandler(HttpMessageHandler inner) : base(inner) { }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (IsData(request))
            {
                JsonThreads.Enqueue(Environment.CurrentManagedThreadId);
                JsonOnPoolThread.Enqueue(
                    Thread.CurrentThread.IsThreadPoolThread);
            }
            return base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>
    /// A synchronization context whose thread never runs what is posted
    /// to it, as a context's own thread cannot while it waits.
    /// </summary>
    private sealed class NeverRunsContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object state) { }

        public override void Send(SendOrPostCallback d, object state) { }
    }

    /// <summary>
    /// An HTTP/1.1 server that answers the engine's discovery requests and
    /// closes the connection on a data request without answering. It runs
    /// on threads of its own, never the thread pool's.
    /// </summary>
    private sealed class LocalCloud : IDisposable
    {
        private static readonly byte[] HeaderEnd =
            Encoding.ASCII.GetBytes("\r\n\r\n");

        private readonly Socket _listener;
        private readonly ConcurrentBag<Socket> _sockets =
            new ConcurrentBag<Socket>();

        public LocalCloud()
        {
            _listener = new Socket(
                AddressFamily.InterNetwork,
                SocketType.Stream,
                ProtocolType.Tcp);
            _listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            _listener.Listen(16);
            new Thread(Accept) { IsBackground = true }.Start();
        }

        public string EndPoint =>
            $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndPoint).Port}/api/v4/";

        private void Accept()
        {
            while (true)
            {
                Socket socket;
                try
                {
                    socket = _listener.Accept();
                }
                catch (Exception ex)
                    when (ex is SocketException || ex is ObjectDisposedException)
                {
                    return;
                }
                _sockets.Add(socket);
                new Thread(() => Serve(socket)) { IsBackground = true }.Start();
            }
        }

        private static void Serve(Socket socket)
        {
            var buffer = new byte[16384];
            var received = new List<byte>();
            try
            {
                while (true)
                {
                    int end;
                    while ((end = IndexOf(received, HeaderEnd)) < 0)
                    {
                        if (Receive(socket, buffer, received) == false)
                        {
                            return;
                        }
                    }
                    var head = Encoding.ASCII.GetString(
                        received.GetRange(0, end).ToArray());
                    var lines = head.Split(
                        new[] { "\r\n" }, StringSplitOptions.None);
                    var length = lines
                        .Where(l => l.StartsWith("Content-Length:",
                            StringComparison.OrdinalIgnoreCase))
                        .Select(l => int.Parse(l.Substring(15).Trim()))
                        .FirstOrDefault();
                    var size = end + HeaderEnd.Length + length;
                    while (received.Count < size)
                    {
                        if (Receive(socket, buffer, received) == false)
                        {
                            return;
                        }
                    }
                    received.RemoveRange(0, size);
                    var path = lines[0].Split(' ')[1].Split('?')[0];
                    if (path.EndsWith("json", StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                    var body = Encoding.UTF8.GetBytes(Answer(path));
                    var header = Encoding.ASCII.GetBytes(
                        "HTTP/1.1 200 OK\r\n" +
                        "Content-Type: application/json; charset=utf-8\r\n" +
                        $"Content-Length: {body.Length}\r\n\r\n");
                    socket.Send(header.Concat(body).ToArray());
                }
            }
            catch (Exception ex)
                when (ex is SocketException || ex is ObjectDisposedException)
            {
                // The client or the test closed the connection.
            }
            finally
            {
                socket.Dispose();
            }
        }

        private static bool Receive(
            Socket socket,
            byte[] buffer,
            List<byte> received)
        {
            var count = socket.Receive(buffer);
            received.AddRange(buffer.Take(count));
            return count > 0;
        }

        private static int IndexOf(List<byte> bytes, byte[] pattern)
        {
            for (var i = 0; i + pattern.Length <= bytes.Count; i++)
            {
                var j = 0;
                while (j < pattern.Length && bytes[i + j] == pattern[j])
                {
                    j++;
                }
                if (j == pattern.Length)
                {
                    return i;
                }
            }
            return -1;
        }

        public void Dispose()
        {
            _listener.Dispose();
            foreach (var socket in _sockets)
            {
                socket.Dispose();
            }
        }
    }
}
