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

using FiftyOne.Pipeline.JsonBuilder;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.Serialization;
using System.Text.Json.Serialization;

namespace FiftyOne.Pipeline.JsonBuilderElementTests
{
    /// <summary>
    /// The text written for a value of a type that an element of somebody's
    /// own may give, beyond the types the 51Degrees elements use.
    /// </summary>
    [TestClass]
    public class JsonTextTypesTests
    {
        /// <summary>
        /// An attribute of another library with the name the writer reads.
        /// </summary>
        private static class OtherLibrary
        {
            [AttributeUsage(AttributeTargets.Property)]
            public sealed class JsonIgnoreAttribute : Attribute
            {
            }
        }

        public class Ignoring
        {
            [JsonIgnore]
            public int First { get; set; } = 1;

            [OtherLibrary.JsonIgnore]
            public int Second { get; set; } = 2;

            [IgnoreDataMember]
            public int Third = 3;

            public int Written { get; set; } = 4;
        }

        [DataContract]
        public class Contract
        {
            [DataMember(Name = "named")]
            public int Listed { get; set; } = 1;

            [DataMember]
            public int Plain { get; set; } = 2;

            public int NotListed { get; set; } = 3;
        }

        public class Parent
        {
            public int Value { get; set; } = 1;
        }

        public class Hiding : Parent
        {
            public new string Value { get; set; } = "child";
        }

        private static IEnumerable<object[]> Values()
        {
            yield return new object[] { new Ignoring(), "{\"Written\":4}" };
            yield return new object[]
                { new Contract(), "{\"named\":1,\"Plain\":2}" };
            yield return new object[]
                { new Hiding(), "{\"Value\":\"child\"}" };
            yield return new object[]
                { new DateOnly(2027, 1, 2), "\"2027-01-02\"" };
            yield return new object[]
                { new TimeOnly(1, 2, 3), "\"01:02:03\"" };
            yield return new object[]
                { new TimeOnly(1, 2, 3, 40), "\"01:02:03.04\"" };
            yield return new object[] { new Version(1, 2, 3), "\"1.2.3\"" };
            yield return new object[]
                { CultureInfo.GetCultureInfo("en-GB"), "\"en-GB\"" };
            yield return new object[] { (Half)1.5, "\"1.5\"" };
            yield return new object[]
                { new[,] { { 1, 2 }, { 3, 4 } }, "[[1,2],[3,4]]" };
            yield return new object[] { new int[0, 2], "[]" };
            yield return new object[]
            {
                new Dictionary<DateOnly, int> { [new DateOnly(2027, 1, 2)] = 1 },
                "{\"2027-01-02\":1}"
            };
            yield return new object[]
            {
                new Dictionary<double, int> { [1.5] = 1 }, "{\"1.5\":1}"
            };
        }

        /// <summary>
        /// Each value is written as the packages that used Newtonsoft.Json
        /// wrote it.
        /// </summary>
        [TestMethod]
        [DynamicData(nameof(Values))]
        public void JsonText_OwnTypes_Unchanged(object value, string expected)
        {
            Assert.AreEqual(expected, JsonText.Serialize(value));
        }

        /// <summary>
        /// The text is the same where the host's culture writes dates and
        /// numbers another way.
        /// </summary>
        [TestMethod]
        [DynamicData(nameof(Values))]
        public void JsonText_OwnTypes_SameInAnotherCulture(
            object value, string expected)
        {
            var culture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                Assert.AreEqual(expected, JsonText.Serialize(value));
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
            }
        }
    }
}
