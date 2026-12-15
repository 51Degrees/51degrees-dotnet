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
using FiftyOne.Pipeline.Core.Tests.HelperClasses;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System.Collections.Generic;

namespace FiftyOne.Pipeline.Core.Tests.Data;

/// <summary>
/// Checks <see cref="IEvidenceKeyFilter.IncludesAnyWithPrefix"/>, which a
/// web integration asks before it does the work of reading every value
/// under a prefix, such as parsing the body of a form.
/// </summary>
[TestClass]
public class EvidenceKeyFilterPrefixTests
{
    private static readonly ILoggerFactory LoggerFactory = new LoggerFactory();

    /// <summary>
    /// A list filter includes a prefix when one of its keys starts with
    /// the prefix and the separator, ignoring case. A prefix that is only
    /// the start of a key's prefix, or that the list does not use, is not
    /// included.
    /// </summary>
    [TestMethod]
    [DataRow("header", true)]
    [DataRow("HEADER", true)]
    [DataRow("query", true)]
    [DataRow("head", false)]
    [DataRow("cookie", false)]
    [DataRow("server", false)]
    public void Whitelist_IncludesAPrefixItsKeysUse(
        string prefix,
        bool expected)
    {
        var filter = new EvidenceKeyFilterWhitelist(new List<string>
        {
            "header.user-agent",
            "Query.User-Agent",
            "serverclient-ip",
        });

        Assert.AreEqual(expected, filter.IncludesAnyWithPrefix(prefix));
    }

    /// <summary>
    /// A list filter whose class decides <see
    /// cref="IEvidenceKeyFilter.Include"/> for itself may include keys that
    /// are not in its list, so it includes every prefix unless the class
    /// says otherwise.
    /// </summary>
    [TestMethod]
    public void Whitelist_IncludeOverridden_IncludesEveryPrefix()
    {
        var filter = new QueryAsWellFilter(new List<string>
        {
            "header.user-agent",
        });

        Assert.IsTrue(filter.Include("query.anything"));
        Assert.IsTrue(filter.IncludesAnyWithPrefix("query"));
        Assert.IsTrue(filter.IncludesAnyWithPrefix("cookie"));
    }

    /// <summary>
    /// An aggregator includes a prefix that its own list or one of the
    /// filters added to it includes.
    /// </summary>
    [TestMethod]
    public void Aggregator_IncludesAPrefixAnyFilterIncludes()
    {
        var aggregator = new EvidenceKeyFilterAggregator();
        aggregator.AddFilter(new EvidenceKeyFilterWhitelist(
            new List<string> { "header.user-agent" }));
        var custom = new Mock<IEvidenceKeyFilter>();
        custom.Setup(f => f.IncludesAnyWithPrefix("cookie")).Returns(true);
        aggregator.AddFilter(custom.Object);

        Assert.IsTrue(aggregator.IncludesAnyWithPrefix("header"),
            "The aggregator's own list has a header key.");
        Assert.IsTrue(aggregator.IncludesAnyWithPrefix("cookie"),
            "A filter added to the aggregator includes the prefix.");
        Assert.IsFalse(aggregator.IncludesAnyWithPrefix("query"),
            "No filter includes the prefix.");
    }

    /// <summary>
    /// A Pipeline includes a prefix that the filter of one of its Flow
    /// Elements includes, and no other.
    /// </summary>
    [TestMethod]
    public void Pipeline_IncludesAPrefixAnElementIncludes()
    {
        var headers = new Mock<IFlowElement>();
        headers.SetupGet(e => e.ElementDataKey).Returns("headers");
        headers.Setup(e => e.Properties)
            .Returns(new List<IElementPropertyMetaData>());
        headers.SetupGet(e => e.EvidenceKeyFilter).Returns(
            new EvidenceKeyFilterWhitelist(
                new List<string> { "header.user-agent" }));

        using var pipeline = new PipelineBuilder(LoggerFactory)
            .AddFlowElement(new MultiplyByFiveElement())
            .AddFlowElement(headers.Object)
            .Build();

        Assert.IsTrue(
            pipeline.EvidenceKeyFilter.IncludesAnyWithPrefix("header"));
        Assert.IsFalse(
            pipeline.EvidenceKeyFilter.IncludesAnyWithPrefix("query"));
    }

    /// <summary>
    /// A list filter that also accepts any key under the 'query' prefix,
    /// standing for a filter that decides Include for itself.
    /// </summary>
    private sealed class QueryAsWellFilter : EvidenceKeyFilterWhitelist
    {
        public QueryAsWellFilter(List<string> keys) : base(keys)
        {
        }

        public override bool Include(string key) =>
            base.Include(key) ||
            key.StartsWith("query.", System.StringComparison.OrdinalIgnoreCase);
    }
}
