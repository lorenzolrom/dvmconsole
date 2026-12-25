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
    /// Asks before something that affects a radio or deletes the operator's work. Enter and Esc both cancel.
    /// </summary>
    public partial class ConfirmWindow : Window
    {
        private ConfirmWindow(string question, string detail, string action)
        {
            InitializeComponent();
            QuestionText.Text = question;
            DetailText.Text = detail;
            DetailText.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
            ActionButton.Content = action;
            Loaded += (_, _) => CancelButton.Focus();
        }

        /// <summary>
        /// Shows the question.
        /// </summary>
        /// <param name="owner">Window that asks.</param>
        /// <param name="question">What is about to happen.</param>
        /// <param name="detail">What it means, or null.</param>
        /// <param name="action">Name of the button that goes ahead.</param>
        /// <returns>True to go ahead.</returns>
        public static bool Ask(Window owner, string question, string detail, string action) =>
            new ConfirmWindow(question, detail, action) { Owner = owner }.ShowDialog() == true;

        private void Action_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    } // public partial class ConfirmWindow : Window
} // namespace dvmconsole
