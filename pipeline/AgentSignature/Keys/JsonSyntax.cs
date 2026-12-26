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

#if !NET8_0_OR_GREATER
using System.Text.RegularExpressions;

namespace FiftyOne.Pipeline.AgentSignature.Keys
{
    /// <summary>
    /// Whether a text is JSON as RFC 8259 defines it.
    /// </summary>
    /// <remarks>
    /// Newtonsoft also reads commas after a last value, comments, names
    /// without quotes and more, and has no setting to refuse them.
    /// System.Text.Json, which the net10.0 build uses, refuses them all.
    /// </remarks>
    internal static class JsonSyntax
    {
        /// <summary>
        /// The most levels a document can have, the same as in either
        /// library.
        /// </summary>
        private const int MAXIMUM_DEPTH = 64;

        private const RegexOptions Options =
            RegexOptions.CultureInvariant | RegexOptions.Compiled;

        private static readonly Regex Space =
            new Regex(@"\G[ \t\r\n]*", Options);

        private static readonly Regex Text = new Regex(
            @"\G""(?>[^""\\\x00-\x1F]+|\\[""\\/bfnrt]|\\u[0-9A-Fa-f]{4})*""",
            Options);

        private static readonly Regex Plain = new Regex(
            @"\G(?>true|false|null|" +
            @"-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?)",
            Options);

        /// <summary>
        /// Whether the whole of a text is one JSON value.
        /// </summary>
        /// <param name="json">The text.</param>
        /// <returns>True where it is.</returns>
        public static bool IsValid(string json)
        {
            var at = 0;
            return TakeValue(json, ref at, 0) && at == json.Length;
        }

        /// <summary>
        /// Move past a value, and the white space on each side of it.
        /// </summary>
        private static bool TakeValue(string json, ref int at, int depth)
        {
            Take(Space, json, ref at);
            var open = at < json.Length ? json[at] : '\0';
            var taken = open == '{' || open == '['
                ? TakeMembers(json, ref at, depth + 1)
                : Take(open == '"' ? Text : Plain, json, ref at);
            Take(Space, json, ref at);
            return taken;
        }

        private static bool TakeMembers(string json, ref int at, int depth)
        {
            if (depth > MAXIMUM_DEPTH)
            {
                return false;
            }
            var named = json[at] == '{';
            var close = named ? '}' : ']';
            at++;
            Take(Space, json, ref at);
            if (TakeCharacter(close, json, ref at))
            {
                return true;
            }
            do
            {
                if (named)
                {
                    Take(Space, json, ref at);
                    if (Take(Text, json, ref at) == false)
                    {
                        return false;
                    }
                    Take(Space, json, ref at);
                    if (TakeCharacter(':', json, ref at) == false)
                    {
                        return false;
                    }
                }
                if (TakeValue(json, ref at, depth) == false)
                {
                    return false;
                }
            }
            while (TakeCharacter(',', json, ref at));
            return TakeCharacter(close, json, ref at);
        }

        private static bool Take(Regex part, string json, ref int at)
        {
            var match = part.Match(json, at);
            at += match.Length;
            return match.Success;
        }

        private static bool TakeCharacter(char wanted, string json, ref int at)
        {
            if (at >= json.Length || json[at] != wanted)
            {
                return false;
            }
            at++;
            return true;
        }
    }
}
#endif
