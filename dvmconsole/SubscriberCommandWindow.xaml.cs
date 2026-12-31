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
    /// Interaction logic for SubscriberCommandWindow.xaml: page, check, inhibit and uninhibit a radio. It stays open, so
    /// the operator sees whether a page is acknowledged.
    /// </summary>
    public partial class SubscriberCommandWindow : Window
    {
        private sealed class SystemChoice
        {
            public string Label { get; init; }
            /// <summary>
            /// Null for All Systems.
            /// </summary>
            public Codeplug.System System { get; init; }
        }

        private static readonly SubscriberCommand[] COMMANDS = Enum.GetValues<SubscriberCommand>();

        private readonly MainWindow mainWindow;
        private bool isRefreshing;

        private SubscriberCommand Command => COMMANDS[Math.Max(0, CommandBox.SelectedIndex)];

        /// <summary>
        /// Initializes a new instance of the <see cref="SubscriberCommandWindow"/> class.
        /// </summary>
        public SubscriberCommandWindow(MainWindow mainWindow)
        {
            InitializeComponent();
            this.mainWindow = mainWindow;
            CommandBox.ItemsSource = COMMANDS.Select(SubscriberCommandLog.NameOf).ToList();
            RecentList.ItemsSource = mainWindow.SubscriberCommands.Entries;
            mainWindow.SubscriberCommands.Entries.CollectionChanged += Entries_CollectionChanged;
            mainWindow.FneConnectionStateChanged += MainWindow_FneConnectionStateChanged;
            Closed += (_, _) =>
            {
                mainWindow.SubscriberCommands.Entries.CollectionChanged -= Entries_CollectionChanged;
                mainWindow.FneConnectionStateChanged -= MainWindow_FneConnectionStateChanged;
            };
            Entries_CollectionChanged(null, null);
            Loaded += (_, _) => TargetBox.Focus();
        }

        /// <summary>
        /// Chooses the command to send.
        /// </summary>
        public void Select(SubscriberCommand command)
        {
            CommandBox.SelectedIndex = Array.IndexOf(COMMANDS, command);
            RefreshSystems();
        }

        private void Entries_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
            RecentPanel.Visibility = mainWindow.SubscriberCommands.Entries.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        private void MainWindow_FneConnectionStateChanged(FneConnectionSnapshot snapshot) => Dispatcher.BeginInvoke(new Action(RefreshSystems));

        private void RefreshSystems()
        {
            SystemChoice previous = SystemBox.SelectedItem as SystemChoice;
            List<Codeplug.System> systems = mainWindow.Codeplug?.Systems?.Where(system => !string.IsNullOrWhiteSpace(system?.Name)).ToList() ?? new();
            List<SystemChoice> choices = systems.Select(system => new SystemChoice
            {
                System = system,
                Label = system.Name + (mainWindow.IsFneSystemConnected(system.Name) ? string.Empty : " (offline)")
            }).ToList();
            // The other commands act on one radio on one system.
            if (Command == SubscriberCommand.Page && systems.Count > 0)
                choices.Add(new SystemChoice { Label = "All Systems" });

            isRefreshing = true;
            SystemBox.ItemsSource = choices;
            SystemBox.SelectedItem = (previous == null ? null : choices.FirstOrDefault(choice => choice.System?.Name == previous.System?.Name)) ??
                choices.FirstOrDefault(choice => choice.System != null && mainWindow.IsFneSystemConnected(choice.System.Name)) ?? choices.FirstOrDefault();
            isRefreshing = false;
            UpdateForm();
        }

        private void CommandBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshSystems();

        private void SystemBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!isRefreshing)
                UpdateForm();
        }

        private void TargetBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateForm();

        private void UpdateForm()
        {
            SystemChoice choice = SystemBox.SelectedItem as SystemChoice;
            Title = $"{SubscriberCommandLog.NameOf(Command)} Subscriber";
            SendButton.Content = $"Send {SubscriberCommandLog.NameOf(Command)}";
            SendButton.IsEnabled = choice != null && SubscriberCommandLog.TryParseRid(TargetBox.Text, out _);
            DescriptionText.Text = Command switch
            {
                SubscriberCommand.Page when choice != null && choice.System == null =>
                    "P25 call alert sent through every configured system, each with its own console RID. Disconnected systems are skipped and listed; pages aren't queued for later.",
                SubscriberCommand.Page => "P25 call alert: the radio alerts and shows the console RID. Most radios acknowledge it automatically; " +
                    $"the console waits {PageTracker.ANSWER_WINDOW.TotalSeconds:0} s for that.",
                SubscriberCommand.RadioCheck => "P25 radio check. Replies are not shown.",
                SubscriberCommand.Inhibit => "P25 radio inhibit: remotely disables the target radio.",
                _ => "P25 radio uninhibit: re-enables a previously inhibited radio."
            };
        }

        private void Send_Click(object sender, RoutedEventArgs e)
        {
            if (SystemBox.SelectedItem is not SystemChoice choice)
                return;

            SubscriberCommand command = Command;
            string target = TargetBox.Text.Trim();
            if (command == SubscriberCommand.Inhibit &&
                !ConfirmWindow.Ask(this, $"Inhibit radio {target}?", "The radio will be disabled until it is uninhibited.", "Inhibit"))
                return;

            if (choice.System != null)
            {
                mainWindow.SendSubscriberCommand(command, choice.System, target);
                return;
            }
            List<string> failures = mainWindow.SendPages(mainWindow.Codeplug?.Systems, target);
            if (failures.Count > 0)
                MessageBox.Show(this, "Pages were not sent on these systems:\n" + string.Join("\n", failures), "Page", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    } // public partial class SubscriberCommandWindow : Window
} // namespace dvmconsole
