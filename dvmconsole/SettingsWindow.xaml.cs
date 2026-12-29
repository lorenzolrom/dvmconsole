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

namespace dvmconsole
{
    /// <summary>
    /// Interaction logic for SettingsWindow.xaml: options that are set once.
    /// </summary>
    public partial class SettingsWindow : Window
    {
        private readonly SettingsManager settingsManager;

        /// <summary>
        /// Initializes a new instance of the <see cref="SettingsWindow"/> class.
        /// </summary>
        /// <param name="settingsManager">Settings the options are read from and saved to.</param>
        /// <param name="backup">Settings export, import and reset.</param>
        public SettingsWindow(SettingsManager settingsManager, SettingsTransferView backup)
        {
            InitializeComponent();
            this.settingsManager = settingsManager;
            BackupPage.Content = backup;
            // An import can change these while the window is open.
            backup.Imported += (_, _) => ShowOptions();
            ShowOptions();
        }

        internal SettingsTransferView Transfer => (SettingsTransferView)BackupPage.Content;

        private void ShowOptions()
        {
            TalkPermitBox.IsChecked = settingsManager.TalkPermitTone;
            RestoreChannelsBox.IsChecked = settingsManager.RestoreSelectedChannelsOnStartup;
            RestorePatchesBox.IsChecked = settingsManager.RetainPatchStateOnStartup;
        }

        private void Option_Click(object sender, RoutedEventArgs e)
        {
            settingsManager.TalkPermitTone = TalkPermitBox.IsChecked == true;
            settingsManager.RestoreSelectedChannelsOnStartup = RestoreChannelsBox.IsChecked == true;
            settingsManager.RetainPatchStateOnStartup = RestorePatchesBox.IsChecked == true;
            settingsManager.SaveSettings();
        }
    } // public partial class SettingsWindow : Window
} // namespace dvmconsole
