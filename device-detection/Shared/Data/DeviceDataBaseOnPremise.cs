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

using FiftyOne.Pipeline.Core.Data.Types;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using FiftyOne.Pipeline.Engines.Services;
using Microsoft.Extensions.Logging;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FiftyOne.DeviceDetection.Shared.Data
{
    /// <summary>
    /// Resolves, once per closed generic type <typeparamref name="T"/>, the inner
    /// value type that <typeparamref name="T"/> wraps
    /// (e.g. <c>IAspectPropertyValue&lt;bool&gt;</c> -&gt; <c>bool</c>). The result
    /// is stored in a per-<typeparamref name="T"/> static field, so typed property
    /// getters avoid both a per-read dictionary lookup and the array allocation of
    /// <see cref="Type.GenericTypeArguments"/>. A <see langword="null"/> value means
    /// <typeparamref name="T"/> is <see cref="object"/> (untyped access) and the
    /// inner type must instead be resolved from the property name.
    /// </summary>
    internal static class InnerTypeCache<T>
    {
        public static readonly Type Value =
            typeof(T) == typeof(object) ? null : typeof(T).GenericTypeArguments[0];
    }

    /// <summary>
    /// Base class used for all 51Degrees on-premise device data.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/device-detection-specification/data-model.md">Specification</see>
    /// </summary>
    public abstract class DeviceDataBaseOnPremise<TResult> : DeviceDataBase,
        IProvidesValuesAsString
        where TResult : IDisposable
    {
        /// <summary>
        /// This inner class manages the lifetime and access to the 
        /// swig result sets.
        /// </summary>
        protected class ResultsManager : IDisposable
        {
            private object _resultsListLock = new object();
            private List<TResult> _resultsList = new List<TResult>();

            private bool _disposed = false;
            private object _disposeLock = new object();

            /// <summary>
            /// Get the list of result objects.
            /// After this property accessed, the <see cref="AddResult(TResult)"/>
            /// method will throw an error if it is called.
            /// </summary>
            /// <exception cref="ObjectDisposedException">
            /// Thrown if the results have been freed.
            /// </exception>
            public IReadOnlyList<TResult> ResultsList
            {
                get
                {
                    lock (_resultsListLock)
                    {
                        ResultsAccessed = true;
                        return GetResults();
                    }
                }
            }

            /// <summary>
            /// Check if there are results objects available.
            /// </summary>
            /// <returns>
            /// True if there are results objects available.
            /// </returns>
            /// <exception cref="ObjectDisposedException">
            /// Thrown if the results have been freed.
            /// </exception>
            public bool HasResults()
            {
                return GetResults().Count > 0;
            }

            private List<TResult> GetResults()
            {
                return _resultsList ?? throw new ObjectDisposedException(
                    GetType().Name,
                    Messages.ExceptionResultsDisposed);
            }

            /// <summary>
            /// Add the specified result object to the list of results.
            /// </summary>
            /// <param name="result">
            /// The result object to add to the list.
            /// </param>
            /// <exception cref="PipelineException">
            /// Thrown if the <see cref="ResultsList"/> property for
            /// this instance has already been accessed.
            /// </exception>
            /// <exception cref="ObjectDisposedException">
            /// Thrown if the results have been freed, after freeing the
            /// result.
            /// </exception>
            public void AddResult(TResult result)
            {
                lock (_resultsListLock)
                {
                    if (_resultsList == null)
                    {
                        // Processing that finishes after the results were
                        // freed has nowhere to put its result, so it is
                        // freed too.
                        if (result != null)
                        {
                            result.Dispose();
                        }
                        throw new ObjectDisposedException(
                            GetType().Name,
                            Messages.ExceptionResultsDisposed);
                    }
                    if (ResultsAccessed == true)
                    {
                        throw new PipelineException(
                            Messages.ExceptionCannotUpdateResults);
                    }

                    _resultsList.Add(result);
                }
            }

            /// <summary>
            /// True if the <see cref="ResultsList"/> property for 
            /// this instance has been accessed. False is not.
            /// </summary>
            public bool ResultsAccessed { get; private set; } = false;

            #region IDisposable Support
            /// <summary>
            /// Dispose
            /// </summary>
            /// <param name="disposing">
            /// False if called from the finalizer
            /// </param>
            protected virtual void Dispose(bool disposing)
            {
                if (_disposed == false)
                {
                    lock (_disposeLock)
                    {
                        if (_disposed == false)
                        {
                            _disposed = true;

                            if (disposing)
                            {
                                // Dispose managed objects.
                            }

                            lock (_resultsListLock)
                            {
                                // Cleanup all unmanaged resources.
                                foreach (var results in _resultsList)
                                {
                                    if (results != null)
                                    {
                                        results.Dispose();
                                    }
                                }
                                _resultsList = null;
                            }
                        }
                    }
                }
            }

            /// <summary>
            /// Finalizer
            /// </summary>
            ~ResultsManager()
            {
                // Do not change this code. Put cleanup code in Dispose(bool disposing) above.
                Dispose(false);
            }

            /// <summary>
            /// Dispose
            /// </summary>
            public void Dispose()
            {
                // Do not change this code. Put cleanup code in Dispose(bool disposing) above.
                Dispose(true);
                GC.SuppressFinalize(this);
            }
            #endregion
        }

        #region Private Properties

        private object _dataLock = new object();
        private object _getLock = new object();

        // The names of the properties set on this data from outside it, as
        // an element that replaces one of the engine's values sets one, or
        // null until one is. Guarded by _dataLock.
        private HashSet<string> _setFromOutside;

        // True whilst AsDictionary copies the results into the dictionary,
        // so those writes are not taken for values set from outside.
        // Guarded by _dataLock.
        private bool _populating = false;

        /// <summary>
        /// The lock held for each read of the native results, so that only
        /// one thread at a time reads from them. A derived class holds it
        /// for any read of the results it makes itself.
        /// </summary>
        protected object ResultsLock => _getLock;

        private bool _dictionaryPopulated = false;

        /// <summary>
        /// A <see cref="ResultsManager"/> instance, which can be used
        /// to add new results objects and access those that have been
        /// added so far.
        /// Once results are accessed, new ones cannot be added.
        /// </summary>
        protected ResultsManager Results { get; private set; } = new ResultsManager();

        #endregion

        #region Constructor
        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="logger">
        /// The logger for this instance to use.
        /// </param>
        /// <param name="pipeline">
        /// The Pipeline this data instance has been created by.
        /// </param>
        /// <param name="engine">
        /// The engine this data instance has been created by.
        /// </param>
        /// <param name="missingPropertyService">
        /// The missing property service to use when a requested property
        /// does not exist.
        /// </param>
        protected DeviceDataBaseOnPremise(
            ILogger<AspectDataBase> logger,
            IPipeline pipeline,
            IAspectEngine engine,
            IMissingPropertyService missingPropertyService)
            : base(logger, pipeline, engine, missingPropertyService)
        {
        }

        #endregion

        #region Abstract Methods
        /// <summary>
        /// Check if a specified property is available in the results.
        /// </summary>
        /// <param name="propertyName">
        /// The name of the property to check.
        /// </param>
        /// <returns>
        /// True if the property is available. False if not.
        /// </returns>
        protected abstract bool PropertyIsAvailable(string propertyName);

        /// <summary>
        /// Get the values this instance has for the specified property.
        /// </summary>
        /// <param name="propertyName">
        /// The name of the property to get values for.
        /// </param>
        /// <returns>
        /// A list of <see cref="string"/> values wrapped in a 
        /// <see cref="IAspectPropertyValue"/> instance.
        /// </returns>
        public abstract IAspectPropertyValue<IReadOnlyList<string>> GetValues(string propertyName);

        /// <summary>
        /// Get the string value this instance has for the specified property.
        /// </summary>
        /// <param name="propertyName">
        /// The name of the property to get value for.
        /// </param>
        /// <returns>
        /// A <see cref="string"/> wrapped in a 
        /// <see cref="IAspectPropertyValue"/> instance.
        /// </returns>
        protected abstract IAspectPropertyValue<string> GetValueAsString(string propertyName);

        /// <summary>
        /// Get the integer value this instance has for the specified property.
        /// </summary>
        /// <param name="propertyName">
        /// The name of the property to get value for.
        /// </param>
        /// <returns>
        /// An <see cref="int"/> wrapped in a 
        /// <see cref="IAspectPropertyValue"/> instance.
        /// </returns>
        protected abstract IAspectPropertyValue<int> GetValueAsInteger(string propertyName);

        /// <summary>
        /// Get the boolean value this instance has for the specified property.
        /// </summary>
        /// <param name="propertyName">
        /// The name of the property to get value for.
        /// </param>
        /// <returns>
        /// A <see cref="bool"/> wrapped in a 
        /// <see cref="IAspectPropertyValue"/> instance.
        /// </returns>
        protected abstract IAspectPropertyValue<bool> GetValueAsBool(string propertyName);

        /// <summary>
        /// Get the numeric double value this instance has for the specified 
        /// property.
        /// </summary>
        /// <param name="propertyName">
        /// The name of the property to get value for.
        /// </param>
        /// <returns>
        /// A <see cref="double"/> wrapped in a 
        /// <see cref="IAspectPropertyValue"/> instance.
        /// </returns>
        protected abstract IAspectPropertyValue<double> GetValueAsDouble(string propertyName);

        /// <summary>
        /// Get the value this instance has for the specified property as
        /// a <see cref="JavaScript"/> object.
        /// </summary>
        /// <param name="propertyName">
        /// The name of the property to get value for.
        /// </param>
        /// <returns>
        /// A <see cref="JavaScript"/> value wrapped in a 
        /// <see cref="IAspectPropertyValue"/> instance.
        /// </returns>
        protected abstract IAspectPropertyValue<JavaScript> GetValueAsJavaScript(string propertyName);

        #endregion

        #region IProvidesValuesAsString
        /// <summary>
        /// Get the string value this instance has for the specified
        /// property.
        /// </summary>
        /// <remarks>
        /// The typed accessors have to answer in the type the property
        /// declares, so a stored value that is not one of that type's
        /// values has to become something. A Bool property storing
        /// "Unknown" answers False, and the caller cannot tell that from
        /// a stored "False". This is implemented explicitly so that the
        /// stored string becomes reachable from outside the class whilst
        /// <see cref="GetValueAsString(string)"/> keeps the signature and
        /// the visibility it has always had, which means nothing that
        /// derives from this class has to change.
        /// <para>
        /// A value set on this data from outside, as an element that
        /// replaces one of the engine's values sets one, is what the
        /// indexer answers, so it is what this answers too, written as the
        /// results write a stored value.
        /// </para>
        /// </remarks>
        /// <param name="propertyName">
        /// The name of the property to get value for.
        /// </param>
        /// <returns>
        /// A <see cref="string"/> wrapped in a
        /// <see cref="IAspectPropertyValue"/> instance.
        /// </returns>
        IAspectPropertyValue<string> IProvidesValuesAsString.GetValueAsString(
            string propertyName)
        {
            lock (_dataLock)
            {
                if (_setFromOutside != null &&
                    _setFromOutside.Contains(propertyName) &&
                    base.TryGetValue(propertyName, out object value))
                {
                    return AsStoredString(value);
                }
            }

            // A read of the native results, so under the same lock as every
            // other read of them.
            lock (_getLock)
            {
                return GetValueAsString(propertyName);
            }
        }

        /// <summary>
        /// A value set from outside written as the results write a stored
        /// value. Text is unchanged, a boolean is "True" or "False", a
        /// number is in the invariant culture and the values of a list are
        /// joined by "|".
        /// </summary>
        private static IAspectPropertyValue<string> AsStoredString(
            object value)
        {
            if (value is IAspectPropertyValue aspect)
            {
                if (aspect.HasValue == false)
                {
                    return new AspectPropertyValue<string>
                    {
                        NoValueMessage = aspect.NoValueMessage
                    };
                }
                value = aspect.Value;
            }
            if (value == null)
            {
                return new AspectPropertyValue<string>();
            }
            if (value is string text)
            {
                return new AspectPropertyValue<string>(text);
            }
            if (value is IEnumerable list)
            {
                return new AspectPropertyValue<string>(string.Join(
                    "|",
                    list.Cast<object>().Select(i => Convert.ToString(
                        i, CultureInfo.InvariantCulture))));
            }
            return new AspectPropertyValue<string>(
                Convert.ToString(value, CultureInfo.InvariantCulture));
        }

        #endregion

        #region Overrides
        /// <summary>
        /// Get or set the value of a property. A value set here, as an
        /// element that replaces one of the engine's values sets one, is
        /// answered ahead of the results by every accessor, the stored
        /// string included. The copy this data's own AsDictionary writes
        /// through this setter is not counted as set here, so the stored
        /// string still answers for it.
        /// </summary>
        /// <param name="key">
        /// The name of the property.
        /// </param>
        /// <returns>
        /// The value of the property.
        /// </returns>
        public override object this[string key]
        {
            get
            {
                return base[key];
            }
            set
            {
                lock (_dataLock)
                {
                    base[key] = value;
                    if (_populating == false)
                    {
                        if (_setFromOutside == null)
                        {
                            _setFromOutside = new HashSet<string>(
                                StringComparer.OrdinalIgnoreCase);
                        }
                        _setFromOutside.Add(key);
                    }
                }
            }
        }

        /// <summary>
        /// By default, the base dictionary will not be populated as
        /// doing so is a fairly expensive operation.
        /// Instead, we override the AsDictionary method to populate
        /// the dictionary on-demand.
        /// </summary>
        /// <returns></returns>
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", 
            "CA1308:Normalize strings to uppercase", 
            Justification = "Pipeline specification is for keys to be lower-case.")]
        public override IReadOnlyDictionary<string, object> AsDictionary()
        {
            if (_dictionaryPopulated == false)
            {
                lock(_dataLock)
                {
                    if (_dictionaryPopulated == false)
                    {
                        var dict = new Dictionary<string, object>(
                            StringComparer.InvariantCultureIgnoreCase);
                        foreach(var property in
                            Pipeline
                            .ElementAvailableProperties[Engines[0].ElementDataKey]
                            .Values)
                        {
                            if (property.Type == typeof(string))
                            {
                                dict[property.Name.ToLowerInvariant()] =
                                    GetAs<AspectPropertyValue<string>>(property.Name);
                            }
                            else if (property.Type == typeof(double))
                            {
                                dict[property.Name.ToLowerInvariant()] =
                                    GetAs<AspectPropertyValue<double>>(property.Name);
                            }
                            else if (property.Type == typeof(int))
                            {
                                dict[property.Name.ToLowerInvariant()] =
                                    GetAs<AspectPropertyValue<int>>(property.Name);
                            }
                            else if (property.Type == typeof(bool))
                            {
                                dict[property.Name.ToLowerInvariant()] =
                                    GetAs<AspectPropertyValue<bool>>(property.Name);
                            }
                            else if (property.Type == typeof(IReadOnlyList<string>))
                            {
                                dict[property.Name.ToLowerInvariant()] =
                                    GetAs<AspectPropertyValue<IReadOnlyList<string>>>(property.Name);
                            }
                            else if (property.Type == typeof(JavaScript))
                            {
                                dict[property.Name.ToLowerInvariant()] =
                                    GetAs<AspectPropertyValue<JavaScript>>(property.Name);
                            }
                            else
                            {
                                throw new Exception($"Unknown property type in " +
                                    $"data file. Property {property.Name} has " +
                                    $"type {property.Type.Name}");
                            }
                        };
                        _populating = true;
                        try
                        {
                            PopulateFrom(dict);
                        }
                        finally
                        {
                            _populating = false;
                        }
                        _dictionaryPopulated = true;
                    }
                }
            }
            // Now that the base dictionary has been populated, 
            // we can return it.
            return base.AsDictionary();
        }
        
        /// <summary>
        /// Get the <see cref="Type"/> for the specified property
        /// This is based on the meta-data that is supplied by the engine.
        /// </summary>
        /// <param name="propertyName">
        /// The name of the property to get the type of.
        /// </param>
        /// <returns>
        /// The <see cref="Type"/> instance for the requested property.
        /// </returns>
        protected Type GetPropertyType(string propertyName)
        {
            Type type = typeof(object);
            var properties = Pipeline
                .ElementAvailableProperties[Engines[0].ElementDataKey];
            if (properties != null)
            {
                var property = properties[propertyName];
                if (property != null)
                {
                    type = property.Type;
                }
            }
            return type;
        }

        private static ConcurrentDictionary<string, Type> _innerTypes = new ConcurrentDictionary<string, Type>();
        private Type GetInnerType<T>(string propertyName)
        {
            // For a concrete requested type (e.g. IAspectPropertyValue<bool>) the
            // inner value type depends only on T, so it is resolved once per closed
            // generic T (see InnerTypeCache) - no per-read dictionary lookup and no
            // GenericTypeArguments array allocation. Only untyped access
            // (T == object, via the string indexer) needs the property name, and
            // that path keeps the original name-keyed cache.
            Type inner = InnerTypeCache<T>.Value;
            if (inner != null)
            {
                return inner;
            }
            return _innerTypes.GetOrAdd(propertyName, key => GetPropertyType(key));
        }

        /// <summary>
        /// Try to get the value for the specified key.
        /// This overrides the base implementation to get values using
        /// the abstract methods on this class rather than using the
        /// dictionary-based storage mechanism from the base-class.
        /// </summary>
        /// <typeparam name="T">
        /// The expected type of the resulting value.
        /// </typeparam>
        /// <param name="key">
        /// The key to use to retrieve the value.
        /// </param>
        /// <param name="value">
        /// Out parameter that will be populated with the value.
        /// </param>
        /// <returns>
        /// True if that value was retrieved successfully. False if not.
        /// </returns>
        /// <exception cref="PipelineException">
        /// Thrown if the value was not of the expected type.
        /// </exception>
        protected override bool TryGetValue<T>(string key, out T value)
        {
            value = default(T);
            if (_dictionaryPopulated == true)
            {
                // If the complete set of values has been populated 
                // then we can use the base implementation to get 
                // the value from the dictionary.
                return base.TryGetValue(key, out value);
            }
            // Check if the value has been set directly in the dictionary
            // (e.g. by a post-processing flow element).
            if (base.TryGetValue(key, out value))
            {
                return true;
            }
            if (Results.HasResults())
            {
                // If the complete set of values has not been populated 
                // then we don't want to retrieve values for all 
                // properties so just get the one we want.
                bool result = PropertyIsAvailable(key);
                if (result)
                {
                    Type innerType = GetInnerType<T>(key);
                    lock (_getLock)
                    {
                        object obj = null;
                        if (innerType == typeof(string))
                        {
                            obj = GetValueAsString(key);
                        }
                        else if (innerType == typeof(double))
                        {
                            obj = GetValueAsDouble(key);
                        }
                        else if (innerType == typeof(int))
                        {
                            obj = GetValueAsInteger(key);
                        }
                        else if (innerType == typeof(bool))
                        {
                            obj = GetValueAsBool(key);
                        }
                        else if (innerType == typeof(IReadOnlyList<string>))
                        {
                            obj = GetValues(key);
                        }
                        else if (innerType == typeof(JavaScript))
                        {
                            obj = GetValueAsJavaScript(key);
                        }
                        else if (innerType == typeof(object))
                        {
                            obj = GetValues(key);
                        }
                        
                        try
                        {
                            value = (T)obj;
                        }
                        catch (InvalidCastException)
                        {
                            throw new PipelineException(
                                $"Expected property '{key}' to be of " +
                                $"type '{typeof(T).Name}' but it is " +
                                $"'{obj.GetType().Name}'");
                        }
                    }
                }
                return result;
            }
            return false;
        }
        #endregion
    }
}
