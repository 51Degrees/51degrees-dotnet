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

using FiftyOne.Pipeline.AgentSignature.FlowElement;
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// A deployment with no outbound access answers every signed request
    /// Unverified, one request at a time, which reads as agents behaving
    /// oddly rather than as a deployment that cannot do the work. Where an
    /// address to check is configured the element fetches it once at start
    /// up and says in the log which it is.
    /// </summary>
    [TestClass]
    public class ReachabilityCheckTests
    {
        /// <summary>
        /// A deployment that cannot reach the keys gets one line saying so
        /// at the level an operator is watching, and the line names the
        /// address and what the request will report. The fetch has no line
        /// of its own.
        /// </summary>
        [TestMethod]
        public void UnreachableDirectoryIsReportedAsAnError()
        {
            var logger = new CapturingLoggerFactory();
            using (var handler = new FakeHttpHandler())
            using (var client = new HttpClient(handler, false))
            {
                // Nothing is registered at the address, so the fetch fails
                // the way it would with no outbound access at all.
                using (new AgentSignatureElementBuilder(logger)
                    .SetHttpClient(client)
                    .SetReachabilityCheckUrl(
                        Fixtures.SignatureAgentDirectoryUrl)
                    .Build())
                {
                    Assert.IsTrue(
                        WaitFor(() => logger.Errors.Count > 0),
                        "Expected an error in the log saying the key " +
                        "directory could not be reached at start up.");
                    Assert.IsTrue(
                        logger.Errors[0].Contains(
                            Fixtures.SignatureAgentDirectoryUrl),
                        "Expected the message to name the address that " +
                        "could not be reached, and it was '" +
                        logger.Errors[0] + "'.");
                    Assert.AreEqual(
                        0,
                        logger.Others.Count,
                        string.Join(" | ", logger.Others));
                }
            }
        }

        /// <summary>
        /// A deployment that can reach the keys says so once, at a level
        /// that does not shout, so the absence of the error means the
        /// check ran and passed rather than that nothing happened.
        /// </summary>
        [TestMethod]
        public void ReachableDirectoryIsReportedAsInformation()
        {
            var logger = new CapturingLoggerFactory();
            using (var handler = new FakeHttpHandler())
            using (var client = new HttpClient(handler, false))
            {
                handler.AddDirectory(
                    Fixtures.SignatureAgentDirectoryUrl,
                    RequestSigner.PublicPart(Fixtures.Ed25519Key()));
                using (new AgentSignatureElementBuilder(logger)
                    .SetHttpClient(client)
                    .SetReachabilityCheckUrl(
                        Fixtures.SignatureAgentDirectoryUrl)
                    .SetFetchTimeout(HangGuard)
                    .Build())
                {
                    Assert.IsTrue(
                        WaitFor(() => logger.SaysInInformation(
                            Fixtures.SignatureAgentDirectoryUrl)),
                        "Expected the log to say the key directory was " +
                        "reached at start up.");
                    Assert.AreEqual(
                        0,
                        logger.Errors.Count,
                        "Expected no error where the directory was " +
                        "reached, and the log held '" +
                        string.Join("', '", logger.Errors) + "'.");
                }
            }
        }

        /// <summary>
        /// Building the element does not wait for the check, and does not
        /// throw when the address cannot be reached at all. An element that
        /// reached the network whilst being built would stop a site
        /// starting when the network was down, which this repository fixed
        /// once already in issues 44 and 312.
        /// </summary>
        [TestMethod]
        public void BuildDoesNotWaitForOrFailOnTheCheck()
        {
            var logger = new CapturingLoggerFactory();
            using (var handler = new FakeHttpHandler())
            using (var client = new HttpClient(handler, false))
            {
                // The check is held on whichever thread makes it, so an
                // element that made it while being built would not be
                // built until the check is let go. Nothing is registered
                // at the address, so the check then fails.
                handler.HoldOnCallingThread(
                    Fixtures.SignatureAgentDirectoryUrl);
                AgentSignatureElement element = null;
                Exception error = null;
                var build = new Thread(() =>
                {
                    try
                    {
                        element = new AgentSignatureElementBuilder(logger)
                            .SetHttpClient(client)
                            .SetReachabilityCheckUrl(
                                Fixtures.SignatureAgentDirectoryUrl)
                            .SetFetchTimeout(HangGuard + HangGuard)
                            .Build();
                    }
                    catch (Exception e)
                    {
                        error = e;
                    }
                });
                build.IsBackground = true;
                build.Start();
                var built = build.Join(HangGuard);
                handler.Release();
                Assert.IsTrue(
                    build.Join(HangGuard),
                    "The build did not end once the check was let go.");
                using (element)
                {
                    Assert.IsNull(error, $"The build failed. {error}");
                    Assert.IsTrue(
                        built,
                        "Expected the element to be built while the check " +
                        "was held, and it was not built until the check " +
                        "was let go.");
                    Assert.IsTrue(
                        WaitFor(() => logger.Errors.Count > 0),
                        "Expected the check to fail once it was let go, " +
                        "which shows that it was made.");
                }
            }
        }

        /// <summary>
        /// No address configured means no check and no request, which is
        /// the default so that an element built by a customer reaches
        /// nothing it was not asked to.
        /// </summary>
        [TestMethod]
        public void NoCheckIsMadeByDefault()
        {
            var logger = new CapturingLoggerFactory();
            using (var handler = new FakeHttpHandler())
            using (var client = new HttpClient(handler, false))
            {
                using (var element = new AgentSignatureElementBuilder(logger)
                    .SetHttpClient(client)
                    .Build())
                {
                    Assert.IsNull(
                        element.ReachabilityCheck,
                        "Expected no check to be started where no address " +
                        "was configured.");
                    Assert.AreEqual(
                        0,
                        handler.CallCount,
                        "Expected no request at all where no address to " +
                        "check was configured.");
                }
            }
        }

        /// <summary>
        /// An element disposed whilst the check is still running says
        /// nothing about reachability, because that is an ordinary
        /// shutdown rather than a deployment that cannot fetch keys.
        /// </summary>
        /// <remarks>
        /// The failure this pins is quiet. The fetcher treats the
        /// cancellation and the disposed client a shutdown produces as
        /// network failures and hands back a failed entry rather than
        /// throwing, so the check completes normally into its failure
        /// branch instead of reaching its catch. Guarding only the catch
        /// therefore left an ordinary shutdown logging, at Error, that
        /// signature checking was switched off.
        /// </remarks>
        [TestMethod]
        public void DisposingWhilstTheCheckRunsRaisesNoAlarm()
        {
            var logger = new CapturingLoggerFactory();
            using (var handler = new FakeHttpHandler())
            {
                // The fetch is held, so it is still in flight when the
                // element is disposed underneath it.
                handler.Hold();
                var client = new HttpClient(handler, false);
                var element = new AgentSignatureElementBuilder(logger)
                    .SetHttpClient(client)
                    .SetReachabilityCheckUrl(
                        Fixtures.SignatureAgentDirectoryUrl)
                    .SetFetchTimeout(HangGuard + HangGuard)
                    .Build();
                Assert.IsTrue(
                    WaitFor(() => handler.CallCount > 0),
                    "Expected the check to start its fetch.");
                element.Dispose();
                client.Dispose();

                // The check has ended before its silence is judged, so this
                // fails when the guard is removed rather than passing on
                // timing.
                Assert.IsTrue(
                    element.ReachabilityCheck.Wait(HangGuard),
                    "Expected the check to end once the client was gone.");

                Assert.AreEqual(
                    0,
                    logger.Errors.Count,
                    "Expected an ordinary shutdown to say nothing about " +
                    "reachability, and it logged: " +
                    string.Join(" | ", logger.Errors));
            }
        }

        /// <summary>
        /// How long a test waits for a step before it reads as a hang.
        /// </summary>
        private static readonly TimeSpan HangGuard = TimeSpan.FromMinutes(1);

        private static bool WaitFor(Func<bool> condition) =>
            SpinWait.SpinUntil(condition, HangGuard);

        /// <summary>
        /// Keeps the lines written to the log so a test can read them.
        /// </summary>
        private sealed class CapturingLoggerFactory : ILoggerFactory
        {
            public IList<string> Errors { get; } = new List<string>();

            public IList<string> Information { get; } = new List<string>();

            /// <summary>
            /// The lines at any other level about a key directory.
            /// </summary>
            public IList<string> Others { get; } = new List<string>();

            public void AddProvider(ILoggerProvider provider)
            {
            }

            public ILogger CreateLogger(string categoryName)
            {
                return new CapturingLogger(this);
            }

            public void Dispose()
            {
            }

            /// <summary>
            /// True once an information line has the text. The element
            /// writes others that say it was created.
            /// </summary>
            public bool SaysInInformation(string text)
            {
                lock (this)
                {
                    return Information.Any(line => line.Contains(text));
                }
            }

            private sealed class CapturingLogger : ILogger
            {
                private readonly CapturingLoggerFactory _factory;

                public CapturingLogger(CapturingLoggerFactory factory)
                {
                    _factory = factory;
                }

                public IDisposable BeginScope<TState>(TState state)
                {
                    return null;
                }

                public bool IsEnabled(LogLevel logLevel)
                {
                    return true;
                }

                public void Log<TState>(
                    LogLevel logLevel,
                    EventId eventId,
                    TState state,
                    Exception exception,
                    Func<TState, Exception, string> formatter)
                {
                    var line = formatter(state, exception);
                    lock (_factory)
                    {
                        if (logLevel == LogLevel.Error)
                        {
                            _factory.Errors.Add(line);
                        }
                        else if (logLevel == LogLevel.Information)
                        {
                            _factory.Information.Add(line);
                        }
                        else if (line.Contains("key directory"))
                        {
                            _factory.Others.Add(line);
                        }
                    }
                }
            }
        }
    }
}
