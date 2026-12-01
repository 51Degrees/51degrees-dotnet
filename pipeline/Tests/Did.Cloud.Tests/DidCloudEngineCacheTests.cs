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

using FiftyOne.Did.Cloud.FlowElements;
using FiftyOne.Pipeline.Engines.Caching;
using FiftyOne.Pipeline.Engines.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;

namespace FiftyOne.Did.Cloud.Tests;

/// <summary>
/// The 51Did cloud engine takes its results from the Cloud Request
/// Engine, so it refuses a cache of its own.
/// </summary>
[TestClass]
public class DidCloudEngineCacheTests
{
    private const string CacheGoesOn = "CloudRequestEngineBuilder";

    [TestMethod]
    public void SetCache_DidCloudEngineBuilder_IsRefused()
    {
        var builder = new DidCloudEngineBuilder(NullLoggerFactory.Instance);

        var exception = Assert.ThrowsExactly<NotSupportedException>(
            () => builder.SetCache(new CacheConfiguration()));

        Assert.Contains(CacheGoesOn, exception.Message);
    }

    [TestMethod]
    public void SetCache_DidCloudEngine_IsRefused()
    {
        var engine = new DidCloudEngineBuilder(NullLoggerFactory.Instance)
            .Build();
        using var cache = new DefaultFlowCache(new CacheConfiguration());

        var exception = Assert.ThrowsExactly<NotSupportedException>(
            () => engine.SetCache(cache));

        Assert.Contains(CacheGoesOn, exception.Message);
    }
}
