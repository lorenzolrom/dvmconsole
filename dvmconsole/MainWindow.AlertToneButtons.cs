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

using System.Threading;
using System.Windows.Controls;
using System.Windows.Media;

using dvmconsole.Controls;

namespace dvmconsole
{
    /// <summary>
    /// Implements the custom alert tone buttons on the toolbar, the tabs and the Toneboard: where their tone goes, and
    /// stopping it with a second click.
    /// </summary>
    public partial class MainWindow
    {
        /// <summary>
        /// Time after a tone ends in which a click on its button was most likely meant to stop it.
        /// </summary>
        private const int TONE_JUST_ENDED_MS = 500;

        /// <summary>
        /// A tone sent from its button, from the click until it has ended on every card. Used on the UI thread; the
        /// cancellations are made under <see cref="toneTransmitSync"/>.
        /// </summary>
        private sealed class AlertToneButtonSend
        {
            public string ToneId { get; init; }
            /// <summary>Set while the tone's file is loading.</summary>
            public PendingAlertToneSend Pending { get; set; }
            /// <summary>The transmissions in progress, one for each card.</summary>
            public HashSet<CancellationTokenSource> Cancels { get; } = new();
            public bool Stopped { get; set; }
        }

        private readonly List<AlertToneButtonSend> alertToneButtonSends = new();
        // When each tone last ended by itself. Kept for every tone, because two can end at almost the same time.
        private readonly Dictionary<string, long> buttonToneEndedAt = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Gets the cards an alert tone goes to. These are the armed cards and the members of armed groups. With nothing armed
        /// they are the ones Global PTT would key: the primary resource and, with PTT Follows Patch on, what its patches
        /// forward to. Something armed that cannot transmit never sends the tone to the primary instead.
        /// </summary>
        /// <returns>The cards, and whether any card or group is armed.</returns>
        private (List<ChannelBox> Cards, bool IsArmed) GetAlertToneRoute()
        {
            if (activeAlertToneGroupTargets.Count > 0 || GetPttResourceCards().Any(card => card.PageState && !card.IsLocalPlayback))
            {
                List<ChannelBox> armed = selectedChannelsManager.GetSelectedChannels().Where(card => card.PageState).ToList();
                armed.AddRange(GetActiveAlertToneGroupTargetChannels());
                return (ResolveAlertToneTransmitTargets(armed), true);
            }

            List<ChannelBox> cards = ResolvePrimaryPttTargets();
            if (settingsManager.PttFollowsPatch && cards.Count > 0)
                cards.AddRange(GetPatchPttTargets(cards[0], GetCardsByResource()).Select(target => target.Card));
            return (ResolveAlertToneTransmitTargets(cards), false);
        }

        /// <summary>
        /// Gets an alert tone button's tooltip, in Global PTT's format: its name, then where the tone goes, if anywhere.
        /// Read as the tooltip opens, because what is armed or primary may have changed since.
        /// </summary>
        private string GetAlertToneTip(string name)
        {
            (List<ChannelBox> cards, bool isArmed) = GetAlertToneRoute();
            if (cards.Count == 0)
                return name;
            if (!isArmed && cards.Count > 1)
                return $"{name}\nPatch PTT: {string.Join(", ", ResolvePrimaryPttTargets().SelectMany(card => card.PatchPttGroups))}";

            string names = cards.Count > 4
                ? $"{string.Join(", ", cards.Take(3).Select(card => card.ChannelName))} and {cards.Count - 3} more"
                : string.Join(", ", cards.Select(card => card.ChannelName));
            return $"{name}\n{(isArmed ? "Armed" : "Primary")}: {names}";
        }

        private bool IsAlertToneButtonPlaying(string toneId) => !string.IsNullOrEmpty(toneId) &&
            alertToneButtonSends.Any(send => !send.Stopped && string.Equals(send.ToneId, toneId, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Sends a custom tone, or stops it on every card while it is going out. A click just after it ended by itself does
        /// nothing: its cards are no longer armed, so sending it again could go to the primary resource instead.
        /// </summary>
        private async Task ClickAlertToneButtonAsync(string toneId, string filePath)
        {
            List<AlertToneButtonSend> running = alertToneButtonSends
                .Where(send => string.Equals(send.ToneId, toneId, StringComparison.OrdinalIgnoreCase)).ToList();
            if (running.Count > 0)
            {
                running.ForEach(StopAlertToneButtonSend);
                RefreshAlertToneButtons();
                return;
            }
            if (buttonToneEndedAt.TryGetValue(toneId ?? string.Empty, out long endedAt) &&
                Environment.TickCount64 - endedAt < TONE_JUST_ENDED_MS)
            {
                Log.WriteLine($"Alert tone '{System.IO.Path.GetFileName(filePath)}' had just ended; not sent again.");
                return;
            }

            AlertToneButtonSend send = new AlertToneButtonSend { ToneId = toneId };
            alertToneButtonSends.Add(send);
            RefreshAlertToneButtons();
            try
            {
                if (await SendAlertToneAsync(filePath, buttonSend: send) && !send.Stopped)
                    buttonToneEndedAt[toneId ?? string.Empty] = Environment.TickCount64;
            }
            finally
            {
                alertToneButtonSends.Remove(send);
                RefreshAlertToneButtons();
            }
        }

        private void StopAlertToneButtonSend(AlertToneButtonSend send)
        {
            send.Stopped = true;
            lock (toneTransmitSync)
            {
                if (send.Pending != null)
                {
                    send.Pending.TargetKeys.Clear();
                    send.Pending.Cancel.Cancel();
                }
                foreach (CancellationTokenSource cancel in send.Cancels.ToArray())
                    cancel.Cancel();
            }
        }

        /// <summary>
        /// Whether a tone sent from its button is going out on a card, or its file is loading for it.
        /// </summary>
        private bool IsAlertToneButtonPlayingOn(ChannelBox channel)
        {
            string key = GetToneTransmitKey(channel);
            if (string.IsNullOrWhiteSpace(key))
                return false;

            lock (toneTransmitSync)
            {
                activeToneTransmitCancels.TryGetValue(key, out CancellationTokenSource cancel);
                return alertToneButtonSends.Any(send => send.Pending?.TargetKeys.Contains(key) == true ||
                    (cancel != null && send.Cancels.Contains(cancel)));
            }
        }

        /// <summary>
        /// Shows on each custom tone's buttons whether its tone is going out.
        /// </summary>
        private void RefreshAlertToneButtons()
        {
            foreach (Button button in ToolbarAlertButtons)
                AlertTone.SetPlaying(button, IsAlertToneButtonPlaying(GetToolbarAlertTone((string)button.Tag)?.Id));
            foreach (AlertTone tone in GetAllCanvases().SelectMany(canvas => canvas.Children.OfType<AlertTone>())
                .Concat(toneboardWindow?.ToneButtons ?? Enumerable.Empty<AlertTone>()))
                tone.SetPlaying(IsAlertToneButtonPlaying(tone.AlertToneId));
        }
    }
}
