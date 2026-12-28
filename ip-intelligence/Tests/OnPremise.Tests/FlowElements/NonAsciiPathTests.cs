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

using FiftyOne.IpIntelligence.Engine.OnPremise.FlowElements;
using FiftyOne.Pipeline.Engines;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;

namespace FiftyOne.IpIntelligence.OnPremise.Tests.Core.FlowElements
{
    /// <summary>
    /// The native code opens files by the path it is given in the system's
    /// own encoding, which on Windows is the ANSI code page, so a data file
    /// and a temporary folder whose paths hold a character outside ASCII,
    /// such as a user folder named after a person, still work.
    /// </summary>
    [TestClass]
    public class NonAsciiPathTests
    {
        private const string AsnDataFileName = "51Degrees-IPIV4AsnIpiV41.ipi";

        /// <summary>
        /// A folder name with a letter outside ASCII that the Windows ANSI
        /// code pages of western Europe hold.
        /// </summary>
        private const string FolderName = "Données";

        private sealed class ProductBuilder : IpiOnPremiseEngineBuilder
        {
            public ProductBuilder(ILoggerFactory loggerFactory) :
                base(loggerFactory)
            {
            }

            public string Read(string fileName) => GetProductFromFile(fileName);
        }

        [TestMethod]
        public void NonAsciiPath_DataFileAndTempFolder_EngineBuilds()
        {
            var root = Path.Combine(
                Path.GetTempPath(),
                $"{FolderName}-{Guid.NewGuid():N}");
            var dataDir = Directory.CreateDirectory(Path.Combine(root, "data"));
            var tempDir = Directory.CreateDirectory(Path.Combine(root, "temp"));
            try
            {
                var file = Path.Combine(dataDir.FullName, AsnDataFileName);
                File.Copy(
                    TestHelpers.Utils.GetFilePath(AsnDataFileName).FullName,
                    file);
                using (var loggerFactory = new LoggerFactory())
                {
                    var product = new ProductBuilder(loggerFactory).Read(file);
                    Assert.IsTrue(
                        product?.StartsWith("IPIV4", StringComparison.Ordinal)
                            == true,
                        $"The product read from '{file}' is '{product}'.");
                    using (var engine = new IpiOnPremiseEngineBuilder(
                            loggerFactory)
                        .SetPerformanceProfile(PerformanceProfiles.LowMemory)
                        .SetAutoUpdate(false)
                        .SetDataFileSystemWatcher(false)
                        .SetDataUpdateOnStartup(false)
                        .SetTempDirPath(tempDir.FullName)
                        .Build(file, true))
                    {
                        Assert.AreEqual(1, engine.DataFiles.Count);
                        Assert.IsTrue(
                            engine.Properties.Count > 0,
                            "The engine built from the copied file has no " +
                            "properties.");
                        // The native code gives back the paths it was
                        // given, so the paths it names must be found.
                        var temp = engine.DataFiles[0].TempDataFilePath;
                        Assert.IsTrue(
                            File.Exists(temp),
                            $"The temporary copy '{temp}' that the engine " +
                            "names does not exist.");
                    }
                }
            }
            finally
            {
                try
                {
                    Directory.Delete(root, true);
                }
                catch (IOException)
                {
                    // A file still held open is left for the system to
                    // clear with the rest of the temporary folder.
                }
            }
        }
    }
}
