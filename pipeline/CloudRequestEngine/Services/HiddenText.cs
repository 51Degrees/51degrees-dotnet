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

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

namespace FiftyOne.Pipeline.CloudRequestEngine.Services
{
    /// <summary>
    /// Replaces values that no log entry or error message may hold, in
    /// whole or in part, being the License Key, a sealed Human Confidence
    /// result, a transaction and a page id.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#what-a-package-never-exposes">Specification</see>
    /// </summary>
    internal static class HiddenText
    {
        /// <summary>
        /// What stands in for a value that is hidden.
        /// </summary>
        internal const string HIDDEN = "(hidden)";

        /// <summary>
        /// The text with each value replaced whole by
        /// <see cref="HIDDEN"/>, whether plain or encoded for a form, a
        /// URL or JSON, and in any letter case. Each is looked for in the
        /// text as it came, and matches that overlap or touch are replaced
        /// as one, so hiding one value cannot leave part of another.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="values">
        /// The values to hide. Null and empty values are ignored.
        /// </param>
        /// <returns>The text with the values replaced.</returns>
        public static string Hide(string text, IEnumerable<string> values)
        {
            if (string.IsNullOrEmpty(text) || values == null)
            {
                return text;
            }
            var forms = values
                .Where(v => string.IsNullOrEmpty(v) == false)
                .SelectMany(v => new[]
                {
                    v,
                    Uri.EscapeDataString(v),
                    WebUtility.UrlEncode(v),
                    JsonEscaped(v),
                })
                .Distinct(StringComparer.OrdinalIgnoreCase);
            var matches = forms
                .SelectMany(f => Matches(text, f))
                .OrderBy(m => m.Start);
            var result = new StringBuilder(text.Length);
            var end = -1;
            foreach (var match in matches)
            {
                if (match.Start > end)
                {
                    var from = Math.Max(end, 0);
                    result.Append(text, from, match.Start - from)
                        .Append(HIDDEN);
                }
                end = Math.Max(end, match.End);
            }
            return end < 0
                ? text
                : result.Append(text, end, text.Length - end).ToString();
        }

        /// <summary>
        /// The values to hide for a License Key setting, being the whole
        /// setting and, where it has several keys joined with a comma or a
        /// vertical bar, each key.
        /// </summary>
        /// <param name="setting">The setting, or null.</param>
        /// <returns>The values, none of them empty.</returns>
        public static IReadOnlyList<string> LicenseKeys(string setting) =>
            new[] { setting ?? string.Empty }
                .Concat((setting ?? string.Empty).Split(',', '|'))
                .Select(k => k.Trim())
                .Where(k => k.Length > 0)
                .Distinct()
                .ToList();

        /// <summary>
        /// Where the value is in the text, in any letter case, the matches
        /// that overlap included. A sealed result comes from the browser and
        /// can be any length, so no expression is made from a value, and the
        /// text is never gone back over after a part match, so no value can
        /// make this slow (the Knuth-Morris-Pratt search).
        /// </summary>
        private static IEnumerable<(int Start, int End)> Matches(
            string text, string value)
        {
            if (value.Length == 0 || value.Length > text.Length)
            {
                yield break;
            }
            // For each part match, the longest shorter one that ends at the
            // same place.
            var shorter = new int[value.Length];
            for (int i = 1, part = 0; i < value.Length; i++)
            {
                part = Next(value, shorter, part, value[i]);
                shorter[i] = part;
            }
            for (int i = 0, part = 0; i < text.Length; i++)
            {
                part = Next(value, shorter, part, text[i]);
                if (part == value.Length)
                {
                    yield return (i + 1 - part, i + 1);
                    part = shorter[part - 1];
                }
            }
        }

        /// <summary>
        /// How much of the value matches once the next character is read.
        /// </summary>
        private static int Next(string value, int[] shorter, int part, char next)
        {
            while (part > 0 && Same(value[part], next) == false)
            {
                part = shorter[part - 1];
            }
            return Same(value[part], next) ? part + 1 : part;
        }

        private static bool Same(char a, char b) =>
            a == b || char.ToUpperInvariant(a) == char.ToUpperInvariant(b);

        /// <summary>
        /// The value with the symbols some JSON writers escape written as a
        /// <c>\u</c> escape.
        /// </summary>
        private static string JsonEscaped(string value)
        {
            var result = new StringBuilder(value.Length);
            foreach (var c in value)
            {
                if ("+&<>'\"`".IndexOf(c) >= 0)
                {
                    result.Append("\\u").Append(((int)c).ToString(
                        "x4", CultureInfo.InvariantCulture));
                }
                else
                {
                    result.Append(c);
                }
            }
            return result.ToString();
        }
    }
}
