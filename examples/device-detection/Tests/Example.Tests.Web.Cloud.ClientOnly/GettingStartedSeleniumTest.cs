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
using System.Collections.Generic;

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
        /// Reads the script the cloud service gave the page, which names the
        /// value it collects.
        /// </summary>
        protected override void AssertNoHighEntropyScript()
        {
            var script = (string)((IJavaScriptExecutor)Driver)
                .ExecuteAsyncScript(@"
                    var done = arguments[arguments.length - 1];
                    var source = document.querySelector(
                        'script[src*=""/api/v4/""]').src;
                    fetch(source)
                        .then(response => response.text())
                        .then(done, () => done(null));");
            Assert.IsNotNull(script,
                "The cloud service's script could not be read again.");
            Assert.IsFalse(
                script.Contains("51D_GetHighEntropyValues="),
                "The cloud service's script collects the high entropy " +
                $"values, but session storage has no '{HIGH_ENTROPY_KEY}'.");
        }
    }
}
