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

namespace FiftyOne.Pipeline.Engines.FlowElements
{
    /// <summary>
    /// An element that knows the address of the client relay: the second
    /// client script, which the script the Pipeline serves loads so that it
    /// does the work in the browser and hands the values back.
    /// </summary>
    public interface IClientRelaySource
    {
        /// <summary>
        /// The address of the client relay's script, or null where there
        /// is none, for example with no resource key.
        /// </summary>
        string ClientRelayScriptUrl { get; }

        /// <summary>
        /// The address of the client relay's script for one page the
        /// server is about to serve, and the page id that page sends back
        /// beside what the relay hands it.
        /// </summary>
        /// <param name="pageId">
        /// The page id, or null where the page needs none.
        /// </param>
        /// <returns>
        /// The address, or null where there is no client relay.
        /// </returns>
        string IssueClientRelayScriptUrl(out string pageId);

        /// <summary>
        /// The address of the worker script the client relay uses, or
        /// null where there is none. A worker has to come from the page's
        /// own site, so the web integration serves a file there that
        /// loads this address.
        /// </summary>
        string ClientRelayWorkerUrl { get; }
    }
}
