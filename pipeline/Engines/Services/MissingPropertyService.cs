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

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;

namespace FiftyOne.Pipeline.Engines.Services
{
    /// <summary>
    /// Service that determines the reason for a property not being populated
    /// by an engine.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/properties.md#missing-properties">Specification</see>
    /// </summary>
    /// <remarks>
    /// Cloud-specific behaviour that depends on per-request state — such as
    /// reporting <see cref="MissingPropertyReason.CloudRequestFailed"/> when
    /// the upstream cloud request failed for the request that produced the
    /// aspect data — is added by the cloud-specific subclass
    /// <c>MissingPropertyServiceCloud</c> in the CloudRequestEngine
    /// package.
    /// </remarks>
    public class MissingPropertyService : IMissingPropertyService
    {
        private static IMissingPropertyService _instance;
        private static object _lock = new object();

        /// <summary>
        /// Used to store the results of looking up whether a property is available or not.
        /// <seealso cref="EngineDataContainsPropertyGetter"/>
        /// The key is the engine type. The inner dictionary is keyed on property name.
        /// </summary>
        private static Dictionary<Type, Dictionary<string, bool>> _propertyAvailable = 
            new Dictionary<Type, Dictionary<string, bool>>();

        /// <summary>
        /// Get the singleton instance of this service.
        /// </summary>
        [Obsolete("MissingPropertyService.Instance is ambiguous about deployment " +
            "type. For cloud engines use MissingPropertyServiceCloud.Instance; for " +
            "on-premise engines use MissingPropertyServiceOnPremise.Instance. This " +
            "singleton is deprecated only to force that conscious choice — " +
            "MissingPropertyServiceOnPremise inherits this exact behaviour.")]
        public static IMissingPropertyService Instance
        {
            get
            {
                if (_instance == null)
                {
                    lock (_lock)
                    {
                        if(_instance == null)
                        {
                            _instance = new MissingPropertyService();
                        }
                    }
                }
                return _instance;
            }
        }

        /// <summary>
        /// Constructor. Use <see cref="Instance"/> to obtain a singleton.
        /// The constructor is protected so that cloud-specific subclasses
        /// (e.g. <c>MissingPropertyServiceCloud</c>) can inherit.
        /// </summary>
        protected MissingPropertyService() { }

        /// <summary>
        /// Get the reason that a property is not available from an engine.
        /// </summary>
        /// <param name="propertyName">
        /// The name of the property to look for
        /// </param>
        /// <param name="engines">
        /// The engines that are expected to supply the property value.
        /// </param>
        /// <returns>
        /// A <see cref="MissingPropertyResult"/> instance that includes an
        /// enum giving the reason and a developer-facing description of 
        /// the reason.
        /// </returns>
        public MissingPropertyResult GetMissingPropertyReason(string propertyName, IReadOnlyList<IAspectEngine> engines)
        {
            MissingPropertyResult result = null;
            foreach (var engine in engines.Where(e => e != null))
            {
                result = GetMissingPropertyReason(propertyName, engine);
                if (result.Reason != MissingPropertyReason.Unknown)
                {
                    return result;
                }
            }
            return result;
        }

        /// <inheritdoc/>
        public virtual MissingPropertyResult GetMissingPropertyReason(string propertyName, IReadOnlyList<IAspectEngine> engines, IAspectData aspectData)
        {
            return GetMissingPropertyReason(propertyName, engines);
        }

        /// <summary>
        /// Get the reason that a property is not available from an engine.
        /// </summary>
        /// <param name="propertyName">
        /// The name of the property to look for
        /// </param>
        /// <param name="engine">
        /// The engine that is expected to supply the property value.
        /// </param>
        /// <returns>
        /// A <see cref="MissingPropertyResult"/> instance that includes an
        /// enum giving the reason and a developer-facing description of 
        /// the reason.
        /// </returns>
        public MissingPropertyResult GetMissingPropertyReason(string propertyName, IAspectEngine engine)
        {
            if(engine == null)
            {
                throw new ArgumentNullException(nameof(engine));
            }

            var reason = DetermineReason(propertyName, engine, out IAspectPropertyMetaData property);
            return new MissingPropertyResult
            {
                Reason = reason,
                Description = BuildDescription(reason, propertyName, engine, property),
            };
        }

        /// <summary>
        /// Determine the reason that <paramref name="propertyName"/> is
        /// missing for the supplied <paramref name="engine"/>.
        /// </summary>
        /// <remarks>
        /// The order is step 3 of the specification's "Deciding the reason",
        /// and the first that applies decides. Names are compared ignoring
        /// case, as the element data compares them when a value is read.
        /// <list type="number">
        /// <item>
        /// If the engine's meta-data lists the property, an on-premise
        /// engine whose <see cref="IAspectEngine.DataSourceTier"/>, or
        /// <see cref="IDataTierEngine.DataTier"/> where it has one, is not in
        /// the property's
        /// <see cref="IAspectPropertyMetaData.DataTiersWherePresent"/> gives
        /// <see cref="MissingPropertyReason.DataFileUpgradeRequired"/>.
        /// Otherwise a property that is not available gives
        /// <see cref="MissingPropertyReason.PropertyExcludedFromEngineConfiguration"/>.
        /// Cloud engines do not populate the tiers, so they skip that check.
        /// </item>
        /// <item>
        /// A cloud engine that has loaded its meta-data gives
        /// <see cref="MissingPropertyReason.ProductNotAccessibleWithResourceKey"/>
        /// when it has no properties, otherwise
        /// <see cref="MissingPropertyReason.PropertyNotAccessibleWithResourceKey"/>.
        /// One that has not gives
        /// <see cref="MissingPropertyReason.CloudRequestFailed"/> when its
        /// <see cref="IPropertyListRequestState"/> says its request for the
        /// property list failed, otherwise
        /// <see cref="MissingPropertyReason.Unknown"/>.
        /// </item>
        /// <item>
        /// An on-premise engine whose meta-data does not list the property,
        /// and whose data type has a property getter of that name, counting
        /// those the type inherits, gives
        /// <see cref="MissingPropertyReason.DataFileUpgradeRequired"/> with
        /// no tiers.
        /// </item>
        /// <item>
        /// Otherwise <see cref="MissingPropertyReason.Unknown"/>.
        /// </item>
        /// </list>
        /// <para>
        /// A cloud request that failed for the request that made the aspect
        /// data, step 1 of the specification, is decided before this by
        /// <c>MissingPropertyServiceCloud</c> in the 3-arg
        /// <see cref="GetMissingPropertyReason(string, IReadOnlyList{IAspectEngine}, IAspectData)"/>
        /// overload.
        /// </para>
        /// </remarks>
        private MissingPropertyReason DetermineReason(
            string propertyName,
            IAspectEngine engine,
            out IAspectPropertyMetaData property)
        {
            property = null;
            bool isCloudEngine = engine is ICloudAspectEngine;

            if (engine.HasLoadedProperties)
            {
                property = engine.Properties.FirstOrDefault(p => string.Equals(
                    p.Name, propertyName, StringComparison.OrdinalIgnoreCase));

                if (property != null)
                {
                    if (isCloudEngine == false &&
                        property.DataTiersWherePresent.Contains(
                            DataTier(engine),
                            StringComparer.OrdinalIgnoreCase) == false)
                    {
                        return MissingPropertyReason.DataFileUpgradeRequired;
                    }
                    if (property.Available == false)
                    {
                        return MissingPropertyReason.PropertyExcludedFromEngineConfiguration;
                    }
                }
            }

            if (isCloudEngine)
            {
                if (engine.HasLoadedProperties)
                {
                    return engine.Properties.Count == 0
                        ? MissingPropertyReason.ProductNotAccessibleWithResourceKey
                        : MissingPropertyReason.PropertyNotAccessibleWithResourceKey;
                }
                return engine is IPropertyListRequestState state &&
                    state.PropertyListRequestFailed
                    ? MissingPropertyReason.CloudRequestFailed
                    : MissingPropertyReason.Unknown;
            }

            if (property == null &&
                EngineDataContainsPropertyGetter(propertyName, engine))
            {
                return MissingPropertyReason.DataFileUpgradeRequired;
            }

            return MissingPropertyReason.Unknown;
        }

        /// <summary>
        /// The tier of the engine's data, by the name its properties use.
        /// </summary>
        private static string DataTier(IAspectEngine engine) =>
            engine is IDataTierEngine named ?
                named.DataTier : engine.DataSourceTier;

        /// <summary>
        /// Build the developer-facing description string for the supplied
        /// reason. Always begins with
        /// <see cref="Messages.MissingPropertyMessagePrefix"/> and is
        /// suffixed with the reason-specific message.
        /// </summary>
        private static string BuildDescription(
            MissingPropertyReason reason,
            string propertyName,
            IAspectEngine engine,
            IAspectPropertyMetaData property)
        {
            var message = new StringBuilder();
            message.Append(string.Format(
                CultureInfo.InvariantCulture,
                Messages.MissingPropertyMessagePrefix,
                propertyName,
                engine.ElementDataKey));

            switch (reason)
            {
                case MissingPropertyReason.DataFileUpgradeRequired:
                    var tiers = property?.DataTiersWherePresent;
                    if (tiers == null || tiers.Count == 0)
                    {
                        message.Append(Messages
                            .MissingPropertyMessageDataUpgradeRequiredNoTiers);
                    }
                    else
                    {
                        message.Append(string.Format(
                            CultureInfo.InvariantCulture,
                            Messages.MissingPropertyMessageDataUpgradeRequired,
                            string.Join(",", tiers),
                            engine.GetType().Name));
                    }
                    break;
                case MissingPropertyReason.PropertyExcludedFromEngineConfiguration:
                    message.Append(Messages.MissingPropertyMessagePropertyExcluded);
                    break;
                case MissingPropertyReason.ProductNotAccessibleWithResourceKey:
                    message.Append(string.Format(
                        CultureInfo.InvariantCulture,
                        Messages.MissingPropertyMessageProductNotInCloudResource,
                        engine.ElementDataKey));
                    break;
                case MissingPropertyReason.PropertyNotAccessibleWithResourceKey:
                    message.Append(string.Format(
                        CultureInfo.InvariantCulture,
                        Messages.MissingPropertyMessagePropertyNotInCloudResource,
                        engine.ElementDataKey,
                        string.Join(",", engine.Properties.Select(p => p.Name))));
                    break;
                case MissingPropertyReason.CloudRequestFailed:
                    message.Append(Messages.MissingPropertyMessageCloudRequestFailed);
                    break;
                case MissingPropertyReason.Unknown:
                    message.Append(Messages.MissingPropertyMessageUnknown);
                    break;
                default:
                    break;
            }

            return message.ToString();
        }

        /// <summary>
        /// Return true if there is an explicit property getter for the name
        /// provided in the data type returned by the engine, or in an
        /// interface that type inherits. Results are cached in
        /// <see cref="_propertyAvailable"/> to avoid repeating the reflection
        /// cost.
        /// </summary>
        private static bool EngineDataContainsPropertyGetter(string propertyName, IAspectEngine engine)
        {
            if (_propertyAvailable.TryGetValue(engine.GetType(), out var engineProperties) == false)
            {
                lock (_propertyAvailable)
                {
                    if (_propertyAvailable.TryGetValue(engine.GetType(), out engineProperties) == false)
                    {
                        engineProperties = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                        _propertyAvailable.Add(engine.GetType(), engineProperties);
                    }
                }
            }

            if (engineProperties.TryGetValue(propertyName, out var result))
            {
                return result;
            }

            result = false;
            foreach (var dataType in engine.GetType().GetInterfaces()
                .SelectMany(i => i.GetGenericArguments())
                .Where(t => typeof(IAspectData).IsAssignableFrom(t)))
            {
                if (result)
                {
                    break;
                }
                foreach (var property in GetPropertiesWithInherited(dataType))
                {
                    if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
                    {
                        result = true;
                        break;
                    }
                }
            }

            lock (engineProperties)
            {
                if (engineProperties.ContainsKey(propertyName) == false)
                {
                    engineProperties.Add(propertyName, result);
                }
            }
            return result;
        }

        /// <summary>
        /// The public properties of a type and of every interface it
        /// inherits. <see cref="Type.GetProperties()"/> on an interface
        /// returns only those the interface declares itself.
        /// </summary>
        private static IEnumerable<PropertyInfo> GetPropertiesWithInherited(
            Type type)
        {
            return type.GetProperties().Concat(
                type.GetInterfaces().SelectMany(i => i.GetProperties()));
        }
    }
}
