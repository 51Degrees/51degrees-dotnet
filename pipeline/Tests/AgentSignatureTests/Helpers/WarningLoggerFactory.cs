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

namespace FiftyOne.Pipeline.AgentSignature.Tests.Helpers
{
    /// <summary>
    /// Keeps the warnings and the debug lines written to the log.
    /// </summary>
    internal sealed class WarningLoggerFactory : ILoggerFactory
    {
        public IList<string> Warnings { get; } = new List<string>();

        public IList<string> Debugs { get; } = new List<string>();

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) =>
            new WarningLogger(this);

        public void Dispose()
        {
        }

        private sealed class WarningLogger : ILogger
        {
            private readonly WarningLoggerFactory _factory;

            public WarningLogger(WarningLoggerFactory factory)
            {
                _factory = factory;
            }

            public IDisposable BeginScope<TState>(TState state) => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception exception,
                Func<TState, Exception, string> formatter)
            {
                var kept = logLevel == LogLevel.Warning
                    ? _factory.Warnings
                    : logLevel == LogLevel.Debug ? _factory.Debugs : null;
                if (kept != null)
                {
                    lock (kept)
                    {
                        kept.Add(formatter(state, exception));
                    }
                }
            }
        }
    }
}
