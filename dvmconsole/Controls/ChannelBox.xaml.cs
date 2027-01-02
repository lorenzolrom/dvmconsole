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
*   Copyright (C) 2025 Bryan Biedenkapp, N2PLL
*   Copyright (C) 2025 Steven Jennison, KD8RHO
*   Copyright (C) 2026 C. Lovell, Dev_Ranger
*
*/

using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using fnecore;
using fnecore.DMR;
using fnecore.P25;

namespace dvmconsole.Controls
{
    /// <summary>
    /// Interaction logic for ChannelBox.xaml.
    /// </summary>
    public partial class ChannelBox : UserControl, INotifyPropertyChanged
    {
        public enum ResourceCardSize
        {
            Small,
            Normal,
            Large
        }

        public const double SMALL_CARD_WIDTH = 154;
        public const double SMALL_CARD_HEIGHT = 68;
        public const double NORMAL_CARD_WIDTH = 264;
        public const double NORMAL_CARD_HEIGHT = 110;
        /// <summary>The local playback card has no PTT or other buttons, and is as tall as in the Mac console.</summary>
        public const double PLAYBACK_CARD_HEIGHT = 90;
        public const double LARGE_CARD_WIDTH = 380;
        public const double LARGE_CARD_HEIGHT = 158;

        public const int DEFAULT_PTT_RELEASE_TAIL_MS = 500;
        /// <summary>
        /// How long a card shows why something did not happen, in milliseconds.
        /// </summary>
        internal const int STATUS_MESSAGE_MS = 2500;
        private const double DEFAULT_VOLUME = 1.0;
        private const double VOLUME_MARKER_TRACK_PADDING = 4.0;
        private const double VOLUME_METER_VISIBLE_THRESHOLD = 0.01;

        public readonly static Border BORDER_DEFAULT;
        public readonly static Border BORDER_GREEN;

        public readonly static LinearGradientBrush GRAY_GRADIENT;

        public readonly static LinearGradientBrush DARK_GRAY_GRADIENT;      // Delected/Disconnected Color
        public readonly static LinearGradientBrush BLUE_GRADIENT;           // Selected Channel Color
        public readonly static LinearGradientBrush RED_GRADIENT;            // Playback Selected Color
        public readonly static LinearGradientBrush GREEN_GRADIENT;          // Clear Rx Color
        public readonly static LinearGradientBrush ORANGE_GRADIENT;         // Encrypted Rx Color

        internal static readonly SolidColorBrush EMERGENCY_RED = new SolidColorBrush(Color.FromRgb(0xDB, 0x14, 0x14));

        private const string ERR_NO_LOADED_ENC_KEY = "does not have a loaded encryption key";

        private readonly SelectedChannelsManager selectedChannelsManager;
        private readonly AudioManager audioManager;

        private bool pttState;
        private bool patchForwardingTxState;
        private bool pageState;
        private bool holdState;
        private bool isTxEncrypted;
        private string lastSrcId = "0";
        private double volume = DEFAULT_VOLUME;
        private System.Windows.Threading.DispatcherTimer statusMessageTimer;
        private bool emergencyLit;
        private bool hasEmergency;
        private bool talkgroupInactive;
        private string channelMode = "P25";
        private string cardToolTip = string.Empty;
        private double keyIndicatorOpacity = 1.0;
        private Visibility speakerIndicatorVisibility = Visibility.Collapsed;
        private Visibility lockIndicatorVisibility = Visibility.Collapsed;
        private Visibility lockIndicatorStrokeVisibility = Visibility.Collapsed;
        private Brush lockIndicatorBrush = CardColors.Lock;
        private string lockIndicatorToolTip = string.Empty;
        private bool isRxOnly;
        private bool isEncryptionSelectable;
        private bool isSelected;
        private volatile bool isEnabledForTransmit = true;
        private bool forceHidePttButton;
        private ResourceCardSize cardSize = ResourceCardSize.Normal;

        private bool isMultiSelectMember = false;
        private bool isPatchGroupActive = false;
        private string indicatorIconSource = "/dvmconsole;component/Assets/patch_edit_off.png";
        private Visibility indicatorIconVisibility = Visibility.Collapsed;
        private string indicatorIconToolTip = "Member of one or more patch groups";
        private string patchIndicatorToolTip;
        private bool patchSends = true;
        private bool patchReceives = true;
        private Visibility tarIndicatorVisibility = Visibility.Collapsed;
        private string tarIndicatorToolTip = "TAR recording enabled for this channel";
        private Visibility selectableEncryptionVisibility = Visibility.Collapsed;
        private string selectableEncryptionToolTip = "Selectable encryption";
        private Brush selectableEncryptionBackground = GRAY_GRADIENT;
        private Visibility selectableEncryptionStrokeVisibility = Visibility.Collapsed;
        private Visibility keyIndicatorVisibility = Visibility.Collapsed;
        private string keyIndicatorToolTip = string.Empty;
        private Brush keyIndicatorBrush = CardColors.KeyIdle;
        private Visibility fneConnectionWarningVisibility = Visibility.Collapsed;
        private string fneConnectionWarningToolTip = "FNE disconnected";

        public FlashingBackgroundManager flashingBackgroundManager;

        public byte[] netLDU1 = new byte[9 * 25];
        public byte[] netLDU2 = new byte[9 * 25];

        public ushort pktSeq = 0;                               // RTP packet sequence

        public int p25N = 0;
        public int p25SeqNo = 0;
        public int p25Errs = 0;

        internal readonly object NxdnSync = new();
        internal NXDN.NxdnTxCall NxdnTx;
        internal fnecore.NXDN.NXDNCallData NxdnRx;
        internal fnecore.NXDN.INxdnAmbeCodec NxdnRxCodec;
        internal DMR.DmrTxCall DmrTx;
        internal fnecore.DMR.DMRCallData DmrRx;
        internal readonly object DmrSync = new();
        internal Task DmrEndTask = Task.CompletedTask;
        internal uint DmrFailedStreamId;
        internal Task NxdnEndTask = Task.CompletedTask;
        internal uint NxdnFailedStreamId;
        internal readonly object AnalogSync = new();
        internal AnalogTxCall AnalogTx;
        internal Task AnalogEndTask = Task.CompletedTask;
        internal uint AnalogFailedStreamId;
        internal AnalogVoiceInversion AnalogRxInverter;

        public byte[] mi = new byte[P25Defines.P25_MI_LENGTH];     // Message Indicator
        public byte algId = 0;                                     // Algorithm ID
        public ushort kId = 0;                                     // Key ID

        public List<byte[]> chunkedPCM = new List<byte[]>();

        public bool ExternalVocoderEnabled = false;
        public AmbeVocoder ExtFullRateVocoder = null;
        public AmbeVocoder ExtHalfRateVocoder = null;
        public MBEEncoder Encoder = null;
        public MBEDecoder Decoder = null;

        public MBEToneDetector ToneDetector = new MBEToneDetector();

        public P25Crypto Crypter = new P25Crypto();
        // Transmit MI belongs to one stream and must not share receive synchronization state.
        internal readonly byte[] P25TxMi = new byte[P25Defines.P25_MI_LENGTH];
        private uint txStreamId;
        internal uint P25CryptoStreamId;
        internal uint P25FailedStreamId;
        internal readonly object P25Sync = new();
        internal uint P25EndedStreamId;
        internal P25ReceiveCrypto ReceiveCrypto { get; } = new();

        /// <summary>
        /// Exact codeplug entry for this card; null for local playback.
        /// </summary>
        internal Codeplug.Channel ConfiguredChannel { get; }
        internal bool IsLocalPlayback => ConfiguredChannel == null;
        /// <summary>
        /// UI-maintained enabled state for audio workers, including inherited disables.
        /// Avoid reading WPF IsEnabled from capture or encoding threads.
        /// </summary>
        internal bool IsEnabledForTransmit => isEnabledForTransmit;
        internal string ResourceSystemName => ConfiguredChannel?.System ?? MainWindow.PLAYBACKSYS;

        private bool pttToggleMode = false;
        private bool suppressSelectionToggle = false;
        private CancellationTokenSource pendingPttReleaseCts;

        private bool isPrimary = false;


        private static int ChannelIdx = 0;

        /*
        ** Events
        */

        /// <summary>
        /// Event action that handles the PTT button being clicked.
        /// </summary>
        public event EventHandler<ChannelBox> PTTButtonClicked;
        /// <summary>
        /// Event action that handles the page button being clicked.
        /// </summary>
        public event EventHandler<ChannelBox> PageButtonClicked;
        /// <summary>
        /// Event action that handles the hold channel button being clicked.
        /// </summary>
        public event EventHandler<ChannelBox> HoldChannelButtonClicked;
        /// <summary>
        /// Event action that handles selectable encryption being toggled.
        /// </summary>
        public event EventHandler<ChannelBox> SelectableEncryptionClicked;
        /// <summary>
        /// Event action that occurs when a property changes on this control.
        /// </summary>
        public event PropertyChangedEventHandler PropertyChanged;

        /*
        ** Properties
        */

        /// <summary>
        /// Optional callback used to approve a new outbound PTT start before UI state is latched.
        /// </summary>
        public Func<ChannelBox, bool> CanStartPtt { get; set; }

        /// <summary>
        /// Reports a refused transmission: short text for the card, then the full reason.
        /// </summary>
        internal Action<string, string> ShowTransmitError { get; set; }
        /// <summary>
        /// Opens the call history for this card's channel.
        /// </summary>
        internal Action ShowCallHistory { get; set; }
        /// <summary>
        /// Called when this card starts or stops transmitting, for a microphone, tone or patch.
        /// </summary>
        internal Action TransmitStateChanged { get; set; }
        /// <summary>
        /// Flag indicating whether this card is transmitting anything.
        /// </summary>
        internal bool IsTransmitting => IsOperatorTransmitting || PatchForwardingTxState || !IsLocalPlayback && TxStreamId != 0;
        /// <summary>
        /// Returns whether the key of the encrypted call being received is missing, so the call is muted.
        /// </summary>
        internal Func<bool> IsReceiveKeyMissing { get; set; }
        /// <summary>
        /// Returns the name of the encryption algorithm of the call being received.
        /// </summary>
        internal Func<string> DescribeReceiveAlgorithm { get; set; }

        /// <summary>
        /// Optional protocol-specific key lookup; standalone cards retain the P25 key check.
        /// </summary>
        public Func<bool> HasTransmitKey { get; set; }

        public bool HasLoadedTransmitKey() => HasTransmitKey?.Invoke() ?? Crypter.HasKey();

        /// <summary>
        /// Fixed, codeplug-defined resource card size.
        /// </summary>
        public ResourceCardSize CardSize
        {
            get => cardSize;
            set
            {
                if (cardSize == value)
                    return;

                cardSize = value;
                ApplyCardSizeLayout();
            }
        }

        /// <summary>
        /// Flag indicating whether this resource should only receive traffic.
        /// </summary>
        public bool IsRxOnly
        {
            get => isRxOnly;
            set
            {
                isRxOnly = value;
                ApplyRxOnlyVisualState();
            }
        }

        /// <summary>
        /// Private internal reference ID for this channel.
        /// </summary>
        public int InternalID { get; private set; }

        /// <summary>
        /// Textual name of channel.
        /// </summary>
        public string ChannelName { get; set; }
        /// <summary>
        /// Textual mode of the channel.
        /// </summary>
        public string ChannelMode
        {
            get => channelMode;
            set
            {
                channelMode = value;
                UpdateCardText();
            }
        }
        /// <summary>
        /// Textual name of system channel belongs to.
        /// </summary>
        public string SystemName { get; set; }
        /// <summary>
        /// Destination ID.
        /// </summary>
        public string DstId { get; set; }
        /// <summary>
        /// Stable audio/settings key for this resource.
        /// </summary>
        public string AudioOutputKey { get; private set; }

        public string ChannelSettingsKey =>
            IsLocalPlayback
                ? MainWindow.PLAYBACKCHNAME
                : AudioOutputKey;

        /// <summary>
        /// Gets or sets the <see cref="Brush"/> that fills the area between the bounds of the control border.
        /// </summary>
        public new Brush Background
        {
            get => ControlBorder.Background;
            set
            {
                ControlBorder.Background = value;
                SetVolumeMeterBg(value);
            }
        }

        /// <summary>
        /// Configured idle background for this channel when selected but not active.
        /// Defaults to the standard blue gradient.
        /// </summary>
        public Brush ConfiguredIdleBackground { get; set; } = BLUE_GRADIENT;

        /// <summary>
        /// Last Packet Time
        /// </summary>
        public DateTime LastPktTime = DateTime.Now;

        private bool isReceiving = false;
        private bool isReceivingEncrypted = false;

        /// <summary>
        /// Flag indicating whether or not this channel is receiving.
        /// </summary>
        public bool IsReceiving
        {
            get => isReceiving;
            set
            {
                isReceiving = value;
                Dispatcher.Invoke(() => UpdateBackground());
            }
        }

        /// <summary>
        /// Flag indicating whether or not this channel is receiving encrypted.
        /// </summary>
        public bool IsReceivingEncrypted
        {
            get => isReceivingEncrypted;
            set
            {
                isReceivingEncrypted = value;
                Dispatcher.Invoke(() =>
                {
                    UpdateBackground();
                    UpdateCallIndicators();
                    UpdateCardText();
                });
            }
        }

        /// <summary>
        /// Flag indicating whether or not the console is transmitting with encryption.
        /// </summary>
        public bool IsTxEncrypted
        {
            get => isTxEncrypted;
            set
            {
                if (isTxEncrypted == value)
                    return;

                isTxEncrypted = value;
                UpdatePTTColor();
                UpdateSelectableEncryptionIndicator();
                RefreshEncryptionState();
                OnPropertyChanged(nameof(IsTxEncrypted));
            }
        }

        /// <summary>
        /// Flag indicating this channel can toggle secure TX on/off from the card.
        /// </summary>
        public bool IsEncryptionSelectable
        {
            get => isEncryptionSelectable;
            set
            {
                if (isEncryptionSelectable == value)
                    return;

                isEncryptionSelectable = value;
                UpdateSelectableEncryptionIndicator();
                ApplyCardSizeLayout();
                OnPropertyChanged(nameof(IsEncryptionSelectable));
            }
        }

        /// <summary>
        /// Last Source ID received.
        /// </summary>
        public string LastSrcId
        {
            get => lastSrcId;
            set
            {
                if (lastSrcId != value)
                {
                    lastSrcId = value;
                    OnPropertyChanged(nameof(LastSrcId));
                    UpdateCardText();
                }
            }
        }

        private volatile bool pttTimedOut;
        private PttKeyBinding fixedPttKey;
        private System.Windows.Forms.Keys primaryPttKey;
        private System.Windows.Size pttImageSize;

        /// <summary>
        /// Sets the shortcuts that transmit on this card, which its PTT button names.
        /// </summary>
        /// <param name="binding">The fixed shortcut bound to this resource, or null.</param>
        /// <param name="primaryKey">The key that transmits on the primary Ctrl-click selection, or None.</param>
        internal void SetPttKeys(PttKeyBinding binding, System.Windows.Forms.Keys primaryKey)
        {
            fixedPttKey = binding;
            primaryPttKey = primaryKey;
            UpdatePttKeyLabels();
        }

        /// <summary>
        /// Holds off another operator transmission until the timed-out PTT is released.
        /// </summary>
        internal bool PttTimedOut
        {
            get => pttTimedOut;
            set
            {
                pttTimedOut = value;
                UpdatePTTColor();
                UpdatePttToolTip();
            }
        }

        /// <summary>
        /// Whether operator PTT is still transmitting rather than latched after timeout.
        /// </summary>
        internal bool IsOperatorTransmitting => PttState && !PttTimedOut;

        /// <summary>
        /// Flag indicating the current PTT input state of this channel.
        /// </summary>
        public bool PttState
        {
            get => pttState;
            set
            {
                pttState = value;
                if (!value)
                {
                    pttInputs.Clear();
                    PttTimedOut = false;
                }
                UpdatePTTColor();
                Dispatcher.Invoke(() => UpdateBackground());
            }
        }

        /// <summary>
        /// Flag indicating programmatic transmit activity (patch forwarding/patch PTT) used for UI indication only.
        /// This does not grant microphone transmit in the main loop.
        /// </summary>
        public bool PatchForwardingTxState
        {
            get => patchForwardingTxState;
            set
            {
                patchForwardingTxState = value;
                UpdatePTTColor();
                Dispatcher.Invoke(() => UpdateBackground());
            }
        }

        /// <summary>
        /// Flag indicating the current page state of this channel.
        /// </summary>
        public bool PageState
        {
            get => pageState;
            set
            {
                pageState = value;
                UpdatePageColor();
                Dispatcher.Invoke(() => UpdateBackground());
            }
        }

        /// <summary>
        /// Flag indicating the hold state of this channel.
        /// </summary>
        public bool HoldState
        {
            get => holdState;
            set
            {
                holdState = value;
                UpdateHoldColor();
                Dispatcher.Invoke(() => UpdateBackground());
            }
        }

        /// <summary>
        /// Flag indicating the channel is in toggle PTT or regular PTT.
        /// </summary>
        public bool PTTToggleMode
        {
            get => pttToggleMode;
            set => pttToggleMode = value;
        }

        /// <summary>
        /// Tail hold duration used before the transmit path is actually de-keyed.
        /// </summary>
        public int PttReleaseTailMs { get; set; } = DEFAULT_PTT_RELEASE_TAIL_MS;

        /// <summary>
        /// 
        /// </summary>
        public string VoiceChannel { get; set; }

        /// <summary>
        /// Flag indicating whether or not this channel is selected.
        /// </summary>
        public bool IsSelected
        {
            get => isSelected;
            set
            {
                isSelected = value;
                Dispatcher.Invoke(() =>
                {
                    if (!isSelected)
                        DisableControls();
                    else
                        EnableControls();
                    UpdateBackground();
                    RefreshEncryptionState();
                });
            }
        }

        /// <summary>
        /// 
        /// </summary>
        public bool IsPrimary
        {
            get => isPrimary;
            set
            {
                isPrimary = value;
                Dispatcher.Invoke(() =>
                {
                    UpdateBackground();
                });
            }
        }

        /// <summary>
        /// Flag to suppress selection toggling during drag workflow.
        /// </summary>
        public bool SuppressSelectionToggle
        {
            get => suppressSelectionToggle;
            set => suppressSelectionToggle = value;
        }

        /// <summary>
        /// Flag indicating whether this resource belongs to at least one patch group on this console.
        /// </summary>
        public bool IsPatchGroupMember { get; private set; }

        /// <summary>
        /// Flag indicating whether another console reports an active patch containing this resource (FNE patch
        /// status registry).
        /// </summary>
        public bool IsPatchedRemotely { get; private set; }

        /// <summary>
        /// Flag indicating whether this resource belongs to at least one enabled patch group on this console.
        /// </summary>
        public bool IsPatchGroupActive
        {
            get => isPatchGroupActive;
            private set
            {
                if (isPatchGroupActive != value)
                {
                    isPatchGroupActive = value;
                    OnPropertyChanged(nameof(IsPatchGroupActive));
                }
            }
        }

        /// <summary>
        /// Flag indicating whether this resource belongs to the current multi-select group.
        /// </summary>
        public bool IsMultiSelectMember
        {
            get => isMultiSelectMember;
            private set
            {
                if (isMultiSelectMember != value)
                {
                    isMultiSelectMember = value;
                    OnPropertyChanged(nameof(IsMultiSelectMember));
                }
            }
        }

        /// <summary>
        /// Source path for the top-right indicator icon.
        /// </summary>
        public string IndicatorIconSource
        {
            get => indicatorIconSource;
            private set
            {
                if (indicatorIconSource != value)
                {
                    indicatorIconSource = value;
                    OnPropertyChanged(nameof(IndicatorIconSource));
                }
            }
        }

        /// <summary>
        /// Visibility for the top-right indicator icon.
        /// </summary>
        public Visibility IndicatorIconVisibility
        {
            get => indicatorIconVisibility;
            private set
            {
                if (indicatorIconVisibility != value)
                {
                    indicatorIconVisibility = value;
                    OnPropertyChanged(nameof(IndicatorIconVisibility));
                    UpdateCardText();
                }
            }
        }

        /// <summary>
        /// Tooltip text for the top-right indicator icon.
        /// </summary>
        public string IndicatorIconToolTip
        {
            get => indicatorIconToolTip;
            private set
            {
                if (indicatorIconToolTip != value)
                {
                    indicatorIconToolTip = value;
                    OnPropertyChanged(nameof(IndicatorIconToolTip));
                }
            }
        }

        /// <summary>
        /// Visibility for the TAR recording badge.
        /// </summary>
        public Visibility TarIndicatorVisibility
        {
            get => tarIndicatorVisibility;
            private set
            {
                if (tarIndicatorVisibility != value)
                {
                    tarIndicatorVisibility = value;
                    OnPropertyChanged(nameof(TarIndicatorVisibility));
                    UpdateCardText();
                }
            }
        }

        /// <summary>
        /// Tooltip for the TAR recording badge.
        /// </summary>
        public string TarIndicatorToolTip
        {
            get => tarIndicatorToolTip;
            private set
            {
                if (tarIndicatorToolTip != value)
                {
                    tarIndicatorToolTip = value;
                    OnPropertyChanged(nameof(TarIndicatorToolTip));
                }
            }
        }

        /// <summary>
        /// Visibility for the selectable encryption button.
        /// </summary>
        public Visibility SelectableEncryptionVisibility
        {
            get => selectableEncryptionVisibility;
            private set
            {
                if (selectableEncryptionVisibility != value)
                {
                    selectableEncryptionVisibility = value;
                    OnPropertyChanged(nameof(SelectableEncryptionVisibility));
                }
            }
        }

        /// <summary>
        /// Tooltip for the selectable encryption button.
        /// </summary>
        public string SelectableEncryptionToolTip
        {
            get => selectableEncryptionToolTip;
            private set
            {
                if (selectableEncryptionToolTip != value)
                {
                    selectableEncryptionToolTip = value;
                    OnPropertyChanged(nameof(SelectableEncryptionToolTip));
                }
            }
        }

        /// <summary>
        /// Background color for the selectable encryption button.
        /// </summary>
        public Brush SelectableEncryptionBackground
        {
            get => selectableEncryptionBackground;
            private set
            {
                if (selectableEncryptionBackground != value)
                {
                    selectableEncryptionBackground = value;
                    OnPropertyChanged(nameof(SelectableEncryptionBackground));
                }
            }
        }

        /// <summary>
        /// Shows the stroke through the ring on the selectable encryption button while transmit is secure.
        /// </summary>
        public Visibility SelectableEncryptionStrokeVisibility
        {
            get => selectableEncryptionStrokeVisibility;
            private set
            {
                if (selectableEncryptionStrokeVisibility != value)
                {
                    selectableEncryptionStrokeVisibility = value;
                    OnPropertyChanged(nameof(SelectableEncryptionStrokeVisibility));
                }
            }
        }

        /// <summary>
        /// Visibility for the encryption key icon.
        /// </summary>
        public Visibility KeyIndicatorVisibility
        {
            get => keyIndicatorVisibility;
            private set
            {
                if (keyIndicatorVisibility != value)
                {
                    keyIndicatorVisibility = value;
                    OnPropertyChanged(nameof(KeyIndicatorVisibility));
                }
            }
        }

        /// <summary>
        /// Tooltip for the card's name and last ID.
        /// </summary>
        public string CardToolTip
        {
            get => cardToolTip;
            private set => SetCardProperty(ref cardToolTip, value);
        }

        /// <summary>
        /// Opacity of the encryption key icon, which is dim while the card transmits clear.
        /// </summary>
        public double KeyIndicatorOpacity
        {
            get => keyIndicatorOpacity;
            private set => SetCardProperty(ref keyIndicatorOpacity, value);
        }

        /// <summary>
        /// Visibility for the icon of a call that is heard.
        /// </summary>
        public Visibility SpeakerIndicatorVisibility
        {
            get => speakerIndicatorVisibility;
            private set => SetCardProperty(ref speakerIndicatorVisibility, value);
        }

        /// <summary>
        /// Visibility for the encrypted call icon.
        /// </summary>
        public Visibility LockIndicatorVisibility
        {
            get => lockIndicatorVisibility;
            private set => SetCardProperty(ref lockIndicatorVisibility, value);
        }

        /// <summary>
        /// Visibility for the line through the encrypted call icon.
        /// </summary>
        public Visibility LockIndicatorStrokeVisibility
        {
            get => lockIndicatorStrokeVisibility;
            private set => SetCardProperty(ref lockIndicatorStrokeVisibility, value);
        }

        /// <summary>
        /// Color of the encrypted call icon.
        /// </summary>
        public Brush LockIndicatorBrush
        {
            get => lockIndicatorBrush;
            private set => SetCardProperty(ref lockIndicatorBrush, value);
        }

        /// <summary>
        /// Tooltip for the encrypted call icon.
        /// </summary>
        public string LockIndicatorToolTip
        {
            get => lockIndicatorToolTip;
            private set => SetCardProperty(ref lockIndicatorToolTip, value);
        }

        private void SetCardProperty<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
                return;
            field = value;
            OnPropertyChanged(name);
        }

        /// <summary>
        /// Tooltip for the encryption key icon.
        /// </summary>
        public string KeyIndicatorToolTip
        {
            get => keyIndicatorToolTip;
            private set
            {
                if (keyIndicatorToolTip != value)
                {
                    keyIndicatorToolTip = value;
                    OnPropertyChanged(nameof(KeyIndicatorToolTip));
                }
            }
        }

        /// <summary>
        /// Color of the encryption key icon.
        /// </summary>
        public Brush KeyIndicatorBrush
        {
            get => keyIndicatorBrush;
            private set
            {
                if (keyIndicatorBrush != value)
                {
                    keyIndicatorBrush = value;
                    OnPropertyChanged(nameof(KeyIndicatorBrush));
                }
            }
        }

        /// <summary>
        /// Visibility for the disconnected/unhealthy FNE badge.
        /// </summary>
        public Visibility FneConnectionWarningVisibility
        {
            get => fneConnectionWarningVisibility;
            private set
            {
                if (fneConnectionWarningVisibility != value)
                {
                    fneConnectionWarningVisibility = value;
                    OnPropertyChanged(nameof(FneConnectionWarningVisibility));
                    UpdateCardText();
                }
            }
        }

        /// <summary>
        /// Tooltip for the disconnected/unhealthy FNE badge.
        /// </summary>
        public string FneConnectionWarningToolTip
        {
            get => fneConnectionWarningToolTip;
            private set
            {
                if (fneConnectionWarningToolTip != value)
                {
                    fneConnectionWarningToolTip = value;
                    OnPropertyChanged(nameof(FneConnectionWarningToolTip));
                }
            }
        }

        /// <summary>
        /// Current volume for this channel.
        /// </summary>
        public double Volume
        {
            get => volume;
            set
            {
                double gain = VolumeTaper.Normalize(value);
                if (Math.Abs(volume - gain) > 0.000001)
                {
                    volume = gain;
                    OnVolumeChanged();
                    audioManager.SetTalkgroupVolume(AudioOutputKey, (float)gain);
                    SettingsManager.Instance?.UpdateChannelVolume(ChannelSettingsKey, gain);
                }
            }
        }

        /// <summary>
        /// Volume slider position from 0 to 1.
        /// </summary>
        public double VolumePosition
        {
            get => VolumeTaper.ToPosition(volume);
            set => Volume = VolumeTaper.ToGain(value);
        }

        /// <summary>
        /// Current volume in decibels.
        /// </summary>
        public string VolumeToolTip => $"Channel volume: {VolumeTaper.Describe(volume)}";

        private void OnVolumeChanged()
        {
            OnPropertyChanged(nameof(Volume));
            OnPropertyChanged(nameof(VolumePosition));
            OnPropertyChanged(nameof(VolumeToolTip));
        }

        /// <summary>
        /// Initializes the channel volume without immediately touching the audio stream.
        /// </summary>
        public void SetInitialVolume(double value)
        {
            volume = VolumeTaper.Normalize(value);
            OnVolumeChanged();
        }

        /// <summary>
        /// Applies the current channel volume to the backing audio stream/provider.
        /// </summary>
        public void ApplyCurrentVolume()
        {
            audioManager.SetTalkgroupVolume(AudioOutputKey, (float)volume);
        }

        /// <summary>
        /// 
        /// </summary>
        public double VolumeMeterLevel
        { 
            set
            {
                OnPropertyChanged(nameof(VolumeMeterLevel));
                Dispatcher.Invoke(() =>
                {
                    VolumeMeter.ViewModel.Level = value;
                    VolumeMeter.Visibility = CardSize != ResourceCardSize.Small && VolumeMeter.ViewModel.Level > VOLUME_METER_VISIBLE_THRESHOLD
                        ? Visibility.Visible
                        : Visibility.Collapsed;
                });
            }
        }

        /// <summary>
        /// Stream being transmitted from this card, or 0. Starting one fixes its encryption.
        /// </summary>
        public uint TxStreamId
        {
            get => txStreamId;
            internal set
            {
                // Before the stream is visible to an encoder on another thread.
                if (value != 0 && value != txStreamId)
                    IsTxStreamEncrypted = IsTxEncrypted;
                txStreamId = value;
            }
        }

        /// <summary>
        /// Whether the stream was started with encryption on. Unlike <see cref="IsTxEncrypted"/>, it cannot change before the
        /// next stream.
        /// </summary>
        internal bool IsTxStreamEncrypted { get; private set; }

        /// <summary>
        /// Stream owned by automatic patch forwarding, separate from operator/group PTT.
        /// </summary>
        internal uint PatchForwardStreamId { get; set; }

        /// <summary>
        /// 
        /// </summary>
        public uint PeerId { get; set; }
        /// <summary>
        /// 
        /// </summary>
        public uint RxStreamId { get; set; }

        /// <summary>
        /// Exact history rows belonging to the current received call.
        /// </summary>
        internal ReceivedCallHistory RxHistory { get; set; }

        /// <summary>
        /// The patched call being sent out here, or null.
        /// </summary>
        internal PatchForwardCall PatchForward { get; set; }
        internal ReceiveCallState RxCall { get; } = new ReceiveCallState();

        /*
        ** Methods
        */

        /// <summary>
        /// Static initialize for the <see cref="ChannelBox" class. />
        /// </summary>
        static ChannelBox()
        {
            ChannelIdx = 0;

            GRAY_GRADIENT = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0),
                EndPoint = new Point(0.5, 1)
            };

            GRAY_GRADIENT.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F0F0F0F0"), 0.485));
            GRAY_GRADIENT.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F0C2C2C2"), 0.517));

            DARK_GRAY_GRADIENT = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0),
                EndPoint = new Point(0.5, 1)
            };

            DARK_GRAY_GRADIENT.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F0979797"), 0.535));
            DARK_GRAY_GRADIENT.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F0686767"), 0.567));

            BLUE_GRADIENT = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0),
                EndPoint = new Point(0.5, 1)
            };

            BLUE_GRADIENT.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F0150189"), 0.535));
            BLUE_GRADIENT.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F00B004B"), 0.567));

            RED_GRADIENT = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0),
                EndPoint = new Point(0.5, 1)
            };

            RED_GRADIENT.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F0FF0000"), 0.535));
            RED_GRADIENT.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F0C60000"), 0.567));

            GREEN_GRADIENT = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0),
                EndPoint = new Point(0.5, 1)
            };

            GREEN_GRADIENT.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F000AF00"), 0.535));
            GREEN_GRADIENT.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F0008E00"), 0.567));

            ORANGE_GRADIENT = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0),
                EndPoint = new Point(0.5, 1)
            };

            ORANGE_GRADIENT.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F0FFAF00"), 0.535));
            ORANGE_GRADIENT.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F0C68700"), 0.567));

            BORDER_DEFAULT = new Border
            {
                BorderBrush = new SolidColorBrush(Colors.LightGray),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8)
            };
            
            BORDER_GREEN = new Border
            {
                BorderBrush = new SolidColorBrush(Colors.Green),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8)
            };
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ChannelBox"/> class.
        /// </summary>
        /// <param name="selectedChannelsManager"></param>
        /// <param name="audioManager"></param>
        /// <param name="channel"></param>
        /// <param name="pttToggleMode"></param>
        public ChannelBox(SelectedChannelsManager selectedChannelsManager, AudioManager audioManager, Codeplug.Channel channel, bool pttToggleMode = false)
            : this(selectedChannelsManager, audioManager,
                  (channel ?? throw new ArgumentNullException(nameof(channel))).Name, channel.System, channel.Tgid, pttToggleMode, channel)
        {
        }

        /// <summary>
        /// Initializes the local playback card without a network channel binding.
        /// </summary>
        /// <param name="selectedChannelsManager"></param>
        /// <param name="audioManager"></param>
        public ChannelBox(SelectedChannelsManager selectedChannelsManager, AudioManager audioManager)
            : this(selectedChannelsManager, audioManager, MainWindow.PLAYBACKCHNAME, MainWindow.PLAYBACKSYS, MainWindow.PLAYBACKTG, false, null)
        {
        }

        private ChannelBox(SelectedChannelsManager selectedChannelsManager, AudioManager audioManager, string channelName, string systemName, string dstId, bool pttToggleMode, Codeplug.Channel channel)
        {
            ConfiguredChannel = channel;
            InitializeComponent();
            isEnabledForTransmit = IsEnabled;
            IsEnabledChanged += (_, e) => isEnabledForTransmit = (bool)e.NewValue;

            this.InternalID = ChannelIdx;
            ChannelIdx++;

            DataContext = this;

            this.selectedChannelsManager = selectedChannelsManager;
            this.audioManager = audioManager;

            flashingBackgroundManager = new FlashingBackgroundManager(this);

            ChannelName = channelName;
            ChannelMode = "P25";
            DstId = dstId;
            AudioOutputKey = ResourceIdentity.Build(systemName, dstId);
            SystemName = $"System: {systemName}";
            LastSrcId = $"Last ID: {LastSrcId}";
            // Text widths are only final once the card has the window's fonts.
            Loaded += (_, _) => UpdateCardText();

            algId = P25Defines.P25_ALGO_UNENCRYPT;
            kId = 0;
            FneUtils.Memset(mi, 0, P25Defines.P25_MI_LENGTH);

            VolumeMeter.ViewModel = new VuMeterViewModel();
            VolumeMeter.ViewModel.Level = 0;
            VolumeMeter.Visibility = Visibility.Collapsed;

            UpdateBackground();

            MouseLeftButtonDown += ChannelBox_MouseLeftButtonDown;

            PttButton.PreviewMouseLeftButtonDown += PttButton_MouseLeftButtonDown;
            PttButton.PreviewMouseLeftButtonUp += PttButton_MouseLeftButtonUp;
            PttButton.MouseRightButtonDown += PttButton_MouseRightButtonDown;

            this.pttToggleMode = pttToggleMode;

            PttButton.Background = GRAY_GRADIENT;
            PageSelectButton.Background = GRAY_GRADIENT;
            ChannelMarkerBtn.Background = GRAY_GRADIENT;
            ChannelCallHistoryBtn.Background = GRAY_GRADIENT;

            ApplyCardSizeLayout();
            DisableControls();

            if (IsLocalPlayback)
            {
                PttButton.IsEnabled = false;

                PageSelectButton.IsEnabled = false;
                PageSelectButton.Visibility = Visibility.Hidden;
                ChannelMarkerBtn.IsEnabled = false;
                ChannelMarkerBtn.Visibility = Visibility.Hidden;
                ChannelCallHistoryBtn.IsEnabled = false;
                ChannelCallHistoryBtn.Visibility = Visibility.Hidden;
            }

            // initialize external AMBE vocoder
            string path = Assembly.GetExecutingAssembly().Location;

            // if the assembly executing directory contains the external DVSI USB-3000 interface DLL
            // setup the external vocoder code
            if (File.Exists(Path.Combine(Path.GetDirectoryName(path), "AMBE.DLL")))
            {
                ExternalVocoderEnabled = true;
                ExtFullRateVocoder = new AmbeVocoder();
                try { ExtHalfRateVocoder = new AmbeVocoder(false); }
                catch
                {
                    ExtFullRateVocoder.Dispose();
                    throw;
                }
            }
        }

        /// <summary>
        /// Helper to enable controls.
        /// </summary>
        private void EnableControls()
        {
            PttButton.IsEnabled = !IsRxOnly && !forceHidePttButton;
            PageSelectButton.IsEnabled = !IsRxOnly && CardSize != ResourceCardSize.Small;
            ChannelMarkerBtn.IsEnabled = !IsRxOnly && CardSize != ResourceCardSize.Small;
            ChannelCallHistoryBtn.IsEnabled = CardSize != ResourceCardSize.Small;
            SelectableEncryptionButton.IsEnabled = true;

            VolumeSlider.IsEnabled = true;
        }

        /// <summary>
        /// Helper to disable controls.
        /// </summary>
        private void DisableControls()
        {
            PttButton.IsEnabled = false;
            PageSelectButton.IsEnabled = false;
            ChannelMarkerBtn.IsEnabled = false;
            ChannelCallHistoryBtn.IsEnabled = false;
            SelectableEncryptionButton.IsEnabled = false;

            VolumeSlider.IsEnabled = false;
        }

        /// <summary>
        /// Helper to hide the PTT button.
        /// </summary>
        public void HidePTTButton()
        {
            forceHidePttButton = true;
            PttButton.IsEnabled = false;
            PttButton.Visibility = Visibility.Hidden;
        }

        /// <summary>
        /// Parses a codeplug card_size value.
        /// </summary>
        /// <param name="value"></param>
        /// <returns></returns>
        public static ResourceCardSize ParseCardSize(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return ResourceCardSize.Normal;

            return value.Trim().ToLowerInvariant() switch
            {
                "small" => ResourceCardSize.Small,
                "large" => ResourceCardSize.Large,
                _ => ResourceCardSize.Normal
            };
        }

        /// <summary>
        /// Applies fixed size modes without changing channel behavior.
        /// </summary>
        private void ApplyCardSizeLayout()
        {
            if (CardGrid == null)
                return;

            switch (CardSize)
            {
                case ResourceCardSize.Small:
                    ApplySmallCardLayout();
                    break;
                case ResourceCardSize.Large:
                    ApplyLargeCardLayout();
                    break;
                default:
                    ApplyNormalCardLayout();
                    break;
            }

            ApplyRxOnlyVisualState();
            if (CardSize == ResourceCardSize.Small)
                VolumeMeter.Visibility = Visibility.Collapsed;
            UpdateDefaultVolumeMarker();
            UpdateBackground();
        }

        private void ApplyNormalCardLayout()
        {
            Width = NORMAL_CARD_WIDTH;
            Height = IsLocalPlayback ? PLAYBACK_CARD_HEIGHT : NORMAL_CARD_HEIGHT;
            LeftColumn.Width = new GridLength(58);
            RightColumn.Width = new GridLength(30);
            TopSpacerRow.Height = new GridLength(2, GridUnitType.Star);
            InfoRow.Height = new GridLength(51, GridUnitType.Star);
            ControlsRow.Height = new GridLength(32.25);
            BottomSpacerRow.Height = new GridLength(7.75);

            // Clear of the border.
            VolumeMeter.Width = 252;
            VolumeMeter.Height = 10;
            VolumeMeter.Margin = new Thickness(0, 1, 0, 0);

            InfoPanel.Width = 147;
            InfoPanel.Margin = new Thickness(4, 5, 0, 4);
            SetInfoFontSizes(12, 10);

            PatchMemberIcon.Width = 28;
            PatchMemberIcon.Height = 28;
            PatchMemberIcon.Margin = new Thickness(0, 6, 6, 0);

            PttButton.Width = 42;
            PttButton.Height = 42;
            PttButton.Margin = new Thickness(0, 9, 0, 0);
            pttImageSize = new System.Windows.Size(39, 40);

            Grid.SetColumn(VolumeSliderBackground, 0);
            Grid.SetColumnSpan(VolumeSliderBackground, 2);
            VolumeSliderBackground.HorizontalAlignment = HorizontalAlignment.Left;
            VolumeSliderBackground.Height = 40;
            VolumeSliderBackground.Margin = new Thickness(6, -4, 0, 0);
            Grid.SetColumn(VolumeSlider, 0);
            Grid.SetColumnSpan(VolumeSlider, 2);
            VolumeSlider.Height = 21;
            if (IsLocalPlayback)
            {
                InfoPanel.Margin = new Thickness(4, 1, 0, 0);
                VolumeSliderBackground.Height = 32;
                VolumeSliderBackground.Margin = new Thickness(6, 0, 0, 0);
            }

            SetButtonSize(PageSelectButton, 38, 40, 32, 32);
            SetButtonSize(ChannelMarkerBtn, 38, 40, 32, 32);
            SetButtonSize(SelectableEncryptionButton, 38, 40, 32, 32);
            SetButtonSize(ChannelCallHistoryBtn, 38, 40, 32, 32);
            ChannelMarkerBtn.Margin = new Thickness(5, 0, 0, 0);
            SelectableEncryptionButton.Margin = new Thickness(5, 0, 0, 0);
            ChannelCallHistoryBtn.Margin = new Thickness(5, 0, 0, 0);
        }

        private void ApplySmallCardLayout()
        {
            Width = SMALL_CARD_WIDTH;
            Height = SMALL_CARD_HEIGHT;
            LeftColumn.Width = new GridLength(42);
            RightColumn.Width = new GridLength(24);
            TopSpacerRow.Height = new GridLength(0);
            InfoRow.Height = new GridLength(46);
            ControlsRow.Height = new GridLength(18);
            BottomSpacerRow.Height = new GridLength(0);

            // The name gets the whole first line; everything else sits beside the PTT button below it.
            Grid.SetColumn(InfoPanel, 0);
            Grid.SetColumnSpan(InfoPanel, 3);
            InfoPanel.Width = 142;
            InfoPanel.Margin = new Thickness(4, 1, 0, 0);
            SetInfoFontSizes(12, 11);

            PatchMemberIcon.Width = 17;
            PatchMemberIcon.Height = 17;
            PatchMemberIcon.Margin = new Thickness(0, 2, 5, 0);

            PttButton.Width = 34;
            PttButton.Height = 40;
            PttButton.Margin = new Thickness(0, 20, 0, 0);
            Grid.SetRowSpan(PttButton, 3);
            pttImageSize = new System.Windows.Size(30, 34);

            Grid.SetColumn(VolumeSliderBackground, 0);
            Grid.SetColumnSpan(VolumeSliderBackground, 3);
            VolumeSliderBackground.Visibility = Visibility.Collapsed;
            VolumeSliderBackground.Width = 0;
            VolumeSliderBackground.Height = 0;
            VolumeSliderBackground.Margin = new Thickness(0);
            Grid.SetColumn(VolumeSlider, 0);
            Grid.SetColumnSpan(VolumeSlider, 3);
            VolumeSlider.Height = 16;
        }

        private void ApplyLargeCardLayout()
        {
            Width = LARGE_CARD_WIDTH;
            Height = LARGE_CARD_HEIGHT;
            LeftColumn.Width = new GridLength(78);
            RightColumn.Width = new GridLength(44);
            TopSpacerRow.Height = new GridLength(3, GridUnitType.Star);
            InfoRow.Height = new GridLength(70, GridUnitType.Star);
            ControlsRow.Height = new GridLength(46);
            BottomSpacerRow.Height = new GridLength(8);

            VolumeMeter.Width = 364;
            VolumeMeter.Height = 10;
            VolumeMeter.Margin = new Thickness(0, 2, 0, 0);

            InfoPanel.Width = 210;
            InfoPanel.Margin = new Thickness(8, 8, 0, 6);
            SetInfoFontSizes(16, 12);

            PatchMemberIcon.Width = 38;
            PatchMemberIcon.Height = 38;
            PatchMemberIcon.Margin = new Thickness(0, 9, 8, 0);

            PttButton.Width = 60;
            PttButton.Height = 60;
            PttButton.Margin = new Thickness(0, 12, 0, 0);
            pttImageSize = new System.Windows.Size(56, 58);

            Grid.SetColumn(VolumeSliderBackground, 0);
            Grid.SetColumnSpan(VolumeSliderBackground, 2);
            VolumeSliderBackground.HorizontalAlignment = HorizontalAlignment.Left;
            VolumeSliderBackground.Height = 54;
            VolumeSliderBackground.Margin = new Thickness(10, -6, 0, 0);
            Grid.SetColumn(VolumeSlider, 0);
            Grid.SetColumnSpan(VolumeSlider, 2);
            VolumeSlider.Height = 30;

            SetButtonSize(PageSelectButton, 58, 54, 46, 46);
            SetButtonSize(ChannelMarkerBtn, 58, 54, 46, 46);
            SetButtonSize(SelectableEncryptionButton, 58, 54, 46, 46);
            SetButtonSize(ChannelCallHistoryBtn, 58, 54, 46, 46);
            ChannelMarkerBtn.Margin = new Thickness(6, 0, 0, 0);
            SelectableEncryptionButton.Margin = new Thickness(6, 0, 0, 0);
            ChannelCallHistoryBtn.Margin = new Thickness(6, 0, 0, 0);
        }

        private void SetInfoFontSizes(double channelFontSize, double metadataFontSize)
        {
            ChannelTextBlock.FontSize = channelFontSize;
            LastSrcIdTextBlock.FontSize = metadataFontSize;
            SystemTextBlock.FontSize = metadataFontSize;
            TarTextBlock.FontSize = metadataFontSize;
            InactiveTextBlock.FontSize = metadataFontSize;
            EmergencyTextBlock.FontSize = metadataFontSize;
            FneConnectionWarningTextBlock.FontSize = metadataFontSize;
            KeyIndicator.Width = channelFontSize * 0.7;
            KeyIndicator.Height = channelFontSize * 1.05;
            SpeakerIndicator.Width = SpeakerIndicator.Height = channelFontSize * 1.2;
            LockIndicator.Width = channelFontSize;
            LockIndicator.Height = channelFontSize * 1.1;
        }

        private static void SetButtonSize(Button button, double width, double height, double imageWidth, double imageHeight)
        {
            button.Width = width;
            button.Height = height;
            SetButtonImageSize(button, imageWidth, imageHeight);
        }

        private static void SetButtonImageSize(Button button, double imageWidth, double imageHeight)
        {
            if (button.Content is Viewbox drawing)
            {
                drawing.Width = imageWidth;
                drawing.Height = imageHeight;
            }
            else if (button.Content is Image image)
            {
                image.Width = imageWidth;
                image.Height = imageHeight;
                image.Stretch = Stretch.Uniform;
                image.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
                image.VerticalAlignment = VerticalAlignment.Center;
                image.SnapsToDevicePixels = true;
                image.Margin = new Thickness(0);
            }
        }

        /// <summary>
        /// Applies receive-only UI restrictions to transmit-only controls.
        /// </summary>
        private void ApplyRxOnlyVisualState()
        {
            if (PttButton == null || PageSelectButton == null || ChannelMarkerBtn == null)
                return;

            bool smallCard = CardSize == ResourceCardSize.Small;
            if (smallCard)
            {
                // A receive-only card has no PTT button to leave room for.
                double indent = IsRxOnly || forceHidePttButton ? 0 : 38;
                IdLine.Margin = new Thickness(indent, 4, 0, 0);
                VolumeSlider.Margin = new Thickness(indent + 2, -2, 6, 0);
            }
            else
            {
                // The encryption button takes its place from the volume slider, unless hidden buttons already left room.
                bool large = CardSize == ResourceCardSize.Large;
                double taken = !IsEncryptionSelectable || IsRxOnly ? 0 : large ? 64 : 43;
                VolumeSliderBackground.Width = (large ? 166 : 116) - taken;
                VolumeSlider.Margin = new Thickness(large ? 20 : 12, 0, (large ? 158 : 112) + taken, 0);
                IdLine.Margin = new Thickness(0);
                BottomButtonsPanel.Margin = new Thickness((large ? 104 : 70) - taken, large ? -10 : -8, -2, 0);
            }
            Visibility pttVisibility = (IsRxOnly || forceHidePttButton) ? Visibility.Collapsed : Visibility.Visible;
            Visibility txControlVisibility = (IsRxOnly || smallCard) ? Visibility.Collapsed : Visibility.Visible;
            Visibility secondaryButtonVisibility = smallCard ? Visibility.Collapsed : Visibility.Visible;

            PttButton.Visibility = pttVisibility;
            PageSelectButton.Visibility = txControlVisibility;
            ChannelMarkerBtn.Visibility = txControlVisibility;
            ChannelCallHistoryBtn.Visibility = secondaryButtonVisibility;
            BottomButtonsPanel.Visibility = secondaryButtonVisibility;
            VolumeSliderBackground.Visibility = smallCard ? Visibility.Collapsed : Visibility.Visible;
            VolumeSlider.Visibility = Visibility.Visible;
            UpdateCardText();

            if (IsRxOnly)
            {
                CancelPendingPttRelease();
                PttState = false;
                PageState = false;
                HoldState = false;
                PttButton.IsEnabled = false;
                PageSelectButton.IsEnabled = false;
                ChannelMarkerBtn.IsEnabled = false;
                UpdatePttKeyLabels();
                PageSelectButton.ToolTip = "RX-only resource";
                ChannelMarkerBtn.ToolTip = "RX-only resource";
                return;
            }

            UpdatePttKeyLabels();
            PageSelectButton.ToolTip = "Select for Alert Tone";
            ChannelMarkerBtn.ToolTip = "Transmit Channel Marker";
            if (IsSelected)
                EnableControls();
        }

        /// <summary>
        /// 
        /// </summary>
        private void UpdatePTTColor()
        {
            TransmitStateChanged?.Invoke();
            bool keyed = IsOperatorTransmitting || PatchForwardingTxState || TransmitsOnOtherCard;
            if (keyed)
            {
                if (IsTxEncrypted)
                    PttButton.Background = ORANGE_GRADIENT;
                else
                    PttButton.Background = RED_GRADIENT;
            }
            else
                PttButton.Background = GRAY_GRADIENT;
            if (patchPttPath != null)
                patchPttPath.Fill = keyed ? Brushes.White : PTT_ICON_IDLE;
        }

        /// <summary>
        /// 
        /// </summary>
        private void UpdatePageColor()
        {
            if (PageState)
                PageSelectButton.Background = ORANGE_GRADIENT;
            else
                PageSelectButton.Background = GRAY_GRADIENT;
        }

        /// <summary>
        /// 
        /// </summary>
        private void UpdateHoldColor()
        {
            if (HoldState)
                ChannelMarkerBtn.Background = ORANGE_GRADIENT;
            else
                ChannelMarkerBtn.Background = GRAY_GRADIENT;
        }

        /// <summary>
        /// Updates the selectable encryption button.
        /// </summary>
        private void UpdateSelectableEncryptionIndicator()
        {
            Dispatcher.Invoke(() =>
            {
                SelectableEncryptionVisibility = IsEncryptionSelectable ? Visibility.Visible : Visibility.Collapsed;
                SelectableEncryptionStrokeVisibility = IsTxEncrypted ? Visibility.Visible : Visibility.Collapsed;
                SelectableEncryptionBackground = IsTxEncrypted ? ORANGE_GRADIENT : GRAY_GRADIENT;
                string kind = string.Equals(ChannelMode, "ANALOG", StringComparison.OrdinalIgnoreCase) ? "Voice inversion" : "Encryption";
                SelectableEncryptionToolTip = $"{kind}: {(IsTxEncrypted ? "On" : "Off")}";
            });
        }

        /// <summary>
        /// Updates the key icon: green when the transmit key is loaded, red when it is missing, and dim while the card
        /// transmits clear.
        /// </summary>
        public void RefreshEncryptionState()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(RefreshEncryptionState));
                return;
            }

            if (ConfiguredChannel?.HasEncryptionConfig() != true)
            {
                KeyIndicatorVisibility = Visibility.Collapsed;
                UpdateCallIndicators();
                return;
            }

            UpdateCallIndicators();
            bool loaded = HasLoadedTransmitKey();
            string key = $"{ConfiguredChannel.Algo?.Trim().ToUpperInvariant()} key {ConfiguredChannel.GetKeyId():X}";
            KeyIndicatorVisibility = Visibility.Visible;
            KeyIndicatorBrush = !IsTxEncrypted ? CardColors.KeyIdle : loaded ? CardColors.KeyLoaded : CardColors.KeyMissing;
            KeyIndicatorOpacity = IsTxEncrypted ? 1.0 : 0.4;
            KeyIndicatorToolTip = !loaded ? $"{key} missing" : IsTxEncrypted ? $"{key} loaded" : $"{key}: receive only";
        }

        /// <summary>
        /// Shows whether the FNE lists this card's talkgroup as active.
        /// </summary>
        internal void SetTalkgroupInactive(bool inactive)
        {
            if (talkgroupInactive == inactive)
                return;
            talkgroupInactive = inactive;
            UpdateCardText();
        }

        /// <summary>
        /// Updates the icons shown beside the name during a call: a speaker while it is heard, and a lock if it is
        /// encrypted.
        /// </summary>
        private void UpdateCallIndicators()
        {
            bool locked = IsReceivingEncrypted && !IsLocalPlayback;
            bool muted = locked && IsReceiveKeyMissing?.Invoke() == true;
            string algorithm = locked ? DescribeReceiveAlgorithm?.Invoke() : null;
            SpeakerIndicatorVisibility = HasReceiveBackground && !muted ? Visibility.Visible : Visibility.Collapsed;
            LockIndicatorVisibility = locked ? Visibility.Visible : Visibility.Collapsed;
            LockIndicatorStrokeVisibility = muted ? Visibility.Visible : Visibility.Collapsed;
            LockIndicatorBrush = muted ? CardColors.LockMuted : CardColors.Lock;
            LockIndicatorToolTip = "Encrypted call" + (string.IsNullOrWhiteSpace(algorithm) ? string.Empty : $" ({algorithm})") +
                (muted ? " \u2014 no key, muted" : string.Empty);
        }

        /// <summary>
        /// Whether the card shows the green or orange of a call.
        /// </summary>
        private bool HasReceiveBackground => (IsReceiving || IsReceivingEncrypted) && !IsLocalPlayback;

        /// <summary>
        /// Updates the card's name, last ID and tags, which are arranged differently on small cards.
        /// </summary>
        private void UpdateCardText()
        {
            if (SmallTagPanel == null)
                return;
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(UpdateCardText));
                return;
            }

            bool small = CardSize == ResourceCardSize.Small;
            string last = LastSrcId ?? string.Empty;
            LastSrcIdTextBlock.Foreground = small && talkgroupInactive ? CardColors.InactiveText : CardColors.IdText;
            ChannelTextBlock.Text = small ? ChannelName : $"{ChannelName} ({ChannelMode})";
            CardToolTip = small ? $"{ChannelName} ({ChannelMode}) \u00B7 {SystemName}\n{last}" : ChannelName;
            // The icons follow the name, or on small cards sit at the end of the line, before the patch icon.
            NameLine.HorizontalAlignment = small ? System.Windows.HorizontalAlignment.Stretch : System.Windows.HorizontalAlignment.Left;
            int slot = ConfiguredChannel?.Slot ?? 0;
            SystemTextBlock.Text = string.Equals(ChannelMode, "DMR", StringComparison.OrdinalIgnoreCase) && slot > 0
                ? $"{SystemName} \u00B7 TS{slot}" : SystemName;
            NameLine.Margin = small && IndicatorIconVisibility == Visibility.Visible ? new Thickness(0, 0, 19, 0) : new Thickness(0);
            SystemLine.Visibility = small ? Visibility.Collapsed : Visibility.Visible;
            InactiveTextBlock.Visibility = talkgroupInactive && !small && !hasEmergency ? Visibility.Visible : Visibility.Collapsed;

            if (!small)
            {
                SmallTagPanel.Visibility = Visibility.Collapsed;
                LastSrcIdTextBlock.Text = last;
                return;
            }

            foreach (string prefix in new[] { "Last ID: ", "Last: " })
            {
                if (last.StartsWith(prefix, StringComparison.Ordinal))
                {
                    last = last[prefix.Length..];
                    break;
                }
            }
            LastSrcIdTextBlock.Text = talkgroupInactive ? "TG inactive" : last;
            LayoutSmallTags();
        }

        /// <summary>
        /// Fits a small card's ID line. The ID comes first: the mode, then the TAR tag, give way when it needs the room.
        /// </summary>
        private void LayoutSmallTags()
        {
            SmallTagPanel.Visibility = hasEmergency ? Visibility.Collapsed : Visibility.Visible;
            if (hasEmergency)
                return;

            System.Windows.Size unlimited = new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity);
            LastSrcIdTextBlock.Measure(unlimited);
            double room = InfoPanel.Width - IdLine.Margin.Left - LastSrcIdTextBlock.DesiredSize.Width;
            bool recording = TarIndicatorVisibility == Visibility.Visible;
            foreach ((bool tar, bool mode) in new[] { (recording, true), (recording, false), (false, false) })
            {
                SmallTarTextBlock.Visibility = tar ? Visibility.Visible : Visibility.Collapsed;
                SmallModeTextBlock.Visibility = mode ? Visibility.Visible : Visibility.Collapsed;
                SmallTagPanel.Measure(unlimited);
                if (SmallTagPanel.DesiredSize.Width <= room)
                    break;
            }
        }

        /// <summary>
        /// Shows a short message over the card for a few seconds.
        /// </summary>
        /// <param name="text">Text that fits on the card.</param>
        /// <param name="detail">Full explanation, shown on hover.</param>
        internal void ShowStatusMessage(string text, string detail = null)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(() => ShowStatusMessage(text, detail)));
                return;
            }

            StatusMessageTextBlock.Text = text;
            StatusMessageBubble.ToolTip = detail ?? text;
            StatusMessageBubble.Visibility = Visibility.Visible;
            if (statusMessageTimer == null)
            {
                statusMessageTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(STATUS_MESSAGE_MS)
                };
                statusMessageTimer.Tick += (_, _) =>
                {
                    statusMessageTimer.Stop();
                    StatusMessageBubble.Visibility = Visibility.Collapsed;
                };
            }
            statusMessageTimer.Stop();
            statusMessageTimer.Start();
        }

        /// <summary>
        /// Takes down a patched call's refusal (the messages that start with "PATCH"), and no other message. UI thread only.
        /// </summary>
        internal void ClearPatchRefusal()
        {
            if (StatusMessageBubble.Visibility != Visibility.Visible ||
                !StatusMessageTextBlock.Text.StartsWith("PATCH", StringComparison.Ordinal))
                return;
            statusMessageTimer?.Stop();
            StatusMessageBubble.Visibility = Visibility.Collapsed;
        }

        /// <summary>
        /// Shows or removes an emergency on this card.
        /// </summary>
        /// <param name="text">Text that stays on the card, or null when there is no emergency.</param>
        /// <param name="detail">Tooltip with the caller's name and the time.</param>
        /// <param name="lit">True on the red half of the flash.</param>
        internal void SetEmergency(string text, string detail, bool lit)
        {
            bool active = text != null;
            bool small = CardSize == ResourceCardSize.Small;
            EmergencyTextBlock.Text = SmallEmergencyTextBlock.Text = text ?? string.Empty;
            EmergencyTextBlock.ToolTip = SmallEmergencyBox.ToolTip = detail;
            EmergencyTextBlock.Visibility = active && !small ? Visibility.Visible : Visibility.Collapsed;
            SmallEmergencyBox.Visibility = active && small ? Visibility.Visible : Visibility.Collapsed;
            LastSrcIdTextBlock.Visibility = active && small ? Visibility.Hidden : Visibility.Visible;
            bool changed = hasEmergency != active;
            hasEmergency = active;
            UpdateCardText();

            bool isLit = active && lit;
            if (!changed && emergencyLit == isLit)
                return;
            emergencyLit = isLit;
            UpdateBackground();
        }

        /// <summary>
        /// 
        /// </summary>
        private void UpdateBackground()
        {
            if (IsLocalPlayback)
            {
                SetCardBackground(IsSelected ? RED_GRADIENT : DARK_GRAY_GRADIENT);
                return;
            }

            RefreshEncryptionState();
            UpdateCardText();
            if (emergencyLit)
            {
                SetCardBackground(RED_GRADIENT);
            }
            else if (HasReceiveBackground)
            {
                SetCardBackground(IsReceivingEncrypted ? ORANGE_GRADIENT : GREEN_GRADIENT);
            }
            else
            {
                SetCardBackground(IsSelected ? ConfiguredIdleBackground : DARK_GRAY_GRADIENT);
            }

            // Between the red flashes of an emergency the border is red, so it shows on a red card too.
            ControlBorder.BorderBrush = hasEmergency && !emergencyLit ? EMERGENCY_RED : BORDER_DEFAULT.BorderBrush;
            UpdatePttKeyLabels();
        }

        /// <summary>
        /// Names the keys that transmit on this card on its PTT button: PTT for the primary Ctrl-click selection, and the
        /// fixed shortcut. With both, PTT is at the top of the button.
        /// </summary>
        private void UpdatePttKeyLabels()
        {
            if (PttButton == null)
                return;

            bool shown = !IsRxOnly && !forceHidePttButton && !IsLocalPlayback;
            bool primary = shown && IsSelected && IsPrimary;
            bool bound = shown && fixedPttKey != null;
            SetPttKeyLabel(PttPrimaryLabel, PttPrimaryText, primary, 1, "PTT");
            SetPttKeyLabel(PttKeyLabel, PttKeyText, bound, fixedPttKey?.Slot ?? 1, PttBindingPalette.ShortKeyName(fixedPttKey?.Key ?? default));

            // The labels hang off the button's edge.
            double top = PttButton.Margin.Top;
            double bottom = top + PttButton.Height + (CardSize == ResourceCardSize.Small ? 1 : 4) - PttKeyLabel.Height;
            PttKeyLabel.Margin = new Thickness(0, bottom, 0, 0);
            PttPrimaryLabel.Margin = new Thickness(0, bound ? top : bottom, 0, 0);

            // Keep the bolt clear of them.
            double scale = primary && bound ? 0.5 : primary || bound ? 0.75 : 1;
            if (PttButton.Content is Viewbox)
                scale *= 0.76;   // the patch icon fills its square; the bolt's picture has a margin
            SetButtonImageSize(PttButton, pttImageSize.Width * scale, pttImageSize.Height * scale);
            if (PttButton.Content is FrameworkElement icon)
                icon.Margin = new Thickness(0, 0, 0, primary != bound ? 8 : 0);
            UpdatePttToolTip();
        }

        /// <summary>
        /// Shows or hides one key label in its slot color.
        /// </summary>
        private void SetPttKeyLabel(Border label, TextBlock text, bool visible, int slot, string name)
        {
            label.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (!visible)
                return;
            bool large = CardSize == ResourceCardSize.Large;
            label.Height = large ? 16 : 13;
            label.Opacity = IsSelected ? 1 : 0.45;
            label.Background = PttBindingPalette.BrushFor(slot);
            text.FontSize = large ? 11 : 9;
            text.Foreground = PttBindingPalette.NeedsDarkText(slot) ? Brushes.Black : Brushes.White;
            text.Text = name;
        }

        /// <summary>
        /// Updates the PTT button's tooltip, which gives the full names of its keys.
        /// </summary>
        private void UpdatePttToolTip()
        {
            if (IsRxOnly)
            {
                PttButton.ToolTip = "RX-only resource";
                return;
            }
            if (PttTimedOut)
            {
                PttButton.ToolTip = "PTT timed out";
                return;
            }

            string text = patchPttGroups.Count > 0 ? $"Patch PTT: {string.Join(", ", patchPttGroups)}" : "Push To Talk";
            if (IsSelected && IsPrimary)
                text += "\nPrimary for Push To Talk" + (PttBindingPalette.IsValidKey(primaryPttKey) ? $" (key: {PttBindingPalette.KeyName(primaryPttKey)})" : string.Empty);
            if (fixedPttKey != null)
                text += $"\nPTT key: {PttBindingPalette.KeyName(fixedPttKey.Key)}";
            PttButton.ToolTip = text;
        }

        /// <summary>
        /// Applies the card background, flattening gradients on small cards where the split is visually cramped.
        /// </summary>
        /// <param name="background"></param>
        private void SetCardBackground(Brush background)
        {
            if (CardSize == ResourceCardSize.Small && background is LinearGradientBrush gradient && gradient.GradientStops.Count > 0)
                ControlBorder.Background = new SolidColorBrush(gradient.GradientStops[0].Color);
            else
                ControlBorder.Background = background;

            SetVolumeMeterBg(ControlBorder.Background);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="bg"></param>
        private void SetVolumeMeterBg(Brush bg)
        {
            if (bg is LinearGradientBrush)
            {
                LinearGradientBrush gradient = bg as LinearGradientBrush;
                VolumeMeter.SetBackground(new SolidColorBrush(gradient.GradientStops[0].Color));
            }
            else
                VolumeMeter.SetBackground(bg);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="propertyName"></param>
        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        /** WPF Events */

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ChannelBox_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (SuppressSelectionToggle)
                return;

            ProcessSelectionClick(e);
        }

        /// <summary>
        /// Toggles selectable secure TX without changing channel selection.
        /// </summary>
        private void SelectableEncryptionButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;

            if (!IsEncryptionSelectable)
                return;

            if (IsEncryptionFixed)
            {
                bool analog = string.Equals(ChannelMode, "ANALOG", StringComparison.OrdinalIgnoreCase);
                ShowStatusMessage("TRANSMITTING", analog ? "Voice inversion cannot be changed while transmitting." :
                    "Encryption selection cannot be changed while transmitting.");
                return;
            }

            IsTxEncrypted = !IsTxEncrypted;
            SelectableEncryptionClicked?.Invoke(this, this);
        }

        /// <summary>
        /// Applies channel selection/primary toggle behavior for a resource click.
        /// </summary>
        /// <param name="e"></param>
        public void ProcessSelectionClick(MouseButtonEventArgs e)
        {
            if (IsSelected)
            {
                // Check if either CTRL key is down, if so toggle PRIMARY state instead of deselecting
                if (Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl))
                {
                    // If current channel is PRIMARY, clear it, otherwise set current to primary
                    if (selectedChannelsManager.PrimaryChannel == this)
                    {
                        selectedChannelsManager.ClearPrimaryChannel();
                        IsPrimary = false;
                    }
                    else
                    {
                        selectedChannelsManager.SetPrimaryChannel(this);
                        IsPrimary = true;
                    }

                    return;
                }
            }

            IsSelected = !IsSelected;

            if (IsSelected)
                selectedChannelsManager.AddSelectedChannel(this);
            else
                selectedChannelsManager.RemoveSelectedChannel(this);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="pttState"></param>
        public void TriggerPTTState(bool pttState)
        {
            SetPttInput(legacyPttInput, pttState);
        }

        private void ApplyPttState(bool pttState)
        {
            if (pttState)
            {
                CancelPendingPttRelease();
                if (PttState)
                    return;
            }

            if (pttState && IsTxEncrypted && !HasLoadedTransmitKey())
            {
                string message = $"{ChannelName} {ERR_NO_LOADED_ENC_KEY}.";
                if (ShowTransmitError != null)
                    ShowTransmitError("NO KEY", message);
                else
                    ShowStatusMessage("NO KEY", message);
                PttState = false;
                return;
            }

            if (pttState)
            {
                PttState = true;
                PTTButtonClicked?.Invoke(null, this);
                return;
            }

            if (!PttState)
                return;

            BeginPttReleaseTail(() =>
            {
                PttState = false;
                PTTButtonClicked?.Invoke(null, this);
            });
        }

        /// <summary>
        /// Updates the top-right indicator icon based on current state.
        /// </summary>
        /// <remarks>
        /// Multi-select membership takes priority. Otherwise, in order: an enabled patch group on this console shows
        /// the patch enabled icon; an active patch reported by another console through the FNE patch status registry
        /// shows the remote patch icon; patch groups on this console that are all disabled show the patch disabled
        /// icon; with no patches anywhere the icon is hidden. In one-way patches the enabled icon is an arrow: up when this
        /// resource only feeds its enabled patches, down when it only receives from them.
        /// </remarks>
        private void UpdateIndicatorIcon()
        {
            Dispatcher.Invoke(() =>
            {
                if (IsMultiSelectMember)
                {
                    IndicatorIconSource = "/dvmconsole;component/Assets/msel_inactive.png";
                    IndicatorIconToolTip = "Member of the current multi-select group";
                    IndicatorIconVisibility = Visibility.Visible;
                }
                else if (IsPatchGroupActive || IsPatchedRemotely || IsPatchGroupMember)
                {
                    string defaultToolTip;
                    if (IsPatchGroupActive)
                    {
                        string icon = !patchReceives ? "patch_source_on" : !patchSends ? "patch_destination_on" : "patch_edit_on";
                        IndicatorIconSource = $"/dvmconsole;component/Assets/{icon}.png";
                        defaultToolTip = "Member of one or more enabled patch groups";
                    }
                    else if (IsPatchedRemotely)
                    {
                        IndicatorIconSource = "/dvmconsole;component/Assets/patch_remote_on.png";
                        defaultToolTip = "Patched by another console";
                    }
                    else
                    {
                        IndicatorIconSource = "/dvmconsole;component/Assets/patch_edit_off.png";
                        defaultToolTip = "Member of one or more patch groups";
                    }

                    IndicatorIconToolTip = !string.IsNullOrWhiteSpace(patchIndicatorToolTip) ? patchIndicatorToolTip : defaultToolTip;
                    IndicatorIconVisibility = Visibility.Visible;
                }
                else
                {
                    IndicatorIconVisibility = Visibility.Collapsed;
                }
            });
        }

        /// <summary>
        /// Sets the patch membership indicator state for this resource.
        /// </summary>
        /// <param name="isMember">Member of at least one patch group on this console.</param>
        /// <param name="isActive">Member of at least one enabled patch group on this console that can forward.</param>
        /// <param name="toolTip">Patch details to show on hover, or null for the default text.</param>
        /// <param name="isPatchedRemotely">Another console reports an active patch containing this resource.</param>
        /// <param name="sends">At least one of the enabled patches forwards calls heard on this resource.</param>
        /// <param name="receives">At least one of the enabled patches forwards other members' calls to this resource.</param>
        public void SetPatchMembershipIndicator(bool isMember, bool isActive = false, string toolTip = null, bool isPatchedRemotely = false,
            bool sends = true, bool receives = true)
        {
            patchSends = sends;
            patchReceives = receives;
            IsPatchGroupMember = isMember;
            IsPatchGroupActive = isMember && isActive;
            IsPatchedRemotely = isPatchedRemotely;
            patchIndicatorToolTip = toolTip;
            UpdateIndicatorIcon();
        }

        /// <summary>
        /// Sets the multi-select indicator state for this resource.
        /// </summary>
        /// <param name="isMember"></param>
        public void SetMultiSelectIndicator(bool isMember)
        {
            IsMultiSelectMember = isMember;
            UpdateIndicatorIcon();
        }

        /// <summary>
        /// Sets the TAR recording badge visibility for this resource.
        /// </summary>
        public void SetTarRecordingIndicator(bool isEnabled)
        {
            TarIndicatorVisibility = isEnabled ? Visibility.Visible : Visibility.Collapsed;
            TarIndicatorToolTip = isEnabled
                ? "TAR recording enabled for this channel"
                : "TAR recording disabled for this channel";
        }

        /// <summary>
        /// Sets the per-resource FNE connection warning badge.
        /// </summary>
        public void SetFneConnectionWarning(bool isDisconnected)
        {
            void Apply()
            {
                FneConnectionWarningVisibility = isDisconnected ? Visibility.Visible : Visibility.Collapsed;
            }

            if (Dispatcher.CheckAccess())
                Apply();
            else
                Dispatcher.Invoke(Apply);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        public void PttButton_Click(object sender, RoutedEventArgs e)
        {
            SetMousePtt(!IsMousePttHeld);
        }

        /// <summary>
        /// Right-click latches the resource's mouse PTT in momentary mode.
        /// </summary>
        private void PttButton_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!pttToggleMode)
                PttButton_Click(sender, e);
        }

        /// <summary>
        /// Mouse and keyboard PTT requests remain independent.
        /// </summary>
        private void PttButton_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            SetMousePtt(!pttToggleMode || !IsMousePttHeld);
        }

        private void PttButton_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!pttToggleMode)
                SetMousePtt(false);
        }

        private void CancelPendingPttRelease()
        {
            pendingPttReleaseCts?.Cancel();
            pendingPttReleaseCts = null;
        }

        private async void BeginPttReleaseTail(Action releaseAction)
        {
            CancelPendingPttRelease();

            CancellationTokenSource cts = new CancellationTokenSource();
            pendingPttReleaseCts = cts;

            try
            {
                if (PttReleaseTailMs > 0)
                    await Task.Delay(PttReleaseTailMs, cts.Token);

                if (cts.IsCancellationRequested || pendingPttReleaseCts != cts)
                    return;

                releaseAction?.Invoke();
            }
            catch (TaskCanceledException)
            {
                /* stub */
            }
            finally
            {
                if (pendingPttReleaseCts == cts)
                    pendingPttReleaseCts = null;

                cts.Dispose();
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void PageSelectButton_Click(object sender, RoutedEventArgs e)
        {
            if (IsRxOnly)
                return;
            if (!IsSelected) 
                return;

            PageState = !PageState;
            PageButtonClicked?.Invoke(sender, this);
        }

        private void VolumeSlider_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            AdjustVolumeFromMouseWheel(e);
        }

        private void VolumeBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            AdjustVolumeFromMouseWheel(e);
        }

        private void AdjustVolumeFromMouseWheel(MouseWheelEventArgs e)
        {
            if (!VolumeSlider.IsEnabled)
                return;

            VolumePosition += e.Delta > 0 ? VolumeTaper.POSITION_STEP : -VolumeTaper.POSITION_STEP;
            e.Handled = true;
        }

        private void VolumeSlider_Loaded(object sender, RoutedEventArgs e)
        {
            UpdateDefaultVolumeMarker();
        }

        private void VolumeSlider_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateDefaultVolumeMarker();
        }

        private void UpdateDefaultVolumeMarker()
        {
            VolumeSlider.ApplyTemplate();

            if (VolumeSlider.Template.FindName("PART_DefaultVolumeMarker", VolumeSlider) is not FrameworkElement marker)
                return;

            double sliderWidth = VolumeSlider.ActualWidth;
            double range = VolumeSlider.Maximum - VolumeSlider.Minimum;
            if (sliderWidth <= 0 || range <= 0)
                return;

            double percent = (VolumeTaper.ToPosition(DEFAULT_VOLUME) - VolumeSlider.Minimum) / range;
            double usableWidth = Math.Max(0, sliderWidth - (VOLUME_MARKER_TRACK_PADDING * 2));
            double markerWidth = marker.Width > 0 ? marker.Width : 2.0;
            double x = VOLUME_MARKER_TRACK_PADDING + (usableWidth * percent) - (markerWidth / 2.0);
            marker.Margin = new Thickness(Math.Max(0, x), 0, 0, 0);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ChannelMarkerBtn_Click(object sender, RoutedEventArgs e)
        {
            if (IsRxOnly)
                return;
            if (!IsSelected) 
                return;

            HoldState = !HoldState;
            HoldChannelButtonClicked.Invoke(sender, this);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ChannelCallHistoryBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!IsSelected)
                return;

            ShowCallHistory?.Invoke();
        }
    } // public partial class ChannelBox : UserControl, INotifyPropertyChanged
} // namespace dvmconsole.Controls
