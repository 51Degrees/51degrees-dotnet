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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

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
        /// <see cref="HIDDEN"/>, whichever of its characters are encoded for
        /// a form, a URL, or JSON, and in any letter case, as
        /// <see cref="TextReading"/> finds it. Each is looked for in the
        /// text as it came. The License Keys' places are found first, and a
        /// match of another value that overlaps one is left out.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="keys">
        /// The License Keys to hide. Null and empty values are ignored.
        /// </param>
        /// <param name="others">The other values to hide, or null.</param>
        /// <returns>The text with the values replaced.</returns>
        public static string Hide(
            string text,
            IReadOnlyList<string> keys,
            IReadOnlyList<string> others = null)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }
            return TextReading.Replace(text, keys, others, HIDDEN);
        }

        /// <summary>
        /// The JSON with each License Key replaced by <see cref="HIDDEN"/>
        /// in every string in it, member names included, and a number that
        /// is a key replaced by <see cref="HIDDEN"/> as a string. JSON
        /// without a key is returned as it came.
        /// </summary>
        /// <param name="json">The JSON.</param>
        /// <param name="keys">The License Keys to hide.</param>
        /// <param name="inReasons">
        /// Other values, hidden only in the reason a Property has no value,
        /// or null.
        /// </param>
        /// <param name="keysInReasons">
        /// The License Keys to hide in such a reason, or null for the same
        /// ones as everywhere else.
        /// </param>
        /// <returns>The JSON with the values replaced.</returns>
        public static string HideInJson(
            string json,
            IReadOnlyList<string> keys,
            IReadOnlyList<string> inReasons = null,
            IReadOnlyList<string> keysInReasons = null) =>
            string.IsNullOrEmpty(json)
                ? json
                : TextReading.ReplaceInJson(
                    json, keys, HIDDEN, inReasons, keysInReasons);

        /// <summary>
        /// Hides each value in text that can hold <see cref="HIDDEN"/> in
        /// place of a value already, which is not searched again.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="keys">The License Keys to hide.</param>
        /// <param name="others">The other values to hide, or null.</param>
        /// <returns>The text with the values replaced.</returns>
        internal static string HideAgain(
            string text,
            IReadOnlyList<string> keys,
            IReadOnlyList<string> others) =>
            TextReading.Replace(
                text, keys.Concat(new[] { HIDDEN }).ToList(), others, HIDDEN);

        /// <summary>
        /// Hides each value in the message of an exception that did not come
        /// from this package, in place, so the caller gets the same object.
        /// Nothing else on it is read or changed. An exception whose message
        /// cannot be set is left as it is.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <param name="keys">The License Keys to hide.</param>
        /// <param name="others">The other values to hide, or null.</param>
        public static void HideIn(
            Exception exception,
            IReadOnlyList<string> keys,
            IReadOnlyList<string> others)
        {
#pragma warning disable CA1031 // The caller's exception is the one to see.
            try
            {
                if (MessageField?.GetValue(exception) is string message)
                {
                    // One exception can come from many calls.
                    var hidden = HideAgain(message, keys, others);
                    if (hidden != message)
                    {
                        MessageField.SetValue(exception, hidden);
                    }
                }
            }
            catch (Exception)
            {
                // The message stays as it is.
            }
#pragma warning restore CA1031
        }

        /// <summary>
        /// The message an exception was made with, which
        /// <see cref="Exception.Message"/> has no way to set.
        /// </summary>
        private static readonly FieldInfo MessageField =
            typeof(Exception).GetField(
                "_message", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>
        /// The values to hide for a License Key setting, being the whole
        /// setting and, where it has several keys joined with a comma, a
        /// vertical bar, or a semicolon, each key.
        /// </summary>
        /// <param name="setting">The setting, or null.</param>
        /// <returns>The values, none of them empty.</returns>
        public static IReadOnlyList<string> LicenseKeys(string setting) =>
            new[] { setting ?? string.Empty }
                .Concat((setting ?? string.Empty).Split(',', '|', ';'))
                .Select(k => k.Trim())
                .Where(k => k.Length > 0)
                .Distinct()
                .ToList();
    }
}
