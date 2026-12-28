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

using FiftyOne.Pipeline.CloudRequestEngine.Services;
using FiftyOne.Pipeline.Core.Data.Types;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using System.Linq;

namespace FiftyOne.Pipeline.CloudRequestEngine.Data
{
    /// <summary>
    /// The <see cref="ICloudPassThroughData"/> that
    /// <see cref="FlowElements.CloudPassThroughEngine"/> gives. Its Properties
    /// are read by name, so the engine holds no named Property of its own.
    /// </summary>
    public class CloudPassThroughData :
        AspectDataBase, ICloudPassThroughData, INoCacheData
    {
        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="logger">The logger for this instance.</param>
        /// <param name="pipeline">
        /// The Pipeline this instance was created by.
        /// </param>
        /// <param name="engine">The engine that created this instance.</param>
        public CloudPassThroughData(
            ILogger<CloudPassThroughData> logger,
            IPipeline pipeline,
            IAspectEngine engine)
            : base(
                logger,
                pipeline,
                engine,
                MissingPropertyServiceCloud.Instance)
        {
        }

        /// <summary>
        /// True when the cloud service gave the page a script to run. The
        /// cloud service can make a script for one page view, so a browser
        /// must not run a stored copy on another.
        /// </summary>
        public bool NoCache => AsDictionary().Values.Any(v =>
            v is IAspectPropertyValue value && value.HasValue &&
            value.Value is JavaScript script &&
            string.IsNullOrEmpty(script.ToString()) == false);
    }
}
