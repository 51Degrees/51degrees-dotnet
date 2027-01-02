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
using FiftyOne.Pipeline.Core.FlowElements;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;

namespace FiftyOne.Pipeline.JavaScript.Tests
{
    /// <summary>
    /// The data of an <see cref="AcceptingElement"/>, which holds nothing.
    /// </summary>
    public class AcceptingData : ElementDataBase
    {
        public AcceptingData(
            ILogger<ElementDataBase> logger, IPipeline pipeline)
            : base(logger, pipeline)
        {
        }
    }

    /// <summary>
    /// An element that does nothing but accept Evidence. Public, as a
    /// Pipeline with a parallel group lists only elements of a public type.
    /// </summary>
    public class AcceptingElement
        : FlowElementBase<AcceptingData, ElementPropertyMetaData>
    {
        private readonly Func<IEvidenceKeyFilter> _filter;
        private readonly string _key;

        public AcceptingElement(
            ILoggerFactory loggerFactory,
            Func<IEvidenceKeyFilter> filter,
            string key)
            : base(loggerFactory.CreateLogger<
                FlowElementBase<AcceptingData, ElementPropertyMetaData>>())
        {
            _filter = filter;
            _key = key;
        }

        public override string ElementDataKey => _key;

        public override IEvidenceKeyFilter EvidenceKeyFilter => _filter();

        public override IList<ElementPropertyMetaData> Properties =>
            new List<ElementPropertyMetaData>();

        protected override void ProcessInternal(IFlowData data)
        {
        }

        protected override void ManagedResourcesCleanup()
        {
        }

        protected override void UnmanagedResourcesCleanup()
        {
        }
    }
}
