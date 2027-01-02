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
using System.Text.RegularExpressions;

namespace FiftyOne.Pipeline.CloudRequestEngine.Services
{
    /// <summary>
    /// Makes the strings of a cloud response readable where an escape is
    /// half of a character, such as <c>\ud83d</c> with no second half.
    /// </summary>
    internal static class JsonSurrogates
    {
        // One escape, which is a whole pair, half of a pair, or any other.
        private static readonly Regex Escape = new Regex(
            @"\\(?:u[dD][89abAB][0-9a-fA-F]{2}\\u[dD][c-fC-F][0-9a-fA-F]{2}|" +
            @"(?<half>u[dD][89a-fA-F][0-9a-fA-F]{2})|.)",
            RegexOptions.CultureInvariant | RegexOptions.Singleline);

        /// <summary>
        /// The JSON with U+FFFD, the replacement character, for each half of
        /// a character, or the same text where there is none.
        /// </summary>
        internal static string Replace(string json)
        {
            if (json == null ||
                json.IndexOf("\\ud", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return json;
            }
            return Escape.Replace(
                json, m => m.Groups["half"].Success ? "\\ufffd" : m.Value);
        }
    }
}
