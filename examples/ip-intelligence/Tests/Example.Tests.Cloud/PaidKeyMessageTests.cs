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

using FiftyOne.IpIntelligence.Cloud.FlowElements;
using FiftyOne.IpIntelligence.Examples;
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Reflection;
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
    /// A Resource Key's properties are chosen when it's created and can't
    /// be changed afterwards, so the message says to create a key that
    /// includes them, names the key they need, and never says to add them
    /// to the key in use. The key it names comes from the properties that
    /// are missing. Town and HardwareVendor are in every paid key, and
    /// RegisteredName only in the Pro and Bespoke keys, so a Pro or Bespoke
    /// key is named only when RegisteredName is one of them.
    /// </summary>
    [TestMethod]
    [DataRow("examples-cloud-gettingstarted-console-program.cs",
        new[] { "Town", "RegisteredName" }, "a Pro or Bespoke Resource Key")]
    [DataRow("examples-cloud-metadata-console-program.cs",
        new[] { "RegisteredName" }, "a Pro or Bespoke Resource Key")]
    [DataRow("examples-cloud-metadata-console-program.cs",
        new[] { "Town" }, "a paid Resource Key")]
    [DataRow("examples-cloud-mixed-gettingstarted-console-program.cs",
        new[] { "HardwareVendor" }, "a paid Resource Key")]
    public void PaidKeyMessage_NamesTheKeyTheMissingPropertiesNeed(
        string content,
        string[] missing,
        string tier)
    {
        var message = ExampleUtils.PaidKeyMessage(content, missing);
        var start = "Some of the properties this example uses are not in " +
            $"the Resource Key in use. They need {tier}: create one that " +
            "includes them at ";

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
    /// lacks Town and RegisteredName, an Essentials key has Town and lacks
    /// RegisteredName, a Pro key has both, and a key whose property list
    /// couldn't be fetched, here from an address nothing listens on, is
    /// unknown, which must not count as lacking them.
    /// </summary>
    [TestMethod]
    [DataRow("free", "Town,RegisteredName")]
    [DataRow("essentials", "RegisteredName")]
    [DataRow("pro", "")]
    [DataRow("unreachable", "")]
    public void MissingPaidProperties_ByWhatTheCloudSays(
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
            // The stand-in is on this machine, so a slow answer means a busy
            // machine, and no limit is wanted.
            .SetTimeOutSeconds(0)
            .SetLazyLoading(new LazyLoadingConfiguration(
                LazyLoadingTimeoutMilliseconds))
            .Build();
        var ip = new IpiCloudEngineBuilder(loggerFactory).Build();
        using var pipeline = new PipelineBuilder(loggerFactory)
            .AddFlowElement(cloud)
            .AddFlowElement(ip)
            .Build();

        Assert.AreEqual(expected,
            string.Join(",", ExampleUtils.MissingPaidProperties(pipeline)));
        Assert.AreEqual(expected.Length > 0,
            ExampleUtils.LacksPaidProperties(pipeline));
    }

    /// <summary>
    /// Every name gets its answer from the same read of the pipeline's
    /// properties, also where a later read would give another.
    /// </summary>
    [TestMethod]
    public void MissingPaidProperties_FromOneRead()
    {
        var pipeline = DispatchProxy.Create<IPipeline, KnownFromTheSecondRead>();

        Assert.IsEmpty(ExampleUtils.MissingPaidProperties(pipeline));
        CollectionAssert.AreEqual(
            new[] { "Town", "RegisteredName" },
            ExampleUtils.MissingPaidProperties(pipeline).ToArray());
    }

    /// <summary>
    /// A pipeline whose properties are not known at the first read. From the
    /// second on, it has the element "ip" without any property.
    /// </summary>
    public class KnownFromTheSecondRead : DispatchProxy
    {
        private int _reads;

        protected override object Invoke(MethodInfo method, object[] args)
        {
            var result = new Dictionary<string,
                IReadOnlyDictionary<string, IElementPropertyMetaData>>();
            if (_reads++ > 0)
            {
                result.Add("ip",
                    new Dictionary<string, IElementPropertyMetaData>());
            }
            return result;
        }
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

        var html = ExampleUtils.PaidKeyMessageHtml(
            content, new[] { "Town", "RegisteredName" });

        StringAssert.Contains(html,
            "<a href=\"https://51degrees.com/contact-us?utm_source=code" +
            "&amp;utm_medium=example&amp;utm_campaign=51degrees-dotnet" +
            $"&amp;utm_content={content}&amp;utm_term=paid-properties\">" +
            "contact us</a>");
        StringAssert.StartsWith(html,
            "Some of the properties this example uses are not in the " +
            "Resource Key in use. They need a Pro or Bespoke Resource Key: " +
            "create one that includes them on " +
            "the <a href=\"https://51degrees.com/configure?utm_source=code" +
            "&amp;utm_medium=example&amp;utm_campaign=51degrees-dotnet" +
            $"&amp;utm_content={content}&amp;utm_term=create-key\">" +
            "configuration page</a>, or <a href=");
        Assert.IsFalse(html.Contains("If yours is paid, add",
            StringComparison.Ordinal));
        StringAssert.StartsWith(
            ExampleUtils.PaidKeyMessageHtml(content, new[] { "Town" }),
            "Some of the properties this example uses are not in the " +
            "Resource Key in use. They need a paid Resource Key: create one " +
            "that includes them on the <a href=");
    }
}
