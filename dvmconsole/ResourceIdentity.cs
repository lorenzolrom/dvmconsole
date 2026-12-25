// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2026 C. Lovell, Dev_Ranger
*
*/

namespace dvmconsole
{
    /// <summary>
    /// Builds stable per-resource keys for settings and audio state.
    /// </summary>
    public static class ResourceIdentity
    {
        public static string Build(string systemName, string talkgroupId)
        {
            string system = (systemName ?? string.Empty).Trim().ToLowerInvariant();
            string tgid = (talkgroupId ?? string.Empty).Trim();
            return $"{system}|{tgid}";
        }

        /// <summary>
        /// Builds the key a card's position is saved under. When a talkgroup has cards in more than one mode, the first
        /// mode in the codeplug keeps the plain resource key and the others add their mode, so the cards do not stack.
        /// </summary>
        public static string BuildPositionKey(Codeplug.Channel channel, IEnumerable<Codeplug.Channel> channels)
        {
            string key = Build(channel.System, channel.Tgid);
            Codeplug.Channel first = channels?.FirstOrDefault(other => other != null &&
                string.Equals(Build(other.System, other.Tgid), key, StringComparison.OrdinalIgnoreCase));
            return first == null || first.GetChannelMode() == channel.GetChannelMode()
                ? key
                : $"{key}|{channel.GetChannelMode().ToString().ToLowerInvariant()}";
        }

        public static bool SystemMatches(string left, string right)
        {
            return string.Equals(
                (left ?? string.Empty).Trim(),
                (right ?? string.Empty).Trim(),
                StringComparison.OrdinalIgnoreCase);
        }
    }
}
