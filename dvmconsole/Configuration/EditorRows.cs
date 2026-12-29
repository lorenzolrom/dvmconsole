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

using System.ComponentModel;
using System.Text.RegularExpressions;

namespace dvmconsole
{
    /// <summary>
    /// Tells the window when what it shows is not the same any more.
    /// </summary>
    internal abstract class EditorItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        protected void Set<T>(ref T field, T value, string name)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
                return;
            field = value;
            Raise(name);
        }
    }

    /*
    ** Rows of a page
    */

    /// <summary>
    /// One row of a page: a label with something beside it.
    /// </summary>
    internal class EditorRow : EditorItem
    {
        public string Title { get; init; } = string.Empty;
        public string Help { get; init; }

        /// <summary>When the row is there; null for always.</summary>
        public Func<bool> When { get; init; }
        public bool IsVisible => When?.Invoke() ?? true;

        /// <summary>What is wrong with it, shown below; null for nothing.</summary>
        public string Problem { get; protected set; }
        public bool IsError { get; protected set; }

        /// <summary>Reads the draft again.</summary>
        internal virtual void Refresh() => Raise(null);
    }

    /// <summary>Text across the whole page.</summary>
    internal sealed class NoteRow : EditorRow
    {
        public string Text { get; init; }
    }

    /// <summary>A line between two parts of the settings beside a table.</summary>
    internal sealed class DividerRow : EditorRow
    {
    }

    /// <summary>A label with plain text.</summary>
    internal sealed class ValueRow : EditorRow
    {
        public Func<string> Get { get; init; }
        public string Value => Get();
    }

    /// <summary>A button, with what it is for before it.</summary>
    internal sealed class ButtonRow : EditorRow
    {
        public string Button { get; init; }
        public Action Press { get; init; }
    }

    /// <summary>The codeplug's own name, which isn't in the file and changes at once.</summary>
    internal sealed class NameRow : EditorRow
    {
        private readonly CodeplugEditor editor;
        private string shown, text;

        public NameRow(CodeplugEditor editor)
        {
            this.editor = editor;
            Title = "Name";
            shown = text = editor.Entry?.Name ?? string.Empty;
        }

        public string Text
        {
            get => text;
            set
            {
                text = value ?? string.Empty;
                Raise(nameof(Text));
                Raise(nameof(CanRename));
            }
        }

        public bool CanRename => editor.Entry != null && text.Trim().Length > 0 && text != editor.Entry.Name;

        internal void Rename() => editor.Rename(text);

        internal override void Refresh()
        {
            string name = editor.Entry?.Name ?? string.Empty;
            if (name != shown)
                shown = text = name;
            base.Refresh();
        }
    }

    /// <summary>
    /// One setting of one or more records, or of the codeplug itself. With several records it shows a value only when
    /// they agree, and changing it sets it for all of them.
    /// </summary>
    internal abstract class SettingRow : EditorRow
    {
        private static readonly Regex PLAIN = new(@"^(\d+|true|false)$", RegexOptions.CultureInvariant);

        protected readonly CodeplugEditor editor;
        private readonly string key;
        private readonly IReadOnlyCollection<Guid> ids;
        private readonly string[] order;
        private readonly string undoKey;

        /// <param name="editor">The editor.</param>
        /// <param name="key">Setting name.</param>
        /// <param name="ids">The records; none for the codeplug itself.</param>
        /// <param name="order">Usual order of the settings there.</param>
        protected SettingRow(CodeplugEditor editor, string key, IReadOnlyCollection<Guid> ids, string[] order)
        {
            this.editor = editor;
            this.key = key;
            this.ids = ids;
            this.order = order;
            undoKey = key + "." + string.Join(",", ids.OrderBy(id => id));
            Title = CodeplugChecker.Label(key);
        }

        /// <summary>Whether a number or switch is written without quotes.</summary>
        public bool IsPlain { get; init; }
        /// <summary>What a missing setting means.</summary>
        public string Standard { get; init; } = string.Empty;
        /// <summary>The file has to have it, so an empty value stays in it.</summary>
        public bool IsRequired { get; init; }
        /// <summary>Changes it another way; null to set the setting.</summary>
        public Action<string> Change { get; init; }

        private IEnumerable<YamlMapping> Records(CodeplugDocument document) => ids.Count == 0 ? new[] { document.Root }
            : document.Records().Where(entry => ids.Contains(entry.Record.Id) && entry.Record.Mapping != null).Select(entry => entry.Record.Mapping);

        protected List<string> Values { get; private set; } = new();

        /// <summary>Whether the records differ.</summary>
        public virtual bool IsMixed => Values.Count > 1;

        protected string Value
        {
            get => Values.Count == 1 ? Values[0] : string.Empty;
            set
            {
                string text = value ?? string.Empty;
                if (Change != null)
                {
                    Change(text);
                    return;
                }
                editor.Change(undoKey, document =>
                {
                    foreach (YamlMapping record in Records(document))
                    {
                        // The standard value isn't written into a file that leaves the setting out.
                        if (record.Text(key) != null || text != Standard)
                            record.Set(key, text.Length == 0 && !IsRequired ? null : text, IsPlain && PLAIN.IsMatch(text) ? YamlStyle.Plain : YamlStyle.Text, order);
                    }
                });
            }
        }

        internal override void Refresh()
        {
            Values = Records(editor.Draft).Select(record => record.Text(key) ?? Standard).Distinct().ToList();
            CodeplugProblem problem = editor.ProblemOf(ids, key);
            Problem = problem == null ? null : CodeplugEditor.Sentence(problem.Message);
            IsError = problem != null && editor.Blocks(problem);
            base.Refresh();
        }
    }

    internal class TextRow : SettingRow
    {
        public TextRow(CodeplugEditor editor, string key, IReadOnlyCollection<Guid> ids, string[] order) : base(editor, key, ids, order)
        {
        }

        public string Prompt { get; init; } = string.Empty;
        /// <summary>What an empty field says.</summary>
        public string Hint => IsMixed ? "Several values" : Prompt;
        public string Unit { get; init; }

        public string Text
        {
            get => Value;
            set => Value = value;
        }
    }

    /// <summary>Hidden until asked for.</summary>
    internal sealed class SecretRow : TextRow
    {
        public SecretRow(CodeplugEditor editor, string key, IReadOnlyCollection<Guid> ids, string[] order) : base(editor, key, ids, order)
        {
        }
    }

    /// <summary>A file, which can also be chosen.</summary>
    internal sealed class FileRow : TextRow
    {
        public FileRow(CodeplugEditor editor, string key, IReadOnlyCollection<Guid> ids, string[] order) : base(editor, key, ids, order)
        {
        }
    }

    internal sealed class ColorRow : TextRow
    {
        public ColorRow(CodeplugEditor editor, string key, IReadOnlyCollection<Guid> ids, string[] order) : base(editor, key, ids, order)
        {
            Prompt = "Default";
        }

        public bool IsSet => Text.Length > 0;
        public string ClearName => $"Default {Title}";
    }

    internal sealed class FlagRow : SettingRow
    {
        public FlagRow(CodeplugEditor editor, string key, IReadOnlyCollection<Guid> ids, string[] order) : base(editor, key, ids, order)
        {
            Standard = "false";
            IsPlain = true;
        }

        private List<bool> Shown => Values.Select(value => CodeplugChecker.TryReadFlag(value, out bool flag) && flag).Distinct().ToList();
        public override bool IsMixed => Shown.Count > 1;

        public bool IsOn
        {
            get => Shown is [true];
            set => Value = value ? "true" : "false";
        }
    }

    /// <summary>A value and what it is called.</summary>
    internal sealed record EditorChoice(string Value, string Name)
    {
        public override string ToString() => Name;
    }

    internal sealed class ChoiceRow : SettingRow
    {
        private static readonly EditorChoice MIXED = new("\0", "Several values");
        private readonly Func<IEnumerable<EditorChoice>> choices;

        public ChoiceRow(CodeplugEditor editor, string key, IReadOnlyCollection<Guid> ids, string[] order, Func<IEnumerable<EditorChoice>> choices) : base(editor, key, ids, order)
        {
            this.choices = choices;
        }

        public List<EditorChoice> Choices { get; private set; } = new();
        private EditorChoice chosen;
        private bool mixed;

        public override bool IsMixed => mixed;

        public EditorChoice Chosen
        {
            get => chosen;
            set
            {
                if (value != null && value != chosen && value != MIXED)
                    Value = value.Value;
            }
        }

        /// <summary>As the console reads them.</summary>
        private bool Same(string left, string right) =>
            IsPlain && CodeplugChecker.TryReadNumber(left, out long number) && CodeplugChecker.TryReadNumber(right, out long other)
                ? number == other : string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);

        internal override void Refresh()
        {
            base.Refresh();
            List<EditorChoice> known = choices().ToList();
            // The file may spell a choice in other capitals. One the console doesn't know stays, with its problem below.
            List<EditorChoice> shown = Values.Select(value => known.Find(choice => Same(choice.Value, value)) ?? new EditorChoice(value, value.Length == 0 ? "None" : value))
                .Distinct().ToList();
            mixed = shown.Count > 1;
            chosen = mixed ? MIXED : shown.FirstOrDefault();
            if (chosen != null && !known.Contains(chosen))
                known.Insert(0, chosen);
            if (!known.SequenceEqual(Choices))
                Choices = known;
            Raise(nameof(Choices));
            Raise(nameof(Chosen));
            Raise(nameof(IsMixed));
        }
    }

    /// <summary>
    /// Rows under a heading.
    /// </summary>
    internal sealed class EditorSection : EditorItem
    {
        public string Title { get; init; } = string.Empty;
        public List<EditorRow> Rows { get; init; } = new();
        public bool HasTitle => Title.Length > 0;
        public bool IsVisible => Rows.Any(row => row.IsVisible);

        internal void Refresh()
        {
            foreach (EditorRow row in Rows)
                row.Refresh();
            Raise(nameof(IsVisible));
        }
    }

    /*
    ** Rows of the lists
    */

    /// <summary>How bad the worst problem of something in a list is.</summary>
    internal enum EditorMark { None, Warning, Error }

    /// <summary>
    /// A line of the list on the left: a heading, or a page.
    /// </summary>
    internal sealed class OutlineItem : EditorItem
    {
        private string title;
        private EditorMark mark;

        /// <summary>What the + of a heading adds; null for a page.</summary>
        public EditorPageKind? Adds { get; init; }
        public EditorPage Page { get; init; }
        public bool IsHeading => Adds != null;
        /// <summary>What the + of a heading says.</summary>
        public string AddsWhat => $"Add to {title}";
        public bool IsRecord => !IsHeading && Page.Kind != EditorPageKind.General;
        public string Title { get => title; internal set => Set(ref title, value, nameof(Title)); }
        public bool IsNamed => title != UNTITLED;
        public EditorMark Mark { get => mark; internal set => Set(ref mark, value, nameof(Mark)); }

        public const string UNTITLED = "Untitled";

        /// <summary>What a screen reader calls the line.</summary>
        public override string ToString() => Title;

        internal bool Is(OutlineItem other) => Adds == other.Adds && Page == other.Page;

        /// <summary>
        /// The list for a draft.
        /// </summary>
        internal static List<OutlineItem> Build(CodeplugEditor editor)
        {
            // The page each problem is on, and the worst there.
            var marks = new Dictionary<Guid, EditorMark>();
            foreach (CodeplugProblem problem in editor.Problems.Where(problem => problem.Record != null))
            {
                Guid page = editor.PageOf(problem.Record.Value).Id;
                marks[page] = (EditorMark)Math.Max((int)marks.GetValueOrDefault(page), (int)(editor.Blocks(problem) ? EditorMark.Error : EditorMark.Warning));
            }
            var items = new List<OutlineItem> { new() { Title = "General", Page = EditorPage.General } };
            foreach ((string title, EditorPageKind kind) in new[] { ("FNE Systems", EditorPageKind.System), ("Tabs", EditorPageKind.Tab), ("Groups", EditorPageKind.Group) })
            {
                items.Add(new OutlineItem { Title = title, Adds = kind });
                items.AddRange(CodeplugEditor.Records(editor.Draft, kind).Select(record => new OutlineItem
                {
                    Title = NameOf(record), Page = new EditorPage(kind, record.Id), Mark = marks.GetValueOrDefault(record.Id)
                }));
            }
            return items;
        }

        internal static string NameOf(YamlItem record) => record.Mapping?.Text("name") is string name && !string.IsNullOrWhiteSpace(name) ? name : UNTITLED;

        internal void Take(OutlineItem other)
        {
            Title = other.Title;
            Mark = other.Mark;
        }
    }

    /// <summary>
    /// A channel or web stream in a tab's table.
    /// </summary>
    internal sealed class CardItem : EditorItem
    {
        private string name, system, talkgroup, mode, encryption, rxOnly, address, color;
        private EditorMark mark;

        public Guid Id { get; init; }
        public string Name { get => name; private set => Set(ref name, value, nameof(Name)); }
        public string System { get => system; private set => Set(ref system, value, nameof(System)); }
        public string Talkgroup { get => talkgroup; private set => Set(ref talkgroup, value, nameof(Talkgroup)); }
        public string Mode { get => mode; private set => Set(ref mode, value, nameof(Mode)); }
        public string Encryption { get => encryption; private set => Set(ref encryption, value, nameof(Encryption)); }
        public string RxOnly { get => rxOnly; private set => Set(ref rxOnly, value, nameof(RxOnly)); }
        public string Address { get => address; private set => Set(ref address, value, nameof(Address)); }
        public string Color { get => color; private set => Set(ref color, value, nameof(Color)); }
        public EditorMark Mark { get => mark; private set => Set(ref mark, value, nameof(Mark)); }

        /// <summary>The mode as the console reads it, in lower case.</summary>
        internal static string ModeOf(YamlMapping channel) => ModeOf(channel.Text("mode"));
        internal static string ModeOf(string text) => string.IsNullOrWhiteSpace(text) ? "p25" : text.Trim().ToLowerInvariant();

        internal static List<CardItem> Build(CodeplugEditor editor)
        {
            var marks = new Dictionary<Guid, EditorMark>();
            foreach (CodeplugProblem problem in editor.Problems.Where(problem => problem.Record != null))
                marks[problem.Record.Value] = (EditorMark)Math.Max((int)marks.GetValueOrDefault(problem.Record.Value), (int)(editor.Blocks(problem) ? EditorMark.Error : EditorMark.Warning));

            return editor.CardsShown.Select(card =>
            {
                YamlMapping values = card.Mapping ?? new YamlMapping();
                string mode = ModeOf(values), slot = values.Text("slot"), algorithm = values.Text("algo")?.Trim().ToUpperInvariant();
                // Analog has only the scrambler, the other modes only the algorithm; the file may still hold both.
                bool scrambled = CodeplugChecker.TryReadNumber(values.Text("scrambler_code") ?? "0", out long code) && code != 0;
                return new CardItem
                {
                    Id = card.Id,
                    Name = OutlineItem.NameOf(card),
                    System = values.Text("system") ?? string.Empty,
                    Talkgroup = values.Text("tgid") ?? string.Empty,
                    Mode = mode.ToUpperInvariant() + (mode == "dmr" ? $" TS{(string.IsNullOrEmpty(slot) ? "1" : CodeplugChecker.TryReadNumber(slot, out long number) ? number : slot)}" : string.Empty),
                    Encryption = mode == "analog" ? scrambled ? "Scrambled" : "Clear" : string.IsNullOrEmpty(algorithm) || algorithm == "NONE" ? "Clear" : algorithm,
                    RxOnly = CodeplugChecker.TryReadFlag(values.Text("rx_only") ?? "false", out bool receives) && receives ? "Yes" : string.Empty,
                    Address = values.Text("url") ?? string.Empty,
                    Color = values.Text(editor.ShowsStreams ? "idleColor" : "resourceColor"),
                    Mark = marks.GetValueOrDefault(card.Id)
                };
            }).ToList();
        }

        internal void Take(CardItem other)
        {
            Name = other.Name;
            System = other.System;
            Talkgroup = other.Talkgroup;
            Mode = other.Mode;
            Encryption = other.Encryption;
            RxOnly = other.RxOnly;
            Address = other.Address;
            Color = other.Color;
            Mark = other.Mark;
        }
    }
}
