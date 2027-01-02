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

using FiftyOne.Pipeline.CloudRequestEngine.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace FiftyOne.Pipeline.CloudRequestEngine.Tests
{
    [TestClass]
    public class CloudJsonConverterTests
    {
        private static readonly JsonSerializerOptions JSON_OPTIONS =
            new JsonSerializerOptions()
            {
                Converters = { new CloudJsonConverter() },
            };

        private static Dictionary<string, object> Read(string json) =>
            JsonSerializer.Deserialize<Dictionary<string, object>>(
                json, JSON_OPTIONS);

        [TestMethod]
        public void Test_Simple()
        {
            string json = @"{ ""booleanProperty"": ""True"", ""stringProperty"": ""ABC"", ""listProperty"": [ ""Item1"", ""Item2"" ] }";

            var output = Read(json);

            Assert.AreEqual(3, output.Count);
            Assert.IsTrue(output.Any(i => i.Key == "booleanProperty"));
            Assert.IsTrue(output.Any(i => i.Key == "stringProperty"));
            Assert.IsTrue(output.Any(i => i.Key == "listProperty"));
            Assert.AreEqual("True", output["booleanProperty"]);
            Assert.AreEqual("ABC", output["stringProperty"]);
            Assert.IsInstanceOfType(output["listProperty"], typeof(IEnumerable<string>));
            var list = output["listProperty"] as IEnumerable<string>;
            Assert.IsTrue(list.Any(i => i == "Item1"));
            Assert.IsTrue(list.Any(i => i == "Item2"));
        }

        /// <summary>
        /// Integers are Int32, other numbers double, true and false bool,
        /// and null is null.
        /// </summary>
        [TestMethod]
        public void Test_Primitives()
        {
            var output = Read(
                @"{ ""int"": 42, ""negative"": -7, ""double"": 1.5, " +
                @"""exponent"": 1e2, ""true"": true, ""false"": false, " +
                @"""null"": null }");

            Assert.AreEqual(7, output.Count);
            Assert.IsInstanceOfType(output["int"], typeof(int));
            Assert.AreEqual(42, output["int"]);
            Assert.AreEqual(-7, output["negative"]);
            Assert.IsInstanceOfType(output["double"], typeof(double));
            Assert.AreEqual(1.5, output["double"]);
            Assert.IsInstanceOfType(output["exponent"], typeof(double));
            Assert.AreEqual(100.0, output["exponent"]);
            Assert.AreEqual(true, output["true"]);
            Assert.AreEqual(false, output["false"]);
            Assert.IsTrue(output.ContainsKey("null"));
            Assert.IsNull(output["null"]);
        }

        /// <summary>
        /// An integer too large for Int32 is an Int64, so it does not stop
        /// the rest of the response being read.
        /// </summary>
        [TestMethod]
        public void Test_IntegerTooLargeForInt32()
        {
            var result = Read(@"{ ""big"": 2147483648, ""small"": 1 }");
            Assert.AreEqual(2147483648L, result["big"]);
            Assert.AreEqual(1, result["small"]);
        }

        /// <summary>
        /// A string that looks like a date stays a string.
        /// </summary>
        [TestMethod]
        public void Test_DateStaysString()
        {
            var output = Read(@"{ ""date"": ""2026-12-06T10:00:00Z"" }");

            Assert.AreEqual("2026-12-06T10:00:00Z", output["date"]);
        }

        /// <summary>
        /// A nested object is a dictionary, read in the same way.
        /// </summary>
        [TestMethod]
        public void Test_NestedObject()
        {
            var output = Read(
                @"{ ""outer"": { ""int"": 1, ""text"": ""A"", " +
                @"""inner"": { ""flag"": true }, ""list"": [ ""X"" ] } }");

            Assert.IsInstanceOfType(
                output["outer"], typeof(Dictionary<string, object>));
            var outer = (Dictionary<string, object>)output["outer"];
            Assert.AreEqual(4, outer.Count);
            Assert.AreEqual(1, outer["int"]);
            Assert.AreEqual("A", outer["text"]);
            Assert.IsInstanceOfType(
                outer["inner"], typeof(Dictionary<string, object>));
            Assert.AreEqual(
                true, ((Dictionary<string, object>)outer["inner"])["flag"]);
            CollectionAssert.AreEqual(
                new[] { "X" }, (List<string>)outer["list"]);
        }

        /// <summary>
        /// An array of objects is a list of dictionaries.
        /// </summary>
        [TestMethod]
        public void Test_ArrayOfObjects()
        {
            var output = Read(
                @"{ ""profiles"": [ { ""id"": 1 }, { ""id"": 2 } ] }");

            Assert.IsInstanceOfType(output["profiles"], typeof(List<object>));
            var profiles = (List<object>)output["profiles"];
            Assert.AreEqual(2, profiles.Count);
            Assert.AreEqual(
                1, ((Dictionary<string, object>)profiles[0])["id"]);
            Assert.AreEqual(
                2, ((Dictionary<string, object>)profiles[1])["id"]);
        }

        /// <summary>
        /// An array holding an array is a list of objects, the inner array
        /// read in the same way.
        /// </summary>
        [TestMethod]
        public void Test_ArrayOfArrays()
        {
            var output = Read(@"{ ""nested"": [ [ ""a"", 1 ], ""b"" ] }");

            Assert.IsInstanceOfType(output["nested"], typeof(List<object>));
            var nested = (List<object>)output["nested"];
            Assert.AreEqual(2, nested.Count);
            CollectionAssert.AreEqual(
                new[] { "a", "1" }, (List<string>)nested[0]);
            Assert.AreEqual("b", nested[1]);
        }

        /// <summary>
        /// An array of other values is a list of each item's text.
        /// </summary>
        [TestMethod]
        public void Test_ArrayItemsText()
        {
            var output = Read(
                @"{ ""items"": [ ""text"", 12, -3, 1.25, true, false, " +
                @"null ] }");

            Assert.IsInstanceOfType(output["items"], typeof(List<string>));
            CollectionAssert.AreEqual(
                new[] { "text", "12", "-3", "1.25", "True", "False", null },
                (List<string>)output["items"]);
        }

        /// <summary>
        /// A whole number in an array keeps all its digits, whatever its
        /// size.
        /// </summary>
        [TestMethod]
        public void Test_ArrayItemLargeNumber()
        {
            var output = Read(@"{ ""list"": [ 12345678901234567890 ] }");

            CollectionAssert.AreEqual(
                new[] { "12345678901234567890" },
                (List<string>)output["list"]);
        }

        /// <summary>
        /// An empty array is an empty list of strings.
        /// </summary>
        [TestMethod]
        public void Test_EmptyArray()
        {
            var output = Read(@"{ ""empty"": [] }");

            Assert.IsInstanceOfType(output["empty"], typeof(List<string>));
            Assert.AreEqual(0, ((List<string>)output["empty"]).Count);
        }

        /// <summary>
        /// JSON that is not an object is not read.
        /// </summary>
        [TestMethod]
        public void Test_NotAnObject()
        {
            Assert.ThrowsExactly<JsonException>(() => Read(@"[ 1, 2 ]"));
        }

        /// <summary>
        /// The converter only reads.
        /// </summary>
        [TestMethod]
        public void Test_WriteNotSupported()
        {
            Assert.ThrowsExactly<NotSupportedException>(
                () => JsonSerializer.Serialize(
                    new Dictionary<string, object>(), JSON_OPTIONS));
        }
    }
}
