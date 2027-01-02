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

using FiftyOne.IpIntelligence.Shared.Data;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Engines;
using FiftyOne.Pipeline.Engines.Data;
using System;
using System.Collections.Generic;

namespace FiftyOne.IpIntelligence
{
    /// <summary>
    /// Reads any IP Intelligence property as weighted values.
    /// </summary>
    public static class WeightedDataExtensions
    {
        /// <summary>
        /// Get a property as a list of values, each with its weighting,
        /// whether or not the property's own accessor gives it as one.
        /// See the <see href="https://github.com/51Degrees/specifications/blob/main/ip-intelligence-specification/data-model.md#user-facing-structure">Specification</see>
        /// </summary>
        /// <remarks>
        /// A property with one value gives a list of one. On-premise, the
        /// weighting is the one in the data file, and the values are the
        /// engine's own, so a value that another element has set in place of
        /// one is only given by the property's accessor. A single value from
        /// the cloud service has a weighting of 1.
        /// </remarks>
        /// <example>
        /// <code>
        /// var names = data.GetWeighted&lt;string&gt;("RegisteredName");
        /// if (names.HasValue)
        /// {
        ///     foreach (var name in names.Value)
        ///     {
        ///         Console.WriteLine($"{name.Value} {name.Weighting()}");
        ///     }
        /// }
        /// </code>
        /// </example>
        /// <typeparam name="T">
        /// The type of one value, as the property's accessor has it. For
        /// example, <see cref="string"/> for RegisteredName.
        /// </typeparam>
        /// <param name="data">The IP Intelligence data.</param>
        /// <param name="propertyName">
        /// The name of the property, in any letter case.
        /// </param>
        /// <returns>
        /// The weighted values, or the reason there are none.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown if a parameter is null.
        /// </exception>
        /// <exception cref="PropertyMissingException">
        /// Thrown if there is no such property, as when it is read by its
        /// accessor.
        /// </exception>
        /// <exception cref="PipelineException">
        /// Thrown if the property has no values of the type.
        /// </exception>
        public static IAspectPropertyValue<IReadOnlyList<IWeightedValue<T>>>
            GetWeighted<T>(this IIpIntelligenceData data, string propertyName)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }
            if (propertyName == null)
            {
                throw new ArgumentNullException(nameof(propertyName));
            }
            return data is IWeightedReader reader ?
                reader.ReadWeighted<T>(propertyName) :
                WeightedValues.ToWeighted<T>(
                    propertyName, data[propertyName]);
        }
    }
}
