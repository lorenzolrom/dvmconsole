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
    /// Creates, renames and deletes Toneboard tabs. The changes go into the open tone manager and are kept by its Save.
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

        /// <summary>
        /// Initializes a new instance of the <see cref="ToneboardTabsWindow"/> class.
        /// </summary>
        /// <param name="tones">The tone manager's tones, changed in place.</param>
        /// <param name="tabs">The Toneboard tabs it offers, changed in place.</param>
        public ToneboardTabsWindow(IReadOnlyCollection<AlertToneManagerWindow.AlertToneManagerItem> tones, List<string> tabs)
        {
            InitializeComponent();
            this.tones = tones;
            this.tabs = tabs;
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
            string name = RenameTo.Text.Trim();
            CreateButton.IsEnabled = NewName.Text.Trim().Length > 0;
            RenameTo.IsEnabled = DeleteButton.IsEnabled = SelectedTab != null;
            RenameButton.IsEnabled = SelectedTab != null && name.Length > 0 && name != SelectedTab;
        }

        private void Name_TextChanged(object sender, TextChangedEventArgs e) => UpdateButtons();

        private void TabList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            RenameTo.Text = SelectedTab ?? string.Empty;
            UpdateButtons();
        }

        private void NewName_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                Create_Click(sender, e);
        }

        private void RenameTo_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                Rename_Click(sender, e);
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

        private void Rename_Click(object sender, RoutedEventArgs e)
        {
            string old = SelectedTab;
            string name = RenameTo.Text.Trim();
            if (old == null || name.Length == 0 || name == old)
                return;

            // Renaming onto another tab merges into it, keeping that tab's spelling.
            string merged = tabs.FirstOrDefault(tab => tab != old && Same(tab, name));
            foreach (AlertToneManagerWindow.AlertToneManagerItem tone in tones.Where(tone => tone.BoardTabs.Any(tab => Same(tab, old))))
                tone.SetTabs(true, tone.BoardTabs.Select(tab => Same(tab, old) ? merged ?? name : tab));
            if (merged == null)
                tabs[tabs.IndexOf(old)] = name;
            else
                tabs.Remove(old);
            ShowTabs(merged ?? name);
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (TabList.SelectedItem is not TabRow row)
                return;

            string question = row.Count == 0 ? $"Delete Toneboard tab '{row.Name}'?"
                : $"Delete Toneboard tab '{row.Name}' from {row.Count} tone{(row.Count == 1 ? string.Empty : "s")}?";
            if (!ConfirmWindow.Ask(this, question, "The tones stay; they just leave this tab. Save in Custom Tones & Announcements keeps the change.", "Delete"))
                return;

            foreach (AlertToneManagerWindow.AlertToneManagerItem tone in tones.Where(tone => tone.BoardTabs.Any(tab => Same(tab, row.Name))))
                tone.SetTabs(true, tone.BoardTabs.Where(tab => !Same(tab, row.Name)));
            tabs.Remove(row.Name);
            ShowTabs(null);
        }
    } // public partial class ToneboardTabsWindow : Window
} // namespace dvmconsole
