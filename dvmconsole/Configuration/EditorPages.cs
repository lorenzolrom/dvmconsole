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
    /// Which settings each page of the codeplug editor has.
    /// </summary>
    internal static class EditorPages
    {
        /// <param name="editor">The editor.</param>
        /// <param name="chooseMembers">Opens Groups and Patches.</param>
        internal static List<EditorSection> Build(CodeplugEditor editor, Action chooseMembers) => editor.Page.Kind switch
        {
            EditorPageKind.System => System(editor, new[] { editor.Page.Id }),
            EditorPageKind.Group => Group(editor, new[] { editor.Page.Id }, chooseMembers),
            EditorPageKind.Tab => new List<EditorSection>(),
            _ => General(editor)
        };

        private static List<EditorSection> General(CodeplugEditor editor)
        {
            Guid[] none = Array.Empty<Guid>();
            string[] order = CodeplugDocument.Order.Root;
            return new List<EditorSection>
            {
                new()
                {
                    Title = "Get Started",
                    Rows =
                    {
                        new ButtonRow { Title = "Add the FNE system the console connects to.", Button = "Add FNE System", Press = () => editor.Add(EditorPageKind.System), When = () => editor.Draft.Systems.Count == 0 },
                        new ButtonRow { Title = "Add a tab, then put channels on it.", Button = "Add Tab", Press = () => editor.Add(EditorPageKind.Tab), When = () => editor.Draft.Zones.Count == 0 }
                    }
                },
                new() { Title = "Codeplug", Rows = { new NameRow(editor) } },
                new()
                {
                    Title = "Operation",
                    Rows =
                    {
                        // Left out of the file it is 180 seconds, not no limit.
                        new TextRow(editor, "transmitTimeoutSeconds", none, order)
                        {
                            Prompt = "180", Unit = "seconds; 0 is no limit", IsPlain = true,
                            Help = "The longest an individual or group PTT may stay keyed. Generated tones and patches aren't limited."
                        },
                        new FlagRow(editor, "patchSourceIdPassthrough", none, order) { Help = "Off: calls a patch forwards carry the console's radio ID." },
                        new FileRow(editor, "keyFile", none, order) { Prompt = "None", Help = "A KFDtool encrypted container (.ekc). The console asks for its password when it opens it." }
                    }
                },
                new()
                {
                    Rows =
                    {
                        new NoteRow
                        {
                            Text = "Card positions, region frames, patch members, custom tones and presets, volumes and recording choices are kept with this codeplug. " +
                                "Change them where you use them: on the tabs, in Groups & Patches, and in the Tones menu."
                        }
                    }
                }
            };
        }

        private static List<EditorSection> System(CodeplugEditor editor, Guid[] id)
        {
            string[] order = CodeplugDocument.Order.System;
            string Used()
            {
                string name = editor.Draft.Find(id[0])?.Mapping?.Text("name");
                int used = editor.Draft.Zones.SelectMany(CodeplugDocument.Channels).Count(channel => CodeplugDocument.SameName(channel.Mapping?.Text("system"), name));
                return $"{used} channel{(used == 1 ? string.Empty : "s")}";
            }
            return new List<EditorSection>
            {
                new()
                {
                    Rows =
                    {
                        new TextRow(editor, "name", id, order) { IsRequired = true, Change = name => editor.RenameSystem(id[0], name), Help = "What the console calls this system. Channels on it follow a new name." },
                        new ValueRow { Title = "Used By", Get = Used }
                    }
                },
                new()
                {
                    Title = "Connection",
                    Rows =
                    {
                        new TextRow(editor, "address", id, order) { IsRequired = true, Prompt = "Host name or IP address" },
                        new TextRow(editor, "port", id, order) { IsRequired = true, IsPlain = true },
                        new SecretRow(editor, "password", id, order) { IsRequired = true, Help = "The FNE's password." },
                        new FlagRow(editor, "encrypted", id, order) { Help = "Must match the FNE." },
                        new SecretRow(editor, "presharedKey", id, order) { Help = "For an encrypted connection: 64 hexadecimal characters." },
                        new SecretRow(editor, "kmfPresharedKey", id, order) { Help = "Only if the FNE encrypts its key responses (kmfEncKeyRequest): its kmfPresharedKey, 64 hexadecimal characters." }
                    }
                },
                new()
                {
                    Title = "Identity",
                    Rows =
                    {
                        new TextRow(editor, "peerId", id, order) { IsRequired = true, IsPlain = true, Help = "This console's peer ID on the FNE. Each console needs its own." },
                        new TextRow(editor, "identity", id, order) { IsRequired = true, Help = "The name the FNE shows for this console." },
                        new TextRow(editor, "rid", id, order) { IsRequired = true, Help = "What this console transmits as." },
                        new TextRow(editor, "nxdnRid", id, order) { Prompt = "Same as Radio ID", Help = "1 to 65535." }
                    }
                },
                new()
                {
                    Title = "Radio Aliases",
                    Rows =
                    {
                        new TextRow(editor, "aliasPath", id, order) { Prompt = "alias.yml", Help = "Names for radio IDs, in the codeplug's folder." },
                        new FlagRow(editor, "syncRadioAliases", id, order) { Help = "Get the alias list from the FNE after connecting." }
                    }
                }
            };
        }

        private static List<EditorSection> Group(CodeplugEditor editor, Guid[] id, Action chooseMembers)
        {
            string[] order = CodeplugDocument.Order.Group;
            return new List<EditorSection>
            {
                new()
                {
                    Rows =
                    {
                        new TextRow(editor, "name", id, order) { IsRequired = true, Help = "Its members keep their place when the name changes." },
                        new ChoiceRow(editor, "type", id, order, () => new EditorChoice[] { new("patch", "Patch"), new("multiselect", "Multi-Select") })
                        {
                            Help = "A patch forwards calls between its members. A multi-select group is keyed together."
                        }
                    }
                },
                new()
                {
                    Title = "Members",
                    Rows =
                    {
                        new ValueRow { Get = () => editor.Members(id[0]) is { Count: > 0 } members ? string.Join("\n", members) : "None yet" },
                        new ButtonRow { Button = "Choose in Groups & Patches...", Press = chooseMembers, When = () => editor.IsOpenInConsole },
                        new NoteRow { Text = "Members are chosen in Groups & Patches while the codeplug is open in the console.", When = () => !editor.IsOpenInConsole }
                    }
                }
            };
        }

        /// <summary>
        /// The tab's own settings, above its channels.
        /// </summary>
        internal static List<EditorRow> Tab(CodeplugEditor editor, Guid tab)
        {
            Guid[] id = { tab };
            string[] order = CodeplugDocument.Order.Zone;
            return new List<EditorRow>
            {
                new TextRow(editor, "name", id, order) { Title = "Tab Name", IsRequired = true, Help = "Its layout, frames and tones follow a new name." },
                new ColorRow(editor, "tabColor", id, order),
                new ColorRow(editor, "tabTextColor", id, order)
            };
        }

        /// <summary>
        /// Settings of the channels or web streams selected in the table.
        /// </summary>
        internal static List<EditorRow> Cards(CodeplugEditor editor)
        {
            Guid[] ids = editor.Cards.ToArray();
            return ids.Length == 0 ? new List<EditorRow>() : editor.ShowsStreams ? Streams(editor, ids) : Channels(editor, ids);
        }

        private static NoteRow AllOfThem(int count, string what) => new() { Text = $"{count} {what}: a change here is made to all of them.", When = () => count > 1 };

        private static List<EditorRow> Channels(CodeplugEditor editor, Guid[] ids)
        {
            string[] order = CodeplugDocument.Order.Channel;
            HashSet<Guid> set = ids.ToHashSet();
            bool one = ids.Length == 1;
            IEnumerable<YamlMapping> Records() => editor.CardsShown.Where(card => set.Contains(card.Id) && card.Mapping != null).Select(card => card.Mapping);
            // The mode they all have; null when they differ.
            string Mode() => Records().Select(CardItem.ModeOf).Distinct().ToList() is [string mode] ? mode : null;
            bool Encrypts() => Records().Any(channel => channel.Text("algo")?.Trim().ToLowerInvariant() is not (null or "" or "none"));

            IEnumerable<EditorChoice> Algorithms() => Mode() switch
            {
                "p25" => new EditorChoice[] { new("none", "None"), new("aes", "AES-256"), new("des", "DES-OFB"), new("arc4", "ADP (ARC4)") },
                "nxdn" => new EditorChoice[] { new("none", "None"), new("aes", "AES-256"), new("des", "DES"), new("ehr", "Scrambler") },
                _ => new EditorChoice[] { new("none", "None") }
            };
            return new List<EditorRow>
            {
                AllOfThem(ids.Length, "channels"),
                new TextRow(editor, "name", ids, order) { IsRequired = true, When = () => one, Help = "Its position, volume and patches follow a new name." },
                new ChoiceRow(editor, "system", ids, order, () => CodeplugEditor.Names(editor.Draft.Systems).Distinct().Select(name => new EditorChoice(name, name))),
                new TextRow(editor, "tgid", ids, order) { IsRequired = true, When = () => one },
                new ChoiceRow(editor, "mode", ids, order, () => new EditorChoice[] { new("p25", "P25"), new("dmr", "DMR"), new("nxdn", "NXDN"), new("analog", "Analog") }) { Standard = "p25" },
                new ChoiceRow(editor, "slot", ids, order, () => new EditorChoice[] { new("1", "1"), new("2", "2") }) { Standard = "1", IsPlain = true, When = () => Mode() == "dmr" },
                new TextRow(editor, "ran", ids, order) { Prompt = "0", IsPlain = true, When = () => Mode() == "nxdn" },
                new DividerRow(),
                new TextRow(editor, "scrambler_code", ids, order)
                {
                    Prompt = "0", IsPlain = true, When = () => Mode() == "analog", Help = "0 is off; 2 to 16 invert the audio. This is not secure encryption."
                },
                new ChoiceRow(editor, "algo", ids, order, Algorithms) { Standard = "none", When = () => Mode() is not (null or "analog") },
                new TextRow(editor, "keyId", ids, order) { Prompt = "Hexadecimal", When = () => Mode() is not (null or "analog") && Encrypts() },
                new FlagRow(editor, "selectable_encryption", ids, order) { Help = "Shows a switch on the card between encrypted (or scrambled) and clear." },
                new DividerRow(),
                new FlagRow(editor, "rx_only", ids, order) { Help = "Nothing can transmit on it: not PTT, patches, groups or tones." },
                new ChoiceRow(editor, "card_size", ids, order, () => new EditorChoice[] { new("small", "Small"), new("normal", "Normal"), new("large", "Large") }) { Standard = "normal" },
                new ColorRow(editor, "resourceColor", ids, order)
            };
        }

        private static List<EditorRow> Streams(CodeplugEditor editor, Guid[] ids)
        {
            string[] order = CodeplugDocument.Order.Stream;
            return new List<EditorRow>
            {
                AllOfThem(ids.Length, "web streams"),
                new TextRow(editor, "name", ids, order) { IsRequired = true, When = () => ids.Length == 1, Help = "Its position, volume and output follow a new name." },
                new TextRow(editor, "url", ids, order) { IsRequired = true, Prompt = "https://" },
                new TextRow(editor, "authUsername", ids, order) { Prompt = "None" },
                new SecretRow(editor, "authPassword", ids, order),
                new ColorRow(editor, "idleColor", ids, order)
            };
        }
    }
}
