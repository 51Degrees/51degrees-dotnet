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

using FiftyOne.Pipeline.Core.Data;
using System.Linq;
using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FiftyOne.Pipeline.JsonBuilder.Converters
{
    /// <summary>
    /// A <see cref="JsonConverter"/> that converts 
    /// <see cref="IWeightedValue{T}"/> instances into JSON data.
    /// </summary>
    public class WeightedValueConverter : JsonConverter<object>
    {
        /// <summary>
        /// Returns true if the converter can convert objects of the 
        /// supplied type.
        /// </summary>
        /// <param name="objectType">
        /// The type to check against.
        /// </param>
        /// <returns>
        /// True if the converter can convert the supplied type.
        /// False if not.
        /// </returns>
        public override bool CanConvert(Type objectType)
        {
            if (objectType == null) throw new ArgumentNullException(nameof(objectType));
            return objectType.GetInterfaces().Any(i => i.IsGenericType &&
                i.GetGenericTypeDefinition() == typeof(IWeightedValue<>));
        }

        /// <summary>
        /// Reading is not supported. The converter only writes JSON.
        /// </summary>
        /// <param name="reader">
        /// The reader to read from.
        /// </param>
        /// <param name="typeToConvert">
        /// The type of the object to return.
        /// </param>
        /// <param name="options">
        /// The serializer options.
        /// </param>
        /// <returns>
        /// Never returns.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// Always thrown.
        /// </exception>
        public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            throw new NotSupportedException();
        }

        /// <summary>
        /// Write the given value to JSON
        /// </summary>
        /// <param name="writer">
        /// The writer to use when writing the output.
        /// </param>
        /// <param name="value">
        /// The value to be converted to JSON
        /// </param>
        /// <param name="options">
        /// The serializer options.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if one of the supplied parameters is null.
        /// </exception>
        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        {
            if (writer == null) throw new ArgumentNullException(nameof(writer));
            if (value == null) throw new ArgumentNullException(nameof(value));
            var type = value.GetType();
            writer.WriteStartObject();
            // The names are written as dictionary keys, as the values were
            // once written as a dictionary.
            writer.WritePropertyName(Key(nameof(IWeightedValue<string>.RawWeighting), options));
            JsonSerializer.Serialize(writer,
                type.GetProperty(nameof(IWeightedValue<string>.RawWeighting)).GetValue(value),
                options);
            writer.WritePropertyName(Key(nameof(IWeightedValue<string>.Value), options));
            var inner = type.GetProperty(nameof(IWeightedValue<string>.Value)).GetValue(value);
            JsonSerializer.Serialize(writer, inner, inner?.GetType() ?? typeof(object), options);
            writer.WriteEndObject();
        }

        private static string Key(string name, JsonSerializerOptions options) =>
            options?.DictionaryKeyPolicy?.ConvertName(name) ?? name;
    }
}
