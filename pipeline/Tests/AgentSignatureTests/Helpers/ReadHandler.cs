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
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests.Helpers
{
    /// <summary>
    /// Serves documents from a table, and holds the ones told to until the
    /// test lets them go, so that a test says how far a read has come. An
    /// address that is not in the table is answered with a 404.
    /// </summary>
    internal sealed class ReadHandler : HttpMessageHandler
    {
        // Guards all that follows, and is pulsed with each request.
        private readonly object _lock = new object();
        private readonly List<string> _asked = new List<string>();
        private readonly Dictionary<string, Func<HttpContent>> _served =
            new Dictionary<string, Func<HttpContent>>();
        private readonly Dictionary<string, TaskCompletionSource<bool>> _held =
            new Dictionary<string, TaskCompletionSource<bool>>();

        /// <summary>
        /// True where a held request does not end when its token is canceled.
        /// </summary>
        public bool IgnoresTokens { get; set; }

        /// <summary>
        /// True where a held request also holds the thread that made it.
        /// </summary>
        public bool HoldsThreads { get; set; }

        /// <summary>
        /// Called with each address as it is asked for.
        /// </summary>
        public Action<string> Asking { get; set; } = _ => { };

        /// <summary>
        /// The addresses asked for, in order.
        /// </summary>
        public string[] Asked
        {
            get
            {
                lock (_lock)
                {
                    return _asked.ToArray();
                }
            }
        }

        /// <summary>
        /// Serve a document.
        /// </summary>
        public void Serve(string url, string text, string mediaType) =>
            Serve(url, () => new StringContent(
                text, System.Text.Encoding.UTF8, mediaType));

        /// <summary>
        /// Serve content that is made for each request.
        /// </summary>
        public void Serve(string url, Func<HttpContent> content)
        {
            lock (_lock)
            {
                _served[url] = content;
            }
        }

        /// <summary>
        /// Serve nothing at an address from now on.
        /// </summary>
        public void Remove(string url)
        {
            lock (_lock)
            {
                _served.Remove(url);
            }
        }

        /// <summary>
        /// Hold the requests for some addresses until they are let go.
        /// </summary>
        public void Hold(params string[] urls)
        {
            lock (_lock)
            {
                foreach (var url in urls)
                {
                    _held[url] = new TaskCompletionSource<bool>(
                        TaskCreationOptions.RunContinuationsAsynchronously);
                }
            }
        }

        /// <summary>
        /// Let the requests for an address go, which are then answered.
        /// </summary>
        public void LetGo(string url)
        {
            TaskCompletionSource<bool> held;
            lock (_lock)
            {
                held = _held[url];
                _held.Remove(url);
            }
            held.SetResult(true);
        }

        /// <summary>
        /// Let every held request go.
        /// </summary>
        public void LetAllGo()
        {
            string[] urls;
            lock (_lock)
            {
                urls = _held.Keys.ToArray();
            }
            foreach (var url in urls)
            {
                LetGo(url);
            }
        }

        /// <summary>
        /// How often an address was asked for.
        /// </summary>
        public int Count(string url) => Asked.Count(one => one == url);

        /// <summary>
        /// Wait until an address was asked for a number of times.
        /// </summary>
        /// <returns>False where that did not come.</returns>
        public bool WaitUntilAsked(string url, int times, TimeSpan guard)
        {
            lock (_lock)
            {
                while (_asked.Count(one => one == url) < times)
                {
                    if (Monitor.Wait(_lock, guard) == false)
                    {
                        return false;
                    }
                }
                return true;
            }
        }

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var url = request.RequestUri.AbsoluteUri;
            TaskCompletionSource<bool> held;
            lock (_lock)
            {
                _asked.Add(url);
                _held.TryGetValue(url, out held);
                Monitor.PulseAll(_lock);
            }
            Asking(url);
            if (held != null)
            {
                if (HoldsThreads)
                {
                    held.Task.Wait();
                }
                await Task.WhenAny(
                    held.Task,
                    Task.Delay(
                        Timeout.Infinite,
                        IgnoresTokens
                            ? CancellationToken.None
                            : cancellationToken))
                    .ConfigureAwait(false);
                if (IgnoresTokens == false)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
            }
            lock (_lock)
            {
                return _served.TryGetValue(url, out var content)
                    ? new HttpResponseMessage { Content = content() }
                    : new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }
    }
}
