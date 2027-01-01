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

using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace FiftyOne.Pipeline.AgentSignature.Keys
{
    /// <summary>
    /// Passes the element's lines to the site's own logger and drops any
    /// exception from it. What a request reads, and what the work in the
    /// background comes to, must not depend on whether a line was written.
    /// </summary>
    internal class GuardedLogger : ILogger
    {
        private readonly ILogger _logger;
        private bool _closed;

        /// <summary>
        /// Construct a logger.
        /// </summary>
        /// <param name="logger">The logger to pass lines to.</param>
        public GuardedLogger(ILogger logger)
        {
            _logger = logger;
        }

        /// <summary>
        /// The logger itself where it is guarded already, otherwise one that
        /// guards it.
        /// </summary>
        /// <param name="logger">The logger.</param>
        /// <returns>The guarded logger.</returns>
        public static GuardedLogger For(ILogger logger) =>
            logger as GuardedLogger ?? new GuardedLogger(logger);

        /// <summary>
        /// Whether the element has been disposed.
        /// </summary>
        public virtual bool Closed => Volatile.Read(ref _closed);

        /// <summary>
        /// Say that the element is being disposed. Every line made from here
        /// on about a request, a fetch or a read of a registry is at most
        /// Debug, and takes none of the warnings, because a shutdown says
        /// nothing about an address. One made before keeps its level, however
        /// late it is written.
        /// </summary>
        public void Close() => Volatile.Write(ref _closed, true);

        /// <summary>
        /// Write a line about a request, a fetch or a read of a registry.
        /// </summary>
        /// <param name="level">The level.</param>
        /// <param name="text">The line.</param>
        public void Write(LogLevel level, string text)
        {
            if (Closed && level > LogLevel.Debug)
            {
                level = LogLevel.Debug;
            }
            Do(() => WriteIfEnabled(level, () => text));
        }

        /// <summary>
        /// Write such a line at Warning where the item is to be warned of,
        /// and otherwise at Debug.
        /// </summary>
        /// <param name="warned">The items warned of.</param>
        /// <param name="item">The item the line is about.</param>
        /// <param name="text">The line.</param>
        public void WriteOnce(
            WarnedItems warned, string item, string text) =>
            WriteOnce(warned, item, () => text);

        /// <summary>
        /// The same for a line that is made only where it is written.
        /// </summary>
        /// <param name="warned">The items warned of.</param>
        /// <param name="item">The item the line is about.</param>
        /// <param name="text">Makes the line.</param>
        public void WriteOnce(
            WarnedItems warned, string item, Func<string> text)
        {
            var closed = Closed;
            Do(() =>
            {
                // Logging is asked about first, so that an item does not
                // take a warning when nothing would have been written and
                // the line is then lost if logging is turned up later.
                var warn = closed == false &&
                    _logger.IsEnabled(LogLevel.Warning) &&
                    warned.TryTake(item ?? string.Empty);
                WriteIfEnabled(warn ? LogLevel.Warning : LogLevel.Debug, text);
            });
        }

        /// <summary>
        /// Do the work of writing a line, which here is at once.
        /// </summary>
        /// <param name="line">The work.</param>
        protected virtual void Do(Action line)
        {
            Guard(line);
        }

        /// <summary>
        /// Ends once the work that was started last has, and its lines are
        /// written. This is here so that the tests can wait for it.
        /// </summary>
        internal Task LastWork { get; private set; } = Task.CompletedTask;

        /// <summary>
        /// Start work whose result others wait for, such as a fetch, and
        /// write its lines on another thread. The lines are written once they
        /// have the result, or sooner where the work asks for that.
        /// </summary>
        /// <typeparam name="T">The result.</typeparam>
        /// <param name="work">
        /// The work, given the logger it is to write its lines through.
        /// </param>
        /// <returns>The task for the result.</returns>
        public Task<T> StartAndWriteAfter<T>(Func<LaterLines, Task<T>> work)
        {
            var lines = new LaterLines(this);
            var result = new TaskCompletionSource<T>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            LastWork = Task.Run(async () =>
            {
                try
                {
                    result.SetResult(await work(lines).ConfigureAwait(false));
                }
#pragma warning disable CA1031 // Do not catch general exception types
                catch (Exception exception)
#pragma warning restore CA1031
                {
                    // For whoever waits for the result.
                    result.SetException(exception);
                }
                await lines.WriteAll().ConfigureAwait(false);
            });
            return result.Task;
        }

        /// <inheritdoc/>
        public IDisposable BeginScope<TState>(TState state)
        {
            IDisposable scope = null;
            Guard(() => scope = _logger.BeginScope(state));
            return scope;
        }

        /// <summary>
        /// Whether lines of the level are written, which is no where the
        /// logger throws.
        /// </summary>
        /// <param name="logLevel">The level.</param>
        /// <returns>True where they are.</returns>
        public bool IsEnabled(LogLevel logLevel)
        {
            // Asked on every request, so written out here rather than as a
            // call to Guard, which would allocate.
            try
            {
                return _logger.IsEnabled(logLevel);
            }
#pragma warning disable CA1031 // Do not catch general exception types
            catch (Exception)
#pragma warning restore CA1031
            {
                return false;
            }
        }

        /// <inheritdoc/>
        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception exception,
            Func<TState, Exception, string> formatter)
        {
            Guard(() => _logger.Log(
                logLevel, eventId, state, exception, formatter));
        }

        private void WriteIfEnabled(LogLevel level, Func<string> text)
        {
            if (_logger.IsEnabled(level))
            {
                _logger.Log(level, text());
            }
        }

        protected static void Guard(Action call)
        {
            try
            {
                call();
            }
#pragma warning disable CA1031 // Do not catch general exception types
            catch (Exception)
#pragma warning restore CA1031
            {
                // The logger is what failed, so there is nowhere to say so.
            }
        }
    }

    /// <summary>
    /// The same, but keeps the lines until told to write them. For one piece
    /// of work, which writes one line at a time.
    /// </summary>
    internal sealed class LaterLines : GuardedLogger
    {
        private readonly GuardedLogger _owner;
        private List<Action> _lines = new List<Action>();
        private Task _written = Task.CompletedTask;

        /// <summary>
        /// Construct a logger.
        /// </summary>
        /// <param name="owner">
        /// The element's logger, which lines are passed to.
        /// </param>
        public LaterLines(GuardedLogger owner) : base(owner)
        {
            _owner = owner;
        }

        /// <inheritdoc/>
        public override bool Closed => _owner.Closed;

        /// <summary>
        /// Have another thread write the lines kept, in order and after any
        /// it was given before. This does not wait for the logger.
        /// </summary>
        /// <returns>A task that ends once they are written.</returns>
        public Task WriteAll()
        {
            if (_lines.Count == 0)
            {
                return _written;
            }
            var lines = _lines;
            _lines = new List<Action>();
            _written = _written.ContinueWith(
                _ =>
                {
                    foreach (var line in lines)
                    {
                        Guard(line);
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.Default);
            return _written;
        }

        /// <inheritdoc/>
        protected override void Do(Action line) => _lines.Add(line);
    }

    /// <summary>
    /// The same, for what asks for the logger of a type.
    /// </summary>
    /// <typeparam name="T">The type.</typeparam>
    internal sealed class GuardedLogger<T> : GuardedLogger, ILogger<T>
    {
        /// <summary>
        /// Construct a logger.
        /// </summary>
        /// <param name="logger">The logger to pass lines to.</param>
        public GuardedLogger(ILogger<T> logger) : base(logger)
        {
        }
    }
}
