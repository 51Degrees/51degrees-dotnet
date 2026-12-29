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
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace FiftyOne.Pipeline.Tests.Shared
{
    /// <summary>
    /// How many times the calling thread has stopped to wait. Linux counts
    /// each time a thread gives up its processor because it has to wait, as
    /// for a sleep, a lock that is taken, or a reply from a network. It
    /// counts the times other work took the processor from the thread
    /// apart from these, so a busy machine does not change this number much.
    /// A test reads it before and after the work, on the one thread. There
    /// is no such count for a thread on macOS, and none to read simply on
    /// Windows.
    /// </summary>
    internal static class ThreadWaits
    {
        private const int CallingThread = 1;

        // The place of ru_nvcsw in the rusage structure, where every field
        // is a C long, and more room than the structure needs.
        private const int VoluntarySwitches = 16;
        private const int StructureLength = 64;

        /// <summary>
        /// The number so far.
        /// </summary>
        public static long Count
        {
            get
            {
                var usage = new IntPtr[StructureLength];
                if (getrusage(CallingThread, usage) != 0)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                return (long)usage[VoluntarySwitches];
            }
        }

        [DllImport("libc", SetLastError = true)]
        private static extern int getrusage(int who, [Out] IntPtr[] usage);
    }
}
