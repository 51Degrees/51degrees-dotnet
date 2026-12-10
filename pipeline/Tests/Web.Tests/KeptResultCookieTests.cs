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

using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.Web.Tests
{
    /// <summary>
    /// Where an element has a result to keep in the browser, the
    /// middleware writes it as a cookie the page's scripts cannot read,
    /// as the response starts.
    /// </summary>
    [TestClass]
    public class KeptResultCookieTests
    {
        /// <summary>
        /// A response that records what is to run as it starts.
        /// </summary>
        private sealed class StartingFeature : IHttpResponseFeature
        {
            public List<(Func<object, Task> Callback, object State)> Starting
            { get; } = new List<(Func<object, Task>, object)>();
            public int StatusCode { get; set; } = 200;
            public string ReasonPhrase { get; set; }
            public IHeaderDictionary Headers { get; set; } =
                new HeaderDictionary();
            public Stream Body { get; set; } = new MemoryStream();
            public bool HasStarted => false;
            public void OnCompleted(Func<object, Task> callback, object state)
            {
            }
            public void OnStarting(Func<object, Task> callback, object state)
            {
                Starting.Add((callback, state));
            }
        }

        private bool _movedNext;

        private (HttpContext Context, StartingFeature Feature) Invoke(
            bool https, params IElementData[] elementData)
        {
            var flowData = new Mock<IFlowData>();
            flowData.Setup(d => d.ElementDataAsEnumerable())
                .Returns(elementData);
            var provider = new Mock<IFlowDataProvider>();
            provider.Setup(p => p.GetFlowData()).Returns(flowData.Object);
            var middleware = new FiftyOneMiddleware(
                delegate (HttpContext c)
                {
                    _movedNext = true;
                    return Task.FromResult<Object>(null);
                },
                new Mock<IPipelineResultService>().Object,
                new Mock<IFiftyOneJSService>().Object,
                provider.Object,
                new Mock<ISetHeadersService>().Object);
            var feature = new StartingFeature();
            var context = new DefaultHttpContext();
            context.Features.Set<IHttpResponseFeature>(feature);
            context.Request.Scheme = https ? "https" : "http";

            middleware.Invoke(context).Wait();

            foreach (var (callback, state) in feature.Starting)
            {
                callback(state).Wait();
            }
            return (context, feature);
        }

        private static IElementData Kept(
            string name, string value, int lifetime)
        {
            var data = new Mock<IElementData>();
            var kept = data.As<IKeptResultData>();
            kept.Setup(k => k.KeptResultCookieName).Returns(name);
            kept.Setup(k => k.KeptResultCookieValue).Returns(value);
            kept.Setup(k => k.KeptResultLifetimeSeconds).Returns(lifetime);
            return data.Object;
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void KeptResult_IsWrittenAsACookieScriptsCannotRead(bool https)
        {
            var (_, feature) = Invoke(https,
                new Mock<IElementData>().Object,
                Kept("fod_hc", "opaqueText", 1800));

            var cookie = feature.Headers["Set-Cookie"].Single();
            StringAssert.StartsWith(cookie, "fod_hc=opaqueText;");
            StringAssert.Contains(cookie, "max-age=1800");
            StringAssert.Contains(cookie, "path=/");
            StringAssert.Contains(cookie, "samesite=lax");
            StringAssert.Contains(cookie, "httponly");
            Assert.AreEqual(https, cookie.Contains("secure"));
            Assert.IsTrue(_movedNext);
        }

        [TestMethod]
        [DataRow(null)]
        [DataRow("")]
        public void NothingToKeep_NoCookie(string value)
        {
            var (_, feature) = Invoke(true,
                new Mock<IElementData>().Object,
                Kept("fod_hc", value, 1800));

            Assert.IsFalse(feature.Headers.ContainsKey("Set-Cookie"));
            Assert.IsEmpty(feature.Starting);
            Assert.IsTrue(_movedNext);
        }
    }
}
