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
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace FiftyOne.Pipeline.Tests.Shared
{
    /// <summary>
    /// The processor time the calling thread has used. A test of what some
    /// work costs reads it before and after the work, on the one thread, and
    /// time the thread spent waiting for a processor is not counted.
    /// </summary>
    internal static class ThreadCpuTime
    {
        // CLOCK_THREAD_CPUTIME_ID, which each system numbers for itself.
        private const int LinuxThreadClock = 3;
        private const int MacThreadClock = 16;

        /// <summary>
        /// The processor time used so far.
        /// </summary>
        public static TimeSpan Now
        {
            get
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    if (GetThreadTimes(GetCurrentThread(), out _, out _,
                        out var kernel, out var user) == false)
                    {
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                    }
                    return TimeSpan.FromTicks(kernel + user);
                }
                var clock = RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                    ? MacThreadClock : LinuxThreadClock;
                if (clock_gettime(clock, out var time) != 0)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                return TimeSpan.FromSeconds((long)time.Seconds) +
                    TimeSpan.FromTicks((long)time.Nanoseconds / 100);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TimeSpec
        {
            public IntPtr Seconds;
            public IntPtr Nanoseconds;
        }

        [DllImport("libc", SetLastError = true)]
        private static extern int clock_gettime(int clock, out TimeSpec time);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentThread();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetThreadTimes(
            IntPtr thread,
            out long creation,
            out long exit,
            out long kernel,
            out long user);
    }
}
