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

using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using FiftyOne.Pipeline.JavaScriptBuilder.FlowElement;
using FiftyOne.Pipeline.JsonBuilder.FlowElement;
using FiftyOne.Pipeline.Web.Framework.Adapters;
using FiftyOne.Pipeline.Web.Shared.Adapters;
using FiftyOne.Pipeline.Web.Shared.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Web;
using System.Web.Hosting;

namespace FiftyOne.Pipeline.Web.Framework.Tests
{
    /// <summary>
    /// With the .NET Framework integration, the JavaScript or JSON is cached
    /// only where the evidence holds every value of the request that the
    /// Pipeline accepts. The integration reads each request from System.Web
    /// and adds the evidence and its view of the request, and the service
    /// compares the two. What the service writes is kept by an adapter, as
    /// System.Web only gives back response headers inside IIS.
    /// </summary>
    [TestClass]
    public class ClientsideCompletenessTests
    {
        private const string Cached = "private,max-age=1800";
        private const string UserAgentKey = "header.user-agent";
        private const string MarkKey = "query.mark";
        private const string Query = "mark=kept";

        /// <summary>
        /// Accepts the User-Agent and 'query.mark'.
        /// </summary>
        private sealed class StubElement
            : FlowElementBase<IElementData, IElementPropertyMetaData>,
            IEvidenceKeyFilter
        {
            private readonly IList<IElementPropertyMetaData> _properties =
                new List<IElementPropertyMetaData>();

            public StubElement() : base(NullLogger<StubElement>.Instance)
            {
            }

            public override string ElementDataKey => "stub";

            public override IEvidenceKeyFilter EvidenceKeyFilter => this;

            public override IList<IElementPropertyMetaData> Properties =>
                _properties;

            public bool Include(string key) =>
                string.Equals(
                    key, UserAgentKey, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(
                    key, MarkKey, StringComparison.OrdinalIgnoreCase);

            public int? Order(string key) => Include(key) ? 0 : (int?)null;

            protected override void ProcessInternal(IFlowData data)
            {
            }

            protected override void ManagedResourcesCleanup()
            {
            }

            protected override void UnmanagedResourcesCleanup()
            {
            }
        }

        /// <summary>
        /// A request as IIS hands it to System.Web, with a user agent, a
        /// query string, and the If-None-Match given.
        /// </summary>
        private sealed class WorkerRequest : SimpleWorkerRequest
        {
            private readonly string _ifNoneMatch;

            public WorkerRequest(string query, string ifNoneMatch)
                : base(
                    "/",
                    AppDomain.CurrentDomain.BaseDirectory,
                    "51Degrees.core.js",
                    query,
                    TextWriter.Null)
            {
                _ifNoneMatch = ifNoneMatch;
            }

            public override string GetKnownRequestHeader(int index)
            {
                switch (index)
                {
                    case HeaderUserAgent:
                        return "Mozilla/5.0";
                    case HeaderIfNoneMatch:
                        return _ifNoneMatch;
                    default:
                        return null;
                }
            }
        }

        /// <summary>
        /// The request of a System.Web context, and a response that keeps
        /// what is written to it.
        /// </summary>
        private sealed class KeepingContext : IContextAdapter, IResponseAdapter
        {
            public KeepingContext(HttpContext context)
            {
                Request = new ContextAdapter(context).Request;
            }

            public IRequestAdapter Request { get; }

            public IResponseAdapter Response => this;

            public Dictionary<string, string> Headers { get; } =
                new Dictionary<string, string>();

            public string Content { get; private set; } = string.Empty;

            public int StatusCode { get; set; }

            public void Write(string content) => Content += content;

            public void SetHeader(string name, string value) =>
                Headers[name] = value;

            public void ClearHeaders() => Headers.Clear();

            public void Clear() => Content = string.Empty;
        }

        private StubElement _element;
        private IPipeline _pipeline;
        private ClientsidePropertyService _service;

        [TestInitialize]
        public void Init()
        {
            var loggers = NullLoggerFactory.Instance;
            _element = new StubElement();
            _pipeline = new PipelineBuilder(loggers)
                .AddFlowElement(_element)
                .AddFlowElement(new SequenceElementBuilder(loggers).Build())
                .AddFlowElement(new JsonBuilderElementBuilder(loggers).Build())
                .AddFlowElement(
                    new JavaScriptBuilderElementBuilder(loggers).Build())
                .Build();
            _service = new ClientsidePropertyService(
                _pipeline,
                NullLogger<ClientsidePropertyService>.Instance);
        }

        [TestCleanup]
        public void Cleanup()
        {
            _pipeline.Dispose();
        }

        /// <summary>
        /// The evidence holds every value the Pipeline accepts, so the
        /// response is cached, and its ETag matches the next time.
        /// </summary>
        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void NothingLost_Cached(bool json)
        {
            var response = Serve(json, Query, null);

            Assert.AreEqual(200, response.StatusCode);
            Assert.AreNotEqual(string.Empty, response.Content);
            Assert.AreEqual(Cached, response.Headers["Cache-Control"]);

            var next = Serve(json, Query, response.Headers["ETag"]);

            Assert.AreEqual(304, next.StatusCode);
        }

        /// <summary>
        /// Adds the evidence of a request, processes it, and serves the
        /// JavaScript or JSON.
        /// </summary>
        /// <param name="json">True for the JSON.</param>
        /// <param name="query">The query string.</param>
        /// <param name="ifNoneMatch">The If-None-Match, or null.</param>
        private KeepingContext Serve(
            bool json,
            string query,
            string ifNoneMatch)
        {
            var context = new HttpContext(
                new WorkerRequest(query, ifNoneMatch));
            var response = new KeepingContext(context);
            using (var data = _pipeline.CreateFlowData())
            {
                WebPipeline.AddEvidenceFromRequest(data, context.Request);
                data.Process();
                if (json)
                {
                    _service.ServeJson(response, data);
                }
                else
                {
                    _service.ServeJavascript(response, data);
                }
            }
            return response;
        }
    }
}
