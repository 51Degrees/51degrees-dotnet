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

using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FiftyOne.Pipeline.Core.Tests.Data;

/// <summary>
/// The order <see cref="FlowData.GenerateKey"/> puts evidence values in.
/// </summary>
[TestClass]
public class FlowDataGenerateKeyTests
{
    /// <summary>
    /// Includes every key but one, and gives some keys the same order and
    /// some no order at all.
    /// </summary>
    private class Filter : IEvidenceKeyFilter
    {
        private readonly Dictionary<string, int?> _orders;

        public Filter(Dictionary<string, int?> orders)
        {
            _orders = orders;
        }

        public bool Include(string key) => key != "query.excluded";

        public bool IncludesAnyWithPrefix(string prefix) => true;

        public int? Order(string key) =>
            _orders.TryGetValue(key, out var order) ? order : null;
    }

    /// <summary>
    /// The key holds each included key's name in lower case and its value,
    /// ordered by the filter's order and then by the lower case name
    /// compared ordinally, as a LINQ query over the evidence gives.
    /// </summary>
    [TestMethod]
    public void FlowData_GenerateKey_OrdersByFilterOrderThenKey()
    {
        var evidence = new Dictionary<string, object>()
        {
            { "header.user-agent", "a" },
            { "query.excluded", "b" },
            { "header.accept", "c" },
            { "cookie.zzz", "d" },
            { "query.client-ip", "e" },
            { "header.Sec-CH-UA", "f" },
            { "server.client-ip", "g" },
        };
        var filter = new Filter(new Dictionary<string, int?>()
        {
            { "header.user-agent", 2 },
            { "header.accept", 2 },
            { "query.client-ip", 0 },
            { "header.Sec-CH-UA", 1 },
            { "server.client-ip", null },
        });
        var pipeline = new Mock<IPipelineInternal>();
        using var data = new FlowData(
            new Mock<ILogger<FlowData>>().Object,
            pipeline.Object,
            new Evidence(new Mock<ILogger<Evidence>>().Object));
        data.AddEvidence(evidence);

        var expected = new DataKey(data.GetEvidence().AsDictionary()
            .Where(e => filter.Include(e.Key))
            .OrderBy(e => filter.Order(e.Key))
                .ThenBy(e => e.Key.ToLowerInvariant(), StringComparer.Ordinal)
            .SelectMany(e => new object[] { e.Key.ToLowerInvariant(), e.Value })
            .ToList());

        Assert.AreEqual(expected, data.GenerateKey(filter));
        Assert.AreNotEqual(
            new DataKey(evidence
                .Where(e => filter.Include(e.Key))
                .SelectMany(e => new object[] { e.Key.ToLowerInvariant(), e.Value })
                .ToList()),
            data.GenerateKey(filter),
            "The evidence must be added in a different order from the " +
            "key's for the test to show anything.");
    }

    /// <summary>
    /// Makes a Flow Data holding the evidence given.
    /// </summary>
    private static FlowData Data(params (string Key, object Value)[] evidence)
    {
        var data = new FlowData(
            new Mock<ILogger<FlowData>>().Object,
            new Mock<IPipelineInternal>().Object,
            new Evidence(new Mock<ILogger<Evidence>>().Object));
        foreach (var (key, value) in evidence)
        {
            data.AddEvidence(key, value);
        }
        return data;
    }

    /// <summary>
    /// The same values under different keys of the same order give
    /// different keys, so two requests never share a cache entry because
    /// their values happen to line up.
    /// </summary>
    [TestMethod]
    public void FlowData_GenerateKey_KeyNamesArePartOfTheKey()
    {
        var filter = new Filter(new Dictionary<string, int?>());
        using var first = Data(
            ("header.user-agent", "a"),
            ("query.51D_ScreenPixelsWidth", "1080"));
        using var second = Data(
            ("header.user-agent", "a"),
            ("query.51D_ScreenPixelsHeight", "1080"));
        Assert.AreNotEqual(
            first.GenerateKey(filter),
            second.GenerateKey(filter));
    }

    /// <summary>
    /// Evidence key names are compared without regard to letter case, and
    /// values with regard to it.
    /// </summary>
    [TestMethod]
    public void FlowData_GenerateKey_KeyNameCaseIgnoredValueCaseKept()
    {
        var filter = new Filter(new Dictionary<string, int?>());
        using var lower = Data(("query.51d_screenpixelswidth", "1080"));
        using var upper = Data(("query.51D_ScreenPixelsWidth", "1080"));
        using var value = Data(("query.51D_ScreenPixelsWidth", "A"));
        using var otherValue = Data(("query.51D_ScreenPixelsWidth", "a"));
        Assert.AreEqual(lower.GenerateKey(filter), upper.GenerateKey(filter));
        Assert.AreEqual(
            lower.GenerateKey(filter).GetHashCode(),
            upper.GenerateKey(filter).GetHashCode());
        Assert.AreNotEqual(
            value.GenerateKey(filter),
            otherValue.GenerateKey(filter));
    }

    /// <summary>
    /// Header names in other letter case, as HTTP/1.1 and HTTP/2 give them,
    /// give the same key when several keys share an order.
    /// </summary>
    [TestMethod]
    public void FlowData_GenerateKey_SameKeyForHeaderNamesInOtherCase()
    {
        var filter = new Filter(new Dictionary<string, int?>()
        {
            { "header.User-Agent", 0 },
            { "header.user-agent", 0 },
            { "header.sec-ch-ua", 0 },
        });
        using var http1 = Data(
            ("header.User-Agent", "UA"),
            ("header.sec-ch-ua", "CH"));
        using var http2 = Data(
            ("header.sec-ch-ua", "CH"),
            ("header.user-agent", "UA"));
        Assert.AreEqual(http1.GenerateKey(filter), http2.GenerateKey(filter));
    }

    /// <summary>
    /// The current culture does not change the key. Czech sorts "ch" after
    /// "h", which puts these two names in the other order under a culture
    /// aware comparison.
    /// </summary>
    [TestMethod]
    public void FlowData_GenerateKey_SameKeyInEveryCulture()
    {
        var filter = new Filter(new Dictionary<string, int?>());
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            using var english = Data(
                ("header.sec-ch-ua", "CH"),
                ("header.sec-fetch-dest", "document"));
            var englishKey = english.GenerateKey(filter);
            CultureInfo.CurrentCulture = new CultureInfo("cs-CZ");
            using var czech = Data(
                ("header.sec-ch-ua", "CH"),
                ("header.sec-fetch-dest", "document"));
            Assert.AreEqual(englishKey, czech.GenerateKey(filter));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
