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
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests.Helpers
{
    /// <summary>
    /// The step of a fetch that does not finish.
    /// </summary>
    public enum StuckStep
    {
        /// <summary>The task for the response.</summary>
        Response,

        /// <summary>The call that returns that task.</summary>
        Call,

        /// <summary>The task for the body's stream.</summary>
        Body,

        /// <summary>A read of that stream.</summary>
        Read,
    }

    /// <summary>
    /// Answers no request until it is told to, whatever the request's token
    /// says, as a client a site supplies can.
    /// </summary>
    public sealed class StuckHandler : HttpMessageHandler
    {
        private readonly TaskCompletionSource<bool> _told =
            new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly StuckStep _step;
        private string _failure;
        private int _reached;
        private int _settled;
        private int _disposed;

        /// <summary>
        /// Construct a handler.
        /// </summary>
        /// <param name="step">The step that does not finish.</param>
        public StuckHandler(StuckStep step)
        {
            _step = step;
        }

        /// <summary>
        /// The number of requests that came to their stuck step.
        /// </summary>
        public int Reached => Volatile.Read(ref _reached);

        /// <summary>
        /// The number of requests that finished their stuck step.
        /// </summary>
        public int Settled => Volatile.Read(ref _settled);

        /// <summary>
        /// The number of responses disposed.
        /// </summary>
        public int Disposed => Volatile.Read(ref _disposed);

        /// <summary>
        /// Let every stuck step finish.
        /// </summary>
        /// <param name="failure">
        /// The message the step fails with, or null where it succeeds.
        /// </param>
        public void Settle(string failure)
        {
            if (_told.Task.IsCompleted == false)
            {
                _failure = failure;
                _told.TrySetResult(true);
            }
        }

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (_step == StuckStep.Call)
            {
                Interlocked.Increment(ref _reached);
                _told.Task.Wait();
            }
            return RespondAsync(request);
        }

        private async Task<HttpResponseMessage> RespondAsync(
            HttpRequestMessage request)
        {
            if (_step == StuckStep.Call)
            {
                Finish();
            }
            await StuckAt(StuckStep.Response).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StuckContent(this),
            };
        }

        private async Task StuckAt(StuckStep step)
        {
            if (_step == step)
            {
                Interlocked.Increment(ref _reached);
                await _told.Task.ConfigureAwait(false);
                Finish();
            }
        }

        private void Finish()
        {
            Interlocked.Increment(ref _settled);
            if (_failure != null)
            {
                throw new HttpRequestException(_failure);
            }
        }

        private sealed class StuckContent : HttpContent
        {
            private readonly StuckHandler _handler;

            public StuckContent(StuckHandler handler)
            {
                _handler = handler;
                Headers.ContentType = new MediaTypeHeaderValue(
                    "application/http-message-signatures-directory+json");
            }

            protected override async Task<Stream> CreateContentReadStreamAsync()
            {
                await _handler.StuckAt(StuckStep.Body).ConfigureAwait(false);
                return new StuckStream(_handler);
            }

            protected override Task SerializeToStreamAsync(
                Stream stream,
                TransportContext context) =>
                throw new NotSupportedException();

            protected override bool TryComputeLength(out long length)
            {
                length = 0;
                return false;
            }

            protected override void Dispose(bool disposing)
            {
                Interlocked.Increment(ref _handler._disposed);
                base.Dispose(disposing);
            }
        }

        private sealed class StuckStream : MemoryStream
        {
            private readonly StuckHandler _handler;

            public StuckStream(StuckHandler handler)
            {
                _handler = handler;
            }

            public override async Task<int> ReadAsync(
                byte[] buffer,
                int offset,
                int count,
                CancellationToken cancellationToken)
            {
                await _handler.StuckAt(StuckStep.Read).ConfigureAwait(false);
                return 0;
            }
        }
    }
}
