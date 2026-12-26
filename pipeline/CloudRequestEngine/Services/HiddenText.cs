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
        /// URL or JSON, and in any letter case. The longest value goes
        /// first, so a shorter value that is part of a longer one cannot
        /// leave the rest of the longer one in the text. The values are
        /// searched for and never made into an expression, because a sealed
        /// result comes from the browser and can be any length.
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
                .Distinct()
                .OrderByDescending(f => f.Length);
            foreach (var form in forms)
            {
                text = Replace(text, form);
            }
            return text;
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
        /// The text with each occurrence of the form, in any letter case,
        /// replaced by <see cref="HIDDEN"/>.
        /// </summary>
        private static string Replace(string text, string form)
        {
            var found = text.IndexOf(form, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
            {
                return text;
            }
            var result = new StringBuilder(text.Length);
            var start = 0;
            while (found >= 0)
            {
                result.Append(text, start, found - start).Append(HIDDEN);
                start = found + form.Length;
                found = text.IndexOf(
                    form, start, StringComparison.OrdinalIgnoreCase);
            }
            return result.Append(text, start, text.Length - start).ToString();
        }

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
