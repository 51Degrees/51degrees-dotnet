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
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FiftyOne.Pipeline.Core.Tests.Data;

/// <summary>
/// A web integration does not build a key, or read its value, where a filter
/// says that it does not include the key's parts. So that answer must never
/// be false for a key the filter includes, and has to be false for the
/// others for the work to be saved.
/// </summary>
[TestClass]
public class EvidenceKeyPrefixFilterTests
{
    private static readonly List<string> Keys = new()
    {
        "Header.User-Agent",
        "header.dotted.name",
        "header.",
        "query.51D_Id",
        "QUERY.\u017Fhort",
        "query.stra\u00DFe",
        "server.client-ip",
        "nodot",
        ".noprefix",
    };

    private static readonly string[] Prefixes =
    {
        "header.", "HEADER.", "head.", "query.", "server.", "cookie.",
        "nodot.", ".", "header.dotted.",
    };

    private static readonly string[] Names =
    {
        "user-agent", "USER-AGENT", "user-agent2", "user\u00ADagent",
        "dotted.name", "Dotted.Name", "dotted", "name", "", "51d_id",
        "short", "\u017FHORT", "strasse", "STRA\u00DFE", "client-ip",
        "nodot", "noprefix",
    };

    /// <summary>
    /// The answer for a list is the one Include gives for the whole key,
    /// but for a prefix with two separators, where the list cannot tell.
    /// </summary>
    [TestMethod]
    public void List_AnswersAsIncludeDoes()
    {
        var filter = new EvidenceKeyFilterWhitelist(Keys);

        foreach (var prefix in Prefixes.Where(p => p != "header.dotted."))
        {
            foreach (var name in Names)
            {
                Assert.AreEqual(
                    filter.Include(prefix + name),
                    filter.MightInclude(prefix, name),
                    $"'{prefix}' and '{name}'");
            }
            Assert.AreEqual(
                Keys.Any(key => key.StartsWith(
                    prefix, StringComparison.OrdinalIgnoreCase)),
                filter.MightIncludeAny(prefix),
                $"'{prefix}'");
        }
    }

    /// <summary>
    /// A list with no keys includes nothing, whatever its comparer.
    /// </summary>
    [TestMethod]
    public void EmptyList_GivesFalse()
    {
        foreach (var comparer in new IEqualityComparer<string>[]
        {
            StringComparer.OrdinalIgnoreCase, new IgnoresPunctuation(),
        })
        {
            var filter = new EvidenceKeyFilterWhitelist(
                new List<string>(), comparer);

            Assert.IsFalse(filter.MightIncludeAny("query."));
            Assert.IsFalse(filter.MightInclude("query.", "a"));
        }
    }

    /// <summary>
    /// A derived class can answer from its list and add the other keys that
    /// it includes.
    /// </summary>
    [TestMethod]
    public void DerivedClass_CanAnswerFromItsList()
    {
        var filter = new CookiesAsWellFilter();

        Assert.IsTrue(filter.MightIncludeAny("HEADER."));
        Assert.IsTrue(filter.MightInclude("header.", "User-Agent"));
        Assert.IsTrue(filter.MightInclude("cookie.", "any"));
        Assert.IsFalse(filter.MightInclude("header.", "other"));
        Assert.IsFalse(filter.MightIncludeAny("query."));
        Assert.IsFalse(filter.MightInclude("query.", "a"));
    }

    /// <summary>
    /// A name is never null, so every filter and the extension method for a
    /// filter with no answer of its own refuse one.
    /// </summary>
    [TestMethod]
    public void NullName_Throws()
    {
        using var pipeline = new PipelineBuilder(new LoggerFactory())
            .AddFlowElement(Element("none", null))
            .Build();
        foreach (var filter in new[]
        {
            List("header."),
            new EvidenceKeyFilterWhitelist(new List<string>()),
            new CookiesAsWellFilter(),
            new QueryAsWellFilter(),
            pipeline.EvidenceKeyFilter,
            Mock.Of<IEvidenceKeyFilter>(),
        })
        {
            var error = Assert.ThrowsExactly<ArgumentNullException>(
                () => filter.MightInclude("header.", null));
            Assert.AreEqual("name", error.ParamName);
            if (filter is IEvidenceKeyPrefixFilter own)
            {
                Assert.ThrowsExactly<ArgumentNullException>(
                    () => own.MightInclude("header.", null));
            }
        }
    }

    /// <summary>
    /// Keys that a derived class adds to its list, or a list that it puts in
    /// place of the first, are found after the filter has been asked.
    /// </summary>
    [TestMethod]
    public void DerivedClass_ListChangesLater()
    {
        var filter = new CookiesAsWellFilter();
        Assert.IsFalse(filter.MightInclude("query.", "a"));

        filter.Add("query.a");
        Assert.IsTrue(filter.MightInclude("query.", "a"));
        Assert.IsTrue(filter.MightIncludeAny("query."));

        filter.Replace(new Dictionary<string, int>(
            StringComparer.OrdinalIgnoreCase)
        {
            ["session.b"] = 0,
            ["session.c"] = 0,
        });
        Assert.IsTrue(filter.MightInclude("session.", "b"));
        Assert.IsFalse(filter.MightInclude("query.", "a"));

        // The list's own comparer decides Include, so it decides here.
        filter.Replace(new Dictionary<string, int>(new IgnoresPunctuation())
        {
            ["querysofthyphen"] = 0,
        });
        Assert.IsTrue(filter.Include("query.soft\u00ADhyphen"));
        Assert.IsTrue(filter.MightInclude("query.", "soft\u00ADhyphen"));
    }

    /// <summary>
    /// The filters that cannot tell from their list. Each of the first two
    /// includes 'query.soft&#xAD;hyphen', which is not in its list as it is
    /// written here.
    /// </summary>
    private static IEnumerable<object[]> FiltersThatCannotTell => new[]
    {
        new object[] { new QueryAsWellFilter() },
        new object[]
        {
            new EvidenceKeyFilterWhitelist(
                new List<string> { "querysofthyphen" },
                new IgnoresPunctuation())
        },
        new object[] { new EvidenceKeyFilterAggregator() },
        new object[] { Mock.Of<IEvidenceKeyFilter>() },
    };

    /// <summary>
    /// A class that decides Include for itself, a comparer that finds keys
    /// equal when their characters differ, and a filter with no answer of
    /// its own all give true, so no evidence is lost.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(FiltersThatCannotTell))]
    public void FilterThatCannotTell_GivesTrue(IEvidenceKeyFilter filter)
    {
        Assert.IsTrue(filter.MightIncludeAny("query."));
        Assert.IsTrue(filter.MightInclude("query.", "soft\u00ADhyphen"));
    }

    /// <summary>
    /// A prefix that does not end at its first separator is not one the
    /// list's keys are held under, so the answer is true.
    /// </summary>
    [TestMethod]
    [DataRow("header.dotted.", "name")]
    [DataRow("header", ".dotted.name")]
    [DataRow("", "header.dotted.name")]
    [DataRow(null, "header.dotted.name")]
    public void PrefixTheListCannotAnswerFor_GivesTrue(
        string prefix,
        string name)
    {
        var filter = new EvidenceKeyFilterWhitelist(Keys);

        Assert.IsTrue(filter.Include(prefix + name));
        Assert.IsTrue(filter.MightInclude(prefix, name));
        Assert.IsTrue(filter.MightIncludeAny(prefix));
    }

    /// <summary>
    /// A Pipeline might include what the filter of any of its elements
    /// might, those of a parallel group among them, and nothing else. An
    /// element with no filter includes nothing.
    /// </summary>
    [TestMethod]
    public void Pipeline_AnswersForEveryElement()
    {
        using var pipeline = new PipelineBuilder(new LoggerFactory())
            .AddFlowElement(Element("none", null))
            .AddFlowElement(Element("header", List("header.a")))
            .AddFlowElementsParallel(new[]
            {
                Element("cookie", List("cookie.b")),
                Element("session", List("session.c")),
            })
            .Build();
        var filter = pipeline.EvidenceKeyFilter;

        foreach (var (prefix, name) in new[]
        {
            ("header.", "a"), ("cookie.", "b"), ("session.", "c"),
        })
        {
            Assert.IsTrue(filter.MightIncludeAny(prefix), prefix);
            Assert.IsTrue(filter.MightInclude(prefix, name), prefix);
            Assert.IsFalse(filter.MightInclude(prefix, "other"), prefix);
        }
        Assert.IsFalse(filter.MightIncludeAny("query."));
        Assert.IsFalse(filter.MightInclude("query.", "a"));
    }

    /// <summary>
    /// One element whose filter cannot tell makes the Pipeline's answer
    /// true.
    /// </summary>
    [TestMethod]
    public void Pipeline_OneFilterCannotTell_GivesTrue()
    {
        using var pipeline = new PipelineBuilder(new LoggerFactory())
            .AddFlowElement(Element("header", List("header.a")))
            .AddFlowElement(Element("own", Mock.Of<IEvidenceKeyFilter>()))
            .Build();
        var filter = pipeline.EvidenceKeyFilter;

        Assert.IsTrue(filter.MightIncludeAny("query."));
        Assert.IsTrue(filter.MightInclude("query.", "a"));
    }

    private static EvidenceKeyFilterWhitelist List(string key) =>
        new(new List<string> { key });

    private static IFlowElement Element(string key, IEvidenceKeyFilter filter)
    {
        var element = new Mock<IFlowElement>();
        element.SetupGet(e => e.ElementDataKey).Returns(key);
        element.SetupGet(e => e.Properties)
            .Returns(new List<IElementPropertyMetaData>());
        element.SetupGet(e => e.EvidenceKeyFilter).Returns(filter);
        return element.Object;
    }

    /// <summary>
    /// A list that also includes every query key.
    /// </summary>
    private sealed class QueryAsWellFilter : EvidenceKeyFilterWhitelist
    {
        public QueryAsWellFilter()
            : base(new List<string> { "header.user-agent" })
        {
        }

        public override bool Include(string key) =>
            base.Include(key) ||
            key.StartsWith("query.", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A list that also includes every cookie, and says so for the parts of
    /// a key.
    /// </summary>
    private sealed class CookiesAsWellFilter : EvidenceKeyFilterWhitelist
    {
        public CookiesAsWellFilter()
            : base(new List<string> { "header.user-agent" })
        {
        }

        public override bool Include(string key) =>
            base.Include(key) ||
            key.StartsWith("cookie.", StringComparison.OrdinalIgnoreCase);

        public void Add(string key) => _inclusionList.Add(key, 0);

        public void Replace(Dictionary<string, int> list) =>
            _inclusionList = list;

        public override bool MightIncludeAny(string prefix) =>
            ListMightIncludeAny(prefix) || IsCookie(prefix);

        public override bool MightInclude(string prefix, string name) =>
            ListMightInclude(prefix, name) || IsCookie(prefix);

        private static bool IsCookie(string prefix) =>
            prefix.Equals("cookie.", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Finds two keys equal when they differ only in separators and soft
    /// hyphens.
    /// </summary>
    private sealed class IgnoresPunctuation : IEqualityComparer<string>
    {
        public bool Equals(string x, string y) => Plain(x) == Plain(y);

        public int GetHashCode(string key) => Plain(key).GetHashCode();

        private static string Plain(string key) =>
            key.Replace("\u00AD", "").Replace(".", "");
    }
}
