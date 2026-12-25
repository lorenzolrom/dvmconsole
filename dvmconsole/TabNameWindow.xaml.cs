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
    /// <summary>
    /// Asks for a Toneboard tab's name.
    /// </summary>
    public partial class TabNameWindow : Window
    {
        public string TabName => NameBox.Text.Trim();

        public TabNameWindow(string name)
        {
            InitializeComponent();
            NameBox.Text = name;
            Loaded += (_, _) =>
            {
                NameBox.Focus();
                NameBox.SelectAll();
            };
        }

        private void NameBox_TextChanged(object sender, TextChangedEventArgs e) => SaveButton.IsEnabled = TabName.Length > 0;

        private void Save_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}
