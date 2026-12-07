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

using FiftyOne.GeoLocation;
using FiftyOne.GeoLocation.Core;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;

namespace FiftyOne.GeoLocation.Example.Tests;

/// <summary>
/// Runs each location example against a stand-in for the cloud service
/// that answers as for a free resource key, which has Country and not Town
/// or Road. The example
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
        // Road is only in the Pro and Bespoke Resource Keys, and a key's
        // properties cannot be changed after it is created, so the message
        // says to create one that includes it, never to add it.
        Assert.AreEqual(
            "Road is not in the Resource Key in use. It needs a Pro or " +
            "Bespoke Resource Key: create one that includes it at " +
            "https://51degrees.com/configure?utm_source=code" +
            "&utm_medium=example&utm_campaign=51degrees-dotnet" +
            $"&utm_content={content}&utm_term=create-key, or contact us " +
            "about which key you need at " +
            "https://51degrees.com/contact-us?utm_source=code" +
            "&utm_medium=example&utm_campaign=51degrees-dotnet" +
            $"&utm_content={content}&utm_term=paid-properties.",
            message);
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
    /// A free key has Country and none of State, County, Town or Road, so
    /// the web example must treat all four as needing a paid key and read
    /// none of them.
    /// </summary>
    [TestMethod]
    public void AspNetCore_FreeKey_AllFourPaidPropertiesAreMissing()
    {
        using var standIn = new FreeKeyStandIn();
        using var loggerFactory = new LoggerFactory();
        using var pipeline = new GeoLocationPipelineBuilder(loggerFactory)
            .UseCloud(StandInKey, GeoLocationProvider.FiftyOneDegrees)
            .SetEndPoint(standIn.EndPoint)
            .SetCloudRequestTimeOutSeconds(CloudRequestTimeoutSeconds)
            .Build();

        var (missing, included) = AspNetCore.Controllers.HomeController
            .SortPaidProperties(pipeline);

        CollectionAssert.AreEqual(
            new[] { "State", "County", "Town", "Road" },
            new System.Collections.Generic.List<string>(missing));
        Assert.IsEmpty(included);
    }

    /// <summary>
    /// The page's note names the missing properties and the key they need.
    /// Town is in every paid Resource Key, and State, County, and Road only
    /// in the Pro and Bespoke ones. A key's properties cannot be changed
    /// after it is created, so the page goes on to say where to create one.
    /// </summary>
    [TestMethod]
    [DataRow("Town",
        "Town is not in the Resource Key in use. It needs a paid Resource " +
        "Key")]
    [DataRow("Road",
        "Road is not in the Resource Key in use. It needs a Pro or Bespoke " +
        "Resource Key")]
    [DataRow("State,County",
        "State and County are not in the Resource Key in use. They need a " +
        "Pro or Bespoke Resource Key")]
    [DataRow("State,County,Town,Road",
        "State, County, Town, and Road are not in the Resource Key in use. " +
        "They need a paid Resource Key, and State, County, and Road need a " +
        "Pro or Bespoke one")]
    public void AspNetCore_NotInKey_NamesTheKeyTheyNeed(
        string missing,
        string expected)
    {
        Assert.AreEqual(expected, AspNetCore.Controllers.HomeController
            .NotInKey(missing.Split(',')));
    }

    /// <summary>
    /// The page never says to add the missing properties to the key in use.
    /// </summary>
    [TestMethod]
    public void AspNetCore_Page_SaysToCreateAKey()
    {
        var page = File.ReadAllText(Path.Combine(
            RepositoryRoot(), "location", "Examples", "Cloud", "AspNetCore",
            "Views", "Home", "Index.cshtml"));

        StringAssert.Contains(page,
            "NotInKey(missing): create one that includes");
        Assert.IsFalse(page.Contains("If yours is paid, add",
            StringComparison.Ordinal));
    }

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(
            AppContext.BaseDirectory);
        while (folder != null &&
            Directory.Exists(
                Path.Combine(folder.FullName, "location")) == false)
        {
            folder = folder.Parent;
        }
        Assert.IsNotNull(folder, "The repository root was not found.");
        return folder.FullName;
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
