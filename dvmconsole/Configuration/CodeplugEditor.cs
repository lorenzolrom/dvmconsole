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

namespace dvmconsole
{
    internal enum EditorPageKind { General, System, Tab, Group }

    /// <summary>
    /// What the editor shows: the general settings, or one system, tab or group.
    /// </summary>
    internal readonly record struct EditorPage(EditorPageKind Kind, Guid Id)
    {
        public static readonly EditorPage General = new(EditorPageKind.General, Guid.Empty);
    }

    /// <summary>
    /// The codeplug in the editor window and its unsaved changes: the one the console has open, or a new one that isn't
    /// finished. It outlives the window: they are kept while another part of the console asks about them.
    /// </summary>
    internal sealed class CodeplugEditor
    {
        private const int UNDO_LIMIT = 100;
        /// <summary>Changes to one field within this time are undone together.</summary>
        private static readonly TimeSpan TYPING = TimeSpan.FromSeconds(2);

        private readonly ConfigurationSetup setup;
        private readonly Func<string> openPath;
        private readonly List<CodeplugDocument> undo = new(), redo = new();
        private CodeplugDocument saved = Nothing;
        private string savedYaml = string.Empty, draftYaml = string.Empty;
        /// <summary>codeplug.yml as it was read or written, to notice a change made outside the editor.</summary>
        private byte[] onDisk = Array.Empty<byte>();
        private (string Field, DateTime At) lastEdit;
        /// <summary>
        /// The system being renamed and the channels that follow it: while a name is typed it can pass through another
        /// system's name, and that one's channels must not join in.
        /// </summary>
        private (Guid System, HashSet<Guid> Channels)? renaming;
        /// <summary>Errors that were in the file when it was opened and that the console loads all the same.</summary>
        private HashSet<string> tolerated = new();
        private Dictionary<string, string> savedNames;

        private static CodeplugDocument Nothing => new(new YamlMapping());

        /*
        ** Properties
        */

        public CodeplugEntry Entry { get; private set; }

        /// <summary>
        /// The codeplug with the changes made so far. It is replaced by each change, never changed itself.
        /// </summary>
        public CodeplugDocument Draft { get; private set; } = Nothing;

        public List<CodeplugProblem> Problems { get; private set; } = new();

        /// <summary>What went wrong with a command, until it is dismissed.</summary>
        public string Error { get; set; }

        public EditorPage Page { get; private set; } = EditorPage.General;

        /// <summary>The channels or web streams selected on the tab's page.</summary>
        public HashSet<Guid> Cards { get; private set; } = new();
        public bool ShowsStreams { get; private set; }

        /// <summary>The list of problems at the bottom is unfolded.</summary>
        public bool ShowsProblems { get; set; }

        /// <summary>The window is open.</summary>
        public bool IsShown { get; set; }

        public bool IsDirty => Entry != null && draftYaml != savedYaml;
        public bool CanUndo => undo.Count > 0;
        public bool CanRedo => redo.Count > 0;

        /// <summary>The console is running it, so saving reconnects; false for a new one.</summary>
        public bool IsOpenInConsole => Entry != null && Entry.Is(setup.Library.IdFor(openPath()));

        /// <summary>A new codeplug that was never saved.</summary>
        public bool IsUnsavedNew => Entry != null && !IsOpenInConsole && CodeplugLibrary.IsBlank(Entry);

        /// <summary>
        /// What keeps the codeplug from being saved.
        /// </summary>
        public IEnumerable<CodeplugProblem> Errors => Problems.Where(Blocks);

        /// <summary>
        /// What a codeplug that was only just started still needs, when nothing else is wrong with it.
        /// </summary>
        public string FirstSteps
        {
            get
            {
                List<CodeplugProblem> errors = Errors.ToList();
                if (errors.Count == 0 || errors.Any(problem => problem.Record != null || problem.Setting is not ("systems" or "zones")))
                    return null;
                bool system = errors.Any(problem => problem.Setting == "systems"), tab = errors.Any(problem => problem.Setting == "zones");
                return system && tab ? "Add an FNE system and a tab to begin" : system ? "Add an FNE system to continue" : "Add a tab to continue";
            }
        }

        /// <summary>
        /// Raised after anything here changed.
        /// </summary>
        public event Action Changed;

        /*
        ** Methods
        */

        /// <param name="setup">The codeplugs and their setups.</param>
        /// <param name="openPath">Gets the path of the codeplug the console is running; null for none.</param>
        internal CodeplugEditor(ConfigurationSetup setup, Func<string> openPath)
        {
            this.setup = setup;
            this.openPath = openPath;
        }

        internal void RaiseChanged() => Changed?.Invoke();

        /// <summary>A problem's message to stand on its own.</summary>
        internal static string Sentence(string message) => string.IsNullOrEmpty(message) ? message : char.ToUpperInvariant(message[0]) + message.Substring(1);

        /// <summary>
        /// Whether a problem keeps the codeplug from being saved. One the console loads all the same, and that was in the
        /// file before, doesn't keep the operator from saving something else.
        /// </summary>
        internal bool Blocks(CodeplugProblem problem) => problem.IsError && !(problem.Loads && tolerated.Contains(problem.Key));

        /*
        ** What is being edited
        */

        /// <summary>
        /// The console opened or closed a codeplug: shows that one, unless there are unsaved changes here.
        /// </summary>
        internal void Follow()
        {
            if ((IsShown || Entry != null) && !IsDirty)
            {
                CodeplugEntry open = setup.Library.EntryFor(openPath());
                if (open == null)
                    Clear();
                else if (Entry?.Is(open.Id) != true || ChangedOutside)
                    Read(open);
                else
                    Entry = open;
            }
            RaiseChanged();
        }

        internal void Open(CodeplugEntry entry)
        {
            Read(entry);
            RaiseChanged();
        }

        private void Read(CodeplugEntry entry)
        {
            try
            {
                byte[] data = File.ReadAllBytes(entry.CodeplugPath);
                CodeplugDocument document = CodeplugDocument.Read(CodeplugDocument.Decode(data));
                Clear();
                Entry = entry;
                onDisk = data;
                saved = Draft = document;
                savedYaml = draftYaml = document.ToYaml();
                Problems = CodeplugChecker.Check(document);
                // A new one has to be filled in first, although the console would open it empty.
                if (!CodeplugLibrary.IsBlank(entry))
                    tolerated = Problems.Where(problem => problem.IsError && problem.Loads).Select(problem => problem.Key).ToHashSet();
            }
            catch (Exception ex) when (CodeplugLibrary.IsFileError(ex))
            {
                Error = $"{entry.Name} can't be opened in the editor. {ex.Message}";
            }
        }

        private void Clear()
        {
            Entry = null;
            onDisk = Array.Empty<byte>();
            saved = Draft = Nothing;
            savedYaml = draftYaml = string.Empty;
            Problems = new List<CodeplugProblem>();
            tolerated = new HashSet<string>();
            savedNames = null;
            Page = EditorPage.General;
            Cards = new HashSet<Guid>();
            undo.Clear();
            redo.Clear();
            lastEdit = default;
            renaming = null;
            Error = null;
            ShowsProblems = false;
        }

        /// <summary>
        /// Closes the one that was deleted or given up, and goes back to the codeplug the console has open.
        /// </summary>
        internal void Leave()
        {
            Clear();
            Follow();
        }

        private bool ChangedOutside
        {
            get
            {
                try { return Entry != null && !File.ReadAllBytes(Entry.CodeplugPath).AsSpan().SequenceEqual(onDisk); }
                catch (Exception ex) when (CodeplugLibrary.IsFileError(ex)) { return true; }
            }
        }

        /*
        ** Changing it
        */

        /// <summary>
        /// Changes the draft. Consecutive changes to the same field within a moment undo together.
        /// </summary>
        internal void Change(string field, Action<CodeplugDocument> body)
        {
            CodeplugDocument next = Draft.Clone();
            body(next);
            string yaml = next.ToYaml();
            if (yaml == draftYaml)
                return;
            if (field?.StartsWith("rename.", StringComparison.Ordinal) != true)
                renaming = null;
            DateTime now = DateTime.UtcNow;
            if (field == null || lastEdit.Field != field || now - lastEdit.At >= TYPING)
            {
                undo.Add(Draft);
                if (undo.Count > UNDO_LIMIT)
                    undo.RemoveAt(0);
            }
            lastEdit = (field, now);
            redo.Clear();
            Use(next, yaml);
        }

        private void Use(CodeplugDocument document, string yaml)
        {
            Draft = document;
            draftYaml = yaml;
            Problems = CodeplugChecker.Check(document);
            // A page or selection of something that is gone is left.
            if (Page.Kind != EditorPageKind.General && document.Find(Page.Id) == null)
                Page = EditorPage.General;
            Cards.RemoveWhere(id => document.Find(id) == null);
            RaiseChanged();
        }

        internal void Undo() => Step(undo, redo);
        internal void Redo() => Step(redo, undo);

        private void Step(List<CodeplugDocument> from, List<CodeplugDocument> to)
        {
            if (from.Count == 0)
                return;
            CodeplugDocument document = from[^1];
            from.RemoveAt(from.Count - 1);
            to.Add(Draft);
            lastEdit = default;
            renaming = null;
            Use(document, document.ToYaml());
        }

        /// <summary>
        /// Back to the saved file; also how a file changed outside the editor is read again.
        /// </summary>
        internal void Revert()
        {
            if (Entry == null)
                return;
            Error = null;
            if (ChangedOutside)
                Open(Entry);
            else if (IsDirty)
            {
                undo.Add(Draft);
                redo.Clear();
                lastEdit = default;
                renaming = null;
                Use(saved, savedYaml);
            }
            else
                RaiseChanged();
        }

        /// <summary>
        /// Renames a system together with the channels that are on it.
        /// </summary>
        internal void RenameSystem(Guid id, string name)
        {
            if (renaming?.System != id)
            {
                string old = Draft.Find(id)?.Mapping?.Text("name") ?? string.Empty;
                renaming = (id, Draft.Zones.SelectMany(CodeplugDocument.Channels)
                    .Where(channel => CodeplugDocument.SameName(channel.Mapping?.Text("system"), old)).Select(channel => channel.Id).ToHashSet());
            }
            HashSet<Guid> channels = renaming.Value.Channels;
            Change("rename." + id, document =>
            {
                document.Find(id)?.Mapping?.Set("name", name, order: CodeplugDocument.Order.System);
                foreach (YamlItem channel in document.Zones.SelectMany(CodeplugDocument.Channels).Where(channel => channels.Contains(channel.Id)))
                    channel.Mapping?.Set("system", name, order: CodeplugDocument.Order.Channel);
            });
        }

        /*
        ** Where it is
        */

        internal void Show(EditorPage page)
        {
            if (page != Page)
            {
                Page = page;
                Cards = new HashSet<Guid>();
            }
            RaiseChanged();
        }

        internal void ShowStreams(bool streams)
        {
            if (streams == ShowsStreams)
                return;
            ShowsStreams = streams;
            Cards = new HashSet<Guid>();
            RaiseChanged();
        }

        internal void Select(IEnumerable<Guid> cards)
        {
            HashSet<Guid> chosen = cards.ToHashSet();
            if (chosen.SetEquals(Cards))
                return;
            Cards = chosen;
            RaiseChanged();
        }

        /// <summary>
        /// The page a record is on: its own, or its tab's.
        /// </summary>
        internal EditorPage PageOf(Guid id)
        {
            bool In(IEnumerable<YamlItem> records) => records.Any(record => record.Id == id);
            return In(Draft.Systems) ? new EditorPage(EditorPageKind.System, id) : In(Draft.Groups) ? new EditorPage(EditorPageKind.Group, id) :
                In(Draft.Zones) ? new EditorPage(EditorPageKind.Tab, id) :
                Draft.ZoneHolding(id) is YamlItem zone ? new EditorPage(EditorPageKind.Tab, zone.Id) : EditorPage.General;
        }

        /// <summary>
        /// Goes to the setting a problem is about.
        /// </summary>
        internal void Show(CodeplugProblem problem)
        {
            Page = problem.Record is Guid id ? PageOf(id) : EditorPage.General;
            Cards = new HashSet<Guid>();
            if (problem.Record is Guid card && Page.Kind == EditorPageKind.Tab && Page.Id != card)
            {
                ShowsStreams = CodeplugDocument.Streams(Draft.Find(Page.Id)).Any(stream => stream.Id == card);
                Cards.Add(card);
            }
            RaiseChanged();
        }

        /// <summary>
        /// For a codeplug that can't be opened: goes to the first thing that keeps it from opening, with the list of them.
        /// </summary>
        internal void ShowFirstError()
        {
            if ((Problems.FirstOrDefault(problem => problem.IsError && !problem.Loads) ?? Errors.FirstOrDefault()) is not CodeplugProblem first)
                return;
            ShowsProblems = true;
            Show(first);
        }

        /// <summary>
        /// The first problem with one setting of any of some records; of the codeplug itself when there are none.
        /// </summary>
        internal CodeplugProblem ProblemOf(IReadOnlyCollection<Guid> ids, string setting) => Problems.FirstOrDefault(problem =>
            problem.Setting == setting && (problem.Record is Guid id ? ids.Contains(id) : ids.Count == 0));

        /*
        ** Saving
        */

        /// <summary>
        /// Saves the changes. Errors stay in <see cref="Error"/>, and the draft stays as it is.
        /// </summary>
        /// <param name="use">Puts the changed setup in use, as from <see cref="ConfigurationSetup.Save"/>.</param>
        /// <returns>True when it was saved.</returns>
        internal bool Save(out Action use)
        {
            use = null;
            if (Entry == null || Errors.Any())
                return false;
            if (ChangedOutside)
            {
                Error = "Not saved: the codeplug was changed by something else after it was opened here. Revert reads it again and drops the changes made here.";
                RaiseChanged();
                return false;
            }
            try
            {
                use = setup.Save(Entry, draftYaml, new SetupRenames(saved, Draft), IsOpenInConsole);
                Entry = setup.Library.Entry(Entry.Id) ?? Entry;
                saved = Draft;
                savedYaml = draftYaml;
                onDisk = File.ReadAllBytes(Entry.CodeplugPath);
                savedNames = null;
                lastEdit = default;
                Error = null;
            }
            catch (Exception ex) when (CodeplugLibrary.IsFileError(ex)) { Error = $"Not saved. {ex.Message}"; }
            RaiseChanged();
            return Error == null;
        }

        internal void Rename(string name)
        {
            if (Entry == null || string.IsNullOrWhiteSpace(name) || name == Entry.Name)
                return;
            try
            {
                Entry = setup.Rename(Entry, name.Trim());
                Error = null;
            }
            catch (Exception ex) when (CodeplugLibrary.IsFileError(ex)) { Error = ex.Message; }
            RaiseChanged();
        }

        /// <summary>
        /// Copies a key file into the codeplug's folder and names it in the codeplug.
        /// </summary>
        internal void UseKeyFile(string path)
        {
            if (Entry == null)
                return;
            try
            {
                string kept = CodeplugLibrary.Add(path, Entry);
                Change(null, document => document.Root.Set("keyFile", kept, order: CodeplugDocument.Order.Root));
            }
            catch (Exception ex) when (CodeplugLibrary.IsFileError(ex))
            {
                Error = ex.Message;
                RaiseChanged();
            }
        }

        /*
        ** Adding, moving and deleting
        */

        /// <summary>"Tab 1", "Tab 2", ... or "Fire copy", "Fire copy 2", ...</summary>
        internal static string UnusedName(string start, IEnumerable<string> taken, string suffix = "")
        {
            HashSet<string> names = taken.Where(name => name != null).Select(name => name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            string name = suffix.Length == 0 ? $"{start} 1" : start = $"{start} {suffix}";
            for (int number = 2; names.Contains(name); number++)
                name = $"{start} {number}";
            return name;
        }

        internal static IEnumerable<string> Names(IEnumerable<YamlItem> records) => records.Select(record => record.Mapping?.Text("name")).Where(name => name != null);

        private static List<YamlItem> ListOf(CodeplugDocument document, EditorPageKind kind) => kind switch
        {
            EditorPageKind.System => document.EditSystems,
            EditorPageKind.Tab => document.EditZones,
            _ => document.EditGroups
        };

        internal static IReadOnlyList<YamlItem> Records(CodeplugDocument document, EditorPageKind kind) => kind switch
        {
            EditorPageKind.System => document.Systems,
            EditorPageKind.Tab => document.Zones,
            _ => document.Groups
        };

        internal void Add(EditorPageKind kind)
        {
            string name = UnusedName(kind.ToString(), Names(Records(Draft, kind)));
            YamlItem record = kind switch
            {
                EditorPageKind.System => CodeplugDocument.Record(("name", name, YamlStyle.Text), ("identity", "", YamlStyle.Text), ("address", "", YamlStyle.Text),
                    ("port", "62031", YamlStyle.Plain), ("peerId", "", YamlStyle.Text), ("rid", "", YamlStyle.Text), ("password", "", YamlStyle.Text),
                    ("encrypted", "false", YamlStyle.Plain), ("syncRadioAliases", "false", YamlStyle.Plain)),
                EditorPageKind.Tab => CodeplugDocument.Record(("name", name, YamlStyle.Text)),
                _ => CodeplugDocument.Record(("name", name, YamlStyle.Text), ("type", "patch", YamlStyle.Text))
            };
            if (kind == EditorPageKind.Tab)
                CodeplugDocument.EditChannels(record);
            Change(null, document => ListOf(document, kind).Add(record));
            Show(new EditorPage(kind, record.Id));
        }

        internal void Duplicate(EditorPage page)
        {
            if (Draft.Find(page.Id) is not YamlItem record)
                return;
            YamlItem copy = CodeplugDocument.Copy(record);
            copy.Mapping?.Set("name", UnusedName(record.Mapping.Text("name") ?? string.Empty, Names(Records(Draft, page.Kind)), "copy"));
            Change(null, document =>
            {
                List<YamlItem> records = ListOf(document, page.Kind);
                records.Insert(records.FindIndex(other => other.Id == page.Id) + 1, copy);
            });
            Show(new EditorPage(page.Kind, copy.Id));
        }

        internal void Delete(EditorPage page) => Change(null, document => ListOf(document, page.Kind).RemoveAll(record => record.Id == page.Id));

        /// <summary>
        /// Moves a system, tab or group in its list.
        /// </summary>
        /// <param name="page">What to move.</param>
        /// <param name="before">The one to put it in front of; null for the end.</param>
        internal void Move(EditorPage page, Guid? before) => Change(null, document =>
        {
            List<YamlItem> records = ListOf(document, page.Kind);
            int from = records.FindIndex(record => record.Id == page.Id);
            if (from < 0 || before == page.Id)
                return;
            YamlItem record = records[from];
            records.RemoveAt(from);
            int at = before == null ? -1 : records.FindIndex(other => other.Id == before);
            records.Insert(at < 0 ? records.Count : at, record);
        });

        /// <summary>
        /// The channels or web streams the tab's page lists.
        /// </summary>
        internal IReadOnlyList<YamlItem> CardsShown => CardsOf(Draft.Find(Page.Id));

        private IReadOnlyList<YamlItem> CardsOf(YamlItem zone) => ShowsStreams ? CodeplugDocument.Streams(zone) : CodeplugDocument.Channels(zone);

        private List<YamlItem> EditCards(CodeplugDocument document, Guid zone) =>
            ShowsStreams ? CodeplugDocument.EditStreams(document.Find(zone)) : CodeplugDocument.EditChannels(document.Find(zone));

        /// <summary>
        /// Adds a web stream, or a channel like the selected one, or else the last.
        /// </summary>
        internal void AddCard()
        {
            IReadOnlyList<YamlItem> cards = CardsShown;
            YamlItem like = cards.LastOrDefault(card => Cards.Contains(card.Id)) ?? (ShowsStreams ? null : cards.LastOrDefault()), added;
            if (ShowsStreams)
                added = CodeplugDocument.Record(("name", UnusedName("Stream", Names(cards)), YamlStyle.Text), ("url", "", YamlStyle.Text));
            else if (like?.Mapping != null)
            {
                added = CodeplugDocument.Copy(like);
                added.Mapping.Set("name", UnusedName("Channel", Names(cards)), order: CodeplugDocument.Order.Channel);
                added.Mapping.Set("tgid", string.Empty, order: CodeplugDocument.Order.Channel);
            }
            else
            {
                added = CodeplugDocument.Record(("name", UnusedName("Channel", Names(cards)), YamlStyle.Text),
                    ("system", Names(Draft.Systems).FirstOrDefault() ?? string.Empty, YamlStyle.Text), ("tgid", "", YamlStyle.Text),
                    ("mode", "p25", YamlStyle.Text), ("algo", "none", YamlStyle.Text));
            }
            Guid zone = Page.Id;
            Change(null, document =>
            {
                List<YamlItem> all = EditCards(document, zone);
                int at = like == null ? -1 : all.FindIndex(card => card.Id == like.Id);
                all.Insert(at < 0 ? all.Count : at + 1, added);
            });
            Select(new[] { added.Id });
        }

        internal void DeleteCards()
        {
            HashSet<Guid> gone = Cards;
            Guid zone = Page.Id;
            if (gone.Count > 0)
                Change(null, document => EditCards(document, zone).RemoveAll(card => gone.Contains(card.Id)));
        }

        internal bool CanMoveCards(int step) => Cards.Count > 0 && CardsShown.Count > 0 && !Cards.Contains((step < 0 ? CardsShown[0] : CardsShown[^1]).Id);

        /// <param name="step">-1 for up, 1 for down.</param>
        internal void MoveCards(int step)
        {
            if (!CanMoveCards(step))
                return;
            Guid zone = Page.Id;
            Change(null, document =>
            {
                List<YamlItem> cards = EditCards(document, zone);
                IEnumerable<int> order = Enumerable.Range(0, cards.Count);
                foreach (int i in step < 0 ? order : order.Reverse())
                {
                    if (Cards.Contains(cards[i].Id) && i + step >= 0 && i + step < cards.Count)
                        (cards[i], cards[i + step]) = (cards[i + step], cards[i]);
                }
            });
        }

        internal void SendCards(Guid tab)
        {
            HashSet<Guid> ids = Cards;
            Guid zone = Page.Id;
            if (ids.Count == 0 || tab == zone)
                return;
            Change(null, document =>
            {
                List<YamlItem> cards = EditCards(document, zone), moved = cards.Where(card => ids.Contains(card.Id)).ToList();
                cards.RemoveAll(card => ids.Contains(card.Id));
                EditCards(document, tab).AddRange(moved);
            });
            Select(Array.Empty<Guid>());
        }

        /*
        ** Groups
        */

        /// <summary>
        /// Who is in a group, by channel name, from the saved setup. Members are chosen in Groups.
        /// </summary>
        internal List<string> Members(Guid group)
        {
            string name = saved.Find(group)?.Mapping?.Text("name");
            if (Entry == null || name == null)
                return new List<string>();
            try
            {
                savedNames ??= SetupKeys.Read(saved).Resources
                    .Zip(saved.Zones.SelectMany(CodeplugDocument.Channels).Where(channel => channel.Mapping != null), (resource, channel) => (resource.Key, Name: channel.Mapping.Text("name")))
                    .Where(resource => !string.IsNullOrEmpty(resource.Name)).GroupBy(resource => resource.Key, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(names => names.Key, names => names.First().Name, StringComparer.OrdinalIgnoreCase);
                return setup.Members(Entry, name).Select(member => savedNames.TryGetValue(ResourceIdentity.Build(member.SystemName, member.Tgid), out string channel)
                    ? channel : $"{member.SystemName}, talkgroup {member.Tgid} (not in this codeplug)").ToList();
            }
            catch (Exception ex) when (CodeplugLibrary.IsFileError(ex)) { return new List<string>(); }
        }
    }
}
