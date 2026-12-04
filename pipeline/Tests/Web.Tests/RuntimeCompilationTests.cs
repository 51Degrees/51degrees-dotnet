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

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace FiftyOne.Pipeline.Web.Tests;

/// <summary>
/// AddFiftyOne turns on Razor runtime compilation for the app's views, so
/// an app whose views rely on it keeps working.
/// </summary>
[TestClass]
public class RuntimeCompilationTests
{
    private const string RuntimeCompilationAssembly =
        "Microsoft.AspNetCore.Mvc.Razor.RuntimeCompilation";

    /// <summary>
    /// The services AddFiftyOne registers include those of Razor runtime
    /// compilation.
    /// </summary>
    [TestMethod]
    public void AddFiftyOne_RegistersRuntimeCompilation()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        services.AddFiftyOne(new ConfigurationBuilder().Build());

        Assert.IsTrue(
            services.Any(d =>
                (d.ImplementationType ?? d.ServiceType).Assembly
                    .GetName().Name == RuntimeCompilationAssembly),
            "AddFiftyOne should turn on Razor runtime compilation.");
    }
}
