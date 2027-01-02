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

using FiftyOne.Pipeline.CloudRequestEngine.Services;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FiftyOne.Pipeline.CloudRequestEngine.Data
{
    /// <summary>
    /// Custom JsonConverter for use when deserialising data from 51Degrees
    /// cloud service.
    /// The converter converts integer values to Int32 instead of Int64, an
    /// integer too large for Int32 to Int64, other numbers to double, a JSON
    /// array of objects to a <![CDATA[List<object>]]> of dictionaries, any other JSON array to a
    /// <![CDATA[List<string>]]> of its items' text, and a JSON object to a
    /// <![CDATA[Dictionary<string, object>]]> in the same way.
    /// </summary>
    public class CloudJsonConverter : JsonConverter<Dictionary<string, object>>
    {
        /// <summary>
        /// Read the JSON object at the reader into a dictionary.
        /// </summary>
        /// <param name="reader">
        /// The reader, at the start of the object.
        /// </param>
        /// <param name="typeToConvert">
        /// The type to return.
        /// </param>
        /// <param name="options">
        /// The serializer options.
        /// </param>
        /// <returns>
        /// The values of the object, by name.
        /// </returns>
        public override Dictionary<string, object> Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options)
        {
            using (var document = JsonDocument.ParseValue(ref reader))
            {
                var text = document.RootElement.GetRawText();
                var readable = JsonSurrogates.Replace(text);
                if (ReferenceEquals(text, readable))
                {
                    return ReadObject(document.RootElement);
                }
                using (var replaced = JsonDocument.Parse(readable))
                {
                    return ReadObject(replaced.RootElement);
                }
            }
        }

        /// <summary>
        /// Writing is not supported. The converter only reads JSON.
        /// </summary>
        /// <param name="writer">
        /// The writer.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        /// <param name="options">
        /// The serializer options.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// Always thrown.
        /// </exception>
        public override void Write(
            Utf8JsonWriter writer,
            Dictionary<string, object> value,
            JsonSerializerOptions options)
        {
            throw new NotSupportedException();
        }

        /// <summary>
        /// The values of a JSON object by name. Where a name is there more
        /// than once, the last one counts.
        /// </summary>
        internal static Dictionary<string, object> ReadObject(
            JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException(string.Format(
                    CultureInfo.InvariantCulture,
                    "Expected a JSON object but found {0}.",
                    element.ValueKind));
            }
            var result = new Dictionary<string, object>();
            foreach (var property in element.EnumerateObject())
            {
                result[property.Name] = ReadValue(property.Value);
            }
            return result;
        }

        private static object ReadValue(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Array:
                    var list = new List<object>();
                    var nonString = false;
                    foreach (var item in element.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.Object)
                        {
                            list.Add(ReadObject(item));
                            nonString = true;
                        }
                        else if (item.ValueKind == JsonValueKind.Array)
                        {
                            list.Add(ReadValue(item));
                            nonString = true;
                        }
                        else
                        {
                            list.Add(ItemText(item));
                        }
                    }
                    return nonString ?
                        list : (object)list.Select(x => x as string).ToList();
                case JsonValueKind.Number:
                    // convert to Int32 instead of Int64, apart from an
                    // integer too large for Int32, so that one value never
                    // stops the whole response being read
                    if (element.TryGetInt32(out var small))
                    {
                        return small;
                    }
                    return element.TryGetInt64(out var integer) ?
                        integer : (object)element.GetDouble();
                case JsonValueKind.String:
                    return element.GetString();
                case JsonValueKind.True:
                    return true;
                case JsonValueKind.False:
                    return false;
                case JsonValueKind.Object:
                    return new CloudJsonObject(element, ReadObject(element));
                default:
                    return null;
            }
        }

        /// <summary>
        /// The text of an array item that is not an object or array: a
        /// string as it is, a number in the invariant culture, and true or
        /// false as True or False.
        /// </summary>
        private static string ItemText(JsonElement item)
        {
            switch (item.ValueKind)
            {
                case JsonValueKind.String:
                    return item.GetString();
                case JsonValueKind.Number:
                    return item.TryGetInt64(out var integer) ?
                        integer.ToString(CultureInfo.InvariantCulture) :
                        item.GetDouble().ToString(CultureInfo.InvariantCulture);
                case JsonValueKind.True:
                    return bool.TrueString;
                case JsonValueKind.False:
                    return bool.FalseString;
                default:
                    return null;
            }
        }
    }
}
