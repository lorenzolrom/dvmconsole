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
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

using dvmconsole.Controls;

namespace dvmconsole
{
    /// <summary>
    /// Row of the key window: one channel that uses a key.
    /// </summary>
    public sealed class KeyStatusItem : INotifyPropertyChanged
    {
        private static readonly Geometry LOADED_SHAPE = Geometry.Parse("M12,2 A10,10 0 1 0 12,22 A10,10 0 1 0 12,2 M7,12.5 L10.5,16 L17,8.5");
        private static readonly Geometry MISSING_SHAPE = Geometry.Parse("M12,2 A10,10 0 1 0 12,22 A10,10 0 1 0 12,2 M8,8 L16,16 M16,8 L8,16");

        private readonly MainWindow mainWindow;

        internal ChannelBox Card { get; }
        private Codeplug.Channel Channel => Card.ConfiguredChannel;
        private bool IsNxdn => Channel.GetChannelMode() == Codeplug.ChannelMode.NXDN;
        private bool IsDmr => Channel.GetChannelMode() == Codeplug.ChannelMode.DMR;
        private bool HasKey => !IsDmr && Card.HasLoadedTransmitKey();
        private bool IsLocal => mainWindow.UsesLocalKey(Channel);
        private bool IsConnected => mainWindow.IsFneSystemConnected(Channel.System);

        /*
        ** Properties
        */

        public string ChannelName => Card.ChannelName;
        public string SystemName => Channel.System;
        public string Mode => IsNxdn ? "NXDN" : IsDmr ? "DMR" : "P25";
        public string Algorithm => IsNxdn ? DescribeNxdnCipher(Channel.GetNxdnCipherType()) : IsDmr ? DescribeDmrAlgorithm(Channel.GetDmrAlgorithmId()) :
            Channel.GetAlgoId() switch { 0x84 => "AES-256", 0x81 => "DES-OFB", 0xAA => "ADP/ARC4", byte other => $"ALG {other:X2}" };
        public string KeyId => $"{Channel.GetKeyId():X4}";
        public string KeyText => HasKey ? "Loaded" : "Missing";
        public Brush KeyBrush => HasKey ? Brushes.LimeGreen : Brushes.OrangeRed;
        public Brush KeyFill => Brushes.Transparent;
        public Geometry KeyShape => HasKey ? LOADED_SHAPE : MISSING_SHAPE;
        public string Transmit => Card.IsTxEncrypted ? "Secure" : "Clear";
        public bool CanRequest => !IsDmr && IsConnected && !IsLocal &&
            mainWindow.GetKeyRequestState(Channel).State is not (KeyRequestState.Queued or KeyRequestState.Requesting);
        public string RequestHint => IsDmr ? "This build cannot encrypt or decrypt DMR." :
            IsLocal ? "This key comes from the local EKC container, which is used instead of the FNE's." :
            !IsConnected ? $"{SystemName} is not connected." : $"Ask {SystemName} for this key again.";
        public string RequestStatus
        {
            get
            {
                (KeyRequestState state, int attempt) = mainWindow.GetKeyRequestState(Channel);
                return IsDmr ? "Unavailable in this build" : state switch
                {
                    KeyRequestState.Queued => "Queued",
                    KeyRequestState.Requesting => attempt <= 1 ? "Requesting..." : $"Requesting (try {attempt} of {KeyRequestQueue.MAX_ATTEMPTS})...",
                    KeyRequestState.Received => $"Received {mainWindow.GetKeyReceivedTime(Channel):t}",
                    KeyRequestState.NoReply => "No reply",
                    _ => IsLocal ? "Local EKC key" : string.Empty
                };
            }
        }
        public Brush RequestBrush => mainWindow.GetKeyRequestState(Channel).State == KeyRequestState.NoReply ? Brushes.OrangeRed :
            Application.Current.TryFindResource("MaterialDesignBody") as Brush;

        public event PropertyChangedEventHandler PropertyChanged;

        internal KeyStatusItem(ChannelBox card, MainWindow mainWindow)
        {
            Card = card;
            this.mainWindow = mainWindow;
        }

        internal void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

        private static string DescribeNxdnCipher(byte cipherType) => cipherType switch
        {
            1 => "EHR",
            2 => "DES",
            3 => "AES",
            _ => $"Cipher {cipherType}"
        };

        private static string DescribeDmrAlgorithm(byte algorithmId) => algorithmId switch
        {
            1 => "ARC4",
            2 => "DES-OFB",
            5 => "AES-256",
            _ => $"ALG {algorithmId:X2}"
        };
    } // public sealed class KeyStatusItem : INotifyPropertyChanged

    /// <summary>
    /// Interaction logic for KeyStatusWindow.xaml.
    /// </summary>
    public partial class KeyStatusWindow : Window
    {
        private readonly MainWindow mainWindow;
        private readonly DispatcherTimer refreshTimer;

        /*
        ** Properties
        */

        /// <summary>
        ///  Collection of key status entries.
        /// </summary>
        public ObservableCollection<KeyStatusItem> KeyStatusItems { get; } = new ObservableCollection<KeyStatusItem>();

        /*
        ** Methods
        */

        /// <summary>
        /// Initializes a new instance of the <see cref="KeyStatusWindow"/> class.
        /// </summary>
        /// <param name="mainWindow"></param>
        public KeyStatusWindow(MainWindow mainWindow)
        {
            InitializeComponent();
            this.mainWindow = mainWindow;
            KeyStatusListView.ItemsSource = KeyStatusItems;
            RefreshKeyStatus();

            // Connections and each card's Secure or Clear setting change without a key event.
            refreshTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => RefreshKeyStatus(), Dispatcher);
            Closed += (_, _) => refreshTimer.Stop();
        }

        /// <summary>
        /// Refreshes the displayed status from the current channel keys.
        /// </summary>
        public void RefreshKeyStatus()
        {
            List<ChannelBox> cards = mainWindow.GetEncryptedCards();
            if (!cards.SequenceEqual(KeyStatusItems.Select(item => item.Card)))
            {
                KeyStatusItems.Clear();
                foreach (ChannelBox card in cards)
                    KeyStatusItems.Add(new KeyStatusItem(card, mainWindow));
            }
            else
            {
                foreach (KeyStatusItem item in KeyStatusItems)
                    item.Refresh();
            }

            SummaryText.Text = $"Local EKC keys: {mainWindow.LocalKeyCount} \u00B7 FNE-delivered keys: {mainWindow.NetworkKeyCount}";
            EmptyText.Visibility = cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Request_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not KeyStatusItem item)
                return;
            mainWindow.RequestKey(item.Card);
            RefreshKeyStatus();
        }
    } // public partial class KeyStatusWindow : Window
} // namespace dvmconsole
