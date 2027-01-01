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

using System;

namespace FiftyOne.Pipeline.CloudRequestEngine.FlowElements
{
    /// <summary>
    /// What one page needs so that its sealed Human Confidence result can
    /// be redeemed, from
    /// <see cref="CloudRequestEngine.IssueHumanConfidencePage"/>, once for
    /// each page the server serves.
    /// <para>
    /// The page loads the cloud service's client script from
    /// <see cref="ScriptUrl"/>, which carries the page's transaction, so
    /// the page itself sends the transaction to the cloud service, and the
    /// sealed result the page gets is bound to it. The page sends
    /// <see cref="Id"/> back as the parameter humanconfidencepage beside
    /// the sealed result, and the engine redeems it with the transaction
    /// it kept for that page id. The transaction is only ever in the
    /// script's address, so this class offers no member that gives it.
    /// </para>
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/features/human-confidence.md#the-transaction">Specification</see>
    /// </summary>
    public sealed class HumanConfidencePage
    {
        /// <summary>
        /// The query parameter of the client script's address that carries
        /// the transaction.
        /// </summary>
        private const string TRANSACTION_PARAMETER = "transaction";

        private readonly string _transaction;

        internal HumanConfidencePage(string id, string transaction)
        {
            Id = id;
            _transaction = transaction;
        }

        /// <summary>
        /// The page id, which the page sends back as humanconfidencepage
        /// beside its sealed result. It is only a handle, so it can be
        /// written into the page.
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// The address of the cloud service's client script for this page,
        /// with the page's transaction added as the parameter transaction.
        /// </summary>
        /// <param name="cloudEndpoint">
        /// The cloud service's API base, such as
        /// <a href="https://cloud.51degrees.com/api-docs/index.html">https://cloud.51degrees.com/api/v4/</a>
        /// </param>
        /// <param name="resourceKey">The Resource Key of the page.</param>
        /// <returns>The address to load the client script from.</returns>
        public string ScriptUrl(string cloudEndpoint, string resourceKey)
        {
            if (string.IsNullOrWhiteSpace(cloudEndpoint))
            {
                throw new ArgumentNullException(nameof(cloudEndpoint));
            }
            if (string.IsNullOrWhiteSpace(resourceKey))
            {
                throw new ArgumentNullException(nameof(resourceKey));
            }
            var trimmed = cloudEndpoint.Trim();
            var baseUrl = trimmed.EndsWith("/", StringComparison.Ordinal)
                ? trimmed
                : trimmed + "/";
            return baseUrl + Uri.EscapeDataString(resourceKey.Trim()) +
                ".js?" + TRANSACTION_PARAMETER + "=" +
                Uri.EscapeDataString(_transaction);
        }

        /// <summary>
        /// The page id alone, so a log of the page never holds the
        /// transaction.
        /// </summary>
        /// <returns>A description of the page.</returns>
        public override string ToString() =>
            $"{nameof(HumanConfidencePage)}({Id})";
    }
}
