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
using System.ComponentModel;
using System.Globalization;
using System.Runtime.Serialization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Newtonsoft.Json.Linq;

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

            [DataMember]
            private int _private = 5;

            private int _notListed = 6;
        }

        public class DerivedContract : Contract
        {
            public int Own { get; set; } = 4;
        }

        /// <summary>
        /// Members of every kind that a data contract can list.
        /// </summary>
        [DataContract]
        public class ContractBase
        {
            [DataMember]
            private int _same = 1;

            [DataMember]
            private int Hidden { get; set; } = 2;

            [DataMember]
            public int PrivateGetter { private get; set; } = 3;

            [DataMember]
            public virtual int Overridden { get; set; } = 4;

            [DataMember]
            public int Unlisted { get; set; } = 5;
        }

        [DataContract]
        public class ContractDerived : ContractBase
        {
            [DataMember]
            private int _same = 6;

            [DataMember]
            private int Hidden { get; set; } = 7;

            public override int Overridden { get; set; } = 8;

            public new string Unlisted { get; set; } = "not listed";

            [field: DataMember]
            public int BackingField { get; set; } = 9;

            [DataMember]
            private static int Static = 10;

            [DataMember, IgnoreDataMember]
            public int Both { get; set; } = 11;
        }

        [DataContract]
        public class ContractOrder
        {
            [DataMember(Order = 2)]
            public int Third { get; set; } = 3;

            [DataMember(Order = 1)]
            public int Second { get; set; } = 2;

            [DataMember]
            public int First { get; set; } = 1;
        }

        [DataContract]
        public class ContractDefaults
        {
            [DataMember(EmitDefaultValue = false)]
            public int Zero { get; set; }

            [DataMember(EmitDefaultValue = false)]
            public string Null { get; set; }

            [DataMember(EmitDefaultValue = false), DefaultValue(5)]
            public int Five { get; set; } = 5;

            [DataMember(EmitDefaultValue = false), DefaultValue(5)]
            public int NotFive { get; set; }
        }

        /// <summary>
        /// Not a data contract, so it lists nothing.
        /// </summary>
        public class PlainBase
        {
            [DataMember]
            public int Unlisted { get; set; } = 1;

            [DataMember]
            private int _unlisted = 2;
        }

        [DataContract]
        public class ContractOnPlain : PlainBase
        {
            [DataMember(Name = "base")]
            protected virtual int Both { get; set; } = 3;

            protected virtual int DerivedOnly { get; set; } = 4;
        }

        [DataContract]
        public class ContractOverriding : ContractOnPlain
        {
            [DataMember(Name = "derived")]
            protected override int Both { get; set; } = 5;

            [DataMember]
            protected override int DerivedOnly { get; set; } = 6;
        }

        [DataContract]
        public class ContractNumberDefaults
        {
            [DataMember(EmitDefaultValue = false), DefaultValue(5)]
            public long Long { get; set; } = 5;

            [DataMember(EmitDefaultValue = false), DefaultValue(0.5)]
            public float Float { get; set; } = 0.5F;

            [DataMember(EmitDefaultValue = false), DefaultValue(5)]
            public double WholeForFraction { get; set; } = 5;

            [DataMember(EmitDefaultValue = false), DefaultValue(5)]
            public long OtherLong { get; set; } = 6;

            [DataMember(EmitDefaultValue = false)]
            public double NearZero { get; set; } = 1E-15;
        }

        public class PrivateGetter : IgnoringBase
        {
            public new int Value { private get; set; } = 2;
        }

        public class IgnoringBase
        {
            public int Value { get; set; } = 1;
        }

        public class IgnoringDerived : IgnoringBase
        {
            [JsonIgnore]
            public new int Value { get; set; } = 2;
        }

        public class NotSerialized
        {
            [NonSerialized]
            public int Hidden = 1;

            public int Shown = 2;
        }

        public class Throwing
        {
            public int Value => throw new InvalidOperationException("No value");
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
                { new Contract(), "{\"_private\":5,\"named\":1,\"Plain\":2}" };
            yield return new object[]
                { new DerivedContract(), "{\"_private\":5,\"named\":1,\"Plain\":2}" };
            yield return new object[]
            {
                new ContractDerived(),
                "{\"_same\":6,\"Static\":10,\"Hidden\":2,\"Overridden\":8," +
                "\"Unlisted\":5,\"Both\":11,\"PrivateGetter\":3}"
            };
            yield return new object[]
            {
                new ContractOrder(),
                "{\"First\":1,\"Second\":2,\"Third\":3}"
            };
            yield return new object[]
                { new ContractDefaults(), "{\"NotFive\":0}" };
            yield return new object[]
                { new IgnoringDerived(), "{\"Value\":1}" };
            yield return new object[] { new PrivateGetter(), "{}" };
            yield return new object[]
            {
                new ContractOverriding(),
                "{\"derived\":5,\"DerivedOnly\":6}"
            };
            yield return new object[]
            {
                new ContractNumberDefaults(),
                "{\"WholeForFraction\":5.0,\"OtherLong\":6," +
                "\"NearZero\":1E-15}"
            };
            yield return new object[]
                { new NotSerialized(), "{\"Shown\":2}" };
            yield return new object[]
            {
                new JObject(
                    new JProperty("Name", new JValue("x")),
                    new JProperty("List", new JArray(
                        new JValue(1.0), new JValue(null),
                        new JRaw("{\"raw\": 1}")))),
                "{\"Name\":\"x\",\"List\":[1.0,null,{\"raw\": 1}]}"
            };
            yield return new object[]
                { new Hiding(), "{\"Value\":\"child\"}" };
            yield return new object[]
                { new[,] { { 1, 2 }, { 3, 4 } }, "[[1,2],[3,4]]" };
            yield return new object[] { new int[0, 2], "[]" };
            yield return new object[]
            {
                new Dictionary<double, int> { [1.5] = 1 }, "{\"1.5\":1}"
            };
            yield return new object[]
                { CultureInfo.GetCultureInfo("en-GB"), "\"en-GB\"" };
#if NET
            yield return new object[] { new Version(1, 2, 3), "\"1.2.3\"" };
            yield return new object[]
                { new DateOnly(2027, 1, 2), "\"2027-01-02\"" };
            yield return new object[]
                { DateOnly.MinValue, "\"0001-01-01\"" };
            yield return new object[]
                { TimeOnly.MinValue, "\"00:00:00\"" };
            yield return new object[]
            {
                new Dictionary<TimeOnly, int> { [new TimeOnly(1, 2, 3)] = 1 },
                "{\"01:02:03\":1}"
            };
            yield return new object[]
                { new TimeOnly(1, 2, 3), "\"01:02:03\"" };
            yield return new object[]
                { new TimeOnly(1, 2, 3, 40), "\"01:02:03.04\"" };
            yield return new object[] { (Half)1.5, "\"1.5\"" };
            yield return new object[]
            {
                new Dictionary<DateOnly, int> { [new DateOnly(2027, 1, 2)] = 1 },
                "{\"2027-01-02\":1}"
            };
#endif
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
        /// An error from a property is a JSON error, with the property's own
        /// error inside it.
        /// </summary>
        [TestMethod]
        public void JsonText_PropertyThrows_JsonException()
        {
            var error = Assert.ThrowsExactly<JsonException>(
                () => JsonText.Serialize(new Throwing()));

            StringAssert.Contains(error.Message, nameof(Throwing.Value));
            Assert.IsInstanceOfType<InvalidOperationException>(
                error.InnerException);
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
