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
using System.Globalization;
using System.Text;

namespace FiftyOne.Pipeline.AgentSignature.Keys
{
    /// <summary>
    /// Text from a request or a remote server, as a log line carries it.
    /// </summary>
    internal static class LogText
    {
        /// <summary>
        /// The most characters of such text a log line carries.
        /// </summary>
        internal const int MAXIMUM_CHARACTERS = 200;

        /// <summary>
        /// The text cleaned and shortened. A character that does not print
        /// is written as an escape, and so is a quote mark. A backslash is
        /// written as two, and an escape is never cut. No more than
        /// <see cref="MAXIMUM_CHARACTERS"/> are kept, with '...' after them
        /// where there were more.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The text for the log.</returns>
        internal static string CleanQuoted(string text)
        {
            if (text == null)
            {
                return string.Empty;
            }
            var clean = new StringBuilder();
            var kept = 0;
            for (var i = 0; i < text.Length; i++)
            {
                var width = char.IsSurrogatePair(text, i) ? 2 : 1;
                var part = Written(text, i, width);
                i += width - 1;
                // A character of two chars that is written as it is counts
                // as the one character it is.
                var characters = part.Length == width ? 1 : part.Length;
                if (kept + characters > MAXIMUM_CHARACTERS)
                {
                    return clean.Append("...").ToString();
                }
                clean.Append(part);
                kept += characters;
            }
            return clean.ToString();
        }

        /// <summary>
        /// An exception's own message, cleaned in the same way, or the other
        /// text where reading the message throws.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <param name="unreadable">
        /// What to give where the message cannot be read.
        /// </param>
        /// <returns>The text for the log.</returns>
        internal static string CleanMessage(
            Exception exception,
            string unreadable =
                "an exception whose message could not be read")
        {
            try
            {
                return CleanQuoted(exception.Message);
            }
#pragma warning disable CA1031 // Do not catch general exception types
            catch (Exception)
#pragma warning restore CA1031
            {
                return unreadable;
            }
        }

        private static string Written(
            string text, int index, int width)
        {
            var character = text[index];
            if (character == '\\')
            {
                return @"\\";
            }
            if (Prints(text, index) && character != '\'')
            {
                return text.Substring(index, width);
            }
            if (width == 2)
            {
                return @"\U" + char.ConvertToUtf32(text, index)
                    .ToString("x8", CultureInfo.InvariantCulture);
            }
            return character < 0x100
                ? @"\x" + ((int)character).ToString(
                    "x2", CultureInfo.InvariantCulture)
                : @"\u" + ((int)character).ToString(
                    "x4", CultureInfo.InvariantCulture);
        }

        private static bool Prints(string text, int index)
        {
            if (text[index] == ' ')
            {
                return true;
            }
            switch (CharUnicodeInfo.GetUnicodeCategory(text, index))
            {
                case UnicodeCategory.Control:
                case UnicodeCategory.Format:
                case UnicodeCategory.Surrogate:
                case UnicodeCategory.PrivateUse:
                case UnicodeCategory.OtherNotAssigned:
                case UnicodeCategory.LineSeparator:
                case UnicodeCategory.ParagraphSeparator:
                case UnicodeCategory.SpaceSeparator:
                    return false;
                default:
                    return true;
            }
        }
    }
}
