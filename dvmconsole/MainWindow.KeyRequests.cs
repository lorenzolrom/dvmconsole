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
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using fnecore;
using dvmconsole.Controls;

namespace dvmconsole
{
    public partial class MainWindow
    {
        private const int STARTUP_KEY_REQUEST_DELAY_MS = 5000;

        private readonly object deferredKeyRequestSync = new();
        private readonly Dictionary<string, HashSet<string>> deferredStartupKeyRequestsBySystem = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, CancellationTokenSource> deferredStartupKeyRequestTimers = new(StringComparer.OrdinalIgnoreCase);
        private bool isRestoringSelectedChannelsOnStartup = false;
        private KeyRequestQueue keyRequests;

        /// <summary>
        /// Key requests in progress, created on the UI thread so its continuations stay there.
        /// </summary>
        private KeyRequestQueue KeyRequests
        {
            get
            {
                if (keyRequests == null)
                {
                    keyRequests = new KeyRequestQueue(SendMasterKeyRequestNow);
                    keyRequests.Changed += _ => Dispatcher.BeginInvoke(new Action(RefreshKeyDisplays));
                }
                return keyRequests;
            }
        }

        private void QueueMissingChannelKeys(string systemName)
        {
            foreach (var channel in selectedChannelsManager.GetSelectedChannels())
            {
                Codeplug.Channel config = channel.ConfiguredChannel;
                if (config == null || !ResourceIdentity.SystemMatches(config.System, systemName) ||
                    !config.HasEncryptionConfig() || channel.HasLoadedTransmitKey())
                    continue;
                QueueStartupKeyRequest(systemName, config.GetKeyRequestAlgoId(), config.GetKeyId());
            }
        }

        private void QueueStartupKeyRequest(string systemName, byte algId, ushort keyId)
        {
            if (string.IsNullOrWhiteSpace(systemName) || algId == 0 || keyId == 0)
                return;

            lock (deferredKeyRequestSync)
            {
                if (!deferredStartupKeyRequestsBySystem.TryGetValue(systemName, out HashSet<string> requests))
                {
                    requests = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    deferredStartupKeyRequestsBySystem[systemName] = requests;
                }

                requests.Add(BuildDeferredKeyRequestId(algId, keyId));
            }

            ScheduleDeferredStartupKeyRequests(systemName);
        }

        private void ScheduleDeferredStartupKeyRequests(string systemName)
        {
            FneConnectionEntry entry = GetFneConnectionEntry(systemName);
            if (entry?.IsConnected != true)
                return;

            CancellationTokenSource cts;
            lock (deferredKeyRequestSync)
            {
                if (!deferredStartupKeyRequestsBySystem.TryGetValue(systemName, out HashSet<string> requests) || requests.Count == 0)
                    return;

                if (deferredStartupKeyRequestTimers.ContainsKey(systemName))
                    return;

                cts = new CancellationTokenSource();
                deferredStartupKeyRequestTimers[systemName] = cts;
            }

            _ = SendDeferredStartupKeyRequestsAsync(systemName, cts);
        }

        private async Task SendDeferredStartupKeyRequestsAsync(string systemName, CancellationTokenSource cts)
        {
            try
            {
                await Task.Delay(STARTUP_KEY_REQUEST_DELAY_MS, cts.Token);

                FneConnectionEntry entry = GetFneConnectionEntry(systemName);
                PeerSystem fne = fneSystemManager.GetFneSystem(systemName);
                if (entry?.IsConnected != true || fne?.peer == null)
                    return;

                List<(byte AlgId, ushort KeyId)> requestsToSend = new();
                lock (deferredKeyRequestSync)
                {
                    if (!deferredStartupKeyRequestTimers.TryGetValue(systemName, out var timer) || timer != cts)
                        return;
                    if (!deferredStartupKeyRequestsBySystem.TryGetValue(systemName, out HashSet<string> pending) || pending.Count == 0)
                        return;

                    foreach (string request in pending)
                    {
                        if (TryParseDeferredKeyRequestId(request, out byte algId, out ushort keyId))
                            requestsToSend.Add((algId, keyId));
                    }

                    deferredStartupKeyRequestsBySystem.Remove(systemName);
                }

                foreach ((byte algId, ushort keyId) in requestsToSend)
                    TrySendMasterKeyRequest(fne, systemName, algId, keyId);
            }
            catch (TaskCanceledException)
            {
                /* stub */
            }
            finally
            {
                lock (deferredKeyRequestSync)
                {
                    if (deferredStartupKeyRequestTimers.TryGetValue(systemName, out CancellationTokenSource current) && current == cts)
                        deferredStartupKeyRequestTimers.Remove(systemName);
                }

                cts.Dispose();
                ScheduleDeferredStartupKeyRequests(systemName);
            }
        }

        private void CancelDeferredStartupKeyRequests(string systemName)
        {
            networkKeys.ClearRequests(systemName);
            keyRequests?.Cancel(systemName);
            lock (deferredKeyRequestSync)
            {
                deferredStartupKeyRequestsBySystem.Remove(systemName);
                if (deferredStartupKeyRequestTimers.TryGetValue(systemName, out CancellationTokenSource existing))
                {
                    existing.Cancel();
                    deferredStartupKeyRequestTimers.Remove(systemName);
                }
            }
        }

        private static string BuildDeferredKeyRequestId(byte algId, ushort keyId)
        {
            return $"{algId}:{keyId}";
        }

        private static bool TryParseDeferredKeyRequestId(string requestId, out byte algId, out ushort keyId)
        {
            algId = 0;
            keyId = 0;

            if (string.IsNullOrWhiteSpace(requestId))
                return false;

            string[] parts = requestId.Split(':');
            if (parts.Length != 2)
                return false;

            return byte.TryParse(parts[0], out algId) && ushort.TryParse(parts[1], out keyId);
        }

        private bool TrySendMasterKeyRequest(PeerSystem fne, Codeplug.System system, byte algId, ushort keyId)
        {
            if (system == null)
                return false;

            return TrySendMasterKeyRequest(fne, system.Name, algId, keyId);
        }

        /// <summary>
        /// Queues a request for a missing key.
        /// </summary>
        /// <param name="fne">Connected peer.</param>
        /// <param name="systemName">Configured system name.</param>
        /// <param name="algId">Key service algorithm ID.</param>
        /// <param name="keyId">Key ID.</param>
        /// <param name="byOperator">Ask now, ahead of waiting requests and despite a recent unanswered one.</param>
        private bool TrySendMasterKeyRequest(PeerSystem fne, string systemName, byte algId, ushort keyId, bool byOperator = false)
        {
            if (fne?.peer == null || string.IsNullOrWhiteSpace(systemName) || algId is 0 or 0x80 || keyId == 0 ||
                GetFneConnectionEntry(systemName)?.IsConnected != true)
                return false;

            if (localKeys?.TryGetKey(algId, keyId, out _) == true)
                return false;

            Codeplug.System system = Codeplug?.Systems?.FirstOrDefault(s =>
                string.Equals(s.Name, systemName, StringComparison.OrdinalIgnoreCase));
            if (system == null)
                return false;

            if (!uint.TryParse(system.Rid, out uint consoleRid) || consoleRid == 0)
            {
                Log.WriteWarning($"({system.Name}) Cannot request key ALGID {algId} KID {keyId}; console RID is missing or invalid.");
                return false;
            }

            if (byOperator)
                networkKeys.ForgetRequest(systemName, algId, keyId);
            // An operator can ask again for a key that is loaded, for example after it was changed at the FNE.
            if (!networkKeys.TryBeginRequest(systemName, algId, keyId, Environment.TickCount64) && !byOperator)
                return false;
            return KeyRequests.Enqueue(system.Name, algId, keyId, next: byOperator, force: byOperator);
        }

        /// <summary>
        /// Sends one queued request, unless its key arrived or its system went away while it waited.
        /// </summary>
        private bool SendMasterKeyRequestNow(string systemName, byte algId, ushort keyId, bool force)
        {
            PeerSystem fne = fneSystemManager?.GetFneSystem(systemName);
            Codeplug.System system = Codeplug?.Systems?.FirstOrDefault(s =>
                string.Equals(s.Name, systemName, StringComparison.OrdinalIgnoreCase));
            if (fne?.peer == null || system == null || isShuttingDown || isReloadingResources ||
                GetFneConnectionEntry(systemName)?.IsConnected != true ||
                !force && networkKeys.TryGet(systemName, algId, keyId, out _) || !uint.TryParse(system.Rid, out uint consoleRid))
                return false;

            try
            {
                fne.peer.SendMasterKeyRequest(algId, keyId, consoleRid);
            }
            catch (Exception ex)
            {
                networkKeys.ForgetRequest(systemName, algId, keyId);
                Log.WriteWarning($"({system.Name}) Key request ALGID {algId} KID {keyId} failed: {ex.Message}");
                return false;
            }
            Log.WriteLine($"({system.Name}) Sent key request RID {consoleRid} ALGID {algId} KID {keyId}");
            return true;
        }

        /// <summary>
        /// Asks a card's FNE for its key again.
        /// </summary>
        internal void RequestKey(ChannelBox card)
        {
            Codeplug.Channel config = card.ConfiguredChannel;
            TrySendMasterKeyRequest(fneSystemManager.GetFneSystem(config.System), config.System,
                config.GetKeyRequestAlgoId(), config.GetKeyId(), byOperator: true);
        }

        /// <summary>
        /// Gets whether a card uses a key from the local EKC container, which wins over anything the FNE sends.
        /// </summary>
        internal bool UsesLocalKey(Codeplug.Channel config) =>
            localKeys?.TryGetKey(config.GetKeyRequestAlgoId(), config.GetKeyId(), out _) == true;

        internal int LocalKeyCount => localKeys?.Count ?? 0;

        internal int NetworkKeyCount => networkKeys.Count;

        internal DateTime? GetKeyReceivedTime(Codeplug.Channel config) => keyRequests?.GetReceivedTime(config.System, config.GetKeyId());

        /// <summary>
        /// Gets the cards that use a key, once each when a channel is on several tabs.
        /// </summary>
        internal List<ChannelBox> GetEncryptedCards() => GetPttResourceCards()
            .Where(card => card.ConfiguredChannel?.HasEncryptionConfig() == true)
            .DistinctBy(card => (card.ChannelName, card.ResourceSystemName, card.ConfiguredChannel.Tgid, card.ConfiguredChannel.GetChannelMode(),
                card.ConfiguredChannel.GetKeyRequestAlgoId(), card.ConfiguredChannel.GetKeyId()))
            .ToList();

        internal (KeyRequestState State, int Attempt) GetKeyRequestState(Codeplug.Channel config) =>
            keyRequests?.GetState(config.System, config.GetKeyRequestAlgoId(), config.GetKeyId()) ?? (KeyRequestState.None, 0);

        /// <summary>
        /// Updates everything that shows whether a key is loaded.
        /// </summary>
        private void RefreshKeyDisplays()
        {
            if (isShuttingDown)
                return;
            foreach (ChannelBox card in GetPttResourceCards())
                card.RefreshEncryptionState();
            keyStatusWindow?.RefreshKeyStatus();
            UpdateStatusBar();
        }


        /// <summary>
        /// Returns whether a card's encrypted call cannot be heard because its key is missing.
        /// </summary>
        private bool IsReceiveKeyMissing(ChannelBox card, Codeplug.Channel channel)
        {
            byte[] key = null;
            try
            {
                switch (channel.GetChannelMode())
                {
                    case Codeplug.ChannelMode.P25:
                        return !TryGetTrafficKey(channel.System, card.algId, card.kId, out key);
                    case Codeplug.ChannelMode.NXDN:
                        fnecore.NXDN.NXDNCallData call = card.NxdnRx;
                        key = call == null ? null : GetNxdnKey(channel.System, call.AlgorithmId, call.KeyId);
                        return call != null && key == null;
                    default:
                        // DMR encryption is not supported, so those calls are always muted.
                        return true;
                }
            }
            finally
            {
                if (key != null)
                    System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
            }
        }

        private static string DescribeReceiveAlgorithm(ChannelBox card, Codeplug.Channel channel) => channel.GetChannelMode() switch
        {
            Codeplug.ChannelMode.P25 => DescribeP25EncryptionAlgorithm(card.algId),
            Codeplug.ChannelMode.NXDN => DescribeNxdnEncryptionAlgorithm(card.NxdnRx?.AlgorithmId ?? 0),
            Codeplug.ChannelMode.DMR => DescribeDmrEncryptionAlgorithm(card.DmrRx?.AlgorithmId ?? 0),
            _ => null
        };
    }
}
