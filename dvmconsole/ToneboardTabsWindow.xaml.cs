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

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace dvmconsole
{
    /// <summary>
    /// Creates, renames and deletes Toneboard tabs. The changes are saved at once, without the tone manager's other edits.
    /// A tab is stored only on the tones that use it.
    /// </summary>
    public partial class ToneboardTabsWindow : Window
    {
        private sealed record TabRow(string Name, int Count)
        {
            public string Tones => Count == 0 ? "No tones" : Count == 1 ? "1 tone" : $"{Count} tones";
        }

        private readonly IReadOnlyCollection<AlertToneManagerWindow.AlertToneManagerItem> tones;
        private readonly List<string> tabs;
        private readonly Action<string, string> change;

        /// <summary>
        /// Initializes a new instance of the <see cref="ToneboardTabsWindow"/> class.
        /// </summary>
        /// <param name="tones">The tone manager's tones.</param>
        /// <param name="tabs">The Toneboard tabs it offers, changed in place.</param>
        /// <param name="change">Gives a tab another name on every tone, or takes the tones off it when that is null.</param>
        public ToneboardTabsWindow(IReadOnlyCollection<AlertToneManagerWindow.AlertToneManagerItem> tones, List<string> tabs, Action<string, string> change)
        {
            InitializeComponent();
            this.tones = tones;
            this.tabs = tabs;
            this.change = change;
            Buttons.Edit(() => RenameTo.Text.Trim() == (SelectedTab ?? string.Empty), Save);
            ShowTabs(null);
        }

        private string SelectedTab => (TabList.SelectedItem as TabRow)?.Name;

        private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

        private void ShowTabs(string select)
        {
            TabList.ItemsSource = tabs.Select(name => new TabRow(name, tones.Count(tone => tone.BoardTabs.Any(tab => Same(tab, name))))).ToList();
            TabList.SelectedItem = TabList.Items.OfType<TabRow>().FirstOrDefault(row => row.Name == select);
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            CreateButton.IsEnabled = NewName.Text.Trim().Length > 0;
            RenameTo.IsEnabled = DeleteButton.IsEnabled = Buttons.CanSave = SelectedTab != null;
        }

        private void NewName_TextChanged(object sender, TextChangedEventArgs e) => UpdateButtons();

        private void TabList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            RenameTo.Text = SelectedTab ?? string.Empty;
            UpdateButtons();
        }

        /// <summary>
        /// Enter in this field creates the tab. Elsewhere it saves.
        /// </summary>
        private void NewName_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != Key.Enter)
                return;
            e.Handled = true;
            Create_Click(sender, e);
        }

        private void Create_Click(object sender, RoutedEventArgs e)
        {
            string name = NewName.Text.Trim();
            if (name.Length == 0)
                return;

            string existing = tabs.FirstOrDefault(tab => Same(tab, name));
            if (existing == null)
                tabs.Add(name);
            NewName.Clear();
            ShowTabs(existing ?? name);
        }

        private string Save()
        {
            string old = SelectedTab;
            string name = RenameTo.Text.Trim();
            if (old == null || name == old)
                return null;
            if (name.Length == 0)
                return "Enter a name for the tab.";

            // Renaming onto another tab merges into it, keeping that tab's spelling.
            string merged = tabs.FirstOrDefault(tab => tab != old && Same(tab, name));
            change(old, merged ?? name);
            if (merged == null)
                tabs[tabs.IndexOf(old)] = name;
            else
                tabs.Remove(old);
            ShowTabs(merged ?? name);
            return null;
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (TabList.SelectedItem is not TabRow row)
                return;

            string question = row.Count == 0 ? $"Delete Toneboard tab '{row.Name}'?"
                : $"Delete Toneboard tab '{row.Name}' from {row.Count} tone{(row.Count == 1 ? string.Empty : "s")}?";
            if (!ConfirmWindow.Ask(this, question, "The tones stay; they just leave this tab.", "Delete"))
                return;

            change(row.Name, null);
            tabs.Remove(row.Name);
            ShowTabs(null);
        }
    } // public partial class ToneboardTabsWindow : Window
} // namespace dvmconsole
