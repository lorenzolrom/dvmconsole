// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2026 DVMProject Authors
*
*/

using System.Diagnostics;

namespace dvmconsole;

/// <summary>
/// Spaces the packets of one call. Each is due one interval after the last was due, not after it was sent: Windows timers
/// fire up to 16 ms late, and waiting from the last packet sent would add that up until live audio overran the queue.
/// Used by one sender at a time.
/// </summary>
internal sealed class PacketSchedule
{
    private readonly long interval;
    private long due;
    private long earliest;

    /// <param name="milliseconds">The audio in one packet.</param>
    public PacketSchedule(int milliseconds) => interval = Stopwatch.Frequency * milliseconds / 1000;

    /// <summary>
    /// Waits until the next packet is due. A sender that fell behind catches up at no more than twice the normal rate.
    /// </summary>
    /// <param name="ranDry">There was no packet left to send, so a late one starts the schedule again instead of hurrying.</param>
    public async Task WaitAsync(bool ranDry, CancellationToken token)
    {
        long now = Stopwatch.GetTimestamp();
        if (due == 0 || (ranDry && now > due))
            due = now;
        long time = Math.Max(due, earliest);
        for (; now < time; now = Stopwatch.GetTimestamp())
        {
            double milliseconds = (time - now) * 1000.0 / Stopwatch.Frequency;
            await Task.Delay(Math.Max(1, (int)Math.Ceiling(milliseconds)), token).ConfigureAwait(false);
        }
    }

    /// <summary>The packet that was due has been sent.</summary>
    public void Sent()
    {
        due += interval;
        earliest = Stopwatch.GetTimestamp() + interval / 2;
    }
}
