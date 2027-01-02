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

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace FiftyOne.Common.Tests;

/// <summary>
/// A page of a .NET Framework example writes a value with &lt;%: so that it
/// is shown as it is, also where it holds a character HTML gives a meaning.
/// Only markup is written with &lt;%=, and it comes from a method whose name
/// ends in Html. The test reads every page git tracks.
/// </summary>
[TestClass]
public class FrameworkPageValuesTests
{
    /// <summary>
    /// What a page writes with &lt;%=.
    /// </summary>
    private static readonly Regex Written = new Regex(
        @"<%=\s*(?<value>.*?)\s*%>",
        RegexOptions.CultureInvariant | RegexOptions.Singleline);

    /// <summary>
    /// A call of a method that gives markup.
    /// </summary>
    private static readonly Regex Markup = new Regex(
        @"^[\w.]+Html\([^()]*\)$",
        RegexOptions.CultureInvariant);

    [TestMethod]
    public void Pages_WriteEachValueAsText()
    {
        var root = Repository.Root();
        var pages = Repository.TrackedFiles(root).Where(p =>
            p.EndsWith(".aspx", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.AreNotEqual(0, pages.Count, "No .aspx page was found.");
        var problems = new List<string>();
        foreach (var path in pages)
        {
            var page = File.ReadAllText(Path.Combine(
                root, path.Replace('/', Path.DirectorySeparatorChar)));
            foreach (Match match in Written.Matches(page))
            {
                var value = match.Groups["value"].Value;
                if (Markup.IsMatch(value) == false)
                {
                    problems.Add($"{path}: {value}");
                }
            }
        }
        Assert.AreEqual(
            0,
            problems.Count,
            "These values are written with <%= where <%: shows them as " +
            "they are." + Environment.NewLine +
            string.Join(Environment.NewLine, problems));
    }
}
