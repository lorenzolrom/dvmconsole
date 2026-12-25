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

using fnecore;
using fnecore.P25;

namespace dvmconsole
{
    public partial class MainWindow
    {
        private const string PAGE_ALERT_OUTPUT_KEY = "__dvmconsole_page_alert";
        private static readonly byte[] PAGE_ALERT_PCM = BuildPageAlert();
        private static readonly byte[] PAGE_ANSWER_PCM = BuildFneConnectionChime(new double[] { 1200, 1600 });

        // Owned by the UI dispatcher. Each history row retains its own batch reference.
        private PageAlertPlayback pageAlertPlayback;

        private sealed class PageAlertPlayback
        {
            public readonly string OutputKey = PAGE_ALERT_OUTPUT_KEY + "_" + Guid.NewGuid().ToString("N");
            public readonly CancellationTokenSource Cancellation = new CancellationTokenSource();
            public Task Completion = Task.CompletedTask;
            public bool Stopped;
        }

        private void StopPageAlertPlayback(PageAlertPlayback playback)
        {
            if (playback.Stopped)
                return;

            playback.Stopped = true;
            playback.Cancellation.Cancel();
            try { audioManager.StopOneShot(playback.OutputKey); }
            finally
            {
                playback.Cancellation.Dispose();
                if (ReferenceEquals(pageAlertPlayback, playback))
                    pageAlertPlayback = null;
            }
        }

        private static byte[] BuildPageAlert()
        {
            byte[] chime = BuildFneConnectionChime(new double[] { 480, 640, 480, 640 });
            const int repeats = 3;
            const int gapBytes = 8000; // Half a second of 8 kHz, 16-bit mono silence.
            byte[] pcm = new byte[chime.Length * repeats + gapBytes * (repeats - 1)];
            for (int i = 0; i < repeats; i++)
                Buffer.BlockCopy(chime, 0, pcm, i * (chime.Length + gapBytes), chime.Length);
            return pcm;
        }

        /// <summary>
        /// Receives a P25 call alert using the originating peer's configured RID,
        /// independently of channel selection. Notification audio is local only.
        /// </summary>
        public void P25CallAlertReceived(PeerSystem peer, P25DataReceivedEvent e, DateTime receivedAt)
        {
            // Host counts the 45-byte payload; FNECore senders may include the 24-byte header.
            // In either case the complete payload must actually be present.
            if (peer == null || e == null || e.DUID != P25DUID.TSDU || e.Data == null ||
                e.Data.Length < 24 + P25Defines.P25_TSDU_FRAME_LENGTH_BYTES || e.Data[4] != P25Defines.TSBK_IOSP_CALL_ALRT ||
                (e.Data[23] != P25Defines.P25_TSDU_FRAME_LENGTH_BYTES &&
                    e.Data[23] != 24 + P25Defines.P25_TSDU_FRAME_LENGTH_BYTES) ||
                e.SrcId == 0 || e.SrcId > 0xFFFFFF || e.DstId == 0 || e.DstId > 0xFFFFFF ||
                Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
                return;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                FneConnectionEntry entry = GetFneConnectionEntry(peer.ConfiguredSystemName);
                if (isReloadingResources || !IsCurrentFneConnectionEntry(entry) ||
                    !ReferenceEquals(entry.Peer, peer) || !entry.DesiredStarted ||
                    !uint.TryParse(entry.SystemConfig.Rid, out uint consoleRid) || consoleRid != e.DstId)
                    return;

                string alias = TryResolveSubscriberAlias(entry.SystemConfig, (int)e.SrcId);
                if (callHistoryWindow == null)
                    return;

                // Coalesce audio only, including device startup; every page still gets a row.
                bool startPlayback = pageAlertPlayback == null || pageAlertPlayback.Completion.IsCompleted;
                if (startPlayback)
                    pageAlertPlayback = new PageAlertPlayback();
                PageAlertPlayback playback = pageAlertPlayback;
                callHistoryWindow.AddPage(entry.SystemName, (int)e.SrcId, alias, receivedAt,
                    () => StopPageAlertPlayback(playback));
                Log.WriteLine($"({entry.SystemName}) Page received from RID {e.SrcId} to Console RID {consoleRid} " +
                    $"via configured peer {entry.SystemConfig.PeerId}; packet peer {e.PeerId}, stream {e.StreamId}.");
                try
                {
                    if (startPlayback)
                        playback.Completion = audioManager.PlayOneShotAsync(playback.OutputKey, PAGE_ALERT_PCM, playback.Cancellation.Token);
                }
                catch (Exception ex)
                {
                    StopPageAlertPlayback(playback);
                    Log.WriteWarning($"Failed to play received page alert: {ex.Message}");
                }
            }));
        }

        private const string PAGE_ANSWER_OUTPUT_KEY = "__dvmconsole_page_answer";
        private readonly PageTracker pageTracker = new PageTracker();
        private System.Windows.Threading.DispatcherTimer pageAnswerTimer;

        /// <summary>
        /// Shows a sent page in the event history and waits for the radio to acknowledge it.
        /// </summary>
        private void TrackSentPage(Codeplug.System system, uint consoleRid, uint radioRid)
        {
            SentPage page = new SentPage
            {
                SystemName = system.Name,
                ConsoleRid = consoleRid,
                RadioRid = radioRid,
                RadioName = DescribeRadio(system, radioRid),
                SentUtc = DateTime.UtcNow
            };
            page.HistoryEntry = callHistoryWindow?.AddEvent(system.Name, $"Page to {page.RadioName}: waiting for an answer", radioRid.ToString());
            page.CommandEntry = SubscriberCommands.Add(SubscriberCommand.Page, system.Name, page.RadioName);
            SentPage replaced = pageTracker.Add(page);
            replaced?.CommandEntry.Set(SubscriberCommandState.Replaced);
            ShowPageResult(replaced, "paged again", null);
            ShowOperatorNotice($"Paged {page.RadioName} on {system.Name}. Waiting for an answer.", temporary: true);

            pageAnswerTimer ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromSeconds(1),
                System.Windows.Threading.DispatcherPriority.Background, (_, _) =>
                {
                    foreach (SentPage expired in pageTracker.Expire(DateTime.UtcNow))
                    {
                        expired.CommandEntry.Set(SubscriberCommandState.NoAnswer);
                        ShowPageResult(expired, "no answer", System.Windows.Media.Brushes.Orange);
                        ShowOperatorNotice($"No answer from {expired.RadioName} on {expired.SystemName}.", temporary: true);
                    }
                    if (!pageTracker.HasWaiting)
                        pageAnswerTimer.Stop();
                }, Dispatcher);
            pageAnswerTimer.Start();
        }

        private static void ShowPageResult(SentPage page, string result, System.Windows.Media.Brush color)
        {
            if (page?.HistoryEntry == null)
                return;
            page.HistoryEntry.RidAlias = $"Page to {page.RadioName}: {result}";
            if (color != null)
                page.HistoryEntry.ForegroundColor = color;
        }

        /// <summary>
        /// Forgets waiting pages when their system goes away.
        /// </summary>
        private void StopPageTracking()
        {
            pageAnswerTimer?.Stop();
            foreach (SentPage page in pageTracker.Clear())
                ShowPageResult(page, "sent", null);
            // The systems and their console RIDs may be different ones next.
            SubscriberCommands.Entries.Clear();
        }

        /// <summary>
        /// Receives a radio's acknowledgement of a page.
        /// </summary>
        public void P25PageAnswerReceived(PeerSystem peer, P25DataReceivedEvent e)
        {
            if (peer == null || e?.Data == null || e.DUID != P25DUID.TSDU || e.Data.Length <= 4 ||
                e.Data[4] != P25Defines.TSBK_IOSP_ACK_RSP || Dispatcher.HasShutdownStarted)
                return;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                FneConnectionEntry entry = GetFneConnectionEntry(peer.ConfiguredSystemName);
                if (isReloadingResources || !IsCurrentFneConnectionEntry(entry) || !ReferenceEquals(entry.Peer, peer))
                    return;
                SentPage page = pageTracker.Answer(entry.SystemName, e.SrcId, e.DstId, e.StreamId, e.PacketSequence, DateTime.UtcNow);
                if (page == null)
                    return;
                Log.WriteLine($"({entry.SystemName}) RID {page.RadioRid} acknowledged the page.");
                page.CommandEntry.Set(SubscriberCommandState.Acknowledged);
                ShowPageResult(page, $"answered at {DateTime.Now:HH:mm:ss}", System.Windows.Media.Brushes.LimeGreen);
                ShowOperatorNotice($"{page.RadioName} answered the page on {entry.SystemName}.", temporary: true);
                audioManager.PlayOneShot(PAGE_ANSWER_OUTPUT_KEY, PAGE_ANSWER_PCM);
            }));
        }
    }
}
