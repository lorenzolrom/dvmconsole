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
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

using Microsoft.Win32;

namespace dvmconsole
{
    /// <summary>
    /// Interaction logic for AlertToneManagerWindow.xaml
    /// </summary>
    public partial class AlertToneManagerWindow : Window
    {
        public sealed class AlertToneManagerItem : INotifyPropertyChanged
        {
            private string displayName;
            private string filePath;
            public List<string> MainTabs { get; set; } = new();
            public List<string> BoardTabs { get; set; } = new();
            public string Id { get; set; } = Guid.NewGuid().ToString("N");
            private int toolbarButton;

            /// <summary>Toolbar button that sends this tone, from 1, or 0 when it is on none.</summary>
            public int ToolbarButton
            {
                get => toolbarButton;
                set
                {
                    if (toolbarButton == value)
                        return;

                    toolbarButton = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ToolbarSummary)));
                }
            }

            public string ToolbarSummary => toolbarButton == 0 ? "None" : toolbarButton.ToString();

            public string DisplayName
            {
                get => displayName;
                set
                {
                    if (displayName == value)
                        return;

                    displayName = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
                }
            }

            public string FilePath
            {
                get => filePath;
                set
                {
                    if (filePath == value)
                        return;

                    filePath = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FilePath)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FileName)));
                }
            }

            public string FileName => string.IsNullOrWhiteSpace(filePath) ? "—" : Path.GetFileName(filePath);

            public string MainSummary => MainTabs.Count == 0 ? "None" : string.Join(", ", MainTabs);
            public string BoardSummary => BoardTabs.Count == 0 ? "None" : string.Join(", ", BoardTabs);

            public void SetTabs(bool board, IEnumerable<string> tabs)
            {
                List<string> names = tabs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (board)
                    BoardTabs = names;
                else
                    MainTabs = names;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(board ? nameof(BoardSummary) : nameof(MainSummary)));
            }

            public event PropertyChangedEventHandler PropertyChanged;
        }

        public sealed class AlertToneScheduleManagerItem : INotifyPropertyChanged
        {
            private string displayName;
            private string alertToneId;
            private string targetResourceKey;
            private bool enabled = true;
            private string mode = SettingsManager.ALERT_TONE_SCHEDULE_MODE_ONCE;
            private DateTime nextRunLocal = DateTime.Now.AddMinutes(5);
            private double repeatMinutes = 60.0;

            public string Id { get; set; } = Guid.NewGuid().ToString("N");

            public string DisplayName
            {
                get => displayName;
                set
                {
                    if (displayName == value)
                        return;

                    displayName = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
                }
            }

            public string AlertToneId
            {
                get => alertToneId;
                set
                {
                    string normalizedValue = value?.Trim() ?? string.Empty;
                    if (alertToneId == normalizedValue)
                        return;

                    alertToneId = normalizedValue;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AlertToneId)));
                }
            }

            public string TargetResourceKey
            {
                get => targetResourceKey;
                set
                {
                    string normalizedValue = value?.Trim() ?? string.Empty;
                    if (targetResourceKey == normalizedValue)
                        return;

                    targetResourceKey = normalizedValue;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TargetResourceKey)));
                }
            }

            public bool Enabled
            {
                get => enabled;
                set
                {
                    if (enabled == value)
                        return;

                    enabled = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Enabled)));
                }
            }

            public string Mode
            {
                get => mode;
                set
                {
                    string normalizedValue = SettingsManager.NormalizeAlertToneScheduleMode(value);
                    if (mode == normalizedValue)
                        return;

                    mode = normalizedValue;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Mode)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ModeDisplay)));
                }
            }

            public string ModeDisplay
            {
                get => string.Equals(Mode, SettingsManager.ALERT_TONE_SCHEDULE_MODE_RECURRING, StringComparison.OrdinalIgnoreCase)
                    ? "Recurring"
                    : "Once";
                set => Mode = string.Equals(value, "Recurring", StringComparison.OrdinalIgnoreCase)
                    ? SettingsManager.ALERT_TONE_SCHEDULE_MODE_RECURRING
                    : SettingsManager.ALERT_TONE_SCHEDULE_MODE_ONCE;
            }

            public DateTime NextRunLocal
            {
                get => nextRunLocal;
                set
                {
                    DateTime normalizedValue = value == default ? DateTime.Now.AddMinutes(5) : DateTime.SpecifyKind(value, DateTimeKind.Local);
                    if (nextRunLocal == normalizedValue)
                        return;

                    nextRunLocal = normalizedValue;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NextRunLocal)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NextRunDate)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NextRunTime)));
                }
            }

            /// <summary>The day of the next run. Clearing it keeps the day there was.</summary>
            public DateTime? NextRunDate
            {
                get => NextRunLocal.Date;
                set
                {
                    if (value.HasValue)
                        NextRunLocal = value.Value.Date + NextRunLocal.TimeOfDay;
                    else
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NextRunDate)));
                }
            }

            /// <summary>The time of the next run. Clearing it keeps the time there was.</summary>
            public DateTime? NextRunTime
            {
                get => NextRunLocal;
                set
                {
                    if (value.HasValue)
                        NextRunLocal = NextRunLocal.Date + value.Value.TimeOfDay;
                    else
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NextRunTime)));
                }
            }

            public double RepeatMinutes
            {
                get => repeatMinutes;
                set
                {
                    double normalizedValue = Math.Max(SettingsManager.ALERT_TONE_SCHEDULE_MIN_REPEAT_MINUTES, value);
                    if (Math.Abs(repeatMinutes - normalizedValue) < 0.0001)
                        return;

                    repeatMinutes = normalizedValue;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RepeatMinutes)));
                }
            }

            public DateTime? LastRunUtc { get; set; }

            public event PropertyChangedEventHandler PropertyChanged;
        }

        public sealed class AlertToneTargetItem
        {
            public string Key { get; set; } = string.Empty;
            public string DisplayName { get; set; } = string.Empty;
        }

        public ObservableCollection<AlertToneManagerItem> AlertTones { get; }
        public ObservableCollection<AlertToneScheduleManagerItem> Schedules { get; }
        public List<string> AvailableTabs { get; }
        /// <summary>Toneboard tabs in use, and ones created here.</summary>
        private readonly List<string> boardTabs = new();
        /// <summary>Each tone's Toneboard tabs as they are saved, by tone ID.</summary>
        private readonly Dictionary<string, List<string>> savedBoardTabs = new();
        private readonly Action<string, string> changeSavedBoardTab;
        private const int TOOLBAR_BUTTON_COUNT = 6;
        public const int MAX_TAB_NAME_LENGTH = 40;
        private readonly Func<string, CancellationToken, Task> preview;
        private CancellationTokenSource previewCancellation;
        public List<AlertToneTargetItem> TargetResources { get; }
        public List<string> ScheduleModes { get; } = new List<string> { "Once", "Recurring" };
        private readonly Action<IReadOnlyList<AlertToneManagerItem>, IReadOnlyList<AlertToneScheduleManagerItem>> saveCallback;

        public AlertToneManagerWindow(
            IEnumerable<AlertToneManagerItem> alertTones,
            IEnumerable<string> availableTabs,
            IEnumerable<SettingsManager.AlertToneScheduleConfig> schedules,
            IEnumerable<AlertToneTargetItem> targetResources,
            Action<IReadOnlyList<AlertToneManagerItem>, IReadOnlyList<AlertToneScheduleManagerItem>> saveCallback,
            Action<string, string> changeSavedBoardTab,
            Func<string, CancellationToken, Task> preview = null)
        {
            InitializeComponent();
            this.changeSavedBoardTab = changeSavedBoardTab;
            this.preview = preview;
            Closed += (_, _) => previewCancellation?.Cancel();
            this.saveCallback = saveCallback;

            AvailableTabs = (availableTabs ?? Enumerable.Empty<string>())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (AvailableTabs.Count == 0)
                AvailableTabs.Add("Tab 1");

            AlertTones = new ObservableCollection<AlertToneManagerItem>(
                (alertTones ?? Enumerable.Empty<AlertToneManagerItem>())
                .OrderBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Select(item => new AlertToneManagerItem
                {
                    Id = string.IsNullOrWhiteSpace(item.Id) ? Guid.NewGuid().ToString("N") : item.Id,
                    DisplayName = item.DisplayName,
                    FilePath = item.FilePath,
                    MainTabs = item.MainTabs.ToList(),
                    BoardTabs = item.BoardTabs.ToList(),
                    ToolbarButton = item.ToolbarButton
                }));

            boardTabs.AddRange(AlertTones.SelectMany(item => item.BoardTabs).Distinct(StringComparer.OrdinalIgnoreCase));

            TargetResources = (targetResources ?? Enumerable.Empty<AlertToneTargetItem>())
                .Where(target => target != null && !string.IsNullOrWhiteSpace(target.Key))
                .OrderBy(target => target.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            Schedules = new ObservableCollection<AlertToneScheduleManagerItem>(
                (schedules ?? Enumerable.Empty<SettingsManager.AlertToneScheduleConfig>())
                .OrderBy(schedule => schedule.NextRunLocal)
                .ThenBy(schedule => schedule.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Select(CreateScheduleManagerItem));

            DataContext = this;
            KeepSavedBoardTabs();
            Buttons.Edit(Edits, Save, CommitGridEdits);
        }

        private void Tabs_DropDownOpened(object sender, EventArgs e)
        {
            if (sender is not ComboBox selector || selector.DataContext is not AlertToneManagerItem item)
                return;

            bool board = (string)selector.Tag == "Board";
            List<string> selected = board ? item.BoardTabs : item.MainTabs;
            // Include previous codeplug tabs so existing placements can be removed explicitly.
            foreach (string name in (board ? boardTabs : AvailableTabs).Union(selected, StringComparer.OrdinalIgnoreCase))
            {
                var option = new CheckBox
                {
                    Content = new TextBlock { Text = name },
                    Padding = new Thickness(8, 6, 12, 6),
                    IsChecked = selected.Contains(name, StringComparer.OrdinalIgnoreCase)
                };
                option.Click += (_, _) =>
                {
                    var current = board ? item.BoardTabs : item.MainTabs;
                    item.SetTabs(board, option.IsChecked == true ? current.Append(name) :
                        current.Where(tab => !string.Equals(tab, name, StringComparison.OrdinalIgnoreCase)));
                };
                selector.Items.Add(new ComboBoxItem
                {
                    Content = option,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(8, 0, 0, 0)
                });
            }
        }

        private void Tabs_DropDownClosed(object sender, EventArgs e)
        {
            // Keep only the summary when closed. Rebuild choices for the current row on open.
            var selector = (ComboBox)sender;
            selector.SelectedIndex = 0;
            while (selector.Items.Count > 1)
                selector.Items.RemoveAt(selector.Items.Count - 1);
        }

        private void Toolbar_DropDownOpened(object sender, EventArgs e)
        {
            if (sender is not ComboBox selector || selector.DataContext is not AlertToneManagerItem item)
                return;

            for (int number = 0; number <= TOOLBAR_BUTTON_COUNT; number++)
            {
                AlertToneManagerItem other = AlertTones.FirstOrDefault(tone => tone != item && number > 0 && tone.ToolbarButton == number);
                string label = number == 0 ? "None" : other == null ? number.ToString() : $"{number} (replaces {other.DisplayName})";
                selector.Items.Add(new ComboBoxItem { Content = new TextBlock { Text = label }, Tag = number, FontWeight = number == item.ToolbarButton ? FontWeights.Bold : FontWeights.Normal });
            }
        }

        private void Toolbar_DropDownClosed(object sender, EventArgs e)
        {
            var selector = (ComboBox)sender;
            if (selector.SelectedItem is ComboBoxItem { Tag: int number } && selector.DataContext is AlertToneManagerItem item)
                AssignToolbarButton(item, number);
            Tabs_DropDownClosed(sender, e);
        }

        /// <summary>Puts a tone on a toolbar button in place of the tone there, or on none when the number is 0.</summary>
        private void AssignToolbarButton(AlertToneManagerItem item, int number)
        {
            foreach (AlertToneManagerItem other in AlertTones.Where(tone => tone != item && number > 0 && tone.ToolbarButton == number))
                other.ToolbarButton = 0;
            item.ToolbarButton = number;
        }

        private void AddBoardTab_Click(object sender, RoutedEventArgs e)
        {
            string name = NewTabName.Text.Trim();
            if (AlertToneGrid.SelectedItem is not AlertToneManagerItem item || name.Length == 0)
            {
                Buttons.ShowError("Select a tone and enter a toneboard tab name.");
                return;
            }

            string existing = boardTabs.FirstOrDefault(tab => string.Equals(name, tab, StringComparison.OrdinalIgnoreCase));
            if (existing == null)
                boardTabs.Add(name);
            item.SetTabs(true, item.BoardTabs.Append(existing ?? name));
            NewTabName.Clear();
        }

        private void NewTabName_TextChanged(object sender, TextChangedEventArgs e) => UpdateButtons();

        private void Selection_Changed(object sender, SelectionChangedEventArgs e) => UpdateButtons();

        private void UpdateButtons()
        {
            bool tone = AlertToneGrid.SelectedItem != null;
            AddBoardTabButton.IsEnabled = tone && !string.IsNullOrWhiteSpace(NewTabName.Text);
            DeleteToneButton.IsEnabled = PreviewButton.IsEnabled = tone;
            DeleteScheduleButton.IsEnabled = ScheduleGrid.SelectedItem != null;
        }

        private void ManageBoardTabs_Click(object sender, RoutedEventArgs e)
        {
            new ToneboardTabsWindow(AlertTones, boardTabs, ChangeBoardTab) { Owner = this }.ShowDialog();
        }

        /// <summary>
        /// Renames a Toneboard tab on every tone, or takes the tones off it when the new name is null. This is saved at once,
        /// without the window's other edits.
        /// </summary>
        private void ChangeBoardTab(string name, string newName)
        {
            List<string> Change(IEnumerable<string> tabs) => tabs
                .Select(tab => string.Equals(tab, name, StringComparison.OrdinalIgnoreCase) ? newName : tab)
                .Where(tab => tab != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            foreach (AlertToneManagerItem item in AlertTones)
                item.SetTabs(true, Change(item.BoardTabs));
            foreach (string id in savedBoardTabs.Keys.ToList())
                savedBoardTabs[id] = Change(savedBoardTabs[id]);
            changeSavedBoardTab?.Invoke(name, newName);
        }

        /// <summary>
        /// Plays the selected tone on this computer only.
        /// </summary>
        private async void Preview_Click(object sender, RoutedEventArgs e)
        {
            if (AlertToneGrid.SelectedItem is not AlertToneManagerItem item || preview == null)
                return;

            previewCancellation?.Cancel();
            using CancellationTokenSource cancellation = previewCancellation = new CancellationTokenSource();
            try
            {
                await preview(item.FilePath, cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                // Another preview replaced this one, or the window closed.
            }
            catch (Exception ex)
            {
                Buttons.ShowError($"Can't play '{item.DisplayName}': {ex.Message}");
            }
            finally
            {
                if (previewCancellation == cancellation)
                    previewCancellation = null;
            }
        }

        private void FillTabs_RightClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is not ComboBox selector || selector.DataContext is not AlertToneManagerItem item)
                return;

            bool board = (string)selector.Tag == "Board";
            var menu = new ContextMenu { PlacementTarget = selector, Placement = PlacementMode.MousePoint };
            foreach (bool up in new[] { true, false })
            {
                var option = new MenuItem { Header = up ? "Fill Up" : "Fill Down" };
                option.Click += (_, _) => FillTabs(item, board, up);
                menu.Items.Add(option);
            }
            menu.IsOpen = true;
            e.Handled = true;
        }

        private void FillTabs(AlertToneManagerItem source, bool board, bool up)
        {
            int index = AlertToneGrid.Items.IndexOf(source);
            if (index < 0)
                return;

            // The grid may be sorted differently from the underlying collection.
            int step = up ? -1 : 1;
            for (int i = index + step; i >= 0 && i < AlertToneGrid.Items.Count; i += step)
                if (AlertToneGrid.Items[i] is AlertToneManagerItem row)
                    row.SetTabs(board, board ? source.BoardTabs : source.MainTabs);
        }

        /// <summary>WAV alert tones and raw P25 tone captures (.imbe), together and separately.</summary>
        private const string ALERT_TONE_FILE_FILTER =
            "Alert Tones (*.wav;*.imbe)|*.wav;*.imbe|WAV Files (*.wav)|*.wav|Raw P25 Captures (*.imbe)|*.imbe|All Files (*.*)|*.*";

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog
            {
                Filter = ALERT_TONE_FILE_FILTER,
                Title = "Select Alert Tone(s)",
                Multiselect = true
            };

            if (openFileDialog.ShowDialog() != true)
                return;

            AlertToneManagerItem lastAddedItem = null;
            int addedCount = 0;
            HashSet<string> existingPaths = new HashSet<string>(
                AlertTones
                    .Where(item => !string.IsNullOrWhiteSpace(item.FilePath))
                    .Select(item => item.FilePath),
                StringComparer.OrdinalIgnoreCase);

            foreach (string alertFilePath in openFileDialog.FileNames.Where(path => !string.IsNullOrWhiteSpace(path)))
            {
                if (!existingPaths.Add(alertFilePath))
                    continue;

                AlertToneManagerItem item = new AlertToneManagerItem
                {
                    Id = Guid.NewGuid().ToString("N"),
                    DisplayName = Path.GetFileNameWithoutExtension(alertFilePath),
                    FilePath = alertFilePath,
                    MainTabs = new List<string> { AvailableTabs[0] }
                };

                AlertTones.Add(item);
                lastAddedItem = item;
                addedCount++;
            }

            if (lastAddedItem != null)
            {
                AlertToneGrid.SelectedItem = lastAddedItem;
                AlertToneGrid.ScrollIntoView(lastAddedItem);
            }

            if (addedCount > 1)
                Buttons.ShowInfo($"Added {addedCount} alert tones.");
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (AlertToneGrid.SelectedItem is not AlertToneManagerItem item)
                return;

            if (ConfirmWindow.Ask(this, $"Delete alert tone '{item.DisplayName}'?", null, "Delete"))
                AlertTones.Remove(item);
        }

        private void AddSchedule_Click(object sender, RoutedEventArgs e)
        {
            if (AlertTones.Count == 0)
            {
                MessageBox.Show("Add a custom alert tone before scheduling an announcement.", "Timed Announcements", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (TargetResources.Count == 0)
            {
                MessageBox.Show("Load a codeplug with at least one TX-capable resource before scheduling an announcement.", "Timed Announcements", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            AlertToneManagerItem selectedTone = AlertToneGrid.SelectedItem as AlertToneManagerItem ?? AlertTones.First();
            AlertToneTargetItem firstTarget = TargetResources.First();
            AlertToneScheduleManagerItem item = new AlertToneScheduleManagerItem
            {
                Id = Guid.NewGuid().ToString("N"),
                DisplayName = $"{selectedTone.DisplayName} announcement",
                AlertToneId = selectedTone.Id,
                TargetResourceKey = firstTarget.Key,
                Enabled = true,
                Mode = SettingsManager.ALERT_TONE_SCHEDULE_MODE_ONCE,
                NextRunLocal = RoundToNextMinute(DateTime.Now.AddMinutes(5)),
                RepeatMinutes = 60.0
            };

            Schedules.Add(item);
            ScheduleGrid.SelectedItem = item;
            ScheduleGrid.ScrollIntoView(item);
        }

        private void DeleteSchedule_Click(object sender, RoutedEventArgs e)
        {
            if (ScheduleGrid.SelectedItem is not AlertToneScheduleManagerItem item)
                return;

            if (ConfirmWindow.Ask(this, $"Delete timed announcement '{item.DisplayName}'?", null, "Delete"))
                Schedules.Remove(item);
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not AlertToneManagerItem item)
                return;

            OpenFileDialog openFileDialog = new OpenFileDialog
            {
                Filter = ALERT_TONE_FILE_FILTER,
                Title = "Select Alert Tone"
            };

            if (openFileDialog.ShowDialog() != true)
                return;

            item.FilePath = openFileDialog.FileName;
            if (string.IsNullOrWhiteSpace(item.DisplayName))
                item.DisplayName = Path.GetFileNameWithoutExtension(item.FilePath);
        }

        /// <summary>
        /// What Save keeps. A target that isn't in this codeplug counts as none, and the time is as exact as it is shown.
        /// </summary>
        private object Edits() => new
        {
            Tones = AlertTones.Select(item => new
            {
                item.Id,
                item.DisplayName,
                item.FilePath,
                item.MainTabs,
                BoardTabs = savedBoardTabs.TryGetValue(item.Id, out List<string> tabs) && tabs.SequenceEqual(item.BoardTabs) ? null : item.BoardTabs,
                item.ToolbarButton
            }),
            Schedules = Schedules.Select(schedule => new
            {
                schedule.Id,
                schedule.DisplayName,
                schedule.AlertToneId,
                Target = TargetResources.Any(target => string.Equals(target.Key, schedule.TargetResourceKey, StringComparison.OrdinalIgnoreCase))
                    ? schedule.TargetResourceKey : null,
                schedule.Enabled,
                schedule.Mode,
                NextRun = schedule.NextRunLocal.ToString("yyyy-MM-dd HH:mm"),
                schedule.RepeatMinutes
            })
        };

        private void KeepSavedBoardTabs()
        {
            savedBoardTabs.Clear();
            foreach (AlertToneManagerItem item in AlertTones)
                savedBoardTabs[item.Id] = item.BoardTabs.ToList();
        }

        private string Save()
        {
            if (!CommitGridEdits())
                return "Not saved. Correct the highlighted field first.";

            List<AlertToneManagerItem> sanitizedItems = AlertTones
                .Where(item => !string.IsNullOrWhiteSpace(item.FilePath))
                .Select(item => new AlertToneManagerItem
                {
                    Id = string.IsNullOrWhiteSpace(item.Id) ? Guid.NewGuid().ToString("N") : item.Id,
                    DisplayName = string.IsNullOrWhiteSpace(item.DisplayName)
                        ? Path.GetFileNameWithoutExtension(item.FilePath)
                        : item.DisplayName.Trim(),
                    FilePath = item.FilePath.Trim(),
                    MainTabs = item.MainTabs.ToList(),
                    BoardTabs = item.BoardTabs.ToList(),
                    ToolbarButton = item.ToolbarButton
                })
                .ToList();

            HashSet<string> validAlertToneIds = new HashSet<string>(
                sanitizedItems.Select(item => item.Id),
                StringComparer.OrdinalIgnoreCase);
            HashSet<string> validTargetKeys = new HashSet<string>(
                TargetResources.Select(target => target.Key),
                StringComparer.OrdinalIgnoreCase);

            List<AlertToneScheduleManagerItem> sanitizedSchedules = Schedules
                .Where(schedule => schedule != null &&
                                   validAlertToneIds.Contains(schedule.AlertToneId) &&
                                   validTargetKeys.Contains(schedule.TargetResourceKey))
                .Select(schedule => new AlertToneScheduleManagerItem
                {
                    Id = string.IsNullOrWhiteSpace(schedule.Id) ? Guid.NewGuid().ToString("N") : schedule.Id,
                    DisplayName = string.IsNullOrWhiteSpace(schedule.DisplayName) ? "Timed Announcement" : schedule.DisplayName.Trim(),
                    AlertToneId = schedule.AlertToneId,
                    TargetResourceKey = schedule.TargetResourceKey,
                    Enabled = schedule.Enabled,
                    Mode = schedule.Mode,
                    NextRunLocal = schedule.NextRunLocal,
                    RepeatMinutes = schedule.RepeatMinutes,
                    LastRunUtc = schedule.LastRunUtc
                })
                .ToList();

            saveCallback?.Invoke(sanitizedItems, sanitizedSchedules);

            // The window stays open, so it shows what was saved: with what announcements did meanwhile, and without those
            // that lost their tone or target.
            foreach (AlertToneManagerItem item in AlertTones)
                item.DisplayName = sanitizedItems.FirstOrDefault(saved => saved.Id == item.Id)?.DisplayName ?? item.DisplayName;
            foreach (AlertToneScheduleManagerItem schedule in Schedules.ToList())
            {
                if (sanitizedSchedules.FirstOrDefault(saved => saved.Id == schedule.Id) is not AlertToneScheduleManagerItem saved)
                {
                    Schedules.Remove(schedule);
                    continue;
                }
                schedule.DisplayName = saved.DisplayName;
                schedule.Enabled = saved.Enabled;
                schedule.NextRunLocal = saved.NextRunLocal;
                schedule.LastRunUtc = saved.LastRunUtc;
            }
            KeepSavedBoardTabs();
            return null;
        }

        private static AlertToneScheduleManagerItem CreateScheduleManagerItem(SettingsManager.AlertToneScheduleConfig config)
        {
            return new AlertToneScheduleManagerItem
            {
                Id = string.IsNullOrWhiteSpace(config?.Id) ? Guid.NewGuid().ToString("N") : config.Id,
                DisplayName = string.IsNullOrWhiteSpace(config?.DisplayName) ? "Timed Announcement" : config.DisplayName,
                AlertToneId = config?.AlertToneId ?? string.Empty,
                TargetResourceKey = config?.TargetResourceKey ?? string.Empty,
                Enabled = config?.Enabled ?? true,
                Mode = config?.Mode ?? SettingsManager.ALERT_TONE_SCHEDULE_MODE_ONCE,
                NextRunLocal = config?.NextRunLocal ?? RoundToNextMinute(DateTime.Now.AddMinutes(5)),
                RepeatMinutes = config?.RepeatMinutes ?? 60.0,
                LastRunUtc = config?.LastRunUtc
            };
        }

        private bool CommitGridEdits()
        {
            // A failed edit must not save the previous value behind an invalid entry.
            return AlertToneGrid.CommitEdit(DataGridEditingUnit.Cell, true) &&
                   AlertToneGrid.CommitEdit(DataGridEditingUnit.Row, true) &&
                   ScheduleGrid.CommitEdit(DataGridEditingUnit.Cell, true) &&
                   ScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        }

        private static DateTime RoundToNextMinute(DateTime value)
        {
            DateTime withoutSeconds = new DateTime(value.Year, value.Month, value.Day, value.Hour, value.Minute, 0, DateTimeKind.Local);
            return withoutSeconds < value ? withoutSeconds.AddMinutes(1) : withoutSeconds;
        }
    }
}
