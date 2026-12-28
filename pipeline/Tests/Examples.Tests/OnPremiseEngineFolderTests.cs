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

using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using Ex = Examples;

namespace FiftyOne.Pipeline.Examples.Tests;

/// <summary>
/// The on-premise engine example finds its data file beside itself, so it
/// runs from any folder, such as the repository root that the instructions
/// run every example from. The test changes the current folder of the
/// whole process, so it runs apart from the other tests.
/// </summary>
[TestClass]
[DoNotParallelize]
public class OnPremiseEngineFolderTests
{
    [TestMethod]
    public void OnPremiseEngine_RunFromAnotherFolder_FindsItsDataFile()
    {
        var previous = Directory.GetCurrentDirectory();
        var elsewhere = Directory.CreateTempSubdirectory();
        try
        {
            Directory.SetCurrentDirectory(elsewhere.FullName);
            Assert.IsFalse(File.Exists("starsigns.csv"),
                "The data file should not be in the folder the test runs in.");

            new Ex.OnPremiseEngine.Program().RunExample();
        }
        finally
        {
            Directory.SetCurrentDirectory(previous);
            elsewhere.Delete(true);
        }
    }
}
