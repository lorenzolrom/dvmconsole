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

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using dvmconsole.Controls;

namespace dvmconsole
{
    public partial class MainWindow
    {
        private SettingsTransferWindow settingsTransferWindow;

        private void SettingsTransfer_Click(object sender, RoutedEventArgs e)
        {
            if (settingsTransferWindow == null)
            {
                settingsTransferWindow = new SettingsTransferWindow(new SettingsTransferView(settingsManager,
                    ApplyImportedSettingsToRuntime, GetConfiguredZoneNames(), BuildSettingsTransferScope,
                    () => patchGroupsWindow?.EndMemberEdit(commitChanges: true)))
                { Owner = this };
                settingsTransferWindow.Closed += (_, _) => settingsTransferWindow = null;
                settingsTransferWindow.Show();
            }

            if (settingsTransferWindow.WindowState == WindowState.Minimized)
                settingsTransferWindow.WindowState = WindowState.Normal;
            settingsTransferWindow.Activate();
        }

        private void SettingsMenu_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            menuPttFollowsPatch.IsChecked = settingsManager.PttFollowsPatch;
            menuTalkPermitTone.IsChecked = settingsManager.TalkPermitTone;
            menuRetainPatchStateOnStartup.IsChecked = settingsManager.RetainPatchStateOnStartup;
            menuRestoreSelectedChannels.IsChecked = settingsManager.RestoreSelectedChannelsOnStartup;
        }

        private void SavedOption_Click(object sender, RoutedEventArgs e)
        {
            settingsManager.PttFollowsPatch = menuPttFollowsPatch.IsChecked;
            settingsManager.TalkPermitTone = menuTalkPermitTone.IsChecked;
            settingsManager.RetainPatchStateOnStartup = menuRetainPatchStateOnStartup.IsChecked;
            settingsManager.RestoreSelectedChannelsOnStartup = menuRestoreSelectedChannels.IsChecked;
            settingsManager.SaveSettings();
            RefreshPatchPtt();
        }

        private void ShowConsoleFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(SettingsManager.UserAppDataPath);
                Process.Start(new ProcessStartInfo(SettingsManager.UserAppDataPath) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex)
            {
                Log.WriteWarning($"Unable to open the console folder: {ex.Message}");
                ShowOperatorNotice($"Unable to open the console folder. {ex.Message}");
            }
        }

        /// <summary>
        /// Gets the codeplug to load at launch: the last one used, or else one placed in the console folder.
        /// </summary>
        private string FindStartupCodeplug()
        {
            string last = string.IsNullOrWhiteSpace(settingsManager.LastCodeplugPath) ? null : settingsManager.LastCodeplugPath;
            if (File.Exists(last))
                return last;
            // Without a fallback, still try the missing file, so the operator is told about it.
            return new[] { "codeplug.yml", "codeplug.yaml", "codeplug.json" }
                .Select(name => Path.Combine(SettingsManager.UserAppDataPath, name)).FirstOrDefault(File.Exists) ?? last;
        }

        /// <summary>
        /// Shows how to open a codeplug while none is open.
        /// </summary>
        private void UpdateEmptyConsole()
        {
            bool isEmpty = Codeplug == null && !isShuttingDown;
            if (isEmpty)
            {
                FillRecentCodeplugs(emptyConsoleRecents);
                emptyConsoleRecentPanel.Visibility = emptyConsoleRecents.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            emptyConsolePanel.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;
        }

        private List<TabItem> GetZoneTabs() => resourceTabs.Items.OfType<TabItem>()
            .Where(tab => tab.Visibility == Visibility.Visible && !IsHiddenZonesOverflowTab(tab)).ToList();

        private void GoToTab_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            // Opening another nested menu also raises this event.
            if (!ReferenceEquals(e.OriginalSource, menuGoToTab))
                return;

            menuGoToTab.Items.Clear();
            List<TabItem> tabs = GetZoneTabs();
            for (int i = 0; i < tabs.Count; i++)
            {
                TabItem tab = tabs[i];
                MenuItem item = new MenuItem
                {
                    // A TextBlock keeps an underscore in a tab name from becoming an access key.
                    Header = new TextBlock { Text = GetTabDisplayName(tab) },
                    IsChecked = ReferenceEquals(tab, resourceTabs.SelectedItem),
                    InputGestureText = i < 9 ? $"Ctrl+{i + 1}" : string.Empty
                };
                item.Click += (_, _) => resourceTabs.SelectedItem = tab;
                menuGoToTab.Items.Add(item);
            }
        }

        private void ShowOnTabs_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            menuShowChannels.IsChecked = settingsManager.ShowChannels;
            menuShowSystemStatus.IsChecked = settingsManager.ShowSystemStatus;
            menuShowAlertTones.IsChecked = settingsManager.ShowAlertTones;
        }

        private async void ShowOnTabs_Click(object sender, RoutedEventArgs e)
        {
            settingsManager.ShowChannels = menuShowChannels.IsChecked;
            settingsManager.ShowSystemStatus = menuShowSystemStatus.IsChecked;
            settingsManager.ShowAlertTones = menuShowAlertTones.IsChecked;
            settingsManager.SaveSettings();
            await GenerateChannelWidgets();
        }

        private void ViewMenu_SubmenuOpened(object sender, RoutedEventArgs e) =>
            menuRemoveUserBackground.IsEnabled = !string.IsNullOrEmpty(settingsManager.UserBackgroundImage);

        private void RemoveUserBackground_Click(object sender, RoutedEventArgs e)
        {
            settingsManager.UserBackgroundImage = null;
            settingsManager.SaveSettings();
            UpdateBackground();
        }

        private void ToggleFitTabToWindow_Click(object sender, RoutedEventArgs e)
        {
            settingsManager.FitTabToWindow = menuFitToWindow.IsChecked;
            ApplyFitTabToWindow();
            if (windowLoaded)
                settingsManager.SaveSettings();
        }

        private void ApplyFitTabToWindow()
        {
            foreach (ResourceCanvas canvas in tabCanvases.Values.OfType<ResourceCanvas>())
                canvas.FitToWindow = settingsManager.FitTabToWindow;
        }

        private async void SyncRadioAliases_Click(object sender, RoutedEventArgs e)
        {
            List<string> systems = (Codeplug?.Systems ?? new()).Where(system => system.SyncRadioAliases && IsFneSystemConnected(system.Name))
                .Select(system => system.Name).ToList();
            if (systems.Count == 0)
            {
                ShowOperatorNotice("No connected FNE has syncRadioAliases turned on in the codeplug.");
                return;
            }
            await Task.WhenAll(systems.Select(SyncFneAliasesAsync));
        }
    }
}
