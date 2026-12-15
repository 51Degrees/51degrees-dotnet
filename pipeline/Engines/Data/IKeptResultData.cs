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

namespace FiftyOne.Pipeline.Engines.Data
{
    /// <summary>
    /// Element data with a result for the web integration to keep in the
    /// browser, so that later requests from the same browser carry it.
    /// The value is opaque: only the element that made it can read it.
    /// The web integration writes it as a cookie the page's scripts
    /// cannot read.
    /// </summary>
    public interface IKeptResultData
    {
        /// <summary>
        /// The name of the cookie the kept result goes in.
        /// </summary>
        string KeptResultCookieName { get; }

        /// <summary>
        /// The kept result, or null where this request has nothing new
        /// to keep.
        /// </summary>
        string KeptResultCookieValue { get; }

        /// <summary>
        /// How long the browser keeps the result for, in seconds.
        /// </summary>
        int KeptResultLifetimeSeconds { get; }

        /// <summary>
        /// True where this request carried a kept result that could be
        /// read. Where it is false the browser holds no kept result, so
        /// the work in the browser has to be done again.
        /// </summary>
        bool HasKeptResult { get; }
    }
}
