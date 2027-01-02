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

using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Engines;
using FiftyOne.Pipeline.Engines.Data;
using System;
using System.Collections.Generic;

namespace FiftyOne.IpIntelligence.Shared.Data
{
    /// <summary>
    /// Data that can read the weightings of its own values, for
    /// <see cref="WeightedDataExtensions"/>.
    /// </summary>
    internal interface IWeightedReader
    {
        /// <summary>
        /// The property's values, each with its weighting.
        /// </summary>
        IAspectPropertyValue<IReadOnlyList<IWeightedValue<T>>>
            ReadWeighted<T>(string propertyName);
    }

    /// <summary>
    /// Gives a property's value as weighted values.
    /// </summary>
    internal static class WeightedValues
    {
        /// <summary>
        /// The value of a property as weighted values. A value with no
        /// weighting of its own is the only one, so it gets all of it.
        /// </summary>
        internal static IAspectPropertyValue<IReadOnlyList<IWeightedValue<T>>>
            ToWeighted<T>(string propertyName, object value)
        {
            switch (value)
            {
                case null:
                    return new AspectPropertyValue<IReadOnlyList<IWeightedValue<T>>>();
                case IAspectPropertyValue<IReadOnlyList<IWeightedValue<T>>> list:
                    return list;
                case IAspectPropertyValue none when none.HasValue == false:
                    return new AspectPropertyValue<IReadOnlyList<IWeightedValue<T>>>
                    {
                        NoValueMessage = none.NoValueMessage
                    };
                case IAspectPropertyValue<T> single:
                    return new AspectPropertyValue<IReadOnlyList<IWeightedValue<T>>>(
                        new List<IWeightedValue<T>>
                        {
                            new WeightedValue<T>(ushort.MaxValue, single.Value)
                        });
                default:
                    throw NotOfType(propertyName, typeof(T));
            }
        }

        internal static PipelineException NotOfType(
            string propertyName, Type type) =>
            new PipelineException(
                $"Property '{propertyName}' can't be read as weighted " +
                $"values of type '{type.Name}'");
    }
}
