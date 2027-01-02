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

using FiftyOne.Pipeline.JsonBuilder;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reflection;
using System.Runtime.Versioning;

namespace FiftyOne.Pipeline.JsonBuilderElementTests.Standard
{
    /// <summary>
    /// The other tests in this project are of the .NET Standard build only if
    /// that is the build it loads.
    /// </summary>
    [TestClass]
    public class AssemblyResolutionTests
    {
        /// <summary>
        /// The JSON builder under test was built for .NET Standard.
        /// </summary>
        [TestMethod]
        public void TheJsonBuilderTargetsNetStandard()
        {
            var framework = typeof(JsonText).Assembly
                .GetCustomAttribute<TargetFrameworkAttribute>();

            Assert.IsNotNull(framework);
            StringAssert.Contains(framework.FrameworkName, ".NETStandard");
        }
    }
}
