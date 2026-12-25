// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2026 C. Lovell, Dev_Ranger
*/
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace dvmconsole
{
    public partial class FneConnectionManagerWindow : Window
    {
        private sealed class FneConnectionRow : INotifyPropertyChanged
        {
            private FneConnectionSnapshot snapshot;

            public FneConnectionRow(FneConnectionSnapshot snapshot) => this.snapshot = snapshot;

            public string SystemName => snapshot.SystemName;
            public string Address => snapshot.Address;
            public uint PeerId => snapshot.PeerId;
            public string Rid => snapshot.Rid;
            public string EncryptedText => snapshot.IsEncrypted ? "This connection is encrypted." : "This connection is not encrypted.";
            public bool IsEncrypted => snapshot.IsEncrypted;
            public bool IsStarted => snapshot.IsStarted;
            public string StatusText => snapshot.StatusText;
            public Brush StatusBrush => snapshot.IsConnected ? Brushes.LimeGreen : snapshot.IsStarted ? Brushes.Orange :
                Application.Current.TryFindResource("MaterialDesignBody") as Brush;
            public string AliasStatus => snapshot.AliasStatus;
            public Visibility SyncVisibility => snapshot.SyncsAliases ? Visibility.Visible : Visibility.Collapsed;
            public bool CanSyncAliases => snapshot.CanSyncAliases;
            public string ToggleButtonText => IsStarted ? "Disconnect" : "Connect";
            public bool ButtonsEnabled => !snapshot.IsBusy;

            public event PropertyChangedEventHandler PropertyChanged;

            public void Update(FneConnectionSnapshot newSnapshot)
            {
                snapshot = newSnapshot;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
            }
        }

        private readonly ObservableCollection<FneConnectionRow> rows = new ObservableCollection<FneConnectionRow>();
        private readonly DispatcherTimer refreshTimer;

        public FneConnectionManagerWindow()
        {
            InitializeComponent();
            SystemsListView.ItemsSource = rows;
            // A login in progress moves through its steps without an event.
            refreshTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => LoadSnapshots(), Dispatcher);
            Loaded += FneConnectionManagerWindow_Loaded;
            Closed += FneConnectionManagerWindow_Closed;
        }

        private void FneConnectionManagerWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (Owner is MainWindow mainWindow)
            {
                mainWindow.FneConnectionStateChanged += MainWindow_FneConnectionStateChanged;
                LoadSnapshots();
            }
        }

        private void FneConnectionManagerWindow_Closed(object sender, EventArgs e)
        {
            refreshTimer.Stop();
            if (Owner is MainWindow mainWindow)
                mainWindow.FneConnectionStateChanged -= MainWindow_FneConnectionStateChanged;

            Loaded -= FneConnectionManagerWindow_Loaded;
            Closed -= FneConnectionManagerWindow_Closed;
        }

        private async void StartStop_Click(object sender, RoutedEventArgs e)
        {
            if (Owner is not MainWindow mainWindow || sender is not FrameworkElement element || element.DataContext is not FneConnectionRow row)
                return;

            if (row.IsStarted)
                await mainWindow.StopFneSystemAsync(row.SystemName);
            else
                await mainWindow.StartFneSystemAsync(row.SystemName);
        }

        private async void Restart_Click(object sender, RoutedEventArgs e)
        {
            if (Owner is not MainWindow mainWindow || sender is not FrameworkElement element || element.DataContext is not FneConnectionRow row)
                return;

            await mainWindow.RestartFneSystemAsync(row.SystemName);
        }

        private async void SyncAliases_Click(object sender, RoutedEventArgs e)
        {
            if (Owner is MainWindow mainWindow && sender is FrameworkElement element && element.DataContext is FneConnectionRow row)
                await mainWindow.SyncFneAliasesAsync(row.SystemName);
        }

        private void MainWindow_FneConnectionStateChanged(FneConnectionSnapshot snapshot) => Dispatcher.BeginInvoke(new Action(LoadSnapshots));

        private void LoadSnapshots()
        {
            IReadOnlyList<FneConnectionSnapshot> snapshots = (Owner as MainWindow)?.GetFneConnectionSnapshots() ?? Array.Empty<FneConnectionSnapshot>();
            if (snapshots.Select(snapshot => snapshot.SystemName).SequenceEqual(rows.Select(row => row.SystemName)))
            {
                for (int i = 0; i < rows.Count; i++)
                    rows[i].Update(snapshots[i]);
                return;
            }

            rows.Clear();
            foreach (FneConnectionSnapshot snapshot in snapshots)
                rows.Add(new FneConnectionRow(snapshot));
        }
    }
}
