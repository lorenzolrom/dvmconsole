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

using Microsoft.Win32;

namespace dvmconsole
{
    public partial class MainWindow
    {
        private static readonly TimeSpan WAKE_DEVICE_WAIT = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan WAKE_CONNECTION_WAIT = TimeSpan.FromSeconds(30);

        private bool isAsleep;
        private bool holdAnnouncements;
        /// <summary>
        /// Counts sleeps and wakes, so work waiting after one wake stops if the PC sleeps again.
        /// </summary>
        private int sleepWakeGeneration;

        private void StartSleepWakeHandling() => SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;

        private void StopSleepWakeHandling() => SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged;

        private void SystemEvents_PowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (!Dispatcher.CheckAccess())
            {
                // Windows waits only briefly before sleeping, so finish unkeying before returning.
                if (e.Mode == PowerModes.Suspend)
                    Dispatcher.Invoke(PrepareForSleep, System.Windows.Threading.DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(1));
                else
                    Dispatcher.BeginInvoke(new Action(() => SystemEvents_PowerModeChanged(sender, e)));
                return;
            }

            if (e.Mode == PowerModes.Suspend)
                PrepareForSleep();
            else if (e.Mode == PowerModes.Resume)
                _ = ResumeFromSleepAsync();
        }

        /// <summary>
        /// Ends every transmission while the network is still up.
        /// </summary>
        private void PrepareForSleep()
        {
            if (isAsleep || isShuttingDown)
                return;
            isAsleep = true;
            holdAnnouncements = true;
            sleepWakeGeneration++;
            Log.WriteLine("PC is going to sleep: ending all transmissions.");

            TryResourceCleanup(ReleaseAllPtt);
            TryResourceCleanup(CancelAllToneTransmissions);
            TryResourceCleanup(StopAllTonePlayback);
            foreach (var member in GetPttResourceCards().Select(card => (System: card.ResourceSystemName, card.DstId)).Distinct())
                TryResourceCleanup(() => patchManager.StopMember(member.System, member.DstId));
        }

        /// <summary>
        /// Reconnects at once instead of waiting for missed pings, and restores audio when its devices are back.
        /// </summary>
        private async Task ResumeFromSleepAsync()
        {
            // Windows reports one wake more than once.
            if (!isAsleep || isShuttingDown)
                return;
            isAsleep = false;
            int generation = ++sleepWakeGeneration;
            bool IsCurrent() => generation == sleepWakeGeneration && !isShuttingDown;
            Log.WriteLine("PC woke up: reconnecting.");

            try
            {
                SkipMissedAnnouncements();

                List<FneConnectionEntry> entries;
                lock (fneConnectionEntries)
                    entries = fneConnectionEntries.Values.Where(entry => entry.DesiredStarted).ToList();
                // Restarting also ends calls that were being received when the PC went to sleep.
                Task reconnect = Task.WhenAll(entries.Select(entry =>
                    RunFneConnectionOperationAsync(entry, FneConnectionOperation.Restart, showError: false)));

                await RestoreAudioAfterWakeAsync(IsCurrent);
                await reconnect;

                long deadline = Environment.TickCount64 + (long)WAKE_CONNECTION_WAIT.TotalMilliseconds;
                while (IsCurrent() && Environment.TickCount64 < deadline && entries.Any(entry => entry.DesiredStarted && !entry.IsConnected))
                    await Task.Delay(500);
            }
            catch (Exception ex)
            {
                Log.StackTrace(ex, false);
            }
            finally
            {
                if (generation == sleepWakeGeneration)
                    holdAnnouncements = false;
            }
        }

        /// <summary>
        /// USB audio devices come back a few seconds after the PC does.
        /// </summary>
        private async Task RestoreAudioAfterWakeAsync(Func<bool> isCurrent)
        {
            if (App.NoAudio)
                return;
            string input = settingsManager.AudioInputDeviceKey;
            string output = settingsManager.MasterOutputDeviceKey;
            long deadline = Environment.TickCount64 + (long)WAKE_DEVICE_WAIT.TotalMilliseconds;
            while (isCurrent() && Environment.TickCount64 < deadline &&
                await Task.Run(() => AudioDeviceResolver.DescribeMissingDevices(input, output, null)) != null)
                await Task.Delay(1000);
            if (!isCurrent())
                return;
            audioManager.ReloadOutputDevices();
            ApplyConfiguredInputDevice();
        }

        /// <summary>
        /// Announcements that came due during sleep are out of date, so they are skipped instead of all being sent now.
        /// </summary>
        private void SkipMissedAnnouncements()
        {
            DateTime now = DateTime.Now;
            List<SettingsManager.AlertToneScheduleConfig> schedules = settingsManager.GetAlertToneScheduleConfigs();
            List<SettingsManager.AlertToneScheduleConfig> missed = schedules.Where(schedule => schedule.Enabled && schedule.NextRunLocal <= now).ToList();
            if (missed.Count == 0)
                return;
            foreach (SettingsManager.AlertToneScheduleConfig schedule in missed)
                AdvanceAlertToneSchedule(schedule, now);
            settingsManager.SaveAlertToneScheduleConfigs(schedules);
            string message = $"Not sent because the PC was asleep: {string.Join(", ", missed.Select(schedule => schedule.DisplayName))}";
            Log.WriteWarning(message);
            ShowOperatorNotice(message);
        }

        private void CancelAllToneTransmissions()
        {
            lock (toneTransmitSync)
            {
                foreach (CancellationTokenSource cancel in activeToneTransmitCancels.Values.ToArray())
                    cancel.Cancel();
                CancelAllPendingAlertToneSendsLocked();
            }
        }
    }
}
