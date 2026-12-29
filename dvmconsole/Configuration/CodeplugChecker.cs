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
using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace dvmconsole
{
    /// <summary>
    /// What is wrong with a codeplug being edited, at the setting to change.
    /// </summary>
    internal sealed class CodeplugProblem
    {
        /// <summary>An error stops the codeplug from being saved. A warning means that something will not work.</summary>
        public bool IsError { get; init; }
        /// <summary>
        /// Whether the console loads the codeplug all the same. An error that was in the file when it was opened then
        /// does not keep the operator from saving something else.
        /// </summary>
        public bool Loads { get; init; }
        /// <summary>The record, or null for the codeplug as a whole.</summary>
        public Guid? Record { get; init; }
        public string Setting { get; init; }
        public string Message { get; init; }

        public string Key => $"{Record}|{Setting}|{Message}";
    }

    /// <summary>
    /// Checks a codeplug being edited setting by setting, so that one mistake does not hide the others.
    /// </summary>
    internal sealed class CodeplugChecker
    {
        private enum Kind { Text, Number, Id, Flag, List }

        private static readonly Dictionary<string, string> LABELS = new()
        {
            ["systems"] = "FNE Systems", ["groups"] = "Groups", ["zones"] = "Tabs", ["channels"] = "Channels", ["web_streams"] = "Web Streams",
            ["keyFile"] = "Key File", ["transmitTimeoutSeconds"] = "Transmit Time Limit",
            ["patchSourceIdPassthrough"] = "Keep the Original Radio ID in Patches", ["name"] = "Name", ["identity"] = "Identity",
            ["address"] = "Address", ["port"] = "Port", ["peerId"] = "Peer ID", ["rid"] = "Radio ID", ["nxdnRid"] = "NXDN Radio ID",
            ["password"] = "Password", ["encrypted"] = "Encrypted Connection", ["presharedKey"] = "Preshared Key",
            ["kmfPresharedKey"] = "Key Request Key", ["aliasPath"] = "Alias File", ["syncRadioAliases"] = "Download From FNE",
            ["ridAlias"] = "Radio Aliases", ["type"] = "Type", ["tabColor"] = "Color", ["tabTextColor"] = "Text", ["system"] = "System",
            ["tgid"] = "Talkgroup", ["keyId"] = "Key ID", ["algo"] = "Encryption", ["selectable_encryption"] = "Selectable Enc.",
            ["mode"] = "Mode", ["slot"] = "Time Slot", ["ran"] = "RAN", ["scrambler_code"] = "Scrambler Code", ["rx_only"] = "Receive Only",
            ["resourceColor"] = "Card Color", ["card_size"] = "Card Size", ["url"] = "Address", ["authUsername"] = "User Name",
            ["authPassword"] = "Password", ["idleColor"] = "Color"
        };

        private static readonly Dictionary<string, Kind> KINDS = new()
        {
            ["transmitTimeoutSeconds"] = Kind.Number, ["patchSourceIdPassthrough"] = Kind.Flag, ["systems"] = Kind.List, ["groups"] = Kind.List,
            ["zones"] = Kind.List, ["channels"] = Kind.List, ["web_streams"] = Kind.List, ["ridAlias"] = Kind.List, ["port"] = Kind.Number,
            ["peerId"] = Kind.Id, ["encrypted"] = Kind.Flag, ["syncRadioAliases"] = Kind.Flag, ["slot"] = Kind.Number, ["ran"] = Kind.Number,
            ["scrambler_code"] = Kind.Number, ["rx_only"] = Kind.Flag, ["selectable_encryption"] = Kind.Flag
        };

        private static readonly IDeserializer VALUES = new DeserializerBuilder().Build();

        private readonly CodeplugDocument document;
        private readonly List<CodeplugProblem> problems = new();

        private CodeplugChecker(CodeplugDocument document)
        {
            this.document = document;
        }

        /// <summary>
        /// Lists what is wrong, errors first.
        /// </summary>
        public static List<CodeplugProblem> Check(CodeplugDocument document)
        {
            CodeplugChecker checker = new CodeplugChecker(document);
            checker.CheckGeneral();
            checker.CheckSystems();
            checker.CheckGroups();
            checker.CheckZones();
            return checker.problems.OrderBy(problem => problem.IsError ? 0 : 1).ToList();
        }

        /// <summary>
        /// The name the editor shows for a setting.
        /// </summary>
        public static string Label(string setting) => LABELS.GetValueOrDefault(setting, $"'{setting}'");

        /// <summary>
        /// Reads a whole number the way the loader does.
        /// </summary>
        public static bool TryReadNumber(string text, out long number)
        {
            if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number) &&
                (text.Length == 1 || !text.TrimStart('-', '+').StartsWith('0')))
                return true;
            return TryRead(text, out number);
        }

        /// <summary>
        /// Reads true or false the way the loader does.
        /// </summary>
        public static bool TryReadFlag(string text, out bool flag)
        {
            flag = text == "true";
            return flag || text == "false" || TryRead(text, out flag);
        }

        private static bool TryRead<T>(string text, out T value)
        {
            value = default;
            try
            {
                value = VALUES.Deserialize<T>(YamlScalar.Quoted(text).Raw);
                return true;
            }
            catch (Exception ex) when (ex is YamlException or FormatException or OverflowException)
            {
                return false;
            }
        }

        private void Add(bool isError, bool loads, Guid? record, string setting, string message)
        {
            problems.Add(new CodeplugProblem
            {
                IsError = isError,
                Loads = loads || !isError,
                Record = record,
                Setting = setting,
                Message = char.ToUpper(message[0], CultureInfo.CurrentCulture) + message[1..]
            });
        }

        /// <summary>
        /// Reports settings whose value the loader cannot take, which stops it from loading anything.
        /// </summary>
        /// <returns>The settings reported.</returns>
        private HashSet<string> CheckKinds(YamlMapping record, Guid? id, string place, IEnumerable<string> settings)
        {
            HashSet<string> bad = new HashSet<string>();
            string lead = place == null ? string.Empty : place + ": ";
            foreach (string setting in settings)
            {
                YamlNode value = record[setting];
                Kind kind = KINDS.GetValueOrDefault(setting, Kind.Text);
                if (value == null || value is YamlScalar { Text: null })
                    continue;

                string problem = null;
                if (kind == Kind.List)
                    problem = value is YamlList ? null : "must be a list";
                else if (value is not YamlScalar scalar)
                    problem = "is the wrong kind of value";
                else if (kind == Kind.Flag)
                    problem = TryReadFlag(scalar.Text, out _) ? null : $"must be true or false, not '{scalar.Text}'";
                else if (kind != Kind.Text)
                {
                    bool isId = kind == Kind.Id;
                    problem = !TryReadNumber(scalar.Text, out long number)
                        ? IsDigits(scalar.Text.TrimStart('0')) && scalar.Text.TrimStart('0').Length > 9 ? $"must be at most {(isId ? uint.MaxValue : int.MaxValue)}"
                            : isId ? "must be a positive whole number" : $"must be a whole number, not '{scalar.Text}'"
                        : isId && number < 0 ? "must be a positive whole number"
                        : number > (isId ? uint.MaxValue : int.MaxValue) || number < int.MinValue ? $"must be at most {(isId ? uint.MaxValue : int.MaxValue)}" : null;
                }
                if (problem == null)
                    continue;
                bad.Add(setting);
                Add(true, false, id, setting, $"{lead}{Label(setting)} {problem}");
            }
            return bad;
        }

        private static bool IsDigits(string text) => text.Length > 0 && text.All(char.IsAsciiDigit);

        /// <summary>
        /// Reports a missing or empty setting.
        /// </summary>
        /// <returns>True when it has a value.</returns>
        private bool Require(YamlMapping record, Guid id, string place, string setting, HashSet<string> bad, bool loads = true)
        {
            if (bad.Contains(setting))
                return false;
            if (!string.IsNullOrWhiteSpace(record.Text(setting)))
                return true;
            Add(true, loads, id, setting, $"{place}: {Label(setting)} is {(record.Find(setting) == null ? "missing" : "empty")}");
            return false;
        }

        /// <summary>
        /// Reports an ID that is not a number from 1 to 16777215. Zero is only a warning for a radio ID.
        /// </summary>
        private bool TryReadId(YamlMapping record, Guid id, string place, string setting, HashSet<string> bad, out uint value)
        {
            value = 0;
            if (!Require(record, id, place, setting, bad))
                return false;
            string text = record.Text(setting);
            bool isTalkgroup = setting == "tgid";
            if (uint.TryParse(text.Trim(), out value) && (value > 0 || !isTalkgroup))
                return true;
            string problem = IsDigits(text.Trim()) && value == 0 && text.Trim().Trim('0').Length > 0 ? "is too large"
                : isTalkgroup ? "is not a number above 0" : "is not a number";
            Add(true, true, id, setting, $"{place}: {Label(setting)} '{text}' {problem}");
            return false;
        }

        private static string Name(string kind, YamlItem item, int index)
        {
            string name = item.Mapping?.Text("name");
            return string.IsNullOrWhiteSpace(name) ? $"{kind} {index + 1}" : $"{kind} '{name}'";
        }

        private bool IsRecord(YamlItem item, string place)
        {
            if (item.Mapping != null)
                return true;
            // The loader passes over an empty item.
            if (item.Value is not YamlScalar { Text: null })
                Add(true, false, item.Id, string.Empty, $"{place}: not a set of named settings");
            return false;
        }

        private void CheckGeneral()
        {
            YamlMapping root = document.Root;
            HashSet<string> bad = CheckKinds(root, null, null, CodeplugDocument.Order.Root);
            if (!bad.Contains("transmitTimeoutSeconds") && root.Text("transmitTimeoutSeconds") is string limit &&
                TryReadNumber(limit, out long seconds) && seconds < 0)
                Add(true, false, null, "transmitTimeoutSeconds", $"{Label("transmitTimeoutSeconds")} must be zero or a positive number of seconds");
            if (document.Systems.Count == 0 && !bad.Contains("systems"))
                Add(true, true, null, "systems", "there is no FNE system yet");
            if (document.Zones.Count == 0 && !bad.Contains("zones"))
                Add(true, true, null, "zones", "there is no tab yet");
        }

        private void CheckSystems()
        {
            Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < document.Systems.Count; i++)
            {
                YamlItem item = document.Systems[i];
                string place = Name("system", item, i);
                if (!IsRecord(item, place))
                    continue;

                YamlMapping system = item.Mapping;
                HashSet<string> bad = CheckKinds(system, item.Id, place, CodeplugDocument.Order.System);
                if (Require(system, item.Id, place, "name", bad, loads: false))
                {
                    string name = system.Text("name"), used = Shorten(name, CodeplugLoader.MAX_SYSTEM_NAME_LEN).Trim();
                    if (!names.TryAdd(used, name))
                    {
                        Add(true, true, item.Id, "name", CodeplugDocument.SameName(names[used], name)
                            ? $"duplicate system name '{name}' (system names are compared ignoring case and surrounding spaces)"
                            : $"{place}: '{names[used]}' begins with the same {CodeplugLoader.MAX_SYSTEM_NAME_LEN} characters, which is all this console uses");
                    }
                    else if (name.Length > CodeplugLoader.MAX_SYSTEM_NAME_LEN)
                        Add(false, true, item.Id, "name", $"{place}: this console shows only the first {CodeplugLoader.MAX_SYSTEM_NAME_LEN} characters, '{used}'");
                }
                Require(system, item.Id, place, "address", bad);
                if (Require(system, item.Id, place, "port", bad) && TryReadNumber(system.Text("port"), out long port) && port is < 1 or > 65535)
                    Add(true, true, item.Id, "port", $"{place}: Port '{port}' is not between 1 and 65535");
                Require(system, item.Id, place, "peerId", bad);
                if (TryReadId(system, item.Id, place, "rid", bad, out uint rid) && rid is 0 or > 0xFFFFFF)
                {
                    if (rid == 0)
                        Add(false, true, item.Id, "rid", $"{place}: Radio ID must be from 1 to {0xFFFFFF}");
                    else
                        Add(true, true, item.Id, "rid", $"{place}: Radio ID '{rid}' is too large");
                }

                if (!bad.Contains("encrypted") && TryReadFlag(system.Text("encrypted") ?? "false", out bool encrypted) && encrypted && !bad.Contains("presharedKey"))
                {
                    string key = system.Text("presharedKey")?.Trim();
                    if (string.IsNullOrEmpty(key))
                        Add(true, true, item.Id, "presharedKey", $"{place}: {Label("encrypted")} needs a {Label("presharedKey")}");
                    else if (key.Length is not 32 and not 64 || !key.All(Uri.IsHexDigit))
                        Add(true, true, item.Id, "presharedKey", $"{place}: {Label("presharedKey")} must be 64 hexadecimal characters (or 32, which is doubled)");
                }
                string kmf = system.Text("kmfPresharedKey");
                if (!string.IsNullOrWhiteSpace(kmf) && (kmf.Length != 64 || !kmf.All(Uri.IsHexDigit)))
                    Add(true, false, item.Id, "kmfPresharedKey", $"{place}: {Label("kmfPresharedKey")} must be 64 hex characters");
            }
        }

        private static string Shorten(string name, int length) => name.Length > length ? name[..length] : name;

        private void CheckGroups()
        {
            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < document.Groups.Count; i++)
            {
                YamlItem item = document.Groups[i];
                string place = Name("group", item, i);
                if (!IsRecord(item, place))
                    continue;
                HashSet<string> bad = CheckKinds(item.Mapping, item.Id, place, CodeplugDocument.Order.Group);
                if (Require(item.Mapping, item.Id, place, "name", bad) && !names.Add(item.Mapping.Text("name").Trim()))
                    Add(false, true, item.Id, "name", $"two groups are named '{item.Mapping.Text("name")}'; only the first is used");
                Codeplug.Group group = new Codeplug.Group { Type = item.Mapping.Text("type") };
                if (!bad.Contains("type") && !group.IsPatchGroup() && !group.IsMultiselectGroup())
                    Add(true, true, item.Id, "type", $"{place}: Type '{group.Type}' is not patch or multiselect");
            }
        }

        private void CheckZones()
        {
            HashSet<string> systems = document.Systems.Select(item => item.Mapping?.Text("name")?.Trim())
                .Where(name => !string.IsNullOrEmpty(name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            HashSet<string> tabs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < document.Zones.Count; i++)
            {
                YamlItem item = document.Zones[i];
                string place = Name("tab", item, i);
                if (!IsRecord(item, place))
                    continue;

                string name = item.Mapping.Text("name");
                HashSet<string> bad = CheckKinds(item.Mapping, item.Id, place, CodeplugDocument.Order.Zone);
                if (Require(item.Mapping, item.Id, place, "name", bad) && !tabs.Add(name.Trim()))
                    Add(false, true, item.Id, "name", $"two tabs are named '{name}'; they share one saved layout");

                HashSet<string> cards = new HashSet<string>(StringComparer.Ordinal);
                IReadOnlyList<YamlItem> channels = CodeplugDocument.Channels(item), streams = CodeplugDocument.Streams(item);
                for (int n = 0; n < channels.Count; n++)
                    CheckChannel(channels[n], n, place, systems, cards);
                for (int n = 0; n < streams.Count; n++)
                {
                    string stream = $"{Name("web stream", streams[n], n)} in {place}";
                    if (!IsRecord(streams[n], stream))
                        continue;
                    HashSet<string> badStream = CheckKinds(streams[n].Mapping, streams[n].Id, stream, CodeplugDocument.Order.Stream);
                    Require(streams[n].Mapping, streams[n].Id, stream, "name", badStream);
                    Require(streams[n].Mapping, streams[n].Id, stream, "url", badStream);
                }
            }
        }

        private void CheckChannel(YamlItem item, int index, string tab, HashSet<string> systems, HashSet<string> cards)
        {
            string place = $"{Name("channel", item, index)} in {tab}";
            if (!IsRecord(item, place))
                return;

            YamlMapping channel = item.Mapping;
            Guid id = item.Id;
            HashSet<string> bad = CheckKinds(channel, id, place, CodeplugDocument.Order.Channel);
            if (Require(channel, id, place, "name", bad))
            {
                string name = channel.Text("name");
                if (!cards.Add(name))
                    Add(false, true, id, "name", $"{place}: another channel on this tab has the same name");
                if (name.Length > CodeplugLoader.MAX_CHANNEL_NAME_LEN)
                {
                    Add(false, true, id, "name", $"{place}: this console shows only the first {CodeplugLoader.MAX_CHANNEL_NAME_LEN} characters, " +
                        $"'{Shorten(name, CodeplugLoader.MAX_CHANNEL_NAME_LEN)}'");
                }
            }

            if (!bad.Contains("system"))
            {
                string system = channel.Text("system")?.Trim();
                if (string.IsNullOrEmpty(system))
                    Add(true, true, id, "system", $"{place}: System is not chosen");
                else if (!systems.Contains(system))
                    Add(true, true, id, "system", $"{place} references unknown system '{system}'");
            }

            bool hasTalkgroup = TryReadId(channel, id, place, "tgid", bad, out uint tgid);
            string modeText = channel.Text("mode")?.Trim();
            Codeplug.ChannelMode mode = Codeplug.ChannelMode.P25;
            if (!string.IsNullOrEmpty(modeText) && (!Enum.TryParse(modeText, ignoreCase: true, out mode) || !Enum.IsDefined(mode) || char.IsDigit(modeText[0])))
            {
                Add(true, true, id, "mode", $"{place}: Mode '{modeText}' is not p25, dmr, nxdn or analog");
                return;
            }

            if (mode == Codeplug.ChannelMode.DMR && !bad.Contains("slot") && TryReadNumber(channel.Text("slot") ?? "1", out long slot) && slot is < 1 or > 2)
                Add(true, true, id, "slot", $"{place}: DMR slot {slot} is not 1 or 2");
            if (!bad.Contains("algo") && !bad.Contains("keyId") && EncryptionProblem(mode, channel.Text("algo"), channel.Text("keyId")) is string problem)
                Add(false, true, id, "algo", $"{place} will not transmit: {problem}");
            if (mode == Codeplug.ChannelMode.NXDN && !bad.Contains("ran") && TryReadNumber(channel.Text("ran") ?? "0", out long ran) && ran is < 0 or > 63)
                Add(false, true, id, "ran", $"{place} will not transmit: RAN {ran} is not between 0 and 63");
            if (hasTalkgroup && tgid > (mode == Codeplug.ChannelMode.NXDN ? 0xFFFF : 0xFFFFFF))
                Add(false, true, id, "tgid", $"{place} will not transmit: talkgroup {tgid} is too large for {ModeName(mode)}");
        }

        internal static string ModeName(Codeplug.ChannelMode mode) => mode == Codeplug.ChannelMode.Analog ? "Analog" : mode.ToString().ToUpperInvariant();

        /// <summary>
        /// Says why a channel's encryption settings cannot be used, or null when they can, which includes clear.
        /// </summary>
        internal static string EncryptionProblem(Codeplug.ChannelMode mode, string algorithm, string keyId)
        {
            string name = algorithm?.Trim().ToLowerInvariant();
            // Analog protection is the scrambler code.
            if (string.IsNullOrEmpty(name) || name == "none" || mode == Codeplug.ChannelMode.Analog)
                return null;
            if (mode == Codeplug.ChannelMode.DMR)
                return $"encryption '{algorithm}' is set, but encrypted DMR is not available in this console";
            if (mode == Codeplug.ChannelMode.P25 && name is not ("aes" or "aes256" or "des" or "arc4"))
                return $"unknown P25 encryption algorithm '{algorithm}': P25 supports none, aes, aes256, des, or arc4 encryption";
            if (mode == Codeplug.ChannelMode.NXDN && name is not ("ehr" or "scrambler" or "des" or "aes" or "aes256"))
                return $"unknown NXDN encryption algorithm '{algorithm}': NXDN supports none, ehr, scrambler, des, aes, or aes256";

            if (string.IsNullOrWhiteSpace(keyId))
                return $"encryption '{algorithm}' needs a key ID";
            Codeplug.Channel channel = new Codeplug.Channel { Mode = mode.ToString(), KeyId = keyId };
            if (channel.GetKeyId() == 0)
                return $"key ID '{keyId}' is not a valid non-zero hexadecimal key ID";
            return mode == Codeplug.ChannelMode.NXDN && channel.GetKeyId() > 63 ? "NXDN key IDs go from 1 to 3F" : null;
        }
    }
}
