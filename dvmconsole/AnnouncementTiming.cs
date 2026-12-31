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

namespace dvmconsole
{
    /// <summary>
    /// Decides whether a timed announcement can still go out: it plays at its time or not at all.
    /// </summary>
    internal static class AnnouncementTiming
    {
        /// <summary>
        /// How late an announcement may still go out. The scheduler looks every 15 seconds and is held for up to
        /// about 30 seconds after the PC wakes, so one that is on time can be up to 45 seconds late.
        /// </summary>
        public static readonly TimeSpan ON_TIME_LIMIT = TimeSpan.FromSeconds(60);

        /// <summary>
        /// Whether a due announcement's time has passed by too much to send it.
        /// </summary>
        /// <param name="nextRunLocal">Scheduled clock time in <paramref name="zone"/>.</param>
        /// <param name="now">The time to measure lateness at.</param>
        /// <param name="zone">Time zone of the schedule.</param>
        public static bool IsMissed(DateTime nextRunLocal, DateTimeOffset now, TimeZoneInfo zone)
        {
            DateTime scheduled = DateTime.SpecifyKind(nextRunLocal, DateTimeKind.Unspecified);
            // Clocks going forward skip an hour, which must not look like an hour late: compare the real times.
            // A clock time that happens twice, when they go back, has no single real time: compare the clocks.
            TimeSpan late = zone.IsAmbiguousTime(scheduled)
                ? TimeZoneInfo.ConvertTime(now, zone).DateTime - scheduled
                : now.UtcDateTime - (scheduled - zone.GetUtcOffset(scheduled));
            return late > ON_TIME_LIMIT;
        }
    }
}
