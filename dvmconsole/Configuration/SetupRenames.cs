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


using Newtonsoft.Json.Linq;

namespace dvmconsole
{
    /// <summary>
    /// What an edit of a codeplug renamed, moved or deleted, worked out from the records' IDs, and the same change made
    /// to the saved setup. The console finds a card's position, volume, patch membership and so on by names and
    /// talkgroups, so without this a renamed tab, channel, group or system would come back with nothing set.
    /// </summary>
    internal sealed class SetupRenames
    {
        /// <summary>
        /// Where what was saved under a name goes.
        /// </summary>
        internal sealed class Moves
        {
            public Dictionary<string, string> To { get; } = new();
            /// <summary>Further records that shared the name (two cards can show one talkgroup) and now have their own.</summary>
            public Dictionary<string, List<string>> Copies { get; } = new();
            /// <summary>Names no record has any more, with nothing to move: deleted, or renamed to one that is in use.</summary>
            public HashSet<string> Gone { get; } = new();
            public bool IsEmpty => To.Count == 0 && Copies.Count == 0;
            public string this[string name] => name != null && To.TryGetValue(name, out string moved) ? moved : name;

            /// <summary>
            /// A name that a record keeps stays with it, and one already in use isn't taken over.
            /// </summary>
            /// <param name="old">Records before the edit in the codeplug's order, which decides between equals.</param>
            /// <param name="now">Their names after it.</param>
            /// <param name="sameAs">The new name that wins when records that shared one went different ways.</param>
            internal static Moves Find(IReadOnlyCollection<(Guid Id, string Name)> old, IReadOnlyDictionary<Guid, string> now,
                IReadOnlyDictionary<string, string> sameAs = null)
            {
                HashSet<string> staying = old.Where(record => now.TryGetValue(record.Id, out string name) && name == record.Name)
                    .Select(record => record.Name).ToHashSet();
                var moves = new Moves();
                void Copy(string from, string to)
                {
                    if (!moves.Copies.TryGetValue(from, out List<string> list))
                        moves.Copies[from] = list = new List<string>();
                    list.Add(to);
                }
                foreach ((Guid id, string from) in old)
                {
                    if (!now.TryGetValue(id, out string to) || to == from || from.Length == 0 || to.Length == 0 || staying.Contains(to))
                        continue;
                    if (staying.Contains(from))
                        Copy(from, to);
                    else if (!moves.To.TryGetValue(from, out string first))
                        moves.To[from] = to;
                    else if (first != to && sameAs != null && sameAs.TryGetValue(from, out string same) && same == to)
                    {
                        moves.To[from] = to;
                        Copy(from, first);
                    }
                    else if (first != to)
                        Copy(from, to);
                }
                moves.Gone.UnionWith(old.Select(record => record.Name).Where(name => !staying.Contains(name) && !moves.To.ContainsKey(name)));
                return moves;
            }
        }

        /// <summary>A tab whose cards changed: what they are called in its layout, and which went from it.</summary>
        private sealed record TabMoves(Moves Items, HashSet<string> GoneItems, Moves CardNames);

        public Moves Systems { get; }
        public Moves Tabs { get; }
        public Moves Groups { get; }
        public Moves Streams { get; }
        /// <summary>"System|talkgroup" as in console.json.</summary>
        public Moves Resources { get; }
        /// <summary>The same with the mode and time slot: "System|mode|talkgroup|slot".</summary>
        public Moves Identities { get; }
        /// <summary>Resource keys as this computer's settings have them.</summary>
        public Moves LocalKeys { get; }
        /// <summary>The same with the mode and time slot, as a PTT key has them (<see cref="PttKeyBinding.TargetKey"/>).</summary>
        public Moves LocalTargets { get; }
        /// <summary>The codeplug's names after the edit.</summary>
        public SetupKeys NewKeys { get; }

        /// <summary>Card selections of the Mac console: "System.mode|talkgroup|slot.name".</summary>
        private readonly Moves selections;
        private readonly Dictionary<string, TabMoves> onTab = new();
        /// <summary>Where a tone's place on a tab goes, by the tab's old name; null when the tab was deleted.</summary>
        private readonly Dictionary<string, string> tonePlaces = new(StringComparer.OrdinalIgnoreCase);

        /*
        ** Methods
        */

        /// <param name="old">The codeplug before the edit.</param>
        /// <param name="edited">The same after it, with the records' IDs.</param>
        /// <exception cref="InvalidDataException">One of them isn't a codeplug.</exception>
        internal SetupRenames(CodeplugDocument old, CodeplugDocument edited)
        {
            SetupKeys oldKeys = SetupKeys.Read(old);
            NewKeys = SetupKeys.Read(edited);

            static List<(Guid Id, string Name)> Names(IEnumerable<YamlItem> records) => records.Where(record => record.Mapping?.Text("name") != null)
                .Select(record => (record.Id, record.Mapping.Text("name").Trim())).ToList();
            static Dictionary<Guid, string> Table(IEnumerable<(Guid Id, string Name)> names) => names.ToDictionary(record => record.Id, record => record.Name);

            Systems = Moves.Find(Names(old.Systems), Table(Names(edited.Systems)));
            Groups = Moves.Find(Names(old.Groups), Table(Names(edited.Groups)));
            List<(Guid Id, string Name)> oldTabs = Names(old.Zones);
            Dictionary<Guid, string> newTabs = Table(Names(edited.Zones));
            Tabs = Moves.Find(oldTabs, newTabs);
            Streams = Moves.Find(Names(old.Zones.SelectMany(CodeplugDocument.Streams)), Table(Names(edited.Zones.SelectMany(CodeplugDocument.Streams))));
            foreach ((Guid id, string name) in oldTabs)
            {
                newTabs.TryGetValue(id, out string now);
                // Of two tabs with one name, the one that keeps it decides, then one that is still there.
                if (!tonePlaces.TryGetValue(name, out string place) || now == name || place == null && now != null)
                    tonePlaces[name] = now;
            }

            List<Card> before = Cards(old, oldKeys);
            Dictionary<Guid, Card> after = Cards(edited, NewKeys).ToDictionary(card => card.Id);
            Moves By(Func<SetupKeys.Resource, string, string> key)
            {
                // With its system renamed and nothing else changed, it is still the same resource.
                var same = new Dictionary<string, string>();
                foreach (Card card in before)
                {
                    string system = Systems[card.Resource.System];
                    same.TryAdd(key(card.Resource, card.Name), key(card.Resource with
                    {
                        System = system,
                        Key = ResourceIdentity.Build(NewKeys.ShownName(system), card.Resource.Key.Substring(card.Resource.Key.LastIndexOf('|') + 1))
                    }, card.Name));
                }
                return Moves.Find(before.Select(card => (card.Id, key(card.Resource, card.Name))).ToList(),
                    after.ToDictionary(entry => entry.Key, entry => key(entry.Value.Resource, entry.Value.Name)), same);
            }
            Resources = By((resource, _) => resource.SharedKey);
            Identities = By((resource, _) => $"{resource.System}|{resource.Mode}|{resource.Tgid}|{resource.Timeslot}");
            LocalKeys = By((resource, _) => resource.Key);
            LocalTargets = By((resource, _) => $"{resource.Key}|{resource.Mode}|{resource.Timeslot}");
            selections = By((resource, name) => $"{resource.System}.{resource.Mode}|{resource.Tgid}|{resource.Timeslot}.{name}");

            foreach (YamlItem zone in edited.Zones)
            {
                YamlItem was = old.Zones.FirstOrDefault(other => other.Id == zone.Id);
                if (was == null || !newTabs.TryGetValue(zone.Id, out string name))
                    continue;
                List<Card> mine = before.Where(card => card.Tab == zone.Id).ToList(), now = after.Values.Where(card => card.Tab == zone.Id).ToList();
                Moves items = Moves.Find(
                    mine.Select(card => (card.Id, card.Item)).Concat(Names(CodeplugDocument.Streams(was)).Select(stream => (stream.Id, "s:" + stream.Name))).ToList(),
                    now.Select(card => (card.Id, card.Item)).Concat(Names(CodeplugDocument.Streams(zone)).Select(stream => (stream.Id, "s:" + stream.Name)))
                        .ToDictionary(record => record.Id, record => record.Item2));
                HashSet<string> gone = mine.Select(card => card.Item).Except(now.Select(card => card.Item)).Where(item => !items.To.ContainsKey(item)).ToHashSet();
                foreach (KeyValuePair<string, string> system in Systems.To)
                    items.To["y:" + system.Key] = "y:" + system.Value;
                onTab.TryAdd(name, new TabMoves(items, gone, Moves.Find(mine.Select(card => (card.Id, card.Name)).ToList(), now.ToDictionary(card => card.Id, card => card.Name))));
            }
        }

        private sealed record Card(Guid Id, Guid Tab, string Name, string Item, SetupKeys.Resource Resource);

        /// <summary>The codeplug's channels with their records; both are in the file's order.</summary>
        private static List<Card> Cards(CodeplugDocument document, SetupKeys keys)
        {
            IEnumerable<(YamlItem Record, YamlItem Zone)> records = document.Zones.Where(zone => zone.Mapping != null)
                .SelectMany(zone => CodeplugDocument.Channels(zone).Where(channel => channel.Mapping != null).Select(channel => (channel, zone)));
            return records.Zip(keys.Tabs.SelectMany(tab => tab.Cards).Zip(keys.Resources), (record, names) => new Card(record.Record.Id, record.Zone.Id,
                record.Record.Mapping.Text("name") ?? string.Empty, names.First.Item, names.Second)).ToList();
        }

        internal bool IsEmpty => new[] { Systems, Tabs, Groups, Streams, Resources, Identities, LocalKeys, LocalTargets, selections }.All(moves => moves.IsEmpty) &&
            Tabs.Gone.Count == 0 && Groups.Gone.Count == 0 && onTab.Values.All(tab => tab.Items.IsEmpty && tab.GoneItems.Count == 0);

        /*
        ** Applying
        */

        /// <summary>
        /// The setup after the edit. What stays with the computer is in <see cref="LocalChanges"/>.
        /// </summary>
        /// <param name="file">console.json as it was before.</param>
        internal JObject Apply(JObject file)
        {
            var result = (JObject)file.DeepClone();
            if (IsEmpty)
                return result;
            JObject settings = result["Settings"] as JObject ?? new JObject();

            if (settings[nameof(SetupValues.PatchGroupMemberships)]?[ConsoleSetup.GROUP_CONTEXT] is JObject members)
            {
                foreach (JArray list in members.PropertyValues().OfType<JArray>())
                    MoveMembers(list);
            }
            foreach (string name in new[] { nameof(SetupValues.PatchGroupMemberships), nameof(SetupValues.PatchGroupModes), nameof(SetupValues.PatchGroupEnabledStates) })
                Change(settings[name] as JObject, ConsoleSetup.GROUP_CONTEXT, groups => Move(groups, Groups, Groups.Gone));
            foreach (string name in new[] { nameof(SetupValues.ChannelVolumes), nameof(SetupValues.SelectableEncryptionStates), nameof(SetupValues.TarChannelConfigs) })
                Change(settings, name, map => Move(map, Resources, sharing: true));
            Change(settings, nameof(SetupValues.WebStreamVolumes), map => Move(map, Streams));
            MoveList(settings, nameof(SetupValues.SelectedWebStreams), Streams);
            MoveList(settings, nameof(SetupValues.SelectedChannels), Resources);
            MoveList(settings, nameof(SetupValues.ResourceZoneOrder), Tabs, Tabs.Gone);
            MoveList(settings, nameof(SetupValues.HiddenResourceZones), Tabs, Tabs.Gone);
            Change(settings, "TabLayouts", layouts =>
            {
                JObject moved = Move(layouts, Tabs, Tabs.Gone);
                foreach (JProperty layout in moved.Properties().Where(layout => layout.Value is JObject).ToList())
                {
                    if (onTab.TryGetValue(layout.Name, out TabMoves tab))
                        layout.Value = Move((JObject)layout.Value, tab.Items, tab.GoneItems);
                }
                return moved;
            });
            Change(settings, nameof(SetupValues.RegionFrames), frames =>
            {
                // Tabs are told apart without their case there.
                var names = new Moves();
                foreach (KeyValuePair<string, string> tab in Tabs.To)
                {
                    foreach (JProperty entry in frames.Properties().Where(entry => string.Equals(entry.Name.Trim(), tab.Key, StringComparison.OrdinalIgnoreCase)))
                        names.To[entry.Name] = tab.Value;
                }
                return Move(frames, names, frames.Properties().Select(entry => entry.Name).Where(name => Tabs.Gone.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase)).ToHashSet());
            });
            if (!Tabs.IsEmpty || Tabs.Gone.Count > 0)
            {
                foreach (JObject tone in Records(settings, nameof(SetupValues.AlertTones)))
                    MoveTone(tone);
            }
            foreach (string name in new[] { nameof(SetupValues.AlertToneSchedules), nameof(SetupValues.TonePresets), nameof(SetupValues.DtmfPresets) })
            {
                foreach (JObject record in Records(settings, name).Where(record => record["TargetResourceKey"]?.Type == JTokenType.String))
                {
                    KeyValuePair<string, string> move = Resources.To.FirstOrDefault(move =>
                        string.Equals(move.Key, record.Value<string>("TargetResourceKey"), StringComparison.OrdinalIgnoreCase));
                    if (move.Value != null)
                        record["TargetResourceKey"] = move.Value.ToLowerInvariant();
                }
            }
            foreach (JObject page in Records(settings, nameof(SetupValues.ToneboardPages)))
            {
                if (page.Value<string>("Kind") == ToneboardPage.Radio)
                    page["SystemName"] = Systems[page.Value<string>("SystemName")];
                else
                    MoveMember(page);
            }

            if (result["MacState"] is JObject mac)
            {
                Change(mac, "tarSettings", data => { Change(data, "Json", map => Move(map, Identities, sharing: true)); return data; });
                MoveFamily(mac, "selected.", selections, null, sharing: true);
                MoveFamily(mac, "cardOrder.", Tabs, Tabs.Gone);
                foreach (JProperty order in mac.Properties().Where(entry => entry.Name.StartsWith("cardOrder.", StringComparison.Ordinal)).ToList())
                {
                    if (onTab.TryGetValue(order.Name.Substring("cardOrder.".Length), out TabMoves tab))
                        MoveList(mac, order.Name, tab.CardNames);
                }
            }
            return result;
        }

        private static IEnumerable<JObject> Records(JObject settings, string name) => (settings[name] as JArray)?.OfType<JObject>().ToList() ?? Enumerable.Empty<JObject>();

        private static void Change(JObject parent, string name, Func<JObject, JObject> change)
        {
            if (parent?[name] is JObject value)
                parent[name] = change(value);
        }

        /// <summary>
        /// Renames all at once, so two names can be swapped. What something long gone left under a new name gives way.
        /// </summary>
        /// <param name="deleted">Names whose value goes.</param>
        /// <param name="sharing">Records that shared a name and now have their own each keep the value.</param>
        private static JObject Move(JObject map, Moves moves, HashSet<string> deleted = null, bool sharing = false)
        {
            if (moves.IsEmpty && !(deleted?.Count > 0))
                return map;
            var given = new Dictionary<string, JToken>();
            foreach (KeyValuePair<string, string> move in moves.To.OrderBy(move => move.Key, StringComparer.Ordinal))
            {
                if (map[move.Key] is JToken value && deleted?.Contains(move.Key) != true)
                    given.TryAdd(move.Value, value);
            }
            if (sharing)
            {
                foreach (KeyValuePair<string, List<string>> copies in moves.Copies.OrderBy(copies => copies.Key, StringComparer.Ordinal))
                {
                    if (map[copies.Key] is JToken value)
                        copies.Value.ForEach(name => given.TryAdd(name, value));
                }
            }
            var result = new JObject();
            foreach (JProperty entry in map.Properties())
            {
                if (!moves.To.ContainsKey(entry.Name) && !given.ContainsKey(entry.Name) && deleted?.Contains(entry.Name) != true)
                    result[entry.Name] = entry.Value.DeepClone();
            }
            foreach (KeyValuePair<string, JToken> entry in given)
                result[entry.Key] = entry.Value.DeepClone();
            return result;
        }

        /// <summary>The same for settings whose name starts with <paramref name="prefix"/>.</summary>
        private static void MoveFamily(JObject settings, string prefix, Moves moves, HashSet<string> deleted, bool sharing = false)
        {
            var family = new JObject();
            foreach (JProperty entry in settings.Properties().Where(entry => entry.Name.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            {
                family[entry.Name.Substring(prefix.Length)] = entry.Value;
                entry.Remove();
            }
            foreach (JProperty entry in Move(family, moves, deleted, sharing).Properties())
                settings[prefix + entry.Name] = entry.Value;
        }

        private static void MoveList(JObject settings, string name, Moves moves, HashSet<string> deleted = null)
        {
            if (settings[name] is JArray list && list.All(item => item.Type == JTokenType.String))
                settings[name] = new JArray(list.Select(item => (string)item).Where(item => deleted?.Contains(item) != true).Select(item => moves[item]).Distinct());
        }

        private void MoveMember(JObject member)
        {
            string system = member.Value<string>("SystemName"), tgid = member.Value<string>("Tgid");
            string mode = member["Mode"]?.Type == JTokenType.String ? member.Value<string>("Mode").ToLowerInvariant() : null;
            if (mode == null)
            {
                // The released Windows console saves no mode; then it is the talkgroup that is meant.
                string[] resource = Resources[$"{system}|{tgid}"].Split('|');
                member["SystemName"] = string.Join('|', resource.SkipLast(1));
                member["Tgid"] = resource[^1];
                return;
            }
            string old = $"{system}|{mode}|{tgid}|{(mode == "dmr" ? member["Timeslot"]?.ToString() ?? "0" : "0")}", now = Identities[old];
            if (now == old)
                return;
            string[] parts = now.Split('|');
            member["SystemName"] = string.Join('|', parts.SkipLast(3));
            member["Mode"] = mode == parts[^3] ? member["Mode"] : parts[^3];
            member["Tgid"] = parts[^2];
            member["Timeslot"] = int.Parse(parts[^1]);
        }

        private void MoveMembers(JArray list)
        {
            var seen = new HashSet<string>();
            foreach (JObject member in list.OfType<JObject>().ToList())
            {
                if (member["SystemName"]?.Type == JTokenType.String && member["Tgid"]?.Type == JTokenType.String)
                    MoveMember(member);
                if (!seen.Add(member.ToString(Newtonsoft.Json.Formatting.None)))
                    member.Remove();
            }
        }

        /// <summary>
        /// A tone's places after the edit. When two of its tabs became one it is there once, where it was on the tab that
        /// already had the name. With all of its tabs deleted it is on the first tab, as one on an unknown tab always was.
        /// </summary>
        private void MoveTone(JObject tone)
        {
            string legacy = tone["TabName"]?.Type == JTokenType.String ? tone.Value<string>("TabName").Trim() : string.Empty;
            var old = tone["MainTabs"] as JObject ?? new JObject { [legacy] = tone["Position"]?.DeepClone() ?? JValue.CreateNull() };
            var places = new List<(string Name, JToken Position, bool Stayed)>();
            foreach (JProperty place in old.Properties())
            {
                string name = tonePlaces.TryGetValue(place.Name, out string now) ? now : place.Name;
                if (name == null)
                    continue;
                bool stayed = string.Equals(name, place.Name, StringComparison.OrdinalIgnoreCase);
                int same = places.FindIndex(other => string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase));
                if (same < 0)
                    places.Add((name, place.Value, stayed));
                else if (stayed && !places[same].Stayed)
                    places[same] = (name, place.Value, true);
            }
            if (places.Count == 0 && old.Count > 0)
                places.Add((string.Empty, JValue.CreateNull(), false));
            var tabs = new JObject();
            foreach ((string name, JToken position, _) in places)
                tabs[name] = position.DeepClone();
            tone["MainTabs"] = tabs;
            string first = tonePlaces.TryGetValue(legacy, out string moved) ? moved : legacy;
            tone["TabName"] = first != null && tabs.ContainsKey(first) ? first : places.FirstOrDefault().Name ?? string.Empty;
        }
    }

    /// <summary>
    /// What an edit's renames change in the settings that stay with this computer. It is saved with the edit, so that a
    /// save that was cut short can complete it, perhaps much later: each change is only made where the setting is still
    /// as it was, which also makes doing it twice the same as once.
    /// </summary>
    internal sealed class LocalChanges
    {
        internal sealed class Change<T>
        {
            public T From { get; set; }
            public T To { get; set; }
        }

        /// <summary>Output devices by resource or web stream.</summary>
        public Dictionary<string, Change<string>> Outputs { get; set; } = new();
        /// <summary>The same by number, as earlier versions saved them.</summary>
        public Dictionary<string, Change<int?>> OutputNumbers { get; set; } = new();
        /// <summary>PTT keys of the codeplug.</summary>
        public Change<List<PttKeyBinding>> PttKeys { get; set; }

        public LocalChanges()
        {
        }

        /// <param name="path">The codeplug's path, which its PTT keys are kept by.</param>
        /// <param name="isOpen">Whether the console is using it.</param>
        internal LocalChanges(SetupRenames renames, SettingsManager settings, string path, bool isOpen)
        {
            Outputs = Moved(settings.ChannelOutputDeviceKeys, renames, isOpen).ToDictionary(entry => entry.Key, entry => new Change<string>
            {
                From = settings.ChannelOutputDeviceKeys.TryGetValue(entry.Key, out string before) ? before : null,
                To = entry.Value
            });
            OutputNumbers = Moved(settings.ChannelOutputDevices, renames, isOpen).ToDictionary(entry => entry.Key, entry => new Change<int?>
            {
                From = settings.ChannelOutputDevices.TryGetValue(entry.Key, out int before) ? before : null,
                To = entry.Value
            });
            if (renames.LocalTargets.IsEmpty || !settings.FixedPttBindingsByCodeplug.TryGetValue(path, out List<PttKeyBinding> keys))
                return;
            List<PttKeyBinding> moved = keys.Select(binding =>
            {
                string mode = binding.Mode.ToString().ToLowerInvariant();
                int slot = binding.Mode == Codeplug.ChannelMode.DMR ? binding.Timeslot : 0;
                string old = $"{ResourceIdentity.Build(binding.SystemName, binding.Tgid)}|{mode}|{slot}", now = renames.LocalTargets[old];
                PttKeyBinding copy = binding.Copy();
                if (now == old)
                    return copy;
                string[] parts = now.Split('|');
                SetupKeys.Resource resource = renames.NewKeys.Find(string.Join('|', parts.SkipLast(2)));
                copy.SystemName = renames.NewKeys.ShownName(resource.System);
                copy.Tgid = parts[^3];
                copy.Mode = Enum.Parse<Codeplug.ChannelMode>(parts[^2], ignoreCase: true);
                copy.Timeslot = Math.Max(1, int.Parse(parts[^1]));
                return copy;
            }).ToList();
            if (!Same(moved, keys))
                PttKeys = new Change<List<PttKeyBinding>> { From = keys, To = moved };
        }

        /// <summary>
        /// Every codeplug on this computer that has a channel of the same system and talkgroup shares its output, so the
        /// old name keeps its own. A new name that has one from somewhere else keeps that too. Only one that the open
        /// codeplug itself used before the edit (two names swapped, say) is replaced.
        /// </summary>
        private static Dictionary<string, T> Moved<T>(Dictionary<string, T> outputs, SetupRenames renames, bool isOpen)
        {
            var given = new Dictionary<string, T>();
            foreach (SetupRenames.Moves moves in new[] { renames.LocalKeys, renames.Streams })
            {
                void Give(string name, T device)
                {
                    if (!outputs.ContainsKey(name) || isOpen && (moves.To.ContainsKey(name) || moves.Gone.Contains(name)))
                        given.TryAdd(name, device);
                }
                foreach (KeyValuePair<string, string> move in moves.To.OrderBy(move => move.Key, StringComparer.Ordinal))
                {
                    if (outputs.TryGetValue(move.Key, out T device))
                        Give(move.Value, device);
                }
                foreach (KeyValuePair<string, List<string>> copies in moves.Copies.OrderBy(copies => copies.Key, StringComparer.Ordinal))
                {
                    if (outputs.TryGetValue(copies.Key, out T device))
                        copies.Value.ForEach(name => Give(name, device));
                }
            }
            return given.Where(entry => !outputs.TryGetValue(entry.Key, out T before) || !Equals(before, entry.Value)).ToDictionary(entry => entry.Key, entry => entry.Value);
        }

        private static bool Same(object left, object right) => JToken.DeepEquals(left == null ? null : JToken.FromObject(left), right == null ? null : JToken.FromObject(right));

        /// <summary>
        /// Makes the changes. The caller saves the settings.
        /// </summary>
        internal void Apply(SettingsManager settings, string path)
        {
            foreach (KeyValuePair<string, Change<string>> output in Outputs)
            {
                if ((settings.ChannelOutputDeviceKeys.TryGetValue(output.Key, out string now) ? now : null) == output.Value.From)
                    settings.ChannelOutputDeviceKeys[output.Key] = output.Value.To;
            }
            foreach (KeyValuePair<string, Change<int?>> output in OutputNumbers)
            {
                if ((settings.ChannelOutputDevices.TryGetValue(output.Key, out int now) ? now : null) == output.Value.From && output.Value.To is int device)
                    settings.ChannelOutputDevices[output.Key] = device;
            }
            if (PttKeys != null && settings.FixedPttBindingsByCodeplug.TryGetValue(path, out List<PttKeyBinding> keys) && Same(keys, PttKeys.From))
                settings.FixedPttBindingsByCodeplug[path] = PttKeys.To.Select(binding => binding.Copy()).ToList();
        }
    }
}
