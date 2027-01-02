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
using System.Windows;
using System.Windows.Controls;
using dvmconsole.Controls;
using Microsoft.VisualBasic.FileIO;
using Button = System.Windows.Controls.Button;
using MenuItem = System.Windows.Controls.MenuItem;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace dvmconsole
{
    /// <summary>
    /// The File menu's and the editor's commands for the codeplugs the console keeps, with the dialogs and questions around
    /// them. A configuration in the code is such a codeplug with its setup; what people read says "codeplug".
    /// </summary>
    public partial class MainWindow
    {
        private const int START_SCREEN_RECENTS = 8;

        private ConfigurationSetup configurationSetup;
        private CodeplugEditor codeplugEditor;
        private CodeplugEditorWindow codeplugEditorWindow;
        /// <summary>The open codeplug as the console keeps it; null for one that runs straight from its file.</summary>
        private CodeplugEntry openCodeplug;
        private bool isRunningCodeplugCommand;
        /// <summary>Which codeplug was last chosen to be opened, made or closed, counted up. Slow work looks whether that is
        /// still the same before it puts anything in its place.</summary>
        private int codeplugChoice;
        /// <summary>An edit of the open codeplug was saved, but the console still runs the earlier one.</summary>
        private bool codeplugNeedsReload;
        private bool isSessionEnding;

        internal enum CodeplugExport { File, FileWithoutPasswords, Bundle, BundleWithoutPasswords }

        private void InitializeCodeplugs()
        {
            var credentials = new EkcCredentialStore(SettingsManager.UserAppDataPath);
            configurationSetup = new ConfigurationSetup(settingsManager, Path.Combine(SettingsManager.UserAppDataPath, "Configurations"),
                (from, to) =>
                {
                    if (credentials.Load(from) is string password)
                        credentials.Save(to, password);
                },
                // With its dialogs, Windows asks before it deletes something for good because the Recycle Bin can't take it.
                folder => FileSystem.DeleteDirectory(folder, UIOption.AllDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException));
            codeplugEditor = new CodeplugEditor(configurationSetup, () => Codeplug?.SourcePath);
            tarManager.SettingsOfCodeplug = id => configurationSetup.Library.RecordingSettings(id);
            System.Windows.Application.Current.SessionEnding += SessionEnding;
        }

        internal CodeplugEntry OpenCodeplug => openCodeplug;

        private Window QuestionOwner => codeplugEditorWindow?.IsActive == true ? codeplugEditorWindow : this;

        /// <summary>What people call the codeplug at a path.</summary>
        private string CodeplugNameOf(string path) => configurationSetup?.Library.EntryFor(path)?.Name ?? Path.GetFileName(path);

        /*
        ** Running a command
        */

        /// <summary>
        /// Runs one command at a time, and none while a codeplug is being loaded or a PTT key's resource is being picked.
        /// </summary>
        /// <returns>False when it couldn't run.</returns>
        private async Task<bool> RunCodeplugCommand(string failure, Func<Task> command)
        {
            if (isRunningCodeplugCommand || isShuttingDown || isReloadingResources || isReadingCodeplug || editingPttKeybinds)
                return false;
            isRunningCodeplugCommand = true;
            try { await command(); }
            catch (Exception ex) when (CodeplugLibrary.IsFileError(ex))
            {
                Log.WriteWarning($"{failure}. {ex.Message}");
                if (!isShuttingDown)
                    ConfirmWindow.Tell(QuestionOwner, failure, ex.Message);
            }
            catch (Exception ex)
            {
                Log.StackTrace(ex, false);
                if (!isShuttingDown)
                    ConfirmWindow.Tell(QuestionOwner, failure, "Something unexpected went wrong. The debug log has the details.");
            }
            finally { isRunningCodeplugCommand = false; }
            return true;
        }

        /// <summary>
        /// What this console is transmitting, for a question before it is cut off; null for nothing. Received calls don't count.
        /// </summary>
        private string TransmissionInProgress()
        {
            List<ChannelBox> cards = GetPttResourceCards();
            lock (patchPttSync)
            {
                if (activePatchPttTargets.Count > 0 || cards.Any(card => card.IsOperatorTransmitting))
                    return "You are transmitting.";
            }
            lock (toneTransmitSync)
            {
                if (activeToneTransmitCancels.Count > 0)
                    return "A tone is being sent.";
            }
            return cards.Any(card => card.PatchForwardingTxState) ? "A patch is forwarding a call." : null;
        }

        /// <summary>
        /// Asks first when one of this console's transmissions would be cut off.
        /// </summary>
        private bool MayInterrupt(string question, string ending, string action) => TransmissionInProgress() is not string work ||
            ConfirmWindow.Choose(QuestionOwner, question, $"{work} {ending}", action, null) == true;

        private bool MayOpenAnother(string action) => MayInterrupt("Open another codeplug now?", "Opening another codeplug ends it.", action);

        /// <summary>
        /// Asks about unsaved changes in the editor.
        /// </summary>
        /// <param name="before">What happens next.</param>
        /// <param name="closing">The open codeplug is closed right after, so saving it only writes it, without reconnecting
        /// first. The caller then has to close it, or load it again when <see cref="codeplugNeedsReload"/> is set.</param>
        /// <returns>False to stay.</returns>
        private async Task<bool> SettleEditorAsync(string before, bool closing = false)
        {
            if (!codeplugEditor.IsDirty)
                return true;
            string name = codeplugEditor.Entry.Name;
            if (codeplugEditor.Errors.FirstOrDefault() is CodeplugProblem error)
            {
                if (ConfirmWindow.Choose(QuestionOwner, $"\"{name}\" has unsaved changes that can't be saved yet",
                    $"{CodeplugEditor.Sentence(error.Message)}\n\nGo back and correct the error, or continue without saving.", "Go Back", "Don't Save", cancels: false) != false)
                {
                    ShowCodeplugEditor();
                    return false;
                }
                DropEdits();
                return true;
            }

            bool reconnects = codeplugEditor.IsOpenInConsole && !closing;
            bool? answer = ConfirmWindow.Choose(QuestionOwner, $"Save the changes to \"{name}\" before {before}?",
                reconnects ? "Saving reconnects to every FNE system." : null, "Save", "Don't Save");
            if (answer == null)
                return false;
            if (answer == false)
            {
                DropEdits();
                return true;
            }
            if (reconnects)
                return await SaveOpenCodeplugAsync();
            bool open = codeplugEditor.IsOpenInConsole;
            if (!SaveEdits(out Action use))
            {
                ShowCodeplugEditor();   // it says why
                return false;
            }
            use?.Invoke();
            codeplugNeedsReload |= open;
            return true;
        }

        /// <summary>
        /// Asks everything there is to ask before the open codeplug gives way to another, then opens that one.
        /// </summary>
        /// <returns>False when the answer was to stay.</returns>
        private async Task<bool> ReplaceCodeplugAsync(Func<bool> mayInterrupt, string before, Func<Task> open)
        {
            if (!mayInterrupt() || !await SettleEditorAsync(before, closing: true))
                return false;
            try { await open(); }
            finally
            {
                // The edit was saved, but the other codeplug couldn't be opened.
                if (codeplugNeedsReload && Codeplug != null && !isShuttingDown)
                    await LoadCodeplug(Codeplug.SourcePath);
            }
            return true;
        }

        /*
        ** Opening
        */

        internal async void OpenCodeplug_Click(object sender, RoutedEventArgs e)
        {
            // Not while a command that asks something is running: a second dialog would open over it.
            if (isRunningCodeplugCommand || editingPttKeybinds)
                return;
            var dialog = new OpenFileDialog
            {
                Title = "Open Codeplug",
                Filter = "Codeplugs (*.yml;*.yaml;*.json;*.zip)|*.yml;*.yaml;*.json;*.zip|All Files (*.*)|*.*",
                InitialDirectory = await FolderToOpenFromAsync()
            };
            if (dialog.ShowDialog(QuestionOwner) == true)
                await OpenCodeplugFileAsync(dialog.FileName);
        }

        /// <summary>
        /// Where the open codeplug came from, or else the one used last that came from a file; not the console's own folder.
        /// </summary>
        private async Task<string> FolderToOpenFromAsync()
        {
            List<string> folders = RecentCodeplugs().Select(entry => configurationSetup.Library.OpenedFrom(entry)?.Path)
                .Where(path => path != null).Select(Path.GetDirectoryName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            // A network drive that is away can take long to say so.
            Task<string> found = Task.Run(() => folders.FirstOrDefault(Directory.Exists));
            await Task.WhenAny(found, Task.Delay(1500));
            return found.IsCompletedSuccessfully && found.Result != null ? found.Result : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }

        /// <summary>
        /// Opens a file: File > Open Codeplug, the toolbar, the start screen and a drop.
        /// </summary>
        private async Task OpenCodeplugFileAsync(string path)
        {
            string name = Path.GetFileName(path), failure = $"\"{name}\" can't be opened";
            if (!Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                await RunCodeplugCommand(failure, () => OpenCodeplugAsync(path));
                return;
            }

            // Unpacked while the console goes on working. Whether to open it now is asked after that, as things are then.
            CodeplugEntry unpacked = null;
            int mine = 0;
            if (!await RunCodeplugCommand(failure, () => { mine = ++codeplugChoice; return Task.CompletedTask; }))
                return;
            CodeplugLibrary library = configurationSetup.Library;
            try { unpacked = await Task.Run(() => library.ImportBundle(path)); }
            catch (Exception ex)
            {
                await RunCodeplugCommand(failure, () => throw ex);
                return;
            }
            bool opened = false, ran = mine == codeplugChoice && await RunCodeplugCommand(failure, async () =>
                await ReplaceCodeplugAsync(() => MayOpenAnother("Open"), "opening another", async () =>
                {
                    CodeplugEntry entry = configurationSetup.Imported(unpacked, path);
                    opened = true;
                    await OpenAndLoadAsync(entry.CodeplugPath);
                }));
            if (!opened)
                CodeplugLibrary.Discard(unpacked);
            if (!ran && !isShuttingDown)
                ShowOperatorNotice($"{name} wasn't opened, because something else was chosen while it was being unpacked.");
        }

        /// <summary>One from a list of recent ones.</summary>
        internal Task OpenRecentCodeplugAsync(CodeplugEntry entry) => RunCodeplugCommand($"\"{entry.Name}\" can't be opened", async () =>
        {
            if (openCodeplug?.Is(entry.Id) != true && StillThere(entry))
                await OpenCodeplugAsync(entry.CodeplugPath);
        });

        /// <summary>
        /// When a codeplug's folder was moved or deleted outside the console, says so and makes the lists anew.
        /// </summary>
        private bool StillThere(CodeplugEntry entry)
        {
            if (configurationSetup.Library.Entry(entry.Id) != null)
                return true;
            UpdateEmptyConsole();
            codeplugEditor.RaiseChanged();
            ConfirmWindow.Tell(QuestionOwner, $"\"{entry.Name}\" not found", "Its folder was moved or deleted. " +
                "Reopen the original file with File > Open Codeplug.");
            return false;
        }

        /// <summary>
        /// What there is to say about a file or kept codeplug before it is opened. It reads the file it came from, which
        /// may be on a network drive.
        /// </summary>
        private (CodeplugEntry Kept, string Problem, bool CanFix) LookAt(string path)
        {
            CodeplugLibrary library = configurationSetup.Library;
            CodeplugEntry kept = library.EntryFor(path) ?? library.EntryOpenedFrom(path);
            if (kept != null)
            {
                library.Settle(kept);
                // A copy whose file has changed is read again, so what is wrong with the copy doesn't matter.
                if (library.StateOf(kept) != CodeplugLibrary.FileState.Same)
                    return (kept, null, false);
            }
            string file = kept?.CodeplugPath ?? path;
            try
            {
                CodeplugLoader.Load(file);
                return (kept, null, false);
            }
            catch (InvalidDataException loadError)
            {
                try
                {
                    // Readable, but with something wrong in it that the editor can show, so in the editor's words.
                    CodeplugDocument document = CodeplugDocument.Read(CodeplugDocument.Decode(File.ReadAllBytes(file)));
                    string why = CodeplugChecker.Check(document).FirstOrDefault(problem => problem.IsError && !problem.Loads)?.Message;
                    return (kept, why == null ? loadError.Message : CodeplugEditor.Sentence(why), why != null);
                }
                catch (Exception ex) when (CodeplugLibrary.IsFileError(ex)) { return (kept, loadError.Message, false); }
            }
        }

        private async Task OpenCodeplugAsync(string path)
        {
            codeplugChoice++;
            (CodeplugEntry kept, string problem, bool canFix) = await Task.Run(() => LookAt(path));
            if (isShuttingDown)
                return;
            string name = kept?.Name ?? Path.GetFileName(path);
            if (canFix)
            {
                if (ConfirmWindow.Choose(QuestionOwner, $"\"{name}\" can't be opened yet", problem, "Open in Editor", null) != true ||
                    !await SettleEditorAsync("opening another"))
                    return;
                codeplugEditor.Open(kept ?? configurationSetup.Import(path));
                codeplugEditor.ShowFirstError();
                ShowCodeplugEditor();
                return;
            }
            if (problem != null)
            {
                ConfirmWindow.Tell(QuestionOwner, $"\"{name}\" can't be opened", problem);
                return;
            }
            await ReplaceCodeplugAsync(() => MayOpenAnother("Open"), "opening another", () => OpenAndLoadAsync(path));
        }

        /// <summary>
        /// Finds the console's copy of a file, making one when it is new, and loads it.
        /// </summary>
        private async Task<bool> OpenAndLoadAsync(string path)
        {
            string kept = configurationSetup.Open(path, WhichToUse, out string problem);
            bool loaded = await LoadCodeplug(kept);
            if (loaded && !isShuttingDown)
                noSaveSettingsOnClose = false;
            if (loaded && problem != null)
                loadErrorBanner.Message = problem;
            return loaded;
        }

        /// <summary>
        /// The file and the console's copy were both changed. True for the file; null to decide later.
        /// </summary>
        private bool? WhichToUse(string file, CodeplugEntry entry) => ConfirmWindow.Choose(QuestionOwner, $"\"{file}\" and \"{entry.Name}\" were both changed",
            "The file and the console's copy have both changed. Using the file moves the console's copy to History.",
            "Keep Console Copy", "Use File", cancels: false) switch { true => false, false => true, null => null };

        /// <summary>
        /// At launch: finishes a save that was cut short, then opens the last codeplug.
        /// </summary>
        private async Task<bool> OpenStartupCodeplugAsync()
        {
            string path = null;
            try
            {
                configurationSetup.FinishInterruptedSaves();
                path = FindStartupCodeplug();
                if (path == null)
                    return false;
                // The file it came from may be on a network drive that is away. The console goes on drawing meanwhile.
                await Task.Run(() =>
                {
                    CodeplugLibrary library = configurationSetup.Library;
                    if (library.EntryFor(path) is CodeplugEntry kept)
                        library.StateOf(kept);
                });
                return await OpenAndLoadAsync(path);
            }
            catch (Exception ex) when (CodeplugLibrary.IsFileError(ex))
            {
                Log.WriteWarning($"The last codeplug was not loaded. {ex.Message}");
                loadErrorBanner.Message = $"{(path == null ? "The last codeplug" : CodeplugNameOf(path))} was not loaded. {ex.Message}";
                return false;
            }
        }

        /*
        ** Reloading and closing
        */

        /// <summary>
        /// Loads the codeplug again. If the file it was opened from has changed, that is read again.
        /// </summary>
        private async void ReloadCodeplug_Click(object sender, RoutedEventArgs e) => await RunCodeplugCommand("The codeplug couldn't be reloaded", async () =>
        {
            if (string.IsNullOrEmpty(Codeplug?.SourcePath))
                return;
            string path = Codeplug.SourcePath;
            await Task.Run(() => LookAt(path));
            if (!isShuttingDown)
                await ReplaceCodeplugAsync(() => MayInterrupt("Reload now?", "Reloading reconnects to the FNE systems, which ends it.", "Reload"),
                    "reloading", () => OpenAndLoadAsync(path));
        });

        /// <summary>
        /// Disconnects and returns to an empty console, which also stays empty at the next start.
        /// </summary>
        private async void CloseCodeplug_Click(object sender, RoutedEventArgs e) => await RunCodeplugCommand("The codeplug couldn't be closed", async () =>
        {
            if (Codeplug == null || !MayInterrupt("Close the codeplug now?", "Closing the codeplug ends it.", "Close Codeplug") ||
                !await SettleEditorAsync("closing the codeplug", closing: true))
                return;
            codeplugChoice++;
            await CloseCodeplugAsync();
        });

        private async Task CloseCodeplugAsync()
        {
            patchGroupsWindow.EndMemberEdit(commitChanges: true);
            configurationSetup.StoreAtExit();
            await ReloadResourcesAsync((_, _) =>
            {
                UnloadCodeplugCore();
                // An empty codeplug builds the single default tab.
                Codeplug = new Codeplug();
                try { CreateTabsFromCodeplug(); }
                finally { Codeplug = null; }
                GenerateChannelWidgetsCore(new Dictionary<string, bool>(), new List<string>());
                settingsManager.LastCodeplugPath = string.Empty;
                settingsManager.SaveSettings();
                Log.WriteLine("Codeplug closed.");
            });
            if (Codeplug == null)
                codeplugNeedsReload = false;
            UpdateOpenCodeplug();
        }

        /// <summary>
        /// Before the console quits.
        /// </summary>
        /// <returns>False to stay.</returns>
        private async Task<bool> MayQuitAsync() => isSessionEnding ||
            MayInterrupt("Quit now?", "Quitting ends it.", "Quit") && WindowButtons.MayQuit() && await SettleEditorAsync("quitting", closing: true);

        /// <summary>
        /// The console is quitting, or Windows is shutting down: its windows close, and nothing more is asked.
        /// </summary>
        internal bool IsEnding => isShuttingDown || isSessionEnding;

        /// <summary>
        /// Windows is shutting down and waits only for this. Unsaved changes in the editor hold it up; nothing else is asked.
        /// </summary>
        private void SessionEnding(object sender, SessionEndingCancelEventArgs e)
        {
            if (isShuttingDown)
                return;
            if (codeplugEditor.IsDirty)
            {
                e.Cancel = true;
                Dispatcher.BeginInvoke(ShowCodeplugEditor);
                return;
            }
            isSessionEnding = true;
            if (noSaveSettingsOnClose || isReloadingResources)
                return;
            configurationSetup.StoreAtExit();
            settingsManager.SaveSettings();
        }

        /// <summary>
        /// After a codeplug was loaded, renamed or closed: what shows its name, lists or channels follows.
        /// </summary>
        private void UpdateOpenCodeplug()
        {
            if (isShuttingDown)
                return;
            openCodeplug = configurationSetup.Library.EntryFor(Codeplug?.SourcePath);
            RefreshToolbarAlertTones();
            settingsTransferWindow?.Transfer.SetZones(GetConfiguredZoneNames());
            audioSettingsWindow?.SetZones(Codeplug?.Zones);
            UpdateEmptyConsole();
            UpdateStatusBar();
            codeplugEditor.Follow();
        }

        /*
        ** Editing
        */

        private void ShowCodeplugEditor()
        {
            if (codeplugEditorWindow == null)
            {
                codeplugEditor.IsShown = true;
                codeplugEditorWindow = new CodeplugEditorWindow(this, codeplugEditor) { Owner = this };
                codeplugEditorWindow.Closed += (_, _) =>
                {
                    codeplugEditorWindow = null;
                    codeplugEditor.IsShown = false;
                };
                codeplugEditorWindow.Show();
            }
            if (codeplugEditorWindow.WindowState == WindowState.Minimized)
                codeplugEditorWindow.WindowState = WindowState.Normal;
            codeplugEditorWindow.Activate();
        }

        /// <summary>
        /// Always the open one. An unfinished new one is asked about first.
        /// </summary>
        private async void EditCodeplug_Click(object sender, RoutedEventArgs e) => await RunCodeplugCommand("The codeplug can't be edited", async () =>
        {
            if (Codeplug != null && openCodeplug == null)
            {
                ConfirmWindow.Tell(this, $"\"{Path.GetFileName(Codeplug.SourcePath)}\" can't be edited here",
                    "The console couldn't make its own copy of it, so it runs straight from the file. The debug log says why.");
                return;
            }
            codeplugEditor.IsShown = true;
            if (openCodeplug == null || codeplugEditor.Entry?.Is(openCodeplug.Id) == true)
                codeplugEditor.Follow();
            else if (await SettleEditorAsync($"editing \"{openCodeplug.Name}\""))
                codeplugEditor.Open(openCodeplug);
            ShowCodeplugEditor();
        });

        internal async void NewCodeplug_Click(object sender, RoutedEventArgs e) => await RunCodeplugCommand("The codeplug couldn't be made", async () =>
        {
            if (!await SettleEditorAsync("making a new one"))
                return;
            codeplugChoice++;
            codeplugEditor.Open(configurationSetup.Create());
            ShowCodeplugEditor();
        });

        /// <summary>
        /// The editor's one Save button. The open codeplug is loaded again with the changes; a new one becomes the open one.
        /// </summary>
        internal Task SaveEditedCodeplugAsync() => RunCodeplugCommand("The codeplug couldn't be saved", async () =>
        {
            if (codeplugEditor.Entry == null)
                return;
            if (codeplugEditor.IsOpenInConsole)
            {
                await SaveOpenCodeplugAsync();
                return;
            }
            if (!MayOpenAnother("Save and Open"))
                return;
            if (codeplugEditor.IsDirty)
            {
                if (!SaveEdits(out Action use))
                    return;
                use?.Invoke();
            }
            codeplugChoice++;
            await OpenAndLoadAsync(codeplugEditor.Entry.CodeplugPath);
            codeplugEditor.RaiseChanged();
        });

        /// <summary>
        /// Saves the editor's codeplug. The setup is saved with it, so an unfinished member edit in the Groups window goes in first.
        /// </summary>
        private bool SaveEdits(out Action use)
        {
            patchGroupsWindow.EndMemberEdit(commitChanges: true);
            return codeplugEditor.Save(out use);
        }

        private async Task<bool> SaveOpenCodeplugAsync()
        {
            if (!codeplugEditor.IsDirty)
                return true;
            if (!MayInterrupt("Save and reconnect now?", "Saving reconnects to the FNE systems, which ends it.", "Save") ||
                !SaveEdits(out Action use))
                return false;
            await LoadCodeplug(Codeplug.SourcePath, use, edited: true);
            return true;
        }

        internal Task DuplicateCodeplugAsync(CodeplugEntry entry) => RunCodeplugCommand($"\"{entry.Name}\" couldn't be duplicated", async () =>
        {
            if (StillThere(entry))
            {
                await ReplaceCodeplugAsync(() => MayOpenAnother("Duplicate and Open"), "duplicating it", async () =>
                {
                    codeplugChoice++;
                    CodeplugEntry copy = configurationSetup.Duplicate(configurationSetup.Library.Entry(entry.Id) ?? entry);
                    await OpenAndLoadAsync(copy.CodeplugPath);
                });
            }
        });

        internal Task DeleteCodeplugAsync(CodeplugEntry entry) => RunCodeplugCommand($"\"{entry.Name}\" couldn't be moved to the Recycle Bin", async () =>
        {
            if (!StillThere(entry))
                return;
            bool isOpen = openCodeplug?.Is(entry.Id) == true;
            string work = isOpen && TransmissionInProgress() is string transmission ? $"{transmission} That ends as well. " : string.Empty;
            if (!ConfirmWindow.Ask(QuestionOwner, $"Move \"{entry.Name}\" to the Recycle Bin?",
                (isOpen ? "This disconnects its FNE systems. " : string.Empty) + work +
                "Its layout, patches, tones and history are also moved to the Recycle Bin.", "Move to Recycle Bin"))
                return;
            codeplugChoice++;
            if (isOpen)
            {
                await CloseCodeplugAsync();
                if (Codeplug != null || isShuttingDown)
                    return;
            }
            bool deleted = false;
            try
            {
                configurationSetup.Delete(configurationSetup.Library.Entry(entry.Id) ?? entry);
                deleted = true;
            }
            catch (OperationCanceledException) { Log.WriteLine($"Codeplug '{entry.Name}' was kept."); }
            finally
            {
                if (!deleted && isOpen)
                    await OpenAndLoadAsync(entry.CodeplugPath);
            }
            if (deleted && codeplugEditor.Entry?.Is(entry.Id) == true)
                codeplugEditor.Leave();
            UpdateOpenCodeplug();
        });

        /// <summary>
        /// The editor's Revert button: back to the saved codeplug. A new one was never saved, so nothing is left of it.
        /// </summary>
        internal void RevertEditedCodeplug()
        {
            bool isNew = codeplugEditor.IsUnsavedNew;
            if (isNew && isRunningCodeplugCommand)
                return;
            if (codeplugEditor.IsDirty && !ConfirmWindow.Ask(QuestionOwner, isNew ? "Revert the new codeplug?" : "Revert to the saved codeplug?",
                isNew ? "It was never saved, so it will be removed." : "Changes you haven't saved will be lost.", "Revert"))
                return;
            DropEdits();
        }

        private void DropEdits()
        {
            if (!codeplugEditor.IsUnsavedNew)
            {
                codeplugEditor.Revert();
                return;
            }
            CodeplugLibrary.Discard(codeplugEditor.Entry);
            codeplugEditor.Leave();
        }

        /// <summary>
        /// Before the editor's window closes with unsaved changes. False to stay.
        /// </summary>
        internal async Task<bool> MayCloseEditorAsync()
        {
            bool mayClose = false;
            await RunCodeplugCommand("The codeplug couldn't be saved", async () => mayClose = await SettleEditorAsync("closing the window"));
            return mayClose;
        }

        /// <summary>The editor renamed a codeplug, which may be the open one.</summary>
        internal void CodeplugRenamed()
        {
            openCodeplug = configurationSetup.Library.EntryFor(Codeplug?.SourcePath);
            UpdateStatusBar();
            UpdateEmptyConsole();
        }

        internal void ShowGroupMembers()
        {
            if (Codeplug?.Groups?.Any(group => !string.IsNullOrWhiteSpace(group?.Name) && (group.IsPatchGroup() || group.IsMultiselectGroup())) == true)
                PatchGroups_Click(this, null);
            else
                ConfirmWindow.Tell(QuestionOwner, "Save the codeplug first", "Groups shows the groups that are in the saved codeplug.");
        }

        /*
        ** Exporting
        */

        internal static string ExportTitle(CodeplugExport kind) => kind switch
        {
            CodeplugExport.File => "Codeplug File (.yml)...",
            CodeplugExport.FileWithoutPasswords => "Codeplug File, No Passwords (.yml)...",
            CodeplugExport.Bundle => "Codeplug and Setup (.zip)...",
            _ => "Codeplug and Setup, No Passwords (.zip)..."
        };

        internal static string ExportHelp(CodeplugExport kind) =>
            (kind is CodeplugExport.Bundle or CodeplugExport.BundleWithoutPasswords ? "Includes its tab layouts, patches, tones and volumes. " : string.Empty) +
            (kind is CodeplugExport.File or CodeplugExport.Bundle ? "Contains FNE passwords and keys."
                : "Excludes passwords, keys, key file, stream sign-ins, comments, unrecognized settings and stream address parameters.");

        /// <summary>The four kinds, for a menu.</summary>
        internal IEnumerable<MenuItem> ExportItems(Func<CodeplugEntry> entry) => Enum.GetValues<CodeplugExport>().Select(kind =>
        {
            var item = new MenuItem { Header = ExportTitle(kind), ToolTip = ExportHelp(kind) };
            item.Click += async (_, _) =>
            {
                if (entry() is CodeplugEntry exported)
                    await ExportCodeplugAsync(exported, kind);
            };
            return item;
        });

        private Task ExportCodeplugAsync(CodeplugEntry entry, CodeplugExport kind) => RunCodeplugCommand($"\"{entry.Name}\" couldn't be exported", async () =>
        {
            if (!StillThere(entry))
                return;
            bool zip = kind is CodeplugExport.Bundle or CodeplugExport.BundleWithoutPasswords, secrets = kind is CodeplugExport.File or CodeplugExport.Bundle;
            string unsaved = codeplugEditor.IsDirty && codeplugEditor.Entry.Is(entry.Id) ? " Unsaved changes in the editor are not included." : string.Empty;
            if (ConfirmWindow.Choose(QuestionOwner, $"Export \"{entry.Name}\"?", ExportHelp(kind) + unsaved, "Export...", null) != true)
                return;
            var dialog = new SaveFileDialog
            {
                Title = "Export Codeplug",
                FileName = string.Join("-", entry.Name.Split(Path.GetInvalidFileNameChars())) + (zip ? ".zip" : ".yml"),
                Filter = zip ? "Codeplug with setup (*.zip)|*.zip" : "Codeplug (*.yml)|*.yml",
                InitialDirectory = await FolderToOpenFromAsync()
            };
            if (dialog.ShowDialog(QuestionOwner) != true)
                return;
            using CodeplugLibrary.Snapshot now = configurationSetup.TakeSnapshot(entry);
            string path = dialog.FileName;
            await Task.Run(() =>
            {
                if (zip)
                    CodeplugLibrary.Export(now.Entry, now.Setup, path, secrets);
                else
                    CodeplugLibrary.ExportCodeplug(now.Entry, path, secrets);
            });
            Log.WriteLine($"Exported codeplug '{entry.Name}' to {Path.GetFileName(path)}.");
            ShowOperatorNotice($"Exported \"{entry.Name}\" to {Path.GetFileName(path)}.", temporary: true);
        });

        /*
        ** Menus and lists
        */

        /// <summary>The codeplugs the console keeps, the last used first.</summary>
        internal List<CodeplugEntry> RecentCodeplugs()
        {
            try { return configurationSetup.Recent(Codeplug?.SourcePath); }
            catch (Exception ex) when (CodeplugLibrary.IsFileError(ex))
            {
                Log.WriteWarning($"The kept codeplugs can't be listed: {ex.Message}");
                return new List<CodeplugEntry>();
            }
        }

        /// <summary>A TextBlock keeps an underscore in a name from becoming an access key.</summary>
        private static MenuItem NamedItem(string name) => new() { Header = new TextBlock { Text = name } };

        private void FileMenu_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            // Opening a nested menu also raises this event.
            if (!ReferenceEquals(e.OriginalSource, menuFile))
                return;

            List<CodeplugEntry> recent = RecentCodeplugs();
            menuOpenRecent.IsEnabled = recent.Count > 0;
            menuOpenRecent.Items.Clear();
            var recycle = new MenuItem { Header = "_Move to Recycle Bin" };
            foreach (CodeplugEntry entry in recent)
            {
                MenuItem open = NamedItem(entry.Name);
                open.IsCheckable = open.IsChecked = openCodeplug?.Is(entry.Id) == true;
                open.Click += async (_, _) => await OpenRecentCodeplugAsync(entry);
                menuOpenRecent.Items.Add(open);
                MenuItem delete = NamedItem(entry.Name + "...");
                delete.Click += async (_, _) => await DeleteCodeplugAsync(entry);
                recycle.Items.Add(delete);
            }
            menuOpenRecent.Items.Add(new Separator());
            menuOpenRecent.Items.Add(recycle);

            menuExportCodeplug.IsEnabled = openCodeplug != null;
            menuExportCodeplug.Items.Clear();
            foreach (MenuItem item in ExportItems(() => openCodeplug))
                menuExportCodeplug.Items.Add(item);
        }

        /// <summary>
        /// Fills a list of recent codeplugs for the start screen and the editor's. A right click can also delete one.
        /// </summary>
        internal void FillRecentCodeplugs(System.Windows.Controls.Panel list)
        {
            list.Children.Clear();
            foreach (CodeplugEntry entry in RecentCodeplugs().Take(START_SCREEN_RECENTS))
            {
                var menu = new System.Windows.Controls.ContextMenu();
                var open = new MenuItem { Header = "_Open" };
                open.Click += async (_, _) => await OpenRecentCodeplugAsync(entry);
                var delete = new MenuItem { Header = "_Move to Recycle Bin..." };
                delete.Click += async (_, _) => await DeleteCodeplugAsync(entry);
                menu.Items.Add(open);
                menu.Items.Add(delete);
                var button = new Button
                {
                    Content = new TextBlock { Text = entry.Name, TextTrimming = TextTrimming.CharacterEllipsis },
                    ContextMenu = menu,
                    ToolTip = configurationSetup.Library.OpenedFrom(entry)?.Path
                };
                button.SetResourceReference(StyleProperty, "MaterialDesignFlatButton");
                button.Click += async (_, _) => await OpenRecentCodeplugAsync(entry);
                list.Children.Add(button);
            }
        }
    }
}
