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
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Newtonsoft.Json;

namespace dvmconsole.Controls
{
    /// <summary>
    /// The buttons at the bottom right of every window, so that they do the same everywhere.
    /// Save keeps the window open and says "Saved" in green until the next edit, or in red why it couldn't. Enter presses it.
    /// Close closes the window, and asks first when there are unsaved edits. Esc and the title bar's button do the same.
    /// </summary>
    public partial class WindowButtons : UserControl
    {
        /// <summary>The open ones with a Save button, for the question at quit.</summary>
        private static readonly List<WindowButtons> editing = new();

        // RequerySuggested keeps only a weak reference.
        private readonly EventHandler afterInput;
        private Window window;
        private Func<object> edits;
        private Func<string> save;
        private Func<bool> commit;
        private string savedText;
        /// <summary>The edits as they were last loaded or saved, and as they were when the note was shown.</summary>
        private string saved;
        private string noted;

        public WindowButtons()
        {
            InitializeComponent();
            afterInput = (_, _) =>
            {
                if (Snapshot() != noted)
                    HideNote();
            };
            Loaded += (_, _) => Attach();
        }

        private static MainWindow Console => Application.Current?.MainWindow as MainWindow;

        /// <summary>
        /// Adds the Save button. What the window shows now counts as saved.
        /// </summary>
        /// <param name="edits">What Save keeps, as the window shows it now. It is compared as JSON.</param>
        /// <param name="save">Saves, and returns null or why it couldn't.</param>
        /// <param name="commit">Finishes an edit still open in a table. False when it isn't valid.</param>
        /// <param name="savedText">What to say once it is saved.</param>
        internal void Edit(Func<object> edits, Func<string> save, Func<bool> commit = null, string savedText = "Saved")
        {
            this.edits = edits;
            this.save = save;
            this.commit = commit;
            this.savedText = savedText;
            SaveButton.Visibility = Visibility.Visible;
            SaveButton.IsDefault = true;
            MarkSaved();
        }

        /// <summary>
        /// What the window shows now is what is saved.
        /// </summary>
        internal void MarkSaved() => saved = Snapshot();

        internal bool CanSave
        {
            set => SaveButton.IsEnabled = value;
        }

        internal bool HasUnsavedEdits => edits != null && Snapshot() != saved;

        /// <summary>
        /// Shows that something was saved, until the next edit.
        /// </summary>
        internal void ShowSaved(string text) => ShowNote(text, "ConsoleIconGreen");

        /// <summary>
        /// Shows why something couldn't be done, until the next edit.
        /// </summary>
        internal void ShowError(string text) => ShowNote(text, "ConsoleIconRed");

        internal void ShowInfo(string text) => ShowNote(text, "MaterialDesignBody");

        internal void HideNote()
        {
            CommandManager.RequerySuggested -= afterInput;
            NoteText.Visibility = Visibility.Collapsed;
        }

        private void ShowNote(string text, string brush)
        {
            NoteText.Text = text;
            NoteText.SetResourceReference(TextBlock.ForegroundProperty, brush);
            NoteText.Visibility = Visibility.Visible;
            noted = Snapshot();
            CommandManager.RequerySuggested -= afterInput;
            CommandManager.RequerySuggested += afterInput;
        }

        /// <summary>
        /// Before quitting, asks about the unsaved edits of every open window. False to stay.
        /// </summary>
        internal static bool MayQuit()
        {
            foreach (WindowButtons buttons in editing.Where(buttons => buttons.HasUnsavedEdits).ToList())
            {
                buttons.window.Activate();
                if (!buttons.MayLeave(" before quitting"))
                    return false;
            }
            return true;
        }

        private string Snapshot() => edits == null ? null : JsonConvert.SerializeObject(edits());

        private void Attach()
        {
            if (window != null || Window.GetWindow(this) is not Window owner)
                return;
            window = owner;
            window.KeyDown += Window_KeyDown;
            window.Closing += Window_Closing;
            if (edits != null)
                editing.Add(this);
            window.Closed += (_, _) =>
            {
                HideNote();
                editing.Remove(this);
            };
        }

        /// <summary>
        /// Esc also releases PTT: while this console is keyed it does that, and the window stays open.
        /// </summary>
        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Handled || e.Key != Key.Escape || Keyboard.Modifiers != ModifierKeys.None)
                return;
            e.Handled = true;
            // A repeat is the same press, still held from releasing PTT or from answering a question.
            if (!e.IsRepeat && Console?.ReleasePttIfKeyed() != true)
                window.Close();
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            // MayQuit has already asked, and the window can't stay open anyway.
            if (!e.Cancel && Console?.IsEnding != true && !MayLeave(string.Empty))
                e.Cancel = true;
        }

        private bool MayLeave(string before)
        {
            if (edits == null || Commit() && !HasUnsavedEdits)
                return true;
            return ConfirmWindow.Choose(window, $"Save the changes in {window.Title}{before}?", null, "Save", "Don't Save") switch
            {
                true => TrySave(),
                false => true,
                null => false
            };
        }

        /// <summary>
        /// Takes over what is still being typed: some fields only do so when they lose the focus.
        /// </summary>
        private bool Commit()
        {
            if (window?.IsActive == true && FocusManager.GetFocusedElement(window) is UIElement focused && focused != SaveButton)
            {
                CloseButton.Focus();
                bool valid = commit?.Invoke() != false;
                // A table's field is gone once its edit is finished. Enter must not press Close then.
                (focused.IsVisible ? focused : SaveButton).Focus();
                return valid;
            }
            return commit?.Invoke() != false;
        }

        private bool TrySave()
        {
            Commit();
            string problem = save();
            if (problem != null)
            {
                ShowError(problem);
                return false;
            }
            MarkSaved();
            ShowSaved(savedText);
            return true;
        }

        private void Save_Click(object sender, RoutedEventArgs e) => TrySave();

        private void Close_Click(object sender, RoutedEventArgs e) => window?.Close();
    } // public partial class WindowButtons : UserControl
} // namespace dvmconsole.Controls
