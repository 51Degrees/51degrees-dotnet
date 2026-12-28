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


using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenQA.Selenium;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.DeviceDetection.Example.Tests.Web.Cloud.ClientOnly
{
    /// <summary>
    /// Checks that the reset each test begins with survives a browser that
    /// stops answering for longer than Selenium's default command timeout,
    /// as the hosted Windows runners' browsers do. No web server is needed,
    /// so these tests run without a resource key.
    /// </summary>
    public class BrowserStallTest : SeleniumTestsBase
    {
        /// <summary>
        /// How long the page keeps the browser busy. Longer than the 60
        /// seconds Selenium allows a command by default, and than the
        /// longest stall measured on the runners, see
        /// <see cref="SeleniumTestsBase.COMMAND_TIMEOUT"/>.
        /// </summary>
        private static readonly TimeSpan STALL = TimeSpan.FromSeconds(70);

        public BrowserStallTest() : base(_ => Task.CompletedTask)
        {
        }

        [TestMethod]
        public void ResetBrowserState_BrowserStallsLongerThanTheDefault()
        {
            // The loop starts a second after the script returns, so the
            // driver has finished with the script, and the reset's first
            // command meets a page that answers nothing. The page can't be
            // asked whether the loop has started, because it doesn't
            // answer once it has, so the test waits for longer than the
            // delay.
            Driver.Navigate().GoToUrl("about:blank");
            ((IJavaScriptExecutor)Driver).ExecuteScript(
                "var stall = arguments[0];" +
                "setTimeout(function () {" +
                "  var end = Date.now() + stall;" +
                "  while (Date.now() < end) { }" +
                "}, 1000);",
                (long)STALL.TotalMilliseconds);
            Thread.Sleep(TimeSpan.FromSeconds(2));
            var waited = Stopwatch.StartNew();

            ResetBrowserState();

            // Shows the stall reached the reset, so the reset did not pass
            // only because the browser answered in time.
            Assert.IsTrue(
                waited.Elapsed > TimeSpan.FromSeconds(60),
                $"The reset took {waited.Elapsed.TotalSeconds:0} seconds, " +
                "so the browser did not stall for longer than the default.");
            Assert.AreEqual(
                "about:blank",
                Driver.Url,
                "The browser does not answer after the reset.");
        }
    }
}
