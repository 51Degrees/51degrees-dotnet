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

using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace FiftyOne.Pipeline.AgentSignature.Keys
{
    /// <summary>
    /// The addresses a fetch may connect to: none that the IANA IPv4 and
    /// IPv6 Special-Purpose Address Registries mark as not globally
    /// reachable, and no multicast or site-local address. An IPv6 address
    /// that carries an IPv4 address is held to the same rule for that IPv4
    /// address as well.
    /// The rows are those of the registries marked False, N/A or left blank
    /// in the Globally Reachable column, as published on 8 December 2026
    /// for IPv4 and 9 October 2025 for IPv6. A row marked True inside a
    /// refused row stays reachable, as each registry's footnote on more
    /// specific allocations says.
    /// See the <see href="https://github.com/51Degrees/specifications/blob/fbed089ddd8f5c0be09e52ff87109333ffb5b5ff/pipeline-specification/pipeline-elements/agent-signature-element.md?plain=1#L621-L633">Specification</see>
    /// </summary>
    internal static class FetchAddresses
    {
        private static readonly Prefix[] RefusedIPv4 =
        {
            new Prefix("0.0.0.0", 8),
            new Prefix("0.0.0.0", 32),
            new Prefix("10.0.0.0", 8),
            new Prefix("100.64.0.0", 10),
            new Prefix("127.0.0.0", 8),
            new Prefix("169.254.0.0", 16),
            new Prefix("172.16.0.0", 12),
            new Prefix("192.0.0.0", 24),
            new Prefix("192.0.0.0", 29),
            new Prefix("192.0.0.8", 32),
            new Prefix("192.0.0.170", 32),
            new Prefix("192.0.0.171", 32),
            new Prefix("192.0.2.0", 24),
            new Prefix("192.88.99.0", 24),
            new Prefix("192.88.99.2", 32),
            new Prefix("192.168.0.0", 16),
            new Prefix("198.18.0.0", 15),
            new Prefix("198.51.100.0", 24),
            new Prefix("203.0.113.0", 24),
            new Prefix("240.0.0.0", 4),
            new Prefix("255.255.255.255", 32),
            // Multicast.
            new Prefix("224.0.0.0", 4),
        };

        private static readonly Prefix[] ReachableIPv4 =
        {
            new Prefix("192.0.0.9", 32),
            new Prefix("192.0.0.10", 32),
        };

        private static readonly Prefix[] RefusedIPv6 =
        {
            new Prefix("::1", 128),
            new Prefix("::", 128),
            new Prefix("::ffff:0:0", 96),
            new Prefix("64:ff9b:1::", 48),
            new Prefix("100::", 64),
            new Prefix("100:0:0:1::", 64),
            new Prefix("2001::", 23),
            new Prefix("2001::", 32),
            new Prefix("2001:2::", 48),
            new Prefix("2001:10::", 28),
            new Prefix("2001:db8::", 32),
            new Prefix("2002::", 16),
            new Prefix("3fff::", 20),
            new Prefix("5f00::", 16),
            new Prefix("fc00::", 7),
            new Prefix("fe80::", 10),
            // Site-local, which RFC 3879 deprecates and the registry leaves out.
            new Prefix("fec0::", 10),
            // Multicast.
            new Prefix("ff00::", 8),
        };

        private static readonly Prefix[] ReachableIPv6 =
        {
            new Prefix("2001:1::1", 128),
            new Prefix("2001:1::2", 128),
            new Prefix("2001:1::3", 128),
            new Prefix("2001:3::", 32),
            new Prefix("2001:4:112::", 48),
            new Prefix("2001:20::", 28),
            new Prefix("2001:30::", 28),
        };

        private static readonly Prefix Mapped = new Prefix("::ffff:0:0", 96);
        private static readonly Prefix Compatible = new Prefix("::", 96);
        private static readonly Prefix Nat64 = new Prefix("64:ff9b::", 96);
        private static readonly Prefix Nat64Local =
            new Prefix("64:ff9b:1::", 48);
        private static readonly Prefix SixToFour = new Prefix("2002::", 16);

        /// <summary>
        /// Whether a fetch may not connect to the address.
        /// </summary>
        /// <param name="address">The address.</param>
        /// <returns>True where the address is refused.</returns>
        public static bool IsRefused(IPAddress address)
        {
            var bytes = address.GetAddressBytes();
            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                return IsRefused(bytes, RefusedIPv4, ReachableIPv4);
            }
            if (address.AddressFamily != AddressFamily.InterNetworkV6)
            {
                return true;
            }
            if (IsRefused(bytes, RefusedIPv6, ReachableIPv6))
            {
                return true;
            }
            var carried = CarriedIPv4(bytes);
            return carried != null &&
                IsRefused(carried, RefusedIPv4, ReachableIPv4);
        }

        /// <summary>
        /// The IPv4 address an IPv6 address carries, or null. It is the
        /// last 32 bits of an IPv4-mapped, IPv4-compatible or 64:ff9b::/96
        /// address, bits 48 to 63 and 72 to 87 of a 64:ff9b:1::/48 address
        /// (RFC 6052 section 2.2), and bits 16 to 47 of a 6to4 address
        /// (RFC 3056 section 2).
        /// </summary>
        /// <param name="bytes">The IPv6 address.</param>
        /// <returns>The IPv4 address's four bytes, or null.</returns>
        internal static byte[] CarriedIPv4(byte[] bytes)
        {
            if (Mapped.Contains(bytes) ||
                Compatible.Contains(bytes) ||
                Nat64.Contains(bytes))
            {
                return new[] { bytes[12], bytes[13], bytes[14], bytes[15] };
            }
            if (Nat64Local.Contains(bytes))
            {
                return new[] { bytes[6], bytes[7], bytes[9], bytes[10] };
            }
            if (SixToFour.Contains(bytes))
            {
                return new[] { bytes[2], bytes[3], bytes[4], bytes[5] };
            }
            return null;
        }

        private static bool IsRefused(
            byte[] bytes,
            IEnumerable<Prefix> refused,
            IEnumerable<Prefix> reachable)
        {
            foreach (var prefix in reachable)
            {
                if (prefix.Contains(bytes))
                {
                    return false;
                }
            }
            foreach (var prefix in refused)
            {
                if (prefix.Contains(bytes))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// A block of addresses, as an address and the number of leading
        /// bits that name the block.
        /// </summary>
        private sealed class Prefix
        {
            private readonly byte[] _network;
            private readonly int _bits;

            public Prefix(string network, int bits)
            {
                _network = IPAddress.Parse(network).GetAddressBytes();
                _bits = bits;
            }

            public bool Contains(byte[] address)
            {
                if (address.Length != _network.Length)
                {
                    return false;
                }
                var whole = _bits / 8;
                for (var i = 0; i < whole; i++)
                {
                    if (address[i] != _network[i])
                    {
                        return false;
                    }
                }
                var rest = _bits % 8;
                if (rest == 0)
                {
                    return true;
                }
                var mask = (byte)(0xFF << (8 - rest));
                return (address[whole] & mask) == (_network[whole] & mask);
            }
        }
    }
}
