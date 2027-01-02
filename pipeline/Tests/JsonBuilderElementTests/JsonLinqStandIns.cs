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

using System.Collections;
using System.Collections.Generic;

// Stand-ins for the objects of a library the tests don't reference. The
// writer knows them by these names and members.
namespace Newtonsoft.Json.Linq
{
    public abstract class JToken : IEnumerable
    {
        protected List<JToken> Items { get; } = new List<JToken>();

        public IEnumerator GetEnumerator() => Items.GetEnumerator();
    }

    public class JValue : JToken
    {
        public JValue(object value)
        {
            Value = value;
        }

        public object Value { get; }
    }

    public sealed class JRaw : JValue
    {
        public JRaw(string json) : base(json)
        {
        }
    }

    public sealed class JArray : JToken
    {
        public JArray(params JToken[] items)
        {
            Items.AddRange(items);
        }
    }

    public sealed class JProperty : JToken
    {
        public JProperty(string name, JToken value)
        {
            Name = name;
            Value = value;
        }

        public string Name { get; }

        public JToken Value { get; }
    }

    public sealed class JObject
        : JToken, IEnumerable<KeyValuePair<string, JToken>>,
        IReadOnlyDictionary<string, JToken>
    {
        private readonly Dictionary<string, JToken> _values =
            new Dictionary<string, JToken>();

        public JObject(params JProperty[] properties)
        {
            foreach (var property in properties)
            {
                Items.Add(property);
                _values[property.Name] = property.Value;
            }
        }

        public JToken this[string key] => _values[key];

        public IEnumerable<string> Keys => _values.Keys;

        public IEnumerable<JToken> Values => _values.Values;

        public int Count => _values.Count;

        public bool ContainsKey(string key) => _values.ContainsKey(key);

        public bool TryGetValue(string key, out JToken value) =>
            _values.TryGetValue(key, out value);

        IEnumerator<KeyValuePair<string, JToken>>
            IEnumerable<KeyValuePair<string, JToken>>.GetEnumerator() =>
            _values.GetEnumerator();
    }
}
