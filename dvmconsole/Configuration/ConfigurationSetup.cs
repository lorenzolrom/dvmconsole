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
using Newtonsoft.Json.Linq;

namespace dvmconsole
{
    /// <summary>
    /// Keeps the setup in use and the codeplugs' own together: opening a codeplug brings its layouts, patches, tones and
    /// volumes with it, and saving an edit moves them along with what was renamed. While a codeplug is open its setup is
    /// in <see cref="SettingsManager"/>; it is written to the codeplug's console.json when another takes its place and
    /// when the console closes.
    /// </summary>
    internal sealed class ConfigurationSetup
    {
        private readonly SettingsManager settings;
        private readonly Action<string, string> copyKeyPassword;
        private readonly Action<string> recycle;
        /// <summary>Names of the codeplug the setup in use was read with; null until one was.</summary>
        private SetupKeys liveKeys;

        public CodeplugLibrary Library { get; }

        /// <summary>
        /// Raised when the setup in use was replaced as a whole.
        /// </summary>
        public event Action Replaced;

        /*
        ** Methods
        */

        /// <param name="settings">Settings of this computer, which hold the setup in use.</param>
        /// <param name="root">Folder of the library.</param>
        /// <param name="copyKeyPassword">Copies the remembered password of a key file (first path) to its copy (second).</param>
        /// <param name="recycle">Moves a folder to the Recycle Bin.</param>
        internal ConfigurationSetup(SettingsManager settings, string root, Action<string, string> copyKeyPassword = null, Action<string> recycle = null)
        {
            this.settings = settings;
            this.copyKeyPassword = copyKeyPassword;
            this.recycle = recycle;
            Library = new CodeplugLibrary(root, (changes, path) =>
            {
                changes.Apply(settings, path);
                settings.SaveSettings();
            });
            settings.ExportingTransfer = ToFilePaths;
            settings.ImportingTransfer = transfer =>
            {
                ToKeptPaths(transfer);
                Store();   // what is imported may be for another codeplug
            };
        }

        private static string FullPath(string path) => string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path);

        private static bool SamePath(string left, string right) => left != null && right != null &&
            string.Equals(FullPath(left), FullPath(right), StringComparison.OrdinalIgnoreCase);

        private static string Reason(Exception ex) => ex.Message.TrimEnd('.');

        /*
        ** Whose setup is in use
        */

        private SetupOwner Owner => settings.CodeplugSetup;

        /// <summary>
        /// The file whose codeplug the setup in use is for, when it isn't one the console keeps. Before that was noted it
        /// was the last codeplug the console ran.
        /// </summary>
        private string OwnerFile => Owner == null ? settings.LastCodeplugPath : Owner.Folder == null ? Owner.File : null;

        /// <summary>The path its groups are saved under.</summary>
        private string LivePath => Owner?.Folder == null ? OwnerFile : Path.Combine(Library.Root, Owner.Folder, CodeplugLibrary.CODEPLUG);

        /// <summary>
        /// The codeplug whose setup is in use. A folder of its name with another codeplug in it isn't it, and it is found
        /// again when its folder was renamed.
        /// </summary>
        private CodeplugEntry OwnerEntry()
        {
            if (Owner?.Folder == null)
                return null;
            CodeplugEntry entry = Library.Entry(Owner.Folder);
            if (entry != null && (Owner.InstanceId == null || entry.InstanceId == null || entry.InstanceId == Owner.InstanceId))
                return entry;
            return Owner.InstanceId == null ? null : Library.Entries().FirstOrDefault(other => other.InstanceId == Owner.InstanceId);
        }

        /// <summary>
        /// Whether the console's settings hold the setup of a codeplug: not when it is another's, and not when something
        /// else has changed or replaced its console.json since. That one is used then, and what the console had goes to History.
        /// </summary>
        private bool Holds(CodeplugEntry entry) => OwnerEntry()?.Is(entry.Id) == true && Owner.Digest == Library.SetupDigest(entry);

        /// <summary>
        /// Whether the setup in use belongs to the codeplug at a path, so that opening it leaves the setup as it is.
        /// </summary>
        internal bool Keeps(string path) => Library.IdFor(path) != null ? Library.EntryFor(path) is CodeplugEntry entry && Holds(entry) : SamePath(OwnerFile, path);

        private void Mark(CodeplugEntry entry, string digest) =>
            settings.CodeplugSetup = new SetupOwner { Folder = entry.Id, InstanceId = entry.InstanceId, Digest = digest };

        private static SetupKeys KeysOf(CodeplugEntry entry) => SetupKeys.Read(CodeplugDocument.Read(CodeplugDocument.Decode(File.ReadAllBytes(entry.CodeplugPath))));

        /// <summary>
        /// The setup in use as the console.json of the codeplug it belongs to. What that has and this console doesn't know stays.
        /// </summary>
        /// <param name="replacing">Its console.json as it is; null when that isn't what the setup was read from.</param>
        private JObject LiveFile(CodeplugEntry entry, JObject replacing) =>
            ConsoleSetup.Write(settings.CaptureSetup(LivePath), liveKeys ?? KeysOf(entry), Path.GetDirectoryName(LivePath), replacing);

        /// <summary>
        /// A codeplug's setup as it is now, wherever it is kept at the moment, and the version of its console.json.
        /// </summary>
        private (JObject Setup, string Digest) Current(CodeplugEntry entry)
        {
            (JObject file, string digest) = Library.ReadSetup(entry);
            return (Holds(entry) ? LiveFile(entry, file) : file, digest);
        }

        /// <summary>The members of a group, under the names this console has for them.</summary>
        internal List<SettingsManager.PatchTalkgroupMember> Members(CodeplugEntry entry, string group) =>
            ConsoleSetup.Read(Current(entry).Setup, KeysOf(entry), entry.Folder).PatchGroupMemberships
                .FirstOrDefault(members => string.Equals(members.Key.Trim(), group.Trim(), StringComparison.OrdinalIgnoreCase)).Value ?? new();

        /*
        ** Changing whose it is
        */

        /// <summary>Puts a codeplug's setup in the console's settings.</summary>
        private void Use(JObject setup, CodeplugEntry entry, string digest, SetupKeys keys)
        {
            string before = LivePath;
            settings.ApplySetup(ConsoleSetup.Read(setup, keys, entry.Folder), entry.CodeplugPath);
            Forget(before, entry.CodeplugPath);
            Mark(entry, digest);
            liveKeys = keys;
            settings.SaveSettings();
            Replaced?.Invoke();
        }

        /// <summary>The same for a codeplug that runs straight from its file. Its groups are the ones saved for that file.</summary>
        private void UseFile(SetupValues setup, string path)
        {
            string before = LivePath;
            settings.ApplySetup(setup, path, withGroups: false);
            Forget(before, path);
            settings.CodeplugSetup = new SetupOwner { File = FullPath(path) };
            liveKeys = null;
            settings.SaveSettings();
            Replaced?.Invoke();
        }

        /// <summary>The groups of a codeplug the console keeps are in its console.json while it isn't open.</summary>
        private void Forget(string before, string now)
        {
            if (before != null && Library.IdFor(before) != null && !SamePath(before, now))
                settings.ForgetCodeplug(before);
        }

        /// <summary>
        /// Before the codeplug at a path replaces the open one: saves the setup in use where it belongs and reads the new
        /// one's. Nothing has changed yet if this fails, so the open codeplug stays open.
        /// </summary>
        /// <returns>Puts the new setup in use, once the open codeplug is unloaded; null when the setup stays.</returns>
        internal Action Prepare(string path)
        {
            CodeplugEntry target = Library.EntryFor(path);
            if (Keeps(path) && (target == null || target.Is(Owner.Folder)))
            {
                if (target == null)
                    settings.CodeplugSetup = new SetupOwner { File = FullPath(path) };
                else
                {
                    liveKeys = KeysOf(target);   // it may have been changed by hand
                    if (target.InstanceId == null)
                        WriteLive(target);
                }
                return null;
            }

            if (target == null)
            {
                // What codeplugs that run from their files share was made for another one: nothing in it may start transmitting.
                SetupValues shared = (Owner?.Folder == null ? settings.CaptureSetup(path) : Library.FileSetup()) ?? new SetupValues();
                bool changed = StopAnnouncements(shared);
                if (Owner?.Folder != null)
                    Store();
                return () =>
                {
                    UseFile(shared, path);
                    if (changed)
                        Log.WriteLine($"{Path.GetFileName(path)} starts with the current setup, but with timed announcements switched off.");
                };
            }

            Library.ReadSetup(target);   // refuses one that can't be used before anything is stored
            SetupKeys keys = KeysOf(target);
            Store();
            (JObject incoming, string digest) = Library.ReadSetup(target);
            return () =>
            {
                Use(incoming, target, digest, keys);
                if (target.InstanceId != null)
                    return;
                try { WriteLive(target); }
                catch (Exception ex) when (CodeplugLibrary.IsFileError(ex)) { Log.WriteWarning($"console.json couldn't be written: {ex.Message}"); }
            };
        }

        /// <returns>Whether one was on.</returns>
        private static bool StopAnnouncements(SetupValues setup)
        {
            List<SettingsManager.AlertToneScheduleConfig> running = (setup.AlertToneSchedules ?? new()).Where(schedule => schedule?.Enabled == true).ToList();
            running.ForEach(schedule => schedule.Enabled = false);
            return running.Count > 0;
        }

        /// <summary>
        /// Writes the setup in use to the console.json of the codeplug it belongs to, which gets an ID if it has none.
        /// </summary>
        private void WriteLive(CodeplugEntry entry)
        {
            if (entry.InstanceId == null)
                entry = entry with { InstanceId = Guid.NewGuid().ToString().ToUpperInvariant() };
            string path = LivePath;
            (JObject file, string digest) = Library.ReadSetup(entry);
            digest = Library.WriteSetup(LiveFile(entry, file), entry, digest);
            if (SamePath(path, entry.CodeplugPath))
                Mark(entry, digest);
            else   // still under the folder's old name in the settings
                settings.CodeplugSetup = new SetupOwner { Folder = Owner.Folder, InstanceId = entry.InstanceId, Digest = digest };
        }

        /// <summary>
        /// Writes the setup in use to its codeplug, or to the setup of opened files. Where it can't be told that it belongs
        /// there, nothing is written over, and it is kept beside it.
        /// </summary>
        internal void Store()
        {
            if (Owner?.Folder == null)
            {
                if (Owner == null && Library.IdFor(settings.LastCodeplugPath) != null)
                {
                    KeepAside("It can't be told which codeplug the console's setup belongs to");
                    return;
                }
                try
                {
                    SetupValues shared = settings.CaptureSetup(null);
                    shared.PatchGroupMemberships = new();   // these stay in the settings, by file
                    shared.PatchGroupModes = new();
                    shared.PatchGroupEnabledStates = new();
                    shared.ToneboardPages = new();
                    Library.WriteFileSetup(shared);
                }
                catch (Exception ex) when (CodeplugLibrary.IsFileError(ex)) { KeepAside($"The setup of opened files can't be written: {Reason(ex)}"); }
                return;
            }

            if (OwnerEntry() is not CodeplugEntry entry)
            {
                bool there = Library.Entry(Owner.Folder) != null;
                // With nowhere at all to keep it, this mustn't stop another codeplug from being opened.
                try
                {
                    KeepAside(there ? $"It can't be told whether the console's setup belongs to codeplug '{Owner.Folder}'"
                        : $"The folder of codeplug '{Owner.Folder}' is gone");
                }
                catch (Exception ex) when (!there && CodeplugLibrary.IsFileError(ex))
                {
                    Log.WriteWarning($"The setup of a codeplug whose folder is gone couldn't be kept: {ex.Message}");
                }
                return;
            }
            if (liveKeys == null)
            {
                try { liveKeys = KeysOf(entry); }
                catch (Exception ex) when (CodeplugLibrary.IsFileError(ex))
                {
                    KeepAside($"Codeplug '{entry.Name}' can't be read: {Reason(ex)}");
                    return;
                }
            }
            if (Holds(entry))
            {
                WriteLive(entry);
                return;
            }
            Library.KeepInHistory(entry, LiveFile(entry, null));
            Log.WriteWarning($"The console.json of codeplug '{entry.Name}' was changed outside the console, so it stays as it is. " +
                "The setup the console had is in the codeplug's History folder.");
        }

        private void KeepAside(string why)
        {
            if (Library.KeepAside(settings.CaptureSetup(LivePath)) is string kept)
                Log.WriteWarning($"{why}. The setup the console had is kept as {CodeplugLibrary.ASIDE}\\{kept}.");
        }

        /// <summary>
        /// When the console closes, before its settings are saved. They hold the same, so nothing is lost if this can't be written.
        /// </summary>
        internal void StoreAtExit()
        {
            if (Owner?.Folder == null)
                return;
            try { Store(); }
            catch (Exception ex) when (CodeplugLibrary.IsFileError(ex)) { Log.WriteWarning($"The codeplug's console.json couldn't be written: {ex.Message}"); }
        }

        /// <summary>
        /// After the console's settings were reset: clears the setup of the codeplug it belongs to as well, but not another's.
        /// </summary>
        internal void Reset()
        {
            if (OwnerEntry() is not CodeplugEntry entry)
                return;
            (JObject setup, string digest) = Current(entry);
            Library.KeepInHistory(entry, setup);
            Library.WriteSetup(ConsoleSetup.Empty(), entry, digest);
        }

        /// <summary>
        /// After settings were imported that name another codeplug: the setup in use is that one's from now on.
        /// </summary>
        /// <param name="path">The codeplug's path.</param>
        internal void Adopt(string path)
        {
            if (Keeps(path))
                return;
            if (Library.EntryFor(path) is not CodeplugEntry entry)
            {
                settings.CodeplugSetup = new SetupOwner { File = FullPath(path) };
                liveKeys = null;
                return;
            }
            Library.Settle(entry);
            (JObject before, string digest) = Library.ReadSetup(entry);
            SetupKeys keys = KeysOf(entry);
            JObject setup = ConsoleSetup.Write(settings.CaptureSetup(entry.CodeplugPath), keys, entry.Folder, before);
            Library.KeepInHistory(entry, before);
            if (entry.InstanceId == null)
                entry = entry with { InstanceId = Guid.NewGuid().ToString().ToUpperInvariant() };
            Mark(entry, Library.WriteSetup(setup, entry, digest));
            liveKeys = keys;
        }

        /// <summary>
        /// At startup, before a codeplug is opened. One whose save couldn't be completed isn't opened either.
        /// </summary>
        internal void FinishInterruptedSaves()
        {
            foreach ((string name, Exception error) in Library.FinishInterrupted())
            {
                if (error != null)
                    Log.WriteError($"Codeplug '{name}' can't be opened: {error.Message}");
                else
                    Log.WriteWarning($"Codeplug '{name}' was being saved when the console last stopped. The save is now complete.");
            }
        }

        /*
        ** Opening
        */

        /// <summary>
        /// The open one first, then by when they were last used. One nothing was put in yet isn't listed.
        /// </summary>
        internal List<CodeplugEntry> Recent(string openPath) => Library.Entries().Where(entry => !CodeplugLibrary.IsBlank(entry))
            .Select(entry => (entry, at: SamePath(entry.CodeplugPath, openPath) ? DateTime.MaxValue : Library.LastUsed(entry)))
            .OrderByDescending(used => used.at).Select(used => used.entry).ToList();

        /// <summary>
        /// After a codeplug couldn't be loaded and the settings from before it are back.
        /// </summary>
        internal void LoadFailed() => liveKeys = null;

        /// <summary>After a codeplug was loaded: it is the last one used.</summary>
        internal void Opened(string path)
        {
            if (Library.EntryFor(path) is CodeplugEntry entry)
                Library.MarkUsed(entry);
        }

        /// <summary>
        /// Finds what to load for a codeplug that is opened: a file (.yml or .json), or one the console keeps. The console
        /// keeps a copy of a file and uses that, so it can be edited here without changing the file. A file that is changed
        /// later replaces the copy the next time it is opened, reloaded or started with, unless the copy was edited too.
        /// </summary>
        /// <param name="path">What was chosen.</param>
        /// <param name="useFile">Asked when both were changed, with the file's name: true for the file, false for the copy, null to
        /// leave it undecided, which keeps the copy for now.</param>
        /// <param name="problem">What to say once it is open; null for nothing.</param>
        /// <returns>The path to load.</returns>
        /// <exception cref="InvalidDataException">It can't be used. What is open stays open.</exception>
        internal string Open(string path, Func<string, CodeplugEntry, bool?> useFile, out string problem)
        {
            problem = null;
            path = FullPath(path);
            if (Library.IdFor(path) != null && Library.EntryFor(path) is CodeplugEntry kept)
                return OpenKept(kept, useFile, out problem);
            CodeplugEntry copy = null;
            try
            {
                copy = Library.EntryOpenedFrom(path);
                if (copy != null && Keeps(path))
                {
                    // Until now the console ran the file itself.
                    Library.Settle(copy);
                    (JObject before, string digest) = Library.ReadSetup(copy);
                    Library.KeepInHistory(copy, before);
                    Library.WriteSetup(ConsoleSetup.Write(settings.CaptureSetup(path), KeysOf(copy), copy.Folder, before), copy, digest);
                    CarryLocal(path, copy);
                }
            }
            catch (Exception ex) when (CodeplugLibrary.IsFileError(ex)) { throw new InvalidDataException(ex.Message, ex); }
            if (copy != null)
                return OpenKept(copy, useFile, out problem);

            CodeplugLoader.Load(path);   // one that can't be used isn't kept
            try { return Import(path).CodeplugPath; }
            catch (Exception ex) when (CodeplugLibrary.IsFileError(ex))
            {
                Log.WriteWarning($"No copy of {Path.GetFileName(path)} could be kept, so it is used where it is: {ex.Message}");
                return path;
            }
        }

        private string OpenKept(CodeplugEntry entry, Func<string, CodeplugEntry, bool?> useFile, out string problem)
        {
            problem = null;
            try { Library.Settle(entry); }
            catch (Exception ex) when (CodeplugLibrary.IsFileError(ex)) { throw new InvalidDataException(ex.Message, ex); }
            string file = Library.OpenedFrom(entry)?.Path, name = Path.GetFileName(file);

            string ReadAgain()
            {
                try
                {
                    CodeplugLoader.Load(file);
                    Library.ReadFileAgain(entry, Current(entry).Setup);
                    Log.WriteLine($"{name} was changed, so codeplug '{entry.Name}' was read from it again.");
                    return null;
                }
                catch (Exception ex) when (CodeplugLibrary.IsFileError(ex))
                {
                    return $"{name} was changed, but can't be used: {Reason(ex)}. The console still uses the earlier version.";
                }
            }
            switch (Library.StateOf(entry))
            {
                case CodeplugLibrary.FileState.Changed:
                    problem = ReadAgain();
                    break;
                case CodeplugLibrary.FileState.BothChanged:
                    bool? answer = useFile?.Invoke(name, entry);
                    if (answer == true)
                        problem = ReadAgain();
                    else if (answer == false)
                        Library.KeepCopy(entry);
                    else
                        Log.WriteWarning($"{name} and codeplug '{entry.Name}' were both changed. The console uses its own; Reload Codeplug asks which to use.");
                    break;
            }
            try
            {
                foreach (string gone in Library.RefreshCompanions(entry))
                    Log.WriteWarning($"{gone} is no longer beside {name ?? "the codeplug's file"}. Codeplug '{entry.Name}' still uses its own copy of it.");
            }
            catch (Exception ex) when (CodeplugLibrary.IsFileError(ex)) { Log.WriteWarning($"An alias or key file couldn't be copied again: {ex.Message}"); }
            if (problem != null)
                Log.WriteError(problem);
            return entry.CodeplugPath;
        }

        /// <summary>
        /// Copies a file into the library. It starts with the setup in use, as another file always did, and the groups saved
        /// for that file. That setup was made for another codeplug, unless the console ran this very file until now, so its
        /// timed announcements are switched off: with the same names on another network they would transmit there.
        /// </summary>
        internal CodeplugEntry Import(string path)
        {
            SetupValues setup = settings.CaptureSetup(path);
            if (!Keeps(path) && StopAnnouncements(setup))
                Log.WriteLine($"{Path.GetFileName(path)} starts with the current setup, but with timed announcements switched off.");
            return Imported(Library.Import(path, (keys, folder) => ConsoleSetup.Write(setup, keys, folder, null)), path);
        }

        /// <summary>
        /// The part of an import that isn't in its folder.
        /// </summary>
        /// <param name="path">The file it was copied from; a .zip has nothing on this computer that goes with it.</param>
        internal CodeplugEntry Imported(CodeplugEntry entry, string path)
        {
            CarryLocal(Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase) ? null : path, entry);
            Log.WriteLine($"Keeping a copy of {Path.GetFileName(path)} as codeplug '{entry.Name}'.");
            return entry;
        }

        /// <summary>
        /// PTT keys and the key file's remembered password are kept by path. A new folder may have the path of an earlier one,
        /// whose PTT keys aren't for this codeplug.
        /// </summary>
        private void CarryLocal(string from, CodeplugEntry entry)
        {
            List<PttKeyBinding> keys = from != null && settings.FixedPttBindingsByCodeplug.TryGetValue(FullPath(from), out List<PttKeyBinding> bindings)
                ? bindings.Select(binding => binding.Copy()).ToList() : null;
            bool changed = settings.FixedPttBindingsByCodeplug.Remove(entry.CodeplugPath);
            if (keys?.Count > 0)
                settings.FixedPttBindingsByCodeplug[entry.CodeplugPath] = keys;
            if (changed || keys?.Count > 0)
                settings.SaveSettings();
            if (from == null || copyKeyPassword == null)
                return;
            try
            {
                string old = KeyFile(from), now = KeyFile(entry.CodeplugPath);
                if (old != null && now != null)
                    copyKeyPassword(old, now);
            }
            catch (Exception ex) when (CodeplugLibrary.IsFileError(ex)) { Log.WriteWarning($"The key file's saved password couldn't be carried over: {ex.Message}"); }
        }

        /// <summary>The key container a codeplug names; null for none.</summary>
        private static string KeyFile(string codeplugPath)
        {
            string name = CodeplugDocument.Read(CodeplugDocument.Decode(File.ReadAllBytes(codeplugPath))).Root.Text("keyFile");
            return new Codeplug { SourcePath = codeplugPath }.ResolveFilePath(name);
        }

        /*
        ** Changing codeplugs
        */

        internal CodeplugEntry Create()
        {
            CodeplugEntry entry = Library.Create("New Codeplug");
            CarryLocal(null, entry);
            return entry;
        }

        internal CodeplugEntry Duplicate(CodeplugEntry entry)
        {
            Library.Settle(entry);
            CodeplugEntry copy = Library.Duplicate(entry, Current(entry).Setup, entry.Name + " copy");
            CarryLocal(entry.CodeplugPath, copy);
            return copy;
        }

        /// <summary>
        /// Moves a codeplug to the Recycle Bin with its current setup in it. It must be closed.
        /// </summary>
        internal void Delete(CodeplugEntry entry)
        {
            if (OwnerEntry()?.Is(entry.Id) == true)
            {
                Store();
                SetupValues files = Library.FileSetup() ?? new SetupValues();
                StopAnnouncements(files);
                recycle(entry.Folder);
                UseFile(files, null);
            }
            else
                recycle(entry.Folder);
            Log.WriteLine($"Codeplug '{entry.Name}' was moved to the Recycle Bin.");
        }

        /// <summary>
        /// For an export: as it is at this moment.
        /// </summary>
        internal CodeplugLibrary.Snapshot TakeSnapshot(CodeplugEntry entry)
        {
            Library.Settle(entry);
            return Library.TakeSnapshot(entry, Current(entry).Setup);
        }

        internal CodeplugEntry Rename(CodeplugEntry entry, string name)
        {
            Library.Settle(entry);
            entry = Library.Entry(entry.Id) ?? entry;   // the editor's may be from before it was opened, without its ID
            bool holds = Holds(entry);
            (JObject setup, string digest) = Current(entry);
            (entry, digest) = Library.Rename(entry, name, setup, digest);
            if (holds)
            {
                Mark(entry, digest);
                settings.SaveSettings();
            }
            return entry;
        }

        /// <summary>
        /// Saves an edit of a codeplug and its setup. If this throws, nothing has changed.
        /// </summary>
        /// <param name="entry">The codeplug.</param>
        /// <param name="yaml">Its text after the edit.</param>
        /// <param name="renames">What the edit renamed, moved or deleted.</param>
        /// <param name="isOpen">Whether the console is using it.</param>
        /// <returns>Puts the changed setup in use: once the open codeplug is unloaded, or right away when it isn't open. Null
        /// when the setup in use is another's.</returns>
        internal Action Save(CodeplugEntry entry, string yaml, SetupRenames renames, bool isOpen)
        {
            CodeplugLoader.Parse(yaml);   // what opening it does
            Library.Settle(entry);
            entry = Library.Entry(entry.Id) ?? entry;
            bool isLive = OwnerEntry()?.Is(entry.Id) == true;
            (JObject before, string digest) = Current(entry);
            JObject after = renames.Apply(before);
            if (isLive && !Holds(entry))
                Store();   // to History: its console.json was changed by something else
            if (entry.InstanceId == null)
                entry = entry with { InstanceId = Guid.NewGuid().ToString().ToUpperInvariant() };
            // Outputs and PTT keys are kept with this computer, but go by the same names.
            digest = Library.Save(yaml, after, entry, before, digest, new LocalChanges(renames, settings, entry.CodeplugPath, isOpen));
            Log.WriteLine($"Saved codeplug '{entry.Name}'.");
            return isLive ? () => Use(after, entry, digest, renames.NewKeys) : null;
        }

        /*
        ** Settings transfer
        */

        /// <summary>
        /// In settings that are exported, gives what is saved for a codeplug the console keeps the path of the file it was
        /// opened from, which is where another console, or an earlier version, has it.
        /// </summary>
        internal void ToFilePaths(JObject transfer) => MapPaths(transfer, path =>
            Library.EntryFor(path) is CodeplugEntry entry ? Library.OpenedFrom(entry)?.Path : null);

        /// <summary>
        /// In settings that are imported, gives what is saved for a file the console has a copy of the path of that copy.
        /// </summary>
        internal void ToKeptPaths(JObject transfer) => MapPaths(transfer, path => Library.EntryOpenedFrom(path)?.CodeplugPath);

        private static void MapPaths(JObject transfer, Func<string, string> map)
        {
            string Map(string path)
            {
                if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
                    return path;
                try { return map(path) ?? path; }
                catch (Exception ex) when (CodeplugLibrary.IsFileError(ex) || ex is ArgumentException) { return path; }
            }
            foreach (string name in new[] { nameof(SettingsManager.PatchGroupMemberships), nameof(SettingsManager.PatchGroupModes),
                nameof(SettingsManager.PatchGroupEnabledStates), nameof(SettingsManager.FixedPttBindingsByCodeplug) })
            {
                if (transfer[name] is not JObject byPath)
                    continue;
                var mapped = new JObject();
                foreach (JProperty entry in byPath.Properties())
                {
                    string path = Map(entry.Name);
                    // Groups go by the path in lower case.
                    mapped[name == nameof(SettingsManager.FixedPttBindingsByCodeplug) || path == entry.Name ? path : path.ToLowerInvariant()] = entry.Value.DeepClone();
                }
                transfer[name] = mapped;
            }
            if (transfer[nameof(SettingsManager.LastCodeplugPath)]?.Type == JTokenType.String)
                transfer[nameof(SettingsManager.LastCodeplugPath)] = Map(transfer.Value<string>(nameof(SettingsManager.LastCodeplugPath)));
            foreach (JObject page in (transfer[nameof(SettingsManager.ToneboardPages)] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            {
                if (page[nameof(ToneboardPage.CodeplugPath)]?.Type == JTokenType.String)
                    page[nameof(ToneboardPage.CodeplugPath)] = Map(page.Value<string>(nameof(ToneboardPage.CodeplugPath)));
            }
        }
    }
}
