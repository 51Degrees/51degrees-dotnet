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

using FiftyOne.Pipeline.Engines.FiftyOne.FlowElements;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;

namespace FiftyOne.Pipeline.Engines.FiftyOne.Tests.FlowElements;

/// <summary>
/// Waits for the messages a usage sharing element sends on the thread pool.
/// </summary>
internal static class ShareUsageSends
{
    /// <summary>
    /// Only ends a test that hangs.
    /// </summary>
    private static readonly TimeSpan HangGuard = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Waits until the send the last request started has ended. An element
    /// with a minimum of one entry per message then has nothing queued, so
    /// the time limit on closing it can't lose a record. Returns at once
    /// where no request has started a send.
    /// </summary>
    public static void WaitUntilSent(this ShareUsageBase shareUsage)
    {
        var send = shareUsage.SendDataTask;
        var ended = send == null || send.Wait(HangGuard);
        Assert.IsTrue(ended, "The usage sharing message was not sent.");
    }
}
