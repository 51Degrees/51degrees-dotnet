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

using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.Data;
using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.Interop;
using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.Wrappers;
using FiftyOne.DeviceDetection.Shared.FlowElements;
using FiftyOne.Pipeline.Core.Attributes;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines;
using FiftyOne.Pipeline.Engines.Configuration;
using FiftyOne.Pipeline.Engines.FiftyOne.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using FiftyOne.Pipeline.Engines.Services;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FiftyOne.DeviceDetection.Hash.Engine.OnPremise.FlowElements
{
    /// <summary>
    /// Builder for the <see cref="DeviceDetectionHashEngine"/>. All options
    /// for the engine should be set here.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/device-detection-specification/pipeline-elements/device-detection-on-premise.md">Specification</see>
    /// </summary>
    public abstract class DeviceDetectionHashEngineBuilderBase<TEngine>
       : OnPremiseDeviceDetectionEngineBuilderBase<
           DeviceDetectionHashEngineBuilderBase<TEngine>, 
           TEngine>
        where TEngine : DeviceDetectionHashEngine
    {
        #region Constants
        private const string NATIVE_DEFAULTS = "The default value for this property comes " +
            "from the native C/C++ code. You can find these defaults in the following files: " +
            "https://github.com/51Degrees/51degrees-cxx/blob/main/src/common/config.h, " +
            "https://github.com/51Degrees/51degrees-cxx/blob/main/src/dd/config-dd.h";
        #endregion

        #region Private Properties

        private readonly ILoggerFactory _loggerFactory;
        private readonly ILogger<DeviceDataHash> _dataLogger;

        /// <summary>
        /// The settings for the native configuration. Each engine gets a new
        /// configuration with these applied, which it owns and frees when it
        /// is disposed, so a builder can build more than one engine.
        /// </summary>
        private readonly List<Action<IConfigSwigWrapper>> _configSettings =
            new List<Action<IConfigSwigWrapper>>();

        #endregion

        #region Public Properties
        /// <summary>
        /// Factory used to create the native configuration and engine.
        /// </summary>
        /// <remarks>
        /// Must be set after construction and before usage.
        /// </remarks>
        internal ISwigFactory SwigFactory { get; set; } = new SwigFactory();

        #endregion

        #region Constructor

        /// <summary>
        /// Construct a new instance of 
        /// <see cref="DeviceDetectionHashEngineBuilderBase{TEngine}"/>
        /// </summary>
        /// <param name="loggerFactory">
        /// Factory used to create loggers for the engine
        /// </param>
        public DeviceDetectionHashEngineBuilderBase(
            ILoggerFactory loggerFactory)
            : this(loggerFactory, null)
        {
        }

        /// <summary>
        /// Construct a new instance of 
        /// <see cref="DeviceDetectionHashEngineBuilderBase{TEngine}"/>
        /// </summary>
        /// <param name="loggerFactory">
        /// Factory used to create loggers for the engine
        /// </param>
        /// <param name="dataUpdateService">
        /// Data update service used to keep the engine's data up to date.
        /// </param>
        public DeviceDetectionHashEngineBuilderBase(
            ILoggerFactory loggerFactory,
            IDataUpdateService dataUpdateService)
            : base(dataUpdateService)
        {
            _loggerFactory = loggerFactory;
            _dataLogger = _loggerFactory.CreateLogger<DeviceDataHash>();
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Set the maximum difference in hash value to allow when processing
        /// HTTP headers.
        /// </summary>
        /// <param name="difference">Difference to allow</param>
        /// <returns>This builder</returns>
        [DefaultValue("0 - " + NATIVE_DEFAULTS)]
        public override DeviceDetectionHashEngineBuilderBase<TEngine> 
            SetDifference(int difference)
        {
            _configSettings.Add(c => c.setDifference(difference));
            return this;
        }

        /// <summary>
        /// Set maximum drift in hash position to allow when processing HTTP
        /// headers.
        /// </summary>
        /// <param name="drift">Drift to allow</param>
        /// <returns>This builder</returns>
        [DefaultValue("0 - " + NATIVE_DEFAULTS)]
        public DeviceDetectionHashEngineBuilderBase<TEngine> 
            SetDrift(int drift)
        {
            _configSettings.Add(c => c.setDrift(drift));
            return this;
        }

        /// <summary>
        /// If set to false, a non-matching User-Agent will result in
        /// properties without set values. If set to true, a non-matching
        /// User-Agent will cause the 'default profiles' to be returned. This
        /// means that properties will always have values (i.e. no need to
        /// check .HasValue) but some may be inaccurate.. By default, this is
        /// false.
        /// </summary>
        /// <param name="allow">
        /// True if results with no matched hash nodes should be considered
        /// valid
        /// </param>
        /// <returns>This builder</returns>
        [DefaultValue("false - " + NATIVE_DEFAULTS)]
        public override DeviceDetectionHashEngineBuilderBase<TEngine> 
            SetAllowUnmatched(bool allow)
        {
            _configSettings.Add(c => c.setAllowUnmatched(allow));
            return this;
        }

        /// <summary>
        /// Set whether or not an existing temp file should be used if one is
        /// found in the temp directory.
        /// </summary>
        /// <param name="reuse">True if an existing file should be used</param>
        /// <returns>This builder</returns>
        [DefaultValue("false - " + NATIVE_DEFAULTS)]
        public DeviceDetectionHashEngineBuilderBase<TEngine> 
            SetReuseTempFile(bool reuse)
        {
            _configSettings.Add(c => c.setReuseTempFile(reuse));
            return this;
        }

        /// <summary>
        /// Set whether or not the matched characters of the User-Agent should
        /// be stored to be returned in the results.
        /// </summary>
        /// <param name="update">
        /// True if the matched User-Agent should be stored
        /// </param>
        /// <returns>This builder</returns>
        [DefaultValue("true - " + NATIVE_DEFAULTS)]
        public DeviceDetectionHashEngineBuilderBase<TEngine> 
            SetUpdateMatchedUserAgent(bool update)
        {
            _configSettings.Add(c => c.setUpdateMatchedUserAgent(update));
            return this;
        }

        /// <summary>
        /// Specify if the 'performance' evaluation graph should be used 
        /// or not.
        /// The performance graph is faster than predictive but can
        /// be less accurate.
        /// Note that the performance graph will always be evaluated first 
        /// if it is enabled so if you have both performance and predictive 
        /// enabled, you will often be getting results from just the 
        /// performance graph.
        /// In that situation, predictive will only be used if a match cannot
        /// be found using the performance graph.
        /// </summary>
        /// <param name="use">
        /// True to use the performance graph, false to ignore it.
        /// </param>
        /// <returns>
        /// This builder.
        /// </returns>
        [DefaultValue("false - " + NATIVE_DEFAULTS)]
        public override DeviceDetectionHashEngineBuilderBase<TEngine> 
            SetUsePerformanceGraph(bool use)
        {
            _configSettings.Add(c => c.setUsePerformanceGraph(use));
            return this;
        }

        /// <summary>
        /// Specify if the 'predictive' evaluation graph should be used 
        /// or not.
        /// The predictive graph is more accurate than performance
        /// but is also slower.
        /// Note that the performance graph will always be evaluated first 
        /// if it is enabled, so if you have both performance and predictive 
        /// enabled, you will often be getting results from just the 
        /// performance graph.
        /// In that situation, predictive will only be used if a match cannot
        /// be found using the performance graph.
        /// </summary>
        /// <param name="use">
        /// True to use the performance graph, false to ignore it.
        /// </param>
        /// <returns>
        /// This builder.
        /// </returns>
        [DefaultValue("true - " + NATIVE_DEFAULTS)]
        public override DeviceDetectionHashEngineBuilderBase<TEngine> 
            SetUsePredictiveGraph(bool use)
        {
            _configSettings.Add(c => c.setUsePredictiveGraph(use));
            return this;
        }

        /// <summary>
        /// Set the properties whose values the data set indexes to the
        /// profiles holding them when it loads the data file, so that
        /// <see cref="DeviceDetectionHashEngine.GetProfileIdsForPropertyValue"/>
        /// finds the profiles for a value without reading every profile. A
        /// refresh indexes the same properties. The TAC and NativeModel
        /// engines use the index for the property they are keyed on when it
        /// is named here, for example
        /// <c>SetIndexedProperties("NativeModel", "TAC")</c>. Names are matched
        /// exactly, as the data file spells them. By default none are.
        /// </summary>
        /// <param name="properties">Names of the properties to index</param>
        /// <returns>This builder</returns>
        [CodeConfigOnly]
        public DeviceDetectionHashEngineBuilderBase<TEngine>
            SetIndexedProperties(params string[] properties)
        {
            if (properties == null)
            {
                throw new ArgumentNullException(nameof(properties));
            }
            var names = properties.ToList();
            _configSettings.Add(c =>
            {
                using (var vector = new VectorStringSwig(names))
                {
                    c.setIndexedProperties(vector);
                }
            });
            return this;
        }

        /// <summary>
        /// Set the performance profile to use when constructing the data set.
        /// </summary>
        /// <param name="profileName">Name of the profile to use</param>
        /// <returns>This builder</returns>
        [DefaultValue("Balanced - Performance profiles are defined in the native C code. " +
            "See https://github.com/51Degrees/51degrees-cxx/blob/main/src/dd/hash/hash.c#L297")]
        public DeviceDetectionHashEngineBuilderBase<TEngine> SetPerformanceProfile(
            string profileName)
        {
            PerformanceProfiles profile;
            if (Enum.TryParse<PerformanceProfiles>(
                profileName,
                out profile))
            {
                return SetPerformanceProfile(profile);
            }
            else
            {
                var available = Enum.GetNames(typeof(PerformanceProfiles))
                    .Select(i => "'" + i + "'");
                throw new ArgumentException(
                    $"'{profileName}' is not a valid performance profile. " +
                    $"Available profiles are {string.Join(", ", available)}.");
            }
        }

        /// <summary>
        /// Set the performance profile to use when constructing the data set.
        /// </summary>
        /// <param name="profile">Profile to use</param>
        /// <returns>This builder</returns>
        [CodeConfigOnly]
        public override DeviceDetectionHashEngineBuilderBase<TEngine> 
            SetPerformanceProfile(PerformanceProfiles profile)
        {
            switch (profile)
            {
                case PerformanceProfiles.LowMemory:
                    _configSettings.Add(c => c.setLowMemory());
                    break;
                case PerformanceProfiles.Balanced:
                    _configSettings.Add(c => c.setBalanced());
                    break;
                case PerformanceProfiles.BalancedTemp:
                    _configSettings.Add(c => c.setBalancedTemp());
                    break;
                case PerformanceProfiles.HighPerformance:
                    _configSettings.Add(c => c.setHighPerformance());
                    break;
                case PerformanceProfiles.MaxPerformance:
                    _configSettings.Add(c => c.setMaxPerformance());
                    break;
                default:
                    throw new ArgumentException(
                        $"The performance profile '{profile}' is not valid " +
                        $"for a DeviceDetectionHashEngine.",
                        nameof(profile));
            }
            return this;
        }

        /// <summary>
        /// Set the expected number of operations that use the engine at the same
        /// time. The native code uses it for every collection read from the data
        /// file.
        /// First, it sets the number of file handles in the pool, which is the
        /// concurrency up to a fixed maximum of 64, because a process can only have
        /// so many files open. An operation that has to read from the file when
        /// every handle is in use waits until another operation releases one.
        /// Second, it decides how each cache is split into parts, each with its own
        /// lock, which avoids excessive locking. An item in use cannot be removed
        /// from a cache, and any operation can need any part, so every part holds
        /// at least the concurrency in items. The number of parts is the
        /// concurrency, or fewer where needed so that every part holds that many
        /// items, and a cache that holds fewer items than the concurrency in total
        /// is made large enough to hold that many. No value stops the engine
        /// building.
        /// The concurrency has no effect when every collection is held in memory,
        /// for example with the MaxPerformance profile.
        /// </summary>
        /// <param name="concurrency">
        /// The expected number of operations that use the engine at
        /// the same time.
        /// </param>
        /// <returns>This builder</returns>
        [DefaultValue("Environment.ProcessorCount")]
        public override DeviceDetectionHashEngineBuilderBase<TEngine> SetConcurrency(
            ushort concurrency)
        {            
            _configSettings.Add(c => c.setConcurrency(concurrency));
            return this;
        }

        /// <summary>
        /// Override the SetCache method so it cannot be called successfully
        /// for the Device-detection Hash Engine.
        /// </summary>
        /// <exception cref="NotSupportedException"></exception>
        [CodeConfigOnly]
        public override DeviceDetectionHashEngineBuilderBase<TEngine> SetCache(CacheConfiguration cacheConfig)
        {
            throw new NotSupportedException(Messages.ExceptionSetCache);
        }

        /// <summary>
        /// Override the SetCacheSize method so it cannot be called successfully
        /// for the Device-detection Hash Engine.
        /// </summary>
        /// <param name="cacheSize"></param>
        /// <exception cref="NotSupportedException"></exception>
        [DefaultValue("Not supported")]
        public override DeviceDetectionHashEngineBuilderBase<TEngine> SetCacheSize(int cacheSize)
        {
            throw new NotSupportedException(Messages.ExceptionSetCache);
        }

        #endregion

        #region Protected Overrides
        /// <summary>
        /// Called by the 'BuildEngine' method to handle
        /// creation of the engine instance.
        /// </summary>
        /// <param name="properties"></param>
        /// <returns>
        /// An <see cref="IAspectEngine"/>.
        /// </returns>
        protected override TEngine NewEngine(
            List<string> properties)
        {
            if (DataFiles.Count != 1)
            {
                throw new PipelineConfigurationException(
                    "This builder requires one and only one configured file " +
                    $"but it has {DataFileConfigs.Count}");
            }
            var dataFile = DataFiles.First();
            // We remove the data file configuration from the list.
            // This is because the on-premise engine builder base class 
            // adds all the data file configs after engine creation.  
            // However, the device detection data files are supplied 
            // directly to the constructor.
            // Consequently, we remove it here to stop it from being added 
            // again by the base class.
            DataFiles.Remove(dataFile);

            // Create the swig configuration object, which the engine owns.
            var config = SwigFactory.CreateConfig();
            IRequiredPropertiesConfigSwigWrapper propertyConfig = null;
            TEngine engine = null;
            try
            {
                foreach (var setting in _configSettings)
                {
                    setting(config);
                }
                config.setUseUpperPrefixHeaders(false);
                if (dataFile.Configuration.CreateTempCopy && String.IsNullOrEmpty(TempDir) == false)
                {
                    using (var tempDirs = new VectorStringSwig())
                    {
                        tempDirs.Add(TempDir);
                        config.setTempDirectories(tempDirs);
                    }
                    config.setUseTempFile(true);
                }

                // Create swig property configuration object.
                using (var vProperties = new VectorStringSwig(properties)) {
                    propertyConfig = SwigFactory.CreateRequiredProperties(vProperties);
                }

                // Create a new instance of the required engine type.
                engine = CreateEngine(
                    _loggerFactory,
                    CreateAspectData,
                    TempDir);

                // Then set the instances of properties that remain internal to
                // the package.
                engine.SwigFactory = SwigFactory;
                engine.PropertiesConfigSwig = propertyConfig;
                engine.Config = config;

                // This must be last as the call results in RefreshData being
                // triggered which requires the prior three properties to be set.
                engine.AddDataFile(dataFile);
                return engine;
            }
            catch
            {
                // No caller receives an engine that failed to load, so free
                // it, or the native configuration if there is no engine yet.
                if (engine != null)
                {
                    engine.Dispose();
                }
                else
                {
                    propertyConfig?.Dispose();
                    config.Dispose();
                }
                throw;
            }
        }
        
        /// <summary>
        /// Get the default value for the 'Type' parameter that is passed
        /// to the 51Degrees Distributor service when checking for updated
        /// data files.
        /// </summary>
        protected override string DefaultDataDownloadType => "HashV41";

        /// <summary>
        /// Reads the product name from the header of a Hash data file
        /// without loading it.
        /// </summary>
        /// <param name="fileName">
        /// The path of the data file.
        /// </param>
        /// <returns>
        /// The product name, 'V4' and the tier, such as 'V4TAC'.
        /// </returns>
        protected override string GetProductFromFile(string fileName)
        {
            return EngineHashSwig.getProductFromFile(fileName);
        }

        /// <summary>
        /// Reads the published date from the header of a Hash data file
        /// without loading it.
        /// </summary>
        /// <param name="fileName">
        /// The path of the data file.
        /// </param>
        /// <returns>
        /// The start of the published date, in UTC.
        /// </returns>
        protected override DateTime GetPublishedDateFromFile(string fileName)
        {
            return DeviceDetectionHashEngine.ReadPublishedDate(fileName);
        }
        #endregion

        #region Abstract Methods
        /// <summary>
        /// Overridden in the implementing class to create a new instance of
        /// TEngine with the constructor parameters provided.
        /// </summary>
        /// <param name="loggerFactory"></param>
        /// <param name="deviceDataFactory"></param>
        /// <param name="tempDataFilePath"></param>
        /// <returns></returns>
        protected abstract TEngine CreateEngine(
            ILoggerFactory loggerFactory,
            Func<IPipeline, FlowElementBase<
                IDeviceDataHash,
                IFiftyOneAspectPropertyMetaData>,
                IDeviceDataHash> deviceDataFactory,
            string tempDataFilePath);
        #endregion

        /// <summary>
        /// Creates a new instance of <see cref="DeviceDataHash"/>. 
        /// </summary>
        /// <param name="pipeline"></param>
        /// <param name="engine"></param>
        /// <returns></returns>
        private IDeviceDataHash CreateAspectData(IPipeline pipeline,
            FlowElementBase<IDeviceDataHash, IFiftyOneAspectPropertyMetaData> engine)
        {
// On-premise engines legitimately use the base MissingPropertyService singleton.
// It's marked obsolete to make the split between MissingPropertyService and
// MissingPropertyServiceCloud a conscious, compiler-caught decision.
#pragma warning disable CS0618
            return new DeviceDataHash(
                _dataLogger,
                pipeline,
                engine as DeviceDetectionHashEngine,
                MissingPropertyService.Instance);
#pragma warning restore CS0618
        }
    }
}
