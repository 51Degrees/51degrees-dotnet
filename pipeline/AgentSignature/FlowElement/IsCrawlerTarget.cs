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
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.FlowElements;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace FiftyOne.Pipeline.AgentSignature.FlowElement
{
    /// <summary>
    /// A Pipeline in which the agent signature element sets IsCrawler, with
    /// the Device Detection it has, and whether the Properties of that
    /// include IsCrawler.
    /// </summary>
    internal sealed class IsCrawlerTarget
    {
        private readonly Source[] _sources;
        private int _warned;
        private int _warnedNotSet;

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="pipeline">The Pipeline.</param>
        /// <param name="devices">
        /// The Flow Elements in it that write Device Detection's Element
        /// Data, for each of which <see cref="CanSayWhetherItShares"/> is
        /// true.
        /// </param>
        public IsCrawlerTarget(
            IPipeline pipeline,
            IEnumerable<IFlowElement> devices)
        {
            Pipeline = pipeline;
            _sources = devices.Select(d => new Source(d)).ToArray();
        }

        /// <summary>
        /// Whether a Flow Element can say if it could give one Element Data
        /// instance to more than one request. An Engine built on
        /// AspectEngineBase can.
        /// </summary>
        /// <param name="element">The Flow Element.</param>
        public static bool CanSayWhetherItShares(IFlowElement element) =>
            element is IAspectEngine && element is ISharesElementData;

        /// <summary>
        /// The Pipeline.
        /// </summary>
        public IPipeline Pipeline { get; }

        /// <summary>
        /// Whether Device Detection could give one Element Data instance to
        /// more than one request.
        /// </summary>
        public bool SharesElementData
        {
            get
            {
                foreach (var source in _sources)
                {
                    if (source.SharesElementData)
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        /// <summary>
        /// True the first time only.
        /// </summary>
        public bool TakeWarning() =>
            Interlocked.Exchange(ref _warned, 1) == 0;

        /// <summary>
        /// True the first time only, for the warning that IsCrawler could
        /// not be set.
        /// </summary>
        public bool TakeNotSetWarning() =>
            Interlocked.Exchange(ref _warnedNotSet, 1) == 0;

        /// <summary>
        /// Whether the Properties of Device Detection list IsCrawler as
        /// available.
        /// </summary>
        /// <returns>
        /// True where they do, false where they do not, and null where they
        /// do not and some are not loaded yet.
        /// </returns>
        public bool? IncludesIsCrawler()
        {
            bool? result = false;
            foreach (var source in _sources)
            {
                var included = source.IncludesIsCrawler();
                if (included == true)
                {
                    return true;
                }
                if (included == null)
                {
                    result = null;
                }
            }
            return result;
        }

        /// <summary>
        /// One Flow Element that writes Device Detection's Element Data.
        /// </summary>
        /// <remarks>
        /// An element gives the same list of Properties until they change,
        /// which they do where a cloud engine loads them after the Pipeline
        /// is built, and where an on-premise engine gets a new data file. So
        /// what a list gave is kept until the element gives another list.
        /// </remarks>
        private sealed class Source
        {
            private readonly IAspectEngine _engine;

            private readonly ISharesElementData _shares;

            /// <summary>
            /// The last list searched and what it gave, held as one object
            /// so that another thread never sees one without the other.
            /// </summary>
            private volatile Tuple<IList<IElementPropertyMetaData>, bool>
                _searched;

            public Source(IFlowElement element)
            {
                _engine = (IAspectEngine)element;
                _shares = (ISharesElementData)element;
            }

            public bool SharesElementData => _shares.SharesElementData;

            public bool? IncludesIsCrawler()
            {
                // This comes first, because the element does not ask an
                // engine that has not loaded its Properties.
                if (_engine.HasLoadedProperties == false)
                {
                    return null;
                }
                IList<IElementPropertyMetaData> properties;
                try
                {
                    properties =
                        ((IFlowElement)_engine).Properties;
                }
#pragma warning disable CA1031 // Do not catch general exception types
                catch (Exception)
#pragma warning restore CA1031
                {
                    // Whatever it throws, the list is not known, as where
                    // it is not loaded. The next request reads it again.
                    return null;
                }
                if (properties == null)
                {
                    return null;
                }
                var searched = _searched;
                if (searched == null ||
                    ReferenceEquals(searched.Item1, properties) == false)
                {
                    searched = Tuple.Create(
                        properties, properties.Any(IsAvailableIsCrawler));
                    _searched = searched;
                }
                return searched.Item2;
            }

            /// <summary>
            /// An on-premise engine lists a Property that its Property names
            /// leave out, as not available. Letter case is ignored, as it is
            /// where a Property is read.
            /// </summary>
            private static bool IsAvailableIsCrawler(
                IElementPropertyMetaData property) =>
                property.Available &&
                string.Equals(
                    property.Name,
                    Constants.PROPERTY_IS_CRAWLER,
                    StringComparison.OrdinalIgnoreCase);
        }
    }
}
