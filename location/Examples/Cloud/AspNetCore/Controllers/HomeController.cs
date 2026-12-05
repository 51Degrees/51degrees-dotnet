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
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using FiftyOne.GeoLocation.Core.Data;
using FiftyOne.Pipeline.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace AspNetCore.Controllers
{
    public class HomeController : Controller
    {
        /// <summary>
        /// The view data entry that is true when the resource key does not
        /// include Road, which needs a paid key.
        /// </summary>
        public const string PaidPropertyMissing = "PaidPropertyMissing";

        /// <summary>
        /// The view data entry that is true when the resource key is known
        /// to include Road, so the page can read it.
        /// </summary>
        public const string RoadAvailable = "RoadAvailable";

        private IFlowDataProvider _flow;

        public HomeController(IFlowDataProvider flow)
        {
            _flow = flow;
        }

        public IActionResult Index()
        {
            // A Flow Data cannot be used by two threads at once. Work handed to
            // another thread or task gets the values it needs, read here on the
            // request's thread, not the Flow Data.
            var flowData = _flow.GetFlowData();
            // Road needs a paid resource key, and reading a property the key
            // does not include throws, so the page is told whether the key
            // has it. A property list that could not be fetched has no
            // entry, which says nothing about the key either way.
            var known = flowData.Pipeline.ElementAvailableProperties
                .TryGetValue("location", out var properties);
            var hasRoad = known && properties.Keys.Any(k => string.Equals(
                k, "Road", StringComparison.OrdinalIgnoreCase));
            ViewData[PaidPropertyMissing] = known && hasRoad == false;
            ViewData[RoadAvailable] = hasRoad;
            var data = flowData.Get<IGeoData>();
            return View(data);
        }
    }
}
