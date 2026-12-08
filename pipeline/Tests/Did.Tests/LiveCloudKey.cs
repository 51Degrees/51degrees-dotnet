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
using System.Text.RegularExpressions;

namespace FiftyOne.Did.Tests;

/// <summary>
/// The resource key for the tests that call the live cloud service, read
/// from the one environment variable a test names, the message they skip
/// with when that variable is not set, and the messages they fail with
/// when the cloud answers without what a test asked for. A skipped test
/// names the variable, and never passes, because a cloud test that passes
/// without calling the cloud has proved nothing.
/// </summary>
internal static class LiveCloudKey
{
    /// <summary>
    /// The 51Did resource key.
    /// </summary>
    internal const string DidName = "_51DEGREES_RESOURCE_KEY_51DID";

    /// <summary>
    /// The resource key that carries every property.
    /// </summary>
    internal const string BespokeName = "_51DEGREES_RESOURCE_KEY_BESPOKE";

    /// <summary>
    /// The key from the variable, or null when it is not set.
    /// </summary>
    private static string? FromEnvironment(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private const string AccessiblePropertiesUrl =
        "https://cloud.51degrees.com/api/v4/accessibleproperties?resource=<key>";

    private const string ConfigureUrl =
        "https://51degrees.com/configure?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=pipeline-tests-did.tests-livecloudkey.cs&utm_term=resource-key";

    /// <summary>
    /// The key, skipping the test when the variable is not set.
    /// </summary>
    /// <param name="name">The variable the key is read from.</param>
    /// <param name="product">The product the key has to carry.</param>
    /// <param name="asksFor">What the tests ask the service for.</param>
    internal static string Require(
        string name,
        string product,
        string asksFor)
    {
        var key = FromEnvironment(name);
        if (key == null)
        {
            Assert.Inconclusive(
                "These tests call the live 51Degrees cloud service, so they " +
                "need a resource key and there is nothing to fall back " +
                $"on. {name} is not set. " +
                $"The key has to carry the {product} product, " +
                $"because these tests ask the service for {asksFor}. To see " +
                "the products a key carries, open " +
                $"{AccessiblePropertiesUrl}. Create a key at " +
                $"{ConfigureUrl}.");
        }
        return key;
    }

    /// <summary>
    /// The failure for an answer without the thing the test asked for,
    /// which reads as the key's entitlement rather than a fault.
    /// </summary>
    /// <param name="thing">What the answer did not have.</param>
    /// <param name="reason">The reason the cloud gave, if any.</param>
    /// <param name="product">The product that answers with it.</param>
    internal static string Missing(
        string thing,
        string? reason,
        string product) =>
        $"The cloud answered without {thing} (" +
        (string.IsNullOrWhiteSpace(reason) ? "no reason given" : reason) +
        "), which is what a key that does not carry the " +
        $"{product} product gets.";

    /// <summary>
    /// The start of the reason the cloud gives for holding the 51Did on a
    /// browser's first call. The rest of the text is not pinned.
    /// </summary>
    internal const string HeldReason =
        "Can not form IdProbGlobal. The browser test answers have not " +
        "come back yet";

    /// <summary>
    /// Checks the answer to a browser's first call where the key lists
    /// HumanConfidence, and returns the sealed HumanConfidence from it.
    /// The cloud holds the 51Did on that call and gives the browser tests
    /// instead, so the 51Did can carry their result. Once the tests have
    /// run they send the sealed HumanConfidence back as 51D_BTDone, and
    /// the call that carries it gets the 51Did.
    /// </summary>
    /// <param name="body">The answer to the first call.</param>
    /// <param name="label">Names the call in a failure.</param>
    internal static string HeldForBrowserTests(string body, string label)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var sealedValue =
            root.TryGetProperty("derived", out var derived) &&
            derived.ValueKind == JsonValueKind.Object &&
            derived.TryGetProperty("humanconfidence", out var value) &&
            value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        if (sealedValue == null ||
            Regex.IsMatch(sealedValue, "^[A-Za-z0-9_-]{40,}$") == false)
        {
            Assert.Fail(Missing(
                $"a sealed derived.humanconfidence on the first call for " +
                $"{label}",
                null,
                "HumanConfidence"));
        }
        if (root.TryGetProperty("fodid", out var fodid) == false)
        {
            Assert.Fail(Missing(
                $"the fodid element on the first call for {label}",
                null,
                "FODid"));
        }
        Assert.IsFalse(
            fodid.TryGetProperty("idprobglobal", out var id) &&
            id.ValueKind == JsonValueKind.String,
            $"The first call for {label} has a 51Did, and a browser's " +
            "first call gets none until the browser test answers come back.");
        var reason = NullReason(fodid, "idprobglobal");
        Assert.IsTrue(
            reason != null &&
            reason.StartsWith(HeldReason, StringComparison.Ordinal),
            $"The first call for {label} gives the reason " +
            $"'{reason ?? "none"}' for no 51Did, and the reason should " +
            $"begin '{HeldReason}'.");
        return sealedValue!;
    }

    /// <summary>
    /// The reason the cloud gave for a 51Did field it left empty, which it
    /// writes beside the field with 'nullreason' on the end of the name.
    /// </summary>
    /// <param name="fodid">
    /// The fodid element, or null where there was none.
    /// </param>
    /// <param name="name">The field, for example idprobglobal.</param>
    internal static string? NullReason(JsonElement? fodid, string name) =>
        fodid is JsonElement element &&
        element.TryGetProperty(name + "nullreason", out var reason) &&
        reason.ValueKind == JsonValueKind.String
            ? reason.GetString()
            : null;
}
