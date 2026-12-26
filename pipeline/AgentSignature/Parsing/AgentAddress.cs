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
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace FiftyOne.Pipeline.AgentSignature.Parsing
{
    /// <summary>
    /// An HTTPS address that names where an agent's keys are, read from its
    /// text as RFC 3986 defines a URI and with the hosts the specification
    /// allows.
    /// </summary>
    /// <remarks>
    /// <see cref="Uri"/> reads more than this. It trims the space around the
    /// text, takes a backslash as a slash, escapes characters no URI holds,
    /// removes the dot segments of a path and the zone of an IPv6 address,
    /// and takes hosts that are not names. What it gives back is then not
    /// what the agent sent, so the text itself is read here.
    /// </remarks>
    internal sealed class AgentAddress
    {
        private const string SchemePrefix = "https://";

        private const int DefaultPort = 443;

        private const int MaximumLabelLength = 63;

        /// <summary>
        /// The scheme, the host in lower case, and the port where it is not
        /// the default one.
        /// </summary>
        public string Origin { get; }

        /// <summary>
        /// True where the address was written as an origin alone: no user
        /// information, no query, no fragment, and no path but '/'.
        /// </summary>
        public bool IsOrigin { get; }

        private AgentAddress(string origin, bool isOrigin)
        {
            Origin = origin;
            IsOrigin = isOrigin;
        }

        /// <summary>
        /// Read an address.
        /// </summary>
        /// <param name="value">The text of the address.</param>
        /// <param name="address">The address.</param>
        /// <returns>
        /// False where the text is not an HTTPS URI, for example because it
        /// holds a character RFC 3986 does not allow where it is or a '%'
        /// with no two hexadecimal digits after it, or where its host is
        /// neither a name nor an IPv6 address in square brackets.
        /// </returns>
        public static bool TryParse(string value, out AgentAddress address)
        {
            address = null;
            if (value.StartsWith(
                SchemePrefix, StringComparison.OrdinalIgnoreCase) == false)
            {
                return false;
            }
            var end = value.IndexOfAny(
                new[] { '/', '?', '#' }, SchemePrefix.Length);
            if (end < 0)
            {
                end = value.Length;
            }
            var rest = value.Substring(end);
            var hash = rest.IndexOf('#');
            if (HoldsOnly(
                    hash < 0 ? rest : rest.Substring(0, hash),
                    "/?:@") == false ||
                (hash >= 0 &&
                HoldsOnly(rest.Substring(hash + 1), "/?:@") == false))
            {
                return false;
            }

            var host = value.Substring(
                SchemePrefix.Length, end - SchemePrefix.Length);
            var at = host.LastIndexOf('@');
            if (at >= 0 && HoldsOnly(host.Substring(0, at), ":") == false)
            {
                return false;
            }
            host = host.Substring(at + 1);
            // The colons of an IPv6 address are before its closing bracket.
            var colon = host.IndexOf(
                ':', Math.Max(host.LastIndexOf(']'), 0));
            var port = DefaultPort;
            if (colon >= 0)
            {
                if (TryReadPort(host.Substring(colon + 1), out port) == false)
                {
                    return false;
                }
                host = host.Substring(0, colon);
            }
            if (IsName(host) == false && IsIpv6(host) == false)
            {
                return false;
            }

            address = new AgentAddress(
                SchemePrefix + host.ToLowerInvariant() +
                    (port == DefaultPort
                        ? string.Empty
                        : ":" + port.ToString(CultureInfo.InvariantCulture)),
                at < 0 && (rest.Length == 0 || rest == "/"));
            return true;
        }

        /// <summary>
        /// Read a port, which is digits only and is compared as a number, so
        /// zeros in front of it are allowed. An empty one is the default.
        /// </summary>
        private static bool TryReadPort(string text, out int port)
        {
            port = 0;
            foreach (var character in text)
            {
                if (IsDigit(character) == false)
                {
                    return false;
                }
                port = (port * 10) + (character - '0');
                if (port > IPEndPoint.MaxPort)
                {
                    return false;
                }
            }
            if (text.Length == 0)
            {
                port = DefaultPort;
            }
            return true;
        }

        /// <summary>
        /// Whether a host is a name: labels with a single dot between them,
        /// and one more dot allowed at the end. A label is ASCII letters,
        /// digits, hyphens and underscores, starts with a letter or a digit,
        /// and has 63 characters at most.
        /// </summary>
        private static bool IsName(string host)
        {
            var labels = host.Split('.');
            var count = labels.Length;
            if (count > 1 && labels[count - 1].Length == 0)
            {
                count--;
            }
            for (var i = 0; i < count; i++)
            {
                var label = labels[i];
                if (label.Length == 0 ||
                    label.Length > MaximumLabelLength ||
                    label[0] == '-' ||
                    label[0] == '_')
                {
                    return false;
                }
                foreach (var character in label)
                {
                    if (IsLetter(character) == false &&
                        IsDigit(character) == false &&
                        character != '-' &&
                        character != '_')
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        /// <summary>
        /// Whether a host is an IPv6 address in square brackets. A zone
        /// identifier belongs to the machine that wrote it, so it is not
        /// taken, and neither is a prefix length, which the framework's own
        /// parser reads in some versions.
        /// </summary>
        private static bool IsIpv6(string host)
        {
            if (host.Length < 2 ||
                host[0] != '[' ||
                host[host.Length - 1] != ']')
            {
                return false;
            }
            var text = host.Substring(1, host.Length - 2);
            foreach (var character in text)
            {
                if (IsHexadecimal(character) == false &&
                    character != ':' &&
                    character != '.')
                {
                    return false;
                }
            }
            return IPAddress.TryParse(text, out var address) &&
                address.AddressFamily == AddressFamily.InterNetworkV6;
        }

        /// <summary>
        /// Whether a part holds only the characters RFC 3986 sections 2.1 to
        /// 2.3 allow in every part, being the unreserved characters, the
        /// sub-delimiters and percent-encoded bytes, and the delimiters
        /// given.
        /// </summary>
        private static bool HoldsOnly(string part, string delimiters)
        {
            for (var i = 0; i < part.Length; i++)
            {
                var character = part[i];
                if (character == '%')
                {
                    if (i + 2 >= part.Length ||
                        IsHexadecimal(part[i + 1]) == false ||
                        IsHexadecimal(part[i + 2]) == false)
                    {
                        return false;
                    }
                    i += 2;
                }
                else if (IsLetter(character) == false &&
                    IsDigit(character) == false &&
                    "-._~!$&'()*+,;=".IndexOf(character) < 0 &&
                    delimiters.IndexOf(character) < 0)
                {
                    return false;
                }
            }
            return true;
        }

        // The framework's own tests take letters and digits of every script,
        // and a URI holds only those of ASCII.
        private static bool IsLetter(char character) =>
            (character >= 'a' && character <= 'z') ||
            (character >= 'A' && character <= 'Z');

        private static bool IsDigit(char character) =>
            character >= '0' && character <= '9';

        private static bool IsHexadecimal(char character) =>
            IsDigit(character) ||
            (character >= 'a' && character <= 'f') ||
            (character >= 'A' && character <= 'F');
    }
}
