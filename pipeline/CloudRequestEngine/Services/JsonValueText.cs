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

using FiftyOne.Pipeline.Engines.Data;
using System;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace FiftyOne.Pipeline.CloudRequestEngine.Services
{
    /// <summary>
    /// The text of a JSON value in a cloud response, for a property with no
    /// type of its own.
    /// </summary>
    internal static class JsonValueText
    {
        /// <summary>
        /// The value as text: null for null, a string as it is, a number in
        /// the current culture, True or False, and an object or array as
        /// indented JSON in the form the JSON builder writes.
        /// </summary>
        internal static string Of(JsonElement value)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Undefined:
                case JsonValueKind.Null:
                    return null;
                case JsonValueKind.String:
                    return value.GetString();
                case JsonValueKind.Number:
                    return Number(value).ToString(
                        null, CultureInfo.CurrentCulture);
                case JsonValueKind.True:
                    return bool.TrueString;
                case JsonValueKind.False:
                    return bool.FalseString;
                default:
                    var output = new StringBuilder();
                    Write(output, value, 0);
                    return output.ToString();
            }
        }

        private static IFormattable Number(JsonElement value) =>
            (IFormattable)JsonAsSent.NumberOf(value);

        private static readonly char[] Fraction = { '.', 'e', 'E' };

        private static void Write(
            StringBuilder output, JsonElement value, int depth)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    var members = Data.CloudRequestData.Members(value);
                    output.Append('{');
                    var first = true;
                    foreach (var member in members)
                    {
                        NewLine(output, first, depth + 1);
                        first = false;
                        WriteString(output, member.Key);
                        output.Append(": ");
                        Write(output, member.Value, depth + 1);
                    }
                    End(output, first, depth, '}');
                    break;
                case JsonValueKind.Array:
                    output.Append('[');
                    var none = true;
                    foreach (var item in value.EnumerateArray())
                    {
                        NewLine(output, none, depth + 1);
                        none = false;
                        Write(output, item, depth + 1);
                    }
                    End(output, none, depth, ']');
                    break;
                case JsonValueKind.String:
                    WriteString(output, value.GetString());
                    break;
                case JsonValueKind.Number:
                    var number = Number(value);
                    var text = number is double d
                        ? d.ToString("R", CultureInfo.InvariantCulture)
                        : number.ToString(null, CultureInfo.InvariantCulture);
                    output.Append(text);
                    if (number is double && text.IndexOfAny(Fraction) < 0)
                    {
                        output.Append(".0");
                    }
                    break;
                default:
                    output.Append(value.GetRawText());
                    break;
            }
        }

        private static void NewLine(
            StringBuilder output, bool first, int depth)
        {
            if (first == false)
            {
                output.Append(',');
            }
            output.Append(Environment.NewLine).Append(' ', depth * 2);
        }

        private static void End(
            StringBuilder output, bool empty, int depth, char close)
        {
            if (empty == false)
            {
                output.Append(Environment.NewLine).Append(' ', depth * 2);
            }
            output.Append(close);
        }

        private static void WriteString(StringBuilder output, string text)
        {
            output.Append('"');
            foreach (var c in text)
            {
                switch (c)
                {
                    case '"': output.Append("\\\""); break;
                    case '\\': output.Append("\\\\"); break;
                    case '\b': output.Append("\\b"); break;
                    case '\f': output.Append("\\f"); break;
                    case '\n': output.Append("\\n"); break;
                    case '\r': output.Append("\\r"); break;
                    case '\t': output.Append("\\t"); break;
                    default:
                        if (c < ' ' || c == '\u0085' ||
                            c == '\u2028' || c == '\u2029')
                        {
                            output.Append("\\u").Append(((int)c).ToString(
                                "x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            output.Append(c);
                        }
                        break;
                }
            }
            output.Append('"');
        }
    }
}
