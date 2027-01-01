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

using FiftyOne.Pipeline.AgentSignature.Keys;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// How deeply a fetched JSON document may be nested.
    /// </summary>
    [TestClass]
    public class JsonDepthTests
    {
        /// <summary>
        /// A document of 64 levels, counting the outermost, is read, and one
        /// of 65 is not, whether the levels are arrays or objects and
        /// whether or not the innermost holds anything.
        /// </summary>
        /// <param name="levels">How many levels.</param>
        /// <param name="read">Whether the document is read.</param>
        [TestMethod]
        [DataRow(1, true)]
        [DataRow(64, true)]
        [DataRow(65, false)]
        public void SixtyFourLevelsAreRead(int levels, bool read)
        {
            // The outermost level is the object, and the innermost is what
            // follows the last array or object that holds another.
            foreach (var array in new[] { false, true })
            {
                foreach (var inner in new[] { "", "\"b\":1" })
                {
                    var middle = levels - 2;
                    var text = levels == 1
                        ? "{" + inner + "}"
                        : "{\"a\":" + (array
                            ? Repeat("[", middle) + "{" + inner + "}" +
                                Repeat("]", middle)
                            : Repeat("{\"a\":", middle) + "{" + inner +
                                "}" + Repeat("}", middle)) + "}";
                    Assert.AreEqual(
                        read, JsonReader.TryParseObject(text, out _), text);
                }
            }
        }

        private static string Repeat(string text, int count) =>
            string.Concat(Enumerable.Repeat(text, count));
    }
}
