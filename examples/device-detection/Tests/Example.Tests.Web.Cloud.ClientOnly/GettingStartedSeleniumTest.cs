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

using FiftyOne.DeviceDetection.Examples.Cloud.GettingStartedWeb.ClientOnly;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenQA.Selenium;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace FiftyOne.DeviceDetection.Example.Tests.Web.Cloud.ClientOnly
{
    public class GettingStartedSeleniumTest : GettingStartedSeleniumTestBase
    {
        /// <summary>
        /// Names the example as the application. ASP.NET Core looks for Razor
        /// pages in the application's assembly, which is the test host's
        /// unless it is named, and then every page of the example is a 404.
        /// </summary>
        private static readonly string[] ARGS =
        [
            "--applicationName",
            typeof(Program).Assembly.GetName().Name
        ];

        /// <summary>
        /// Where the cloud service's script keeps the high entropy values in
        /// session storage.
        /// </summary>
        private const string HIGH_ENTROPY_KEY =
            "fod_data_51D_GetHighEntropyValues";

        /// <summary>
        /// Starts the Program with the cancellation token provided, and the
        /// resource key the example reads from the environment.
        /// </summary>
        public GettingStartedSeleniumTest() : base(
            (t) => ExampleResourceKey.Serve(
                (stop) => Program.Run(ARGS, stop), t))
        {
        }

        /// <summary>
        /// The page's script comes straight from the cloud service. It
        /// doesn't write the high entropy values to a cookie, and keeps them
        /// in the browser's session storage.
        /// </summary>
        protected override string FindHighEntropyValues(
            IEnumerable<BiDiCookie> cookies)
        {
            return (string)((IJavaScriptExecutor)Driver).ExecuteScript(
                "return sessionStorage.getItem(arguments[0])",
                HIGH_ENTROPY_KEY);
        }

        /// <summary>
        /// Asks the cloud service for the page's script a second time, and
        /// fails if it writes the 51D_GetHighEntropyValues value or can't be
        /// read.
        /// </summary>
        protected override void AssertNoHighEntropyScript()
        {
            // One error or dropped connection says nothing about the example,
            // so the request, and only the request, is made once more. A
            // request that times out fails the test and isn't repeated.
            var script = ReadCloudScript(null, out var answers);
            if (script == null)
            {
                script = ReadCloudScript(answers, out var second);
                answers += $", then {second}";
            }
            Assert.IsNotNull(script,
                "The cloud service's script could not be read again to see " +
                $"if it collects the high entropy values: {answers}.");
            // The script writes the value as a cookie string of this form,
            // which the cloud service's code around it then stores.
            Assert.IsFalse(
                script.Contains("51D_GetHighEntropyValues="),
                "The cloud service's script collects the high entropy " +
                $"values, but session storage has no '{HIGH_ENTROPY_KEY}'.");
        }

        /// <summary>
        /// Requests the page's cloud service script, and writes the answer
        /// and the time it took for the build log. Fails the test if no answer
        /// comes within <see cref="SeleniumTestsBase.TEST_TIMEOUT"/>. The
        /// address holds the Resource Key, so it stays in the browser.
        /// </summary>
        /// <param name="earlier">
        /// The first attempt's answer, or null if this is the first.
        /// </param>
        /// <param name="answer">The status, or why there is none.</param>
        /// <returns>The script, or null if the request failed.</returns>
        private string ReadCloudScript(string earlier, out string answer)
        {
            var attempt = earlier == null ? 1 : 2;
            var timeouts = Driver.Manage().Timeouts();
            var originalTimeout = timeouts.AsynchronousJavaScript;
            string script = null;
            var timedOut = false;
            var timer = new Stopwatch();
            try
            {
                timeouts.AsynchronousJavaScript = TEST_TIMEOUT;
                timer.Start();
                var result = (Dictionary<string, object>)
                    ((IJavaScriptExecutor)Driver).ExecuteAsyncScript(@"
                        var done = arguments[arguments.length - 1];
                        var tag = document.querySelector(
                            'script[src*=""/api/v4/""][src$="".js""]');
                        if (!tag) {
                            done(null);
                            return;
                        }
                        fetch(tag.src).then(response =>
                            response.text().then(text => done({
                                text: response.ok ? text : null,
                                answer: 'status ' + response.status })))
                            .catch(() => done({
                                text: null, answer: 'the request failed' }));");
                timer.Stop();
                Assert.IsNotNull(result,
                    "The page has no script tag for the cloud service.");
                answer = (string)result["answer"];
                script = (string)result["text"];
            }
            catch (WebDriverTimeoutException)
            {
                timer.Stop();
                timedOut = true;
                answer = "no answer";
            }
            finally
            {
                timeouts.AsynchronousJavaScript = originalTimeout;
            }
            Console.WriteLine(
                $"Build log: {GetType().Name}, the cloud service's script, " +
                $"attempt {attempt}: {answer}, " +
                $"{timer.ElapsedMilliseconds} ms.");
            Assert.IsFalse(timedOut,
                "The cloud service didn't answer when asked for its script " +
                $"again. Attempt {attempt} waited " +
                $"{timer.Elapsed.TotalSeconds:0.0} seconds" +
                (earlier == null ? "." : $", after {earlier} on attempt 1."));
            return script;
        }
    }
}
