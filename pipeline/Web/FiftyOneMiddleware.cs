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

using Microsoft.AspNetCore.Http;
using System.Linq;
using System.Threading.Tasks;
using FiftyOne.Pipeline.Web.Services;
using FiftyOne.Pipeline.Core.Data;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;

namespace FiftyOne.Pipeline.Web
{
    /// <summary>
    /// The 51Degrees middleware component.
    /// This carries out the processing on the device making the request using
    /// the Pipeline which has been constructed, and intercepts requests for
    /// the 51Degrees JavaScript.
    /// </summary>
    /// <remarks>
    /// A Flow Data cannot be used by two threads at once. Application code
    /// reads the values it needs from the Flow Data on the request's thread,
    /// and hands those values, not the Flow Data, to any other thread or task.
    /// The Flow Data is disposed of when the request ends.
    /// </remarks>
    public class FiftyOneMiddleware
    {
        /// <summary>
        /// The next component in the MVC pipeline
        /// </summary>
        protected RequestDelegate Next { get; private set; }
        /// <summary>
        /// The JavaScript service handles requests for dynamic JavaScript
        /// resources such as 51degrees.core.js
        /// </summary>
        protected IFiftyOneJSService JsService { get; private set; }
        /// <summary>
        /// The PipelineResultService passes the current request 
        /// to the <see cref="IPipeline"/> and makes the results 
        /// accessible through the <see cref="HttpContext"/>.
        /// </summary>
        protected IPipelineResultService PipelineResultService { get; private set; }
        /// <summary>
        /// A service to get FlowData Object from response
        /// </summary>
        protected IFlowDataProvider FlowDataProvider { get; private set; }     
        
        /// <summary>
        /// The SetHeaderService sets the values of headers in the 
        /// response in order to request relevant information from
        /// the client.
        /// </summary>
        protected ISetHeadersService HeaderService { get; private set; }

        /// <summary>
        /// Create a new FiftyOneMiddleware object.
        /// </summary>
        /// <param name="next">
        /// The next component in the Pipeline
        /// </param>
        /// <param name="pipelineResultService">
        /// A service that will determine the device making the request
        /// and store details of the device against the HttpContext for 
        /// use further down the Pipeline
        /// </param>
        /// <param name="jsService">
        /// A service that can serve the 51Degrees JavaScript if needed
        /// </param>
        /// <param name="flowDataProvider">
        /// A service to get FlowData Object from response
        /// </param>
        /// <param name="headerService">
        /// A service that can set headers in the response based on 
        /// data from an <see cref="ISetHeadersElement"/>.
        /// </param>
        public FiftyOneMiddleware(RequestDelegate next,
            IPipelineResultService pipelineResultService, 
            IFiftyOneJSService jsService, 
            IFlowDataProvider flowDataProvider, 
            ISetHeadersService headerService)
        {
            Next = next;
            PipelineResultService = pipelineResultService;
            JsService = jsService;
            FlowDataProvider = flowDataProvider;
            HeaderService = headerService;
        }

        /// <summary>
        /// The path the client relay's worker file is served at.
        /// </summary>
        public const string ClientRelayWorkerPath = "/51dpipeline/bt/worker.js";

        private static string ClientRelayWorkerUrl(HttpContext context)
        {
            var pipeline = context.RequestServices?.GetService(
                typeof(IPipeline)) as IPipeline;
            if (pipeline == null)
            {
                return null;
            }
            foreach (var element in pipeline.FlowElements)
            {
                if (element is FiftyOne.Pipeline.Engines.FlowElements.IClientRelaySource source &&
                    source.ClientRelayWorkerUrl != null)
                {
                    return source.ClientRelayWorkerUrl;
                }
            }
            return null;
        }

        /// <summary>
        /// Where an element has a result to keep in the browser, write
        /// it as a cookie the page's scripts cannot read. The cookie is
        /// added as the response starts, because serving the JavaScript
        /// or JSON clears the headers first.
        /// </summary>
        private void KeepResults(HttpContext context)
        {
            var flowData = FlowDataProvider?.GetFlowData();
            if (flowData == null)
            {
                return;
            }
            foreach (var kept in flowData.ElementDataAsEnumerable()
                .OfType<FiftyOne.Pipeline.Engines.Data.IKeptResultData>()
                .ToList())
            {
                var name = kept.KeptResultCookieName;
                var value = kept.KeptResultCookieValue;
                var lifetime = kept.KeptResultLifetimeSeconds;
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(value))
                {
                    continue;
                }
                context.Response.OnStarting(() =>
                {
                    context.Response.Cookies.Append(name, value,
                        new CookieOptions
                        {
                            HttpOnly = true,
                            Secure = context.Request.IsHttps,
                            SameSite = SameSiteMode.Lax,
                            Path = "/",
                            MaxAge = System.TimeSpan.FromSeconds(lifetime),
                        });
                    return Task.CompletedTask;
                });
            }
        }

        /// <summary>
        /// Called as part of the MVC pipeline.
        /// The component serves JavaScript if needed.
        /// If not, it populates an <see cref="IFlowData"/> object from
        /// the <see cref="HttpContext"/> and processes it using the 
        /// <see cref="IPipeline"/>. The <see cref="IFlowData"/> instance
        /// is added to the HttpContext so it can easily be accessed by other
        /// code.
        /// </summary>
        /// <param name="context">
        /// The <see cref="HttpContext"/> 
        /// </param>
        /// <returns>
        /// The <see cref="Task"/> to be run 
        /// </returns>
        public async Task Invoke(HttpContext context)
        {
            if (context == null) { throw new System.ArgumentNullException(nameof(context)); }

            // The client relay's worker. A worker has to come from the
            // page's own site, so this serves a file that loads the
            // relay's own, without processing the request.
            if (context.Request.Path.Value != null &&
                context.Request.Path.Value.EndsWith(
                    ClientRelayWorkerPath,
                    System.StringComparison.OrdinalIgnoreCase))
            {
                var workerUrl = ClientRelayWorkerUrl(context);
                if (workerUrl != null)
                {
                    context.Response.ContentType = "text/javascript";
                    context.Response.Headers["Cache-Control"] = "no-cache";
                    await context.Response.WriteAsync(
                        "importScripts(" +
                        System.Text.Json.JsonSerializer.Serialize(workerUrl) +
                        ");").ConfigureAwait(false);
                    return;
                }
            }

            // A request for the JavaScript or JSON whose If-None-Match
            // matches the ETag of the evidence it supplies is answered
            // without processing it (RFC 9110 sections 13.1.2 and 13.2.1).
            // That needs the built-in services, so with a replacement for
            // either every request is processed first.
            if (PipelineResultService is Services.PipelineResultService results &&
                JsService is Services.FiftyOneJSService js &&
                js.IsClientsideRequest(context))
            {
                var flowData = results.AddEvidence(context);
                if (flowData != null)
                {
                    if (js.ServeNotModified(context, flowData))
                    {
                        return;
                    }
                    Services.PipelineResultService.ProcessFlowData(flowData);
                }
            }
            else
            {
                // Populate the request properties and store against the
                // HttpContext.
                PipelineResultService.Process(context);
            }
            KeepResults(context);
            // Set HTTP headers in the response based on the results
            // from the engines in the pipeline.
            HeaderService.SetHeaders(context);
            // If 51Degrees JavaScript or JSON is being requested then serve it.
            // Otherwise continue down the middleware Pipeline.
            if (JsService.ServeJS(context) == false && 
                JsService.ServeJson(context) == false)
            {
                await Next.Invoke(context).ConfigureAwait(false);
            }
        }
    }
}
