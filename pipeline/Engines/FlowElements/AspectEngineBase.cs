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
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Caching;
using FiftyOne.Pipeline.Engines.Configuration;
using FiftyOne.Pipeline.Engines.Data;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.Engines.FlowElements
{
    /// <summary>
    /// Base class for 51Degrees aspect engines. 
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/conceptual-overview.md#aspect-engine">Specification</see>
    /// </summary>
    /// <typeparam name="T">
    /// The type of data that the engine will return. Must implement 
    /// <see cref="IAspectData"/>.
    /// </typeparam>
    /// <typeparam name="TMeta">
    /// The type of meta data that the flow element will supply 
    /// about the properties it populates.
    /// </typeparam>
    public abstract class AspectEngineBase<T, TMeta> : 
        FlowElementBase<T, TMeta>, IAspectEngine<T, TMeta>,
        ISharesElementData
        where T : IAspectData
        where TMeta : IAspectPropertyMetaData
    {
        /// <summary>
        /// The results cache to be used to store results against
        /// relevant evidence values.
        /// </summary>
        private IFlowCache _cache;
        private bool _cacheHitOrMiss;

        /// <summary>
        /// True from when the engine is given a cache that could give one
        /// Element Data instance to more than one request. It stays true,
        /// as results from that cache can still be in use after another
        /// takes its place.
        /// </summary>
        private volatile bool _hasSharedCache;

        /// <summary>
        /// Whether the engine's override of Process could do the same, which
        /// is looked up once.
        /// </summary>
        private readonly Lazy<bool> _processShares;

        /// <summary>
        /// <see cref="FlowElementBase{T, TMeta}.CreateElementData"/> as the
        /// delegate that GetOrAdd takes, made once rather than for every
        /// request.
        /// </summary>
        private readonly Func<IPipeline, T> _createElementData;

        /// <summary>
        /// The list <see cref="FlowElementBase{T, TMeta}.Properties"/> last
        /// returned, and the read only projection of it that
        /// <see cref="IAspectEngine.Properties"/> returns. Held as one
        /// object so a reader on another thread never sees a projection
        /// paired with the wrong list.
        /// </summary>
        private Tuple<IList<TMeta>, IList<IAspectPropertyMetaData>>
            _propertiesProjection;

        /// <summary>
        /// The tier to which the current data source belongs.
        /// For 51Degrees this will usually be one of:
        /// Lite
        /// Premium
        /// Enterprise
        /// </summary>
        public abstract string DataSourceTier { get; }

        /// <summary>
        /// The lazy loading configuration to use.
        /// </summary>
        public LazyLoadingConfiguration LazyLoadingConfiguration { get; private set; }

        /// <summary>
        /// Provide an implementation for the non-generic,
        /// aspect-specific version of the meta-data property.
        /// </summary>
        /// <remarks>
        /// Every caller gets the same read only list until
        /// <see cref="FlowElementBase{T, TMeta}.Properties"/> returns a
        /// different list, so the projection is not made again for every
        /// request.
        /// </remarks>
        IList<IAspectPropertyMetaData> IAspectEngine.Properties
        {
            get
            {
                var source = Properties;
                var cached = Volatile.Read(ref _propertiesProjection);
                if (cached == null ||
                    ReferenceEquals(cached.Item1, source) == false)
                {
                    cached = Tuple.Create<IList<TMeta>,
                        IList<IAspectPropertyMetaData>>(
                        source,
                        source.Cast<IAspectPropertyMetaData>()
                            .ToList()
                            .AsReadOnly());
                    Volatile.Write(ref _propertiesProjection, cached);
                }
                return cached.Item2;
            }
        }

        /// <summary>
        /// Provide an implementation for the non-generic, 
        /// aspect-specific version of the meta-data property.
        /// </summary>
        public virtual bool HasLoadedProperties { get { return true; } }

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="logger">
        /// The logger to use
        /// </param>
        /// <param name="aspectDataFactory">
        /// The factory function to use when the engine creates an
        /// <see cref="AspectDataBase"/> instance.
        /// </param>
        public AspectEngineBase(
            ILogger<AspectEngineBase<T, TMeta>> logger,
            Func<IPipeline, FlowElementBase<T, TMeta>, T> aspectDataFactory)
            : base(logger, aspectDataFactory)
        {
            _createElementData = CreateElementData;
            _processShares = new Lazy<bool>(ProcessShares);
        }

        /// <summary>
        /// Set the results cache.
        /// This is used to store the results of queries against the evidence
        /// that was provided.
        /// If the same evidence is provided again then the cached response
        /// is returned without needing to call the engine itself.
        /// </summary>
        /// <param name="cache">
        /// The cache.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the parameter is null
        /// </exception>
        public virtual void SetCache(IFlowCache cache)
        {
            if (cache == null)
            {
                throw new ArgumentNullException(nameof(cache));
            }
            if (cache is ICopyingFlowCache == false)
            {
                _hasSharedCache = true;
            }
            _cache = cache;
            _cache.FlowElement = this;
        }

        /// <summary>
        /// True where an engine that overrides
        /// <see cref="FlowElementBase{T, TMeta}.Process(IFlowData)"/> gives
        /// each request Element Data of its own, so the override is not
        /// treated as a results cache. It counts only for the override
        /// declared in the same class or one it derives from, so a subclass
        /// that overrides Process again says so again.
        /// </summary>
        protected virtual bool ProcessGivesEachRequestItsOwnData => false;

        /// <summary>
        /// Whether this engine could give one Element Data instance to more
        /// than one request: it has had a cache that does not give each
        /// request a copy, or it overrides
        /// <see cref="FlowElementBase{T, TMeta}.Process(IFlowData)"/> and
        /// does not say that the override gives each request its own.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/fbed089ddd8f5c0be09e52ff87109333ffb5b5ff/pipeline-specification/features/caching.md?plain=1#L132-L146">Specification</see>
        /// </summary>
        bool ISharesElementData.SharesElementData =>
            _hasSharedCache || _processShares.Value;

        private bool ProcessShares()
        {
            var process = GetType().GetMethod(
                nameof(Process), new[] { typeof(IFlowData) });
            if (process == null ||
                process.DeclaringType == process.GetBaseDefinition().DeclaringType)
            {
                return false;
            }
            // The answer is read from the class that declares it, which has
            // to be the class of the Process override or below it.
            var answer = GetType().GetProperty(
                nameof(ProcessGivesEachRequestItsOwnData),
                BindingFlags.Instance | BindingFlags.NonPublic)?.GetMethod;
            var answered = answer != null &&
                (answer.DeclaringType == process.DeclaringType ||
                    answer.DeclaringType.IsSubclassOf(process.DeclaringType));
            return answered == false || ProcessGivesEachRequestItsOwnData == false;
        }

        /// <summary>
        /// Set the engine to flag when a cache hit occurs by setting a field 
        /// on the cached aspect data.
        /// </summary>
        /// <param name="cacheHitOrMiss">
        /// Whether to flag cache hits or not.
        /// </param>
        public virtual void SetCacheHitOrMiss(bool cacheHitOrMiss)
        {
            _cacheHitOrMiss = cacheHitOrMiss;
        }

        /// <summary>
        /// Configure lazy loading of results.
        /// </summary>
        /// <param name="configuration">
        /// The configuration to use.
        /// </param>
        /// <returns>
        /// This engine builder instance.
        /// </returns>
        public virtual void SetLazyLoading(LazyLoadingConfiguration configuration)
        {
            LazyLoadingConfiguration = configuration;
        }

        /// <summary>
        /// Extending classes must implement this method.
        /// It should perform the required processing and update the 
        /// specified aspect data instance.
        /// </summary>
        /// <param name="data">
        /// The <see cref="IFlowData"/> instance that provides the evidence.
        /// </param>
        /// <param name="aspectData">
        /// The <see cref="IAspectData"/> instance to populate with the 
        /// results of processing.
        /// </param>
        protected abstract void ProcessEngine(IFlowData data, T aspectData);

        /// <summary>
        /// Implementation of method from the base class 
        /// <see cref="FlowElementBase{T, TMeta}"/>.
        /// This exists to centralize the results caching logic.
        /// </summary>
        /// <param name="data">
        /// The <see cref="IFlowData"/> instance that provides the evidence 
        /// and holds the result.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the parameter is null
        /// </exception>
        protected sealed override void ProcessInternal(IFlowData data)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }
            ProcessWithCache(data);
        }

        /// <summary>
        /// Whether a result may be stored in the results cache and served
        /// from it. A result that holds a value created for the one request
        /// that asked for it must not be, because a later request with the
        /// same Evidence would receive that value. The default is true.
        /// With lazy loading this runs inside the processing task, so an
        /// override must read the result without waiting for lazy loading,
        /// for example with <c>TryGet</c>, or it waits for the task it runs
        /// in.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/287d773def38f75d3dbb8ea544de197124d45462/pipeline-specification/features/caching.md#values-created-for-one-request">Specification</see>
        /// </summary>
        /// <param name="aspectData">
        /// The result of processing, or a result found in the cache.
        /// </param>
        /// <returns>True if the result may be cached.</returns>
        protected virtual bool CanCache(T aspectData)
        {
            return true;
        }

        /// <summary>
        /// Add the result of processing to the cache, if there is a cache and
        /// the result may be cached.
        /// </summary>
        private void AddToCache(IFlowData data)
        {
            if (_cache != null)
            {
                var result = data.GetFromElement(this);
                if (CanCache(result))
                {
                    _cache.Put(data, result);
                }
            }
        }

        /// <summary>
        /// If lazy loading is configured then create a task to do the
        /// processing and assign the task to the aspect data property. The
        /// data is checked first, so no task starts for data that cannot
        /// hold one. Whether the result is cached is decided in the task,
        /// once processing has finished, so that Process still returns at
        /// once. The task can add errors while the Pipeline goes on, so the
        /// Flow Data adds them under a lock until it ends.
        /// This is a method of its own so that the closure the task needs
        /// is only created when lazy loading is configured, rather than on
        /// every call to <see cref="ProcessWithCache"/>.
        /// </summary>
        private void ProcessLazily(IFlowData data, T aspectData)
        {
            var aspectDataInternal = Internal(aspectData);
            var flowData = data as FlowData;
            flowData?.BackgroundTaskStarted();
            var task = Task.Run(() =>
            {
                try
                {
                    ProcessEngine(data, aspectData);
                    AddToCache(data);
                }
                finally
                {
                    flowData?.BackgroundTaskFinished();
                }
            });
            aspectDataInternal.AddProcessTask(task);
        }

        /// <summary>
        /// Private method that checks if the result is already in the cache
        /// or not.
        /// If it is then the result is added to 'data', if not then 
        /// <see cref="ProcessEngine(IFlowData, T)"/> is called to do so.
        /// </summary>
        /// <param name="data">
        /// The <see cref="IFlowData"/> instance that provides the evidence 
        /// and holds the result.
        /// </param>
        private void ProcessWithCache(IFlowData data)
        {
            T cacheResult = default(T);

            // If there is a cache then check if the result
            // is already in there.
            if (_cache != null)
            {
                try
                {
                    cacheResult = (T)_cache[data];
                }
                catch (InvalidCastException) { }
                // A result that must not be served from the cache is
                // processed again.
                if (cacheResult != null && CanCache(cacheResult) == false)
                {
                    cacheResult = default(T);
                }
            }
            // If we don't have a result from the cache then 
            // run through the normal processing.
            if (cacheResult == null)
            {
                // If the flow data already contains an entry for this
                // element's key then use it. Otherwise, create a new
                // aspect data instance and add it to the flow data.
                T aspectData =
                    data.GetOrAdd(ElementDataKeyTyped, _createElementData);
                if (aspectData.Engines.Contains(this) == false)
                {
                    Internal(aspectData).AddEngine(this);
                }

                // Start the engine processing
                if (LazyLoadingConfiguration != null)
                {
                    ProcessLazily(data, aspectData);
                }
                else
                {
                    // If not lazy loading, just start processing.
                    ProcessEngine(data, aspectData);
                    AddToCache(data);
                }
            }
            else
            {
                AddCachedResult(data, cacheResult);
            }
        }

        /// <summary>
        /// Adds a result from the cache to the flow data. This is a method of
        /// its own so that the closure it needs is only created on a cache
        /// hit, rather than on every call to <see cref="ProcessWithCache"/>.
        /// </summary>
        private void AddCachedResult(IFlowData data, T cacheResult)
        {
            // If this aspect engine is configured to record cache hits,
            // set the cache hit value on the cached aspect data.
            if (_cacheHitOrMiss)
            {
                Internal(cacheResult).SetCacheHit();
            }

            // We have a result from the cache so add it 
            // into the flow data.
            data.GetOrAdd(ElementDataKeyTyped, (f) =>
            {
                return cacheResult;
            });
        }

        /// <summary>
        /// The members of the aspect data that this engine writes besides
        /// its values, which every <see cref="AspectDataBase"/> has.
        /// </summary>
        /// <exception cref="PipelineException">
        /// Thrown, naming the data's type, when the data does not derive
        /// from <see cref="AspectDataBase"/>. Going on without them would
        /// let lazy loading read values before processing had finished.
        /// </exception>
        private IAspectDataInternal Internal(T aspectData)
        {
            if (aspectData is IAspectDataInternal result)
            {
                return result;
            }
            throw new PipelineException(string.Format(
                CultureInfo.InvariantCulture,
                "The engine '{0}' cannot process aspect data of type " +
                "'{1}', because the data does not derive from '{2}'.",
                GetType().Name,
                aspectData == null ? "null" : aspectData.GetType().FullName,
                nameof(AspectDataBase)));
        }

        /// <summary>
        /// Called by the base class when this instance is disposed.
        /// </summary>
        protected override void ManagedResourcesCleanup()
        {
            // If there is a cache then ensure it and it's contents are
            // disposed of correctly.
            if (_cache != null)
            {
                _cache.Dispose();
            }
        }
    }
}
