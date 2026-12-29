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
using System.Windows.Threading;
using dvmconsole.Controls;

namespace dvmconsole
{
    public partial class MainWindow
    {
        private const double STATUS_BAR_HEIGHT = 24;
        private static readonly TimeSpan TEMPORARY_NOTICE_DURATION = TimeSpan.FromSeconds(8);

        private DispatcherTimer statusBarTimer;
        private DispatcherTimer statusNoticeTimer;
        private bool isCheckingAudioDevices;
        private string audioWarning;
        private int statusBarTicks;

        private void StartStatusBar()
        {
            UpdateStatusBar();
            CheckAudioDevices();
            statusBarTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
            {
                CheckLostFneLogins();
                UpdateStatusBar();
                UpdateSystemStatusBoxes();
                RefreshTalkgroupAvailability();
                // Generated tones start and stop without a PTT change.
                foreach (System.Windows.Controls.TabItem tab in tabHeaders.Keys.ToList())
                    UpdateTabAudioIndicator(tab);
                // Enumerating devices is slower than everything else here.
                if (++statusBarTicks % 5 == 0)
                    CheckAudioDevices();
            }, Dispatcher);
            statusBarTimer.Start();
        }

        /// <summary>
        /// Moves the window so the status bar is visible. Windows can open it partly below a small screen.
        /// </summary>
        private void KeepWindowOnScreen()
        {
            System.Windows.Media.CompositionTarget target = PresentationSource.FromVisual(this)?.CompositionTarget;
            if (target == null)
                return;

            var area = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle).WorkingArea;
            System.Windows.Point topLeft = target.TransformFromDevice.Transform(new System.Windows.Point(area.Left, area.Top));
            System.Windows.Point bottomRight = target.TransformFromDevice.Transform(new System.Windows.Point(area.Right, area.Bottom));
            // A saved size below the minimum is still shown at the minimum.
            Left = Math.Max(topLeft.X, Math.Min(Left, bottomRight.X - Math.Max(Width, MinWidth)));
            Top = Math.Max(topLeft.Y, Math.Min(Top, bottomRight.Y - Math.Max(Height, MinHeight)));
        }

        /// <summary>
        /// Refreshes the counts at the bottom of the window.
        /// </summary>
        private void UpdateStatusBar()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(UpdateStatusBar));
                return;
            }
            if (isShuttingDown || isReloadingResources || statusBar == null)
                return;

            string codeplugPath = Codeplug?.SourcePath;
            statusCodeplug.Text = string.IsNullOrEmpty(codeplugPath) ? "No codeplug open" : openCodeplug?.Name ?? Path.GetFileName(codeplugPath);
            statusCodeplug.ToolTip = codeplugPath;

            // Several cards can share one key.
            var keys = GetPttResourceCards()
                .Where(card => card.ConfiguredChannel?.HasEncryptionConfig() == true)
                .GroupBy(card => (System: card.ResourceSystemName?.Trim().ToUpperInvariant(),
                    Algorithm: card.ConfiguredChannel.Algo?.Trim().ToUpperInvariant(), Id: card.ConfiguredChannel.GetKeyId()))
                .Select(group => group.Any(card => card.HasLoadedTransmitKey()))
                .ToList();
            int loaded = keys.Count(isLoaded => isLoaded);
            SetStatusText(statusKeys, keys.Count == 0 ? null : $"Keys: {loaded}/{keys.Count} loaded", warn: loaded < keys.Count);

            int patches = patchGroupsWindow?.CountActivePatches() ?? 0;
            SetStatusText(statusPatches, patches == 0 ? null : $"{patches} {(patches == 1 ? "patch" : "patches")} active");

            int systems;
            int connected;
            lock (fneConnectionEntries)
            {
                systems = fneConnectionEntries.Count;
                connected = fneConnectionEntries.Values.Count(entry => entry.IsConnected);
            }
            SetStatusText(statusSystems, Codeplug == null ? null : $"{connected}/{systems} systems connected", warn: connected < systems);

            System.Windows.Forms.Keys pttKey = settingsManager.GlobalPTTShortcut;
            SetStatusText(statusPttKey, $"PTT key: {(pttKey == System.Windows.Forms.Keys.None ? "none" : pttKey.ToString())}");
        }

        private static void SetStatusText(System.Windows.Controls.TextBlock block, string text, bool warn = false)
        {
            block.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
            block.Text = text ?? string.Empty;
            if (warn)
                block.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "ConsoleIconAmber");
            else
                block.ClearValue(System.Windows.Controls.TextBlock.ForegroundProperty);
        }

        /// <summary>
        /// Shows a message to the operator in the status bar.
        /// </summary>
        /// <param name="message">Message text.</param>
        /// <param name="temporary">
        /// True for feedback on something the operator just did. Otherwise the message stays until it is clicked, and
        /// is kept in the event history, because nobody may be watching.
        /// </param>
        private void ShowOperatorNotice(string message, bool temporary = false)
        {
            if (string.IsNullOrWhiteSpace(message))
                return;
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(() => ShowOperatorNotice(message, temporary)));
                return;
            }

            // Feedback must not push out a message nobody has read yet.
            if (temporary && statusNotice.Visibility == Visibility.Visible && statusNoticeTimer?.IsEnabled != true)
                return;

            statusNotice.Content = message.ReplaceLineEndings(" ");
            statusNotice.ToolTip = message + "\n\nClick to dismiss.";
            statusNotice.Visibility = Visibility.Visible;
            if (statusNoticeTimer == null)
            {
                statusNoticeTimer = new DispatcherTimer { Interval = TEMPORARY_NOTICE_DURATION };
                statusNoticeTimer.Tick += (_, _) => DismissStatusNotice();
            }
            statusNoticeTimer.Stop();
            if (temporary)
                statusNoticeTimer.Start();
            else
                AddConsoleEventHistoryEntry(message);
        }

        private void StatusNotice_Click(object sender, RoutedEventArgs e) => DismissStatusNotice();

        private void DismissStatusNotice()
        {
            statusNoticeTimer?.Stop();
            statusNotice.Visibility = Visibility.Collapsed;
        }

        /// <summary>
        /// Warns while a chosen microphone or speaker is unplugged and Windows' default is used instead.
        /// </summary>
        private async void CheckAudioDevices()
        {
            if (isCheckingAudioDevices || App.NoAudio || isShuttingDown)
                return;
            isCheckingAudioDevices = true;
            try
            {
                string input = settingsManager.AudioInputDeviceKey;
                string output = settingsManager.MasterOutputDeviceKey;
                HashSet<string> cardKeys = GetPttResourceCards().Select(card => card.AudioOutputKey)
                    .Where(key => key != null).ToHashSet(StringComparer.OrdinalIgnoreCase);
                List<string> cardOutputs = settingsManager.ChannelOutputDeviceKeys
                    .Where(item => cardKeys.Contains(item.Key)).Select(item => item.Value).ToList();

                string warning = await Task.Run(() => AudioDeviceResolver.DescribeMissingDevices(input, output, cardOutputs));
                if (isShuttingDown)
                    return;
                // Otherwise a warning the operator dismissed stays dismissed.
                if (warning != audioWarning)
                    audioWarningBanner.Message = audioWarning = warning;
            }
            catch (Exception ex)
            {
                Log.WriteWarning($"Unable to check audio devices: {ex.Message}");
            }
            finally
            {
                isCheckingAudioDevices = false;
            }
        }
    }
}
