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

using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.FlowElements;
using FiftyOne.Pipeline.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.Web.Tests
{
    /// <summary>
    /// The client relay's worker file. Where an element in the Pipeline
    /// gives the address of the relay's worker script, the middleware
    /// serves a file from the site itself that loads it, and does not
    /// process the request. Otherwise the request is handled like any
    /// other.
    /// </summary>
    [TestClass]
    public class ClientRelayWorkerTests
    {
        private const string WorkerUrl =
            "https://cloud.example.test/api/v4/bt/worker.js";

        private FiftyOneMiddleware _middleware;
        private Mock<IPipelineResultService> _resultsService;
        private Mock<IFiftyOneJSService> _jsService;
        private bool _movedNext;

        [TestInitialize]
        public void SetUp()
        {
            _movedNext = false;
            _resultsService = new Mock<IPipelineResultService>();
            _jsService = new Mock<IFiftyOneJSService>();
            _middleware = new FiftyOneMiddleware(
                delegate (HttpContext context)
                {
                    _movedNext = true;
                    return Task.FromResult<Object>(null);
                },
                _resultsService.Object,
                _jsService.Object,
                new Mock<IFlowDataProvider>().Object,
                new Mock<ISetHeadersService>().Object);
        }

        [TestMethod]
        [DataRow("/51dpipeline/bt/worker.js")]
        [DataRow("/51DPipeline/BT/Worker.js")]
        [DataRow("/app/51dpipeline/bt/worker.js")]
        public void WorkerPath_ServesAFileThatLoadsTheRelaysWorker(string path)
        {
            var context = Context(path, Services(Pipeline(WorkerUrl)));

            _middleware.Invoke(context).Wait();

            Assert.AreEqual("importScripts(\"" + WorkerUrl + "\");",
                Body(context));
            Assert.AreEqual("text/javascript", context.Response.ContentType);
            Assert.AreEqual("no-cache",
                context.Response.Headers["Cache-Control"].ToString());
            Assert.AreEqual(200, context.Response.StatusCode);
            AssertHandled(false);
        }

        [TestMethod]
        public void WorkerPath_FirstElementWithAnAddressIsUsed()
        {
            var context = Context(FiftyOneMiddleware.ClientRelayWorkerPath,
                Services(Pipeline(null, WorkerUrl, "https://other.test/w.js")));

            _middleware.Invoke(context).Wait();

            Assert.AreEqual("importScripts(\"" + WorkerUrl + "\");",
                Body(context));
        }

        /// <summary>
        /// With nothing to give the address, the path is not the
        /// middleware's to answer.
        /// </summary>
        [TestMethod]
        [DataRow("no services")]
        [DataRow("no pipeline")]
        [DataRow("no source")]
        [DataRow("no address")]
        public void WorkerPath_NoAddress_HandledLikeAnyOther(string scenario)
        {
            IServiceProvider services = scenario switch
            {
                "no services" => null,
                "no pipeline" => Services(null),
                "no source" => Services(Pipeline()),
                _ => Services(Pipeline(new string[] { null })),
            };
            var context = Context(
                FiftyOneMiddleware.ClientRelayWorkerPath, services);

            _middleware.Invoke(context).Wait();

            Assert.AreEqual(string.Empty, Body(context));
            AssertHandled(true);
        }

        [TestMethod]
        [DataRow("/")]
        [DataRow("/51dpipeline/bt/worker.js/more")]
        [DataRow("/51dpipeline/bt/other.js")]
        [DataRow("/51dpipeline/json")]
        public void OtherPaths_HandledLikeAnyOther(string path)
        {
            var context = Context(path, Services(Pipeline(WorkerUrl)));

            _middleware.Invoke(context).Wait();

            Assert.AreEqual(string.Empty, Body(context));
            AssertHandled(true);
        }

        private void AssertHandled(bool processed)
        {
            _resultsService.Verify(
                s => s.Process(It.IsAny<HttpContext>()),
                processed ? Times.Once() : Times.Never());
            _jsService.Verify(
                s => s.ServeJS(It.IsAny<HttpContext>()),
                processed ? Times.Once() : Times.Never());
            Assert.AreEqual(processed, _movedNext);
        }

        private static HttpContext Context(
            string path, IServiceProvider services)
        {
            var context = new DefaultHttpContext();
            context.Request.Path = path;
            context.Response.Body = new MemoryStream();
            context.RequestServices = services;
            return context;
        }

        private static string Body(HttpContext context) =>
            Encoding.UTF8.GetString(
                ((MemoryStream)context.Response.Body).ToArray());

        private static IServiceProvider Services(IPipeline pipeline)
        {
            var services = new Mock<IServiceProvider>();
            services.Setup(s => s.GetService(typeof(IPipeline)))
                .Returns(pipeline);
            return services.Object;
        }

        /// <summary>
        /// A Pipeline with an element that is no source, then one source
        /// for each address given.
        /// </summary>
        private static IPipeline Pipeline(params string[] workerUrls)
        {
            var elements = new List<IFlowElement>
            {
                new Mock<IFlowElement>().Object,
            };
            foreach (var url in workerUrls)
            {
                var source = new Mock<IFlowElement>().As<IClientRelaySource>();
                source.Setup(s => s.ClientRelayWorkerUrl).Returns(url);
                elements.Add(source.As<IFlowElement>().Object);
            }
            var pipeline = new Mock<IPipeline>();
            pipeline.Setup(p => p.FlowElements).Returns(elements);
            return pipeline.Object;
        }
    }
}
