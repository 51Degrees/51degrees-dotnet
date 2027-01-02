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

using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.Data.Types;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.JsonBuilder.FlowElement;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Reflection;

namespace FiftyOne.Pipeline.JsonBuilderElementTests
{
    /// <summary>
    /// The JSON text the builder writes, compared character for character
    /// with the text it has always written, so the pages, and the other
    /// languages that copy this text, see no change.
    /// </summary>
    [TestClass]
    public class JsonBuilderOutputTests
    {
        private enum Colour { Red, Green = 5 }

        public class Child
        {
            public string Name { get; set; }
            public int Count { get; set; }
            public string Missing { get; set; }
        }

        public class Parent
        {
            public string ValueOne { get; set; } = "one";
            public long ValueTwo { get; set; } = 2;
            public Child Child { get; set; } =
                new Child { Name = "child", Count = 3 };
            public Parent Self { get; set; }
            public double Field = 1.5;
        }

        /// <summary>
        /// A dictionary that is only a generic read-only dictionary.
        /// </summary>
        public class ReadOnlyOnly : IReadOnlyDictionary<string, object>
        {
            private readonly Dictionary<string, object> _values =
                new Dictionary<string, object> { ["Key"] = "V", ["N"] = 1 };
            public object this[string key] => _values[key];
            public IEnumerable<string> Keys => _values.Keys;
            public IEnumerable<object> Values => _values.Values;
            public int Count => _values.Count;
            public bool ContainsKey(string key) => _values.ContainsKey(key);
            public bool TryGetValue(string key, out object value) =>
                _values.TryGetValue(key, out value);
            public IEnumerator<KeyValuePair<string, object>> GetEnumerator() =>
                _values.GetEnumerator();
            System.Collections.IEnumerator
                System.Collections.IEnumerable.GetEnumerator() =>
                _values.GetEnumerator();
        }

        /// <summary>
        /// Every kind of value the builder is given.
        /// </summary>
        private static Dictionary<string, object> Values()
        {
            var looped = new Parent();
            looped.Self = looped;
            return new Dictionary<string, object>
            {
                ["Strings"] = new Dictionary<string, object>
                {
                    ["plain"] = "Plain text",
                    ["quotes"] = "a \"quoted\" \\ back slash",
                    ["controls"] = "\b\f\n\r\t\u0001\u001f\u007f",
                    ["separators"] = "\u0085\u2028\u2029",
                    ["html"] = "<script>alert('x' & \"y\" + 1)</script>",
                    ["unicode"] = "caf\u00e9 \u4e2d\u6587 \ud83d\ude00",
                    ["empty"] = "",
                    ["char"] = 'x',
                },
                ["Integers"] = new Dictionary<string, object>
                {
                    ["int"] = -42,
                    ["long"] = long.MaxValue,
                    ["ulong"] = ulong.MaxValue,
                    ["short"] = (short)-7,
                    ["ushort"] = (ushort)65535,
                    ["byte"] = (byte)255,
                    ["sbyte"] = (sbyte)-128,
                    ["uint"] = uint.MaxValue,
                },
                ["Doubles"] = new List<object>
                {
                    0.0, -0.0, 1.0, -1.0, 0.1, 0.5, 1e-7, 1e21, 1e15, 1e16,
                    123456789012345.0, 0.0001, 0.00001, 18.542741172521133,
                    double.Epsilon, double.MaxValue, double.MinValue,
                    double.NaN, double.PositiveInfinity,
                    double.NegativeInfinity, 51.507, -0.1278,
                },
                ["Floats"] = new List<object>
                {
                    0.1f, 1f, 1e9f, 123456789f, 3.14159f, float.NaN,
                    float.PositiveInfinity,
                },
                ["Decimals"] = new List<object> { 1m, 1.50m, 0.1m, -12.345m },
                ["Booleans"] = new List<object> { true, false },
                ["Null"] = null,
                ["Other"] = new Dictionary<string, object>
                {
                    ["DateUtc"] = new DateTime(2026, 12, 6, 15, 30, 45,
                        DateTimeKind.Utc),
                    ["DateUnspecified"] = new DateTime(2026, 1, 2, 3, 4, 5, 6),
                    ["DateOffset"] = new DateTimeOffset(2026, 12, 6, 15, 30,
                        45, TimeSpan.FromHours(1)),
                    ["Guid"] = new Guid("0f8fad5b-d9cb-469f-a165-70867728950e"),
                    ["TimeSpan"] = new TimeSpan(1, 2, 3, 4, 5),
                    ["Uri"] = new Uri("https://example.com/a?b=c&d=e"),
                    ["Bytes"] = new byte[] { 1, 2, 3, 255 },
                    ["Enum"] = Colour.Green,
                },
                ["Collections"] = new Dictionary<string, object>
                {
                    ["EmptyList"] = new List<string>(),
                    ["EmptyObject"] = new Dictionary<string, object>(),
                    ["Strings"] = new List<string> { "a", "B" },
                    ["Mixed"] = new List<object> { 1, "two", null, 3.0 },
                    ["Array"] = new[] { 1, 2, 3 },
                    ["Nested"] = new List<object>
                    {
                        new List<int> { 1 },
                        new Dictionary<string, object> { ["Key"] = "V" },
                    },
                    ["StringMap"] = new Dictionary<string, string>
                    {
                        ["MixedCase"] = "Value",
                    },
                    ["IntKeys"] = new Dictionary<int, string> { [7] = "seven" },
                    ["Pair"] = new KeyValuePair<string, int>("k", 1),
                },
                ["javascriptProperties"] = new List<string>
                {
                    "device.JavaScript",
                },
                ["JavaScriptProperties"] = "lower cased",
                ["Converters"] = new Dictionary<string, object>
                {
                    ["Apv"] = new AspectPropertyValue<string>("has value"),
                    ["ApvNoValue"] = new AspectPropertyValue<string>
                    {
                        NoValueMessage = "no value",
                    },
                    ["ApvList"] = new AspectPropertyValue<IReadOnlyList<string>>(
                        new List<string> { "x", "y" }),
                    ["ApvDouble"] = new AspectPropertyValue<double>(2.0),
                    ["Lazy"] = new Lazy<string>(() => "lazy"),
                    ["LazyNumber"] = new Lazy<int>(() => 9),
                    ["JavaScript"] = new JavaScript("var a = \"b\";\nalert('<c>');"),
                    ["IPv4"] = IPAddress.Parse("192.168.0.1"),
                    ["IPv6"] = IPAddress.Parse("2001:db8::1"),
                    ["Weighted"] = new WeightedValue<string>(65535, "GB"),
                    ["WeightedList"] = new List<IWeightedValue<double>>
                    {
                        new WeightedValue<double>(32767, 1.0),
                        new WeightedValue<double>(1, 0.25),
                    },
                    ["ApvWeighted"] = new AspectPropertyValue<IReadOnlyList<IWeightedValue<int>>>(
                        new List<IWeightedValue<int>>
                        {
                            new WeightedValue<int>(100, 7),
                        }),
                },
                ["Objects"] = new Dictionary<string, object>
                {
                    ["Parent"] = new Parent(),
                    ["Looped"] = looped,
                },
                ["More"] = new Dictionary<string, object>
                {
                    ["OffsetFraction"] = new DateTimeOffset(2026, 12, 6, 15,
                        30, 45, 123, TimeSpan.Zero).AddTicks(4567),
                    ["OffsetNegative"] = new DateTimeOffset(2026, 12, 6, 15,
                        30, 45, TimeSpan.FromHours(-5.5)),
                    ["WeightedFloat"] = new WeightedValue<float>(10, 0.1f),
                    ["LazyApv"] = new Lazy<IAspectPropertyValue<string>>(() =>
                        new AspectPropertyValue<string>("inner")),
                    ["EnumKeys"] = new Dictionary<Colour, int>
                    {
                        [Colour.Green] = 1,
                    },
                    ["GuidKeys"] = new Dictionary<Guid, int>
                    {
                        [new Guid("0f8fad5b-d9cb-469f-a165-70867728950e")] = 2,
                    },
                    ["DateKeys"] = new Dictionary<DateTime, int>
                    {
                        [new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc)] = 3,
                    },
                    ["ReadOnlyOnly"] = new ReadOnlyOnly(),
                    ["ReadOnly"] = new System.Collections.ObjectModel
                        .ReadOnlyDictionary<string, object>(
                            new Dictionary<string, object> { ["Key"] = "V" }),
                },
            };
        }

        private static string Build(Dictionary<string, object> values)
        {
            var element = new JsonBuilderElementBuilder(new LoggerFactory())
                .Build();
            var method = typeof(JsonBuilderElement).GetMethod(
                "BuildJson",
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                new[] { typeof(Dictionary<string, object>) },
                null);
            return (string)method.Invoke(element, new object[] { values });
        }

        /// <summary>
        /// The text, with each line ending in the platform's line ending, as
        /// the builder writes it.
        /// </summary>
        private static string Lines(string text) =>
            text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);

        [TestMethod]
        public void JsonBuilder_Output_Unchanged()
        {
            var json = Build(Values());
            Console.WriteLine(json);
            Assert.AreEqual(Lines(Expected), json);
        }

        [TestMethod]
        public void JsonBuilder_Output_SameInEveryCulture()
        {
            var culture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                Assert.AreEqual(Lines(Expected), Build(Values()));
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }
        }

        private const string Expected =
            "{\n" +
            "  \"strings\": {\n" +
            "    \"plain\": \"Plain text\",\n" +
            "    \"quotes\": \"a \\\"quoted\\\" \\\\ back slash\",\n" +
            "    \"controls\": \"\\b\\f\\n\\r\\t\\u0001\\u001f\u007f\",\n" +
            "    \"separators\": \"\\u0085\\u2028\\u2029\",\n" +
            "    \"html\": \"<script>alert('x' & \\\"y\\\" + 1)</script>\",\n" +
            "    \"unicode\": \"caf\u00e9 \u4e2d\u6587 \ud83d\ude00\",\n" +
            "    \"empty\": \"\",\n" +
            "    \"char\": \"x\"\n" +
            "  },\n" +
            "  \"integers\": {\n" +
            "    \"int\": -42,\n" +
            "    \"long\": 9223372036854775807,\n" +
            "    \"ulong\": 18446744073709551615,\n" +
            "    \"short\": -7,\n" +
            "    \"ushort\": 65535,\n" +
            "    \"byte\": 255,\n" +
            "    \"sbyte\": -128,\n" +
            "    \"uint\": 4294967295\n" +
            "  },\n" +
            "  \"doubles\": [\n" +
            "    0.0,\n" +
#if NETFRAMEWORK
            "    0.0,\n" +
#else
            "    -0.0,\n" +
#endif
            "    1.0,\n" +
            "    -1.0,\n" +
            "    0.1,\n" +
            "    0.5,\n" +
            "    1E-07,\n" +
            "    1E+21,\n" +
#if NETFRAMEWORK
            "    1E+15,\n" +
            "    1E+16,\n" +
#else
            "    1000000000000000.0,\n" +
            "    10000000000000000.0,\n" +
#endif
            "    123456789012345.0,\n" +
            "    0.0001,\n" +
            "    1E-05,\n" +
            "    18.542741172521133,\n" +
#if NETFRAMEWORK
            "    4.94065645841247E-324,\n" +
#else
            "    5E-324,\n" +
#endif
            "    1.7976931348623157E+308,\n" +
            "    -1.7976931348623157E+308,\n" +
            "    \"NaN\",\n" +
            "    \"Infinity\",\n" +
            "    \"-Infinity\",\n" +
            "    51.507,\n" +
            "    -0.1278\n" +
            "  ],\n" +
            "  \"floats\": [\n" +
            "    0.1,\n" +
            "    1.0,\n" +
            "    1E+09,\n" +
#if NETFRAMEWORK
            "    123456792.0,\n" +
#else
            "    123456790.0,\n" +
#endif
            "    3.14159,\n" +
            "    \"NaN\",\n" +
            "    \"Infinity\"\n" +
            "  ],\n" +
            "  \"decimals\": [\n" +
            "    1.0,\n" +
            "    1.50,\n" +
            "    0.1,\n" +
            "    -12.345\n" +
            "  ],\n" +
            "  \"booleans\": [\n" +
            "    true,\n" +
            "    false\n" +
            "  ],\n" +
            "  \"null\": null,\n" +
            "  \"other\": {\n" +
            "    \"dateutc\": \"2026-12-06T15:30:45Z\",\n" +
            "    \"dateunspecified\": \"2026-01-02T03:04:05.006\",\n" +
            "    \"dateoffset\": \"2026-12-06T15:30:45+01:00\",\n" +
            "    \"guid\": \"0f8fad5b-d9cb-469f-a165-70867728950e\",\n" +
            "    \"timespan\": \"1.02:03:04.0050000\",\n" +
            "    \"uri\": \"https://example.com/a?b=c&d=e\",\n" +
            "    \"bytes\": \"AQID/w==\",\n" +
            "    \"enum\": 5\n" +
            "  },\n" +
            "  \"collections\": {\n" +
            "    \"emptylist\": [],\n" +
            "    \"emptyobject\": {},\n" +
            "    \"strings\": [\n" +
            "      \"a\",\n" +
            "      \"B\"\n" +
            "    ],\n" +
            "    \"mixed\": [\n" +
            "      1,\n" +
            "      \"two\",\n" +
            "      null,\n" +
            "      3.0\n" +
            "    ],\n" +
            "    \"array\": [\n" +
            "      1,\n" +
            "      2,\n" +
            "      3\n" +
            "    ],\n" +
            "    \"nested\": [\n" +
            "      [\n" +
            "        1\n" +
            "      ],\n" +
            "      {\n" +
            "        \"key\": \"V\"\n" +
            "      }\n" +
            "    ],\n" +
            "    \"stringmap\": {\n" +
            "      \"mixedcase\": \"Value\"\n" +
            "    },\n" +
            "    \"intkeys\": {\n" +
            "      \"7\": \"seven\"\n" +
            "    },\n" +
            "    \"pair\": {\n" +
            "      \"key\": \"k\",\n" +
            "      \"value\": 1\n" +
            "    }\n" +
            "  },\n" +
            "  \"javascriptProperties\": [\n" +
            "    \"device.JavaScript\"\n" +
            "  ],\n" +
            "  \"javascriptproperties\": \"lower cased\",\n" +
            "  \"converters\": {\n" +
            "    \"apv\": \"has value\",\n" +
            "    \"apvnovalue\": null,\n" +
            "    \"apvlist\": [\n" +
            "      \"x\",\n" +
            "      \"y\"\n" +
            "    ],\n" +
            "    \"apvdouble\": 2.0,\n" +
            "    \"lazy\": \"lazy\",\n" +
            "    \"lazynumber\": 9,\n" +
            "    \"javascript\": \"var a = \\\"b\\\";\\nalert('<c>');\",\n" +
            "    \"ipv4\": \"192.168.0.1\",\n" +
            "    \"ipv6\": \"2001:db8::1\",\n" +
            "    \"weighted\": {\n" +
            "      \"rawweighting\": 65535,\n" +
            "      \"value\": \"GB\"\n" +
            "    },\n" +
            "    \"weightedlist\": [\n" +
            "      {\n" +
            "        \"rawweighting\": 32767,\n" +
            "        \"value\": 1.0\n" +
            "      },\n" +
            "      {\n" +
            "        \"rawweighting\": 1,\n" +
            "        \"value\": 0.25\n" +
            "      }\n" +
            "    ],\n" +
            "    \"apvweighted\": [\n" +
            "      {\n" +
            "        \"rawweighting\": 100,\n" +
            "        \"value\": 7\n" +
            "      }\n" +
            "    ]\n" +
            "  },\n" +
            "  \"objects\": {\n" +
            "    \"parent\": {\n" +
            "      \"field\": 1.5,\n" +
            "      \"valueone\": \"one\",\n" +
            "      \"valuetwo\": 2,\n" +
            "      \"child\": {\n" +
            "        \"name\": \"child\",\n" +
            "        \"count\": 3,\n" +
            "        \"missing\": null\n" +
            "      },\n" +
            "      \"self\": null\n" +
            "    },\n" +
            "    \"looped\": {\n" +
            "      \"field\": 1.5,\n" +
            "      \"valueone\": \"one\",\n" +
            "      \"valuetwo\": 2,\n" +
            "      \"child\": {\n" +
            "        \"name\": \"child\",\n" +
            "        \"count\": 3,\n" +
            "        \"missing\": null\n" +
            "      }\n" +
            "    }\n" +
            "  },\n" +
            "  \"more\": {\n" +
            "    \"offsetfraction\": \"2026-12-06T15:30:45.1234567+00:00\",\n" +
            "    \"offsetnegative\": \"2026-12-06T15:30:45-05:30\",\n" +
            "    \"weightedfloat\": {\n" +
            "      \"rawweighting\": 10,\n" +
            "      \"value\": 0.1\n" +
            "    },\n" +
            "    \"lazyapv\": \"inner\",\n" +
            "    \"enumkeys\": {\n" +
            "      \"green\": 1\n" +
            "    },\n" +
            "    \"guidkeys\": {\n" +
            "      \"0f8fad5b-d9cb-469f-a165-70867728950e\": 2\n" +
            "    },\n" +
            "    \"datekeys\": {\n" +
            "      \"2026-12-06t00:00:00z\": 3\n" +
            "    },\n" +
            "    \"readonlyonly\": {\n" +
            "      \"key\": \"V\",\n" +
            "      \"n\": 1\n" +
            "    },\n" +
            "    \"readonly\": {\n" +
            "      \"key\": \"V\"\n" +
            "    }\n" +
            "  }\n" +
            "}";
    }
}
