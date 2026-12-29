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
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Keys
{
    /// <summary>
    /// The name lookups of the reads of one registry. Each registry has a few
    /// places of its own for them, apart from the lookups for key
    /// directories. A lookup has its place until it has ended.
    /// </summary>
    internal sealed class LookupPlaces
    {
        /// <summary>
        /// The number of places.
        /// </summary>
        internal const int PLACES = 4;

        private readonly List<Task> _running = new List<Task>();

        /// <summary>
        /// Look a name up in a place of its own, waiting for the answer no
        /// longer than the token allows.
        /// </summary>
        /// <param name="lookUp">Looks the name up.</param>
        /// <param name="host">The name.</param>
        /// <param name="token">Cancels the wait.</param>
        /// <returns>The addresses.</returns>
        /// <exception cref="HttpRequestException">
        /// Thrown where there is no place. Nothing waits for one.
        /// </exception>
        public async Task<IPAddress[]> ResolveAsync(
            Func<string, CancellationToken, Task<IPAddress[]>> lookUp,
            string host,
            CancellationToken token)
        {
            Task<IPAddress[]> lookup;
            lock (_running)
            {
                if (AreTaken())
                {
                    throw new HttpRequestException(
                        "Earlier name lookups are still running.");
                }
                // Started on another thread, so that the caller goes on.
                lookup = Task.Run(() => lookUp(host, token));
                _running.Add(lookup);
            }
            var canceled = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            using (token.Register(() => canceled.TrySetResult(true)))
            {
                if (await Task.WhenAny(lookup, canceled.Task)
                    .ConfigureAwait(false) != lookup)
                {
                    // Read, so that a late failure is not unobserved.
                    _ = lookup.ContinueWith(
                        late => _ = late.Exception,
                        CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default);
                    throw new OperationCanceledException(token);
                }
            }
            return await lookup.ConfigureAwait(false);
        }

        /// <summary>
        /// Where every place is taken, a task that ends as one is free.
        /// Otherwise null.
        /// </summary>
        /// <returns>The task, or null.</returns>
        public Task UntilOneIsFree()
        {
            lock (_running)
            {
                return AreTaken() ? Task.WhenAny(_running) : null;
            }
        }

        private bool AreTaken()
        {
            _running.RemoveAll(lookup => lookup.IsCompleted);
            return _running.Count >= PLACES;
        }
    }
}
