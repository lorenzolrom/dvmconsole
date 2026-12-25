// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2025 Caleb, K4PHP
*   Copyright (C) 2025 Lorenzo L Romero, K2LLR
*
*/

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;

using dvmconsole.Controls;

namespace dvmconsole
{
    /// <summary>
    /// Data structure representing a key status item.
    /// </summary>
    public class KeyStatusItem
    {
        /*
        ** Properties
        */

        /// <summary>
        /// Textual name of channel key is for.
        /// </summary>
        public string ChannelName { get; set; }
        /// <summary>
        /// Textual name of the system the key belongs to.
        /// </summary>
        public string SystemName { get; set; }
        /// <summary>
        /// Algorithm ID.
        /// </summary>
        public string AlgId { get; set; }
        /// <summary>
        /// Key ID.
        /// </summary>
        public string KeyId { get; set; }
        /// <summary>
        /// Key status.
        /// </summary>
        public string KeyStatus { get; set; }
    } // public class KeyStatusItem

    /// <summary>
    /// Interaction logic for KeyStatusWindow.xaml.
    /// </summary>
    public partial class KeyStatusWindow : Window
    {
        private Codeplug Codeplug;
        private MainWindow mainWindow;

        /*
        ** Properties
        */

        /// <summary>
        ///  Collection of key status entries.
        /// </summary>
        public ObservableCollection<KeyStatusItem> KeyStatusItems { get; private set; } = new ObservableCollection<KeyStatusItem>();

        /*
        ** Methods
        */

        /// <summary>
        /// Initializes a new instance of the <see cref="KeyStatusWindow"/> class.
        /// </summary>
        /// <param name="codeplug"></param>
        /// <param name="mainWindow"></param>
        public KeyStatusWindow(Codeplug codeplug, MainWindow mainWindow)
        {
            InitializeComponent();
            this.Codeplug = codeplug;
            this.mainWindow = mainWindow;
            DataContext = this;

            RefreshKeyStatus();
        }

        /// <summary>
        /// Refreshes the displayed status from the current channel keys.
        /// </summary>
        public void RefreshKeyStatus()
        {
            Dispatcher.Invoke(() =>
            {
                KeyStatusItems.Clear();
                int loaded = 0;
                int total = 0;

                // Iterate through all canvases (all tabs plus the original) so we see
                // keys for channels on every tab, not just the original canvas.
                foreach (var canvas in mainWindow.GetAllCanvases())
                {
                    foreach (var child in canvas.Children)
                    {
                        if (child == null)
                        {
                            Log.WriteLine("A child in canvas.Children is null.");
                            continue;
                        }

                        if (!(child is ChannelBox channelBox))
                        {
                            continue;
                        }

                        Codeplug.System system = Codeplug.GetSystemForChannel(channelBox.ConfiguredChannel);
                        if (system == null)
                        {
                            Log.WriteLine($"System not found for {channelBox.ChannelName}");
                            continue;
                        }

                        Codeplug.Channel cpgChannel = channelBox.ConfiguredChannel;
                        if (cpgChannel == null)
                        {
                            Log.WriteLine($"Channel not found for {channelBox.ChannelName}");
                            continue;
                        }

                        if (!cpgChannel.HasEncryptionConfig())
                            continue;

                        if (channelBox.Crypter == null)
                        {
                            Log.WriteLine($"Crypter is null for channel {channelBox.ChannelName}");
                            continue;
                        }

                        bool isNxdn = cpgChannel.GetChannelMode() == Codeplug.ChannelMode.NXDN;
                        bool isDmr = cpgChannel.GetChannelMode() == Codeplug.ChannelMode.DMR;
                        bool hasKey = channelBox.HasLoadedTransmitKey();

                        KeyStatusItems.Add(new KeyStatusItem
                        {
                            ChannelName = channelBox.ChannelName,
                            SystemName = system.Name,
                            AlgId = isNxdn ? $"NXDN {cpgChannel.GetNxdnCipherType()}" :
                                isDmr ? DescribeDmrAlgorithm(cpgChannel.GetDmrAlgorithmId()) : $"0x{cpgChannel.GetAlgoId():X2}",
                            KeyId = $"0x{cpgChannel.GetKeyId():X4}",
                            KeyStatus = isDmr ? "Encryption unavailable in this build" : hasKey ? "Key Available" : DescribeMissingKey(cpgChannel)
                        });
                        if (!isDmr)
                            total++;
                        if (!isDmr && hasKey)
                            loaded++;
                    }
                }

                SummaryText.Text = total == 0 ? "No encrypted channels in this codeplug." : $"{loaded} of {total} channels have their key.";
                RequestKeysButton.IsEnabled = loaded < total;
            });
        }

        private string DescribeMissingKey(Codeplug.Channel channel)
        {
            (KeyRequestState state, int attempt) = mainWindow.GetKeyRequestState(channel);
            return state switch
            {
                KeyRequestState.Queued => "No Key - waiting to ask the FNE",
                KeyRequestState.Requesting => attempt <= 1 ? "Requesting..." : $"Requesting (try {attempt} of {KeyRequestQueue.MAX_ATTEMPTS})...",
                KeyRequestState.NoReply => "No Key - the FNE did not reply",
                _ => "No Key"
            };
        }

        private void RequestKeys_Click(object sender, RoutedEventArgs e)
        {
            int added = mainWindow.RequestMissingKeys();
            RefreshKeyStatus();
            if (added == 0)
                SummaryText.Text += " Nothing to request: check that the FNE is connected.";
        }

        private static string DescribeDmrAlgorithm(byte algorithmId) => algorithmId switch
        {
            1 => "DMR ARC4",
            2 => "DMR DES-OFB",
            5 => "DMR AES-256",
            _ => $"DMR 0x{algorithmId:X2}"
        };
    } // public partial class KeyStatusWindow : Window
} // namespace dvmconsole
