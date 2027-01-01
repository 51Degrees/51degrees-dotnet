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

using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Client = SimpleClientSideElement;
using Ex = Examples;

namespace FiftyOne.Pipeline.Examples.Tests;

/// <summary>
/// Every example that works out a star sign has one for each day of the
/// year.
/// </summary>
[TestClass]
public class StarSignTests
{
    // A leap year, so that 29 February is one of the days.
    private static readonly IReadOnlyList<DateTime> _days = Enumerable
        .Range(0, 366)
        .Select(i => new DateTime(2024, 1, 1).AddDays(i))
        .ToList();

    [TestMethod]
    public void SimpleFlowElement_EveryDay_HasAStarSign() => CheckEveryDay(
        new Ex.CustomFlowElement.FlowElements.SimpleFlowElementBuilder(
            NullLoggerFactory.Instance).Build(),
        "date-of-birth",
        day => day,
        data => data.Get<Ex.CustomFlowElement.Data.IStarSignData>().StarSign);

    [TestMethod]
    public void OnPremiseEngine_EveryDay_HasAStarSign() => CheckEveryDay(
        new Ex.OnPremiseEngine.FlowElements.SimpleOnPremiseEngineBuilder(
                NullLoggerFactory.Instance, null)
            .SetAutoUpdate(false)
            .SetDataFileSystemWatcher(false)
            .Build(Path.Combine(AppContext.BaseDirectory, "starsigns.csv"), false),
        "date-of-birth",
        day => day,
        data => data.Get<Ex.OnPremiseEngine.Data.IStarSignData>().StarSign);

    [TestMethod]
    public void ClientSideElement_EveryDay_HasAStarSign() => CheckEveryDay(
        new Ex.ClientSideEvidence.Shared.SimpleClientSideElementBuilder(
            NullLoggerFactory.Instance).Build(),
        "cookie.date-of-birth",
        day => $"{day.Day}/{day.Month}/{day.Year}",
        data => data.Get<Client.Data.IStarSignData>().StarSign);

    private static void CheckEveryDay(
        IFlowElement element,
        string evidence,
        Func<DateTime, object> value,
        Func<IFlowData, string> starSign)
    {
        using var pipeline = new PipelineBuilder(NullLoggerFactory.Instance)
            .AddFlowElement(element)
            .SetSuppressProcessExceptions(true)
            .Build();
        var signs = new Dictionary<DateTime, string>();
        foreach (var day in _days)
        {
            using var data = pipeline.CreateFlowData();
            data.AddEvidence(evidence, value(day)).Process();
            signs[day] = data.Errors?.Count > 0 ? null : starSign(data);
        }

        var without = signs
            .Where(sign => string.IsNullOrEmpty(sign.Value) || sign.Value == "Unknown")
            .Select(sign => sign.Key.ToString("d MMMM"));
        Assert.AreEqual("", string.Join(", ", without));
        Assert.AreEqual(12, signs.Values.Distinct().Count());
        Assert.AreEqual("Capricorn", signs[new DateTime(2024, 1, 1)]);
        Assert.AreEqual("Pisces", signs[new DateTime(2024, 2, 29)]);
        Assert.AreEqual("Aries", signs[new DateTime(2024, 3, 21)]);
        Assert.AreEqual("Aries", signs[new DateTime(2024, 4, 19)]);
    }
}
