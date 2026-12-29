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

using System.Net.Http;
using System.Threading;

namespace FiftyOne.Pipeline.AgentSignature.Keys
{
    /// <summary>
    /// A request of a fetch, which carries the fetch's limit to where the
    /// connection for it is made. The limit belongs to the request, so
    /// fetches that share a client share no limit.
    /// </summary>
    internal sealed class FetchRequest : HttpRequestMessage
    {
        private int _addressCount;

        /// <summary>
        /// The limit of the fetch the request is part of.
        /// </summary>
        public FetchLimit Limit { get; }

        /// <summary>
        /// The number of the host's addresses that passed the check, or zero
        /// where no connection was made for this request. The connection can
        /// be made on another thread.
        /// </summary>
        public int AddressCount
        {
            get => Volatile.Read(ref _addressCount);
            set => Volatile.Write(ref _addressCount, value);
        }

        /// <summary>
        /// A GET request.
        /// </summary>
        /// <param name="url">The address to fetch.</param>
        /// <param name="limit">The limit of the fetch.</param>
        public FetchRequest(string url, FetchLimit limit)
            : base(HttpMethod.Get, url)
        {
            Limit = limit;
        }
    }
}
