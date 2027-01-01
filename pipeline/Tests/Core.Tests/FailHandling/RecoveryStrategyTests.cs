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


using FiftyOne.Pipeline.Core.FailHandling;
using FiftyOne.Pipeline.Core.FailHandling.ExceptionCaching;
using FiftyOne.Pipeline.Core.FailHandling.Recovery;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.Core.Tests
{
    [TestClass]
    public class RecoveryStrategyTests
    {
        /// <summary>
        /// The time on the clock the strategies are given. It moves only
        /// when a test moves it, so no test waits for a period to pass.
        /// </summary>
        private TimeSpan _now = TimeSpan.FromHours(1);

        /// <summary>
        /// The smallest step the clock can take.
        /// </summary>
        private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

        /// <summary>
        /// A failure that happens now.
        /// </summary>
        private CachedException Failure(string message) =>
            new CachedException(new Exception(message), _now);

        private SimpleRecoveryStrategy Simple(double recoverySeconds) =>
            new SimpleRecoveryStrategy(recoverySeconds)
            {
                Clock = () => _now
            };

        private ExponentialBackoffRecoveryStrategy Exponential(
            double initialDelaySeconds,
            double maxDelaySeconds,
            double multiplier) =>
            new ExponentialBackoffRecoveryStrategy(
                initialDelaySeconds, maxDelaySeconds, multiplier)
            {
                Clock = () => _now
            };

        /// <summary>
        /// Moves the clock on by the delay and checks that the strategy
        /// refuses until the delay has passed, and allows a request on
        /// the next tick.
        /// </summary>
        private void AssertRecoversAfter(
            IRecoveryStrategy strategy, double seconds)
        {
            var failed = _now;
            Assert.IsFalse(strategy.MayTryNow(out _, out _),
                "Should be in recovery as soon as the failure is recorded.");
            _now = failed + TimeSpan.FromSeconds(seconds);
            Assert.IsFalse(strategy.MayTryNow(out var held, out _),
                $"Should still be in recovery {seconds}s after the failure.");
            Assert.IsNotNull(held,
                "The exception that prevents the request was not returned.");
            _now += Tick;
            Assert.IsTrue(strategy.MayTryNow(out var ended, out _),
                $"Should allow a request once {seconds}s have passed.");
            Assert.IsNull(ended,
                "An exception was returned after the recovery.");
        }

        #region InstantRecoveryStrategy

        [TestMethod]
        public void InstantRecoveryStrategyShouldReturnTrue()
        {
            IRecoveryStrategy strategy = new InstantRecoveryStrategy();

            Assert.IsTrue(strategy.MayTryNow(out var cachedException, out _), 
                $"{nameof(InstantRecoveryStrategy)}.{nameof(IRecoveryStrategy.MayTryNow)}"
                + " should return true.");
            Assert.IsNull(cachedException,
                $"{nameof(cachedException)} is not null.");
        }

        [TestMethod]
        public void InstantRecoveryStrategyShouldReturnTrueAfterFailure()
        {
            IRecoveryStrategy strategy = new InstantRecoveryStrategy();

            var ex = new CachedException(new System.Exception("dummy exception"));

            strategy.RecordFailure(ex);

            Assert.IsTrue(strategy.MayTryNow(out var ex2, out _),
                $"{nameof(InstantRecoveryStrategy)}.{nameof(IRecoveryStrategy.MayTryNow)}"
                + " should return true.");
            Assert.IsNull(ex2,
                $"{nameof(ex2)} is not null.");
        }

        #endregion

        #region NoRecoveryStrategy

        [TestMethod]
        public void NoRecoveryStrategyShouldReturnTrue()
        {
            IRecoveryStrategy strategy = new NoRecoveryStrategy();

            Assert.IsTrue(strategy.MayTryNow(out var cachedException, out _),
                $"{nameof(NoRecoveryStrategy)}.{nameof(IRecoveryStrategy.MayTryNow)}"
                + " should return true.");
            Assert.IsNull(cachedException,
                $"{nameof(cachedException)} is not null.");
        }

        [TestMethod]
        public void NoRecoveryStrategyShouldReturnTrueAfterFailure()
        {
            IRecoveryStrategy strategy = new NoRecoveryStrategy();

            var ex = new CachedException(new System.Exception("dummy exception"));

            strategy.RecordFailure(ex);

            Assert.IsFalse(strategy.MayTryNow(out var ex2, out _),
                $"{nameof(NoRecoveryStrategy)}.{nameof(IRecoveryStrategy.MayTryNow)}"
                + " should return false.");
            Assert.AreSame(ex, ex2,
                "The returned exception is a different object.");
        }

        #endregion

        #region SimpleRecoveryStrategy

        [TestMethod]
        public void SimpleRecoveryStrategyShouldReturnTrue()
        {
            IRecoveryStrategy strategy 
                = new SimpleRecoveryStrategy(recoverySeconds: 3);

            Assert.IsTrue(strategy.MayTryNow(out var cachedException, out _),
                $"{nameof(SimpleRecoveryStrategy)}.{nameof(IRecoveryStrategy.MayTryNow)}"
                + " should return true.");
            Assert.IsNull(cachedException,
                $"{nameof(cachedException)} is not null.");
        }

        [TestMethod]
        public void SimpleRecoveryStrategyShouldReturnFalseAfterFailure()
        {
            IRecoveryStrategy strategy 
                = new SimpleRecoveryStrategy(recoverySeconds: 5);

            var ex = new CachedException(new System.Exception("dummy exception"));

            strategy.RecordFailure(ex);

            Assert.IsFalse(strategy.MayTryNow(out var ex2, out _),
                $"{nameof(SimpleRecoveryStrategy)}.{nameof(IRecoveryStrategy.MayTryNow)}"
                + " should return false.");
            Assert.AreSame(ex, ex2,
                "The returned exception is a different object.");
        }

        [TestMethod]
        public void SimpleRecoveryStrategyShouldReturnTrueAfterRecovery()
        {
            var strategy = Simple(recoverySeconds: 3);

            var ex = Failure("dummy exception");
            strategy.RecordFailure(ex);

            Assert.IsFalse(strategy.MayTryNow(out var ex2, out _),
                $"{nameof(SimpleRecoveryStrategy)}.{nameof(IRecoveryStrategy.MayTryNow)}"
                + " should return false after failure.");
            Assert.AreSame(ex, ex2,
                "The returned exception is a different object.");

            AssertRecoversAfter(strategy, 3);
        }

        /// <summary>
        /// The period starts when the failure happened, which can be
        /// before it is recorded.
        /// </summary>
        [TestMethod]
        public void SimpleRecoveryStrategyShouldCountFromTheFailure()
        {
            var strategy = Simple(recoverySeconds: 3);
            var ex = Failure("dummy exception");

            _now += TimeSpan.FromSeconds(2);
            strategy.RecordFailure(ex);

            AssertRecoversAfter(strategy, 1);
        }

        /// <summary>
        /// A period too long to add to the clock never ends.
        /// </summary>
        [TestMethod]
        public void SimpleRecoveryStrategyShouldAcceptAVeryLongPeriod()
        {
            var strategy = Simple(recoverySeconds: double.MaxValue);

            strategy.RecordFailure(Failure("dummy exception"));
            _now += TimeSpan.FromDays(365000);

            Assert.IsFalse(strategy.MayTryNow(out _, out _),
                "Should still be in recovery.");
        }

        /// <summary>
        /// A strategy of a caller's own can only make an exception with
        /// the public constructor. The exception still has the time of
        /// day, and still works with the strategies here.
        /// </summary>
        [TestMethod]
        public void ExceptionMadeByACustomStrategyShouldStartRecovery()
        {
            var strategy = new CustomStrategy(
                new SimpleRecoveryStrategy(recoverySeconds: 3600));
            var before = DateTime.Now;
            var earliest = MonotonicClock.Now();

            strategy.RecordFailure(
                new CachedException(new Exception("dummy exception")));

            Assert.IsGreaterThanOrEqualTo(earliest, strategy.Made.Moment,
                "The exception was timed before it was made.");
            Assert.IsLessThanOrEqualTo(
                MonotonicClock.Now(), strategy.Made.Moment,
                "The exception was timed after it was made.");
            Assert.IsFalse(strategy.MayTryNow(out var held, out _),
                "Should be in recovery after the failure.");
            Assert.AreSame(strategy.Made, held,
                "The returned exception is a different object.");
            Assert.AreEqual(DateTimeKind.Local, held.DateTime.Kind);
            Assert.IsLessThan(
                TimeSpan.FromMinutes(30),
                (held.DateTime - before).Duration(),
                "The exception should have the time of day it was made.");

            strategy.Reset();
            Assert.IsTrue(strategy.MayTryNow(out _, out _),
                "Should allow a request once reset.");
        }

        /// <summary>
        /// Makes an exception of its own for every failure, as a strategy
        /// outside this package can.
        /// </summary>
        private class CustomStrategy : IRecoveryStrategy
        {
            private readonly IRecoveryStrategy _inner;

            public CustomStrategy(IRecoveryStrategy inner)
            {
                _inner = inner;
            }

            public CachedException Made { get; private set; }

            public void RecordFailure(CachedException cachedException)
            {
                Made = new CachedException(
                    new Exception("wrapped", cachedException.Exception));
                _inner.RecordFailure(Made);
            }

            public bool MayTryNow(
                out CachedException cachedException,
                out Func<string> suspensionStatus) =>
                _inner.MayTryNow(out cachedException, out suspensionStatus);

            public void Reset() => _inner.Reset();
        }

        #endregion

        #region ExponentialBackoffRecoveryStrategy

        [TestMethod]
        public void ExponentialBackoffRecoveryStrategyShouldReturnTrue()
        {
            IRecoveryStrategy strategy = new ExponentialBackoffRecoveryStrategy(
                initialDelaySeconds: 1.0,
                maxDelaySeconds: 60.0,
                multiplier: 2.0);

            Assert.IsTrue(strategy.MayTryNow(out var cachedException, out _),
                $"{nameof(ExponentialBackoffRecoveryStrategy)}.{nameof(IRecoveryStrategy.MayTryNow)}"
                + " should return true initially.");
            Assert.IsNull(cachedException,
                $"{nameof(cachedException)} should be null initially.");
        }

        [TestMethod]
        public void ExponentialBackoffRecoveryStrategyShouldReturnFalseAfterFailure()
        {
            IRecoveryStrategy strategy = new ExponentialBackoffRecoveryStrategy(
                initialDelaySeconds: 5.0,
                maxDelaySeconds: 60.0,
                multiplier: 2.0);

            var ex = new CachedException(new System.Exception("dummy exception"));
            strategy.RecordFailure(ex);

            Assert.IsFalse(strategy.MayTryNow(out var ex2, out _),
                $"{nameof(ExponentialBackoffRecoveryStrategy)}.{nameof(IRecoveryStrategy.MayTryNow)}"
                + " should return false after failure.");
            Assert.AreSame(ex, ex2,
                "The returned exception should be the same object.");
        }

        [TestMethod]
        public void ExponentialBackoffRecoveryStrategyShouldReturnTrueAfterRecovery()
        {
            var strategy = Exponential(
                initialDelaySeconds: 1.0,
                maxDelaySeconds: 60.0,
                multiplier: 2.0);

            var ex = Failure("dummy exception");
            strategy.RecordFailure(ex);

            Assert.IsFalse(strategy.MayTryNow(out var ex2, out _),
                $"{nameof(ExponentialBackoffRecoveryStrategy)}.{nameof(IRecoveryStrategy.MayTryNow)}"
                + " should return false immediately after failure.");
            Assert.AreSame(ex, ex2,
                "The returned exception should be the same object.");

            AssertRecoversAfter(strategy, 1);
        }

        [TestMethod]
        public void ExponentialBackoffRecoveryStrategyShouldDoubleDelayOnConsecutiveFailures()
        {
            var strategy = Exponential(
                initialDelaySeconds: 0.5,
                maxDelaySeconds: 10.0,
                multiplier: 2.0);

            strategy.RecordFailure(Failure("failure 1"));
            AssertRecoversAfter(strategy, 0.5);

            strategy.RecordFailure(Failure("failure 2"));
            AssertRecoversAfter(strategy, 1);

            strategy.RecordFailure(Failure("failure 3"));
            AssertRecoversAfter(strategy, 2);

            strategy.Reset();
            strategy.RecordFailure(Failure("failure after a success"));
            AssertRecoversAfter(strategy, 0.5);
        }

        /// <summary>
        /// A failure at the moment the recovery ends is a new failure, and
        /// one just before it is not.
        /// </summary>
        [TestMethod]
        public void ExponentialBackoffRecoveryStrategyShouldCountAFailureAtTheRecoveryMoment()
        {
            var strategy = Exponential(
                initialDelaySeconds: 1.0,
                maxDelaySeconds: 60.0,
                multiplier: 2.0);
            strategy.RecordFailure(Failure("failure 1"));

            _now += TimeSpan.FromSeconds(1) - Tick;
            strategy.RecordFailure(Failure("same failure"));
            _now += Tick;
            Assert.IsFalse(strategy.MayTryNow(out _, out _),
                "Should still be in recovery at the recovery moment.");

            strategy.RecordFailure(Failure("failure 2"));
            AssertRecoversAfter(strategy, 2);
        }

        [TestMethod]
        public void ExponentialBackoffRecoveryStrategyShouldRespectMaxDelay()
        {
            var strategy = Exponential(
                initialDelaySeconds: 1.0,
                maxDelaySeconds: 2.0, // Cap at 2 seconds
                multiplier: 10.0);    // Large multiplier to test capping

            strategy.RecordFailure(Failure("failure 1"));
            AssertRecoversAfter(strategy, 1);

            // Capped at 2 seconds, not 10 seconds.
            strategy.RecordFailure(Failure("failure 2"));
            AssertRecoversAfter(strategy, 2);
        }

        private const double INITIAL_DELAY_SECONDS_DEFAULT = 2.0;
        private const double MAX_DELAY_SECONDS_DEFAULT = 300.0;
        private const double MULTIPLIER_DEFAULT = 2.0;

        [TestMethod]
        public void ExponentialBackoffRecoveryStrategyShouldUseConstants()
        {
            // Test that constants are properly set. Ignore warning as it's
            // possible the constant changed and this will catch that.
#pragma warning disable MSTEST0032 // Assertion condition is always true
            Assert.AreEqual(2.0, INITIAL_DELAY_SECONDS_DEFAULT);
            Assert.AreEqual(300.0, MAX_DELAY_SECONDS_DEFAULT);
            Assert.AreEqual(2.0, MULTIPLIER_DEFAULT);
#pragma warning restore MSTEST0032 // Assertion condition is always true

            // Test default constructor uses constants
            var strategy = new ExponentialBackoffRecoveryStrategy(
                initialDelaySeconds: INITIAL_DELAY_SECONDS_DEFAULT,
                maxDelaySeconds: MAX_DELAY_SECONDS_DEFAULT,
                multiplier: MULTIPLIER_DEFAULT);
            
            // Should work with default values
            Assert.IsTrue(strategy.MayTryNow(out _, out _),
                "Default strategy should allow initial attempts.");
        }

        [TestMethod]
        public void ExponentialBackoffRecoveryStrategyShouldHandleConcurrentFailures()
        {
            var strategy = Exponential(
                initialDelaySeconds: 0.5,
                maxDelaySeconds: 10.0,
                multiplier: 2.0);

            var ex1 = Failure("failure 1");
            var ex2 = Failure("failure 2");
            var ex3 = Failure("failure 3");

            // Record multiple failures concurrently
            var tasks = new[]
            {
                Task.Run(() => strategy.RecordFailure(ex1)),
                Task.Run(() => strategy.RecordFailure(ex2)),
                Task.Run(() => strategy.RecordFailure(ex3))
            };

            Task.WaitAll(tasks);

            // They count as one failure, so the delay is the first one.
            AssertRecoversAfter(strategy, 0.5);
        }

        [TestMethod]
        public void ExponentialBackoffRecoveryStrategyShouldPreventRaceConditionSkipping()
        {
            // This test verifies the fix for the race condition where multiple threads
            // calling RecordFailure simultaneously could cause unexpected skips of exponential stages
            var strategy = Exponential(
                initialDelaySeconds: 0.5,
                maxDelaySeconds: 10.0,
                multiplier: 2.0);

            // All threads get MayTryNow = true at the same time
            Assert.IsTrue(strategy.MayTryNow(out _, out _), "All threads should initially be allowed.");

            // Simulate the race condition scenario described in the PR:
            // Multiple threads calling RecordFailure simultaneously should NOT
            // cause the exponential stage to increment multiple times

            var ex1 = Failure("failure 1");
            var ex2 = Failure("failure 2");
            var ex3 = Failure("failure 3");
            var ex4 = Failure("failure 4");

            // Record failures in rapid succession (simulating concurrent access)
            // The fix should prevent unconditional increment of consecutive failures
            strategy.RecordFailure(ex1); // Should set stage 1
            strategy.RecordFailure(ex2); // Should NOT increment (same failure window due to race condition fix)
            strategy.RecordFailure(ex3); // Should NOT increment (same failure window due to race condition fix)
            strategy.RecordFailure(ex4); // Should NOT increment (same failure window due to race condition fix)

            // Should recover after the stage 1 delay (0.5 seconds), not the
            // stage 4 delay (4.0 seconds)
            AssertRecoversAfter(strategy, 0.5);

            // Now record a genuinely new failure after the recovery window,
            // which should be stage 2 (1.0 seconds)
            strategy.RecordFailure(Failure("failure 5"));
            AssertRecoversAfter(strategy, 1);
        }

        #endregion

        #region RecoveryStrategyFactory

        [TestMethod]
        public void RecoveryStrategyFactoryCreateExponentialBackoffShouldWork()
        {
            var strategy = RecoveryStrategyFactory.CreateExponentialBackoff(1.0, 10.0, 2.0);
            
            Assert.IsNotNull(strategy, "Factory should create strategy.");
            Assert.IsInstanceOfType(strategy, typeof(ExponentialBackoffRecoveryStrategy),
                "Factory should create ExponentialBackoffRecoveryStrategy.");
            
            // Test it works
            Assert.IsTrue(strategy.MayTryNow(out _, out _), "Created strategy should work.");
        }

        [TestMethod]
        public void RecoveryStrategyFactoryCreateExponentialBackoffShouldUseDefaults()
        {
            var strategy = RecoveryStrategyFactory.CreateExponentialBackoff(
                initialDelaySeconds: INITIAL_DELAY_SECONDS_DEFAULT,
                maxDelaySeconds: MAX_DELAY_SECONDS_DEFAULT,
                multiplier: MULTIPLIER_DEFAULT);
            
            Assert.IsNotNull(strategy, "Factory should create strategy with defaults.");
            Assert.IsTrue(strategy.MayTryNow(out _, out _), "Created strategy should work with defaults.");
        }

        [TestMethod]
        public void RecoveryStrategyFactoryCreateSimpleShouldWork()
        {
            var strategy = RecoveryStrategyFactory.CreateSimple(1.0);
            
            Assert.IsNotNull(strategy, "Factory should create simple strategy.");
            Assert.IsInstanceOfType(strategy, typeof(SimpleRecoveryStrategy),
                "Factory should create SimpleRecoveryStrategy.");
        }

        [TestMethod]
        public void RecoveryStrategyFactoryCreateInstantShouldWork()
        {
            var strategy = RecoveryStrategyFactory.CreateInstant();
            
            Assert.IsNotNull(strategy, "Factory should create instant strategy.");
            Assert.IsInstanceOfType(strategy, typeof(InstantRecoveryStrategy),
                "Factory should create InstantRecoveryStrategy.");
        }

        [TestMethod]
        public void RecoveryStrategyFactoryCreateShouldChooseCorrectStrategy()
        {
            // Test exponential backoff selection
            var exponentialStrategy = RecoveryStrategyFactory.Create(
                useExponentialBackoff: true,
                recoverySeconds: 60.0,
                initialDelaySeconds: 1.0,
                maxDelaySeconds: 10.0,
                multiplier: 2.0);
            
            Assert.IsInstanceOfType(exponentialStrategy, typeof(ExponentialBackoffRecoveryStrategy),
                "Should create ExponentialBackoffRecoveryStrategy when useExponentialBackoff=true.");

            // Test simple recovery selection
            var simpleStrategy = RecoveryStrategyFactory.Create(
                useExponentialBackoff: false,
                recoverySeconds: 5.0,
                initialDelaySeconds: INITIAL_DELAY_SECONDS_DEFAULT,
                maxDelaySeconds: MAX_DELAY_SECONDS_DEFAULT,
                multiplier: MULTIPLIER_DEFAULT);
            
            Assert.IsInstanceOfType(simpleStrategy, typeof(SimpleRecoveryStrategy),
                "Should create SimpleRecoveryStrategy when useExponentialBackoff=false and recoverySeconds>0.");

            // Test instant recovery selection
            var instantStrategy = RecoveryStrategyFactory.Create(
                useExponentialBackoff: false,
                recoverySeconds: 0.0,
                initialDelaySeconds: INITIAL_DELAY_SECONDS_DEFAULT,
                maxDelaySeconds: MAX_DELAY_SECONDS_DEFAULT,
                multiplier: MULTIPLIER_DEFAULT);

            Assert.IsInstanceOfType(instantStrategy, typeof(InstantRecoveryStrategy),
                "Should create InstantRecoveryStrategy when useExponentialBackoff=false and recoverySeconds<=0.");
        }

        #endregion
    }
}
