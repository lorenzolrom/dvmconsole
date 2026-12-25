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
*
*/

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Linq;

using NAudio.Wave;

namespace dvmconsole
{
    /// <summary>
    /// Interaction logic for TarViewerWindow.xaml
    /// </summary>
    public partial class TarViewerWindow : Window, INotifyPropertyChanged
    {
        public sealed class TarRecordingListItem
        {
            public TarRecordingMetadata Metadata { get; init; }
            public DateTime UtcStartSortKey => Metadata.UtcStartTime;
            public DateTime LocalStartTime => Metadata.UtcStartTime.ToLocalTime();
            public string LocalStartDisplay => LocalStartTime.ToString("yyyy-MM-dd HH:mm:ss");
            public string Direction => Metadata.Direction.ToString();
            public string Protocol => Metadata.Protocol ?? string.Empty;
            public string SystemName => Metadata.SystemName;
            public string ChannelName => Metadata.ChannelName;
            public string TalkgroupId => Metadata.TalkgroupId?.ToString() ?? string.Empty;
            public string SubscriberId => Metadata.SubscriberId?.ToString() ?? string.Empty;
            public string SubscriberAlias => Metadata.SubscriberAlias;
            public string DurationDisplay => $"{Math.Max(0, Metadata.DurationMs) / 1000.0:F1}s";
            public string EncryptionSummary => !Metadata.IsEncrypted
                ? "Clear"
                : string.IsNullOrWhiteSpace(Metadata.EncryptionAlgorithm)
                    ? "Encrypted"
                    : Metadata.EncryptionKeyId.HasValue
                        ? $"{Metadata.EncryptionAlgorithm} / {Metadata.EncryptionKeyId.Value:X4}"
                        : Metadata.EncryptionAlgorithm;
        }

        private ICollectionView recordingsView;
        public ICollectionView RecordingsView
        {
            get => recordingsView;
            private set
            {
                if (recordingsView == value)
                    return;

                recordingsView = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RecordingsView)));
            }
        }

        public IReadOnlyList<string> DirectionFilters { get; } = new[] { "All", "RX", "TX" };
        public IReadOnlyList<string> ProtocolFilters { get; } = new[] { "All", "P25", "DMR", "NXDN", "Analog" };
        public IReadOnlyList<string> EncryptionFilters { get; } = new[] { "All", "Clear", "Encrypted" };

        private readonly TarManager tarManager;
        private WaveOut playbackOutput;
        private AudioFileReader playbackReader;
        private string currentPlaybackPath = string.Empty;
        private int recordingCount;
        private CancellationTokenSource refreshCancellationTokenSource;

        private string searchText = string.Empty;
        private string selectedDirectionFilter = "All";
        private string selectedProtocolFilter = "All";
        private string selectedEncryptionFilter = "All";
        private string systemFilter = string.Empty;
        private string channelFilter = string.Empty;
        private string talkgroupFilter = string.Empty;
        private string sourceIdFilter = string.Empty;
        private string aliasFilter = string.Empty;
        private DateTime? startDateFilter;
        private DateTime? endDateFilter;

        public string SearchText
        {
            get => searchText;
            set => SetFilterProperty(ref searchText, value);
        }

        public string SelectedDirectionFilter
        {
            get => selectedDirectionFilter;
            set => SetFilterProperty(ref selectedDirectionFilter, value);
        }

        public string SelectedProtocolFilter
        {
            get => selectedProtocolFilter;
            set => SetFilterProperty(ref selectedProtocolFilter, value);
        }

        public string SelectedEncryptionFilter
        {
            get => selectedEncryptionFilter;
            set => SetFilterProperty(ref selectedEncryptionFilter, value);
        }

        public string SystemFilter
        {
            get => systemFilter;
            set => SetFilterProperty(ref systemFilter, value);
        }

        public string ChannelFilter
        {
            get => channelFilter;
            set => SetFilterProperty(ref channelFilter, value);
        }

        public string TalkgroupFilter
        {
            get => talkgroupFilter;
            set => SetFilterProperty(ref talkgroupFilter, value);
        }

        public string SourceIdFilter
        {
            get => sourceIdFilter;
            set => SetFilterProperty(ref sourceIdFilter, value);
        }

        public string AliasFilter
        {
            get => aliasFilter;
            set => SetFilterProperty(ref aliasFilter, value);
        }

        public DateTime? StartDateFilter
        {
            get => startDateFilter;
            set => SetFilterProperty(ref startDateFilter, value);
        }

        public DateTime? EndDateFilter
        {
            get => endDateFilter;
            set => SetFilterProperty(ref endDateFilter, value);
        }

        public TarViewerWindow(TarManager tarManager)
        {
            InitializeComponent();
            this.tarManager = tarManager;
            ApplyRecordings(Array.Empty<TarRecordingListItem>());
            InitializeColumnVisibilityMenu();
            DataContext = this;
        }

        public void RefreshView()
        {
            RefreshRecordings();
        }

        protected override void OnClosed(EventArgs e)
        {
            refreshCancellationTokenSource?.Cancel();
            refreshCancellationTokenSource?.Dispose();
            refreshCancellationTokenSource = null;
            StopPlayback();
            base.OnClosed(e);
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            RefreshRecordings(rebuildIndex: true);
        }

        private void PlayOrStop_Click(object sender, RoutedEventArgs e)
        {
            if (playbackOutput != null)
                StopPlayback();
            else
                Play_Click(sender, e);
        }

        private void Play_Click(object sender, RoutedEventArgs e)
        {
            if (App.NoAudio)
            {
                SetStatus(App.NO_AUDIO_MESSAGE);
                return;
            }
            if (!TryGetSelectedFile(out TarRecordingListItem item))
                return;

            try
            {
                StopPlayback();
                playbackReader = new AudioFileReader(item.Metadata.FilePath);
                WaveOut output = playbackOutput = new WaveOut();
                output.PlaybackStopped += (_, _) =>
                {
                    if (playbackOutput == output)
                        StopPlayback();
                };
                output.Init(playbackReader);
                currentPlaybackPath = item.Metadata.FilePath;
                output.Play();
                PlayButton.Content = "Stop";
                PlayButton.IsEnabled = true;
                SetStatus(null);
            }
            catch (Exception ex)
            {
                StopPlayback();
                SetStatus($"Cannot play {item.Metadata.FileName}: {ex.Message}");
            }
        }

        /// <summary>
        /// Gets the selected recording, or says that its file is gone.
        /// </summary>
        private bool TryGetSelectedFile(out TarRecordingListItem item)
        {
            item = RecordingsGrid.SelectedItem as TarRecordingListItem;
            if (item == null)
                return false;
            if (File.Exists(item.Metadata?.FilePath))
                return true;

            RefreshRecordings();
            SetStatus("The selected recording's file is missing.");
            return false;
        }

        private void RecordingsGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (ItemsControl.ContainerFromElement(RecordingsGrid, e.OriginalSource as DependencyObject) is DataGridRow)
                Play_Click(sender, e);
        }

        private void RecordingsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            PlayButton.IsEnabled = RecordingsGrid.SelectedItem != null || playbackOutput != null;

        private void RecordingMenu_Opened(object sender, RoutedEventArgs e)
        {
            foreach (MenuItem item in ((ContextMenu)sender).Items.OfType<MenuItem>())
                item.IsEnabled = RecordingsGrid.SelectedItem != null;
        }

        private void AdvancedFilters_Changed(object sender, RoutedEventArgs e) => UpdateSummary();

        private void ShowInFolder_Click(object sender, RoutedEventArgs e)
        {
            if (TryGetSelectedFile(out TarRecordingListItem item))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.Metadata.FilePath}\"") { UseShellExecute = true });
        }

        private void ShowFolder_Click(object sender, RoutedEventArgs e)
        {
            if (TarManager.TryEnsureRecordingRoot(tarManager.GetConfiguredRecordingRoot(), out string rootPath, out string errorMessage))
                Process.Start(new ProcessStartInfo(rootPath) { UseShellExecute = true });
            else
                SetStatus($"Recording folder unavailable: {errorMessage}");
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (RecordingsGrid.SelectedItem is not TarRecordingListItem item ||
                !ConfirmWindow.Ask(this, $"Delete recording '{item.Metadata.FileName}'?", "The file is deleted from this computer.", "Delete"))
                return;

            if (string.Equals(currentPlaybackPath, item.Metadata.FilePath, StringComparison.OrdinalIgnoreCase))
                StopPlayback();

            bool deleted = tarManager.DeleteRecording(item.Metadata, out string errorMessage);
            RefreshRecordings();
            if (!deleted)
                SetStatus(errorMessage);
        }

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            SearchText = string.Empty;
            SelectedDirectionFilter = "All";
            SelectedProtocolFilter = "All";
            SelectedEncryptionFilter = "All";
            SystemFilter = string.Empty;
            ChannelFilter = string.Empty;
            TalkgroupFilter = string.Empty;
            SourceIdFilter = string.Empty;
            AliasFilter = string.Empty;
            StartDateFilter = null;
            EndDateFilter = null;
        }

        private void ColumnsButton_Click(object sender, RoutedEventArgs e)
        {
            if (ColumnsContextMenu == null)
                return;

            ColumnsContextMenu.PlacementTarget = ColumnsButton;
            ColumnsContextMenu.IsOpen = true;
        }

        private void ColumnVisibilityMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem menuItem || menuItem.Tag is not string columnKey)
                return;

            DataGridColumn column = GetColumnByKey(columnKey);
            if (column == null)
                return;

            column.Visibility = menuItem.IsChecked ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RefreshRecordings(bool rebuildIndex = false)
        {
            _ = RefreshRecordingsAsync(rebuildIndex);
        }

        private async Task RefreshRecordingsAsync(bool rebuildIndex)
        {
            refreshCancellationTokenSource?.Cancel();
            refreshCancellationTokenSource?.Dispose();
            refreshCancellationTokenSource = new CancellationTokenSource();
            CancellationToken cancellationToken = refreshCancellationTokenSource.Token;

            RefreshButton.IsEnabled = false;
            SetStatus(null);
            CountTextBlock.Text = "Loading recordings…";

            try
            {
                List<TarRecordingMetadata> metadata = await Task.Run(() => tarManager.LoadRecordings(cancellationToken, rebuildIndex), cancellationToken);
                if (cancellationToken.IsCancellationRequested)
                    return;

                List<TarRecordingListItem> items = metadata
                    .Select(recording => new TarRecordingListItem { Metadata = recording })
                    .ToList();

                ApplyRecordings(items);

            }
            catch (OperationCanceledException)
            {
                /* newer refresh superseded this one */
            }
            catch (Exception ex)
            {
                SetStatus($"Unable to read the recordings: {ex.Message}");
            }
            finally
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    RefreshButton.IsEnabled = true;
                    UpdateSummary();
                }
            }
        }

        private void ApplyRecordings(IEnumerable<TarRecordingListItem> items)
        {
            List<TarRecordingListItem> recordingItems = items?.ToList() ?? new List<TarRecordingListItem>();
            ICollectionView view = CollectionViewSource.GetDefaultView(recordingItems);
            view.Filter = FilterRecording;
            view.SortDescriptions.Add(new SortDescription(nameof(TarRecordingListItem.UtcStartSortKey), ListSortDirection.Descending));
            RecordingsView = view;
            recordingCount = recordingItems.Count;
            UpdateSummary();
        }

        /// <summary>
        /// Shows how many recordings pass the filters, and whether any filter is set.
        /// </summary>
        private void UpdateSummary()
        {
            CountTextBlock.Text = $"{RecordingsView?.Cast<object>().Count() ?? 0} of {recordingCount} recordings";
            bool advanced = new[] { SystemFilter, ChannelFilter, TalkgroupFilter, SourceIdFilter, AliasFilter }.Any(text => !string.IsNullOrWhiteSpace(text)) ||
                StartDateFilter.HasValue || EndDateFilter.HasValue;
            AdvancedFilters.Header = advanced && !AdvancedFilters.IsExpanded ? "Advanced Filters (in use)" : "Advanced Filters";
            ClearFiltersButton.IsEnabled = advanced || !string.IsNullOrWhiteSpace(SearchText) ||
                SelectedDirectionFilter != "All" || SelectedProtocolFilter != "All" || SelectedEncryptionFilter != "All";
        }

        private void InitializeColumnVisibilityMenu()
        {
            TimeColumnMenuItem.IsChecked = TimeColumn.Visibility == Visibility.Visible;
            DurationColumnMenuItem.IsChecked = DurationColumn.Visibility == Visibility.Visible;
            ChannelColumnMenuItem.IsChecked = ChannelColumn.Visibility == Visibility.Visible;
            TalkgroupColumnMenuItem.IsChecked = TalkgroupColumn.Visibility == Visibility.Visible;
            SourceIdColumnMenuItem.IsChecked = SourceIdColumn.Visibility == Visibility.Visible;
            AliasColumnMenuItem.IsChecked = AliasColumn.Visibility == Visibility.Visible;
            DirectionColumnMenuItem.IsChecked = DirectionColumn.Visibility == Visibility.Visible;
            ProtocolColumnMenuItem.IsChecked = ProtocolColumn.Visibility == Visibility.Visible;
            SystemColumnMenuItem.IsChecked = SystemColumn.Visibility == Visibility.Visible;
            EncryptionColumnMenuItem.IsChecked = EncryptionColumn.Visibility == Visibility.Visible;
        }

        private DataGridColumn GetColumnByKey(string columnKey)
        {
            return columnKey switch
            {
                "Time" => TimeColumn,
                "Duration" => DurationColumn,
                "Channel" => ChannelColumn,
                "Talkgroup" => TalkgroupColumn,
                "SourceId" => SourceIdColumn,
                "Alias" => AliasColumn,
                "Direction" => DirectionColumn,
                "Protocol" => ProtocolColumn,
                "System" => SystemColumn,
                "Encryption" => EncryptionColumn,
                _ => null
            };
        }

        private bool FilterRecording(object obj)
        {
            if (obj is not TarRecordingListItem item || item.Metadata == null)
                return false;

            if (!MatchesTextFilter(SearchText,
                item.SystemName,
                item.ChannelName,
                item.TalkgroupId,
                item.SubscriberId,
                item.SubscriberAlias,
                item.Protocol,
                item.Metadata.FileName))
                return false;

            if (!MatchesTextFilter(SystemFilter, item.SystemName))
                return false;
            if (!MatchesTextFilter(ChannelFilter, item.ChannelName))
                return false;
            if (!MatchesTextFilter(TalkgroupFilter, item.TalkgroupId))
                return false;
            if (!MatchesTextFilter(SourceIdFilter, item.SubscriberId))
                return false;
            if (!MatchesTextFilter(AliasFilter, item.SubscriberAlias))
                return false;

            if (!string.Equals(SelectedDirectionFilter, "All", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(item.Direction, SelectedDirectionFilter, StringComparison.OrdinalIgnoreCase))
                return false;

            if (!string.Equals(SelectedProtocolFilter, "All", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(item.Protocol, SelectedProtocolFilter, StringComparison.OrdinalIgnoreCase))
                return false;

            if (string.Equals(SelectedEncryptionFilter, "Clear", StringComparison.OrdinalIgnoreCase) && item.Metadata.IsEncrypted)
                return false;
            if (string.Equals(SelectedEncryptionFilter, "Encrypted", StringComparison.OrdinalIgnoreCase) && !item.Metadata.IsEncrypted)
                return false;

            DateTime localDate = item.LocalStartTime.Date;
            if (StartDateFilter.HasValue && localDate < StartDateFilter.Value.Date)
                return false;
            if (EndDateFilter.HasValue && localDate > EndDateFilter.Value.Date)
                return false;

            return true;
        }

        private static bool MatchesTextFilter(string filter, params string[] values)
        {
            if (string.IsNullOrWhiteSpace(filter))
                return true;

            string trimmedFilter = filter.Trim();
            foreach (string value in values)
            {
                if (!string.IsNullOrWhiteSpace(value) &&
                    value.IndexOf(trimmedFilter, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }

        private void SetFilterProperty<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
                return;

            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            RecordingsView?.Refresh();
            UpdateSummary();
        }

        private void StopPlayback()
        {
            if (playbackOutput != null)
            {
                try
                {
                    playbackOutput.Stop();
                }
                catch
                {
                    /* best effort */
                }

                playbackOutput.Dispose();
                playbackOutput = null;
            }

            playbackReader?.Dispose();
            playbackReader = null;
            currentPlaybackPath = string.Empty;
            PlayButton.Content = "Play";
            PlayButton.IsEnabled = RecordingsGrid.SelectedItem != null;
        }

        private void SetStatus(string message) => StatusTextBlock.Text = message ?? string.Empty;

        public event PropertyChangedEventHandler PropertyChanged;
    }
}
