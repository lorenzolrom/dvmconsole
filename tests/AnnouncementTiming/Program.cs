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
*/

using dvmconsole;

// Eastern US rules, built here so that the result doesn't depend on this computer's time zone.
TimeZoneInfo zone = TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(-5), "Test", "Standard", "Daylight",
    new[] { TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
        TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday),
        TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1, DayOfWeek.Sunday)) });

void Check(string scheduled, string now, bool missed, string message)
{
    bool result = AnnouncementTiming.IsMissed(DateTime.Parse(scheduled), DateTimeOffset.Parse(now), zone);
    if (result != missed)
        throw new InvalidOperationException($"{message}: scheduled {scheduled}, now {now}, missed {result}");
}

Check("2026-12-31T07:00:00", "2026-12-31T07:00:00-05:00", false, "On time");
Check("2026-12-31T07:00:00", "2026-12-31T07:00:45-05:00", false, "Late check after waking");
Check("2026-12-31T07:00:00", "2026-12-31T07:01:00-05:00", false, "At the limit");
Check("2026-12-31T07:00:00", "2026-12-31T07:01:01-05:00", true, "Past the limit");
Check("2026-12-31T01:00:00", "2026-12-31T07:34:03-05:00", true, "Console was closed overnight");
Check("2026-12-28T07:00:00", "2026-12-31T07:00:05-05:00", true, "Days late at the same clock time");
Console.WriteLine("PASS: on time, late and missed");

// 14 March 2027: 02:00 EST becomes 03:00 EDT.
Check("2027-03-14T02:00:00", "2027-03-14T03:00:10-04:00", false, "Due in the skipped hour, on time");
Check("2027-03-14T01:59:50", "2027-03-14T03:00:05-04:00", false, "Due just before the skipped hour, on time");
Check("2027-03-14T02:00:00", "2027-03-14T03:05:00-04:00", true, "Due in the skipped hour, late");
Check("2027-03-14T01:30:00", "2027-03-14T03:00:10-04:00", true, "Missed before the skipped hour");
Console.WriteLine("PASS: clocks going forward");

// 1 November 2026: 02:00 EDT becomes 01:00 EST, so 01:30 happens twice.
Check("2026-11-01T01:30:00", "2026-11-01T01:30:10-04:00", false, "First 01:30");
Check("2026-11-01T01:30:00", "2026-11-01T01:30:10-05:00", false, "Second 01:30");
Check("2026-11-01T01:30:00", "2026-11-01T01:45:00-04:00", true, "Missed the first 01:30");
Check("2026-11-01T01:30:00", "2026-11-01T01:45:00-05:00", true, "Missed the second 01:30");
Check("2026-11-01T00:59:50", "2026-11-01T01:00:05-04:00", false, "Due just before the repeated hour");
Check("2026-11-01T00:59:50", "2026-11-01T01:00:05-05:00", true, "An hour late although the clock says seconds");
Console.WriteLine("PASS: clocks going back");
