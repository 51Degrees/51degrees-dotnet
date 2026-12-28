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

using FiftyOne.Pipeline.CloudRequestEngine.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;

namespace FiftyOne.Pipeline.CloudRequestEngine.Tests;

/// <summary>
/// The Cloud Request Engine accepts the keys the cloud service lists and
/// every 51D_ value the page script stores. A web integration asks about the
/// parts of a key before it builds the key, so the filter has to say yes for
/// both kinds.
/// </summary>
[TestClass]
public class CloudEvidenceKeyFilterTests
{
    private static readonly string[] Prefixes =
    {
        "header.", "query.", "QUERY.", "cookie.", "session.", "server.",
    };

    private static readonly string[] Names =
    {
        "user-agent", "User-Agent", "51D_new", "51d_new", "51D", "other", "",
    };

    [TestMethod]
    public void NoAcceptedKeyIsRefusedByItsParts()
    {
        var filter = new CloudEvidenceKeyFilter(
            new List<string> { "header.user-agent" });

        foreach (var prefix in Prefixes)
        {
            foreach (var name in Names)
            {
                var included = filter.Include(prefix + name);
                Assert.AreEqual(
                    included,
                    filter.MightInclude(prefix, name),
                    $"'{prefix}' and '{name}'");
                Assert.IsTrue(
                    included == false || filter.MightIncludeAny(prefix),
                    $"'{prefix}' has '{name}'");
            }
        }
        Assert.IsFalse(filter.MightIncludeAny("session."));
        Assert.IsFalse(filter.MightIncludeAny("server."));
    }

    [TestMethod]
    public void NullName_Throws()
    {
        var filter = new CloudEvidenceKeyFilter(
            new List<string> { "header.user-agent" });

        Assert.ThrowsExactly<ArgumentNullException>(
            () => filter.MightInclude("query.", null));
    }
}
