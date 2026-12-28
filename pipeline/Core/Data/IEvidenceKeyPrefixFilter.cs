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

namespace FiftyOne.Pipeline.Core.Data
{
    /// <summary>
    /// An <see cref="IEvidenceKeyFilter"/> that can also say that it does not
    /// include a key from the two parts of the key, before the key is built.
    /// The ASP.NET Core integration asks this first, so a key that nothing
    /// wants is not built.
    /// </summary>
    /// <remarks>
    /// A filter does not have to implement this. One that does not is taken
    /// to answer true to both questions.
    /// <para>
    /// False says that <see cref="IEvidenceKeyFilter.Include(string)"/> is
    /// false as well, and evidence is lost where that is wrong. True only
    /// means that Include has to be asked, so a filter that cannot tell
    /// answers true.
    /// </para>
    /// <para>
    /// The prefix and the name are compared with the same letter case rule
    /// as Include compares whole keys. A filter whose Include finds
    /// 'Query.Name' and 'query.name' the same finds their parts the same.
    /// </para>
    /// </remarks>
    public interface IEvidenceKeyPrefixFilter : IEvidenceKeyFilter
    {
        /// <summary>
        /// Check if this filter might include any key that starts with the
        /// prefix.
        /// </summary>
        /// <param name="prefix">
        /// The start of the keys with its separator, such as 'query.'.
        /// </param>
        /// <returns>
        /// False if no key that starts with the prefix is included.
        /// </returns>
        bool MightIncludeAny(string prefix);

        /// <summary>
        /// Check if this filter might include the key made of the prefix
        /// followed by the name.
        /// </summary>
        /// <param name="prefix">
        /// The start of the key with its separator, such as 'header.'.
        /// </param>
        /// <param name="name">
        /// The rest of the key, such as 'user-agent'. It is never null, and
        /// is empty where the request's value has no name.
        /// </param>
        /// <returns>
        /// False if the key is not included.
        /// </returns>
        bool MightInclude(string prefix, string name);
    }
}
