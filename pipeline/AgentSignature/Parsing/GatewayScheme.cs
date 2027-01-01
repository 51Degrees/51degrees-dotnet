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

using FiftyOne.Pipeline.AgentSignature.Verification;
using System;
using System.Collections.Generic;
using System.Text;

namespace FiftyOne.Pipeline.AgentSignature.Parsing
{
    /// <summary>
    /// Reads the scheme a gateway was called with from the headers it can
    /// say so in, being Forwarded, X-Origin-Proto and X-Forwarded-Proto.
    /// </summary>
    /// <remarks>
    /// Each method reads a value once, from start to end or from end to
    /// start, and never throws for any input.
    /// </remarks>
    internal static class GatewayScheme
    {
        private const string Http = "http";

        private const string Https = "https";

        private const string ProtoName = "proto";

        /// <summary>
        /// The marks RFC 9110 section 5.6.2 allows in a token beside letters
        /// and digits.
        /// </summary>
        private const string TokenMarks = "!#$%&'*+-.^_`|~";

        /// <summary>
        /// Read a scheme, in any letter case, with any spaces and tabs
        /// around it.
        /// </summary>
        /// <param name="value">The value. May be null.</param>
        /// <returns>
        /// 'http' or 'https', or null where the value is neither.
        /// </returns>
        internal static string Read(string value) =>
            Known(SignatureBase.TrimHeader(value));

        /// <summary>
        /// Read the last value of a comma separated list, which is how
        /// X-Forwarded-Proto is read.
        /// </summary>
        /// <param name="value">The header.</param>
        /// <returns>
        /// 'http' or 'https', or null where the last value is neither.
        /// </returns>
        internal static string ReadLast(string value) =>
            Read(value.Substring(value.LastIndexOf(',') + 1));

        /// <summary>
        /// Read the 'proto' parameter of the last element of a Forwarded
        /// header, whose grammar is in RFC 7239 section 4. An element with
        /// nothing between its commas is not counted, as RFC 9110 section
        /// 5.6.1.2 has it.
        /// </summary>
        /// <param name="value">The header.</param>
        /// <param name="scheme">
        /// 'http' or 'https', or null where the last element has no 'proto'.
        /// </param>
        /// <returns>
        /// False where the header has no element, cannot be parsed, or has
        /// a 'proto' in its last element that is neither.
        /// </returns>
        internal static bool TryReadForwarded(
            string value,
            out string scheme) =>
            TryReadForwarded(
                value, StringComparer.OrdinalIgnoreCase, out scheme);

        /// <summary>
        /// As above, with the comparer the names of an element are told
        /// apart by.
        /// </summary>
        internal static bool TryReadForwarded(
            string value,
            IComparer<string> nameComparer,
            out string scheme)
        {
            scheme = null;
            var position = 0;
            var found = false;
            string proto = null;
            while (true)
            {
                if (TryReadElement(
                    value,
                    ref position,
                    nameComparer,
                    out var isEmpty,
                    out var elementProto) == false)
                {
                    return false;
                }
                if (isEmpty == false)
                {
                    found = true;
                    proto = elementProto;
                }
                if (position >= value.Length)
                {
                    break;
                }
                // The comma that ends the element.
                position++;
            }
            scheme = Known(proto);
            return found && (proto == null || scheme != null);
        }

        /// <summary>
        /// Read one element, up to the comma after it or the end of the
        /// value. White space is allowed before and after the element, and
        /// not within it.
        /// </summary>
        /// <param name="value">The header.</param>
        /// <param name="position">
        /// Where the element starts, moved to where it ends.
        /// </param>
        /// <param name="nameComparer">Compares two names.</param>
        /// <param name="isEmpty">
        /// True where there is nothing but white space. An element that is
        /// only ';' is not empty.
        /// </param>
        /// <param name="proto">
        /// The 'proto' parameter, or null where there is none.
        /// </param>
        /// <returns>False where the element cannot be parsed.</returns>
        private static bool TryReadElement(
            string value,
            ref int position,
            IComparer<string> nameComparer,
            out bool isEmpty,
            out string proto)
        {
            proto = null;
            SkipWhitespace(value, ref position);
            isEmpty = IsEnd(value, position);
            if (isEmpty)
            {
                return true;
            }
            // Sorted, so that a name is compared with few of the others
            // however many there are and whatever they are.
            var names = new SortedSet<string>(nameComparer);
            while (true)
            {
                if (position < value.Length &&
                    IsTokenCharacter(value[position]) &&
                    TryReadPair(
                        value, ref position, names, ref proto) == false)
                {
                    return false;
                }
                if (position >= value.Length || value[position] != ';')
                {
                    break;
                }
                position++;
            }
            SkipWhitespace(value, ref position);
            return IsEnd(value, position);
        }

        /// <summary>
        /// Read a parameter, being a name, '=', and a value. RFC 7239
        /// section 4 has each name at most once in an element, in any
        /// letter case.
        /// </summary>
        private static bool TryReadPair(
            string value,
            ref int position,
            SortedSet<string> names,
            ref string proto)
        {
            var start = position;
            SkipToken(value, ref position);
            var name = value.Substring(start, position - start);
            if (position >= value.Length || value[position] != '=')
            {
                return false;
            }
            position++;
            if (TryReadValue(value, ref position, out var text) == false ||
                names.Add(name) == false)
            {
                return false;
            }
            if (string.Equals(
                name, ProtoName, StringComparison.OrdinalIgnoreCase))
            {
                proto = text;
            }
            return true;
        }

        /// <summary>
        /// Whether an element ends here, at a comma or the end of the value.
        /// </summary>
        private static bool IsEnd(string value, int position) =>
            position >= value.Length || value[position] == ',';

        /// <summary>
        /// Read the value of a parameter, being a token or a quoted string.
        /// </summary>
        private static bool TryReadValue(
            string value,
            ref int position,
            out string text)
        {
            text = null;
            if (position >= value.Length || value[position] != '"')
            {
                var start = position;
                SkipToken(value, ref position);
                text = value.Substring(start, position - start);
                return text.Length > 0;
            }
            position++;
            var builder = new StringBuilder();
            while (position < value.Length)
            {
                var character = value[position++];
                if (character == '"')
                {
                    text = builder.ToString();
                    return true;
                }
                if (character == '\\')
                {
                    if (position >= value.Length)
                    {
                        return false;
                    }
                    character = value[position++];
                }
                if (IsQuotable(character) == false)
                {
                    return false;
                }
                builder.Append(character);
            }
            return false;
        }

        /// <summary>
        /// The scheme where the text is one, ignoring the case of ASCII
        /// letters only.
        /// </summary>
        private static string Known(string text)
        {
            var lower = SignatureBase.LowerIfAscii(text);
            return string.Equals(lower, Https, StringComparison.Ordinal)
                ? Https
                : string.Equals(lower, Http, StringComparison.Ordinal)
                    ? Http
                    : null;
        }

        private static void SkipWhitespace(string value, ref int position)
        {
            while (position < value.Length &&
                (value[position] == ' ' || value[position] == '\t'))
            {
                position++;
            }
        }

        private static void SkipToken(string value, ref int position)
        {
            while (position < value.Length &&
                IsTokenCharacter(value[position]))
            {
                position++;
            }
        }

        private static bool IsTokenCharacter(char character) =>
            (character >= 'a' && character <= 'z') ||
            (character >= 'A' && character <= 'Z') ||
            (character >= '0' && character <= '9') ||
            TokenMarks.IndexOf(character) >= 0;

        /// <summary>
        /// Whether a quoted string can hold the character, being any but a
        /// control character other than tab.
        /// </summary>
        private static bool IsQuotable(char character) =>
            character == '\t' || (character >= ' ' && character != 0x7F);
    }
}
