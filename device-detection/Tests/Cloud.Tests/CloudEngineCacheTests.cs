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
using FiftyOne.DeviceDetection.Cloud.FlowElements;
using FiftyOne.Pipeline.CloudRequestEngine.FlowElements;
using FiftyOne.Pipeline.Core.Configuration;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Core.Services;
using FiftyOne.Pipeline.Engines.Configuration;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.DeviceDetection.Cloud.Tests;

/// <summary>
/// The device detection cloud engines take their results from the Cloud
/// Request Engine, so the cache goes on the Cloud Request Engine. Their
/// builders ignore a cache and a cache size with a warning, and the
/// sample configuration gives the cache size to the Cloud Request Engine.
/// </summary>
[TestClass]
public class CloudEngineCacheTests
{
    private const string SampleConfiguration =
        "examples/device-detection/sample-configuration.json";

    private const string CacheSizeSetting = "SetCacheSize";

    private const int CacheSize = 1000;

    private const string MobileUserAgent = "mobile";

    private const string DesktopUserAgent = "desktop";

    private const string AccessibleProperties =
        "{ \"Products\": { \"device\": { \"DataTier\": \"tier\", " +
        "\"Properties\": [ { \"Name\": \"IsMobile\", \"Type\": \"Boolean\", " +
        "\"Category\": \"Device\" } ] } } }";

    private const string EvidenceKeys = "[ \"header.User-Agent\" ]";

    /// <summary>
    /// The builders of the cloud engines in the sample configuration.
    /// </summary>
    private static readonly string[] CloudEngineBuilders =
    {
        nameof(DeviceDetectionCloudEngineBuilder),
        nameof(HardwareProfileCloudEngineBuilder),
    };

    /// <summary>
    /// Stands in for the cloud service. A request whose User-Agent is
    /// <see cref="MobileUserAgent"/> is a mobile device, and any other is
    /// not.
    /// </summary>
    private sealed class DeviceCloud : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri.AbsolutePath.ToLowerInvariant();
            string body;
            if (path.EndsWith("accessibleproperties",
                StringComparison.Ordinal))
            {
                body = AccessibleProperties;
            }
            else if (path.EndsWith("evidencekeys", StringComparison.Ordinal))
            {
                body = EvidenceKeys;
            }
            else
            {
                var form = await request.Content
                    .ReadAsStringAsync(cancellationToken)
                    .ConfigureAwait(false);
                var mobile = form.Contains(
                    "User-Agent=" + MobileUserAgent,
                    StringComparison.Ordinal);
                body = "{ \"device\": { \"ismobile\": " +
                    (mobile ? "true" : "false") + " } }";
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body),
            };
        }
    }

    [TestMethod]
    public void SetCache_DeviceDetectionCloudEngineBuilder_IsIgnoredWithAWarning()
    {
        var loggerFactory = new TestLoggerFactory();
        var builder = new DeviceDetectionCloudEngineBuilder(loggerFactory);

        Assert.AreSame(builder, builder.SetCache(new CacheConfiguration()));

        var warnings = loggerFactory.Loggers
            .SelectMany(l => l.WarningEntries)
            .ToList();
        Assert.HasCount(1, warnings);
        Assert.Contains(nameof(DeviceDetectionCloudEngineBuilder), warnings[0]);
        Assert.Contains(nameof(CloudRequestEngineBuilder), warnings[0]);
    }

    [TestMethod]
    public void SetCache_HardwareProfileCloudEngineBuilder_IsIgnoredWithAWarning()
    {
        var loggerFactory = new TestLoggerFactory();
        var builder = new HardwareProfileCloudEngineBuilder(loggerFactory);

        Assert.AreSame(builder, builder.SetCache(new CacheConfiguration()));

        var warnings = loggerFactory.Loggers
            .SelectMany(l => l.WarningEntries)
            .ToList();
        Assert.HasCount(1, warnings);
        Assert.Contains(nameof(HardwareProfileCloudEngineBuilder), warnings[0]);
        Assert.Contains(nameof(CloudRequestEngineBuilder), warnings[0]);
    }

    [TestMethod]
    public void SetCacheSize_DeviceDetectionCloudEngineBuilder_IsIgnoredWithAWarning()
    {
        var loggerFactory = new TestLoggerFactory();

        _ = new DeviceDetectionCloudEngineBuilder(loggerFactory)
            .SetCacheSize(CacheSize);

        AssertOneCacheWarning(
            loggerFactory, nameof(DeviceDetectionCloudEngineBuilder));
    }

    [TestMethod]
    public void SetCacheSize_HardwareProfileCloudEngineBuilder_IsIgnoredWithAWarning()
    {
        var loggerFactory = new TestLoggerFactory();

        _ = new HardwareProfileCloudEngineBuilder(loggerFactory)
            .SetCacheSize(CacheSize);

        AssertOneCacheWarning(
            loggerFactory, nameof(HardwareProfileCloudEngineBuilder));
    }

    /// <summary>
    /// A Pipeline built from a configuration that gives a cache size to
    /// the Cloud Request Engine and to the device detection cloud engine,
    /// as the sample configuration once did, gives two requests with
    /// different User-Agents each their own result.
    /// </summary>
    [TestMethod]
    public void DifferentUserAgents_CacheSizeOnEveryBuilder_EachGetTheirOwnResult()
    {
        var loggerFactory = new TestLoggerFactory();
        using var httpClient = new HttpClient(new DeviceCloud());
        var services = new FiftyOneServiceProvider();
        services.AddService(loggerFactory);
        services.AddService(httpClient);
        var options = new PipelineOptions();
        options.Elements.Add(new ElementOptions
        {
            BuilderName = nameof(CloudRequestEngineBuilder),
            BuildParameters = new Dictionary<string, object>
            {
                { "SetResourceKey", "key" },
                { CacheSizeSetting, CacheSize },
            },
        });
        options.Elements.Add(new ElementOptions
        {
            BuilderName = nameof(DeviceDetectionCloudEngineBuilder),
            BuildParameters = new Dictionary<string, object>
            {
                { CacheSizeSetting, CacheSize },
            },
        });

        using var pipeline = new PipelineBuilder(loggerFactory, services)
            .BuildFromConfiguration(options);

        Assert.IsTrue(IsMobile(pipeline, MobileUserAgent));
        Assert.IsFalse(IsMobile(pipeline, DesktopUserAgent),
            "The second request gets the result for its own User-Agent.");
    }

    /// <summary>
    /// The sample configuration gives the cache size to the Cloud Request
    /// Engine and to no cloud engine, so a configuration copied from it
    /// caches the cloud service's responses.
    /// </summary>
    [TestMethod]
    public void SampleConfiguration_CacheSizeOnCloudRequestEngineOnly()
    {
        var path = Path.Combine(FindRoot(), SampleConfiguration);
        using var document = JsonDocument.Parse(
            File.ReadAllText(path),
            new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
            });
        var elements = document.RootElement
            .GetProperty("PipelineOptions")
            .GetProperty("Elements")
            .EnumerateArray()
            .ToDictionary(
                e => e.GetProperty("BuilderName").GetString(),
                e => e.GetProperty("BuildParameters"));

        Assert.IsTrue(
            elements[nameof(CloudRequestEngineBuilder)]
                .TryGetProperty(CacheSizeSetting, out _),
            "The Cloud Request Engine has the cache size.");
        foreach (var builder in CloudEngineBuilders)
        {
            Assert.IsFalse(
                elements[builder].TryGetProperty(CacheSizeSetting, out _),
                $"'{builder}' has no cache size.");
        }
    }

    private static bool IsMobile(IPipeline pipeline, string userAgent)
    {
        using var data = pipeline.CreateFlowData();
        data.AddEvidence("header.User-Agent", userAgent);
        data.Process();
        return data.Get<IDeviceData>().IsMobile.Value;
    }

    private static void AssertOneCacheWarning(
        TestLoggerFactory loggerFactory,
        string builder)
    {
        var warnings = loggerFactory.Loggers
            .SelectMany(l => l.WarningEntries)
            .ToList();
        Assert.HasCount(1, warnings);
        Assert.Contains(builder, warnings[0]);
        Assert.Contains(nameof(CloudRequestEngineBuilder), warnings[0]);
    }

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(
                directory.FullName,
                SampleConfiguration)))
            {
                return directory.FullName;
            }
            directory = directory.Parent;
        }
        Assert.Fail("The repository root was not found above " +
            AppContext.BaseDirectory + ".");
        return null;
    }
}
