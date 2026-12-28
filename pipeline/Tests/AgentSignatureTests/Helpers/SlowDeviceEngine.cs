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

using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Threading;

namespace FiftyOne.Pipeline.AgentSignature.Tests.Helpers
{
    /// <summary>
    /// Aspect data for <see cref="SlowDeviceEngine"/>. Lazy loading is a
    /// feature of an aspect engine, and the waiting is done by
    /// <see cref="AspectDataBase"/>, so the stand in has to be aspect data.
    /// </summary>
    public class SlowDeviceData : AspectDataBase
    {
        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="pipeline">The pipeline the data belongs to.</param>
        /// <param name="engine">The engine that creates the data.</param>
        public SlowDeviceData(IPipeline pipeline, IAspectEngine engine)
            : base(NullLogger<AspectDataBase>.Instance, pipeline, engine)
        {
        }

        /// <summary>
        /// Whether the data holds a value for <paramref name="key"/> now,
        /// read without waiting for lazy loading, as a property read
        /// would wait.
        /// </summary>
        /// <param name="key">The property to look for.</param>
        /// <returns>True where a value is held.</returns>
        public bool Holds(string key) => TryGetValue<object>(key, out _);
    }

    /// <summary>
    /// A stand in for Device Detection that takes a while to write
    /// IsCrawler false, as a request with an ordinary browser's User-Agent
    /// gets. Configured for lazy loading, the Pipeline goes on to the next
    /// Flow Element before the value is written, on another thread.
    /// </summary>
    public class SlowDeviceEngine
        : AspectEngineBase<SlowDeviceData, IAspectPropertyMetaData>
    {
        private readonly TimeSpan _cost;
        private readonly ManualResetEventSlim _gate;
        private readonly bool _fails;
        private readonly IList<IAspectPropertyMetaData> _properties;

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="cost">
        /// How long the engine takes to write its value.
        /// </param>
        /// <param name="gate">
        /// Where given, the engine waits for it to be set in place of the
        /// cost, so a test decides when the engine finishes.
        /// </param>
        /// <param name="fails">
        /// Whether the engine fails in place of writing its value.
        /// </param>
        public SlowDeviceEngine(
            TimeSpan cost,
            ManualResetEventSlim gate = null,
            bool fails = false)
            : base(
                NullLogger<AspectEngineBase<
                    SlowDeviceData, IAspectPropertyMetaData>>.Instance,
                (pipeline, engine) => new SlowDeviceData(
                    pipeline, (IAspectEngine)engine))
        {
            _cost = cost;
            _gate = gate;
            _fails = fails;
            _properties = new List<IAspectPropertyMetaData>()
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

        /// <summary>
        /// The one property this engine supplies.
        /// </summary>
        public override IList<IAspectPropertyMetaData> Properties =>
            _properties;

        /// <summary>
        /// Device Detection's element data key.
        /// </summary>
        public override string ElementDataKey => "device";

        /// <summary>
        /// This engine reads no evidence.
        /// </summary>
        public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
            new EvidenceKeyFilterWhitelist(new List<string>());

        /// <summary>
        /// Not a real data source, so there is no tier to report.
        /// </summary>
        public override string DataSourceTier => "test";

        /// <summary>
        /// Waits, and only then writes IsCrawler false, or fails.
        /// </summary>
        /// <param name="data">The flow data being processed.</param>
        /// <param name="aspectData">The aspect data to populate.</param>
        protected override void ProcessEngine(
            IFlowData data, SlowDeviceData aspectData)
        {
            if (_gate == null)
            {
                Thread.Sleep(_cost);
            }
            else
            {
                _gate.Wait();
            }
            if (_fails)
            {
                throw new InvalidOperationException(
                    "The stand in for Device Detection failed.");
            }
            if (aspectData != null)
            {
                aspectData["IsCrawler"] = new AspectPropertyValue<bool>(false);
            }
        }

        /// <summary>
        /// Nothing to clean up.
        /// </summary>
        protected override void ManagedResourcesCleanup()
        {
        }

        /// <summary>
        /// Nothing to clean up.
        /// </summary>
        protected override void UnmanagedResourcesCleanup()
        {
        }
    }
}
