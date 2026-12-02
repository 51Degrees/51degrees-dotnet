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

using FiftyOne.Pipeline.AgentSignature.Data;
using FiftyOne.Pipeline.AgentSignature.FlowElement;
using FiftyOne.Pipeline.AgentSignature.Keys;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests;

/// <summary>
/// The element checks its periods and its registry addresses however it is
/// built. A period given straight to the element's public constructor that
/// the builder's setters would refuse is replaced by its default with one
/// warning. A registry address the element does not fetch is ignored with
/// one warning, and is checked again before it is fetched.
/// </summary>
[TestClass]
public class ConfigurationCheckTests
{
    private const string GoodRegistry =
        "https://good.example.com/agents.txt";

    private static readonly string[] PeriodNames =
    {
        nameof(AgentSignatureConfiguration.CacheLifetime),
        nameof(AgentSignatureConfiguration.NegativeCacheLifetime),
        nameof(AgentSignatureConfiguration.WaitBudget),
        nameof(AgentSignatureConfiguration.FetchTimeout),
        nameof(AgentSignatureConfiguration.ClockSkew),
        nameof(AgentSignatureConfiguration.MaxLifetime),
    };

    /// <summary>
    /// Counts the requests sent, and answers each with a registry.
    /// </summary>
    private sealed class CountingHandler : HttpMessageHandler
    {
        private int _requests;

        public int Requests => _requests;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "https://card.example.com/card.json\n"),
            });
        }
    }

    /// <summary>
    /// Keeps the warnings written to the log so a test can read them.
    /// </summary>
    private sealed class WarningLogger : ILogger<AgentSignatureElement>
    {
        public List<string> Warnings { get; } = new List<string>();

        public IDisposable BeginScope<TState>(TState state) => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception exception,
            Func<TState, Exception, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                lock (Warnings)
                {
                    Warnings.Add(formatter(state, exception));
                }
            }
        }
    }

    public static IEnumerable<object[]> Periods() =>
        PeriodNames.Select(name => new object[] { name });

    /// <summary>
    /// The element is built from a configuration holding a negative
    /// period, and uses the default for it with one warning.
    /// </summary>
    [DataTestMethod]
    [DynamicData(nameof(Periods), DynamicDataSourceType.Method)]
    public void Element_NegativePeriod_DefaultUsedWithOneWarning(string name)
    {
        AssertPeriodUsed(
            name,
            TimeSpan.FromSeconds(-1),
            (TimeSpan)typeof(AgentSignatureConfiguration)
                .GetProperty(name)
                .GetValue(new AgentSignatureConfiguration()));
    }

    /// <summary>
    /// The element is built from a configuration holding a period longer
    /// than a year, and uses a year for it with one warning.
    /// </summary>
    [DataTestMethod]
    [DynamicData(nameof(Periods), DynamicDataSourceType.Method)]
    public void Element_PeriodBeyondTheMaximum_MaximumUsedWithOneWarning(
        string name)
    {
        AssertPeriodUsed(
            name,
            Constants.MAXIMUM_PERIOD + TimeSpan.FromSeconds(1),
            Constants.MAXIMUM_PERIOD);
    }

    /// <summary>
    /// The default configuration, and one holding the longest period
    /// allowed and an HTTPS registry, build an element.
    /// </summary>
    [TestMethod]
    public void Element_PeriodsAndRegistryAllowed_Built()
    {
        using (CreateElement(new AgentSignatureConfiguration()))
        {
        }
        var configuration = new AgentSignatureConfiguration();
        foreach (var name in PeriodNames)
        {
            SetPeriod(configuration, name, Constants.MAXIMUM_PERIOD);
        }
        configuration.Registries.Add(GoodRegistry);
        using (CreateElement(configuration))
        {
        }
    }

    /// <summary>
    /// The element is built with a configured registry address that is not
    /// HTTPS, carries user information or is a private address. It logs
    /// one warning naming the address without its user information or
    /// query, and none for an HTTPS registry given beside it.
    /// </summary>
    [DataTestMethod]
    [DataRow("http://registry.example.com/agents.txt",
        "http://registry.example.com/agents.txt")]
    [DataRow("http://registry.example.com/agents.txt?token=secret",
        "http://registry.example.com/agents.txt")]
    [DataRow("https://user@registry.example.com/agents.txt",
        "https://registry.example.com/agents.txt")]
    [DataRow("https://user:secret@registry.example.com/agents.txt",
        "https://registry.example.com/agents.txt")]
    [DataRow("https://10.0.0.1/agents.txt", "https://10.0.0.1/agents.txt")]
    [DataRow("not an address", "not an address")]
    [DataRow("https://user:se cret@registry/agents.txt?token=secret",
        "https://registry/agents.txt")]
    public void Element_UnsafeRegistry_IgnoredWithOneWarning(
        string url, string shown)
    {
        var configuration = new AgentSignatureConfiguration();
        configuration.Registries.Add(url);
        configuration.Registries.Add(GoodRegistry);
        var logger = new WarningLogger();

        using (CreateElement(configuration, logger))
        {
        }

        var warnings = logger.Warnings
            .Where(w => w.Contains("registry"))
            .ToList();
        Assert.AreEqual(1, warnings.Count,
            "One warning should name the registry that is ignored.");
        StringAssert.Contains(warnings[0], $"'{shown}'");
        Assert.IsFalse(warnings[0].Contains("secret"),
            "The warning should not hold the credentials.");
        Assert.IsFalse(
            warnings[0].Contains("user@") || warnings[0].Contains("user:"),
            "The warning should not hold the user information.");
        Assert.IsFalse(warnings[0].Contains(GoodRegistry),
            "The HTTPS registry should not be named.");
    }

    /// <summary>
    /// The builder takes the same registry addresses, and the element it
    /// builds ignores them with one warning each.
    /// </summary>
    [DataTestMethod]
    [DataRow("http://registry.example.com/agents.txt",
        "http://registry.example.com/agents.txt")]
    [DataRow("https://user:secret@registry.example.com/agents.txt",
        "https://registry.example.com/agents.txt")]
    [DataRow("https://10.0.0.1/agents.txt", "https://10.0.0.1/agents.txt")]
    public void Builder_UnsafeRegistry_BuiltWithOneWarning(
        string url, string shown)
    {
        var loggerFactory = new Mock<ILoggerFactory>();
        var logger = new WarningLogger();
        loggerFactory
            .Setup(f => f.CreateLogger(It.IsAny<string>()))
            .Returns(logger);

        using (new AgentSignatureElementBuilder(loggerFactory.Object)
            .SetRegistry(url)
            .Build())
        {
        }

        Assert.AreEqual(
            1, logger.Warnings.Count(w => w.Contains($"'{shown}'")),
            $"One warning should name the registry '{shown}'.");
        Assert.IsFalse(logger.Warnings.Any(w => w.Contains("secret")),
            "No warning should hold the credentials.");
    }

    /// <summary>
    /// A registry address is checked before a request is made, so an
    /// address that is not HTTPS, carries user information or is a
    /// private address is never asked for and gives no card addresses.
    /// </summary>
    [DataTestMethod]
    [DataRow("http://registry.example.com/agents.txt")]
    [DataRow("https://user@registry.example.com/agents.txt")]
    [DataRow("https://10.0.0.1/agents.txt")]
    public async Task Fetcher_UnsafeRegistry_NotRequested(string url)
    {
        var handler = new CountingHandler();
        using var client = new HttpClient(handler);
        var fetcher = new DirectoryFetcher(
            client,
            NullLogger.Instance,
            () => DateTimeOffset.UtcNow,
            Constants.DEFAULT_MAX_RESPONSE_BYTES);

        var cards = await fetcher.FetchRegistryAsync(
            url, CancellationToken.None);

        Assert.AreEqual(0, handler.Requests,
            $"The registry '{url}' was requested.");
        Assert.AreEqual(0, cards.Count);
    }

    private static void AssertPeriodUsed(
        string name, TimeSpan period, TimeSpan expected)
    {
        var configuration = new AgentSignatureConfiguration();
        SetPeriod(configuration, name, period);
        var logger = new WarningLogger();

        using (CreateElement(configuration, logger))
        {
        }

        Assert.AreEqual(
            expected,
            typeof(AgentSignatureConfiguration)
                .GetProperty(name)
                .GetValue(configuration),
            $"The element should use {expected} for {name}.");
        Assert.AreEqual(1, logger.Warnings.Count,
            "One warning should name the period ignored.");
        StringAssert.Contains(logger.Warnings[0], name);
    }

    private static void SetPeriod(
        AgentSignatureConfiguration configuration,
        string name,
        TimeSpan period)
    {
        typeof(AgentSignatureConfiguration)
            .GetProperty(name)
            .SetValue(configuration, period);
    }

    private static AgentSignatureElement CreateElement(
        AgentSignatureConfiguration configuration,
        ILogger<AgentSignatureElement> logger = null)
    {
        return new AgentSignatureElement(
            logger ?? NullLogger<AgentSignatureElement>.Instance,
            (pipeline, element) => new AgentSignatureData(
                NullLogger<AgentSignatureData>.Instance, pipeline),
            configuration);
    }
}
