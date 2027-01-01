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

using FiftyOne.Pipeline.Core.Exceptions;
using FiftyOne.Pipeline.Core.FlowElements;
using FiftyOne.Pipeline.Core.Services;
using FiftyOne.Pipeline.Core.TypedMap;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

[assembly: InternalsVisibleTo("FiftyOne.Pipeline.Web.Tests, PublicKey=0024000004800000940000000602000000240000525341310004000001000100c3a631e6634ea697e19c6d2fedc285bdc7f0447a5583e1ac3c5ed3502b7633e691f899a265c42a5611122a23fd2bc882e4e412384a5d4183271782416cf016b06e6648273d44896e95ce482bb8b13054ba6a6f41d393c3f3f2e5780d620e50cb67c248882e4427bf007b7c77fdd65f832c7f4a3fef9dc18e39f792d1a37cc980")]
[assembly: InternalsVisibleTo("FiftyOne.Pipeline.Web.Shared, PublicKey=0024000004800000940000000602000000240000525341310004000001000100c3a631e6634ea697e19c6d2fedc285bdc7f0447a5583e1ac3c5ed3502b7633e691f899a265c42a5611122a23fd2bc882e4e412384a5d4183271782416cf016b06e6648273d44896e95ce482bb8b13054ba6a6f41d393c3f3f2e5780d620e50cb67c248882e4427bf007b7c77fdd65f832c7f4a3fef9dc18e39f792d1a37cc980")]
[assembly: InternalsVisibleTo("FiftyOne.Pipeline.Core.Tests, PublicKey=0024000004800000940000000602000000240000525341310004000001000100c3a631e6634ea697e19c6d2fedc285bdc7f0447a5583e1ac3c5ed3502b7633e691f899a265c42a5611122a23fd2bc882e4e412384a5d4183271782416cf016b06e6648273d44896e95ce482bb8b13054ba6a6f41d393c3f3f2e5780d620e50cb67c248882e4427bf007b7c77fdd65f832c7f4a3fef9dc18e39f792d1a37cc980")]

namespace FiftyOne.Pipeline.Core.Data
{
    /// <summary>
    /// The FlowData class contains the data that is used within a pipeline.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/conceptual-overview.md#flow-data">Specification</see>
    /// </summary>
    /// <remarks>
    /// A Flow Data is not safe to use from several threads at once, and the
    /// caller is responsible for any locking. It may pass from one thread to
    /// another, as an asynchronous continuation does, but a Flow Data cannot
    /// be used by two threads at once. Work handed to another thread or task
    /// gets the values it needs, read from the Flow Data first, not the Flow
    /// Data.
    /// </remarks>
    public class FlowData : IFlowData
    {
        /// <summary>
        /// The input data
        /// </summary>
        private Evidence _evidence;

        /// <summary>
        /// The output data, a linked list that members of a parallel group
        /// add to with compare and swap, and that is read with no lock.
        /// </summary>
        private TypedKeyMap _data;

        /// <summary>
        /// The errors that have occurred during processing
        /// </summary>
        private List<IFlowError> _errors;

        /// <summary>
        /// True if this instance has been processed
        /// </summary>
        private bool _processed = false;

        /// <summary>
        /// A copy of the evidence taken when processing started, which
        /// leaves out any value a Flow Element adds or replaces while
        /// processing. Null until then.
        /// </summary>
        private IReadOnlyDictionary<string, object> _suppliedEvidence;

        /// <summary>
        /// Logger.
        /// </summary>
        private ILogger<FlowData> _logger;

        /// <summary>
        /// The errors that have occurred during processing
        /// </summary>
        public IList<IFlowError> Errors
        {
            get { return _errors; }
        }

        /// <summary>
        /// The number of parallel groups, and of the deprecated lazy loading
        /// option's background tasks, running on this instance. While it is
        /// above zero, errors and warnings are added under
        /// <see cref="_errorsLock"/>. At any other time nothing is locked.
        /// </summary>
        private int _groupsRunning;

        /// <summary>
        /// Lock taken to add errors and warnings while a parallel group or a
        /// lazy loading background task runs. Errors are rare, so it costs
        /// nothing in the normal case.
        /// </summary>
        private readonly object _errorsLock = new object();

        /// <summary>
        /// Messages for the caller that did not stop the request being
        /// served, oldest first. Never changed once set. A new warning
        /// replaces the array with one compare and swap, so reads take no
        /// lock.
        /// </summary>
        private IFlowWarning[] _warnings = EmptyWarnings;

        private bool disposedValue;

        /// <summary>
        /// The pipeline that was used to create this FlowData instance
        /// </summary>
        internal IPipelineInternal PipelineInternal { get; private set; }

        /// <summary>
        /// The pipeline that was used to create this FlowData instance
        /// </summary>
        public IPipeline Pipeline { get { return PipelineInternal; } }

        /// <summary>
        /// A boolean flag that can be used to stop further elements
        /// from executing. Cancellation is one-way: setting it to
        /// <see langword="false"/> is a no-op.
        /// </summary>
        public bool Stop
        {
            get => Volatile.Read(ref _stop) != 0 ||
                _cancellationToken.IsCancellationRequested;
            set
            {
                // Cancellation is one-way; setting false is a no-op.
                if (value && disposedValue == false)
                {
                    SetStop();
                }
            }
        }

        /// <summary>
        /// Sets the stop flag, then cancels the stop token source if one
        /// has been created.
        /// </summary>
        /// <remarks>
        /// The source is created the first time <see cref="StopToken"/> is
        /// read, which can be on another thread at the same moment. This
        /// thread writes the flag and then reads the source, and that one
        /// publishes the source and then reads the flag. Both writes are
        /// full fences, so at least one thread sees the other's write and
        /// cancels the source.
        /// </remarks>
        private void SetStop()
        {
            Interlocked.Exchange(ref _stop, 1);
            var source = Volatile.Read(ref _stopTokenSource);
            if (source != null)
            {
                CancelStopSource(source);
            }
        }

        /// <summary>
        /// Cancel the stop token source, tolerating a concurrent
        /// <see cref="Dispose(bool)"/> that may have already torn it down in
        /// the window after the dispose guard was checked. Stopping a disposed
        /// flow data is a no-op rather than an error.
        /// </summary>
        private static void CancelStopSource(CancellationTokenSource source)
        {
            try
            {
                source.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // A concurrent Dispose won the race; nothing left to stop.
            }
        }

        /// <summary>
        /// The token passed to the constructor.
        /// </summary>
        private readonly CancellationToken _cancellationToken;

        /// <summary>
        /// 1 once this flow data has been told to stop, by
        /// <see cref="Stop"/> or by a token given to
        /// <see cref="SetStopToken"/>. Read with <see cref="Volatile"/> and
        /// written with <see cref="Interlocked"/>.
        /// </summary>
        private int _stop;

        /// <summary>
        /// Source for <see cref="StopToken"/>, linked to the token passed to
        /// the constructor. Created the first time the token is read,
        /// because most flow data never reads it.
        /// </summary>
        private CancellationTokenSource _stopTokenSource;

        /// <summary>
        /// Registration created by <see cref="SetStopToken"/> so it can be
        /// disposed with this flow data, preventing a leak / callback into a
        /// disposed flow data when an external token is later cancelled.
        /// </summary>
        private CancellationTokenRegistration _stopTokenRegistration;

        /// <summary>
        /// The token that is cancelled when processing of this flow data
        /// should stop. It stays readable after this flow data is disposed,
        /// and is cancelled then if the flow data had been stopped.
        /// </summary>
        public CancellationToken StopToken
        {
            get
            {
                var source = Volatile.Read(ref _stopTokenSource);
                if (source != null)
                {
                    return source.Token;
                }
                if (disposedValue)
                {
                    // A source created now could never be disposed.
                    return Stop
                        ? new CancellationToken(true)
                        : CancellationToken.None;
                }
                return CreateStopTokenSource().Token;
            }
        }

        /// <summary>
        /// Creates and publishes the source for <see cref="StopToken"/>, or
        /// returns the one another thread published first. See
        /// <see cref="SetStop"/> for why the flag is read after publishing.
        /// </summary>
        private CancellationTokenSource CreateStopTokenSource()
        {
            var created = _cancellationToken.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(
                    _cancellationToken)
                : new CancellationTokenSource();
            var published = Interlocked.CompareExchange(
                ref _stopTokenSource, created, null);
            if (published != null)
            {
                created.Dispose();
                return published;
            }
            if (Volatile.Read(ref _stop) != 0)
            {
                CancelStopSource(created);
            }
            return created;
        }

        /// <summary>
        /// Get a filter that will only include the evidence keys that can 
        /// be used by the elements within the pipeline that created this
        /// flow element.
        /// </summary>
        public IEvidenceKeyFilter EvidenceKeyFilter
        {
            get
            {
                return PipelineInternal.EvidenceKeyFilter;
            }
        }

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="logger">
        /// The logger to use when events occur. Can be null.
        /// </param>
        /// <param name="pipeline">
        /// The pipeline that created this FlowData instance.
        /// </param>
        /// <param name="evidence">
        /// The initial evidence.
        /// </param>
        /// <param name="cancellationToken">
        /// Token that, when cancelled, stops the pipeline processing this
        /// flow data. Linked to the flow data's stop token.
        /// </param>
        internal FlowData(
            ILogger<FlowData> logger,
            IPipelineInternal pipeline,
            Evidence evidence,
            CancellationToken cancellationToken = default)
        {
            _logger = logger;
            PipelineInternal = pipeline;
            var concurrent = pipeline?.IsConcurrent ?? false;
            _data = new TypedKeyMap(concurrent);
            _evidence = evidence;
            _cancellationToken = cancellationToken;

            if (_logger != null && _logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug($"FlowData '{GetHashCode()}' created.");
            }
        }

        /// <summary>
        /// Stop processing this flow data when the supplied token is, or
        /// becomes, cancelled. Used to link an external cancellation source
        /// (for example an aborted web request) to this flow data. Calling
        /// this again replaces any previously linked token.
        /// </summary>
        /// <param name="stopToken">The token that triggers the stop.</param>
        public void SetStopToken(CancellationToken stopToken)
        {
            // Stopping a disposed flow data does nothing.
            if (disposedValue)
            {
                return;
            }
            // Drop any previous registration so a repeat call does not leak
            // the earlier one (Dispose on a default registration is a no-op).
            _stopTokenRegistration.Dispose();
            _stopTokenRegistration = default;
            if (stopToken.IsCancellationRequested)
            {
                SetStop();
                return;
            }
            // Keep the registration so it can be disposed with this flow data.
            // Without this, cancelling a long-lived external token after this
            // flow data is disposed would call back into the disposed flow
            // data.
            _stopTokenRegistration = stopToken.Register(
                o => ((FlowData)o).SetStop(), this);
        }

        /// <summary>
        /// Register an error that occurred while working with this
        /// instance.
        /// </summary>
        /// <param name="ex">
        /// The exception that occurred.
        /// </param>
        /// <param name="flowElement">
        /// The flow element that the exception occurred in.
        /// </param>
        public void AddError(Exception ex, IFlowElement flowElement)
        {
            AddError(ex, flowElement, true, true);
        }

        /// <summary>
        /// Register an error that occurred while working with this 
        /// instance.
        /// </summary>
        /// <param name="ex">
        /// The exception that occurred.
        /// </param>
        /// <param name="flowElement">
        /// The flow element that the exception occurred in.
        /// </param>
        /// <param name="shouldThrow">
        /// Set whether the pipeline should throw the exception.
        /// </param>
        /// <param name="shouldLog">
        /// Set whether the pipeline should log the exception as an error.
        /// </param>
        public void AddError(Exception ex, IFlowElement flowElement, bool shouldThrow, bool shouldLog)
        {
            var error = new FlowError(ex, flowElement, shouldThrow);
            // A parallel group or a lazy loading task can add errors from
            // another thread, so take the lock while one runs, and only then.
            if (Volatile.Read(ref _groupsRunning) > 0)
            {
                lock (_errorsLock)
                {
                    AddErrorToList(error);
                }
            }
            else
            {
                AddErrorToList(error);
            }

            if (_logger != null && _logger.IsEnabled(LogLevel.Error) && shouldLog)
            {
                string logMessage = "Error occurred during processing";
                if (flowElement != null)
                {
                    logMessage = logMessage + $" of {flowElement.GetType().Name}";
                }
                ErrorLog.Write(
                    _logger, LogLevel.Error, ex, flowElement, this, logMessage);
            }
        }

        private void AddErrorToList(IFlowError error)
        {
            if (_errors == null) { _errors = new List<IFlowError>(); }
            _errors.Add(error);
        }

        /// <summary>
        /// Called by a parallel group on its own thread before its members
        /// start. Until <see cref="GroupFinished"/>, errors and warnings are
        /// added under a lock.
        /// </summary>
        internal void GroupStarted()
        {
            Interlocked.Increment(ref _groupsRunning);
        }

        /// <summary>
        /// Called by a parallel group on its own thread once every member
        /// has stopped.
        /// </summary>
        internal void GroupFinished()
        {
            Interlocked.Decrement(ref _groupsRunning);
        }

        /// <summary>
        /// Called before the deprecated lazy loading option starts an
        /// engine's processing in a background task. That task can add
        /// errors while the Pipeline goes on, so until
        /// <see cref="BackgroundTaskFinished"/> errors and warnings are
        /// added under a lock.
        /// </summary>
        internal void BackgroundTaskStarted()
        {
            Interlocked.Increment(ref _groupsRunning);
        }

        /// <summary>
        /// Called by the background task once its processing has ended.
        /// </summary>
        internal void BackgroundTaskFinished()
        {
            Interlocked.Decrement(ref _groupsRunning);
        }

        /// <summary>
        /// The warnings that have been recorded during processing, in the
        /// order they were added. Empty if there are none.
        /// </summary>
        /// <remarks>
        /// A snapshot rather than the live collection, so that a caller
        /// reading this while a concurrent element is still adding cannot
        /// observe a partially written list. Takes no lock.
        /// </remarks>
        public IReadOnlyList<IFlowWarning> Warnings
        {
            get
            {
                var warnings = Volatile.Read(ref _warnings);
                return warnings.Length == 0
                    ? EmptyWarnings
                    : (IFlowWarning[])warnings.Clone();
            }
        }

        private static readonly IFlowWarning[] EmptyWarnings =
            new IFlowWarning[0];

        /// <summary>
        /// Record a message for the caller about something that was wrong
        /// with the request but did not stop it being served.
        /// </summary>
        /// <remarks>
        /// Unlike <see cref="AddError(Exception, IFlowElement)"/> this never
        /// affects processing: the pipeline does not throw because a warning
        /// was recorded. Use it for a problem the caller should know about
        /// and can act on, such as an evidence value that could not be used.
        /// Safe to call from elements running concurrently.
        /// </remarks>
        /// <param name="message">The message for the caller.</param>
        /// <param name="flowElement">
        /// The flow element the warning relates to, or null.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the supplied message is null.
        /// </exception>
        public void AddWarning(string message, IFlowElement flowElement)
        {
            if (message == null)
            {
                throw new ArgumentNullException(nameof(message));
            }
            var warning = new FlowWarning(message, flowElement);
            // Take the lock while a parallel group or a lazy loading task
            // runs, and only then.
            if (Volatile.Read(ref _groupsRunning) > 0)
            {
                lock (_errorsLock)
                {
                    AddWarningToArray(warning);
                }
            }
            else
            {
                AddWarningToArray(warning);
            }

            if (_logger != null && _logger.IsEnabled(LogLevel.Warning))
            {
                var logMessage = message;
                if (flowElement != null)
                {
                    logMessage = logMessage
                        + $" (from {flowElement.GetType().Name})";
                }
                _logger.LogWarning(logMessage);
            }
        }

        /// <summary>
        /// Put a copy of the warnings with this one added in place of the
        /// current array with one compare and swap, trying again if another
        /// thread added first.
        /// </summary>
        private void AddWarningToArray(IFlowWarning warning)
        {
            while (true)
            {
                var current = Volatile.Read(ref _warnings);
                var added = new IFlowWarning[current.Length + 1];
                Array.Copy(current, added, current.Length);
                added[current.Length] = warning;
                if (ReferenceEquals(Interlocked.CompareExchange(
                    ref _warnings, added, current), current))
                {
                    return;
                }
            }
        }

        /// <summary>
        /// Get the <see cref="IEvidence"/> object that contains the 
        /// input data for this instance.
        /// </summary>
        /// <returns></returns>
        public IEvidence GetEvidence()
        {
            return _evidence;
        }

        /// <summary>
        /// The evidence as it was when processing started, without the
        /// values that Flow Elements added or replaced while processing.
        /// Before processing starts it is the evidence held now.
        /// </summary>
        internal IReadOnlyDictionary<string, object> GetSuppliedEvidence()
        {
            return _suppliedEvidence ?? _evidence.AsDictionary();
        }

        /// <summary>
        /// Try to get the data value from evidence.
        /// </summary>
        /// <param name="key">The evidence key.</param>
        /// <param name="value">The value from evidence.</param>
        /// <returns>True if a value for a given key is found or false if the 
        /// key is not found or if the method cannot cast the value to the 
        /// requested type.</returns>
        public bool TryGetEvidence<T>(string key, out T value)
        {
            var dict = _evidence.AsDictionary();
            bool gotValue = dict.TryGetValue(key, out object objValue);
            if (gotValue &&
                objValue is T tempValue)
            {
                value = tempValue;
            } 
            else
            {
                gotValue = false;
                value = default;
            }

            return gotValue;
        }

        /// <summary>
        /// Get the string keys to the aspects that are contained within
        /// the output data.
        /// </summary>
        /// <returns></returns>
        public IList<string> GetDataKeys()
        {
            return _data.GetKeys().ToList();
        }

        /// <summary>
        /// Get all element data AspectPropertyValues that match the 
        /// specified predicate.
        /// </summary>
        /// <param name="predicate">
        /// If a property passed to this function returns true then it will
        /// be included in the results
        /// </param>
        /// <returns>
        /// All the element data AspectPropertyValues that match the predicate.
        /// An element whose properties haven't loaded yet adds none.
        /// </returns>
        /// <exception cref="PipelineException">
        /// Thrown if this FlowData instance has not been processed yet.
        /// </exception>
        public IEnumerable<KeyValuePair<string, object>> GetWhere(
            Func<IElementPropertyMetaData, bool> predicate)
        {
            var data = _data.AsStringKeyDictionary();

            foreach (var element in PipelineInternal.FlowElements
                .Where(e => data.ContainsKey(e.ElementDataKey)))
            {
                var elementData = data[element.ElementDataKey] as IElementData;
                if (elementData != null)
                {
                    IList<IElementPropertyMetaData> properties;
                    try
                    {
                        properties = element.Properties;
                    }
                    catch (Exception e)
                    when (e is PropertiesNotYetLoadedException || e is PipelineTemporarilyUnavailableException)
                    {
                        // The pipeline leaves such an element out of its
                        // available properties in the same way.
                        continue;
                    }

                    var elementDataDictionary = elementData.AsDictionary();

                    foreach (var property in
                        properties.Where(predicate).Where(i =>
                            i.Available &&
                            // Check if the property is actually present in
                            // the element data before trying to access it.
                            elementDataDictionary.ContainsKey(i.Name)))
                    {
#pragma warning disable CA1308 // Normalize strings to uppercase
                        // Pipeline specification is for keys to be lower-case.
                        var name = property.Name.ToLowerInvariant();
#pragma warning restore CA1308 // Normalize strings to uppercase
                        yield return new KeyValuePair<string, object>(
                            element.ElementDataKey + "." + name,
                            elementDataDictionary[name]);
                    }
                }
            }
        }

        /// <summary>
        /// Use the pipeline to process this FlowData instance and 
        /// populate the aspect data values.
        /// </summary>
        /// <exception cref="PipelineException">
        /// Thrown if this flow data object has already been processed.
        /// </exception>
        /// <exception cref="ObjectDisposedException">
        /// Thrown if the Pipeline has already been disposed.
        /// </exception>
        public void Process()
        {
            if (_processed)
            {
                throw new PipelineException(Messages.ExceptionFlowDataAlreadyProcessed);
            }
            _processed = true;
            var supplied = new Dictionary<string, object>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var entry in _evidence.AsDictionary())
            {
                supplied[entry.Key] = entry.Value;
            }
            _suppliedEvidence = supplied;
            PipelineInternal.Process(this);
        }

        /// <summary>
        /// Add the specified evidence to the FlowData
        /// </summary>
        /// <param name="key">
        /// The evidence key
        /// </param>
        /// <param name="value">
        /// The evidence value
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if parameters are null
        /// </exception>
        public IFlowData AddEvidence(string key, object value)
        {
            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug($"FlowData '{GetHashCode()}' set evidence " +
                    $"'{key}' to '{EvidenceLogValue.Of(key, value)}'.");
            }
            _evidence[key] = value;
            return this;
        }

        /// <summary>
        /// Add the specified evidence to the FlowData
        /// </summary>
        /// <param name="evidence">
        /// The evidence to add
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown if evidence is null
        /// </exception>
        public IFlowData AddEvidence(IDictionary<string, object> evidence)
        {
            if (evidence == null)
            {
                throw new ArgumentNullException(nameof(evidence));
            }

            var log = _logger.IsEnabled(LogLevel.Debug);
            foreach (var entry in evidence)
            {
                if (log)
                {
                    _logger.LogDebug($"FlowData '{GetHashCode()}' set evidence " +
                        $"'{entry.Key}' to '{EvidenceLogValue.Of(entry.Key, entry.Value)}'.");
                }
                _evidence[entry.Key] = entry.Value;
            }
            return this;
        }

        /// <summary>
        /// Get the <see cref="IElementData"/> instance containing data
        /// populated by the specified element.
        /// </summary>
        /// <param name="elementDataKey">
        /// The name of the element to get data from.
        /// </param>
        /// <returns>
        /// An <see cref="IElementData"/> instance containing the data.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the supplied data key is null
        /// </exception>
        /// <exception cref="PipelineException">
        /// Thrown if this FlowData instance has not been processed yet.
        /// </exception>
        public IElementData Get(string elementDataKey)
        {
            if (_processed == false)
            {
                throw new PipelineException(Messages.ExceptionFlowDataNotYetProcessed);
            }
            if (elementDataKey == null)
            {
                throw new ArgumentNullException(nameof(elementDataKey));
            }
            return _data.AsStringKeyDictionary()[elementDataKey] as IElementData;
        }

        /// <inheritdoc/>
        public bool TryGet(string elementDataKey, out IElementData elementData)
        {
            if (_processed == false)
            {
                throw new PipelineException(Messages.ExceptionFlowDataNotYetProcessed);
            }
            if (elementDataKey == null)
            {
                throw new ArgumentNullException(nameof(elementDataKey));
            }
            var result = _data.AsStringKeyDictionary().TryGetValue(elementDataKey, out var value);
            elementData = value as IElementData;
            return result;
        }

        /// <summary>
        /// Get the <see cref="IElementData"/> instance containing data
        /// populated by the specified element.
        /// </summary>
        /// <typeparam name="T">
        /// The expected type of the data to be returned.
        /// </typeparam>
        /// <param name="key">
        /// An <see cref="ITypedKey{T}"/> indicating the element 
        /// to get data from.
        /// </param>
        /// <returns>
        /// An instance of type T containing the data.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the supplied key is null
        /// </exception>
        /// <exception cref="PipelineException">
        /// Thrown if this FlowData instance has not been processed yet.
        /// </exception>
        public T Get<T>(ITypedKey<T> key) where T : IElementData
        {
            if (_processed == false)
            {
                throw new PipelineException(Messages.ExceptionFlowDataNotYetProcessed);
            }
            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }
            return _data.Get(key);
        }

        /// <summary>
        /// Check if the flow data contains an item with the specified
        /// key name and type. If it does exist, retrieve it.
        /// </summary>
        /// <param name="key">
        /// The key to check for.
        /// </param>
        /// <param name="value">
        /// The value associated with the key.
        /// </param>
        /// <returns>
        /// True if an entry matching the key exists, false otherwise.
        /// </returns>
        public bool TryGetValue<T>(ITypedKey<T> key, out T value)
             where T : IElementData
        {
            return _data.TryGetValue(key, out value);
        }

        /// <summary>
        /// Get the <see cref="IElementData"/> instance containing data
        /// of the specified type. If multiple instances of the type
        /// exist then an exception is thrown.
        /// </summary>
        /// <typeparam name="T">
        /// The type of the data to look for and return.
        /// </typeparam>
        /// <returns>
        /// The data instance.
        /// </returns>
        public T Get<T>() where T : IElementData
        {
            return _data.Get<T>();
        }

        /// <summary>
        /// Get the <see cref="IElementData"/> instance containing data
        /// populated by the specified element.
        /// </summary>
        /// <typeparam name="T">
        /// The expected type of the data to be returned.
        /// </typeparam>    
        /// <typeparam name="TMeta">
        /// The type of meta data that the flow element will supply 
        /// about the properties it populates.
        /// </typeparam>
        /// <param name="flowElement">
        /// The <see cref="IFlowElement{T, TMeta}"/> that populated the
        /// desired data. 
        /// </param>
        /// <returns>
        /// An instance of type T containing the data.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the supplied flow element is null
        /// </exception>
        /// <exception cref="PipelineException">
        /// Thrown if this FlowData instance has not been processed yet.
        /// </exception>
        public T GetFromElement<T, TMeta>(IFlowElement<T, TMeta> flowElement)
            where T : IElementData
            where TMeta : IElementPropertyMetaData
        {
            if (_processed == false)
            {
                throw new PipelineException(Messages.ExceptionFlowDataNotYetProcessed);
            }
            if (flowElement == null)
            {
                throw new ArgumentNullException(nameof(flowElement));
            }
            return _data.Get(flowElement.ElementDataKeyTyped);
        }

        /// <summary>
        /// Get the specified property as the specified type.
        /// </summary>
        /// <typeparam name="T">
        /// The type to return the property value as
        /// </typeparam>
        /// <param name="propertyName">
        /// The name of the property to get
        /// </param>
        /// <returns>
        /// The property value
        /// </returns>
        /// <exception cref="PipelineException">
        /// Thrown if this FlowData instance has not been processed yet.
        /// </exception>
        /// <exception cref="PipelineDataException">
        /// Thrown if the requested property cannot be found or if multiple
        /// flow elements use the same property name.
        /// </exception>
        /// <exception cref="InvalidCastException">
        /// Thrown if property value cannot be cast to the requested type.
        /// </exception>
        /// <exception cref="KeyNotFoundException">
        /// Thrown if property value is expected to be present but was not
        /// found.
        /// </exception>
        public T GetAs<T>(string propertyName)
        {
            T result;

            // Throw an error if the instance has not yet been processed.
            if(_processed == false)
            {
                _logger.LogError(Messages.ExceptionFlowDataNotYetProcessed);
                throw new PipelineException(Messages.ExceptionFlowDataNotYetProcessed);
            }

            var property = PipelineInternal.GetMetaDataForProperty(propertyName);


            // Attempt to cast the property value object to the desired type.
            // If this fails then log an error message and throw an exception.
            try
            {
                result = (T)Get(property.Element.ElementDataKey)[property.Name];
            }
            catch (InvalidCastException)
            {
                string message = $"Failed to cast property '{propertyName}'" +
                    $" to '{typeof(T).Name}'. " +
                    $"Expected property type is '{property.Type.Name}'";
                _logger.LogError(message);
                throw;
            }
            catch (KeyNotFoundException)
            {
                string message = $"Property '{propertyName}' was not in " +
                    $"the data from '{property.Element.GetType().Name}' " +
                    $"as expected.";
                _logger.LogError(message);
                throw;
            }

            return result;
        }

        /// <summary>
        /// Get the specified property as a boolean.
        /// </summary>
        /// <param name="propertyName">
        /// The name of the property to get
        /// </param>
        /// <returns>
        /// The property value
        /// </returns>
        public bool GetAsBool(string propertyName) { return GetAs<bool>(propertyName); }

        /// <summary>
        /// Get the specified property as a string.
        /// </summary>
        /// <param name="propertyName">
        /// The name of the property to get
        /// </param>
        /// <returns>
        /// The property value
        /// </returns>
        public string GetAsString(string propertyName) { return GetAs<string>(propertyName); }

        /// <summary>
        /// Get the specified property as a int.
        /// </summary>
        /// <param name="propertyName">
        /// The name of the property to get
        /// </param>
        /// <returns>
        /// The property value
        /// </returns>
        public int GetAsInt(string propertyName) { return GetAs<int>(propertyName); }

        /// <summary>
        /// Get the specified property as a long.
        /// </summary>
        /// <param name="propertyName">
        /// The name of the property to get
        /// </param>
        /// <returns>
        /// The property value
        /// </returns>
        public long GetAsLong(string propertyName) { return GetAs<long>(propertyName); }

        /// <summary>
        /// Get the specified property as a float.
        /// </summary>
        /// <param name="propertyName">
        /// The name of the property to get
        /// </param>
        /// <returns>
        /// The property value
        /// </returns>
        public float GetAsFloat(string propertyName) { return GetAs<float>(propertyName); }

        /// <summary>
        /// Get the specified property as a double.
        /// </summary>
        /// <param name="propertyName">
        /// The name of the property to get
        /// </param>
        /// <returns>
        /// The property value
        /// </returns>
        public double GetAsDouble(string propertyName) { return GetAs<double>(propertyName); }

        /// <summary>
        /// Get or add the specified element data to the internal map.
        /// </summary>
        /// <param name="elementDataKey">
        /// The name of the element to store the data under.
        /// </param>
        /// <param name="dataFactory">
        /// The method to use to create a new data to store if one does not
        /// already exist.
        /// </param>
        /// <returns>
        /// Existing data matching the key, or newly added data.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the supplied data factory is null
        /// </exception>
        /// <exception cref="InvalidCastException">
        /// Thrown if the <see cref="IElementData"/> retrieved for the 
        /// supplied data key cannot be cast to the type T
        /// </exception>
        public T GetOrAdd<T>(string elementDataKey, Func<IPipeline, T> dataFactory)
            where T : IElementData
        {
            if (dataFactory == null)
            {
                throw new ArgumentNullException(nameof(dataFactory));
            }

            T result = default(T);
            object data;
            if (_data.AsStringKeyDictionary().TryGetValue(elementDataKey, out data) == false)
            {
                // No lock. The instance is made first, then added with one
                // compare and swap, so a member of a parallel group never
                // waits for another. Flow Elements that share a key are
                // never in the same group, so the add does not race.
                _data.TryAdd(elementDataKey, dataFactory(Pipeline), out data);
            }
            try
            {
                result = (T)data;
            }
            catch (InvalidCastException)
            {
                string message = $"Failed to cast data '{elementDataKey}'" +
                    $" to '{typeof(T).Name}'. " +
                    $"Expected data type is '{data.GetType().Name}'";
                _logger.LogError(message);
                throw;
            }
            return result;
        }

        /// <summary>
        /// Add the specified element data to the internal map.
        /// </summary>
        /// <typeparam name="T">
        /// The type of the data being stored.
        /// </typeparam>
        /// <param name="key">
        /// The key to use when storing the data.
        /// </param>
        /// <param name="dataFactory">
        /// The method to use to create a new data to store if one does not
        /// already exist.
        /// </param>
        /// <returns>
        /// Existing data matching the key, or newly added data.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the supplied data factory is null
        /// </exception>
        public T GetOrAdd<T>(ITypedKey<T> key, Func<IPipeline, T> dataFactory)
             where T : IElementData
        {
            if (dataFactory == null)
            {
                throw new ArgumentNullException(nameof(dataFactory));
            }

            T data = default(T);
            if (_data.TryGetValue(key, out data) == false)
            {
                // No lock, as above.
                data = dataFactory(Pipeline);
                if (_data.TryAdd(key.Name, data, out var held) == false)
                {
                    if (held is T existing)
                    {
                        data = existing;
                    }
                    else
                    {
                        // A value of another type under the name is
                        // replaced, as before.
                        _data.Add(key, data);
                    }
                }
            }
            return data;
        }

        /// <summary>
        /// Get the element data for this instance as a dictionary.
        /// </summary>
        /// <returns>
        /// A dictionary containing the element data.
        /// </returns>
        public IDictionary<string, object> ElementDataAsDictionary()
        {
            return _data.AsStringKeyDictionary();
        }

        /// <summary>
        /// Get the element data for this instance as an enumerable.
        /// </summary>
        /// <returns>
        /// An enumerable containing the element data.
        /// </returns>
        public IEnumerable<IElementData> ElementDataAsEnumerable()
        {
            foreach (var key in _data.GetKeys())
            {
                yield return Get(key);
            }
        }

        /// <summary>
        /// Generate a <see cref="DataKey"/> that contains the evidence 
        /// data from this instance that matches the specified filter.
        /// The key holds each included evidence key's name, in lower case,
        /// followed by its value, so requests that hold the same values
        /// under different keys get different keys, and key names that
        /// differ only in letter case give the same key. Where the filter's
        /// element uses only part of a value, the key holds that part.
        /// </summary>
        /// <param name="filter">
        /// An <see cref="IEvidenceKeyFilter"/> instance that defines the 
        /// values to include in the generated key.
        /// </param>
        /// <returns>
        /// A new <see cref="DataKey"/> instance.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown if the supplied filter is null
        /// </exception>
        public DataKey GenerateKey(IEvidenceKeyFilter filter)
        {
            if(filter == null)
            {
                throw new ArgumentNullException(nameof(filter));
            }

            // The included evidence, sorted in one list by the filter's
            // order and then by the key's name in lower case, compared
            // ordinally, so the order is the same whatever the names'
            // letter case and the current culture. Entries that still
            // compare equal keep the order they were found in.
            var evidence = _evidence.AsDictionary();
            var entries = new List<KeyEntry>(evidence.Count);
            var valueFilter = filter as IEvidenceValueFilter;
            foreach (var entry in evidence)
            {
                if (filter.Include(entry.Key))
                {
                    entries.Add(new KeyEntry(
                        filter.Order(entry.Key),
                        entry.Key.ToLowerInvariant(),
                        valueFilter == null ?
                            entry.Value :
                            valueFilter.UsedValue(entry.Key, entry.Value),
                        entries.Count));
                }
            }
            entries.Sort(CompareKeyEntries);
            var values = new List<object>(entries.Count * 2);
            foreach (var entry in entries)
            {
                values.Add(entry.Key);
                values.Add(entry.Value);
            }
            return new DataKey(values);
        }

        /// <summary>
        /// One evidence entry included in a key, with its name in lower case
        /// and its place in the key's order.
        /// </summary>
        private struct KeyEntry
        {
            public readonly int? Order;
            public readonly string Key;
            public readonly object Value;
            public readonly int Index;

            public KeyEntry(int? order, string key, object value, int index)
            {
                Order = order;
                Key = key;
                Value = value;
                Index = index;
            }
        }

        /// <summary>
        /// Orders entries by the filter's order, then by the lower case
        /// name compared ordinally, then by the order they were found in.
        /// </summary>
        private static readonly Comparison<KeyEntry> CompareKeyEntries =
            (a, b) =>
            {
                var result = Nullable.Compare(a.Order, b.Order);
                if (result == 0)
                {
                    result = string.CompareOrdinal(a.Key, b.Key);
                }
                if (result == 0)
                {
                    result = a.Index.CompareTo(b.Index);
                }
                return result;
            };

        /// <summary>
        /// Dispose
        /// </summary>
        /// <param name="disposing">
        /// False if called from finalizer
        /// </param>
        protected virtual void Dispose(bool disposing)
        {
            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug($"Dispose called on Flow data {this.GetHashCode()}.");
            }
            if (!disposedValue)
            {
                if (disposing)
                {
                    foreach (var elementData in _data.AsStringKeyDictionary().Values)
                    {
                        if (typeof(IDisposable).IsAssignableFrom(elementData.GetType()))
                        {
                            ((IDisposable)elementData).Dispose();
                        }
                    }
                    // Unregister from the external token (if any) before
                    // disposing the source it would call back into.
                    _stopTokenRegistration.Dispose();
                    Volatile.Read(ref _stopTokenSource)?.Dispose();
                }

                disposedValue = true;
            }
        }
        
        /// <summary>
        /// Dispose
        /// </summary>
        public void Dispose()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }
    }
}
