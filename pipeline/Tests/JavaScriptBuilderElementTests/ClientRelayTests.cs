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

using FiftyOne.Common.TestHelpers;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Core.TypedMap;
using FiftyOne.Pipeline.Engines.FlowElements;
using FiftyOne.Pipeline.JavaScriptBuilder.Data;
using FiftyOne.Pipeline.JavaScriptBuilder.FlowElement;
using FiftyOne.Pipeline.JsonBuilder.Data;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;

namespace FiftyOne.Pipeline.JavaScript.Tests
{
    /// <summary>
    /// The client relay. Where it is turned on and an element in the
    /// Pipeline gives the address of a second client script, the script
    /// the builder renders carries that address, the name of the object
    /// the second script creates and the page id to send back. Otherwise
    /// the script is rendered as it always has been.
    /// </summary>
    [TestClass]
    public class ClientRelayTests
    {
        private const string ScriptUrl =
            "https://cloud.example.test/api/v4/resource_key.js";
        private const string Transaction = "?transaction=0123abcd";
        private const string PageId = "fedcba9876543210fedcba9876543210";

        private delegate bool TryGetDelegate(string key, out object value);

        private delegate bool TryGetElementDataDelegate(
            string key, out IElementData value);

        [TestMethod]
        public void OffByDefault_NothingIsRendered()
        {
            var source = Source(ScriptUrl + Transaction, PageId);

            var script = Render(null, Pipeline(source));

            Assert.DoesNotContain(ScriptUrl, script);
            Assert.DoesNotContain(PageId, script);
            Assert.DoesNotContain("fodCloud", script);
            source.Verify(
                s => s.IssueClientRelayScriptUrl(out It.Ref<string>.IsAny),
                Times.Never,
                "No page is issued where the client relay is off.");
        }

        [TestMethod]
        public void On_RendersTheAddressTheObjectNameAndThePageId()
        {
            var source = Source(ScriptUrl + Transaction, PageId);

            var script = Render(true, Pipeline(source));

            StringAssert.Contains(script,
                "\"" + ScriptUrl + Transaction +
                "&fod-js-object-name=fodCloud\"");
            StringAssert.Contains(script, "var objName = \"fodCloud\";");
            StringAssert.Contains(script,
                "var relayPageId = \"" + PageId + "\";");
            source.Verify(
                s => s.IssueClientRelayScriptUrl(out It.Ref<string>.IsAny),
                Times.Once,
                "One page is issued for one script.");
        }

        [TestMethod]
        public void On_AddressWithNoQuery_ObjectNameStartsTheQuery()
        {
            var script = Render(true, Pipeline(Source(ScriptUrl, null)));

            StringAssert.Contains(script,
                "\"" + ScriptUrl + "?fod-js-object-name=fodCloud\"");
            StringAssert.Contains(script, "var relayPageId = \"\";");
        }

        [TestMethod]
        public void On_ObjectNameFollowsTheScriptsOwn()
        {
            var script = Render(true, Pipeline(Source(ScriptUrl, null)),
                ("query.fod-js-object-name", "mine"));

            StringAssert.Contains(script,
                "\"" + ScriptUrl + "?fod-js-object-name=mineCloud\"");
            StringAssert.Contains(script, "var objName = \"mineCloud\";");
        }

        [TestMethod]
        public void On_BuilderSetting_IsOnTheElement()
        {
            var loggers = new TestLoggerFactory();
            Assert.IsFalse(new JavaScriptBuilderElementBuilder(loggers)
                .Build().ClientRelay);
            Assert.IsTrue(new JavaScriptBuilderElementBuilder(loggers)
                .SetClientRelay(true).Build().ClientRelay);
            Assert.IsFalse(new JavaScriptBuilderElementBuilder(loggers)
                .SetClientRelay(true).SetClientRelay(false)
                .Build().ClientRelay);
        }

        /// <summary>
        /// With nothing in the Pipeline to give an address, or no address
        /// given, the script is the one rendered with the client relay off.
        /// </summary>
        [TestMethod]
        [DataRow("no pipeline")]
        [DataRow("no source")]
        [DataRow("null address")]
        [DataRow("empty address")]
        public void On_NoAddress_RendersAsOff(string scenario)
        {
            IPipeline pipeline = scenario switch
            {
                "no pipeline" => null,
                "no source" => Pipeline(null),
                "null address" => Pipeline(Source(null, PageId)),
                _ => Pipeline(Source(string.Empty, PageId)),
            };

            var script = Render(true, pipeline);

            Assert.AreEqual(Render(null, pipeline), script);
            Assert.DoesNotContain(PageId, script);
        }

        private static Mock<IClientRelaySource> Source(
            string url, string pageId)
        {
            var source = new Mock<IFlowElement>().As<IClientRelaySource>();
            var issued = pageId;
            source.Setup(s => s.IssueClientRelayScriptUrl(out issued))
                .Returns(url);
            return source;
        }

        private static IPipeline Pipeline(Mock<IClientRelaySource> source)
        {
            var elements = new List<IFlowElement>
            {
                new Mock<IFlowElement>().Object,
            };
            if (source != null)
            {
                elements.Add(source.As<IFlowElement>().Object);
            }
            var pipeline = new Mock<IPipeline>();
            pipeline.Setup(p => p.FlowElements).Returns(elements);
            return pipeline.Object;
        }

        /// <summary>
        /// Processes a mocked request in the Pipeline given and returns
        /// the rendered script, not minified.
        /// </summary>
        /// <summary>
        /// A script with a page id is for one page view alone. With
        /// nothing in the Pipeline that keeps results, the relay neither
        /// rests nor does its work again.
        /// </summary>
        [TestMethod]
        public void On_ScriptIsSingleUse_AndNothingKeptMeansNoRestOrRedo()
        {
            var data = RenderData(
                true, Pipeline(Source(ScriptUrl + Transaction, PageId)), null);

            Assert.IsTrue(data.SingleUse);
            Assert.DoesNotContain("restedJson", data.JavaScript);
            Assert.DoesNotContain("storedName", data.JavaScript);
            Assert.IsFalse(
                RenderData(false, Pipeline(null), null).SingleUse,
                "A script with no relay can be cached.");
        }

        /// <summary>
        /// Where the request carried a kept result the relay rests, and
        /// where it carried none the relay does its work again.
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void On_KeptResult_RestsOrDoesTheWorkAgain(bool hasKept)
        {
            var kept = new Mock<IElementData>();
            kept.As<FiftyOne.Pipeline.Engines.Data.IKeptResultData>()
                .Setup(k => k.HasKeptResult).Returns(hasKept);

            var script = RenderData(
                true,
                Pipeline(Source(ScriptUrl + Transaction, PageId)),
                new[] { kept.Object }).JavaScript;

            Assert.AreEqual(hasKept, script.Contains("restedJson"));
            Assert.AreEqual(hasKept == false, script.Contains("storedName"));
        }

        private static string Render(
            bool? clientRelay,
            IPipeline pipeline,
            params (string Key, object Value)[] more) =>
            RenderData(clientRelay, pipeline, null, more).JavaScript;

        private static JavaScriptBuilderElementData RenderData(
            bool? clientRelay,
            IPipeline pipeline,
            IElementData[] elementData,
            params (string Key, object Value)[] more)
        {
            var builder = new JavaScriptBuilderElementBuilder(
                new TestLoggerFactory())
                .SetEndpoint("/json")
                .SetMinify(false);
            if (clientRelay.HasValue)
            {
                builder.SetClientRelay(clientRelay.Value);
            }
            var element = builder.Build();
            var evidence = new Dictionary<string, object>
            {
                [JavaScriptBuilder.Constants.EVIDENCE_HOST_KEY] = "localhost",
            };
            foreach (var pair in more)
            {
                evidence[pair.Key] = pair.Value;
            }
            var flowData = new Mock<IFlowData>();
            flowData.Setup(d => d.Pipeline).Returns(pipeline);
            flowData.Setup(d => d.TryGetEvidence(
                    It.IsAny<string>(), out It.Ref<object>.IsAny))
                .Returns(new TryGetDelegate((string key, out object value) =>
                    evidence.TryGetValue(key, out value)));
            flowData.Setup(d => d.TryGet(
                    It.IsAny<string>(), out It.Ref<IElementData>.IsAny))
                .Returns(new TryGetElementDataDelegate(
                    (string key, out IElementData value) =>
                    {
                        value = null;
                        return false;
                    }));
            flowData.Setup(d => d.Get<IJsonBuilderElementData>())
                .Returns(() => new JsonBuilderElementData(
                    new Mock<ILogger<JsonBuilderElementData>>().Object,
                    null)
                {
                    Json = "{\"device\":{\"ismobile\":true}}"
                });
            flowData.Setup(d => d.GetEvidence().AsDictionary())
                .Returns(evidence);
            flowData.Setup(d => d.ElementDataAsEnumerable())
                .Returns(elementData ?? new IElementData[0]);
            IJavaScriptBuilderElementData data = null;
            flowData.Setup(d => d.GetOrAdd(
                    It.IsAny<ITypedKey<IJavaScriptBuilderElementData>>(),
                    It.IsAny<Func<IPipeline, IJavaScriptBuilderElementData>>()))
                .Returns<ITypedKey<IJavaScriptBuilderElementData>,
                    Func<IPipeline, IJavaScriptBuilderElementData>>((k, f) =>
                    {
                        data = f(null);
                        return data;
                    });

            element.Process(flowData.Object);

            Assert.IsNotNull(data, "No script was rendered.");
            return (JavaScriptBuilderElementData)data;
        }
    }
}
