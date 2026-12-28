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

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests.Helpers
{
    /// <summary>
    /// Asks a function for the answer to some addresses, and serves the rest
    /// from a table. The function can do what a handler of a site's own can,
    /// such as throw, or return no response.
    /// </summary>
    internal sealed class AnswerHandler : DelegatingHandler
    {
        /// <summary>
        /// Construct a handler.
        /// </summary>
        public AnswerHandler()
        {
            InnerHandler = Served;
        }

        /// <summary>
        /// The table.
        /// </summary>
        public FakeHttpHandler Served { get; } = new FakeHttpHandler();

        /// <summary>
        /// The functions, by address.
        /// </summary>
        public IDictionary<string, Func<Task<HttpResponseMessage>>> Answers
        {
            get;
        } = new Dictionary<string, Func<Task<HttpResponseMessage>>>(
            StringComparer.Ordinal);

        /// <summary>
        /// Answer an address in one of the ways a handler can fail.
        /// </summary>
        /// <param name="url">The address.</param>
        /// <param name="failure">The way.</param>
        /// <returns>What the line in the log gives as the reason.</returns>
        public string Fail(string url, HandlerFailure failure)
        {
            switch (failure)
            {
                case HandlerFailure.NoResponse:
                    Answers[url] =
                        () => Task.FromResult<HttpResponseMessage>(null);
                    return "Handler did not return a response message.";
                case HandlerFailure.NoTask:
                    Answers[url] = () => null;
                    return "the HTTP client gave no response that could be " +
                        "read";
                case HandlerFailure.ThrowsWithNoMessage:
                    Answers[url] = () => throw new UnreadableException();
                    return "the HTTP client gave an exception whose " +
                        "message could not be read";
                default:
                    Answers[url] = () =>
                        throw new NotSupportedException("no route to " + url);
                    return "no route to " + url;
            }
        }

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Answers.TryGetValue(request.RequestUri.AbsoluteUri, out var answer)
                ? answer()
                : base.SendAsync(request, cancellationToken);

        /// <summary>
        /// An exception whose message throws the same exception again.
        /// </summary>
        internal sealed class UnreadableException : Exception
        {
            public override string Message => throw this;
        }
    }

    /// <summary>
    /// The ways a handler of a site's own can fail that are not failures of
    /// the network.
    /// </summary>
    public enum HandlerFailure
    {
        /// <summary>It throws an exception of another kind.</summary>
        Throws,

        /// <summary>The response is null.</summary>
        NoResponse,

        /// <summary>The task for the response is null.</summary>
        NoTask,

        /// <summary>
        /// It throws an exception whose own message cannot be read.
        /// </summary>
        ThrowsWithNoMessage,
    }
}
