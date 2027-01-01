// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2025 Caleb, K4PHP
*   Copyright (C) 2025 Bryan Biedenkapp, N2PLL
*
*/

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace dvmconsole
{
    /// <summary>
    /// Data structure representing a call entry.
    /// </summary>
    public class CallEntry : DependencyObject
    {
        public static readonly DependencyProperty BackgroundColorProperty =
            DependencyProperty.Register(nameof(BackgroundColor), typeof(Brush), typeof(CallEntry), new PropertyMetadata(Brushes.Transparent));
        public static readonly DependencyProperty ForegroundColorProperty =
            DependencyProperty.Register(nameof(ForegroundColor), typeof(Brush), typeof(CallEntry), new PropertyMetadata(Brushes.White));

        public static readonly DependencyProperty SrcIdProperty =
            DependencyProperty.Register(nameof(SrcId), typeof(int?), typeof(CallEntry), new PropertyMetadata(null));
        public static readonly DependencyProperty SrcIdTextProperty =
            DependencyProperty.Register(nameof(SrcIdText), typeof(string), typeof(CallEntry), new PropertyMetadata(string.Empty));
        public static readonly DependencyProperty RidAliasProperty =
            DependencyProperty.Register(nameof(RidAlias), typeof(string), typeof(CallEntry), new PropertyMetadata(string.Empty));
        public static readonly DependencyProperty EncryptionKeyIdProperty =
            DependencyProperty.Register(nameof(EncryptionKeyId), typeof(ushort?), typeof(CallEntry), new PropertyMetadata(null));

        public static readonly DependencyProperty IsLiveProperty =
            DependencyProperty.Register(nameof(IsLive), typeof(bool), typeof(CallEntry), new PropertyMetadata(false));
        public static readonly DependencyProperty IsEncryptedProperty =
            DependencyProperty.Register(nameof(IsEncrypted), typeof(bool), typeof(CallEntry), new PropertyMetadata(false));

        /// <summary>
        /// True while the call is still running.
        /// </summary>
        public bool IsLive
        {
            get { return (bool)GetValue(IsLiveProperty); }
            set { SetValue(IsLiveProperty, value); }
        }

        /// <summary>
        /// True when any part of the call was encrypted.
        /// </summary>
        public bool IsEncrypted
        {
            get { return (bool)GetValue(IsEncryptedProperty); }
            set { SetValue(IsEncryptedProperty, value); }
        }

        /// <summary>
        /// On-air key ID, independent of recording and the channel's transmit key.
        /// </summary>
        public ushort? EncryptionKeyId
        {
            get { return (ushort?)GetValue(EncryptionKeyIdProperty); }
            set { SetValue(EncryptionKeyIdProperty, value); }
        }

        /*
        ** Properties
        */

        /// <summary>
        /// Textual name of channel call was received on.
        /// </summary>
        public string Channel { get; set; }
        /// <summary>
        /// The patch that sent the call out on this channel, or null.
        /// </summary>
        public string Patch { get; set; }
        /// <summary>
        /// Channel display text.
        /// </summary>
        public string ChannelText => Patch == null ? Channel : $"{Channel} (Patch: {Patch})";
        /// <summary>
        /// Source ID.
        /// </summary>
        public int? SrcId
        {
            get { return (int?)GetValue(SrcIdProperty); }
            set { SetValue(SrcIdProperty, value); }
        }
        /// <summary>
        /// Source ID display text.
        /// </summary>
        public string SrcIdText
        {
            get { return (string)GetValue(SrcIdTextProperty); }
            set { SetValue(SrcIdTextProperty, value); }
        }
        /// <summary>
        /// Destination ID.
        /// </summary>
        public int? DstId { get; set; }
        /// <summary>
        /// Destination ID display text.
        /// </summary>
        public string DstIdText { get; set; } = string.Empty;

        /// <summary>
        /// Resolved RID alias when available.
        /// </summary>
        public string RidAlias
        {
            get { return (string)GetValue(RidAliasProperty); }
            set { SetValue(RidAliasProperty, value); }
        }

        /// <summary>
        /// Timestamp for entry.
        /// </summary>
        public string Timestamp { get; set; }

        /// <summary>
        /// True when this row is an informational console/FNE event instead of a call.
        /// </summary>
        public bool IsEvent { get; set; }

        /// <summary>
        /// True when this row is a page received from a radio.
        /// </summary>
        public bool IsPage { get; set; }

        /// <summary>
        /// True when this row represents a console-originated transmit call.
        /// </summary>
        public bool IsConsoleTx { get; set; }

        /// <summary>
        /// Transport stream ID associated with this RX or console TX row.
        /// </summary>
        public uint? StreamId { get; set; }

        /// <summary>
        /// The exact TAR session for this call, completed after its recording is saved.
        /// </summary>
        public Task<TarRecordingMetadata> Recording { get; set; }

        /// <summary>
        /// Background color for call entry.
        /// </summary>
        public Brush BackgroundColor
        {
            get { return (Brush)GetValue(BackgroundColorProperty); }
            set { SetValue(BackgroundColorProperty, value); }
        }

        /// <summary>
        /// Foreground color for call entry.
        /// </summary>
        public Brush ForegroundColor
        {
            get { return (Brush)GetValue(ForegroundColorProperty); }
            set { SetValue(ForegroundColorProperty, value); }
        }
    } // public class CallEntry : DependencyObject

    /// <summary>
    /// Data view model representing the call history.
    /// </summary>
    public class CallHistoryViewModel : INotifyPropertyChanged
    {
        private string channelFilter;

        /// <summary>
        /// Collection of call history entries.
        /// </summary>
        public ObservableCollection<CallEntry> CallHistory { get; } = new ObservableCollection<CallEntry>();

        /// <summary>
        /// The entries shown, in every place the history is shown.
        /// </summary>
        public ICollectionView Entries { get; }

        /// <summary>
        /// Name of the only channel to show, or null for every call.
        /// </summary>
        public string ChannelFilter
        {
            get => channelFilter;
            set
            {
                if (channelFilter == value)
                    return;
                channelFilter = value;
                Entries.Filter = value == null ? null : entry => (entry as CallEntry)?.Channel == value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ChannelFilter)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FilterText)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FilterVisibility)));
            }
        }

        public string FilterText => $"Channel: {channelFilter}";
        public Visibility FilterVisibility => channelFilter == null ? Visibility.Collapsed : Visibility.Visible;

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>
        /// Initializes a new instance of the <see cref="CallHistoryViewModel"/> class.
        /// </summary>
        public CallHistoryViewModel()
        {
            Entries = CollectionViewSource.GetDefaultView(CallHistory);
        }
    } // public class CallHistoryViewModel

    /// <summary>
    /// Interaction logic for CallHistoryWindow.xaml.
    /// </summary>
    public partial class CallHistoryWindow : Window
    {
        public const int MAX_CALL_HISTORY = 500;
        internal const string TIMESTAMP_FORMAT = "yyyy-MM-dd HH:mm:ss";
        private int maxCallHistory = MAX_CALL_HISTORY;
        private SettingsManager settingsManager;
        private readonly Dictionary<CallEntry, long> pageHighlights = new Dictionary<CallEntry, long>();
        private readonly Dictionary<CallEntry, Action> pageAcknowledgements = new Dictionary<CallEntry, Action>();
        private DispatcherTimer pageHighlightTimer;

        internal bool HasUnacknowledgedPages => pageHighlights.Count > 0;

        /*
        ** Properties
        */

        /// <summary>
        /// Gets or sets the <see cref="CallHistoryViewModel"/> view model for the window.
        /// </summary>
        public CallHistoryViewModel ViewModel { get; set; }

        /*
        ** Methods
        */

        /// <summary>
        /// Initializes a new instance of the <see cref="CallHistoryWindow"/> class.
        /// </summary>
        /// <param name="settingsManager"></param>
        /// <param name="maxCallHistory"></param>
        public CallHistoryWindow(SettingsManager settingsManager, int maxCallHistory)
        {
            InitializeComponent();
            this.settingsManager = settingsManager;
            this.maxCallHistory = maxCallHistory;
            // clamp max call history count
            if (this.maxCallHistory > MAX_CALL_HISTORY)
                this.maxCallHistory = MAX_CALL_HISTORY;
            if (this.maxCallHistory < 5)
                this.maxCallHistory = 5;

            ViewModel = new CallHistoryViewModel();
            DataContext = ViewModel;

            ApplyWindowPlacement();
            HistoryView.PlaybackRow.Margin = new Thickness(12, 13, 112, 13);
            HistoryView.Attach(this, settingsManager);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="e"></param>
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            HistoryView.StopPlayback();
            SaveWindowSettings();
            e.Cancel = true;
            this.Hide();
        }

        private void ApplyWindowPlacement()
        {
            SettingsManager.WindowPlacementConfig placement = settingsManager?.CallHistoryWindowPlacement;
            if (placement == null)
                return;

            Width = placement.Width > 0 ? placement.Width : SettingsManager.DEFAULT_CALL_HISTORY_WINDOW_WIDTH;
            Height = placement.Height > 0 ? placement.Height : SettingsManager.DEFAULT_CALL_HISTORY_WINDOW_HEIGHT;

            if (placement.Left.HasValue && placement.Top.HasValue)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = ClampToVirtualScreen(placement.Left.Value, SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenWidth, Width);
                Top = ClampToVirtualScreen(placement.Top.Value, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenHeight, Height);
            }
        }

        private void SaveWindowSettings()
        {
            if (settingsManager == null)
                return;

            Rect bounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, Width, Height)
                : RestoreBounds;

            settingsManager.SaveCallHistoryWindowSettings(
                new SettingsManager.WindowPlacementConfig
                {
                    Left = bounds.Left,
                    Top = bounds.Top,
                    Width = bounds.Width,
                    Height = bounds.Height
                },
                HistoryView.GetColumnSettings());
        }

        private static double ClampToVirtualScreen(double coordinate, double screenStart, double screenSize, double windowSize)
        {
            double min = screenStart;
            double max = screenStart + Math.Max(0, screenSize - windowSize);
            return Math.Max(min, Math.Min(max, coordinate));
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="channel"></param>
        /// <param name="srcId"></param>
        /// <param name="dstId"></param>
        /// <param name="ridAlias"></param>
        /// <param name="timestamp"></param>
        /// <param name="recording"></param>
        public CallEntry AddCall(string channel, int srcId, int dstId, string ridAlias, string timestamp, Task<TarRecordingMetadata> recording = null)
        {
            return Dispatcher.Invoke(() =>
            {
                TrimHistoryForNewEntry();

                CallEntry entry = new CallEntry
                {
                    Channel = channel,
                    SrcId = srcId,
                    SrcIdText = srcId.ToString(),
                    DstId = dstId,
                    DstIdText = dstId.ToString(),
                    RidAlias = ridAlias ?? string.Empty,
                    Timestamp = timestamp,
                    Recording = recording,
                    IsEvent = false,
                    ForegroundColor = settingsManager?.DarkMode == false ? Brushes.Black : Brushes.White,
                    BackgroundColor = Brushes.Transparent
                };
                ViewModel.CallHistory.Insert(0, entry);
                return entry;
            });
        }

        /// <summary>
        /// Adds an informational row to the call history.
        /// </summary>
        /// <param name="source"></param>
        /// <param name="message"></param>
        /// <returns>The new row, or null when nothing was added.</returns>
        public CallEntry AddEvent(string source, string message, string ridText = null, string tgidText = null, Brush foreground = null)
        {
            if (string.IsNullOrWhiteSpace(message))
                return null;

            return Dispatcher.Invoke(() =>
            {
                TrimHistoryForNewEntry();

                CallEntry entry = new CallEntry
                {
                    Channel = string.IsNullOrWhiteSpace(source) ? "Console" : source.Trim(),
                    RidAlias = message.Trim(),
                    SrcIdText = ridText?.Trim() ?? string.Empty,
                    DstIdText = tgidText?.Trim() ?? string.Empty,
                    Timestamp = DateTime.Now.ToString(TIMESTAMP_FORMAT),
                    IsEvent = true,
                    ForegroundColor = foreground ?? (settingsManager?.DarkMode == false ? Brushes.Black : Brushes.White),
                    BackgroundColor = Brushes.Transparent
                };
                ViewModel.CallHistory.Insert(0, entry);
                return entry;
            });
        }

        /// <summary>
        /// Adds a received page with a solid blue highlight for sixty seconds.
        /// Pages are system events, not voice calls or TAR recordings.
        /// </summary>
        public void AddPage(string systemName, int sourceId, string alias, DateTime receivedAt, Action acknowledge = null)
        {
            Dispatcher.Invoke(() =>
            {
                TrimHistoryForNewEntry();
                CallEntry entry = new CallEntry
                {
                    Channel = systemName,
                    SrcId = sourceId,
                    SrcIdText = sourceId.ToString(),
                    RidAlias = alias ?? string.Empty,
                    Timestamp = receivedAt.ToString(TIMESTAMP_FORMAT),
                    IsEvent = true,
                    IsPage = true,
                    ForegroundColor = Brushes.White,
                    BackgroundColor = Brushes.RoyalBlue
                };
                ViewModel.CallHistory.Insert(0, entry);
                pageHighlights[entry] = Stopwatch.GetTimestamp();
                if (acknowledge != null)
                    pageAcknowledgements[entry] = acknowledge;
                pageHighlightTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(1),
                    DispatcherPriority.Background, UpdatePageHighlights, Dispatcher);
                pageHighlightTimer.Start();
            });
        }

        private void UpdatePageHighlights(object sender, EventArgs e)
        {
            foreach (var page in pageHighlights.ToArray())
            {
                if (Stopwatch.GetElapsedTime(page.Value) < TimeSpan.FromSeconds(60))
                    continue;

                AcknowledgePage(page.Key);
            }
            if (pageHighlights.Count == 0)
                pageHighlightTimer?.Stop();
        }

        /// <summary>
        /// Clears a page's highlight and silences its alert.
        /// </summary>
        /// <returns>False when the row is not a page waiting to be acknowledged.</returns>
        internal bool TryAcknowledgePage(CallEntry entry)
        {
            if (!pageHighlights.ContainsKey(entry))
                return false;
            AcknowledgePage(entry);
            return true;
        }

        private void AcknowledgePage(CallEntry entry)
        {
            pageHighlights.Remove(entry);
            ResetEntryColors(entry);
            if (pageHighlights.Count == 0)
                pageHighlightTimer?.Stop();
            if (pageAcknowledgements.Remove(entry, out Action acknowledge))
            {
                try { acknowledge(); }
                catch (Exception ex) { Log.WriteWarning($"Unable to stop page alert: {ex.Message}"); }
            }
        }

        /// <summary>
        /// Stops pending page notifications before resources are reloaded or shut down.
        /// </summary>
        public void ClearPageAlerts()
        {
            Dispatcher.Invoke(() =>
            {
                foreach (CallEntry entry in pageHighlights.Keys.ToArray())
                    AcknowledgePage(entry);
            });
        }

        /// <summary>
        /// Adds a console-originated transmit row and marks it active.
        /// </summary>
        /// <param name="channel"></param>
        /// <param name="srcId"></param>
        /// <param name="dstId"></param>
        /// <param name="ridAlias"></param>
        /// <param name="timestamp"></param>
        /// <param name="streamId"></param>
        /// <param name="recording"></param>
        /// <param name="patchName">The patch that sends this call, when it is not the operator's own.</param>
        public CallEntry AddConsoleTransmission(string channel, int srcId, int dstId, string ridAlias, string timestamp, uint streamId, Task<TarRecordingMetadata> recording = null, ushort? encryptionKeyId = null, string patchName = null)
        {
            if (string.IsNullOrWhiteSpace(channel) || streamId == 0)
                return null;

            return Dispatcher.Invoke(() =>
            {
                TrimHistoryForNewEntry();

                CallEntry entry = new CallEntry
                {
                    Channel = channel,
                    Patch = patchName,
                    SrcId = srcId,
                    SrcIdText = srcId.ToString(),
                    DstId = dstId,
                    DstIdText = dstId.ToString(),
                    RidAlias = ridAlias ?? string.Empty,
                    Timestamp = timestamp,
                    IsConsoleTx = true,
                    IsLive = true,
                    IsEncrypted = encryptionKeyId != null,
                    EncryptionKeyId = encryptionKeyId,
                    StreamId = streamId,
                    Recording = recording,
                    ForegroundColor = Brushes.White,
                    BackgroundColor = Brushes.Red
                };
                ViewModel.CallHistory.Insert(0, entry);
                return entry;
            });
        }

        /// <summary>
        /// Clears active highlighting for a completed console-originated transmit row.
        /// </summary>
        /// <param name="channel"></param>
        /// <param name="srcId"></param>
        /// <param name="streamId"></param>
        public void ConsoleTransmissionEnded(string channel, int srcId, uint streamId)
        {
            if (string.IsNullOrWhiteSpace(channel) || streamId == 0)
                return;

            Dispatcher.Invoke(() =>
            {
                foreach (var entry in ViewModel.CallHistory.Where(c => c.IsConsoleTx && c.Channel == channel && c.SrcId == srcId && c.StreamId == streamId))
                    ResetEntryColors(entry);
            });
        }

        /// <summary>
        /// Clears active highlighting for a transmission that ended.
        /// </summary>
        /// <param name="entry">Its row, or null when it has none.</param>
        internal void TransmissionEnded(CallEntry entry)
        {
            if (entry != null)
                Dispatcher.Invoke(() => ResetEntryColors(entry));
        }

        private void TrimHistoryForNewEntry()
        {
            if (ViewModel.CallHistory.Count == maxCallHistory)
            {
                CallEntry oldest = ViewModel.CallHistory[maxCallHistory - 1];
                if (pageHighlights.ContainsKey(oldest))
                    AcknowledgePage(oldest);
                ViewModel.CallHistory.RemoveAt(maxCallHistory - 1);
            }
        }

        private void ResetEntryColors(CallEntry entry)
        {
            if (entry == null)
                return;

            if (settingsManager.DarkMode)
                entry.ForegroundColor = Brushes.White;
            else
                entry.ForegroundColor = Brushes.Black;
            entry.BackgroundColor = Brushes.Transparent;
            entry.IsLive = false;
        }
    } // public partial class CallHistoryWindow : Window
} // namespace dvmconsole
