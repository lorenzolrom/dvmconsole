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

using System.IO;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace dvmconsole
{
    /// <summary>
    /// Reads and checks a codeplug without touching the one in use.
    /// </summary>
    internal static class CodeplugLoader
    {
        public const int MAX_SYSTEM_NAME_LEN = 10;
        public const int MAX_CHANNEL_NAME_LEN = 21;

        private static readonly Regex SETTING_LINE = new(@"^\s*(?:-\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*:", RegexOptions.CultureInvariant);
        private static readonly Regex NAME_LINE = new(@"^\s*(?:-\s+)?name\s*:\s*(.+?)\s*(?:#.*)?$", RegexOptions.CultureInvariant);

        /// <summary>
        /// Loads a codeplug. Problems that do not prevent using it are listed in its <see cref="Codeplug.LoadWarnings"/>,
        /// naming the zone and channel.
        /// </summary>
        /// <param name="filePath">Codeplug path.</param>
        /// <returns>The normalized codeplug.</returns>
        /// <exception cref="InvalidDataException">The file cannot be used at all.</exception>
        public static Codeplug Load(string filePath)
        {
            string yaml;
            try
            {
                filePath = Path.GetFullPath(filePath);
                yaml = File.ReadAllText(filePath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                throw new InvalidDataException($"The file could not be read: {ex.Message}");
            }

            Codeplug codeplug = Parse(yaml);
            codeplug.SourcePath = filePath;
            codeplug.LoadWarnings.AddRange(Normalize(codeplug));
            return codeplug;
        }

        internal static Codeplug Parse(string yaml)
        {
            Codeplug codeplug;
            string repeated = null;
            try
            {
                codeplug = Deserialize(yaml, rejectRepeated: true);
            }
            catch (YamlException strict)
            {
                try
                {
                    // Earlier versions used the last value of a repeated setting, so it must not stop the file from loading.
                    codeplug = Deserialize(yaml, rejectRepeated: false);
                }
                catch (YamlException ex)
                {
                    throw new InvalidDataException(DescribeYamlError(yaml, ex));
                }
                repeated = $"{LocateYamlError(yaml, strict)}: this is set more than once. The last value is used.";
            }
            catch (InvalidOperationException)
            {
                // The parser gives up without a line when a bracket or quote is never closed.
                throw new InvalidDataException("The YAML is not valid. Check that every quote and bracket is closed.");
            }

            if (codeplug == null || codeplug.Systems == null && codeplug.Zones == null)
                throw new InvalidDataException("The file has no systems and no zones, so it is not a console codeplug.");
            if (repeated != null)
                codeplug.LoadWarnings.Add(repeated);
            return codeplug;
        }

        private static Codeplug Deserialize(string yaml, bool rejectRepeated)
        {
            DeserializerBuilder builder = new DeserializerBuilder()
                .WithNamingConvention(CamelCaseNamingConvention.Instance)
                .IgnoreUnmatchedProperties();
            if (rejectRepeated)
                builder.WithDuplicateKeyChecking();
            return builder.Build().Deserialize<Codeplug>(yaml);
        }

        /// <summary>
        /// Names the line, setting, and item an error is in. The value is left out because it may be a password or key.
        /// </summary>
        private static string LocateYamlError(string yaml, YamlException error)
        {
            string[] lines = yaml.Split('\n');
            int index = Math.Clamp((int)error.Start.Line - 1, 0, lines.Length - 1);
            string setting = SETTING_LINE.Match(lines[index]) is { Success: true } match ? match.Groups[1].Value : null;

            string item = null;
            int indent = IndentOf(lines[index]);
            for (int i = index; i >= 0 && item == null; i--)
            {
                if (string.IsNullOrWhiteSpace(lines[i]) || IndentOf(lines[i]) > indent)
                    continue;
                if (NAME_LINE.Match(lines[i]) is { Success: true } name)
                    item = name.Groups[1].Value.Trim('"', '\'');
                indent = Math.Min(indent, IndentOf(lines[i]));
            }

            return $"Line {index + 1}" +
                (setting == null ? string.Empty : $", setting '{setting}'") +
                (item == null ? string.Empty : $" in '{item}'");
        }

        private static string DescribeYamlError(string yaml, YamlException error)
        {
            // Only a range check of ours is safe to repeat; a parser message can quote the value.
            string reason = error.InnerException is ArgumentOutOfRangeException range
                ? range.Message.Split('\n')[0].Split(" (Parameter")[0]
                : error.InnerException is FormatException or OverflowException or InvalidCastException
                    ? "the value is not the kind of value this setting takes."
                    : "the YAML is not valid here. Check the indentation, quotes, and colons on this line and the one before it.";
            return $"{LocateYamlError(yaml, error)}: {reason}";
        }

        private static int IndentOf(string line)
        {
            // "- name:" starts an item whose other settings line up with "name".
            int indent = line.Length - line.TrimStart(' ').Length;
            return line.TrimStart(' ').StartsWith("- ", StringComparison.Ordinal) ? indent + 2 : indent;
        }

        /// <summary>
        /// Applies the console's limits and defaults and reports settings that need correcting.
        /// </summary>
        internal static List<string> Normalize(Codeplug codeplug)
        {
            List<string> problems = new List<string>();
            codeplug.NormalizeGroups();
            codeplug.Systems = (codeplug.Systems ?? new List<Codeplug.System>()).Where(system => system != null).ToList();
            codeplug.Zones = (codeplug.Zones ?? new List<Codeplug.Zone>()).Where(zone => zone != null).ToList();

            Dictionary<string, string> renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> systemNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < codeplug.Systems.Count; i++)
            {
                Codeplug.System system = codeplug.Systems[i];
                if (string.IsNullOrWhiteSpace(system.Name))
                    throw new InvalidDataException($"System {i + 1} has no 'name'.");

                string original = system.Name;
                if (system.Name.Length > MAX_SYSTEM_NAME_LEN)
                {
                    system.Name = system.Name.Substring(0, MAX_SYSTEM_NAME_LEN);
                    renamed[original] = system.Name;
                    Log.WriteLine($"{original} SYSTEM NAME was greater then {MAX_SYSTEM_NAME_LEN} characters, truncated {system.Name}");
                }
                if (!systemNames.Add(system.Name.Trim()))
                    problems.Add($"System '{original}': another system is also called '{system.Name}' (names are cut to {MAX_SYSTEM_NAME_LEN} characters). Only one of them can be used.");
                if (string.IsNullOrWhiteSpace(system.Address))
                    problems.Add($"System '{system.Name}': 'address' is missing.");
                if (system.Port is < 1 or > 65535)
                    problems.Add($"System '{system.Name}': 'port' must be from 1 to 65535.");
                if (!string.IsNullOrWhiteSpace(system.KmfPresharedKey) &&
                    (system.KmfPresharedKey.Length != 64 || !system.KmfPresharedKey.All(Uri.IsHexDigit)))
                    throw new InvalidDataException($"System '{system.Name}': 'kmfPresharedKey' must be 64 hexadecimal characters.");
                if (!uint.TryParse(system.Rid, out uint rid) || rid is 0 or > 0xFFFFFF)
                    problems.Add($"System '{system.Name}': 'rid' must be a number from 1 to 16777215.");
            }

            for (int i = 0; i < codeplug.Zones.Count; i++)
            {
                Codeplug.Zone zone = codeplug.Zones[i];
                string zoneName = string.IsNullOrWhiteSpace(zone.Name) ? $"Zone {i + 1}" : $"Zone '{zone.Name}'";
                if (string.IsNullOrWhiteSpace(zone.Name))
                    problems.Add($"{zoneName} has no 'name'.");

                zone.Channels = (zone.Channels ?? new List<Codeplug.Channel>()).Where(channel => channel != null).ToList();
                for (int n = 0; n < zone.Channels.Count; n++)
                    NormalizeChannel(zone.Channels[n], zoneName, n + 1, renamed, systemNames, problems);

                foreach (Codeplug.WebStream stream in zone.WebStreams ?? new List<Codeplug.WebStream>())
                {
                    if (string.IsNullOrWhiteSpace(stream?.Name))
                        problems.Add($"{zoneName} has a web stream missing a name.");
                    else if (string.IsNullOrWhiteSpace(stream.Url))
                        problems.Add($"{zoneName}, web stream '{stream.Name}': 'url' is missing.");
                }
                zone.WebStreams = zone.WebStreams?.Where(stream => stream != null).ToList();
            }

            foreach (Codeplug.Group group in codeplug.Groups)
            {
                if (string.IsNullOrWhiteSpace(group.Name))
                    problems.Add("A group is missing a name.");
                if (!group.IsPatchGroup() && !group.IsMultiselectGroup())
                    problems.Add($"Group '{group.Name}': 'type' is '{group.Type}'. Expected 'patch' or 'multiselect'.");
            }
            return problems;
        }

        private static void NormalizeChannel(Codeplug.Channel channel, string zoneName, int number,
            Dictionary<string, string> renamedSystems, HashSet<string> systemNames, List<string> problems)
        {
            string where = $"{zoneName}, channel " + (string.IsNullOrWhiteSpace(channel.Name) ? number.ToString() : $"'{channel.Name}'");
            if (string.IsNullOrWhiteSpace(channel.Name))
            {
                problems.Add($"{where}: 'name' is missing.");
                channel.Name = string.IsNullOrWhiteSpace(channel.Tgid) ? $"Channel {number}" : $"TG {channel.Tgid.Trim()}";
            }

            channel.System = channel.System?.Trim() ?? string.Empty;
            // System names may have been cut above, so follow the rename.
            if (renamedSystems.TryGetValue(channel.System, out string systemName))
                channel.System = systemName;
            if (channel.System.Length == 0)
                problems.Add($"{where}: 'system' is missing.");
            else if (!systemNames.Contains(channel.System))
                problems.Add($"{where}: 'system' is '{channel.System}', which is not one of the systems in this file.");

            if (!uint.TryParse(channel.Tgid?.Trim(), out uint tgid) || tgid is 0 or > 0xFFFFFF)
                problems.Add($"{where}: 'tgid' must be a number from 1 to 16777215.");

            if (string.IsNullOrWhiteSpace(channel.Mode))
                channel.Mode = "p25";
            channel.Mode = channel.Mode.Trim();
            // Enum parsing also accepts bare numbers, which are not valid mode names.
            if (!Enum.TryParse(channel.Mode, ignoreCase: true, out Codeplug.ChannelMode mode) || !Enum.IsDefined(mode) || char.IsDigit(channel.Mode[0]))
            {
                problems.Add($"{where}: 'mode' is '{channel.Mode}'. Expected p25, dmr, nxdn, or analog. It is receive-only until corrected.");
                // Falling back to P25 would transmit in a mode nobody chose.
                channel.Mode = "p25";
                channel.RxOnly = true;
                mode = Codeplug.ChannelMode.P25;
            }

            if (mode == Codeplug.ChannelMode.DMR && channel.Slot is < 1 or > 2)
                problems.Add($"{where}: 'slot' is {channel.Slot}. Expected 1 or 2; slot 1 is used.");
            if (channel.Slot is < 1 or > 2)
                channel.Slot = 1;

            try { channel.GetKeyId(); }
            catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is ArgumentException)
            {
                problems.Add($"{where}: 'keyId' must be a hexadecimal number up to FFFF.");
                channel.KeyId = null;
            }
            if (!channel.ValidateP25EncryptionConfig(out string encryptionError))
                problems.Add($"{where}: {encryptionError} TX is blocked until corrected.");

            if (channel.Name.Length > MAX_CHANNEL_NAME_LEN)
            {
                string original = channel.Name;
                channel.Name = channel.Name.Substring(0, MAX_CHANNEL_NAME_LEN);
                Log.WriteLine($"{original} CHANNEL NAME was greater then {MAX_CHANNEL_NAME_LEN} characters, truncated {channel.Name}");
            }
        }
    }
}
