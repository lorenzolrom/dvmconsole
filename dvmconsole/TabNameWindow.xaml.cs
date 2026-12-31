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
    /// Changes a Toneboard tab's name.
    /// </summary>
    public partial class TabNameWindow : Window
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TabNameWindow"/> class.
        /// </summary>
        /// <param name="name">The tab's name.</param>
        /// <param name="rename">Gives the tab with the first name the second one.</param>
        public TabNameWindow(string name, Action<string, string> rename)
        {
            InitializeComponent();
            NameBox.Text = name;
            Buttons.Edit(() => NameBox.Text.Trim(), () =>
            {
                string newName = NameBox.Text.Trim();
                if (newName.Length == 0)
                    return "Enter a name.";
                if (newName != name)
                    rename(name, newName);
                name = newName;
                return null;
            });
            Loaded += (_, _) =>
            {
                NameBox.Focus();
                NameBox.SelectAll();
            };
        }
    }
}
