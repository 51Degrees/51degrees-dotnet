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

using FiftyOne.Pipeline.Core.Data;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FiftyOne.Pipeline.Core.FlowElements
{
    /// <summary>
    /// An element that can change the text of a log entry about an error, as
    /// <see cref="FlowElementBase{T, TMeta}"/> does.
    /// </summary>
    internal interface IErrorLogText
    {
        /// <summary>
        /// The text to log, or null where the element changes nothing.
        /// </summary>
        string ErrorLogText(
            Exception exception,
            string text,
            IFlowElement element,
            IFlowData data);
    }

    /// <summary>
    /// Writes log entries about the errors of elements. The text of an error
    /// is given to every element of the Pipeline, whichever element failed,
    /// and an entry holds the text they give back. Where none of them gives
    /// any, the entry holds the exception.
    /// </summary>
    internal static class ErrorLog
    {
        /// <summary>
        /// The text for an error that cannot be read.
        /// </summary>
        internal const string Unreadable = "The error cannot be read.";

        /// <summary>
        /// Writes an entry about an error of an element.
        /// </summary>
        /// <param name="logger">The logger.</param>
        /// <param name="level">The level of the entry.</param>
        /// <param name="exception">The error.</param>
        /// <param name="element">The element, or null.</param>
        /// <param name="data">The flow data, or null.</param>
        /// <param name="message">The message format of the entry.</param>
        /// <param name="args">The values in the message.</param>
        internal static void Write(
            ILogger logger,
            LogLevel level,
            Exception exception,
            IFlowElement element,
            IFlowData data,
            string message,
            params object[] args)
        {
#pragma warning disable CA2254 // The callers give a format.
            if (TryGetText(
                element, exception, data, e => e.ToString(), out var text))
            {
                logger.Log(
                    level,
                    message + " {Error}",
                    args.Concat(new object[] { text }).ToArray());
            }
            else
            {
                logger.Log(level, exception, message, args);
            }
#pragma warning restore CA2254
        }

        /// <summary>
        /// The message of an error of an element, as the elements of the
        /// Pipeline give it.
        /// </summary>
        internal static string MessageOf(
            IFlowElement element, Exception exception, IFlowData data)
        {
            TryGetText(element, exception, data, e => e.Message, out var text);
            return text;
        }

        /// <summary>
        /// Text for a log entry of an element, as the elements of the
        /// Pipeline give it.
        /// </summary>
        internal static string TextOf(
            IFlowElement element, string text, IFlowData data) =>
            MessageOf(element, new Exception(text ?? string.Empty), data);

        /// <summary>
        /// The error for the errors of the elements that processed a flow
        /// data. Its message is as the elements of the Pipeline give it, and
        /// each error in it is as it was.
        /// </summary>
        internal static AggregateException ErrorOf(
            IReadOnlyList<Exception> errors, IFlowData data)
        {
            var error = new AggregateException(errors);
            string message = null;
            TryGetText(
                null, error, data, e => message = e.Message, out var text);
            return text == message ? error : new ProcessException(text, errors);
        }

        /// <summary>
        /// An <see cref="AggregateException"/> with a message of its own in
        /// place of the one made from its causes.
        /// </summary>
        private sealed class ProcessException : AggregateException
        {
            public ProcessException(
                string message, IEnumerable<Exception> errors) : base(errors) =>
                Message = message;

            public override string Message { get; }
        }

        /// <summary>
        /// Makes the text of an error once, and gives it to each element in
        /// turn. An element that gives nothing back, or fails, leaves the
        /// text as it is.
        /// </summary>
        /// <returns>
        /// False where the entry can hold the exception, because it can be
        /// read and no element had a text for it.
        /// </returns>
        private static bool TryGetText(
            IFlowElement element,
            Exception exception,
            IFlowData data,
            Func<Exception, string> read,
            out string text)
        {
            var isText = false;
#pragma warning disable CA1031 // A log entry must not raise an error.
            try
            {
                text = read(exception) ?? string.Empty;
            }
            catch (Exception)
            {
                text = Unreadable;
                isText = true;
            }
            foreach (var one in ElementsOf(element, data))
            {
                try
                {
                    var given = one.ErrorLogText(
                        exception, text, element, data);
                    if (given != null)
                    {
                        text = given;
                        isText = true;
                    }
                }
                catch (Exception)
                {
                    // The text stays as it is.
                    isText = true;
                }
            }
#pragma warning restore CA1031
            return isText;
        }

        /// <summary>
        /// The elements of the Pipeline, those in a parallel group included,
        /// and the one that failed.
        /// </summary>
        private static IEnumerable<IErrorLogText> ElementsOf(
            IFlowElement element, IFlowData data) =>
            ((data?.Pipeline as Pipeline)?.EveryFlowElement ??
                data?.Pipeline?.FlowElements ??
                Enumerable.Empty<IFlowElement>())
                .Concat(new[] { element })
                .Distinct()
                .OfType<IErrorLogText>();
    }
}
