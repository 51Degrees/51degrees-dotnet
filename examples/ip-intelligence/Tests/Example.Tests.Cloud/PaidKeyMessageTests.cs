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

using FiftyOne.IpIntelligence.Examples;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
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

    [TestMethod]
    [DataRow("examples-cloud-gettingstarted-console-program.cs", null,
        "Some of the properties this example uses need a paid Resource " +
        "Key. If yours is paid, add them on the configuration page at ")]
    [DataRow("examples-cloud-metadata-console-program.cs", "Town",
        "Town needs a paid Resource Key. If yours is paid, add it on the " +
        "configuration page at ")]
    public void PaidKeyMessage_EndsWithTheTaggedContactLink(
        string content,
        string property,
        string start)
    {
        var message = ExampleUtils.PaidKeyMessage(content, property);

        StringAssert.StartsWith(message, start);
        StringAssert.Contains(message,
            ". If it is free, contact us about a paid one at ");
        var link = TaggedLink.Match(message.Substring(
            message.LastIndexOf("https://", StringComparison.Ordinal)));
        Assert.IsTrue(link.Success,
            $"The message should end with a tagged link. It was: {message}");
        Assert.AreEqual("contact-us", link.Groups["page"].Value);
        Assert.AreEqual(content, link.Groups["content"].Value);
        Assert.AreEqual("paid-properties", link.Groups["term"].Value);
    }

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
    }
}
