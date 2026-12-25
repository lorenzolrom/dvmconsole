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

using dvmconsole.Controls;

namespace dvmconsole
{
    public partial class MainWindow
    {
        /// <summary>
        /// Stops the transmission an FNE refused: a radio or talkgroup it does not allow, a busy talkgroup, or a
        /// caller with priority taking over.
        /// </summary>
        /// <param name="fne">System that refused the call.</param>
        /// <param name="rejection">The refused stream.</param>
        internal void CallRejectedByFne(PeerSystem fne, CallRejection rejection)
        {
            // Called on the network thread. The peer already sends nothing more on this stream.
            Dispatcher.BeginInvoke(new Action(() => StopRejectedCall(fne, rejection)));
        }

        private void StopRejectedCall(PeerSystem fne, CallRejection rejection)
        {
            if (isShuttingDown || isReloadingResources)
                return;

            ChannelBox channel = GetPttResourceCards().FirstOrDefault(card =>
                card.TxStreamId == rejection.StreamId &&
                card.ConfiguredChannel?.GetChannelMode() == rejection.Mode &&
                string.Equals(card.DstId?.Trim(), rejection.DestinationId.ToString(), StringComparison.Ordinal) &&
                ResourceIdentity.SystemMatches(card.ResourceSystemName, fne.ConfiguredSystemName));
            if (channel == null)
                return;

            uint stream = rejection.StreamId;
            bool patched = channel.PatchForwardStreamId == stream;
            Log.WriteWarning($"({fne.ConfiguredSystemName}) The FNE rejected the {rejection.Mode.ToString().ToUpperInvariant()} " +
                $"{(patched ? "patched call" : "transmission")} on TG {channel.DstId}: the talkgroup is busy, a priority caller took it over, " +
                $"or the call is not permitted. The FNE's log says which. [STREAM ID {stream}]");

            const string detail = "The FNE rejected this call: the talkgroup is busy, a priority caller took it over, or the call is not permitted.";
            if (patched)
            {
                // The call goes on to the patch's other members.
                patchManager.RejectTarget(channel.ResourceSystemName, channel.DstId, stream);
                channel.ShowStatusMessage("PATCH REJECTED BY FNE", detail);
                return;
            }

            CancellationTokenSource toneCancel;
            lock (toneTransmitSync)
                activeToneTransmitCancels.TryGetValue(GetToneTransmitKey(channel), out toneCancel);
            PatchPttTargetSession groupSession;
            string groupKey = BuildPatchTargetKey(channel.ResourceSystemName, channel.DstId);
            lock (patchPttSync)
            {
                if (activePatchPttTargets.TryGetValue(groupKey, out groupSession) &&
                    groupSession.Channel == channel && groupSession.StreamId == stream)
                    activePatchPttTargets.Remove(groupKey);
                else
                    groupSession = null;
            }

            if (toneCancel != null)
            {
                // The marker would otherwise be sent again a moment later.
                channel.HoldState = false;
                channel.PageState = false;
                toneCancel.Cancel();
            }
            else
            {
                try
                {
                    EndAnalogTransmission(channel, discardPending: true);
                    EndDmrTransmission(channel, discardPending: true);
                    EndNxdnTransmission(channel, discardPending: true);
                    if (groupSession != null)
                        StopPatchPttSession(groupSession);
                    else if (TryResolveChannelEndpoint(channel, out Codeplug.Channel config, out Codeplug.System system, out PeerSystem peer, out _))
                    {
                        EndTarTxRecording(channel, system, config);
                        if (rejection.Mode == Codeplug.ChannelMode.P25)
                            EndP25Transmission(channel, peer, config, system, uint.Parse(config.GetSourceRid(system)), stream, discardPending: true);
                    }
                }
                catch (Exception ex)
                {
                    Log.WriteWarning($"Cleanup after a rejected call failed for {channel.ResourceSystemName}/{channel.DstId}: {ex.Message}");
                }
                finally
                {
                    if (groupSession != null)
                        channel.PatchForwardingTxState = false;
                    // Clears held inputs too, so a key still down cannot start the call again.
                    channel.PttState = false;
                    ResetChannel(channel);
                    channel.VolumeMeterLevel = 0;
                    ForgetReleasedPttTargets(channel);
                }
            }

            SignalConsoleGpioPttDenied();
            channel.ShowStatusMessage("REJECTED BY FNE", detail);
            ShowOperatorNotice($"{channel.ChannelName}: {detail}", temporary: true);
            PlayTransmitDeniedTone();
        }

        /// <summary>
        /// Unlatches the PTT inputs that were keying a card the console stopped by itself.
        /// </summary>
        private void ForgetReleasedPttTargets(ChannelBox channel)
        {
            foreach (int slot in keyboardPttTargets.Keys.ToArray())
            {
                keyboardPttTargets[slot].Remove(channel);
                if (keyboardPttTargets[slot].Count == 0)
                    keyboardPttTargets.Remove(slot);
            }
            if (globalMousePttTargets.Remove(channel) && globalMousePttTargets.Count == 0)
                globalPttState = false;
            RefreshGlobalPttIndicator();
        }
    }
}
