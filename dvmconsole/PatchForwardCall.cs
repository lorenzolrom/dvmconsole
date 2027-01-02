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
using System.Threading;

namespace dvmconsole
{
    /// <summary>
    /// A patched call going out on a card. It is shown as a call only once a voice packet is sent: until then the FNE may
    /// still refuse it. Used on the UI thread, except for <see cref="NoteVoiceSent"/>.
    /// </summary>
    internal sealed class PatchForwardCall
    {
        private readonly Action firstVoiceSent;
        private int framesSent;

        /// <param name="firstVoiceSent">Called once, on the thread that sent the first voice packet.</param>
        public PatchForwardCall(Action firstVoiceSent) => this.firstVoiceSent = firstVoiceSent;

        /// <summary>
        /// The radio ID the call goes out with.
        /// </summary>
        public uint SourceId { get; private set; }

        /// <summary>
        /// Whether that is the caller's own ID, passed on by the patch, and not the console's.
        /// </summary>
        public bool IsCallerId { get; private set; }
        public bool HasSource { get; private set; }

        /// <summary>
        /// The call's history row, once it has one.
        /// </summary>
        public CallEntry History { get; set; }

        /// <summary>
        /// Set when the card lets go of the call. Voice still queued may be sent after that.
        /// </summary>
        public bool IsEnded { get; set; }

        /// <summary>
        /// The call's audio until its first voice is out and its recording starts; null when it isn't recorded, and after that.
        /// A call that never goes out takes it along.
        /// </summary>
        public MemoryStream UnsentAudio { get; set; }
        public DateTime AudioStartUtc { get; set; }

        /// <summary>
        /// Ends the call's recording, once the given task has sent what was queued; null while there is none.
        /// </summary>
        public Action<Task> StopRecording { get; set; }

        /// <summary>
        /// Done when the last of the call has been sent, after <see cref="IsEnded"/>.
        /// </summary>
        public Task AllSent { get; set; } = Task.CompletedTask;

        /// <summary>
        /// The 20 ms audio frames that have gone out, which a refusal or a forced stop leaves short of those received.
        /// </summary>
        public int FramesSent => Volatile.Read(ref framesSent);

        public void SetSource(uint sourceId, bool isCallerId)
        {
            SourceId = sourceId;
            IsCallerId = isCallerId;
            HasSource = true;
        }

        /// <param name="frames">How many 20 ms frames the voice packet carried.</param>
        public void NoteVoiceSent(int frames)
        {
            if (Interlocked.Add(ref framesSent, frames) == frames)
                firstVoiceSent();
        }
    }
}
