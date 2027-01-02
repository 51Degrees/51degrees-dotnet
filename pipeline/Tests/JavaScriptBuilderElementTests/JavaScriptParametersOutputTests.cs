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

using FiftyOne.Common.TestHelpers;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Core.TypedMap;
using FiftyOne.Pipeline.JavaScriptBuilder.Data;
using FiftyOne.Pipeline.JavaScriptBuilder.FlowElement;
using FiftyOne.Pipeline.JsonBuilder.Data;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FiftyOne.Pipeline.JavaScript.Tests
{
    /// <summary>
    /// The query parameters the client script sends back are written into
    /// the script as compact JSON, character for character as they have
    /// always been written.
    /// </summary>
    [TestClass]
    public class JavaScriptParametersOutputTests
    {
        private delegate bool TryGetDelegate(string key, out object value);

        private delegate bool TryGetElementDataDelegate(
            string key, out IElementData value);

        [TestMethod]
        public void Parameters_Unchanged()
        {
            var script = Render(new Dictionary<string, object>
            {
                ["query.a"] = "b c",
                ["query.Zed\""] = "<\u00e9>&'",
                ["query.n"] = 5,
            });

            StringAssert.Contains(script,
                "{\"a\":\"b+c\",\"Zed%22\":\"%3C%C3%A9%3E%26%27\",\"n\":\"5\"}");
        }

        /// <summary>
        /// The log entry of a script that could not be minified has the same
        /// parameters, without a challenge.
        /// </summary>
        [TestMethod]
        public void Parameters_LoggedUnchanged()
        {
            var loggers = new TestLoggerFactory();

            Render(new Dictionary<string, object>
            {
                ["query.a"] = "b c",
                ["query.Zed\""] = "<\u00e9>&'",
                ["query.humanconfidence"] = "sealed",
                ["query.challenge"] = "secret",
                ["query.n"] = 5,
            }, loggers, true, "{ not JavaScript");

            var logged = string.Join("\n",
                loggers.Loggers.SelectMany(l => l.ErrorsLogged));
            StringAssert.Contains(logged, 
                "{\"a\":\"b+c\",\"Zed%22\":\"%3C%C3%A9%3E%26%27\"," +
                "\"challenge\":\"(not logged)\",\"n\":\"5\"}");
        }

        private static string Render(
            Dictionary<string, object> query,
            TestLoggerFactory loggers = null,
            bool minify = false,
            string json = "{\"derived\":{\"humanconfidence\":\"Low\"}}")
        {
            var element = new JavaScriptBuilderElementBuilder(
                loggers ?? new TestLoggerFactory())
                .SetEndpoint("/json")
                .SetMinify(minify)
                .Build();
            var evidence = new Dictionary<string, object>(query)
            {
                [JavaScriptBuilder.Constants.EVIDENCE_HOST_KEY] = "localhost",
            };
            // An element accepts every query key given, so each can be a
            // parameter.
            var pipeline = new Mock<IPipeline>();
            pipeline.Setup(p => p.EvidenceKeyFilter).Returns(
                new EvidenceKeyFilterWhitelist(query.Keys.ToList()));
            var flowData = new Mock<IFlowData>();
            flowData.Setup(d => d.Pipeline).Returns(pipeline.Object);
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
                    Json = json
                });
            flowData.Setup(d => d.GetEvidence().AsDictionary())
                .Returns(evidence);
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
            return data.JavaScript;
        }
    }
}
