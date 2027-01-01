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

namespace dvmconsole
{
    public partial class MainWindow
    {
        private Button[] ToolbarAlertButtons => new[] { btnAlert1, btnAlert2, btnAlert3, btnAlert4, btnAlert5, btnAlert6 };

        /// <summary>
        /// Gets the custom tone on a toolbar button, or null when the button has none.
        /// </summary>
        private SettingsManager.AlertToneConfig GetToolbarAlertTone(string button)
        {
            if (settingsManager.ToolbarAlertTones?.TryGetValue(button, out string id) != true || string.IsNullOrWhiteSpace(id))
                return null;
            return settingsManager.GetAlertToneConfigs().FirstOrDefault(tone => string.Equals(tone.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Shows a button for each number that has a tone, and names the tone in its tooltip.
        /// </summary>
        private void RefreshToolbarAlertTones()
        {
            foreach (Button button in ToolbarAlertButtons)
            {
                string number = (string)button.Tag;
                SettingsManager.AlertToneConfig tone = GetToolbarAlertTone(number);
                button.Visibility = tone == null ? Visibility.Collapsed : Visibility.Visible;
                button.ToolTip = $"Alert Tone {number}: {tone?.DisplayName}";
                System.Windows.Automation.AutomationProperties.SetName(button, (string)button.ToolTip);
            }
            RefreshAlertToneButtons();
            alertToneSeparator.Visibility = ToolbarAlertButtons.Any(button => button.Visibility == Visibility.Visible)
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ToolbarAlertTone_ToolTipOpening(object sender, ToolTipEventArgs e)
        {
            Button button = (Button)sender;
            SettingsManager.AlertToneConfig tone = GetToolbarAlertTone((string)button.Tag);
            if (tone != null)
                button.ToolTip = GetAlertToneTip($"Alert Tone {button.Tag}: {tone.DisplayName}");
        }

        private async void ToolbarAlertTone_Click(object sender, RoutedEventArgs e)
        {
            SettingsManager.AlertToneConfig tone = GetToolbarAlertTone((string)((Button)sender).Tag);
            if (tone != null)
                await ClickAlertToneButtonAsync(tone.Id, tone.FilePath);
        }

        /// <summary>
        /// Renames a Toneboard tab on every tone and page that uses it. When <paramref name="newName"/> is null, the tab is
        /// removed: tones are kept, and this codeplug's pages on it are deleted, because a page is only on the Toneboard.
        /// With <paramref name="keepPages"/> they stay on the tab.
        /// </summary>
        private void RenameToneboardTab(string name, string newName, bool keepPages = false)
        {
            List<SettingsManager.AlertToneConfig> tones = settingsManager.GetAlertToneConfigs();
            foreach (SettingsManager.AlertToneConfig tone in tones)
                tone.ToneboardTabs = tone.ToneboardTabs
                    .Select(tab => string.Equals(tab, name, StringComparison.OrdinalIgnoreCase) ? newName : tab)
                    .Where(tab => tab != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            bool OnTab(ToneboardPage page) => string.Equals(page?.TabName, name, StringComparison.OrdinalIgnoreCase);
            if (newName == null && !keepPages)
                settingsManager.ToneboardPages.RemoveAll(page => OnTab(page) &&
                    string.Equals(ToneboardPath, page.CodeplugPath, StringComparison.OrdinalIgnoreCase));
            else if (newName != null)
                foreach (ToneboardPage page in settingsManager.ToneboardPages.Where(OnTab))
                    page.TabName = newName;
            settingsManager.SaveAlertToneConfigs(tones);
            RefreshAlertToneWidgets();
        }
    }
}
