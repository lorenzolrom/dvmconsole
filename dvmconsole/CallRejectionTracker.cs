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

namespace dvmconsole
{
    /// <summary>
    /// An FNE's order to stop one of this console's transmissions.
    /// </summary>
    internal readonly record struct CallRejection(Codeplug.ChannelMode Mode, uint StreamId, uint DestinationId);

    /// <summary>
    /// Remembers which of this console's streams an FNE has refused, so that nothing more is sent on them.
    /// </summary>
    /// <remarks>
    /// The FNE answers every packet it drops, so a refusal is reported once. It must carry the call's own stream ID:
    /// matching the talkgroup alone could stop the call that replaced the refused one.
    /// </remarks>
    internal sealed class CallRejectionTracker
    {
        // dvmhost NET_ICC commands. Others, such as DMR power control, do not end a call.
        private const byte BUSY_DENY = 0x00;
        private const byte REJECT_TRAFFIC = 0x01;
        private const byte DMR_CEASE_TRANSMIT = 0xD2;
        private const byte DMR_REQUEST_CEASE_TRANSMIT = 0xD3;
        private const int MAX_STREAMS = 256;

        private readonly object sync = new();
        private readonly HashSet<uint> streams = new();
        private readonly Queue<uint> order = new();

        /// <summary>
        /// Whether an in-call control command orders the transmitter to stop.
        /// </summary>
        public static bool IsStopCommand(Codeplug.ChannelMode mode, byte command) => command switch
        {
            BUSY_DENY or REJECT_TRAFFIC => true,
            DMR_CEASE_TRANSMIT or DMR_REQUEST_CEASE_TRANSMIT => mode == Codeplug.ChannelMode.DMR,
            _ => false
        };

        /// <summary>
        /// Records a refusal.
        /// </summary>
        /// <returns>True the first time a stream is refused.</returns>
        public bool TryAdd(Codeplug.ChannelMode mode, uint streamId, byte command)
        {
            if (streamId == 0 || !IsStopCommand(mode, command))
                return false;
            lock (sync)
            {
                if (!streams.Add(streamId))
                    return false;
                order.Enqueue(streamId);
                if (order.Count > MAX_STREAMS)
                    streams.Remove(order.Dequeue());
                return true;
            }
        }

        /// <summary>
        /// Whether the FNE has refused this stream.
        /// </summary>
        public bool Contains(uint streamId)
        {
            lock (sync)
                return streams.Contains(streamId);
        }
    }
}
