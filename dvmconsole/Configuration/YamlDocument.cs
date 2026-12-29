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
using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace dvmconsole
{
    /// <summary>
    /// How a new single value is written.
    /// </summary>
    internal enum YamlStyle
    {
        /// <summary>In quotes.</summary>
        Text,
        /// <summary>Without quotes, for numbers and true or false.</summary>
        Plain
    }

    /// <summary>
    /// A value in a YAML file that can be changed and written back. Settings keep their order, comments and the way they
    /// were written, so only what is edited changes. <see cref="CodeplugLoader"/> still decides what is valid.
    /// </summary>
    internal abstract class YamlNode
    {
        /// <summary>
        /// Copies the value. Items keep their IDs, so a copy can stand for an earlier state of the same file.
        /// </summary>
        public abstract YamlNode Clone();
    }

    /// <summary>
    /// A single value exactly as written, with its quotes. An empty one is no value.
    /// </summary>
    internal sealed class YamlScalar : YamlNode
    {
        public string Raw { get; }

        public YamlScalar(string raw)
        {
            Raw = raw ?? string.Empty;
        }

        /// <summary>
        /// The value without its quotes, or null when there is none.
        /// </summary>
        public string Text
        {
            get
            {
                string raw = Raw.Trim();
                // These, unquoted, are what YamlDotNet reads as no value.
                if (raw is "" or "~" or "null" or "Null" or "NULL")
                    return null;
                if (raw[0] == '\'' && raw.Length > 1 && raw[^1] == '\'')
                    return raw[1..^1].Replace("''", "'");
                if (raw[0] == '"' && raw.Length > 1 && raw[^1] == '"' && !raw.Contains('\\'))
                    return raw[1..^1];
                return raw[0] == '"' ? ReadQuoted(raw) : raw;
            }
        }

        /// <summary>
        /// Puts a value in quotes.
        /// </summary>
        public static YamlScalar Quoted(string value)
        {
            StringBuilder text = new StringBuilder("\"");
            foreach (char c in value ?? string.Empty)
            {
                switch (c)
                {
                    case '\\': text.Append("\\\\"); break;
                    case '"': text.Append("\\\""); break;
                    case '\n': text.Append("\\n"); break;
                    case '\t': text.Append("\\t"); break;
                    // YAML would take these as line breaks.
                    case '\u0085' or '\u2028' or '\u2029': text.Append($"\\u{(int)c:X4}"); break;
                    default:
                        if (!char.IsControl(c))
                            text.Append(c);
                        break;
                }
            }
            return new YamlScalar(text.Append('"').ToString());
        }

        private static string ReadQuoted(string raw)
        {
            try
            {
                Parser parser = new Parser(new StringReader(raw));
                while (parser.MoveNext())
                {
                    if (parser.Current is Scalar scalar)
                        return scalar.Value;
                }
            }
            catch (Exception ex) when (ex is YamlException or InvalidOperationException)
            {
                // The loader reports it, with the line.
            }
            return raw;
        }

        public override YamlNode Clone() => this;
    }

    /// <summary>
    /// An item of a list.
    /// </summary>
    internal sealed class YamlItem
    {
        /// <summary>Stays with the item while it is renamed or moved, so its saved layout can follow it.</summary>
        public Guid Id { get; init; } = Guid.NewGuid();
        /// <summary>Comment lines ("# ...") and blank lines ("") above it.</summary>
        public List<string> Before { get; set; } = new();
        /// <summary>The comment after a single value.</summary>
        public string Comment { get; set; }
        public YamlNode Value { get; set; }
        /// <summary>Its settings, when it is a record.</summary>
        public YamlMapping Mapping => Value as YamlMapping;

        public YamlItem(YamlNode value)
        {
            Value = value;
        }

        public YamlItem Clone() => new YamlItem(Value.Clone()) { Id = Id, Before = Before.ToList(), Comment = Comment };
    }

    /// <summary>
    /// A list with the comments around its items.
    /// </summary>
    internal sealed class YamlList : YamlNode
    {
        /// <summary>Comments between "key:" and the first item. They describe the list, not that item.</summary>
        public List<string> Head { get; set; } = new();
        public List<YamlItem> Items { get; set; } = new();
        public List<string> After { get; set; } = new();

        public override YamlNode Clone() => new YamlList
        {
            Head = Head.ToList(),
            Items = Items.Select(item => item.Clone()).ToList(),
            After = After.ToList()
        };
    }

    /// <summary>
    /// One named setting.
    /// </summary>
    internal sealed class YamlEntry
    {
        public string Key { get; init; }
        public List<string> Before { get; set; } = new();
        public string Comment { get; set; }
        public YamlNode Value { get; set; }

        public YamlEntry Clone() => new YamlEntry { Key = Key, Before = Before.ToList(), Comment = Comment, Value = Value.Clone() };
    }

    /// <summary>
    /// A set of named settings.
    /// </summary>
    internal sealed class YamlMapping : YamlNode
    {
        public List<YamlEntry> Entries { get; set; } = new();
        /// <summary>Comments below the last setting.</summary>
        public List<string> After { get; set; } = new();

        public YamlNode this[string key] => Find(key)?.Value;

        public YamlEntry Find(string key) => Entries.Find(entry => entry.Key == key);

        public override YamlNode Clone() => new YamlMapping
        {
            Entries = Entries.Select(entry => entry.Clone()).ToList(),
            After = After.ToList()
        };

        /// <summary>
        /// A single value without its quotes; null when the setting is missing, has no value, or is not a single value.
        /// </summary>
        public string Text(string key) => (this[key] as YamlScalar)?.Text;

        /// <summary>
        /// Sets a single value. Null removes the setting and its comment. A value that is already there keeps the way it
        /// is written.
        /// </summary>
        /// <param name="key">Setting name.</param>
        /// <param name="value">New value, or null.</param>
        /// <param name="style">How a new value is written.</param>
        /// <param name="order">Usual order of the settings here, which decides where a new one goes.</param>
        public void Set(string key, string value, YamlStyle style = YamlStyle.Text, string[] order = null)
        {
            if (value == null)
                Remove(key);
            else if (Text(key) != value)
                Put(key, style == YamlStyle.Text ? YamlScalar.Quoted(value) : new YamlScalar(value), order);
        }

        /// <summary>
        /// Sets a value of any kind.
        /// </summary>
        public void Put(string key, YamlNode value, string[] order = null)
        {
            if (Find(key) is YamlEntry existing)
            {
                existing.Value = value;
                return;
            }

            int place = order == null ? -1 : Array.IndexOf(order, key);
            int at = place < 0 ? Entries.Count
                : Entries.FindLastIndex(entry => Array.IndexOf(order, entry.Key) is int other && other >= 0 && other < place) + 1;
            Entries.Insert(at, new YamlEntry { Key = key, Value = value });
        }

        /// <summary>
        /// Removes a setting.
        /// </summary>
        /// <param name="key">Setting name.</param>
        /// <param name="keepComments">Leave the comments above it on what follows. A file's opening notice is above its
        /// first setting.</param>
        public void Remove(string key, bool keepComments = false)
        {
            int index = Entries.FindIndex(entry => entry.Key == key);
            if (index < 0)
                return;
            List<string> comments = Entries[index].Before;
            Entries.RemoveAt(index);
            if (keepComments)
                (index < Entries.Count ? Entries[index].Before : After).InsertRange(0, comments);
        }

        /// <summary>
        /// The items of a list setting; none when it is missing or empty.
        /// </summary>
        public IReadOnlyList<YamlItem> Items(string key) => (this[key] as YamlList)?.Items ?? (IReadOnlyList<YamlItem>)Array.Empty<YamlItem>();

        /// <summary>
        /// The items of a list setting to change, adding the setting when it is missing.
        /// </summary>
        public List<YamlItem> EditItems(string key, string[] order = null)
        {
            if (this[key] is not YamlList list)
                Put(key, list = new YamlList(), order);
            return list.Items;
        }

        /// <summary>
        /// Reads a file whose top level is named settings.
        /// </summary>
        /// <exception cref="InvalidDataException">The file is not laid out in a way that can be edited.</exception>
        public static YamlMapping Parse(string yaml)
        {
            try
            {
                return new YamlReader(yaml).ReadRoot();
            }
            catch (InvalidDataException)
            {
                // Laid out in a way the reader does not keep, such as values over several lines. YamlDotNet still
                // understands it, without the comments.
                return YamlEvents.Read(yaml) as YamlMapping
                    ?? throw new InvalidDataException("Line 1: the top level must be named settings.");
            }
        }

        /// <summary>
        /// Reads the file again from what YamlDotNet makes of it, which keeps every value but no comments.
        /// </summary>
        public static YamlMapping ParseValues(string yaml) => YamlEvents.Read(yaml) as YamlMapping;

        /// <summary>
        /// Writes the file.
        /// </summary>
        public string ToYaml() => string.Join("\n", YamlWriter.Lines(this, 0)) + "\n";
    }

    /// <summary>
    /// Turns YamlDotNet's events into values. It knows all of YAML but passes over comments.
    /// </summary>
    internal static class YamlEvents
    {
        /// <exception cref="InvalidDataException">The text is not valid YAML.</exception>
        public static YamlNode Read(string yaml)
        {
            try
            {
                Parser parser = new Parser(new StringReader(yaml));
                parser.Consume<StreamStart>();
                if (parser.Accept<StreamEnd>(out _))
                    return new YamlMapping();
                parser.Consume<DocumentStart>();
                return Read(parser, new Dictionary<string, YamlNode>());
            }
            catch (YamlException ex)
            {
                throw new InvalidDataException($"Line {ex.Start.Line}: the YAML is not valid here.", ex);
            }
            catch (InvalidOperationException ex)
            {
                throw new InvalidDataException("The YAML is not valid. Check that every quote and bracket is closed.", ex);
            }
        }

        private static YamlNode Read(Parser parser, Dictionary<string, YamlNode> anchors)
        {
            NodeEvent start = parser.Peek<NodeEvent>();
            YamlNode node = null;
            if (parser.TryConsume(out AnchorAlias alias))
            {
                return anchors.TryGetValue(alias.Value.Value, out YamlNode shared) ? CodeplugDocument.CopyValue(shared)
                    : throw new InvalidDataException($"Line {alias.Start.Line}: '*{alias.Value}' is not set above.");
            }
            if (parser.TryConsume(out Scalar scalar))
            {
                node = scalar.Style == ScalarStyle.Plain && !scalar.Value.Contains('\n')
                    ? new YamlScalar(scalar.Value) : YamlScalar.Quoted(scalar.Value);
            }
            else if (parser.TryConsume<SequenceStart>(out _))
            {
                YamlList list = new YamlList();
                while (!parser.TryConsume<SequenceEnd>(out _))
                    list.Items.Add(new YamlItem(Read(parser, anchors)));
                node = list;
            }
            else
            {
                parser.Consume<MappingStart>();
                YamlMapping mapping = new YamlMapping();
                while (!parser.TryConsume<MappingEnd>(out _))
                {
                    string key = (Read(parser, anchors) as YamlScalar)?.Text ?? string.Empty;
                    // The last value of a repeated setting counts, as in CodeplugLoader.
                    mapping.Put(key, Read(parser, anchors));
                }
                node = mapping;
            }
            if (start != null && !start.Anchor.IsEmpty)
                anchors[start.Anchor.Value] = node;
            return node;
        }

        private static T Peek<T>(this Parser parser) where T : ParsingEvent => parser.Accept(out T next) ? next : null;
    }

    /// <summary>
    /// Reads what codeplugs are written with: named settings and lists by indentation, one value to a line.
    /// </summary>
    internal sealed class YamlReader
    {
        private sealed class Line
        {
            public int Indent;
            public string Text;
            public int Number;
            public List<(int Indent, string Text)> Before;
            public string Comment;
        }

        private readonly List<Line> lines = new();
        private readonly List<string> footer;
        private int at;

        public YamlReader(string yaml)
        {
            List<(int Indent, string Text)> pending = new();
            string[] source = yaml.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < source.Length; i++)
            {
                string raw = source[i];
                int indent = raw.Length - raw.TrimStart(' ').Length;
                int end = CommentStart(raw);
                string text = raw[..end].Trim(), comment = raw[end..].Trim();
                if (text is "---" or "...")
                {
                    if (lines.Count > 0)
                        throw new InvalidDataException($"Line {i + 1}: only one document can be edited.");
                    continue;
                }
                if (text.Length == 0)
                {
                    pending.Add((indent, comment));
                    continue;
                }
                if (raw[indent] == '\t')
                    throw new InvalidDataException($"Line {i + 1}: tabs are not allowed for indentation.");
                lines.Add(new Line { Indent = indent, Text = text, Number = i + 1, Before = pending, Comment = comment.Length == 0 ? null : comment });
                pending = new();
            }
            while (pending.Count > 0 && pending[^1].Text.Length == 0)
                pending.RemoveAt(pending.Count - 1);
            footer = pending.Select(line => line.Text).ToList();
        }

        public YamlMapping ReadRoot()
        {
            if (lines.Count == 0)
                return new YamlMapping { After = footer };
            YamlMapping root = ReadMapping(lines[0].Indent);
            if (at < lines.Count)
                throw Error("unexpected indentation.");
            root.After.AddRange(footer);
            return root;
        }

        private InvalidDataException Error(string message) =>
            new InvalidDataException($"Line {lines[Math.Min(at, lines.Count - 1)].Number}: {message}");

        /// <summary>
        /// Finds where a line's comment begins; its length when there is none. A quote only opens at the start of a value,
        /// so the one in "Bob's" is part of the text.
        /// </summary>
        internal static int CommentStart(string line)
        {
            char quote = '\0';
            bool atStart = true;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (quote != '\0')
                {
                    if (c == '\\' && quote == '"')
                        i++;
                    else if (c == quote)
                        quote = '\0';
                    continue;
                }
                bool spaceAfter = i + 1 == line.Length || line[i + 1] is ' ' or '\t';
                if (c == '#' && (i == 0 || line[i - 1] is ' ' or '\t'))
                    return i;
                if (c is ' ' or '\t')
                    continue;
                if (atStart && c is '"' or '\'' && atStart)
                    quote = c;
                else
                    atStart = c is '[' or '{' or ',' || spaceAfter && (c == ':' || c == '-' && atStart);
            }
            return line.Length;
        }

        private static bool IsItem(string text) => text == "-" || text.StartsWith("- ", StringComparison.Ordinal);

        /// <summary>
        /// Splits "key: value" or "key:".
        /// </summary>
        internal static bool TrySplitKey(string text, out string key, out string rest)
        {
            key = rest = null;
            if (text.Length == 0 || text[0] is '[' or '{')
                return false;
            int from = 0;
            if (text[0] is '"' or '\'')
            {
                from = text.IndexOf(text[0], 1);
                if (from < 0)
                    return false;
            }
            for (int i = from; i < text.Length; i++)
            {
                if (text[i] != ':' || i + 1 < text.Length && text[i + 1] != ' ')
                    continue;
                key = text[..i].Trim();
                if (key.Length > 1 && key[0] is '"' or '\'')
                    key = new YamlScalar(key).Text;
                rest = text[(i + 1)..].Trim();
                return !string.IsNullOrEmpty(key);
            }
            return false;
        }

        /// <summary>
        /// Reads the value that begins on the current line, inside the setting or item above it.
        /// </summary>
        private YamlNode ReadNode()
        {
            Line line = lines[at];
            if (IsItem(line.Text))
                return ReadList(line.Indent);
            if (TrySplitKey(line.Text, out _, out _))
                return ReadMapping(line.Indent);
            throw Error("a value on its own line cannot be edited.");
        }

        /// <summary>
        /// Reads a value written after "key:" or "-".
        /// </summary>
        private YamlNode ReadValue(string raw)
        {
            if (raw.Length == 0)
                return new YamlScalar(raw);
            switch (raw[0])
            {
                case '[' or '{':
                    return YamlEvents.Read(raw);
                case '"' or '\'':
                    int end = 1;
                    while (end < raw.Length && raw[end] != raw[0])
                        end += raw[0] == '"' && raw[end] == '\\' ? 2 : 1;
                    // '' inside single quotes is one quote.
                    if (raw[0] == '\'' ? raw.Length < 2 || raw.Count(c => c == '\'') % 2 != 0 || raw[^1] != '\'' : end != raw.Length - 1)
                        throw Error("the value is not on one line.");
                    break;
                case '|' or '>' or '&' or '*' or '!' or '%' or '@' or '`':
                    throw Error("the value is written in a way that cannot be edited.");
            }
            return new YamlScalar(raw);
        }

        private YamlMapping ReadMapping(int indent)
        {
            YamlMapping mapping = new YamlMapping();
            while (at < lines.Count && lines[at].Indent == indent && !IsItem(lines[at].Text))
            {
                Line line = lines[at];
                if (!TrySplitKey(line.Text, out string key, out string rest))
                    throw Error("expected 'key: value'.");
                at++;
                YamlEntry entry = new YamlEntry { Key = key, Before = line.Before.Select(before => before.Text).ToList(), Comment = line.Comment };
                bool below = rest.Length == 0 && at < lines.Count &&
                    (lines[at].Indent > indent || lines[at].Indent == indent && IsItem(lines[at].Text));
                entry.Value = below ? ReadNode() : ReadValue(rest);

                // The last value of a repeated setting counts, as in CodeplugLoader.
                if (mapping.Find(key) is YamlEntry earlier)
                    earlier.Value = entry.Value;
                else
                    mapping.Entries.Add(entry);
            }
            if (at < lines.Count && lines[at].Indent > indent)
                throw Error("unexpected indentation.");
            mapping.After = TakeTrailing(indent);
            return mapping;
        }

        private YamlList ReadList(int indent)
        {
            YamlList list = new YamlList();
            while (at < lines.Count && lines[at].Indent == indent && IsItem(lines[at].Text))
            {
                Line line = lines[at];
                List<string> before = line.Before.Select(comment => comment.Text).ToList();
                string rest = line.Text[1..].Trim();
                YamlItem item = new YamlItem(new YamlScalar(string.Empty));
                if (list.Items.Count == 0)
                    list.Head = before;
                else
                    item.Before = before;

                if (rest.Length == 0)
                {
                    at++;
                    if (at < lines.Count && lines[at].Indent > indent)
                        item.Value = ReadNode();
                }
                else if (IsItem(rest) || TrySplitKey(rest, out _, out _))
                {
                    // "- key: value" starts the item's settings at the column of "key".
                    lines[at] = new Line
                    {
                        Indent = indent + line.Text.Length - rest.Length,
                        Text = rest,
                        Number = line.Number,
                        Before = new(),
                        Comment = line.Comment
                    };
                    item.Value = ReadNode();
                }
                else
                {
                    item.Value = ReadValue(rest);
                    item.Comment = line.Comment;
                    at++;
                }
                list.Items.Add(item);
            }
            if (at < lines.Count && lines[at].Indent > indent)
                throw Error("unexpected indentation.");
            list.After = TakeTrailing(indent);
            return list;
        }

        /// <summary>
        /// Comments right under a block, with no blank line between and at least as far in, belong to it, such as a
        /// setting that is commented out at its end. The rest are about what follows.
        /// </summary>
        private List<string> TakeTrailing(int indent)
        {
            if (at >= lines.Count || lines[at].Indent >= indent)
                return new();
            List<string> mine = lines[at].Before.TakeWhile(line => line.Text.Length > 0 && line.Indent >= indent).Select(line => line.Text).ToList();
            lines[at].Before.RemoveRange(0, mine.Count);
            return mine;
        }
    }

    /// <summary>
    /// Writes values with two spaces to a level.
    /// </summary>
    internal static class YamlWriter
    {
        private static readonly Regex PLAIN_KEY = new(@"^[A-Za-z_][A-Za-z0-9_ .\-]*$", RegexOptions.CultureInvariant);

        private static string Pad(int indent) => new string(' ', indent);

        private static IEnumerable<string> Comments(IEnumerable<string> comments, int indent) =>
            comments.Select(comment => comment.Length == 0 ? string.Empty : Pad(indent) + comment);

        public static List<string> Lines(YamlMapping mapping, int indent)
        {
            List<string> lines = new List<string>();
            foreach (YamlEntry entry in mapping.Entries)
            {
                lines.AddRange(Comments(entry.Before, indent));
                string key = PLAIN_KEY.IsMatch(entry.Key) ? entry.Key : YamlScalar.Quoted(entry.Key).Raw;
                AddValue(lines, $"{Pad(indent)}{key}:", entry.Value, entry.Comment, indent);
            }
            lines.AddRange(Comments(mapping.After, indent));
            return lines;
        }

        /// <summary>
        /// Adds <paramref name="lead"/> ("key:" or "-") and its value, on the same line or below it.
        /// </summary>
        private static void AddValue(List<string> lines, string lead, YamlNode value, string comment, int indent)
        {
            string end = comment == null ? string.Empty : " " + comment;
            switch (value)
            {
                case YamlScalar scalar:
                    lines.Add(lead + (scalar.Raw.Length == 0 ? string.Empty : " " + scalar.Raw) + end);
                    break;
                case YamlMapping mapping when mapping.Entries.Count == 0:
                    lines.Add(lead + " {}" + end);
                    lines.AddRange(Comments(mapping.After, indent + 2));
                    break;
                case YamlMapping mapping:
                    lines.Add(lead + end);
                    lines.AddRange(Lines(mapping, indent + 2));
                    break;
                case YamlList list:
                    lines.Add(lead + (list.Items.Count == 0 ? " []" : string.Empty) + end);
                    lines.AddRange(Comments(list.Head, indent + 2));
                    foreach (YamlItem item in list.Items)
                        AddItem(lines, item, indent + 2);
                    lines.AddRange(Comments(list.After, indent + 2));
                    break;
            }
        }

        private static void AddItem(List<string> lines, YamlItem item, int indent)
        {
            lines.AddRange(Comments(item.Before, indent));
            if (item.Value is not YamlMapping { Entries.Count: > 0 } mapping)
            {
                AddValue(lines, Pad(indent) + "-", item.Value, item.Comment, indent);
                return;
            }

            // The first setting shares the dash's line, so its own comments go above the dash.
            lines.AddRange(Comments(mapping.Entries[0].Before, indent));
            YamlMapping body = new YamlMapping { Entries = mapping.Entries.ToList(), After = mapping.After };
            body.Entries[0] = new YamlEntry { Key = mapping.Entries[0].Key, Comment = mapping.Entries[0].Comment, Value = mapping.Entries[0].Value };
            int first = lines.Count;
            lines.AddRange(Lines(body, indent + 2));
            lines[first] = $"{Pad(indent)}- {lines[first][(indent + 2)..]}";
        }
    }
}
