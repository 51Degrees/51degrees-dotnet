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

using FiftyOne.Pipeline.AgentSignature.Parsing;
using FiftyOne.Pipeline.AgentSignature.Verification;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Text;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The signature base is built only where it holds no more than
    /// <see cref="Constants.MAX_SIGNATURE_BASE_BYTES"/>.
    /// </summary>
    [TestClass]
    public class SignatureBaseLimitTests
    {
        private const string Params = "(\"a\");created=1";

        /// <summary>
        /// A base of exactly the limit is built, and one a byte longer is
        /// not, and is reported as too large.
        /// </summary>
        /// <param name="over">How many bytes over the limit.</param>
        /// <param name="built">Whether the base is built.</param>
        [TestMethod]
        [DataRow(0, true)]
        [DataRow(1, false)]
        public void BaseIsBuiltUpToTheLimit(int over, bool built)
        {
            Assert.IsTrue(StructuredFieldParser.TryParseItem(
                "\"a\"", out var component));
            // "a": <value>\n"@signature-params": <params>
            var fixedBytes = "\"a\": \n\"@signature-params\": ".Length +
                Params.Length;
            var value = new string(
                'v', Constants.MAX_SIGNATURE_BASE_BYTES - fixedBytes + over);

            var result = SignatureBase.TryBuild(
                new List<SfItem>() { component },
                Params,
                new ValueResolver(value),
                out var text,
                out var tooLarge);

            Assert.AreEqual(built, result);
            Assert.AreEqual(built == false, tooLarge);
            if (built)
            {
                Assert.AreEqual(
                    Constants.MAX_SIGNATURE_BASE_BYTES,
                    Encoding.UTF8.GetByteCount(text));
            }
            else
            {
                Assert.IsNull(text);
            }
        }

        /// <summary>
        /// A value with a character outside ASCII cannot be rebuilt, which
        /// is found before its length is looked at.
        /// </summary>
        /// <param name="length">How many characters it has.</param>
        [TestMethod]
        [DataRow(1)]
        [DataRow(Constants.MAX_SIGNATURE_BASE_BYTES)]
        public void AValueOutsideAsciiIsNotBuilt(int length)
        {
            Assert.IsTrue(StructuredFieldParser.TryParseItem(
                "\"a\"", out var component));
            var value = new string('é', length);

            var result = SignatureBase.TryBuild(
                new List<SfItem>() { component },
                Params,
                new ValueResolver(value),
                out var text,
                out var tooLarge);

            Assert.IsFalse(result);
            Assert.IsFalse(tooLarge);
            Assert.IsNull(text);
        }

        private sealed class ValueResolver : IComponentResolver
        {
            private readonly string _value;

            public ValueResolver(string value)
            {
                _value = value;
            }

            public bool TryResolve(
                string name,
                SfItem component,
                out string value)
            {
                value = _value;
                return true;
            }
        }
    }
}
