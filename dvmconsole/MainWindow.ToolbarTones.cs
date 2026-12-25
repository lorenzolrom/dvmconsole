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
        /// Gets the custom tone on a toolbar button, or null when the button sends its built-in tone.
        /// </summary>
        private SettingsManager.AlertToneConfig GetToolbarAlertTone(string button)
        {
            if (settingsManager.ToolbarAlertTones?.TryGetValue(button, out string id) != true || string.IsNullOrWhiteSpace(id))
                return null;
            return settingsManager.GetAlertToneConfigs().FirstOrDefault(tone => string.Equals(tone.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Labels each button with the tone it sends.
        /// </summary>
        private void RefreshToolbarAlertTones()
        {
            foreach (Button button in ToolbarAlertButtons)
            {
                string number = (string)button.Tag;
                SettingsManager.AlertToneConfig tone = GetToolbarAlertTone(number);
                if (button.Content is Panel panel && panel.Children.OfType<TextBlock>().FirstOrDefault() is TextBlock label)
                    label.Text = tone?.DisplayName ?? number;
                string name = tone == null ? $"Alert Tone {number}" : $"Alert Tone {number}: {tone.DisplayName}";
                button.ToolTip = name + "\nRight-click to choose the tone.";
                System.Windows.Automation.AutomationProperties.SetName(button, name);
            }
        }

        private async void ToolbarAlertTone_Click(object sender, RoutedEventArgs e)
        {
            string number = (string)((Button)sender).Tag;
            SettingsManager.AlertToneConfig tone = GetToolbarAlertTone(number);
            if (tone != null)
                await SendAlertToneAsync(tone.FilePath);
            else
                await SendBuiltInAlertToneAsync(int.Parse(number));
        }

        private void ToolbarAlertTone_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            Button button = (Button)sender;
            string number = (string)button.Tag;
            string current = GetToolbarAlertTone(number)?.Id;

            MenuItem Choice(string header, string id)
            {
                // A TextBlock keeps underscores in tone names from becoming access keys.
                MenuItem item = new MenuItem
                {
                    Header = new TextBlock { Text = header },
                    IsCheckable = true,
                    IsChecked = string.Equals(id, current, StringComparison.OrdinalIgnoreCase)
                };
                item.Click += (_, _) => AssignToolbarAlertTone(number, id);
                return item;
            }

            ContextMenu menu = new ContextMenu { PlacementTarget = button };
            menu.Items.Add(Choice($"Built-in tone {number}", null));
            menu.Items.Add(new Separator());
            foreach (SettingsManager.AlertToneConfig tone in settingsManager.GetAlertToneConfigs()
                .OrderBy(tone => tone.DisplayName, StringComparer.CurrentCultureIgnoreCase))
                menu.Items.Add(Choice(tone.DisplayName, tone.Id));
            MenuItem manage = new MenuItem { Header = "Manage Custom Alert Tones..." };
            manage.Click += ManageAlertTones_Click;
            menu.Items.Add(manage);

            e.Handled = true;
            menu.IsOpen = true;
        }

        /// <summary>
        /// Renames a Toneboard tab on every tone that uses it, or removes the tab when <paramref name="newName"/> is null.
        /// </summary>
        private void RenameToneboardTab(string name, string newName)
        {
            List<SettingsManager.AlertToneConfig> tones = settingsManager.GetAlertToneConfigs();
            foreach (SettingsManager.AlertToneConfig tone in tones)
                tone.ToneboardTabs = tone.ToneboardTabs
                    .Select(tab => string.Equals(tab, name, StringComparison.OrdinalIgnoreCase) ? newName : tab)
                    .Where(tab => tab != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            settingsManager.SaveAlertToneConfigs(tones);
            RefreshAlertToneWidgets();
        }

        private void AssignToolbarAlertTone(string number, string toneId)
        {
            settingsManager.ToolbarAlertTones ??= new Dictionary<string, string>();
            if (toneId == null)
                settingsManager.ToolbarAlertTones.Remove(number);
            else
                settingsManager.ToolbarAlertTones[number] = toneId;
            settingsManager.SaveSettings();
            RefreshToolbarAlertTones();
        }
    }
}
