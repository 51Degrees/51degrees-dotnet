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

using FiftyOne.Pipeline.CloudRequestEngine.Data;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.Data.Types;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.Caching;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using Microsoft.Extensions.Logging;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Threading;

namespace FiftyOne.Pipeline.CloudRequestEngine.FlowElements
{
    /// <summary>
    /// Base class for 51Degrees cloud aspect engines.   
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/cloud-aspect-engine.md">Specification</see> 
    /// </summary>
    /// <typeparam name="T">
    /// The type of data that the engine will return. Must implement 
    /// <see cref="IAspectData"/>.
    /// </typeparam>
    public abstract class CloudAspectEngineBase<T> : 
        AspectEngineBase<T, IAspectPropertyMetaData>, 
        ICloudAspectEngine,
        IPropertyListRequestState
        where T : IAspectData
    {
        /// <summary>
        /// Internal class that is used to retrieve the
        /// <see cref="CloudRequestEngine"/> instance that will be making
        /// requests on behalf of this engine.
        /// </summary>
        protected class RequestEngineAccessor
        {
            private ICloudRequestEngine _cloudRequestEngine = null;
            private object _cloudRequestEngineLock = new object();
            private IFlowElement _currentElement;
            private Func<IReadOnlyList<IPipeline>> _pipelinesAccessor;

            /// <summary>
            /// Constructor
            /// </summary>
            /// <param name="pipelinesAccessor">
            /// A function that returns the list of pipelines associated 
            /// with the parent engine.
            /// </param>
            /// <param name="currentElement">
            /// The <see cref="IFlowElement"/> this instance of 
            /// RequestEngineAccessor was created by.
            /// </param>
            public RequestEngineAccessor(
                Func<IReadOnlyList<IPipeline>> pipelinesAccessor,
                IFlowElement currentElement)
            {
                _currentElement = currentElement;
                _pipelinesAccessor = pipelinesAccessor;
            }


            /// <summary>
            /// Get the <see cref="CloudRequestEngine"/> that will be making
            /// requests on behalf of this engine.
            /// </summary>
            /// 
            [Obsolete("Use the 'GetInstance' method instead. " +
                "This property will be removed in a future version.")]
#pragma warning disable CA1721 // Property names should not match get methods
            // Set as obsolete and Will be removed in a future version.
            public ICloudRequestEngine Instance => GetInstance();
#pragma warning restore CA1721 // Property names should not match get methods

            /// <summary>
            /// Get the <see cref="CloudRequestEngine"/> that will be making
            /// requests on behalf of this engine.
            /// </summary>
            public ICloudRequestEngine GetInstance()
            {
                if (_cloudRequestEngine == null)
                {
                    lock (_cloudRequestEngineLock)
                    {
                        if (_cloudRequestEngine == null)
                        {
                            if (_pipelinesAccessor().Count > 1)
                            {
                                throw new PipelineConfigurationException(
                                    $"'{_currentElement.GetType().Name}' does not support being " +
                                    $"added to multiple Pipelines.");
                            }
                            if (_pipelinesAccessor().Count == 0)
                            {
                                throw new PipelineConfigurationException(
                                    $"'{_currentElement.GetType().Name}' has not yet been added " +
                                    $"to a Pipeline.");
                            }

                            _cloudRequestEngine = _pipelinesAccessor()[0].GetElement<ICloudRequestEngine>();

                            if (_cloudRequestEngine == null)
                            {
                                throw new PipelineConfigurationException(
                                    $"The '{_currentElement.GetType().Name}' requires a 'CloudRequestEngine' " +
                                    $"before it in the Pipeline. This engine will be unable " +
                                    $"to produce results until this is corrected.");
                            }
                        }
                    }
                }
                return _cloudRequestEngine;
            }
        }

        private IList<IAspectPropertyMetaData> _aspectProperties;
        private object _aspectPropertiesLock = new object();
        private string _dataSourceTier;

        /// <summary>
        /// True once the accessible properties have been read and list no
        /// properties for this engine's product.
        /// </summary>
        private volatile bool _productMissing;

        /// <summary>
        /// 1 once the warning that a given cache is ignored has been logged.
        /// </summary>
        private int _cacheIgnoredLogged;

        /// <summary>
        /// The name-keyed dictionary <see cref="CreateAPVDictionary"/> last
        /// built, with the meta-data it was built from. Callers pass the
        /// same meta-data for every request, often as a new copy of
        /// <see cref="Properties"/>, so the entries are compared rather than
        /// the list.
        /// </summary>
        private Tuple<IElementPropertyMetaData[],
            Dictionary<string, IElementPropertyMetaData>> _metaDataByName;

        /// <summary>
        /// What <see cref="CreateAPVDictionary"/> needs to know about each
        /// property type, worked out by reflection once for each type.
        /// </summary>
        private static readonly ConcurrentDictionary<Type, ValueTypeInfo>
            _valueTypes = new ConcurrentDictionary<Type, ValueTypeInfo>();

        /// <summary>
        /// A property type's <see cref="AspectPropertyValue{T}"/> type, the
        /// type of its value, and the setter for its no value message.
        /// <c>IsAspectPropertyValue</c> is false, and the rest null,
        /// for a type whose values are not wrapped.
        /// </summary>
        private sealed class ValueTypeInfo
        {
            public readonly bool IsAspectPropertyValue;
            public readonly Type GenericType;
            public readonly Type ValueType;
            public readonly PropertyInfo NoValueMessage;

            public ValueTypeInfo(Type type)
            {
                IsAspectPropertyValue =
                    typeof(IAspectPropertyValue).IsAssignableFrom(type);
                if (IsAspectPropertyValue)
                {
                    var arguments = type.GetGenericArguments();
                    GenericType = typeof(AspectPropertyValue<>)
                        .MakeGenericType(arguments);
                    ValueType = arguments[0];
                    NoValueMessage = GenericType.GetProperty("NoValueMessage");
                }
            }
        }

        /// <summary>
        /// The 'tier' of the source data used to service this request.
        /// For 51Degrees cloud, this means the name for the set of
        /// properties that are accessible to the license key(s) 
        /// associated with the resource key that is used.
        /// </summary>
        public override string DataSourceTier => _dataSourceTier;

        /// <summary>
        /// Used to access the <see cref="CloudRequestEngine"/> that will
        /// be making requests on behalf of this engine.
        /// </summary>
        protected RequestEngineAccessor RequestEngine { get; set; }


        /// <summary>
        /// Get property meta-data for properties populated by this engine.
        /// The list is empty when the resource key includes no product for
        /// this engine.
        /// </summary>
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Design",
            "CA1065:Do not raise exceptions in unexpected locations", 
            Justification = "")]
        public override IList<IAspectPropertyMetaData> Properties
        {
            get
            {
                if (_aspectProperties == null)
                {
                    lock (_aspectPropertiesLock)
                    {
                        if (_aspectProperties == null)
                        {
                            var engineInstance = RequestEngine.GetInstance();
                            try
                            {
                                LoadAspectProperties(engineInstance);
                            }
                            catch (CloudRequestException ex)
                            {
                                throw new PropertiesNotYetLoadedException("Failed to request properties from the cloud.", ex);
                            }
                        }
                    }
                }
                return _aspectProperties;
            }
        }

        /// <summary>
        /// The property meta-data to read a response with. While the request
        /// engine's property list cannot be read, for example before its
        /// discovery has completed, this is empty, and each value in the
        /// response keeps the type it has there.
        /// </summary>
        protected IList<IAspectPropertyMetaData> PropertiesForResponse
        {
            get
            {
                try
                {
                    return Properties;
                }
                catch (PropertiesNotYetLoadedException)
                {
                    return Array.Empty<IAspectPropertyMetaData>();
                }
            }
        }

        /// <summary>
        /// Provide an implementation for the non-generic, 
        /// aspect-specific version of the meta-data property.
        /// </summary>
        public override bool HasLoadedProperties { get { return _aspectProperties != null; } }

        /// <summary>
        /// True when the most recent read of the request engine's
        /// <see cref="ICloudRequestEngine.PublicProperties"/> failed, which
        /// leaves this engine without property meta-data.
        /// </summary>
        bool IPropertyListRequestState.PropertyListRequestFailed =>
            _propertyListRequestFailed;

        private volatile bool _propertyListRequestFailed;

        /// <summary>
        /// Read the products and properties the resource key gives,
        /// recording whether the request for them failed.
        /// </summary>
        private IReadOnlyDictionary<string, ProductMetaData>
            ReadPublicProperties(ICloudRequestEngine engine)
        {
            try
            {
                var products = engine.PublicProperties;
                _propertyListRequestFailed = false;
                return products;
            }
            catch
            {
                _propertyListRequestFailed = true;
                throw;
            }
        }

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="logger">
        /// The logger used by this instance.
        /// </param>
        /// <param name="aspectDataFactory">
        /// The factory function to use when creating new data instances
        /// of type <code>T</code>.
        /// </param>
        public CloudAspectEngineBase(ILogger<AspectEngineBase<T, IAspectPropertyMetaData>> logger, 
            Func<IPipeline, FlowElementBase<T, IAspectPropertyMetaData>, T> aspectDataFactory) : base(logger, aspectDataFactory)
        {
            RequestEngine = new RequestEngineAccessor(() => Pipelines, this);
        }
        
        /// <summary>
        /// Ignored with a warning, logged once for the engine, because this
        /// engine uses no Evidence, so a cache would have no key to tell one
        /// request from another. The engine never reads from or stores in
        /// the cache. The cache goes on the <see cref="CloudRequestEngine"/>
        /// instead, which caches the cloud service's responses.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/cloud-aspect-engine.md#configuration-options">Specification</see>
        /// </summary>
        /// <param name="cache">
        /// The cache, which is not used.
        /// </param>
        public override void SetCache(IFlowCache cache)
        {
            if (Interlocked.Exchange(ref _cacheIgnoredLogged, 1) == 0)
            {
                Logger.LogWarning(
                    Messages.WarningCloudEngineCacheIgnored,
                    GetType().Name);
            }
        }

        /// <summary>
        /// Cleanup any unmanaged resources.
        /// </summary>
        protected override void UnmanagedResourcesCleanup()
        {
        }

        /// <summary>
        /// True when the accessible properties list no properties for this
        /// engine's product. The list is read first when it has not been,
        /// which is so when the request for it failed while the Pipeline
        /// was built.
        /// </summary>
        private bool ProductMissing()
        {
            if (_aspectProperties == null)
            {
                try
                {
                    _ = Properties;
                }
                catch (PropertiesNotYetLoadedException)
                {
                    // The request failed again. The engine is given the
                    // response as before, and meets the failure itself
                    // when it asks for its properties.
                }
            }
            return _productMissing;
        }

        /// <summary>
        /// Get property meta data from the <see cref="CloudRequestEngine"/> 
        /// for properties relating to this engine instance.
        /// This method will populate the <see cref="_aspectProperties"/>
        /// field.
        /// </summary>
        /// <remarks>
        /// There will be one <see cref="CloudRequestEngine"/> in a
        /// Pipeline that makes the actual web requests to the cloud service.
        /// One or more cloud aspect engines will take the response from these
        /// cloud requests and convert them into strongly typed objects.
        /// Given this model, the cloud aspect engines have no knowledge
        /// of which properties the <see cref="CloudRequestEngine"/> can
        /// return.
        /// They must extract the properties relevant to them from the
        /// meta-data for all properties that the 
        /// <see cref="CloudRequestEngine"/> exposes.
        /// A valid resource key can include no product for this engine,
        /// which is not a configuration error and does not fail the
        /// Pipeline build. It is logged once, as a warning, and the engine
        /// is left with no properties.
        /// </remarks>
        /// <param name="engine">
        /// The <see cref="CloudRequestEngine"/> from which to retrieve
        /// property meta-data.
        /// </param>
        private void LoadAspectProperties(ICloudRequestEngine engine)
        {
            var products = ReadPublicProperties(engine);
            ProductMetaData product = null;
            var granted = products != null &&
                products.TryGetValue(ElementDataKey, out product) &&
                product?.Properties?.Count > 0;

            if (granted == false)
            {
                Logger.LogWarning($"Aspect properties could not be " +
                    $"loaded for {GetType().Name} - '{ElementDataKey}', " +
                    $"because the resource key includes no properties " +
                    $"for it. The engine gives no values. A resource key " +
                    $"that includes them is created on the configuration " +
                    $"page, " +
                    "https://51degrees.com/configure?utm_source=code&utm_medium=comment&utm_campaign=51degrees-dotnet&utm_content=fiftyone.pipeline.cloudrequestengine-cloudaspectenginebase.cs&utm_term=missing-product");
                _productMissing = true;
                _aspectProperties = new List<IAspectPropertyMetaData>();
                return;
            }

            // The list is filled before it is assigned, because
            // Properties returns the field without the lock, and a
            // projection cached against a list that was still being
            // filled would stay partial.
            var properties = new List<IAspectPropertyMetaData>();
            foreach (var item in product.Properties)
            {
                var property = LoadProperty(item);
                if (property != null)
                {
                    properties.Add(property);
                }
            }
            _dataSourceTier = product.DataTier;
            _aspectProperties = properties;
        }

        /// <summary>
        /// Translate the specified property from <see cref="PropertyMetaData"/>
        /// to <see cref="AspectPropertyMetaData"/>.
        /// </summary>
        /// <param name="property">
        /// The <see cref="PropertyMetaData"/> instance to translate.
        /// </param>
        /// <param name="parentObjectType">
        /// The type of the object on which this property exists.
        /// </param>
        /// <returns>
        /// A new <see cref="AspectPropertyMetaData"/> instance, created from
        /// the values in the supplied <see cref="PropertyMetaData"/>.
        /// </returns>
        private AspectPropertyMetaData LoadProperty(PropertyMetaData property, Type parentObjectType = null)
        {
            // If parent object type is not set then use the type of the
            // data returned by this engine.
            if(parentObjectType == null)
            {
                parentObjectType = typeof(T);
            }
            // Get the property info for this property based on the 
            // supplied name.
            var propertyType = GetPropertyType(property, parentObjectType);


            // Load any sub properties.
            List<AspectPropertyMetaData> subProperties = null;
            if (property.ItemProperties != null &&
                property.ItemProperties.Count > 0)
            {
                subProperties = new List<AspectPropertyMetaData>();
                if (typeof(IEnumerable).IsAssignableFrom(propertyType) &&
                    propertyType.IsGenericType)
                {
                    // Get the type of the items in this list so
                    // LoadProperty can use reflection to get its
                    // properties.
                    var itemType = propertyType.GetGenericArguments()[0];
                    foreach (var subproperty in property.ItemProperties)
                    {
                        var newProperty = LoadProperty(subproperty, itemType);
                        if (newProperty != null)
                        {
                            subProperties.Add(newProperty);
                        }
                    }
                }
                else
                {
                    Logger.LogWarning($"Problem parsing sub-items. " +
                        $"Property '{parentObjectType.Name}.{property.Name}' " +
                        $"does not implement IEnumerable<>.");
                }
            }

            // Create the AspectPropertyMetaData instance.
            return new AspectPropertyMetaData(this,
                property.Name,
                propertyType,
                property.Category,
                new List<string>(),
                true,
                "",
                subProperties,
                property.DelayExecution,
                property.EvidenceProperties);
        }

        /// <summary>
        /// Retrieve the JSON response, as
        /// <see cref="CloudRequestData.JsonResponse"/> gives it, from the
        /// <see cref="CloudRequestEngine"/> in this pipeline, extract 
        /// the data for this specific engine and populate the 
        /// <code>TData</code> instance accordingly.
        /// </summary>
        /// <param name="data">
        /// The <see cref="IFlowData"/> to get the JSON data from.
        /// </param>
        /// <param name="aspectData">
        /// The <code>TData</code> instance to populate with values.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if a required parameter is null.
        /// </exception>
        protected override void ProcessEngine(IFlowData data, T aspectData) {
            if (data == null) throw new ArgumentNullException(nameof(data));

            CloudRequestData requestData;
            // Get requestData from CloudRequestEngine. If requestData does not
            // exist in the element data TypedKeyMap then the engine either 
            // does not exist in the Pipeline or is not run before this engine.
            try
            {
                requestData = data.GetFromElement(RequestEngine.GetInstance());
            } 
            catch (KeyNotFoundException ex) 
            {
                throw new PipelineConfigurationException(
                    $"The '{GetType().Name}' requires a 'CloudRequestEngine' " +
                    $"before it in the Pipeline. This engine will be unable " +
                    $"to produce results until this is corrected.", ex);
            }
            
            // Check the requestData ProcessStarted flag which informs whether
            // the cloud request engine process method was called.
            if (requestData?.ProcessStarted == false)
            {
                throw new PipelineConfigurationException(
                    $"The '{GetType().Name}' requires a 'CloudRequestEngine' " +
                    $"before it in the Pipeline. This engine will be unable " +
                    $"to produce results until this is corrected.");
            }

            var json = requestData?.JsonResponse;

            // If the JSON is empty or null then do not Process the CloudAspectEngine.
            // Empty or null JSON indicates that an error has occurred in the 
            // CloudRequestEngine. The error will have been reported by the 
            // CloudRequestEngine so just log a warning that this 
            // CloudAspectEngine did not process.
            if (string.IsNullOrEmpty(json) == false)
            {
                // A resource key with no product for this engine gets no
                // section for it in the response, and leaves the engine
                // no meta-data to read a value with, so the data stays
                // empty.
                if (ProductMissing() == false)
                {
                    if (ReadsText)
                    {
#pragma warning disable CS0618 // The engine reads the text itself.
                        ProcessCloudEngine(data, aspectData, json);
#pragma warning restore CS0618
                    }
                    else
                    {
                        ProcessCloudEngine(
                            data, aspectData, requestData.ParsedResponse);
                    }
                }
            }
            else
            {
                Logger.LogInformation($"The '{GetType().Name}' did not process " +
                    $"as the JSON response from the CloudRequestEngine was null " +
                    $"or empty. Please refer to errors generated by the " +
                    $"CloudRequestEngine in the logs as this indicates an error " +
                    $"occurred there.");

                // Mark the aspect data so that downstream property
                // accesses see CloudRequestFailed instead of the
                // misleading reasons MissingPropertyService would
                // otherwise return for missing cloud properties.
                if (aspectData is IAspectDataInternal aspectDataInternal)
                {
                    aspectDataInternal.MarkCloudRequestFailed();
                }

                // Record a non-throwing, non-logging FlowError so the
                // failure is visible to diagnostics (FlowData.Errors).
                // The underlying error is already reported by the
                // CloudRequestEngine itself, so we do not re-log here.
                data.AddError(
                    new PipelineException(string.Format(
                        CultureInfo.InvariantCulture,
                        Messages.ExceptionCloudResponseNotProcessed,
                        GetType().Name)),
                    this,
                    shouldThrow: false,
                    shouldLog: false);
            }
        }

        /// <summary>
        /// A virtual method to be implemented by the derived class which
        /// uses the response from the CloudRequestEngine to populate the
        /// <code>T</code> instance accordingly.
        /// </summary>
        /// <remarks>
        /// The response is parsed once, and every cloud engine is given the
        /// same one. Use <see cref="ReadSection"/> to read this engine's
        /// part of it.
        /// A class that overrides the obsolete overload that takes the JSON
        /// text has that one called instead, unless a class derived from it
        /// overrides this one.
        /// </remarks>
        /// <param name="data">
        /// The <see cref="IFlowData"/> instance.
        /// </param>
        /// <param name="aspectData">
        /// The <code>TData</code> instance to populate with values.
        /// </param>
        /// <param name="response">
        /// The response from the <see cref="CloudRequestEngine"/>, keyed by
        /// its top level members, as
        /// <see cref="CloudRequestData.ParsedResponse"/> gives it.
        /// </param>
        protected virtual void ProcessCloudEngine(
            IFlowData data,
            T aspectData,
            IReadOnlyDictionary<string, JsonElement> response)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }
            // Reached where one class has both overloads, as a mocked engine
            // does, and this one is left to its default.
            var outer = _calledForText;
            _calledForText = true;
            try
            {
#pragma warning disable CS0618 // Calls the overload this one replaces.
                ProcessCloudEngine(
                    data,
                    aspectData,
                    data.GetFromElement(RequestEngine.GetInstance()).JsonResponse);
#pragma warning restore CS0618
            }
            finally
            {
                _calledForText = outer;
            }
        }

        /// <summary>
        /// True on a thread while the default for the parsed response calls
        /// the overload that takes the text, whose default then has no other
        /// overload to call.
        /// </summary>
        [ThreadStatic]
        private static bool _calledForText;

        /// <summary>
        /// True when the engine's class overrides the overload that takes
        /// the JSON text and no class derived from that one overrides the
        /// overload that takes the parsed response. The text is then passed
        /// on as it is, without being parsed here.
        /// </summary>
        /// <remarks>
        /// A class made at run time, such as a mock, overrides both and
        /// passes a call on to the class it was made from. It is given the
        /// text, which reaches a text overload set up or overridden there,
        /// and the default for the text goes on to the parsed one.
        /// </remarks>
        private bool ReadsText
        {
            get
            {
                if (_reads == Reads.NotKnown)
                {
                    var text = Overrider(typeof(string));
                    var parsed = Overrider(
                        typeof(IReadOnlyDictionary<string, JsonElement>));
                    _reads = text.IsSubclassOf(parsed) ||
                        (text == parsed && text.Assembly.IsDynamic) ?
                        Reads.Text : Reads.Parsed;
                }
                return _reads == Reads.Text;
            }
        }

        private enum Reads
        {
            NotKnown,
            Text,
            Parsed,
        }

        private Reads _reads;

        /// <summary>
        /// The class that has the engine's own version of the overload of
        /// ProcessCloudEngine that takes the response as the type given.
        /// </summary>
        private Type Overrider(Type response) => GetType().GetMethod(
            nameof(ProcessCloudEngine),
            BindingFlags.Instance | BindingFlags.NonPublic |
                BindingFlags.Public,
            null,
            new[] { typeof(IFlowData), typeof(T), response },
            null).DeclaringType;

        /// <summary>
        /// A virtual method to be implemented by the derived class which
        /// uses the JsonResponse from the CloudRequestEngine to populate the
        /// <code>T</code> instance accordingly.
        /// </summary>
        /// <param name="data">
        /// The <see cref="IFlowData"/> instance.
        /// </param>
        /// <param name="aspectData">
        /// The <code>TData</code> instance to populate with values.
        /// </param>
        /// <param name="json">
        /// The JSON response from the <see cref="CloudRequestEngine"/>
        /// </param>
        [Obsolete("Override ProcessCloudEngine(IFlowData, T, " +
            "IReadOnlyDictionary<string, JsonElement>) instead, which is given " +
            "the response parsed once for every cloud engine. This " +
            "overload will be removed in the next minor version.")]
        protected virtual void ProcessCloudEngine(IFlowData data, T aspectData, string json)
        {
            // An engine that overrides the text overload of an engine that
            // reads the parsed response can still call its base.
            if (_calledForText ||
                Overrider(typeof(IReadOnlyDictionary<string, JsonElement>)) ==
                    typeof(CloudAspectEngineBase<T>))
            {
                throw new NotImplementedException(Messages.ProcessCloudEngineNotImplemented);
            }
            ProcessCloudEngine(
                data,
                aspectData,
                CloudRequestData.Parse(json));
        }

        /// <summary>
        /// Read one section of the cloud response, such as 'device', as
        /// the values <see cref="CreateAPVDictionary"/> takes, as
        /// <see cref="CloudJsonConverter"/> reads them, without parsing the
        /// response again.
        /// </summary>
        /// <param name="response">
        /// The response, as given to
        /// <see cref="ProcessCloudEngine(IFlowData, T, IReadOnlyDictionary{string, JsonElement})"/>.
        /// </param>
        /// <param name="name">The name of the section.</param>
        /// <returns>
        /// The values, or null where the response has no such section or
        /// the section is null.
        /// </returns>
        protected static Dictionary<string, object> ReadSection(
            IReadOnlyDictionary<string, JsonElement> response,
            string name)
        {
            if (response == null)
            {
                throw new ArgumentNullException(nameof(response));
            }
            if (response.TryGetValue(name, out var section) == false)
            {
                return null;
            }
            return ReadValues(section);
        }

        /// <summary>
        /// The members of the object in the response under a name, in any
        /// letter case, or null where there is none.
        /// </summary>
        internal static IReadOnlyDictionary<string, JsonElement> ObjectIn(
            IReadOnlyDictionary<string, JsonElement> response,
            string name)
        {
            if (response == null)
            {
                throw new ArgumentNullException(nameof(response));
            }
            var value = CloudRequestData.ValueIn(response, name);
            return value.ValueKind == JsonValueKind.Object ?
                CloudRequestData.Members(value) : null;
        }

        /// <summary>
        /// Read an object in the cloud response as the values
        /// <see cref="CreateAPVDictionary"/> takes, as
        /// <see cref="CloudJsonConverter"/> reads them.
        /// </summary>
        /// <param name="element">The object.</param>
        /// <returns>
        /// The values, or null where the element is null or there is none.
        /// </returns>
        /// <exception cref="JsonException">
        /// Thrown when the element is not an object.
        /// </exception>
        protected static Dictionary<string, object> ReadValues(
            JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Undefined:
                case JsonValueKind.Null:
                    return null;
                case JsonValueKind.Object:
                    return CloudJsonConverter.ReadObject(element);
                default:
                    return new Dictionary<string, object>();
            }
        }

        /// <summary>
        /// Make the text of each property that an engine gives the type of a
        /// date a date, also in a weighted list. The response is read with
        /// its text left as text, so this is done before the values are
        /// given their types. <see cref="CreateAPVDictionary"/> does it, and
        /// an engine that does not use that method calls this one.
        /// </summary>
        /// <param name="values">The values, which are left as they are.</param>
        /// <param name="propertyMetaData">
        /// The meta-data of the properties.
        /// </param>
        /// <returns>
        /// The values given where no property has the type of a date, and
        /// otherwise a copy with the dates in it.
        /// </returns>
        protected static Dictionary<string, object> ReadDates(
            Dictionary<string, object> values,
            IEnumerable<IElementPropertyMetaData> propertyMetaData)
        {
            if (values == null)
            {
                throw new ArgumentNullException(nameof(values));
            }
            if (propertyMetaData == null)
            {
                throw new ArgumentNullException(nameof(propertyMetaData));
            }
            var result = values;
            foreach (var property in propertyMetaData)
            {
                // An engine can have a property without a type.
                if (property.Type == null ||
                    _holdsDate.GetOrAdd(property.Type, HoldsDate) == false)
                {
                    continue;
                }
                if (ReferenceEquals(result, values))
                {
                    result = new Dictionary<string, object>(
                        values, values.Comparer);
                }
                foreach (var key in values.Keys.Where(k => k.Equals(
                    property.Name, StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    // A property whose type is not an aspect property
                    // value has always been given a DateTime, also where
                    // its type says DateTimeOffset.
                    result[key] = ReadDate(
                        values[key],
                        property.Type,
                        typeof(IAspectPropertyValue)
                            .IsAssignableFrom(property.Type));
                }
            }
            return result;
        }

        private static readonly ConcurrentDictionary<Type, bool> _holdsDate =
            new ConcurrentDictionary<Type, bool>();

        /// <summary>
        /// True where the type is that of a date, or has one as its type
        /// argument, such as a list of weighted dates.
        /// </summary>
        private static bool HoldsDate(Type type) =>
            type == typeof(DateTime) || type == typeof(DateTimeOffset) ||
            (type.IsGenericType &&
                type.GetGenericArguments().Length == 1 &&
                HoldsDate(type.GetGenericArguments()[0]));

        /// <summary>
        /// The value with its text made a date, where it has the ISO 8601
        /// form the cloud service writes. Any other text is returned as it
        /// is, and a list or a weighted value as a copy. A DateTimeOffset is
        /// only given where offsets is true, and a DateTime otherwise.
        /// </summary>
        private static object ReadDate(object value, Type type, bool offsets)
        {
            if (type != typeof(DateTime) && type != typeof(DateTimeOffset))
            {
                // One of a date, being a nullable one, an aspect property
                // value, a list, or a weighted value.
                var item = type.GetGenericArguments()[0];
                if (value is List<object> list)
                {
                    return list.Select(i => ReadDate(i, item, offsets)).ToList();
                }
                if (value is Dictionary<string, object> given)
                {
                    var weighted = new Dictionary<string, object>(
                        given, given.Comparer);
                    foreach (var key in given.Keys.Where(k => k.Equals(
                        "value", StringComparison.OrdinalIgnoreCase)).ToList())
                    {
                        weighted[key] =
                            ReadDate(given[key], item, offsets);
                    }
                    return weighted;
                }
                return ReadDate(value, item, offsets);
            }
            if (!(value is string text))
            {
                return value;
            }
            if (offsets && type == typeof(DateTimeOffset))
            {
                return DateTimeOffset.TryParseExact(
                    text, DATE_FORMAT, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var withOffset) ?
                    withOffset : value;
            }
            return DateTime.TryParseExact(
                text, DATE_FORMAT, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out var date) ?
                date : value;
        }

        private const string DATE_FORMAT = "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK";

        /// <summary>
        /// Use the supplied cloud data to create a dictionary of 
        /// <see cref="AspectPropertyValue{T}"/> instances.
        /// </summary>
        /// <remarks>
        /// This method uses the meta-data exposed by the 
        /// <see cref="Properties"/> collection to determine
        /// if a given entry in the supplied cloudData should
        /// be converted to an <see cref="AspectPropertyValue{T}"/>
        /// or not.
        /// If not it will be output unchanged. If it is then a new
        /// <see cref="AspectPropertyValue{T}"/> instance will be created 
        /// and the value from the cloud data assigned to it.
        /// If the value is null then the code will look for a property
        /// in the cloud data with the same name suffixed with 'nullreason'.
        /// If it exists, then it's value will be used to set the 
        /// noValueMessage on the new <see cref="AspectPropertyValue{T}"/>.
        /// </remarks>
        /// <param name="cloudData">
        /// The cloud data to be processed.
        /// Keys are flat property names (i.e. no '.' separators).
        /// Values are the property values.
        /// </param>
        /// <param name="propertyMetaData">
        /// The meta-data for the properties in the data.
        /// This will usually be the list from <see cref="Properties"/>
        /// but will be different if dealing with sub-properties.
        /// </param>
        /// <returns>
        /// A dictionary containing the original values converted to 
        /// <see cref="AspectPropertyValue{T}"/> instances where needed.
        /// Any entries in the source dictionary where the key ends 
        /// with 'nullreason' will not appear in the output.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown if a required parameter is null.
        /// </exception>
        protected Dictionary<string, object> CreateAPVDictionary(
            Dictionary<string, object> cloudData,
            IReadOnlyList<IElementPropertyMetaData> propertyMetaData)
        {
            if (cloudData == null) throw new ArgumentNullException(nameof(cloudData));
            if (propertyMetaData == null)
            {
                throw new ArgumentNullException(nameof(propertyMetaData));
            }

            var metaDataDictionary = GetMetaDataByName(propertyMetaData);
            cloudData = ReadDates(cloudData, propertyMetaData);

            Dictionary<string, object> result = new Dictionary<string, object>();
            // Iterate through all entries in the source data where the
            // key is not suffixed with 'nullreason'.
            foreach (var property in cloudData)
            {
                if (property.Key.EndsWith("nullreason",
                    StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var outputValue = property.Value;

                if (metaDataDictionary.TryGetValue(property.Key, out IElementPropertyMetaData metaData) == true)
                {
                    var typeInfo = _valueTypes.GetOrAdd(
                        metaData.Type, t => new ValueTypeInfo(t));
                    if (typeInfo.IsAspectPropertyValue)
                    {
                        // If this property has a type of AspectPropertyValue
                        // then create a new instance and populate it.
                        var genericType = typeInfo.GenericType;
                        object obj = Activator.CreateInstance(genericType);
                        var apv = obj as IAspectPropertyValue;
                        if (property.Value != null)
                        {
                            var newValue = property.Value;
                            // TODO - Replace this with a more generalized type factory.
                            var valueType = typeInfo.ValueType;
                            if (valueType == typeof(JavaScript))
                            {
                                newValue = new JavaScript(newValue.ToString());
                            }
                            else if (valueType == typeof(Dictionary<string, string>))
                            {
                                newValue = ToStringDictionary(
                                    (Dictionary<string, object>)newValue);
                            }
                            apv.Value = newValue;
                        }
                        else 
                        { 
                            // Value is null so check if we have a 
                            // corresponding reason.
                            // We need to set the no value message with 
                            // reflection as the property is read only 
                            // through the interface.
                            var messageProperty = typeInfo.NoValueMessage;
                            if (cloudData.TryGetValue(property.Key + "nullreason", out object nullreason))
                            {
                                messageProperty.SetValue(apv, nullreason);
                            }
                            else
                            {
                                messageProperty.SetValue(apv, "Unknown");
                            }
                        }
                        outputValue = apv;
                    }
                }
                else if (propertyMetaData.Count > 0)
                {
                    // With no meta-data at all, as before discovery has
                    // completed, every value has none, so it is not logged.
                    Logger.LogWarning($"No meta-data entry for property " +
                        $"'{property.Key}' in '{GetType().Name}'");
                }

                result.Add(property.Key, outputValue);
            }
            return result;
        }

        /// <summary>
        /// The values of a JSON object as text: a string as it is, a number
        /// in the invariant culture, true or false as True or False, and
        /// null as null.
        /// </summary>
        /// <param name="values">
        /// The values the <see cref="CloudJsonConverter"/> read, by name.
        /// </param>
        /// <returns>The text of each value, by name.</returns>
        /// <exception cref="InvalidCastException">
        /// A value is an object or an array.
        /// </exception>
        private static Dictionary<string, string> ToStringDictionary(
            Dictionary<string, object> values)
        {
            var result = new Dictionary<string, string>(values.Count);
            foreach (var value in values)
            {
                switch (value.Value)
                {
                    case null:
                        result.Add(value.Key, null);
                        break;
                    case string text:
                        result.Add(value.Key, text);
                        break;
                    case IFormattable number:
                        result.Add(value.Key, number.ToString(
                            null, CultureInfo.InvariantCulture));
                        break;
                    case bool flag:
                        result.Add(value.Key, flag.ToString());
                        break;
                    default:
                        throw new InvalidCastException(string.Format(
                            CultureInfo.InvariantCulture,
                            "The value of '{0}' is not a string, number, " +
                            "true, false or null.",
                            value.Key));
                }
            }
            return result;
        }

        /// <summary>
        /// The meta-data keyed by name, ignoring case, made again only when
        /// the entries differ from the last call's.
        /// </summary>
        /// <param name="propertyMetaData">The meta-data.</param>
        /// <returns>A dictionary that must not be changed.</returns>
        private Dictionary<string, IElementPropertyMetaData> GetMetaDataByName(
            IReadOnlyList<IElementPropertyMetaData> propertyMetaData)
        {
            var cached = Volatile.Read(ref _metaDataByName);
            if (cached != null && SameEntries(cached.Item1, propertyMetaData))
            {
                return cached.Item2;
            }
            var entries = propertyMetaData.ToArray();
            var byName = entries.ToDictionary(
                p => p.Name, p => p,
                StringComparer.OrdinalIgnoreCase);
            Volatile.Write(ref _metaDataByName, Tuple.Create(entries, byName));
            return byName;
        }

        /// <summary>
        /// True if the list holds the same instances, in the same order.
        /// </summary>
        private static bool SameEntries(
            IElementPropertyMetaData[] entries,
            IReadOnlyList<IElementPropertyMetaData> list)
        {
            if (entries.Length != list.Count)
            {
                return false;
            }
            for (var i = 0; i < entries.Length; i++)
            {
                if (ReferenceEquals(entries[i], list[i]) == false)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Try to get the type of a property from the information
        /// returned by the cloud service. This should be overridden
        /// if anything other than simple types are required.
        /// </summary>
        /// <param name="propertyMetaData">
        /// The <see cref="PropertyMetaData"/> instance to translate.
        /// </param>
        /// <param name="parentObjectType">
        /// The type of the object on which this property exists.
        /// </param>
        /// <returns>
        /// The type of the property determined from the Type field
        /// of propertyMetaData.
        /// </returns>
        protected virtual Type GetPropertyType(
            PropertyMetaData propertyMetaData,
            Type parentObjectType)
        {
            if (propertyMetaData == null)
            {
                throw new ArgumentNullException(nameof(propertyMetaData));
            }
            switch (propertyMetaData.Type)
            {
                case "String":
                    return typeof(string);
                case "Int32":
                    return typeof(int);
                case "Boolean":
                    return typeof(bool);
                case "JavaScript":
                    return typeof(JavaScript);
                case "Double":
                    return typeof(double);
                case "Single":
                    return typeof(float);
                case "IPAddress":
                    return typeof(IPAddress);
                case "Array":
                default:
                    throw new PipelineException(string.Format(
                        CultureInfo.InvariantCulture,
                        Messages.ExceptionCloudPropertyType,
                        parentObjectType,
                        propertyMetaData.Name,
                        propertyMetaData.Type));
            }
        }
    }
}
