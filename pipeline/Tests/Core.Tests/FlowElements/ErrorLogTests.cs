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
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Core.Tests.HelperClasses;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace FiftyOne.Pipeline.Core.Tests.FlowElements;

/// <summary>
/// A log entry about an error of an element holds the exception, or the text
/// the elements of the Pipeline give for it.
/// </summary>
[TestClass]
public class ErrorLogTests
{
    private const string Value = "a value of the element";

    private class FailingElement : FlowElementBase<ElementDataBase, IElementPropertyMetaData>
    {
        private readonly Exception _failure;

        public FailingElement(Exception failure) : base(
            NullLogger<FlowElementBase<ElementDataBase, IElementPropertyMetaData>>.Instance) =>
            _failure = failure;

        public override string ElementDataKey => "failing";
        public override IEvidenceKeyFilter EvidenceKeyFilter { get; } =
            new EvidenceKeyFilterWhitelist(new List<string>());
        public override IList<IElementPropertyMetaData> Properties { get; } =
            new List<IElementPropertyMetaData>();

        protected override void ProcessInternal(IFlowData data) =>
            throw _failure;
        protected override void ManagedResourcesCleanup() { }
        protected override void UnmanagedResourcesCleanup() { }
    }

    private sealed class TextElement : FailingElement
    {
        public TextElement(Exception failure) : base(failure) { }

        protected override string ErrorLogText(
            Exception exception, string text, IFlowElement element,
            IFlowData data) =>
            text.Replace(Value,
                data != null && element == this ? "(hidden)" : "(none)");
    }

    private sealed class UnreadableException : Exception
    {
        public override string Message =>
            throw new InvalidOperationException("Message was read");

        public override string ToString() =>
            throw new InvalidOperationException("ToString was called");
    }

    private sealed class Loggers : ILoggerFactory, ILogger
    {
        public List<(LogLevel Level, string Text, Exception Exception)> Entries
            { get; } = new();

        public void AddProvider(ILoggerProvider provider) { }
        public ILogger CreateLogger(string categoryName) => this;
        public void Dispose() { }
        public IDisposable BeginScope<TState>(TState state)
            where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state,
            Exception exception, Func<TState, Exception, string> formatter)
        {
            lock (Entries)
            {
                Entries.Add((logLevel, formatter(state, exception), exception));
            }
        }
    }

    /// <summary>
    /// An element that does not fail and gives its own text.
    /// </summary>
    private sealed class QuietElement : FailingElement
    {
        private readonly Func<string, string> _text;

        public QuietElement(Func<string, string> text) : base(null) =>
            _text = text;

        public override void Process(IFlowData data) { }

        protected override string ErrorLogText(
            Exception exception, string text, IFlowElement element,
            IFlowData data) =>
            element is FailingElement and not QuietElement
                ? _text(text) : "Another element was given";
    }

    private static (LogLevel Level, string Text, Exception Exception) EntryOf(
        FailingElement element, bool suppressed, bool parallel,
        params IFlowElement[] others)
    {
        var loggers = new Loggers();
        var builder = new PipelineBuilder(loggers);
        builder.SetSuppressProcessExceptions(suppressed);
        foreach (var other in others)
        {
            builder.AddFlowElement(other);
        }
        // A group of one would be added as the element alone.
        using var pipeline = parallel
            ? builder.AddFlowElementsParallel(
                element, new QuietElement(_ => null)).Build()
            : builder.AddFlowElement(element).Build();
        using var data = pipeline.CreateFlowData();
        try
        {
            data.Process();
        }
        catch (AggregateException)
        {
            // Raised where errors are not suppressed.
        }
        return loggers.Entries.Single(
            e => e.Text.Contains("during processing of"));
    }

    /// <summary>
    /// An element that gives no text has its exception in the entry.
    /// </summary>
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void NoText_EntryHoldsTheException(bool suppressed, bool parallel)
    {
        var failure = new Exception("Failed " + Value);

        var entry = EntryOf(new FailingElement(failure), suppressed, parallel);

        Assert.AreEqual(suppressed ? LogLevel.Debug : LogLevel.Error, entry.Level);
        Assert.AreSame(failure, entry.Exception);
        Assert.AreEqual(
            suppressed
                ? "Suppressed error during processing of 'FailingElement'."
                : "Error occurred during processing of FailingElement",
            entry.Text);
    }

    /// <summary>
    /// An element that gives text has the text in the entry.
    /// </summary>
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void Text_EntryHoldsTheText(bool suppressed, bool parallel)
    {
        var failure = new Exception("Failed {0} " + Value);

        var entry = EntryOf(new TextElement(failure), suppressed, parallel);

        Assert.AreEqual(suppressed ? LogLevel.Debug : LogLevel.Error, entry.Level);
        Assert.IsNull(entry.Exception);
        StringAssert.Contains(
            entry.Text, "System.Exception: Failed {0} (hidden)");
        Assert.AreEqual("Failed {0} " + Value, failure.Message);
    }

    /// <summary>
    /// Each element of the Pipeline is given the text the one before it gave,
    /// whichever element failed. One that gives none, or fails, leaves the
    /// text as it is.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void OtherElements_EachGivenTheText(bool parallel)
    {
        var entry = EntryOf(
            new FailingElement(new Exception("Failed " + Value)),
            false,
            parallel,
            new QuietElement(t => t.Replace(Value, "one")),
            new QuietElement(_ => throw new Exception("No text")),
            new QuietElement(_ => null),
            new QuietElement(t => t.Replace("one", "two")));

        Assert.IsNull(entry.Exception);
        StringAssert.Contains(entry.Text, "System.Exception: Failed two");
    }

    /// <summary>
    /// The status of the activity of the element that failed holds the
    /// message as every element gave it, in a parallel group too.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ActivityStatus_HoldsTheTextGiven(bool parallel)
    {
        var statuses = new ConcurrentBag<string>();
        using var root = new Activity("root").Start();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == Constants.TRACING_SOURCE_NAME,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                ActivitySamplingResult.AllData,
            ActivityStopped = a =>
            {
                if (a.TraceId == root.TraceId && a.StatusDescription != null)
                {
                    statuses.Add(a.StatusDescription);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);

        EntryOf(
            new FailingElement(new Exception("Failed " + Value)),
            true,
            parallel,
            new QuietElement(t => t.Replace(Value, "one")));

        Assert.AreEqual("Failed one", statuses.Single());
    }

    /// <summary>
    /// An element that fails while the text is made leaves the text in the
    /// entry.
    /// </summary>
    [TestMethod]
    public void ElementHasNoText_EntryHoldsTheText()
    {
        var entry = EntryOf(
            new FailingElement(new Exception("Failed " + Value)),
            false,
            false,
            new QuietElement(_ => throw new Exception("No text")));

        Assert.IsNull(entry.Exception);
        StringAssert.Contains(entry.Text, "System.Exception: Failed " + Value);
    }

    /// <summary>
    /// The message of the error of the Pipeline is as the elements give it,
    /// and the exception in it is as it was. Where no element changes it, the
    /// error is an <see cref="AggregateException"/> and no other type.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ErrorOfThePipeline_MessageAsTheElementsGiveIt(bool givesText)
    {
        var failure = new Exception("Failed " + Value);
        var element = givesText
            ? new TextElement(failure) : new FailingElement(failure);
        using var pipeline = new PipelineBuilder(new Loggers())
            .AddFlowElement(element).Build();
        using var data = pipeline.CreateFlowData();

        var error = Assert.Throws<AggregateException>(() => data.Process());

        StringAssert.Contains(error.Message,
            givesText ? "(Failed (none))" : $"(Failed {Value})");
        Assert.AreSame(failure, error.InnerExceptions.Single());
        Assert.AreEqual("Failed " + Value, failure.Message);
        Assert.AreEqual(
            givesText == false, error.GetType() == typeof(AggregateException));
    }

    /// <summary>
    /// An exception that cannot be read has a fixed text in the entry, and is
    /// kept as the error.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void UnreadableException_FixedText(bool givesText)
    {
        var failure = new UnreadableException();

        var entry = EntryOf(
            givesText ? new TextElement(failure) : new FailingElement(failure),
            true, false);

        Assert.IsNull(entry.Exception);
        StringAssert.EndsWith(entry.Text, "The error cannot be read.");
    }
}
