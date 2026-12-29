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

using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.Data;
using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.Interop;
using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.Wrappers;
using FiftyOne.DeviceDetection.Shared.Data;
using FiftyOne.DeviceDetection.Shared.FlowElements;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Caching;
using FiftyOne.Pipeline.Engines.FiftyOne.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace FiftyOne.DeviceDetection.Hash.Engine.OnPremise.FlowElements
{
    /// <summary>
    /// Hash device detection engine. This engine takes User-Agents and
    /// other relevant HTTP headers and returns properties about the device
    /// which produced them e.g. DeviceType or ReleaseDate.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/device-detection-specification/pipeline-elements/device-detection-on-premise.md">Specification</see>
    /// </summary>
    public class DeviceDetectionHashEngine : 
        OnPremiseDeviceDetectionEngineBase<IDeviceDataHash>,
        IDataFilePublishedDateEngine
    {
        /// <summary>
        /// The underlying native engine used by this .net instance. Set by
        /// <see cref="SwigFactory"/> when <see cref="RefreshData(string)"/>
        /// or <see cref="RefreshData(string, Stream)"/> is called.
        /// </summary>
        private IEngineSwigWrapper _engine;

        /// <summary>
        /// Evidence key filter for the engine. Set in
        /// <see cref="InitEngineMetaData"/> after refresh.
        /// </summary>
        private IEvidenceKeyFilter _evidenceKeyFilter;

        /// <summary>
        /// The answers <see cref="_evidenceKeyFilter"/> has given, replaced
        /// with it when a data file loads.
        /// </summary>
        private KeyFilterAnswers _keyFilterAnswers;

        /// <summary>
        /// The answers an evidence key filter has given, per key. The filter
        /// compares keys as the invariant culture does, which on Linux hashes
        /// every key through ICU on every lookup. An answer depends only on
        /// the key, so each one is kept against the exact key, compared
        /// ordinally, and the filter is asked once per distinct key. The keys
        /// come from requests, so at most about <see cref="MaxKeys"/> distinct
        /// keys are kept, and any other key is given to the filter each time.
        /// Threads adding at once can each add one key past the limit.
        /// </summary>
        private sealed class KeyFilterAnswers
        {
            internal const int MaxKeys = 1024;

            private readonly ConcurrentDictionary<string, bool> _answers =
                new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);

            private int _count;

            internal KeyFilterAnswers(IEvidenceKeyFilter filter)
            {
                Filter = filter;
            }

            internal IEvidenceKeyFilter Filter { get; }

            internal bool Include(string key)
            {
                if (_answers.TryGetValue(key, out bool include))
                {
                    return include;
                }
                include = Filter.Include(key);
                if (Volatile.Read(ref _count) < MaxKeys &&
                    _answers.TryAdd(key, include))
                {
                    Interlocked.Increment(ref _count);
                }
                return include;
            }
        }

        /// <summary>
        /// Caches, per property name, whether that property is present in the
        /// native results (i.e. the answer to <c>ResultsHash.containsProperty</c>).
        /// This answer is constant for the lifetime of a loaded data file, so it
        /// is memoised here to avoid a native P/Invoke on every property read.
        /// Cleared in <see cref="InitEngineMetaData"/> whenever the data file is
        /// refreshed. Keyed ordinally so each distinct casing keeps the exact
        /// answer the native call would give it.
        /// </summary>
        internal readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool>
            PropertyAvailableCache =
                new System.Collections.Concurrent.ConcurrentDictionary<string, bool>(
                    StringComparer.Ordinal);

        /// <summary>
        /// The required property index of each property name the engine was
        /// built with, so that a read through a native value object goes to
        /// the getter that takes the index. An engine built with no names
        /// has the names of its first data file. Empty until the native
        /// engine is created.
        /// </summary>
        /// <remarks>
        /// The index is the place of the name in the native engine's required
        /// properties, which are fixed when the native engine is created, so
        /// it names the same property after any refresh. The table is made
        /// once, when the native engine is created, and never again.
        /// </remarks>
        internal IReadOnlyDictionary<string, int> PropertyIndexes
        {
            get;
            set;
        } = new Dictionary<string, int>();

        /// <summary>
        /// Maps each name the native engine was built with to its required
        /// property index. A name given more than once takes its first index,
        /// as the native code does.
        /// </summary>
        private static IReadOnlyDictionary<string, int> GetPropertyIndexes(
            IEngineSwigWrapper engine)
        {
            var indexes = new Dictionary<string, int>(
                StringComparer.OrdinalIgnoreCase);
            using (var names = engine.getRequiredProperties())
            {
                // An engine that gives no names has no indexes, so every
                // read goes by name.
                for (var i = 0; i < (names?.Count ?? 0); i++)
                {
                    if (indexes.ContainsKey(names[i]) == false)
                    {
                        indexes.Add(names[i], i);
                    }
                }
            }
            return indexes;
        }

        /// <summary>
        /// Properties for the engine. Set in <see cref="InitEngineMetaData"/>
        /// after refresh.
        /// </summary>
        private IList<IFiftyOneAspectPropertyMetaData> _properties;

        /// <summary>
        /// Components for the engine. Set in <see cref="InitEngineMetaData"/> 
        /// after refresh.
        /// </summary>
        private IList<IComponentMetaData> _components;

        /// <summary>
        /// Factory used to create a new <see cref="IEngineSwigWrapper"/> when
        /// <see cref="RefreshData(string)"/> or 
        /// <see cref="RefreshData(string, Stream)"/> is called.
        /// </summary>
        /// <remarks>
        /// Must be set after construction and before usage.
        /// </remarks>
        internal ISwigFactory SwigFactory;

        /// <summary>
        /// Wrapper to pass general configuration from managed code to unmanaged 
        /// code.
        /// </summary>
        /// <remarks>
        /// Must be set after construction and before usage.
        /// </remarks>
        internal IConfigSwigWrapper Config;

        /// <summary>
        /// Wrapper to pass property configuration from managed code to 
        /// unmanaged code.
        /// </summary>
        internal IRequiredPropertiesConfigSwigWrapper PropertiesConfigSwig;

        /// <summary>
        /// Used to randomize the next update date time.
        /// </summary>
        private static Random _rng = new Random();

        /// <summary>
        /// The component used for metric properties. 
        /// </summary>
        private ComponentMetaDataDefault _deviceMetricsComponent = 
            new ComponentMetaDataHash("Metrics");

        /// <summary>
        /// This event is fired whenever the data that this engine makes use
        /// of has been updated.
        /// </summary>
        public override event EventHandler<EventArgs> RefreshCompleted;

        /// <summary>
        /// Construct a new instance of <see cref="DeviceDetectionHashEngine"/>
        /// from <see cref="DeviceDetectionHashEngineBuilderBase{T}"/> builder.
        /// </summary>
        /// <remarks>
        /// The constructor is intended to only be called from 
        /// <see cref="DeviceDetectionHashEngineBuilderBase{T}.CreateEngine(ILoggerFactory, Func{IPipeline, FlowElementBase{IDeviceDataHash, IFiftyOneAspectPropertyMetaData}, IDeviceDataHash}, string)"/>
        /// and should not be called directly.
        /// </remarks>
        /// <param name="loggerFactory">Logger to use</param>
        /// <param name="deviceDataFactory">
        /// Method used to get an aspect data instance.
        /// </param>
        /// <param name="tempDataFilePath">
        /// The directory to use when storing temporary copies of the 
        /// data file(s) used by this engine.
        /// </param>
        internal protected DeviceDetectionHashEngine(
            ILoggerFactory loggerFactory,
            Func<IPipeline, FlowElementBase<
                IDeviceDataHash, 
                IFiftyOneAspectPropertyMetaData>, 
                IDeviceDataHash> deviceDataFactory,
            string tempDataFilePath)
            : base(
                  loggerFactory.CreateLogger<DeviceDetectionHashEngine>(),
                  deviceDataFactory,
                  tempDataFilePath)
        {
        }

        /// <summary>
        /// The key to use for this element's data in a 
        /// <see cref="IFlowData"/> instance.
        /// </summary>
        public override string ElementDataKey => "device";

        /// <summary>
        /// Not supported. Results refer to native memory, which is not safe
        /// to share between requests through a cache.
        /// </summary>
        /// <param name="cache">Not used.</param>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        public override void SetCache(IFlowCache cache)
        {
            throw new NotSupportedException(Messages.ExceptionSetCache);
        }

        /// <summary>
        /// Wrapper to pass metadata from managed code to 
        /// unmanaged code.
        /// </summary>
        internal IMetaDataSwigWrapper MetaData => _engine.getMetaData();

        /// <summary>
        /// Get the meta-data for properties populated by this engine.
        /// </summary>
        public override IList<IFiftyOneAspectPropertyMetaData> Properties
        {
            get
            {
                return _properties;
            }
        }

        /// <summary>
        /// The properties whose values the data set indexes to the profiles
        /// holding them, as named with
        /// <see cref="DeviceDetectionHashEngineBuilderBase{TEngine}.SetIndexedProperties"/>.
        /// </summary>
        internal IReadOnlyList<string> IndexedProperties
        {
            get
            {
                if (_indexedProperties == null)
                {
                    using (var names = Config?.getIndexedProperties())
                    {
                        _indexedProperties = names == null ?
                            (IReadOnlyList<string>)Array.Empty<string>() :
                            names.ToList().AsReadOnly();
                    }
                }
                return _indexedProperties;
            }
        }

        private IReadOnlyList<string> _indexedProperties;

        /// <summary>
        /// Get the ids of the profiles holding a value of a property, such
        /// as a NativeModel or a TAC, in ascending profile id. Both names are
        /// matched exactly. A property in <see cref="IndexedProperties"/> is
        /// found from the data set's index, and any other by reading every
        /// profile, which gives the same ids.
        /// </summary>
        /// <param name="propertyName">Name of the property</param>
        /// <param name="valueName">Name of the value</param>
        /// <returns>
        /// The ids of the profiles holding the value, which is empty when
        /// none does
        /// </returns>
        internal IReadOnlyList<uint> GetProfileIdsForPropertyValue(
            string propertyName,
            string valueName)
        {
            if (propertyName == null)
            {
                throw new ArgumentNullException(nameof(propertyName));
            }
            if (valueName == null)
            {
                throw new ArgumentNullException(nameof(valueName));
            }
            using (var ids = _engine.getProfileIdsForPropertyValue(
                propertyName,
                valueName))
            {
                return new List<uint>(ids);
            }
        }

        /// <summary>
        /// Get the meta-data for profiles that may be returned by this
        /// engine.
        /// </summary>
        public override IEnumerable<IProfileMetaData> Profiles
        {
            get
            {
                using (var profiles = _engine.getMetaData().getProfiles(this))
                {
                    foreach (var profile in profiles)
                    {
                        yield return profile;
                    }
                }
            }
        }

        /// <summary>
        /// Get the meta-data for components populated by this engine.
        /// </summary>
        public override IEnumerable<IComponentMetaData> Components
        {
            get
            {
                return _components;
            }
        }

        /// <summary>
        /// Get the meta-data for values that can be returned by this engine.
        /// </summary>
        public override IEnumerable<IValueMetaData> Values
        {
            get
            {
                using (var values = _engine.getMetaData().getValues(this))
                {
                    foreach (var value in values)
                    {
                        yield return value;
                    }
                }
            }
        }

        /// <summary>
        /// The tier of the data that is currently being used by this engine.
        /// For example, 'Lite' or 'Enterprise'
        /// </summary>
        public override string DataSourceTier => _engine.getProduct();

        /// <summary>
        /// True if the data used by this engine will automatically be
        /// updated when a new file is available.
        /// False if the data will only be updated manually.
        /// </summary>
        public bool AutomaticUpdatesEnabled => _engine.getAutomaticUpdatesEnabled();

        /// <summary>
        /// A filter that defines the evidence that this engine can 
        /// make use of.
        /// </summary>
        public override IEvidenceKeyFilter EvidenceKeyFilter => _evidenceKeyFilter;

        /// <summary>
        /// Called when update data is available in order to get the 
        /// engine to refresh it's internal data structures.
        /// This overload is used if the data is a physical file on disk.
        /// </summary>
        /// <param name="dataFileIdentifier">
        /// The identifier of the data file to update.
        /// This engine only uses one data file so this parameter is ignored.
        /// </param>
        /// <exception cref="ApplicationException">
        /// The data file cannot be used. The engine goes on using the data
        /// it had, and the caller, usually the data update service, reports
        /// the failure.
        /// </exception>
        /// <remarks>
        /// A refresh waits for one already in progress, so one runs at a
        /// time. <see cref="RefreshCompleted"/> is raised once the refresh
        /// has finished.
        /// </remarks>
        public override void RefreshData(string dataFileIdentifier)
        {
            lock (RefreshLock)
            {
                var dataFile = DataFiles.Single();
                if (_engine == null)
                {
                    _engine = SwigFactory.CreateEngine(dataFile.DataFilePath, Config, PropertiesConfigSwig);
                    // The names and their indexes are fixed at build, so the
                    // table is made here and a refresh keeps it.
                    PropertyIndexes = GetPropertyIndexes(_engine);
                }
                else
                {
                    _engine.refreshData();
                }
                InitEngineMetaData();
            }
            RefreshCompleted?.Invoke(this, null);
        }

        /// <summary>
        /// Called when update data is available in order to get the 
        /// engine to refresh it's internal data structures.
        /// This overload is used when the data is presented as a 
        /// <see cref="Stream"/>, usually a <see cref="MemoryStream"/>.
        /// </summary>
        /// <param name="dataFileIdentifier">
        /// The identifier of the data file to update.
        /// This engine only uses one data file so this parameter is ignored.
        /// </param>
        /// <param name="stream">
        /// The <see cref="Stream"/> containing the data to refresh the
        /// engine with.
        /// </param>
        /// <remarks>
        /// A refresh waits for one already in progress, so one runs at a
        /// time, and the stream is read once the refresh has started.
        /// <see cref="RefreshCompleted"/> is raised once the refresh has
        /// finished.
        /// </remarks>
        public override void RefreshData(string dataFileIdentifier, Stream stream)
        {
            lock (RefreshLock)
            {
                var data = ReadBytesFromStream(stream);

                if (_engine == null)
                {
                    _engine = SwigFactory.CreateEngine(data, data.Length, Config, PropertiesConfigSwig);
                    // The names and their indexes are fixed at build, so the
                    // table is made here and a refresh keeps it.
                    PropertyIndexes = GetPropertyIndexes(_engine);
                }
                else
                {
                    _engine.refreshData(data, data.Length);
                }
                InitEngineMetaData();
            }
            RefreshCompleted?.Invoke(this, null);
        }

        /// <summary>
        /// Perform processing for this engine
        /// </summary>
        /// <param name="data">
        /// The <see cref="IFlowData"/> instance containing data for the 
        /// current request.
        /// </param>
        /// <param name="deviceData">
        /// The <see cref="IDeviceDataHash"/> instance to populate with
        /// property values
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if a required parameter is null
        /// </exception>
        protected override void ProcessEngine(IFlowData data, IDeviceDataHash deviceData)
        {
            if (data == null) { throw new ArgumentNullException(nameof(data)); }
            if (deviceData == null) { throw new ArgumentNullException(nameof(deviceData)); }

            // The engine's own filter answers from its kept answers. A filter
            // a derived engine gives in its place is asked every time.
            var filter = EvidenceKeyFilter;
            var answers = _keyFilterAnswers;
            if (answers != null && ReferenceEquals(answers.Filter, filter) == false)
            {
                answers = null;
            }
            using (var relevantEvidence = new EvidenceDeviceDetectionSwig())
            {
                foreach (var evidenceItem in data.GetEvidence().AsDictionary())
                {
                    if (answers?.Include(evidenceItem.Key) ?? filter.Include(evidenceItem.Key))
                    {
                        relevantEvidence.Add(new KeyValuePair<string, string>(
                            NativeKey(evidenceItem.Key),
                            evidenceItem.Value.ToString()));
                    }
                }

                // The results object is disposed in the dispose method of the 
                // DeviceDataHash object.
#pragma warning disable CA2000 // Dispose objects before losing scope
                (deviceData as DeviceDataHash).SetResults(new ResultsSwigWrapper(
                    _engine.process(relevantEvidence)), this);
#pragma warning restore CA2000 // Dispose objects before losing scope
            }
        }

        /// <summary>
        /// The key as the native code reads it. Evidence keys are
        /// case-insensitive, but the native code matches the prefix, the
        /// part up to the first full stop, in lower case only, so the
        /// prefix is passed in lower case. The native code compares the
        /// field after it ignoring case, so the field is passed as it is.
        /// </summary>
        private static string NativeKey(string key)
        {
            var dot = key.IndexOf('.');
            for (var i = 0; i < dot; i++)
            {
                if (char.IsUpper(key[i]))
                {
                    return key.Substring(0, dot).ToLowerInvariant() +
                        key.Substring(dot);
                }
            }
            return key;
        }

        /// <summary>
        /// Dispose of the data files, which waits for a refresh in progress,
        /// then the property and component meta data, which own native
        /// copies of their entries.
        /// </summary>
        protected override void ManagedResourcesCleanup()
        {
            base.ManagedResourcesCleanup();
            foreach (var property in _properties ??
                Enumerable.Empty<IFiftyOneAspectPropertyMetaData>())
            {
                property.Dispose();
            }
            foreach (var component in _components ??
                Enumerable.Empty<IComponentMetaData>())
            {
                component.Dispose();
            }
        }

        /// <summary>
        /// Dispose of the native engine, then the configuration it was built
        /// with. The data set is freed when the last results that refer to
        /// it are freed, which is when their flow data is disposed.
        /// </summary>
        protected override void UnmanagedResourcesCleanup()
        {
            _engine?.Dispose();
            PropertiesConfigSwig?.Dispose();
            Config?.Dispose();
        }

        /// <summary>
        /// Constructs a list of the Components associated with the engine.
        /// </summary>
        /// <returns></returns>
        private IList<IComponentMetaData> ConstructComponents()
        {
            var result = new List<IComponentMetaData>();
            using (var components = _engine.getMetaData().getComponents(this))
            {
                foreach (var component in components)
                {
                    result.Add(component);
                }
            }
            result.Add(_deviceMetricsComponent);
            return result;
        }

        /// <summary>
        /// Constructs a list of the properties associated with the engine.
        /// </summary>
        /// <returns></returns>
        private IList<IFiftyOneAspectPropertyMetaData> ConstructProperties()
        {
            var result = new List<IFiftyOneAspectPropertyMetaData>();
            using (var properties = _engine.getMetaData().getProperties(this))
            {
                foreach (var property in properties)
                {
                    result.Add(property);
                }
            }
            result = result.Concat(GetMetricProperties()).ToList();
            return result;
        }

        /// <summary>
        /// Initialize the meta data for the new instance of the underlying
        /// engine.
        /// </summary>
        private void InitEngineMetaData()
        {
            // The set of properties present in the results can change when a new
            // data file is loaded, so drop the memoised availability answers.
            PropertyAvailableCache.Clear();

            using (var keys = _engine.getKeys())
            {
                var filter = new EvidenceKeyFilterWhitelist(
                    new List<string>(keys),
                    StringComparer.InvariantCultureIgnoreCase);
                _keyFilterAnswers = new KeyFilterAnswers(filter);
                _evidenceKeyFilter = filter;
            }
            
            // The meta data from before a refresh is not disposed here, as
            // the pipeline and its callers can still hold it. Its finalizers
            // free it, and the engine disposes the current meta data.
            _properties = ConstructProperties();
            _components = ConstructComponents();

            // Populate these data file properties from the native engine.
            var dataFileMetaData = GetDataFileMetaData() as IFiftyOneDataFile;
            if (dataFileMetaData != null)
            {
                dataFileMetaData.DataPublishedDateTime = GetDataFilePublishedDate();
                dataFileMetaData.UpdateAvailableTime = GetDataFileUpdateAvailableTime();
                dataFileMetaData.TempDataFilePath = GetDataFileTempPath();
            }
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", 
            "CA2000:Dispose objects before losing scope", 
            Justification = "The created instances are used and disposed " +
            "by the parent objects")]
        private IEnumerable<IFiftyOneAspectPropertyMetaData> GetMetricProperties()
        {
            var dataFileList = new List<string>() { "Lite", "Premium", "Enterprise", "TAC", "CloudFree" };
            yield return new FiftyOneAspectPropertyMetaDataHash(
                this,
                "MatchedNodes",
                typeof(int),
                "Device Metrics",
                dataFileList,
                true,
                _deviceMetricsComponent,
                new ValueMetaDataDefault("0"),
                Enumerable.Empty<ValueMetaDataDefault>(),
                "Indicates the number of hash nodes matched within the evidence.");
            yield return new FiftyOneAspectPropertyMetaDataHash(
                this,
                "Difference",
                typeof(int),
                "Device Metrics",
                dataFileList,
                true,
                _deviceMetricsComponent,
                new ValueMetaDataDefault("0"),
                Enumerable.Empty<ValueMetaDataDefault>(),
                "Used when detection method is not Exact or None. This is an integer value and the larger the value the less confident the detector is in this result.");
            yield return new FiftyOneAspectPropertyMetaDataHash(
                this,
                "Drift",
                typeof(int),
                "Device Metrics",
                dataFileList,
                true,
                _deviceMetricsComponent,
                new ValueMetaDataDefault("0"),
                Enumerable.Empty<ValueMetaDataDefault>(),
                "Total difference in character positions where the substrings hashes were found away from where they were expected.");
            yield return new FiftyOneAspectPropertyMetaDataHash(
                this,
                "DeviceId",
                typeof(string),
                "Device Metrics",
                dataFileList,
                true,
                _deviceMetricsComponent,
                new ValueMetaDataDefault("0-0-0-0"),
                Enumerable.Empty<ValueMetaDataDefault>(),
                "Consists of four components separated by a hyphen symbol: Hardware-Platform-Browser-IsCrawler where each Component represents an ID of the corresponding Profile.");
            yield return new FiftyOneAspectPropertyMetaDataHash(
                this,
                "UserAgents",
                typeof(IReadOnlyList<string>),
                "Device Metrics",
                dataFileList,
                true,
                _deviceMetricsComponent,
                new ValueMetaDataDefault("n/a"),
                Enumerable.Empty<ValueMetaDataDefault>(),
                "The matched User-Agents.");
            yield return new FiftyOneAspectPropertyMetaDataHash(
                this,
                "Iterations",
                typeof(int),
                "Device Metrics",
                dataFileList,
                true,
                _deviceMetricsComponent,
                new ValueMetaDataDefault("0"),
                Enumerable.Empty<ValueMetaDataDefault>(),
                "The number of iterations carried out in order to find a match. This is the number of nodes in the graph which have been visited.");
            yield return new FiftyOneAspectPropertyMetaDataHash(
                this,
                "Method",
                typeof(string),
                "Device Metrics",
                dataFileList,
                true,
                _deviceMetricsComponent,
                new ValueMetaDataDefault("NONE"),
                new List<ValueMetaDataDefault>()
                {
                    new ValueMetaDataDefault("NONE"),
                    new ValueMetaDataDefault("PERFORMANCE"),
                    new ValueMetaDataDefault("COMBINED"),
                    new ValueMetaDataDefault("PREDICTIVE")
                },
                "The method used to determine the match result.");
        }

        /// <summary>
        /// Retrieves and returns the 'PublishedDate' from the datafile 
        /// associated with the engine.
        /// </summary>
        /// <returns></returns>
        private DateTime GetDataFilePublishedDate()
        {
            if (_engine != null)
            {
                using (var value = _engine.getPublishedTime())
                {
                    return new DateTime(
                        value.getYear(),
                        value.getMonth(),
                        value.getDay(),
                        0,
                        0,
                        0,
                        DateTimeKind.Utc);
                }
            }
            return new DateTime();
        }

        /// <summary>
        /// Read the published date from the header of a data file without
        /// loading it. The data update service loads a watched or downloaded
        /// file only when this date is later than that of the loaded data.
        /// </summary>
        /// <param name="dataFileIdentifier">
        /// The identifier of the data file the file is for.
        /// This engine only uses one file so this parameter is ignored.
        /// </param>
        /// <param name="filePath">
        /// The path of the file to read.
        /// </param>
        /// <returns>
        /// The start of the published date, in UTC, as
        /// <see cref="GetDataFilePublishedDate"/> gives for the loaded data.
        /// </returns>
        /// <exception cref="ApplicationException">
        /// The file is missing, is not a data file this engine reads, or its
        /// header has no valid published date.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// The native library is from an earlier release and has no function
        /// that reads the date.
        /// </exception>
        DateTime IDataFilePublishedDateEngine.GetDataFilePublishedDate(
            string dataFileIdentifier,
            string filePath) => ReadPublishedDate(filePath);

        /// <summary>
        /// Read the published date from the header of a data file, for the
        /// engine and for its builder, which has no engine to ask yet.
        /// </summary>
        internal static DateTime ReadPublishedDate(string filePath) =>
            ReadPublishedDate(filePath, EngineHashSwig.getPublishedTimeFromFile);

        /// <summary>
        /// Read the published date with the native function given.
        /// </summary>
        internal static DateTime ReadPublishedDate(
            string filePath,
            Func<string, Date> read)
        {
            try
            {
                using (var value = read(filePath))
                {
                    return new DateTime(
                        value.getYear(),
                        value.getMonth(),
                        value.getDay(),
                        0,
                        0,
                        0,
                        DateTimeKind.Utc);
                }
            }
            catch (EntryPointNotFoundException ex)
            {
                throw new InvalidOperationException(
                    "The native library of the on-premise engine cannot " +
                    "read the published date of a data file, because it is " +
                    "from an earlier release than this assembly. Deploy the " +
                    "native library from the same package version.", ex);
            }
        }

        /// <summary>
        /// Retrieves and returns the next available update time from the 
        /// datafile associated with the engine.
        /// </summary>
        /// <returns></returns>
        private DateTime GetDataFileUpdateAvailableTime()
        {
            if (_engine != null)
            {
                using (var value = _engine.getUpdateAvailableTime())
                {
                    return new DateTime(
                        value.getYear(),
                        value.getMonth(),
                        value.getDay(),
                        12,
                        _rng.Next(0, 60),
                        0,
                        DateTimeKind.Utc);
                }
            }
            return new DateTime();
        }
        /// <summary>
        /// Gets the datafile's temporary file path.
        /// </summary>
        /// <returns></returns>
        private string GetDataFileTempPath()
        {
            return _engine?.getDataFileTempPath();
        }

        /// <summary>
        /// Get the value to use for the 'Type' parameter when calling
        /// the 51Degrees Distributor service to check for a newer 
        /// data file.
        /// </summary>
        /// <param name="identifier">
        /// The identifier of the data file to get the type for.
        /// This engine only uses one file so this parameter is ignored.
        /// </param>
        /// <returns>
        /// A string
        /// </returns>
        public override string GetDataDownloadType(string identifier)
        {
            return _engine.getType();
        }
    }
}
