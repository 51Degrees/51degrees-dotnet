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
using System.Collections.Generic;

namespace FiftyOne.IpIntelligence.Example.Tests.Cloud;

/// <summary>
/// Runs each IP Intelligence cloud GettingStarted console's own build as a
/// process against a stand-in for the cloud service. With a free key it
/// must show the properties the key lacks as not in the key, say how to
/// get a paid key, and end with Find out more and exit code 0. With a paid
/// key, where one value is empty for the address, it must not say so.
/// </summary>
[TestClass]
public class GettingStartedConsoleKeyTests
{
    /// <summary>
    /// Any value, because the stand-in accepts every key.
    /// </summary>
    private const string StandInKey = "stand-in-key";

    private static (int ExitCode, string Output) Run(
        string projectFolder,
        string assemblyName,
        IpiStandIn standIn)
    {
        var (exitCode, output) = ExampleWithoutKey.Run(
            projectFolder,
            assemblyName,
            new Dictionary<string, string>
            {
                [ExampleUtils.RESOURCE_KEY_ENV_VAR] = StandInKey,
                [ExampleUtils.CLOUD_ENDPOINT_ENV_VAR] = standIn.EndPoint,
            });
        Console.WriteLine(output);
        Assert.IsFalse(
            output.Contains("Unhandled exception",
                StringComparison.OrdinalIgnoreCase),
            $"{assemblyName} should not end on an unhandled exception.");
        Assert.AreEqual(0, exitCode,
            $"{assemblyName} should end with exit code 0.");
        return (exitCode, output);
    }

    /// <summary>
    /// The message an example writes, worked out here rather than by the
    /// code under test, so that a wrong key in the message is caught.
    /// </summary>
    /// <param name="content">The example's file as a lower case slug.</param>
    /// <param name="tier">The key the message should name.</param>
    private static string Expected(string content, string tier) =>
        "Some of the properties this example uses are not in the Resource " +
        $"Key in use. They need {tier}: create one that includes them at " +
        ExampleUtils.TaggedLink("configure", content,
            ExampleUtils.CREATE_KEY_TERM) +
        ", or contact us about which key you need at " +
        ExampleUtils.TaggedLink("contact-us", content,
            ExampleUtils.PAID_PROPERTIES_TERM) + ".";

    private const string ProOrBespoke = "a Pro or Bespoke Resource Key";

    [TestMethod]
    [DataRow("examples/ip-intelligence/Cloud/GettingStarted-Console",
        "FiftyOne.IpIntelligence.Examples.Cloud.GettingStartedConsole",
        "examples-cloud-gettingstarted-console-program.cs")]
    [DataRow("examples/ip-intelligence/Cloud/Mixed/GettingStarted-Console",
        "FiftyOne.IpIntelligence.Examples.Mixed.Cloud.GettingStartedConsole",
        "examples-cloud-mixed-gettingstarted-console-program.cs")]
    public void Console_FreeKey_SaysHowToGetAPaidKey(
        string projectFolder,
        string assemblyName,
        string content)
    {
        using var standIn = new IpiStandIn(IpiKey.Free);

        var (_, output) = Run(projectFolder, assemblyName, standIn);

        StringAssert.Contains(output, "Town: not in the resource key in use");
        // A free key lacks RegisteredName too, which only a Pro or Bespoke
        // key has.
        var message = Expected(content, ProOrBespoke);
        var at = output.IndexOf(message, StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, at,
            $"{assemblyName} should say how to get a paid key.");
        Assert.IsGreaterThan(at,
            output.IndexOf("Find out more", at, StringComparison.Ordinal),
            $"{assemblyName} should end with the Find out more section.");
    }

    /// <summary>
    /// A key of the lowest paid tier has Town and not RegisteredName, which
    /// the examples show, so they must still say how to get a key with it.
    /// </summary>
    [TestMethod]
    [DataRow("examples/ip-intelligence/Cloud/GettingStarted-Console",
        "FiftyOne.IpIntelligence.Examples.Cloud.GettingStartedConsole",
        "examples-cloud-gettingstarted-console-program.cs",
        "RegisteredName")]
    [DataRow("examples/ip-intelligence/Cloud/Mixed/GettingStarted-Console",
        "FiftyOne.IpIntelligence.Examples.Mixed.Cloud.GettingStartedConsole",
        "examples-cloud-mixed-gettingstarted-console-program.cs",
        "Registered Name")]
    public void Console_EssentialsKey_SaysHowToGetRegisteredName(
        string projectFolder,
        string assemblyName,
        string content,
        string label)
    {
        using var standIn = new IpiStandIn(IpiKey.Essentials);

        var (_, output) = Run(projectFolder, assemblyName, standIn);

        StringAssert.Contains(output, "Town: Reading");
        StringAssert.Contains(output,
            $"{label}: not in the resource key in use");
        StringAssert.Contains(output, Expected(content, ProOrBespoke));
    }

    /// <summary>
    /// GetAllProperties and Metadata show RegisteredName and the other Pro
    /// or Bespoke properties as well as Town, so with a free key they name
    /// a Pro or Bespoke key rather than only the first missing property.
    /// </summary>
    [TestMethod]
    [DataRow("examples/ip-intelligence/Cloud/GetAllProperties-Console",
        "FiftyOne.IpIntelligence.Examples.Cloud.GetAllProperties",
        "examples-cloud-getallproperties-console-program.cs")]
    [DataRow("examples/ip-intelligence/Cloud/Metadata-Console",
        "Examples.Cloud.Metadata",
        "examples-cloud-metadata-console-program.cs")]
    public void Console_FreeKey_NamesAProOrBespokeKey(
        string projectFolder,
        string assemblyName,
        string content)
    {
        using var standIn = new IpiStandIn(IpiKey.Free);

        var (_, output) = Run(projectFolder, assemblyName, standIn);

        StringAssert.Contains(output, Expected(content, ProOrBespoke));
    }

    /// <summary>
    /// A key with every IP Intelligence property the Mixed example shows
    /// but only the free device properties lacks HardwareVendor alone,
    /// which every paid key has, so the message names any paid key and
    /// not a Pro or Bespoke one.
    /// </summary>
    [TestMethod]
    public void MixedConsole_OnlyHardwareVendorMissing_NamesAPaidKey()
    {
        const string content =
            "examples-cloud-mixed-gettingstarted-console-program.cs";
        using var standIn = new IpiStandIn(IpiKey.ProIpFreeDevice);

        var (_, output) = Run(
            "examples/ip-intelligence/Cloud/Mixed/GettingStarted-Console",
            "FiftyOne.IpIntelligence.Examples.Mixed.Cloud.GettingStartedConsole",
            standIn);

        StringAssert.Contains(output, "Town: Reading");
        StringAssert.Contains(output,
            Expected(content, "a paid Resource Key"));
        Assert.IsFalse(output.Contains(ProOrBespoke, StringComparison.Ordinal),
            "Only HardwareVendor is missing, which every paid key has.");
    }

    [TestMethod]
    [DataRow("examples/ip-intelligence/Cloud/GettingStarted-Console",
        "FiftyOne.IpIntelligence.Examples.Cloud.GettingStartedConsole")]
    [DataRow("examples/ip-intelligence/Cloud/Mixed/GettingStarted-Console",
        "FiftyOne.IpIntelligence.Examples.Mixed.Cloud.GettingStartedConsole")]
    public void Console_PaidKeyWithAnEmptyValue_SaysNothingAboutPaidKeys(
        string projectFolder,
        string assemblyName)
    {
        using var standIn = new IpiStandIn(IpiKey.Pro);

        var (_, output) = Run(projectFolder, assemblyName, standIn);

        StringAssert.Contains(output, "No town is known for this address.");
        Assert.IsFalse(output.Contains("need a paid Resource Key",
                StringComparison.Ordinal),
            $"{assemblyName} should not ask a paid key to get a paid key.");
        StringAssert.Contains(output, "Find out more");
    }
}
