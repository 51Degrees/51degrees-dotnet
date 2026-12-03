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
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace FiftyOne.HumanConfidence.Examples.Tests;

/// <summary>
/// The calls the example's server makes to the live cloud, with keys from
/// the environment. One test checks that the Bespoke key carries
/// HumanConfidence. The passive call and the call with a key outside
/// Bespoke need HumanConfidenceSource, which the production cloud does not
/// serve yet, so those tests are in the <see cref="StagingCategory"/>
/// category and call the staging cloud. A level is High, Medium or Low, and
/// Unknown is not one. A test without a name it needs skips and names it
/// rather than pass without calling the cloud, and neither the key nor a
/// sealed result is ever printed.
/// </summary>
[TestClass]
public class LiveCloudTests
{
    public TestContext TestContext { get; set; } = null!;

    /// <summary>
    /// The category of the tests that need the staging cloud. The shared
    /// CI flow leaves it out, because the staging names never reach it.
    /// </summary>
    internal const string StagingCategory = "CloudStaging";

    /// <summary>
    /// The variable the key is read from, which holds the key that carries
    /// every property, HumanConfidence among them.
    /// </summary>
    internal const string KeyName = "_51DEGREES_RESOURCE_KEY_BESPOKE";

    /// <summary>
    /// The variable holding a key outside the Bespoke product, which
    /// carries no HumanConfidenceSource.
    /// </summary>
    internal const string BasicKeyName = "_51DEGREES_RESOURCE_KEY_BASIC";

    /// <summary>
    /// The variable holding a Bespoke key the staging cloud resolves. It
    /// is not the production key, which the staging cloud may not know.
    /// </summary>
    internal const string StagingKeyName = "RESOURCE_KEY_BESPOKE_STAGING";

    /// <summary>
    /// The variable naming the staging cloud's API base, ending /api/v4/.
    /// It has no default, so a staging test never calls another cloud.
    /// </summary>
    internal const string StagingEndpointVariable = "CLOUD_STAGING_ENDPOINT";

    /// <summary>
    /// The properties the passive request names, so the answer carries
    /// both whatever the key's own property list holds.
    /// </summary>
    private const string Values =
        "derived.humanconfidence,derived.humanconfidencesource";

    internal const string EndpointVariable = "_51DEGREES_CLOUD_ENDPOINT";
    internal const string DefaultEndpoint = "https://cloud.51degrees.com/api/v4/";

    private const string ConfigureUrl =
        "https://51degrees.com/configure?utm_source=code&utm_medium=example&utm_campaign=51degrees-dotnet&utm_content=pipeline-tests-humanconfidence.examples.tests-livecloudtests.cs&utm_term=resource-key";

    private static readonly string[] Levels = { "High", "Medium", "Low" };

    /// <summary>
    /// The API base the example calls, read the way the example reads it.
    /// </summary>
    internal static string Endpoint()
    {
        var endpoint = Environment.GetEnvironmentVariable(EndpointVariable);
        return (string.IsNullOrWhiteSpace(endpoint)
            ? DefaultEndpoint : endpoint.Trim()).TrimEnd('/') + "/";
    }

    /// <summary>
    /// The staging cloud's API base, from its own variable alone.
    /// </summary>
    internal static string StagingEndpoint()
    {
        var endpoint = Environment.GetEnvironmentVariable(
            StagingEndpointVariable);
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            Assert.Inconclusive(
                "This test needs a cloud that serves HumanConfidenceSource, " +
                "which the production cloud does not yet. " +
                $"{StagingEndpointVariable} is not set. It names the " +
                "staging cloud, ending /api/v4/, and only CI holds it.");
        }
        return endpoint!.Trim().TrimEnd('/') + "/";
    }

    private static string RequireKey(string name = KeyName)
    {
        var key = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(key))
        {
            Assert.Inconclusive(
                "This test calls the live 51Degrees cloud service, so it " +
                "needs a resource key and there is nothing to fall back " +
                $"on. {name} is not set. {EndpointVariable} names the " +
                $"service, and defaults to {DefaultEndpoint}. Create a " +
                $"key at {ConfigureUrl}.");
        }
        return key!;
    }

    /// <summary>
    /// A key for a test against the staging cloud, from the variable
    /// named.
    /// </summary>
    internal static string RequireStagingKey(string name)
    {
        var key = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(key))
        {
            Assert.Inconclusive(
                "This test calls the staging cloud in " +
                $"{StagingEndpointVariable}, so it needs a resource key " +
                $"that cloud resolves. {name} is not set.");
        }
        return key!;
    }

    /// <summary>
    /// A message with the key taken out, because a failed request can
    /// quote its URL.
    /// </summary>
    private static string Redact(string text, string key) =>
        text.Replace(key, "<key>", StringComparison.Ordinal);

    /// <summary>
    /// True for a sealed result, being text that is not blank and is none
    /// of the levels in any letter case.
    /// </summary>
    internal static bool IsSealed(string? value) =>
        string.IsNullOrWhiteSpace(value) == false &&
        Levels.Contains(value, StringComparer.OrdinalIgnoreCase) == false;

    /// <summary>
    /// True for Unknown in any letter case, which is not a HumanConfidence
    /// value.
    /// </summary>
    internal static bool IsUnknown(string? value) =>
        string.Equals(
            value?.Trim(), "Unknown", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The derived properties for a failure message, with the key taken out
    /// and a sealed HumanConfidence shown by its length alone.
    /// </summary>
    internal static string Shown(JsonElement derived, string key)
    {
        var parts = new List<string>();
        foreach (var property in derived.EnumerateObject())
        {
            var value = property.Value;
            var text = value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
            parts.Add(property.Name + ": " + (
                property.NameEquals("humanconfidence") && IsSealed(text)
                    ? $"a sealed result of {text!.Length} characters"
                    : Redact(value.GetRawText(), key)));
        }
        return "{ " + string.Join(", ", parts) + " }";
    }

    [TestMethod]
    [Timeout(60_000)]
    public async Task TheKeyCarriesHumanConfidence()
    {
        var key = RequireKey();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        string json;
        try
        {
            json = await http.GetStringAsync(
                Endpoint() + "accessibleproperties?resource=" + key);
        }
        catch (HttpRequestException ex)
        {
            Assert.Fail("accessibleproperties failed: " + Redact(ex.Message, key));
            return;
        }
        using var document = JsonDocument.Parse(json);
        var names = new List<string>();
        if (document.RootElement.TryGetProperty("Products", out var products))
        {
            foreach (var product in products.EnumerateObject())
            {
                if (product.Value.TryGetProperty("Properties", out var properties))
                {
                    names.AddRange(properties.EnumerateArray()
                        .Select(p => p.GetProperty("Name").GetString())
                        .Where(n => n != null)
                        .Select(n => n!));
                }
            }
        }
        TestContext.WriteLine($"The key carries {names.Count} properties.");
        CollectionAssert.Contains(names, "HumanConfidence",
            "The key does not carry HumanConfidence, so the example would " +
            $"show its contact us link rather than a level. Set {KeyName} " +
            "to a key that carries it.");
    }

    [TestMethod]
    [TestCategory(StagingCategory)]
    [Timeout(60_000)]
    public async Task ThePassiveCallAnswersASourceAndASealedResult()
    {
        var endpoint = StagingEndpoint();
        var key = RequireStagingKey(StagingKeyName);
        var (status, body) = await PassiveAsync(endpoint, key);
        Assert.AreEqual(200, status,
            "The passive call did not succeed: " + Redact(body, key));
        using var document = JsonDocument.Parse(body);
        Assert.IsTrue(
            document.RootElement.TryGetProperty("derived", out var derived),
            "The answer has no derived object: " + Redact(body, key));
        Assert.IsTrue(
            derived.TryGetProperty("humanconfidencesource", out var source),
            "The answer has no humanconfidencesource: " +
            Shown(derived, key));
        Assert.AreEqual("Passive", source.GetString(),
            "A request with no browser tests is passive: " +
            Shown(derived, key));
        Assert.IsTrue(
            derived.TryGetProperty("humanconfidence", out var result),
            "The answer has no humanconfidence: " + Shown(derived, key));
        var text = result.ValueKind == JsonValueKind.String
            ? result.GetString()
            : null;
        Assert.IsFalse(IsUnknown(text),
            "Unknown is not a HumanConfidence value.");
        Assert.IsTrue(IsSealed(text),
            "The Bespoke key's passive call gets a sealed HumanConfidence: " +
            Shown(derived, key));
        TestContext.WriteLine(
            $"A sealed result of {text!.Length} characters.");
    }

    [TestMethod]
    [TestCategory(StagingCategory)]
    [Timeout(60_000)]
    public async Task AKeyOutsideBespokeGetsNoSource()
    {
        var endpoint = StagingEndpoint();
        var key = RequireStagingKey(BasicKeyName);
        var (status, body) = await PassiveAsync(endpoint, key);
        Assert.AreEqual(200, status,
            "The passive call did not succeed: " + Redact(body, key));
        using var document = JsonDocument.Parse(body);
        Assert.IsTrue(
            document.RootElement.TryGetProperty("derived", out var derived),
            "The answer has no derived object: " + Redact(body, key));
        Assert.IsTrue(
            derived.TryGetProperty("humanconfidencesource", out var source),
            "The answer has no humanconfidencesource at all, so this cloud " +
            "does not serve HumanConfidenceSource: " + Shown(derived, key));
        Assert.AreEqual(JsonValueKind.Null, source.ValueKind,
            "A key outside the Bespoke product should get a null " +
            "humanconfidencesource, but the answer has " +
            Redact(source.GetRawText(), key) + ".");
        Assert.IsTrue(
            derived.TryGetProperty(
                "humanconfidencesourcenullreason", out var reason),
            "The null humanconfidencesource has no " +
            "humanconfidencesourcenullreason: " + Shown(derived, key));
        Assert.AreEqual(JsonValueKind.String, reason.ValueKind,
            "humanconfidencesourcenullreason should be a string, but the " +
            "answer has " + Redact(reason.GetRawText(), key) + ".");
        TestContext.WriteLine(
            "No source, because: " + Redact(reason.GetString()!, key));
    }

    /// <summary>
    /// Posts the evidence a server passes on from a visitor's request to
    /// the key's JSON path on the cloud given, as the example does, naming
    /// the two properties, and returns the status and the body.
    /// </summary>
    private static async Task<(int Status, string Body)> PassiveAsync(
        string endpoint, string key)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var form = new Dictionary<string, string>
        {
            ["user-agent"] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " +
                "AppleWebKit/537.36 (KHTML, like Gecko) Chrome/142.0.0.0 " +
                "Safari/537.36",
            ["values"] = Values,
        };
        try
        {
            using var answer = await http.PostAsync(
                endpoint + key + ".json", new FormUrlEncodedContent(form));
            return ((int)answer.StatusCode,
                await answer.Content.ReadAsStringAsync());
        }
        catch (HttpRequestException ex)
        {
            Assert.Fail("The passive call failed: " + Redact(ex.Message, key));
            throw;
        }
    }
}
