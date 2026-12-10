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

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FiftyOne.Pipeline.JavaScriptBuilder.TemplateData
{
    /// <summary>
    /// A helper class that packages the parameters required by the 
    /// JavaScript mustache template into the required format.
    /// </summary>
    public class JavaScriptResource
    {
        private string _objName;
        private string _jsonObject;
        private string _sessionId;
        private int _sequence;
        private bool _supportsPromises;
        private bool _supportsFetch;
        private Uri _url;
        private string _parameters;
        private bool _enableCookies;
        private bool _updateEnabled;
        private bool _hasDelayedProperties;

        /// <summary>
        /// True to include the block that asks the visitor's preference
        /// platform for the answer that a 51Did is created from, false to
        /// leave that block out of the rendered script.
        /// </summary>
        /// <remarks>
        /// This is settable rather than a constructor argument because the
        /// decision belongs to the element and is taken per request, so
        /// neither of the two constructors changes shape for the callers
        /// that already use them.
        /// </remarks>
        public bool UserPrompt { get; set; }

        /// <summary>
        /// The address of the client relay's script, or null for none.
        /// </summary>
        public string RelayUrl { get; set; }

        /// <summary>
        /// The name of the object the client relay's script creates.
        /// </summary>
        public string RelayObjName { get; set; }

        /// <summary>
        /// The page id the script sends back beside what the client relay
        /// hands it, or null for none.
        /// </summary>
        public string RelayPageId { get; set; }

        /// <summary>
        /// True where the browser holds no kept result, so the client
        /// relay does its work again rather than use what it stored.
        /// </summary>
        public bool RelayRedo { get; set; }

        /// <summary>
        /// True where the browser holds a kept result, so the client relay
        /// rests where the page already has the response to what it sent.
        /// </summary>
        public bool RelayRest { get; set; }

        /// <summary>
        /// The shape a session id must have to be written into the script.
        /// The template writes it inside double quotes as it is, so only
        /// characters that cannot end or change the string are allowed.
        /// \z rather than $ so that a trailing new line is refused.
        /// </summary>
        private static readonly Regex _sessionIdPattern = new Regex(
            @"\A[A-Za-z0-9-]{1,64}\z",
            RegexOptions.CultureInvariant);

        /// <summary>
        /// True if <paramref name="sessionId"/> can be written into the
        /// script, meaning it is 1 to 64 ASCII letters, digits and
        /// hyphens. Any other session id is written as an empty string.
        /// </summary>
        /// <param name="sessionId">
        /// The session id to check.
        /// </param>
        /// <returns>
        /// True if the session id is valid, otherwise false.
        /// </returns>
        public static bool IsValidSessionId(string sessionId)
        {
            return sessionId != null && _sessionIdPattern.IsMatch(sessionId);
        }

        /// <summary>
        /// The session id to write into the script, being
        /// <paramref name="sessionId"/> when it is valid and an empty
        /// string otherwise.
        /// </summary>
        private static string SafeSessionId(string sessionId)
        {
            return IsValidSessionId(sessionId) ? sessionId : string.Empty;
        }

        /// <summary>
        /// The sequence to write into the script, being
        /// <paramref name="sequence"/> when it is positive and 1 otherwise.
        /// </summary>
        private static int SafeSequence(int sequence)
        {
            return sequence > 0 ? sequence : 1;
        }

        /// <summary>
        /// The callback URL as the element built and checked it, written
        /// into the script in place of the <see cref="Uri"/> given to the
        /// constructor. It is already encoded, so it is written as it is
        /// rather than through <see cref="Uri"/>, which normalises a URL as
        /// it parses it.
        /// </summary>
        internal string CheckedUrl { get; set; }

        /// <summary>
        /// The callback URL to write into the script when it was given as a
        /// <see cref="Uri"/>. The template writes it inside single quotes as
        /// it is, and <see cref="Uri.AbsoluteUri"/> keeps a quote in the user
        /// information, path, query and fragment, and a line separator in the
        /// host, so every character that could end the string or the script
        /// is percent-encoded.
        /// </summary>
        private static string SafeUrl(Uri url)
        {
            if (url == null)
            {
                return null;
            }
            var text = url.AbsoluteUri;
            var safe = new StringBuilder(text.Length);
            foreach (var c in text)
            {
                if (CanEndString(c))
                {
                    foreach (var b in Encoding.UTF8.GetBytes(new[] { c }))
                    {
                        safe.Append('%').Append(
                            b.ToString("X2", CultureInfo.InvariantCulture));
                    }
                }
                else
                {
                    safe.Append(c);
                }
            }
            return safe.ToString();
        }

        /// <summary>
        /// True if <paramref name="c"/> could end a quoted string in the
        /// script, or the script element that holds it.
        /// </summary>
        private static bool CanEndString(char c)
        {
            return c == '\'' || c == '"' || c == '\\' || c == '<' ||
                c == '>' || c == '\u2028' || c == '\u2029' ||
                char.IsControl(c);
        }

        /// <summary>
        /// Constructor
        /// </summary>
        /// <remarks>
        /// The callback mechanism is a feature that allows the client-side
        /// data to be updated in the background when any properties that 
        /// contain JavaScript code have been executed on the client and
        /// therefore, new evidence is available.
        /// </remarks>
        /// <param name="objName">
        /// The name of the global-scope JavaScript object that will be 
        /// created on the client-side by the JavaScript produced by 
        /// the template.
        /// </param>
        /// <param name="jsonObject">
        /// The JSON data payload to be inserted into the template.
        /// </param>
        /// <param name="sessionId">
        /// The session Id to use in the JavaScript response. A session id
        /// that fails <see cref="IsValidSessionId(string)"/> is written as
        /// an empty string.
        /// </param>
        /// <param name="sequence">
        /// The sequence value to use in the JavaScript response. A value
        /// less than 1 is written as 1.
        /// </param>
        /// <param name="supportsPromises">
        /// If true, the template will produce JavaScript that makes 
        /// use of promises.
        /// If false, promises will not be used.
        /// </param>
        /// <param name="supportsFetch">
        /// If true, the template will produce JavaScript that makes use of the
        /// fetch API. Otherwise, the template will fall back to using 
        /// XMLHttpRequest.
        /// </param>
        /// <param name="url">
        /// The complete URL to use for the callback mechanism described
        /// in remarks for this constructor. A quote, or any other character
        /// that could end the string the script holds the URL in, is
        /// written percent-encoded.
        /// </param>
        /// <param name="parameters">
        /// The parameters to append to the call-back URL.
        /// </param>
        /// <param name="enableCookies">
        /// If false, any cookies created by JavaScript properties that
        /// execute on the client-side and that start with '51D_' will 
        /// be deleted automatically.
        /// </param>
        /// <param name="updateEnabled">
        /// True to use the callback mechanism that is described in 
        /// remarks for this constructor.
        /// False to disable that mechanism. In this case, a second request 
        /// must be initiated by the user in order for the server to 
        /// access the additional evidence gathered by client-side code.
        /// </param>
        /// <param name="hasDelayedProperties">
        /// True to include support for JavaScript properties that are
        /// not executed immediately when the JavaScript is loaded.
        /// </param>
        public JavaScriptResource(
            string objName,
            string jsonObject,
            string sessionId,
            int sequence,
            bool supportsPromises,
            bool supportsFetch,
            string url,
            string parameters,
            bool enableCookies,
            bool updateEnabled,
            bool hasDelayedProperties)
        {
            _objName = objName;
            _jsonObject = string.IsNullOrWhiteSpace(jsonObject) == false
                ? jsonObject : "{\"errors\":[\"Json data missing.\"]}";
            _sessionId = SafeSessionId(sessionId);
            _sequence = SafeSequence(sequence);
            _supportsPromises = supportsPromises;
            _supportsFetch = supportsFetch;
            _url = new Uri(url);
            _parameters = parameters;
            _enableCookies = enableCookies;
            _updateEnabled = updateEnabled;
            _hasDelayedProperties = hasDelayedProperties;
        }

        /// <summary>
        /// Constructor
        /// </summary>
        /// <remarks>
        /// The callback mechanism is a feature that allows the client-side
        /// data to be updated in the background when any properties that 
        /// contain JavaScript code have been executed on the client and
        /// therefore, new evidence is available.
        /// </remarks>
        /// <param name="objName">
        /// The name of the global-scope JavaScript object that will be 
        /// created on the client-side by the JavaScript produced by 
        /// the template.
        /// </param>
        /// <param name="jsonObject">
        /// The JSON data payload to be inserted into the template.
        /// </param>
        /// <param name="sessionId">
        /// The session Id to use in the JavaScript response. A session id
        /// that fails <see cref="IsValidSessionId(string)"/> is written as
        /// an empty string.
        /// </param>
        /// <param name="sequence">
        /// The sequence value to use in the JavaScript response. A value
        /// less than 1 is written as 1.
        /// </param>
        /// <param name="supportsPromises">
        /// If true, the template will produce JavaScript that makes 
        /// use of promises.
        /// If false, promises will not be used.
        /// </param>
        /// <param name="supportsFetch">
        /// If true, the template will produce JavaScript that makes use of the
        /// fetch API. Otherwise, the template will fall back to using 
        /// XMLHttpRequest.
        /// </param>
        /// <param name="url">
        /// The complete URL to use for the callback mechanism described
        /// in remarks for this constructor. A quote, or any other character
        /// that could end the string the script holds the URL in, is
        /// written percent-encoded.
        /// </param>
        /// <param name="parameters">
        /// The parameters to append to the call-back URL.
        /// </param>
        /// <param name="enableCookies">
        /// If false, any cookies created by JavaScript properties that
        /// execute on the client-side and that start with '51D_' will 
        /// be deleted automatically.
        /// </param>
        /// <param name="updateEnabled">
        /// True to use the callback mechanism that is described in 
        /// remarks for this constructor.
        /// False to disable that mechanism. In this case, a second request 
        /// must be initiated by the user in order for the server to 
        /// access the additional evidence gathered by client-side code.
        /// </param>
        /// <param name="hasDelayedProperties">
        /// True to include support for JavaScript properties that are
        /// not executed immediately when the JavaScript is loaded.
        /// </param>
        public JavaScriptResource(
            string objName,
            string jsonObject,
            string sessionId,
            int sequence,
            bool supportsPromises,
            bool supportsFetch,
            Uri url,
            string parameters,
            bool enableCookies,
            bool updateEnabled,
            bool hasDelayedProperties)
        {
            _objName = objName;
            _jsonObject = string.IsNullOrWhiteSpace(jsonObject) == false
                ? jsonObject : "{\"errors\":[\"Json data missing.\"]}";
            _sessionId = SafeSessionId(sessionId);
            _sequence = SafeSequence(sequence);
            _supportsPromises = supportsPromises;
            _supportsFetch = supportsFetch;
            _url = url;
            _parameters = parameters;
            _enableCookies = enableCookies;
            _updateEnabled = updateEnabled;
            _hasDelayedProperties = hasDelayedProperties;
        }

        /// <summary>
        /// Get the parameters supplied to this class as a 
        /// <code><![CDATA[Dictionary<string, object>]]></code>
        /// </summary>
        /// <returns>
        /// A new  <code><![CDATA[Dictionary<string, object>]]></code>
        /// containing the parameters passed to the constructor.
        /// </returns>
        public Dictionary<string, object> AsDictionary()
        {
            var hash = new Dictionary<string, object>();

            hash.Add("_objName", _objName);
            hash.Add("_jsonObject", _jsonObject);
            hash.Add("_sessionId", _sessionId);
            hash.Add("_sequence", _sequence);
            hash.Add("_supportsPromises", _supportsPromises);
            hash.Add("_supportsFetch", _supportsFetch);
            hash.Add("_url", CheckedUrl ?? SafeUrl(_url));
            hash.Add("_parameters", _parameters);
            hash.Add("_enableCookies", _enableCookies);
            hash.Add("_updateEnabled", _updateEnabled);
            hash.Add("_hasDelayedProperties", _hasDelayedProperties);
            hash.Add("_userPrompt", UserPrompt);
            hash.Add("_relay", string.IsNullOrEmpty(RelayUrl) == false);
            hash.Add("_relayUrl", RelayUrl ?? string.Empty);
            hash.Add("_relayObjName", RelayObjName ?? string.Empty);
            hash.Add("_relayPageId", RelayPageId ?? string.Empty);
            hash.Add("_relayRedo", RelayRedo);
            hash.Add("_relayRest", RelayRest);

            return hash;
        }
    }
}