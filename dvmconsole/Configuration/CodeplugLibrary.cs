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
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace dvmconsole
{
    /// <summary>
    /// A codeplug the console keeps: a folder with codeplug.yml, console.json and the files they name.
    /// </summary>
    /// <param name="Folder">Full path of the folder.</param>
    /// <param name="Name">What the user calls it; the folder keeps its first name.</param>
    /// <param name="InstanceId">Tells it from another that has, or had, a folder of the same name. Never copied with it.</param>
    internal sealed record CodeplugEntry(string Folder, string Name, string InstanceId)
    {
        public string Id => Path.GetFileName(Folder);
        public string CodeplugPath => Path.Combine(Folder, CodeplugLibrary.CODEPLUG);
        public string SetupPath => Path.Combine(Folder, ConsoleSetup.FILE_NAME);

        public bool Is(string id) => string.Equals(Id, id, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The file on this computer that a codeplug was opened from, to notice when it is changed there.
    /// </summary>
    internal sealed class OpenedFile
    {
        public string Path { get; set; } = string.Empty;
        /// <summary>SHA-256 of the file as it was last read.</summary>
        public string File { get; set; } = string.Empty;
        /// <summary>SHA-256 of the copy made of it then.</summary>
        public string Copy { get; set; } = string.Empty;
        /// <summary>The alias and key files it names, by path: what each is called in the copy's folder.</summary>
        public Dictionary<string, string> Companions { get; set; } = new();
    }

    /// <summary>
    /// The codeplugs the console keeps, in the profile's Configurations folder. Opening a file makes a copy: the file
    /// itself is never changed. Every save keeps what it replaced in the codeplug's History folder.
    /// </summary>
    internal sealed class CodeplugLibrary
    {
        public const string CODEPLUG = "codeplug.yml";
        public const string TONES = "Tones";
        public const string HISTORY = "History";
        public const string OPENED = "opened-from.json";
        public const int HISTORY_LIMIT = 20;
        /// <summary>Setups whose codeplug is gone or can't be told. The console never uses them by itself.</summary>
        public const string ASIDE = "Setups Without a Codeplug";
        /// <summary>The setup of codeplugs that run straight from their file, while a kept one is open.</summary>
        private const string FILE_SETUP = "opened-files.json";
        /// <summary>A save that hasn't reached its files yet, and a folder that is still being made.</summary>
        private const string SAVING = ".saving";
        private const string UNFINISHED = ".unfinished-";
        /// <summary>In a save: what it changes in this computer's settings (<see cref="LocalChanges"/>).</summary>
        private const string LOCAL = "local.json";
        private const string INSTANCE = "InstanceId";
        private const string DEFAULT_ALIAS = "alias.yml";

        /// <summary>One at a time: an archive is unpacked in the background, and two must not take the same name.</summary>
        private static readonly object MAKING = new();

        private readonly Action<LocalChanges, string> applyLocal;

        public string Root { get; }

        /*
        ** Methods
        */

        /// <param name="root">Folder of the library.</param>
        /// <param name="applyLocal">Makes a save's changes to this computer's settings for the codeplug at a path, and saves them.</param>
        internal CodeplugLibrary(string root, Action<LocalChanges, string> applyLocal = null)
        {
            Root = Path.GetFullPath(root);
            this.applyLocal = applyLocal;
        }

        private static InvalidDataException Refuse(string message) => new InvalidDataException(message);

        /// <summary>Whether an error is about files rather than a fault in the program.</summary>
        internal static bool IsFileError(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidDataException or
            JsonException or NotSupportedException or System.Security.SecurityException or CryptographicException;

        /*
        ** Finding
        */

        internal List<CodeplugEntry> Entries()
        {
            if (!Directory.Exists(Root))
                return new List<CodeplugEntry>();
            return Directory.EnumerateDirectories(Root).Select(folder => Entry(Path.GetFileName(folder))).Where(entry => entry != null)
                .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>The codeplug in a folder of this name; null when there is none.</summary>
        internal CodeplugEntry Entry(string id)
        {
            if (string.IsNullOrWhiteSpace(id) || id.StartsWith('.') || id != Path.GetFileName(id))
                return null;
            string folder = Path.Combine(Root, id);
            if (!File.Exists(Path.Combine(folder, CODEPLUG)))
                return null;
            JObject file = null;
            try { file = ReadFile(folder); }
            catch (Exception ex) when (IsFileError(ex)) { }
            static string Text(JObject file, string name) => file?[name]?.Type == JTokenType.String && file.Value<string>(name).Length > 0 ? file.Value<string>(name) : null;
            return new CodeplugEntry(folder, Text(file, "Name") ?? id, Text(file, INSTANCE));
        }

        /// <summary>The kept codeplug whose codeplug.yml this is; null for a file anywhere else.</summary>
        internal CodeplugEntry EntryFor(string path) => Entry(IdFor(path));

        /// <summary>Its folder's name, from the path alone.</summary>
        internal string IdFor(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;
            string folder = Path.GetDirectoryName(Path.GetFullPath(path));
            return string.Equals(Path.GetFileName(path), CODEPLUG, StringComparison.OrdinalIgnoreCase) && folder != null &&
                string.Equals(Path.GetDirectoryName(folder), Root, StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(folder) : null;
        }

        /// <summary>When it was last opened or changed. That is the date of its folder, so nothing has to be stored for it.</summary>
        internal DateTime LastUsed(CodeplugEntry entry)
        {
            try { return Directory.GetLastWriteTimeUtc(entry.Folder); }
            catch (Exception ex) when (IsFileError(ex)) { return DateTime.MinValue; }
        }

        internal void MarkUsed(CodeplugEntry entry)
        {
            try { Directory.SetLastWriteTimeUtc(entry.Folder, DateTime.UtcNow); }
            catch (Exception ex) when (IsFileError(ex)) { }
        }

        /*
        ** The file it was opened from
        */

        internal enum FileState { Same, Changed, BothChanged }

        private static string Digest(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

        internal OpenedFile OpenedFrom(CodeplugEntry entry)
        {
            try
            {
                var file = JsonConvert.DeserializeObject<OpenedFile>(File.ReadAllText(Path.Combine(entry.Folder, OPENED)));
                if (file == null || string.IsNullOrEmpty(file.Path))
                    return null;
                file.Companions = new Dictionary<string, string>(file.Companions ?? new(), StringComparer.OrdinalIgnoreCase);
                return file;
            }
            catch (Exception ex) when (IsFileError(ex)) { return null; }
        }

        private static void Write(OpenedFile file, CodeplugEntry entry) => Write(Path.Combine(entry.Folder, OPENED), JsonConvert.SerializeObject(file, Formatting.Indented));

        /// <summary>The codeplug made from a file.</summary>
        internal CodeplugEntry EntryOpenedFrom(string path)
        {
            string full = Path.GetFullPath(path);
            return Entries().FirstOrDefault(entry => string.Equals(OpenedFrom(entry)?.Path, full, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Whether the file has changed since it was read, and the copy as well. A file that is gone counts as the same.
        /// </summary>
        internal FileState StateOf(CodeplugEntry entry)
        {
            if (OpenedFrom(entry) is not OpenedFile opened || TryRead(opened.Path) is not byte[] file || Digest(file) == opened.File ||
                TryRead(entry.CodeplugPath) is not byte[] copy)
                return FileState.Same;
            if (file.AsSpan().SequenceEqual(copy))
            {
                KeepCopy(entry);   // the copy was exported over it
                return FileState.Same;
            }
            return Digest(copy) == opened.Copy ? FileState.Changed : FileState.BothChanged;
        }

        /// <summary>The copy stays as it is, and the file's present contents aren't asked about again.</summary>
        internal void KeepCopy(CodeplugEntry entry)
        {
            if (OpenedFrom(entry) is not OpenedFile opened || TryRead(opened.Path) is not byte[] file)
                return;
            opened.File = Digest(file);
            if (TryRead(entry.CodeplugPath) is byte[] copy && copy.AsSpan().SequenceEqual(file))
                opened.Copy = opened.File;
            try { Write(opened, entry); }
            catch (Exception ex) when (IsFileError(ex)) { }
        }

        /// <summary>
        /// Copies the file again. What it replaces goes to History.
        /// </summary>
        /// <param name="setup">The codeplug's setup as it is now.</param>
        internal void ReadFileAgain(CodeplugEntry entry, JObject setup)
        {
            Settle(entry);
            if (OpenedFrom(entry) is not OpenedFile opened)
                return;
            KeepInHistory(entry, setup);
            CopyCodeplug(opened.Path, entry, again: opened);
        }

        /// <summary>
        /// Alias and key files are only ever changed where they came from, so their copies follow without asking, and one
        /// that wasn't there before is copied when it appears.
        /// </summary>
        /// <returns>Names of copies whose own file is gone, although the codeplug's file is still there. They stay in use.</returns>
        internal List<string> RefreshCompanions(CodeplugEntry entry)
        {
            var orphans = new List<string>();
            if (OpenedFrom(entry) is not OpenedFile opened)
                return orphans;
            bool changed = false;
            foreach ((string path, string name) in opened.Companions.OrderBy(companion => companion.Key, StringComparer.Ordinal))
            {
                if (ConsoleSetup.Child(entry.Folder, name) is not string target)
                    continue;
                if (TryRead(path) is not byte[] data)
                {
                    if (!File.Exists(path) && File.Exists(opened.Path) && File.Exists(target))
                        orphans.Add(name);
                }
                else if (TryRead(target) is not byte[] copy || !copy.AsSpan().SequenceEqual(data))
                    Write(target, data);
            }
            CodeplugDocument document = CodeplugDocument.Read(CodeplugDocument.Decode(File.ReadAllBytes(entry.CodeplugPath)));
            IEnumerable<string> named = document.Systems.Where(system => system.Mapping != null).Select(system => system.Mapping.Text("aliasPath") ?? DEFAULT_ALIAS)
                .Append(document.Root.Text("keyFile") ?? string.Empty);
            foreach (string name in named.Where(name => name.Length > 0 && !ConsoleSetup.IsRooted(name)).Distinct())
            {
                if (ConsoleSetup.Child(entry.Folder, name) is not string target || File.Exists(target) || Resolve(name, opened.Path) is not string from || TryRead(from) is not byte[] data)
                    continue;
                Write(target, data);
                opened.Companions[from] = name;
                changed = true;
            }
            if (changed)
                Write(opened, entry);
            return orphans;
        }

        /*
        ** Setup
        */

        private static JObject ReadFile(string folder)
        {
            string path = Path.Combine(folder, ConsoleSetup.FILE_NAME);
            return File.Exists(path) ? ConsoleSetup.Parse(ToText(File.ReadAllBytes(path))) : null;
        }

        /// <summary>
        /// A codeplug's console.json, and the version of it, which a later write has to name. Without one the setup is
        /// empty and the version null.
        /// </summary>
        /// <exception cref="InvalidDataException">The file can't be used.</exception>
        internal (JObject Setup, string Digest) ReadSetup(CodeplugEntry entry)
        {
            if (!File.Exists(entry.SetupPath))
                return (ConsoleSetup.Empty(), null);
            byte[] data = File.ReadAllBytes(entry.SetupPath);
            JObject file = ConsoleSetup.Parse(ToText(data));
            ConsoleSetup.Settings(file);
            return (file, Digest(data));
        }

        /// <summary>The version of its console.json; null when it has none.</summary>
        internal string SetupDigest(CodeplugEntry entry) => TryRead(entry.SetupPath) is byte[] data ? Digest(data) : null;

        /// <summary>
        /// The only way a console.json is replaced.
        /// </summary>
        /// <param name="over">The version it is meant to replace, null for none. Any other, or one from a newer console, stays.</param>
        /// <returns>The version it is now.</returns>
        internal string WriteSetup(JObject setup, CodeplugEntry entry, string over)
        {
            Settle(entry);
            CheckReplacing(entry, over);
            byte[] data = SetupData(setup, entry);
            Write(entry.SetupPath, data);
            return Digest(data);
        }

        private void CheckReplacing(CodeplugEntry entry, string expected)
        {
            byte[] data = File.Exists(entry.SetupPath) ? File.ReadAllBytes(entry.SetupPath) : null;
            if ((data == null ? null : Digest(data)) != expected)
                throw Refuse($"{ConsoleSetup.FILE_NAME} of \"{entry.Name}\" was changed by something else, so it wasn't written over.");
            if (data != null)
                ConsoleSetup.CheckVersion(ConsoleSetup.Parse(ToText(data)));
        }

        private static byte[] SetupData(JObject setup, CodeplugEntry entry)
        {
            var file = new JObject { ["Format"] = ConsoleSetup.FORMAT, ["Version"] = ConsoleSetup.VERSION, ["Name"] = entry.Name };
            if (entry.InstanceId != null)
                file[INSTANCE] = entry.InstanceId;
            foreach (JProperty part in setup.Properties().Where(part => part.Name is not ("Format" or "Version" or "Name" or INSTANCE)))
                file[part.Name] = part.Value.DeepClone();
            return Encoding.UTF8.GetBytes(ConsoleSetup.ToText(file));
        }

        /// <summary>
        /// A codeplug's recording settings by "System|talkgroup"; null when it isn't kept here any more.
        /// </summary>
        internal Dictionary<string, TarChannelConfig> RecordingSettings(string instanceId)
        {
            CodeplugEntry entry = Entries().FirstOrDefault(entry => entry.InstanceId == instanceId);
            if (entry == null)
                return null;
            SetupKeys keys = SetupKeys.Read(CodeplugDocument.Decode(File.ReadAllBytes(entry.CodeplugPath)));
            return ConsoleSetup.Read(ReadSetup(entry).Setup, keys, entry.Folder).TarChannelConfigs;
        }

        /// <summary>The setup codeplugs that run from their files share, without their groups; null when none was kept.</summary>
        internal SetupValues FileSetup()
        {
            string path = Path.Combine(Root, FILE_SETUP);
            if (!File.Exists(path))
                return null;
            return JsonConvert.DeserializeObject<SetupValues>(File.ReadAllText(path), new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace }) ??
                throw Refuse($"{FILE_SETUP} can't be read.");
        }

        /// <summary>One this version can't read isn't written over.</summary>
        internal void WriteFileSetup(SetupValues values)
        {
            FileSetup();
            Write(Path.Combine(Root, FILE_SETUP), JsonConvert.SerializeObject(values, Formatting.Indented));
        }

        /// <summary>
        /// Keeps a setup nothing can be said to own, in the form of the console's own settings.
        /// </summary>
        /// <returns>The file's name; null when the last one kept is the same.</returns>
        internal string KeepAside(SetupValues values)
        {
            string folder = Path.Combine(Root, ASIDE), text = JsonConvert.SerializeObject(values, Formatting.Indented);
            Directory.CreateDirectory(folder);
            List<string> All() => Directory.GetFiles(folder, "*.json").OrderBy(path => path, StringComparer.Ordinal).ToList();
            if (All().LastOrDefault() is string last && File.ReadAllText(last) == text)
                return null;
            string path = FreeDate(folder, ".json");
            Write(path, text);
            Prune(All(), File.Delete);
            return Path.GetFileName(path);
        }

        /// <summary>A free name for what is kept by date.</summary>
        private static string FreeDate(string folder, string suffix)
        {
            DateTime now = DateTime.Now;
            string path;
            do
            {
                path = Path.Combine(folder, now.ToString("yyyy-MM-dd HH.mm.ss.fff", System.Globalization.CultureInfo.InvariantCulture) + suffix);
                now = now.AddMilliseconds(1);
            } while (File.Exists(path) || Directory.Exists(path));
            return path;
        }

        /// <param name="kept">Oldest first.</param>
        private static void Prune(List<string> kept, Action<string> delete)
        {
            foreach (string path in kept.SkipLast(HISTORY_LIMIT))
            {
                try { delete(path); }
                catch (Exception ex) when (IsFileError(ex)) { }
            }
        }

        /*
        ** Making
        */

        /// <summary>
        /// A free folder for a name. It stays the same when the codeplug is renamed: PTT keys and the last open codeplug
        /// are remembered by path.
        /// </summary>
        private string FreeFolder(string name)
        {
            string safe = SafeName(name);
            if (safe.Length > 60)
                safe = safe.Substring(0, 60).TrimEnd('.', ' ');
            string id = safe;
            for (int n = 2; Directory.Exists(Path.Combine(Root, id)) || File.Exists(Path.Combine(Root, id)); n++)
                id = $"{safe} {n}";
            return Path.Combine(Root, id);
        }

        /// <summary>A name Windows takes for a file or folder.</summary>
        private static string SafeName(string name)
        {
            string safe = new string(name.Normalize().Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c) ? '-' : c).ToArray()).Trim(' ').Trim('.', ' ');
            string stem = safe.Split('.')[0].TrimEnd();
            bool reserved = stem.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" ||
                stem.Length == 4 && char.IsDigit(stem[3]) && stem.Substring(0, 3).ToUpperInvariant() is "COM" or "LPT";
            return safe.Length == 0 ? "Codeplug" : reserved ? "_" + safe : safe;
        }

        private static bool SameName(string left, string right) => string.Equals(left, right, StringComparison.CurrentCultureIgnoreCase);

        /// <summary>
        /// Makes a codeplug in a folder that only gets its name when everything is in it.
        /// </summary>
        private CodeplugEntry Make(string name, Action<CodeplugEntry> fill)
        {
            lock (MAKING)
            {
                name = name.Trim();
                List<string> names = Entries().Select(entry => entry.Name).ToList();   // two of one name couldn't be told apart in the menu
                string free = name;
                for (int n = 2; names.Any(other => SameName(other, free)); n++)
                    free = $"{name} {n}";
                string work = Path.Combine(Root, UNFINISHED + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(work);
                try
                {
                    var unfinished = new CodeplugEntry(work, free, Guid.NewGuid().ToString().ToUpperInvariant());
                    fill(unfinished);
                    string folder = FreeFolder(free);
                    MoveFolder(work, folder);
                    return unfinished with { Folder = folder };
                }
                finally { DeleteFolder(work); }   // still there only if something failed
            }
        }

        /// <summary>Takes away one that was only just made.</summary>
        internal static void Discard(CodeplugEntry entry) => DeleteFolder(entry.Folder);

        /// <summary>Whether nothing has been put in it yet.</summary>
        internal static bool IsBlank(CodeplugEntry entry) => TryRead(entry.CodeplugPath) is byte[] data && ToText(data) == CodeplugDocument.Blank;

        /// <summary>An empty codeplug; the last one if that was left empty.</summary>
        internal CodeplugEntry Create(string name) => Entries().FirstOrDefault(IsBlank) ?? Make(name, entry =>
        {
            Write(entry.CodeplugPath, CodeplugDocument.Blank);
            Write(entry.SetupPath, SetupData(ConsoleSetup.Empty(), entry));
        });

        /// <summary>
        /// Copies a codeplug (.yml or .json), and the alias and key files it names, into the library. It only has to be
        /// readable: a value the console would refuse can be put right in the editor.
        /// </summary>
        /// <param name="setup">Makes the setup it starts with, from the names in the copy and its folder.</param>
        internal CodeplugEntry Import(string path, Func<SetupKeys, string, JObject> setup) => Make(Path.GetFileNameWithoutExtension(path), entry =>
        {
            CopyCodeplug(path, entry, remember: true);
            SetupKeys keys = SetupKeys.Read(CodeplugDocument.Read(ToText(File.ReadAllBytes(entry.CodeplugPath))));
            // Tone files of another kept codeplug may go with it.
            Write(entry.SetupPath, SetupData(WithOwnTones(setup(keys, entry.Folder), entry, tone => ConsoleSetup.Relative(Root, tone) != null), entry));
        });

        /// <summary>
        /// Copies tone files into the codeplug's folder and names the copies.
        /// </summary>
        /// <param name="which">Which files on this computer to copy.</param>
        private static JObject WithOwnTones(JObject setup, CodeplugEntry entry, Func<string, bool> which)
        {
            var copy = (JObject)setup.DeepClone();
            foreach (JObject tone in ConsoleSetup.Tones(copy))
            {
                string path = tone.Value<string>("FilePath");
                if (!string.IsNullOrEmpty(path) && Path.IsPathRooted(path) && File.Exists(path) && which(path))
                    tone["FilePath"] = Add(path, entry, TONES);
            }
            return copy;
        }

        /// <summary>
        /// Its patches and announcements are switched off in the copy, or two codeplugs would each run them.
        /// </summary>
        internal CodeplugEntry Duplicate(CodeplugEntry entry, JObject setup, string name)
        {
            Settle(entry);
            return Make(name, copy =>
            {
                CopyFiles(entry, copy);
                Write(copy.SetupPath, SetupData(ConsoleSetup.Disarmed(setup, out _), copy));
            });
        }

        /// <summary>Copies what is in a codeplug's folder, except its setup and what was only for that folder.</summary>
        private static void CopyFiles(CodeplugEntry entry, CodeplugEntry copy)
        {
            void CopyFolder(string from, string to, bool top)
            {
                Directory.CreateDirectory(to);
                foreach (string item in Directory.EnumerateFileSystemEntries(from))
                {
                    string name = Path.GetFileName(item);
                    if (top && (name is HISTORY or OPENED or ConsoleSetup.FILE_NAME || name.StartsWith(SAVING, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    if (Directory.Exists(item))
                        CopyFolder(item, Path.Combine(to, name), false);
                    else
                        File.Copy(item, Path.Combine(to, name));
                }
            }
            CopyFolder(entry.Folder, copy.Folder, true);
        }

        /// <summary>
        /// A codeplug as it is at this moment, in a temporary folder, for an export that takes its time while the console
        /// and the editor go on.
        /// </summary>
        internal sealed class Snapshot : IDisposable
        {
            public CodeplugEntry Entry { get; init; }
            public JObject Setup { get; init; }
            public void Dispose() => DeleteFolder(Entry.Folder);
        }

        internal Snapshot TakeSnapshot(CodeplugEntry entry, JObject setup)
        {
            Settle(entry);
            string work = Path.Combine(Path.GetTempPath(), "dvmconsole-snapshot-" + Guid.NewGuid().ToString("N"));
            try
            {
                var copy = new CodeplugEntry(work, entry.Name, null);
                CopyFiles(entry, copy);
                return new Snapshot { Entry = copy, Setup = (JObject)setup.DeepClone() };
            }
            catch
            {
                DeleteFolder(work);
                throw;
            }
        }

        /// <summary>
        /// Copies a codeplug file and the alias and key files it names into a codeplug's folder.
        /// </summary>
        /// <param name="within">Set when the codeplug is someone else's, unpacked in this folder. Files it names are only taken
        /// from there, and a name that leads anywhere else is taken out, or the console would open that file on this computer.</param>
        /// <param name="remember">Whether the file is this computer's, and is looked at again later.</param>
        /// <param name="again">What was remembered last time. Its alias and key files are replaced.</param>
        /// <param name="change">Made to the codeplug before the files it names are copied.</param>
        private static void CopyCodeplug(string path, CodeplugEntry entry, string within = null, bool remember = false, OpenedFile again = null,
            Func<CodeplugDocument, CodeplugDocument> change = null)
        {
            byte[] data = File.ReadAllBytes(path);
            CodeplugDocument original = CodeplugDocument.Read(CodeplugDocument.Decode(data));
            string before = original.ToYaml();
            CodeplugDocument document = change == null ? original : change(original);
            List<YamlMapping> systems = document.Systems.Where(system => system.Mapping != null).Select(system => system.Mapping).ToList();
            var companions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (within != null)
            {
                bool LeadsOut(string name) => !string.IsNullOrEmpty(name) && (ConsoleSetup.IsRooted(name) || ConsoleSetup.Child(within, name) == null);
                if (LeadsOut(document.Root.Text("keyFile")))
                    document.Root.Remove("keyFile", keepComments: true);
                foreach (YamlMapping system in systems.Where(system => LeadsOut(system.Text("aliasPath"))))
                    system.Remove("aliasPath");
            }

            // Gives the name a file has in the folder, or null when it stays the one the codeplug has for it.
            string Companion(string name)
            {
                if (Resolve(name, path) is not string source || !File.Exists(source))
                    return null;
                if (companions.TryGetValue(source, out string known))
                    return known == name ? null : known;
                string last = null;
                if (again?.Companions.TryGetValue(source, out last) == true && ConsoleSetup.Child(entry.Folder, last) is string earlier)
                {
                    Write(earlier, File.ReadAllBytes(source));
                    companions[source] = last;
                    return last == name ? null : last;
                }
                string target = ConsoleSetup.Child(entry.Folder, name);
                bool reserved = target != null && Path.GetFileName(target).ToLowerInvariant() is CODEPLUG or ConsoleSetup.FILE_NAME or OPENED;
                if (target != null && !reserved && (!File.Exists(target) || SameContents(target, source)))
                {
                    if (!File.Exists(target))
                        Write(target, File.ReadAllBytes(source));
                    companions[source] = name;
                    return null;   // the same relative path still finds it
                }
                return companions[source] = Add(source, entry);
            }
            if (document.Root.Text("keyFile") is { Length: > 0 } key && Companion(key) is string keyName)
                document.Root.Set("keyFile", keyName);
            foreach (YamlMapping system in systems)
            {
                if (Companion(system.Text("aliasPath") ?? DEFAULT_ALIAS) is string aliasName)
                    system.Set("aliasPath", aliasName, order: CodeplugDocument.Order.System);
            }

            bool isYaml = !Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase);
            string after = document.ToYaml();
            byte[] copy = after == before && isYaml ? data : Encoding.UTF8.GetBytes(after);
            Write(entry.CodeplugPath, copy);
            if (remember || again != null)
                Write(new OpenedFile { Path = Path.GetFullPath(path), File = Digest(data), Copy = Digest(copy), Companions = companions }, entry);
        }

        /// <summary>A file the codeplug names, from the codeplug's place; null when it isn't a path.</summary>
        private static string Resolve(string name, string codeplugPath)
        {
            try { return string.IsNullOrWhiteSpace(name) ? null : Path.GetFullPath(name, Path.GetDirectoryName(Path.GetFullPath(codeplugPath))); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return null; }
        }

        /// <summary>
        /// Copies a file into a codeplug's folder and gives its path there, under another name if that one is taken by a
        /// different file.
        /// </summary>
        internal static string Add(string source, CodeplugEntry entry, string subfolder = "")
        {
            string folder = Path.Combine(entry.Folder, subfolder);
            Directory.CreateDirectory(folder);
            string stem = Path.GetFileNameWithoutExtension(source), extension = Path.GetExtension(source), name = stem + extension;
            for (int n = 2; File.Exists(Path.Combine(folder, name)) && !SameContents(Path.Combine(folder, name), source); n++)
                name = $"{stem} {n}{extension}";
            string target = Path.Combine(folder, name);
            if (!File.Exists(target))
                Write(target, File.ReadAllBytes(source));
            return subfolder.Length == 0 ? name : $"{subfolder}/{name}";
        }

        /*
        ** Changing
        */

        /// <summary>
        /// Saves an edited codeplug and the setup that goes with it: both, or neither if this throws.
        /// </summary>
        /// <param name="yaml">The codeplug.</param>
        /// <param name="setup">Its setup after the edit.</param>
        /// <param name="old">Its setup until now, for History.</param>
        /// <param name="over">As for <see cref="WriteSetup"/>.</param>
        /// <param name="local">Made to this computer's settings once both files are in place.</param>
        /// <returns>The version of console.json it is now.</returns>
        internal string Save(string yaml, JObject setup, CodeplugEntry entry, JObject old, string over, LocalChanges local = null)
        {
            Settle(entry);
            CheckReplacing(entry, over);
            byte[] data = SetupData(setup, entry);
            KeepInHistory(entry, old);
            // All of it is written to a folder first. Once that has its name the save counts: if the console stops before
            // everything is in place, the next start goes on from there.
            string staged = Path.Combine(entry.Folder, SAVING), making = staged + ".new";
            DeleteFolder(making);
            Directory.CreateDirectory(making);
            Write(Path.Combine(making, CODEPLUG), yaml);
            Write(Path.Combine(making, ConsoleSetup.FILE_NAME), data);
            Write(Path.Combine(making, LOCAL), JsonConvert.SerializeObject(local ?? new LocalChanges()));
            MoveFolder(making, staged);
            try { Install(entry); }
            catch (Exception ex) when (IsFileError(ex) && ex is not HalfInstalledException)
            {
                ClearSaving(entry);   // nothing has changed, and the editor still has the edit
                throw;
            }
            return Digest(data);
        }

        /// <summary>
        /// The save stays where it is: it couldn't be undone either, or it is from an earlier time.
        /// </summary>
        private sealed class HalfInstalledException : IOException
        {
            internal HalfInstalledException(CodeplugEntry entry, Exception reason) : base(
                $"The last save of \"{entry.Name}\" couldn't be completed: {reason.Message.TrimEnd('.')}. It is kept, and tried again each time the codeplug is opened.", reason)
            {
            }
        }

        /// <summary>
        /// Puts a save's files in their places and makes its changes to this computer's settings. If it throws, both files
        /// are as they were, unless it says <see cref="HalfInstalledException"/>. Doing it twice comes to the same.
        /// </summary>
        private void Install(CodeplugEntry entry)
        {
            string staged = Path.Combine(entry.Folder, SAVING);
            var files = new[] { CODEPLUG, ConsoleSetup.FILE_NAME }.Select(name => (Path: Path.Combine(entry.Folder, name), New: File.ReadAllBytes(Path.Combine(staged, name))))
                .Select(file => (file.Path, file.New, Old: File.Exists(file.Path) ? File.ReadAllBytes(file.Path) : null)).ToList();
            string local = Path.Combine(staged, LOCAL);
            LocalChanges changes = File.Exists(local) ? JsonConvert.DeserializeObject<LocalChanges>(File.ReadAllText(local),
                new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace }) : null;
            try
            {
                foreach (var file in files.Where(file => file.Old == null || !file.New.AsSpan().SequenceEqual(file.Old)))
                    Write(file.Path, file.New);
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                try
                {
                    foreach (var file in files)
                    {
                        byte[] now = File.Exists(file.Path) ? File.ReadAllBytes(file.Path) : null;
                        if (now == null ? file.Old == null : file.Old != null && now.AsSpan().SequenceEqual(file.Old))
                            continue;
                        if (file.Old != null)
                            Write(file.Path, file.Old);
                        else
                            File.Delete(file.Path);
                    }
                }
                catch (Exception undo) when (IsFileError(undo)) { throw new HalfInstalledException(entry, undo); }
                throw;
            }
            try
            {
                if (changes != null)
                    applyLocal?.Invoke(changes, entry.CodeplugPath);
                ClearSaving(entry);   // done again later, it would undo newer changes
            }
            catch (Exception ex) when (IsFileError(ex)) { throw new HalfInstalledException(entry, ex); }
        }

        /// <summary>Under another name first: stopped halfway, what is left must not look like a save.</summary>
        private static void ClearSaving(CodeplugEntry entry)
        {
            string staged = Path.Combine(entry.Folder, SAVING), done = staged + ".done";
            DeleteFolder(done);
            MoveFolder(staged, done);
            DeleteFolder(done);
        }

        /// <summary>
        /// Completes a save that was cut short. Until that has worked the codeplug isn't opened, read or written: its two
        /// files may not belong together.
        /// </summary>
        /// <returns>Whether there was one.</returns>
        internal bool Settle(CodeplugEntry entry)
        {
            if (!Directory.Exists(Path.Combine(entry.Folder, SAVING)))
                return false;
            try { Install(entry); }
            catch (Exception ex) when (IsFileError(ex) && ex is not HalfInstalledException) { throw new HalfInstalledException(entry, ex); }
            return true;
        }

        /// <summary>
        /// At startup: completes saves the console stopped in the middle of, each on its own, and clears away a folder it
        /// didn't finish making.
        /// </summary>
        /// <returns>The codeplugs concerned, with what went wrong if it did.</returns>
        internal List<(string Name, Exception Error)> FinishInterrupted()
        {
            var finished = new List<(string, Exception)>();
            if (!Directory.Exists(Root))
                return finished;
            foreach (string folder in Directory.EnumerateDirectories(Root, UNFINISHED + "*").ToList())
                DeleteFolder(folder);
            foreach (CodeplugEntry entry in Entries())
            {
                try
                {
                    if (Settle(entry))
                        finished.Add((entry.Name, null));
                }
                catch (Exception ex) when (IsFileError(ex)) { finished.Add((entry.Name, ex)); }
            }
            return finished;
        }

        /// <summary>
        /// Keeps the codeplug and a setup by date. Nothing is added when the last one kept is the same.
        /// </summary>
        internal void KeepInHistory(CodeplugEntry entry, JObject setup)
        {
            string history = Path.Combine(entry.Folder, HISTORY);
            Directory.CreateDirectory(history);
            List<string> All() => Directory.GetDirectories(history).OrderBy(path => path, StringComparer.Ordinal).ToList();
            byte[] codeplug = File.ReadAllBytes(entry.CodeplugPath), data = SetupData(setup, entry);
            static bool Has(string folder, string name, byte[] data) => TryRead(Path.Combine(folder, name)) is byte[] kept && kept.AsSpan().SequenceEqual(data);
            if (All().LastOrDefault() is string last && Has(last, CODEPLUG, codeplug) && Has(last, ConsoleSetup.FILE_NAME, data))
                return;
            string folder = FreeDate(history, string.Empty);
            Directory.CreateDirectory(folder);
            Write(Path.Combine(folder, CODEPLUG), codeplug);
            Write(Path.Combine(folder, ConsoleSetup.FILE_NAME), data);
            Prune(All(), path => Directory.Delete(path, true));
        }

        /// <returns>The codeplug under its new name, and the version of console.json it is now.</returns>
        internal (CodeplugEntry Entry, string Digest) Rename(CodeplugEntry entry, string name, JObject setup, string over)
        {
            name = name.Trim();
            if (Entries().Any(other => !other.Is(entry.Id) && SameName(other.Name, name)))
                throw Refuse($"There is already a codeplug named \"{name}\".");
            CodeplugEntry renamed = entry with { Name = name };
            return (renamed, WriteSetup(setup, renamed, over));
        }

        /*
        ** Sharing
        */

        /// <summary>
        /// The codeplug without passwords, keys or stream sign-ins, for whoever fills in their own. Only settings the
        /// console knows are taken over, and no comments: a password can be in either.
        /// </summary>
        internal static CodeplugDocument WithoutSecrets(CodeplugDocument document)
        {
            static YamlMapping Only(YamlMapping from, string[] keys, string[] secret = null, string[] blank = null)
            {
                var only = new YamlMapping();
                foreach (YamlEntry entry in from.Entries.Where(entry => keys.Contains(entry.Key) && secret?.Contains(entry.Key) != true && entry.Value is YamlScalar))
                    only.Entries.Add(new YamlEntry { Key = entry.Key, Value = blank?.Contains(entry.Key) == true && !string.IsNullOrEmpty(from.Text(entry.Key)) ? YamlScalar.Quoted("") : entry.Value });
                return only;
            }
            static YamlList List(IEnumerable<YamlItem> items, Func<YamlMapping, YamlMapping> change) => new YamlList
            {
                Items = items.Where(item => item.Mapping != null).Select(item => new YamlItem(change(item.Mapping))).ToList()
            };

            YamlMapping root = Only(document.Root, CodeplugDocument.Order.Root, secret: new[] { "keyFile" });
            root.Put("systems", List(document.Systems, system =>
            {
                YamlMapping only = Only(system, CodeplugDocument.Order.System, blank: new[] { "password", "presharedKey", "kmfPresharedKey" });
                if (system.Items("ridAlias").Count > 0)
                    only.Put("ridAlias", List(system.Items("ridAlias"), alias => Only(alias, new[] { "alias", "rid" })));
                return only;
            }), CodeplugDocument.Order.Root);
            root.Put("groups", List(document.Groups, group => Only(group, CodeplugDocument.Order.Group)), CodeplugDocument.Order.Root);
            root.Put("zones", List(document.Zones, zone =>
            {
                YamlMapping only = Only(zone, CodeplugDocument.Order.Zone);
                only.Put("channels", List(zone.Items("channels"), channel => Only(channel, CodeplugDocument.Order.Channel)));
                if (zone.Items("web_streams").Count > 0)
                {
                    only.Put("web_streams", List(zone.Items("web_streams"), stream =>
                    {
                        YamlMapping copy = Only(stream, CodeplugDocument.Order.Stream, secret: new[] { "authUsername", "authPassword" });
                        if (stream.Text("url") is string url)
                            copy.Set("url", WithoutSignIn(url));
                        return copy;
                    }));
                }
                return only;
            }), CodeplugDocument.Order.Root);
            root.Entries[0].Before = CodeplugDocument.Notice.Append(string.Empty).ToList();
            return new CodeplugDocument(root);
        }

        /// <summary>
        /// A stream's address without a name and password in it, or anything after "?", where an access token would be.
        /// </summary>
        internal static string WithoutSignIn(string url)
        {
            string plain = url.Split('?', '#')[0];
            int scheme = plain.IndexOf("://", StringComparison.Ordinal), start = scheme < 0 ? 0 : scheme + 3, end = plain.IndexOf('/', start);
            string host = end < 0 ? plain.Substring(start) : plain.Substring(start, end - start);
            return plain.Substring(0, start) + host.Substring(host.LastIndexOf('@') + 1) + (end < 0 ? string.Empty : plain.Substring(end));
        }

        /// <summary>The codeplug file on its own.</summary>
        internal static void ExportCodeplug(CodeplugEntry entry, string path, bool secrets)
        {
            byte[] data = File.ReadAllBytes(entry.CodeplugPath);
            if (!secrets)
                data = Encoding.UTF8.GetBytes(WithoutSecrets(CodeplugDocument.Read(CodeplugDocument.Decode(data))).ToYaml());
            Write(path, data);
        }

        /// <summary>
        /// Tones whose file isn't in the folder are said to be in it all the same: a path to anywhere else would be opened
        /// on the computer the codeplug goes to, and tells that computer how this one is set up.
        /// </summary>
        private static JObject Confined(JObject setup, CodeplugEntry entry)
        {
            var confined = (JObject)setup.DeepClone();
            foreach (JObject tone in ConsoleSetup.Tones(confined))
            {
                string path = tone.Value<string>("FilePath") ?? string.Empty;
                if (path.Length == 0 || ConsoleSetup.Child(entry.Folder, path) != null)
                    continue;
                string name = path.Split('/', '\\').Last();
                tone["FilePath"] = name.Length == 0 || name == ".." ? string.Empty : $"{TONES}/{SafeName(name)}";
            }
            return confined;
        }

        /// <summary>
        /// Everything in one .zip: codeplug, setup, tone files, and the alias and key files. Without secrets, the key file
        /// and settings this version doesn't know stay out too.
        /// </summary>
        internal static void Export(CodeplugEntry entry, JObject setup, string zip, bool secrets)
        {
            string work = Path.Combine(Path.GetTempPath(), "dvmconsole-export-" + Guid.NewGuid().ToString("N")), packed = work + ".zip";
            Directory.CreateDirectory(work);
            try
            {
                var copy = new CodeplugEntry(work, entry.Name, null);
                CopyCodeplug(entry.CodeplugPath, copy, change: secrets ? null : WithoutSecrets);
                // Tone files in the codeplug's own folder have a path from there.
                var absolute = (JObject)(secrets ? setup : ConsoleSetup.OnlyKnown(setup)).DeepClone();
                foreach (JObject tone in ConsoleSetup.Tones(absolute))
                    tone["FilePath"] = ConsoleSetup.Child(entry.Folder, tone.Value<string>("FilePath")) ?? tone["FilePath"];
                Write(copy.SetupPath, SetupData(Confined(WithOwnTones(absolute, copy, _ => true), copy), copy));
                ZipFile.CreateFromDirectory(work, packed, CompressionLevel.Optimal, false, Encoding.UTF8);
                File.Copy(packed, zip, true);
            }
            finally
            {
                DeleteFolder(work);
                try { File.Delete(packed); }
                catch (Exception ex) when (IsFileError(ex)) { }
            }
        }

        /// <summary>
        /// Takes an exported .zip into the library. Its patches and timed announcements arrive switched off: the console it
        /// came from may still be running them, and two consoles must not both transmit them.
        /// </summary>
        internal CodeplugEntry ImportBundle(string zip)
        {
            string work = Path.Combine(Path.GetTempPath(), "dvmconsole-import-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                Unpack(zip, work);
                string source = Path.Combine(work, CODEPLUG);
                if (!File.Exists(source))
                    throw Refuse($"{Path.GetFileName(zip)} has no {CODEPLUG} in it.");
                JObject file = ReadFile(work);
                if (file != null)
                    ConsoleSetup.Settings(file);
                string name = file?["Name"]?.Type == JTokenType.String ? file.Value<string>("Name") : null;
                return Make(string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(zip) : name, entry =>
                {
                    CopyCodeplug(source, entry, within: work);
                    string tones = Path.Combine(work, TONES);
                    foreach (string tone in Directory.Exists(tones) ? Directory.GetFiles(tones, "*", SearchOption.AllDirectories) : Array.Empty<string>())
                        Write(Path.Combine(entry.Folder, Path.GetRelativePath(work, tone)), File.ReadAllBytes(tone));
                    JObject setup = file ?? ConsoleSetup.Empty();
                    foreach (JObject tone in ConsoleSetup.Tones(setup).Where(tone => ConsoleSetup.Child(work, tone.Value<string>("FilePath")) != null))
                        tone["FilePath"] = SafePath(tone.Value<string>("FilePath"));
                    Write(entry.SetupPath, SetupData(ConsoleSetup.Disarmed(Confined(setup, entry), out _), entry));
                });
            }
            finally { DeleteFolder(work); }
        }

        /// <summary>A path in an archive with names Windows takes; another console may have made it.</summary>
        private static string SafePath(string path) => string.Join('/', path.Replace('\\', '/').Split('/').Select(part => part is "" or "." or ".." ? part : SafeName(part)));

        private static void Unpack(string zip, string folder)
        {
            string name = Path.GetFileName(zip);
            try
            {
                using ZipArchive archive = new ZipArchive(File.OpenRead(zip), ZipArchiveMode.Read, false, Encoding.UTF8);
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if ((entry.ExternalAttributes >> 16 & 0xF000) == 0xA000)
                        throw Refuse($"{name} contains links, which an exported codeplug never does.");
                    if (entry.IsEncrypted)
                        throw Refuse($"{name} has a password on it. Unpack it first, then open the codeplug in it.");
                    string path = SafePath(entry.FullName);
                    if (path.Length == 0 || path is "./")
                        continue;
                    if (ConsoleSetup.Child(folder, path) is not string target)
                        throw Refuse($"{name} contains a file that would be written outside its folder.");
                    if (path.EndsWith('/'))
                    {
                        Directory.CreateDirectory(target);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target, true);
                }
            }
            catch (InvalidDataException ex) when (!ex.Message.StartsWith(name, StringComparison.Ordinal))
            {
                throw Refuse($"{name} isn't a .zip file, or it is damaged.");
            }
        }

        /*
        ** Files
        */

        private static string ToText(byte[] data) => CodeplugDocument.Decode(data);

        private static byte[] TryRead(string path)
        {
            try { return File.ReadAllBytes(path); }
            catch (Exception ex) when (IsFileError(ex) || ex is ArgumentException) { return null; }
        }

        private static bool SameContents(string left, string right) => TryRead(left) is byte[] a && TryRead(right) is byte[] b && a.AsSpan().SequenceEqual(b);

        private static void Write(string path, string text) => Write(path, Encoding.UTF8.GetBytes(text));

        /// <summary>
        /// Replaces a file in one step: it is there as it was, or as it is now.
        /// </summary>
        private static void Write(string path, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                {
                    stream.Write(data);
                    stream.Flush(true);
                }
                Retry(() => File.Move(temporary, path, true));
            }
            finally
            {
                try { File.Delete(temporary); }
                catch (Exception ex) when (IsFileError(ex)) { }
            }
        }

        private static void MoveFolder(string from, string to) => Retry(() => Directory.Move(from, to));

        private static void DeleteFolder(string folder)
        {
            try
            {
                if (Directory.Exists(folder))
                    Retry(() => Directory.Delete(folder, true));
            }
            catch (Exception ex) when (IsFileError(ex)) { }
        }

        /// <summary>A virus scanner or the search index may hold a new file for a moment.</summary>
        private static void Retry(Action action)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    action();
                    return;
                }
                catch (Exception ex) when (attempt < 8 && OperatingSystem.IsWindows() && (ex is IOException or UnauthorizedAccessException))
                {
                    Thread.Sleep(25 * attempt);
                }
            }
        }
    }
}
