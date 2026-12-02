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
using System.Text.Json;

namespace FiftyOne.HumanConfidence.Examples.Tests;

/// <summary>
/// The helpers the live tests use to tell a level from a sealed result and
/// to keep a sealed result out of failure messages, checked with no cloud.
/// </summary>
[TestClass]
public class LiveCloudHelperTests
{
    [DataTestMethod]
    [DataRow("High")]
    [DataRow("Medium")]
    [DataRow("Low")]
    [DataRow("high")]
    [DataRow("MEDIUM")]
    [DataRow("lOw")]
    [DataRow("")]
    [DataRow(" ")]
    [DataRow(null)]
    public void ALevelOrABlankIsNotSealed(string? value) =>
        Assert.IsFalse(LiveCloudTests.IsSealed(value));

    [DataTestMethod]
    [DataRow("opaque-text")]
    [DataRow("Unknown")]
    public void OtherTextIsSealed(string value) =>
        Assert.IsTrue(LiveCloudTests.IsSealed(value));

    [DataTestMethod]
    [DataRow("Unknown")]
    [DataRow("unknown")]
    [DataRow(" UNKNOWN ")]
    public void UnknownInAnyCaseIsUnknown(string value) =>
        Assert.IsTrue(LiveCloudTests.IsUnknown(value));

    [TestMethod]
    public void ALevelOrASealedResultIsNotUnknown()
    {
        Assert.IsFalse(LiveCloudTests.IsUnknown("High"));
        Assert.IsFalse(LiveCloudTests.IsUnknown("opaque-text"));
    }

    [TestMethod]
    public void ShownHidesASealedResultAndTheKey()
    {
        using var document = JsonDocument.Parse(
            "{\"humanconfidence\":\"opaque-text\"," +
            "\"humanconfidencesource\":\"Passive\"," +
            "\"note\":\"made with test-key\"}");
        var shown = LiveCloudTests.Shown(document.RootElement, "test-key");
        StringAssert.DoesNotMatch(shown,
            new System.Text.RegularExpressions.Regex("opaque-text"));
        StringAssert.DoesNotMatch(shown,
            new System.Text.RegularExpressions.Regex("test-key"));
        StringAssert.Contains(shown, "a sealed result of 11 characters");
        StringAssert.Contains(shown, "Passive");
    }

    [TestMethod]
    public void ShownKeepsALevel()
    {
        using var document = JsonDocument.Parse(
            "{\"humanconfidence\":\"Low\"}");
        StringAssert.Contains(
            LiveCloudTests.Shown(document.RootElement, "test-key"), "Low");
    }
}
