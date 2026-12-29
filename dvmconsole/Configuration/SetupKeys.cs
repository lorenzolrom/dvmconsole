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

using System.Globalization;
using System.IO;

namespace dvmconsole
{
    /// <summary>
    /// The names a codeplug's setup is kept under. In <see cref="SettingsManager"/> a talkgroup is its system's name as
    /// the console shows it (lower case, cut to 10 characters) and its number; its card on a second tab has a
    /// position of its own. In console.json, which other consoles read, systems have their full name and each tab its own layout.
    /// </summary>
    internal sealed class SetupKeys
    {
        /// <summary>A channel or web stream on a tab: its name in the tab's layout, and what its position is saved under here.</summary>
        internal readonly record struct Place(string Item, string Key);

        internal sealed class Tab
        {
            public string Name { get; init; }
            public List<Place> Cards { get; } = new();
            public List<Place> Streams { get; } = new();
        }

        /// <summary>A configured channel, by its full system name and by its key here.</summary>
        internal sealed record Resource(string System, string Tgid, string Mode, int Timeslot, string Key)
        {
            public string SharedKey => $"{System}|{Tgid}";
        }

        public List<Tab> Tabs { get; } = new();
        /// <summary>Systems by full name, with the name the console shows.</summary>
        public List<Place> Systems { get; } = new();
        public List<Resource> Resources { get; } = new();
        public HashSet<string> Groups { get; } = new(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, string> fullNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> shownNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Resource> byKey = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Resource> byShared = new(StringComparer.OrdinalIgnoreCase);

        /*
        ** Methods
        */

        /// <summary>
        /// Reads the names from a codeplug.
        /// </summary>
        /// <param name="yaml">Codeplug text.</param>
        /// <exception cref="InvalidDataException">It is not a codeplug.</exception>
        internal static SetupKeys Read(string yaml) => new SetupKeys(CodeplugLoader.Parse(yaml));

        /// <summary>
        /// The same for one that may have something in it the console refuses, which doesn't keep the rest from having names.
        /// </summary>
        internal static SetupKeys Read(CodeplugDocument document)
        {
            try { return Read(document.ToYaml()); }
            catch (InvalidDataException) { return Read(NamesOnly(document)); }
        }

        /// <summary>Only what the names are made from, for the same records in the same order.</summary>
        private static string NamesOnly(CodeplugDocument document)
        {
            static IEnumerable<YamlItem> Named(IEnumerable<YamlItem> records, params string[] settings) => records.Where(record => record.Mapping != null)
                .Select(record => CodeplugDocument.Record(settings.Select(setting => (setting, setting != "slot" ? record.Mapping.Text(setting)
                    : record.Mapping.Text(setting) is string text && CodeplugChecker.TryReadNumber(text, out long slot) && slot is 1 or 2
                        ? slot.ToString(CultureInfo.InvariantCulture) : null,
                    setting == "slot" ? YamlStyle.Plain : YamlStyle.Text)).ToArray()));

            var names = new CodeplugDocument(new YamlMapping());
            names.EditSystems.AddRange(Named(document.Systems, "name"));
            names.EditGroups.AddRange(Named(document.Groups, "name", "type"));
            foreach (YamlItem zone in document.Zones.Where(zone => zone.Mapping != null))
            {
                YamlItem copy = Named(new[] { zone }, "name").Single();
                CodeplugDocument.EditChannels(copy).AddRange(Named(CodeplugDocument.Channels(zone), "name", "system", "tgid", "mode", "slot"));
                CodeplugDocument.EditStreams(copy).AddRange(Named(CodeplugDocument.Streams(zone), "name"));
                names.EditZones.Add(copy);
            }
            return names.ToYaml();
        }

        /// <param name="codeplug">A codeplug as it is written, before <see cref="CodeplugLoader.Normalize"/>.</param>
        internal SetupKeys(Codeplug codeplug)
        {
            codeplug.NormalizeGroups();
            foreach (Codeplug.System system in codeplug.Systems ?? new List<Codeplug.System>())
            {
                if (string.IsNullOrWhiteSpace(system?.Name))
                    continue;
                string full = system.Name.Trim();
                string shown = system.Name.Length > CodeplugLoader.MAX_SYSTEM_NAME_LEN
                    ? system.Name.Substring(0, CodeplugLoader.MAX_SYSTEM_NAME_LEN) : system.Name;
                Systems.Add(new Place(full, shown));
                shownNames.TryAdd(full, shown);
                fullNames.TryAdd(shown.Trim(), full);
            }
            foreach (Codeplug.Group group in codeplug.Groups ?? new List<Codeplug.Group>())
            {
                if (!string.IsNullOrWhiteSpace(group?.Name))
                    Groups.Add(group.Name.Trim());
            }

            // Position keys depend on the order of all channels, by the names they have here.
            var channels = new List<Codeplug.Channel>();
            foreach (Codeplug.Zone zone in codeplug.Zones ?? new List<Codeplug.Zone>())
            {
                foreach (Codeplug.Channel channel in zone?.Channels ?? new List<Codeplug.Channel>())
                {
                    if (channel == null)
                        continue;
                    string full = FullName(channel.System?.Trim() ?? string.Empty);
                    channel.System = ShownName(full);
                    channels.Add(channel);
                    string tgid = channel.Tgid?.Trim() ?? string.Empty;
                    Codeplug.ChannelMode mode = channel.GetChannelMode();
                    var resource = new Resource(full,
                        uint.TryParse(tgid, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint number) ? number.ToString(CultureInfo.InvariantCulture) : tgid,
                        mode.ToString().ToLowerInvariant(),
                        mode != Codeplug.ChannelMode.DMR ? 0 : channel.Slot is 1 or 2 ? channel.Slot : 1,
                        ResourceIdentity.Build(channel.System, tgid));
                    Resources.Add(resource);
                    byKey.TryAdd(resource.Key, resource);
                    byShared.TryAdd(resource.SharedKey, resource);
                }
            }
            foreach (Codeplug.Zone zone in codeplug.Zones ?? new List<Codeplug.Zone>())
            {
                if (zone == null)
                    continue;
                var tab = new Tab { Name = zone.Name?.Trim() ?? string.Empty };
                foreach (Codeplug.Channel channel in zone.Channels ?? new List<Codeplug.Channel>())
                {
                    if (channel == null)
                        continue;
                    string key = ResourceIdentity.BuildPositionKey(channel, channels), item = "c:" + channel.Name;
                    // Two cards of one name on a tab share a place in its layout; only this console reads the longer name.
                    if (string.IsNullOrWhiteSpace(channel.Name) || tab.Cards.Any(card => card.Item == item))
                        item += "|" + key;
                    tab.Cards.Add(new Place(item, key));
                }
                foreach (Codeplug.WebStream stream in zone.WebStreams ?? new List<Codeplug.WebStream>())
                {
                    if (!string.IsNullOrWhiteSpace(stream?.Name))
                        tab.Streams.Add(new Place("s:" + stream.Name, stream.Name));
                }
                Tabs.Add(tab);
            }
        }

        /// <summary>A system's full name; one that isn't in the codeplug stays as it is.</summary>
        internal string FullName(string shown)
        {
            string name = shown?.Trim() ?? string.Empty;
            return shownNames.ContainsKey(name) ? Systems.First(system => ResourceIdentity.SystemMatches(system.Item, name)).Item
                : fullNames.TryGetValue(name, out string full) ? full : name;
        }

        /// <summary>A system's name as the console shows it.</summary>
        internal string ShownName(string full)
        {
            string name = full?.Trim() ?? string.Empty;
            return shownNames.TryGetValue(name, out string shown) ? shown : name;
        }

        /// <summary>The first channel with this key here; null when the codeplug has none.</summary>
        internal Resource Find(string key) => key != null && byKey.TryGetValue(key.Trim(), out Resource resource) ? resource : null;

        /// <summary>The first channel with this "system|talkgroup" of console.json; null when the codeplug has none.</summary>
        internal Resource FindShared(string shared)
        {
            if (shared == null)
                return null;
            if (byShared.TryGetValue(shared.Trim(), out Resource resource))
                return resource;
            // A name that is already cut, or a number that is written differently ("0300").
            int split = shared.LastIndexOf('|');
            if (split < 0)
                return null;
            string tgid = shared.Substring(split + 1).Trim();
            if (uint.TryParse(tgid, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint number))
                tgid = number.ToString(CultureInfo.InvariantCulture);
            return byShared.TryGetValue($"{FullName(shared.Substring(0, split))}|{tgid}", out resource) ? resource : null;
        }

        /// <summary>
        /// Tabs in the operator's order. The first one that isn't hidden has the system boxes and the playback card.
        /// </summary>
        internal List<Tab> Ordered(IEnumerable<string> order, IEnumerable<string> hidden)
        {
            List<string> names = (order ?? Enumerable.Empty<string>()).Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim()).ToList();
            var gone = new HashSet<string>((hidden ?? Enumerable.Empty<string>()).Where(name => name != null).Select(name => name.Trim()), StringComparer.OrdinalIgnoreCase);
            return Tabs.OrderBy(tab => gone.Contains(tab.Name)).ThenBy(tab =>
            {
                int index = names.FindIndex(name => string.Equals(name, tab.Name, StringComparison.OrdinalIgnoreCase));
                return index < 0 ? int.MaxValue : index;
            }).ToList();
        }
    }
}
