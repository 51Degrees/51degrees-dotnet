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

using FiftyOne.IpIntelligence.Shared;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace FiftyOne.IpIntelligence.Tests.Core
{
    [TestClass]
    public class GeneratedDataTests
    {
        /// <summary>
        /// ci/generate-accessors.ps1 writes the whole file of this class when
        /// a data file changes. Code written by hand goes in another file.
        /// </summary>
        [TestMethod]
        public void IpIntelligenceData_HasNoMethods()
        {
            var methods = typeof(IpIntelligenceData)
                .GetMethods(
                    BindingFlags.DeclaredOnly | BindingFlags.Instance |
                    BindingFlags.Static | BindingFlags.Public |
                    BindingFlags.NonPublic)
                .Where(m => m.IsSpecialName == false &&
                    m.IsDefined(typeof(CompilerGeneratedAttribute)) == false)
                .Select(m => m.Name);

            Assert.AreEqual("", string.Join(", ", methods));
        }
    }
}
