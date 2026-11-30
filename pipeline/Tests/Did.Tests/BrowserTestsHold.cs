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
using System.Text.Json;

namespace FiftyOne.Did.Tests;

/// <summary>
/// Where a call to the cloud's json endpoint requests HumanConfidence, and
/// so an Active result is possible, the cloud holds the 51Did back on that
/// call, so that the 51Did can carry the Value of a later call that brings
/// the browser test answers. The answer to a call that requested
/// HumanConfidence holds the browser tests the cloud hands out with it,
/// which is how a live test tells the two apart. A call that did not
/// request HumanConfidence returns the 51Did at once, as before. Only the
/// first call is checked here.
/// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#when-a-pages-results-complete">Specification</see>
/// </summary>
internal static class BrowserTestsHold
{
    /// <summary>
    /// Whether the cloud held the 51Did back on a server's first call,
    /// because the call requested HumanConfidence. Where it did, the
    /// answer must hold no 51Did, and the test fails if it does. Where
    /// the call did not request HumanConfidence, this is false and the
    /// answer is read for its 51Did as before.
    /// </summary>
    /// <param name="body">The answer to the first call.</param>
    /// <param name="label">Names the call in a failure.</param>
    /// <returns>
    /// True where the call requested HumanConfidence and the answer holds
    /// no 51Did.
    /// </returns>
    internal static bool HeldBack(string body, string label)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        if (RequestedHumanConfidence(root) == false)
        {
            return false;
        }
        Assert.IsFalse(Has51Did(root),
            $"{label}: a server's first call that requested " +
            "HumanConfidence returned a 51Did.");
        Console.WriteLine(
            $"{label}: the call requested HumanConfidence, and the first " +
            "call held the 51Did back.");
        return true;
    }

    /// <summary>
    /// Whether the call requested HumanConfidence, being whether the answer
    /// holds the browser tests the cloud hands out with it.
    /// </summary>
    private static bool RequestedHumanConfidence(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object &&
        root.TryGetProperty("browserderived", out var browser) &&
        browser.ValueKind == JsonValueKind.Object &&
        TryGetIgnoringCase(browser, "browsertestsjavascript", out var tests) &&
        tests.ValueKind == JsonValueKind.String &&
        string.IsNullOrEmpty(tests.GetString()) == false;

    /// <summary>
    /// Whether the answer holds a probabilistic 51Did.
    /// </summary>
    private static bool Has51Did(JsonElement root)
    {
        if (root.TryGetProperty("fodid", out var fodid) == false ||
            fodid.ValueKind != JsonValueKind.Object)
        {
            return false;
        }
        foreach (var name in new[] { "idprobglobal", "idproblic" })
        {
            if (fodid.TryGetProperty(name, out var value) &&
                value.ValueKind == JsonValueKind.String &&
                string.IsNullOrEmpty(value.GetString()) == false)
            {
                return true;
            }
        }
        return false;
    }

    private static bool TryGetIgnoringCase(
        JsonElement element,
        string name,
        out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name,
                StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
        value = default;
        return false;
    }
}
