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

using FiftyOne.Pipeline.Core.Data.Types;
using FiftyOne.Pipeline.JsonBuilder;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FiftyOne.Pipeline.JsonBuilderElementTests
{
    /// <summary>
    /// A converter added to the JSON builder writes the values of the types
    /// it converts, and its JSON is copied into the builder's text with the
    /// builder's layout, string escaping and names.
    /// </summary>
    [TestClass]
    public class JsonTextConverterTests
    {
        private enum Colour { Red, Green = 5 }

        public class Box
        {
            public string Label { get; set; }
        }

        /// <summary>
        /// Writes a box as an object with a nested object, a string that
        /// needs escaping, a number and NaN.
        /// </summary>
        private sealed class BoxConverter : JsonConverter<Box>
        {
            public override Box Read(ref Utf8JsonReader reader,
                Type typeToConvert, JsonSerializerOptions options) =>
                throw new NotSupportedException();

            public override void Write(Utf8JsonWriter writer, Box value,
                JsonSerializerOptions options)
            {
                writer.WriteStartObject();
                writer.WriteString("Label", value.Label);
                writer.WritePropertyName("Inner");
                JsonSerializer.Serialize(writer,
                    new Dictionary<string, object>
                    {
                        ["MixedCase"] = 1.5,
                        ["NotANumber"] = double.NaN,
                    },
                    options);
                writer.WriteEndObject();
            }
        }

        /// <summary>
        /// Writes text in upper case.
        /// </summary>
        private sealed class UpperConverter : JsonConverter<string>
        {
            public override string Read(ref Utf8JsonReader reader,
                Type typeToConvert, JsonSerializerOptions options) =>
                throw new NotSupportedException();

            public override void Write(Utf8JsonWriter writer, string value,
                JsonSerializerOptions options) =>
                writer.WriteStringValue(value.ToUpperInvariant());
        }

        private static string Write(object value, params JsonConverter[] converters)
        {
            var write = typeof(JsonText).GetMethod("Write",
                BindingFlags.NonPublic | BindingFlags.Static);
            Func<string, string> names = n => n.ToLowerInvariant();
            return (string)write.Invoke(null,
                new object[] { value, true, names, converters });
        }

        private static string Lines(string text) =>
            text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);

        /// <summary>
        /// A converter for an enum is used in place of the enum's number.
        /// </summary>
        [TestMethod]
        public void JsonText_Converter_UsedForEnum()
        {
            var json = Write(
                new Dictionary<string, object> { ["Colour"] = Colour.Green },
                new JsonStringEnumConverter());
            Assert.AreEqual(Lines("{\n  \"colour\": \"Green\"\n}"), json);
        }

        /// <summary>
        /// A converter for text is used for an IP address, and not for
        /// JavaScript.
        /// </summary>
        [TestMethod]
        public void JsonText_TextConverter_UsedForAddressOnly()
        {
            var json = Write(
                new List<object>
                {
                    IPAddress.Parse("2001:db8::a"),
                    new JavaScript("var a;"),
                },
                new UpperConverter());
            Assert.AreEqual(
                Lines("[\n  \"2001:DB8::A\",\n  \"var a;\"\n]"), json);
        }

        /// <summary>
        /// Without a converter the enum is its number.
        /// </summary>
        [TestMethod]
        public void JsonText_NoConverter_EnumIsNumber()
        {
            var json = Write(
                new Dictionary<string, object> { ["Colour"] = Colour.Green });
            Assert.AreEqual(Lines("{\n  \"colour\": 5\n}"), json);
        }

        /// <summary>
        /// The converter's JSON is indented as the rest of the text, its
        /// strings are escaped as the builder escapes them, the names it
        /// writes itself stay as they are, the names of values it hands back
        /// to the serializer are the builder's, and NaN is a string.
        /// </summary>
        [TestMethod]
        public void JsonText_Converter_OutputFollowsTheBuilder()
        {
            var json = Write(
                new Dictionary<string, object>
                {
                    ["Box"] = new Box { Label = "<a & b>\u2028" },
                },
                new BoxConverter());
            Assert.AreEqual(Lines(
                "{\n" +
                "  \"box\": {\n" +
                "    \"Label\": \"<a & b>\\u2028\",\n" +
                "    \"Inner\": {\n" +
                "      \"mixedcase\": 1.5,\n" +
                "      \"notanumber\": \"NaN\"\n" +
                "    }\n" +
                "  }\n" +
                "}"), json);
        }
    }
}
