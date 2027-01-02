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
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FiftyOne.Pipeline.JsonBuilder
{
    /// <summary>
    /// Writes values as JSON text, in the form the Pipeline API has always
    /// written them, so that pages and the other languages see the same
    /// text.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>A double or float in the runtime's round trip form, with
    /// <c>.0</c> added when the text has no decimal point or exponent, and
    /// NaN and the infinities as the strings <c>"NaN"</c>,
    /// <c>"Infinity"</c> and <c>"-Infinity"</c>. A decimal with <c>.0</c>
    /// added when it has no decimal point.</item>
    /// <item>In a string, <c>"</c> and <c>\</c> escaped, <c>\b</c>,
    /// <c>\f</c>, <c>\n</c>, <c>\r</c> and <c>\t</c> for those characters,
    /// and <c>\u</c> with four lower case hex digits for the other
    /// characters below U+0020 and for U+0085, U+2028 and U+2029. Every
    /// other character is written as it is.</item>
    /// <item>Dates in the ISO 8601 round trip form, a byte array in base 64,
    /// an enum as its number.</item>
    /// <item>A dictionary as an object, and any other sequence as an array,
    /// with an array inside it for each further dimension.</item>
    /// <item>A value of any other type that converts to text, such as a
    /// version or a date without a time, as that text.</item>
    /// <item>Any other object as an object of its public fields and then its
    /// public properties. One with a <c>JsonIgnore</c> or
    /// <c>IgnoreDataMember</c> attribute is left out. A data contract has the
    /// members it lists instead, whatever their access, with the names and
    /// the order it gives them.</item>
    /// <item>Indented text uses two spaces for each level, <c>": "</c>
    /// after a name, and the platform's line ending.</item>
    /// </list>
    /// </remarks>
    public static class JsonText
    {
        /// <summary>
        /// The value as compact JSON text, with names as they are.
        /// </summary>
        /// <param name="value">
        /// The value to write.
        /// </param>
        /// <returns>
        /// The JSON text.
        /// </returns>
        public static string Serialize(object value)
        {
            return Write(value, false, null, null);
        }

        /// <summary>
        /// The value as JSON text.
        /// </summary>
        /// <param name="value">
        /// The value to write.
        /// </param>
        /// <param name="indented">
        /// True for indented text.
        /// </param>
        /// <param name="names">
        /// Gives the name written for each property name and dictionary key,
        /// or null to write them as they are.
        /// </param>
        /// <param name="converters">
        /// Converters for values of types the writer does not handle itself.
        /// Each writes its JSON with <see cref="Utf8JsonWriter"/>, and its
        /// text is copied into the output as it wrote it, apart from the
        /// layout and the escaping of strings.
        /// </param>
        internal static string Write(
            object value,
            bool indented,
            Func<string, string> names,
            IReadOnlyList<JsonConverter> converters)
        {
            var output = new StringWriter(CultureInfo.InvariantCulture);
            new Writer(output, indented, names, converters).WriteValue(value);
            return output.ToString();
        }

        /// <summary>
        /// What the writer needs to know of a type, found once for each type.
        /// </summary>
        private sealed class Shape
        {
            // An application can give Newtonsoft.Json's own objects as
            // values. Their types are known by name, as this package doesn't
            // use that library.
            private const string TokenType = "Newtonsoft.Json.Linq.JToken";
            private const string TokenValueType = "Newtonsoft.Json.Linq.JValue";
            private const string TokenRawType = "Newtonsoft.Json.Linq.JRaw";

            public readonly PropertyInfo LazyValue;
            public readonly PropertyInfo Weighting;
            public readonly PropertyInfo WeightedValue;
            public readonly PropertyInfo PairKey;
            public readonly PropertyInfo PairValue;
            public readonly Member[] Members;
            public readonly TypeConverter Text;
            public readonly PropertyInfo TokenValue;
            public readonly bool IsToken;
            public readonly bool IsRaw;

            public Shape(Type type)
            {
                for (var t = type; t != null; t = t.BaseType)
                {
                    if (t.IsGenericType &&
                        t.GetGenericTypeDefinition() == typeof(Lazy<>))
                    {
                        LazyValue = type.GetProperty(nameof(Lazy<string>.Value));
                        break;
                    }
                }
                var interfaces = type.GetInterfaces();
                if (interfaces.Any(i => i.IsGenericType &&
                    i.GetGenericTypeDefinition() == typeof(IWeightedValue<>)))
                {
                    Weighting = type.GetProperty(
                        nameof(IWeightedValue<string>.RawWeighting));
                    WeightedValue = type.GetProperty(
                        nameof(IWeightedValue<string>.Value));
                }
                // A dictionary that is only a generic dictionary is written
                // as an object of its key value pairs.
                var dictionary = interfaces.FirstOrDefault(i => i.IsGenericType &&
                    (i.GetGenericTypeDefinition() == typeof(IDictionary<,>) ||
                    i.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)));
                if (dictionary != null &&
                    typeof(IDictionary).IsAssignableFrom(type) == false)
                {
                    var pair = typeof(KeyValuePair<,>).MakeGenericType(
                        dictionary.GetGenericArguments());
                    PairKey = pair.GetProperty("Key");
                    PairValue = pair.GetProperty("Value");
                }
                Text = TextConverter(type);
                for (var t = type; t != null; t = t.BaseType)
                {
                    IsToken |= t.FullName == TokenType;
                    IsRaw |= t.FullName == TokenRawType;
                    if (t.FullName == TokenValueType)
                    {
                        TokenValue = t.GetProperty("Value");
                    }
                }
                Members = GetMembers(type, IsDataContract(type));
            }

            private const BindingFlags Declared = BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.DeclaredOnly;

            /// <summary>
            /// The members to write, in order. They are the public instance
            /// fields and then the properties, or every member that a data
            /// contract lists, whatever its access.
            /// </summary>
            private static Member[] GetMembers(Type type, bool contract)
            {
                var visible = BindingFlags.Public | BindingFlags.Instance |
                    (contract ?
                        BindingFlags.NonPublic | BindingFlags.Static : 0);
                IEnumerable<FieldInfo> fields = type.GetFields(visible);
                var properties = type.GetProperties(visible)
                    .Select(AsDeclared).ToList();
                if (contract)
                {
                    fields = fields.Concat(Bases(type).SelectMany(t =>
                        t.GetFields(Declared).Where(f => f.IsPrivate)));
                }
                AddHiddenOfBases(type, contract, properties);
                return fields
                    .Cast<MemberInfo>()
                    .Concat(properties.Where(p =>
                        p.GetIndexParameters().Length == 0 &&
                        p.GetGetMethod(contract) != null &&
                        IsSpan(p.PropertyType) == false))
                    .Where(m => m.IsDefined(
                        typeof(CompilerGeneratedAttribute), true) == false)
                    // Keeps the place of the first member of each name, even
                    // if another of that name is the one written.
                    .GroupBy(m => m.Name)
                    .SelectMany(sameName => sameName)
                    // A base type that isn't a contract itself lists none.
                    .Select(m => new Member(m, contract,
                        contract && IsDataContract(m.DeclaringType)))
                    .Where(m => m.IsWritten)
                    .GroupBy(m => m.Name)
                    .Select(MostDerived)
                    .OrderBy(m => m.Order)
                    .ToArray();
            }

            /// <summary>
            /// The member of the most derived type, which hides the others of
            /// its name.
            /// </summary>
            private static Member MostDerived(IEnumerable<Member> members) =>
                members.Aggregate((kept, next) =>
                    next.Info.DeclaringType.IsSubclassOf(
                        kept.Info.DeclaringType) ? next : kept);

            /// <summary>
            /// The property as the type that declares it has it. Through a
            /// derived type, a private accessor can't be seen.
            /// </summary>
            private static PropertyInfo AsDeclared(PropertyInfo property) =>
                property.DeclaringType == property.ReflectedType ||
                property.GetIndexParameters().Length > 0 ?
                    property :
                    property.DeclaringType.GetProperty(
                        property.Name,
                        Declared | BindingFlags.Public,
                        null,
                        property.PropertyType,
                        Type.EmptyTypes,
                        null) ?? property;

            /// <summary>
            /// Add the properties that reflection leaves out of the type's
            /// own. They are the public ones that another hides, and for a
            /// data contract those of the base types that aren't public. One
            /// of these takes the place of another of its name that isn't
            /// public and doesn't override it, so the base type's own is the
            /// one written.
            /// </summary>
            private static void AddHiddenOfBases(
                Type type, bool contract, List<PropertyInfo> properties)
            {
                foreach (var hidden in Bases(type).SelectMany(t =>
                    t.GetProperties(
                        BindingFlags.Public | BindingFlags.Instance |
                        BindingFlags.DeclaredOnly |
                        (contract ? Declared : 0))))
                {
                    if (IsPublic(hidden))
                    {
                        if (properties.Any(p => p.Name == hidden.Name &&
                            (p.DeclaringType == hidden.DeclaringType ||
                                (contract == false && IsPublic(p) &&
                                    Member.IsIgnored(p, false) == false) ||
                                Overrides(p, hidden))) == false)
                        {
                            properties.Add(hidden);
                        }
                        continue;
                    }
                    var index = properties.FindIndex(
                        p => p.Name == hidden.Name);
                    if (index < 0)
                    {
                        properties.Add(hidden);
                    }
                    else if (IsPublic(properties[index]) == false &&
                        Overrides(properties[index], hidden) == false)
                    {
                        properties[index] = hidden;
                    }
                }
            }

            private static bool IsPublic(PropertyInfo property) =>
                property.GetAccessors(true).Any(a => a.IsPublic);

            private static bool Overrides(PropertyInfo one, PropertyInfo other)
            {
                var accessor = one.GetAccessors(true)[0].GetBaseDefinition();
                return other.GetAccessors(true).Any(
                    a => a.GetBaseDefinition() == accessor);
            }

            /// <summary>
            /// The types the type derives from, the nearest first.
            /// </summary>
            private static IEnumerable<Type> Bases(Type type)
            {
                for (var t = type.BaseType; t != null; t = t.BaseType)
                {
                    yield return t;
                }
            }

            /// <summary>
            /// True if the type or one it derives from is a data contract.
            /// The attribute itself isn't inherited.
            /// </summary>
            private static bool IsDataContract(Type type)
            {
                for (var t = type; t != null; t = t.BaseType)
                {
                    if (t.IsDefined(typeof(DataContractAttribute), false))
                    {
                        return true;
                    }
                }
                return false;
            }

            /// <summary>
            /// The converter that gives the type's text, or null if it has
            /// none of its own.
            /// </summary>
            private static TypeConverter TextConverter(Type type)
            {
                var converter = TypeDescriptor.GetConverter(type);
                var own = converter.GetType() != typeof(TypeConverter) &&
                    (converter is ComponentConverter) == false &&
                    (converter is ReferenceConverter) == false &&
                    (converter is CollectionConverter) == false;
                return own && converter.CanConvertTo(typeof(string)) ?
                    converter : null;
            }

            /// <summary>
            /// True for a type such as a span, which reflection can't read.
            /// </summary>
            private static bool IsSpan(Type type) =>
                type.IsByRef || type.IsPointer ||
                type.GetCustomAttributes(false).Any(a => a.GetType().FullName ==
                    "System.Runtime.CompilerServices.IsByRefLikeAttribute");
        }

        /// <summary>
        /// A field or a property of an object, and how it is written.
        /// </summary>
        private sealed class Member
        {
            public readonly MemberInfo Info;
            public readonly string Name;
            public readonly int Order;
            public readonly bool IsWritten;
            private readonly bool _leavesOutDefault;
            private readonly object _default;

            public Member(MemberInfo info, bool contract, bool lists)
            {
                Info = info;
                var listed = lists ? Listed(info) : null;
                IsWritten = IsIgnored(info, contract) == false &&
                    (contract == false || listed != null);
                Name = listed?.Name ?? info.Name;
                // Any without an order has -1, so is before those with one.
                Order = listed?.Order ?? -1;
                _leavesOutDefault = listed?.EmitDefaultValue == false;
                if (_leavesOutDefault)
                {
                    var type = (info as FieldInfo)?.FieldType ??
                        ((PropertyInfo)info).PropertyType;
                    var given = info.GetCustomAttribute<DefaultValueAttribute>();
                    _default = given != null ? given.Value :
                        type.IsValueType ? Activator.CreateInstance(type) : null;
                }
            }

            /// <summary>
            /// True if the value is the member's default, and the data
            /// contract says to leave that out.
            /// </summary>
            public bool LeavesOut(object value) =>
                _leavesOutDefault && (Equals(value, _default) ||
                    IsSameNumber(value, _default));

            /// <summary>
            /// True if the two are of different number types, such as an int
            /// for a long, and are the same whole number or as good as the
            /// same fractional one.
            /// </summary>
            private static bool IsSameNumber(object one, object other)
            {
                if (one == null || other == null ||
                    one.GetType() == other.GetType())
                {
                    return false;
                }
                if (IsWhole(one) && IsWhole(other))
                {
                    return Convert.ToDecimal(one, CultureInfo.InvariantCulture)
                        == Convert.ToDecimal(other, CultureInfo.InvariantCulture);
                }
                if (IsFractional(one) && IsFractional(other))
                {
                    var a = Convert.ToDouble(one, CultureInfo.InvariantCulture);
                    var b = Convert.ToDouble(other, CultureInfo.InvariantCulture);
                    // Allows for what rounding to another type can change.
                    return a == b || Math.Abs(a - b) <
                        (Math.Abs(a) + Math.Abs(b) + 10) * DoubleRounding;
                }
                return false;
            }

            /// <summary>
            /// The gap between 1 and the next double.
            /// </summary>
            private const double DoubleRounding = 2.2204460492503131E-16;

            private static bool IsWhole(object value)
            {
                var code = Convert.GetTypeCode(value);
                return code >= TypeCode.SByte && code <= TypeCode.UInt64;
            }

            private static bool IsFractional(object value)
            {
                var code = Convert.GetTypeCode(value);
                return code >= TypeCode.Single && code <= TypeCode.Decimal;
            }

            /// <summary>
            /// The member's value. An error from a property is a JSON error,
            /// so that the builder reports it as one.
            /// </summary>
            public object Read(object value)
            {
                if (Info is FieldInfo field)
                {
                    return field.GetValue(value);
                }
                try
                {
                    return ((PropertyInfo)Info).GetValue(value);
                }
                catch (TargetInvocationException ex)
                {
                    throw new JsonException(
                        $"Error getting value from '{Info.Name}' on " +
                        $"'{value.GetType()}'.",
                        ex.InnerException);
                }
            }

            /// <summary>
            /// The attribute that lists the member in a data contract, which
            /// a property that overrides another takes from it.
            /// </summary>
            private static DataMemberAttribute Listed(MemberInfo member)
            {
                var listed = member.GetCustomAttribute<DataMemberAttribute>();
                var slot = (member as PropertyInfo)?
                    .GetGetMethod(true)?.GetBaseDefinition();
                for (var t = member.DeclaringType.BaseType;
                    listed == null && slot != null && t != null;
                    t = t.BaseType)
                {
                    listed = t.GetProperties(
                            BindingFlags.Public |
                            BindingFlags.Instance | BindingFlags.DeclaredOnly)
                        .FirstOrDefault(p => p.GetGetMethod(true)?
                            .GetBaseDefinition() == slot)?
                        .GetCustomAttribute<DataMemberAttribute>();
                }
                return listed;
            }

            /// <summary>
            /// True if an attribute of any JSON library says to leave the
            /// member out, or one of data contracts where the type isn't a
            /// contract. Attributes are compared by name, so no library is
            /// needed to read them.
            /// </summary>
            public static bool IsIgnored(MemberInfo member, bool contract) =>
#pragma warning disable SYSLIB0050 // Reads the attribute, serializes nothing
                (member is FieldInfo field && field.IsNotSerialized) ||
#pragma warning restore SYSLIB0050
                Attribute.GetCustomAttributes(member, true).Any(a =>
                    a.GetType().Name == "JsonIgnoreAttribute" ||
                    (contract == false &&
                        a.GetType().Name == "IgnoreDataMemberAttribute"));
        }

        private static readonly ConcurrentDictionary<Type, Shape> Shapes =
            new ConcurrentDictionary<Type, Shape>();

        /// <summary>
        /// The options made for a converter, and the names they are for.
        /// </summary>
        private sealed class ConverterOptions
        {
            public JsonSerializerOptions Options;
            public bool HasNames;
            public Func<string, string> Names;
        }

        private static readonly ConditionalWeakTable<JsonConverter, ConverterOptions>
            Options = new ConditionalWeakTable<JsonConverter, ConverterOptions>();

        /// <summary>
        /// Gives each property name and dictionary key the name the writer
        /// writes, for the values a converter writes.
        /// </summary>
        private sealed class NamePolicy : JsonNamingPolicy
        {
            private readonly Func<string, string> _names;

            public NamePolicy(Func<string, string> names)
            {
                _names = names;
            }

            public override string ConvertName(string name) => _names(name);
        }

        /// <summary>
        /// Writes one value, keeping the objects it is inside to leave out a
        /// value that refers back to one of them.
        /// </summary>
        private sealed class Writer
        {
            private readonly TextWriter _output;
            private readonly bool _indented;
            private readonly Func<string, string> _names;
            private readonly bool _hasNames;
            private readonly IReadOnlyList<JsonConverter> _converters;
            private readonly List<object> _parents = new List<object>();
            private int _depth;

            private static readonly Func<string, string> AsIs = n => n;

            public Writer(
                TextWriter output,
                bool indented,
                Func<string, string> names,
                IReadOnlyList<JsonConverter> converters)
            {
                _output = output;
                _indented = indented;
                _hasNames = names != null;
                _names = names ?? AsIs;
                _converters = converters ?? Array.Empty<JsonConverter>();
            }

            public void WriteValue(object value)
            {
                if (value == null || value is DBNull)
                {
                    _output.Write("null");
                    return;
                }
                // The values the builder has always handled itself, ahead of
                // any converter added.
                switch (value)
                {
                    case IAspectPropertyValue apv:
                        WriteInside(value, () =>
                            WriteValue(apv.HasValue ? apv.Value : null));
                        return;
                    case JavaScript javaScript:
                        WriteText(javaScript.ToString());
                        return;
                    case IPAddress address:
                        WriteValue(address.ToString());
                        return;
                    case IJsonAsSent sent:
                        new Writer(_output, _indented, null, null)
                        {
                            _depth = _depth,
                        }.WriteValue(sent.AsSent);
                        return;
                }
                var type = value.GetType();
                var shape = Shapes.GetOrAdd(type, s => new Shape(s));
                if (shape.LazyValue != null)
                {
                    WriteInside(value, () => WriteValue(shape.LazyValue.GetValue(value)));
                    return;
                }
                if (shape.Weighting != null)
                {
                    WriteInside(value, () => WriteEntries(new[]
                    {
                        Entry(nameof(IWeightedValue<string>.RawWeighting),
                            shape.Weighting.GetValue(value)),
                        Entry(nameof(IWeightedValue<string>.Value),
                            shape.WeightedValue.GetValue(value)),
                    }));
                    return;
                }
                if (shape.IsToken)
                {
                    WriteToken(value, shape);
                    return;
                }
                // A converter added is used for any other type, numbers and
                // strings included.
                if (_converters.Count > 0)
                {
                    var converter = _converters.FirstOrDefault(c => c.CanConvert(type));
                    if (converter != null)
                    {
                        WriteInside(value, () => WriteConverted(value, type, converter));
                        return;
                    }
                }
                if (WritePrimitive(value))
                {
                    return;
                }
                switch (value)
                {
                    case IDictionary dictionary:
                        WriteInside(value, () => WriteEntries(
                            DictionaryEntries(dictionary)));
                        return;
                    case IEnumerable sequence when shape.PairKey != null:
                        WriteInside(value, () => WriteEntries(
                            PairEntries(sequence, shape)));
                        return;
                    case Array array when array.Rank > 1:
                        WriteInside(value, () => WriteDimension(
                            array, new int[array.Rank], 0));
                        return;
                    case IEnumerable sequence:
                        WriteInside(value, () => WriteItems(sequence));
                        return;
                    case Type named:
                        WriteString(named.AssemblyQualifiedName);
                        return;
                }
                var dayOrTime = DayOrTimeText(value);
                if (dayOrTime != null)
                {
                    WriteString(dayOrTime);
                    return;
                }
                if (shape.Text != null)
                {
                    WriteString(shape.Text.ConvertToInvariantString(value));
                    return;
                }
                WriteInside(value, () => WriteEntries(Members(value, shape)));
            }

            /// <summary>
            /// Writes one of Newtonsoft.Json's own values as the JSON it
            /// holds, with its names as they are.
            /// </summary>
            private void WriteToken(object token, Shape shape)
            {
                var writer = new Writer(_output, _indented, null, null)
                {
                    _depth = _depth,
                };
                if (shape.IsRaw)
                {
                    _output.Write(shape.TokenValue.GetValue(token));
                }
                else if (shape.TokenValue != null)
                {
                    writer.WriteValue(shape.TokenValue.GetValue(token));
                }
                else if (shape.PairKey != null)
                {
                    writer.WriteEntries(((IEnumerable)token).Cast<object>()
                        .Select(TokenEntry));
                }
                else
                {
                    writer.WriteItems((IEnumerable)token);
                }
            }

            private static KeyValuePair<string, object> TokenEntry(object property)
            {
                var type = property.GetType();
                return Entry(
                    (string)type.GetProperty("Name").GetValue(property),
                    type.GetProperty("Value").GetValue(property));
            }

            /// <summary>
            /// The entries of a dictionary that is only a generic dictionary,
            /// from the key value pairs it gives.
            /// </summary>
            private static IEnumerable<KeyValuePair<string, object>> PairEntries(
                IEnumerable pairs, Shape shape)
            {
                foreach (var pair in pairs)
                {
                    yield return Entry(
                        KeyText(shape.PairKey.GetValue(pair)),
                        shape.PairValue.GetValue(pair));
                }
            }

            /// <summary>
            /// The entries of the dictionary. Its own enumerator gives
            /// <see cref="DictionaryEntry"/> items, where enumerating it as a
            /// sequence can give a generic dictionary's key value pairs.
            /// </summary>
            private static IEnumerable<KeyValuePair<string, object>> DictionaryEntries(
                IDictionary dictionary)
            {
                var entries = dictionary.GetEnumerator();
                while (entries.MoveNext())
                {
                    yield return Entry(KeyText(entries.Key), entries.Value);
                }
            }

            private static KeyValuePair<string, object> Entry(
                string name, object value) =>
                new KeyValuePair<string, object>(name, value);

            /// <summary>
            /// The object's members, with their values.
            /// </summary>
            private static IEnumerable<KeyValuePair<string, object>> Members(
                object value, Shape shape)
            {
                foreach (var member in shape.Members)
                {
                    var read = member.Read(value);
                    if (member.LeavesOut(read) == false)
                    {
                        yield return Entry(member.Name, read);
                    }
                }
            }

            private static string KeyText(object key)
            {
                switch (key)
                {
                    case string text:
                        return text;
                    case DateTime date:
                        return date.ToString(DateFormat, CultureInfo.InvariantCulture);
                    case DateTimeOffset date:
                        return date.ToString(DateOffsetFormat, CultureInfo.InvariantCulture);
                }
                var dayOrTime = DayOrTimeText(key);
                if (dayOrTime != null)
                {
                    return dayOrTime;
                }
                var converter = Shapes.GetOrAdd(
                    key.GetType(), s => new Shape(s)).Text;
                if (converter != null)
                {
                    return converter.ConvertToInvariantString(key);
                }
                switch (key)
                {
                    case IFormattable formattable:
                        return formattable.ToString(null, CultureInfo.InvariantCulture);
                    default:
                        return key.ToString();
                }
            }

            /// <summary>
            /// Runs the write with the value held as a parent, so that a value
            /// inside it that refers back to it is left out.
            /// </summary>
            private void WriteInside(object value, Action write)
            {
                _parents.Add(value);
                try
                {
                    write();
                }
                finally
                {
                    _parents.RemoveAt(_parents.Count - 1);
                }
            }

            /// <summary>
            /// True if the value is one of the objects being written, so
            /// writing it would never end. Null, numbers and strings never
            /// are.
            /// </summary>
            private bool RefersBack(object value)
            {
                if (value == null || IsPrimitive(value))
                {
                    return false;
                }
                return _parents.Contains(value);
            }

            private void WriteEntries(IEnumerable<KeyValuePair<string, object>> entries)
            {
                var any = false;
                _output.Write('{');
                _depth++;
                foreach (var entry in entries)
                {
                    if (RefersBack(entry.Value))
                    {
                        continue;
                    }
                    if (any)
                    {
                        _output.Write(',');
                    }
                    any = true;
                    NewLine();
                    WriteString(_names(entry.Key));
                    _output.Write(_indented ? ": " : ":");
                    WriteValue(entry.Value);
                }
                _depth--;
                if (any)
                {
                    NewLine();
                }
                _output.Write('}');
            }

            private void WriteItems(IEnumerable items)
            {
                var any = false;
                _output.Write('[');
                _depth++;
                foreach (var item in items)
                {
                    if (RefersBack(item))
                    {
                        continue;
                    }
                    if (any)
                    {
                        _output.Write(',');
                    }
                    any = true;
                    NewLine();
                    WriteValue(item);
                }
                _depth--;
                if (any)
                {
                    NewLine();
                }
                _output.Write(']');
            }

            /// <summary>
            /// Writes one dimension of an array, with the items of the next
            /// one inside each of its own.
            /// </summary>
            private void WriteDimension(Array array, int[] indices, int dimension)
            {
                var first = array.GetLowerBound(dimension);
                var last = array.GetUpperBound(dimension);
                _output.Write('[');
                _depth++;
                for (var i = first; i <= last; i++)
                {
                    if (i > first)
                    {
                        _output.Write(',');
                    }
                    NewLine();
                    indices[dimension] = i;
                    if (dimension == array.Rank - 1)
                    {
                        WriteValue(array.GetValue(indices));
                    }
                    else
                    {
                        WriteDimension(array, indices, dimension + 1);
                    }
                }
                _depth--;
                if (last >= first)
                {
                    NewLine();
                }
                _output.Write(']');
            }

            private void NewLine()
            {
                if (_indented)
                {
                    _output.Write(Environment.NewLine);
                    _output.Write(new string(' ', _depth * 2));
                }
            }

            /// <summary>
            /// Writes the value with the converter, then copies the JSON it
            /// wrote into the output with this writer's layout and string
            /// escaping, and its names and numbers as the converter wrote
            /// them.
            /// </summary>
            private void WriteConverted(object value, Type type, JsonConverter converter)
            {
                var options = OptionsFor(converter);
                var bytes = JsonSerializer.SerializeToUtf8Bytes(value, type, options);
                using (var document = JsonDocument.Parse(bytes))
                {
                    WriteElement(document.RootElement);
                }
            }

            /// <summary>
            /// The options to write with the converter, made once for it and
            /// the names.
            /// </summary>
            private JsonSerializerOptions OptionsFor(JsonConverter converter)
            {
                var made = Options.GetOrCreateValue(converter);
                lock (made)
                {
                    if (made.Options == null ||
                        made.HasNames != _hasNames ||
                        made.Names != _names)
                    {
                        var options = new JsonSerializerOptions
                        {
                            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                            NumberHandling =
                                JsonNumberHandling.AllowNamedFloatingPointLiterals,
                            ReferenceHandler = ReferenceHandler.IgnoreCycles,
                        };
                        if (_hasNames)
                        {
                            options.PropertyNamingPolicy = new NamePolicy(_names);
                            options.DictionaryKeyPolicy =
                                options.PropertyNamingPolicy;
                        }
                        options.Converters.Add(converter);
                        made.Options = options;
                        made.HasNames = _hasNames;
                        made.Names = _names;
                    }
                    return made.Options;
                }
            }

            private void WriteElement(JsonElement element)
            {
                switch (element.ValueKind)
                {
                    case JsonValueKind.Object:
                        var anyProperty = false;
                        _output.Write('{');
                        _depth++;
                        foreach (var property in element.EnumerateObject())
                        {
                            if (anyProperty)
                            {
                                _output.Write(',');
                            }
                            anyProperty = true;
                            NewLine();
                            WriteString(property.Name);
                            _output.Write(_indented ? ": " : ":");
                            WriteElement(property.Value);
                        }
                        _depth--;
                        if (anyProperty)
                        {
                            NewLine();
                        }
                        _output.Write('}');
                        break;
                    case JsonValueKind.Array:
                        var anyItem = false;
                        _output.Write('[');
                        _depth++;
                        foreach (var item in element.EnumerateArray())
                        {
                            if (anyItem)
                            {
                                _output.Write(',');
                            }
                            anyItem = true;
                            NewLine();
                            WriteElement(item);
                        }
                        _depth--;
                        if (anyItem)
                        {
                            NewLine();
                        }
                        _output.Write(']');
                        break;
                    case JsonValueKind.String:
                        WriteString(element.GetString());
                        break;
                    default:
                        _output.Write(element.GetRawText());
                        break;
                }
            }

            private const string DateFormat =
                "yyyy'-'MM'-'dd'T'HH':'mm':'ss.FFFFFFFK";

            private const string DateOffsetFormat =
                "yyyy'-'MM'-'dd'T'HH':'mm':'ss.FFFFFFFzzz";

            private const string DayFormat = "yyyy'-'MM'-'dd";

            private const string TimeFormat = "HH':'mm':'ss.FFFFFFF";

            /// <summary>
            /// The text of a date without a time, or a time without a date,
            /// or null for any other value. The .NET Standard build has
            /// neither type, and runs where they exist, so both are known by
            /// name.
            /// </summary>
            private static string DayOrTimeText(object value)
            {
                string format;
                switch (value.GetType().FullName)
                {
                    case "System.DateOnly":
                        format = DayFormat;
                        break;
                    case "System.TimeOnly":
                        format = TimeFormat;
                        break;
                    default:
                        return null;
                }
                return ((IFormattable)value).ToString(
                    format, CultureInfo.InvariantCulture);
            }

            private static bool IsPrimitive(object value) =>
                value is string || value is char || value is bool ||
                value is Enum || value is DateTime || value is DateTimeOffset ||
                value is Guid || value is TimeSpan || value is Uri ||
                value is byte[] || value is BigInteger ||
                value is sbyte || value is byte || value is short ||
                value is ushort || value is int || value is uint ||
                value is long || value is ulong || value is float ||
                value is double || value is decimal;

            private bool WritePrimitive(object value)
            {
                switch (value)
                {
                    case string text:
                        WriteString(text);
                        return true;
                    case char character:
                        WriteString(character.ToString());
                        return true;
                    case bool flag:
                        _output.Write(flag ? "true" : "false");
                        return true;
                    case Enum enumValue:
                        _output.Write(Convert.ToString(
                            Convert.ChangeType(enumValue,
                                Enum.GetUnderlyingType(enumValue.GetType()),
                                CultureInfo.InvariantCulture),
                            CultureInfo.InvariantCulture));
                        return true;
                    case double number:
                        WriteFloating(number,
                            number.ToString("R", CultureInfo.InvariantCulture));
                        return true;
                    case float number:
                        WriteFloating(number,
                            number.ToString("R", CultureInfo.InvariantCulture));
                        return true;
                    case decimal number:
                        var decimalText = number.ToString(CultureInfo.InvariantCulture);
                        _output.Write(decimalText.IndexOf('.') >= 0 ?
                            decimalText : decimalText + ".0");
                        return true;
                    case DateTime date:
                        WriteString(date.ToString(DateFormat, CultureInfo.InvariantCulture));
                        return true;
                    case DateTimeOffset date:
                        WriteString(date.ToString(DateOffsetFormat, CultureInfo.InvariantCulture));
                        return true;
                    case Guid guid:
                        WriteString(guid.ToString("D", CultureInfo.InvariantCulture));
                        return true;
                    case TimeSpan span:
                        WriteString(span.ToString(null, CultureInfo.InvariantCulture));
                        return true;
                    case Uri uri:
                        WriteString(uri.OriginalString);
                        return true;
                    case byte[] bytes:
                        WriteString(Convert.ToBase64String(bytes));
                        return true;
                    case BigInteger big:
                        _output.Write(big.ToString(CultureInfo.InvariantCulture));
                        return true;
                    case sbyte _:
                    case byte _:
                    case short _:
                    case ushort _:
                    case int _:
                    case uint _:
                    case long _:
                    case ulong _:
                        _output.Write(((IFormattable)value).ToString(
                            null, CultureInfo.InvariantCulture));
                        return true;
                    default:
                        return false;
                }
            }

            private void WriteFloating(double number, string text)
            {
                if (double.IsNaN(number))
                {
                    _output.Write("\"NaN\"");
                }
                else if (double.IsPositiveInfinity(number))
                {
                    _output.Write("\"Infinity\"");
                }
                else if (double.IsNegativeInfinity(number))
                {
                    _output.Write("\"-Infinity\"");
                }
                else if (text.IndexOf('.') >= 0 ||
                    text.IndexOf('E') >= 0 ||
                    text.IndexOf('e') >= 0)
                {
                    _output.Write(text);
                }
                else
                {
                    _output.Write(text);
                    _output.Write(".0");
                }
            }

            private void WriteText(string text)
            {
                if (text == null)
                {
                    _output.Write("null");
                }
                else
                {
                    WriteString(text);
                }
            }

            private void WriteString(string text)
            {
                _output.Write('"');
                var start = 0;
                for (var i = 0; i < text.Length; i++)
                {
                    var c = text[i];
                    string escaped;
                    switch (c)
                    {
                        case '"': escaped = "\\\""; break;
                        case '\\': escaped = "\\\\"; break;
                        case '\b': escaped = "\\b"; break;
                        case '\f': escaped = "\\f"; break;
                        case '\n': escaped = "\\n"; break;
                        case '\r': escaped = "\\r"; break;
                        case '\t': escaped = "\\t"; break;
                        case '\u0085':
                        case '\u2028':
                        case '\u2029':
                            escaped = Unicode(c);
                            break;
                        default:
                            escaped = c < ' ' ? Unicode(c) : null;
                            break;
                    }
                    if (escaped != null)
                    {
                        _output.Write(text.Substring(start, i - start));
                        _output.Write(escaped);
                        start = i + 1;
                    }
                }
                _output.Write(text.Substring(start));
                _output.Write('"');
            }

            private static string Unicode(char c) =>
                "\\u" + ((int)c).ToString("x4", CultureInfo.InvariantCulture);
        }
    }
}
