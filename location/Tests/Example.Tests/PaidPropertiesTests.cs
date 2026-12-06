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

using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;

namespace FiftyOne.GeoLocation.Example.Tests;

/// <summary>
/// Runs each location example against a stand-in for the cloud service
/// that answers as for a free resource key, which has no Road. The example
/// should say how to get Road, covering a free key and a paid key set up
/// without it, ending with the contact link tagged with the five
/// parameters in order. CombiningServices should also say a key is set
/// without printing it. No real key or network is needed.
/// </summary>
[TestClass]
public class PaidPropertiesTests
{
    /// <summary>
    /// A value that stands for a secret, which no output may contain.
    /// </summary>
    private const string StandInKey = "stand-in-key-never-printed";

    /// <summary>
    /// The seconds a request to the stand-in may take.
    /// </summary>
    private const int CloudRequestTimeoutSeconds = 30;

    /// <summary>
    /// Runs the action with the console's output captured.
    /// </summary>
    private static string Capture(Action run)
    {
        var console = Console.Out;
        using var output = new StringWriter();
        Console.SetOut(output);
        try
        {
            run();
        }
        finally
        {
            Console.SetOut(console);
        }
        Console.WriteLine(output.ToString());
        return output.ToString();
    }

    private static void AssertSaysHowToGetRoad(
        string output,
        string message,
        string content)
    {
        StringAssert.Contains(output, message);
        StringAssert.StartsWith(message,
            "Road needs a paid Resource Key. If yours is paid, add it on " +
            "the configuration page at https://51degrees.com/configure?");
        StringAssert.EndsWith(message,
            ". If it is free, contact us about a paid one at " +
            "https://51degrees.com/contact-us?utm_source=code" +
            "&utm_medium=example&utm_campaign=51degrees-dotnet" +
            $"&utm_content={content}&utm_term=paid-properties");
    }

    [TestMethod]
    public void GettingStarted_FreeKey_SaysHowToGetRoad()
    {
        using var standIn = new FreeKeyStandIn();

        var output = Capture(() => new GettingStarted.Program.Example().Run(
            StandInKey, standIn.EndPoint, CloudRequestTimeoutSeconds));

        StringAssert.Contains(output, "Country: United Kingdom");
        AssertSaysHowToGetRoad(output,
            GettingStarted.Program.Example.NoPaidProperty,
            "examples-cloud-gettingstarted-program.cs");
    }

    [TestMethod]
    public void CombiningServices_FreeKey_SaysHowToGetRoadAndNotTheKey()
    {
        using var standIn = new FreeKeyStandIn();

        var output = Capture(() => new CombiningServices.Program.Example().Run(
            StandInKey, standIn.EndPoint, CloudRequestTimeoutSeconds));

        StringAssert.Contains(output, "IsMobile: True");
        AssertSaysHowToGetRoad(output,
            CombiningServices.Program.Example.NoPaidProperty,
            "examples-combiningservices-program.cs");
        StringAssert.Contains(output,
            CombiningServices.Program.Example.KeyIsSet);
        Assert.IsFalse(output.Contains(StandInKey, StringComparison.Ordinal),
            "The example must never print the resource key.");
    }

    /// <summary>
    /// The other tests in this process run the example too, so a run must
    /// not leave anything behind that stops the next one.
    /// </summary>
    [TestMethod]
    public void CombiningServices_RunsTwiceInOneProcess()
    {
        using var standIn = new FreeKeyStandIn();

        for (var run = 1; run <= 2; run++)
        {
            var output = Capture(() =>
                new CombiningServices.Program.Example().Run(
                    StandInKey, standIn.EndPoint, CloudRequestTimeoutSeconds));

            StringAssert.Contains(output, "IsMobile: True",
                $"Run {run} gave no result.");
        }
    }
}
