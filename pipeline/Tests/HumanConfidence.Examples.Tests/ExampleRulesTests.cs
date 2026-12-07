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
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace FiftyOne.HumanConfidence.Examples.Tests;

/// <summary>
/// The rules every Human Confidence web example keeps, read from the
/// example's own files, so that a change to the page, the server or the
/// README that breaks one is caught without a browser or a key. The server
/// listens on port 5151 unless told otherwise, reads its resource key and
/// its endpoint from the agreed variables, ends its page with a Find out
/// more section whose links are tagged, links to contact us for a key that
/// does not carry the property, and never says how the cloud works the
/// level out, because a cloud property is read, not re-derived.
/// </summary>
[TestClass]
public class ExampleRulesTests
{
    /// <summary>
    /// The example's folder, relative to the repository root.
    /// </summary>
    private const string ExampleFolder = "pipeline/Examples/HumanConfidence";

    private const string Program = "HumanConfidenceWeb/Program.cs";
    private const string Page = "HumanConfidenceWeb/page.html";
    private const string ReadMe = "README.md";

    /// <summary>
    /// The port every web example listens on by default.
    /// </summary>
    private const string Port = "5151";

    /// <summary>
    /// The variable every web example reads the ports it listens on from.
    /// </summary>
    private const string PortsVariable = "_51DEGREES_EXAMPLE_HTTP_PORTS";

    /// <summary>
    /// The port the example listened on before the rule.
    /// </summary>
    private const string OldPort = "5110";

    private const string KeyVariable = "_51DEGREES_RESOURCE_KEY";
    private const string EndpointVariable = "_51DEGREES_CLOUD_ENDPOINT";

    /// <summary>
    /// The files that can hold the rules, with the build output left out.
    /// </summary>
    private static readonly string[] SourceExtensions =
    {
        ".cs",
        ".html",
        ".md",
    };

    /// <summary>
    /// A link to 51degrees.com, as a page or a program writes it.
    /// </summary>
    private static readonly Regex AnyLink = new Regex(
        @"https://51degrees\.com/[^""'\s<)]*");

    /// <summary>
    /// A link to 51degrees.com tagged as example output, with the content
    /// and term that say which file and which section it came from. A page
    /// writes the ampersands as entities.
    /// </summary>
    private static readonly Regex TaggedLink = new Regex(
        @"^https://51degrees\.com/[^?]*\?" +
        @"utm_source=code&(amp;)?utm_medium=example&(amp;)?" +
        @"utm_campaign=51degrees-dotnet&(amp;)?" +
        @"utm_content=[a-z0-9.-]+&(amp;)?utm_term=[a-z0-9-]+$");

    /// <summary>
    /// A tagged link to where someone asks 51Degrees for the property.
    /// </summary>
    private static readonly Regex ContactUsLink = new Regex(
        @"https://51degrees\.com/contact-us\?utm_source=code&amp;");

    /// <summary>
    /// Phrases that describe how the cloud reaches the level. An example
    /// shows the level the cloud gives and leaves the working to the cloud.
    /// </summary>
    private static readonly string[] HowTheLevelIsWorkedOut =
    {
        "worked out",
        "TLS inspection",
        "headless",
        "genuine device",
        "genuine computer",
        "Firefox",
    };

    private static string Root() => Path.Combine(
        ExampleWithoutKey.RepositoryRoot(),
        ExampleFolder.Replace('/', Path.DirectorySeparatorChar));

    // Line endings become '\n', so the checks read the same text on Windows,
    // where the files are checked out with CRLF.
    private static string Text(string relative) => File.ReadAllText(
        Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar)))
        .Replace("\r\n", "\n");

    /// <summary>
    /// The example's source files, as paths relative to its folder with
    /// forward slashes, leaving out what a build writes.
    /// </summary>
    private static List<string> SourceFiles()
    {
        var root = Root();
        return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => SourceExtensions.Contains(Path.GetExtension(f)))
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => f.Split('/').Any(part =>
                part == "bin" || part == "obj") == false)
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();
    }

    [TestMethod]
    public void TheServerListensOn5151ByDefault()
    {
        var program = Text(Program);
        Assert.IsTrue(
            program.Contains(
                $"GetEnvironmentVariable(\"{PortsVariable}\")",
                StringComparison.Ordinal),
            $"{Program} should read the ports it listens on from " +
            $"{PortsVariable}.");
        Assert.IsTrue(
            program.Contains($"{{ {Port} }}", StringComparison.Ordinal),
            $"{Program} should listen on port {Port} when {PortsVariable} " +
            "is not set.");
        var readMe = Text(ReadMe);
        Assert.IsTrue(
            readMe.Contains(PortsVariable, StringComparison.Ordinal),
            $"{ReadMe} should document {PortsVariable}.");
        Assert.IsTrue(
            readMe.Contains($"localhost:{Port}", StringComparison.Ordinal),
            $"{ReadMe} should say the page is at localhost:{Port}.");
        var stale = SourceFiles()
            .Where(f => Text(f).Contains(OldPort, StringComparison.Ordinal))
            .ToList();
        Assert.AreEqual(0, stale.Count,
            $"These files still say port {OldPort}:\n" +
            string.Join("\n", stale));
    }

    [TestMethod]
    public void TheKeyAndTheEndpointComeFromTheAgreedVariables()
    {
        var program = Text(Program);
        Assert.IsTrue(
            program.Contains($"GetEnvironmentVariable(\"{KeyVariable}\")",
                StringComparison.Ordinal),
            $"{Program} should read the resource key from {KeyVariable}.");
        Assert.IsTrue(
            program.Contains($"GetEnvironmentVariable(\"{EndpointVariable}\")",
                StringComparison.Ordinal),
            $"{Program} should read the endpoint from {EndpointVariable}.");
        var readMe = Text(ReadMe);
        Assert.IsTrue(
            readMe.Contains(KeyVariable, StringComparison.Ordinal) &&
            readMe.Contains(EndpointVariable, StringComparison.Ordinal),
            $"{ReadMe} should document {KeyVariable} and {EndpointVariable}.");
    }

    [TestMethod]
    public void ThePageEndsWithFindOutMoreAndEveryLinkIsTagged()
    {
        var page = Text(Page);
        Assert.IsTrue(
            page.Contains("Find out more", StringComparison.Ordinal),
            $"{Page} should end with a Find out more section.");
        var links = AnyLink.Matches(page).Select(m => m.Value).ToList();
        Assert.AreNotEqual(0, links.Count,
            $"{Page} should link to 51degrees.com in its Find out more section.");
        var untagged = links.Where(l => TaggedLink.IsMatch(l) == false).ToList();
        Assert.AreEqual(0, untagged.Count,
            $"These links in {Page} are not tagged as example output:\n" +
            string.Join("\n", untagged));
    }

    [TestMethod]
    public void ThePageLinksToContactUsWhereTheKeyLacksTheProperty()
    {
        Assert.IsTrue(
            ContactUsLink.IsMatch(Text(Page)),
            $"{Page} should hold a tagged link to contact us, for a key " +
            "that does not carry HumanConfidence.");
        Assert.IsTrue(
            Text(Program).Contains("accessibleproperties", StringComparison.Ordinal),
            $"{Program} should ask accessibleproperties whether the key " +
            "carries HumanConfidence, so the page can show the link.");
    }

    /// <summary>
    /// Wording that says to add Human Confidence to the key or account in
    /// use. A Resource Key's properties are fixed when it's created, so
    /// the example must say to create one that includes it instead.
    /// </summary>
    private static readonly string[] SaysToAddIt =
    {
        "add it",
        "adding",
        "to your account",
    };

    /// <summary>
    /// The sentence the page and the console show for a key without Human
    /// Confidence, up to the configuration link, with the link itself.
    /// </summary>
    private const string CreateAKey =
        "It needs a Pro or Bespoke Resource Key: create one that includes it";

    /// <summary>
    /// The configuration page link, tagged with the file it's in and the
    /// term for creating a key.
    /// </summary>
    private static string ConfigureLink(string content, string amp) =>
        "https://51degrees.com/configure?utm_source=code" +
        $"{amp}utm_medium=example{amp}utm_campaign=51degrees-dotnet" +
        $"{amp}utm_content={content}{amp}utm_term=create-key";

    /// <summary>
    /// Only a Pro or Bespoke Resource Key has Human Confidence, and a key's
    /// properties can't be changed after it's created. So the page's
    /// paragraph for a key without it says which key it needs, links to the
    /// configuration page to create one, and to contact us, and never says
    /// to add it to the key or account in use.
    /// </summary>
    [TestMethod]
    public void ThePageSaysToCreateAKeyThatIncludesTheProperty()
    {
        var paragraph = Regex.Match(Text(Page),
            @"<p[^>]*id=""no-property""[^>]*>(?<text>.*?)</p>",
            RegexOptions.Singleline);
        Assert.IsTrue(paragraph.Success,
            $"{Page} should hold the no-property paragraph.");
        var text = Regex.Replace(
            paragraph.Groups["text"].Value, @"\s+", " ");
        StringAssert.Contains(text,
            CreateAKey + " on the <a href=\"" +
            ConfigureLink(
                "examples-humanconfidence-humanconfidenceweb-page.html",
                "&amp;") +
            "\">configuration page</a>, or <a href=\"https://51degrees.com/" +
            "contact-us?utm_source=code&amp;");
        AssertNoAddWording(text, Page);
    }

    /// <summary>
    /// The console line the server writes at start for a key without Human
    /// Confidence says the same as the page.
    /// </summary>
    [TestMethod]
    public void TheConsoleSaysToCreateAKeyThatIncludesTheProperty()
    {
        var program = Text(Program);
        var start = program.IndexOf("if (carries == \"no\")",
            StringComparison.Ordinal);
        Assert.IsTrue(start >= 0,
            $"{Program} should say what to do for a key without " +
            "HumanConfidence.");
        var end = program.IndexOf("}", start, StringComparison.Ordinal);
        // The message is joined from string literals, so join them back.
        var message = string.Concat(
            Regex.Matches(program.Substring(start, end - start),
                    @"""(?<part>[^""]*)""|(?<name>\bConfigure\b|\bContactUs\b)")
                .Skip(1)
                .Select(m => m.Groups["part"].Success ?
                    m.Groups["part"].Value :
                    "{" + m.Groups["name"].Value + "}"));
        StringAssert.Contains(message,
            CreateAKey + " at {Configure}, or contact us about which key " +
            "you need at {ContactUs}.");
        StringAssert.Contains(program,
            "const string Configure =\n    \"" +
            ConfigureLink(
                "examples-humanconfidence-humanconfidenceweb-program.cs",
                "&") + "\";");
        AssertNoAddWording(message, Program);
    }

    private static void AssertNoAddWording(string text, string file)
    {
        var found = SaysToAddIt.Where(w => text.Contains(
            w, StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.AreEqual(0, found.Count,
            $"{file} should say to create a Resource Key that includes " +
            "Human Confidence, not to add it. It says: " +
            string.Join(", ", found));
    }

    /// <summary>
    /// Text that would mean the example redeems a sealed value, or calls
    /// the cloud, itself. The Pipeline's Cloud Request Engine does both.
    /// </summary>
    private static readonly string[] RedeemsItself =
    {
        "hc/redeem",
        "id/redeem",
        "sealedResult",
        "HttpClient",
        "PostAsync",
        "GetStringAsync",
        "JsonResponse",
    };

    [TestMethod]
    public void TheExampleNeverRedeemsASealedValueItself()
    {
        var found = new List<string>();
        foreach (var file in SourceFiles())
        {
            var text = Text(file);
            foreach (var phrase in RedeemsItself)
            {
                if (text.Contains(phrase, StringComparison.OrdinalIgnoreCase))
                {
                    found.Add($"{file}: \"{phrase}\"");
                }
            }
        }
        Assert.AreEqual(0, found.Count,
            "Redemption belongs to the Cloud Request Engine, and an " +
            "example only reads HumanConfidence and HumanConfidenceSource, " +
            "so these should go:\n" + string.Join("\n", found));
        var code = string.Join("\n", SourceFiles()
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal))
            .Select(Text));
        StringAssert.Contains(code, "IDerivedCloudData",
            "The server reads the two Properties from the derived Element Data.");
    }

    /// <summary>
    /// The server issues a page for each page it serves, and the page loads
    /// the cloud's own client script from the address the page gives, which
    /// carries the page's transaction, so the page sends the transaction to
    /// the cloud itself. The page sends its page id back beside the sealed
    /// value, and never loads a client script from the server's Pipeline.
    /// </summary>
    [TestMethod]
    public void EachPageLoadsTheCloudsClientScriptWithItsOwnTransaction()
    {
        var program = Text(Program);
        var page = Text(Page);
        StringAssert.Contains(program, "IssueHumanConfidencePage()",
            $"{Program} should issue a page for each page it serves.");
        StringAssert.Contains(program, ".ScriptUrl(api, resource)",
            $"{Program} should give the page the client script's address.");
        StringAssert.Contains(page, "script.src = SCRIPT_URL;",
            $"{Page} should load the client script from that address.");
        StringAssert.Contains(page, "body.set(\"humanconfidencepage\", PAGE)",
            $"{Page} should send its page id back beside the sealed value.");
        Assert.DoesNotContain("51Degrees.core.js", page + program,
            "The page loads the cloud's client script, not the Pipeline's.");
    }

    /// <summary>
    /// Through the browser HumanConfidence is always sealed, so the page,
    /// and the page code the README gives, always send it back with the
    /// page id, and never read HumanConfidenceSource to decide.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#when-humanconfidence-arrives-sealed">Specification</see>
    /// </summary>
    [TestMethod]
    public void ThePageAlwaysSendsTheSealedValueBack_AndNeverReadsTheSource()
    {
        var page = Text(Page);
        var readMe = Text(ReadMe);
        var start = readMe.IndexOf("```javascript", StringComparison.Ordinal);
        Assert.IsTrue(start >= 0,
            $"{ReadMe} should give the page code a consumer writes.");
        var end = readMe.IndexOf("```", start + 3, StringComparison.Ordinal);
        var pageCode = readMe.Substring(start, end - start);
        foreach (var (name, code) in new[] { (Page, page), (ReadMe, pageCode) })
        {
            Assert.DoesNotContain(".humanconfidencesource",
                code.ToLowerInvariant(),
                $"{name} should not read HumanConfidenceSource.");
            StringAssert.Contains(code, "body.set(\"humanconfidence\", ",
                $"{name} should send the sealed value back.");
            StringAssert.Contains(code, "body.set(\"humanconfidencepage\", PAGE)",
                $"{name} should send the page id beside it.");
        }
    }

    [TestMethod]
    public void NothingSaysHowTheLevelIsWorkedOut()
    {
        var says = new List<string>();
        foreach (var file in SourceFiles())
        {
            var text = Text(file);
            foreach (var phrase in HowTheLevelIsWorkedOut)
            {
                if (text.Contains(phrase, StringComparison.OrdinalIgnoreCase))
                {
                    says.Add($"{file}: \"{phrase}\"");
                }
            }
        }
        Assert.AreEqual(0, says.Count,
            "The cloud works the level out, and an example only reads it, " +
            "so these should go:\n" + string.Join("\n", says));
    }
}
