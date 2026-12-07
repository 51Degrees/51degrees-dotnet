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
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace AspNetCore.Controllers
{
    public class HomeController : Controller
    {
        /// <summary>
        /// The properties the page shows that need a paid resource key. A
        /// free key has Country and none of these.
        /// </summary>
        public static readonly IReadOnlyList<string> PaidProperties =
            new[] { "State", "County", "Town", "Road" };

        /// <summary>
        /// The properties in <see cref="PaidProperties"/> that only a Pro or
        /// Bespoke resource key has. Town is in every paid key.
        /// </summary>
        public static readonly IReadOnlyCollection<string>
            ProOrBespokeProperties = new[] { "State", "County", "Road" };

        /// <summary>
        /// Says which of <see cref="PaidProperties"/> the resource key in use
        /// does not include and which key they need, for the page to follow
        /// with where to create one. A key's properties are chosen when it is
        /// created and cannot be changed afterwards, so the page says to
        /// create a key that includes them.
        /// </summary>
        /// <param name="missing">
        /// The missing properties, at least one, as
        /// <see cref="SortPaidProperties"/> gives them.
        /// </param>
        /// <returns>
        /// For example, "Town is not in the Resource Key in use. It needs a
        /// paid Resource Key".
        /// </returns>
        public static string NotInKey(IReadOnlyList<string> missing)
        {
            var one = missing.Count == 1;
            var pro = missing.Where(ProOrBespokeProperties.Contains).ToList();
            string tier;
            if (pro.Count == missing.Count)
            {
                tier = "a Pro or Bespoke Resource Key";
            }
            else if (pro.Count == 0)
            {
                tier = "a paid Resource Key";
            }
            else
            {
                tier = "a paid Resource Key, and " + JoinNames(pro) +
                    (pro.Count == 1 ? " needs" : " need") +
                    " a Pro or Bespoke one";
            }
            return JoinNames(missing) + (one ? " is" : " are") +
                " not in the Resource Key in use. " +
                (one ? "It needs " : "They need ") + tier;
        }

        /// <summary>
        /// The names as a list in words, with a comma before the last.
        /// </summary>
        private static string JoinNames(IReadOnlyList<string> names)
        {
            switch (names.Count)
            {
                case 1:
                    return names[0];
                case 2:
                    return $"{names[0]} and {names[1]}";
                default:
                    return string.Join(", ", names.Take(names.Count - 1)) +
                        ", and " + names[names.Count - 1];
            }
        }

        /// <summary>
        /// The view data entry holding the properties in
        /// <see cref="PaidProperties"/> that the resource key is known not
        /// to include.
        /// </summary>
        public const string MissingPaidProperties = "MissingPaidProperties";

        /// <summary>
        /// The view data entry holding the properties in
        /// <see cref="PaidProperties"/> that the resource key is known to
        /// include, so the page can read them.
        /// </summary>
        public const string IncludedPaidProperties = "IncludedPaidProperties";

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
            // Reading a property the key does not include throws, so the
            // page is told which of the paid properties the key has.
            var (missing, included) = SortPaidProperties(flowData.Pipeline);
            ViewData[MissingPaidProperties] = missing;
            ViewData[IncludedPaidProperties] = included;
            var data = flowData.Get<IGeoData>();
            return View(data);
        }

        /// <summary>
        /// Sorts <see cref="PaidProperties"/> into those the resource key is
        /// known not to include and those it is known to include. A property
        /// list that could not be fetched has no entry, which says nothing
        /// about the key either way, so both are then empty.
        /// </summary>
        public static (IReadOnlyList<string> Missing,
            IReadOnlyList<string> Included) SortPaidProperties(
            IPipeline pipeline)
        {
            if (pipeline.ElementAvailableProperties.TryGetValue(
                "location", out var properties) == false)
            {
                return (Array.Empty<string>(), Array.Empty<string>());
            }
            var included = PaidProperties
                .Where(p => properties.Keys.Any(k => string.Equals(
                    k, p, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            return (PaidProperties.Except(included).ToList(), included);
        }
    }
}
