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

using FiftyOne.Pipeline.CloudRequestEngine;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;

namespace FiftyOne.GeoLocation.Example.Tests
{
    /// <summary>
    /// What <see cref="CloudFailureReport"/> writes when an example fails.
    /// None of these tests calls the cloud service.
    /// </summary>
    [TestClass]
    public class CloudFailureReportTests
    {
        private const string ResourceKey = "TEST-RESOURCE-KEY-VALUE";
        private const string LicenseKey = "TEST-LICENSE-KEY-VALUE";

        /// <summary>
        /// A failure as the pipeline gives it: the cloud request engine's
        /// exception inside an AggregateException.
        /// </summary>
        private static Exception Failure(
            int status,
            Dictionary<string, string> headers)
        {
            return new AggregateException(new CloudRequestException(
                "Error returned from 51Degrees cloud service: <",
                status,
                headers));
        }

        /// <summary>
        /// Runs a failing example through the report, and gives what it
        /// wrote and what it threw.
        /// </summary>
        private static (string Written, Exception Thrown) RunFailing(
            Exception failure,
            params string[] keys)
        {
            var output = new StringWriter();
            var thrown = Assert.Throws<Exception>(() =>
                CloudFailureReport.Run(() => throw failure, keys, output));
            return (output.ToString(), thrown);
        }

        [TestMethod]
        public void TheStatusAndHeadersAreWritten_AndTheFailureGoesOn()
        {
            var failure = Failure(502, new Dictionary<string, string>
            {
                { "Content-Type", "application/json" },
                { "Server", "test" },
            });

            var (written, thrown) = RunFailing(failure, ResourceKey);

            Assert.AreSame(failure, thrown);
            StringAssert.Contains(written, "HTTP status 502");
            StringAssert.Contains(written, "Content-Type: application/json");
            StringAssert.Contains(written, "Server: test");
        }

        [TestMethod]
        public void AResourceKeyInAHeaderIsHidden()
        {
            var failure = Failure(500, new Dictionary<string, string>
            {
                { "Via", $"1.1 {ResourceKey}" },
            });

            var (written, _) = RunFailing(failure, ResourceKey);

            Assert.DoesNotContain(ResourceKey, written);
            StringAssert.Contains(written, "Via: 1.1 ***");
        }

        [TestMethod]
        public void AHeaderNotInTheListIsWrittenWithoutItsValue()
        {
            var failure = Failure(500, new Dictionary<string, string>
            {
                { "Set-Cookie", "session=abc123; Secure; HttpOnly" },
                { "Location", "https://example.com/next?signature=xyz789" },
                { "Server", "test" },
            });

            var (written, _) = RunFailing(failure, ResourceKey);

            StringAssert.Contains(written, "Set-Cookie: ***");
            StringAssert.Contains(written, "Location: ***");
            StringAssert.Contains(written, "Server: test");
            Assert.DoesNotContain("abc123", written);
            Assert.DoesNotContain("xyz789", written);
        }

        [TestMethod]
        public void ALicenseKeyInAHeaderIsHidden()
        {
            var failure = Failure(500, new Dictionary<string, string>
            {
                { "Server", $"license={LicenseKey}" },
                { $"X-{LicenseKey}", "in the name" },
            });

            var (written, _) = RunFailing(failure, ResourceKey, LicenseKey);

            Assert.DoesNotContain(LicenseKey, written);
            StringAssert.Contains(written, "Server: license=***");
            StringAssert.Contains(written, "X-***: ***");
        }

        [TestMethod]
        public void AKeyThatHoldsAnotherIsHiddenWhole()
        {
            var longer = ResourceKey + "TAIL";
            var failure = Failure(500, new Dictionary<string, string>
            {
                { "Server", longer },
            });

            var (written, _) = RunFailing(failure, ResourceKey, longer);

            Assert.DoesNotContain("TAIL", written);
            StringAssert.Contains(written, "Server: ***");
        }

        [TestMethod]
        public void NoHeadersIsSaid()
        {
            var (written, _) = RunFailing(Failure(503, null), ResourceKey);

            StringAssert.Contains(written, "HTTP status 503");
            StringAssert.Contains(written, "It gave no response headers.");
        }

        [TestMethod]
        public void AnotherFailureIsLeftAsItIs()
        {
            var failure = new InvalidOperationException("not the cloud");

            var (written, thrown) = RunFailing(failure, ResourceKey);

            Assert.AreSame(failure, thrown);
            Assert.AreEqual(string.Empty, written);
        }

        [TestMethod]
        public void ASuccessWritesNothing()
        {
            var output = new StringWriter();

            CloudFailureReport.Run(() => { }, new[] { ResourceKey }, output);

            Assert.AreEqual(string.Empty, output.ToString());
        }

        [TestMethod]
        public void TheEnvironmentsKeysAreThoseWithKeyInTheirName()
        {
            foreach (var value in CloudFailureReport.KeysInEnvironment())
            {
                Assert.IsNotNull(value);
            }
            // Every variable whose name has KEY in it is among them.
            var variables = Environment.GetEnvironmentVariables();
            var keys = new HashSet<string>(CloudFailureReport.KeysInEnvironment());
            foreach (var name in variables.Keys)
            {
                if (name is string text &&
                    text.IndexOf("key", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Assert.Contains((string)variables[name], keys, text);
                }
            }
        }
    }
}
