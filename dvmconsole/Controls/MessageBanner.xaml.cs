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
using System.Windows.Automation;
using System.Windows.Controls;

namespace dvmconsole.Controls
{
    /// <summary>
    /// A warning along the bottom of the main window that stays until it is dismissed or no longer applies.
    /// </summary>
    public partial class MessageBanner : UserControl
    {
        /// <summary>
        /// Text to show, or null to hide the banner.
        /// </summary>
        public string Message
        {
            get => Visibility == Visibility.Visible ? MessageText.Text : null;
            set
            {
                MessageText.Text = value ?? string.Empty;
                AutomationProperties.SetName(this, MessageText.Text);
                Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="MessageBanner"/> class.
        /// </summary>
        public MessageBanner()
        {
            InitializeComponent();
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Message = null;
    } // public partial class MessageBanner : UserControl
} // namespace dvmconsole.Controls
