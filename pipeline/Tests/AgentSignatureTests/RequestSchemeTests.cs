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

using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// Where the scheme of a request is read from. One scheme decides
    /// '\@scheme', the default port in '\@authority' and the start of
    /// '\@target-uri', so every case is run over each of the three. The
    /// cases are those of the specification's "Scheme cases" section, in
    /// Fixtures/scheme-cases.tsv.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/agent-signature-element.md#rebuilding-the-signature-base">Specification</see>
    /// </summary>
    [TestClass]
    public class RequestSchemeTests
    {
        private const string Http = "http";
        private const string Https = "https";
        private const string None = "<none>";
        private const string Empty = "<empty>";
        private const string Unknown = "<unknown>";
        private const string Unavailable = "<unavailable>";
        private const string RequestScheme = "server.request-scheme";

        private static readonly string[] Parts =
        {
            "@scheme",
            "@authority",
            "@target-uri",
        };

        private static readonly string[] Lines = File.ReadAllLines(
            Path.Combine(
                Path.GetDirectoryName(
                    typeof(RequestSchemeTests).Assembly.Location),
                "Fixtures",
                "scheme-cases.tsv"));

        public static IEnumerable<object[]> DirectCases() => Cases("direct");

        public static IEnumerable<object[]> ForwardedCases() =>
            Cases("forwarded");

        public static IEnumerable<object[]> AuthorityCases() =>
            Cases("authority");

        /// <summary>
        /// The scheme of a request that reached this server directly.
        /// </summary>
        /// <param name="line">The case, as the file has it.</param>
        [DataTestMethod]
        [DynamicData(nameof(DirectCases), DynamicDataSourceType.Method)]
        public void TheSchemeOfADirectRequest(string line)
        {
            var row = Row(line);
            AssertScheme(
                row["scheme"],
                evidence => AddAll(evidence, row, "header.", "server."),
                row["trusted"] == "yes",
                Value(row["fixed-scheme"]));
        }

        /// <summary>
        /// The scheme of a request whose signature was forwarded is the
        /// protocol forwarded with it, whatever the fixed scheme and the
        /// other keys are.
        /// </summary>
        /// <param name="line">The case, as the file has it.</param>
        [DataTestMethod]
        [DynamicData(nameof(ForwardedCases), DynamicDataSourceType.Method)]
        public void TheSchemeOfAForwardedRequest(string line)
        {
            var row = Row(line);
            foreach (var other in new[] { null, Http, Https })
            {
                foreach (var fixedScheme in new[] { null, other })
                {
                    AssertScheme(
                        row["scheme"],
                        evidence =>
                        {
                            Forward(evidence);
                            AddAll(evidence, row, "query.");
                            if (other == null)
                            {
                                return;
                            }
                            evidence["query.request-scheme"] = other;
                            evidence["query.forwarded"] = "proto=" + other;
                            evidence["query.x-forwarded-proto"] = other;
                            evidence["header.host"] = "service.example";
                            evidence["header.protocol"] = other;
                            evidence["header.forwarded"] = "proto=" + other;
                            evidence["header.x-origin-proto"] = other;
                            evidence["header.x-forwarded-proto"] = other;
                            evidence[RequestScheme] = other;
                        },
                        true,
                        fixedScheme);
                }
            }
        }

        /// <summary>
        /// The authority for each scheme, and where the scheme is not known,
        /// for a direct request and a forwarded one.
        /// </summary>
        /// <param name="line">The case, as the file has it.</param>
        [DataTestMethod]
        [DynamicData(nameof(AuthorityCases), DynamicDataSourceType.Method)]
        public void TheAuthorityOfARequest(string line)
        {
            var row = Row(line);
            var available = row["authority"] != Unavailable;
            foreach (var forwarded in new[] { false, true })
            {
                // Where the authority is not known, neither form of it is
                // taken.
                foreach (var signed in available
                    ? new[] { row["authority"] }
                    : new[] { row["host"], "example.com" })
                {
                    var evidence = RuleRequest.Evidence(new SigningOptions
                    {
                        SignatureAgent = RuleRequest.AgentOrigin,
                        Host = signed,
                    });
                    evidence["header.host"] = row["host"];
                    evidence.Remove("header.protocol");
                    if (row["scheme"] != Unknown)
                    {
                        evidence["header.protocol"] = row["scheme"];
                    }
                    if (forwarded)
                    {
                        Forward(evidence);
                    }
                    RuleRequest.AssertOutcome(
                        available
                            ? Constants.STATUS_VERIFIED
                            : Constants.STATUS_UNVERIFIED,
                        available
                            ? Constants.REASON_VERIFIED
                            : Constants.REASON_COMPONENT_UNAVAILABLE,
                        RuleRequest.Run(evidence, forwarded));
                }
            }
        }

        /// <summary>
        /// The file has cases of each kind, so that none of the tests above
        /// runs over nothing.
        /// </summary>
        [TestMethod]
        public void TheFileHasEveryKindOfCase()
        {
            Assert.AreEqual(
                Lines.Length - 1,
                DirectCases().Count() + ForwardedCases().Count() +
                    AuthorityCases().Count());
            Assert.IsTrue(DirectCases().Any());
            Assert.IsTrue(ForwardedCases().Any());
            Assert.IsTrue(AuthorityCases().Any());
        }

        private static IEnumerable<object[]> Cases(string kind) => Lines
            .Where(line => line.StartsWith(
                kind + "\t", StringComparison.Ordinal))
            .Select(line => new object[] { line });

        private static Dictionary<string, string> Row(string line)
        {
            var names = Lines[0].Split('\t');
            var values = line.Split('\t');
            Assert.AreEqual(names.Length, values.Length, line);
            return Enumerable.Range(0, names.Length)
                .ToDictionary(i => names[i], i => values[i]);
        }

        /// <summary>
        /// The value of a column, being null where the case has none.
        /// </summary>
        private static string Value(string text) =>
            text == None || text == "-"
                ? null
                : text == Empty ? string.Empty : text;

        private static void AddAll(
            IDictionary<string, string> evidence,
            IDictionary<string, string> row,
            params string[] prefixes)
        {
            foreach (var column in row.Where(c => prefixes.Any(p =>
                c.Key.StartsWith(p, StringComparison.Ordinal))))
            {
                if (Value(column.Value) != null)
                {
                    evidence[column.Key] = Value(column.Value);
                }
            }
        }

        /// <summary>
        /// Put every key under the query prefix, as a caller's Pipeline
        /// does when it sends its evidence on.
        /// </summary>
        private static void Forward(IDictionary<string, string> evidence)
        {
            foreach (var entry in evidence.ToList())
            {
                evidence.Remove(entry.Key);
                evidence["query." + entry.Key.Substring(
                    entry.Key.IndexOf('.') + 1)] = entry.Value;
            }
        }

        /// <summary>
        /// Check the scheme of a request by signing each component that
        /// depends on it, as it is for each scheme.
        /// </summary>
        /// <param name="expected">The scheme, or Unknown.</param>
        /// <param name="add">Adds the evidence of the case.</param>
        /// <param name="trusted">
        /// Whether forwarded evidence is trusted.
        /// </param>
        /// <param name="fixedScheme">The fixed scheme, or null.</param>
        private static void AssertScheme(
            string expected,
            Action<IDictionary<string, string>> add,
            bool trusted,
            string fixedScheme)
        {
            foreach (var part in Parts)
            {
                foreach (var signed in new[] { Http, Https })
                {
                    var evidence = Signed(part, signed);
                    add(evidence);
                    var data = RuleRequest.Run(
                        evidence, trusted, fixedScheme);
                    var outcome = expected == Unknown
                        ? Constants.STATUS_UNVERIFIED + " " +
                            Constants.REASON_COMPONENT_UNAVAILABLE
                        : signed == expected
                            ? Constants.STATUS_VERIFIED + " " +
                                Constants.REASON_VERIFIED
                            : Constants.STATUS_INVALID + " " +
                                Constants.REASON_SIGNATURE_MISMATCH;
                    Assert.AreEqual(
                        part + " " + signed + " " + outcome,
                        part + " " + signed + " " +
                            data.AgentSignature.Value + " " +
                            data.AgentSignatureReason.Value);
                }
            }
        }

        /// <summary>
        /// The evidence of a request with no scheme, whose signature covers
        /// one component as it is for the scheme signed. The Host header has
        /// the default port of http, which is part of the authority of an
        /// https request alone.
        /// </summary>
        private static Dictionary<string, string> Signed(
            string part,
            string signed)
        {
            var authority = signed == Http ? "example.com" : "example.com:80";
            var options = new SigningOptions
            {
                SignatureAgent = RuleRequest.AgentOrigin,
                CoverAuthority = part == "@authority",
                Host = authority,
            };
            if (part == "@scheme")
            {
                // A signature has to cover the authority or the address,
                // and one with no port is the same for both schemes.
                options.ExtraComponents.Add(new KeyValuePair<string, string>(
                    "\"@scheme\"", signed));
                options.CoverAuthority = true;
                options.Host = "example.com";
            }
            if (part == "@target-uri")
            {
                options.ExtraComponents.Add(new KeyValuePair<string, string>(
                    "\"@target-uri\"",
                    signed + "://" + authority + "/p?a=b"));
            }
            var evidence = RuleRequest.Evidence(options);
            evidence["header.host"] =
                part == "@scheme" ? "example.com" : "example.com:80";
            evidence.Remove("header.protocol");
            return evidence;
        }
    }
}
