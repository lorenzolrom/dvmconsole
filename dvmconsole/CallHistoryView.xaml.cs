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

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using NAudio.Wave;

namespace dvmconsole
{
    /// <summary>
    /// The call history table, shown in its own window and docked in the main window.
    /// </summary>
    public partial class CallHistoryView : UserControl
    {
        private const string IDLE_STATUS = "Double-click a call to play its recording.";

        private readonly Dictionary<string, DataGridColumn> columnsByKey;
        private CallHistoryWindow history;
        private SettingsManager settingsManager;
        private WaveOut playbackOutput;
        private AudioFileReader playbackReader;

        public CallHistoryView()
        {
            InitializeComponent();
            PlaybackStatusText.Text = IDLE_STATUS;
            columnsByKey = new Dictionary<string, DataGridColumn>
            {
                { "Timestamp", TimestampColumn },
                { "Channel", ChannelColumn },
                { "RidAlias", RidAliasColumn },
                { "Rid", RidColumn },
                { "Tgid", TgidColumn },
                { "EncryptionKeyId", EncryptionKeyIdColumn }
            };
        }

        /// <summary>
        /// Shows the calls kept by the given window.
        /// </summary>
        internal void Attach(CallHistoryWindow history, SettingsManager settingsManager)
        {
            this.history = history;
            this.settingsManager = settingsManager;
            DataContext = history.ViewModel;
            ApplyColumnSettings();
        }

        /// <summary>
        /// Stops playback and keeps the column layout when a docked view is removed.
        /// </summary>
        internal void Close()
        {
            StopPlayback();
            SaveColumns();
            DataContext = null;
        }

        internal void SaveColumns() => settingsManager.SaveCallHistoryWindowSettings(settingsManager.CallHistoryWindowPlacement, GetColumnSettings());

        /// <summary>
        /// Acknowledges a page or plays the recording belonging to the clicked call.
        /// </summary>
        private void CallHistoryRow_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || sender is not DataGridRow row || row.Item is not CallEntry entry)
                return;

            if (history.TryAcknowledgePage(entry))
            {
                e.Handled = true;
                return;
            }
            if (entry.IsEvent)
                return;

            e.Handled = true;
            PlayRecording(entry);
        }

        private void PlayRecording(CallEntry entry)
        {
            StopPlayback();
            if (App.NoAudio)
            {
                PlaybackStatusText.Text = App.NO_AUDIO_MESSAGE;
                return;
            }
            if (entry.Recording == null)
            {
                PlaybackStatusText.Text = "No TAR recording was captured for this call.";
                return;
            }

            if (!entry.Recording.IsCompleted)
            {
                PlaybackStatusText.Text = "This call is still recording or being saved. Try again shortly.";
                return;
            }

            TarRecordingMetadata recording = entry.Recording.IsCompletedSuccessfully ? entry.Recording.Result : null;
            if (recording == null)
            {
                PlaybackStatusText.Text = "No TAR audio was saved for this call.";
                return;
            }

            if (string.IsNullOrWhiteSpace(recording.FilePath) || !File.Exists(recording.FilePath))
            {
                PlaybackStatusText.Text = "The TAR recording for this call is no longer available.";
                return;
            }

            try
            {
                playbackReader = new AudioFileReader(recording.FilePath);
                playbackOutput = new WaveOut();
                playbackOutput.PlaybackStopped += PlaybackOutput_PlaybackStopped;
                playbackOutput.Init(playbackReader);
                playbackOutput.Play();
                StopPlaybackButton.IsEnabled = true;
                PlaybackStatusText.Text = $"Playing {entry.Channel} / RID {entry.SrcIdText} at {entry.Timestamp}";
            }
            catch (Exception ex)
            {
                StopPlayback();
                PlaybackStatusText.Text = $"Unable to play TAR recording. {ex.Message}";
            }
        }

        private void PlaybackOutput_PlaybackStopped(object sender, StoppedEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                // A queued completion from the previous call must not stop a newer playback.
                if (!ReferenceEquals(sender, playbackOutput))
                    return;

                StopPlayback();
                PlaybackStatusText.Text = e.Exception == null ? "Playback finished." : $"Unable to play TAR recording. {e.Exception.Message}";
            }));
        }

        private void StopPlayback_Click(object sender, RoutedEventArgs e)
        {
            StopPlayback();
            PlaybackStatusText.Text = "Playback stopped.";
        }

        private void ShowAll_Click(object sender, RoutedEventArgs e) => history.ViewModel.ChannelFilter = null;

        internal void StopPlayback()
        {
            if (playbackOutput != null)
            {
                playbackOutput.PlaybackStopped -= PlaybackOutput_PlaybackStopped;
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
            StopPlaybackButton.IsEnabled = false;
            PlaybackStatusText.Text = IDLE_STATUS;
        }

        private void ApplyColumnSettings()
        {
            List<SettingsManager.GridColumnConfig> columnSettings = settingsManager?.CallHistoryColumns;
            if (columnSettings == null || columnSettings.Count == 0)
                return;

            foreach (SettingsManager.GridColumnConfig columnSetting in columnSettings)
            {
                if (!columnsByKey.TryGetValue(columnSetting.Key, out DataGridColumn column))
                    continue;

                if (columnSetting.Width > 0)
                    column.Width = new DataGridLength(columnSetting.Width);

                column.Visibility = columnSetting.Visible ? Visibility.Visible : Visibility.Collapsed;
            }

            foreach (SettingsManager.GridColumnConfig columnSetting in columnSettings.OrderBy(c => c.DisplayIndex))
            {
                if (!columnsByKey.TryGetValue(columnSetting.Key, out DataGridColumn column))
                    continue;

                int displayIndex = Math.Max(0, Math.Min(CallHistoryGrid.Columns.Count - 1, columnSetting.DisplayIndex));
                if (column.DisplayIndex != displayIndex)
                    column.DisplayIndex = displayIndex;
            }
        }

        internal IEnumerable<SettingsManager.GridColumnConfig> GetColumnSettings()
        {
            return columnsByKey
                .Select(kvp => new SettingsManager.GridColumnConfig
                {
                    Key = kvp.Key,
                    DisplayIndex = kvp.Value.DisplayIndex,
                    Width = kvp.Value.ActualWidth > 0 ? kvp.Value.ActualWidth : kvp.Value.Width.Value,
                    Visible = kvp.Value.Visibility == Visibility.Visible
                })
                .OrderBy(column => column.DisplayIndex)
                .ToList();
        }
    }
}
