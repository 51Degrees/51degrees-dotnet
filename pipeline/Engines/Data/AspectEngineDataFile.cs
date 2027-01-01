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

using System;
using System.IO;
using System.Threading;
using FiftyOne.Pipeline.Engines.Configuration;
using FiftyOne.Pipeline.Engines.FlowElements;
using FiftyOne.Pipeline.Engines.Services;

namespace FiftyOne.Pipeline.Engines.Data
{
    /// <summary>
    /// This class contains all configuration and run-time state information 
    /// that is associated with a particular data file used by an aspect 
    /// engine.
    /// </summary>
    public class AspectEngineDataFile : IAspectEngineDataFile
    {
        /// <summary>
        /// The data update service that this engine is 
        /// registered with (if any)
        /// </summary>
        private IDataUpdateService _dataUpdateService;

        private string _id = null;
        /// <summary>
        /// The name or identifier for this data file object.
        /// Note that this is not the same as the filename.
        /// It is used by engines that require multiple data-files to 
        /// determine what a given data file object relates to. 
        /// </summary>
        public string Identifier 
        { 
            get { return _id == null ? Configuration?.Identifier : _id; }
            set
            {
                if (Configuration == null)
                {
                    _id = value;
                }
                else
                {
                    Configuration.Identifier = value;
                }
            }
        }

        /// <summary>
        /// Get or set the <see cref="IOnPremiseAspectEngine"/> associated 
        /// with this data file.
        /// </summary>
        public IOnPremiseAspectEngine Engine { get; set; }

        /// <summary>
        /// Get or set the type of the engine that this data file is for.
        /// This exists in addition to the Engine property because Engine
        /// can be null.
        /// This then allows the user to identify which engine this file 
        /// relates to.
        /// </summary>
        public Type EngineType { get; private set; }

        /// <summary>
        /// The complete file path to the location of the data file.
        /// This value will be null if the file has been supplied from 
        /// a byte[] in memory. 
        /// </summary>
        public virtual string DataFilePath { get { return Configuration.DataFilePath; } }

        private string _tempDataDirPath = null;
        /// <summary>
        /// The path to use when working with temporary files associated
        /// with this data file.
        /// </summary>
        public string TempDataDirPath
        {
            get
            {
                if (_tempDataDirPath == null &&
                    Engine != null &&
                    Engine.TempDataDirPath != null)
                {
                    // By default, use the temp path from the engine.
                    _tempDataDirPath = Engine.TempDataDirPath;
                }
                return _tempDataDirPath;
            }
            set { _tempDataDirPath = value; }
        }

        /// <summary>
        /// True if automatic updates are enabled, false otherwise.
        /// </summary>
        public virtual bool AutomaticUpdatesEnabled { get { return Configuration.AutomaticUpdatesEnabled; } }

        private string _tempDataFilePath = null;
        /// <summary>
        /// The complete file path to the location of the temporary
        /// copy of the data file that is currently being used by the 
        /// <see cref="IAspectEngine"/>.
        /// Engines often make a temporary copy of the data file in order
        /// to allow the original to be updated.
        /// This value will be null if the file is loaded entirely into memory.
        /// </summary>
        public virtual string TempDataFilePath
        {
            get
            {
                if (_tempDataFilePath == null &&
                    TempDataDirPath != null &&
                    DataFilePath != null)
                {
                    // By default, use the temp path from the engine
                    // combined with the name of the data file.
                    _tempDataFilePath = Path.Combine(TempDataDirPath,
                        Path.GetFileName(DataFilePath));
                }
                return _tempDataFilePath;
            }
            set
            {
                _tempDataFilePath = value;
            }
        }

        /// <summary>
        /// The date/time that a data update is expected to be available.
        /// </summary>
        public DateTime UpdateAvailableTime { get; set; }

        /// <summary>
        /// The data/time that this data was published.
        /// </summary>
        public DateTime DataPublishedDateTime { get; set; }

        /// <summary>
        /// Reads the published date from the header of the data file at the
        /// path given, without loading the file. The engine builder sets it,
        /// so that the update on start-up can compare a downloaded file with
        /// the one on disk before there is an engine to ask. It gives dates
        /// and throws as
        /// <see cref="IDataFilePublishedDateEngine.GetDataFilePublishedDate"/>
        /// does. Null when there is no way to read the date.
        /// </summary>
        /// <remarks>
        /// The data update service can call this while it holds the lock on
        /// the data file that its refreshes of the engine and the data file's
        /// dispose wait for. So read only the header, and do not start an
        /// update through the service or wait for another thread.
        /// </remarks>
        public Func<string, DateTime> PublishedDateFromFile { get; set; }

        /// <summary>
        /// The configuration parameters used when creating this 
        /// data file instance.
        /// </summary>
        public IDataFileConfiguration Configuration { get; set; }


        // properties used internally by DataUpdateService.

        internal Timer Timer { get; set; }
        // Held for every read and write of Timer, so a check cannot read
        // the timer before registration has stored it. Nothing run while it
        // is held takes the service's list of data files lock or
        // UpdateSyncLock, which every engine refresh the service makes holds
        // throughout. Of the service's own locks, only the random number
        // lock, under which nothing else is taken, is taken under it. Dispose
        // closes the file under it before it disposes the watcher, which
        // creating the watcher and enabling it again after a download both
        // rely on.
        internal object TimerLock { get; } = new object();
        private bool _timerClosed;
        // True once the file is disposed, after which no timer may be
        // stored. Read and written under TimerLock.
        internal bool TimerClosed
        {
            get { lock (TimerLock) { return _timerClosed; } }
        }
        internal FileSystemWatcher FileWatcher { get; set; }
        // Held for every refresh of the engine the service makes, while the
        // service asks the engine for the published date of a new file, and
        // while a download is saved. The first two check TimerClosed under it
        // first. Dispose takes it after closing the file, so the engine is not
        // freed while either runs and neither runs after.
        internal object UpdateSyncLock { get; } = new object();
        private int _dataKept;
        // The number of times the service kept new data for an engine to
        // load because the file named no engine. Counted under
        // UpdateSyncLock, under which an engine names itself on the file
        // once it has loaded its data, so an engine whose load ran while
        // new data was kept loads again.
        internal int DataKept => Volatile.Read(ref _dataKept);
        internal void CountDataKept() => Interlocked.Increment(ref _dataKept);
        private string _productTakenWarned;
        // True the first time the service takes this product for the file
        // in place of the product of its data, and again only after it has
        // taken another, so the warning is logged once and not on every
        // check.
        internal bool FirstTakingOfProduct(string product) =>
            string.Equals(
                Interlocked.Exchange(ref _productTakenWarned, product),
                product,
                StringComparison.Ordinal) == false;
        internal DateTime LastUpdateFileModifiedTime { get; set; }
        // The write time of the file when its watcher started, or after the
        // service last wrote it, so a watcher that has lost events can tell
        // whether the file has changed since.
        internal DateTime WatchedFileWriteTime { get; set; }
        // The write time and length of the last file a check without a
        // watcher found not to be newer, and the published date of the loaded data it was
        // compared with, so the same file is not read on every check. Read
        // and written under UpdateSyncLock.
        internal DateTime? NotNewerWriteTime { get; set; }
        internal long? NotNewerLength { get; set; }
        internal DateTime NotNewerThan { get; set; }

        /// <summary>
        /// Get the data update URL complete with any query string 
        /// parameters that are needed to retrieve the data.
        /// By default, no query string parameters are added to the URL.
        /// </summary>
        [Obsolete("Use the FormattedUri property instead. " +
            "This property may be removed in future versions")]
#pragma warning disable CA1056 // Uri properties should not be strings
        public virtual string FormattedUrl => FormattedUri.AbsoluteUri;
#pragma warning restore CA1056 // Uri properties should not be strings

        /// <summary>
        /// Get the data update URL complete with any query string 
        /// parameters that are needed to retrieve the data.
        /// By default, no query string parameters are added to the URL.
        /// </summary>
        public virtual Uri FormattedUri
        {
            get
            {
                if (Configuration.UrlFormatter == null)
                {
                    return new Uri(Configuration.DataUpdateUrl);
                }
                else
                {
                    return Configuration.UrlFormatter.GetFormattedDataUpdateUri(this);
                }
            }
        }

        /// <summary>
        /// The name the data update service gives the product of the data
        /// this file holds, or null if it is not known. The data update
        /// service asks for this product when the license keys hold
        /// several products and the request named none. When it is not
        /// known or not offered, the service takes the first product
        /// listed and logs a warning.
        /// By default, no product name is known.
        /// </summary>
        public virtual string DataUpdateProduct => null;

        /// <summary>
        /// Returns true if this file has been registered with the
        /// data update service. False if not.
        /// </summary>
        public bool IsRegistered
        {
            get
            {
                return _dataUpdateService != null;
            }
        }

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="engineType">
        /// The type of the engine that this data file is used by.
        /// </param>
        public AspectEngineDataFile(Type engineType = null)
        {
            EngineType = engineType;
        }

        /// <summary>
        /// Set the data update service that this data file is 
        /// registered with.
        /// </summary>
        /// <param name="dataUpdateService">
        /// The data update service.
        /// </param>
        public void SetDataUpdateService(IDataUpdateService dataUpdateService)
        {
            _dataUpdateService = dataUpdateService;
        }

        #region IDisposable Support
        private bool disposedValue = false; // To detect redundant calls

        /// <summary>
        /// Dispose of this instance
        /// </summary>
        /// <param name="disposing">
        /// True if this is called from the Dispose method. 
        /// False if this is called from the finalizer.
        /// </param>
        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    // Close the timer first, so that a check running now
                    // cannot register the file again and create one.
                    lock (TimerLock)
                    {
                        _timerClosed = true;
                        if (Timer != null)
                        {
                            Timer.Dispose();
                            Timer = null;
                        }
                    }
                    if (_dataUpdateService != null)
                    {
                        _dataUpdateService.UnRegisterDataFile(this);
                        _dataUpdateService = null;
                    }
                    // Wait for a refresh that started before the file was
                    // closed, which can take as long as loading the whole
                    // data file. The engine frees its native data after this.
                    lock (UpdateSyncLock)
                    {
                    }
                    if (FileWatcher != null)
                    {
                        FileWatcher.Dispose();
                    }
                }

                disposedValue = true;
            }
        }

        /// <summary>
        /// Dispose of this instance's resources.
        /// </summary>
        public void Dispose()
        {
            // Do not change this code. 
            // Put cleanup code in Dispose(bool disposing) above.
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Finalizer
        /// </summary>
        ~AspectEngineDataFile()
        {
            Dispose(false);
        }
        #endregion
    }
}
