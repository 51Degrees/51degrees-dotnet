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

using FiftyOne.Common.TestHelpers;
using FiftyOne.IpIntelligence.Cloud.FlowElements;
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Engines.Configuration;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace FiftyOne.IpIntelligence.CloudTests;

/// <summary>
/// The IP Intelligence cloud engines take their results from the Cloud
/// Request Engine, so their builders ignore a cache and a cache size with
/// a warning that says to put it on the Cloud Request Engine.
/// </summary>
[TestClass]
public class CloudEngineCacheTests
{
    private const int CacheSize = 1000;

    [TestMethod]
    public void SetCache_IpiCloudEngineBuilder_IsIgnoredWithAWarning()
    {
        var loggerFactory = new TestLoggerFactory();
        var builder = new IpiCloudEngineBuilder(loggerFactory);

        Assert.AreSame(builder, builder.SetCache(new CacheConfiguration()));

        var warnings = loggerFactory.Loggers
            .SelectMany(l => l.WarningEntries)
            .ToList();
        Assert.HasCount(1, warnings);
        Assert.Contains(nameof(IpiCloudEngineBuilder), warnings[0]);
        Assert.Contains(nameof(CloudRequestEngineBuilder), warnings[0]);
    }

    [TestMethod]
    public void SetCacheSize_IpiCloudEngineBuilder_IsIgnoredWithAWarning()
    {
        var loggerFactory = new TestLoggerFactory();

        _ = new IpiCloudEngineBuilder(loggerFactory)
            .SetCacheSize(CacheSize);

        var warnings = loggerFactory.Loggers
            .SelectMany(l => l.WarningEntries)
            .ToList();
        Assert.HasCount(1, warnings);
        Assert.Contains(nameof(IpiCloudEngineBuilder), warnings[0]);
        Assert.Contains(nameof(CloudRequestEngineBuilder), warnings[0]);
    }

    [TestMethod]
    public void SetCache_CloudCountriesTranslationEngineBuilder_IsIgnoredWithAWarning()
    {
        var loggerFactory = new TestLoggerFactory();
        var builder = new CloudCountriesTranslationEngineBuilder(loggerFactory);

        Assert.AreSame(builder, builder.SetCache(new CacheConfiguration()));

        var warnings = loggerFactory.Loggers
            .SelectMany(l => l.WarningEntries)
            .ToList();
        Assert.HasCount(1, warnings);
        Assert.Contains(nameof(CloudCountriesTranslationEngineBuilder), warnings[0]);
        Assert.Contains(nameof(CloudRequestEngineBuilder), warnings[0]);
    }

    [TestMethod]
    public void SetCacheSize_CloudCountriesTranslationEngineBuilder_IsIgnoredWithAWarning()
    {
        var loggerFactory = new TestLoggerFactory();

        _ = new CloudCountriesTranslationEngineBuilder(loggerFactory)
            .SetCacheSize(CacheSize);

        var warnings = loggerFactory.Loggers
            .SelectMany(l => l.WarningEntries)
            .ToList();
        Assert.HasCount(1, warnings);
        Assert.Contains(
            nameof(CloudCountriesTranslationEngineBuilder), warnings[0]);
        Assert.Contains(nameof(CloudRequestEngineBuilder), warnings[0]);
    }
}
