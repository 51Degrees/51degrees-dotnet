/* *********************************************************************
 * This Original Work is copyright of 51 Degrees Mobile Experts Limited.
 * Copyright 2027 51 Degrees Mobile Experts Limited, Davidson House,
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
using FiftyOne.Pipeline.AgentSignature.Tests.Helpers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests;

/// <summary>
/// The element checks its periods and its registry addresses however it is
/// built. A period given straight to the element's public constructor is used
/// as given, except a wait or time limit below -1 ms, counted in whole
/// milliseconds as .NET counts it, which becomes its default, and a period
/// beyond what .NET can work with, which becomes the furthest it can. Each of
/// those logs one warning and leaves the configuration unchanged. A registry
/// address the element does not fetch is ignored with one warning, and is
/// checked again before it is fetched.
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

    private static readonly string[] WaitNames =
    {
        nameof(AgentSignatureConfiguration.WaitBudget),
        nameof(AgentSignatureConfiguration.FetchTimeout),
    };

    /// <summary>
    /// How long a test that expects a request to be still waiting gives
    /// it. This is longer than the default fetch time limit of five
    /// seconds, so a request held to that limit or to the default wait
    /// budget has finished by then.
    /// </summary>
    private const int StillWaitingSeconds = 6;

    /// <summary>
    /// How long a request is given to finish once its fetch is let go.
    /// </summary>
    private const int FinishSeconds = 30;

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

    public static IEnumerable<object[]> Waits() =>
        WaitNames.Select(name => new object[] { name });

    /// <summary>
    /// A wait budget or fetch time limit below -1 ms, counted in whole
    /// milliseconds as .NET counts it, is replaced by its default for the
    /// element, with one warning, and the configuration keeps the value
    /// given. -2 ms is the first period .NET refuses.
    /// </summary>
    [DataTestMethod]
    [DynamicData(nameof(Waits), DynamicDataSourceType.Method)]
    public void Element_NegativeWait_DefaultUsedWithOneWarning(string name)
    {
        var defaultValue = GetPeriod(new AgentSignatureConfiguration(), name);
        AssertReplaced(name, TimeSpan.FromSeconds(-1), defaultValue);
        AssertReplaced(name, TimeSpan.FromTicks(-20000), defaultValue);
    }

    /// <summary>
    /// Timeout.InfiniteTimeSpan as the wait budget or the fetch time limit
    /// means no limit, and is used as given with no warning.
    /// </summary>
    [DataTestMethod]
    [DynamicData(nameof(Waits), DynamicDataSourceType.Method)]
    public void Element_InfiniteWait_UsedAsGiven(string name)
    {
        AssertUsedAsGiven(name, Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// A period beyond what .NET can work with is replaced by the furthest
    /// it can for the element, with one warning, and the configuration
    /// keeps the value given. The fetch time limit is checked at 60 days,
    /// beyond the 49.7 days .NET 8 and later accept.
    /// </summary>
    [DataTestMethod]
    [DataRow(nameof(AgentSignatureConfiguration.WaitBudget), 25.0)]
    [DataRow(nameof(AgentSignatureConfiguration.FetchTimeout), 60.0)]
    [DataRow(nameof(AgentSignatureConfiguration.FetchTimeout), 365.0)]
    [DataRow(nameof(AgentSignatureConfiguration.CacheLifetime),
        double.MaxValue)]
    [DataRow(nameof(AgentSignatureConfiguration.ClockSkew), double.MaxValue)]
    [DataRow(nameof(AgentSignatureConfiguration.ClockSkew), double.MinValue)]
    public void Element_PeriodBeyondLimit_LongestUsedWithOneWarning(
        string name, double days)
    {
        var period =
            days == double.MaxValue ? TimeSpan.MaxValue :
            days == double.MinValue ? TimeSpan.MinValue :
            TimeSpan.FromDays(days);
        var longest = Longest(name);
        AssertReplaced(
            name, period, period < TimeSpan.Zero ? -longest : longest);
    }

    /// <summary>
    /// Every other period is used as given with no warning. That includes
    /// the longest wait .NET accepts and, for a setting other than a wait, a
    /// negative period and one longer than a year.
    /// </summary>
    [DataTestMethod]
    [DynamicData(nameof(Periods), DynamicDataSourceType.Method)]
    public void Element_PeriodWithinLimit_UsedAsGiven(string name)
    {
        var periods = new List<TimeSpan> { TimeSpan.Zero };
        if (WaitNames.Contains(name))
        {
            // .NET cuts a wait to whole milliseconds, so these are no wait
            // and no limit, as it reads them. -19999 ticks is the last
            // period before -2 ms, which .NET refuses.
            periods.Add(TimeSpan.FromTicks(-5000));
            periods.Add(TimeSpan.FromTicks(-15000));
            periods.Add(TimeSpan.FromTicks(-19999));
            periods.Add(TimeSpan.FromDays(20));
            periods.Add(Longest(name));
        }
        else
        {
            periods.Add(TimeSpan.FromSeconds(-1));
            periods.Add(Constants.MAXIMUM_PERIOD + TimeSpan.FromDays(1));
            periods.Add(TimeSpan.FromDays(3650));
        }
        foreach (var period in periods)
        {
            AssertUsedAsGiven(name, period);
        }
    }

    /// <summary>
    /// With Timeout.InfiniteTimeSpan (-10000 ticks), or -1.5 ms which .NET
    /// reads as the same, as both the wait budget and the fetch time limit,
    /// a request waits for a slow key directory fetch for as long as it
    /// takes, beyond the default budget and the default limit, and is
    /// Verified once the fetch completes.
    /// </summary>
    [DataTestMethod]
    [DataRow(-10000L)]
    [DataRow(-15000L)]
    public void InfiniteWaits_RequestWaitsForTheFetch(long ticks)
    {
        var configuration = new AgentSignatureConfiguration
        {
            WaitBudget = TimeSpan.FromTicks(ticks),
            FetchTimeout = TimeSpan.FromTicks(ticks),
        };
        using (var harness = ElementHarness.CreateFromConfiguration(
            configuration))
        {
            var signed = RequestSigner.Sign(new SigningOptions());
            harness.Handler.Hold();
            Task<IAgentSignatureData> request;
            try
            {
                request = Task.Run(() => harness.ProcessSigned(signed));
                var held = Stopwatch.StartNew();
                Assert.IsFalse(
                    request.Wait(TimeSpan.FromSeconds(StillWaitingSeconds)),
                    $"The request finished after {held.ElapsedMilliseconds}" +
                    "ms while the fetch was held, so the infinite wait " +
                    "budget or fetch time limit was replaced.");
            }
            finally
            {
                harness.Handler.Release();
            }
            Assert.IsTrue(
                request.Wait(TimeSpan.FromSeconds(FinishSeconds)),
                "The request did not finish once the fetch was let go.");
            AssertStatus(Constants.STATUS_VERIFIED, request.Result);
        }
    }

    /// <summary>
    /// A maximum lifetime longer than a year is honoured as given. A
    /// signature valid for less than it is Verified, and one valid for
    /// longer reads Expired.
    /// </summary>
    [TestMethod]
    public void MaxLifetimeLongerThanAYear_Honoured()
    {
        var configuration = new AgentSignatureConfiguration
        {
            MaxLifetime = TimeSpan.FromDays(400),
        };
        using (var harness = ElementHarness.CreateFromConfiguration(
            configuration))
        {
            var created = harness.Now - TimeSpan.FromHours(1);
            var within = harness.ProcessSigned(RequestSigner.Sign(
                new SigningOptions
                {
                    Created = created,
                    Expires = created + TimeSpan.FromDays(380),
                }));
            AssertStatus(Constants.STATUS_VERIFIED, within);

            var beyond = harness.ProcessSigned(RequestSigner.Sign(
                new SigningOptions
                {
                    Created = created,
                    Expires = created + TimeSpan.FromDays(410),
                }));
            AssertStatus(Constants.STATUS_INVALID, beyond);
            Assert.AreEqual(
                Constants.REASON_EXPIRED,
                beyond.AgentSignatureReason.Value,
                "Expected the Expired reason for a signature valid for " +
                "longer than the maximum lifetime.");
        }
    }

    /// <summary>
    /// A fetch time limit beyond what .NET accepts is held to the longest it
    /// accepts with one warning, so key directory fetches still work and a
    /// signed request is Verified.
    /// </summary>
    [TestMethod]
    public void FetchTimeoutBeyondLimit_FetchStillWorks()
    {
        var configuration = new AgentSignatureConfiguration
        {
            FetchTimeout = TimeSpan.FromDays(365),
            WaitBudget = TimeSpan.FromSeconds(FinishSeconds),
        };
        var logger = new WarningLogger();
        using (var harness = ElementHarness.CreateFromConfiguration(
            configuration, logger))
        {
            var result = harness.ProcessSigned(
                RequestSigner.Sign(new SigningOptions()));

            AssertStatus(Constants.STATUS_VERIFIED, result);
            Assert.AreEqual(
                1,
                logger.Warnings.Count(w => w.Contains(
                    nameof(AgentSignatureConfiguration.FetchTimeout))),
                "One warning should name the fetch time limit replaced. " +
                string.Join(" ", logger.Warnings));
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
    [DataRow("https://user@corp.example:a?b@registry.example/agents.txt",
        "https://...")]
    [DataRow("https://user@corp.example:a#b@registry.example/agents.txt",
        "https://...")]
    [DataRow("http://registry.example/@agents.txt?token=secret",
        "http://registry.example/@agents.txt")]
    [DataRow("user:a@registry.example/agents.txt", "...")]
    [DataRow("a_b:c://d@registry.example/agents.txt", "...")]
    [DataRow("ftp://registry.example/agents.txt?token=secret",
        "ftp://registry.example/agents.txt")]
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
            Constants.DEFAULT_MAX_RESPONSE_BYTES);

        var cards = await fetcher.FetchRegistryAsync(
            url, CancellationToken.None);

        Assert.AreEqual(0, handler.Requests,
            $"The registry '{url}' was requested.");
        Assert.AreEqual(0, cards.Count);
    }

    private static void AssertReplaced(
        string name, TimeSpan period, TimeSpan expected)
    {
        var configuration = new AgentSignatureConfiguration();
        SetPeriod(configuration, name, period);
        var logger = new WarningLogger();

        using (CreateElement(configuration, logger))
        {
        }

        Assert.AreEqual(expected, Used(configuration, name),
            $"The element should use {expected} for {name} of {period}.");
        Assert.AreEqual(period, GetPeriod(configuration, name),
            $"The configuration should keep the {name} given.");
        Assert.AreEqual(1, logger.Warnings.Count,
            "One warning should name the period replaced. " +
            string.Join(" ", logger.Warnings));
        StringAssert.Contains(logger.Warnings[0], name);
    }

    private static void AssertUsedAsGiven(string name, TimeSpan period)
    {
        var configuration = new AgentSignatureConfiguration();
        SetPeriod(configuration, name, period);
        var logger = new WarningLogger();

        using (CreateElement(configuration, logger))
        {
        }

        Assert.AreEqual(0, logger.Warnings.Count,
            $"{name} of {period} should be used with no warning. " +
            string.Join(" ", logger.Warnings));
        Assert.AreEqual(period, Used(configuration, name),
            $"{name} of {period} should be used as given.");
        Assert.AreEqual(period, GetPeriod(configuration, name),
            $"The configuration should keep the {name} given.");
    }

    private static void AssertStatus(
        string expected, IAgentSignatureData result)
    {
        Assert.AreEqual(
            expected,
            result.AgentSignature.Value,
            $"Expected {expected}. The status was " +
            $"'{result.AgentSignature.Value}' with the reason " +
            $"'{result.AgentSignatureReason.Value}'.");
    }

    /// <summary>
    /// The furthest from zero the element uses for the setting named.
    /// </summary>
    private static TimeSpan Longest(string name)
    {
        switch (name)
        {
            case nameof(AgentSignatureConfiguration.WaitBudget):
                return AgentSignatureConfiguration.LongestWait;
            case nameof(AgentSignatureConfiguration.FetchTimeout):
                return AgentSignatureConfiguration.LongestFetchTimeout;
            case nameof(AgentSignatureConfiguration.CacheLifetime):
                return AgentSignatureConfiguration.LongestCacheLifetime;
            default:
                return AgentSignatureConfiguration.LongestClockSkew;
        }
    }

    /// <summary>
    /// The period the element uses for the setting named. A setting the
    /// element always uses as given is read from the configuration.
    /// </summary>
    private static TimeSpan Used(
        AgentSignatureConfiguration configuration, string name)
    {
        switch (name)
        {
            case nameof(AgentSignatureConfiguration.CacheLifetime):
                return configuration.CacheLifetimeUsed;
            case nameof(AgentSignatureConfiguration.WaitBudget):
                return configuration.WaitBudgetUsed;
            case nameof(AgentSignatureConfiguration.FetchTimeout):
                return configuration.FetchTimeoutUsed;
            case nameof(AgentSignatureConfiguration.ClockSkew):
                return configuration.ClockSkewUsed;
            default:
                return GetPeriod(configuration, name);
        }
    }

    private static TimeSpan GetPeriod(
        AgentSignatureConfiguration configuration, string name)
    {
        return (TimeSpan)typeof(AgentSignatureConfiguration)
            .GetProperty(name)
            .GetValue(configuration);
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
