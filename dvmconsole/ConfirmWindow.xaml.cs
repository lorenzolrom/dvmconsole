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
        /// A question or message where going ahead harms nothing, so Enter does.
        /// </summary>
        private ConfirmWindow(string question, string detail, string action, string alternative, bool cancels) : this(question, detail, action)
        {
            foreach (DependencyProperty property in new[] { BackgroundProperty, BorderBrushProperty, ForegroundProperty })
                ActionButton.ClearValue(property);
            CancelButton.IsDefault = false;
            ActionButton.IsDefault = true;
            CancelButton.Visibility = cancels ? Visibility.Visible : Visibility.Collapsed;
            if (alternative != null)
            {
                AlternativeButton.Content = alternative;
                AlternativeButton.Visibility = Visibility.Visible;
            }
            if (!cancels && alternative == null)
                ActionButton.IsCancel = true;
            Width = 440;
            Loaded += (_, _) => ActionButton.Focus();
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

        /// <summary>
        /// Asks which of two things to do.
        /// </summary>
        /// <param name="owner">Window that asks.</param>
        /// <param name="question">The question.</param>
        /// <param name="detail">What it means, or null.</param>
        /// <param name="action">Name of the first button, which Enter presses.</param>
        /// <param name="alternative">Name of the second button; null for none.</param>
        /// <param name="cancels">Whether there is a Cancel button.</param>
        /// <returns>True for the first, false for the second, and null when the question was canceled or closed.</returns>
        public static bool? Choose(Window owner, string question, string detail, string action, string alternative, bool cancels = true)
        {
            var window = new ConfirmWindow(question, detail, action, alternative, cancels) { Owner = owner };
            return window.ShowDialog() == true ? true : window.choseAlternative ? false : null;
        }

        /// <summary>
        /// Says something that needs no answer.
        /// </summary>
        public static void Tell(Window owner, string message, string detail) =>
            new ConfirmWindow(message, detail, "OK", null, cancels: false) { Owner = owner }.ShowDialog();

        private bool choseAlternative;

        private void Action_Click(object sender, RoutedEventArgs e) => DialogResult = true;

        private void Alternative_Click(object sender, RoutedEventArgs e)
        {
            choseAlternative = true;
            DialogResult = false;
        }
    } // public partial class ConfirmWindow : Window
} // namespace dvmconsole
