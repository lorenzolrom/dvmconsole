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

using System.Windows;
using fnecore;
using fnecore.P25;
using fnecore.P25.LC.TSBK;

namespace dvmconsole
{
    public partial class MainWindow
    {
        private SubscriberCommandWindow subscriberCommandWindow;

        /// <summary>
        /// Pages and commands sent from this console.
        /// </summary>
        internal SubscriberCommandLog SubscriberCommands { get; } = new SubscriberCommandLog();

        private void PageRID_Click(object sender, RoutedEventArgs e) => ShowSubscriberCommands(SubscriberCommand.Page);

        private void RadioCheckRID_Click(object sender, RoutedEventArgs e) => ShowSubscriberCommands(SubscriberCommand.RadioCheck);

        private void InhibitRID_Click(object sender, RoutedEventArgs e) => ShowSubscriberCommands(SubscriberCommand.Inhibit);

        private void UninhibitRID_Click(object sender, RoutedEventArgs e) => ShowSubscriberCommands(SubscriberCommand.Uninhibit);

        private void ShowSubscriberCommands(SubscriberCommand command)
        {
            if (subscriberCommandWindow == null)
            {
                subscriberCommandWindow = new SubscriberCommandWindow(this) { Owner = this };
                subscriberCommandWindow.Closed += (_, _) => subscriberCommandWindow = null;
                subscriberCommandWindow.Show();
            }

            subscriberCommandWindow.Select(command);
            if (subscriberCommandWindow.WindowState == WindowState.Minimized)
                subscriberCommandWindow.WindowState = WindowState.Normal;
            subscriberCommandWindow.Activate();
        }

        /// <summary>
        /// Sends once per explicit system target using that system's RID and connection.
        /// A disconnected target does not prevent delivery attempts to the other selected systems.
        /// </summary>
        /// <returns>The systems that were skipped, and why.</returns>
        internal List<string> SendPages(IReadOnlyList<Codeplug.System> systems, string destination)
        {
            if (systems == null || systems.Count == 0)
                return new List<string> { "No systems selected." };

            var failures = new List<string>();
            foreach (Codeplug.System system in systems.Distinct())
            {
                string error = TrySendSubscriberCommand(SubscriberCommand.Page, system, destination, out _);
                if (error != null)
                    failures.Add($"{system?.Name ?? "Unknown system"}: {error}");
            }
            return failures;
        }

        /// <summary>
        /// Sends a command to one radio and lists the result with the recent commands.
        /// </summary>
        internal void SendSubscriberCommand(SubscriberCommand command, Codeplug.System system, string destination)
        {
            string error = TrySendSubscriberCommand(command, system, destination, out uint radioRid);
            if (error != null)
                SubscriberCommands.Add(command, system?.Name, DescribeRadio(system, radioRid), error);
            else if (command != SubscriberCommand.Page)
                SubscriberCommands.Add(command, system.Name, DescribeRadio(system, radioRid));
        }

        /// <returns>Why the command was not sent, or null.</returns>
        private string TrySendSubscriberCommand(SubscriberCommand command, Codeplug.System system, string destination, out uint destinationId)
        {
            string name = SubscriberCommandLog.NameOf(command);
            destinationId = 0;
            string error = null;
            if (isShuttingDown || isReloadingResources || Codeplug?.Systems?.Contains(system) != true)
                error = "The system is no longer available in the current codeplug.";
            else if (SubscriberCommandLog.TryValidateRequest(system, destination, out uint sourceId, out destinationId, out error))
            {
                FneConnectionEntry entry = GetFneConnectionEntry(system.Name);
                if (!IsCurrentFneConnectionEntry(entry) || !ReferenceEquals(entry.SystemConfig, system) ||
                    !entry.DesiredStarted || !IsFneSystemConnected(system.Name))
                    error = "FNE disconnected. Connect it before sending.";
                else
                {
                    try
                    {
                        byte[] tsbk = new byte[P25Defines.P25_TSBK_LENGTH_BYTES];
                        if (command == SubscriberCommand.Page)
                            new IOSP_CALL_ALRT(destinationId, sourceId).Encode(ref tsbk);
                        else if (command == SubscriberCommand.RadioCheck)
                            new IOSP_EXT_FNCT((ushort)ExtendedFunction.CHECK, sourceId, destinationId).Encode(ref tsbk);
                        else
                            new IOSP_EXT_FNCT((ushort)(command == SubscriberCommand.Inhibit ? ExtendedFunction.INHIBIT : ExtendedFunction.UNINHIBIT),
                                P25Defines.WUID_FNE, destinationId).Encode(ref tsbk);
                        entry.Peer.SendP25TSBK(new RemoteCallData
                        {
                            SrcId = sourceId,
                            DstId = destinationId,
                            LCO = command == SubscriberCommand.Page ? P25Defines.TSBK_IOSP_CALL_ALRT : P25Defines.TSBK_IOSP_EXT_FNCT
                        }, tsbk);
                        Log.WriteLine($"({system.Name}) {name} sent from Console RID {sourceId} to RID {destinationId} via configured peer {system.PeerId}.");
                        if (command == SubscriberCommand.Page)
                            TrackSentPage(system, sourceId, destinationId);
                    }
                    catch (Exception ex)
                    {
                        Log.WriteWarning($"({system.Name}) {name} send failed for RID {destinationId}: {ex.Message}");
                        error = "Send failed. Check the system connection.";
                    }
                }
            }
            if (error != null)
                Log.WriteWarning($"({system?.Name}) {name} not sent: {error}");
            return error;
        }

        private static string DescribeRadio(Codeplug.System system, uint radioRid)
        {
            string alias = TryResolveSubscriberAlias(system, (int)radioRid);
            return string.IsNullOrWhiteSpace(alias) ? $"RID {radioRid}" : $"{alias} (RID {radioRid})";
        }
    }
}
