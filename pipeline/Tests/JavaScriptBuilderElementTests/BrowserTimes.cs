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

using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;
using System.Diagnostics;

namespace FiftyOne.Pipeline.JavaScript.Tests
{
    /// <summary>
    /// Measures how long the browser tests wait for Chrome to start and for
    /// pages to load, and writes it to the build log once they have all run.
    /// A slow job then shows where its time went. It fails no test.
    /// </summary>
    [TestClass]
    public class BrowserTimes
    {
        private static readonly List<TimeSpan> _starts = new();
        private static readonly List<TimeSpan> _pageLoads = new();

        /// <summary>
        /// A start of Chrome that takes longer than this is written at once,
        /// because a job that is ended early never writes the totals.
        /// </summary>
        private static readonly TimeSpan SlowStart = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Starts Chrome with the options. A start that fails is measured as
        /// well.
        /// </summary>
        internal static ChromeDriver Start(ChromeOptions options)
        {
            var watch = Stopwatch.StartNew();
            try
            {
                return new TimedChromeDriver(options);
            }
            finally
            {
                Add(_starts, watch);
                if (watch.Elapsed > SlowStart)
                {
                    Console.WriteLine(FormattableString.Invariant(
                        $"Build log: JavaScript builder tests, a start of Chrome took {watch.Elapsed.TotalSeconds:0.0} s."));
                }
            }
        }

        [AssemblyCleanup]
        public static void WriteTimes()
        {
            Write("starts of Chrome", _starts);
            Write("page loads", _pageLoads);
        }

        private static void Add(List<TimeSpan> times, Stopwatch watch)
        {
            lock (times)
            {
                times.Add(watch.Elapsed);
            }
        }

        private static void Write(string what, List<TimeSpan> times)
        {
            lock (times)
            {
                if (times.Count > 0)
                {
                    var total = times.Sum(t => t.TotalSeconds);
                    var slowest = times.Max().TotalSeconds;
                    Console.WriteLine(FormattableString.Invariant(
                        $"Build log: JavaScript builder tests, {times.Count} {what} took {total:0.0} s, the slowest {slowest:0.0} s."));
                }
            }
        }

        /// <summary>
        /// A Chrome driver that measures each page it is told to load, those
        /// that time out as well.
        /// </summary>
        private sealed class TimedChromeDriver : ChromeDriver
        {
            public TimedChromeDriver(ChromeOptions options) : base(options)
            {
            }

            protected override async Task<Response> ExecuteAsync(
                string driverCommandToExecute,
                Dictionary<string, object> parameters)
            {
                if (driverCommandToExecute != DriverCommand.Get)
                {
                    return await base.ExecuteAsync(
                        driverCommandToExecute, parameters)
                        .ConfigureAwait(false);
                }
                var watch = Stopwatch.StartNew();
                try
                {
                    return await base.ExecuteAsync(
                        driverCommandToExecute, parameters)
                        .ConfigureAwait(false);
                }
                finally
                {
                    Add(_pageLoads, watch);
                }
            }
        }
    }
}
