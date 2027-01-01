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
using FiftyOne.Pipeline.DerivedProperty.FlowElements;
using FiftyOne.Pipeline.Engines.Caching;
using FiftyOne.Pipeline.Engines.Configuration;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Threading;

namespace FiftyOne.Pipeline.DerivedProperty.Tests;

/// <summary>
/// A script that replaces a property of an engine with a results cache
/// changes it only for requests with the same evidence for the script.
/// </summary>
[TestClass]
public class ReplacedPropertyCacheTests
{
    /// <summary>
    /// Replaces device.IsCrawler with what the sign element says.
    /// </summary>
    private const string Replacing =
        "Format: 1\n" +
        "Name: CrawlerProof\n" +
        "Version: 1.0.0\n" +
        "Output:\n" +
        "  Name: device.IsCrawler\n" +
        "  Description: What the sign says.\n" +
        "  ValueType: bool\n" +
        "  IsList: false\n" +
        "Rules:\n" +
        "  - When: { Property: sign.Person, Eq: true }\n" +
        "    Then: false\n" +
        "  - Else: true\n";

    /// <summary>
    /// The same choice, written to a property of its own.
    /// </summary>
    private const string Creating =
        "Format: 1\n" +
        "Name: CrawlerGuess\n" +
        "Version: 1.0.0\n" +
        "Output:\n" +
        "  Name: IsCrawler\n" +
        "  Description: What the sign says.\n" +
        "  ValueType: bool\n" +
        "  IsList: false\n" +
        "Rules:\n" +
        "  - When: { Property: sign.Person, Eq: true }\n" +
        "    Then: false\n" +
        "  - Else: true\n";

    /// <summary>
    /// Makes derived.Person from what the sign element says.
    /// </summary>
    private const string Person =
        "Format: 1\n" +
        "Name: Person\n" +
        "Version: 1.0.0\n" +
        "Output:\n" +
        "  Name: Person\n" +
        "  Description: What the sign says.\n" +
        "  ValueType: bool\n" +
        "  IsList: false\n" +
        "Rules:\n" +
        "  - When: { Property: sign.Person, Eq: true }\n" +
        "    Then: true\n" +
        "  - Else: false\n";

    /// <summary>
    /// Makes derived.HumanConfidence, which is Medium whatever the script
    /// says where the request has query.humanconfidence.
    /// </summary>
    private const string Confidence =
        "Format: 1\n" +
        "Name: HumanConfidence\n" +
        "Version: 1.0.0\n" +
        "Output:\n" +
        "  Name: HumanConfidence\n" +
        "  Description: What the sign says.\n" +
        "  ValueType: string\n" +
        "  IsList: false\n" +
        "Rules:\n" +
        "  - When: { Property: sign.Person, Eq: true }\n" +
        "    Then: High\n" +
        "  - Else: Low\n";

    /// <summary>
    /// Requests that differ only in the evidence the script goes by, in each
    /// order, twice over. The third kind has no such evidence, so the script
    /// leaves the engine's own value. All are open at once, and each has its
    /// own value after the others have run. A request like an earlier one is
    /// answered from the cache.
    /// </summary>
    /// <param name="order">The sign of each request.</param>
    /// <param name="from">
    /// Where the script reads the sign: from the element that accepts the
    /// header, from an element that works from that one and accepts no
    /// evidence, or other evidence, or from another script.
    /// </param>
    [TestMethod]
    [DataRow("person,crawler,none", "sign")]
    [DataRow("crawler,none,person", "sign")]
    [DataRow("none,person,crawler", "sign")]
    [DataRow("person,crawler,none", "relay")]
    [DataRow("none,person,crawler", "relay")]
    [DataRow("person,crawler,none", "both")]
    [DataRow("none,person,crawler", "both")]
    [DataRow("person,crawler,none", "derived")]
    [DataRow("none,person,crawler", "derived")]
    public void EachRequestKeepsItsOwnValue(string order, string from)
    {
        var engine = new DeviceEngine();
        engine.SetCache(Cache());
        engine.SetCacheHitOrMiss(true);
        var replacing = Replacing.Replace("sign.Person", from + ".Person");
        using var pipeline = from == "derived"
            ? Build(engine, Person, replacing)
            : Build(engine, replacing);
        var signs = (order + "," + order).Split(',');
        var requests = new List<IFlowData>();
        try
        {
            foreach (var sign in signs)
            {
                requests.Add(Process(pipeline, sign));
            }
            for (var i = 0; i < signs.Length; i++)
            {
                Assert.AreEqual(
                    Expected(signs[i]),
                    IsCrawler(requests[i]),
                    $"request {i}, {signs[i]}");
            }
            Assert.AreEqual(3, engine.Processed);
        }
        finally
        {
            requests.ForEach(r => r.Dispose());
        }
    }

    /// <summary>
    /// Where no script replaces a property of the engine, requests with the
    /// same evidence get the same instance, as they always have.
    /// </summary>
    /// <param name="scripts">The scripts, if any.</param>
    [TestMethod]
    [DataRow]
    [DataRow(Creating)]
    public void WithNothingReplacedTheKeyIsTheEngines(params string[] scripts)
    {
        var engine = new DeviceEngine();
        engine.SetCache(Cache());
        using var pipeline = Build(engine, scripts);
        using var first = Process(pipeline, "person");
        using var second = Process(pipeline, "crawler");
        Assert.AreSame(first.Get<DeviceData>(), second.Get<DeviceData>());
    }

    /// <summary>
    /// A script that reads derived.HumanConfidence goes by whether the
    /// request has query.humanconfidence, which no element accepts.
    /// </summary>
    /// <param name="withFirst">
    /// True where the request that has it comes first.
    /// </param>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void HumanConfidenceIsPartOfTheKey(bool withFirst)
    {
        var engine = new DeviceEngine();
        engine.SetCache(Cache());
        engine.SetCacheHitOrMiss(true);
        using var pipeline = Build(
            engine,
            Confidence,
            Replacing.Replace(
                "sign.Person, Eq: true",
                "derived.HumanConfidence, Eq: Medium"));
        using var first = Request(withFirst);
        using var second = Request(withFirst == false);
        Assert.AreEqual(withFirst == false, IsCrawler(first));
        Assert.AreEqual(withFirst, IsCrawler(second));

        IFlowData Request(bool with)
        {
            var data = pipeline.CreateFlowData();
            data.AddEvidence("header.user-agent", "one");
            data.AddEvidence("header.sign", "crawler");
            if (with)
            {
                data.AddEvidence("query.humanconfidence", "result");
            }
            data.Process();
            return data;
        }
    }

    /// <summary>
    /// An engine in two Pipelines, with a script in one of them, gives each
    /// Pipeline its own value for the same request.
    /// </summary>
    /// <param name="scriptFirst">
    /// True where the Pipeline with the script goes first.
    /// </param>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void EachPipelineKeepsItsOwnValue(bool scriptFirst)
    {
        using var engine = new DeviceEngine();
        engine.SetCache(Cache());
        engine.SetCacheHitOrMiss(true);
        using var with = Build(
            engine,
            false,
            new IFlowElement[] { new FixedElement() },
            Replacing.Replace("sign.Person", "fixed.Person"));
        using var without = Build(
            engine, false, new IFlowElement[] { new FixedElement() });
        using var first = Process(scriptFirst ? with : without, "none");
        using var second = Process(scriptFirst ? without : with, "none");
        Assert.IsFalse(IsCrawler(scriptFirst ? first : second));
        Assert.IsNull(IsCrawler(scriptFirst ? second : first));
    }

    /// <summary>
    /// An element whose evidence key filter can't be had, as with a Cloud
    /// Request Engine that hasn't reached the cloud service, doesn't stop the
    /// engine, and each request keeps its own value.
    /// </summary>
    [TestMethod]
    public void AnElementWithNoFilterToGive()
    {
        var engine = new DeviceEngine();
        engine.SetCache(Cache());
        engine.SetCacheHitOrMiss(true);
        var failing = new FailingElement();
        using var pipeline = Build(
            engine, true, new IFlowElement[] { failing }, Replacing);
        failing.Fails = true;
        using var person = Process(pipeline, "person");
        using var crawler = Process(pipeline, "crawler");
        Assert.IsFalse(IsCrawler(person));
        Assert.IsTrue(IsCrawler(crawler));
    }

    /// <summary>
    /// What an element after the script accepts isn't in the key, so usage
    /// sharing, which comes last, doesn't change what the cache can answer.
    /// </summary>
    [TestMethod]
    public void AnElementAfterTheScriptIsNotInTheKey()
    {
        var engine = new DeviceEngine();
        engine.SetCache(Cache());
        engine.SetCacheHitOrMiss(true);
        using var pipeline = new PipelineBuilder(NullLoggerFactory.Instance)
            .AddFlowElement(engine)
            .AddFlowElement(new SignElement())
            .AddFlowElement(Script(Replacing))
            .AddFlowElement(new BothElement())
            .SetAutoDisposeElements(true)
            .Build();
        for (var i = 0; i < 3; i++)
        {
            using var data = pipeline.CreateFlowData();
            data.AddEvidence("header.user-agent", "one");
            data.AddEvidence("header.sign", "person");
            data.AddEvidence("query.language", "language " + i);
            data.Process();
            Assert.IsFalse(IsCrawler(data));
        }
        Assert.AreEqual(1, engine.Processed);
    }

    // -----------------------------------------------------------------
    // Helpers.
    // -----------------------------------------------------------------

    /// <summary>
    /// The value a request gets. The engine's own is no value, with a
    /// message, so it can't be mistaken for one of the script's.
    /// </summary>
    private static bool? Expected(string sign) => sign switch
    {
        "person" => false,
        "crawler" => true,
        _ => null,
    };

    private static bool? IsCrawler(IFlowData data)
    {
        var value = (IAspectPropertyValue<bool>)
            data.Get<DeviceData>()["IsCrawler"];
        return value.HasValue ? value.Value : null;
    }

    private static IFlowData Process(IPipeline pipeline, string sign)
    {
        var data = pipeline.CreateFlowData();
        data.AddEvidence("header.user-agent", "one");
        if (sign != "none")
        {
            data.AddEvidence("header.sign", sign);
        }
        data.Process();
        return data;
    }

    private static DefaultFlowCache Cache() =>
        new DefaultFlowCache(new CacheConfiguration { Size = 100 });

    private static IPipeline Build(
        DeviceEngine engine, params string[] scripts) =>
        Build(engine, true, new IFlowElement[0], scripts);

    private static IPipeline Build(
        DeviceEngine engine,
        bool dispose,
        IFlowElement[] more,
        params string[] scripts)
    {
        var builder = new PipelineBuilder(NullLoggerFactory.Instance)
            .AddFlowElement(engine)
            .AddFlowElement(new SignElement())
            .AddFlowElement(new RelayElement())
            .AddFlowElement(new BothElement());
        foreach (var element in more)
        {
            builder.AddFlowElement(element);
        }
        foreach (var script in scripts)
        {
            builder.AddFlowElement(Script(script));
        }
        return builder.SetAutoDisposeElements(dispose).Build();
    }

    /// <summary>
    /// An element with one script, which goes by the name in its second
    /// line.
    /// </summary>
    private static DerivedPropertyElement Script(string script) =>
        (DerivedPropertyElement)new DerivedPropertyElementBuilder(
            NullLoggerFactory.Instance)
            .AddScript(
                script.Split('\n')[1].Substring("Name: ".Length), script)
            .Build();

    /// <summary>Element data of the stand-in device engine.</summary>
    public class DeviceData : AspectDataBase
    {
        /// <summary>Make the data.</summary>
        /// <param name="pipeline">The pipeline.</param>
        /// <param name="engine">The engine.</param>
        public DeviceData(IPipeline pipeline, IAspectEngine engine)
            : base(NullLogger<AspectDataBase>.Instance, pipeline, engine)
        {
        }
    }

    /// <summary>
    /// An engine that goes by the User-Agent and can't say whether the
    /// request is from a crawler.
    /// </summary>
    public class DeviceEngine
        : AspectEngineBase<DeviceData, IAspectPropertyMetaData>
    {
        private int _processed;

        /// <summary>The number of requests processed.</summary>
        public int Processed => _processed;

        /// <summary>Make the engine.</summary>
        public DeviceEngine()
            : base(
                NullLogger<AspectEngineBase<
                    DeviceData, IAspectPropertyMetaData>>.Instance,
                (p, e) => new DeviceData(p, (IAspectEngine)e))
        {
            Properties = new List<IAspectPropertyMetaData>
            {
                new AspectPropertyMetaData(
                    this,
                    "IsCrawler",
                    typeof(bool),
                    string.Empty,
                    new List<string>(),
                    true)
            };
        }

        /// <inheritdoc/>
        public override IList<IAspectPropertyMetaData> Properties { get; }

        /// <inheritdoc/>
        public override string ElementDataKey => "device";

        /// <inheritdoc/>
        public override string DataSourceTier => "test";

        /// <inheritdoc/>
        public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
            new EvidenceKeyFilterWhitelist(
                new List<string> { "header.user-agent" });

        /// <inheritdoc/>
        protected override void ProcessEngine(
            IFlowData data, DeviceData aspectData)
        {
            Interlocked.Increment(ref _processed);
            aspectData["IsCrawler"] = new AspectPropertyValue<bool>
            {
                NoValueMessage = "Not known."
            };
        }

        /// <inheritdoc/>
        protected override void ManagedResourcesCleanup()
        {
        }

        /// <inheritdoc/>
        protected override void UnmanagedResourcesCleanup()
        {
        }
    }

    /// <summary>Element data of <see cref="SignElement"/>.</summary>
    public class SignData : ElementDataBase
    {
        /// <summary>Make the data.</summary>
        /// <param name="pipeline">The pipeline.</param>
        public SignData(IPipeline pipeline)
            : base(NullLogger<ElementDataBase>.Instance, pipeline)
        {
        }
    }

    /// <summary>
    /// Says whether the sign header is that of a person, or nothing where
    /// there is no such header.
    /// </summary>
    public class SignElement
        : FlowElementBase<SignData, IElementPropertyMetaData>
    {
        /// <summary>Make the element.</summary>
        public SignElement()
            : base(
                NullLogger<FlowElementBase<
                    SignData, IElementPropertyMetaData>>.Instance,
                (p, e) => new SignData(p))
        {
            Properties = new List<IElementPropertyMetaData>
            {
                new ElementPropertyMetaData(this, "Person", typeof(bool), true)
            };
        }

        /// <inheritdoc/>
        public override IList<IElementPropertyMetaData> Properties { get; }

        /// <inheritdoc/>
        public override string ElementDataKey => "sign";

        /// <inheritdoc/>
        public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
            new EvidenceKeyFilterWhitelist(
                new List<string> { "header.sign" });

        /// <inheritdoc/>
        protected override void ProcessInternal(IFlowData data)
        {
            var sign = data.GetOrAdd(ElementDataKeyTyped, CreateElementData);
            if (data.TryGetEvidence("header.sign", out string value))
            {
                sign["Person"] = value == "person";
            }
        }

        /// <inheritdoc/>
        protected override void ManagedResourcesCleanup()
        {
        }

        /// <inheritdoc/>
        protected override void UnmanagedResourcesCleanup()
        {
        }
    }

    /// <summary>
    /// Gives what the sign element said. It accepts no evidence, as a cloud
    /// engine doesn't.
    /// </summary>
    public class RelayElement
        : FlowElementBase<SignData, IElementPropertyMetaData>
    {
        /// <summary>Make the element.</summary>
        public RelayElement()
            : base(
                NullLogger<FlowElementBase<
                    SignData, IElementPropertyMetaData>>.Instance,
                (p, e) => new SignData(p))
        {
            Properties = new List<IElementPropertyMetaData>
            {
                new ElementPropertyMetaData(this, "Person", typeof(bool), true)
            };
        }

        /// <inheritdoc/>
        public override IList<IElementPropertyMetaData> Properties { get; }

        /// <inheritdoc/>
        public override string ElementDataKey => "relay";

        /// <inheritdoc/>
        public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
            new EvidenceKeyFilterWhitelist(
                new List<string>());

        /// <inheritdoc/>
        protected override void ProcessInternal(IFlowData data)
        {
            var relay = data.GetOrAdd(ElementDataKeyTyped, CreateElementData);
            var sign = data.Get("sign").AsDictionary();
            if (sign.TryGetValue("Person", out var person))
            {
                relay["Person"] = person;
            }
        }

        /// <inheritdoc/>
        protected override void ManagedResourcesCleanup()
        {
        }

        /// <inheritdoc/>
        protected override void UnmanagedResourcesCleanup()
        {
        }
    }

    /// <summary>
    /// Gives what the sign element said, and accepts a language, as a
    /// Translation Engine does.
    /// </summary>
    public class BothElement : RelayElement
    {
        /// <inheritdoc/>
        public override string ElementDataKey => "both";

        /// <inheritdoc/>
        public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
            new EvidenceKeyFilterWhitelist(
                new List<string> { "query.language" });
    }

    /// <summary>
    /// Always says it's a person.
    /// </summary>
    public class FixedElement : RelayElement
    {
        /// <inheritdoc/>
        public override string ElementDataKey => "fixed";

        /// <inheritdoc/>
        protected override void ProcessInternal(IFlowData data)
        {
            data.GetOrAdd(ElementDataKeyTyped, CreateElementData)["Person"] =
                true;
        }
    }

    /// <summary>
    /// Can't give its evidence key filter once it's told to fail.
    /// </summary>
    public class FailingElement : RelayElement
    {
        /// <summary>True to fail.</summary>
        public bool Fails { get; set; }

        /// <inheritdoc/>
        public override string ElementDataKey => "failing";

        /// <inheritdoc/>
        public override IEvidenceKeyFilter EvidenceKeyFilter =>
            Fails
                ? throw new InvalidOperationException("Not reached.")
                : base.EvidenceKeyFilter;

        /// <inheritdoc/>
        protected override void ProcessInternal(IFlowData data)
        {
        }
    }
}
