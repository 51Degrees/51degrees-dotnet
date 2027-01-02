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

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace FiftyOne.Pipeline.Engines.Data
{
    /// <summary>
    /// Reads JSON as the values that give the same JSON when written.
    /// </summary>
    internal sealed class JsonAsSent : IJsonAsSent
    {
        private static readonly char[] Fraction = { '.', 'e', 'E' };

        private readonly JsonElement _element;

        internal JsonAsSent(JsonElement element)
        {
            _element = element;
        }

        /// <inheritdoc/>
        public object AsSent => ValueOf(_element);

        /// <summary>
        /// The value of the JSON, where the last of two members with the same
        /// name counts.
        /// </summary>
        internal static object ValueOf(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    var members = new Dictionary<string, object>();
                    foreach (var member in element.EnumerateObject())
                    {
                        members[member.Name] = ValueOf(member.Value);
                    }
                    return members;
                case JsonValueKind.Array:
                    return element.EnumerateArray().Select(ValueOf).ToList();
                case JsonValueKind.String:
                    return element.GetString();
                case JsonValueKind.Number:
                    return NumberOf(element);
                case JsonValueKind.True:
                    return true;
                case JsonValueKind.False:
                    return false;
                default:
                    return null;
            }
        }

        /// <summary>
        /// The number as a whole number where it is written as one, of any
        /// size, and otherwise as a double.
        /// </summary>
        internal static object NumberOf(JsonElement element)
        {
            if (element.TryGetInt64(out var whole))
            {
                return whole;
            }
            var text = element.GetRawText();
            return text.IndexOfAny(Fraction) < 0 ?
                BigInteger.Parse(text, CultureInfo.InvariantCulture) :
                (object)element.GetDouble();
        }
    }
}
