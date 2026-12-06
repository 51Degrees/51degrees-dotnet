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

using FiftyOne.DeviceDetection.Shared.FlowElements;
using FiftyOne.DeviceDetection.Shared.Services;
using FiftyOne.DeviceDetection.TestHelpers.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace FiftyOne.DeviceDetection.TestHelpers.FlowElements
{
    public class ProcessTests
    {
        public static void NoEvidence(IWrapper wrapper, IDataValidator validator)
        {
            using (var data = wrapper.Pipeline.CreateFlowData())
            {
                data.Process();
                validator.ValidateData(data, false);
            }
        }

        public static void EmptyUserAgent(IWrapper wrapper, IDataValidator validator)
        {
            using (var data = wrapper.Pipeline.CreateFlowData())
            {
                data.AddEvidence("header.user-agent", "")
                    .Process();
                validator.ValidateData(data, false);
            }
        }

        public static void NoHeaders(IWrapper wrapper, IDataValidator validator)
        {
            using (var data = wrapper.Pipeline.CreateFlowData())
            {
                data.AddEvidence("irrelevant.evidence", "some evidence")
                    .Process();
                validator.ValidateData(data, false);
            }
        }

        public static void NoUsefulHeaders(IWrapper wrapper, IDataValidator validator)
        {
            using (var data = wrapper.Pipeline.CreateFlowData())
            {
                data.AddEvidence("header.irrelevant-header", "some evidence")
                    .Process();
                validator.ValidateData(data, false);
            }
        }

        public static void CaseInsensitiveEvidenceKeys(IWrapper wrapper, IDataValidator validator)
        {
            using (var data = wrapper.Pipeline.CreateFlowData())
            {
                data.AddEvidence("header.USER-AGENT", Constants.MobileUserAgent)
                    .Process();
                validator.ValidateData(data);
            }
        }

        public static void ProfileOverride(IWrapper wrapper, IDataValidator validator)
        {
            string[] profileIds = { "12280", "17779", "17470", "18092" };
            using (var data = wrapper.Pipeline.CreateFlowData())
            {
                data.AddEvidence("header.user-agent", "some user agent")
                    .AddEvidence(Shared.Constants.EVIDENCE_PROFILE_IDS_KEY, string.Join("|", profileIds))
                    .Process();
                validator.ValidateProfileIds(data, profileIds);
            }
        }

        public static void ProfileOverrideNoHeaders(IWrapper wrapper, IDataValidator validator)
        {
            string[] profileIds = { "12280", "17779", "17470", "18092" };
            using (var data = wrapper.Pipeline.CreateFlowData())
            {
                data.AddEvidence(Shared.Constants.EVIDENCE_PROFILE_IDS_KEY, string.Join("|", profileIds))
                    .Process();
                validator.ValidateProfileIds(data, profileIds);
            }
        }

        public static void DeviceId(IWrapper wrapper, IDataValidator validator)
        {
            string[] profileIds = { "12280", "17779", "17470", "18092" };
            using (var data = wrapper.Pipeline.CreateFlowData())
            {
                data.AddEvidence(Shared.Constants.EVIDENCE_PROFILE_IDS_KEY, string.Join("-", profileIds))
                    .Process();
                validator.ValidateProfileIds(data, profileIds);
            }
        }

        public static void MetaDataService_DefaultProfilesIds(IWrapper wrapper)
        {
            var service = new MetaDataService(
                wrapper.Pipeline.FlowElements
                    .Where(e => typeof(IOnPremiseDeviceDetectionEngine).IsAssignableFrom(e.GetType()))
                    .Cast<IOnPremiseDeviceDetectionEngine>()
                    .ToArray());
            var defaultProfiles = service.DefaultProfilesIds();
            // Expect 5 components:
            // hardware, platform, browser, crawler and metrics.
            // metrics does not actually exist in the data file and
            // does not have a default profile so it will be null.
            Assert.HasCount(5, defaultProfiles);
            Assert.IsTrue(defaultProfiles.ContainsKey(1));
            Assert.IsTrue(defaultProfiles.ContainsKey(2));
            Assert.IsTrue(defaultProfiles.ContainsKey(3));
            Assert.IsTrue(defaultProfiles.ContainsKey(4));
            Assert.IsTrue(defaultProfiles.ContainsKey(255));
            // The default profile ids are renumbered when the data file is
            // rebuilt, so check the shape, not the numbers: each of the four
            // components has a non-zero default profile, the four are distinct,
            // and each profile belongs to its own component.
            foreach (byte component in new byte[] { 1, 2, 3, 4 })
            {
                Assert.IsNotNull(defaultProfiles[component]);
                Assert.AreNotEqual((uint)0, defaultProfiles[component].Value);
                Assert.AreEqual(component,
                    service.ComponentIdForProfile(defaultProfiles[component].Value));
            }
            Assert.AreEqual(4, new[]
            {
                defaultProfiles[1], defaultProfiles[2],
                defaultProfiles[3], defaultProfiles[4]
            }.Distinct().Count());
            Assert.IsNull(defaultProfiles[255]);
        }

        public static void MetaDataService_DefaultProfileIdForComponent(IWrapper wrapper)
        {
            var service = new MetaDataService(
                wrapper.Pipeline.FlowElements
                    .Where(e => typeof(IOnPremiseDeviceDetectionEngine).IsAssignableFrom(e.GetType()))
                    .Cast<IOnPremiseDeviceDetectionEngine>()
                    .ToArray());
            var defaultProfile1 = service.DefaultProfileIdForComponent(1);
            var defaultProfile99 = service.DefaultProfileIdForComponent(99);
            var defaultProfile255 = service.DefaultProfileIdForComponent(255);
            // Expect 5 components:
            // hardware, platform, browser, crawler and metrics.
            // metrics does not actually exist in the data file and
            // does not have a default profile so it will be null.
            // The id is renumbered when the data file is rebuilt, so check the
            // shape, not the number: component 1 has a non-zero default profile,
            // the same one the service's map holds.
            Assert.IsNotNull(defaultProfile1);
            Assert.AreNotEqual((uint)0, defaultProfile1.Value);
            Assert.AreEqual(service.DefaultProfilesIds()[1], defaultProfile1);
            Assert.IsNull(defaultProfile99);
            Assert.IsNull(defaultProfile255);
        }

        public static void MetaDataService_ComponentIdForProfile(IWrapper wrapper)
        {
            var service = new MetaDataService(
                wrapper.Pipeline.FlowElements
                    .Where(e => typeof(IOnPremiseDeviceDetectionEngine).IsAssignableFrom(e.GetType()))
                    .Cast<IOnPremiseDeviceDetectionEngine>()
                    .ToArray());
            var defaultProfiles = service.DefaultProfilesIds();
            // The profile ids are renumbered when the data file is rebuilt, so
            // feed the ids the service itself reports and check each maps back
            // to its own component, rather than keying on literal ids.
            foreach (byte component in new byte[] { 1, 2, 3, 4 })
            {
                Assert.IsNotNull(defaultProfiles[component]);
                Assert.AreEqual(component,
                    service.ComponentIdForProfile(defaultProfiles[component].Value));
            }
            // An id no profile has maps to no component.
            Assert.IsNull(service.ComponentIdForProfile(999999999));
            Assert.IsNull(service.ComponentIdForProfile(0));
        }
    }
}
