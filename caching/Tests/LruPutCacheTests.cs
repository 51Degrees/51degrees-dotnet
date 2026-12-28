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

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Caching.Tests
{
    /// <summary>
    /// Tests targeting the <see cref="LruPutCache{K, V}"/>.
    /// </summary>
    [TestClass]
    public class LruPutCacheTests
    {
        /// <summary>
        /// Test the 'PutCache' functionality of the LruCache
        /// </summary>
        [TestMethod]
        public void LruPutCache_Get()
        {
            LruPutCache<int, string> cache = new LruPutCache<int, string>(2);

            cache.Put(1, "test");
            var result = cache[1];

            Assert.AreEqual("test", result);
        }

        /// <summary>
        /// Test the 'PutCache' functionality of the LruCache
        /// </summary>
        [TestMethod]
        public void LruPutCache_NoValue()
        {
            LruPutCache<int, string> cache = new LruPutCache<int, string>(2);
            
            var result = cache[1];

            Assert.AreEqual(default(string), result);
        }

        /// <summary>
        /// Test the eviction policy of the LruCache will evict the 
        /// least recently used item.
        /// </summary>
        [TestMethod]
        public void LruPutCache_LruPolicyCheck()
        {
            // Set cache size to 2 with only 1 list
            LruPutCache<int, string> cache = new LruPutCache<int, string>(2, 1);

            // Add three items in a row.
            cache.Put(1, "test1");
            cache.Put(2, "test2");
            cache.Put(3, "test3");
            var result1 = cache[1];
            var result2 = cache[2];
            var result3 = cache[3];

            // The oldest item should have been evicted.
            Assert.AreEqual(default(string), result1);
            Assert.AreEqual("test2", result2);
            Assert.AreEqual("test3", result3);
        }

        /// <summary>
        /// Test the eviction policy of the LruCache will evict the 
        /// least recently used item.
        /// </summary>
        [TestMethod]
        public void LruPutCache_LruPolicyCheck2()
        {
            // Set cache size to 2 with only 1 list
            LruPutCache<int, string> cache = new LruPutCache<int, string>(2, 1);

            // Add two items.
            cache.Put(1, "test1");
            cache.Put(2, "test2");
            // Access the first one.
            var temp = cache[1];
            // Add a third item.
            cache.Put(3, "test3");
            var result1 = cache[1];
            var result2 = cache[2];
            var result3 = cache[3];

            // The second item should have been evicted.
            Assert.AreEqual("test1", result1);
            Assert.AreEqual(default(string), result2);
            Assert.AreEqual("test3", result3);
        }

        
        /// <summary>
        /// Test the cache in a high-concurrency scenario
        /// </summary>
        [TestMethod]
        public void LruPutCache_HighConcurrency()
        {
            // Create a cache that can hold 100 items
            LruPutCache<int, string> cache = new LruPutCache<int, string>(100);

            // Create a queue with 1 million random key values from 0 to 199.
            Random rnd = new Random();
            ConcurrentQueue<int> queue = new ConcurrentQueue<int>();
            int totalRequests = 1000000;
            for(int i = 0; i < totalRequests; i++)
            {
                queue.Enqueue(rnd.Next(200));
            }

            // Create 50 tasks that will read from the queue of keys and 
            // query the cache to retrieve the data.
            List<Task> tasks = new List<Task>();
            int hits = 0;
            for(int i = 0; i < 50; i++)
            {
                tasks.Add(new Task(() =>
                {
                    int key = 0;
                    while (queue.TryDequeue(out key))
                    {
                        var result = cache[key];
                        if (result == default(string))
                        {
                            // If the data is not present then add it.
                            cache.Put(key, "test" + key);
                        }
                        else
                        {
                            // If the data is present then make sure
                            // it's correct.
                            Assert.AreEqual("test" + key, result);
                            Interlocked.Increment(ref hits);
                        }
                    }
                }));
            }
            // Start all the tasks as simultaneously as we can.
            foreach(var task in tasks)
            {
                task.Start();
            }
            
            // Wait for all the tasks to finish.
            Task.WaitAll(tasks.ToArray());
            // Check that all the tasks completed successfully.
            foreach(var task in tasks)
            {
                Assert.IsTrue(task.IsCompletedSuccessfully, 
                    "Error in task: " + (task.Exception == null ? 
                    "unknown" : task.Exception.ToString()));
            }
            // Check that there were a reasonable number of hits.
            // It should be approx 50% but is random so we leave a large
            // margin of error and go for 10%. 
            // If it's below this then something is definitely wrong.
            Assert.IsTrue(hits > totalRequests / 10, 
                $"Expected number of cache hits to be at least 10% but was " +
                $"actually {((float)hits / totalRequests) * 100}%");
        }

        /// <summary>
        /// Check that a cache configured to not replace existing items does
        /// not do it if an item with an existing key is added.
        /// </summary>
        [TestMethod]
        public void LruPutCache_DontReplace()
        {
            // Create a cache. Use a size of two to rule out the case where the
            // second add removes the first by the LRU rules
            var cache = new LruPutCacheBuilder()
                .SetUpdateExisting(false)
                .Build<int, string>(2);
            // Add an item to the cache
            cache.Put(1, "test");
            // Add another item to the cache using the same key
            cache.Put(1, "replacement");
            // Get
            var result = cache[1];
            // Check
            Assert.AreEqual(
                "test", result,
                "The existing value was overwritten in the cache");
        }

        /// <summary>
        /// Check that a cache configured to not replace existing items does so
        /// if an item with an existing key is added.
        /// </summary>
        [TestMethod]
        public void LruPutCache_Replace()
        {
            // Create a cache. Use a size of two to rule out the case where the
            // second add removes the first by the LRU rules
            var cache = new LruPutCacheBuilder()
                .SetUpdateExisting(true)
                .Build<int, string>(2);
            // Add an item to the cache
            cache.Put(1, "test");
            // Add another item to the cache using the same key
            cache.Put(1, "replacement");
            // Get
            var result = cache[1];
            // Check
            Assert.AreEqual(
                "replacement", result,
                "The existing value was not overwritten in the cache");
        }

        /// <summary>
        /// Check that a cache configured to not replace existing items 
        /// works correctly when the cache uses multiple internal lists.
        /// (These lists are used to mitigate contention during concurrent access)
        /// </summary>
        [TestMethod]
        public void LruPutCache_Replace_MultipleLists()
        {
            // Create a cache. Use a size of two to rule out the case where the
            // second add removes the first by the LRU rules
            var cache = new LruPutCacheBuilder()
                .SetUpdateExisting(true)
                // Make sure there are at least 4 internal lists.
                .SetConcurrency(4)
                .Build<int, string>(2);
            // Add an item to the cache
            cache.Put(1, "test");
            // Replace the item many times. This is done to ensure that 
            // different lists are accessed.
            for (int i = 0; i <= 100; i++)
            {
                // Add another item to the cache using the same key
                cache.Put(1, $"replacement {i}");
            }
            // Get
            var result = cache[1];
            // Check
            Assert.AreEqual(
                "replacement 100", result,
                "The existing value was not overwritten in the cache");
        }

        /// <summary>
        /// The number of keys the concurrent replacement test uses, which
        /// is also the cache's size, so no item is removed for space.
        /// </summary>
        private const int ReplaceKeyCount = 16;

        /// <summary>
        /// The number of threads replacing items at once.
        /// </summary>
        private const int ReplaceThreadCount = 8;

        /// <summary>
        /// The number of replacements each thread makes.
        /// </summary>
        private const int ReplacementsPerThread = 200000;

        /// <summary>
        /// How long the replacements are given to finish. The time each run
        /// took is written to the test output.
        /// </summary>
        private const int ReplaceFinishSeconds = 60;

        /// <summary>
        /// Replacements made on several threads at once all finish. A
        /// replacement puts the new item in a list chosen at random and
        /// takes the old item out of its own list, so two replacements
        /// can work on the same two lists in opposite directions. Each must
        /// not hold one list's lock while it waits for the other's.
        /// Afterwards each key must be held by exactly one item in the
        /// lists, the one the cache returns, so that no replacement has
        /// left an item behind that the cache has lost track of.
        /// </summary>
        [TestMethod]
        public void LruPutCache_Replace_ConcurrentReplacementsFinish()
        {
            var cache = new LruPutCacheBuilder()
                .SetUpdateExisting(true)
                // Two lists, so that half of the replacements move an item
                // from one list to the other.
                .SetConcurrency(2)
                .Build<int, int>(ReplaceKeyCount);
            for (var key = 0; key < ReplaceKeyCount; key++)
            {
                cache.Put(key, 0);
            }
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var tasks = new Task[ReplaceThreadCount];
            for (var t = 0; t < tasks.Length; t++)
            {
                var seed = t;
                // A long running task has its own background thread, so a
                // thread that never finishes does not stop the test run
                // from ending.
                tasks[t] = Task.Factory.StartNew(() =>
                {
                    var random = new Random(seed);
                    for (var i = 0; i < ReplacementsPerThread; i++)
                    {
                        cache.Put(random.Next(ReplaceKeyCount), i);
                    }
                }, TaskCreationOptions.LongRunning);
            }
            var finished = Task.WaitAll(
                tasks, TimeSpan.FromSeconds(ReplaceFinishSeconds));
            Console.WriteLine(
                $"{ReplaceThreadCount} threads made {ReplacementsPerThread} " +
                $"replacements each in {timer.ElapsedMilliseconds} ms, " +
                $"finished: {finished}.");
            Assert.IsTrue(
                finished,
                $"The replacements did not finish in " +
                $"{ReplaceFinishSeconds} seconds, so at least two of them " +
                "are each waiting for a list lock the other holds.");

            // Each key is held once, by a valid item in one of the lists,
            // and that item is the one the cache returns for the key. An
            // item left in a list that the cache no longer returns means a
            // replacement lost track of it.
            // The lists are read first, because reading the cache moves the
            // item it returns to the front of its list.
            var lists = ((LruCacheBase<int, int>)cache)._linkedLists;
            var items = new List<KeyValuePair<int, int>>();
            foreach (var list in lists)
            {
                for (var item = list.First; item != null; item = item.Next)
                {
                    Assert.IsTrue(
                        item.IsValid,
                        $"An item for key {item.Key} is in a list but not " +
                        "valid.");
                    items.Add(new KeyValuePair<int, int>(
                        item.Key, item.Value));
                }
            }
            var held = new List<int>();
            foreach (var item in items)
            {
                Assert.AreEqual(
                    item.Value,
                    cache[item.Key],
                    $"The item in the list for key {item.Key} is not the " +
                    "one the cache returns.");
                held.Add(item.Key);
            }
            held.Sort();
            var keys = new List<int>();
            for (var key = 0; key < ReplaceKeyCount; key++)
            {
                keys.Add(key);
            }
            CollectionAssert.AreEqual(
                keys,
                held,
                "Each key must be held by exactly one item in the lists.");
        }

        /// <summary>
        /// The size of the cache in the eviction test, small so that each
        /// list holds only one or two items.
        /// </summary>
        private const int EvictCacheSize = 4;

        /// <summary>
        /// The number of keys the eviction test uses, many more than the
        /// cache holds, so most puts add a new item and evict one.
        /// </summary>
        private const int EvictKeyCount = 64;

        /// <summary>
        /// The number of threads putting items at once in the eviction test.
        /// </summary>
        private const int EvictThreadCount = 8;

        /// <summary>
        /// The number of puts each thread makes in the eviction test.
        /// </summary>
        private const int EvictPutsPerThread = 200000;

        /// <summary>
        /// How long the eviction test's puts are given to finish. The time
        /// each run took is written to the test output.
        /// </summary>
        private const int EvictFinishSeconds = 60;

        /// <summary>
        /// Puts of new keys and replacements made on several threads at once
        /// to a full cache with small lists all succeed, leave each list
        /// whole, and leave the cache at its size.
        /// </summary>
        [TestMethod]
        public void LruPutCache_EvictWhileReplacing_ListsStayWhole()
        {
            var cache = new LruPutCacheBuilder()
                .SetUpdateExisting(true)
                .SetConcurrency(2)
                .Build<int, int>(EvictCacheSize);
            var errors = new ConcurrentQueue<Exception>();
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var tasks = new Task[EvictThreadCount];
            using (var start = new Barrier(EvictThreadCount))
            {
                for (var t = 0; t < tasks.Length; t++)
                {
                    var seed = t;
                    // A long running task has its own background thread, so
                    // a thread that never finishes does not stop the test
                    // run from ending.
                    tasks[t] = Task.Factory.StartNew(() =>
                    {
                        var random = new Random(seed);
                        start.SignalAndWait();
                        try
                        {
                            for (var i = 0; i < EvictPutsPerThread; i++)
                            {
                                cache.Put(random.Next(EvictKeyCount), i);
                            }
                        }
                        catch (Exception ex)
                        {
                            errors.Enqueue(ex);
                        }
                    }, TaskCreationOptions.LongRunning);
                }
                var finished = Task.WaitAll(
                    tasks, TimeSpan.FromSeconds(EvictFinishSeconds));
                Console.WriteLine(
                    $"{EvictThreadCount} threads made {EvictPutsPerThread} " +
                    $"puts each in {timer.ElapsedMilliseconds} ms, " +
                    $"finished: {finished}, errors: {errors.Count}.");
                Assert.IsTrue(
                    finished,
                    $"The puts did not finish in {EvictFinishSeconds} " +
                    "seconds.");
            }
            Assert.IsTrue(
                errors.IsEmpty,
                $"{errors.Count} threads stopped with an exception. The " +
                $"first: {(errors.TryPeek(out var first) ? first : null)}");

            // One more put of a new key, with no other thread running,
            // brings the cache to its size whatever the last concurrent
            // puts left.
            cache.Put(EvictKeyCount, 0);

            // Each list's chain runs from First to Last, with every item
            // valid and linked back to the one before it.
            var lists = ((LruCacheBase<int, int>)cache)._linkedLists;
            var held = 0;
            foreach (var list in lists)
            {
                LruCacheBase<int, int>.CachedItem previous = null;
                var count = 0;
                for (var item = list.First; item != null; item = item.Next)
                {
                    // A chain longer than the number of keys has a loop.
                    Assert.IsTrue(
                        ++count <= EvictKeyCount,
                        "A list's chain is longer than the number of keys.");
                    Assert.IsTrue(
                        item.IsValid,
                        $"An item for key {item.Key} is in a list but not " +
                        "valid.");
                    Assert.AreSame(
                        previous,
                        item.Previous,
                        $"The item for key {item.Key} does not link back to " +
                        "the item before it.");
                    previous = item;
                }
                Assert.AreSame(
                    previous,
                    list.Last,
                    "A list's last item is not the end of its chain.");
                held += count;
            }

            // The cache holds no more items than its size.
            Console.WriteLine($"The lists hold {held} items.");
            Assert.IsTrue(
                held <= EvictCacheSize,
                $"The lists hold {held} items, more than the cache's size " +
                $"of {EvictCacheSize}.");
        }

        /// <summary>
        /// Test the Time-based LRU cache feature.
        /// Check if the item expiring will result in the default value 
        /// being returned.
        /// </summary>
        [TestMethod]
        public void TlruPutCache_Expired()
        {
            // Create the cache. Set item lifetime to 1 tick so that it 
            // expires between adding the item and getting it.
            var cache = new LruPutCacheBuilder()
                .SetItemLifetime(TimeSpan.FromTicks(1))
                .Build<int, string>(2);

            cache.Put(1, "Test Value");
            Thread.Sleep(1);
            var result = cache[1];

            Assert.IsNull(result);
        }

        /// <summary>
        /// Test the Time-based LRU cache feature.
        /// Check if the existing item will be returned if it has not expired.
        /// </summary>
        [TestMethod]
        public void TlruLoadingCache_NotExpired()
        {
            // Create the cache. Set item lifetime to 1 day so that it 
            // does not expire between adding the item and getting it.
            var cache = new LruPutCacheBuilder()
                .SetItemLifetime(TimeSpan.FromDays(1))
                .Build<int, string>(2);

            cache.Put(1, "Test Value");
            Thread.Sleep(1);
            var result = cache[1];

            Assert.AreEqual("Test Value", result);
        }

    }
}
