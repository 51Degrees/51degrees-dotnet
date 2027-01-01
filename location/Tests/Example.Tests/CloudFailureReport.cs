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
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FiftyOne.GeoLocation.Example.Tests
{
    /// <summary>
    /// Runs an example that calls the cloud service, and when it fails with a
    /// <see cref="CloudRequestException"/>, writes the HTTP status and the
    /// response headers the exception holds before the failure goes on. The
    /// message alone doesn't say which status the service answered with.
    /// </summary>
    /// <remarks>
    /// Every key the test knows is replaced with "***" wherever it occurs in
    /// what is written, so the report writes none of them. Only the values of
    /// the headers in <see cref="Shown"/> are written. Any other header is
    /// written as its name and "***".
    /// </remarks>
    internal static class CloudFailureReport
    {
        /// <summary>
        /// What replaces a key in the output.
        /// </summary>
        internal const string Hidden = "***";

        /// <summary>
        /// The headers whose values are written, in any case.
        /// </summary>
        internal static readonly ISet<string> Shown = new HashSet<string>(
            new[]
            {
                "51D-Instance",
                "51D-Region",
                "51D-Version",
                "Cache-Control",
                "Content-Length",
                "Content-Type",
                "Cross-Origin-Resource-Policy",
                "Date",
                "ETag",
                "Retry-After",
                "Server",
                "Vary",
                "Via",
            },
            StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// A value shorter than this is not treated as a key, so that a
        /// short setting such as "true" doesn't hide every "true".
        /// </summary>
        private const int ShortestKey = 8;

        /// <summary>
        /// Runs <paramref name="run"/>. If it throws, writes the status and
        /// headers of each <see cref="CloudRequestException"/> in the
        /// exception to <paramref name="output"/>, with every one of
        /// <paramref name="keys"/> hidden, and throws the exception on.
        /// </summary>
        internal static void Run(
            Action run,
            IEnumerable<string> keys,
            TextWriter output)
        {
            try
            {
                run();
            }
            catch (Exception exception)
            {
                Write(exception, keys, output);
                throw;
            }
        }

        /// <summary>
        /// Runs <paramref name="run"/> as <see cref="Run(Action,
        /// IEnumerable{string}, TextWriter)"/> does, hiding
        /// <paramref name="resourceKey"/> and the value of every environment
        /// variable whose name has KEY in it, and writing to the console.
        /// </summary>
        internal static void Run(Action run, string resourceKey)
        {
            Run(run, KeysInEnvironment().Append(resourceKey), Console.Out);
        }

        /// <summary>
        /// The values of the environment variables whose names have KEY in
        /// them, in any case. A License Key or a Resource Key the build has
        /// is one of them.
        /// </summary>
        internal static IEnumerable<string> KeysInEnvironment()
        {
            var variables = Environment.GetEnvironmentVariables();
            foreach (var name in variables.Keys.OfType<string>())
            {
                if (name.IndexOf("KEY", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    variables[name] is string value)
                {
                    yield return value;
                }
            }
        }

        /// <summary>
        /// Writes the status and headers of each
        /// <see cref="CloudRequestException"/> in <paramref name="exception"/>
        /// and the exceptions inside it.
        /// </summary>
        internal static void Write(
            Exception exception,
            IEnumerable<string> keys,
            TextWriter output)
        {
            var hidden = keys
                .Where(k => k != null && k.Length >= ShortestKey)
                .Distinct()
                // The longest first, so a key that holds another is hidden
                // whole.
                .OrderByDescending(k => k.Length)
                .ToList();
            foreach (var cloud in All(exception).OfType<CloudRequestException>())
            {
                output.WriteLine(Hide(
                    $"The cloud service answered with HTTP status {cloud.HttpStatusCode}.",
                    hidden));
                var headers = cloud.ResponseHeaders;
                if (headers == null || headers.Count == 0)
                {
                    output.WriteLine("It gave no response headers.");
                    continue;
                }
                output.WriteLine("Its response headers:");
                foreach (var header in headers.OrderBy(h => h.Key, StringComparer.OrdinalIgnoreCase))
                {
                    var value = Shown.Contains(header.Key) ? header.Value : Hidden;
                    output.WriteLine(Hide($"  {header.Key}: {value}", hidden));
                }
            }
        }

        /// <summary>
        /// The exception and every exception inside it, once each.
        /// </summary>
        private static IEnumerable<Exception> All(Exception exception)
        {
            var seen = new HashSet<Exception>();
            var waiting = new Stack<Exception>();
            waiting.Push(exception);
            while (waiting.Count > 0)
            {
                var next = waiting.Pop();
                if (next == null || seen.Add(next) == false)
                {
                    continue;
                }
                yield return next;
                if (next is AggregateException aggregate)
                {
                    foreach (var inner in aggregate.InnerExceptions)
                    {
                        waiting.Push(inner);
                    }
                }
                waiting.Push(next.InnerException);
            }
        }

        private static string Hide(string text, IReadOnlyList<string> keys)
        {
            foreach (var key in keys)
            {
                text = text.Replace(key, Hidden, StringComparison.Ordinal);
            }
            return text;
        }
    }
}
