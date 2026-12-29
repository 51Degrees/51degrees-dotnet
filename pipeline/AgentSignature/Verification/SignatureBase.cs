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

using FiftyOne.Pipeline.AgentSignature.Parsing;
using System;
using System.Collections.Generic;
using System.Text;

namespace FiftyOne.Pipeline.AgentSignature.Verification
{
    /// <summary>
    /// Supplies the value of one covered component to the signature base
    /// builder. The element resolves components from the evidence in a flow
    /// data, whilst the key directory fetcher resolves them from the
    /// response it received.
    /// </summary>
    internal interface IComponentResolver
    {
        /// <summary>
        /// Find the value of one covered component.
        /// </summary>
        /// <param name="name">
        /// The component name in lower case, for example '\@authority' or
        /// 'signature-agent'.
        /// </param>
        /// <param name="component">
        /// The component as the signer wrote it, so that its parameters,
        /// such as 'key' and 'req', can be read.
        /// </param>
        /// <param name="value">The value found.</param>
        /// <returns>
        /// False when the value cannot be rebuilt, which the element
        /// reports as Unverified with the ComponentUnavailable reason.
        /// </returns>
        bool TryResolve(string name, SfItem component, out string value);
    }

    /// <summary>
    /// Builds the signature base, being the exact text that the agent
    /// signed. RFC 9421 section 2.5 defines it as one line per covered
    /// component followed by a line holding the signature parameters.
    /// </summary>
    internal static class SignatureBase
    {
        /// <summary>
        /// The name of the line that carries the signature parameters,
        /// which is always the last line of the signature base.
        /// </summary>
        public const string SignatureParamsName = "@signature-params";

        /// <summary>
        /// Whether a list of covered components names one component
        /// identifier more than once. RFC 9421 section 2 has each occur
        /// only once, and has two identifiers with the same name and the
        /// same parameters be one, whatever order the parameters are in.
        /// </summary>
        /// <param name="components">The covered components.</param>
        /// <returns>True where an identifier is repeated.</returns>
        public static bool HasRepeatedIdentifier(IList<SfItem> components)
        {
            var seen = new HashSet<string>();
            foreach (var component in components)
            {
                if (seen.Add(StructuredFieldSerializer
                    .SerializeInAnyOrder(component)) == false)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Build the signature base.
        /// </summary>
        /// <param name="components">
        /// The covered components in the order the signer listed them.
        /// </param>
        /// <param name="signatureParams">
        /// The signature parameters, being the strict serialisation of the
        /// member value of the 'Signature-Input' header.
        /// </param>
        /// <param name="resolver">
        /// The source of the component values.
        /// </param>
        /// <param name="text">The signature base.</param>
        /// <returns>
        /// False when one of the covered components could not be rebuilt,
        /// or the base would be longer than
        /// <see cref="Constants.MAX_SIGNATURE_BASE_BYTES"/>.
        /// </returns>
        public static bool TryBuild(
            IList<SfItem> components,
            string signatureParams,
            IComponentResolver resolver,
            out string text)
        {
            return TryBuild(
                components, signatureParams, resolver, out text, out _);
        }

        /// <summary>
        /// Build the signature base, where it holds no more than
        /// <see cref="Constants.MAX_SIGNATURE_BASE_BYTES"/>.
        /// </summary>
        /// <remarks>
        /// The limit applies to the whole base. A value that cannot be
        /// rebuilt decides before its length does.
        /// </remarks>
        /// <param name="components">
        /// The covered components in the order the signer listed them.
        /// </param>
        /// <param name="signatureParams">
        /// The signature parameters, being the strict serialization of the
        /// member value of the 'Signature-Input' header.
        /// </param>
        /// <param name="resolver">
        /// The source of the component values.
        /// </param>
        /// <param name="text">The signature base.</param>
        /// <param name="tooLarge">
        /// True where the base was not built because it would be longer
        /// than the limit.
        /// </param>
        /// <returns>
        /// False when one of the covered components could not be rebuilt,
        /// or the base would be longer than the limit.
        /// </returns>
        public static bool TryBuild(
            IList<SfItem> components,
            string signatureParams,
            IComponentResolver resolver,
            out string text,
            out bool tooLarge)
        {
            text = null;
            tooLarge = false;
            var lines = new List<KeyValuePair<string, string>>(
                components.Count);
            var seen = new HashSet<string>();
            // Every part of the base is ASCII, so it has as many bytes as
            // characters. The identifiers and the parameters are, because a
            // structured field holds nothing else, and the values are
            // checked below.
            long length =
                ("\"" + SignatureParamsName + "\": ").Length +
                signatureParams.Length;
            foreach (var component in components)
            {
                if ((component.Value is string name) == false)
                {
                    // RFC 9421 section 2.1 requires every component
                    // identifier to be a string.
                    return false;
                }
                // RFC 9421 section 2.5 writes each component identifier
                // in its strict serialisation, so the line starts the way
                // a compliant signer wrote it whatever legal spelling the
                // header used.
                var identifier =
                    StructuredFieldSerializer.Serialize(component);
                // A component listed twice makes the base ambiguous, which
                // RFC 9421 section 2.5 forbids. The order of the parameters
                // does not tell two apart, though the line keeps the order
                // the signer sent.
                if (seen.Add(StructuredFieldSerializer
                    .SerializeInAnyOrder(component)) == false)
                {
                    return false;
                }
                if (resolver.TryResolve(name, component, out var value)
                    == false)
                {
                    return false;
                }
                // RFC 9421 section 2.5 makes the base of ASCII characters
                // alone, so a value with any other cannot be rebuilt, and
                // no other text is put in its place.
                if (IsAscii(value) == false)
                {
                    return false;
                }
                // The identifier, ": ", the value and "\n".
                length += identifier.Length + 2 + value.Length + 1;
                if (length > Constants.MAX_SIGNATURE_BASE_BYTES)
                {
                    tooLarge = true;
                    return false;
                }
                lines.Add(new KeyValuePair<string, string>(identifier, value));
            }
            // The limit is for a base with no component too, where the
            // parameters are the whole of it.
            if (length > Constants.MAX_SIGNATURE_BASE_BYTES)
            {
                tooLarge = true;
                return false;
            }
            var builder = new StringBuilder((int)length);
            foreach (var line in lines)
            {
                builder.Append(line.Key);
                builder.Append(": ");
                builder.Append(line.Value);
                builder.Append("\n");
            }
            builder.Append("\"");
            builder.Append(SignatureParamsName);
            builder.Append("\": ");
            builder.Append(signatureParams);
            text = builder.ToString();
            return true;
        }

        /// <summary>
        /// Whether a covered component has no parameter, or no other than
        /// the one given. RFC 9421 section 2.5 has a component not be
        /// rebuilt where it has a parameter that is not known or does not
        /// apply to it.
        /// </summary>
        /// <param name="component">The component.</param>
        /// <param name="name">
        /// The one parameter that applies to the component, or null where
        /// none does.
        /// </param>
        /// <returns>False where it has any other parameter.</returns>
        public static bool HasNoParameterBut(SfItem component, string name)
        {
            if (component.Parameters != null)
            {
                foreach (var parameter in component.Parameters)
                {
                    if (string.Equals(
                        parameter.Name, name, StringComparison.Ordinal)
                        == false)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        /// <summary>
        /// Trim the white space that is not part of a header's value, which
        /// is spaces and tabs alone, as RFC 9110 section 5.6.3 has it.
        /// </summary>
        /// <param name="value">The value. May be null.</param>
        /// <returns>The value without them.</returns>
        public static string TrimHeader(string value)
        {
            return value?.Trim(' ', '\t');
        }

        /// <summary>
        /// Build the '\@scheme' derived component, as RFC 9421 section 2.2.4
        /// describes, from the protocol of the request.
        /// </summary>
        /// <param name="protocol">The protocol. May be null.</param>
        /// <returns>The scheme.</returns>
        public static string BuildScheme(string protocol)
        {
            return LowerIfAscii(TrimHeader(protocol));
        }

        /// <summary>
        /// Lower the case of a value that is all ASCII, and give any other
        /// back as it is.
        /// </summary>
        private static string LowerIfAscii(string value)
        {
            if (value == null)
            {
                return null;
            }
            return IsAscii(value) ? value.ToLowerInvariant() : value;
        }

        private static bool IsAscii(string value)
        {
            foreach (var character in value)
            {
                if (character > 0x7F)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Build the '\@authority' derived component from the value of the
        /// Host header, as RFC 9421 section 2.2.3 describes. The host is
        /// lower cased, and a port that is empty or the default for the
        /// scheme is removed.
        /// </summary>
        /// <param name="host">The value of the Host header.</param>
        /// <param name="scheme">
        /// The scheme of the request, used only to decide which port is the
        /// default one. May be null.
        /// </param>
        /// <returns>
        /// The authority, or null where the header names no host.
        /// </returns>
        public static string BuildAuthority(string host, string scheme)
        {
            var authority = LowerIfAscii(TrimHeader(host));
            // RFC 9110 sections 4.2.1 and 4.2.2 have an address with no host
            // refused, and one that starts with a colon has only a port.
            if (string.IsNullOrEmpty(authority) || authority[0] == ':')
            {
                return null;
            }
            var defaultPort =
                string.Equals(scheme, "http", System.StringComparison.Ordinal)
                    ? ":80"
                    : ":443";
            // An IPv6 host is written in square brackets and may carry a
            // port after the closing bracket, so only look for the port
            // separator after that bracket.
            var searchFrom = authority.LastIndexOf(']');
            var separator = authority.IndexOf(
                ':', searchFrom < 0 ? 0 : searchFrom);
            if (separator >= 0)
            {
                // RFC 3986 section 6.2.3 has an empty port dropped too, with
                // its colon.
                var port = authority.Substring(separator);
                if (port == ":" || port == defaultPort)
                {
                    authority = authority.Substring(0, separator);
                }
            }
            return authority;
        }
    }
}
