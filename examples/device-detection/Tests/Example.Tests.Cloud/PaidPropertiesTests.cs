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

    /// <summary>
    /// A Resource Key's properties are chosen when it's created and can't
    /// be changed afterwards, so the message says to create a key that
    /// includes them, never to add them to the key in use.
    /// </summary>
    [TestMethod]
    public void PaidKeyMessage_SaysToCreateAKeyAndEndsWithContactUs()
    {
        const string content = "examples-cloud-example-program.cs";

        var message = ExampleUtils.PaidKeyMessage(content);

        Assert.AreEqual(
            "Some of the properties this example uses are not in the " +
            "Resource Key in use. They need a paid Resource Key: create one " +
            "that includes them at " +
            ExampleUtils.TaggedLink("configure", content,
                ExampleUtils.CREATE_KEY_TERM) +
            ", or contact us about which key you need at " +
            ExampleUtils.TaggedLink("contact-us", content,
                ExampleUtils.PAID_PROPERTIES_TERM) + ".",
            message);
        AssertEndsWithContactLink(message.TrimEnd('.'), content);
        AssertNoAddToKey(message);
    }

    [TestMethod]
    public void PaidKeyMessage_OneProperty_SaysIt()
    {
        const string content = "examples-cloud-example-program.cs";

        var message = ExampleUtils.PaidKeyMessage(
            content, ExampleUtils.PAID_PROPERTY);

        StringAssert.StartsWith(message,
            "HardwareVendor is not in the Resource Key in use. It needs a " +
            "paid Resource Key: create one that includes it at " +
            "https://51degrees.com/configure?");
        StringAssert.Contains(message,
            ", or contact us about which key you need at ");
        AssertEndsWithContactLink(message.TrimEnd('.'), content);
        AssertNoAddToKey(message);
    }

    /// <summary>
    /// PriceBand, TAC, and NativeModel are only in the Pro and Bespoke
    /// Resource Keys, so the message names those when one of them is
    /// missing, and any paid key when only properties every paid key has
    /// are missing.
    /// </summary>
    [TestMethod]
    public void PaidKeyMessage_ProOrBespokeProperty_NamesThoseKeys()
    {
        const string content = "examples-cloud-example-program.cs";
        const string some = "Some of the properties this example uses are " +
            "not in the Resource Key in use. They need ";

        StringAssert.StartsWith(
            ExampleUtils.PaidKeyMessage(content, "PriceBand"),
            "PriceBand is not in the Resource Key in use. It needs a Pro or " +
            "Bespoke Resource Key: create one that includes it at ");
        StringAssert.StartsWith(
            ExampleUtils.PaidKeyMessage(content,
                missing: new[] { "HardwareVendor", "PriceBand" }),
            some + "a Pro or Bespoke Resource Key: create one that " +
            "includes them at ");
        StringAssert.StartsWith(
            ExampleUtils.PaidKeyMessage(content,
                missing: new[] { "HardwareVendor" }),
            some + "a paid Resource Key: create one that includes them at ");
        StringAssert.StartsWith(
            ExampleUtils.PaidKeyMessage(content,
                configureUrl: "https://51degrees.com/configure/QKyYH5XT",
                missing: new[] { "TAC" }),
            some + "a Pro or Bespoke Resource Key: create one that " +
            "includes them at https://51degrees.com/configure/QKyYH5XT, ");
        StringAssert.StartsWith(
            ExampleUtils.PaidKeyMessageHtml(content, new[] { "PriceBand" }),
            some + "a Pro or Bespoke Resource Key: create one that " +
            "includes them on the <a href=");
    }

    private static void AssertNoAddToKey(string message)
    {
        Assert.IsFalse(
            message.Contains("add it", StringComparison.Ordinal) ||
            message.Contains("add them", StringComparison.Ordinal),
            "A Resource Key's properties cannot be changed after it is " +
            $"created, so the message must not say to add them. It was: " +
            message);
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
            "<a href=\"https://51degrees.com/configure?utm_source=code" +
            "&amp;utm_medium=example&amp;utm_campaign=51degrees-dotnet" +
            $"&amp;utm_content={content}&amp;utm_term=create-key\">" +
            "configuration page</a>");
        StringAssert.StartsWith(html,
            "Some of the properties this example uses are not in the " +
            "Resource Key in use. They need a paid Resource Key: create one " +
            "that includes them on the ");
        AssertNoAddToKey(html);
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
            standIn.ExampleEnvironment(StandInKey));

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
            standIn.ExampleEnvironment(StandInKey));

        Console.WriteLine(output);
        Assert.AreEqual(0, exitCode,
            $"{assemblyName} should end with exit code 0.");
        Assert.IsFalse(output.Contains("a paid Resource Key",
                StringComparison.Ordinal),
            $"{assemblyName} should not ask a paid key to get a paid key.");
        StringAssert.Contains(output, "Find out more");
    }

    /// <summary>
    /// Every console example reads how long to wait for a cloud request
    /// from its environment, and names the variable when its value is not
    /// a number of seconds, or is more than a request can wait.
    /// </summary>
    [TestMethod]
    [DataRow("GettingStarted",
        "FiftyOne.DeviceDetection.Examples.Cloud.GettingStartedConsole")]
    [DataRow("Configurator",
        "FiftyOne.DeviceDetection.Examples.Cloud.Configurator")]
    [DataRow("GetAllProperties",
        "FiftyOne.DeviceDetection.Examples.Cloud.GetAllProperties")]
    [DataRow("Metadata", "Examples.Cloud.Metadata")]
    [DataRow("TAC", "FiftyOne.DeviceDetection.Examples.Cloud.TacLookup")]
    [DataRow("NativeModel",
        "FiftyOne.DeviceDetection.Examples.Cloud.NativeModelLookup")]
    [DataRow("GettingStarted",
        "FiftyOne.DeviceDetection.Examples.Cloud.GettingStartedConsole",
        "2147483647")]
    public void Example_TimeoutThatIsNotSeconds_NamesTheVariable(
        string example,
        string assemblyName,
        string value = "soon")
    {
        using var standIn = new CloudStandIn(StandInAnswer.PaidKey);
        var environment = standIn.ExampleEnvironment(StandInKey);
        environment[ExampleUtils.CLOUD_TIMEOUT_ENV_VAR] = value;

        var (exitCode, output) = ExampleWithoutKey.Run(
            $"examples/device-detection/Cloud/{example}-Console",
            assemblyName,
            environment);

        Console.WriteLine(output);
        Assert.AreNotEqual(0, exitCode);
        StringAssert.Contains(output, ExampleUtils.CLOUD_TIMEOUT_ENV_VAR);
    }

    /// <summary>
    /// The check behind every message and box. A free key lacks the paid
    /// properties, a paid key has them, and a key whose property list
    /// could not be fetched is unknown, which must not count as lacking
    /// them.
    /// </summary>
    [TestMethod]
    [DataRow(StandInAnswer.FreeKey, true)]
    [DataRow(StandInAnswer.EssentialsKey, false)]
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
            // The stand-in is on this machine, so a slow answer means a busy
            // machine, and no limit is wanted.
            .SetTimeOutSeconds(0)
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
    private const int LazyLoadingTimeoutMilliseconds =
        CloudStandIn.RequestTimeoutSeconds * 1000;

    /// <summary>
    /// The properties the examples show that the free cloud product,
    /// CloudV5Basic, includes. The platform, browser, and hardware
    /// properties first come with a paid product.
    /// </summary>
    private static readonly string[] FreeProductProperties =
        { "ismobile", "devicetype" };

    /// <summary>
    /// The stand-in's free key must offer what a real free key offers and
    /// no more, or the tests that use it would prove the examples against
    /// the wrong key.
    /// </summary>
    [TestMethod]
    public void FreeKeyStandIn_HasOnlyTheFreeProductProperties()
    {
        using var standIn = new CloudStandIn(StandInAnswer.FreeKey);
        using var loggerFactory = new LoggerFactory();
        using var http = new HttpClient();
        var cloud = new CloudRequestEngineBuilder(loggerFactory, http)
            .SetEndPoint(standIn.EndPoint)
            .SetResourceKey(StandInKey)
            // The stand-in is on this machine, so a slow answer means a busy
            // machine, and no limit is wanted.
            .SetTimeOutSeconds(0)
            .Build();
        var device = new DeviceDetectionCloudEngineBuilder(loggerFactory)
            .Build();
        using var pipeline = new PipelineBuilder(loggerFactory)
            .AddFlowElement(cloud)
            .AddFlowElement(device)
            .Build();

        var names = new List<string>(
            pipeline.ElementAvailableProperties["device"].Keys);
        names.Sort(StringComparer.OrdinalIgnoreCase);
        var expected = new List<string>(FreeProductProperties);
        expected.Sort(StringComparer.OrdinalIgnoreCase);
        CollectionAssert.AreEqual(expected,
            names.ConvertAll(n => n.ToLowerInvariant()));
    }

    /// <summary>
    /// With a free key, GettingStarted shows IsMobile, and shows each of
    /// the platform, browser, and hardware properties as not in the key,
    /// because a free key has none of them.
    /// </summary>
    [TestMethod]
    public void GettingStarted_FreeKey_ShowsThePaidPropertiesAsNotInTheKey()
    {
        using var standIn = new CloudStandIn(StandInAnswer.FreeKey);

        var (exitCode, output) = ExampleWithoutKey.Run(
            "examples/device-detection/Cloud/GettingStarted-Console",
            "FiftyOne.DeviceDetection.Examples.Cloud.GettingStartedConsole",
            standIn.ExampleEnvironment(StandInKey));

        Console.WriteLine(output);
        Assert.AreEqual(0, exitCode);
        StringAssert.Contains(output, "\tMobile Device: True");
        var notInKey = FiftyOne.DeviceDetection.Examples.Cloud
            .GettingStartedConsole.Program.Example.NotInKey;
        foreach (var name in new[]
        {
            "Platform Name", "Platform Version", "Browser Name",
            "Browser Version", "Hardware Vendor", "Hardware Name",
        })
        {
            StringAssert.Contains(output, $"\t{name}: {notInKey}");
        }
    }

    /// <summary>
    /// The PMP demo says at start-up when the resource key has no 51Did
    /// properties, ending with the contact link tagged in the same form.
    /// </summary>
    [TestMethod]
    public void PmpWeb_No51DidMessage_EndsWithTheTaggedContactLink()
    {
        var message = FiftyOne.Examples.Cloud.PmpWeb.Settings.No51DidMessage;

        StringAssert.StartsWith(message,
            "The resource key does not include the 51Did properties, so " +
            "the pages will get no 51Did. Create a Resource Key that " +
            "includes them at https://51degrees.com/configure?");
        AssertNoAddToKey(message);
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
