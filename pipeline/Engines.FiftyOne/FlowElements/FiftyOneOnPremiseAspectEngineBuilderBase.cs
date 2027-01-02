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

using FiftyOne.Pipeline.Core.Attributes;
using FiftyOne.Pipeline.Engines.Data;
using FiftyOne.Pipeline.Engines.FiftyOne.Data;
using FiftyOne.Pipeline.Engines.FlowElements;
using FiftyOne.Pipeline.Engines.Services;
using System;

namespace FiftyOne.Pipeline.Engines.FiftyOne.FlowElements
{
    /// <summary>
    /// A base class for engine builders for on-premise engines that use 
    /// a single data file and use the 51Degrees Distributor web service to 
    /// check for and download data updates.
    /// </summary>
    /// <typeparam name="TBuilder">
    /// The specific type of the builder.
    /// </typeparam>
    /// <typeparam name="TEngine">
    /// The type of the engine that this builder builds.
    /// </typeparam>
    public abstract class FiftyOneOnPremiseAspectEngineBuilderBase<TBuilder, TEngine> :
        SingleFileAspectEngineBuilderBase<TBuilder, TEngine>
        where TBuilder : FiftyOneOnPremiseAspectEngineBuilderBase<TBuilder, TEngine>
        where TEngine : IFiftyOneAspectEngine
    {
        private string _dataDownloadType;

        /// <summary>
        /// The default value to use for the 'Type' parameter when sending
        /// a request to the Distributor
        /// </summary>
        protected abstract string DefaultDataDownloadType { get; }

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="dataUpdateService"></param>
        public FiftyOneOnPremiseAspectEngineBuilderBase(
            IDataUpdateService dataUpdateService) : 
            base(dataUpdateService)
        {
            SetDataUpdateUrl(new Uri("https://distributor.51degrees.com/api/v2/download"));
            SetDataUpdateUrlFormatter(new FiftyOneUrlFormatter());
        }

        /// <summary>
        /// Set the 'type' string that will be sent to the 'distributor' 
        /// service when downloading a new data file.
        /// Note that this is only needed if using UpdateOnStartup. 
        /// Otherwise, the update service will use the type name from the 
        /// existing data file.
        /// The default value is provided by the specific engine builder 
        /// implementation.
        /// </summary>
        /// <param name="typeName">
        /// The download type to use. For example 'HashV4'.
        /// </param>
        /// <returns>
        /// This builder.
        /// </returns>
        [DefaultValue("Set by subclass")]
        public TBuilder SetDataDownloadType(string typeName)
        {
            _dataDownloadType = typeName;
            return this as TBuilder;
        }

        /// <summary>
        /// This method is called when the builder needs to create a new 
        /// <see cref="AspectEngineDataFile"/> instance.
        /// </summary>
        /// <returns>
        /// A new <see cref="FiftyOneDataFile"/> instance with the 
        /// DataDownloadType property set based on the configuration
        /// of this builder.
        /// </returns>
        protected override AspectEngineDataFile NewAspectEngineDataFile()
        {
            return new FiftyOneDataFile(typeof(TEngine))
            {
                DataDownloadType = _dataDownloadType ?? DefaultDataDownloadType,
                ProductFromFile = GetProductFromFile,
                PublishedDateFromFile = GetPublishedDateFromFile
            };
        }

        /// <summary>
        /// Reads the product name from the header of a data file without
        /// loading it, so the data update service can ask for the product
        /// of a data file before the engine has loaded one. An engine that
        /// cannot read it leaves this returning null.
        /// </summary>
        /// <param name="fileName">
        /// The path of the data file.
        /// </param>
        /// <returns>
        /// The product name the Distributor knows the file by, such as
        /// 'V4TAC', or null.
        /// </returns>
        protected virtual string GetProductFromFile(string fileName)
        {
            return null;
        }

        /// <summary>
        /// Reads the published date from the header of a data file without
        /// loading it, so the update on start-up can compare a downloaded
        /// file with the one on disk before there is an engine to ask. An
        /// engine that cannot read it leaves this returning no date, and a
        /// file downloaded on start-up is then always used.
        /// </summary>
        /// <param name="fileName">
        /// The path of the data file.
        /// </param>
        /// <returns>
        /// The published date in UTC, or <c>default(DateTime)</c> when the
        /// kind of data file has none.
        /// </returns>
        /// <exception cref="Exception">
        /// The header cannot be read, or the published date in it is empty or
        /// is not a day of the calendar.
        /// </exception>
        /// <remarks>
        /// The data update service can call this while it holds the lock on
        /// the data file. So read only the header, and do not start an
        /// update through the service or wait for another thread.
        /// </remarks>
        protected virtual DateTime GetPublishedDateFromFile(string fileName)
        {
            return default;
        }
    }
}
