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

using FiftyOne.DeviceDetection.Cloud.FlowElements;
using FiftyOne.DeviceDetection.Examples;
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace FiftyOne.DeviceDetection.Example.Tests.Cloud;

/// <summary>
/// Checks what the cloud examples say when the resource key lacks the
/// properties a paid key has. The message covers a free key and a paid key
/// set up without those properties, and ends with a contact link tagged
/// with exactly the five parameters the link lint checks. The examples run
/// against a stand-in for the cloud service that answers as for a free
/// key, so no real key or network is needed.
/// </summary>
[TestClass]
public class PaidPropertiesTests
{
    /// <summary>
    /// Any value, because the stand-in accepts every key.
    /// </summary>
    private const string StandInKey = "stand-in-key";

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
    public void PaidKeyMessage_CoversBothKindsOfKeyAndEndsWithContactUs()
    {
        const string content = "examples-cloud-example-program.cs";

        var message = ExampleUtils.PaidKeyMessage(content);

        StringAssert.StartsWith(message,
            "Some of the properties this example uses need a paid " +
            "Resource Key. If yours is paid, add them on the " +
            "configuration page at ");
        StringAssert.Contains(message,
            ". If it is free, contact us about a paid one at ");
        AssertEndsWithContactLink(message, content);
        StringAssert.Contains(message,
            ExampleUtils.TaggedLink("configure", content,
                ExampleUtils.PAID_PROPERTIES_TERM));
    }

    [TestMethod]
    public void PaidKeyMessage_OneProperty_SaysIt()
    {
        const string content = "examples-cloud-example-program.cs";

        var message = ExampleUtils.PaidKeyMessage(
            content, ExampleUtils.PAID_PROPERTY);

        StringAssert.StartsWith(message,
            "HardwareVendor needs a paid Resource Key. If yours is paid, " +
            "add it on the configuration page at ");
        AssertEndsWithContactLink(message, content);
    }

    [TestMethod]
    public void PaidKeyMessageHtml_EncodesTheLinks()
    {
        const string content = "examples-cloud-example-index.cshtml";

        var html = ExampleUtils.PaidKeyMessageHtml(content);

        StringAssert.Contains(html,
            "<a href=\"https://51degrees.com/contact-us?utm_source=code" +
            "&amp;utm_medium=example&amp;utm_campaign=51degrees-dotnet" +
            $"&amp;utm_content={content}&amp;utm_term=paid-properties\">" +
            "contact us</a>");
        StringAssert.Contains(html,
            "<a href=\"https://51degrees.com/configure?utm_source=code");
    }

    /// <summary>
    /// Runs each example's own build as a process against a stand-in that
    /// answers as for a free key. The example should end with exit code 0,
    /// say how to get the paid properties, tagged with its own file, and
    /// then end with the Find out more section.
    /// </summary>
    [TestMethod]
    [DataRow("examples/device-detection/Cloud/GettingStarted-Console",
        "FiftyOne.DeviceDetection.Examples.Cloud.GettingStartedConsole",
        "examples-cloud-gettingstarted-console-program.cs", null)]
    [DataRow("examples/device-detection/Cloud/Configurator-Console",
        "FiftyOne.DeviceDetection.Examples.Cloud.Configurator",
        "examples-cloud-configurator-console-program.cs",
        ExampleUtils.PAID_PROPERTY)]
    [DataRow("examples/device-detection/Cloud/GetAllProperties-Console",
        "FiftyOne.DeviceDetection.Examples.Cloud.GetAllProperties",
        "examples-cloud-getallproperties-console-program.cs",
        ExampleUtils.PAID_PROPERTY)]
    [DataRow("examples/device-detection/Cloud/Metadata-Console",
        "Examples.Cloud.Metadata",
        "examples-cloud-metadata-console-program.cs",
        ExampleUtils.PAID_PROPERTY)]
    public void Example_FreeKey_SaysHowToGetThePaidProperties(
        string projectFolder,
        string assemblyName,
        string content,
        string property)
    {
        using var standIn = new CloudStandIn(StandInAnswer.FreeKey);

        var (exitCode, output) = ExampleWithoutKey.Run(
            projectFolder,
            assemblyName,
            new Dictionary<string, string>
            {
                [ExampleUtils.CLOUD_RESOURCE_KEY_ENV_VAR] = StandInKey,
                [ExampleUtils.CLOUD_ENDPOINT_ENV_VAR] = standIn.EndPoint,
            });

        Console.WriteLine(output);
        Assert.AreEqual(0, exitCode,
            $"{assemblyName} should end with exit code 0.");
        var message = ExampleUtils.PaidKeyMessage(content, property);
        var at = output.IndexOf(message, StringComparison.Ordinal);
        Assert.IsTrue(at >= 0,
            $"{assemblyName} should say how to get the paid properties.");
        Assert.IsTrue(
            output.IndexOf("Find out more", at, StringComparison.Ordinal) > at,
            $"{assemblyName} should end with the Find out more section.");
    }

    /// <summary>
    /// Runs each example against a stand-in that answers as for a paid key
    /// whose lookup leaves HardwareVendor empty for the device. The key has
    /// the paid properties, so the example must not say it needs them.
    /// </summary>
    [TestMethod]
    [DataRow("examples/device-detection/Cloud/GettingStarted-Console",
        "FiftyOne.DeviceDetection.Examples.Cloud.GettingStartedConsole")]
    [DataRow("examples/device-detection/Cloud/Configurator-Console",
        "FiftyOne.DeviceDetection.Examples.Cloud.Configurator")]
    [DataRow("examples/device-detection/Cloud/GetAllProperties-Console",
        "FiftyOne.DeviceDetection.Examples.Cloud.GetAllProperties")]
    [DataRow("examples/device-detection/Cloud/Metadata-Console",
        "Examples.Cloud.Metadata")]
    public void Example_PaidKeyWithAnEmptyValue_SaysNothingAboutPaidKeys(
        string projectFolder,
        string assemblyName)
    {
        using var standIn = new CloudStandIn(StandInAnswer.PaidKey);

        var (exitCode, output) = ExampleWithoutKey.Run(
            projectFolder,
            assemblyName,
            new Dictionary<string, string>
            {
                [ExampleUtils.CLOUD_RESOURCE_KEY_ENV_VAR] = StandInKey,
                [ExampleUtils.CLOUD_ENDPOINT_ENV_VAR] = standIn.EndPoint,
            });

        Console.WriteLine(output);
        Assert.AreEqual(0, exitCode,
            $"{assemblyName} should end with exit code 0.");
        Assert.IsFalse(output.Contains("a paid Resource Key",
                StringComparison.Ordinal),
            $"{assemblyName} should not ask a paid key to get a paid key.");
        StringAssert.Contains(output, "Find out more");
    }

    /// <summary>
    /// The check behind every message and box. A free key lacks the paid
    /// properties, a paid key has them, and a key whose property list
    /// could not be fetched is unknown, which must not count as lacking
    /// them.
    /// </summary>
    [TestMethod]
    [DataRow(StandInAnswer.FreeKey, true)]
    [DataRow(StandInAnswer.PaidKey, false)]
    [DataRow(StandInAnswer.Failing, false)]
    public void LacksPaidProperties_ByWhatTheCloudSays(
        StandInAnswer answer,
        bool expected)
    {
        using var standIn = new CloudStandIn(answer);
        using var loggerFactory = new LoggerFactory();
        using var http = new HttpClient();
        // Lazy loading lets the pipeline be built when the cloud fails,
        // as a web example's pipeline is.
        var cloud = new CloudRequestEngineBuilder(loggerFactory, http)
            .SetEndPoint(standIn.EndPoint)
            .SetResourceKey(StandInKey)
            .SetLazyLoading(new LazyLoadingConfiguration(
                LazyLoadingTimeoutMilliseconds))
            .Build();
        var device = new DeviceDetectionCloudEngineBuilder(loggerFactory)
            .Build();
        using var pipeline = new PipelineBuilder(loggerFactory)
            .AddFlowElement(cloud)
            .AddFlowElement(device)
            .Build();

        Assert.AreEqual(expected, ExampleUtils.LacksPaidProperties(pipeline));
    }

    /// <summary>
    /// How long the pipeline in <see cref="LacksPaidProperties_ByWhatTheCloudSays"/>
    /// waits for the stand-in.
    /// </summary>
    private const int LazyLoadingTimeoutMilliseconds = 10000;

    /// <summary>
    /// The PMP demo says at start-up when the resource key has no 51Did
    /// properties, ending with the contact link tagged in the same form.
    /// </summary>
    [TestMethod]
    public void PmpWeb_No51DidMessage_EndsWithTheTaggedContactLink()
    {
        var message = FiftyOne.Examples.Cloud.PmpWeb.Settings.No51DidMessage;

        StringAssert.StartsWith(message,
            "The resource key does not include the 51Did properties");
        var start = message.LastIndexOf("https://", StringComparison.Ordinal);
        var match = TaggedLink.Match(message.Substring(start));
        Assert.IsTrue(match.Success,
            $"The message should end with a tagged link. It was: {message}");
        Assert.AreEqual("contact-us", match.Groups["page"].Value);
        Assert.AreEqual("examples-cloud-pmp-web-settings.cs",
            match.Groups["content"].Value);
        Assert.AreEqual("51did-not-in-key", match.Groups["term"].Value);
    }

    /// <summary>
    /// Checks the message ends with the contact link, tagged with the file
    /// and the paid properties term, and with nothing after it.
    /// </summary>
    private static void AssertEndsWithContactLink(
        string message,
        string content)
    {
        var start = message.LastIndexOf("https://", StringComparison.Ordinal);
        var match = TaggedLink.Match(message.Substring(start));
        Assert.IsTrue(match.Success,
            $"The message should end with a tagged link. It was: {message}");
        Assert.AreEqual("contact-us", match.Groups["page"].Value);
        Assert.AreEqual(content, match.Groups["content"].Value);
        Assert.AreEqual(ExampleUtils.PAID_PROPERTIES_TERM,
            match.Groups["term"].Value);
        Assert.IsTrue(match.Groups["term"].Value.Length <= 60);
    }
}
