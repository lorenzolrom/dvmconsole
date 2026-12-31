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
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using dvmconsole.Controls;
using fnecore.P25;
using MaterialDesignThemes.Wpf;
using NAudio.Wave;
using Path = System.IO.Path;

namespace dvmconsole
{
    public partial class MainWindow
    {
        private const string EMERGENCY_AUDIO_KEY = "__local-emergency-alarm";
        private const byte P25_SERVICE_OPTION_EMERGENCY = 0x80;
        private const int P25_LDU1_SERVICE_OPTIONS_OFFSET = 39;
        private const int EMERGENCY_FLASH_MS = 500;
        private const int EMERGENCY_BEEPS_PER_CLIP = 10;
        // Longer than the pause between two voice frames, shorter than the time before anyone reuses a stream.
        private const int EMERGENCY_CALL_EXPIRY_MS = 30000;

        private static readonly Lazy<byte[]> EMERGENCY_CLIP_PCM = new(BuildEmergencyClip);

        /// <summary>
        /// One talkgroup with an unacknowledged emergency, whichever cards show it.
        /// </summary>
        private sealed record ActiveEmergency(string ResourceName, uint SourceId, string Source, DateTime ReceivedAt);

        // Owned by the UI dispatcher.
        private readonly Dictionary<string, ActiveEmergency> activeEmergencies = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<(string Resource, uint StreamId, uint SourceId), long> reportedEmergencyCalls = new();
        private readonly Dictionary<TabItem, (object Mode, object Background)> emergencyTabColors = new();
        private readonly Dictionary<TabItem, TabFrameAdorner> emergencyTabFrames = new();
        private DispatcherTimer emergencyFlashTimer;
        private CancellationTokenSource emergencyAlarmCancellation;
        private bool emergencyLit;

        /// <summary>
        /// Raises an alarm when a P25 call carries the emergency bit. Unlike call audio, this does not depend on the
        /// card being selected or its zone being shown: nobody should miss an emergency because of the layout.
        /// </summary>
        /// <param name="sourceSystemName">System the call arrived on.</param>
        /// <param name="sourceId">Radio ID of the caller.</param>
        /// <param name="talkgroupId">Talkgroup of the call.</param>
        /// <param name="streamId">Stream of the call.</param>
        /// <param name="ldu1">Validated LDU1 records, without the network header.</param>
        private void CheckP25Emergency(string sourceSystemName, uint sourceId, uint talkgroupId, uint streamId, byte[] ldu1)
        {
            if ((ldu1[P25_LDU1_SERVICE_OPTIONS_OFFSET] & P25_SERVICE_OPTION_EMERGENCY) == 0 ||
                isShuttingDown || isReloadingResources || Codeplug?.Zones == null)
                return;

            string tgid = talkgroupId.ToString();
            foreach (Codeplug.Channel channel in Codeplug.Zones.SelectMany(zone => zone?.Channels ?? new()))
            {
                if (channel?.Tgid != tgid || channel.GetChannelMode() != Codeplug.ChannelMode.P25 ||
                    (!string.IsNullOrWhiteSpace(sourceSystemName) && !ResourceIdentity.SystemMatches(channel.System, sourceSystemName)))
                    continue;

                string resource = ResourceIdentity.Build(channel.System, channel.Tgid);
                var call = (resource, streamId, sourceId);
                long now = Environment.TickCount64;
                bool reported = reportedEmergencyCalls.ContainsKey(call);
                // Every voice frame repeats the bit. Clearing the alarm must last for the rest of the call.
                reportedEmergencyCalls[call] = now;
                if (!reported)
                    RaiseEmergency(resource, channel, sourceId);
            }
        }

        private void RaiseEmergency(string resource, Codeplug.Channel channel, uint sourceId)
        {
            long now = Environment.TickCount64;
            foreach (var expired in reportedEmergencyCalls.Where(item => now - item.Value > EMERGENCY_CALL_EXPIRY_MS).ToList())
                reportedEmergencyCalls.Remove(expired.Key);

            string alias = TryResolveSubscriberAlias(Codeplug.GetSystemForChannel(channel), (int)sourceId);
            string source = string.IsNullOrWhiteSpace(alias) ? sourceId.ToString() : $"{alias} ({sourceId})";
            activeEmergencies[resource] = new ActiveEmergency(channel.Name, sourceId, source, DateTime.Now);

            Log.WriteWarning($"({channel.System}) P25D: EMERGENCY on {channel.Name} TGID {channel.Tgid} SRC_ID {sourceId}");
            AddConsoleEventHistoryEntry($"EMERGENCY on {channel.Name} ({channel.System}) from {source}");

            if (emergencyFlashTimer?.IsEnabled == true)
            {
                ShowEmergencies(emergencyLit);
                return;
            }

            // One timer keeps the cards, tabs and toolbar button in step.
            emergencyFlashTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(EMERGENCY_FLASH_MS),
                DispatcherPriority.Normal, (_, _) => ShowEmergencies(!emergencyLit), Dispatcher);
            emergencyFlashTimer.Start();
            ShowEmergencies(true);
            emergencyAlarmCancellation = new CancellationTokenSource();
            _ = SoundEmergencyAlarmAsync(emergencyAlarmCancellation.Token);
        }

        private void ClearEmergency_Click(object sender, RoutedEventArgs e)
        {
            if (activeEmergencies.Count == 0)
                return;
            string names = string.Join(", ", activeEmergencies.Values.Select(item => item.ResourceName).Distinct());
            ClearEmergencies();
            Log.WriteLine($"Emergency cleared by the operator: {names}");
            AddConsoleEventHistoryEntry($"Emergency cleared: {names}");
        }

        /// <summary>
        /// Stops the alarm and returns cards, tabs and the toolbar button to normal.
        /// </summary>
        private void ClearEmergencies()
        {
            emergencyFlashTimer?.Stop();
            emergencyAlarmCancellation?.Cancel();
            emergencyAlarmCancellation = null;
            if (activeEmergencies.Count == 0)
                return;
            activeEmergencies.Clear();
            ShowEmergencies(false);
        }

        /// <summary>
        /// Clears the alarms of a codeplug that is being replaced or closed.
        /// </summary>
        private void ForgetEmergencies()
        {
            ClearEmergencies();
            reportedEmergencyCalls.Clear();
        }

        /// <summary>
        /// Draws one half of the flash. Works from the talkgroups, so cards and tabs rebuilt meanwhile join in.
        /// </summary>
        private void ShowEmergencies(bool lit)
        {
            emergencyLit = lit;
            foreach (ChannelBox card in GetPttResourceCards())
            {
                ActiveEmergency emergency = FindEmergency(card.ConfiguredChannel);
                card.SetEmergency(emergency == null ? null : $"EMERGENCY {emergency.SourceId}",
                    emergency == null ? null : $"Emergency from {emergency.Source} at {emergency.ReceivedAt:HH:mm:ss}", lit);
            }

            HashSet<string> hiddenZones = activeEmergencies.Count == 0 ? null : GetHiddenResourceZoneSet();
            List<TabItem> tabs = resourceTabs.Items.OfType<TabItem>().ToList();
            foreach (TabItem removed in emergencyTabColors.Keys.Except(tabs).ToList())
                emergencyTabColors.Remove(removed);
            foreach (TabItem removed in emergencyTabFrames.Keys.Except(tabs).ToList())
                SetTabFrame(removed, false);
            foreach (TabItem tab in tabs)
            {
                bool active = activeEmergencies.Count > 0 && (IsHiddenZonesOverflowTab(tab)
                    ? Codeplug?.Zones?.Any(zone => IsZoneHidden(zone, hiddenZones) && zone.Channels?.Any(channel => FindEmergency(channel) != null) == true) == true
                    : tabCanvases.TryGetValue(tab, out Canvas canvas) &&
                        canvas.Children.OfType<ChannelBox>().Any(card => FindEmergency(card.ConfiguredChannel) != null));
                SetTabEmergency(tab, active, lit);
            }

            int count = activeEmergencies.Count;
            string label = count == 0 ? "Clear Emergency" : $"Clear Emergency ({count})";
            btnClearEmergency.ToolTip = label;
            System.Windows.Automation.AutomationProperties.SetName(btnClearEmergency, label);
            menuClearEmergencies.IsEnabled = count > 0;
            if (count > 0 && lit)
            {
                btnClearEmergency.Background = btnClearEmergency.BorderBrush = ChannelBox.EMERGENCY_RED;
                btnClearEmergency.Foreground = iconClearEmergency.Background = Brushes.White;
            }
            else
            {
                btnClearEmergency.ClearValue(BackgroundProperty);
                btnClearEmergency.ClearValue(BorderBrushProperty);
                btnClearEmergency.ClearValue(ForegroundProperty);
                iconClearEmergency.SetResourceReference(BackgroundProperty, "ConsoleIconRed");
            }
        }

        private ActiveEmergency FindEmergency(Codeplug.Channel channel) =>
            activeEmergencies.Count > 0 && channel != null && channel.GetChannelMode() == Codeplug.ChannelMode.P25 &&
            activeEmergencies.TryGetValue(ResourceIdentity.Build(channel.System, channel.Tgid), out ActiveEmergency emergency)
                ? emergency : null;

        /// <summary>
        /// Shows a warning sign on a tab while it holds an emergency, and turns the tab red on the lit half of the flash.
        /// The other half has a white frame, so the flash shows on a red tab too.
        /// </summary>
        private void SetTabEmergency(TabItem tab, bool active, bool lit)
        {
            if (active && lit)
            {
                if (emergencyTabColors.TryAdd(tab, (tab.ReadLocalValue(ColorZoneAssist.ModeProperty), tab.ReadLocalValue(ColorZoneAssist.BackgroundProperty))))
                {
                    ColorZoneAssist.SetMode(tab, ColorZoneMode.Custom);
                    ColorZoneAssist.SetBackground(tab, ChannelBox.EMERGENCY_RED);
                }
            }
            else if (emergencyTabColors.Remove(tab, out var original))
            {
                RestoreLocalValue(tab, ColorZoneAssist.ModeProperty, original.Mode);
                RestoreLocalValue(tab, ColorZoneAssist.BackgroundProperty, original.Background);
            }

            SetTabFrame(tab, active && !lit);

            if (!tabHeaders.TryGetValue(tab, out Grid header))
                return;
            Viewbox sign = header.Children.OfType<Viewbox>().FirstOrDefault();
            if (active == (sign != null))
                return;
            if (active)
                header.Children.Add(BuildEmergencySign());
            else
                header.Children.Remove(sign);
            // The name is centered, so on a narrow tab it has to make room for the sign.
            if (header.Children.OfType<TextBlock>().FirstOrDefault() is TextBlock name)
                name.Margin = new Thickness(active ? 20 : 4, 0, name.Margin.Right, 0);
        }

        private void SetTabFrame(TabItem tab, bool shown)
        {
            if (shown == emergencyTabFrames.ContainsKey(tab))
                return;
            if (!shown)
            {
                emergencyTabFrames.Remove(tab, out TabFrameAdorner old);
                (VisualTreeHelper.GetParent(old) as AdornerLayer)?.Remove(old);
            }
            else if (AdornerLayer.GetAdornerLayer(tab) is AdornerLayer layer)
            {
                TabFrameAdorner frame = new(tab);
                emergencyTabFrames[tab] = frame;
                layer.Add(frame);
            }
        }

        /// <summary>
        /// A white frame drawn over a tab, whatever its template and color.
        /// </summary>
        private sealed class TabFrameAdorner : Adorner
        {
            private const double THICKNESS = 3;
            private static readonly Pen PEN = new(Brushes.White, THICKNESS);

            public TabFrameAdorner(TabItem tab) : base(tab) => IsHitTestVisible = false;

            protected override void OnRender(DrawingContext drawing)
            {
                Rect edge = new(AdornedElement.RenderSize);
                if (edge.Width <= THICKNESS || edge.Height <= THICKNESS)
                    return;
                edge.Inflate(-THICKNESS / 2, -THICKNESS / 2);
                drawing.DrawRectangle(null, PEN, edge);
            }
        }

        private static void RestoreLocalValue(DependencyObject target, DependencyProperty property, object value)
        {
            if (value == DependencyProperty.UnsetValue)
                target.ClearValue(property);
            else
                target.SetValue(property, value);
        }

        private static Viewbox BuildEmergencySign()
        {
            Canvas drawing = new() { Width = 32, Height = 32 };
            drawing.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M16,4 L29.5,27.5 H2.5 Z"),
                Fill = Brushes.Gold,
                Stroke = Brushes.Black,
                StrokeThickness = 2,
                StrokeLineJoin = PenLineJoin.Round
            });
            drawing.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M16,12 V19 M16,23.2 V23.6"),
                Stroke = Brushes.Black,
                StrokeThickness = 3.2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            });
            Viewbox sign = new()
            {
                Child = drawing,
                Width = 16,
                Height = 16,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Emergency"
            };
            System.Windows.Automation.AutomationProperties.SetName(sign, "Emergency");
            return sign;
        }

        /// <summary>
        /// Beeps on this computer until cancelled. The sound is never transmitted, patched or recorded.
        /// </summary>
        private async Task SoundEmergencyAlarmAsync(CancellationToken cancellationToken)
        {
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    // The delay paces retries while no speaker works. Each clip looks up the output device again.
                    await Task.WhenAll(audioManager.PlayOneShotAsync(EMERGENCY_AUDIO_KEY, EMERGENCY_CLIP_PCM.Value, cancellationToken),
                        Task.Delay(EMERGENCY_BEEPS_PER_CLIP * EMERGENCY_FLASH_MS, cancellationToken));
                }
            }
            catch (OperationCanceledException)
            {
                // The operator cleared the emergency.
            }
            catch (Exception ex)
            {
                Log.WriteWarning($"Emergency alarm sound failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Builds several seconds of the emergency beep, one every half second, as 8 kHz 16-bit mono PCM.
        /// </summary>
        private static byte[] BuildEmergencyClip()
        {
            byte[] beep = null;
            try
            {
                using WaveFileReader reader = new(Path.Combine(AppContext.BaseDirectory, "Audio", "emergency.wav"));
                WaveFormat format = reader.WaveFormat;
                if (format.Encoding == WaveFormatEncoding.Pcm && format.SampleRate == 8000 && format.BitsPerSample == 16 && format.Channels == 1)
                {
                    beep = new byte[reader.Length];
                    reader.ReadExactly(beep);
                }
            }
            catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException)
            {
                Log.WriteWarning($"Using a generated emergency beep: {ex.Message}");
            }
            if (beep == null || beep.Length == 0)
                beep = BuildFneConnectionChime(new double[] { 840, 840 });

            int period = 8000 * sizeof(short) * EMERGENCY_FLASH_MS / 1000;
            byte[] clip = new byte[period * EMERGENCY_BEEPS_PER_CLIP];
            for (int index = 0; index < EMERGENCY_BEEPS_PER_CLIP; index++)
                Buffer.BlockCopy(beep, 0, clip, index * period, Math.Min(beep.Length, period));
            return clip;
        }
    }
}
