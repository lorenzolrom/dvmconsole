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
    /// Interaction logic for SettingsTransferWindow.xaml: settings export and import.
    /// </summary>
    public partial class SettingsTransferWindow : Window
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="SettingsTransferWindow"/> class.
        /// </summary>
        /// <param name="transfer">What is exported or imported, and the buttons that do it.</param>
        public SettingsTransferWindow(SettingsTransferView transfer)
        {
            InitializeComponent();
            Content = transfer;
        }

        internal SettingsTransferView Transfer => (SettingsTransferView)Content;
    } // public partial class SettingsTransferWindow : Window
} // namespace dvmconsole
