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

using FiftyOne.IpIntelligence.Cloud.FlowElements;
using FiftyOne.IpIntelligence.Examples;
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace FiftyOne.IpIntelligence.Example.Tests.Cloud;

/// <summary>
/// Checks the message the IP Intelligence cloud examples write when the
/// resource key lacks the properties a paid key has. It covers a free key
/// and a paid key set up without those properties, and ends with a contact
/// link tagged with exactly the five parameters the link lint checks.
/// </summary>
[TestClass]
public class PaidKeyMessageTests
{
    /// <summary>
    /// A link with the five parameters in order, capturing the page, the
    /// file slug and the term.
    /// </summary>
    private static readonly Regex TaggedLink = new Regex(
        @"https://51degrees\.com/(?<page>[a-z-]+)\?utm_source=code" +
        "&utm_medium=example&utm_campaign=51degrees-dotnet" +
        "&utm_content=(?<content>[a-z0-9][a-z0-9._-]*)" +
        "&utm_term=(?<term>[a-z0-9][a-z0-9._-]*)$");

    /// <summary>
    /// A Resource Key's properties are chosen when it is created and cannot
    /// be changed afterwards, so the message says to create a key that
    /// includes them, names the key they need, and never says to add them
    /// to the key in use. Town is in every paid key, RegisteredName only in
    /// the Pro and Bespoke keys, and the examples show both kinds.
    /// </summary>
    [TestMethod]
    [DataRow("examples-cloud-gettingstarted-console-program.cs", null,
        "Some of the properties this example uses are not in the Resource " +
        "Key in use. They need a paid Resource Key, and some of them a Pro " +
        "or Bespoke one: create one that includes them at ")]
    [DataRow("examples-cloud-metadata-console-program.cs", "Town",
        "Town is not in the Resource Key in use. It needs a paid Resource " +
        "Key: create one that includes it at ")]
    [DataRow("examples-cloud-metadata-console-program.cs", "RegisteredName",
        "RegisteredName is not in the Resource Key in use. It needs a Pro " +
        "or Bespoke Resource Key: create one that includes it at ")]
    public void PaidKeyMessage_EndsWithTheTaggedContactLink(
        string content,
        string property,
        string start)
    {
        var message = ExampleUtils.PaidKeyMessage(content, property);

        Assert.AreEqual(
            start + ExampleUtils.TaggedLink("configure", content,
                ExampleUtils.CREATE_KEY_TERM) +
            ", or contact us about which key you need at " +
            ExampleUtils.TaggedLink("contact-us", content,
                ExampleUtils.PAID_PROPERTIES_TERM) + ".",
            message);
        Assert.IsFalse(
            message.Contains("add it", StringComparison.Ordinal) ||
            message.Contains("add them", StringComparison.Ordinal),
            "A Resource Key's properties cannot be changed after it is " +
            $"created, so the message must not say to add them. It was: " +
            message);
        var link = TaggedLink.Match(message.Substring(
            message.LastIndexOf("https://", StringComparison.Ordinal))
            .TrimEnd('.'));
        Assert.IsTrue(link.Success,
            $"The message should end with a tagged link. It was: {message}");
        Assert.AreEqual("contact-us", link.Groups["page"].Value);
        Assert.AreEqual(content, link.Groups["content"].Value);
        Assert.AreEqual("paid-properties", link.Groups["term"].Value);
    }

    /// <summary>
    /// The check behind the console messages and the page boxes. A free key
    /// lacks Town, a key of the lowest paid tier has Town and lacks
    /// RegisteredName, a key of a higher tier has both, and a key whose
    /// property list could not be fetched, here from an address nothing
    /// listens on, is unknown, which must not count as lacking them.
    /// </summary>
    [TestMethod]
    [DataRow("free", "Town")]
    [DataRow("essentials", "RegisteredName")]
    [DataRow("pro", null)]
    [DataRow("unreachable", null)]
    public void MissingPaidProperty_ByWhatTheCloudSays(
        string key,
        string expected)
    {
        using var standIn = new IpiStandIn(
            key == "pro" ? IpiKey.Pro :
            key == "essentials" ? IpiKey.Essentials : IpiKey.Free);
        using var loggerFactory = new LoggerFactory();
        using var http = new HttpClient();
        var cloud = new CloudRequestEngineBuilder(loggerFactory, http)
            .SetEndPoint(key == "unreachable" ?
                UnreachableEndPoint : standIn.EndPoint)
            .SetResourceKey("stand-in-key")
            .SetLazyLoading(new LazyLoadingConfiguration(
                LazyLoadingTimeoutMilliseconds))
            .Build();
        var ip = new IpiCloudEngineBuilder(loggerFactory).Build();
        using var pipeline = new PipelineBuilder(loggerFactory)
            .AddFlowElement(cloud)
            .AddFlowElement(ip)
            .Build();

        Assert.AreEqual(expected, ExampleUtils.MissingPaidProperty(pipeline));
        Assert.AreEqual(expected != null,
            ExampleUtils.LacksPaidProperties(pipeline));
    }

    /// <summary>
    /// An address on this machine where nothing listens, the discard port.
    /// </summary>
    private const string UnreachableEndPoint = "http://127.0.0.1:9/api/v4/";

    /// <summary>
    /// How long the pipeline waits for the cloud's property list.
    /// </summary>
    private const int LazyLoadingTimeoutMilliseconds = 10000;

    [TestMethod]
    public void PaidKeyMessageHtml_EncodesTheLinks()
    {
        const string content = "examples-cloud-gettingstarted-web-views-home-index.cshtml";

        var html = ExampleUtils.PaidKeyMessageHtml(content);

        StringAssert.Contains(html,
            "<a href=\"https://51degrees.com/contact-us?utm_source=code" +
            "&amp;utm_medium=example&amp;utm_campaign=51degrees-dotnet" +
            $"&amp;utm_content={content}&amp;utm_term=paid-properties\">" +
            "contact us</a>");
        StringAssert.StartsWith(html,
            "Some of the properties this example uses are not in the " +
            "Resource Key in use. They need a paid Resource Key, and some " +
            "of them a Pro or Bespoke one: create one that includes them on " +
            "the <a href=\"https://51degrees.com/configure?utm_source=code" +
            "&amp;utm_medium=example&amp;utm_campaign=51degrees-dotnet" +
            $"&amp;utm_content={content}&amp;utm_term=create-key\">" +
            "configuration page</a>, or <a href=");
        Assert.IsFalse(html.Contains("If yours is paid, add",
            StringComparison.Ordinal));
    }
}
