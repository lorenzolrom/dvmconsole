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

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;

using fnecore.P25;

namespace dvmconsole
{
    /// <summary>
    /// P25 command an operator sends to one radio.
    /// </summary>
    public enum SubscriberCommand
    {
        Page,
        RadioCheck,
        Inhibit,
        Uninhibit
    }

    /// <summary>
    /// Where a sent command stands. Only a page is acknowledged to the console: the FNE keeps the replies to the others.
    /// </summary>
    public enum SubscriberCommandState
    {
        Sent,
        Waiting,
        Acknowledged,
        NoAnswer,
        Replaced,
        Failed
    }

    /// <summary>
    /// One command in the list of recent commands.
    /// </summary>
    public sealed class SubscriberCommandEntry : INotifyPropertyChanged
    {
        private SubscriberCommandState state;
        private string result;

        public SubscriberCommand Command { get; init; }
        public string SystemName { get; init; }
        public string RadioName { get; init; }
        public DateTime Sent { get; } = DateTime.Now;
        public SubscriberCommandState State => state;
        public string Where => $"{RadioName} \u00B7 {SystemName} \u00B7 {Sent:T}";
        public string Text
        {
            get
            {
                string name = SubscriberCommandLog.NameOf(Command);
                return state switch
                {
                    SubscriberCommandState.Sent => $"{name} sent",
                    SubscriberCommandState.Waiting => "Page: waiting for acknowledgement",
                    SubscriberCommandState.Acknowledged => $"Page acknowledged after {result} s",
                    SubscriberCommandState.NoAnswer => "Page: no acknowledgement",
                    SubscriberCommandState.Replaced => "Page: replaced by a newer page",
                    _ => $"{name} not sent: {result}"
                };
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        internal void Set(SubscriberCommandState newState, string newResult = null)
        {
            state = newState;
            result = newState == SubscriberCommandState.Acknowledged
                ? Math.Max(0, (int)Math.Round((DateTime.Now - Sent).TotalSeconds)).ToString(CultureInfo.CurrentCulture) : newResult;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    /// <summary>
    /// The most recent commands sent to radios, newest first. Used on the UI thread.
    /// </summary>
    public sealed class SubscriberCommandLog
    {
        private const int LIMIT = 6;

        public ObservableCollection<SubscriberCommandEntry> Entries { get; } = new ObservableCollection<SubscriberCommandEntry>();

        internal static string NameOf(SubscriberCommand command) => command == SubscriberCommand.RadioCheck ? "Radio Check" : command.ToString();

        internal SubscriberCommandEntry Add(SubscriberCommand command, string systemName, string radioName, string error = null)
        {
            SubscriberCommandEntry entry = new SubscriberCommandEntry { Command = command, SystemName = systemName, RadioName = radioName };
            entry.Set(error != null ? SubscriberCommandState.Failed :
                command == SubscriberCommand.Page ? SubscriberCommandState.Waiting : SubscriberCommandState.Sent, error);
            Entries.Insert(0, entry);
            while (Entries.Count > LIMIT)
                Entries.RemoveAt(LIMIT);
            return entry;
        }

        /// <summary>
        /// Validates the selected system and decimal IDs before building a 24-bit P25 command.
        /// </summary>
        internal static bool TryValidateRequest(Codeplug.System system, string destination,
            out uint sourceId, out uint destinationId, out string error)
        {
            sourceId = destinationId = 0;
            error = null;
            if (system == null || string.IsNullOrWhiteSpace(system.Name))
                error = "Select a radio system first.";
            else if (!TryParseRid(destination, out destinationId))
                error = "Enter a decimal destination radio ID from 1 to 16777215.";
            else if (!TryParseRid(system.Rid, out sourceId))
                error = "The selected system needs a decimal source radio ID from 1 to 16777215.";
            return error == null;
        }

        internal static bool TryParseRid(string text, out uint rid) =>
            uint.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out rid) && rid != 0 && rid <= P25Defines.WUID_ALL;
    }
}
