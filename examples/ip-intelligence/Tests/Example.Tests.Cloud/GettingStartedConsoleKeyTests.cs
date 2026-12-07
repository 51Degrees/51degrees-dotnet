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
        var message = ExampleUtils.PaidKeyMessage(content);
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
        StringAssert.Contains(output, ExampleUtils.PaidKeyMessage(content));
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
