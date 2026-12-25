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
    /// A page sent by this console.
    /// </summary>
    internal sealed class SentPage
    {
        public string SystemName { get; init; }
        public uint ConsoleRid { get; init; }
        public uint RadioRid { get; init; }
        public string RadioName { get; init; }
        public DateTime SentUtc { get; init; }
        /// <summary>
        /// Call history row that shows the result.
        /// </summary>
        public CallEntry HistoryEntry { get; set; }
        /// <summary>
        /// The page in the list of recent commands.
        /// </summary>
        public SubscriberCommandEntry CommandEntry { get; set; }
    }

    /// <summary>
    /// Matches P25 acknowledgements to the pages waiting for them.
    /// </summary>
    /// <remarks>
    /// An acknowledgement names only the two radio IDs, not the page, so only the newest page to a radio waits.
    /// Not thread safe; the owner uses it on one thread.
    /// </remarks>
    internal sealed class PageTracker
    {
        public static readonly TimeSpan ANSWER_WINDOW = TimeSpan.FromSeconds(30);
        /// <summary>
        /// Repeats of one packet arrive within this time. Later identical packets can be a new answer, because Host
        /// reuses its stream ID between voice calls.
        /// </summary>
        private static readonly TimeSpan DUPLICATE_WINDOW = TimeSpan.FromSeconds(3);

        private readonly List<SentPage> waiting = new List<SentPage>();
        private readonly Dictionary<(string System, uint Source, uint Destination, uint StreamId, ushort Sequence), DateTime> recentAnswers = new();

        public bool HasWaiting => waiting.Count > 0;

        /// <summary>
        /// Starts waiting for an answer.
        /// </summary>
        /// <returns>An earlier page to the same radio that no longer waits, or null.</returns>
        public SentPage Add(SentPage page)
        {
            SentPage replaced = waiting.FirstOrDefault(other => other.RadioRid == page.RadioRid &&
                ResourceIdentity.SystemMatches(other.SystemName, page.SystemName));
            waiting.Remove(replaced);
            waiting.Add(page);
            return replaced;
        }

        /// <summary>
        /// Gets the page an acknowledgement answers, or null.
        /// </summary>
        public SentPage Answer(string systemName, uint sourceId, uint destinationId, uint streamId, ushort sequence, DateTime nowUtc)
        {
            foreach (var old in recentAnswers.Where(answer => nowUtc - answer.Value >= DUPLICATE_WINDOW).Select(answer => answer.Key).ToList())
                recentAnswers.Remove(old);
            if (!recentAnswers.TryAdd((systemName?.Trim().ToUpperInvariant(), sourceId, destinationId, streamId, sequence), nowUtc))
                return null;

            // Sites differ in which address they put the radio's ID in.
            SentPage page = waiting.FirstOrDefault(item => ResourceIdentity.SystemMatches(item.SystemName, systemName) &&
                nowUtc - item.SentUtc <= ANSWER_WINDOW &&
                (item.RadioRid == sourceId && item.ConsoleRid == destinationId ||
                 item.RadioRid == destinationId && item.ConsoleRid == sourceId));
            waiting.Remove(page);
            return page;
        }

        /// <summary>
        /// Removes and returns the pages that were not answered in time.
        /// </summary>
        public List<SentPage> Expire(DateTime nowUtc)
        {
            List<SentPage> expired = waiting.Where(page => nowUtc - page.SentUtc > ANSWER_WINDOW).ToList();
            waiting.RemoveAll(expired.Contains);
            return expired;
        }

        /// <summary>
        /// Stops waiting for every page.
        /// </summary>
        public List<SentPage> Clear()
        {
            List<SentPage> cleared = waiting.ToList();
            waiting.Clear();
            recentAnswers.Clear();
            return cleared;
        }
    }
}
