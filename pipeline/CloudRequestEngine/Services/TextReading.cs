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

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace FiftyOne.Pipeline.CloudRequestEngine.Services
{
    /// <summary>
    /// A text as written, or with its escapes decoded, that knows where each
    /// part of it is in the text as written. A value is looked for in the
    /// text as written, with its JSON escapes decoded, once and again for
    /// JSON quoted in a JSON string, and with the <c>%</c> escapes of each of
    /// those decoded, so it is found whichever of its characters are escaped.
    /// </summary>
    internal sealed class TextReading
    {
        private readonly string _text;

        /// <summary>
        /// The reading this one was decoded from, or null for the text as
        /// written.
        /// </summary>
        private readonly TextReading _from;

        /// <summary>
        /// Where each decoded escape ends, in this reading and in the one it
        /// was decoded from, in order.
        /// </summary>
        private readonly List<(int Here, int Before)> _escapes =
            new List<(int Here, int Before)>();

        private TextReading(string text)
        {
            _text = text;
        }

        /// <summary>
        /// Decodes the escapes of a reading.
        /// </summary>
        /// <param name="from">The reading.</param>
        /// <param name="marks">The characters an escape starts with.</param>
        /// <param name="read">
        /// Gives what the escape at a place in a text stands for and its
        /// length, or a length of 0 where there is none.
        /// </param>
        private TextReading(
            TextReading from,
            char[] marks,
            Func<string, int, (string Value, int Length)> read)
        {
            _from = from;
            var text = from._text;
            var copied = 0;
            var result = new StringBuilder();
            for (var i = 0; i < text.Length;)
            {
                var mark = text.IndexOfAny(marks, i);
                if (mark < 0)
                {
                    break;
                }
                var (value, length) = read(text, mark);
                if (length == 0)
                {
                    i = mark + 1;
                    continue;
                }
                result.Append(text, copied, mark - copied).Append(value);
                copied = i = mark + length;
                _escapes.Add((result.Length, i));
            }
            // A text with no escape in it is used as it is.
            _text = copied == 0
                ? text
                : result.Append(text, copied, text.Length - copied).ToString();
        }

        /// <summary>
        /// The text with each value in it replaced whole. The License Keys'
        /// places are found first, and a match of another value that overlaps
        /// one is left out. Matches that touch are replaced as one, whichever
        /// values they are, as are those of one kind that overlap.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="keys">The License Keys. Empty ones are skipped.</param>
        /// <param name="others">The other values, or null.</param>
        /// <param name="hidden">What takes the place of a value.</param>
        /// <returns>The text, the same object where it has no value.</returns>
        internal static string Replace(
            string text,
            IEnumerable<string> keys,
            IEnumerable<string> others,
            string hidden) =>
            Replace(text, new TextReading(text).Find(keys, others), hidden);

        /// <summary>
        /// The JSON with each License Key replaced in every string in it,
        /// member names included, and a number that is a key written as a
        /// string. Everything else keeps every byte. A text that is not JSON
        /// is searched as text.
        /// </summary>
        /// <param name="json">The JSON.</param>
        /// <param name="keys">The License Keys.</param>
        /// <param name="hidden">
        /// What takes the place of a key, with nothing JSON escapes.
        /// </param>
        /// <param name="inReasons">
        /// Other values, replaced only in the string of a member whose name
        /// ends with <c>nullreason</c>, or null.
        /// </param>
        /// <param name="keysInReasons">
        /// The License Keys replaced in such a string, or null for the same
        /// ones as everywhere else.
        /// </param>
        /// <returns>
        /// The JSON, the same object where it has none of the values.
        /// </returns>
        internal static string ReplaceInJson(
            string json,
            IReadOnlyList<string> keys,
            string hidden,
            IReadOnlyList<string> inReasons = null,
            IReadOnlyList<string> keysInReasons = null)
        {
            var reading = new TextReading(json);
            var found = reading.Find(keys, null);
            keysInReasons = keysInReasons ?? keys;
            var all = reading.Find(keysInReasons, inReasons);
            if (found.Count == 0 && all.Count == 0)
            {
                return json;
            }
            if (IsJson(json) == false)
            {
                return Replace(json, all, hidden);
            }
            var result = new StringBuilder(json.Length);
            var name = string.Empty;
            var isValue = false;
            for (int i = 0, end; i < json.Length; i = end)
            {
                end = EndOfToken(json, i);
                if (end < 0)
                {
                    return Replace(json, all, hidden);
                }
                if (json[i] == ':')
                {
                    isValue = true;
                }
                else if (json[i] == ',' || json[i] == '{' || json[i] == '[')
                {
                    isValue = false;
                }
                if (IsQuote(json[i]))
                {
                    var literal = json.Substring(i + 1, end - i - 2);
                    var decoded = new TextReading(
                        new TextReading(literal), JsonMarks, JsonEscape);
                    var isReason = isValue && name.EndsWith(
                        "nullreason", StringComparison.OrdinalIgnoreCase);
                    if (isValue == false)
                    {
                        name = decoded._text;
                    }
                    var matches = isReason
                        ? decoded.Find(keysInReasons, inReasons)
                        : decoded.Find(keys, null);
                    result.Append(json[i])
                        .Append(Replace(literal, matches, hidden))
                        .Append(json[i]);
                }
                else if (IsNumber(json[i]) && keys.Contains(
                    json.Substring(i, end - i),
                    StringComparer.OrdinalIgnoreCase))
                {
                    result.Append('"').Append(hidden).Append('"');
                }
                else
                {
                    result.Append(json, i, end - i);
                }
            }
            return result.ToString();
        }

        /// <summary>
        /// The JSON with each number written as a string, so that it keeps
        /// its own digits when it is read. A text that is not JSON is
        /// returned as it is.
        /// </summary>
        /// <param name="json">The JSON.</param>
        /// <returns>The JSON with no number in it.</returns>
        internal static string NumbersAsStrings(string json)
        {
            var result = new StringBuilder(json.Length);
            for (int i = 0, end; i < json.Length; i = end)
            {
                end = EndOfToken(json, i);
                if (end < 0)
                {
                    return json;
                }
                var quote = IsNumber(json[i]) ? "\"" : string.Empty;
                result.Append(quote).Append(json, i, end - i).Append(quote);
            }
            return result.ToString();
        }

        private static bool IsJson(string text)
        {
            try
            {
                JToken.Parse(text);
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        /// <summary>
        /// Where the string, number, word, symbol, or space at a place in JSON
        /// ends, or -1 where there is none. A string may be in single quotes,
        /// which Newtonsoft.Json reads.
        /// </summary>
        private static int EndOfToken(string json, int start)
        {
            var end = start + 1;
            if (IsQuote(json[start]))
            {
                while (end < json.Length && json[end] != json[start])
                {
                    end += json[end] == '\\' ? 2 : 1;
                }
                return end < json.Length ? end + 1 : -1;
            }
            if (IsNumber(json[start]))
            {
                while (end < json.Length &&
                    "+-.0123456789Ee".IndexOf(json[end]) >= 0)
                {
                    end++;
                }
                return end;
            }
            foreach (var word in JsonWords)
            {
                if (string.CompareOrdinal(
                    json, start, word, 0, word.Length) == 0)
                {
                    return start + word.Length;
                }
            }
            return "{}[],: \t\r\n".IndexOf(json[start]) >= 0 ? end : -1;
        }

        private static readonly string[] JsonWords = { "true", "false", "null" };

        private static bool IsQuote(char c) => c == '"' || c == '\'';

        private static bool IsNumber(char c) => c == '-' || (c >= '0' && c <= '9');

        private static string Replace(
            string text, List<(int Start, int End)> found, string hidden)
        {
            if (found.Count == 0)
            {
                return text;
            }
            var result = new StringBuilder(text.Length);
            var end = 0;
            foreach (var match in found)
            {
                result.Append(text, end, match.Start - end).Append(hidden);
                end = match.End;
            }
            return result.Append(text, end, text.Length - end).ToString();
        }

        /// <summary>
        /// Where the values are in the text as written, in order. The matches
        /// of another value that overlap a License Key are left out.
        /// </summary>
        private List<(int Start, int End)> Find(
            IEnumerable<string> keys, IEnumerable<string> others)
        {
            var keyList = Searched(keys);
            var otherList = Searched(others);
            var none = new List<(int Start, int End)>();
            if (keyList.Count == 0 && otherList.Count == 0)
            {
                return none;
            }
            // A form writes a space as a plus sign.
            var readings = Readings(keyList.Concat(otherList)
                .Any(v => v.IndexOf(' ') >= 0));
            var found = FindIn(readings, keyList, none);
            found.AddRange(FindIn(readings, otherList, found.ToList()));
            return Joined(found);
        }

        /// <summary>
        /// The values that can be in this text, each once.
        /// </summary>
        private List<string> Searched(IEnumerable<string> values) =>
            (values ?? Enumerable.Empty<string>())
                .Where(v => string.IsNullOrEmpty(v) == false &&
                    v.Length <= _text.Length)
                .Distinct()
                .ToList();

        /// <summary>
        /// This text as written, and with its escapes decoded in each way it
        /// can be read. A reading with no escape in it is the one it was
        /// decoded from, and is left out.
        /// </summary>
        private List<TextReading> Readings(bool spaced)
        {
            var readings = new List<TextReading> { this };
            for (var i = 0; i < 2 && i < readings.Count; i++)
            {
                AddDecoded(readings, readings[i], JsonMarks, JsonEscape);
            }
            foreach (var reading in readings.ToList())
            {
                AddDecoded(readings, reading, UrlMarks, UrlEscape);
                if (spaced && reading.Has('+'))
                {
                    AddDecoded(readings, reading, FormMarks, UrlEscape);
                }
            }
            return readings;
        }

        private static void AddDecoded(
            List<TextReading> readings,
            TextReading from,
            char[] marks,
            Func<string, int, (string Value, int Length)> read)
        {
            var decoded = new TextReading(from, marks, read);
            if (decoded._escapes.Count > 0)
            {
                readings.Add(decoded);
            }
        }

        /// <summary>
        /// Where the values are in the readings of a text, but for matches
        /// that overlap one of the keys, in order, with those that overlap or
        /// touch joined.
        /// </summary>
        private static List<(int Start, int End)> FindIn(
            List<TextReading> readings,
            List<string> values,
            List<(int Start, int End)> keys)
        {
            var found = new List<(int Start, int End)>();
            foreach (var value in values)
            {
                var shorter = Shorter(value);
                foreach (var reading in readings)
                {
                    var before = found.Count;
                    reading.AddMatches(value, shorter, keys, found);
                    if (before > 0 && found.Count > before)
                    {
                        Joined(found);
                    }
                }
            }
            return Joined(found);
        }

        /// <summary>
        /// The matches in order, with those that overlap or touch joined.
        /// </summary>
        private static List<(int Start, int End)> Joined(
            List<(int Start, int End)> found)
        {
            found.Sort((a, b) => a.Start.CompareTo(b.Start));
            var last = 0;
            for (var i = 1; i < found.Count; i++)
            {
                if (found[i].Start <= found[last].End)
                {
                    found[last] = (
                        found[last].Start,
                        Math.Max(found[last].End, found[i].End));
                }
                else
                {
                    found[++last] = found[i];
                }
            }
            if (last + 1 < found.Count)
            {
                found.RemoveRange(last + 1, found.Count - last - 1);
            }
            return found;
        }

        /// <summary>
        /// Adds a match, joined to the last one where it starts in it or at
        /// its end.
        /// </summary>
        private static void Add(
            List<(int Start, int End)> found, int start, int end)
        {
            var last = found.Count - 1;
            if (last >= 0 && start >= found[last].Start && start <= found[last].End)
            {
                found[last] = (found[last].Start, Math.Max(found[last].End, end));
            }
            else
            {
                found.Add((start, end));
            }
        }

        /// <summary>
        /// Adds where the value is, in any letter case, the matches that
        /// overlap included, but none that overlaps one of the keys.
        /// </summary>
        private void AddMatches(
            string value,
            int[] shorter,
            List<(int Start, int End)> keys,
            List<(int Start, int End)> found)
        {
            if (value.Length > _text.Length)
            {
                return;
            }
            for (int i = 0, part = 0, key = 0; i < _text.Length; i++)
            {
                part = Next(value, shorter, part, _text[i]);
                if (part == value.Length)
                {
                    var start = Place(i + 1 - part);
                    var end = Place(i + 1);
                    // The first key that ends after the match starts.
                    while (key < keys.Count && keys[key].End <= start)
                    {
                        key++;
                    }
                    if (key == keys.Count || keys[key].Start >= end)
                    {
                        Add(found, start, end);
                    }
                    part = shorter[part - 1];
                }
            }
        }

        /// <summary>
        /// For each part match of the value, the longest shorter one that
        /// ends at the same place.
        /// </summary>
        private static int[] Shorter(string value)
        {
            var shorter = new int[value.Length];
            for (int i = 1, part = 0; i < value.Length; i++)
            {
                part = Next(value, shorter, part, value[i]);
                shorter[i] = part;
            }
            return shorter;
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

        private bool Has(char c) => _text.IndexOf(c) >= 0;

        /// <summary>
        /// Where a place in this reading is in the text as written.
        /// </summary>
        private int Place(int place)
        {
            if (_from == null)
            {
                return place;
            }
            // The number of escapes that end at the place or before it.
            int low = 0, high = _escapes.Count;
            while (low < high)
            {
                var middle = low + (high - low) / 2;
                if (_escapes[middle].Here > place)
                {
                    high = middle;
                }
                else
                {
                    low = middle + 1;
                }
            }
            if (low > 0)
            {
                place += _escapes[low - 1].Before - _escapes[low - 1].Here;
            }
            return _from.Place(place);
        }

        private static readonly char[] JsonMarks = { '\\' };

        private static readonly char[] UrlMarks = { '%' };

        private static readonly char[] FormMarks = { '%', '+' };

        /// <summary>
        /// Reads the JSON escape at a place. Each half of a surrogate pair is
        /// an escape and a character of its own.
        /// </summary>
        private static (string Value, int Length) JsonEscape(string text, int at)
        {
            if (at + 1 >= text.Length)
            {
                return (string.Empty, 0);
            }
            var next = text[at + 1];
            switch (char.ToLowerInvariant(next))
            {
                case '"':
                case '\'':
                case '\\':
                case '/':
                    return (next.ToString(), 2);
                case 'b':
                    return ("\b", 2);
                case 'f':
                    return ("\f", 2);
                case 'n':
                    return ("\n", 2);
                case 'r':
                    return ("\r", 2);
                case 't':
                    return ("\t", 2);
                case 'u':
                    var code = Hex(text, at + 2, 4);
                    return code < 0
                        ? (string.Empty, 0)
                        : (((char)code).ToString(), 6);
                default:
                    return (string.Empty, 0);
            }
        }

        /// <summary>
        /// Reads the character percent encoded at a place, which is up to 4
        /// escapes of UTF-8, or the plus sign a form writes for a space.
        /// </summary>
        private static (string Value, int Length) UrlEscape(string text, int at)
        {
            if (text[at] == '+')
            {
                return (" ", 1);
            }
            var first = Hex(text, at + 1, 2);
            if (first < 0)
            {
                return (string.Empty, 0);
            }
            var count = first < 0xC0 ? 1 : first < 0xE0 ? 2 : first < 0xF0 ? 3 : 4;
            if (count > 1)
            {
                var bytes = new byte[count];
                for (var i = 0; i < count; i++)
                {
                    var start = at + i * 3;
                    var value = start < text.Length && text[start] == '%'
                        ? Hex(text, start + 1, 2)
                        : -1;
                    if (value < 0)
                    {
                        return (((char)first).ToString(), 3);
                    }
                    bytes[i] = (byte)value;
                }
                var decoded = Encoding.UTF8.GetString(bytes);
                if (decoded.IndexOf('\uFFFD') < 0)
                {
                    return (decoded, count * 3);
                }
            }
            return (((char)first).ToString(), 3);
        }

        /// <summary>
        /// The number written in hexadecimal digits at a place, or -1.
        /// </summary>
        private static int Hex(string text, int start, int length)
        {
            if (start + length > text.Length)
            {
                return -1;
            }
            var value = 0;
            for (var i = start; i < start + length; i++)
            {
                var c = text[i];
                var digit =
                    c >= '0' && c <= '9' ? c - '0' :
                    c >= 'a' && c <= 'f' ? c - 'a' + 10 :
                    c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
                if (digit < 0)
                {
                    return -1;
                }
                value = value * 16 + digit;
            }
            return value;
        }
    }
}
