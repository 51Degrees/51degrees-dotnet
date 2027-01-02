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

using FiftyOne.Pipeline.AgentSignature.Keys;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Tests
{
    /// <summary>
    /// The places a registry has for the name lookups of its reads.
    /// </summary>
    [TestClass]
    public class LookupPlacesTests
    {
        private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);

        /// <summary>
        /// A place is free again once its lookup has ended, and nothing waits
        /// for one.
        /// </summary>
        [TestMethod]
        public void APlaceIsFreeOnceItsLookupHasEnded()
        {
            var places = new LookupPlaces();
            var told = new List<TaskCompletionSource<IPAddress[]>>();
            var started = new CountdownEvent(LookupPlaces.PLACES);
            Task<IPAddress[]> LookUp(string host, CancellationToken token)
            {
                lock (told)
                {
                    told.Add(new TaskCompletionSource<IPAddress[]>());
                    started.Signal();
                    return told[told.Count - 1].Task;
                }
            }

            using (started)
            using (var limit = new CancellationTokenSource())
            {
                var lookups = Enumerable.Range(0, LookupPlaces.PLACES).Select(
                    _ => places.ResolveAsync(LookUp, "a.example", limit.Token))
                    .ToArray();
                Assert.IsTrue(started.Wait(Guard));
                limit.Cancel();
                foreach (var lookup in lookups)
                {
                    Assert.ThrowsException<OperationCanceledException>(
                        () => lookup.GetAwaiter().GetResult());
                }
                var free = places.UntilOneIsFree();
                Assert.IsFalse(free.IsCompleted);
                Assert.ThrowsException<HttpRequestException>(
                    () => places.ResolveAsync(
                        LookUp, "b.example", CancellationToken.None)
                        .GetAwaiter().GetResult());

                told[2].SetResult(new[] { IPAddress.Loopback });
                Assert.IsTrue(free.Wait(Guard));
                Assert.IsNull(places.UntilOneIsFree());
            }
        }
    }
}
