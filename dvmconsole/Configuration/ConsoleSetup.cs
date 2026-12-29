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
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;

namespace dvmconsole
{
    /// <summary>
    /// Reads and writes console.json, the setup kept with a codeplug: tab layouts and order, region frames, group
    /// members, custom tones and presets, announcements, recording choices, volumes and selections. Its settings have the
    /// names and shapes of UserSettings.json, except for those that <see cref="SetupKeys"/> describes.
    /// </summary>
    /// <remarks>
    /// The file may have been written by another console, and can say more than this one shows: a position for each tab a
    /// card is on, the mode of a patch member, settings of its own. A write therefore starts from the file it replaces and
    /// changes only what is different here from what the file says.
    /// </remarks>
    internal static class ConsoleSetup
    {
        public const string FORMAT = "dvmconsole-configuration";
        public const int VERSION = 1;
        public const string FILE_NAME = "console.json";
        /// <summary>Group settings that aren't tied to a codeplug's path (<see cref="SettingsManager"/> has the same name for them).</summary>
        public const string GROUP_CONTEXT = "__default__";

        private const string LAYOUTS = "TabLayouts";
        private const string PLAYBACK = "p:local";
        private const string LOCAL_TIME = "yyyy-MM-dd'T'HH:mm:ss.fff";
        private const string UTC_TIME = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
        private const double DEFAULT_TONE_POSITION = 20;

        private static readonly JsonSerializer SERIALIZER = JsonSerializer.Create(new JsonSerializerSettings
        {
            ObjectCreationHandling = ObjectCreationHandling.Replace,
            DateParseHandling = DateParseHandling.None,
            Converters = { new StringEnumConverter() }
        });

        /*
        ** Kinds of values
        */

        private static readonly Func<JToken, bool> TEXT = token => token.Type is JTokenType.String or JTokenType.Null;
        private static readonly Func<JToken, bool> FLAG = token => token.Type == JTokenType.Boolean;
        private static readonly Func<JToken, bool> NUMBER = token => token.Type is JTokenType.Integer or JTokenType.Float &&
            double.IsFinite(token.Value<double>());
        private static readonly Func<JToken, bool> WHOLE = token => token.Type == JTokenType.Integer &&
            token.Value<long>() is >= int.MinValue and <= int.MaxValue;
        private static readonly Func<JToken, bool> RADIO_ID = token => token.Type == JTokenType.Integer &&
            token.Value<long>() is >= 0 and <= uint.MaxValue;
        private static readonly Func<JToken, bool> POINT = token => token is JObject point && point["X"] is JToken x && NUMBER(x) &&
            point["Y"] is JToken y && NUMBER(y);

        private static Func<JToken, bool> List(Func<JToken, bool> item) => token => token is JArray list && list.All(item);
        private static Func<JToken, bool> Map(Func<JToken, bool> value) => token => token is JObject map && map.Properties().All(entry => value(entry.Value));
        private static Func<JToken, bool> Record(params (string Name, Func<JToken, bool> Kind)[] fields) => token => token is JObject record &&
            fields.All(field => record[field.Name] is not JToken value || value.Type == JTokenType.Null || field.Kind(value));

        private static readonly (string Name, Func<JToken, bool> Kind)[] KINDS =
        {
            (nameof(SetupValues.HiddenResourceZones), List(TEXT)),
            (nameof(SetupValues.ResourceZoneOrder), List(TEXT)),
            (nameof(SetupValues.SelectedChannels), List(TEXT)),
            (nameof(SetupValues.SelectedWebStreams), List(TEXT)),
            (nameof(SetupValues.ToolbarAlertTones), Map(TEXT)),
            (nameof(SetupValues.RegionFrames), Map(List(Record(("Label", TEXT), ("Color", TEXT), ("X", NUMBER), ("Y", NUMBER), ("Width", NUMBER), ("Height", NUMBER))))),
            (nameof(SetupValues.AlertTones), List(Record(("Id", TEXT), ("DisplayName", TEXT), ("FilePath", TEXT), ("TabName", TEXT), ("Position", POINT),
                ("MainTabs", Map(token => token.Type == JTokenType.Null || POINT(token))), ("ToneboardTabs", List(TEXT))))),
            (nameof(SetupValues.AlertToneSchedules), List(Record(("Id", TEXT), ("DisplayName", TEXT), ("AlertToneId", TEXT), ("TargetResourceKey", TEXT),
                ("Enabled", FLAG), ("Mode", TEXT), ("NextRunLocal", TEXT), ("RepeatMinutes", NUMBER), ("LastRunUtc", TEXT)))),
            (nameof(SetupValues.TonePresets), List(Record(("Id", TEXT), ("DisplayName", TEXT), ("TargetResourceKey", TEXT),
                ("Steps", List(Record(("Kind", TEXT), ("FrequencyHz", NUMBER), ("DurationSeconds", NUMBER))))))),
            (nameof(SetupValues.DtmfPresets), List(Record(("Id", TEXT), ("DisplayName", TEXT), ("TargetResourceKey", TEXT),
                ("Steps", List(Record(("Kind", TEXT), ("Digit", TEXT), ("DurationSeconds", NUMBER))))))),
            (nameof(SetupValues.ToneboardPages), List(Record(("TabName", TEXT), ("DisplayName", TEXT), ("Kind", TEXT), ("SystemName", TEXT), ("Rid", TEXT),
                ("PresetId", TEXT), ("Tgid", TEXT), ("Mode", TEXT), ("Timeslot", WHOLE)))),
            (nameof(SetupValues.ChannelVolumes), Map(NUMBER)),
            (nameof(SetupValues.WebStreamVolumes), Map(NUMBER)),
            (nameof(SetupValues.SelectableEncryptionStates), Map(FLAG)),
            (nameof(SetupValues.TarChannelConfigs), Map(Record(("Enabled", FLAG), ("RetentionDays", WHOLE), ("IgnoredSubscriberIds", List(RADIO_ID))))),
            (LAYOUTS, Map(Map(POINT))),
            // Other codeplugs' lists are not this file's to judge.
            (nameof(SetupValues.PatchGroupMemberships), Groups(List(token => token is JObject member && MemberOf(member) != null))),
            (nameof(SetupValues.PatchGroupModes), Groups(FLAG)),
            (nameof(SetupValues.PatchGroupEnabledStates), Groups(FLAG))
        };

        private static Func<JToken, bool> Groups(Func<JToken, bool> kind) => token => token is JObject contexts &&
            (contexts[GROUP_CONTEXT] is not JToken groups || Map(kind)(groups));

        /*
        ** File
        */

        /// <summary>
        /// Reads the text of a console.json. Times in it stay text.
        /// </summary>
        /// <exception cref="InvalidDataException">It is not a setup.</exception>
        internal static JObject Parse(string text, string fileName = FILE_NAME)
        {
            try
            {
                using var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None };
                JObject file = JObject.Load(reader);
                if (file["Format"]?.Type == JTokenType.String && file.Value<string>("Format") == FORMAT)
                    return file;
            }
            catch (JsonException)
            {
            }
            throw new InvalidDataException($"{fileName} is not a DVM Console setup.");
        }

        internal static string ToText(JObject file) => file.ToString(Formatting.Indented) + "\n";

        /// <summary>
        /// Refuses a file that this version could not write without losing what a newer one put in it.
        /// </summary>
        internal static void CheckVersion(JObject file)
        {
            if (file["Version"] is not { Type: JTokenType.Integer } version)
                throw Invalid("'Version'");
            if (version.Value<long>() > VERSION)
                throw new InvalidDataException("This codeplug was saved by a newer version of DVM Console.");
        }

        private static InvalidDataException Invalid(string what) => new InvalidDataException($"{FILE_NAME}: {what} has an invalid value.");

        /// <summary>
        /// The settings in a file. One of the wrong kind refuses the file: read as nothing, the next save would lose it.
        /// </summary>
        /// <exception cref="InvalidDataException">The file can't be used.</exception>
        internal static JObject Settings(JObject file)
        {
            CheckVersion(file);
            foreach (string part in new[] { "Settings", "MacState" })
            {
                if (file[part] is JToken token && token.Type is not (JTokenType.Object or JTokenType.Null))
                    throw Invalid($"'{part}'");
            }
            var settings = file["Settings"] as JObject ?? new JObject();
            foreach ((string name, Func<JToken, bool> kind) in KINDS)
            {
                if (settings[name] is JToken value && value.Type != JTokenType.Null && !kind(value))
                    throw Invalid($"'{name}'");
            }
            foreach (JObject schedule in Records(settings, nameof(SetupValues.AlertToneSchedules)))
            {
                // Read as missing, the announcement would go out five minutes from now.
                if (ReadLocalTime(schedule.Value<string>("NextRunLocal")) == null)
                    throw Invalid($"the time of announcement '{schedule.Value<string>("DisplayName")}'");
            }
            return settings;
        }

        /// <summary>
        /// A setup in which nothing transmits by itself: patches and timed announcements are switched off.
        /// </summary>
        /// <param name="file">The setup.</param>
        /// <param name="changed">Whether anything in it was on.</param>
        internal static JObject Disarmed(JObject file, out bool changed)
        {
            var quiet = (JObject)file.DeepClone();
            changed = false;
            if (quiet["Settings"] is not JObject settings)
                return quiet;
            IEnumerable<JToken> states = (settings[nameof(SetupValues.PatchGroupEnabledStates)] as JObject)?.PropertyValues()
                .OfType<JObject>().SelectMany(groups => groups.PropertyValues()) ?? Enumerable.Empty<JToken>();
            IEnumerable<JToken> schedules = Records(settings, nameof(SetupValues.AlertToneSchedules))
                .Select(schedule => { schedule["Enabled"] ??= true; return schedule["Enabled"]; });
            foreach (JValue on in states.Concat(schedules).OfType<JValue>().ToList())
            {
                if (on.Type == JTokenType.Boolean && !on.Value<bool>())
                    continue;
                on.Replace(new JValue(false));
                changed = true;
            }
            return quiet;
        }

        private static IEnumerable<JObject> Records(JObject settings, string name) => (settings[name] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>();

        /// <summary>The custom tones in a setup, to change their paths.</summary>
        internal static IEnumerable<JObject> Tones(JObject file) => file["Settings"] is JObject settings
            ? Records(settings, nameof(SetupValues.AlertTones)).Where(tone => tone["FilePath"]?.Type == JTokenType.String).ToList()
            : Enumerable.Empty<JObject>();

        /// <summary>
        /// A setup without anything this version doesn't know, so without what it can't tell to be harmless.
        /// </summary>
        internal static JObject OnlyKnown(JObject file)
        {
            JObject known = Empty();
            var settings = (JObject)known["Settings"];
            foreach ((string name, _) in KINDS)
            {
                if (file["Settings"]?[name] is not JToken value)
                    continue;
                settings[name] = value.DeepClone();
                if (name is nameof(SetupValues.PatchGroupMemberships) or nameof(SetupValues.PatchGroupModes) or nameof(SetupValues.PatchGroupEnabledStates))
                    settings[name] = value[GROUP_CONTEXT] is JToken groups ? new JObject { [GROUP_CONTEXT] = groups.DeepClone() } : new JObject();
            }
            var mac = new JObject((file["MacState"] as JObject)?.Properties().Where(entry => entry.Name == "tarSettings" ||
                entry.Name.StartsWith("cardOrder.", StringComparison.Ordinal) || entry.Name.StartsWith("selected.", StringComparison.Ordinal))
                .Select(entry => (object)entry.DeepClone()).ToArray() ?? Array.Empty<object>());
            if (mac.Count > 0)
                known["MacState"] = mac;
            return known;
        }

        /*
        ** Reading
        */

        /// <summary>
        /// A codeplug's setup in the form <see cref="SettingsManager"/> uses.
        /// </summary>
        /// <param name="file">console.json.</param>
        /// <param name="keys">Names of the codeplug it is for.</param>
        /// <param name="folder">Folder that tone files with a relative path are in.</param>
        /// <exception cref="InvalidDataException">The file can't be used.</exception>
        internal static SetupValues Read(JObject file, SetupKeys keys, string folder)
        {
            JObject settings = Settings(file);
            var values = new SetupValues
            {
                HiddenResourceZones = Convert<List<string>>(settings, nameof(SetupValues.HiddenResourceZones)),
                ResourceZoneOrder = Convert<List<string>>(settings, nameof(SetupValues.ResourceZoneOrder)),
                SelectedWebStreams = Convert<List<string>>(settings, nameof(SetupValues.SelectedWebStreams)),
                SelectedChannels = Convert<List<string>>(settings, nameof(SetupValues.SelectedChannels)).Select(key => LiveKey(keys, key)).ToList(),
                ToolbarAlertTones = Convert<Dictionary<string, string>>(settings, nameof(SetupValues.ToolbarAlertTones)),
                RegionFrames = Convert<Dictionary<string, List<SettingsManager.RegionFrame>>>(settings, nameof(SetupValues.RegionFrames)),
                WebStreamVolumes = Convert<Dictionary<string, double>>(settings, nameof(SetupValues.WebStreamVolumes)),
                ChannelVolumes = ByResource<double>(settings, nameof(SetupValues.ChannelVolumes), keys),
                SelectableEncryptionStates = ByResource<bool>(settings, nameof(SetupValues.SelectableEncryptionStates), keys),
                TarChannelConfigs = ByResource<TarChannelConfig>(settings, nameof(SetupValues.TarChannelConfigs), keys),
                PatchGroupModes = GroupSettings<bool>(settings, nameof(SetupValues.PatchGroupModes)),
                PatchGroupEnabledStates = GroupSettings<bool>(settings, nameof(SetupValues.PatchGroupEnabledStates)),
                PatchGroupMemberships = GroupSettings<List<SettingsManager.PatchTalkgroupMember>>(settings, nameof(SetupValues.PatchGroupMemberships))
            };
            foreach (SettingsManager.PatchTalkgroupMember member in values.PatchGroupMemberships.Values.SelectMany(members => members))
                (member.SystemName, member.Tgid) = LiveMember(keys, member.SystemName, member.Tgid);

            var tones = new List<SettingsManager.AlertToneConfig>();
            foreach (JObject record in Records(settings, nameof(SetupValues.AlertTones)))
            {
                var tone = record.ToObject<SettingsManager.AlertToneConfig>(SERIALIZER);
                if (string.IsNullOrWhiteSpace(tone.FilePath))
                    continue;
                tone.FilePath = LivePath(tone.FilePath, folder);
                tones.Add(tone.Copy());
            }
            values.AlertTones = tones;

            foreach (JObject record in Records(settings, nameof(SetupValues.AlertToneSchedules)))
            {
                var plain = (JObject)record.DeepClone();
                plain.Remove("NextRunLocal");
                plain.Remove("LastRunUtc");
                var schedule = plain.ToObject<SettingsManager.AlertToneScheduleConfig>(SERIALIZER);
                schedule.NextRunLocal = ReadLocalTime(record.Value<string>("NextRunLocal")).Value;
                schedule.LastRunUtc = ReadUtcTime(record.Value<string>("LastRunUtc"));
                schedule.TargetResourceKey = LiveKey(keys, schedule.TargetResourceKey);
                values.AlertToneSchedules.Add(schedule);
            }
            values.TonePresets = Convert<List<SettingsManager.TonePresetConfig>>(settings, nameof(SetupValues.TonePresets));
            values.TonePresets.ForEach(preset => preset.TargetResourceKey = LiveKey(keys, preset.TargetResourceKey));
            values.DtmfPresets = Convert<List<SettingsManager.DtmfPresetConfig>>(settings, nameof(SetupValues.DtmfPresets));
            values.DtmfPresets.ForEach(preset => preset.TargetResourceKey = LiveKey(keys, preset.TargetResourceKey));
            values.ToneboardPages = Convert<List<ToneboardPage>>(settings, nameof(SetupValues.ToneboardPages));
            foreach (ToneboardPage page in values.ToneboardPages)
                (page.SystemName, page.Tgid) = LiveMember(keys, page.SystemName, page.Tgid);

            ReadPositions(values, settings, keys);
            return SettingsManager.NormalizeSetup(values);
        }

        private static T Convert<T>(JObject settings, string name) where T : new() =>
            settings[name] is JToken value && value.Type != JTokenType.Null ? value.ToObject<T>(SERIALIZER) : new T();

        /// <summary>"System|talkgroup" to the key used here; one that isn't in the codeplug keeps its parts.</summary>
        private static string LiveKey(SetupKeys keys, string shared)
        {
            if (keys.FindShared(shared) is SetupKeys.Resource resource)
                return resource.Key;
            int split = shared?.LastIndexOf('|') ?? -1;
            return split < 0 ? shared ?? string.Empty : ResourceIdentity.Build(keys.ShownName(shared.Substring(0, split)), shared.Substring(split + 1));
        }

        private static (string System, string Tgid) LiveMember(SetupKeys keys, string system, string tgid)
        {
            SetupKeys.Resource resource = keys.FindShared($"{system}|{tgid}");
            return (keys.ShownName(resource?.System ?? system), resource == null ? tgid : resource.Key.Substring(resource.Key.LastIndexOf('|') + 1));
        }

        private static Dictionary<string, T> ByResource<T>(JObject settings, string name, SetupKeys keys)
        {
            var values = new Dictionary<string, T>();
            // The channel's own spelling counts first, when a file has a talkgroup under more than one.
            foreach (JProperty entry in Properties(settings[name]).OrderByDescending(entry => keys.FindShared(entry.Name)?.SharedKey == entry.Name))
                values.TryAdd(LiveKey(keys, entry.Name), entry.Value.ToObject<T>(SERIALIZER));
            return values;
        }

        private static IEnumerable<JProperty> Properties(JToken token) => (token as JObject)?.Properties() ?? Enumerable.Empty<JProperty>();

        private static Dictionary<string, T> GroupSettings<T>(JObject settings, string name) =>
            Properties((settings[name] as JObject)?[GROUP_CONTEXT]).ToDictionary(entry => entry.Name, entry => entry.Value.ToObject<T>(SERIALIZER));

        private static void ReadPositions(SetupValues values, JObject settings, SetupKeys keys)
        {
            foreach (SetupKeys.Tab tab in keys.Tabs)
            {
                JObject layout = LayoutOf(settings, tab.Name);
                foreach (SetupKeys.Place card in tab.Cards)
                {
                    if (PointIn(layout, card.Item) is ChannelPosition position)
                        values.ChannelPositions.TryAdd(card.Key, position);
                }
                foreach (SetupKeys.Place stream in tab.Streams)
                {
                    if (PointIn(layout, stream.Item) is ChannelPosition position)
                        values.WebStreamPositions.TryAdd(stream.Key, position);
                }
            }

            List<SetupKeys.Tab> tabs = keys.Ordered(values.ResourceZoneOrder, values.HiddenResourceZones);
            foreach (SetupKeys.Tab tab in tabs)
            {
                JObject layout = LayoutOf(settings, tab.Name);
                foreach (SetupKeys.Place system in keys.Systems)
                {
                    if (PointIn(layout, "y:" + system.Item) is ChannelPosition position)
                        values.SystemStatusPositions.TryAdd(system.Key, position);
                }
                if (PointIn(layout, PLAYBACK) is ChannelPosition playback)
                    values.ChannelPositions.TryAdd(MainWindow.PLAYBACKCHNAME, playback);
            }

            foreach (SettingsManager.AlertToneConfig tone in values.AlertTones)
            {
                foreach (string tab in tone.MainTabs.Keys.ToList())
                {
                    if (ToneTab(tone, tab, tabs) is string name && PointIn(LayoutOf(settings, name), "t:" + tone.Id) is ChannelPosition position)
                        tone.MainTabs[tab] = position;
                }
                tone.Position = tone.MainTabs.Values.FirstOrDefault() ?? tone.Position;
            }
        }

        /// <summary>
        /// The tab whose layout has a tone's place. One without a tab is on the first; null when it is on that one by name too.
        /// </summary>
        private static string ToneTab(SettingsManager.AlertToneConfig tone, string tab, List<SetupKeys.Tab> tabs)
        {
            if (tab.Length > 0)
                return tab;
            string first = tabs.FirstOrDefault()?.Name;
            return first == null || tone.MainTabs.Keys.Contains(first, StringComparer.OrdinalIgnoreCase) ? null : first;
        }

        private static JObject LayoutOf(JObject settings, string tab, bool create = false)
        {
            if (settings[LAYOUTS] is not JObject layouts)
            {
                if (!create)
                    return null;
                settings[LAYOUTS] = layouts = new JObject();
            }
            if (layouts[tab] is JObject layout || layouts.GetValue(tab, StringComparison.OrdinalIgnoreCase) is JObject other && (layout = other) != null)
                return layout;
            if (!create)
                return null;
            layouts[tab] = layout = new JObject();
            return layout;
        }

        private static ChannelPosition PointIn(JObject layout, string item) => layout?[item] is JObject point
            ? new ChannelPosition { X = point.Value<double>("X"), Y = point.Value<double>("Y") } : null;

        /*
        ** Writing
        */

        /// <summary>
        /// console.json with the setup in use.
        /// </summary>
        /// <param name="values">The setup. A list that is null isn't known here, and stays as it is in the file.</param>
        /// <param name="keys">Names of the codeplug it is for.</param>
        /// <param name="folder">The codeplug's folder; tone files in it are written relative to it.</param>
        /// <param name="replacing">The file it replaces; null for none.</param>
        internal static JObject Write(SetupValues values, SetupKeys keys, string folder, JObject replacing)
        {
            var file = replacing == null ? Empty() : (JObject)replacing.DeepClone();
            SetupValues old = Read(file, keys, folder);
            if (file["Settings"] is not JObject settings)
                file["Settings"] = settings = new JObject();

            WriteList(settings, nameof(SetupValues.HiddenResourceZones), values.HiddenResourceZones, old.HiddenResourceZones, name => name);
            WriteList(settings, nameof(SetupValues.ResourceZoneOrder), values.ResourceZoneOrder, old.ResourceZoneOrder, name => name);
            WriteList(settings, nameof(SetupValues.SelectedWebStreams), values.SelectedWebStreams, old.SelectedWebStreams, name => name);
            WriteList(settings, nameof(SetupValues.SelectedChannels), values.SelectedChannels, old.SelectedChannels, key => SharedKey(keys, key));
            WriteMap(settings, nameof(SetupValues.ToolbarAlertTones), values.ToolbarAlertTones, old.ToolbarAlertTones, key => key, key => key);
            WriteMap(settings, nameof(SetupValues.RegionFrames), values.RegionFrames, old.RegionFrames, key => key, key => key.Trim());
            HashSet<string> streams = keys.Tabs.SelectMany(tab => tab.Streams).Select(stream => stream.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            WriteMap(settings, nameof(SetupValues.WebStreamVolumes), values.WebStreamVolumes, old.WebStreamVolumes,
                key => streams.Contains(key) ? key : null, key => key);
            string OwnKey(string key) => key == MainWindow.PLAYBACKCHNAME ? key : keys.Find(key)?.SharedKey;
            WriteMap(settings, nameof(SetupValues.ChannelVolumes), values.ChannelVolumes, old.ChannelVolumes, OwnKey, key => LiveKey(keys, key));
            WriteMap(settings, nameof(SetupValues.SelectableEncryptionStates), values.SelectableEncryptionStates, old.SelectableEncryptionStates, OwnKey, key => LiveKey(keys, key));
            WriteMap(settings, nameof(SetupValues.TarChannelConfigs), values.TarChannelConfigs, old.TarChannelConfigs, OwnKey, key => LiveKey(keys, key));

            WriteGroups(settings, nameof(SetupValues.PatchGroupModes), values.PatchGroupModes, old.PatchGroupModes, keys, (_, on, _) => new JValue(on));
            WriteGroups(settings, nameof(SetupValues.PatchGroupEnabledStates), values.PatchGroupEnabledStates, old.PatchGroupEnabledStates, keys, (_, on, _) => new JValue(on));
            WriteGroups(settings, nameof(SetupValues.PatchGroupMemberships), values.PatchGroupMemberships, old.PatchGroupMemberships, keys,
                (_, members, before) => Members(members, before as JArray, keys));

            WriteList(settings, nameof(SetupValues.AlertTones), values.AlertTones, old.AlertTones, tone =>
            {
                JObject record = JObject.FromObject(tone, SERIALIZER);
                record["FilePath"] = SharedPath(tone.FilePath, folder);
                return record;
            });
            // An announcement for a talkgroup the codeplug doesn't have is dropped here when it loads, but not from the file.
            List<JObject> elsewhere = Records(settings, nameof(SetupValues.AlertToneSchedules))
                .Where(record => keys.FindShared(record.Value<string>("TargetResourceKey")) == null &&
                    !(values.AlertToneSchedules ?? new()).Any(schedule => schedule.Id == record.Value<string>("Id"))).ToList();
            List<SettingsManager.AlertToneScheduleConfig> mine = old.AlertToneSchedules
                .Where(schedule => !elsewhere.Any(record => record.Value<string>("Id") == schedule.Id)).ToList();
            WriteList(settings, nameof(SetupValues.AlertToneSchedules), values.AlertToneSchedules, mine, schedule =>
            {
                JObject record = JObject.FromObject(schedule, SERIALIZER);
                record["TargetResourceKey"] = SharedKey(keys, schedule.TargetResourceKey).ToLowerInvariant();
                record["NextRunLocal"] = schedule.NextRunLocal.ToString(LOCAL_TIME, CultureInfo.InvariantCulture);
                record["LastRunUtc"] = schedule.LastRunUtc?.ToUniversalTime().ToString(UTC_TIME, CultureInfo.InvariantCulture);
                if (schedule.LastRunUtc == null)
                    record.Remove("LastRunUtc");
                return record;
            }, elsewhere);
            WriteList(settings, nameof(SetupValues.TonePresets), values.TonePresets, old.TonePresets, preset => Preset(preset, preset.TargetResourceKey, keys));
            WriteList(settings, nameof(SetupValues.DtmfPresets), values.DtmfPresets, old.DtmfPresets, preset => Preset(preset, preset.TargetResourceKey, keys));
            WriteList(settings, nameof(SetupValues.ToneboardPages), values.ToneboardPages, old.ToneboardPages, page =>
            {
                JObject record = JObject.FromObject(page, SERIALIZER);
                record.Remove(nameof(ToneboardPage.CodeplugPath));
                SetupKeys.Resource resource = keys.Find(ResourceIdentity.Build(page.SystemName, page.Tgid));
                record["SystemName"] = resource?.System ?? keys.FullName(page.SystemName);
                record["Tgid"] = resource?.Tgid ?? page.Tgid;
                return record;
            });
            WritePositions(settings, values, keys);
            return file;
        }

        internal static JObject Empty() => new JObject { ["Format"] = FORMAT, ["Version"] = VERSION, ["Settings"] = new JObject() };

        private static JObject Preset(object preset, string target, SetupKeys keys)
        {
            JObject record = JObject.FromObject(preset, SERIALIZER);
            record["TargetResourceKey"] = SharedKey(keys, target).ToLowerInvariant();
            return record;
        }

        /// <summary>A key used here to "System|talkgroup" with the system's full name.</summary>
        private static string SharedKey(SetupKeys keys, string key)
        {
            if (keys.Find(key) is SetupKeys.Resource resource)
                return resource.SharedKey;
            int split = key?.LastIndexOf('|') ?? -1;
            return split < 0 ? key ?? string.Empty : $"{keys.FullName(key.Substring(0, split))}|{key.Substring(split + 1)}";
        }

        private static bool Same(object left, object right) => JToken.DeepEquals(
            left == null ? null : JToken.FromObject(left, SERIALIZER), right == null ? null : JToken.FromObject(right, SERIALIZER));

        /// <param name="others">Records of the file that stay behind the list.</param>
        private static void WriteList<T>(JObject settings, string name, List<T> values, List<T> old, Func<T, JToken> convert, List<JObject> others = null)
        {
            if (values == null || Same(values, old))
                return;
            var list = new JArray(values.Select(convert).Concat(others ?? Enumerable.Empty<JToken>()));
            if (list.Count > 0)
                settings[name] = list;
            else
                settings.Remove(name);
        }

        /// <param name="shared">A key's name in the file; null for one that isn't in the codeplug, which the file keeps as it is.</param>
        /// <param name="live">A name in the file as the key it is read as.</param>
        private static void WriteMap<T>(JObject settings, string name, Dictionary<string, T> values, Dictionary<string, T> old,
            Func<string, string> shared, Func<string, string> live)
        {
            if (values == null)
                return;
            var map = settings[name] as JObject ?? new JObject();
            foreach (string key in values.Keys.Union(old.Keys).ToList())
            {
                bool has = values.TryGetValue(key, out T value), had = old.TryGetValue(key, out T before);
                if (has == had && Same(value, before) || shared(key) is not string target)
                    continue;
                string there = Properties(map).FirstOrDefault(entry => entry.Name == target)?.Name ??
                    Properties(map).FirstOrDefault(entry => string.Equals(live(entry.Name), key, StringComparison.OrdinalIgnoreCase))?.Name;
                foreach (JProperty entry in Properties(map).Where(entry => entry.Name != there && string.Equals(live(entry.Name), key, StringComparison.OrdinalIgnoreCase)).ToList())
                    entry.Remove();
                if (!has)
                    map.Remove(there ?? target);
                else if (there == null || there == target)
                    map[target] = JToken.FromObject(value, SERIALIZER);
                else
                    map.Property(there).Replace(new JProperty(target, JToken.FromObject(value, SERIALIZER)));
            }
            if (map.Count > 0)
                settings[name] = map;
            else
                settings.Remove(name);
        }

        private static void WriteGroups<T>(JObject settings, string name, Dictionary<string, T> values, Dictionary<string, T> old, SetupKeys keys,
            Func<string, T, JToken, JToken> convert)
        {
            if (values == null)
                return;
            var contexts = settings[name] as JObject ?? new JObject();
            var groups = contexts[GROUP_CONTEXT] as JObject ?? new JObject();
            foreach (string group in values.Keys.Union(old.Keys).ToList())
            {
                bool has = values.TryGetValue(group, out T value), had = old.TryGetValue(group, out T before);
                if (has == had && Same(value, before) || !has && !keys.Groups.Contains(group.Trim()))
                    continue;
                if (has)
                    groups[group] = convert(group, value, groups[group]);
                else
                    groups.Remove(group);
            }
            if (groups.Count > 0)
                contexts[GROUP_CONTEXT] = groups;
            else
                contexts.Remove(GROUP_CONTEXT);
            if (contexts.Count > 0)
                settings[name] = contexts;
            else
                settings.Remove(name);
        }

        /// <summary>
        /// A group's members for the file. A member here is a system and a talkgroup; the file also has the mode and time
        /// slot, which stay as they were or are those of the codeplug's first channel.
        /// </summary>
        /// <param name="before">The list it replaces. Members in it that aren't in the codeplug, and so aren't shown here, stay behind the others.</param>
        private static JArray Members(List<SettingsManager.PatchTalkgroupMember> members, JArray before, SetupKeys keys)
        {
            string KeyOf(string system, string tgid) => keys.FindShared($"{system}|{tgid}")?.Key ?? LiveKey(keys, $"{system}|{tgid}");
            List<JObject> old = before?.OfType<JObject>().ToList() ?? new List<JObject>();
            var list = new JArray();
            var placed = new HashSet<JObject>();
            foreach (SettingsManager.PatchTalkgroupMember member in members ?? new List<SettingsManager.PatchTalkgroupMember>())
            {
                string key = ResourceIdentity.Build(member.SystemName, member.Tgid);
                List<JObject> same = old.Where(record => MemberOf(record) is var (system, tgid) && KeyOf(system, tgid) == key).ToList();
                foreach (JObject record in same.Where(record => placed.Add(record)))
                    list.Add(WithMode((JObject)record.DeepClone(), keys.Find(key)));
                if (same.Count > 0)
                    continue;
                SetupKeys.Resource resource = keys.Find(key);
                list.Add(WithMode(new JObject { ["SystemName"] = resource?.System ?? keys.FullName(member.SystemName), ["Tgid"] = resource?.Tgid ?? member.Tgid }, resource));
            }
            foreach (JObject record in old.Where(record => !placed.Contains(record)))
            {
                if (MemberOf(record) is var (system, tgid) && keys.FindShared($"{system}|{tgid}") == null)
                    list.Add(record.DeepClone());
            }
            return list;
        }

        private static JObject WithMode(JObject record, SetupKeys.Resource resource)
        {
            if (resource != null && string.IsNullOrWhiteSpace(record["Mode"]?.Type == JTokenType.String ? record.Value<string>("Mode") : null))
            {
                record["Mode"] = resource.Mode;
                record["Timeslot"] = resource.Timeslot;
            }
            return record;
        }

        /// <summary>
        /// A member's system and talkgroup, or null when it is none. One can't be left out: the next member of a one-way
        /// patch would move up to be its source.
        /// </summary>
        private static (string System, string Tgid)? MemberOf(JObject member)
        {
            string system = member["SystemName"]?.Type == JTokenType.String ? member.Value<string>("SystemName") : null;
            string tgid = member["Tgid"]?.Type == JTokenType.String ? member.Value<string>("Tgid") : null;
            bool known = (member["Mode"]?.Type ?? JTokenType.Null) is JTokenType.Null or JTokenType.String &&
                (member["Timeslot"]?.Type ?? JTokenType.Null) is JTokenType.Null or JTokenType.Integer;
            return known && !string.IsNullOrWhiteSpace(system) && uint.TryParse(tgid, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) ? (system, tgid) : null;
        }

        /// <summary>
        /// Puts what was moved here into the tabs' layouts. Each tab has its own place for a talkgroup's card.
        /// </summary>
        private static void WritePositions(JObject settings, SetupValues values, SetupKeys keys)
        {
            // What the file says now: the first tab may have become another one.
            var now = new SetupValues { HiddenResourceZones = values.HiddenResourceZones, ResourceZoneOrder = values.ResourceZoneOrder };
            now.AlertTones = values.AlertTones?.Select(tone => tone.Copy()).ToList() ?? new();
            ReadPositions(now, settings, keys);
            List<SetupKeys.Tab> tabs = keys.Ordered(values.ResourceZoneOrder, values.HiddenResourceZones);

            void Put(IEnumerable<string> onTabs, string item, ChannelPosition position)
            {
                foreach (string tab in onTabs.ToList())
                {
                    if (position != null)
                        LayoutOf(settings, tab, create: true)[item] = new JObject { ["X"] = position.X, ["Y"] = position.Y };
                    else
                        LayoutOf(settings, tab)?.Remove(item);
                }
            }
            bool Moved(Dictionary<string, ChannelPosition> here, Dictionary<string, ChannelPosition> there, string key, out ChannelPosition position)
            {
                position = null;
                if (here == null)
                    return false;
                here.TryGetValue(key, out position);
                there.TryGetValue(key, out ChannelPosition before);
                return position?.X != before?.X || position?.Y != before?.Y;
            }

            foreach (SetupKeys.Tab tab in keys.Tabs)
            {
                foreach (SetupKeys.Place card in tab.Cards)
                {
                    if (Moved(values.ChannelPositions, now.ChannelPositions, card.Key, out ChannelPosition position))
                        Put(new[] { tab.Name }, card.Item, position);
                }
                foreach (SetupKeys.Place stream in tab.Streams)
                {
                    if (Moved(values.WebStreamPositions, now.WebStreamPositions, stream.Key, out ChannelPosition position))
                        Put(new[] { tab.Name }, stream.Item, position);
                }
            }
            IEnumerable<string> FirstOrAll(ChannelPosition position) => (position == null ? tabs : tabs.Take(1)).Select(tab => tab.Name);
            foreach (SetupKeys.Place system in keys.Systems)
            {
                if (Moved(values.SystemStatusPositions, now.SystemStatusPositions, system.Key, out ChannelPosition position))
                    Put(FirstOrAll(position), "y:" + system.Item, position);
            }
            if (Moved(values.ChannelPositions, now.ChannelPositions, MainWindow.PLAYBACKCHNAME, out ChannelPosition playback))
                Put(FirstOrAll(playback), PLAYBACK, playback);

            foreach (SettingsManager.AlertToneConfig tone in values.AlertTones ?? new())
            {
                SettingsManager.AlertToneConfig before = now.AlertTones.First(other => other.Id == tone.Id);
                foreach (KeyValuePair<string, ChannelPosition> place in tone.MainTabs ?? new())
                {
                    string tab = ToneTab(tone, place.Key, tabs), item = "t:" + tone.Id;
                    if (tab == null)
                        continue;
                    bool placed = PointIn(LayoutOf(settings, tab), item) != null;
                    bool isDefault = place.Value.X == DEFAULT_TONE_POSITION && place.Value.Y == DEFAULT_TONE_POSITION;
                    if (placed && Moved(tone.MainTabs, before.MainTabs, place.Key, out _) || !placed && !isDefault)
                        Put(new[] { tab }, item, place.Value);
                }
            }
        }

        /*
        ** Paths and times
        */

        /// <summary>
        /// The file a path of the setup names inside a folder; null when it would lead out of it.
        /// </summary>
        internal static string Child(string folder, string path)
        {
            if (string.IsNullOrWhiteSpace(path) || IsRooted(path))
                return null;
            try
            {
                string full = Path.GetFullPath(Path.Combine(folder, path.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)));
                return Relative(folder, full) == null ? null : full;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
            {
                return null;
            }
        }

        /// <summary>
        /// A file's place in a folder ("Tones/Chime.wav"); null when it is somewhere else.
        /// </summary>
        internal static string Relative(string folder, string path)
        {
            if (string.IsNullOrEmpty(folder) || !Path.IsPathRooted(path))
                return null;
            string relative = Path.GetRelativePath(folder, path).Replace('\\', '/');
            return relative is "." or ".." || relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? null : relative;
        }

        /// <summary>
        /// Whether a path names a place on a computer, this one or a Mac, rather than one in the codeplug's folder.
        /// </summary>
        internal static bool IsRooted(string path) => path.StartsWith('/') || path.StartsWith('\\') || path.StartsWith('~') ||
            path.Length > 1 && path[1] == ':' || Path.IsPathRooted(path);

        private static string LivePath(string path, string folder) => folder == null ? path : Child(folder, path) ?? path;

        private static string SharedPath(string path, string folder) => Relative(folder, path) ?? path;

        private static DateTime? ReadLocalTime(string text)
        {
            if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime time) || !text.Contains('T'))
                return null;
            // UserSettings.json may have the offset with it.
            return DateTime.SpecifyKind(time.Kind == DateTimeKind.Utc ? time.ToLocalTime() : time, DateTimeKind.Local);
        }

        private static DateTime? ReadUtcTime(string text) => DateTime.TryParse(text, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime time) ? time : null;
    }
}
