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

using FiftyOne.Pipeline.Core.Attributes;
using FiftyOne.Pipeline.Engines.Configuration;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Globalization;

namespace FiftyOne.Pipeline.CloudRequestEngine.FlowElements
{
    /// <summary>
    /// Abstract base class that exposes the common options that all
    /// 51Degrees cloud engine builders should make use of.
    /// A cloud engine takes its results from the
    /// <see cref="CloudRequestEngine"/>, so it has no cache of its own. The
    /// cache goes on the <see cref="CloudRequestEngineBuilder"/> instead.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/cloud-aspect-engine.md#configuration-options">Specification</see>
    /// </summary>
    /// <typeparam name="TBuilder">
    /// The specific builder type to use as the return type from the fluent
    /// builder methods.
    /// </typeparam>
    /// <typeparam name="TEngine">
    /// The type of the engine that this builder will build
    /// </typeparam>
    public abstract class CloudAspectEngineBuilderBase<TBuilder, TEngine> :
        AspectEngineBuilderBase<TBuilder, TEngine>
        where TBuilder : CloudAspectEngineBuilderBase<TBuilder, TEngine>
        where TEngine : IAspectEngine
    {
        private readonly ILogger _logger;

        /// <summary>
        /// Constructor for a builder with no logger, which ignores a cache
        /// size without saying so.
        /// </summary>
        protected CloudAspectEngineBuilderBase() : this(null)
        {
        }

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="loggerFactory">
        /// The factory for the logger that warns when a cache size is
        /// ignored, or null for no warning.
        /// </param>
        protected CloudAspectEngineBuilderBase(ILoggerFactory loggerFactory)
        {
            _logger = loggerFactory?.CreateLogger(GetType()) ??
                NullLogger.Instance;
        }

        /// <summary>
        /// Refused, because a cloud engine takes its results from the
        /// <see cref="CloudRequestEngine"/>. Use
        /// <see cref="AspectEngineBuilderBase{TBuilder, TEngine}.SetCache(CacheConfiguration)"/>
        /// on the <see cref="CloudRequestEngineBuilder"/> instead.
        /// </summary>
        /// <param name="cacheConfig">
        /// The cache configuration, which is not used.
        /// </param>
        /// <returns>Never returns.</returns>
        /// <exception cref="NotSupportedException">
        /// Always thrown.
        /// </exception>
        [CodeConfigOnly]
        public override TBuilder SetCache(CacheConfiguration cacheConfig)
        {
            throw new NotSupportedException(string.Format(
                CultureInfo.InvariantCulture,
                Messages.ExceptionCloudEngineCache,
                GetType().Name));
        }

        /// <summary>
        /// Ignored with a warning, because a cloud engine takes its results
        /// from the <see cref="CloudRequestEngine"/>. A configuration file can
        /// carry the setting, so it does not stop the Pipeline from building.
        /// A negative size is still refused, as no cache could have it. Use
        /// <see cref="AspectEngineBuilderBase{TBuilder, TEngine}.SetCacheSize(int)"/>
        /// on the <see cref="CloudRequestEngineBuilder"/> instead.
        /// </summary>
        /// <param name="cacheSize">
        /// The cache size, which is not used.
        /// </param>
        /// <returns>
        /// This engine builder instance.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown if the size is negative.
        /// </exception>
        [DefaultValue("Not supported. Set it on CloudRequestEngineBuilder")]
        public override TBuilder SetCacheSize(int cacheSize)
        {
            if (cacheSize < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(cacheSize));
            }
            _logger.LogWarning(
                Messages.WarningCloudEngineCacheSizeIgnored,
                GetType().Name);
            return this as TBuilder;
        }
    }
}
