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
using FiftyOne.Pipeline.JavaScriptBuilder.FlowElement;
using Microsoft.Extensions.Logging;

namespace FiftyOne.Pipeline.JavaScriptBuilder.Data
{
    /// <summary>
    /// The <see cref="IElementData"/> class for 
    /// <see cref="JavaScriptBuilderElement"/>.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/main/pipeline-specification/pipeline-elements/javascript-builder.md#element-data">Specification</see>
    /// </summary>
    public class JavaScriptBuilderElementData : ElementDataBase, IJavaScriptBuilderElementData
    {
        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="logger">
        /// The logger for this instance.
        /// </param>
        /// <param name="pipeline">
        /// The pipeline this instance was created by.
        /// </param>
        public JavaScriptBuilderElementData(
            ILogger<JavaScriptBuilderElementData> logger,
            IPipeline pipeline)
            : base(logger, pipeline)
        { }

        /// <summary>
        /// The JavaScript output produced by the 
        /// <see cref="JavaScriptBuilderElement"/>
        /// </summary>
        public string JavaScript
        {
            get
            {
                return (string)this["result"];
            }
            set
            {
                this["result"] = value;
            }
        }

        /// <summary>
        /// True where the script can lack a parameter, because a Flow
        /// Element could not say which Evidence keys it accepts when the
        /// script was built. The web integrations do not cache the response
        /// to such a request. It is not one of the element's properties, so
        /// it is not in <see cref="IData.AsDictionary"/>.
        /// </summary>
        /// <remarks>
        /// An extension point for other builders. A builder that derives
        /// from <see cref="JavaScriptBuilderElement"/>, and asks the
        /// Pipeline which keys it accepts while it builds the script, sets
        /// this where it gets no answer. It is false unless a builder sets
        /// it.
        /// </remarks>
        public bool ParametersIncomplete { get; set; }
    }
}
