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
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging;
using System.ComponentModel;

namespace FiftyOne.Pipeline.CloudRequestEngine.FlowElements
{
    /// <summary>
    /// Builds a <see cref="HumanConfidenceElement"/>.
    /// </summary>
    public class HumanConfidenceElementBuilder
    {
        private readonly ILoggerFactory _loggerFactory;
        private int _lifetimeSeconds =
            Constants.HUMAN_CONFIDENCE_KEPT_RESULT_LIFETIME_SECONDS_DEFAULT;

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="loggerFactory">Makes the loggers.</param>
        public HumanConfidenceElementBuilder(ILoggerFactory loggerFactory)
        {
            _loggerFactory = loggerFactory;
        }

        /// <summary>
        /// Set how long a kept result is valid for, in seconds.
        /// </summary>
        /// <param name="seconds">The lifetime in seconds.</param>
        /// <returns>This builder.</returns>
        [DefaultValue(
            Constants.HUMAN_CONFIDENCE_KEPT_RESULT_LIFETIME_SECONDS_DEFAULT)]
        public HumanConfidenceElementBuilder SetKeptResultLifetimeSeconds(
            int seconds)
        {
            _lifetimeSeconds = seconds;
            return this;
        }

        /// <summary>
        /// Build the element.
        /// </summary>
        /// <returns>The element.</returns>
        public HumanConfidenceElement Build()
        {
            return new HumanConfidenceElement(
                _loggerFactory.CreateLogger<HumanConfidenceElement>(),
                CreateData,
                _lifetimeSeconds);
        }

        private IHumanConfidenceData CreateData(
            IPipeline pipeline,
            FlowElementBase<IHumanConfidenceData, IElementPropertyMetaData> element)
        {
            return new HumanConfidenceData(
                _loggerFactory.CreateLogger<HumanConfidenceData>(),
                pipeline);
        }
    }
}
