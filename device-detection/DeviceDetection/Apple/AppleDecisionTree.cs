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
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace FiftyOne.DeviceDetection.Apple
{
    /// <summary>
    /// Data class used to store details of the decision tree used by 
    /// <see cref="AppleProfileEngine"/> in memory.
    /// 
    /// The decision tree is used to determine the profile ID of the device(s) that match the 
    /// supplied evidence values.
    /// </summary>
    public class AppleDecisionTree
    {
        /// <summary>
        /// Options that accept comments and trailing commas in the JSON.
        /// </summary>
        private static readonly JsonDocumentOptions _options =
            new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            };

        /// <summary>
        /// The publish date of this decision tree
        /// </summary>
        public DateTime PublishDate { get; set; }

        /// <summary>
        /// The version number of this decision tree
        /// </summary>
        public Version Version { get; set; }

        /// <summary>
        /// The root node for this decision tree
        /// </summary>
        public IAppleDecisionTreeNode Root { get; set; }

        /// <summary>
        /// Static factory method to create an instance from a stream containing a JSON 
        /// representation of the decision tree.
        /// </summary>
        /// <param name="stream"></param>
        /// <returns></returns>
        public static AppleDecisionTree FromStream(Stream stream)
        {
            var tree = new AppleDecisionTree();

            // Read the text with a StreamReader so that its encoding
            // detection applies, then parse the data.
            string json;
            using (var sr = new StreamReader(stream))
            {
                json = sr.ReadToEnd();
            }
            using (var document = JsonDocument.Parse(json, _options))
            {
                var data = document.RootElement;
                tree.Version = TryGetProperty(data, "Version", out var version)
                    && version.ValueKind != JsonValueKind.Null ?
                    Version.Parse(GetText(version)) : null;
                tree.PublishDate = GetDate(data.GetProperty("PublishDate"));
                tree.Root = GetNode(
                    data.GetProperty("Data").EnumerateArray().ToArray(), 0);
            }

            return tree;
        }

        /// <summary>
        /// Get the specified node from the supplied array of nodes
        /// </summary>
        /// <param name="data"></param>
        /// <param name="index"></param>
        /// <returns></returns>
        private static IAppleDecisionTreeNode GetNode(
            JsonElement[] data,
            int index)
        {
            IAppleDecisionTreeNode result;
            var nodeData = data[index];

            // There is a 'v' property so create a standard node.
            if (TryGetProperty(nodeData, "v", out var v))
            {
                result = new AppleDecisionTreeNode()
                {
                    EvidenceValue = v.ValueKind == JsonValueKind.Array ?
                        GetText(v[0]) : GetText(v)
                };
            }
            // There is an 'r' property so create a range node.
            else if (TryGetProperty(nodeData, "r", out var r))
            {
                result = new AppleDecisionTreeNodeRange()
                {
                    EvidenceMin = GetFloat(r[0].GetProperty("a")),
                    EvidenceMax = GetFloat(r[0].GetProperty("b"))
                };
            } 
            // If this is the root node (index == 0) then it won't have a 'v' or 'r' property.
            // Just create a standard node.
            else if (index == 0)
            {
                result = new AppleDecisionTreeNode();
            }
            else
            {
                throw new Exception($"No 'v' or 'r' property for this node " +
                    $"({nodeData.GetRawText()})");
            }

            // Populate the common values
            result.EvidenceKey = TryGetProperty(nodeData, "m", out var m) &&
                m.ValueKind != JsonValueKind.Null ? GetText(m) : null;
            result.ProfileId = TryGetProperty(nodeData, "x", out var x) ? 
                (uint.TryParse(GetText(x), out uint idValue) ? (uint?)idValue : null) : null;

            // Populate child nodes
            if (TryGetProperty(nodeData, "n", out var n) &&
                n.ValueKind != JsonValueKind.Null)
            {
                foreach (var child in n.EnumerateArray())
                {
                    result.AddChild(GetNode(data, GetInt(child)));
                }
            }

            return result;
        }

        /// <summary>
        /// Return true if the element is an object with the specified
        /// property.
        /// </summary>
        /// <param name="element"></param>
        /// <param name="name"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        private static bool TryGetProperty(
            JsonElement element,
            string name,
            out JsonElement value)
        {
            value = default;
            return element.ValueKind == JsonValueKind.Object &&
                element.TryGetProperty(name, out value);
        }

        /// <summary>
        /// Get the text of a value: a string as it is, a number or a
        /// boolean formatted in the current culture, an empty string for
        /// null, and the JSON text of anything else.
        /// </summary>
        /// <param name="element"></param>
        /// <returns></returns>
        private static string GetText(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.String:
                    return element.GetString();
                case JsonValueKind.Number:
                    return element.TryGetInt64(out var whole) ?
                        whole.ToString(CultureInfo.CurrentCulture) :
                        element.GetDouble().ToString(
                            CultureInfo.CurrentCulture);
                case JsonValueKind.True:
                    return bool.TrueString;
                case JsonValueKind.False:
                    return bool.FalseString;
                case JsonValueKind.Null:
                    return string.Empty;
                default:
                    return element.GetRawText();
            }
        }

        /// <summary>
        /// Get a date from an ISO 8601 string, or from any other string
        /// the invariant culture can parse.
        /// </summary>
        /// <param name="element"></param>
        /// <returns></returns>
        private static DateTime GetDate(JsonElement element)
        {
            return element.ValueKind == JsonValueKind.String &&
                element.TryGetDateTime(out var date) ?
                date :
                DateTime.Parse(
                    GetText(element),
                    CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Get a single precision number from a number or a string.
        /// </summary>
        /// <param name="element"></param>
        /// <returns></returns>
        private static float GetFloat(JsonElement element)
        {
            return element.ValueKind == JsonValueKind.String ?
                float.Parse(
                    element.GetString(),
                    CultureInfo.InvariantCulture) :
                (float)element.GetDouble();
        }

        /// <summary>
        /// Get a whole number from a number or a string.
        /// </summary>
        /// <param name="element"></param>
        /// <returns></returns>
        private static int GetInt(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.String)
            {
                return Convert.ToInt32(
                    element.GetString(),
                    CultureInfo.InvariantCulture);
            }
            return element.TryGetInt32(out var whole) ?
                whole :
                Convert.ToInt32(element.GetDouble());
        }

    }
}
