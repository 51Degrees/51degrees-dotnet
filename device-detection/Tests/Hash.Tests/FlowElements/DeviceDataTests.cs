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

using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.Data;
using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.FlowElements;
using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.Interop;
using FiftyOne.DeviceDetection.Hash.Engine.OnPremise.Wrappers;
using FiftyOne.Pipeline.Engines;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using FiftyOne.Pipeline.Engines.Services;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using FiftyOne.Pipeline.Core.Data.Types;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace FiftyOne.DeviceDetection.Hash.Tests.FlowElements
{
    [TestClass]
    public class DeviceDataTests : TestsBase
    {
        private static readonly Mock<ILogger<AspectDataBase>> _logger =
            new Mock<ILogger<AspectDataBase>>();

        // One for each test, because the tests run in parallel and each
        // sets the mock up.
        private Mock<IMissingPropertyService> _missingPropertyService;

        [TestInitialize]
        public override void Init()
        {
            base.Init();
            InitWrapperAndUserAgents(PerformanceProfiles.HighPerformance);
            _missingPropertyService = new Mock<IMissingPropertyService>();
            var reason = new MissingPropertyResult();
            reason.Description = "test description";
            reason.Reason = MissingPropertyReason.PropertyExcludedFromEngineConfiguration;
            _missingPropertyService.Setup(s => s.GetMissingPropertyReason(
                It.IsAny<string>(),
                It.IsAny<IReadOnlyList<IAspectEngine>>()))
                .Returns(reason);
            _missingPropertyService.Setup(s => s.GetMissingPropertyReason(
                It.IsAny<string>(),
                It.IsAny<IReadOnlyList<IAspectEngine>>(),
                It.IsAny<IAspectData>()))
                .Returns(reason);
        }

        [TestCleanup]
        public override void Cleanup()
        {
            base.Cleanup();
        }

        /// <summary>
        /// Check that a DeviceData is closed by the FlowData which contains it,
        /// and that it in turn closes the native results.
        /// </summary>
        [TestMethod]
        public void DeviceData_ResultsClose()
        {
            using (var flowData = Wrapper.Pipeline.CreateFlowData())
            {
                var data = new DeviceDataHash(
                    _logger.Object,
                    flowData.Pipeline,
                    Wrapper.GetEngine() as DeviceDetectionHashEngine,
                    _missingPropertyService.Object);

                var results = new Mock<IResultsSwigWrapper>();
                data.SetResults(results.Object);
                flowData.GetOrAdd(
                    Wrapper.GetEngine().ElementDataKey,
                    (p) => { return data; });
                flowData.Dispose();
                results.Verify(r => r.Dispose(), Times.Once);
            }
        }

        /// <summary>
        /// Check that Drift adds the drift of every native result, one per
        /// component, as the specification describes and the native results
        /// do.
        /// </summary>
        [TestMethod]
        public void DeviceData_Drift_IsTheSumOfTheResults()
        {
            using (var flowData = Wrapper.Pipeline.CreateFlowData())
            {
                var data = new DeviceDataHash(
                    _logger.Object,
                    flowData.Pipeline,
                    Wrapper.GetEngine() as DeviceDetectionHashEngine,
                    _missingPropertyService.Object);

                var hardware = new Mock<IResultsSwigWrapper>();
                hardware.Setup(r => r.getDrift()).Returns(3);
                var browser = new Mock<IResultsSwigWrapper>();
                browser.Setup(r => r.getDrift()).Returns(5);
                data.SetResults(hardware.Object);
                data.SetResults(browser.Object);

                Assert.AreEqual(8, data.Drift.Value);
            }
        }

        /// </summary>
        /// <param name="data">instance to call method on</param>
        /// <param name="results">results to be checked</param>
        /// <param name="getMethod">to call on the data</param>
        /// <param name="expectedCount">number of calls to results</param>
        private void verifyCallsToContainsProperty(
            DeviceDataHash data,
            Mock<IResultsSwigWrapper> results,
            MethodInfo getMethod,
            int expectedCount)
        {
            results.Invocations.Clear();

            getMethod.Invoke(data, new object[] { "InvalidProperty" });
            results.Verify(r => r.containsProperty(
                It.IsAny<string>()),
                Times.Exactly(expectedCount));
        }

        /// <summary>
        /// Configure the mock native results to return an empty value for
        /// all getter types.
        /// </summary>
        /// <param name="results">The results to set up</param>
        private void ConfigureNativeGettersNoValue(
            Mock<IResultsSwigWrapper> results)
        {
            var stringValue = new Mock<IValueSwigWrapper<string>>();
            var boolValue = new Mock<IValueSwigWrapper<bool>>();
            var intValue = new Mock<IValueSwigWrapper<int>>();
            var doubleValue = new Mock<IValueSwigWrapper<double>>();
            var vectorValue = new Mock<IValueSwigWrapper<VectorStringSwig>>();

            stringValue.Setup(v => v.hasValue()).Returns(false);
            boolValue.Setup(v => v.hasValue()).Returns(false);
            intValue.Setup(v => v.hasValue()).Returns(false);
            doubleValue.Setup(v => v.hasValue()).Returns(false);
            vectorValue.Setup(v => v.hasValue()).Returns(false);

            results.Setup(r => r.getValueAsString(It.IsAny<string>())).Returns(stringValue.Object);
            results.Setup(r => r.getValueAsBool(It.IsAny<string>())).Returns(boolValue.Object);
            results.Setup(r => r.getValueAsInteger(It.IsAny<string>())).Returns(intValue.Object);
            results.Setup(r => r.getValueAsDouble(It.IsAny<string>())).Returns(doubleValue.Object);
            results.Setup(r => r.getValues(It.IsAny<string>())).Returns(vectorValue.Object);
        }

        /// <summary>
        /// With one set of results, every read through a native value object
        /// goes by the property's position in the engine's table, being the
        /// read a typed getter falls back to when the fast read by name finds
        /// no value, and every list read. The reads by name answer with no
        /// value, so a read by name would show here as no value.
        /// </summary>
        [TestMethod]
        public void DeviceData_ValueObjectReadsGoByPosition()
        {
            using (var flowData = Wrapper.Pipeline.CreateFlowData())
            {
                var engine = (DeviceDetectionHashEngine)Wrapper.GetEngine();
                var name = engine.PropertyIndexes.Keys.First();
                var index = engine.PropertyIndexes[name];
                var data = new DeviceDataHash(
                    _logger.Object,
                    flowData.Pipeline,
                    engine,
                    _missingPropertyService.Object);
                var results = new Mock<IResultsSwigWrapper>();
                ConfigureNativeGettersNoValue(results);
                ConfigureNativeGettersByIndex(results, index);
                data.SetResults(results.Object);

                Assert.IsTrue(Read<bool>(data, "GetValueAsBool", name).Value);
                Assert.AreEqual(7, Read<int>(data, "GetValueAsInteger", name).Value);
                Assert.AreEqual(1.5, Read<double>(data, "GetValueAsDouble", name).Value);
                Assert.AreEqual("by position", Read<string>(data, "GetValueAsString", name).Value);
                Assert.AreEqual(
                    "by position",
                    Read<JavaScript>(data, "GetValueAsJavaScript", name).Value.ToString());
                CollectionAssert.AreEqual(
                    new[] { "by position" },
                    data.GetValues(name).Value.ToArray());

                results.Verify(r => r.getValueAsBool(It.IsAny<string>()), Times.Never);
                results.Verify(r => r.getValueAsInteger(It.IsAny<string>()), Times.Never);
                results.Verify(r => r.getValueAsDouble(It.IsAny<string>()), Times.Never);
                results.Verify(r => r.getValueAsString(It.IsAny<string>()), Times.Never);
                results.Verify(r => r.getValues(It.IsAny<string>()), Times.Never);
            }
        }

        /// <summary>
        /// With more than one set of results, the results read may come from
        /// another engine, whose positions differ, so every read goes by name.
        /// </summary>
        [TestMethod]
        public void DeviceData_ValueObjectReadsGoByNameWithSeveralResults()
        {
            using (var flowData = Wrapper.Pipeline.CreateFlowData())
            {
                var engine = (DeviceDetectionHashEngine)Wrapper.GetEngine();
                var name = engine.PropertyIndexes.Keys.First();
                var data = new DeviceDataHash(
                    _logger.Object,
                    flowData.Pipeline,
                    engine,
                    _missingPropertyService.Object);
                var first = new Mock<IResultsSwigWrapper>();
                ConfigureNativeGettersNoValue(first);
                first.Setup(r => r.containsProperty(name)).Returns(true);
                var second = new Mock<IResultsSwigWrapper>();
                ConfigureNativeGettersNoValue(second);
                data.SetResults(first.Object);
                data.SetResults(second.Object);

                Read<bool>(data, "GetValueAsBool", name);
                data.GetValues(name);

                first.Verify(r => r.getValueAsBool(name), Times.Once);
                first.Verify(r => r.getValues(name), Times.Once);
                first.Verify(r => r.getValueAsBool(It.IsAny<int>()), Times.Never);
                first.Verify(r => r.getValues(It.IsAny<int>()), Times.Never);
            }
        }

        /// <summary>
        /// Call one of the protected typed getters of the data.
        /// </summary>
        private static IAspectPropertyValue<T> Read<T>(
            DeviceDataHash data,
            string getter,
            string propertyName)
        {
            return (IAspectPropertyValue<T>)typeof(DeviceDataHash)
                .GetMethod(
                    getter,
                    BindingFlags.Instance | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(string) },
                    null)
                .Invoke(data, new object[] { propertyName });
        }

        /// <summary>
        /// Configure the mock native results to give a value for every getter
        /// that takes the given required property index.
        /// </summary>
        private static void ConfigureNativeGettersByIndex(
            Mock<IResultsSwigWrapper> results,
            int index)
        {
            var stringValue = new Mock<IValueSwigWrapper<string>>();
            stringValue.Setup(v => v.hasValue()).Returns(true);
            stringValue.Setup(v => v.getValue()).Returns("by position");
            var boolValue = new Mock<IValueSwigWrapper<bool>>();
            boolValue.Setup(v => v.hasValue()).Returns(true);
            boolValue.Setup(v => v.getValue()).Returns(true);
            var intValue = new Mock<IValueSwigWrapper<int>>();
            intValue.Setup(v => v.hasValue()).Returns(true);
            intValue.Setup(v => v.getValue()).Returns(7);
            var doubleValue = new Mock<IValueSwigWrapper<double>>();
            doubleValue.Setup(v => v.hasValue()).Returns(true);
            doubleValue.Setup(v => v.getValue()).Returns(1.5);
            var vectorValue = new Mock<IValueSwigWrapper<VectorStringSwig>>();
            vectorValue.Setup(v => v.hasValue()).Returns(true);
            vectorValue.Setup(v => v.getValue()).Returns(() =>
            {
                var vector = new VectorStringSwig();
                vector.Add("by position");
                return vector;
            });

            results.Setup(r => r.getValueAsString(index)).Returns(stringValue.Object);
            results.Setup(r => r.getValueAsBool(index)).Returns(boolValue.Object);
            results.Setup(r => r.getValueAsInteger(index)).Returns(intValue.Object);
            results.Setup(r => r.getValueAsDouble(index)).Returns(doubleValue.Object);
            results.Setup(r => r.getValues(index)).Returns(vectorValue.Object);
        }

        /// <summary>
        /// Check that when there is only one native result, the
        /// <see cref="IResultsSwigWrapper.containsProperty(string)"/> method is
        /// not called when calling the protected get methods.
        /// </summary>
        [TestMethod]
        public void DeviceData_ContainsProperty_SingleResult()
        {
            using (var flowData = Wrapper.Pipeline.CreateFlowData())
            {
                var data = new DeviceDataHash(
                    _logger.Object,
                    flowData.Pipeline,
                    (DeviceDetectionHashEngine)Wrapper.GetEngine(),
                    _missingPropertyService.Object);

                var results = new Mock<IResultsSwigWrapper>();
                ConfigureNativeGettersNoValue(results);

                results.Setup(r => r.containsProperty(It.IsAny<string>()))
                    .Returns(false);
                data.SetResults(results.Object);

                foreach (var method in data.GetType().GetMethods())
                {
                    if (method.Name.StartsWith("getValue") &&
                        method.GetParameters().Length == 1 &&
                        method.GetParameters()[0].ParameterType.Equals(typeof(string)))
                    {
                        verifyCallsToContainsProperty(
                            data,
                            results,
                            method,
                            0);
                    }
                }
            }
        }

        /// <summary>
        /// Check that when there are multiple native results, the
        /// <see cref="IResultsSwigWrapper.containsProperty(string)"/> method is
        /// called once when calling the protected get methods.
        /// </summary>
        [TestMethod]
        public void DeviceData_ContainsProperty_MultipleResults()
        {
            using (var flowData = Wrapper.Pipeline.CreateFlowData())
            {
                var data = new DeviceDataHash(
                    _logger.Object,
                    flowData.Pipeline,
                    (DeviceDetectionHashEngine)Wrapper.GetEngine(),
                    _missingPropertyService.Object);

                var results1 = new Mock<IResultsSwigWrapper>();
                ConfigureNativeGettersNoValue(results1);
                results1.Setup(r => r.containsProperty(It.IsAny<string>()))
                    .Returns(false);
                var results2 = new Mock<IResultsSwigWrapper>();
                ConfigureNativeGettersNoValue(results2);
                results2.Setup(r => r.containsProperty(It.IsAny<string>()))
                    .Returns(false);

                data.SetResults(results1.Object);
                data.SetResults(results2.Object);

                foreach (var method in data.GetType().GetMethods())
                {
                    if (method.Name.StartsWith("getValue") &&
                        method.GetParameters().Length == 1 &&
                        method.GetParameters()[0].Equals(typeof(string)))
                    {
                        verifyCallsToContainsProperty(
                            data,
                            results1,
                            method,
                            1);
                        verifyCallsToContainsProperty(
                            data,
                            results2,
                            method,
                            1);
                    }
                }
            }
        }

        /// <summary>
        /// Check that when there is only one native results, the
        /// <see cref="IResultsSwigWrapper.containsProperty(string)"/> method
        /// is called once when calling the public get method, and a
        /// <see cref="PropertyMissingException"/> is thrown when it
        /// does not find the property.
        /// </summary>
        [TestMethod]
        public void DeviceData_MissingProperty_SingleResult()
        {
            using (var flowData = Wrapper.Pipeline.CreateFlowData())
            {
                var data = new DeviceDataHash(
                    _logger.Object,
                    flowData.Pipeline,
                    (DeviceDetectionHashEngine)Wrapper.GetEngine(),
                    _missingPropertyService.Object);

                var results = new Mock<IResultsSwigWrapper>();
                results.Setup(r => r.containsProperty(It.IsAny<string>()))
                    .Returns(false);
                data.SetResults(results.Object);

                try
                {
                    _ = data["Invalid"];
                    Assert.Fail("A missing property exception should have been thrown");
                }
                catch (PropertyMissingException e)
                {
                    Assert.AreEqual("test description", e.Message);
                }
                results.Verify(r => r.containsProperty(It.IsAny<string>()), Times.Once);
            }
        }

        /// <summary>
        /// Check that when there are multiple native results, the
        /// <see cref="IResultsSwigWrapper.containsProperty(string)"/> method is
        /// called oncewhen calling the public get method, and a
        /// <see cref="PropertyMissingException"/> is thrown when none
        /// contain the property.
        /// </summary>
        [TestMethod]
        public void DeviceData_MissingProperty_MultipleResults()
        {
            using (var flowData = Wrapper.Pipeline.CreateFlowData())
            {
                var data = new DeviceDataHash(
                    _logger.Object,
                    flowData.Pipeline,
                    (DeviceDetectionHashEngine)Wrapper.GetEngine(),
                    _missingPropertyService.Object);

                var results1 = new Mock<IResultsSwigWrapper>();
                results1.Setup(r => r.containsProperty(It.IsAny<string>()))
                    .Returns(false);
                var results2 = new Mock<IResultsSwigWrapper>();
                results2.Setup(r => r.containsProperty(It.IsAny<string>()))
                    .Returns(false);

                data.SetResults(results1.Object);
                data.SetResults(results2.Object);

                try
                {
                    _ = data["Invalid"];
                    Assert.Fail("A missing property exception should have been thrown");
                }
                catch (PropertyMissingException e)
                {
                    Assert.AreEqual("test description", e.Message);
                }
                results1.Verify(r => r.containsProperty(It.IsAny<string>()), Times.Once);
                results2.Verify(r => r.containsProperty(It.IsAny<string>()), Times.Once);

            }
        }

        /// <summary>
        /// Call a method and check that an <see cref="InvalidOperationException"/>
        /// is thrown.
        /// </summary>
        /// <param name="instance">Instance to call the method on</param>
        /// <param name="methodCall">Lambda to call on instance</param>
        private void CheckThrowsInvalidOperation(
            DeviceDataHash instance,
            Func<DeviceDataHash, object> methodCall)
        {
            try
            {
                methodCall(instance);
                Assert.Fail("An exception was not thrown by even though the instance " +
                    "was closed.");
            }
            catch (Exception e)
            {
                if (e.GetType().Equals(typeof(InvalidOperationException)) ||
                    (e.InnerException != null && e.InnerException.GetType().Equals(typeof(InvalidOperationException))))
                {
                    // This is the exception we want.
                }
                else
                {
                    throw;
                }
            }
        }

        /// <summary>
        /// Check that once a <see cref="DeviceDataHash"/> instance has been
        /// closed, an <see cref="InvalidOperationException"/> is throw when
        /// calling get methods.
        /// </summary>
        [TestMethod]
        public void DeviceData_Closed()
        {
            using (var flowData = Wrapper.Pipeline.CreateFlowData())
            {
                var data = new DeviceDataHash(
                    _logger.Object,
                    flowData.Pipeline,
                    (DeviceDetectionHashEngine)Wrapper.GetEngine(),
                    _missingPropertyService.Object);

                var results = new Mock<IResultsSwigWrapper>();
                data.SetResults(results.Object);

                data.Dispose();

                CheckThrowsInvalidOperation(
                    data,
                    (d) => d["ismobile"]);
                CheckThrowsInvalidOperation(
                    data,
                    (d) => d.IsMobile);
                CheckThrowsInvalidOperation(
                    data,
                    (d) => d.AsDictionary());
            }
        }
    }
}
