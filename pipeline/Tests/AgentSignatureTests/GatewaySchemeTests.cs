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

using FiftyOne.Pipeline.AgentSignature.Parsing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// How the headers a gateway gives the scheme in are read.
    /// </summary>
    [TestClass]
    public class GatewaySchemeTests
    {
        private const string Http = "http";
        private const string Https = "https";
        private const string Nothing = "nothing";
        private const string NotRead = "not read";

        /// <summary>
        /// The 'proto' of the last element of Forwarded that has anything in
        /// it, by the grammar in section 4 of RFC 7239.
        /// </summary>
        /// <param name="value">The header.</param>
        /// <param name="expected">What it gives.</param>
        [TestMethod]
        [DataRow("proto=https", Https)]
        [DataRow("PROTO=https", Https)]
        [DataRow("Proto=HtTp", Http)]
        [DataRow("for=192.0.2.1;proto=https;by=203.0.113.43", Https)]
        [DataRow(";;proto=https;;", Https)]
        // White space next to a comma or at an end of the header.
        [DataRow(" \tfor=192.0.2.1;proto=https\t ", Https)]
        [DataRow("proto=http \t,\t proto=https", Https)]
        [DataRow("proto=http;\t, proto=https; ", Https)]
        // White space anywhere else but in quotes.
        [DataRow("for=192.0.2.1; proto=https", NotRead)]
        [DataRow("for=192.0.2.1 ;proto=https", NotRead)]
        [DataRow("for=192.0.2.1;\tproto=https", NotRead)]
        [DataRow("for=192.0.2.1\t;proto=https", NotRead)]
        [DataRow("; ;proto=https", NotRead)]
        [DataRow("for=a; by=b,proto=https", NotRead)]
        [DataRow("proto=\thttps", NotRead)]
        [DataRow("proto\t=https", NotRead)]
        // The last element.
        [DataRow("proto=http,proto=https", Https)]
        [DataRow("proto=https , proto=http", Http)]
        [DataRow("proto=https,for=192.0.2.1", Nothing)]
        [DataRow("proto=https,for=192.0.2.1,", Nothing)]
        [DataRow("proto=https,for=192.0.2.1,;", Nothing)]
        // An element that is only ';' is not an empty one.
        [DataRow("proto=https,;", Nothing)]
        [DataRow("proto=https,;,", Nothing)]
        [DataRow("proto=https, ;; , ,", Nothing)]
        [DataRow(";", Nothing)]
        [DataRow(" , ;; , ", Nothing)]
        [DataRow(";,proto=https", Https)]
        [DataRow(",proto=https", Https)]
        // Quoted strings, with the marks that part elements inside them.
        [DataRow("proto=\"https\"", Https)]
        [DataRow("proto=\"ht\\tps\"", Https)]
        [DataRow("for=\"[2001:db8::1]:4711\";proto=https", Https)]
        [DataRow("proto=https;for=\"a,proto=http\"", Https)]
        [DataRow("proto=https;for=\"a;proto=http\"", Https)]
        [DataRow("proto=https;for=\"a\\\",proto=http\"", Https)]
        [DataRow("proto=http;for=\"a\\\\\",proto=https", Https)]
        [DataRow("for=\"proto=http\"", Nothing)]
        [DataRow("for=\"\"", Nothing)]
        // A name that is not 'proto'.
        [DataRow("xproto=https", Nothing)]
        [DataRow("protox=https", Nothing)]
        // Nothing in it.
        [DataRow("", NotRead)]
        [DataRow(" \t", NotRead)]
        [DataRow(",", NotRead)]
        [DataRow(" , \t, ", NotRead)]
        // Neither scheme.
        [DataRow("proto=ftp", NotRead)]
        [DataRow("proto=\"\"", NotRead)]
        [DataRow("proto=\" https\"", NotRead)]
        [DataRow("proto=\"https \"", NotRead)]
        [DataRow("proto=\"http,https\"", NotRead)]
        [DataRow("proto=\"http\u017f\"", NotRead)]
        [DataRow("proto=http,proto=ftp", NotRead)]
        // It cannot be parsed, in the last element or before it.
        [DataRow("https", NotRead)]
        [DataRow("proto", NotRead)]
        [DataRow("proto=", NotRead)]
        [DataRow("=https", NotRead)]
        [DataRow("proto =https", NotRead)]
        [DataRow("proto= https", NotRead)]
        [DataRow("proto=https http", NotRead)]
        [DataRow("proto=\"https\"x", NotRead)]
        [DataRow("proto=http\u017f", NotRead)]
        [DataRow("for=[2001:db8::1];proto=https", NotRead)]
        [DataRow("proto=https;proto=https", NotRead)]
        [DataRow("proto=https;Proto=http", NotRead)]
        [DataRow("for=a;for=b;proto=https", NotRead)]
        [DataRow("for=a;proto=https;for=a", NotRead)]
        [DataRow("for=a;proto=https;FOR=b", NotRead)]
        [DataRow("x=a;y=b;X=c,proto=https", NotRead)]
        [DataRow("for=a;by=a;proto=https", Https)]
        [DataRow("for=a,for=b;proto=https", Https)]
        [DataRow("proto=\"https", NotRead)]
        [DataRow("proto=\"https\\", NotRead)]
        [DataRow("proto=\"https\\\"", NotRead)]
        [DataRow("proto=https;for=\"\u0000\"", NotRead)]
        [DataRow("proto=https;for=\"\\\u007f\"", NotRead)]
        [DataRow("for=\"a,proto=https", NotRead)]
        [DataRow("for,proto=https", NotRead)]
        public void ForwardedGives(string value, string expected)
        {
            Assert.AreEqual(expected, Forwarded(value));
        }

        /// <summary>
        /// X-Forwarded-Proto gives the last value of a list, and
        /// X-Origin-Proto gives one value alone.
        /// </summary>
        /// <param name="value">The header.</param>
        /// <param name="last">What the last value of a list gives.</param>
        /// <param name="one">What the header gives as one value.</param>
        [TestMethod]
        [DataRow("https", Https, Https)]
        [DataRow(" \tHTTP\t ", Http, Http)]
        [DataRow("https,http", Http, null)]
        [DataRow("http ,\thttps ", Https, null)]
        [DataRow("https,https", Https, null)]
        [DataRow(",https", Https, null)]
        [DataRow("https,", null, null)]
        [DataRow("https, ", null, null)]
        [DataRow("https,ftp", null, null)]
        [DataRow("", null, null)]
        [DataRow(" ", null, null)]
        [DataRow(",", null, null)]
        [DataRow("\"https\"", null, null)]
        [DataRow("https://", null, null)]
        [DataRow("https\u00a0", null, null)]
        [DataRow("http\u017f", null, null)]
        public void AListAndOneValueGive(
            string value,
            string last,
            string one)
        {
            Assert.AreEqual(last, GatewayScheme.ReadLast(value));
            Assert.AreEqual(one, GatewayScheme.Read(value));
        }

        /// <summary>
        /// A long header is read to its end, whatever fills it.
        /// </summary>
        /// <param name="part">What is repeated.</param>
        /// <param name="end">What comes after it.</param>
        /// <param name="expected">What it gives.</param>
        [TestMethod]
        [DataRow("proto=http,", "proto=https", Https)]
        [DataRow(",", "proto=https", Https)]
        [DataRow(";", "proto=https", Https)]
        [DataRow(" ", "proto=https", Https)]
        [DataRow("for=a,", "proto=https", Https)]
        [DataRow("for=a;", "proto=https", NotRead)]
        [DataRow("for=\"\\\"\",", "proto=https", Https)]
        [DataRow("proto=http,", "\"", NotRead)]
        [DataRow("a", "", NotRead)]
        [DataRow("\"", "", NotRead)]
        [DataRow("a=\"", "", NotRead)]
        [DataRow("a=\"\\", "", NotRead)]
        public void ALongForwardedIsRead(
            string part,
            string end,
            string expected)
        {
            var value = new StringBuilder();
            while (value.Length < 1000000)
            {
                value.Append(part);
            }
            Assert.AreEqual(expected, Forwarded(value.Append(end).ToString()));
        }

        /// <summary>
        /// A long element of names that all differ is read to its end, and
        /// a name that is there again is found. Each name is compared with
        /// few of the others, as in a balanced tree, whose height is at
        /// most twice the logarithm of the number of names.
        /// </summary>
        /// <param name="end">What comes after the names.</param>
        /// <param name="expected">What it gives.</param>
        [TestMethod]
        [DataRow("proto=https", Https)]
        [DataRow("by=a", Nothing)]
        [DataRow("proto=https;N0=a", NotRead)]
        [DataRow("proto=https;N99999=a", NotRead)]
        public void ALongElementOfNamesIsRead(string end, string expected)
        {
            const int count = 100000;
            var value = string.Concat(Enumerable.Range(0, count)
                .Select(i => "n" + i + "=a;")) + end;
            var comparer = new CountingComparer();
            var read = GatewayScheme.TryReadForwarded(
                value, comparer, out var scheme);
            Assert.AreEqual(expected, read ? scheme ?? Nothing : NotRead);
            Assert.AreEqual(expected, Forwarded(value));
            Assert.IsTrue(
                comparer.Count >= count - 1 &&
                    comparer.Count <= (count + 2) *
                        2 * Math.Ceiling(Math.Log(count + 3, 2)),
                comparer.Count + " comparisons");
        }

        private sealed class CountingComparer : IComparer<string>
        {
            public long Count { get; private set; }

            public int Compare(string x, string y)
            {
                Count++;
                return StringComparer.OrdinalIgnoreCase.Compare(x, y);
            }
        }

        /// <summary>
        /// Every value of up to six of these pieces is read without an
        /// exception, and gives a scheme only where it has one.
        /// </summary>
        [TestMethod]
        public void AnyMixOfThePiecesIsRead()
        {
            var pieces = new[]
            {
                "proto", "=", "https", "\"", "\\", ",", ";", " ",
            };
            var values = new[] { string.Empty };
            for (var length = 1; length <= 6; length++)
            {
                values = values.SelectMany(value =>
                    pieces.Select(piece => value + piece)).ToArray();
                foreach (var value in values)
                {
                    var given = Forwarded(value);
                    if (given == Https)
                    {
                        StringAssert.Contains(value, "proto=");
                        StringAssert.Contains(value, "https");
                    }
                    else
                    {
                        Assert.AreNotEqual(Http, given, value);
                    }
                    GatewayScheme.ReadLast(value);
                    GatewayScheme.Read(value);
                }
            }
        }

        private static string Forwarded(string value) =>
            GatewayScheme.TryReadForwarded(value, out var scheme)
                ? scheme ?? Nothing
                : NotRead;
    }
}
