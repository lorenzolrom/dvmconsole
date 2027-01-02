// SPDX-License-Identifier: AGPL-3.0-only
/**
* Digital Voice Modem - Desktop Dispatch Console
* AGPLv3 Open Source. Use is subject to license terms.
* DO NOT ALTER OR REMOVE COPYRIGHT NOTICES OR THIS FILE HEADER.
*
* @package DVM / Desktop Dispatch Console
* @license AGPLv3 License (https://opensource.org/licenses/AGPL-3.0)
*
*   Copyright (C) 2024-2025 Caleb, K4PHP
*   Copyright (C) 2025 J. Dean
*   Copyright (C) 2025 Bryan Biedenkapp, N2PLL
*   Copyright (C) 2025 Steven Jennison, KD8RHO
*   Copyright (C) 2025 Lorenzo L. Romero, K2LLR
*   Copyright (C) 2026 C. Lovell, Dev_Ranger
*
*/

using System.Net.Sockets;
using System.IO;
using System.Runtime.InteropServices;
using System.Timers;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Media;

using NAudio;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NWaves.Signals;

using MaterialDesignThemes.Wpf;

using dvmconsole.Controls;

using Constants = fnecore.Constants;
using fnecore;
using fnecore.DMR;
using fnecore.P25;
using fnecore.P25.KMM;
using fnecore.P25.LC.TSBK;

using Application = System.Windows.Application;
using Cursors = System.Windows.Input.Cursors;
using MessageBox = System.Windows.MessageBox;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace dvmconsole
{
    /// <summary>
    /// Data structure representing the position of a <see cref="ChannelBox"/> widget.
    /// </summary>
    public class ChannelPosition
    {
        /*
         ** Properties
         */

        /// <summary>
        /// X
        /// </summary>
        public double X { get; set; }
        /// <summary>
        /// Y
        /// </summary>
        public double Y { get; set; }
    } // public class ChannelPosition

    /// <summary>
    /// Interaction logic for MainWindow.xaml.
    /// </summary>
    public partial class MainWindow : Window
    {
        public const double MIN_WIDTH = 875;
        public const double MIN_HEIGHT = 700;

        public const int PCM_SAMPLES_LENGTH = 320; // MBE_SAMPLES_LENGTH * 2

        public const int MAX_SYSTEM_NAME_LEN = CodeplugLoader.MAX_SYSTEM_NAME_LEN;
        public const int MAX_CHANNEL_NAME_LEN = CodeplugLoader.MAX_CHANNEL_NAME_LEN;

        private const string INVALID_SYSTEM = "INVALID SYSTEM";
        private const string INVALID_CODEPLUG_CHANNEL = "INVALID CODEPLUG CHANNEL";
        private const string ERR_INVALID_FNE_REF = "invalid FNE peer reference, this should not happen";
        private const string ERR_INVALID_CODEPLUG = "Codeplug has/may contain errors";
        private const string ERR_SKIPPING_AUDIO = "Skipping channel for audio";

        private const string PLEASE_CHECK_CODEPLUG = "Please check your codeplug for errors.";
        private const string PLEASE_RESTART_CONSOLE = "Please restart the console.";

        private const string URI_RESOURCE_PATH = "pack://application:,,,/dvmconsole;component";

        private const int ALERT_TONE_PCM_BYTES_PER_MS = 16; // 8 kHz, mono, 16-bit PCM.
        private const int ALERT_TONE_LEAD_IN_MS = 750;
        private const int ALERT_TONE_TAIL_MS = 750;
        private const int TONE_STACK_LEAD_IN_MS = 750;
        private const int TONE_STACK_TAIL_MS = 750;
        private const double ALERT_TONE_TARGET_RMS_DBFS = -18.0;
        private const double ALERT_TONE_PEAK_CEILING_DBFS = -6.0;
        private const double ALERT_TONE_MIN_RMS = 0.0001;
        private const double GENERATED_ALERT_TONE_AMPLITUDE = 1845.0 / short.MaxValue;
        private const double GENERATED_HOLD_TONE_AMPLITUDE = 0.10;
        private const double LEGACY_ALERT_TONE_FREQUENCY_HZ = 1000.0;
        private const double GENERATED_HOLD_TONE_FREQUENCY_HZ = 650.0;
        private const int GENERATED_HOLD_TONE_MS = 500;
        private static readonly TimeSpan WaveInStaleRestartThreshold = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan WaveInRestartThrottle = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan WaveInIntentionalStopGrace = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan KeyboardPttWatchdogInterval = TimeSpan.FromMilliseconds(250);

        private bool isShuttingDown = false;
        private bool shutdownComplete;
        private bool isReloadingResources;
        private bool isReadingCodeplug;
        private Task resourceReloadTask = Task.CompletedTask;
        private bool suppressSelectedResourcePersistence = false;
        private bool globalPttState = false;

        private const int GridSize = 5;

        private UIElement draggedElement;
        private Point startPoint;
        private double offsetX;
        private double offsetY;
        private bool isDragging;
        private bool isLayoutSelecting;
        private bool isLayoutGroupDrag;
        private Point channelDragStartPoint;
        private ChannelBox channelDragSource;
        private bool channelDragMoved;
        private bool channelDragSuppressSelection;
        private bool windowLoaded = false;
        private Canvas layoutSelectionCanvas;
        private System.Windows.Shapes.Rectangle layoutSelectionRectangle;
        private Point layoutSelectionStartPoint;
        private Point layoutGroupDragStartPoint;
        private readonly HashSet<UIElement> layoutSelectedElements = new HashSet<UIElement>();
        private readonly Dictionary<UIElement, System.Windows.Media.Effects.Effect> layoutSelectionOriginalEffects = new Dictionary<UIElement, System.Windows.Media.Effects.Effect>();
        private readonly Dictionary<UIElement, Point> layoutDragStartPositions = new Dictionary<UIElement, Point>();
        
        // Tab management
        private Dictionary<TabItem, ScrollViewer> tabScrollViewers = new Dictionary<TabItem, ScrollViewer>();
        private Dictionary<TabItem, Canvas> tabCanvases = new Dictionary<TabItem, Canvas>();
        private Dictionary<UIElement, TabItem> elementToTabMap = new Dictionary<UIElement, TabItem>();
        private Dictionary<TabItem, Grid> tabHeaders = new Dictionary<TabItem, Grid>();
        private Dictionary<TabItem, string> tabTextColors = new Dictionary<TabItem, string>();
        private bool noSaveSettingsOnClose = false;
        private SettingsManager settingsManager = new SettingsManager();
        private SelectedChannelsManager selectedChannelsManager;


        private ChannelBox playbackChannelBox;

        private CallHistoryWindow callHistoryWindow;
        private CallHistoryView dockedCallHistory;
        private KeyStatusWindow keyStatusWindow;
        private TabManagerWindow tabManagerWindow;
        private DebugLogWindow debugLogWindow;
        private AudioSettingsWindow audioSettingsWindow;
        private PatchGroupsWindow patchGroupsWindow;

        public static string PLAYBACKTG = "LOCPLAYBACK";
        public static string PLAYBACKSYS = "Local Playback";
        public static string PLAYBACKCHNAME = "PLAYBACK";
        private IConsoleAudioInput audioInput;
        private readonly object waveInSync = new object();
        private DateTime lastWaveInDataUtc = DateTime.MinValue;
        private DateTime lastWaveInRestartAttemptUtc = DateTime.MinValue;
        private DateTime ignoreWaveInStoppedUntilUtc = DateTime.MinValue;
        private bool waveInRecordingActive = false;
        private bool waveInRestartInProgress = false;
        private readonly AudioManager audioManager;
        private readonly TarManager tarManager;

        private readonly System.Timers.Timer channelHoldTimer;
        private bool channelHoldCycleRunning;

        private Dictionary<string, SlotStatus> systemStatuses = new Dictionary<string, SlotStatus>();
        private FneSystemManager fneSystemManager = new FneSystemManager();
        private PatchManager patchManager;
        private PatchStatusService patchStatusService;
        private readonly object patchPttSync = new object();
        private readonly Dictionary<string, PatchPttTargetSession> activePatchPttTargets = new Dictionary<string, PatchPttTargetSession>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, bool> patchGroupModes = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, bool> patchGroupEnabledStates = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> currentPatchMemberships = new Dictionary<string, List<SettingsManager.PatchTalkgroupMember>>();
        private readonly Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> activeAlertToneGroupTargets = new Dictionary<string, List<SettingsManager.PatchTalkgroupMember>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ToneTransmitGroupSession> activeToneTransmitGroups = new Dictionary<string, ToneTransmitGroupSession>(StringComparer.OrdinalIgnoreCase);
        private readonly object toneTransmitSync = new object();
        private readonly Dictionary<string, CancellationTokenSource> activeToneTransmitCancels = new Dictionary<string, CancellationTokenSource>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<CancellationTokenSource, TaskCompletionSource> toneTransmitCompletions = new();
        /// <summary>The card each tone is going out on. Guarded by <see cref="toneTransmitSync"/>.</summary>
        private readonly Dictionary<CancellationTokenSource, ChannelBox> toneTransmitCards = new();
        private readonly HashSet<PendingAlertToneSend> pendingAlertToneSends = new HashSet<PendingAlertToneSend>();
        private System.Windows.Threading.DispatcherTimer alertToneScheduleTimer;
        private bool alertToneScheduleCheckInProgress;
        /// <summary>
        /// When the last check started, if sending an announcement held up the next one.
        /// </summary>
        private DateTimeOffset? announcementsHeldUpSince;

        private bool selectAll = false;
        private const double RESOURCE_TAB_HEIGHT = 36.0;
        private const double RESOURCE_TAB_HEADER_HEIGHT = 32.0;
        private const double HIDDEN_ZONES_OVERFLOW_TAB_WIDTH = 92.0;
        private const string HIDDEN_ZONES_OVERFLOW_TAB_TAG = "__hidden_zones_overflow__";
        private KeyboardManager keyboardManager;

        private CancellationTokenSource maintainenceCancelToken = new CancellationTokenSource();
        private Task maintainenceTask = null;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        /*
        ** Properties
        */

        /// <summary>
        /// Codeplug
        /// </summary>
        public Codeplug Codeplug { get; set; }

        private sealed class PatchPttTargetSession
        {
            public string Key { get; set; } = string.Empty;
            public string GroupName { get; set; } = string.Empty;
            public string SystemName { get; set; } = string.Empty;
            public string Tgid { get; set; } = string.Empty;
            public ChannelBox Channel { get; set; }
            public Codeplug.Channel CodeplugChannel { get; set; }
            public Codeplug.System CodeplugSystem { get; set; }
            public PeerSystem Fne { get; set; }
            public uint SourceId { get; set; }
            public uint StreamId { get; set; }
        }

        private sealed class ToneTransmitTarget
        {
            public ChannelBox Channel { get; set; }
            public Codeplug.Channel CodeplugChannel { get; set; }
            public Codeplug.System CodeplugSystem { get; set; }
            public PeerSystem Fne { get; set; }
        }

        private sealed class ToneTransmitGroupSession
        {
            public string GroupName { get; set; }
            public List<SettingsManager.PatchTalkgroupMember> Members { get; set; }
            public HashSet<ChannelBox> Targets { get; set; }
            public HashSet<CancellationTokenSource> Cancels { get; } = new HashSet<CancellationTokenSource>();
        }

        private sealed class GeneratedTonePayload
        {
            public byte[] PcmData { get; set; } = Array.Empty<byte>();
            public ConsoleGpioTrigger GpioTrigger { get; init; } = ConsoleGpioTrigger.AlertToneTx;
            public ushort?[] P25ToneFrequenciesByFrame { get; set; } = Array.Empty<ushort?>();
            public bool[] SuppressP25ToneDetectionByFrame { get; set; } = Array.Empty<bool>();
            /// <summary>
            /// Captured IMBE codewords from a raw P25 tone capture, one per 20 ms PCM frame; P25 channels
            /// transmit a frame's codeword unchanged instead of encoding its PCM. A null entry, or a frame
            /// past the end, is encoded normally.
            /// </summary>
            public byte[][] P25ImbeFramesByFrame { get; set; } = Array.Empty<byte[]>();
            /// <summary>The tone button this was sent from, if any, so its next click can stop it.</summary>
            public AlertToneButtonSend ButtonSend { get; set; }
            /// <summary>Shown on each card as the tone starts on it, if any.</summary>
            public string CardMessage { get; set; }
        }

        /// <summary>
        /// An alert tone send whose file is still loading. Its targets are fixed when Send is clicked;
        /// stopping a target, or disarming the alert tone group it came from, removes it, and the send is
        /// cancelled once no targets remain. Guarded by <see cref="toneTransmitSync"/>.
        /// </summary>
        private sealed class PendingAlertToneSend
        {
            public CancellationTokenSource Cancel { get; } = new CancellationTokenSource();
            public HashSet<string> TargetKeys { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            /// <summary>The cards it will go out on. A resource's other cards share the key.</summary>
            public HashSet<ChannelBox> TargetCards { get; } = new HashSet<ChannelBox>();
            /// <summary>Tone transmit keys of the targets that are members of each armed alert tone group, by group name.</summary>
            public Dictionary<string, HashSet<string>> GroupTargetKeys { get; } = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        }

        private sealed class GeneratedToneStep
        {
            public double FrequencyHz { get; set; }
            public double? SecondaryFrequencyHz { get; set; }
            public double DurationMs { get; set; }
            public bool IsSilence { get; set; }
            public bool IsDualTone => SecondaryFrequencyHz.HasValue;

            public static GeneratedToneStep Tone(double frequencyHz, double durationMs)
            {
                return new GeneratedToneStep
                {
                    FrequencyHz = frequencyHz,
                    DurationMs = durationMs,
                    IsSilence = false
                };
            }

            public static GeneratedToneStep DualTone(double lowFrequencyHz, double highFrequencyHz, double durationMs)
            {
                return new GeneratedToneStep
                {
                    FrequencyHz = lowFrequencyHz,
                    SecondaryFrequencyHz = highFrequencyHz,
                    DurationMs = durationMs,
                    IsSilence = false
                };
            }

            public static GeneratedToneStep Silence(double durationMs)
            {
                return new GeneratedToneStep
                {
                    FrequencyHz = 0,
                    DurationMs = durationMs,
                    IsSilence = true
                };
            }
        }

        /*
        ** Methods
        */

        /// <summary>
        /// Initializes a new instance of the <see cref="MainWindow"/> class.
        /// </summary>
        public MainWindow()
        {
            InitializeComponent();
            this.keyboardManager = new KeyboardManager();
            MinWidth = Width = MIN_WIDTH;
            MinHeight = Height = MIN_HEIGHT;

            DisableControls();

            settingsManager.LoadSettings();
            if (settingsManager.ProfileWarning != null)
                MessageBox.Show(settingsManager.ProfileWarning, "Console Settings", MessageBoxButton.OK, MessageBoxImage.Warning);
            tarManager = new TarManager(settingsManager);
            InitializeCodeplugs();
            InitializeKeyboardShortcuts();
            callHistoryWindow = new CallHistoryWindow(settingsManager, CallHistoryWindow.MAX_CALL_HISTORY);
            patchGroupsWindow = new PatchGroupsWindow(settingsManager, ResolvePatchTalkgroupState)
            {
                MemberVisibleResolver = member => IsPatchMemberVisible(member, GetHiddenResourceZoneSet())
            };
            patchGroupsWindow.TransmitRefused += message => RefuseTransmit(null, message);
            patchGroupsWindow.MembershipsCommitted += PatchGroupsWindow_MembershipsCommitted;
            patchGroupsWindow.GroupModesCommitted += PatchGroupsWindow_GroupModesCommitted;
            patchGroupsWindow.GroupEnabledStatesCommitted += PatchGroupsWindow_GroupEnabledStatesCommitted;
            patchGroupsWindow.PatchPttStateChanged += PatchGroupsWindow_PatchPttStateChanged;
            patchGroupsWindow.AlertToneTargetStateChanged += PatchGroupsWindow_AlertToneTargetStateChanged;
            patchManager = new PatchManager(
                BeginPatchForwardOnUiThread,
                EndPatchForwardOnUiThread,
                SendPatchForwardAudioOnUiThread,
                GetPatchFallbackSourceIdOnUiThread);
            patchStatusService = new PatchStatusService(() => Codeplug);
            patchStatusService.RegistryUpdated += PatchStatusService_RegistryUpdated;

            selectedChannelsManager = new SelectedChannelsManager();
            AttachLayoutSelectionCanvasEvents(channelsCanvas);

            channelHoldTimer = new System.Timers.Timer(10000);
            channelHoldTimer.Elapsed += OnHoldTimerElapsed;
            channelHoldTimer.AutoReset = true;
            channelHoldTimer.Enabled = true;

            audioManager = new AudioManager(settingsManager);
            if (App.NoAudio)
            {
                Title += " [No Local Audio]";
                Log.WriteLine("No local audio mode enabled (-noaudio); network audio remains active.");
            }
            RestartConfiguredInputDevice("startup", showError: true, force: true);

            btnGlobalPtt.PreviewMouseLeftButtonDown += btnGlobalPtt_MouseLeftButtonDown;
            btnGlobalPtt.PreviewMouseLeftButtonUp += btnGlobalPtt_MouseLeftButtonUp;
            btnGlobalPtt.MouseRightButtonDown += btnGlobalPtt_MouseRightButtonDown;
            
            // Handle tab selection changes to update background
            resourceTabs.SelectionChanged += ResourceTabs_SelectionChanged;
            resourceTabs.SizeChanged += ResourceTabs_SizeChanged;

            selectedChannelsManager.SelectedChannelsChanged += SelectedChannelsChanged;
            selectedChannelsManager.PrimaryChannelChanged += PrimaryChannelChanged;
            selectedChannelsManager.ChannelSelectionChanged += SelectedChannelsManager_ChannelSelectionChanged;

            SizeChanged += MainWindow_SizeChanged;
            Loaded += MainWindow_Loaded;
            Closed += MainWindow_Closed;

            // Initialize first tab
            InitializeFirstTab();
            InitializeToolbarClocks();
            InitializeAlertToneScheduler();
        }
        
        /// <summary>
        /// Initializes the first tab with the default canvas
        /// </summary>
        private void InitializeFirstTab()
        {
            TabItem firstTab = new TabItem();
            
            // Create a custom header with text and optional audio icon
            Grid headerPanel = new Grid
            {
                Margin = new Thickness(0, 0, 2, 0)
            };
            headerPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            
            TextBlock headerText = new TextBlock
            {
                Text = "Tab 1",
                HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(4, 0, 16, 0)
            };
            Grid.SetColumn(headerText, 0);
            headerPanel.Children.Add(headerText);
            
            // Audio icon (initially hidden)
            Image audioIcon = new Image
            {
                Source = new BitmapImage(new Uri($"{URI_RESOURCE_PATH}/Assets/audio_receive.png")),
                Width = 14,
                Height = 14,
                Margin = new Thickness(0, 0, 1, 0),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.9,
                Visibility = Visibility.Collapsed,
                Name = "AudioIcon"
            };
            Grid.SetColumn(audioIcon, 0);
            headerPanel.Children.Add(audioIcon);
            
            firstTab.Header = headerPanel;
            ApplyCompactResourceTabChrome(firstTab, headerPanel);
            tabHeaders[firstTab] = headerPanel;
            
            // Remove canvasScrollViewer from its parent (Grid) if it exists
            DependencyObject parent = canvasScrollViewer.Parent;
            if (parent is System.Windows.Controls.Panel panel)
            {
                panel.Children.Remove(canvasScrollViewer);
            }
            else if (parent is ContentControl contentControl)
            {
                contentControl.Content = null;
            }
            
            // Now we can safely assign it to the tab
            firstTab.Content = canvasScrollViewer;

            tabScrollViewers[firstTab] = canvasScrollViewer;
            tabCanvases[firstTab] = channelsCanvas;
            resourceTabs.Items.Add(firstTab);
            resourceTabs.SelectedItem = firstTab;
            UpdateResourceTabWidths();
        }

        private void ApplyCompactResourceTabChrome(TabItem tab, Grid headerPanel)
        {
            if (tab == null)
                return;

            tab.Height = RESOURCE_TAB_HEIGHT;
            tab.MinHeight = RESOURCE_TAB_HEIGHT;
            tab.Padding = new Thickness(8, 0, 8, 0);

            if (headerPanel != null)
            {
                headerPanel.Height = RESOURCE_TAB_HEADER_HEIGHT;
                headerPanel.MinHeight = RESOURCE_TAB_HEADER_HEIGHT;
                headerPanel.VerticalAlignment = VerticalAlignment.Center;
            }
        }
        
        /// <summary>
        /// Creates tabs from the codeplug zones (each zone becomes a tab)
        /// </summary>
        private void CreateTabsFromCodeplug()
        {
            // Clear existing tabs
            resourceTabs.Items.Clear();
            tabScrollViewers.Clear();
            tabCanvases.Clear();
            tabHeaders.Clear();
            tabTextColors.Clear();
            elementToTabMap.Clear();
            
            // Create tabs from zones
            if (Codeplug?.Zones != null && Codeplug.Zones.Count > 0)
            {
                List<Codeplug.Zone> zones = settingsManager.OrderZones(Codeplug.Zones
                    .Where(zone => !string.IsNullOrWhiteSpace(zone?.Name)));
                settingsManager.PruneHiddenResourceZones(zones.Select(zone => zone.Name));

                HashSet<string> hiddenZoneNames = GetHiddenResourceZoneSet();
                List<Codeplug.Zone> visibleZones = zones
                    .Where(zone => !IsZoneHidden(zone, hiddenZoneNames))
                    .ToList();

                // Never leave the operator with an empty tab strip if an imported profile hid everything.
                if (visibleZones.Count == 0 && zones.Count > 0)
                {
                    hiddenZoneNames.Remove(NormalizeZoneName(zones[0].Name));
                    settingsManager.SaveHiddenResourceZones(hiddenZoneNames);
                    visibleZones.Add(zones[0]);
                }

                foreach (var zone in visibleZones)
                    CreateNewTab(zone.Name, zone.TabColor, zone.TabTextColor);

                List<Codeplug.Zone> hiddenZones = zones
                    .Where(zone => IsZoneHidden(zone, hiddenZoneNames))
                    .ToList();
                if (hiddenZones.Count > 0)
                    CreateHiddenZonesOverflowTab(hiddenZones);

                // Apply current background to all newly created tabs
                ApplyCurrentBackgroundToAllTabs();
                
                // Select the first tab
                if (resourceTabs.Items.Count > 0)
                    resourceTabs.SelectedItem = resourceTabs.Items[0];
            }
            else
            {
                // No zones defined, create a default tab
                TabItem firstTab = new TabItem();
                
                // Apply the tab style from resources
                if (resourceTabs.Resources["TabItemStyle"] is Style tabStyle)
                    firstTab.Style = tabStyle;
                
            // Create a custom header with text and optional audio icon
            Grid headerPanel = new Grid
            {
                Margin = new Thickness(0, 0, 2, 0)
            };
            headerPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                
                TextBlock headerText = new TextBlock
                {
                    Text = "Tab 1",
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextAlignment = TextAlignment.Center,
                    Foreground = settingsManager.DarkMode ? Brushes.White : Brushes.Black,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(4, 0, 16, 0)
                };
                Grid.SetColumn(headerText, 0);
                headerPanel.Children.Add(headerText);
                
                // Audio icon (initially hidden)
                Image audioIcon = new Image
                {
                    Source = new BitmapImage(new Uri($"{URI_RESOURCE_PATH}/Assets/audio_receive.png")),
                    Width = 14,
                    Height = 14,
                    Margin = new Thickness(0, 0, 1, 0),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    Opacity = 0.9,
                    Visibility = Visibility.Collapsed,
                    Name = "AudioIcon"
                };
                Grid.SetColumn(audioIcon, 0);
                headerPanel.Children.Add(audioIcon);
                
                firstTab.Header = headerPanel;
                ApplyCompactResourceTabChrome(firstTab, headerPanel);
                tabHeaders[firstTab] = headerPanel;
                
                // Remove canvasScrollViewer from its parent if it exists
                DependencyObject parent = canvasScrollViewer.Parent;
                if (parent is System.Windows.Controls.Panel panel)
                {
                    panel.Children.Remove(canvasScrollViewer);
                }
                else if (parent is ContentControl contentControl)
                {
                    contentControl.Content = null;
                }
                
                firstTab.Content = canvasScrollViewer;
                tabScrollViewers[firstTab] = canvasScrollViewer;
                tabCanvases[firstTab] = channelsCanvas;
                resourceTabs.Items.Add(firstTab);
                resourceTabs.SelectedItem = firstTab;
                UpdateResourceTabWidths();
                
                // Apply current background to the newly created tab
                ApplyCurrentBackgroundToAllTabs();
            }

            UpdateResourceTabWidths();
            ApplyFitTabToWindow();
            tabManagerWindow?.Reload();
        }

        private TabItem CreateHiddenZonesOverflowTab(List<Codeplug.Zone> hiddenZones)
        {
            TabItem tab = new TabItem
            {
                Tag = HIDDEN_ZONES_OVERFLOW_TAB_TAG
            };

            if (resourceTabs.Resources["TabItemStyle"] is Style tabStyle)
                tab.Style = tabStyle;

            Grid headerPanel = new Grid
            {
                Margin = new Thickness(0, 0, 2, 0)
            };
            headerPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            TextBlock headerText = new TextBlock
            {
                Text = $"More ({hiddenZones.Count})",
                HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Foreground = settingsManager.DarkMode ? Brushes.White : Brushes.Black,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(4, 0, 4, 0)
            };
            Grid.SetColumn(headerText, 0);
            headerPanel.Children.Add(headerText);

            tab.Header = headerPanel;
            ApplyCompactResourceTabChrome(tab, headerPanel);
            headerPanel.Background = Brushes.Transparent;
            headerPanel.ContextMenu = BuildTabContextMenu(null);
            headerPanel.ToolTip = "Hidden tabs: " + string.Join(", ", hiddenZones.Select(zone => zone.Name));
            tabHeaders[tab] = headerPanel;
            tabTextColors[tab] = null;

            ScrollViewer scrollViewer = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch
            };

            StackPanel panel = new StackPanel
            {
                Margin = new Thickness(24),
                MaxWidth = 760
            };

            panel.Children.Add(new TextBlock
            {
                Text = "Hidden Tabs",
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 18)
            });

            WrapPanel zoneButtons = new WrapPanel
            {
                Margin = new Thickness(0, 0, 0, 20)
            };
            Style buttonStyle = TryFindResource("MaterialDesignPaperDarkButton") as Style;
            foreach (Codeplug.Zone hiddenZone in hiddenZones)
            {
                int channelCount = hiddenZone.Channels?.Count ?? 0;
                int streamCount = hiddenZone.WebStreams?.Count ?? 0;
                string streamText = streamCount == 1 ? "stream" : "streams";
                string channelText = channelCount == 1 ? "channel" : "channels";
                Brush zoneBackground = ResolveTabColorBrush(hiddenZone.TabColor, new SolidColorBrush(Color.FromRgb(48, 48, 48)));
                Brush zoneForeground = ResolveTabColorBrush(hiddenZone.TabTextColor, settingsManager.DarkMode ? Brushes.White : Brushes.Black);
                System.Windows.Controls.Button showButton = new System.Windows.Controls.Button
                {
                    Content = $"{hiddenZone.Name}  ({channelCount} {channelText}, {streamCount} {streamText})",
                    Tag = hiddenZone.Name,
                    MinWidth = 190,
                    Height = 40,
                    Margin = new Thickness(0, 0, 8, 8),
                    Padding = new Thickness(12, 0, 12, 0),
                    Background = zoneBackground,
                    BorderBrush = zoneBackground,
                    Foreground = zoneForeground,
                    Style = buttonStyle
                };
                showButton.Click += ShowHiddenZone_Click;
                zoneButtons.Children.Add(showButton);
            }
            panel.Children.Add(zoneButtons);

            System.Windows.Controls.Button managerButton = new System.Windows.Controls.Button
            {
                Content = "Tab Manager",
                Width = 180,
                Height = 38,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                Style = buttonStyle
            };
            managerButton.Click += TabManager_Click;
            panel.Children.Add(managerButton);

            scrollViewer.Content = panel;
            tab.Content = scrollViewer;
            tabScrollViewers[tab] = scrollViewer;
            resourceTabs.Items.Add(tab);
            UpdateResourceTabWidths();
            return tab;
        }

        private HashSet<string> GetHiddenResourceZoneSet()
        {
            return new HashSet<string>(
                settingsManager.GetHiddenResourceZones().Select(NormalizeZoneName),
                StringComparer.OrdinalIgnoreCase);
        }

        private static bool IsZoneHidden(Codeplug.Zone zone, HashSet<string> hiddenZoneNames)
        {
            if (zone == null || hiddenZoneNames == null || hiddenZoneNames.Count == 0)
                return false;

            return hiddenZoneNames.Contains(NormalizeZoneName(zone.Name));
        }

        private static string NormalizeZoneName(string zoneName)
        {
            return zoneName?.Trim() ?? string.Empty;
        }

        private static bool IsHiddenZonesOverflowTab(TabItem tab)
        {
            return string.Equals(tab?.Tag as string, HIDDEN_ZONES_OVERFLOW_TAB_TAG, StringComparison.Ordinal);
        }

        private static Brush ResolveTabColorBrush(string color, Brush fallback)
        {
            if (string.IsNullOrWhiteSpace(color))
                return fallback;

            try
            {
                return (Brush)new BrushConverter().ConvertFrom(color.Trim());
            }
            catch
            {
                return fallback;
            }
        }

        /// <summary>
        /// Creates a new tab with a ScrollViewer and Canvas
        /// </summary>
        /// <param name="tabName"></param>
        /// <param name="tabColor"></param>
        private TabItem CreateNewTab(string tabName, string tabColor = null, string tabTextColor = null)
        {
            TabItem tab = new TabItem();
            
            // Apply the tab style from resources
            if (resourceTabs.Resources["TabItemStyle"] is Style tabStyle)
                tab.Style = tabStyle;

            if (tabColor != null)
            {
                SolidColorBrush bgBrush = (SolidColorBrush)new BrushConverter().ConvertFrom(tabColor);
                ColorZoneAssist.SetMode(tab, MaterialDesignThemes.Wpf.ColorZoneMode.Custom);
                ColorZoneAssist.SetBackground(tab, bgBrush);
                //ColorZoneAssist.SetForeground(tab, Brushes.White);
            }

            // Create a custom header with text and optional audio icon
            Grid headerPanel = new Grid
            {
                Margin = new Thickness(0, 0, 2, 0)
            };
            headerPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Brush headerForeground;

            if (!string.IsNullOrWhiteSpace(tabTextColor))
            {
                try
                {
                    headerForeground = (Brush)new BrushConverter().ConvertFrom(tabTextColor);
                }
                catch
                {
                    headerForeground = settingsManager.DarkMode ? Brushes.White : Brushes.Black;
                }
            }
            else
            {
                headerForeground = settingsManager.DarkMode ? Brushes.White : Brushes.Black;
            }

            TextBlock headerText = new TextBlock
            {
                Text = tabName,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Foreground = headerForeground,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(4, 0, 16, 0)
            };
            Grid.SetColumn(headerText, 0);
            headerPanel.Children.Add(headerText);

            // Audio icon (initially hidden)
            Image audioIcon = new Image
            {
                Source = new BitmapImage(new Uri($"{URI_RESOURCE_PATH}/Assets/audio_receive.png")),
                Width = 14,
                Height = 14,
                Margin = new Thickness(0, 0, 1, 0),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.9,
                Visibility = Visibility.Collapsed,
                Name = "AudioIcon"
            };
            Grid.SetColumn(audioIcon, 0);
            headerPanel.Children.Add(audioIcon);
            
            tab.Header = headerPanel;
            ApplyCompactResourceTabChrome(tab, headerPanel);
            headerPanel.Background = Brushes.Transparent;
            headerPanel.ContextMenu = BuildTabContextMenu(tabName);
            tabHeaders[tab] = headerPanel;
            tabTextColors[tab] = tabTextColor;

            ScrollViewer scrollViewer = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalAlignment = System.Windows.VerticalAlignment.Stretch,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch
            };
            
            // Rebuilt tabs need a hit-testable background even before the next window resize.
            Canvas canvas = new ResourceCanvas();
            AttachLayoutSelectionCanvasEvents(canvas);
            
            // Set background from original canvas or channelsCanvasBg
            // Use the current background from channelsCanvasBg if available, otherwise use default
            if (channelsCanvasBg != null && channelsCanvasBg.ImageSource != null)
            {
                canvas.Background = new ImageBrush(channelsCanvasBg.ImageSource) { Stretch = Stretch.UniformToFill };
            }
            else if (channelsCanvas.Background is ImageBrush originalBg)
            {
                canvas.Background = new ImageBrush(originalBg.ImageSource) { Stretch = Stretch.UniformToFill };
            }
            else
            {
                // Use default background based on dark mode
                BitmapImage defaultBg = new BitmapImage();
                defaultBg.BeginInit();
                if (settingsManager.DarkMode)
                    defaultBg.UriSource = new Uri($"{URI_RESOURCE_PATH}/Assets/bg_main_hd_dark.png");
                else
                    defaultBg.UriSource = new Uri($"{URI_RESOURCE_PATH}/Assets/bg_main_hd_light.png");
                defaultBg.EndInit();
                canvas.Background = new ImageBrush(defaultBg) { Stretch = Stretch.UniformToFill };
            }
            
            scrollViewer.Content = canvas;
            tab.Content = scrollViewer;

            tabScrollViewers[tab] = scrollViewer;
            tabCanvases[tab] = canvas;
            
            // Hook up property changed to track audio state
            tab.DataContext = tab;

            resourceTabs.Items.Add(tab);
            UpdateResourceTabWidths();
            return tab;
        }
        
        /// <summary>
        /// Updates the tab appearance based on whether it contains channels playing audio
        /// </summary>
        private void UpdateTabAudioIndicator(TabItem tab)
        {
            if (!tabHeaders.ContainsKey(tab))
                return;
                
            Canvas tabCanvas = tabCanvases.ContainsKey(tab) ? tabCanvases[tab] : null;
            if (tabCanvas == null)
                return;
            
            // Check if any channel in this tab is receiving or transmitting
            bool hasAudio = false;
            foreach (UIElement element in tabCanvas.Children)
            {
                if (element is ChannelBox channelBox)
                {
                    if (channelBox.IsReceiving || channelBox.IsReceivingEncrypted || channelBox.IsTransmitting)
                    {
                        hasAudio = true;
                        break;
                    }
                }
            }
            
            Grid headerPanel = tabHeaders[tab];
            
            // Find the audio icon
            Image audioIcon = null;
            foreach (UIElement child in headerPanel.Children)
            {
                if (child is Image img && img.Name == "AudioIcon")
                {
                    audioIcon = img;
                    break;
                }
            }
            
            if (hasAudio)
            {
                // Show audio icon
                if (audioIcon != null)
                {
                    audioIcon.Visibility = Visibility.Visible;
                }
            }
            else
            {
                // Hide audio icon
                if (audioIcon != null)
                {
                    audioIcon.Visibility = Visibility.Collapsed;
                }
            }
        }
        
        
        /// <summary>
        /// Updates the tab audio indicator for a specific channel
        /// </summary>
        private void UpdateTabAudioIndicatorForChannel(ChannelBox channel)
        {
            TabItem tab = GetTabForElement(channel);
            if (tab != null)
            {
                UpdateTabAudioIndicator(tab);
            }
        }
        
        /// <summary>
        /// Gets the currently active canvas
        /// </summary>
        private Canvas GetActiveCanvas()
        {
            if (resourceTabs.SelectedItem is TabItem selectedTab && tabCanvases.ContainsKey(selectedTab))
            {
                return tabCanvases[selectedTab];
            }
            // If no tab selected or tab not found, return the original canvas
            return channelsCanvas;
        }
        
        /// <summary>
        /// Gets the tab that contains the given element
        /// </summary>
        private TabItem GetTabForElement(UIElement element)
        {
            if (elementToTabMap.TryGetValue(element, out TabItem tab))
            {
                return tab;
            }
            // If not in map, it's in the first tab (or original canvas)
            if (resourceTabs.Items.Count > 0)
            {
                return resourceTabs.Items[0] as TabItem;
            }
            return null;
        }
        
        /// <summary>
        /// Gets all canvases (from all tabs plus the original)
        /// </summary>
        internal IEnumerable<Canvas> GetAllCanvases()
        {
            foreach (var canvas in tabCanvases.Values)
            {
                yield return canvas;
            }
            yield return channelsCanvas;
        }

        /// <summary>
        /// 
        /// </summary>
        private void PrimaryChannelChanged()
        {
            var primaryChannel = selectedChannelsManager.PrimaryChannel;
            // Check all canvases in all tabs
            foreach (var canvas in tabCanvases.Values)
            {
                foreach (UIElement element in canvas.Children)
                {
                    if (element is ChannelBox box)
                    {
                        box.IsPrimary = box == primaryChannel;
                    }
                }
            }
            // Also check the original canvas
            foreach (UIElement element in channelsCanvas.Children)
            {
                if (element is ChannelBox box)
                {
                    box.IsPrimary = box == primaryChannel;
                }
            }
            RefreshGlobalPttIcon();
        }

        /// <summary>
        /// Helper to enable menu controls for Commands submenu.
        /// </summary>
        private void EnableCommandControls()
        {
            menuPageSubscriber.IsEnabled = true;
            menuRadioCheckSubscriber.IsEnabled = true;
            menuInhibitSubscriber.IsEnabled = true;
            menuUninhibitSubscriber.IsEnabled = true;
            menuTonePresets.IsEnabled = true;
            menuDtmfPresets.IsEnabled = true;
        }

        /// <summary>
        /// Helper to enable form controls when settings and codeplug are loaded.
        /// </summary>
        private void EnableControls()
        {
            btnGlobalPtt.IsEnabled = true;
            btnAlert1.IsEnabled = true;
            btnAlert2.IsEnabled = true;
            btnAlert3.IsEnabled = true;
            btnAlert4.IsEnabled = true;
            btnAlert5.IsEnabled = true;
            btnAlert6.IsEnabled = true;
            btnToneboard.IsEnabled = true;
            menuReloadCodeplug.IsEnabled = !string.IsNullOrEmpty(Codeplug?.SourcePath);
            menuCloseCodeplug.IsEnabled = Codeplug != null;
            menuSelectAll.IsEnabled = menuDeselectAll.IsEnabled = true;
            menuGoToTab.IsEnabled = true;
            menuSyncAliases.IsEnabled = Codeplug != null;
            menuKeyStatus.IsEnabled = true;
            menuCallHistory.IsEnabled = true;
            btnPageSub.IsEnabled = true;
            btnSelectAll.IsEnabled = true;
            btnKeyStatus.IsEnabled = true;
            btnCallHistory.IsEnabled = true;
            bool hasPatchGroups = Codeplug?.Groups?.Any(pg => !string.IsNullOrWhiteSpace(pg?.Name) &&
                (pg.IsPatchGroup() || pg.IsMultiselectGroup())) == true;
            btnPatchGroups.IsEnabled = hasPatchGroups;
            menuPatchGroups.IsEnabled = hasPatchGroups;
            menuTabManager.IsEnabled = Codeplug?.Zones?.Any(zone => !string.IsNullOrWhiteSpace(zone?.Name)) == true;
        }

        /// <summary>
        /// Helper to disable menu controls for Commands submenu.
        /// </summary>
        private void DisableCommandControls()
        {
            menuPageSubscriber.IsEnabled = false;
            menuRadioCheckSubscriber.IsEnabled = false;
            menuInhibitSubscriber.IsEnabled = false;
            menuUninhibitSubscriber.IsEnabled = false;
            menuTonePresets.IsEnabled = false;
            menuDtmfPresets.IsEnabled = false;
        }

        /// <summary>
        /// Helper to disable form controls when settings load fails.
        /// </summary>
        private void DisableControls()
        {
            StopAllWebStreams();
            StopAllPatchPttTargets();
            DisableCommandControls();

            btnGlobalPtt.IsEnabled = false;
            btnAlert1.IsEnabled = false;
            btnAlert2.IsEnabled = false;
            btnAlert3.IsEnabled = false;
            btnAlert4.IsEnabled = false;
            btnAlert5.IsEnabled = false;
            btnAlert6.IsEnabled = false;
            btnToneboard.IsEnabled = false;
            menuReloadCodeplug.IsEnabled = false;
            menuCloseCodeplug.IsEnabled = false;
            menuSelectAll.IsEnabled = menuDeselectAll.IsEnabled = false;
            menuGoToTab.IsEnabled = false;
            menuSyncAliases.IsEnabled = false;
            menuKeyStatus.IsEnabled = false;
            menuCallHistory.IsEnabled = false;
            btnPageSub.IsEnabled = false;
            btnSelectAll.IsEnabled = false;
            btnKeyStatus.IsEnabled = false;
            btnCallHistory.IsEnabled = false;
            btnPatchGroups.IsEnabled = false;
            menuPatchGroups.IsEnabled = false;
            menuTabManager.IsEnabled = false;
        }

        /// <summary>
        /// Validate before entering the destructive part of a resource reload.
        /// </summary>
        /// <param name="filePath"></param>
        /// <param name="savedSetup">Puts the setup in use that was saved with an edit of this codeplug.</param>
        /// <param name="edited">It was just saved in the editor, which shows what needs correcting.</param>
        /// <returns>True when the file is now in use; otherwise the previous codeplug, if any, still is.</returns>
        private async Task<bool> LoadCodeplug(string filePath, Action savedSetup = null, bool edited = false)
        {
            if (isShuttingDown || isReloadingResources || isReadingCodeplug)
                return false;

            // Check the whole file first, so a mistake in it cannot take down the codeplug in use.
            Codeplug candidate;
            Action useSetup;
            string name = CodeplugNameOf(filePath);
            isReadingCodeplug = true;
            try
            {
                candidate = await Task.Run(() => CodeplugLoader.Load(filePath));
                if (isShuttingDown)
                    return false;
                // An unfinished member edit belongs to the setup that is stored here, not to the one that replaces it.
                patchGroupsWindow.EndMemberEdit(commitChanges: true);
                useSetup = savedSetup ?? configurationSetup.Prepare(candidate.SourcePath);
            }
            catch (Exception ex)
            {
                if (isShuttingDown)
                    return false;

                // The edit is in the files, so what the console has in memory has to go by the same names.
                if (savedSetup != null)
                {
                    savedSetup();
                    codeplugNeedsReload = true;
                }
                string reason = CodeplugLibrary.IsFileError(ex) ? ex.Message : "Unexpected error reading the codeplug.";
                Log.WriteWarning($"Codeplug '{name}' was not loaded. {reason}");
                bool keepsCurrent = Codeplug != null;
                if (!keepsCurrent)
                    DisableControls();
                loadErrorBanner.Message = $"{name} was not loaded. {reason}" +
                    (keepsCurrent ? "\nThe codeplug you already had open is still in use." : string.Empty);
                return false;
            }
            finally
            {
                isReadingCodeplug = false;
            }

            if (isShuttingDown)
                return false;
            bool reload = string.Equals(Codeplug?.SourcePath, candidate.SourcePath, StringComparison.OrdinalIgnoreCase);
            string tabName = reload && resourceTabs.SelectedItem is TabItem tab ? GetTabDisplayName(tab) : null;
            // Its setup goes in while no codeplug is loaded, so neither one's cards ever see the other's.
            await ReloadResourcesAsync((cards, streams) =>
            {
                useSetup?.Invoke();
                LoadCodeplugCore(candidate, reload ? cards : null, reload ? streams : null);
                SelectResourceTabByName(tabName);
            });
            if (!ReferenceEquals(Codeplug, candidate))
            {
                configurationSetup.LoadFailed();
                UpdateOpenCodeplug();
                return false;
            }
            codeplugNeedsReload = false;
            loadErrorBanner.Message = null;
            configurationSetup.Opened(candidate.SourcePath);
            UpdateOpenCodeplug();
            ReportCodeplugProblems(candidate, quietly: edited);
            return true;
        }

        /// <summary>
        /// Lists the settings to correct in a codeplug that was loaded anyway.
        /// </summary>
        /// <param name="codeplug">The loaded codeplug.</param>
        /// <param name="quietly">Only in the debug log.</param>
        private void ReportCodeplugProblems(Codeplug codeplug, bool quietly = false)
        {
            List<string> problems = codeplug.LoadWarnings;
            if (problems.Count == 0 || isShuttingDown)
                return;

            foreach (string problem in problems)
                Log.WriteWarning($"Codeplug: {problem}");
            if (quietly)
                return;
            const int shown = 12;
            string more = problems.Count > shown ? $"\n\nand {problems.Count - shown} more, listed in the debug log." : string.Empty;
            string where = openCodeplug == null ? string.Empty : "\n\nFile > Edit Codeplug shows where they are.";
            MessageBox.Show($"{CodeplugNameOf(codeplug.SourcePath)} is loaded, but some settings need correcting:\n\n" +
                string.Join("\n\n", problems.Take(shown)) + more + where, "Codeplug Problems", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        /// <summary>
        /// Clears everything that came from a codeplug.
        /// </summary>
        private void UnloadCodeplugCore()
        {
            ForgetEmergencies();
            ClearRuntimeSelectedResourcesForWidgetRebuild();
            ClearResourceWidgets();
            Codeplug = null;
            ClearLocalKeys();
            ClearNxdnKeys();
            patchGroupsWindow.SetPatchGroups(null, null);
            patchGroupsWindow.SetMembershipContext(null);
            activeAlertToneGroupTargets.Clear();
            patchGroupModes = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            patchGroupEnabledStates = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            currentPatchMemberships = new Dictionary<string, List<SettingsManager.PatchTalkgroupMember>>();
            patchManager.ApplyMemberships(new Dictionary<string, List<SettingsManager.PatchTalkgroupMember>>(), patchGroupModes);
            PublishActiveGroups(publishImmediately: true, reason: "codeplug unloaded");
            UpdatePatchMemberIndicators(new Dictionary<string, List<SettingsManager.PatchTalkgroupMember>>(), new Dictionary<string, bool>());
            UpdateMultiSelectIndicators(new Dictionary<string, List<SettingsManager.PatchTalkgroupMember>>());
            UpdateTarIndicators();
            if (patchGroupsWindow.Visibility == Visibility.Visible)
                patchGroupsWindow.Hide();
            DisableControls();
        }

        /// <summary>Quiesces old resources before replacing their configuration or widgets.</summary>
        private Task ReloadResourcesAsync(Action<Dictionary<string, bool>, List<string>> rebuild)
        {
            if (isShuttingDown || isReloadingResources)
                return resourceReloadTask;

            isReloadingResources = true;
            resourceReloadTask = ReloadResourcesCoreAsync(rebuild);
            return resourceReloadTask;
        }

        private async Task ReloadResourcesCoreAsync(Action<Dictionary<string, bool>, List<string>> rebuild)
        {
            bool completed = false;
            try
            {
                settingsManager.BeginResourceReload();
                // Publish the tracked reload before selection callbacks can reenter it.
                await Task.Yield();
                await zoneTabTask;
                Dictionary<string, bool> cards = CaptureCardSelection();
                List<string> streams = CaptureActiveWebStreamNames();
                IsEnabled = false;
                // An edit started now would be saved with the setup that comes next.
                patchGroupsWindow.IsEnabled = false;
                await StopResourceActivityAsync();
                await ResetFneConnectionsAsync();
                ClearResourceWidgets();
                if (!isShuttingDown)
                {
                    tarManager.ResumeRecording();
                    rebuild(cards, streams);
                    completed = !isShuttingDown;
                }
            }
            catch (Exception ex)
            {
                Log.Startup("Resource reload failed", ex);
                Log.StackTrace(ex, false);
                ClearRuntimeSelectedResourcesForWidgetRebuild();
                try { await ResetFneConnectionsAsync(); }
                catch (Exception stopError) { Log.StackTrace(stopError, false); }
                ClearResourceWidgets();
                ForgetEmergencies();
                Codeplug = null;
                DisableControls();
                if (!isShuttingDown)
                    MessageBox.Show($"Unable to reload resources: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                settingsManager.EndResourceReload(completed);
                isReloadingResources = false;
                if (!isShuttingDown)
                    RefreshToneboard();
                IsEnabled = patchGroupsWindow.IsEnabled = !isShuttingDown;
                UpdateEmptyConsole();
                Cursor = Cursors.Arrow;
            }
        }

        private void ClearResourceWidgets()
        {
            CancelRegionDrawing();
            DisposeResourceWidgets();
            ClearLayoutSelection();
            foreach (Canvas canvas in tabCanvases.Values)
                canvas.Children.Clear();
            channelsCanvas.Children.Clear();
            elementToTabMap.Clear();
            systemStatuses.Clear();
            receiveOutputOwners.Clear();
        }

        /// <summary>Releases codec and timer ownership after resource activity has stopped.</summary>
        private void DisposeResourceWidgets()
        {
            foreach (WebStreamChip stream in GetAllWebStreamChips().ToList())
                TryResourceCleanup(stream.Dispose);
            foreach (ChannelBox channel in GetAllCanvases().SelectMany(canvas => canvas.Children.OfType<ChannelBox>()).Distinct())
                DisposeCardCodecs(channel);
        }

        private static void DisposeCardCodecs(ChannelBox channel)
        {
            TryResourceCleanup(() => channel.Encoder?.Dispose());
            TryResourceCleanup(() => channel.Decoder?.Dispose());
            TryResourceCleanup(() => channel.ExtFullRateVocoder?.Dispose());
            TryResourceCleanup(() => channel.ExtHalfRateVocoder?.Dispose());
            channel.Encoder = null;
            channel.Decoder = null;
            channel.ExtFullRateVocoder = null;
            channel.ExtHalfRateVocoder = null;
        }

        /// <summary>Joins tone and voice workers while their cards and peers still exist.</summary>
        private async Task StopResourceActivityAsync()
        {
            TryResourceCleanup(() => callHistoryWindow?.ClearPageAlerts());
            TryResourceCleanup(StopPageTracking);
            TryResourceCleanup(() => ReleaseAllOperatorPttInputs());
            TryResourceCleanup(StopOperatorPttTimers);
            TryResourceCleanup(StopAllTonePlayback);
            Task[] tones;
            lock (toneTransmitSync)
            {
                foreach (CancellationTokenSource cancel in activeToneTransmitCancels.Values)
                    TryResourceCleanup(cancel.Cancel);
                TryResourceCleanup(CancelAllPendingAlertToneSendsLocked);
                tones = toneTransmitCompletions.Values.Select(completion => completion.Task).ToArray();
            }
            TryResourceCleanup(StopAllPatchPttTargets);
            Task[] webStreams = GetAllWebStreamChips().Select(stream => stream.StopAsync()).ToArray();
            List<ChannelBox> channels = GetAllCanvases().SelectMany(canvas => canvas.Children.OfType<ChannelBox>()).ToList();
            TryResourceCleanup(ClearRuntimeSelectedResourcesForWidgetRebuild);
            await Task.WhenAll(tones.Concat(webStreams));
            foreach (ChannelBox channel in channels)
                StopCard(channel);
            try
            {
                await WaitForCardsToEndAsync(channels);
            }
            finally { TryResourceCleanup(tarManager.StopAllSessions); }
        }

        /// <summary>Ends whatever a card is receiving or sending.</summary>
        private void StopCard(ChannelBox channel)
        {
            Codeplug.Channel config = channel.ConfiguredChannel;
            Codeplug.System system = Codeplug?.GetSystemForChannel(config);
            TryResourceCleanup(() => EndReceiveCall(channel, system, config, FindActiveReceiveStatus(channel, config), DateTime.Now, discardAudio: true));
            if (system != null && config != null)
                TryResourceCleanup(() => EndTarTxRecording(channel, system, config));
            TryResourceCleanup(() => EndAnalogTransmission(channel, discardPending: true));
            TryResourceCleanup(() => EndDmrTransmission(channel, discardPending: true));
            TryResourceCleanup(() => EndNxdnTransmission(channel, discardPending: true));
            channel.PttState = false;
            channel.PageState = false;
            channel.HoldState = false;
            channel.PatchForwardingTxState = false;
            TryResourceCleanup(() => ResetChannel(channel));
        }

        private static Task WaitForCardsToEndAsync(IEnumerable<ChannelBox> channels)
        {
            return Task.WhenAll(channels.SelectMany(channel => new[]
                { channel.AnalogEndTask, channel.DmrEndTask, channel.NxdnEndTask }).Where(task => task != null));
        }

        /// <summary>One failed cleanup step must not strand unrelated resources or workers.</summary>
        private static void TryResourceCleanup(Action cleanup)
        {
            try { cleanup(); }
            catch (Exception ex) { Log.StackTrace(ex, false); }
        }

        private void LoadCodeplugCore(Codeplug candidate, Dictionary<string, bool> cardSelection = null, List<string> activeStreams = null)
        {
            Log.Startup("Loading codeplug");
            ForgetEmergencies();
            ClearNxdnKeys();
            ClearLocalKeys();
            DisableControls();
            StopAllPatchPttTargets();

            try
            {
                Codeplug = candidate;
                patchGroupsWindow.SetMembershipContext(candidate.SourcePath);
                patchGroupsWindow.SetPatchGroups(Codeplug.Groups, GetConfiguredChannels());
                PruneSettingsForLoadedCodeplug();
                patchGroupModes = patchGroupsWindow.GetPatchGroupModes();
                patchGroupEnabledStates = patchGroupsWindow.GetPatchGroupEnabledStates();
                patchManager.SetSourceIdPassthrough(Codeplug.PatchSourceIdPassthrough);
                Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> memberships = patchGroupsWindow.GetCurrentMemberships();
                currentPatchMemberships = ClonePatchMemberships(memberships);
                patchManager.ApplyMemberships(FilterPatchMemberships(memberships, patchGroupEnabledStates), patchGroupModes);
                PublishActiveGroups(publishImmediately: true, reason: "codeplug loaded");

                Log.Startup("Loading configured keys");
                LoadConfiguredEkcKeys();
                Log.Startup("Building resource widgets");

                // generate widgets and enable controls
                GenerateChannelWidgetsCore(cardSelection, activeStreams);
                RefreshPatchPtt();
                UpdatePatchMemberIndicators(FilterPatchMemberships(memberships), patchGroupEnabledStates);
                UpdateMultiSelectIndicators(FilterMultiSelectMemberships(memberships));
                UpdateTarIndicators();
                tarManager.RunRetentionMaintenanceAsync();
                patchGroupsWindow.RefreshMemberStatusIcons();
                EnableControls();
                MainWindow_SizeChanged(this, null);
                if (!isShuttingDown)
                {
                    settingsManager.LastCodeplugPath = candidate.SourcePath;
                    settingsManager.SaveSettings();
                    Log.Startup("Codeplug loaded");
                }
            }
            catch
            {
                UnloadCodeplugCore();
                throw;
            }
        }

        /// <summary>
        /// Helper to initialize and generate channel widgets on the canvas.
        /// </summary>
        private Task GenerateChannelWidgets()
        {
            return ReloadResourcesAsync(GenerateChannelWidgetsCore);
        }

        private void GenerateChannelWidgetsCore(Dictionary<string, bool> cardSelection, List<string> activeWebStreamNames)
        {
            Cursor = Cursors.Wait;

            // Create tabs from codeplug configuration (if codeplug exists)
            if (Codeplug != null)
                CreateTabsFromCodeplug();

            RestoreRegionFrames();

            HashSet<string> hiddenZoneNames = Codeplug != null
                ? GetHiddenResourceZoneSet()
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            PruneHiddenZoneSelectedResourceState(hiddenZoneNames);
            
            // Create a dictionary to map tab names to TabItems
            Dictionary<string, TabItem> tabNameToTabItem = new Dictionary<string, TabItem>();
            foreach (TabItem tab in resourceTabs.Items)
            {
                if (IsHiddenZonesOverflowTab(tab))
                    continue;

                string tabName = null;
                
                // Check if header is a string (legacy) or a custom panel header
                if (tab.Header is string name)
                {
                    tabName = name;
                }
                else if (tab.Header is System.Windows.Controls.Panel headerPanel)
                {
                    // Extract text from the first TextBlock in the header panel
                    foreach (UIElement child in headerPanel.Children)
                    {
                        if (child is TextBlock textBlock)
                        {
                            tabName = textBlock.Text;
                            break;
                        }
                    }
                }
                
                if (!string.IsNullOrEmpty(tabName))
                {
                    tabNameToTabItem[tabName] = tab;
                }
            }
            
            // Get default tab (first tab or create one if none exist)
            TabItem defaultTab = resourceTabs.Items.Count > 0 ? resourceTabs.Items[0] as TabItem : null;
            Canvas defaultCanvas = defaultTab != null && tabCanvases.ContainsKey(defaultTab) 
                ? tabCanvases[defaultTab] 
                : channelsCanvas;

            // Without saved positions, the system boxes come first and the playback card stands beside them.
            double playbackLeft = 20;
            if (Codeplug != null)
            {
                // Track offset for system status boxes (add to default tab)
                double systemOffsetX = 20;
                double systemOffsetY = 20;
                
                // load and initialize systems
                foreach (var system in Codeplug.Systems ?? new List<Codeplug.System>())
                {
                    SystemStatusBox systemStatusBox = new SystemStatusBox(system.Name, system.Address, system.Port);
                    if (settingsManager.SystemStatusPositions.TryGetValue(system.Name, out var position))
                    {
                        Canvas.SetLeft(systemStatusBox, position.X);
                        Canvas.SetTop(systemStatusBox, position.Y);
                    }
                    else
                    {
                        Canvas.SetLeft(systemStatusBox, systemOffsetX);
                        Canvas.SetTop(systemStatusBox, systemOffsetY);
                    }

                    // widget placement
                    systemStatusBox.MouseRightButtonDown += SystemStatusBox_MouseRightButtonDown;
                    systemStatusBox.MouseRightButtonUp += SystemStatusBox_MouseRightButtonUp;
                    systemStatusBox.MouseMove += SystemStatusBox_MouseMove;

                    defaultCanvas.Children.Add(systemStatusBox);
                    if (defaultTab != null)
                        elementToTabMap[systemStatusBox] = defaultTab;

                    systemOffsetX += systemStatusBox.Width + 10;
                    if (settingsManager.ShowSystemStatus)
                        playbackLeft = Math.Max(playbackLeft, systemOffsetX);
                    if (systemOffsetX + systemStatusBox.Width > resourceTabs.ActualWidth)
                    {
                        systemOffsetX = 20;
                        systemOffsetY += systemStatusBox.Height + 10;
                    }

                    // do we have aliases for this system?
                    LoadSystemAliases(system);

                    RegisterFneConnection(system, systemStatusBox, autoStart: true);

                    if (!settingsManager.ShowSystemStatus)
                        systemStatusBox.Visibility = Visibility.Collapsed;
                }
            }

            // are we showing channels?
            if (settingsManager.ShowChannels && Codeplug != null)
            {
                // Track offset per tab
                Dictionary<TabItem, Point> tabOffsets = new Dictionary<TabItem, Point>();
                Dictionary<TabItem, double> tabRowHeights = new Dictionary<TabItem, double>();
                
                // iterate through the codeplug zones and begin building channel widgets
                foreach (var zone in Codeplug.Zones ?? new List<Codeplug.Zone>())
                {
                    if (IsZoneHidden(zone, hiddenZoneNames))
                        continue;

                    // Get the tab for this zone (zone name = tab name)
                    TabItem targetTab = defaultTab;
                    if (tabNameToTabItem.TryGetValue(zone.Name, out TabItem zoneTab))
                    {
                        targetTab = zoneTab;
                    }
                    
                    AddZoneWidgets(zone, targetTab, tabOffsets, tabRowHeights);
                }
            }

            LoadAlertToneWidgets(defaultTab);

            // initialize the playback channel - add to default tab
            Canvas playbackCanvas = defaultTab != null && tabCanvases.ContainsKey(defaultTab) 
                ? tabCanvases[defaultTab] 
                : channelsCanvas;
                
            playbackChannelBox = new ChannelBox(selectedChannelsManager, audioManager);
            playbackChannelBox.ChannelMode = "Local";
            playbackChannelBox.HidePTTButton(); // playback box shouldn't have PTT

            if (settingsManager.ChannelPositions.TryGetValue(PLAYBACKCHNAME, out var pos))
            {
                Canvas.SetLeft(playbackChannelBox, pos.X);
                Canvas.SetTop(playbackChannelBox, pos.Y);
            }
            else
            {
                Canvas.SetLeft(playbackChannelBox, playbackLeft);
                Canvas.SetTop(playbackChannelBox, 20);
            }

            playbackChannelBox.PageButtonClicked += ChannelBox_PageButtonClicked;
            playbackChannelBox.HoldChannelButtonClicked += ChannelBox_HoldChannelButtonClicked;

            // widget placement
            playbackChannelBox.MouseRightButtonDown += ChannelBox_MouseRightButtonDown;
            playbackChannelBox.MouseRightButtonUp += ChannelBox_MouseRightButtonUp;
            playbackChannelBox.MouseMove += ChannelBox_MouseMove;

            playbackCanvas.Children.Add(playbackChannelBox);
            if (defaultTab != null)
                elementToTabMap[playbackChannelBox] = defaultTab;

            ApplyVisibleGroupMembers();
            RefreshAllChannelConnectionVisuals();

            RestoreSelectedChannels(cardSelection);
            InitializeKeyboardShortcuts();
            RestoreSelectedWebStreams();
            RestoreRuntimeSelectedResourceSnapshot(cardSelection, activeWebStreamNames, hiddenZoneNames);
            Cursor = Cursors.Arrow;
        }

        /// <summary>
        /// Builds one zone's cards and web streams on its tab.
        /// </summary>
        /// <param name="tabOffsets">Next free spot on each tab, for cards without a saved position</param>
        /// <param name="tabRowHeights">Height of the row in progress on each tab</param>
        private void AddZoneWidgets(Codeplug.Zone zone, TabItem targetTab, Dictionary<TabItem, Point> tabOffsets, Dictionary<TabItem, double> tabRowHeights)
        {
            // iterate through zone channels
            foreach (var channel in zone.Channels ?? new List<Codeplug.Channel>())
            {
                // Get or create offset for this tab
                if (!tabOffsets.ContainsKey(targetTab))
                {
                    tabOffsets[targetTab] = new Point(20, 140);
                    tabRowHeights[targetTab] = 0;
                }
                Point tabOffset = tabOffsets[targetTab];
                double tabRowHeight = tabRowHeights.TryGetValue(targetTab, out double currentRowHeight) ? currentRowHeight : 0;

                // Get the canvas for this tab
                Canvas targetCanvas = targetTab != null && tabCanvases.ContainsKey(targetTab)
                    ? tabCanvases[targetTab]
                    : channelsCanvas;

                ChannelBox channelBox = new ChannelBox(selectedChannelsManager, audioManager, channel, settingsManager.TogglePTTMode);
                channelBox.CardSize = ChannelBox.ParseCardSize(channel.CardSize);
                channelBox.ChannelMode = channel.Mode.ToUpperInvariant();
                channelBox.IsRxOnly = channel.RxOnly;
                // Every card, not only those selected at startup, has its saved volume.
                if (settingsManager.TryGetChannelVolume(channelBox.ChannelSettingsKey, channel.Name, out double savedVolume))
                    channelBox.SetInitialVolume(savedVolume);
                ApplyP25TransmitKey(channelBox, channel);
                channelBox.CanStartPtt = CanStartChannelPtt;
                channelBox.ShowTransmitError = (cardText, message) => RefuseTransmit(cardText, message, channelBox);
                channelBox.ShowCallHistory = () => ShowCallHistory(channel.Name);
                channelBox.PressPtt = input => PressPtt(channelBox, input);
                channelBox.ReleasePtt = input => ReleasePtt(channelBox, input);
                channelBox.IsPttHeld = input => IsPttHeld(channelBox, input);
                channelBox.TransmitStateChanged = () =>
                {
                    UpdateTabAudioIndicatorForChannel(channelBox);
                    if (sharedPttCards.Count > 0)
                        RefreshSharedPttCards();
                };
                channelBox.IsReceiveKeyMissing = () => IsReceiveKeyMissing(channelBox, channel);
                channelBox.DescribeReceiveAlgorithm = () => DescribeReceiveAlgorithm(channelBox, channel);
                channelBox.HasTransmitKey = () => channel.GetChannelMode() switch
                {
                    Codeplug.ChannelMode.NXDN => HasNxdnKey(channel),
                    Codeplug.ChannelMode.DMR => false,
                    Codeplug.ChannelMode.Analog => true,
                    _ => channelBox.Crypter.HasKey()
                };

                bool hasSelectableTxProtection = channel.HasSelectableTxProtection();
                channelBox.IsEncryptionSelectable = channel.SelectableEncryption && hasSelectableTxProtection;
                channelBox.IsTxEncrypted = hasSelectableTxProtection &&
                    (!channelBox.IsEncryptionSelectable ||
                     settingsManager.GetSelectableEncryptionState(
                         BuildSelectableEncryptionStateKey(channel.System, channel.Tgid),
                         defaultValue: true));

                if (!string.IsNullOrWhiteSpace(channel.ResourceColor))
                {
                    try
                    {
                        channelBox.ConfiguredIdleBackground =
                            (Brush)new BrushConverter().ConvertFrom(channel.ResourceColor);
                    }
                    catch
                    {
                        Log.WriteLine($"Invalid resourceColor '{channel.ResourceColor}' for channel {channel.Name}, using default color.");
                    }
                }

                string statusKey = ResourceIdentity.Build(channel.System, channel.Tgid);
                if (!systemStatuses.ContainsKey(statusKey))
                    systemStatuses.Add(statusKey, new SlotStatus());

                string channelPositionKey = ResourceIdentity.BuildPositionKey(channel, GetConfiguredChannels());
                // A second card that was never moved starts where the talkgroup's first one is.
                if (settingsManager.TryGetChannelPosition(channelPositionKey, channel.Name, out var position) ||
                    settingsManager.TryGetChannelPosition(statusKey, null, out position))
                {
                    Canvas.SetLeft(channelBox, position.X);
                    Canvas.SetTop(channelBox, position.Y);
                }
                else
                {
                    double safeLeft = Math.Max(20, tabOffset.X);
                    double safeTop = Math.Max(20, tabOffset.Y);

                    Canvas.SetLeft(channelBox, safeLeft);
                    Canvas.SetTop(channelBox, safeTop);
                }

                channelBox.PTTButtonClicked += ChannelBox_PTTButtonClicked;
                channelBox.PageButtonClicked += ChannelBox_PageButtonClicked;
                channelBox.HoldChannelButtonClicked += ChannelBox_HoldChannelButtonClicked;
                channelBox.SelectableEncryptionClicked += ChannelBox_SelectableEncryptionClicked;

                // widget placement
                channelBox.MouseRightButtonDown += ChannelBox_MouseRightButtonDown;
                channelBox.MouseRightButtonUp += ChannelBox_MouseRightButtonUp;
                channelBox.MouseMove += ChannelBox_MouseMove;
                channelBox.PreviewMouseLeftButtonDown += ChannelBox_PreviewMouseLeftButtonDown;
                channelBox.PreviewMouseMove += ChannelBox_PreviewMouseMove;
                channelBox.PreviewMouseLeftButtonUp += ChannelBox_PreviewMouseLeftButtonUp;

                targetCanvas.Children.Add(channelBox);
                if (targetTab != null)
                    elementToTabMap[channelBox] = targetTab;

                // Update offset for next channel in this tab
                double layoutWidth = 0;

                if (targetTab != null && tabScrollViewers.TryGetValue(targetTab, out ScrollViewer sv))
                    layoutWidth = sv.ViewportWidth;

                if (layoutWidth < 200)
                    layoutWidth = ActualWidth;

                if (layoutWidth < 200)
                    layoutWidth = settingsManager.WindowWidth;

                if (layoutWidth < 200)
                    layoutWidth = settingsManager.CanvasWidth;

                if (layoutWidth < 200)
                    layoutWidth = 1200; // final fallback

                double channelWidth = channelBox.Width > 0 ? channelBox.Width : ChannelBox.NORMAL_CARD_WIDTH;
                double channelHeight = channelBox.Height > 0 ? channelBox.Height : ChannelBox.NORMAL_CARD_HEIGHT;
                tabRowHeight = Math.Max(tabRowHeight, channelHeight);

                tabOffset.X += channelWidth + 5;
                if (tabOffset.X + channelWidth > layoutWidth - 20)
                {
                    tabOffset.X = 20;
                    tabOffset.Y += tabRowHeight + 10;
                    tabRowHeight = 0;
                }
                tabOffsets[targetTab] = tabOffset;
                tabRowHeights[targetTab] = tabRowHeight;
            }

            foreach (var stream in zone.WebStreams ?? new List<Codeplug.WebStream>())
            {
                if (string.IsNullOrWhiteSpace(stream.Name) || string.IsNullOrWhiteSpace(stream.Url))
                    continue;

                if (!tabOffsets.ContainsKey(targetTab))
                {
                    tabOffsets[targetTab] = new Point(20, 140);
                    tabRowHeights[targetTab] = 0;
                }
                Point tabOffset = tabOffsets[targetTab];
                double tabRowHeight = tabRowHeights.TryGetValue(targetTab, out double currentRowHeight) ? currentRowHeight : 0;

                Canvas targetCanvas = targetTab != null && tabCanvases.ContainsKey(targetTab)
                    ? tabCanvases[targetTab]
                    : channelsCanvas;

                WebStreamChip streamChip = CreateWebStreamChip(stream);
                if (settingsManager.WebStreamPositions.TryGetValue(stream.Name, out var streamPosition))
                {
                    Canvas.SetLeft(streamChip, streamPosition.X);
                    Canvas.SetTop(streamChip, streamPosition.Y);
                }
                else
                {
                    double safeLeft = Math.Max(20, tabOffset.X);
                    double safeTop = Math.Max(20, tabOffset.Y);

                    Canvas.SetLeft(streamChip, safeLeft);
                    Canvas.SetTop(streamChip, safeTop);
                }

                streamChip.MouseRightButtonDown += ChannelBox_MouseRightButtonDown;
                streamChip.MouseRightButtonUp += ChannelBox_MouseRightButtonUp;
                streamChip.MouseMove += ChannelBox_MouseMove;
                streamChip.VolumeChanged += WebStreamChip_VolumeChanged;

                targetCanvas.Children.Add(streamChip);
                if (targetTab != null)
                    elementToTabMap[streamChip] = targetTab;

                double layoutWidth = 0;
                if (targetTab != null && tabScrollViewers.TryGetValue(targetTab, out ScrollViewer sv))
                    layoutWidth = sv.ViewportWidth;

                if (layoutWidth < 200)
                    layoutWidth = ActualWidth;

                if (layoutWidth < 200)
                    layoutWidth = settingsManager.WindowWidth;

                if (layoutWidth < 200)
                    layoutWidth = settingsManager.CanvasWidth;

                if (layoutWidth < 200)
                    layoutWidth = 1200;

                tabOffset.X += 188;
                tabRowHeight = Math.Max(tabRowHeight, 90);
                if (tabOffset.X + 178 > layoutWidth - 20)
                {
                    tabOffset.X = 20;
                    tabOffset.Y += tabRowHeight + 10;
                    tabRowHeight = 0;
                }
                tabOffsets[targetTab] = tabOffset;
                tabRowHeights[targetTab] = tabRowHeight;
            }
        }

        private WebStreamChip CreateWebStreamChip(Codeplug.WebStream stream)
        {
            WebStreamChip streamChip = new WebStreamChip
            {
                DisplayName = stream.Name?.Trim() ?? string.Empty,
                StreamUrl = stream.Url?.Trim() ?? string.Empty,
                AudioOutputKey = stream.Name?.Trim() ?? string.Empty,
                AudioManager = audioManager,
                AuthUsername = stream.AuthUsername?.Trim() ?? string.Empty,
                AuthPassword = stream.AuthPassword ?? string.Empty,
                IdleBackground = ParseWebStreamIdleBrush(stream.IdleColor)
            };

            bool hasSavedVolume = settingsManager.WebStreamVolumes.TryGetValue(streamChip.DisplayName, out double savedVolume);
            streamChip.SetInitialVolume(hasSavedVolume ? savedVolume : 1.0);
            streamChip.ApplyCurrentVolume();

            return streamChip;
        }

        private static Brush ParseWebStreamIdleBrush(string color)
        {
            if (string.IsNullOrWhiteSpace(color))
                return ChannelBox.BLUE_GRADIENT;

            try
            {
                return (Brush)new BrushConverter().ConvertFrom(color.Trim());
            }
            catch
            {
                Log.WriteLine($"Invalid web stream idleColor '{color}', using default stream color.");
                return ChannelBox.BLUE_GRADIENT;
            }
        }

        private void StopAllWebStreams()
        {
            foreach (WebStreamChip streamChip in GetAllWebStreamChips().ToList())
                streamChip.Stop();
        }

        private void StopAllTonePlayback()
        {
            foreach (ChannelBox channel in GetAllCanvases()
                .SelectMany(canvas => canvas.Children.OfType<ChannelBox>())
                .ToList())
            {
                StopTonePlaybackForChannel(channel, sendFallbackEndSignal: channel.PageState || channel.HoldState);
            }
        }

        private void ClearRuntimeSelectedResourcesForWidgetRebuild()
        {
            bool previousSuppressPersistence = suppressSelectedResourcePersistence;
            suppressSelectedResourcePersistence = true;
            try
            {
                selectedChannelsManager.ClearSelections();
            }
            finally
            {
                suppressSelectedResourcePersistence = previousSuppressPersistence;
            }
        }

        private IEnumerable<WebStreamChip> GetAllWebStreamChips()
        {
            return GetAllCanvases()
                .SelectMany(canvas => canvas.Children.OfType<WebStreamChip>());
        }

        private void WebStreamChip_VolumeChanged(object sender, double volume)
        {
            if (sender is WebStreamChip streamChip)
                settingsManager.UpdateWebStreamVolume(streamChip.DisplayName, volume);
        }

        private void RestoreSelectedWebStreams()
        {
            if (!settingsManager.RestoreSelectedChannelsOnStartup)
                return;

            if (settingsManager.SelectedWebStreams == null || settingsManager.SelectedWebStreams.Count == 0)
                return;

            HashSet<string> selectedStreams = new HashSet<string>(settingsManager.SelectedWebStreams, StringComparer.OrdinalIgnoreCase);
            foreach (WebStreamChip streamChip in GetAllWebStreamChips())
            {
                if (!selectedStreams.Contains(streamChip.DisplayName))
                    continue;

                if (settingsManager.WebStreamVolumes.TryGetValue(streamChip.DisplayName, out double savedVolume))
                    streamChip.SetInitialVolume(savedVolume);

                streamChip.ApplyCurrentVolume();
                streamChip.StartPlayback();
            }
        }

        /// <summary>
        /// Gets whether each card is selected, by its position key: a resource's cards on several tabs are selected separately.
        /// </summary>
        private Dictionary<string, bool> CaptureCardSelection()
        {
            var selection = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (ChannelBox card in GetPttResourceCards().Where(card => !card.IsLocalPlayback))
                selection[GetChannelPositionKey(card)] = card.IsSelected;
            return selection;
        }

        private List<string> CaptureActiveWebStreamNames()
        {
            return GetAllWebStreamChips()
                .Where(stream => stream.IsActive)
                .Select(stream => stream.DisplayName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private void RestoreRuntimeSelectedResourceSnapshot(
            IReadOnlyDictionary<string, bool> cardSelection,
            IEnumerable<string> activeWebStreamNames,
            HashSet<string> hiddenZoneNames)
        {
            if (cardSelection?.Values.Contains(true) == true)
            {
                bool previousSuppressPersistence = suppressSelectedResourcePersistence;
                suppressSelectedResourcePersistence = true;
                try
                {
                    foreach (ChannelBox channel in GetPttResourceCards().Where(card => !card.IsLocalPlayback))
                    {
                        if (!cardSelection.TryGetValue(GetChannelPositionKey(channel), out bool wasSelected) || !wasSelected)
                            continue;
                        if (channel.IsSelected)
                            continue;

                        channel.IsSelected = true;
                        selectedChannelsManager.AddSelectedChannel(channel);
                        channel.ApplyCurrentVolume();
                    }
                }
                finally
                {
                    suppressSelectedResourcePersistence = previousSuppressPersistence;
                }
            }

            HashSet<string> hiddenWebStreamNames = GetHiddenZoneWebStreamNames(hiddenZoneNames);
            HashSet<string> visibleActiveWebStreamNames = new HashSet<string>(
                (activeWebStreamNames ?? Enumerable.Empty<string>())
                    .Where(name => !string.IsNullOrWhiteSpace(name) && !hiddenWebStreamNames.Contains(name.Trim()))
                    .Select(name => name.Trim()),
                StringComparer.OrdinalIgnoreCase);

            foreach (WebStreamChip streamChip in GetAllWebStreamChips())
            {
                if (!visibleActiveWebStreamNames.Contains(streamChip.DisplayName) || streamChip.IsActive)
                    continue;

                if (settingsManager.WebStreamVolumes.TryGetValue(streamChip.DisplayName, out double savedVolume))
                    streamChip.SetInitialVolume(savedVolume);

                streamChip.ApplyCurrentVolume();
                streamChip.StartPlayback();
            }
        }

        private string GetTabDisplayName(TabItem tab)
        {
            if (tab == null)
                return "Tab 1";

            if (tab.Header is string name && !string.IsNullOrWhiteSpace(name))
                return name;

            string headerText = GetHeaderText(tab.Header as DependencyObject);
            if (!string.IsNullOrWhiteSpace(headerText))
                return headerText;

            return "Tab 1";
        }

        private string GetHeaderText(DependencyObject element)
        {
            if (element == null)
                return null;

            if (element is TextBlock textBlock && !string.IsNullOrWhiteSpace(textBlock.Text))
                return textBlock.Text;

            if (element is ContentControl contentControl)
            {
                if (contentControl.Content is string contentText && !string.IsNullOrWhiteSpace(contentText))
                    return contentText;

                if (contentControl.Content is DependencyObject contentElement)
                {
                    string text = GetHeaderText(contentElement);
                    if (!string.IsNullOrWhiteSpace(text))
                        return text;
                }
            }

            if (element is System.Windows.Controls.Panel panel)
            {
                foreach (UIElement child in panel.Children)
                {
                    string text = GetHeaderText(child);
                    if (!string.IsNullOrWhiteSpace(text))
                        return text;
                }
            }

            int childCount = VisualTreeHelper.GetChildrenCount(element);
            for (int i = 0; i < childCount; i++)
            {
                string text = GetHeaderText(VisualTreeHelper.GetChild(element, i));
                if (!string.IsNullOrWhiteSpace(text))
                    return text;
            }

            return null;
        }

        private List<string> GetAlertToneTabNames()
        {
            List<string> tabNames = resourceTabs.Items
                .OfType<TabItem>()
                .Where(tab => !IsHiddenZonesOverflowTab(tab))
                .Select(GetTabDisplayName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (tabNames.Count == 0)
                tabNames.Add("Tab 1");

            return tabNames;
        }

        private Dictionary<string, TabItem> GetTabLookup()
        {
            return resourceTabs.Items
                .OfType<TabItem>()
                .Where(tab => !IsHiddenZonesOverflowTab(tab))
                .GroupBy(GetTabDisplayName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        }

        private ToneboardWindow toneboardWindow;

        private void Toneboard_Click(object sender, RoutedEventArgs e)
        {
            if (toneboardWindow == null)
            {
                toneboardWindow = new ToneboardWindow(SendAlertTone, ManageAlertTones_Click,
                    (name, newName) => RenameToneboardTab(name, newName)) { Owner = this };
                toneboardWindow.GetToneTip = GetAlertToneTip;
                toneboardWindow.EditPage += EditToneboardPage;
                toneboardWindow.RemovePage += RemoveToneboardPage;
                toneboardWindow.SendPage += SendToneboardPageAsync;
                toneboardWindow.Closed += (_, _) => toneboardWindow = null;
                RefreshToneboard();
                toneboardWindow.Show();
            }

            if (toneboardWindow.WindowState == WindowState.Minimized)
                toneboardWindow.WindowState = WindowState.Normal;
            toneboardWindow.Activate();
        }

        private void LoadAlertToneWidgets(TabItem defaultTab = null)
        {
            List<SettingsManager.AlertToneConfig> tones = settingsManager.GetAlertToneConfigs();
            if (!isReloadingResources)
                RefreshToneboard(tones);
            if (!settingsManager.ShowAlertTones || Codeplug == null)
                return;

            Dictionary<string, TabItem> tabLookup = GetTabLookup();
            TabItem fallbackTab = defaultTab ?? resourceTabs.Items.OfType<TabItem>().FirstOrDefault();

            foreach (var tone in tones)
            {
                foreach (var placement in tone.MainTabs)
                {
                    string name = placement.Key;
                    if (name.Length > 0 && settingsManager.IsResourceZoneHidden(name))
                        continue;

                    if (!tabLookup.TryGetValue(name, out TabItem targetTab))
                    {
                        // Keep the single-tab fallback without piling multiple missing zones onto tab one.
                        if (tone.MainTabs.Count > 1)
                            continue;
                        targetTab = fallbackTab;
                    }

                    AlertTone chip = new AlertTone(tone.Id, tone.FilePath, tone.DisplayName) { PlacementTab = name };
                    chip.OnAlertTone += SendAlertTone;
                    chip.GetTip = GetAlertToneTip;
                    chip.SetPlaying(IsAlertToneButtonPlaying(tone.Id));
                    chip.MouseRightButtonDown += AlertTone_MouseRightButtonDown;
                    chip.MouseRightButtonUp += AlertTone_MouseRightButtonUp;
                    chip.MouseMove += AlertTone_MouseMove;
                    Canvas.SetLeft(chip, placement.Value.X);
                    Canvas.SetTop(chip, placement.Value.Y);
                    Canvas canvas = targetTab != null && tabCanvases.TryGetValue(targetTab, out Canvas assigned)
                        ? assigned : channelsCanvas;
                    canvas.Children.Add(chip);
                    if (targetTab != null)
                        elementToTabMap[chip] = targetTab;
                }
            }
        }

        private void ClearAlertToneWidgets()
        {
            foreach (Canvas canvas in GetAllCanvases())
            {
                List<AlertTone> tones = canvas.Children.OfType<AlertTone>().ToList();
                foreach (AlertTone tone in tones)
                {
                    canvas.Children.Remove(tone);
                    elementToTabMap.Remove(tone);
                }
            }
        }

        private void RefreshAlertToneWidgets()
        {
            RefreshToolbarAlertTones();
            ClearAlertToneWidgets();
            LoadAlertToneWidgets(resourceTabs.Items.OfType<TabItem>().FirstOrDefault());
        }

        /// <summary>
        /// 
        /// </summary>
        private void SelectedChannelsChanged()
        {
            foreach (ChannelBox channel in selectedChannelsManager.GetSelectedChannels().ToList())
            {
                if (channel.IsLocalPlayback)
                    continue;

                Codeplug.System system = Codeplug.GetSystemForChannel(channel.ConfiguredChannel);
                if (system == null)
                {
                    MessageBox.Show($"{channel.ChannelName} refers to an {INVALID_SYSTEM} {channel.SystemName}. {PLEASE_CHECK_CODEPLUG}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    channel.IsSelected = false;
                    selectedChannelsManager.RemoveSelectedChannel(channel);
                    continue;
                }

                Codeplug.Channel cpgChannel = channel.ConfiguredChannel;
                if (cpgChannel == null)
                {
                    // bryanb: this should actually never happen...
                    MessageBox.Show($"{channel.ChannelName} refers to an {INVALID_CODEPLUG_CHANNEL}. {PLEASE_CHECK_CODEPLUG}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    channel.IsSelected = false;
                    selectedChannelsManager.RemoveSelectedChannel(channel);
                    continue;
                }

                PeerSystem fne = fneSystemManager.GetFneSystem(system.Name);
                if (fne == null)
                {
                    if (TryHandleDisconnectedFneEndpoint(channel, system, $"Selected channel {channel.ChannelName}"))
                    {
                        channel.ApplyCurrentVolume();
                        continue;
                    }

                    MessageBox.Show($"{channel.ChannelName} has a {ERR_INVALID_FNE_REF}. {PLEASE_RESTART_CONSOLE}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    channel.IsSelected = false;
                    selectedChannelsManager.RemoveSelectedChannel(channel);
                    continue;
                }

                // is the channel selected?
                  if (channel.IsSelected)
                  {
                      channel.ApplyCurrentVolume();

                      // if the channel is configured for encryption request the key from the FNE
                      if (cpgChannel.HasEncryptionConfig() && cpgChannel.GetKeyId() != 0)
                      {
                          if (ApplyP25TransmitKey(channel, cpgChannel))
                              continue;

                          // DMR and NXDN use protocol-specific keyrings but share the FNE key service.
                          if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.NXDN &&
                              (cpgChannel.GetKeyRequestAlgoId() == 0 || HasNxdnKey(cpgChannel)))
                              continue;
                          if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.DMR)
                              continue;

                          if (isRestoringSelectedChannelsOnStartup)
                          {
                              QueueStartupKeyRequest(system.Name, cpgChannel.GetKeyRequestAlgoId(), cpgChannel.GetKeyId());
                          }
                          else if (GetFneConnectionEntry(system.Name)?.IsConnected == true)
                          {
                              TrySendMasterKeyRequest(fne, system, cpgChannel.GetKeyRequestAlgoId(), cpgChannel.GetKeyId());
                          }
                          else
                          {
                              Log.WriteWarning($"({system.Name}) Deferring key request for {channel.ChannelName} until FNE is connected.");
                              QueueStartupKeyRequest(system.Name, cpgChannel.GetKeyRequestAlgoId(), cpgChannel.GetKeyId());
                          }
                      }
                  }
            }

            if (!isRestoringSelectedChannelsOnStartup && !suppressSelectedResourcePersistence)
                PersistSelectedResourceState();
        }

        /// <summary>
        /// Selects the cards of the saved resources, if that option is on.
        /// </summary>
        /// <param name="cardSelection">On a reload, the cards there were: they stay as they were instead. Null at startup.</param>
        private void RestoreSelectedChannels(IReadOnlyDictionary<string, bool> cardSelection)
        {
            if (!settingsManager.RestoreSelectedChannelsOnStartup)
                return;

            if (settingsManager.SelectedChannels == null || settingsManager.SelectedChannels.Count == 0)
                return;

            isRestoringSelectedChannelsOnStartup = true;
            try
            {
                foreach (var canvas in GetAllCanvases())
                {
                    foreach (ChannelBox channel in canvas.Children.OfType<ChannelBox>())
                    {
                        if (channel.IsLocalPlayback || cardSelection?.ContainsKey(GetChannelPositionKey(channel)) == true)
                            continue;

                        string resourceKey = BuildChannelSelectionKey(channel);
                        if (settingsManager.SelectedChannels.Contains(resourceKey, StringComparer.OrdinalIgnoreCase) ||
                            settingsManager.SelectedChannels.Contains(channel.ChannelName, StringComparer.OrdinalIgnoreCase))
                        {
                            if (settingsManager.TryGetChannelVolume(channel.ChannelSettingsKey, channel.ChannelName, out double savedChannelVolume))
                                channel.SetInitialVolume(savedChannelVolume);

                            channel.IsSelected = true;
                            selectedChannelsManager.AddSelectedChannel(channel);
                            channel.ApplyCurrentVolume();
                        }
                    }
                }
            }
            finally
            {
                isRestoringSelectedChannelsOnStartup = false;
            }
        }
        /// <summary>
        /// Helper to reset channel states.
        /// </summary>
        /// <param name="e"></param>
        private void ResetChannel(ChannelBox e)
        {
            StopOperatorPtt(e);
            e.PatchForwardStreamId = 0;
            PatchForwardCall patchCall = e.PatchForward;
            if (patchCall != null)
            {
                e.PatchForward.IsEnded = true;
                callHistoryWindow?.TransmissionEnded(e.PatchForward.History);
                e.PatchForward = null;
            }
            lock (e.P25Sync)
            {
                if (e.TxStreamId != 0)
                    e.P25EndedStreamId = e.TxStreamId;
                e.P25FailedStreamId = 0;
                e.P25CryptoStreamId = 0;
                Array.Clear(e.P25TxMi);
                e.p25SeqNo = 0;
                e.p25N = 0;
                e.pktSeq = 0;
                e.ToneDetector.Reset();
            }
            lock (e.AnalogSync)
            {
                EndAnalogTransmission(e);
                e.AnalogFailedStreamId = 0;
                e.TxStreamId = 0;
            }
            lock (e.DmrSync)
            {
                EndDmrTransmission(e);
                e.DmrFailedStreamId = 0;
            }
            lock (e.NxdnSync)
            {
                EndNxdnTransmission(e);
                e.TxStreamId = 0;
                e.NxdnFailedStreamId = 0;
            }
            if (patchCall != null)
            {
                patchCall.AllSent = Task.WhenAll(e.AnalogEndTask, e.DmrEndTask, e.NxdnEndTask);
                patchCall.StopRecording?.Invoke(patchCall.AllSent);
            }
        }

        private static GeneratedTonePayload BuildChannelHoldTonePayload()
        {
            return BuildGeneratedTonePayload(
                new[] { GeneratedToneStep.Tone(GENERATED_HOLD_TONE_FREQUENCY_HZ, GENERATED_HOLD_TONE_MS) },
                GENERATED_HOLD_TONE_AMPLITUDE,
                ALERT_TONE_LEAD_IN_MS,
                ALERT_TONE_TAIL_MS);
        }

        private static GeneratedTonePayload BuildGeneratedTonePayload(
            IEnumerable<GeneratedToneStep> contentSteps,
            double amplitude,
            int leadInMs,
            int tailMs)
        {
            List<GeneratedToneStep> steps = new List<GeneratedToneStep>();

            if (leadInMs > 0)
                steps.Add(GeneratedToneStep.Silence(leadInMs));

            steps.AddRange((contentSteps ?? Enumerable.Empty<GeneratedToneStep>())
                .Where(step => step != null && step.DurationMs > 0));

            if (tailMs > 0)
                steps.Add(GeneratedToneStep.Silence(tailMs));

            if (steps.Count == 0)
                return new GeneratedTonePayload();

            ToneGenerator generator = new ToneGenerator();
            try
            {
                List<byte[]> buffers = new List<byte[]>();
                List<GeneratedToneStep> resolvedSteps = new List<GeneratedToneStep>();

                foreach (GeneratedToneStep step in steps)
                {
                    int byteCount = GetAlertToneByteCount(step.DurationMs);
                    byte[] stepPcm = BuildGeneratedToneStepPcm(generator, step, amplitude, byteCount);
                    buffers.Add(stepPcm);
                    resolvedSteps.Add(step);
                }

                byte[] pcmData = new byte[buffers.Sum(buffer => buffer.Length)];
                int offset = 0;
                foreach (byte[] buffer in buffers)
                {
                    Buffer.BlockCopy(buffer, 0, pcmData, offset, buffer.Length);
                    offset += buffer.Length;
                }

                if (pcmData.Length % PCM_SAMPLES_LENGTH != 0)
                {
                    int paddedLength = ((pcmData.Length + PCM_SAMPLES_LENGTH - 1) / PCM_SAMPLES_LENGTH) * PCM_SAMPLES_LENGTH;
                    Array.Resize(ref pcmData, paddedLength);
                }

                return new GeneratedTonePayload
                {
                    PcmData = pcmData,
                    P25ToneFrequenciesByFrame = BuildP25ToneFrequenciesByFrame(resolvedSteps, pcmData.Length),
                    SuppressP25ToneDetectionByFrame = BuildSuppressP25ToneDetectionByFrame(resolvedSteps, pcmData.Length)
                };
            }
            finally
            {
                generator.Dispose();
            }
        }

        private static byte[] BuildGeneratedToneStepPcm(
            ToneGenerator generator,
            GeneratedToneStep step,
            double amplitude,
            int byteCount)
        {
            if (step.IsSilence)
                return new byte[byteCount];

            double durationSeconds = byteCount / (double)ALERT_TONE_PCM_BYTES_PER_MS / 1000.0;
            byte[] pcmData = step.IsDualTone
                ? generator.GenerateDualTone(step.FrequencyHz, step.SecondaryFrequencyHz.Value, durationSeconds, amplitude)
                : generator.GenerateTone(step.FrequencyHz, durationSeconds, amplitude);
            if (pcmData.Length == byteCount)
                return pcmData;

            byte[] alignedData = new byte[byteCount];
            Buffer.BlockCopy(pcmData, 0, alignedData, 0, Math.Min(pcmData.Length, alignedData.Length));
            return alignedData;
        }

        private static ushort?[] BuildP25ToneFrequenciesByFrame(IReadOnlyList<GeneratedToneStep> steps, int pcmByteCount)
        {
            int frameCount = pcmByteCount / PCM_SAMPLES_LENGTH;
            ushort?[] frequencies = new ushort?[frameCount];

            for (int frame = 0; frame < frameCount; frame++)
            {
                GeneratedToneStep step = GetGeneratedToneStepForFrame(steps, frame);
                frequencies[frame] = step == null || step.IsSilence || step.IsDualTone
                    ? null
                    : (ushort)Math.Clamp((int)Math.Round(step.FrequencyHz), 1, 4000);
            }

            return frequencies;
        }

        private static bool[] BuildSuppressP25ToneDetectionByFrame(IReadOnlyList<GeneratedToneStep> steps, int pcmByteCount)
        {
            int frameCount = pcmByteCount / PCM_SAMPLES_LENGTH;
            bool[] suppress = new bool[frameCount];

            for (int frame = 0; frame < frameCount; frame++)
            {
                GeneratedToneStep step = GetGeneratedToneStepForFrame(steps, frame);
                suppress[frame] = step?.IsDualTone == true;
            }

            return suppress;
        }

        private static GeneratedToneStep GetGeneratedToneStepForFrame(IReadOnlyList<GeneratedToneStep> steps, int frameIndex)
        {
            if (steps == null || steps.Count == 0)
                return null;

            double frameCenterMs = ((frameIndex * PCM_SAMPLES_LENGTH) + (PCM_SAMPLES_LENGTH / 2.0)) / ALERT_TONE_PCM_BYTES_PER_MS;
            double elapsedMs = 0;

            foreach (GeneratedToneStep step in steps)
            {
                elapsedMs += step.DurationMs;
                if (frameCenterMs < elapsedMs)
                    return step;
            }

            return steps.LastOrDefault();
        }

        private static byte[] AddAlertToneTransmitPadding(byte[] pcmData)
        {
            if (pcmData == null || pcmData.Length == 0)
                return pcmData;

            // Keep padding aligned to the 20 ms vocoder frame size so silence does not split a frame with tone audio.
            int leadInBytes = GetAlertToneFrameAlignedByteCount(ALERT_TONE_LEAD_IN_MS);
            int tailBytes = GetAlertToneFrameAlignedByteCount(ALERT_TONE_TAIL_MS);
            byte[] paddedData = new byte[leadInBytes + pcmData.Length + tailBytes];
            Buffer.BlockCopy(pcmData, 0, paddedData, leadInBytes, pcmData.Length);
            return paddedData;
        }

        private static byte[] AddToneStackTransmitPadding(byte[] pcmData)
        {
            if (pcmData == null || pcmData.Length == 0)
                return pcmData;

            int leadInBytes = GetAlertToneFrameAlignedByteCount(TONE_STACK_LEAD_IN_MS);
            int tailBytes = GetAlertToneFrameAlignedByteCount(TONE_STACK_TAIL_MS);
            byte[] paddedData = new byte[leadInBytes + pcmData.Length + tailBytes];
            Buffer.BlockCopy(pcmData, 0, paddedData, leadInBytes, pcmData.Length);
            return paddedData;
        }

        private static int GetAlertToneFrameAlignedByteCount(int durationMs)
        {
            int byteCount = durationMs * ALERT_TONE_PCM_BYTES_PER_MS;
            return ((byteCount + PCM_SAMPLES_LENGTH - 1) / PCM_SAMPLES_LENGTH) * PCM_SAMPLES_LENGTH;
        }

        private static int GetAlertToneByteCount(double durationMs)
        {
            return Math.Max(0, (int)Math.Round(durationMs * ALERT_TONE_PCM_BYTES_PER_MS));
        }

        private static byte[] NormalizeAlertTonePcm(byte[] pcmData)
        {
            if (pcmData == null || pcmData.Length < 2)
                return pcmData;

            const double maxPcmAmplitude = 32768.0;
            int sampleCount = pcmData.Length / 2;
            double sumSquares = 0;
            int peak = 0;

            for (int i = 0; i + 1 < pcmData.Length; i += 2)
            {
                short sample = (short)(pcmData[i] | (pcmData[i + 1] << 8));
                int absSample = Math.Abs((int)sample);

                if (absSample > peak)
                    peak = absSample;

                double normalizedSample = sample / maxPcmAmplitude;
                sumSquares += normalizedSample * normalizedSample;
            }

            double rms = Math.Sqrt(sumSquares / sampleCount);
            if (rms < ALERT_TONE_MIN_RMS || peak == 0)
                return pcmData;

            double targetRms = DecibelsToLinear(ALERT_TONE_TARGET_RMS_DBFS);
            double peakCeiling = DecibelsToLinear(ALERT_TONE_PEAK_CEILING_DBFS);
            double peakLevel = peak / maxPcmAmplitude;

            // Use one transparent gain stage: raise quiet tones toward target RMS, but never above the peak ceiling.
            double gain = Math.Min(targetRms / rms, peakCeiling / peakLevel);
            if (Math.Abs(gain - 1.0) < 0.001)
                return pcmData;

            byte[] normalizedData = new byte[pcmData.Length];
            for (int i = 0; i + 1 < pcmData.Length; i += 2)
            {
                short sample = (short)(pcmData[i] | (pcmData[i + 1] << 8));
                double scaled = Math.Round(sample * gain);
                short normalizedSample = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, scaled));

                normalizedData[i] = (byte)(normalizedSample & 0xFF);
                normalizedData[i + 1] = (byte)((normalizedSample >> 8) & 0xFF);
            }

            if (pcmData.Length % 2 != 0)
                normalizedData[pcmData.Length - 1] = pcmData[pcmData.Length - 1];

            return normalizedData;
        }

        private static double DecibelsToLinear(double db)
        {
            return Math.Pow(10.0, db / 20.0);
        }

        private static byte[] PadPcmToFrameBoundary(byte[] pcmData)
        {
            if (pcmData == null || pcmData.Length == 0 || pcmData.Length % PCM_SAMPLES_LENGTH == 0)
                return pcmData;

            int totalChunks = (pcmData.Length + PCM_SAMPLES_LENGTH - 1) / PCM_SAMPLES_LENGTH;
            byte[] paddedData = new byte[totalChunks * PCM_SAMPLES_LENGTH];
            Buffer.BlockCopy(pcmData, 0, paddedData, 0, pcmData.Length);
            return paddedData;
        }

        private string GetToneTransmitKey(ChannelBox channel)
        {
            if (!string.IsNullOrWhiteSpace(channel?.AudioOutputKey))
                return channel.AudioOutputKey;

            return BuildChannelSelectionKey(channel);
        }

        /// <summary>
        /// Whether a tone is sending this card's stream. The tone key cannot tell, because a resource's cards share it.
        /// </summary>
        private bool IsToneStream(ChannelBox channel, uint streamId) => streamId != 0 &&
            gpioToneTransmissions.TryGetValue(channel, out var tone) && tone.StreamId == streamId;

        private CancellationTokenSource TryStartToneTransmitSession(ChannelBox channel)
        {
            if (isReloadingResources || isShuttingDown)
                return null;
            string key = GetToneTransmitKey(channel);
            if (string.IsNullOrWhiteSpace(key))
                return null;

            lock (toneTransmitSync)
            {
                if (activeToneTransmitCancels.ContainsKey(key))
                    return null;

                CancellationTokenSource cancelSource = new CancellationTokenSource();
                activeToneTransmitCancels[key] = cancelSource;
                toneTransmitCompletions[cancelSource] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                toneTransmitCards[cancelSource] = channel;
                return cancelSource;
            }
        }

        private void CompleteToneTransmitSession(ChannelBox channel, CancellationTokenSource cancelSource)
        {
            string key = GetToneTransmitKey(channel);
            lock (toneTransmitSync)
            {
                if (!string.IsNullOrWhiteSpace(key) &&
                    activeToneTransmitCancels.TryGetValue(key, out CancellationTokenSource currentCancelSource) &&
                    ReferenceEquals(currentCancelSource, cancelSource))
                {
                    activeToneTransmitCancels.Remove(key);
                }
                if (cancelSource != null)
                {
                    toneTransmitCards.Remove(cancelSource);
                    if (toneTransmitCompletions.Remove(cancelSource, out TaskCompletionSource completion))
                        completion.TrySetResult();
                }
            }

            cancelSource?.Dispose();
        }

        /// <summary>
        /// Registers an alert tone send that is loading its file, so the stop paths can cancel it.
        /// </summary>
        /// <param name="targets">The send's targets, as resolved when Send was clicked.</param>
        /// <param name="includeArmedGroups">Record which targets each armed alert tone group contributed,
        /// matched the same way as a playing tone's group session, so disarming a group can drop them.</param>
        /// <returns>The registration, or null while resources reload or the console shuts down.</returns>
        private PendingAlertToneSend BeginPendingAlertToneSend(IReadOnlyList<ChannelBox> targets, bool includeArmedGroups)
        {
            if (isReloadingResources || isShuttingDown)
                return null;

            PendingAlertToneSend pending = new PendingAlertToneSend();
            foreach (ChannelBox channel in targets)
            {
                string key = GetToneTransmitKey(channel);
                if (!string.IsNullOrWhiteSpace(key) && pending.TargetKeys.Add(key))
                    pending.TargetCards.Add(channel);
            }

            if (includeArmedGroups)
            {
                foreach (var group in activeAlertToneGroupTargets)
                {
                    HashSet<string> memberKeys = (group.Value ?? new List<SettingsManager.PatchTalkgroupMember>())
                        .Select(member => BuildPatchTargetKey(member.SystemName, member.Tgid))
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    HashSet<string> groupKeys = targets
                        .Where(channel => memberKeys.Contains(BuildPatchTargetKey(channel.ResourceSystemName, channel.DstId)))
                        .Select(GetToneTransmitKey)
                        .Where(key => !string.IsNullOrWhiteSpace(key))
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    if (groupKeys.Count > 0)
                        pending.GroupTargetKeys[group.Key] = groupKeys;
                }
            }

            lock (toneTransmitSync)
                pendingAlertToneSends.Add(pending);
            return pending;
        }

        /// <summary>
        /// Unregisters a loading send once its file is loaded, failed or was cancelled.
        /// </summary>
        /// <returns>The target keys still wanted, and whether the send was cancelled.</returns>
        private (HashSet<string> RemainingKeys, bool Cancelled) EndPendingAlertToneSend(PendingAlertToneSend pending)
        {
            HashSet<string> remaining;
            bool cancelled;
            lock (toneTransmitSync)
            {
                pendingAlertToneSends.Remove(pending);
                remaining = new HashSet<string>(pending.TargetKeys, StringComparer.OrdinalIgnoreCase);
                cancelled = pending.Cancel.IsCancellationRequested;
            }

            pending.Cancel.Dispose();
            return (remaining, cancelled);
        }

        /// <summary>
        /// Removes one target from every loading send; a send left without targets is cancelled.
        /// The caller holds <see cref="toneTransmitSync"/>.
        /// </summary>
        /// <param name="key">The target's tone transmit key.</param>
        /// <param name="card">Only sends going out on this card, or null for any card of the resource.</param>
        /// <returns>True when a loading send targeted <paramref name="key"/>.</returns>
        private bool CancelPendingAlertToneSendsForKeyLocked(string key, ChannelBox card)
        {
            bool found = false;
            foreach (PendingAlertToneSend pending in pendingAlertToneSends)
            {
                if ((card != null && !pending.TargetCards.Contains(card)) || !pending.TargetKeys.Remove(key))
                    continue;

                found = true;
                if (pending.TargetKeys.Count == 0)
                    pending.Cancel.Cancel();
            }

            return found;
        }

        /// <summary>
        /// Removes a disarmed alert tone group's targets from every loading send, as disarming cancels the
        /// group's legs of a playing tone; a send left without targets is cancelled. The caller holds
        /// <see cref="toneTransmitSync"/>.
        /// </summary>
        /// <returns>True when a loading send had targets from <paramref name="groupName"/>.</returns>
        private bool CancelPendingAlertToneSendsForGroupLocked(string groupName)
        {
            bool found = false;
            foreach (PendingAlertToneSend pending in pendingAlertToneSends)
            {
                if (!pending.GroupTargetKeys.Remove(groupName, out HashSet<string> groupKeys))
                    continue;

                found = true;
                foreach (string key in groupKeys)
                    pending.TargetKeys.Remove(key);
                if (pending.TargetKeys.Count == 0)
                    pending.Cancel.Cancel();
            }

            return found;
        }

        /// <summary>Cancels every loading alert tone send. The caller holds <see cref="toneTransmitSync"/>.</summary>
        private void CancelAllPendingAlertToneSendsLocked()
        {
            foreach (PendingAlertToneSend pending in pendingAlertToneSends)
            {
                pending.TargetKeys.Clear();
                pending.Cancel.Cancel();
            }
        }

        /// <summary>Whether a loading alert tone send targets <paramref name="key"/>. The caller holds <see cref="toneTransmitSync"/>.</summary>
        private bool IsAlertToneSendPendingLocked(string key)
        {
            return pendingAlertToneSends.Any(pending => pending.TargetKeys.Contains(key));
        }

        /// <summary>
        /// Stops a tone that is going out, or loading, for a card's resource.
        /// </summary>
        /// <param name="sendFallbackEndSignal">End the card's transmission when no tone was stopped.</param>
        /// <param name="ownToneOnly">Leave a tone alone that is going out from the resource's card on another tab. For
        /// cleanup of this card; an operator's stop ends it from either.</param>
        private bool StopTonePlaybackForChannel(ChannelBox channel, bool sendFallbackEndSignal, bool ownToneOnly = false)
        {
            if (channel == null)
                return false;

            bool cancelledActiveTone = false, onOtherCard = false;
            string key = GetToneTransmitKey(channel);

            lock (toneTransmitSync)
            {
                if (!string.IsNullOrWhiteSpace(key) &&
                    activeToneTransmitCancels.TryGetValue(key, out CancellationTokenSource cancelSource))
                {
                    onOtherCard = ownToneOnly && toneTransmitCards.GetValueOrDefault(cancelSource) != channel;
                    if (!onOtherCard)
                    {
                        cancelledActiveTone = true;
                        cancelSource.Cancel();
                    }
                }

                // a send still loading its file counts as this card's tone
                if (!string.IsNullOrWhiteSpace(key) && CancelPendingAlertToneSendsForKeyLocked(key, ownToneOnly ? channel : null))
                    cancelledActiveTone = true;
            }

            if (!onOtherCard)
                audioManager.StopOneShot(key);
            channel.VolumeMeterLevel = 0;

            if (!cancelledActiveTone && sendFallbackEndSignal)
                TrySendToneEndSignal(channel);

            return cancelledActiveTone;
        }

        private void TrySendToneEndSignal(ChannelBox channel)
        {
            if (channel == null)
                return;

            if (!TryResolveChannelEndpoint(channel, out Codeplug.Channel cpgChannel, out Codeplug.System system, out PeerSystem fne, out string endpointError))
            {
                Log.WriteWarning($"{endpointError} Tone stop end signal skipped.");
                return;
            }

            if (!IsFneSystemConnected(system.Name))
            {
                Log.WriteWarning($"Tone stop end signal skipped for {channel.ChannelName}; FNE system '{system.Name}' is disconnected.");
                return;
            }

            uint srcId = uint.Parse(cpgChannel.GetSourceRid(system));
            if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.P25)
                EndP25Transmission(channel, fne, cpgChannel, system, srcId, channel.TxStreamId, discardPending: true);
            else if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.DMR)
                EndDmrTransmission(channel);

            ResetChannel(channel);
        }

        /// <summary>
        /// Clears the UI-facing receive state for a channel and optionally resets the tracked slot status.
        /// </summary>
        private void ClearReceiveState(ChannelBox channel, SlotStatus slotStatus = null)
        {
            channel.RxHistory?.End(settingsManager.DarkMode, OwnsReceiveOutput(channel));
            channel.RxCall.End();
            channel.ReceiveCrypto.Reset();
            channel.DmrRx?.Dispose();
            channel.DmrRx = null;
            channel.NxdnRx?.Dispose();
            channel.NxdnRx = null;
            channel.IsReceiving = false;
            channel.IsReceivingEncrypted = false;
            channel.PeerId = 0;
            channel.RxStreamId = 0;
            channel.RxHistory = null;
            channel.AnalogRxInverter = null;
            channel.VolumeMeterLevel = 0;

            if (slotStatus != null)
            {
                slotStatus.RxRFS = 0;
                slotStatus.RxTGId = 0;
                slotStatus.RxStreamId = 0;
                slotStatus.RxType = FrameType.TERMINATOR;
                slotStatus.DMR_RxLC = null;
                slotStatus.DMR_RxPILC = null;
                slotStatus.RxTime = DateTime.Now;
            }
        }

        /// <summary>Closes the old call before its source, decoder or stream is replaced.</summary>
        private void EndReceiveCall(ChannelBox channel, Codeplug.System system, Codeplug.Channel config,
            SlotStatus status, DateTime endTime, bool discardAudio = false)
        {
            bool ownsOutput = OwnsReceiveOutput(channel);
            if (ownsOutput && channel.RxStreamId != 0 && system != null && config != null)
            {
                EndTarRxRecordingFromChannelState(system, config, channel, status, endTime);
                patchManager.HandleCallEnd(system.Name, config.Tgid, channel.RxStreamId);
                // The next call may reuse this stream ID and must warn again.
                patchForwardWarnings.Remove(BuildPatchTargetKey(system.Name, config.Tgid));
            }
            ClearReceiveState(channel, status);
            if (ownsOutput)
            {
                if (discardAudio)
                    audioManager.StopTalkgroupStream(channel.AudioOutputKey);
                else
                    audioManager.ReleaseTalkgroupStream(channel.AudioOutputKey);
            }
            UpdateTabAudioIndicatorForChannel(channel);
        }

        /// <summary>
        /// Stops local monitoring state for a deselected channel immediately.
        /// </summary>
        private void StopChannelMonitoring(ChannelBox channel)
        {
            if (channel == null)
                return;
            channel.ReleaseAllPttInputs();
            ReleasePttForCards((source, _) => source == channel);

            Codeplug.Channel cpgChannel = channel.ConfiguredChannel;
            Codeplug.System system = cpgChannel == null ? null : Codeplug?.GetSystemForChannel(channel.ConfiguredChannel);
            SlotStatus slotStatus = FindActiveReceiveStatus(channel, cpgChannel);

            bool ownsOutput = OwnsReceiveOutput(channel);
            // While the resource's card on another tab transmits, this one only ends what it carries itself.
            if (channel.TxStreamId != 0 || (ownsOutput && (channel.IsReceiving || !GetTransmittingCopies(channel).Any())))
                StopGroupTransmissionsForChannel(channel);
            StopTonePlaybackForChannel(channel, sendFallbackEndSignal: channel.PageState || channel.HoldState, ownToneOnly: true);
            EndTarRxRecordingFromChannelState(system, cpgChannel, channel, slotStatus, DateTime.Now);
            ClearReceiveState(channel, slotStatus);
            if (ownsOutput)
            {
                patchForwardWarnings.Remove(BuildPatchTargetKey(channel.ResourceSystemName, channel.DstId));
                audioManager.StopTalkgroupStream(channel.AudioOutputKey);
            }
            UpdateTabAudioIndicatorForChannel(channel);
        }

        private void SelectedChannelsManager_ChannelSelectionChanged(ChannelBox channel, bool isSelected)
        {
            if (channel == null)
                return;

            bool isPlaybackChannel = channel.IsLocalPlayback;
            if (isPlaybackChannel)
                return;

            if (!isSelected)
                StopChannelMonitoring(channel);
            QueuePatchPttRefresh();

            if (!isRestoringSelectedChannelsOnStartup && !suppressSelectedResourcePersistence)
                PersistSelectedResourceState();
        }

        /// <summary>
        /// Finds the active receive slot status that matches a channel's current receive stream.
        /// </summary>
        private SlotStatus FindActiveReceiveStatus(ChannelBox channel, Codeplug.Channel cpgChannel)
        {
            if (channel == null || cpgChannel == null)
                return null;

            if (systemStatuses.TryGetValue(BuildReceiveStatusKey(channel), out SlotStatus cardStatus))
                return cardStatus;

            string exactStatusKey = ResourceIdentity.Build(cpgChannel.System, cpgChannel.Tgid) +
                (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.NXDN ? "|nxdn" :
                 cpgChannel.GetChannelMode() == Codeplug.ChannelMode.Analog ? "|analog" : string.Empty);
            if (systemStatuses.TryGetValue(exactStatusKey, out SlotStatus exactStatus) &&
                (channel.RxStreamId == 0 || exactStatus.RxStreamId == channel.RxStreamId))
            {
                return exactStatus;
            }

            if (channel.RxStreamId == 0)
                return null;

            uint.TryParse(cpgChannel.Tgid, out uint talkgroupId);

            string resourcePrefix = ResourceIdentity.Build(cpgChannel.System, cpgChannel.Tgid);
            return systemStatuses.FirstOrDefault(kvp =>
                (string.Equals(kvp.Key, resourcePrefix, StringComparison.OrdinalIgnoreCase) ||
                 kvp.Key.StartsWith(resourcePrefix + "|slot:", StringComparison.OrdinalIgnoreCase)) &&
                kvp.Value.RxStreamId == channel.RxStreamId &&
                (talkgroupId == 0 || kvp.Value.RxTGId == talkgroupId)).Value;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="e"></param>
        private async void SendAlertTone(AlertTone e)
        {
            await ClickAlertToneButtonAsync(e.AlertToneId, e.AlertFilePath);
        }

        private void InitializeAlertToneScheduler()
        {
            alertToneScheduleTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromSeconds(15)
            };
            alertToneScheduleTimer.Tick += AlertToneScheduleTimer_Tick;
            alertToneScheduleTimer.Start();
        }

        private void ShutdownAlertToneScheduler()
        {
            if (alertToneScheduleTimer == null)
                return;

            alertToneScheduleTimer.Stop();
            alertToneScheduleTimer.Tick -= AlertToneScheduleTimer_Tick;
            alertToneScheduleTimer = null;
        }

        private async void AlertToneScheduleTimer_Tick(object sender, EventArgs e)
        {
            if (alertToneScheduleCheckInProgress || isShuttingDown || isReloadingResources || holdAnnouncements)
                return;

            // Announcements go out one after another. One that came due during a long one waited its turn and is
            // not missed, so its lateness is measured from when that one started.
            DateTimeOffset now = DateTimeOffset.Now;
            DateTimeOffset asOf = announcementsHeldUpSince ?? now;
            announcementsHeldUpSince = null;
            alertToneScheduleCheckInProgress = true;
            try
            {
                // Sleep holds announcements up too, but the ones due then are missed.
                if (await ProcessDueAlertToneSchedulesAsync(now, asOf) && !holdAnnouncements)
                    announcementsHeldUpSince = now;
            }
            finally
            {
                alertToneScheduleCheckInProgress = false;
            }
        }

        /// <summary>
        /// Sends the timed announcements that are due, and skips those that missed their time.
        /// </summary>
        /// <param name="now">Time of this check.</param>
        /// <param name="asOf">Time lateness is measured at: earlier than <paramref name="now"/> after a send that held up this check.</param>
        /// <returns>True if a send was attempted, which can have held up others.</returns>
        private async Task<bool> ProcessDueAlertToneSchedulesAsync(DateTimeOffset now, DateTimeOffset asOf)
        {
            if (Codeplug == null)
                return false;

            List<SettingsManager.AlertToneScheduleConfig> schedules = settingsManager.GetAlertToneScheduleConfigs();
            if (schedules.Count == 0)
                return false;

            DateTime nowLocal = now.LocalDateTime;
            SkipMissedAnnouncements(schedules, nowLocal, asOf);
            bool sendAttempted = false;
            foreach (string scheduleId in schedules
                .Where(schedule => schedule.Enabled && schedule.NextRunLocal <= nowLocal)
                .OrderBy(schedule => schedule.NextRunLocal).Select(schedule => schedule.Id).ToList())
            {
                if (isShuttingDown || isReloadingResources || holdAnnouncements)
                    break;

                // A send yields to the editor. Re-read each entry rather than saving an old list.
                schedules = settingsManager.GetAlertToneScheduleConfigs();
                SettingsManager.AlertToneScheduleConfig schedule = schedules.FirstOrDefault(item => item.Id == scheduleId);
                if (schedule == null || !schedule.Enabled || schedule.NextRunLocal > nowLocal)
                    continue;

                Dictionary<string, SettingsManager.AlertToneConfig> alertTones = settingsManager.GetAlertToneConfigs()
                    .Where(tone => !string.IsNullOrWhiteSpace(tone.Id))
                    .ToDictionary(tone => tone.Id, StringComparer.OrdinalIgnoreCase);
                if (!alertTones.TryGetValue(schedule.AlertToneId, out SettingsManager.AlertToneConfig alertTone) ||
                    string.IsNullOrWhiteSpace(alertTone.FilePath) ||
                    !File.Exists(alertTone.FilePath))
                {
                    schedule.Enabled = false;
                    settingsManager.SaveAlertToneScheduleConfigs(schedules);
                    Log.WriteWarning($"Timed announcement '{schedule.DisplayName}' disabled because its alert tone file is missing.");
                    continue;
                }

                // Nobody is watching an announcement go out, so never guess between two cards with the same ID.
                if (IsAmbiguousResourceKey(schedule.TargetResourceKey))
                {
                    schedule.Enabled = false;
                    settingsManager.SaveAlertToneScheduleConfigs(schedules);
                    string reason = $"Timed announcement '{schedule.DisplayName}' was turned off: more than one resource uses its saved system and talkgroup.";
                    Log.WriteWarning(reason);
                    ShowOperatorNotice(reason);
                    continue;
                }

                if (IsHiddenResourceTarget(schedule.TargetResourceKey))
                {
                    AdvanceAlertToneSchedule(schedule, nowLocal);
                    settingsManager.SaveAlertToneScheduleConfigs(schedules);
                    Log.WriteWarning($"Timed announcement '{schedule.DisplayName}' skipped because its target resource is on a hidden tab.");
                    continue;
                }

                ChannelBox targetChannel = FindAlertToneScheduleTarget(schedule.TargetResourceKey);
                if (targetChannel == null)
                {
                    schedule.Enabled = false;
                    settingsManager.SaveAlertToneScheduleConfigs(schedules);
                    Log.WriteWarning($"Timed announcement '{schedule.DisplayName}' disabled because its target resource was not found.");
                    continue;
                }

                // Consume this occurrence before awaiting audio so editor saves cannot rearm it.
                schedule.LastRunUtc = DateTime.UtcNow;
                AdvanceAlertToneSchedule(schedule, nowLocal);
                settingsManager.SaveAlertToneScheduleConfigs(schedules);
                sendAttempted = true;
                bool sent = await SendAlertToneAsync(alertTone.FilePath, forHold: false, targetChannel);
                if (sent)
                {
                    Log.WriteLine($"Timed announcement '{schedule.DisplayName}' sent to {targetChannel.ChannelName}.");
                }
                else
                {
                    // Preserve edits/deletions made while sending; only disable the claimed occurrence.
                    schedules = settingsManager.GetAlertToneScheduleConfigs();
                    SettingsManager.AlertToneScheduleConfig current = schedules.FirstOrDefault(item => item.Id == scheduleId);
                    if (current != null && current.LastRunUtc == schedule.LastRunUtc &&
                        current.NextRunLocal == schedule.NextRunLocal && current.Enabled == schedule.Enabled &&
                        current.Mode == schedule.Mode && current.RepeatMinutes == schedule.RepeatMinutes &&
                        current.AlertToneId == schedule.AlertToneId && current.TargetResourceKey == schedule.TargetResourceKey)
                    {
                        current.Enabled = false;
                        settingsManager.SaveAlertToneScheduleConfigs(schedules);
                    }
                    Log.WriteWarning($"Timed announcement '{schedule.DisplayName}' was not sent: no eligible resource completed the transmission. Check the target and schedule before retrying.");
                }
            }
            return sendAttempted;
        }

        /// <summary>
        /// Moves announcements that missed their time to their next run, or turns one-time ones off, without sending them.
        /// </summary>
        private void SkipMissedAnnouncements(List<SettingsManager.AlertToneScheduleConfig> schedules, DateTime nowLocal, DateTimeOffset asOf)
        {
            List<SettingsManager.AlertToneScheduleConfig> missed = schedules
                .Where(schedule => schedule.Enabled && schedule.NextRunLocal <= nowLocal &&
                    AnnouncementTiming.IsMissed(schedule.NextRunLocal, asOf, TimeZoneInfo.Local))
                .ToList();
            if (missed.Count == 0)
                return;

            string message = "Not sent because the time had passed: " +
                string.Join(", ", missed.Select(schedule => $"{schedule.DisplayName} ({schedule.NextRunLocal:g})"));
            foreach (SettingsManager.AlertToneScheduleConfig schedule in missed)
                AdvanceAlertToneSchedule(schedule, nowLocal);
            settingsManager.SaveAlertToneScheduleConfigs(schedules);
            Log.WriteWarning(message);
            ShowOperatorNotice(message);
        }

        private bool IsHiddenResourceTarget(string targetResourceKey)
        {
            if (string.IsNullOrWhiteSpace(targetResourceKey) || Codeplug?.Zones == null)
                return false;

            HashSet<string> hiddenZoneNames = GetHiddenResourceZoneSet();
            return GetHiddenZoneChannelKeys(hiddenZoneNames).Contains(targetResourceKey.Trim());
        }

        /// <summary>
        /// Determines whether a saved system/talkgroup key matches transmit resources that differ in mode or
        /// DMR slot. The same channel repeated on several tabs is one resource, not an ambiguity.
        /// </summary>
        private bool IsAmbiguousResourceKey(string resourceKey)
        {
            if (string.IsNullOrWhiteSpace(resourceKey))
                return false;

            return GetConfiguredChannels()
                .Where(channel => !channel.RxOnly &&
                    string.Equals(ResourceIdentity.Build(channel.System, channel.Tgid), resourceKey.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(channel => (Mode: channel.GetChannelMode(),
                    Slot: channel.GetChannelMode() == Codeplug.ChannelMode.DMR ? channel.Slot : 0))
                .Distinct()
                .Count() > 1;
        }

        /// <summary>
        /// Names a tone target, adding its mode and slot when another resource shares its system and talkgroup.
        /// </summary>
        private string DescribeToneTarget(ChannelBox channel, bool ambiguous)
        {
            Codeplug.Channel config = channel.ConfiguredChannel;
            string detail = !ambiguous || config == null ? string.Empty :
                config.GetChannelMode() == Codeplug.ChannelMode.DMR
                    ? $", DMR slot {config.Slot}"
                    : $", {config.GetChannelMode().ToString().ToUpperInvariant()}";
            return $"{channel.ChannelName} ({channel.ResourceSystemName} TG {channel.DstId}{detail})";
        }

        private ChannelBox FindAlertToneScheduleTarget(string targetResourceKey)
        {
            if (string.IsNullOrWhiteSpace(targetResourceKey))
                return null;

            return GetAllCanvases()
                .SelectMany(canvas => canvas.Children.OfType<ChannelBox>())
                .FirstOrDefault(channel =>
                    IsAlertToneScheduleTargetEligible(channel) &&
                    string.Equals(BuildChannelSelectionKey(channel), targetResourceKey, StringComparison.OrdinalIgnoreCase));
        }

        private static void AdvanceAlertToneSchedule(SettingsManager.AlertToneScheduleConfig schedule, DateTime nowLocal)
        {
            if (!string.Equals(schedule.Mode, SettingsManager.ALERT_TONE_SCHEDULE_MODE_RECURRING, StringComparison.OrdinalIgnoreCase))
            {
                schedule.Enabled = false;
                return;
            }

            double repeatMinutes = Math.Max(SettingsManager.ALERT_TONE_SCHEDULE_MIN_REPEAT_MINUTES, schedule.RepeatMinutes);
            DateTime nextRun = schedule.NextRunLocal;
            do
            {
                nextRun = nextRun.AddMinutes(repeatMinutes);
            }
            while (nextRun <= nowLocal);

            schedule.NextRunLocal = nextRun;
            schedule.RepeatMinutes = repeatMinutes;
        }

        private async Task SendGeneratedHoldToneAsync(IEnumerable<ChannelBox> channels)
        {
            try
            {
                GeneratedTonePayload payload = BuildChannelHoldTonePayload();
                await SendGeneratedTonePayloadAsync(
                    payload,
                    channels,
                    "HOLD TONE",
                    clearPageStateAfterSend: false,
                    sendStartSignal: true,
                    "Channel Hold",
                    forHold: true);
            }
            catch (Exception ex)
            {
                RefuseTransmit(null, $"The channel marker was not sent: {ex.Message}");
                Log.StackTrace(ex, false);
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="filePath"></param>
        /// <param name="forHold"></param>
        /// <param name="targetChannel"></param>
        private void SendAlertTone(string filePath, bool forHold = false, ChannelBox targetChannel = null)
        {
            _ = SendAlertToneAsync(filePath, forHold, targetChannel);
        }

        private async Task<bool> SendAlertToneAsync(string filePath, bool forHold = false, ChannelBox targetChannel = null,
            AlertToneButtonSend buttonSend = null)
        {
            if (!Dispatcher.CheckAccess())
            {
                return await await Dispatcher.InvokeAsync(() => SendAlertToneAsync(filePath, forHold, targetChannel, buttonSend));
            }

            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                RefuseTransmit("NO TONE FILE", "The alert tone was not sent: its file is not set or was not found.", targetChannel);
                return false;
            }

            // the targets are the selection when Send was clicked, not when loading ends; for an alert tone
            // that includes the armed group members, which GetAlertToneRequestedChannels adds
            bool includeArmedGroups = !forHold && targetChannel == null;
            (List<ChannelBox> route, bool isArmed) = GetAlertToneRequestedChannels(forHold, targetChannel);
            List<ChannelBox> requested = route
                .Where(channel => channel != null)
                .Distinct()
                .ToList();
            if (requested.Count == 0)
            {
                RefuseTransmit(null, isArmed ? "No armed resource can transmit."
                    : "Arm or Ctrl + click a resource before sending tones.");
                return false;
            }

            // decoding a long capture takes a while: load off the UI thread, cancellable by the tone stop paths
            PendingAlertToneSend pending = BeginPendingAlertToneSend(requested, includeArmedGroups);
            if (pending == null)
                return false;
            if (buttonSend != null)
                buttonSend.Pending = pending;

            GeneratedTonePayload payload = null;
            HashSet<string> remainingKeys;
            bool cancelled;
            try
            {
                CancellationToken loadToken = pending.Cancel.Token;
                payload = await Task.Run(() => LoadCustomAlertTonePayload(filePath, loadToken), loadToken);
            }
            catch (OperationCanceledException)
            {
                // reported below with the other cancellations
            }
            catch (Exception ex)
            {
                if (buttonSend != null)
                    buttonSend.Pending = null;
                EndPendingAlertToneSend(pending);
                RefuseTransmit("TONE NOT SENT", $"The alert tone was not sent: {ex.Message}", targetChannel);
                Log.StackTrace(ex, false);
                return false;
            }

            if (buttonSend != null)
                buttonSend.Pending = null;
            (remainingKeys, cancelled) = EndPendingAlertToneSend(pending);

            // a target stopped while loading clears its alert tone selection, as a stopped tone does
            List<ChannelBox> targets = new List<ChannelBox>();
            foreach (ChannelBox channel in requested)
            {
                if (!cancelled && payload != null && remainingKeys.Contains(GetToneTransmitKey(channel)))
                    targets.Add(channel);
                else if (!forHold)
                    channel.PageState = false;
            }

            if (targets.Count == 0)
            {
                Log.WriteLine($"Alert tone '{Path.GetFileName(filePath)}' cancelled while loading.");
                return false;
            }

            payload.ButtonSend = buttonSend;
            if (!isArmed)
                payload.CardMessage = requested.Count > 1 ? "TONE ON PATCH" : "TONE ON PRIMARY";

            try
            {
                return await SendGeneratedTonePayloadAsync(
                    payload,
                    targets,
                    "ALRT TONE",
                    clearPageStateAfterSend: !forHold,
                    sendStartSignal: !forHold,
                    "Alert Tone",
                    includeArmedGroups: includeArmedGroups,
                    armedGroupTargetsResolved: true);
            }
            catch (Exception ex)
            {
                RefuseTransmit("TONE NOT SENT", $"The alert tone was not sent: {ex.Message}", targetChannel);
                Log.StackTrace(ex, false);
                return false;
            }
        }

        /// <summary>
        /// Loads a custom alert tone: a WAV file, or a raw P25 capture (.imbe) whose codewords P25
        /// channels transmit unchanged.
        /// </summary>
        /// <param name="filePath">Alert tone file path.</param>
        /// <param name="cancellationToken">Stops decoding a capture part way.</param>
        /// <returns>Padded, normalized PCM and, for a capture, the codeword for each of its frames.</returns>
        private static GeneratedTonePayload LoadCustomAlertTonePayload(string filePath, CancellationToken cancellationToken)
        {
            if (!P25CapturedTone.IsCaptureFile(filePath))
            {
                GeneratedTonePayload wav = new GeneratedTonePayload { PcmData = LoadCustomAlertTonePcm(filePath), GpioTrigger = ConsoleGpioTrigger.AlertToneTx };
                cancellationToken.ThrowIfCancellationRequested();
                return wav;
            }

            P25CapturedTone capture = P25CapturedTone.Load(filePath, cancellationToken);

            // the decoded audio (local monitor, volume meter, non-P25 channels) is prepared like a WAV tone;
            // padding is whole frames, so codeword i stays aligned with its frame after the lead-in
            byte[] pcmData = NormalizeAlertTonePcm(capture.Pcm);
            int leadInFrames = GetAlertToneFrameAlignedByteCount(ALERT_TONE_LEAD_IN_MS) / PCM_SAMPLES_LENGTH;
            pcmData = PadPcmToFrameBoundary(AddAlertToneTransmitPadding(pcmData));

            byte[][] imbeFrames = new byte[pcmData.Length / PCM_SAMPLES_LENGTH][];
            for (int i = 0; i < capture.Codewords.Length && leadInFrames + i < imbeFrames.Length; i++)
                imbeFrames[leadInFrames + i] = capture.Codewords[i];

            return new GeneratedTonePayload { PcmData = pcmData, GpioTrigger = ConsoleGpioTrigger.AlertToneTx, P25ImbeFramesByFrame = imbeFrames };
        }

        private static byte[] LoadCustomAlertTonePcm(string filePath) =>
            PadPcmToFrameBoundary(AddAlertToneTransmitPadding(ReadAlertToneWav(filePath)));

        /// <summary>
        /// Reads a WAV tone, normalized but without the padding a transmission needs.
        /// </summary>
        private static byte[] ReadAlertToneWav(string filePath)
        {
            byte[] pcmData;

            using (var waveReader = new WaveFileReader(filePath))
            {
                if (waveReader.WaveFormat.Encoding != WaveFormatEncoding.Pcm ||
                    waveReader.WaveFormat.SampleRate != 8000 ||
                    waveReader.WaveFormat.BitsPerSample != 16 ||
                    waveReader.WaveFormat.Channels != 1)
                {
                    throw new InvalidOperationException("The alert tone must be PCM 16-bit, Mono, 8000Hz format.");
                }

                using (MemoryStream ms = new MemoryStream())
                {
                    waveReader.CopyTo(ms);
                    pcmData = ms.ToArray();
                }
            }

            return NormalizeAlertTonePcm(pcmData);
        }

        private (List<ChannelBox> Channels, bool IsArmed) GetAlertToneRequestedChannels(bool forHold, ChannelBox targetChannel = null)
        {
            if (targetChannel != null)
                return (new List<ChannelBox> { targetChannel }, true);

            if (forHold)
            {
                return (selectedChannelsManager.GetSelectedChannels()
                    .Where(channel => channel.HoldState)
                    .ToList(), true);
            }

            return GetAlertToneRoute();
        }

        private List<ChannelBox> ResolveAlertToneTransmitTargets(IEnumerable<ChannelBox> requestedChannels)
        {
            Dictionary<string, ChannelBox> targets = new Dictionary<string, ChannelBox>(StringComparer.OrdinalIgnoreCase);

            foreach (ChannelBox sourceChannel in requestedChannels ?? Enumerable.Empty<ChannelBox>())
            {
                if (sourceChannel == null)
                    continue;
                if (sourceChannel.IsLocalPlayback)
                    continue;

                AddAlertToneTarget(targets, sourceChannel);
            }

            return targets.Values.ToList();
        }

        private List<ChannelBox> GetActiveAlertToneGroupTargetChannels()
        {
            Dictionary<string, ChannelBox> targets = new Dictionary<string, ChannelBox>(StringComparer.OrdinalIgnoreCase);

            foreach (SettingsManager.PatchTalkgroupMember member in activeAlertToneGroupTargets.Values
                .SelectMany(members => members ?? new List<SettingsManager.PatchTalkgroupMember>()))
            {
                if (string.IsNullOrWhiteSpace(member?.SystemName) || string.IsNullOrWhiteSpace(member?.Tgid))
                    continue;
                if (!TryResolvePatchEndpoint(member.SystemName, member.Tgid, out ChannelBox channelBox, out _, out _, out _))
                    continue;

                AddAlertToneTarget(targets, channelBox);
            }

            return targets.Values.ToList();
        }

        private bool IsAlertToneGroupTargetStillActive(SettingsManager.PatchTalkgroupMember member)
        {
            if (member == null)
                return false;

            string memberKey = BuildPatchTargetKey(member.SystemName, member.Tgid);
            return activeAlertToneGroupTargets.Values
                .SelectMany(members => members ?? new List<SettingsManager.PatchTalkgroupMember>())
                .Any(activeMember => BuildPatchTargetKey(activeMember.SystemName, activeMember.Tgid)
                    .Equals(memberKey, StringComparison.OrdinalIgnoreCase));
        }

        private void AddAlertToneTarget(Dictionary<string, ChannelBox> targets, ChannelBox channel)
        {
            if (!IsGroupTransmitAllowed(channel))
                return;

            string key = BuildPatchTargetKey(channel.ResourceSystemName, channel.DstId);
            if (!targets.ContainsKey(key))
                targets[key] = channel;
        }

        private static bool IsGroupTransmitAllowed(ChannelBox channel)
        {
            return channel != null && channel.IsSelected && channel.IsEnabledForTransmit && !channel.IsLocalPlayback &&
                !channel.IsRxOnly && channel.ConfiguredChannel?.RxOnly != true;
        }

        private async Task<bool> SendToneStackAsync(
            IEnumerable<SettingsManager.TonePresetStep> steps,
            IEnumerable<ChannelBox> requestedChannels,
            string logLabel,
            bool clearPageStateAfterSend,
            bool sendStartSignal)
        {
            List<SettingsManager.TonePresetStep> toneSteps = NormalizeToneStackSteps(steps);
            if (toneSteps.Count == 0)
            {
                MessageBox.Show("Tone preset has no valid steps.", "QCII", MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }

            byte[] pcmData = BuildToneStackPcm(toneSteps);
            return await SendGeneratedTonePcmAsync(
                pcmData,
                requestedChannels,
                logLabel,
                clearPageStateAfterSend,
                sendStartSignal,
                "QCII",
                ConsoleGpioTrigger.QciiTx,
                includeArmedGroups: clearPageStateAfterSend);
        }

        private async Task<bool> SendGeneratedTonePcmAsync(
            byte[] pcmData,
            IEnumerable<ChannelBox> requestedChannels,
            string logLabel,
            bool clearPageStateAfterSend,
            bool sendStartSignal,
            string messageTitle,
            ConsoleGpioTrigger gpioTrigger,
            bool includeArmedGroups = false)
        {
            return await SendGeneratedTonePayloadAsync(
                new GeneratedTonePayload { PcmData = pcmData, GpioTrigger = gpioTrigger },
                requestedChannels,
                logLabel,
                clearPageStateAfterSend,
                sendStartSignal,
                messageTitle,
                includeArmedGroups: includeArmedGroups);
        }

        private async Task<bool> SendGeneratedTonePayloadAsync(
            GeneratedTonePayload payload,
            IEnumerable<ChannelBox> requestedChannels,
            string logLabel,
            bool clearPageStateAfterSend,
            bool sendStartSignal,
            string messageTitle,
            bool forHold = false,
            bool includeArmedGroups = false,
            bool armedGroupTargetsResolved = false)
        {
            if (payload?.PcmData == null || payload.PcmData.Length == 0)
                return false;

            List<ChannelBox> requested = (requestedChannels ?? Enumerable.Empty<ChannelBox>())
                .Where(channel => channel != null)
                .ToList();
            // a caller that resolved armed group members earlier (when Send was clicked) passes them in requestedChannels
            if (includeArmedGroups && !armedGroupTargetsResolved)
                requested.AddRange(GetActiveAlertToneGroupTargetChannels());

            if (requested.Count == 0)
            {
                MessageBox.Show("Select a resource before sending tones.", messageTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }

            List<ChannelBox> channelsToProcess = ResolveAlertToneTransmitTargets(requested);

            List<ToneTransmitTarget> targets = new List<ToneTransmitTarget>();
            foreach (ChannelBox channel in channelsToProcess)
            {
                if (channel.IsLocalPlayback)
                    continue;
                if (forHold && (!channel.IsEnabled || channel.IsReceiving || channel.PttState || channel.PageState || GetTransmittingCopies(channel).Any()))
                    continue;

                if (!TryResolveChannelEndpoint(channel, out Codeplug.Channel cpgChannel, out Codeplug.System system, out PeerSystem fne, out string endpointError))
                {
                    Log.WriteLine($"{endpointError} {ERR_SKIPPING_AUDIO}.");
                    if (TryHandleDisconnectedFneEndpoint(channel, system, $"Tone target {channel.ChannelName}"))
                    {
                        channel.PageState = false;
                        continue;
                    }

                    channel.IsSelected = false;
                    selectedChannelsManager.RemoveSelectedChannel(channel);
                    continue;
                }

                Action<ChannelBox> rollback = forHold
                    ? current => current.HoldState = false
                    : current => current.PageState = false;
                if (!ValidateFneConnectionAvailable(system.Name, channel, rollback))
                    continue;

                if (!ValidateTalkgroupAvailability(fne, cpgChannel, channel, rollback))
                    continue;

                if (!ValidateP25Transmit(cpgChannel, channel))
                {
                    rollback(channel);
                    continue;
                }

                if (channel.TxStreamId != 0)
                {
                    Log.WriteWarning($"{channel.ChannelName} CHANNEL already has active stream {channel.TxStreamId}; skipping tone stack.");
                    continue;
                }
                if (GetTransmittingCopies(channel).Any())
                {
                    Log.WriteWarning($"{channel.ChannelName} is already transmitting from its card on another tab; skipping tone stack.");
                    RefuseTransmit("TG IN USE", TG_IN_USE_MESSAGE, channel);
                    continue;
                }

                targets.Add(new ToneTransmitTarget
                {
                    Channel = channel,
                    CodeplugChannel = cpgChannel,
                    CodeplugSystem = system,
                    Fne = fne
                });
            }

            List<ToneTransmitGroupSession> groups = includeArmedGroups
                ? BeginToneTransmitGroups(channelsToProcess)
                : new List<ToneTransmitGroupSession>();
            try
            {
                if (targets.Count == 0)
                {
                    Log.WriteWarning($"{logLabel} skipped: no eligible transmit resources.");
                    return false;
                }

                ApplyRxPlaybackMuteForTransmitStart();
                bool[] results = await Task.WhenAll(targets.Select(target => TransmitTonePayloadToTargetAsync(payload, target, logLabel, clearPageStateAfterSend, sendStartSignal, groups)));
                return results.Any(sent => sent);
            }
            finally
            {
                CompleteToneTransmitGroups(groups);
            }
        }

        private List<ToneTransmitGroupSession> BeginToneTransmitGroups(IEnumerable<ChannelBox> channels)
        {
            List<ToneTransmitGroupSession> sessions = new List<ToneTransmitGroupSession>();
            foreach (var group in activeAlertToneGroupTargets)
            {
                if (activeToneTransmitGroups.ContainsKey(group.Key))
                    continue;

                HashSet<string> memberKeys = group.Value.Select(member => BuildPatchTargetKey(member.SystemName, member.Tgid))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                HashSet<ChannelBox> targets = channels.Where(channel => memberKeys.Contains(
                    BuildPatchTargetKey(channel.ResourceSystemName, channel.DstId))).ToHashSet();
                if (targets.Count == 0)
                    continue;

                ToneTransmitGroupSession session = new ToneTransmitGroupSession
                {
                    GroupName = group.Key, Members = group.Value, Targets = targets
                };
                sessions.Add(session);
                activeToneTransmitGroups[group.Key] = session;
                patchGroupsWindow.SetAlertToneTransmitting(group.Key, true);
            }
            return sessions;
        }

        private void CompleteToneTransmitGroups(IEnumerable<ToneTransmitGroupSession> groups)
        {
            foreach (ToneTransmitGroupSession group in groups)
            {
                if (activeToneTransmitGroups.TryGetValue(group.GroupName, out var current) && ReferenceEquals(current, group))
                    activeToneTransmitGroups.Remove(group.GroupName);

                // An operator may have rearmed the group while the previous tone was stopping.
                if (activeAlertToneGroupTargets.TryGetValue(group.GroupName, out var members) && ReferenceEquals(members, group.Members))
                {
                    activeAlertToneGroupTargets.Remove(group.GroupName);
                    patchGroupsWindow.SetAlertToneTransmitting(group.GroupName, false);
                }
            }
        }

        private static List<SettingsManager.TonePresetStep> NormalizeToneStackSteps(IEnumerable<SettingsManager.TonePresetStep> steps)
        {
            return (steps ?? Enumerable.Empty<SettingsManager.TonePresetStep>())
                .Where(step => step != null)
                .Select(step =>
                {
                    bool isHold = IsTonePresetHoldStep(step);
                    return new SettingsManager.TonePresetStep
                    {
                        Kind = isHold ? SettingsManager.TONE_PRESET_STEP_KIND_HOLD : SettingsManager.TONE_PRESET_STEP_KIND_TONE,
                        FrequencyHz = isHold ? 0 : Math.Clamp(step.FrequencyHz, 1, 4000),
                        DurationSeconds = Math.Clamp(
                            step.DurationSeconds,
                            SettingsManager.TONE_PRESET_MIN_DURATION_SECONDS,
                            SettingsManager.TONE_PRESET_MAX_DURATION_SECONDS)
                    };
                })
                .ToList();
        }

        private static bool IsTonePresetHoldStep(SettingsManager.TonePresetStep step)
        {
            return string.Equals(step?.Kind, SettingsManager.TONE_PRESET_STEP_KIND_HOLD, StringComparison.OrdinalIgnoreCase);
        }

        private static byte[] BuildToneStackPcm(IEnumerable<SettingsManager.TonePresetStep> steps)
        {
            ToneGenerator generator = new ToneGenerator();
            try
            {
                List<byte[]> toneBuffers = steps
                    .Select(step => BuildToneStackStepPcm(generator, step))
                    .Where(buffer => buffer?.Length > 0)
                    .ToList();

                if (toneBuffers.Count == 0)
                    return Array.Empty<byte>();

                int totalLength = toneBuffers.Sum(buffer => buffer.Length);
                byte[] combinedAudio = new byte[totalLength];
                int offset = 0;
                foreach (byte[] toneBuffer in toneBuffers)
                {
                    Buffer.BlockCopy(toneBuffer, 0, combinedAudio, offset, toneBuffer.Length);
                    offset += toneBuffer.Length;
                }

                combinedAudio = NormalizeAlertTonePcm(combinedAudio);
                combinedAudio = AddToneStackTransmitPadding(combinedAudio);

                int totalChunks = (combinedAudio.Length + PCM_SAMPLES_LENGTH - 1) / PCM_SAMPLES_LENGTH;
                if (combinedAudio.Length % PCM_SAMPLES_LENGTH == 0)
                    return combinedAudio;

                byte[] paddedAudio = new byte[totalChunks * PCM_SAMPLES_LENGTH];
                Buffer.BlockCopy(combinedAudio, 0, paddedAudio, 0, combinedAudio.Length);
                return paddedAudio;
            }
            finally
            {
                generator.Dispose();
            }
        }

        private static byte[] BuildToneStackStepPcm(ToneGenerator generator, SettingsManager.TonePresetStep step)
        {
            if (step == null)
                return Array.Empty<byte>();

            if (!IsTonePresetHoldStep(step))
                return generator.GenerateTone(step.FrequencyHz, step.DurationSeconds);

            int durationMs = Math.Max(1, (int)Math.Round(step.DurationSeconds * 1000));
            return new byte[GetAlertToneFrameAlignedByteCount(durationMs)];
        }

        private async Task<bool> SendDtmfStackAsync(
            IEnumerable<SettingsManager.DtmfPresetStep> steps,
            IEnumerable<ChannelBox> requestedChannels,
            string logLabel,
            bool clearPageStateAfterSend,
            bool sendStartSignal)
        {
            List<SettingsManager.DtmfPresetStep> dtmfSteps = NormalizeDtmfStackSteps(steps);
            if (dtmfSteps.Count == 0)
            {
                MessageBox.Show("DTMF preset has no valid steps.", "DTMF", MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }

            byte[] pcmData = BuildDtmfStackPcm(dtmfSteps);
            return await SendGeneratedTonePcmAsync(
                pcmData,
                requestedChannels,
                logLabel,
                clearPageStateAfterSend,
                sendStartSignal,
                "DTMF",
                ConsoleGpioTrigger.DtmfTx,
                includeArmedGroups: clearPageStateAfterSend);
        }

        private static List<SettingsManager.DtmfPresetStep> NormalizeDtmfStackSteps(IEnumerable<SettingsManager.DtmfPresetStep> steps)
        {
            return (steps ?? Enumerable.Empty<SettingsManager.DtmfPresetStep>())
                .Where(step => step != null)
                .Select(step =>
                {
                    bool isHold = IsDtmfHoldStep(step);
                    return new SettingsManager.DtmfPresetStep
                    {
                        Kind = isHold ? SettingsManager.TONE_PRESET_STEP_KIND_HOLD : SettingsManager.DTMF_PRESET_STEP_KIND_DIGIT,
                        Digit = isHold ? string.Empty : NormalizeDtmfDigit(step.Digit),
                        DurationSeconds = Math.Clamp(
                            step.DurationSeconds,
                            SettingsManager.TONE_PRESET_MIN_DURATION_SECONDS,
                            SettingsManager.TONE_PRESET_MAX_DURATION_SECONDS)
                    };
                })
                .ToList();
        }

        private static bool IsDtmfHoldStep(SettingsManager.DtmfPresetStep step)
        {
            return string.Equals(step?.Kind, SettingsManager.TONE_PRESET_STEP_KIND_HOLD, StringComparison.OrdinalIgnoreCase);
        }

        private static byte[] BuildDtmfStackPcm(IEnumerable<SettingsManager.DtmfPresetStep> steps)
        {
            ToneGenerator generator = new ToneGenerator();
            try
            {
                List<byte[]> toneBuffers = steps
                    .Select(step => BuildDtmfStackStepPcm(generator, step))
                    .Where(buffer => buffer?.Length > 0)
                    .ToList();

                if (toneBuffers.Count == 0)
                    return Array.Empty<byte>();

                int totalLength = toneBuffers.Sum(buffer => buffer.Length);
                byte[] combinedAudio = new byte[totalLength];
                int offset = 0;
                foreach (byte[] toneBuffer in toneBuffers)
                {
                    Buffer.BlockCopy(toneBuffer, 0, combinedAudio, offset, toneBuffer.Length);
                    offset += toneBuffer.Length;
                }

                combinedAudio = NormalizeAlertTonePcm(combinedAudio);
                combinedAudio = AddToneStackTransmitPadding(combinedAudio);

                int totalChunks = (combinedAudio.Length + PCM_SAMPLES_LENGTH - 1) / PCM_SAMPLES_LENGTH;
                if (combinedAudio.Length % PCM_SAMPLES_LENGTH == 0)
                    return combinedAudio;

                byte[] paddedAudio = new byte[totalChunks * PCM_SAMPLES_LENGTH];
                Buffer.BlockCopy(combinedAudio, 0, paddedAudio, 0, combinedAudio.Length);
                return paddedAudio;
            }
            finally
            {
                generator.Dispose();
            }
        }

        private static byte[] BuildDtmfStackStepPcm(ToneGenerator generator, SettingsManager.DtmfPresetStep step)
        {
            if (step == null)
                return Array.Empty<byte>();

            if (IsDtmfHoldStep(step))
            {
                int durationMs = Math.Max(1, (int)Math.Round(step.DurationSeconds * 1000));
                return new byte[GetAlertToneFrameAlignedByteCount(durationMs)];
            }

            if (!TryGetDtmfFrequencies(NormalizeDtmfDigit(step.Digit), out double lowFrequency, out double highFrequency))
                return Array.Empty<byte>();

            return generator.GenerateDualTone(lowFrequency, highFrequency, step.DurationSeconds);
        }

        private static string NormalizeDtmfDigit(string digit)
        {
            string normalizedDigit = (digit ?? string.Empty).Trim().ToUpperInvariant();
            if (normalizedDigit.Length > 1)
                normalizedDigit = normalizedDigit.Substring(0, 1);

            return normalizedDigit.Length == 1 && "0123456789*#ABCD".Contains(normalizedDigit)
                ? normalizedDigit
                : "1";
        }

        private static bool TryGetDtmfFrequencies(string digit, out double lowFrequency, out double highFrequency)
        {
            lowFrequency = 0;
            highFrequency = 0;

            switch (digit)
            {
                case "1": lowFrequency = 697; highFrequency = 1209; return true;
                case "2": lowFrequency = 697; highFrequency = 1336; return true;
                case "3": lowFrequency = 697; highFrequency = 1477; return true;
                case "A": lowFrequency = 697; highFrequency = 1633; return true;
                case "4": lowFrequency = 770; highFrequency = 1209; return true;
                case "5": lowFrequency = 770; highFrequency = 1336; return true;
                case "6": lowFrequency = 770; highFrequency = 1477; return true;
                case "B": lowFrequency = 770; highFrequency = 1633; return true;
                case "7": lowFrequency = 852; highFrequency = 1209; return true;
                case "8": lowFrequency = 852; highFrequency = 1336; return true;
                case "9": lowFrequency = 852; highFrequency = 1477; return true;
                case "C": lowFrequency = 852; highFrequency = 1633; return true;
                case "*": lowFrequency = 941; highFrequency = 1209; return true;
                case "0": lowFrequency = 941; highFrequency = 1336; return true;
                case "#": lowFrequency = 941; highFrequency = 1477; return true;
                case "D": lowFrequency = 941; highFrequency = 1633; return true;
                default: return false;
            }
        }

        private async Task<bool> TransmitTonePayloadToTargetAsync(
            GeneratedTonePayload payload,
            ToneTransmitTarget target,
            string logLabel,
            bool clearPageStateAfterSend,
            bool sendStartSignal,
            IReadOnlyList<ToneTransmitGroupSession> groups)
        {
            ChannelBox channel = target.Channel;
            Codeplug.Channel cpgChannel = target.CodeplugChannel;
            Codeplug.System system = target.CodeplugSystem;
            PeerSystem fne = target.Fne;
            byte[] pcmData = payload?.PcmData;
            ushort?[] p25ToneFrequenciesByFrame = payload?.P25ToneFrequenciesByFrame;
            bool[] suppressP25ToneDetectionByFrame = payload?.SuppressP25ToneDetectionByFrame;
            byte[][] p25ImbeFramesByFrame = payload?.P25ImbeFramesByFrame;

            if (!IsGroupTransmitAllowed(channel) || cpgChannel == null || system == null || fne == null || pcmData == null || pcmData.Length == 0)
                return false;

            if (!ValidateNxdnTransmit(cpgChannel, channel))
                return false;

            if (!ValidateP25Transmit(cpgChannel, channel))
                return false;

            if (!ValidateFneConnectionAvailable(system.Name, channel, clearPageStateAfterSend ? current => current.PageState = false : null))
                return false;

            // Tone preparation can outlive an ACL refresh or encryption toggle change.
            if (!ValidateTalkgroupAvailability(fne, cpgChannel, channel, clearPageStateAfterSend ? current => current.PageState = false : null))
                return false;

            CancellationTokenSource toneCancelSource = TryStartToneTransmitSession(channel);
            if (toneCancelSource == null)
            {
                Log.WriteWarning($"{channel.ChannelName} already has an active tone transmit session; skipping duplicate tone start.");
                return false;
            }

            CancellationToken cancellationToken = toneCancelSource.Token;
            uint srcId = 0;
            uint dstId = 0;
            bool txStarted = false;
            uint toneStreamId = 0;

            foreach (ToneTransmitGroupSession group in groups.Where(group => group.Targets.Contains(channel)))
                group.Cancels.Add(toneCancelSource);
            payload.ButtonSend?.Cancels.Add(toneCancelSource);

            try
            {
                srcId = uint.Parse(cpgChannel.GetSourceRid(system));
                dstId = uint.Parse(cpgChannel.Tgid);
                if (sendStartSignal && cpgChannel.GetChannelMode() == Codeplug.ChannelMode.P25)
                    fne.SendP25TDU(srcId, dstId, true, encrypted: channel.IsTxEncrypted && cpgChannel.HasEncryptionConfig());

                audioManager.PlayOneShot(channel.AudioOutputKey, pcmData, cancellationToken);

                channel.TxStreamId = fne.NewStreamId();
                toneStreamId = channel.TxStreamId;
                txStarted = true;
                gpioToneTransmissions[channel] = (toneStreamId, payload.GpioTrigger);
                channel.ShowStatusMessage(payload.CardMessage);
                Log.WriteLine($"({system.Name}) {channel.ChannelMode.ToUpperInvariant()} Traffic *{logLabel,-14}* TGID {channel.DstId} [STREAM ID {channel.TxStreamId}]");
                channel.VolumeMeterLevel = 0;

                int totalChunks = pcmData.Length / PCM_SAMPLES_LENGTH;
                DateTime startTime = DateTime.UtcNow;

                await Task.Run(async () =>
                {
                    for (int i = 0; i < totalChunks; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        int offset = i * PCM_SAMPLES_LENGTH;

                        byte[] chunk = new byte[PCM_SAMPLES_LENGTH];
                        Buffer.BlockCopy(pcmData, offset, chunk, 0, PCM_SAMPLES_LENGTH);

                        if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.P25)
                        {
                            ushort? p25ToneFrequency = p25ToneFrequenciesByFrame != null && i < p25ToneFrequenciesByFrame.Length
                                ? p25ToneFrequenciesByFrame[i]
                                : null;
                            bool suppressToneDetection = suppressP25ToneDetectionByFrame != null &&
                                i < suppressP25ToneDetectionByFrame.Length &&
                                suppressP25ToneDetectionByFrame[i];
                            byte[] capturedImbe = p25ImbeFramesByFrame != null && i < p25ImbeFramesByFrame.Length
                                ? p25ImbeFramesByFrame[i]
                                : null;
                            P25EncodeAudioFrame(chunk, fne, channel, cpgChannel, system, generatedToneFrequencyHz: p25ToneFrequency,
                                suppressToneDetection: suppressToneDetection, capturedImbe: capturedImbe);
                        }
                        else if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.DMR)
                            DMREncodeAudioFrame(chunk, fne, channel, cpgChannel, system);
                        else if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.NXDN)
                            NXDNEncodeAudioFrame(chunk, fne, channel, cpgChannel, system);
                        else if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.Analog)
                            AnalogEncodeAudioFrame(chunk, fne, channel, cpgChannel, system);

                        DateTime nextPacketTime = startTime.AddMilliseconds((i + 1) * 20);
                        TimeSpan waitTime = nextPacketTime - DateTime.UtcNow;

                        if (waitTime.TotalMilliseconds > 0)
                            await Task.Delay(waitTime, cancellationToken);
                    }
                }, cancellationToken);
                return totalChunks > 0;
            }
            catch (OperationCanceledException)
            {
                Log.WriteLine($"({system.Name}) {channel.ChannelMode.ToUpperInvariant()} Traffic *{logLabel,-14}* TGID {channel.DstId} cancelled by operator.");
                return false;
            }
            finally
            {
                try
                {
                    TryResourceCleanup(() => audioManager.StopOneShot(channel.AudioOutputKey));
                    if (cancellationToken.IsCancellationRequested)
                    {
                        EndAnalogTransmission(channel, discardPending: true);
                        EndNxdnTransmission(channel, discardPending: true);
                    }

                    if (txStarted)
                    {
                        if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.P25)
                            EndP25Transmission(channel, fne, cpgChannel, system, srcId, toneStreamId,
                                discardPending: cancellationToken.IsCancellationRequested);
                        else if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.DMR)
                            EndDmrTransmission(channel, discardPending: cancellationToken.IsCancellationRequested);
                    }
                }
                catch (Exception ex)
                {
                    Log.WriteWarning($"Tone release failed for {channel.ChannelName}: {ex.Message}");
                }
                finally
                {
                    try
                    {
                        if (txStarted && channel.TxStreamId == toneStreamId)
                            TryResourceCleanup(() => ResetChannel(channel));
                        if (gpioToneTransmissions.TryGetValue(channel, out var tone) && tone.StreamId == toneStreamId)
                            gpioToneTransmissions.Remove(channel);
                        channel.VolumeMeterLevel = 0;
                        if (clearPageStateAfterSend || cancellationToken.IsCancellationRequested)
                            channel.PageState = false;
                    }
                    finally
                    {
                        foreach (ToneTransmitGroupSession group in groups)
                            group.Cancels.Remove(toneCancelSource);
                        payload.ButtonSend?.Cancels.Remove(toneCancelSource);
                        CompleteToneTransmitSession(channel, toneCancelSource);
                    }
                }
            }
        }

        private long lastTalkPermitTone;

        private void PlayTalkPermitTone()
        {
            if (App.NoAudio || !settingsManager.TalkPermitTone)
                return;
            // Once when several cards are keyed together.
            long now = Environment.TickCount64;
            bool alreadyPlayed = now - lastTalkPermitTone < 100;
            lastTalkPermitTone = now;
            if (alreadyPlayed)
                return;

            Task.Run(() =>
            {
                try
                {
                    const int sampleRate = 8000;
                    const double frequency = 1200.0;
                    const int durationMs = 50;
                    const double amplitude = 0.20;

                    int sampleCount = sampleRate * durationMs / 1000;
                    short[] samples = new short[sampleCount];

                    int fadeSamples = sampleRate * 10 / 1000;

                    for (int i = 0; i < sampleCount; i++)
                    {
                        double envelope = 1.0;

                        if (i < fadeSamples)
                            envelope = (double)i / fadeSamples;
                        else if (i >= sampleCount - fadeSamples)
                            envelope = (double)(sampleCount - i - 1) / fadeSamples;

                        double sample =
                            Math.Sin(2.0 * Math.PI * frequency * i / sampleRate) *
                            amplitude *
                            envelope;

                        samples[i] = (short)(sample * short.MaxValue);
                    }

                    using (MemoryStream ms = new MemoryStream())
                    using (BinaryWriter writer = new BinaryWriter(ms))
                    {
                        int dataLength = samples.Length * sizeof(short);

                        writer.Write(new[] { 'R', 'I', 'F', 'F' });
                        writer.Write(36 + dataLength);
                        writer.Write(new[] { 'W', 'A', 'V', 'E' });

                        writer.Write(new[] { 'f', 'm', 't', ' ' });
                        writer.Write(16);
                        writer.Write((short)1);
                        writer.Write((short)1);
                        writer.Write(sampleRate);
                        writer.Write(sampleRate * sizeof(short));
                        writer.Write((short)sizeof(short));
                        writer.Write((short)16);

                        writer.Write(new[] { 'd', 'a', 't', 'a' });
                        writer.Write(dataLength);

                        foreach (short s in samples)
                            writer.Write(s);

                        ms.Position = 0;

                        using (SoundPlayer player = new SoundPlayer(ms))
                        {
                            player.PlaySync();
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.WriteLine($"Failed to play talk permit tone: {ex.Message}");
                }
            });
        }
        /// <summary>
        /// Updates the text color of all tab headers based on dark mode setting
        /// </summary>
        private void UpdateTabTextColors()
        {
            foreach (var kvp in tabHeaders)
            {
                TabItem tab = kvp.Key;
                Grid headerPanel = kvp.Value;

                Brush textColor = settingsManager.DarkMode ? Brushes.White : Brushes.Black;

                if (tabTextColors.TryGetValue(tab, out string tabTextColor) && !string.IsNullOrWhiteSpace(tabTextColor))
                {
                    try
                    {
                        textColor = (Brush)new BrushConverter().ConvertFrom(tabTextColor);
                    }
                    catch
                    {
                        textColor = settingsManager.DarkMode ? Brushes.White : Brushes.Black;
                    }
                }

                foreach (UIElement child in headerPanel.Children)
                {
                    if (child is TextBlock textBlock)
                    {
                        textBlock.Foreground = textColor;
                    }
                }
            }
        }

        /// <summary>
        /// Handles tab selection changes to update background colors
        /// </summary>
        private void ResourceTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.OriginalSource == resourceTabs)
                CancelRegionDrawing();
            UpdateTabSelectedBackground();
        }

        private void ResourceTabs_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateResourceTabWidths();
        }

        /// <summary>
        /// Sizes resource tabs to the current window width while keeping the overflow tab compact.
        /// </summary>
        private void UpdateResourceTabWidths()
        {
            if (resourceTabs == null)
                return;

            List<TabItem> tabs = resourceTabs.Items.OfType<TabItem>().ToList();
            if (tabs.Count == 0)
                return;
            List<TabItem> overflowTabs = tabs.Where(IsHiddenZonesOverflowTab).ToList();
            List<TabItem> visibleZoneTabs = tabs.Where(tab => !IsHiddenZonesOverflowTab(tab)).ToList();

            double availableWidth = resourceTabs.ActualWidth;
            if (availableWidth < 200)
                availableWidth = ActualWidth - 40;

            if (availableWidth < 200)
                return;

            double computedWidth = Math.Floor((availableWidth - 8) / tabs.Count);
            computedWidth = Math.Max(72, computedWidth);

            foreach (TabItem tab in visibleZoneTabs)
            {
                tab.Width = computedWidth;
                tab.MinWidth = 72;
                tab.ClearValue(FrameworkElement.MaxWidthProperty);
            }

            foreach (TabItem tab in overflowTabs)
            {
                tab.Width = Math.Min(HIDDEN_ZONES_OVERFLOW_TAB_WIDTH, computedWidth);
                tab.MinWidth = 78;
                tab.ClearValue(FrameworkElement.MaxWidthProperty);
            }
        }

        private void ApplyRxPlaybackMuteForTransmitStart()
        {
            if (settingsManager.MuteRxAudioWhileTransmitting)
                audioManager.ClearAllTalkgroupBuffers();
        }

        private bool ShouldMuteRxPlayback()
        {
            if (!settingsManager.MuteRxAudioWhileTransmitting)
                return false;

            lock (patchPttSync)
            {
                if (activePatchPttTargets.Values.Any(s => s.Channel.TxStreamId != 0 && !s.Channel.PttTimedOut))
                    return true;
            }

            foreach (ChannelBox channel in selectedChannelsManager.GetSelectedChannels())
            {
                if (channel.IsLocalPlayback)
                    continue;

                if (channel.IsOperatorTransmitting || channel.TxStreamId != 0 || channel.PatchForwardingTxState)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Updates the selected tab background color based on dark mode setting
        /// </summary>
        private void UpdateTabSelectedBackground()
        {
            // Ensure all tabs have the style applied
            foreach (TabItem tab in resourceTabs.Items)
            {
                if (tab.Style == null && resourceTabs.Resources["TabItemStyle"] is Style tabStyle)
                    tab.Style = tabStyle;

                // Force update of selected tab background
                if (tab.IsSelected)
                {
                    tab.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#888888"));
                }
                else
                {
                    // Clear background for unselected tabs to let style handle it
                    tab.ClearValue(TabItem.BackgroundProperty);
                }
            }
        }

        /// <summary>
        /// Applies the current background (user-defined or default) to all tab canvases
        /// </summary>
        private void ApplyCurrentBackgroundToAllTabs()
        {
            BitmapImage bg = new BitmapImage();
            ImageBrush backgroundBrush;

            // Check if we have a user defined background
            if (settingsManager.UserBackgroundImage != null && File.Exists(settingsManager.UserBackgroundImage))
            {
                bg.BeginInit();
                bg.UriSource = new Uri(settingsManager.UserBackgroundImage);
                bg.EndInit();
                backgroundBrush = new ImageBrush(bg) { Stretch = Stretch.UniformToFill };
            }
            else
            {
                // Use default background based on dark mode
                bg.BeginInit();
                if (settingsManager.DarkMode)
                    bg.UriSource = new Uri($"{URI_RESOURCE_PATH}/Assets/bg_main_hd_dark.png");
                else
                    bg.UriSource = new Uri($"{URI_RESOURCE_PATH}/Assets/bg_main_hd_light.png");
                bg.EndInit();
                backgroundBrush = new ImageBrush(bg) { Stretch = Stretch.UniformToFill };
            }

            // Update all tab canvases with the background
            foreach (var canvas in tabCanvases.Values)
            {
                canvas.Background = backgroundBrush;
            }

            // Also update the original channelsCanvas if it exists and isn't already in tabCanvases
            if (channelsCanvas != null && !tabCanvases.ContainsValue(channelsCanvas))
            {
                channelsCanvas.Background = backgroundBrush;
            }
        }

        /// <summary>
        /// 
        /// </summary>
        private void UpdateBackground()
        {
            // set the UI theme
            PaletteHelper paletteHelper = new PaletteHelper();
            Theme theme = paletteHelper.GetTheme();

            if (settingsManager.DarkMode)
                theme.SetBaseTheme(BaseTheme.Dark);
            else
                theme.SetBaseTheme(BaseTheme.Light);

            paletteHelper.SetTheme(theme);
            ConsoleTheme.Apply(settingsManager.DarkMode);

            // Update tab text colors and selected background based on dark mode
            UpdateTabTextColors();
            UpdateTabSelectedBackground();

            BitmapImage bg = new BitmapImage();

            // do we have a user defined background?
            if (settingsManager.UserBackgroundImage != null)
            {
                // does the file exist?
                if (File.Exists(settingsManager.UserBackgroundImage))
                {
                    bg.BeginInit();
                    bg.UriSource = new Uri(settingsManager.UserBackgroundImage);
                    bg.EndInit();

                    // Update the original canvas background
                    channelsCanvasBg.ImageSource = bg;
                    
                    // Update all tab canvases with the same background
                    ImageBrush backgroundBrush = new ImageBrush(bg) { Stretch = Stretch.UniformToFill };
                    foreach (var canvas in tabCanvases.Values)
                    {
                        canvas.Background = backgroundBrush;
                    }
                    
                    // Also update the original channelsCanvas if it exists and isn't already in tabCanvases
                    if (channelsCanvas != null && !tabCanvases.ContainsValue(channelsCanvas))
                    {
                        channelsCanvas.Background = backgroundBrush;
                    }
                    
                    return;
                }
            }

            bg.BeginInit();
            if (settingsManager.DarkMode)
                bg.UriSource = new Uri($"{URI_RESOURCE_PATH}/Assets/bg_main_hd_dark.png");
            else
                bg.UriSource = new Uri($"{URI_RESOURCE_PATH}/Assets/bg_main_hd_light.png");
            bg.EndInit();

            // Update the original canvas background
            channelsCanvasBg.ImageSource = bg;
            
            // Update all tab canvases with the same background
            ImageBrush defaultBrush = new ImageBrush(bg) { Stretch = Stretch.UniformToFill };
            foreach (var canvas in tabCanvases.Values)
            {
                canvas.Background = defaultBrush;
            }
            
            // Also update the original channelsCanvas if it exists and isn't already in tabCanvases
            if (channelsCanvas != null && !tabCanvases.ContainsValue(channelsCanvas))
            {
                channelsCanvas.Background = defaultBrush;
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private async void OnHoldTimerElapsed(object sender, ElapsedEventArgs e)
        {
            try
            {
                if (!Dispatcher.HasShutdownStarted)
                    await await Dispatcher.InvokeAsync(RunChannelHoldCycleAsync);
            }
            catch (TaskCanceledException) when (isShuttingDown) { }
            catch (Exception ex) { Log.WriteWarning($"Channel hold cycle failed: {ex.Message}"); }
        }

        private async Task RunChannelHoldCycleAsync()
        {
            if (isShuttingDown || isReloadingResources || channelHoldCycleRunning)
                return;

            // Snapshot UI-owned selections once, then send all held resources in the same cycle.
            channelHoldCycleRunning = true;
            try
            {
                List<ChannelBox> channels = selectedChannelsManager.GetSelectedChannels()
                    .Where(channel => channel.HoldState && channel.IsSelected && channel.IsEnabled &&
                        !channel.IsRxOnly && !channel.IsReceiving && !channel.PttState && !channel.PageState &&
                        channel.TxStreamId == 0 && !channel.IsLocalPlayback)
                    .ToList();
                if (channels.Count > 0)
                    await SendGeneratedHoldToneAsync(channels);
            }
            finally { channelHoldCycleRunning = false; }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="e"></param>
        protected override async void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (shutdownComplete)
            {
                base.OnClosing(e);
                return;
            }
            e.Cancel = true;
            base.OnClosing(e);
            if (isShuttingDown || !await MayQuitAsync() || isShuttingDown)
                return;

            AddConsoleEventHistoryEntry("Console stopped");

            // A missing codeplug or a partially rebuilt view is not an intentional deselect-all. After an edit was saved
            // on the way out, the cards still have the names from before it.
            if (!noSaveSettingsOnClose && windowLoaded && !isReloadingResources && !codeplugNeedsReload &&
                Codeplug != null && settingsManager.ShowChannels)
                PersistSelectedResourceState(saveSettings: false);

            isShuttingDown = true;
            IsEnabled = false;
            statusBarTimer?.Stop();
            ForgetEmergencies();
            StopSleepWakeHandling();
            channelHoldTimer.Stop();
            channelHoldTimer.Elapsed -= OnHoldTimerElapsed;
            channelHoldTimer.Dispose();
            ShutdownAlertToneScheduler();
            CancelKeyboardPttWatchdog();
            maintainenceCancelToken.Cancel();
            try
            {
                // Keep the Dispatcher running while workers finish their UI cleanup.
                await StopConsoleGpioAsync();
                if (maintainenceTask != null)
                    await maintainenceTask;
                await resourceReloadTask;
                await zoneTabTask;
                await StopResourceActivityAsync();
            }
            catch (Exception ex) { Log.StackTrace(ex, false); }
            finally
            {
                try
                {
                    TryResourceCleanup(StopAndDisposeAudioInput);
                    await ResetFneConnectionsAsync();
                    if (!noSaveSettingsOnClose)
                    {
                        if (WindowState == WindowState.Maximized)
                        {
                            settingsManager.Maximized = true;
                        }
                        dockedCallHistory?.SaveColumns();
                        configurationSetup.StoreAtExit();
                        settingsManager.SaveSettings();
                    }
                }
                catch (Exception ex) { Log.StackTrace(ex, false); }
                finally
                {
                    TryResourceCleanup(DisposeResourceWidgets);
                    maintainenceCancelToken.Dispose();
                    shutdownComplete = true;
                    Close();
                    Application.Current.Shutdown();
                }
            }
        }

        private void AddConsoleEventHistoryEntry(string message)
        {
            callHistoryWindow?.AddEvent(
                "Console",
                message,
                GetConfiguredPeerIdSummary(),
                string.Empty,
                Brushes.LightSkyBlue);
        }

        private string GetConfiguredPeerIdSummary()
        {
            List<string> peerIds = Codeplug?.Systems?
                .Where(system => system != null && system.PeerId > 0)
                .Select(system => system.PeerId.ToString())
                .Distinct()
                .ToList() ?? new List<string>();

            return peerIds.Count switch
            {
                0 => string.Empty,
                1 => peerIds[0],
                _ => string.Join(", ", peerIds)
            };
        }

        /// <summary>
        /// Internal maintainence routine.
        /// </summary>
        private async Task Maintainence()
        {
            CancellationToken ct = maintainenceCancelToken.Token;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(1000, ct);
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (ct.IsCancellationRequested || isShuttingDown || isReloadingResources)
                            return;
                        EnsureAudioInputCaptureHealthy("maintenance watchdog");
                        CheckFneConnectionHealth();
                        patchManager.CleanupStaleSources();
                        foreach (ChannelBox channel in selectedChannelsManager.GetSelectedChannels())
                        {
                            if (channel.IsLocalPlayback)
                                continue;
                            Codeplug.Channel cpgChannel = channel.ConfiguredChannel;
                            Codeplug.System system = Codeplug?.GetSystemForChannel(cpgChannel);
                            if (system == null || cpgChannel == null || fneSystemManager.GetFneSystem(system.Name) == null)
                                continue;
                            DateTime now = DateTime.Now;
                            if (!channel.IsReceiving || (now - channel.LastPktTime).TotalMilliseconds <= 2000)
                                continue;
                            SlotStatus slotStatus = FindActiveReceiveStatus(channel, cpgChannel);
                            Log.WriteLine($"({system.Name}) {channel.ChannelMode.ToUpperInvariant()}: Traffic *CALL TIMEOUT   * TGID {channel.DstId}");
                            EndReceiveCall(channel, system, cpgChannel, slotStatus, now);
                        }
                        patchGroupsWindow.RefreshMemberStatusIcons();
                    });
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    Log.StackTrace(ex, false);
                }
            }
        }

        /** NAudio Events */

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void AudioInput_RecordingStopped(object sender, StoppedEventArgs e)
        {
            lock (waveInSync)
                waveInRecordingActive = false;

            if (isShuttingDown || DateTime.UtcNow <= ignoreWaveInStoppedUntilUtc)
                return;

            string reason = e?.Exception != null
                ? $"recording stopped: {e.Exception.Message}"
                : "recording stopped unexpectedly";

            IConsoleAudioInput stoppedInput = sender as IConsoleAudioInput;
            bool forceLegacyMme = stoppedInput?.Backend == AudioBackendKind.Wasapi;
            int? legacyFallbackDeviceNumber = forceLegacyMme ? stoppedInput.LegacyFallbackDeviceNumber : null;
            Log.WriteWarning($"Audio input capture {reason}; attempting restart.");
            Dispatcher.BeginInvoke(new Action(() => RestartConfiguredInputDevice(reason, force: true, forceLegacyMme: forceLegacyMme, legacyInputDeviceOverride: legacyFallbackDeviceNumber)));
        }

        private void ApplyConfiguredInputDevice()
        {
            RestartConfiguredInputDevice("audio settings", force: true);
        }

        private void EnsureAudioInputCaptureHealthy(string reason)
        {
            if (App.NoAudio || isShuttingDown)
                return;

            bool shouldRestart;
            bool forceLegacyMme;
            int? legacyFallbackDeviceNumber;
            lock (waveInSync)
            {
                if (waveInRestartInProgress)
                    return;

                DateTime now = DateTime.UtcNow;
                bool stale = waveInRecordingActive && lastWaveInDataUtc != DateTime.MinValue && now - lastWaveInDataUtc > WaveInStaleRestartThreshold;
                bool stopped = !waveInRecordingActive;
                bool throttled = stale && now - lastWaveInRestartAttemptUtc < WaveInRestartThrottle;
                shouldRestart = stopped || (stale && !throttled);
                forceLegacyMme = stale && audioInput?.Backend == AudioBackendKind.Wasapi;
                legacyFallbackDeviceNumber = forceLegacyMme ? audioInput.LegacyFallbackDeviceNumber : null;
            }

            if (shouldRestart)
                RestartConfiguredInputDevice(reason, force: true, forceLegacyMme: forceLegacyMme, legacyInputDeviceOverride: legacyFallbackDeviceNumber);
        }

        private void RestartConfiguredInputDevice(string reason, bool showError = false, bool force = false, bool forceLegacyMme = false, int? legacyInputDeviceOverride = null)
        {
            if (App.NoAudio || isShuttingDown)
                return;

            lock (waveInSync)
            {
                if (waveInRestartInProgress)
                    return;

                DateTime now = DateTime.UtcNow;
                if (!force && now - lastWaveInRestartAttemptUtc < WaveInRestartThrottle)
                    return;

                waveInRestartInProgress = true;
                lastWaveInRestartAttemptUtc = now;
                ignoreWaveInStoppedUntilUtc = now + WaveInIntentionalStopGrace;
            }

            try
            {
                try
                {
                    StopAndDisposeAudioInput();
                }
                catch
                {
                    // The input may already be stopped while settings are being applied or recovered.
                }

                try
                {
                    StartConfiguredAudioInput(reason, forceLegacyMme, legacyInputDeviceOverride);
                }
                catch (Exception ex) when (!forceLegacyMme && IsWasapiInputPreferred())
                {
                    int? legacyFallbackDeviceNumber = audioInput?.Backend == AudioBackendKind.Wasapi
                        ? audioInput.LegacyFallbackDeviceNumber
                        : legacyInputDeviceOverride;
                    Log.WriteWarning($"WASAPI input failed to start for {reason}; falling back to legacy MME input. {ex.Message}");
                    StopAndDisposeAudioInput();
                    StartConfiguredAudioInput(reason, forceLegacyMme: true, legacyFallbackDeviceNumber);
                }
            }
            catch (Exception ex)
            {
                lock (waveInSync)
                    waveInRecordingActive = false;

                if (showError)
                    MessageBox.Show($"Error initializing audio input device, {ex.Message}. This *will* cause console inconsistency, and inability to transmit audio.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);

                Log.StackTrace(ex, false);
            }
            finally
            {
                lock (waveInSync)
                    waveInRestartInProgress = false;
            }
        }

        private void StartConfiguredAudioInput(string reason, bool forceLegacyMme, int? legacyInputDeviceOverride = null)
        {
            if (forceLegacyMme)
                Log.WriteWarning($"WASAPI input did not provide usable audio for {reason}; falling back to legacy MME input.");

            int legacyInputDevice = legacyInputDeviceOverride ?? settingsManager.AudioInputDevice;
            audioInput = ConsoleAudioInputFactory.CreatePreferred(settingsManager.AudioInputDeviceKey, legacyInputDevice, forceLegacyMme);
            audioInput.DataAvailable += AudioInput_DataAvailable;
            audioInput.RecordingStopped += AudioInput_RecordingStopped;
            audioInput.StartRecording();

            lock (waveInSync)
            {
                waveInRecordingActive = true;
                lastWaveInDataUtc = DateTime.UtcNow;
            }

            Log.WriteLine($"Audio input capture started ({reason}) using {audioInput.Backend}: {audioInput.DeviceDescription}.");
        }

        private bool IsWasapiInputPreferred()
        {
            return AudioDeviceResolver.IsWindowsDefault(settingsManager.AudioInputDeviceKey) ||
                AudioDeviceResolver.IsWasapiInputDeviceKey(settingsManager.AudioInputDeviceKey);
        }

        private void StopAndDisposeAudioInput()
        {
            if (audioInput == null)
                return;

            audioInput.DataAvailable -= AudioInput_DataAvailable;
            audioInput.RecordingStopped -= AudioInput_RecordingStopped;

            try
            {
                audioInput.StopRecording();
            }
            catch
            {
                // The backend may already be stopped during shutdown or device recovery.
            }

            audioInput.Dispose();
            audioInput = null;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void AudioInput_DataAvailable(object sender, ConsoleAudioDataAvailableEventArgs e)
        {
            bool isAnyTgOn = false;
            HashSet<string> transmittedTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (isShuttingDown || isReloadingResources)
                return;

            lock (waveInSync)
            {
                waveInRecordingActive = true;
                lastWaveInDataUtc = DateTime.UtcNow;
            }

            byte[] micBuffer = new byte[e.BytesRecorded];
            Buffer.BlockCopy(e.Buffer, 0, micBuffer, 0, e.BytesRecorded);

            List<ChannelBox> selectedChannels = selectedChannelsManager.GetSelectedChannels().ToList();
            bool patchPttActive;
            lock (patchPttSync)
                patchPttActive = activePatchPttTargets.Values.Any(s => s.Channel.TxStreamId == s.StreamId &&
                    CanSendOperatorPttAudio(s.Channel, s.StreamId));

            bool micTransmitActive = patchPttActive || selectedChannels.Any(channel =>
                channel.IsSelected &&
                channel.PttState && CanSendOperatorPttAudio(channel, channel.TxStreamId) &&
                !channel.IsLocalPlayback);

            // Keep a frame's EQ and AGC on the same settings/history snapshot.
            lock (micProcessingSettingsSync)
            {
                // Idle speaker playback must not train the microphone filters.
                if (micTransmitActive)
                {
                    ApplyMicrophoneProcessing(micBuffer);
                    ApplyInputAgc(micBuffer);
                }
                else
                {
                    ResetMicrophoneProcessingState();
                    ResetInputAgcGain();
                }
            }

              foreach (ChannelBox channel in selectedChannels)
              {
                if (channel.IsLocalPlayback)
                    continue;

                Codeplug.System system = Codeplug.GetSystemForChannel(channel.ConfiguredChannel);
                if (system == null)
                {
                    Log.WriteLine($"{channel.ChannelName} refers to an {INVALID_SYSTEM} {channel.SystemName}. {ERR_INVALID_CODEPLUG}. {ERR_SKIPPING_AUDIO}.");
                    channel.IsSelected = false;
                    selectedChannelsManager.RemoveSelectedChannel(channel);
                    continue;
                }

                Codeplug.Channel cpgChannel = channel.ConfiguredChannel;
                if (cpgChannel == null)
                {
                    Log.WriteLine($"{channel.ChannelName} refers to an {INVALID_CODEPLUG_CHANNEL}. {ERR_INVALID_CODEPLUG}. {ERR_SKIPPING_AUDIO}.");
                    channel.IsSelected = false;
                    selectedChannelsManager.RemoveSelectedChannel(channel);
                    continue;
                }

                PeerSystem fne = fneSystemManager.GetFneSystem(system.Name);
                if (fne == null)
                {
                    if (TryHandleDisconnectedFneEndpoint(channel, system, $"TX audio {channel.ChannelName}"))
                    {
                        UpdateChannelConnectionVisual(channel);
                        continue;
                    }

                    Log.WriteLine($"{channel.ChannelName} has a {ERR_INVALID_FNE_REF}. {ERR_INVALID_CODEPLUG}. {ERR_SKIPPING_AUDIO}.");
                    channel.IsSelected = false;
                    selectedChannelsManager.RemoveSelectedChannel(channel);
                    continue;
                }

                // is the channel selected and in a PTT state?
                  if (channel.IsSelected && channel.PttState && CanSendOperatorPttAudio(channel, channel.TxStreamId))
                  {
                      if (!IsFneSystemConnected(system.Name))
                      {
                          Log.WriteWarning($"Skipping TX audio for {channel.ChannelName}; FNE system '{system.Name}' is disconnected.");
                          Dispatcher.BeginInvoke(new Action(() =>
                          {
                              EndTarTxRecording(channel, system, cpgChannel);
                              channel.PttState = false;
                              channel.VolumeMeterLevel = 0;
                              ResetChannel(channel);
                              UpdateChannelConnectionVisual(channel);
                          }));
                          continue;
                      }

                      isAnyTgOn = true;
                      transmittedTargets.Add(BuildPatchTargetKey(system.Name, cpgChannel.Tgid));
                      AppendTarTxAudio(system.Name, channel.DstId, channel.TxStreamId, micBuffer);
                      uint operatorStream = channel.TxStreamId;
                      if (cpgChannel.GetChannelMode() is Codeplug.ChannelMode.NXDN or Codeplug.ChannelMode.Analog)
                      {
                          uint stream = channel.TxStreamId;
                          foreach (byte[] chunk in AudioConverter.SplitToChunks(micBuffer))
                          {
                              SendOperatorPttFrame(channel, stream, () =>
                              {
                                  if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.NXDN)
                                      NXDNEncodeAudioFrame(chunk, fne, channel, cpgChannel, system, expectedStreamId: stream);
                                  else if (chunk.Length == PCM_SAMPLES_LENGTH)
                                      AnalogEncodeAudioFrame(chunk, fne, channel, cpgChannel, system, expectedStreamId: stream);
                              });
                          }
                          continue;
                      }
                      Task.Run(() =>
                      {
                          List<byte[]> chunks = AudioConverter.SplitToChunks(micBuffer);
                          foreach (byte[] chunk in chunks)
                          {
                              if (chunk.Length == PCM_SAMPLES_LENGTH)
                              {
                                  SendOperatorPttFrame(channel, operatorStream, () =>
                                  {
                                      if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.P25)
                                          P25EncodeAudioFrame(chunk, fne, channel, cpgChannel, system);
                                      else if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.DMR)
                                          DMREncodeAudioFrame(chunk, fne, channel, cpgChannel, system);
                                  });
                            }
                            else
                                Log.WriteLine("bad sample length: " + chunk.Length);
                        }
                    });
                }
            }

              if (patchPttActive)
              {
                  isAnyTgOn = true;
                  SendPatchPttMicAudio(micBuffer, transmittedTargets);
              }
  
              if (playbackChannelBox != null && isAnyTgOn && playbackChannelBox.IsSelected)
                  audioManager.AddLiveMonitorStream(playbackChannelBox.AudioOutputKey, micBuffer, TimeSpan.FromMilliseconds(250));
          }

        /** WPF Window Events */

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        /// <exception cref="NotImplementedException"></exception>
        private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (!windowLoaded)
                return;

            settingsManager.Maximized = WindowState == WindowState.Maximized;

            settingsManager.CanvasWidth = channelsCanvas.ActualWidth;
            settingsManager.CanvasHeight = channelsCanvas.ActualHeight;

            settingsManager.WindowWidth = ActualWidth;
            settingsManager.WindowHeight = ActualHeight;

            UpdateResourceTabWidths();
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // set PTT toggle mode (this must be done before channel widgets are defined)
            menuToggleLockWidgets.IsChecked = settingsManager.LockWidgets;
            menuSnapCallHistory.IsChecked = settingsManager.SnapCallHistoryToWindow;
            ApplyDockedCallHistory();
            menuTogglePTTMode.IsChecked = settingsManager.TogglePTTMode;
            menuMuteRxAudioWhileTransmitting.IsChecked = settingsManager.MuteRxAudioWhileTransmitting;
            menuFitToWindow.IsChecked = settingsManager.FitTabToWindow;
            menuKeepWindowOnTop.IsChecked = settingsManager.KeepWindowOnTop;

            bool loaded = await OpenStartupCodeplugAsync();
            if (!loaded && Codeplug == null && !isShuttingDown)
                await GenerateChannelWidgets();

            if (isShuttingDown)
                return;

            UpdateEmptyConsole();
            StartStatusBar();
            RefreshToolbarAlertTones();
            audioManager.SetReceiveBoost(settingsManager.ReceiveBoostDb);
            StartSleepWakeHandling();
            AddConsoleEventHistoryEntry("Console started");
            await ConfigureConsoleGpioAsync(testOnStartup: true);

            // set background configuration
            menuDarkMode.IsChecked = settingsManager.DarkMode;
            UpdateBackground();


            maintainenceTask = Maintainence();

            // set window configuration
            if (settingsManager.Maximized)
            {
                KeepWindowOnScreen();
                windowLoaded = true;
                WindowState = WindowState.Maximized;
            }
            else
            {
                Width = settingsManager.WindowWidth;
                Height = settingsManager.WindowHeight;
                KeepWindowOnScreen();
                windowLoaded = true;
            }

            Dispatcher.BeginInvoke(new Action(UpdateResourceTabWidths));
        }

        private void MainWindow_Closed(object sender, EventArgs e)
        {
            patchStatusService?.Dispose();
            StopDmrChannels();
            StopNxdnChannels();
            StopAnalogChannels();
            ClearNxdnKeys();
            ClearLocalKeys();
            StopAllWebStreams();
            ShutdownAlertToneScheduler();
            ShutdownToolbarClocks();
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void Exit_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
        private void About_Click(object sender, RoutedEventArgs e)
        {
            AboutWindow aboutWindow = new AboutWindow();
            aboutWindow.Owner = this;
            aboutWindow.ShowDialog();
        }

        private void DebugLogs_Click(object sender, RoutedEventArgs e)
        {
            if (debugLogWindow == null)
            {
                debugLogWindow = new DebugLogWindow { Owner = this };
                debugLogWindow.Closed += (_, _) => debugLogWindow = null;
                debugLogWindow.Show();
            }

            if (debugLogWindow.WindowState == WindowState.Minimized)
                debugLogWindow.WindowState = WindowState.Normal;
            debugLogWindow.Activate();
        }

        private void Documentation_Click(object sender, RoutedEventArgs e)
        {
            DocumentationWindow documentationWindow = new DocumentationWindow();
            documentationWindow.Owner = this;
            documentationWindow.Show();
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void TogglePTTMode_Click(object sender, RoutedEventArgs e)
        {
            if (!windowLoaded)
                return;

            settingsManager.TogglePTTMode = menuTogglePTTMode.IsChecked;
            settingsManager.SaveSettings();

            // update elements in all tab canvases
            foreach (var canvas in tabCanvases.Values)
            {
                foreach (UIElement child in canvas.Children)
                {
                    if (child is ChannelBox channelBox)
                        channelBox.PTTToggleMode = settingsManager.TogglePTTMode;
                }
            }
            
            // Also update the original channelsCanvas if it exists and isn't already in tabCanvases
            if (channelsCanvas != null && !tabCanvases.ContainsValue(channelsCanvas))
            {
                foreach (UIElement child in channelsCanvas.Children)
                {
                    if (child is ChannelBox channelBox)
                        channelBox.PTTToggleMode = settingsManager.TogglePTTMode;
                }
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void AudioSettings_Click(object sender, RoutedEventArgs e)
        {
            if (App.NoAudio)
            {
                MessageBox.Show(App.NO_AUDIO_MESSAGE, "No Local Audio", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (audioSettingsWindow == null)
            {
                List<Codeplug.Zone> zones = Codeplug?.Zones ?? new List<Codeplug.Zone>();
                audioSettingsWindow = new AudioSettingsWindow(
                    settingsManager,
                    audioManager,
                    zones,
                    ApplyConfiguredInputDevice,
                    PreviewMicrophoneProcessingSettings,
                    RestoreSavedMicrophoneProcessingSettings)
                {
                    Owner = this
                };
                audioSettingsWindow.Closed += (_, _) => audioSettingsWindow = null;
                audioSettingsWindow.Show();
            }

            if (audioSettingsWindow.WindowState == WindowState.Minimized)
                audioSettingsWindow.WindowState = WindowState.Normal;

            audioSettingsWindow.Activate();
        }

        private IEnumerable<string> GetConfiguredZoneNames()
        {
            return (Codeplug?.Zones ?? new List<Codeplug.Zone>())
                .Where(zone => !string.IsNullOrWhiteSpace(zone?.Name))
                .Select(zone => zone.Name.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private SettingsManager.SettingsTransferScope BuildSettingsTransferScope(IEnumerable<string> zoneNames)
        {
            HashSet<string> selectedZoneNames = new HashSet<string>(
                zoneNames?.Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => NormalizeZoneName(name)) ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);

            SettingsManager.SettingsTransferScope scope = new SettingsManager.SettingsTransferScope
            {
                ZoneNames = selectedZoneNames.ToList()
            };

            if (Codeplug?.Zones == null || selectedZoneNames.Count == 0)
                return scope;

            foreach (Codeplug.Zone zone in Codeplug.Zones.Where(zone => selectedZoneNames.Contains(NormalizeZoneName(zone.Name))))
            {
                foreach (Codeplug.Channel channel in zone.Channels ?? new List<Codeplug.Channel>())
                {
                    if (!string.IsNullOrWhiteSpace(channel.Name))
                        scope.ChannelNames.Add(channel.Name.Trim());
                    if (!string.IsNullOrWhiteSpace(channel.Tgid))
                        scope.TalkgroupIds.Add(channel.Tgid.Trim());

                    string resourceKey = ResourceIdentity.Build(channel.System, channel.Tgid);
                    if (!string.IsNullOrWhiteSpace(resourceKey))
                        scope.ChannelResourceKeys.Add(resourceKey);
                    string positionKey = ResourceIdentity.BuildPositionKey(channel, GetConfiguredChannels());
                    if (positionKey != resourceKey)
                        scope.ChannelResourceKeys.Add(positionKey);
                }

                foreach (Codeplug.WebStream stream in zone.WebStreams ?? new List<Codeplug.WebStream>())
                {
                    if (!string.IsNullOrWhiteSpace(stream.Name))
                        scope.WebStreamNames.Add(stream.Name.Trim());
                }
            }

            return scope;
        }

        private void TabManager_Click(object sender, RoutedEventArgs e)
        {
            if (tabManagerWindow == null)
            {
                tabManagerWindow = new TabManagerWindow(this);
                tabManagerWindow.Closed += (_, _) => tabManagerWindow = null;
                tabManagerWindow.Show();
            }
            tabManagerWindow.Activate();
        }

        /// <summary>
        /// Lists the codeplug's zones in the operator's order, with whether each has a tab.
        /// </summary>
        internal List<(string Name, bool Visible)> GetZoneVisibility()
        {
            HashSet<string> hidden = GetHiddenResourceZoneSet();
            return settingsManager.OrderZones((Codeplug?.Zones ?? new List<Codeplug.Zone>()).Where(zone => !string.IsNullOrWhiteSpace(zone?.Name)))
                .GroupBy(zone => NormalizeZoneName(zone.Name), StringComparer.OrdinalIgnoreCase)
                .Select(group => (group.First().Name, !hidden.Contains(group.Key))).ToList();
        }

        /// <summary>
        /// Builds a tab's right-click menu.
        /// </summary>
        private System.Windows.Controls.ContextMenu BuildTabContextMenu(string zoneName)
        {
            System.Windows.Controls.ContextMenu menu = new System.Windows.Controls.ContextMenu();
            System.Windows.Controls.MenuItem hide = new System.Windows.Controls.MenuItem { Header = "Hide Tab" };
            hide.Click += async (_, _) => await SetZoneHiddenAsync(zoneName, true);
            System.Windows.Controls.MenuItem showAll = new System.Windows.Controls.MenuItem { Header = "Show All Tabs" };
            showAll.Click += async (_, _) => await ShowAllZonesAsync();
            if (zoneName != null)
                menu.Items.Add(hide);
            menu.Items.Add(showAll);
            menu.Opened += (_, _) =>
            {
                List<(string Name, bool Visible)> zones = GetZoneVisibility();
                hide.IsEnabled = zones.Count(zone => zone.Visible) > 1;
                showAll.Visibility = zones.Any(zone => !zone.Visible) ? Visibility.Visible : Visibility.Collapsed;
            };
            return menu;
        }

        private async void ShowHiddenZone_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is string zoneName && !string.IsNullOrWhiteSpace(zoneName))
                await SetZoneHiddenAsync(zoneName, false);
        }

        private void SelectResourceTabByName(string tabName)
        {
            if (string.IsNullOrWhiteSpace(tabName))
                return;

            foreach (TabItem tab in resourceTabs.Items.OfType<TabItem>())
            {
                if (IsHiddenZonesOverflowTab(tab))
                    continue;
                if (!string.Equals(GetTabDisplayName(tab), tabName, StringComparison.OrdinalIgnoreCase))
                    continue;

                resourceTabs.SelectedItem = tab;
                return;
            }
        }

        private async Task ApplyImportedSettingsToRuntime(Codeplug candidate)
        {
            // The imported groups are already saved.
            patchGroupsWindow?.EndMemberEdit(commitChanges: false);

            bool opensCodeplug = candidate != null;
            Action useSetup = null;
            if (opensCodeplug)
            {
                try
                {
                    // The imported setup is that codeplug's. The console keeps a copy of it, as of any file that is opened.
                    string source = candidate.SourcePath;
                    configurationSetup.Adopt(source);
                    string kept = configurationSetup.Open(source, null, out _);
                    if (!string.Equals(kept, source, StringComparison.OrdinalIgnoreCase))
                        candidate = await Task.Run(() => CodeplugLoader.Load(kept));
                    useSetup = configurationSetup.Prepare(candidate.SourcePath);
                }
                catch (Exception ex) when (CodeplugLibrary.IsFileError(ex))
                {
                    Log.WriteWarning($"No copy of the imported codeplug could be kept, so it is used where it is: {ex.Message}");
                }
            }
            // A partial settings import must not reopen a changed or missing file on disk.
            if (candidate == null && !string.IsNullOrWhiteSpace(settingsManager.LastCodeplugPath))
                candidate = Codeplug;

            await ReloadResourcesAsync((cards, streams) =>
            {
                useSetup?.Invoke();
                menuToggleLockWidgets.IsChecked = settingsManager.LockWidgets;
                menuSnapCallHistory.IsChecked = settingsManager.SnapCallHistoryToWindow;
                ApplyDockedCallHistory();
                menuTogglePTTMode.IsChecked = settingsManager.TogglePTTMode;
                menuMuteRxAudioWhileTransmitting.IsChecked = settingsManager.MuteRxAudioWhileTransmitting;
                menuFitToWindow.IsChecked = settingsManager.FitTabToWindow;
                menuKeepWindowOnTop.IsChecked = settingsManager.KeepWindowOnTop;
                menuDarkMode.IsChecked = settingsManager.DarkMode;
                RefreshToolbarAlertTones();
                audioManager.SetReceiveBoost(settingsManager.ReceiveBoostDb);

                Topmost = settingsManager.KeepWindowOnTop;
                UpdateBackground();
                RefreshToolbarClocks();
                audioManager.ReloadOutputDevices();
                ApplyConfiguredInputDevice();

                if (candidate != null)
                    LoadCodeplugCore(candidate);
                else
                    GenerateChannelWidgetsCore(cards, streams);
            });
            if (opensCodeplug && ReferenceEquals(Codeplug, candidate))
            {
                configurationSetup.Opened(candidate.SourcePath);
                UpdateOpenCodeplug();
                ReportCodeplugProblems(candidate);
            }
            else
            {
                if (opensCodeplug)
                    configurationSetup.LoadFailed();
                UpdateOpenCodeplug();
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ResetSettings_Click(object sender, RoutedEventArgs e)
        {
            if (ConfirmWindow.Ask(this, "Reset all console settings?", "Volumes, selections, layout, keybinds, presets and devices return to defaults. " +
                "The codeplug is not changed, and other codeplugs keep their own layouts, patches and tones.", "Reset"))
            {
                try
                {
                    settingsManager.Reset();
                    noSaveSettingsOnClose = true;
                    configurationSetup.Reset();
                    MessageBox.Show("Settings will be reset after console restart.", "Reset Settings", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    Log.StackTrace(ex, false);
                    MessageBox.Show("Unable to reset settings. Your saved profile has not been cleared.", "Reset Settings", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        /// <summary>Reserve existing placements first, then fit new chips into open grid cells per tab.</summary>
        private void PlaceNewAlertTones(List<SettingsManager.AlertToneConfig> tones)
        {
            Dictionary<string, TabItem> tabLookup = GetTabLookup();
            foreach (var group in tones.SelectMany(tone => tone.MainTabs.Keys.Select(tab => (tab, tone)))
                .GroupBy(entry => entry.tab, StringComparer.OrdinalIgnoreCase))
            {
                if (!group.Any(entry => entry.tone.MainTabs[entry.tab] == null))
                    continue;

                var occupied = new List<Rect>();
                double width = ActualWidth;
                if (tabLookup.TryGetValue(group.Key, out TabItem tab) && tabCanvases.TryGetValue(tab, out Canvas canvas))
                {
                    if (canvas.ActualWidth > 200)
                        width = Math.Min(width, canvas.ActualWidth);
                    foreach (FrameworkElement widget in canvas.Children.OfType<FrameworkElement>())
                    {
                        if (widget is ChannelBox or WebStreamChip or SystemStatusBox)
                            occupied.Add(new Rect(GetCanvasLeft(widget), GetCanvasTop(widget),
                                widget.Width > 0 ? widget.Width : widget.ActualWidth,
                                widget.Height > 0 ? widget.Height : widget.ActualHeight));
                    }
                }

                foreach (var entry in group)
                {
                    ChannelPosition position = entry.tone.MainTabs[entry.tab];
                    if (position != null)
                        occupied.Add(new Rect(position.X, position.Y, 105, 55));
                }

                int columns = Math.Max(1, (int)((width - 40) / 110));
                int index = 0;
                foreach (var entry in group.Where(entry => entry.tone.MainTabs[entry.tab] == null))
                {
                    Rect cell;
                    do
                    {
                        cell = new Rect(20 + index % columns * 110, 20 + index / columns * 60, 105, 55);
                        index++;
                    } while (occupied.Any(rect => rect.IntersectsWith(cell)));
                    entry.tone.MainTabs[entry.tab] = new ChannelPosition { X = cell.X, Y = cell.Y };
                }
            }
        }

        private void ManageAlertTones_Click(object sender, RoutedEventArgs e)
        {
            List<string> tabs = GetAlertToneTabNames();
            List<AlertToneManagerWindow.AlertToneManagerItem> alertTones =
                settingsManager.GetAlertToneConfigs()
                .Select(config => new AlertToneManagerWindow.AlertToneManagerItem
                {
                    Id = config.Id,
                    DisplayName = config.DisplayName,
                    FilePath = config.FilePath,
                    MainTabs = config.MainTabs.Keys.Select(name => name.Length == 0 ? tabs[0] : name).ToList(),
                    BoardTabs = config.ToneboardTabs,
                    ToolbarButton = Enumerable.Range(1, ToolbarAlertButtons.Length)
                        .FirstOrDefault(number => string.Equals(GetToolbarAlertTone(number.ToString())?.Id, config.Id, StringComparison.OrdinalIgnoreCase))
                })
                .ToList();

            Dictionary<string, SettingsManager.AlertToneScheduleConfig> originalSchedules = settingsManager.GetAlertToneScheduleConfigs()
                .ToDictionary(schedule => schedule.Id, StringComparer.OrdinalIgnoreCase);
            AlertToneManagerWindow managerWindow = new AlertToneManagerWindow(
                alertTones,
                tabs,
                originalSchedules.Values,
                BuildAlertToneScheduleTargetOptions(),
                (items, schedules) =>
            {
                Dictionary<string, SettingsManager.AlertToneConfig> existingConfigs =
                    settingsManager.GetAlertToneConfigs()
                    .ToDictionary(config => config.Id, StringComparer.OrdinalIgnoreCase);

                List<SettingsManager.AlertToneConfig> updatedConfigs = items
                    .Where(item => !string.IsNullOrWhiteSpace(item.FilePath))
                    .Select(item =>
                    {
                        existingConfigs.TryGetValue(item.Id, out var existing);
                        var placements = new Dictionary<string, ChannelPosition>(StringComparer.OrdinalIgnoreCase);
                        foreach (string name in item.MainTabs)
                        {
                            ChannelPosition position = null;
                            if (existing != null && !existing.MainTabs.TryGetValue(name, out position) &&
                                name.Equals(tabs[0], StringComparison.OrdinalIgnoreCase))
                                existing.MainTabs.TryGetValue(string.Empty, out position);
                            placements[name] = position;
                        }

                        return new SettingsManager.AlertToneConfig
                        {
                            Id = item.Id,
                            DisplayName = item.DisplayName,
                            FilePath = item.FilePath,
                            MainTabs = placements,
                            ToneboardTabs = item.BoardTabs
                        };
                    })
                    .ToList();

                PlaceNewAlertTones(updatedConfigs);
                settingsManager.ToolbarAlertTones = items.Where(item => item.ToolbarButton > 0)
                    .GroupBy(item => item.ToolbarButton).ToDictionary(group => group.Key.ToString(), group => group.First().Id);
                settingsManager.SaveAlertToneConfigs(updatedConfigs);
                Dictionary<string, SettingsManager.AlertToneScheduleConfig> currentSchedules = settingsManager.GetAlertToneScheduleConfigs()
                    .ToDictionary(schedule => schedule.Id, StringComparer.OrdinalIgnoreCase);
                List<SettingsManager.AlertToneScheduleConfig> mergedSchedules = (schedules ?? Array.Empty<AlertToneManagerWindow.AlertToneScheduleManagerItem>())
                    .Where(schedule => updatedConfigs.Any(tone => string.Equals(tone.Id, schedule.AlertToneId, StringComparison.OrdinalIgnoreCase)))
                    .Select(schedule =>
                    {
                        originalSchedules.TryGetValue(schedule.Id, out var original);
                        currentSchedules.TryGetValue(schedule.Id, out var current);
                        return MergeAlertToneScheduleEdit(schedule, original, current);
                    }).ToList();
                settingsManager.SaveAlertToneScheduleConfigs(mergedSchedules);
                originalSchedules = settingsManager.GetAlertToneScheduleConfigs()
                    .ToDictionary(schedule => schedule.Id, StringComparer.OrdinalIgnoreCase);
                // The window goes on from what was saved. Otherwise its next Save would take this for a new time.
                foreach (AlertToneManagerWindow.AlertToneScheduleManagerItem schedule in schedules)
                {
                    if (!originalSchedules.TryGetValue(schedule.Id, out var stored))
                        continue;
                    schedule.Enabled = stored.Enabled;
                    schedule.NextRunLocal = stored.NextRunLocal;
                    schedule.LastRunUtc = stored.LastRunUtc;
                }
                RefreshAlertToneWidgets();
            },
                (name, newName) => RenameToneboardTab(name, newName, keepPages: true),
                PreviewAlertToneAsync)
            {
                Owner = this
            };

            managerWindow.ShowDialog();
        }

        /// <summary>
        /// Plays a tone file on this computer only. It is never transmitted, patched or recorded.
        /// </summary>
        private async Task PreviewAlertToneAsync(string filePath, CancellationToken cancellationToken)
        {
            if (App.NoAudio)
                throw new InvalidOperationException(App.NO_AUDIO_MESSAGE);

            // A long P25 capture takes seconds to decode.
            byte[] pcm = await Task.Run(() => P25CapturedTone.IsCaptureFile(filePath)
                ? NormalizeAlertTonePcm(P25CapturedTone.Load(filePath, cancellationToken).Pcm)
                : ReadAlertToneWav(filePath), cancellationToken);
            await audioManager.PlayOneShotAsync("alert_tone_preview", pcm, cancellationToken);
        }

        private List<AlertToneManagerWindow.AlertToneTargetItem> BuildAlertToneScheduleTargetOptions()
        {
            return GetAllCanvases()
                .SelectMany(canvas => canvas.Children.OfType<ChannelBox>())
                .Where(IsAlertToneScheduleTargetEligible)
                .GroupBy(BuildChannelSelectionKey, StringComparer.OrdinalIgnoreCase)
                .Select(group =>
                {
                    ChannelBox channel = group.First();
                    return new AlertToneManagerWindow.AlertToneTargetItem
                    {
                        Key = group.Key,
                        DisplayName = IsAmbiguousResourceKey(group.Key)
                            ? $"Shared ID, will not send: {channel.ResourceSystemName} TG {channel.DstId}"
                            : DescribeToneTarget(channel, ambiguous: false)
                    };
                })
                .OrderBy(target => target.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static bool IsAlertToneScheduleTargetEligible(ChannelBox channel)
        {
            return channel != null &&
                   !channel.IsRxOnly &&
                   !channel.IsLocalPlayback;
        }

        private static SettingsManager.AlertToneScheduleConfig ToAlertToneScheduleConfig(AlertToneManagerWindow.AlertToneScheduleManagerItem item)
        {
            return new SettingsManager.AlertToneScheduleConfig
            {
                Id = string.IsNullOrWhiteSpace(item?.Id) ? Guid.NewGuid().ToString("N") : item.Id,
                DisplayName = string.IsNullOrWhiteSpace(item?.DisplayName) ? "Timed Announcement" : item.DisplayName.Trim(),
                AlertToneId = item?.AlertToneId ?? string.Empty,
                TargetResourceKey = item?.TargetResourceKey ?? string.Empty,
                Enabled = item?.Enabled ?? true,
                Mode = item?.Mode ?? SettingsManager.ALERT_TONE_SCHEDULE_MODE_ONCE,
                NextRunLocal = item?.NextRunLocal ?? DateTime.Now.AddMinutes(5),
                RepeatMinutes = item?.RepeatMinutes ?? 60.0,
                LastRunUtc = item?.LastRunUtc
            };
        }

        /// <summary>
        /// Merges editor changes without replacing scheduler progress with the opening snapshot.
        /// </summary>
        private static SettingsManager.AlertToneScheduleConfig MergeAlertToneScheduleEdit(
            AlertToneManagerWindow.AlertToneScheduleManagerItem item,
            SettingsManager.AlertToneScheduleConfig original, SettingsManager.AlertToneScheduleConfig current)
        {
            SettingsManager.AlertToneScheduleConfig edited = ToAlertToneScheduleConfig(item);
            edited.LastRunUtc = current?.LastRunUtc;
            if (original != null && current != null)
            {
                bool rescheduled = edited.NextRunLocal != original.NextRunLocal;
                if (edited.Enabled == original.Enabled && !rescheduled)
                    edited.Enabled = current.Enabled;
                if (!rescheduled)
                    edited.NextRunLocal = current.NextRunLocal;
            }
            return edited;
        }

        private void TonePresets_Click(object sender, RoutedEventArgs e)
        {
            TonePresetManagerWindow managerWindow = new TonePresetManagerWindow(
                settingsManager.GetTonePresetConfigs(),
                BuildTonePresetTargetOptions(),
                SaveTonePresetManagerItems,
                SendTonePresetManagerItemAsync)
            {
                Owner = this
            };

            managerWindow.ShowDialog();
        }

        private List<TonePresetManagerWindow.TonePresetTargetItem> BuildTonePresetTargetOptions()
        {
            List<TonePresetManagerWindow.TonePresetTargetItem> targets = new List<TonePresetManagerWindow.TonePresetTargetItem>();
            List<ChannelBox> selectedChannels = selectedChannelsManager.GetSelectedChannels()
                .Where(IsTonePresetTargetEligible)
                .ToList();

            List<ChannelBox> pageSelectedChannels = selectedChannels
                .Where(channel => channel.PageState)
                .ToList();
            pageSelectedChannels = ResolveAlertToneTransmitTargets(pageSelectedChannels.Concat(GetActiveAlertToneGroupTargetChannels()));

            if (pageSelectedChannels.Count > 0)
            {
                targets.Add(new TonePresetManagerWindow.TonePresetTargetItem
                {
                    DisplayName = $"Page-selected resources ({pageSelectedChannels.Count})",
                    Key = string.Empty,
                    Channels = pageSelectedChannels,
                    ClearPageStateAfterSend = true
                });
            }

            foreach (ChannelBox channel in selectedChannels.OrderBy(channel => channel.ChannelName, StringComparer.OrdinalIgnoreCase))
            {
                bool ambiguous = IsAmbiguousResourceKey(BuildChannelSelectionKey(channel));
                targets.Add(new TonePresetManagerWindow.TonePresetTargetItem
                {
                    Key = BuildChannelSelectionKey(channel),
                    IsAmbiguous = ambiguous,
                    DisplayName = DescribeToneTarget(channel, ambiguous),
                    Channels = new List<ChannelBox> { channel },
                    ClearPageStateAfterSend = false
                });
            }

            return targets;
        }

        private bool IsTonePresetTargetEligible(ChannelBox channel)
        {
            return channel != null &&
                   channel.IsSelected &&
                   !channel.IsRxOnly &&
                   !channel.IsLocalPlayback;
        }

        private void SaveTonePresetManagerItems(IReadOnlyList<TonePresetManagerWindow.TonePresetManagerItem> items)
        {
            settingsManager.SaveTonePresetConfigs((items ?? Array.Empty<TonePresetManagerWindow.TonePresetManagerItem>())
                .Select(ToTonePresetConfig));
        }

        private async Task<bool> SendTonePresetManagerItemAsync(
            TonePresetManagerWindow.TonePresetManagerItem item,
            TonePresetManagerWindow.TonePresetTargetItem target)
        {
            SettingsManager.TonePresetConfig preset = ToTonePresetConfig(item);
            return await SendToneStackAsync(
                preset.Steps,
                target?.Channels ?? Array.Empty<ChannelBox>(),
                "TONE PRESET",
                clearPageStateAfterSend: target?.ClearPageStateAfterSend == true,
                sendStartSignal: true);
        }

        private static SettingsManager.TonePresetConfig ToTonePresetConfig(TonePresetManagerWindow.TonePresetManagerItem item)
        {
            IEnumerable<TonePresetManagerWindow.TonePresetStepItem> steps =
                item?.Steps ?? Enumerable.Empty<TonePresetManagerWindow.TonePresetStepItem>();

            return new SettingsManager.TonePresetConfig
            {
                Id = string.IsNullOrWhiteSpace(item?.Id) ? Guid.NewGuid().ToString("N") : item.Id,
                DisplayName = string.IsNullOrWhiteSpace(item?.DisplayName) ? "Tone Preset" : item.DisplayName.Trim(),
                TargetResourceKey = item?.TargetResourceKey ?? string.Empty,
                Steps = steps
                    .Where(step => step != null)
                    .Select(step => new SettingsManager.TonePresetStep
                    {
                        Kind = string.Equals(step.Kind, "Hold", StringComparison.OrdinalIgnoreCase)
                            ? SettingsManager.TONE_PRESET_STEP_KIND_HOLD
                            : SettingsManager.TONE_PRESET_STEP_KIND_TONE,
                        FrequencyHz = step.FrequencyHz,
                        DurationSeconds = step.DurationSeconds
                    })
                    .ToList()
            };
        }

        private void DtmfPresets_Click(object sender, RoutedEventArgs e)
        {
            DtmfPresetManagerWindow managerWindow = new DtmfPresetManagerWindow(
                settingsManager.GetDtmfPresetConfigs(),
                BuildDtmfPresetTargetOptions(),
                SaveDtmfPresetManagerItems,
                SendDtmfPresetManagerItemAsync)
            {
                Owner = this
            };

            managerWindow.ShowDialog();
        }

        private List<DtmfPresetManagerWindow.DtmfPresetTargetItem> BuildDtmfPresetTargetOptions()
        {
            List<DtmfPresetManagerWindow.DtmfPresetTargetItem> targets = new List<DtmfPresetManagerWindow.DtmfPresetTargetItem>();
            List<ChannelBox> selectedChannels = selectedChannelsManager.GetSelectedChannels()
                .Where(IsTonePresetTargetEligible)
                .ToList();

            List<ChannelBox> pageSelectedChannels = selectedChannels
                .Where(channel => channel.PageState)
                .ToList();
            pageSelectedChannels = ResolveAlertToneTransmitTargets(pageSelectedChannels.Concat(GetActiveAlertToneGroupTargetChannels()));

            if (pageSelectedChannels.Count > 0)
            {
                targets.Add(new DtmfPresetManagerWindow.DtmfPresetTargetItem
                {
                    DisplayName = $"Page-selected resources ({pageSelectedChannels.Count})",
                    Key = string.Empty,
                    Channels = pageSelectedChannels,
                    ClearPageStateAfterSend = true
                });
            }

            foreach (ChannelBox channel in selectedChannels.OrderBy(channel => channel.ChannelName, StringComparer.OrdinalIgnoreCase))
            {
                bool ambiguous = IsAmbiguousResourceKey(BuildChannelSelectionKey(channel));
                targets.Add(new DtmfPresetManagerWindow.DtmfPresetTargetItem
                {
                    Key = BuildChannelSelectionKey(channel),
                    IsAmbiguous = ambiguous,
                    DisplayName = DescribeToneTarget(channel, ambiguous),
                    Channels = new List<ChannelBox> { channel },
                    ClearPageStateAfterSend = false
                });
            }

            return targets;
        }

        private void SaveDtmfPresetManagerItems(IReadOnlyList<DtmfPresetManagerWindow.DtmfPresetManagerItem> items)
        {
            settingsManager.SaveDtmfPresetConfigs((items ?? Array.Empty<DtmfPresetManagerWindow.DtmfPresetManagerItem>())
                .Select(ToDtmfPresetConfig));
        }

        private async Task<bool> SendDtmfPresetManagerItemAsync(
            DtmfPresetManagerWindow.DtmfPresetManagerItem item,
            DtmfPresetManagerWindow.DtmfPresetTargetItem target)
        {
            SettingsManager.DtmfPresetConfig preset = ToDtmfPresetConfig(item);
            return await SendDtmfStackAsync(
                preset.Steps,
                target?.Channels ?? Array.Empty<ChannelBox>(),
                "DTMF TONE",
                clearPageStateAfterSend: target?.ClearPageStateAfterSend == true,
                sendStartSignal: true);
        }

        private static SettingsManager.DtmfPresetConfig ToDtmfPresetConfig(DtmfPresetManagerWindow.DtmfPresetManagerItem item)
        {
            IEnumerable<DtmfPresetManagerWindow.DtmfPresetStepItem> steps =
                item?.Steps ?? Enumerable.Empty<DtmfPresetManagerWindow.DtmfPresetStepItem>();

            return new SettingsManager.DtmfPresetConfig
            {
                Id = string.IsNullOrWhiteSpace(item?.Id) ? Guid.NewGuid().ToString("N") : item.Id,
                DisplayName = string.IsNullOrWhiteSpace(item?.DisplayName) ? "DTMF Preset" : item.DisplayName.Trim(),
                TargetResourceKey = item?.TargetResourceKey ?? string.Empty,
                Steps = steps
                    .Where(step => step != null)
                    .Select(step => new SettingsManager.DtmfPresetStep
                    {
                        Kind = string.Equals(step.Kind, SettingsManager.TONE_PRESET_STEP_KIND_HOLD, StringComparison.OrdinalIgnoreCase)
                            ? SettingsManager.TONE_PRESET_STEP_KIND_HOLD
                            : SettingsManager.DTMF_PRESET_STEP_KIND_DIGIT,
                        Digit = step.Digit,
                        DurationSeconds = step.DurationSeconds
                    })
                    .ToList()
            };
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void OpenUserBackground_Click(object sender, RoutedEventArgs e)
        {
            if (!windowLoaded)
                return;

            OpenFileDialog openFileDialog = new OpenFileDialog
            {
                Filter = "JPEG Files (*.jpg)|*.jpg|PNG Files (*.png)|*.png|All Files (*.*)|*.*",
                Title = "Open User Background"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                settingsManager.UserBackgroundImage = openFileDialog.FileName;
                settingsManager.SaveSettings();
                UpdateBackground();
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ToggleDarkMode_Click(object sender, RoutedEventArgs e)
        {
            if (!windowLoaded)
                return;

            settingsManager.DarkMode = menuDarkMode.IsChecked;
            UpdateBackground();
            patchGroupsWindow?.RefreshTheme();
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ToggleLockWidgets_Click(object sender, RoutedEventArgs e)
        {
            if (!windowLoaded)
                return;

            settingsManager.LockWidgets = menuToggleLockWidgets.IsChecked;
            if (settingsManager.LockWidgets)
            {
                CancelRegionDrawing();
                ClearLayoutSelection();
            }
            foreach (var frame in tabCanvases.Values.SelectMany(canvas => canvas.Children.OfType<RegionFrameView>()))
                frame.SetLocked(settingsManager.LockWidgets);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ToggleSnapCallHistory_Click(object sender, RoutedEventArgs e)
        {
            if (!windowLoaded)
                return;

            settingsManager.SnapCallHistoryToWindow = menuSnapCallHistory.IsChecked;
            settingsManager.SaveSettings();
            ApplyDockedCallHistory();
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ToggleKeepWindowOnTop_Click(object sender, RoutedEventArgs e)
        {
            this.Topmost = !this.Topmost;

            if (!windowLoaded)
                return;

            settingsManager.KeepWindowOnTop = !settingsManager.KeepWindowOnTop;
        }

        private void SnapCardsToGrid_Click(object sender, RoutedEventArgs e)
        {
            const double startX = 20;
            const double startY = 20;
            const double streamWidth = 178;
            const double streamHeight = 90;
            const double spacingX = 5;
            const double spacingY = 10;

            Canvas canvas = GetActiveCanvas();
            if (canvas == null || !ConfirmWindow.Ask(this, $"Reset the layout of \"{GetTabDisplayName(resourceTabs.SelectedItem as TabItem)}\"?",
                "Everything on this tab goes back to the default grid. This can't be undone.", "Reset") || canvas != GetActiveCanvas())
                return;

            double layoutWidth = canvas.Parent is ScrollViewer viewer ? viewer.ViewportWidth : canvas.ActualWidth;
            if (layoutWidth < 200)
                layoutWidth = ActualWidth;

            double x = startX;
            double y = startY;
            double rowHeight = 0;

            foreach (UIElement element in canvas.Children)
            {
                if (element is not ChannelBox &&
                    element is not SystemStatusBox &&
                    element is not AlertTone &&
                    element is not WebStreamChip)
                    continue;

                Canvas.SetLeft(element, x);
                Canvas.SetTop(element, y);
                double elementWidth = ChannelBox.NORMAL_CARD_WIDTH;
                double elementHeight = ChannelBox.NORMAL_CARD_HEIGHT;
                if (element is ChannelBox sizedChannelBox)
                {
                    elementWidth = sizedChannelBox.Width > 0 ? sizedChannelBox.Width : ChannelBox.NORMAL_CARD_WIDTH;
                    elementHeight = sizedChannelBox.Height > 0 ? sizedChannelBox.Height : ChannelBox.NORMAL_CARD_HEIGHT;
                }
                else if (element is AlertTone chip)
                {
                    elementWidth = chip.Width;
                    elementHeight = chip.Height;
                }
                else if (element is WebStreamChip)
                {
                    elementWidth = streamWidth;
                    elementHeight = streamHeight;
                }
                rowHeight = Math.Max(rowHeight, elementHeight);

                if (element is ChannelBox channelBox)
                {
                    settingsManager.UpdateChannelPosition(GetChannelPositionKey(channelBox), x, y);
                }
                else if (element is SystemStatusBox systemStatusBox)
                {
                    settingsManager.SystemStatusPositions[systemStatusBox.SystemName] =
                        new ChannelPosition { X = x, Y = y };
                }
                else if (element is AlertTone alertTone)
                {
                    settingsManager.UpdateAlertTonePositionById(alertTone.AlertToneId, alertTone.PlacementTab, x, y);
                }
                else if (element is WebStreamChip streamChip)
                {
                    settingsManager.UpdateWebStreamPosition(streamChip.DisplayName, x, y);
                }

                x += elementWidth + spacingX;

                if (x + elementWidth > layoutWidth)
                {
                    x = startX;
                    y += rowHeight + spacingY;
                    rowHeight = 0;
                }
            }

            settingsManager.SaveSettings();
        }

        private void AttachLayoutSelectionCanvasEvents(Canvas canvas)
        {
            if (canvas == null)
                return;

            canvas.PreviewMouseLeftButtonDown -= LayoutCanvas_PreviewMouseLeftButtonDown;
            canvas.PreviewMouseMove -= LayoutCanvas_PreviewMouseMove;
            canvas.PreviewMouseLeftButtonUp -= LayoutCanvas_PreviewMouseLeftButtonUp;
            canvas.MouseRightButtonUp -= RegionCanvas_RightButtonUp;

            canvas.PreviewMouseLeftButtonDown += LayoutCanvas_PreviewMouseLeftButtonDown;
            canvas.PreviewMouseMove += LayoutCanvas_PreviewMouseMove;
            canvas.PreviewMouseLeftButtonUp += LayoutCanvas_PreviewMouseLeftButtonUp;
            canvas.MouseRightButtonUp += RegionCanvas_RightButtonUp;
        }

        private void LayoutCanvas_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (settingsManager.LockWidgets || sender is not Canvas canvas || e.OriginalSource != canvas)
                return;

            ClearLayoutSelection();
            BeginLayoutSelection(canvas, e.GetPosition(canvas));
            e.Handled = true;
        }

        private void LayoutCanvas_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (!isLayoutSelecting || layoutSelectionCanvas == null || layoutSelectionRectangle == null)
                return;

            if (e.LeftButton != MouseButtonState.Pressed)
            {
                CompleteLayoutSelection();
                return;
            }

            UpdateLayoutSelectionRectangle(e.GetPosition(layoutSelectionCanvas));
            e.Handled = true;
        }

        private void LayoutCanvas_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!isLayoutSelecting)
                return;

            CompleteLayoutSelection();
            e.Handled = true;
        }

        private void BeginLayoutSelection(Canvas canvas, Point startPoint)
        {
            isLayoutSelecting = true;
            layoutSelectionCanvas = canvas;
            layoutSelectionStartPoint = startPoint;

            layoutSelectionRectangle = new System.Windows.Shapes.Rectangle
            {
                Stroke = Brushes.DeepSkyBlue,
                StrokeThickness = 1,
                StrokeDashArray = new DoubleCollection { 3, 2 },
                Fill = new SolidColorBrush(Color.FromArgb(45, 0, 122, 204)),
                IsHitTestVisible = false
            };

            Canvas.SetLeft(layoutSelectionRectangle, startPoint.X);
            Canvas.SetTop(layoutSelectionRectangle, startPoint.Y);
            Canvas.SetZIndex(layoutSelectionRectangle, int.MaxValue);
            canvas.Children.Add(layoutSelectionRectangle);
            canvas.CaptureMouse();
        }

        private void UpdateLayoutSelectionRectangle(Point currentPoint)
        {
            double left = Math.Min(layoutSelectionStartPoint.X, currentPoint.X);
            double top = Math.Min(layoutSelectionStartPoint.Y, currentPoint.Y);
            double width = Math.Abs(currentPoint.X - layoutSelectionStartPoint.X);
            double height = Math.Abs(currentPoint.Y - layoutSelectionStartPoint.Y);

            Canvas.SetLeft(layoutSelectionRectangle, left);
            Canvas.SetTop(layoutSelectionRectangle, top);
            layoutSelectionRectangle.Width = width;
            layoutSelectionRectangle.Height = height;
        }

        private void CompleteLayoutSelection()
        {
            Canvas canvas = layoutSelectionCanvas;
            System.Windows.Shapes.Rectangle rectangle = layoutSelectionRectangle;

            if (canvas == null || rectangle == null)
            {
                isLayoutSelecting = false;
                return;
            }

            Rect selectionBounds = new Rect(
                Canvas.GetLeft(rectangle),
                Canvas.GetTop(rectangle),
                rectangle.Width,
                rectangle.Height);

            bool isTinySelection =
                selectionBounds.Width < SystemParameters.MinimumHorizontalDragDistance &&
                selectionBounds.Height < SystemParameters.MinimumVerticalDragDistance;

            List<UIElement> selected = new List<UIElement>();
            try
            {
                if (!isTinySelection)
                {
                    selected = canvas.Children
                        .OfType<UIElement>()
                        .Where(element => !ReferenceEquals(element, rectangle))
                        .Where(IsMovableLayoutWidget)
                        .Where(element => selectionBounds.IntersectsWith(GetLayoutSelectionBounds(element)))
                        .ToList();
                }
            }
            finally
            {
                if (canvas.Children.Contains(rectangle))
                    canvas.Children.Remove(rectangle);

                if (canvas.IsMouseCaptured)
                    canvas.ReleaseMouseCapture();

                layoutSelectionRectangle = null;
                layoutSelectionCanvas = null;
                isLayoutSelecting = false;
            }

            if (isTinySelection)
                ClearLayoutSelection();
            else
                SetLayoutSelection(selected);
        }

        private void SetLayoutSelection(IEnumerable<UIElement> elements)
        {
            ClearLayoutSelection();

            foreach (UIElement element in elements ?? Enumerable.Empty<UIElement>())
            {
                if (!layoutSelectedElements.Add(element))
                    continue;

                layoutSelectionOriginalEffects[element] = element.Effect;
                element.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.DeepSkyBlue,
                    BlurRadius = 14,
                    ShadowDepth = 0,
                    Opacity = 0.95
                };
            }
        }

        private void ClearLayoutSelection()
        {
            foreach (UIElement element in layoutSelectedElements.ToList())
            {
                if (layoutSelectionOriginalEffects.TryGetValue(element, out var originalEffect))
                    element.Effect = originalEffect;
                else
                    element.ClearValue(UIElement.EffectProperty);
            }

            layoutSelectedElements.Clear();
            layoutSelectionOriginalEffects.Clear();
            layoutDragStartPositions.Clear();
            isLayoutGroupDrag = false;
        }

        private static bool IsMovableLayoutWidget(UIElement element)
        {
            return element is ChannelBox ||
                   element is SystemStatusBox ||
                   element is AlertTone ||
                   element is RegionFrameView ||
                   element is WebStreamChip;
        }

        private static Rect GetLayoutSelectionBounds(UIElement element)
        {
            // A marquee inside a frame should only pick up the frame if it crosses the label.
            if (element is RegionFrameView frame)
                return new Rect(frame.MoveHandle.TranslatePoint(new Point(), frame.Parent as Canvas), frame.MoveHandle.RenderSize);

            return new Rect(GetCanvasLeft(element), GetCanvasTop(element), element.RenderSize.Width, element.RenderSize.Height);
        }

        internal static double SnapToLayoutGrid(double value) => Math.Round(value / GridSize) * GridSize;

        private static void GetCanvasMovementBounds(Canvas canvas, out double maxWidth, out double maxHeight)
        {
            ScrollViewer scrollViewer = canvas.Parent as ScrollViewer;
            maxWidth = scrollViewer != null ? Math.Max(canvas.ActualWidth, scrollViewer.ViewportWidth) : canvas.ActualWidth;
            maxHeight = scrollViewer != null ? Math.Max(canvas.ActualHeight, scrollViewer.ViewportHeight) : canvas.ActualHeight;

            if (maxHeight < 100)
                maxHeight = 10000;
            if (maxWidth < 100)
                maxWidth = 10000;
        }

        private static double GetCanvasLeft(UIElement element)
        {
            double left = Canvas.GetLeft(element);
            return double.IsNaN(left) ? 0 : left;
        }

        private static double GetCanvasTop(UIElement element)
        {
            double top = Canvas.GetTop(element);
            return double.IsNaN(top) ? 0 : top;
        }

        private string GetChannelPositionKey(ChannelBox card) => card.ConfiguredChannel == null
            ? card.ChannelSettingsKey
            : ResourceIdentity.BuildPositionKey(card.ConfiguredChannel, GetConfiguredChannels());

        private void PersistWidgetPositions(IEnumerable<UIElement> elements)
        {
            bool changed = false;
            bool alertToneChanged = false;
            List<SettingsManager.AlertToneConfig> alertToneConfigs = null;

            foreach (UIElement element in elements ?? Enumerable.Empty<UIElement>())
            {
                double left = GetCanvasLeft(element);
                double top = GetCanvasTop(element);

                if (element is ChannelBox channelBox)
                {
                    settingsManager.ChannelPositions[GetChannelPositionKey(channelBox)] = new ChannelPosition { X = left, Y = top };
                    changed = true;
                }
                else if (element is RegionFrameView frame)
                {
                    frame.CommitPosition();
                    changed = true;
                }
                else if (element is WebStreamChip streamChip)
                {
                    settingsManager.WebStreamPositions[streamChip.DisplayName] = new ChannelPosition { X = left, Y = top };
                    changed = true;
                }
                else if (element is SystemStatusBox systemStatusBox)
                {
                    settingsManager.SystemStatusPositions[systemStatusBox.SystemName] = new ChannelPosition { X = left, Y = top };
                    changed = true;
                }
                else if (element is AlertTone alertTone && !string.IsNullOrWhiteSpace(alertTone.AlertToneId))
                {
                    alertToneConfigs ??= settingsManager.GetAlertToneConfigs();
                    SettingsManager.AlertToneConfig config = alertToneConfigs
                        .FirstOrDefault(t => string.Equals(t.Id, alertTone.AlertToneId, StringComparison.OrdinalIgnoreCase));
                    if (config != null)
                    {
                        config.MainTabs[alertTone.PlacementTab] = new ChannelPosition { X = left, Y = top };
                        alertToneChanged = true;
                    }
                }
            }

            if (alertToneChanged)
                settingsManager.SaveAlertToneConfigs(alertToneConfigs);
            else if (changed)
                settingsManager.SaveSettings();
        }

        /** Widget Controls */

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ChannelBox_HoldChannelButtonClicked(object sender, ChannelBox e)
        {
            if (e.IsLocalPlayback)
                return;

            if (!e.HoldState)
                StopTonePlaybackForChannel(e, sendFallbackEndSignal: true);
        }

        /// <summary>
        /// Persists selectable encryption state for the channel's configured system/talkgroup.
        /// </summary>
        private void ChannelBox_SelectableEncryptionClicked(object sender, ChannelBox e)
        {
            if (e == null)
                return;

            Codeplug.Channel cpgChannel = e.ConfiguredChannel;
            if (cpgChannel == null || !cpgChannel.SelectableEncryption || !cpgChannel.HasSelectableTxProtection())
                return;

            settingsManager.UpdateSelectableEncryptionState(
                BuildSelectableEncryptionStateKey(cpgChannel.System, cpgChannel.Tgid),
                e.IsTxEncrypted);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ChannelBox_PageButtonClicked(object sender, ChannelBox e)
        {
            if (e.IsLocalPlayback)
                return;

            // With nothing armed, a tone goes to cards that are not armed. Their button stops it too, instead of arming them.
            if (e.PageState && IsAlertToneButtonPlayingOn(e))
            {
                e.PageState = false;
                StopTonePlaybackForChannel(e, sendFallbackEndSignal: false);
                return;
            }

            if (!TryResolveChannelEndpoint(e, out Codeplug.Channel cpgChannel, out Codeplug.System system, out PeerSystem fne, out string endpointError))
            {
                if (TryHandleDisconnectedFneEndpoint(e, system, $"Page select {e.ChannelName}"))
                {
                    e.PageState = false;
                    return;
                }

                MessageBox.Show($"{endpointError} {PLEASE_CHECK_CODEPLUG}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                e.IsSelected = false;
                selectedChannelsManager.RemoveSelectedChannel(e);
                return;
            }

            if (e.PageState)
            {
                if (!ValidateFneConnectionAvailable(system.Name, e, current => current.PageState = false))
                    return;

                if (!ValidateTalkgroupAvailability(fne, cpgChannel, e, current => current.PageState = false))
                    return;

                if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.P25)
                    fne.SendP25TDU(uint.Parse(system.Rid), uint.Parse(cpgChannel.Tgid), true, encrypted: e.IsTxEncrypted && cpgChannel.HasEncryptionConfig());
            }
            else
            {
                if (StopTonePlaybackForChannel(e, sendFallbackEndSignal: false))
                    return;

                if (IsFneSystemConnected(system.Name) && cpgChannel.GetChannelMode() == Codeplug.ChannelMode.P25)
                {
                    if (e.TxStreamId != 0)
                        EndP25Transmission(e, fne, cpgChannel, system, uint.Parse(cpgChannel.GetSourceRid(system)), e.TxStreamId);
                    else
                    {
                        try { fne.SendP25TDU(uint.Parse(system.Rid), uint.Parse(cpgChannel.Tgid), false); }
                        catch (Exception ex) { Log.WriteWarning($"Page release failed for {e.ChannelName}: {ex.Message}"); }
                    }
                }
                else if (!IsFneSystemConnected(system.Name))
                    Log.WriteWarning($"Page TDU end skipped for {e.ChannelName}; FNE system '{system.Name}' is disconnected.");
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ChannelBox_PTTButtonClicked(object sender, ChannelBox e)
        {
            if (App.NoAudio && e.PttState)
            {
                e.PttState = false;
                RefuseTransmit("NO LOCAL AUDIO", App.NO_AUDIO_MESSAGE, e);
                return;
            }
            if (e.IsLocalPlayback)
                return;
            if (!e.PttState && e.TxStreamId == 0)
                return;

            Codeplug.System system = Codeplug.GetSystemForChannel(e.ConfiguredChannel);
            if (system == null)
            {
                RefuseTransmit("INVALID SYSTEM", $"{e.ChannelName} refers to an {INVALID_SYSTEM} {e.SystemName}. {PLEASE_CHECK_CODEPLUG}", e);
                e.IsSelected = false;
                selectedChannelsManager.RemoveSelectedChannel(e);
                return;
            }

            Codeplug.Channel cpgChannel = e.ConfiguredChannel;
            if (cpgChannel == null)
            {
                // bryanb: this should actually never happen...
                RefuseTransmit("INVALID CHANNEL", $"{e.ChannelName} refers to an {INVALID_CODEPLUG_CHANNEL}. {PLEASE_CHECK_CODEPLUG}", e);
                e.IsSelected = false;
                selectedChannelsManager.RemoveSelectedChannel(e);
                return;
            }

            PeerSystem fne = fneSystemManager.GetFneSystem(system.Name);
            if (fne == null)
            {
                if (TryHandleDisconnectedFneEndpoint(e, system, $"PTT click {e.ChannelName}"))
                {
                    if (e.PttState)
                        SignalConsoleGpioPttDenied();
                    e.PttState = false;
                    e.VolumeMeterLevel = 0;
                    ResetChannel(e);
                    return;
                }

                RefuseTransmit("NO FNE", $"{e.ChannelName} has a {ERR_INVALID_FNE_REF}. {PLEASE_RESTART_CONSOLE}", e);
                e.IsSelected = false;
                selectedChannelsManager.RemoveSelectedChannel(e);
                return;
            }

            if (!e.IsSelected && e.PttState)
                return;

            uint srcId = uint.Parse(cpgChannel.GetSourceRid(system));
            uint dstId = uint.Parse(cpgChannel.Tgid);

            if (e.PttState)
            {
                if (!ValidateFneConnectionAvailable(system.Name, e, current =>
                {
                    current.PttState = false;
                    ResetChannel(current);
                    current.VolumeMeterLevel = 0;
                }))
                    return;

                if (!ValidateTalkgroupAvailability(fne, cpgChannel, e, current =>
                {
                    current.PttState = false;
                    ResetChannel(current);
                    current.VolumeMeterLevel = 0;
                }))
                    return;

                if (!ValidateP25Transmit(cpgChannel, e))
                {
                    SignalConsoleGpioPttDenied();
                    e.PttState = false;
                    ResetChannel(e);
                    e.VolumeMeterLevel = 0;
                    return;
                }

                EnsureAudioInputCaptureHealthy("channel PTT start");
                ApplyRxPlaybackMuteForTransmitStart();

                if (e.TxStreamId != 0)
                    Log.WriteWarning($"{e.ChannelName} CHANNEL still had a TxStreamId? This shouldn't happen.");

                e.TxStreamId = fne.NewStreamId();
                StartOperatorPtt(e);
                Log.WriteLine($"({system.Name}) {e.ChannelMode.ToUpperInvariant()} Traffic *CALL START     * SRC_ID {srcId} TGID {dstId} [STREAM ID {e.TxStreamId}]");
                e.VolumeMeterLevel = 0;
                BeginTarTxRecording(e, system, cpgChannel, e.TxStreamId);

                if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.P25)
                    fne.SendP25TDU(srcId, dstId, true, encrypted: e.IsTxEncrypted && cpgChannel.HasEncryptionConfig());

                PlayTalkPermitTone();
            }
            else
            {
                StopOperatorPtt(e);
                e.VolumeMeterLevel = 0;
                Log.WriteLine($"({system.Name}) {e.ChannelMode.ToUpperInvariant()} Traffic *CALL END       * SRC_ID {srcId} TGID {dstId} [STREAM ID {e.TxStreamId}]");
                EndTarTxRecording(e, system, cpgChannel);
                if (IsFneSystemConnected(system.Name))
                {
                    if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.P25)
                        EndP25Transmission(e, fne, cpgChannel, system, srcId, e.TxStreamId);
                    else if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.DMR)
                        EndDmrTransmission(e);
                }
                else
                {
                    Log.WriteWarning($"Call end network signal skipped for {e.ChannelName}; FNE system '{system.Name}' is disconnected.");
                }

                // reset values
                ResetChannel(e);
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ChannelBox_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (settingsManager.LockWidgets || !(sender is UIElement element))
                return;

            Canvas targetCanvas = GetCanvasForElement(element);
            if (targetCanvas == null)
                return;

            if (!layoutSelectedElements.Contains(element))
                ClearLayoutSelection();

            draggedElement = element;
            startPoint = e.GetPosition(targetCanvas);
            offsetX = startPoint.X - GetCanvasLeft(draggedElement);
            offsetY = startPoint.Y - GetCanvasTop(draggedElement);
            isDragging = true;
            isLayoutGroupDrag = layoutSelectedElements.Count > 1 && layoutSelectedElements.Contains(element);

            layoutDragStartPositions.Clear();
            if (isLayoutGroupDrag)
            {
                layoutGroupDragStartPoint = startPoint;
                foreach (UIElement selectedElement in layoutSelectedElements)
                {
                    if (targetCanvas.Children.Contains(selectedElement))
                        layoutDragStartPositions[selectedElement] = new Point(GetCanvasLeft(selectedElement), GetCanvasTop(selectedElement));
                }
            }

            Cursor = Cursors.ScrollAll;

            element.CaptureMouse();
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ChannelBox_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (settingsManager.LockWidgets || !isDragging || draggedElement == null)
                return;

            Cursor = Cursors.Arrow;

            isDragging = false;
            if (isLayoutGroupDrag)
            {
                PersistWidgetPositions(layoutDragStartPositions.Keys);
                layoutDragStartPositions.Clear();
                isLayoutGroupDrag = false;
            }

            if (draggedElement != null)
            {
                draggedElement.ReleaseMouseCapture();
                draggedElement = null;
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ChannelBox_MouseMove(object sender, MouseEventArgs e)
        {
            if (settingsManager.LockWidgets || !isDragging || draggedElement == null) 
                return;

            // Get the canvas that contains the dragged element
            Canvas targetCanvas = GetCanvasForElement(draggedElement);
            if (targetCanvas == null)
                return;

            Point currentPosition = e.GetPosition(targetCanvas);

            // Move the current marquee selection as a block when the dragged widget is selected.
            if (isLayoutGroupDrag && layoutDragStartPositions.Count > 0 && layoutDragStartPositions.ContainsKey(draggedElement))
            {
                double deltaX = SnapToLayoutGrid(currentPosition.X - layoutGroupDragStartPoint.X);
                double deltaY = SnapToLayoutGrid(currentPosition.Y - layoutGroupDragStartPoint.Y);

                GetCanvasMovementBounds(targetCanvas, out double groupMaxWidth, out double groupMaxHeight);

                foreach (KeyValuePair<UIElement, Point> kvp in layoutDragStartPositions)
                {
                    UIElement element = kvp.Key;
                    Point originalPosition = kvp.Value;
                    deltaX = Math.Max(deltaX, -originalPosition.X);
                    deltaY = Math.Max(deltaY, -originalPosition.Y);
                    deltaX = Math.Min(deltaX, groupMaxWidth - element.RenderSize.Width - originalPosition.X);
                    deltaY = Math.Min(deltaY, groupMaxHeight - element.RenderSize.Height - originalPosition.Y);
                }

                foreach (KeyValuePair<UIElement, Point> kvp in layoutDragStartPositions)
                {
                    Canvas.SetLeft(kvp.Key, kvp.Value.X + deltaX);
                    Canvas.SetTop(kvp.Key, kvp.Value.Y + deltaY);
                }

                return;
            }

            // Calculate the new position with snapping to the grid
            double newLeft = SnapToLayoutGrid(currentPosition.X - offsetX);
            double newTop = SnapToLayoutGrid(currentPosition.Y - offsetY);

            GetCanvasMovementBounds(targetCanvas, out double maxWidth, out double maxHeight);

            // Ensure the box stays within canvas bounds (but allow free movement if canvas is small)
            newLeft = Math.Max(0, Math.Min(newLeft, maxWidth - draggedElement.RenderSize.Width));
            newTop = Math.Max(0, Math.Min(newTop, maxHeight - draggedElement.RenderSize.Height));

            // Apply snapped position
            Canvas.SetLeft(draggedElement, newLeft);
            Canvas.SetTop(draggedElement, newTop);

            // Save the new position if it's a ChannelBox
            if (draggedElement is ChannelBox channelBox)
                settingsManager.UpdateChannelPosition(GetChannelPositionKey(channelBox), newLeft, newTop);
            else if (draggedElement is WebStreamChip streamChip)
                settingsManager.UpdateWebStreamPosition(streamChip.DisplayName, newLeft, newTop);
        }

        /// <summary>
        /// Tracks the start point for channel drag into patch groups.
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ChannelBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not ChannelBox channel)
                return;

            // Ignore patch-group drag workflow entirely unless a group is currently in edit mode.
            if (patchGroupsWindow?.IsAnyGroupEditing != true)
            {
                channelDragSource = null;
                channelDragMoved = false;
                channelDragSuppressSelection = false;
                channel.SuppressSelectionToggle = false;
                return;
            }

            channelDragSource = channel;
            channelDragStartPoint = e.GetPosition(null);
            channelDragMoved = false;
            channelDragSuppressSelection = true;
            channel.SuppressSelectionToggle = true;
        }

        /// <summary>
        /// Starts drag operation from main channel widgets into patch groups.
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ChannelBox_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (patchGroupsWindow?.IsAnyGroupEditing != true)
            {
                if (channelDragSource != null)
                    channelDragSource.SuppressSelectionToggle = false;
                channelDragSource = null;
                channelDragMoved = false;
                channelDragSuppressSelection = false;
                return;
            }

            ChannelBox dragSource = channelDragSource;
            if (dragSource == null || e.LeftButton != MouseButtonState.Pressed)
                return;
            if (dragSource.IsLocalPlayback)
                return;

            Point currentPosition = e.GetPosition(null);
            Vector delta = currentPosition - channelDragStartPoint;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;

            channelDragMoved = true;

            string systemName = dragSource.ResourceSystemName;
            string tgid = dragSource.DstId?.Trim();
            if (string.IsNullOrWhiteSpace(systemName) || string.IsNullOrWhiteSpace(tgid))
                return;

            PatchGroupsWindow.ChannelDragData dragPayload = new PatchGroupsWindow.ChannelDragData
            {
                ChannelName = dragSource.ChannelName,
                SystemName = systemName,
                Tgid = tgid
            };
            System.Windows.DataObject data = new System.Windows.DataObject(PatchGroupsWindow.CHANNEL_DRAG_FORMAT, dragPayload);
            try
            {
                DragDrop.DoDragDrop(dragSource, data, System.Windows.DragDropEffects.Copy);
            }
            finally
            {
                dragSource.SuppressSelectionToggle = false;
                if (ReferenceEquals(channelDragSource, dragSource))
                    channelDragSource = null;
                channelDragSuppressSelection = false;
            }
        }

        /// <summary>
        /// Completes click-vs-drag handling for patch edit drag workflow.
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ChannelBox_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is not ChannelBox channel)
                return;
            if (!ReferenceEquals(channel, channelDragSource))
            {
                channel.SuppressSelectionToggle = false;
                return;
            }

            // If this started in patch edit mode but did not become a drag, preserve normal click behavior.
            if (channelDragSuppressSelection && !channelDragMoved)
                channel.ProcessSelectionClick(e);

            channel.SuppressSelectionToggle = false;
            channelDragSource = null;
            channelDragMoved = false;
            channelDragSuppressSelection = false;
        }

        /// <summary>
        /// Gets the canvas that contains the given element
        /// </summary>
        private Canvas GetCanvasForElement(UIElement element)
        {
            // Check if element is mapped to a tab
            if (elementToTabMap.TryGetValue(element, out TabItem tab) && tabCanvases.ContainsKey(tab))
            {
                return tabCanvases[tab];
            }
            
            // Check all tab canvases
            foreach (var kvp in tabCanvases)
            {
                if (kvp.Value.Children.Contains(element))
                {
                    elementToTabMap[element] = kvp.Key;
                    return kvp.Value;
                }
            }
            
            // Fallback to original canvas
            if (channelsCanvas.Children.Contains(element))
            {
                // Map to first tab if it exists
                if (resourceTabs.Items.Count > 0 && resourceTabs.Items[0] is TabItem firstTab)
                {
                    elementToTabMap[element] = firstTab;
                }
                return channelsCanvas;
            }
            
            return GetActiveCanvas();
        }

        /// <summary>
        /// Gets configured channels across all zones.
        /// </summary>
        /// <returns></returns>
        private IEnumerable<Codeplug.Channel> GetConfiguredChannels()
        {
            if (Codeplug?.Zones == null)
                return Enumerable.Empty<Codeplug.Channel>();

            return Codeplug.Zones.SelectMany(z => z.Channels ?? new List<Codeplug.Channel>());
        }

        private IEnumerable<Codeplug.WebStream> GetConfiguredWebStreams()
        {
            if (Codeplug?.Zones == null)
                return Enumerable.Empty<Codeplug.WebStream>();

            return Codeplug.Zones.SelectMany(z => z.WebStreams ?? new List<Codeplug.WebStream>());
        }

        private bool TryResolveChannelEndpoint(ChannelBox channel, out Codeplug.Channel cpgChannel, out Codeplug.System system, out PeerSystem fne, out string failureMessage)
        {
            cpgChannel = null;
            system = null;
            fne = null;
            failureMessage = string.Empty;

            if (channel == null)
            {
                failureMessage = $"{INVALID_CODEPLUG_CHANNEL}. {ERR_INVALID_CODEPLUG}.";
                return false;
            }

            Codeplug.Channel resolvedChannel = channel.ConfiguredChannel;

            if (resolvedChannel == null)
            {
                failureMessage = $"{channel.ChannelName} refers to an {INVALID_CODEPLUG_CHANNEL}. {ERR_INVALID_CODEPLUG}.";
                return false;
            }

            cpgChannel = resolvedChannel;
            system = Codeplug?.GetSystemForChannel(resolvedChannel);
            if (system == null)
            {
                failureMessage = $"{channel.ChannelName} refers to an {INVALID_SYSTEM} {resolvedChannel.System}. {ERR_INVALID_CODEPLUG}.";
                return false;
            }

            fne = fneSystemManager.GetFneSystem(system.Name);
            if (fne == null)
            {
                failureMessage = $"{channel.ChannelName} has a {ERR_INVALID_FNE_REF}. {ERR_INVALID_CODEPLUG}.";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Builds a stable settings key for selectable encryption state.
        /// </summary>
        private static string BuildSelectableEncryptionStateKey(string systemName, string tgid)
        {
            return ResourceIdentity.Build(systemName, tgid);
        }

        private static string BuildChannelSelectionKey(ChannelBox channel)
        {
            if (channel == null)
                return string.Empty;

            return ResourceIdentity.Build(channel.ResourceSystemName, channel.DstId);
        }

        private void PersistSelectedResourceState(bool saveSettings = true)
        {
            if (settingsManager.RestoreSelectedChannelsOnStartup)
            {
                settingsManager.SelectedChannels = GetSelectedChannelsForPersistence()
                    .Where(c => !c.IsLocalPlayback)
                    .Select(BuildChannelSelectionKey)
                    .Where(key => !string.IsNullOrWhiteSpace(key))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                settingsManager.SelectedWebStreams = GetAllWebStreamChips()
                    .Where(s => s.IsActive)
                    .Select(s => s.DisplayName)
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            else
            {
                settingsManager.SelectedChannels = new List<string>();
                settingsManager.SelectedWebStreams = new List<string>();
            }

            if (saveSettings)
                settingsManager.SaveSettings();
        }

        private IEnumerable<ChannelBox> GetSelectedChannelsForPersistence()
        {
            List<ChannelBox> visualSelections = GetAllCanvases()
                .SelectMany(canvas => canvas.Children.OfType<ChannelBox>())
                .Where(channel => channel.IsSelected)
                .Distinct()
                .ToList();

            if (visualSelections.Count > 0)
                return visualSelections;

            return selectedChannelsManager.GetSelectedChannels();
        }

        private bool PruneHiddenZoneSelectedResourceState(HashSet<string> hiddenZoneNames, bool saveSettings = true)
        {
            if (Codeplug?.Zones == null || hiddenZoneNames == null || hiddenZoneNames.Count == 0)
                return false;

            HashSet<string> hiddenChannelKeys = GetHiddenZoneChannelKeys(hiddenZoneNames);
            HashSet<string> hiddenChannelNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> hiddenWebStreamNames = GetHiddenZoneWebStreamNames(hiddenZoneNames);

            foreach (Codeplug.Zone zone in Codeplug.Zones.Where(zone => IsZoneHidden(zone, hiddenZoneNames)))
            {
                foreach (Codeplug.Channel channel in zone.Channels ?? new List<Codeplug.Channel>())
                {
                    if (!string.IsNullOrWhiteSpace(channel.Name))
                        hiddenChannelNames.Add(channel.Name.Trim());
                }
            }

            bool changed = false;
            if (settingsManager.SelectedChannels != null)
            {
                List<string> selectedChannels = settingsManager.SelectedChannels
                    .Where(key => !string.IsNullOrWhiteSpace(key) &&
                                  !hiddenChannelKeys.Contains(key.Trim()) &&
                                  !hiddenChannelNames.Contains(key.Trim()))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (!settingsManager.SelectedChannels.SequenceEqual(selectedChannels, StringComparer.OrdinalIgnoreCase))
                {
                    settingsManager.SelectedChannels = selectedChannels;
                    changed = true;
                }
            }

            if (settingsManager.SelectedWebStreams != null)
            {
                List<string> selectedWebStreams = settingsManager.SelectedWebStreams
                    .Where(name => !string.IsNullOrWhiteSpace(name) && !hiddenWebStreamNames.Contains(name.Trim()))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (!settingsManager.SelectedWebStreams.SequenceEqual(selectedWebStreams, StringComparer.OrdinalIgnoreCase))
                {
                    settingsManager.SelectedWebStreams = selectedWebStreams;
                    changed = true;
                }
            }

            if (changed && saveSettings)
                settingsManager.SaveSettings();

            return changed;
        }

        private HashSet<string> GetHiddenZoneChannelKeys(HashSet<string> hiddenZoneNames)
        {
            HashSet<string> hiddenChannelKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Codeplug?.Zones == null || hiddenZoneNames == null || hiddenZoneNames.Count == 0)
                return hiddenChannelKeys;

            foreach (Codeplug.Channel channel in Codeplug.Zones
                .Where(zone => IsZoneHidden(zone, hiddenZoneNames))
                .SelectMany(zone => zone.Channels ?? new List<Codeplug.Channel>()))
            {
                string resourceKey = ResourceIdentity.Build(channel.System, channel.Tgid);
                if (!string.IsNullOrWhiteSpace(resourceKey))
                    hiddenChannelKeys.Add(resourceKey);
            }

            return hiddenChannelKeys;
        }

        private HashSet<string> GetHiddenZoneWebStreamNames(HashSet<string> hiddenZoneNames)
        {
            HashSet<string> hiddenWebStreamNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Codeplug?.Zones == null || hiddenZoneNames == null || hiddenZoneNames.Count == 0)
                return hiddenWebStreamNames;

            foreach (Codeplug.WebStream stream in Codeplug.Zones
                .Where(zone => IsZoneHidden(zone, hiddenZoneNames))
                .SelectMany(zone => zone.WebStreams ?? new List<Codeplug.WebStream>()))
            {
                if (!string.IsNullOrWhiteSpace(stream.Name))
                    hiddenWebStreamNames.Add(stream.Name.Trim());
            }

            return hiddenWebStreamNames;
        }

        private void PruneSettingsForLoadedCodeplug()
        {
            IEnumerable<Codeplug.Channel> channels = GetConfiguredChannels().ToList();
            IEnumerable<Codeplug.WebStream> webStreams = GetConfiguredWebStreams().ToList();
            settingsManager.MigrateResourceScopedSettings(channels);

            IEnumerable<string> validChannelNames = channels.Select(c => c.Name);
            IEnumerable<string> validTalkgroupIds = channels.Select(c => c.Tgid);
            IEnumerable<string> validResourceKeys = channels.Select(c => ResourceIdentity.Build(c.System, c.Tgid));
            IEnumerable<string> validSystemNames = Codeplug?.Systems?.Select(s => s.Name) ?? Enumerable.Empty<string>();
            IEnumerable<string> validWebStreamNames = webStreams.Select(s => s.Name);
            IEnumerable<string> validSelectableEncryptionKeys = channels
                .Where(c => c.SelectableEncryption && c.HasSelectableTxProtection())
                .Select(c => BuildSelectableEncryptionStateKey(c.System, c.Tgid));

            settingsManager.PruneHiddenResourceZones(Codeplug?.Zones?.Select(z => z.Name) ?? Enumerable.Empty<string>());
            settingsManager.PruneResourceSettings(validChannelNames, validTalkgroupIds, validSystemNames, validWebStreamNames, validSelectableEncryptionKeys, validResourceKeys,
                channels.Select(c => ResourceIdentity.BuildPositionKey(c, channels)));
        }

        /// <summary>
        /// Resolves patch talkgroup state from existing channel widgets.
        /// </summary>
        /// <param name="systemName">Configured system name.</param>
        /// <param name="tgid">Talkgroup ID within that system.</param>
        /// <returns></returns>
        private PatchGroupsWindow.PatchTalkgroupState ResolvePatchTalkgroupState(string systemName, string tgid)
        {
            if (IsPatchPttTargetActive(systemName, tgid))
                return PatchGroupsWindow.PatchTalkgroupState.Transmitting;

            ChannelBox channel = FindPatchCard(systemName, tgid);
            if (patchManager.IsForwardTargetActive(systemName, tgid))
                return PatchGroupsWindow.PatchTalkgroupState.Transmitting;
            if (channel == null)
                return PatchGroupsWindow.PatchTalkgroupState.Idle;

            if (channel.IsOperatorTransmitting)
                return PatchGroupsWindow.PatchTalkgroupState.Transmitting;
            if (channel.IsReceiving || channel.IsReceivingEncrypted)
                return PatchGroupsWindow.PatchTalkgroupState.Receiving;
            return PatchGroupsWindow.PatchTalkgroupState.Idle;
        }

        /// <summary>
        /// Finds a channel widget by its configured system and talkgroup.
        /// </summary>
        /// <param name="systemName"></param>
        /// <param name="tgid"></param>
        /// <returns></returns>
        private ChannelBox FindChannelBySystemAndTgid(string systemName, string tgid)
        {
            foreach (Canvas canvas in GetAllCanvases())
            {
                ChannelBox found = canvas.Children
                    .OfType<ChannelBox>()
                    .FirstOrDefault(c => ChannelMatchesResource(c, systemName, tgid));
                if (found != null)
                    return found;
            }

            return null;
        }

        /// <summary>
        /// Converts channel system label to canonical system name.
        /// </summary>
        /// <param name="systemLabel"></param>
        /// <returns></returns>
        private static string NormalizeChannelSystemName(string systemLabel)
        {
            if (string.IsNullOrWhiteSpace(systemLabel))
                return string.Empty;

            const string prefix = "System: ";
            string trimmed = systemLabel.Trim();
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return trimmed.Substring(prefix.Length).Trim();

            return trimmed;
        }

        /// <summary>
        /// Matches a visual resource card to a canonical system/talkgroup pair.
        /// </summary>
        private static bool ChannelMatchesResource(ChannelBox channel, string systemName, string tgid)
        {
            if (channel?.ConfiguredChannel == null)
                return false;

            return ResourceIdentity.SystemMatches(channel.ConfiguredChannel.System, systemName) &&
                string.Equals(
                    channel.ConfiguredChannel.Tgid?.Trim() ?? string.Empty,
                    tgid?.Trim() ?? string.Empty,
                    StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Applies committed patch memberships transactionally.
        /// </summary>
        /// <param name="memberships"></param>
        private void PatchGroupsWindow_MembershipsCommitted(Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> memberships)
        {
            currentPatchMemberships = ClonePatchMemberships(memberships);
            Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> patchMemberships = FilterPatchMemberships(memberships, patchGroupEnabledStates);
            Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> multiSelectMemberships = FilterMultiSelectMemberships(memberships);

            patchManager.ApplyMemberships(patchMemberships, patchGroupModes);
            RefreshPatchPtt();
            PublishActiveGroups(publishImmediately: true, reason: "memberships committed");
            SynchronizeActivePatchReceiveStreams();
            UpdatePatchMemberIndicators(FilterPatchMemberships(memberships), patchGroupEnabledStates);
            UpdateMultiSelectIndicators(multiSelectMemberships);
        }

        private Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> FilterMultiSelectMemberships(
      Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> memberships)
        {
            Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> result =
                new Dictionary<string, List<SettingsManager.PatchTalkgroupMember>>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> hiddenZoneNames = GetHiddenResourceZoneSet();

            foreach (KeyValuePair<string, List<SettingsManager.PatchTalkgroupMember>> kvp in
                memberships ?? new Dictionary<string, List<SettingsManager.PatchTalkgroupMember>>())
            {
                Codeplug.Group group = Codeplug?.Groups?
                    .FirstOrDefault(g => string.Equals(g.Name, kvp.Key, StringComparison.OrdinalIgnoreCase));

                if (group == null || !group.IsMultiselectGroup())
                    continue;

                List<SettingsManager.PatchTalkgroupMember> visibleMembers = (kvp.Value ?? new List<SettingsManager.PatchTalkgroupMember>())
                    .Where(member => IsPatchMemberVisible(member, hiddenZoneNames))
                    .ToList();
                if (visibleMembers.Count > 0)
                    result[kvp.Key] = visibleMembers;
            }

            return result;
        }

        /// <summary>
        /// Applies one-way mode changes from the Groups window.
        /// </summary>
        /// <param name="modes"></param>
        private void PatchGroupsWindow_GroupModesCommitted(Dictionary<string, bool> modes)
        {
            patchGroupModes = new Dictionary<string, bool>(modes ?? new Dictionary<string, bool>(), StringComparer.OrdinalIgnoreCase);
            patchManager.ApplyMemberships(FilterPatchMemberships(currentPatchMemberships, patchGroupEnabledStates), patchGroupModes);
            RefreshPatchPtt();
            PublishActiveGroups(publishImmediately: false, reason: "group modes changed");
            SynchronizeActivePatchReceiveStreams();
            UpdatePatchMemberIndicators(FilterPatchMemberships(currentPatchMemberships), patchGroupEnabledStates);
        }

        /// <summary>
        /// Applies patch enabled-state changes from the Groups window.
        /// </summary>
        private void PatchGroupsWindow_GroupEnabledStatesCommitted(Dictionary<string, bool> states)
        {
            patchGroupEnabledStates = new Dictionary<string, bool>(states ?? new Dictionary<string, bool>(), StringComparer.OrdinalIgnoreCase);
            patchManager.ApplyMemberships(FilterPatchMemberships(currentPatchMemberships, patchGroupEnabledStates), patchGroupModes);
            RefreshPatchPtt();
            PublishActiveGroups(publishImmediately: true, reason: "group enabled states changed");
            SynchronizeActivePatchReceiveStreams();
            UpdatePatchMemberIndicators(FilterPatchMemberships(currentPatchMemberships), patchGroupEnabledStates);
        }

        /// <summary>
        /// Replays already-active RX streams into the patch manager after patch configuration changes.
        /// </summary>
        private void SynchronizeActivePatchReceiveStreams()
        {
            Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> activePatchMemberships =
                FilterPatchMemberships(currentPatchMemberships, patchGroupEnabledStates);

            if (activePatchMemberships.Count == 0)
                return;

            HashSet<string> activePatchMembers = new HashSet<string>(
                activePatchMemberships.Values
                    .SelectMany(members => members ?? new List<SettingsManager.PatchTalkgroupMember>())
                    .Where(member => !string.IsNullOrWhiteSpace(member?.SystemName) && !string.IsNullOrWhiteSpace(member?.Tgid))
                    .Select(member => BuildPatchTargetKey(member.SystemName, member.Tgid)),
                StringComparer.OrdinalIgnoreCase);

            if (activePatchMembers.Count == 0)
                return;

            foreach (Canvas canvas in GetAllCanvases())
            {
                foreach (ChannelBox channel in canvas.Children.OfType<ChannelBox>())
                {
                    if (channel == null || channel.RxStreamId == 0 || !(channel.IsReceiving || channel.IsReceivingEncrypted))
                        continue;
                    if (channel.IsLocalPlayback)
                        continue;

                    Codeplug.Channel cpgChannel = channel.ConfiguredChannel;
                    Codeplug.System system = cpgChannel == null ? null : Codeplug?.GetSystemForChannel(channel.ConfiguredChannel);
                    if (cpgChannel == null || system == null)
                        continue;
                    if (!activePatchMembers.Contains(BuildPatchTargetKey(system.Name, cpgChannel.Tgid)))
                        continue;

                    SlotStatus slotStatus = FindActiveReceiveStatus(channel, cpgChannel);
                    uint sourceId = slotStatus?.RxRFS ?? 0;
                    patchManager.HandleCallStart(system.Name, cpgChannel.Tgid, channel.RxStreamId, sourceId);
                    Log.WriteLine($"({system.Name}) Patch manager synchronized active RX stream for TGID {cpgChannel.Tgid} [STREAM ID {channel.RxStreamId}] after patch configuration change.");
                }
            }
        }

        /// <summary>
        /// Filters memberships down to patch-type groups only.
        /// </summary>
        /// <param name="memberships"></param>
        /// <returns></returns>
        private Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> FilterPatchMemberships(Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> memberships)
        {
            return FilterPatchMemberships(memberships, null);
        }

        /// <summary>
        /// Filters memberships down to enabled patch-type groups only.
        /// </summary>
        private Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> FilterPatchMemberships(
            Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> memberships,
            Dictionary<string, bool> enabledStates)
        {
            HashSet<string> patchGroupNames = new HashSet<string>(
                (Codeplug?.Groups ?? new List<Codeplug.Group>())
                    .Where(g => !string.IsNullOrWhiteSpace(g?.Name) && g.IsPatchGroup())
                    .Select(g => g.Name),
                StringComparer.OrdinalIgnoreCase);
            HashSet<string> hiddenZoneNames = GetHiddenResourceZoneSet();

            Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> filtered = new Dictionary<string, List<SettingsManager.PatchTalkgroupMember>>();
            foreach (KeyValuePair<string, List<SettingsManager.PatchTalkgroupMember>> kvp in memberships ?? new Dictionary<string, List<SettingsManager.PatchTalkgroupMember>>())
            {
                if (!patchGroupNames.Contains(kvp.Key))
                    continue;
                if (enabledStates != null && (!enabledStates.TryGetValue(kvp.Key, out bool isEnabled) || !isEnabled))
                    continue;
                if (enabledStates != null && IsOneWaySourceUnavailable(kvp.Key, kvp.Value, hiddenZoneNames))
                    continue;

                List<SettingsManager.PatchTalkgroupMember> visibleMembers = (kvp.Value ?? new List<SettingsManager.PatchTalkgroupMember>())
                    .Where(member => IsPatchMemberVisible(member, hiddenZoneNames))
                    .ToList();
                if (visibleMembers.Count > 0)
                    filtered[kvp.Key] = visibleMembers;
            }

            return filtered;
        }

        /// <summary>
        /// Determines whether a one-way patch must stay idle because its member 1 is hidden or not in the codeplug.
        /// Dropping only that member would make the next one the source and forward the wrong channel.
        /// </summary>
        private bool IsOneWaySourceUnavailable(string groupName, List<SettingsManager.PatchTalkgroupMember> members, HashSet<string> hiddenZoneNames)
        {
            return patchGroupModes != null && patchGroupModes.TryGetValue(groupName, out bool oneWay) && oneWay &&
                members?.Count > 0 && !IsPatchMemberVisible(members[0], hiddenZoneNames);
        }

        /// <summary>
        /// Determines whether a resource is member 1 of a patch, the source when the patch is one-way.
        /// </summary>
        private bool IsOneWaySource(string groupName, string memberKey)
        {
            return currentPatchMemberships.TryGetValue(groupName, out List<SettingsManager.PatchTalkgroupMember> members) &&
                members.FirstOrDefault() is SettingsManager.PatchTalkgroupMember source &&
                string.Equals(BuildPatchTargetKey(source.SystemName, source.Tgid), memberKey, StringComparison.OrdinalIgnoreCase);
        }

        private bool IsPatchMemberVisible(SettingsManager.PatchTalkgroupMember member, HashSet<string> hiddenZoneNames)
        {
            if (member == null || string.IsNullOrWhiteSpace(member.SystemName) || string.IsNullOrWhiteSpace(member.Tgid))
                return false;
            if (Codeplug?.Zones == null)
                return true;

            return Codeplug.Zones.Any(zone =>
                !IsZoneHidden(zone, hiddenZoneNames) &&
                (zone.Channels ?? new List<Codeplug.Channel>()).Any(channel =>
                    ResourceIdentity.SystemMatches(channel.System, member.SystemName) &&
                    string.Equals(channel.Tgid?.Trim() ?? string.Empty, member.Tgid.Trim(), StringComparison.OrdinalIgnoreCase)));
        }

        /// <summary>
        /// Clones patch memberships dictionary.
        /// </summary>
        /// <param name="memberships"></param>
        /// <returns></returns>
        private static Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> ClonePatchMemberships(Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> memberships)
        {
            Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> copy = new Dictionary<string, List<SettingsManager.PatchTalkgroupMember>>();
            foreach (KeyValuePair<string, List<SettingsManager.PatchTalkgroupMember>> kvp in memberships ?? new Dictionary<string, List<SettingsManager.PatchTalkgroupMember>>())
            {
                copy[kvp.Key] = (kvp.Value ?? new List<SettingsManager.PatchTalkgroupMember>())
                    .Select(m => new SettingsManager.PatchTalkgroupMember
                    {
                        SystemName = m.SystemName,
                        Tgid = m.Tgid
                    })
                    .ToList();
            }

            return copy;
        }

        /// <summary>
        /// Updates channel resource badges indicating patch group membership, both local and as reported by the
        /// FNE patch status registry.
        /// </summary>
        /// <param name="memberships"></param>
        private void UpdatePatchMemberIndicators(
            Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> memberships,
            Dictionary<string, bool> enabledStates = null)
        {
            HashSet<string> patchMembers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> patchSenders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> patchReceivers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<PatchStatusService.RegistryView> registries = patchStatusService?.GetRegistryViews() ?? new List<PatchStatusService.RegistryView>();

            HashSet<string> hiddenZoneNames = GetHiddenResourceZoneSet();

            enabledStates ??= new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            foreach (KeyValuePair<string, List<SettingsManager.PatchTalkgroupMember>> kvp in memberships ?? new Dictionary<string, List<SettingsManager.PatchTalkgroupMember>>())
            {
                // a one-way patch without its source forwards nothing, so it counts as disabled. Hidden members are already
                // left out of these memberships, so the source comes from the committed ones.
                bool isActive = enabledStates.TryGetValue(kvp.Key, out bool enabled) && enabled &&
                    !(currentPatchMemberships.TryGetValue(kvp.Key, out List<SettingsManager.PatchTalkgroupMember> committed) &&
                        IsOneWaySourceUnavailable(kvp.Key, committed, hiddenZoneNames));
                bool isOneWay = patchGroupModes.TryGetValue(kvp.Key, out bool oneWay) && oneWay;
                foreach (SettingsManager.PatchTalkgroupMember member in (kvp.Value ?? new List<SettingsManager.PatchTalkgroupMember>())
                    .Where(m => !string.IsNullOrWhiteSpace(m?.SystemName) && !string.IsNullOrWhiteSpace(m?.Tgid)))
                {
                    string memberKey = BuildPatchTargetKey(member.SystemName, member.Tgid);
                    patchMembers.Add(memberKey);
                    if (!isActive)
                        continue;
                    bool isSource = isOneWay && IsOneWaySource(kvp.Key, memberKey);
                    if (!isOneWay || isSource)
                        patchSenders.Add(memberKey);
                    if (!isSource)
                        patchReceivers.Add(memberKey);
                }
            }

            foreach (Canvas canvas in GetAllCanvases())
            {
                foreach (ChannelBox channel in canvas.Children.OfType<ChannelBox>())
                {
                    if (channel.IsLocalPlayback)
                    {
                        channel.SetPatchMembershipIndicator(false, false);
                        continue;
                    }

                    string channelKey = BuildPatchTargetKey(channel.ResourceSystemName, channel.DstId);
                    List<RegistryPatch> registryPatches = FindRegistryPatches(channel, registries);
                    bool isMember = patchMembers.Contains(channelKey);
                    bool sends = patchSenders.Contains(channelKey);
                    bool receives = patchReceivers.Contains(channelKey);
                    bool isPatchedRemotely = registryPatches.Count > 0;

                    // local membership and remote (registry) patches are kept apart so the card can show the remote
                    // patch icon when only another console has this resource patched
                    channel.SetPatchMembershipIndicator(isMember, sends || receives,
                        isMember || isPatchedRemotely ? BuildPatchIndicatorToolTip(channel, memberships, enabledStates, registryPatches) : null,
                        isPatchedRemotely, sends, receives);
                }

            }
        }
        private void UpdateMultiSelectIndicators(Dictionary<string, List<SettingsManager.PatchTalkgroupMember>> memberships)
        {
            HashSet<string> multiSelectMembers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (SettingsManager.PatchTalkgroupMember member in (memberships ?? new Dictionary<string, List<SettingsManager.PatchTalkgroupMember>>())
                .SelectMany(kvp => kvp.Value ?? new List<SettingsManager.PatchTalkgroupMember>())
                .Where(m => !string.IsNullOrWhiteSpace(m?.SystemName) && !string.IsNullOrWhiteSpace(m?.Tgid)))
            {
                multiSelectMembers.Add(BuildPatchTargetKey(member.SystemName, member.Tgid));
            }

            foreach (Canvas canvas in GetAllCanvases())
            {
                foreach (ChannelBox channel in canvas.Children.OfType<ChannelBox>())
                {
                    if (channel.IsLocalPlayback)
                    {
                        channel.SetMultiSelectIndicator(false);
                        continue;
                    }

                    string channelKey = BuildPatchTargetKey(channel.ResourceSystemName, channel.DstId);
                    channel.SetMultiSelectIndicator(multiSelectMembers.Contains(channelKey));
                }
            }
        }

        /// <summary>
        /// Handles patch group PTT state changes from the Patch Groups window.
        /// </summary>
        private void PatchGroupsWindow_PatchPttStateChanged(object sender, PatchGroupsWindow.PatchGroupPttEventArgs e)
        {
            if (e == null)
                return;

            if (e.IsActive && !CanStartPttOutsidePatchEditMode())
            {
                patchGroupsWindow.RefreshMemberStatusIcons();
                return;
            }

            if (e.IsActive)
                StartPatchPttGroup(e.GroupName, e.Members ?? new List<SettingsManager.PatchTalkgroupMember>());
            else
                StopPatchPttGroup(e.GroupName);

            patchGroupsWindow.RefreshMemberStatusIcons();
        }

        private void PatchGroupsWindow_AlertToneTargetStateChanged(object sender, PatchGroupsWindow.PatchGroupAlertToneEventArgs e)
        {
            if (e == null)
                return;

            string groupName = e.GroupName ?? string.Empty;
            if (e.IsActive)
            {
                activeAlertToneGroupTargets[groupName] = (e.Members ?? new List<SettingsManager.PatchTalkgroupMember>())
                    .Where(m => !string.IsNullOrWhiteSpace(m?.SystemName) && !string.IsNullOrWhiteSpace(m?.Tgid))
                    .Select(m => new SettingsManager.PatchTalkgroupMember
                    {
                        SystemName = m.SystemName,
                        Tgid = m.Tgid
                    })
                    .ToList();
            }
            else
            {
                activeAlertToneGroupTargets.Remove(groupName);
                if (activeToneTransmitGroups.TryGetValue(groupName, out ToneTransmitGroupSession session))
                {
                    // Cancel only this group's tone legs, not unrelated PTT or later calls.
                    foreach (CancellationTokenSource cancelSource in session.Cancels.ToArray())
                        cancelSource.Cancel();
                }

                // the same for a send still loading its file: drop this group's targets from it
                lock (toneTransmitSync)
                    CancelPendingAlertToneSendsForGroupLocked(groupName);
            }

            foreach (SettingsManager.PatchTalkgroupMember member in e.Members ?? new List<SettingsManager.PatchTalkgroupMember>())
            {
                if (!TryResolvePatchEndpoint(member.SystemName, member.Tgid, out ChannelBox channelBox, out _, out _, out _))
                    continue;

                bool isArmed = e.IsActive || IsAlertToneGroupTargetStillActive(member);
                channelBox.PageState = IsGroupTransmitAllowed(channelBox) && isArmed;
                // The group may have been armed while the resource's card on another tab was the one in use.
                if (!isArmed)
                    foreach (ChannelBox copy in GetPttResourceCards().Where(card => card.PageState && IsSameResource(card, channelBox)))
                        copy.PageState = false;
            }
        }

        /// <summary>
        /// Starts patch PTT call legs for the selected patch group members.
        /// </summary>
        private void StartPatchPttGroup(string groupName, List<SettingsManager.PatchTalkgroupMember> members)
        {
            if (App.NoAudio)
                return;
            int errorVersion = transmitErrorVersion;
            StopPatchPttGroup(groupName);
            EnsureAudioInputCaptureHealthy("patch PTT start");
            bool clearedRxPlaybackForTransmit = false;

            foreach (SettingsManager.PatchTalkgroupMember member in members.Where(m => !string.IsNullOrWhiteSpace(m?.SystemName) && !string.IsNullOrWhiteSpace(m?.Tgid)))
            {
                string systemName = member.SystemName.Trim();
                string tgid = member.Tgid.Trim();
                string key = BuildPatchTargetKey(systemName, tgid);

                if (!TryResolvePatchEndpoint(systemName, tgid, out ChannelBox channelBox, out Codeplug.Channel cpgChannel, out Codeplug.System system, out PeerSystem fne))
                    continue;
                if (!IsGroupTransmitAllowed(channelBox))
                    continue;
                if (channelBox.PttTimedOut)
                {
                    PlayTransmitTimeoutAlert(true);
                    continue;
                }

                if (!ValidateFneConnectionAvailable(system.Name, channelBox))
                    continue;

                if (!ValidateTalkgroupAvailability(fne, cpgChannel, channelBox))
                    continue;

                if (!ValidateP25Transmit(cpgChannel, channelBox, showWarning: true))
                    continue;

                if (channelBox.TxStreamId != 0)
                {
                    Log.WriteWarning($"({system.Name}) {cpgChannel.GetChannelMode().ToString().ToUpperInvariant()} Traffic *CALL START     * TGID {tgid} skipped for Patch PTT; channel already has active stream {channelBox.TxStreamId}.");
                    continue;
                }
                if (GetTransmittingCopies(channelBox).Any())
                {
                    RefuseTransmit("TG IN USE", TG_IN_USE_MESSAGE, channelBox);
                    continue;
                }

                if (!clearedRxPlaybackForTransmit)
                {
                    ApplyRxPlaybackMuteForTransmitStart();
                    clearedRxPlaybackForTransmit = true;
                }

                channelBox.TxStreamId = fne.NewStreamId();
                StartOperatorPtt(channelBox);
                channelBox.PatchForwardingTxState = true;
                channelBox.VolumeMeterLevel = 0;

                uint sourceId = uint.Parse(cpgChannel.GetSourceRid(system));
                uint dstId = uint.Parse(cpgChannel.Tgid);
                Log.WriteLine($"({system.Name}) {cpgChannel.GetChannelMode().ToString().ToUpperInvariant()} Traffic *CALL START     * SRC_ID {sourceId} TGID {dstId} [STREAM ID {channelBox.TxStreamId}] (Patch PTT: {groupName})");
                BeginTarTxRecording(channelBox, system, cpgChannel, channelBox.TxStreamId);

                if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.P25)
                    fne.SendP25TDU(sourceId, dstId, true, encrypted: channelBox.IsTxEncrypted && cpgChannel.HasEncryptionConfig());

                lock (patchPttSync)
                {
                    activePatchPttTargets[key] = new PatchPttTargetSession
                    {
                        Key = key,
                        GroupName = groupName ?? string.Empty,
                        SystemName = systemName,
                        Tgid = tgid,
                        Channel = channelBox,
                        CodeplugChannel = cpgChannel,
                        CodeplugSystem = system,
                        Fne = fne,
                        SourceId = sourceId,
                        StreamId = channelBox.TxStreamId
                    };
                }
            }

            if (!clearedRxPlaybackForTransmit && errorVersion == transmitErrorVersion)
                SignalConsoleGpioPttDenied();
        }

        /// <summary>
        /// Stops all patch PTT call legs for a patch group.
        /// </summary>
        private void StopPatchPttGroup(string groupName)
        {
            List<PatchPttTargetSession> sessionsToStop;
            lock (patchPttSync)
            {
                sessionsToStop = activePatchPttTargets.Values
                    .Where(s => string.Equals(s.GroupName, groupName ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                foreach (PatchPttTargetSession session in sessionsToStop)
                    activePatchPttTargets.Remove(session.Key);
            }

            foreach (PatchPttTargetSession session in sessionsToStop)
            {
                if (!session.Channel.PttState)
                    session.Channel.PttTimedOut = false;
                StopPatchPttSession(session);
            }
            patchGroupsWindow.SetPttTimedOut(groupName, false);
        }

        /// <summary>
        /// Stops all active patch PTT call legs.
        /// </summary>
        private void StopAllPatchPttTargets()
        {
            List<PatchPttTargetSession> sessionsToStop;
            lock (patchPttSync)
            {
                sessionsToStop = activePatchPttTargets.Values.ToList();
                activePatchPttTargets.Clear();
            }

            foreach (PatchPttTargetSession session in sessionsToStop)
            {
                if (!session.Channel.PttState)
                    session.Channel.PttTimedOut = false;
                StopPatchPttSession(session);
                patchGroupsWindow.SetPttTimedOut(session.GroupName, false);
            }
        }

        /// <summary>
        /// Releases only this resource's group PTT and patch forwarding legs when it is deselected. A group PTT leg going
        /// out from its card on another tab goes on.
        /// </summary>
        private void StopGroupTransmissionsForChannel(ChannelBox channel)
        {
            string key = BuildPatchTargetKey(channel.ResourceSystemName, channel.DstId);
            PatchPttTargetSession session;
            lock (patchPttSync)
            {
                if (activePatchPttTargets.TryGetValue(key, out session) && session.Channel == channel)
                    activePatchPttTargets.Remove(key);
                else
                    session = null;
            }

            if (session != null)
            {
                if (!channel.PttState)
                    channel.PttTimedOut = false;
                StopPatchPttSession(session);
            }
            patchManager?.StopMember(channel.ResourceSystemName, channel.DstId);
        }

        /// <summary>
        /// Stops a single patch PTT call leg.
        /// </summary>
        private void StopPatchPttSession(PatchPttTargetSession session)
        {
            if (session?.Channel == null || session.CodeplugChannel == null || session.CodeplugSystem == null || session.Fne == null ||
                session.Channel.TxStreamId == 0 || session.Channel.TxStreamId != session.StreamId)
                return;

            StopOperatorPtt(session.Channel);
            uint dstId = uint.Parse(session.CodeplugChannel.Tgid);
            Log.WriteLine($"({session.CodeplugSystem.Name}) {session.CodeplugChannel.GetChannelMode().ToString().ToUpperInvariant()} Traffic *CALL END       * SRC_ID {session.SourceId} TGID {dstId} [STREAM ID {session.Channel.TxStreamId}] (Patch PTT: {session.GroupName})");
            EndTarTxRecording(session.Channel, session.CodeplugSystem, session.CodeplugChannel);

            if (IsFneSystemConnected(session.CodeplugSystem.Name))
            {
                if (session.CodeplugChannel.GetChannelMode() == Codeplug.ChannelMode.P25)
                    EndP25Transmission(session.Channel, session.Fne, session.CodeplugChannel,
                        session.CodeplugSystem, session.SourceId, session.StreamId, discardPending: session.Channel.PttTimedOut);
                else if (session.CodeplugChannel.GetChannelMode() == Codeplug.ChannelMode.DMR)
                    EndDmrTransmission(session.Channel);
            }
            else
            {
                Log.WriteWarning($"Patch PTT call end skipped for {session.Channel.ChannelName}; FNE system '{session.CodeplugSystem.Name}' is disconnected.");
            }

            session.Channel.PatchForwardingTxState = false;
            ResetChannel(session.Channel);
            session.Channel.VolumeMeterLevel = 0;
        }

        /// <summary>
        /// Encodes and forwards microphone audio to active patch PTT legs.
        /// </summary>
        private void SendPatchPttMicAudio(byte[] pcmBuffer, HashSet<string> alreadySentTargets)
        {
            List<PatchPttTargetSession> sessions;
            lock (patchPttSync)
                sessions = activePatchPttTargets.Values.ToList();

            foreach (PatchPttTargetSession session in sessions)
            {
                if (session.Channel == null || session.CodeplugChannel == null || session.CodeplugSystem == null || session.Fne == null ||
                    session.Channel.TxStreamId == 0 || session.Channel.TxStreamId != session.StreamId)
                    continue;
                if (!IsGroupTransmitAllowed(session.Channel))
                    continue;
                if (!CanSendOperatorPttAudio(session.Channel, session.Channel.TxStreamId))
                    continue;
                if (alreadySentTargets.Contains(session.Key))
                    continue;
                if (!IsFneSystemConnected(session.CodeplugSystem.Name))
                    continue;

                alreadySentTargets.Add(session.Key);
                uint stream = session.Channel.TxStreamId;
                AppendTarTxAudio(session.CodeplugSystem.Name, session.CodeplugChannel.Tgid, session.Channel.TxStreamId, pcmBuffer);
                if (session.CodeplugChannel.GetChannelMode() is Codeplug.ChannelMode.NXDN or Codeplug.ChannelMode.Analog)
                {
                    foreach (byte[] chunk in AudioConverter.SplitToChunks(pcmBuffer))
                    {
                        if (!IsGroupTransmitAllowed(session.Channel) || session.Channel.TxStreamId != stream)
                            break;
                        SendOperatorPttFrame(session.Channel, stream, () =>
                        {
                            if (session.CodeplugChannel.GetChannelMode() == Codeplug.ChannelMode.NXDN)
                                NXDNEncodeAudioFrame(chunk, session.Fne, session.Channel, session.CodeplugChannel, session.CodeplugSystem, expectedStreamId: stream);
                            else if (chunk.Length == PCM_SAMPLES_LENGTH)
                                AnalogEncodeAudioFrame(chunk, session.Fne, session.Channel, session.CodeplugChannel, session.CodeplugSystem, expectedStreamId: stream);
                        });
                    }
                    continue;
                }

                Task.Run(() =>
                {
                    List<byte[]> chunks = AudioConverter.SplitToChunks(pcmBuffer);
                    foreach (byte[] chunk in chunks)
                    {
                        if (!IsGroupTransmitAllowed(session.Channel) || session.Channel.TxStreamId != stream)
                            break;
                        if (chunk.Length != PCM_SAMPLES_LENGTH)
                            continue;

                        SendOperatorPttFrame(session.Channel, stream, () =>
                        {
                            if (session.CodeplugChannel.GetChannelMode() == Codeplug.ChannelMode.P25)
                                P25EncodeAudioFrame(chunk, session.Fne, session.Channel, session.CodeplugChannel, session.CodeplugSystem);
                            else if (session.CodeplugChannel.GetChannelMode() == Codeplug.ChannelMode.DMR)
                                DMREncodeAudioFrame(chunk, session.Fne, session.Channel, session.CodeplugChannel, session.CodeplugSystem);
                        });
                    }
                });
            }
        }

        /// <summary>
        /// Returns whether a patch PTT leg is currently active for a system/talkgroup.
        /// </summary>
        private bool IsPatchPttTargetActive(string systemName, string tgid)
        {
            string key = BuildPatchTargetKey(systemName, tgid);
            lock (patchPttSync)
                return activePatchPttTargets.TryGetValue(key, out PatchPttTargetSession session) &&
                    session.Channel.TxStreamId != 0 && session.Channel.TxStreamId == session.StreamId && !session.Channel.PttTimedOut;
        }

        /// <summary>
        /// Builds a canonical identity key for patch PTT targets.
        /// </summary>
        private static string BuildPatchTargetKey(string systemName, string tgid)
        {
            string normalizedSystem = (systemName ?? string.Empty).Trim().ToLowerInvariant();
            string normalizedTgid = (tgid ?? string.Empty).Trim();
            return $"{normalizedSystem}|{normalizedTgid}";
        }

        /// <summary>
        /// Resolves endpoint objects needed for patch forwarding.
        /// </summary>
        /// <param name="systemName"></param>
        /// <param name="tgid"></param>
        /// <param name="channelBox"></param>
        /// <param name="cpgChannel"></param>
        /// <param name="system"></param>
        /// <param name="fne"></param>
        /// <returns></returns>
        private bool TryResolvePatchEndpoint(string systemName, string tgid, out ChannelBox channelBox, out Codeplug.Channel cpgChannel, out Codeplug.System system, out PeerSystem fne)
        {
            channelBox = FindPatchCard(systemName, tgid);
            return TryResolveChannelEndpoint(channelBox, out cpgChannel, out system, out fne, out _);
        }

        /// <summary>
        /// Resolves the endpoint a patch forward call started on. Selecting another card of the resource meanwhile changes
        /// where the next call goes, not this one.
        /// </summary>
        private bool TryResolvePatchForward(string systemName, string tgid, uint streamId, out ChannelBox channelBox, out Codeplug.Channel cpgChannel, out Codeplug.System system, out PeerSystem fne)
        {
            channelBox = streamId == 0 ? null : GetPttResourceCards().FirstOrDefault(card => card.TxStreamId == streamId &&
                card.PatchForwardStreamId == streamId && ChannelMatchesResource(card, systemName, tgid));
            return TryResolveChannelEndpoint(channelBox, out cpgChannel, out system, out fne, out _);
        }

        /// <summary>
        /// Blocked destinations that were already logged, by inbound resource and its current stream. Cleared
        /// when the inbound call ends. Kept outside the patch manager's source state, which can go stale during a call.
        /// UI thread only.
        /// </summary>
        private readonly Dictionary<string, (uint StreamId, HashSet<string> Targets)> patchForwardWarnings = new();

        /// <summary>
        /// Starts an outbound patch forward call to destination member.
        /// </summary>
        private uint BeginPatchForward(string groupName, string systemName, string tgid, uint sourceId, string inboundKey, uint inboundStreamId)
        {
            if (!TryResolvePatchEndpoint(systemName, tgid, out ChannelBox channelBox, out Codeplug.Channel cpgChannel, out Codeplug.System system, out PeerSystem fne))
            {
                Log.WriteWarning($"Patch forward target unavailable: {systemName} TG {tgid} could not be resolved.");
                return 0;
            }
            if (!IsGroupTransmitAllowed(channelBox))
            {
                return 0;
            }

            // Forwarding can only acquire an idle card, never borrow another sender's stream.
            if (channelBox.TxStreamId != 0 || channelBox.PttState || channelBox.PatchForwardingTxState ||
                channelBox.PageState || channelBox.HoldState || channelBox.IsReceiving ||
                !channelBox.AnalogEndTask.IsCompleted || !channelBox.DmrEndTask.IsCompleted || !channelBox.NxdnEndTask.IsCompleted ||
                GetTransmittingCopies(channelBox).Any())
                return 0;
            lock (toneTransmitSync)
            {
                string toneKey = GetToneTransmitKey(channelBox);
                if (activeToneTransmitCancels.ContainsKey(toneKey) || IsAlertToneSendPendingLocked(toneKey))
                    return 0;
            }

            if (!ValidateP25Transmit(cpgChannel, channelBox))
            {
                channelBox.ShowStatusMessage("PATCH: NO KEY", "This resource could not take the patched call. The debug log says why.");
                return 0;
            }

            if (!ValidateFneConnectionAvailable(system.Name, channelBox, null, showWarning: false))
            {
                Log.WriteWarning($"Patch forward target blocked: {channelBox.ChannelName} ({systemName} TG {tgid}) is disconnected from the FNE.");
                return 0;
            }

            // A blocked destination is retried on every audio frame, so log it only once per inbound call.
            if (!patchForwardWarnings.TryGetValue(inboundKey, out var warned) || warned.StreamId != inboundStreamId)
                patchForwardWarnings[inboundKey] = warned = (inboundStreamId, new HashSet<string>());
            string targetKey = BuildPatchTargetKey(systemName, tgid);
            if (!ValidateTalkgroupAvailability(fne, cpgChannel, channelBox, showWarning: false))
            {
                channelBox.ShowStatusMessage("PATCH: TG UNAVAILABLE", "This resource could not take the patched call. The debug log says why.");
                if (warned.Targets.Add(targetKey))
                    Log.WriteWarning($"Patch forward target blocked: {channelBox.ChannelName} ({systemName} TG {tgid}) is unavailable on the FNE.");
                return 0;
            }

            if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.NXDN && sourceId is 0 or > ushort.MaxValue)
            {
                channelBox.ShowStatusMessage("PATCH: INVALID ID", "This resource could not take the patched call. The debug log says why.");
                if (warned.Targets.Add(targetKey))
                    Log.WriteWarning($"Patch forward target blocked: {channelBox.ChannelName} ({systemName} TG {tgid}) needs a source RID from 1 to 65535 for NXDN, not {sourceId}. " +
                        "Turn off source ID passthrough to use nxdnRid.");
                return 0;
            }

            if (!uint.TryParse(cpgChannel.Tgid, out uint dstId))
                return 0;
            uint streamId = fne.NewStreamId();
            if (streamId == 0)
                return 0;

            channelBox.TxStreamId = streamId;
            channelBox.PatchForwardStreamId = streamId;
            channelBox.PatchForwardingTxState = true;
            channelBox.VolumeMeterLevel = 0;
            try
            {
                if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.P25)
                    fne.SendP25TDU(sourceId, dstId, true, streamId, encrypted: channelBox.IsTxEncrypted && cpgChannel.HasEncryptionConfig());

                Log.WriteLine($"Patch forward started: {channelBox.ChannelName} ({systemName} TG {tgid}) stream {streamId}, source {sourceId}.");
                ushort? encryptionKeyId = cpgChannel.GetChannelMode() != Codeplug.ChannelMode.Analog && channelBox.IsTxStreamEncrypted
                    ? cpgChannel.GetKeyId() : null;
                PatchForwardCall call = null;
                call = new PatchForwardCall(() => Dispatcher.BeginInvoke(new Action(() =>
                    ShowPatchedCall(call, channelBox, cpgChannel, system, groupName, inboundKey, streamId, encryptionKeyId))));
                if (tarManager.GetChannelConfig(system, cpgChannel).Enabled)
                    call.UnsentAudio = new MemoryStream();
                channelBox.PatchForward = call;
                return streamId;
            }
            catch (Exception ex)
            {
                Log.WriteWarning($"Patch forward start failed for {channelBox.ChannelName}: {ex.Message}");
                if (channelBox.TxStreamId == streamId && channelBox.PatchForwardStreamId == streamId)
                {
                    channelBox.PatchForwardingTxState = false;
                    ResetChannel(channelBox);
                }
                return 0;
            }
        }

        /// <summary>
        /// Lists a patched call in the history of the channel it goes out on, with the ID it goes out with. A caller's own
        /// ID, named as on the caller's system, also becomes the last ID there; the console's does not.
        /// </summary>
        private void ShowPatchedCall(PatchForwardCall call, ChannelBox channel, Codeplug.Channel config, Codeplug.System system,
            string groupName, string inboundKey, uint streamId, ushort? encryptionKeyId)
        {
            if (isShuttingDown || isReloadingResources)
                return;

            uint sourceId = call.SourceId;
            // A refusal still showing is the last call's: this one is going out.
            foreach (ChannelBox card in GetCardsByResource()[BuildPatchTargetKey(channel.ResourceSystemName, channel.DstId)])
                card.ClearPatchRefusal();

            int separator = inboundKey.LastIndexOf('|');
            string callerSystemName = separator < 0 ? inboundKey : inboundKey[..separator];
            Codeplug.System callerSystem = Codeplug?.Systems?.FirstOrDefault(entry => ResourceIdentity.SystemMatches(entry.Name, callerSystemName));
            bool own = !call.IsCallerId || IsConsoleSourceRid(callerSystem, sourceId);
            string alias = own ? ResolveConsoleHistoryDisplayName(system) : TryResolveSubscriberAlias(callerSystem, (int)sourceId);

            Task<TarRecordingMetadata> recording = BeginTarPatchRecording(call, system, config, streamId, alias, encryptionKeyId);
            call.History = callHistoryWindow?.AddConsoleTransmission(config.Name, (int)sourceId, int.Parse(config.Tgid), alias,
                DateTime.Now.ToString(CallHistoryWindow.TIMESTAMP_FORMAT), streamId, recording,
                encryptionKeyId: encryptionKeyId, patchName: groupName);
            if (call.IsEnded)
            {
                callHistoryWindow?.TransmissionEnded(call.History);
                call.StopRecording?.Invoke(call.AllSent);
            }
            if (own || sourceId == 0)
                return;

            foreach (ChannelBox card in GetCardsByResource()[BuildPatchTargetKey(channel.ResourceSystemName, channel.DstId)])
                card.LastSrcId = string.IsNullOrEmpty(alias) ? "Last ID: " + sourceId : "Last: " + alias;
        }

        /// <summary>
        /// UI-thread wrapper for patch forward call starts.
        /// </summary>
        private uint BeginPatchForwardOnUiThread(string groupName, string systemName, string tgid, uint sourceId, string inboundKey, uint inboundStreamId)
        {
            if (Dispatcher.CheckAccess())
                return BeginPatchForward(groupName, systemName, tgid, sourceId, inboundKey, inboundStreamId);

            return Dispatcher.Invoke(() => BeginPatchForward(groupName, systemName, tgid, sourceId, inboundKey, inboundStreamId));
        }

        /// <summary>
        /// Stops an outbound patch forward call to destination member.
        /// </summary>
        private void EndPatchForward(string systemName, string tgid, uint streamId, uint sourceId)
        {
            bool hasEndpoint = TryResolvePatchForward(systemName, tgid, streamId, out ChannelBox channelBox, out Codeplug.Channel cpgChannel, out Codeplug.System system, out PeerSystem fne);
            if (channelBox == null)
                return;

            try
            {
                if (hasEndpoint && IsFneSystemConnected(system.Name))
                {
                    if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.P25)
                        EndP25Transmission(channelBox, fne, cpgChannel, system, sourceId, streamId);
                    else if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.DMR)
                        EndDmrTransmission(channelBox);
                }
                else
                {
                    Log.WriteWarning($"Patch forward call end skipped for {channelBox.ChannelName}; FNE system '{systemName}' is disconnected.");
                }
            }
            finally
            {
                channelBox.PatchForwardingTxState = false;
                ResetChannel(channelBox);
                channelBox.VolumeMeterLevel = 0;
            }
        }

        /// <summary>
        /// UI-thread wrapper for patch forward call stops.
        /// </summary>
        private void EndPatchForwardOnUiThread(string systemName, string tgid, uint streamId, uint sourceId)
        {
            if (Dispatcher.CheckAccess())
            {
                EndPatchForward(systemName, tgid, streamId, sourceId);
                return;
            }

            Dispatcher.Invoke(() => EndPatchForward(systemName, tgid, streamId, sourceId));
        }

        /// <summary>
        /// Sends forwarded PCM audio to destination member.
        /// </summary>
        private void SendPatchForwardAudio(string systemName, string tgid, byte[] pcm, uint sourceId, bool isCallerId, uint streamId)
        {
            if (!TryResolvePatchForward(systemName, tgid, streamId, out ChannelBox channelBox, out Codeplug.Channel cpgChannel, out Codeplug.System system, out PeerSystem fne))
                return;
            if (!IsGroupTransmitAllowed(channelBox))
                return;
            if (isReloadingResources || isShuttingDown || !IsFneSystemConnected(system.Name))
                return;

            // P25 sends the ID with every packet; the other modes keep the one they start with.
            PatchForwardCall call = channelBox.PatchForward;
            if (call != null && (!call.HasSource || cpgChannel.GetChannelMode() == Codeplug.ChannelMode.P25))
                call.SetSource(sourceId, isCallerId);
            if (call != null)
                AppendTarPatchAudio(call, system.Name, cpgChannel.Tgid, streamId, pcm);

            if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.P25)
                P25EncodeAudioFrame(pcm, fne, channelBox, cpgChannel, system, sourceId);
            else if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.DMR)
                DMREncodeAudioFrame(pcm, fne, channelBox, cpgChannel, system, sourceId);
            else if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.NXDN)
                NXDNEncodeAudioFrame(pcm, fne, channelBox, cpgChannel, system, sourceId, expectedStreamId: streamId);
            else if (cpgChannel.GetChannelMode() == Codeplug.ChannelMode.Analog)
                AnalogEncodeAudioFrame(pcm, fne, channelBox, cpgChannel, system, sourceId, expectedStreamId: streamId);
        }

        /// <summary>
        /// UI-thread wrapper for patch forward audio sends.
        /// </summary>
        private void SendPatchForwardAudioOnUiThread(string systemName, string tgid, byte[] pcm, uint sourceId, bool isCallerId, uint streamId)
        {
            if (Dispatcher.CheckAccess())
            {
                SendPatchForwardAudio(systemName, tgid, pcm, sourceId, isCallerId, streamId);
                return;
            }

            Dispatcher.Invoke(() => SendPatchForwardAudio(systemName, tgid, pcm, sourceId, isCallerId, streamId));
        }

        /// <summary>
        /// Gets fallback source ID when source passthrough is unavailable/disabled.
        /// </summary>
        private uint GetPatchFallbackSourceId(string systemName, string tgid)
        {
            Codeplug.Channel channel = FindPatchCard(systemName, tgid)?.ConfiguredChannel;
            Codeplug.System system = Codeplug?.GetSystemForChannel(channel);
            if (system == null || string.IsNullOrWhiteSpace(system.Rid))
                return 0;

            return uint.TryParse(channel.GetSourceRid(system), out uint rid) ? rid : 0;
        }

        /// <summary>
        /// UI-thread wrapper for resolving fallback source ID.
        /// </summary>
        private uint GetPatchFallbackSourceIdOnUiThread(string systemName, string tgid)
        {
            if (Dispatcher.CheckAccess())
                return GetPatchFallbackSourceId(systemName, tgid);

            return Dispatcher.Invoke(() => GetPatchFallbackSourceId(systemName, tgid));
        }

        /// <summary>
        /// Begins moving the system-status widget using the shared layout drag handler.
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void SystemStatusBox_MouseRightButtonDown(object sender, MouseButtonEventArgs e) => ChannelBox_MouseRightButtonDown(sender, e);

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void SystemStatusBox_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (settingsManager.LockWidgets)
                return;

            if (sender is SystemStatusBox systemStatusBox)
            {
                double x = Canvas.GetLeft(systemStatusBox);
                double y = Canvas.GetTop(systemStatusBox);
                settingsManager.SystemStatusPositions[systemStatusBox.SystemName] = new ChannelPosition { X = x, Y = y };

                ChannelBox_MouseRightButtonUp(sender, e);
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void SystemStatusBox_MouseMove(object sender, MouseEventArgs e) => ChannelBox_MouseMove(sender, e);

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void AlertTone_MouseRightButtonDown(object sender, MouseButtonEventArgs e) => ChannelBox_MouseRightButtonDown(sender, e);

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void AlertTone_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (settingsManager.LockWidgets)
                return;

            if (sender is AlertTone alertTone)
            {
                double x = Canvas.GetLeft(alertTone);
                double y = Canvas.GetTop(alertTone);
                settingsManager.UpdateAlertTonePositionById(alertTone.AlertToneId, alertTone.PlacementTab, x, y);

                ChannelBox_MouseRightButtonUp(sender, e);
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void AlertTone_MouseMove(object sender, MouseEventArgs e) => ChannelBox_MouseMove(sender, e);

        /** WPF Ribbon Controls */

        private void SetGlobalPttVisualState(bool transmitting)
        {
            if (transmitting)
            {
                btnGlobalPtt.Background = ChannelBox.RED_GRADIENT;
                btnGlobalPtt.Foreground = Brushes.White;
            }
            else
            {
                // Restore the style resources so a theme change also updates the idle button.
                btnGlobalPtt.ClearValue(System.Windows.Controls.Control.BackgroundProperty);
                btnGlobalPtt.ClearValue(System.Windows.Controls.Control.ForegroundProperty);
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void GlobalPTTActivate(object sender, RoutedEventArgs e)
        {
            if (!globalPttState)
            {
                foreach (ChannelBox target in globalMousePttTargets)
                    ReleasePtt(target, globalMousePttOwner);
                globalMousePttTargets.Clear();
            }
            else if (globalMousePttTargets.Count == 0)
            {
                foreach (ChannelBox target in ResolvePrimaryPttTargets())
                    if (PressPtt(target, globalMousePttOwner))
                        globalMousePttTargets.Add(target);
                if (globalMousePttTargets.Count == 0)
                    globalPttState = false;
            }
            RefreshGlobalPttIndicator();
        }

        /// <summary>
        /// Toggles the global mouse PTT in momentary mode.
        /// </summary>
        private void btnGlobalPtt_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (settingsManager.TogglePTTMode)
                return;

            globalPttState = !globalPttState;

            GlobalPTTActivate(sender, e);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        /// <exception cref="NotImplementedException"></exception>
        private void btnGlobalPtt_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (settingsManager.TogglePTTMode)
            {
                globalPttState = !globalPttState;
                GlobalPTTActivate(sender, e);
            }
            else
            {
                globalPttState = true;
                GlobalPTTActivate(sender, e);
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        /// <exception cref="NotImplementedException"></exception>
        private void btnGlobalPtt_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (settingsManager.TogglePTTMode)
                return;

            globalPttState = false;
            GlobalPTTActivate(sender, e);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void SelectAll_Click(object sender, RoutedEventArgs e) => SetAllSelectedOnTab(null);

        private void SelectAllOnTab_Click(object sender, RoutedEventArgs e) => SetAllSelectedOnTab(true);

        private void DeselectAllOnTab_Click(object sender, RoutedEventArgs e) => SetAllSelectedOnTab(false);

        /// <summary>
        /// Selects or deselects every channel on the current tab.
        /// </summary>
        /// <param name="selected">Null selects them all unless they already are.</param>
        private void SetAllSelectedOnTab(bool? selected)
        {
            Canvas activeCanvas = GetActiveCanvas();
            if (activeCanvas == null)
                return;

            List<ChannelBox> tabChannels = activeCanvas.Children
                .OfType<ChannelBox>()
                .Where(channel => !channel.IsLocalPlayback)
                .ToList();

            if (tabChannels.Count == 0)
                return;

            selectAll = selected ?? tabChannels.Any(channel => !channel.IsSelected);

            // Scope bulk selection to the currently selected resource tab only.
            suppressSelectedResourcePersistence = true;
            try
            {
                foreach (ChannelBox channel in tabChannels)
                {
                    Codeplug.System system = Codeplug.GetSystemForChannel(channel.ConfiguredChannel);
                    if (system == null)
                    {
                        Log.WriteLine($"{channel.ChannelName} refers to an {INVALID_SYSTEM} {channel.SystemName}. {ERR_INVALID_CODEPLUG}.");
                        channel.IsSelected = false;
                        selectedChannelsManager.RemoveSelectedChannel(channel);
                        continue;
                    }

                    Codeplug.Channel cpgChannel = channel.ConfiguredChannel;
                    if (cpgChannel == null)
                    {
                        Log.WriteLine($"{channel.ChannelName} refers to an {INVALID_CODEPLUG_CHANNEL}. {ERR_INVALID_CODEPLUG}.");
                        channel.IsSelected = false;
                        selectedChannelsManager.RemoveSelectedChannel(channel);
                        continue;
                    }

                    channel.IsSelected = selectAll;

                    if (channel.IsSelected)
                        selectedChannelsManager.AddSelectedChannel(channel);
                    else
                        selectedChannelsManager.RemoveSelectedChannel(channel);
                }
            }
            finally
            {
                suppressSelectedResourcePersistence = false;
            }

            PersistSelectedResourceState();
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void KeyStatus_Click(object sender, RoutedEventArgs e)
        {
            if (keyStatusWindow == null || !keyStatusWindow.IsLoaded)
            {
                keyStatusWindow = new KeyStatusWindow(this)
                {
                    Owner = this
                };
                keyStatusWindow.Closed += (_, _) => keyStatusWindow = null;
                keyStatusWindow.Show();
            }
            else
                keyStatusWindow.RefreshKeyStatus();

            if (keyStatusWindow.WindowState == WindowState.Minimized)
                keyStatusWindow.WindowState = WindowState.Normal;

            keyStatusWindow.Activate();
        }
        private void ToggleMuteRxAudioWhileTransmitting_Click(object sender, RoutedEventArgs e)
        {
            if (!windowLoaded)
                return;

            settingsManager.MuteRxAudioWhileTransmitting = menuMuteRxAudioWhileTransmitting.IsChecked;
            settingsManager.SaveSettings();

            if (ShouldMuteRxPlayback())
                audioManager.ClearAllTalkgroupBuffers();
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void CallHist_Click(object sender, RoutedEventArgs e)
        {
            ShowCallHistory(null);
        }

        /// <summary>
        /// Opens the call history.
        /// </summary>
        /// <param name="channelName">Channel to show alone, or null for every call.</param>
        private void ShowCallHistory(string channelName)
        {
            callHistoryWindow.Owner = this;
            callHistoryWindow.ViewModel.ChannelFilter = channelName;
            callHistoryWindow.Show();
            if (callHistoryWindow.WindowState == WindowState.Minimized)
                callHistoryWindow.WindowState = WindowState.Normal;
            callHistoryWindow.Activate();
        }

        /// <summary>
        /// Shows or removes the call history at the bottom of the main window.
        /// </summary>
        private void ApplyDockedCallHistory()
        {
            bool dock = settingsManager.SnapCallHistoryToWindow;
            if (dock && dockedCallHistory == null)
            {
                dockedCallHistory = new CallHistoryView();
                dockedCallHistory.Attach(callHistoryWindow, settingsManager);
                callHistoryDock.Child = dockedCallHistory;
            }
            else if (!dock && dockedCallHistory != null)
            {
                dockedCallHistory.Close();
                callHistoryDock.Child = null;
                dockedCallHistory = null;
            }
            callHistoryDock.Visibility = dock ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>
        ///
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void PatchGroups_Click(object sender, RoutedEventArgs e)
        {
            if (Codeplug?.Groups?.Any(pg => !string.IsNullOrWhiteSpace(pg?.Name) &&
                (pg.IsPatchGroup() || pg.IsMultiselectGroup())) != true)
                return;

            patchGroupsWindow.Owner = this;
            patchGroupsWindow.RefreshTheme();
            if (patchGroupsWindow.Visibility == Visibility.Visible)
                patchGroupsWindow.Close();
            else
            {
                patchGroupsWindow.RefreshMemberStatusIcons();
                patchGroupsWindow.Show();
            }
        }

        /** fnecore Hooks / Helpers */

        /// <summary>
        /// Handler for FNE key responses.
        /// </summary>
        /// <param name="e"></param>
        public void KeyResponseReceived(KeyResponseEvent e, string sourceSystemName = null)
        {
            if (e?.KmmKey?.KeysetItem?.Keys == null || string.IsNullOrWhiteSpace(sourceSystemName))
                return;

            Dispatcher.Invoke(() =>
            {
                if (!(Codeplug?.Systems?.Any(system => ResourceIdentity.SystemMatches(system.Name, sourceSystemName)) ?? false))
                    return;

                KeysetItem received = e.KmmKey.KeysetItem;
                foreach (var key in received.Keys)
                {
                    if (key != null && !networkKeys.Store(sourceSystemName, received.AlgId, key.KeyId, key.GetKey()))
                        Log.WriteWarning($"({sourceSystemName}) Ignoring unsupported key ALGID {received.AlgId} KID {key.KeyId}.");
                    if (key != null)
                        KeyRequests.Answered(sourceSystemName, key.KeyId);
                }
                ImportNxdnNetworkKeys(e, sourceSystemName);
                foreach (ChannelBox channel in GetPttResourceCards())
                {
                    Codeplug.Channel config = channel.ConfiguredChannel;
                    if (config != null && ResourceIdentity.SystemMatches(config.System, sourceSystemName))
                        ApplyP25TransmitKey(channel, config);
                }
                RefreshKeyDisplays();
            });
        }

    } // public partial class MainWindow : Window
} // namespace dvmconsole
