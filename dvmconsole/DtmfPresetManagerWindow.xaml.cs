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
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

using dvmconsole.Controls;

namespace dvmconsole
{
    /// <summary>
    /// Interaction logic for DtmfPresetManagerWindow.xaml
    /// </summary>
    public partial class DtmfPresetManagerWindow : Window, INotifyPropertyChanged
    {
        public sealed class DtmfPresetStepItem : INotifyPropertyChanged, ITextChecked
        {
            private string kind = SettingsManager.DTMF_PRESET_STEP_KIND_DIGIT;
            private string digit = "1";
            private double durationSeconds = SettingsManager.TONE_PRESET_MIN_DURATION_SECONDS;

            public string Kind
            {
                get => kind;
                set
                {
                    string normalizedKind = string.Equals(value, SettingsManager.TONE_PRESET_STEP_KIND_HOLD, StringComparison.OrdinalIgnoreCase)
                        ? SettingsManager.TONE_PRESET_STEP_KIND_HOLD
                        : SettingsManager.DTMF_PRESET_STEP_KIND_DIGIT;

                    if (kind == normalizedKind)
                        return;

                    kind = normalizedKind;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Kind)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DigitDisplay)));
                }
            }

            public string Digit
            {
                get => digit;
                set
                {
                    string normalizedDigit = NormalizeDtmfDigit(value);
                    if (digit == normalizedDigit)
                        return;

                    digit = normalizedDigit;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Digit)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DigitDisplay)));
                }
            }

            public string DigitDisplay
            {
                get => IsHold ? "Hold" : Digit;
                set
                {
                    if (IsHold)
                        return;

                    if (!TryParseDigit(value, out string enteredDigit))
                        throw new FormatException(DIGIT_NOT_VALID);
                    Digit = enteredDigit;
                }
            }

            public double DurationSeconds
            {
                get => durationSeconds;
                set
                {
                    if (!double.IsFinite(value))
                        throw new FormatException("Enter a finite duration in seconds.");
                    if (Math.Abs(durationSeconds - value) < 0.0001)
                        return;

                    durationSeconds = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DurationSeconds)));
                }
            }

            private const string DIGIT_NOT_VALID = "Enter one DTMF digit: 0-9, *, #, or A-D.";

            private static bool TryParseDigit(string text, out string digit)
            {
                digit = text?.Trim().ToUpperInvariant() ?? string.Empty;
                return digit.Length == 1 && "0123456789*#ABCD".Contains(digit);
            }

            string ITextChecked.CheckText(string property, string text) => property switch
            {
                nameof(DigitDisplay) when !IsHold && !TryParseDigit(text, out _) => DIGIT_NOT_VALID,
                nameof(DurationSeconds) when double.TryParse(text, out double seconds) && !double.IsFinite(seconds) => "Enter a finite duration in seconds.",
                _ => null
            };

            private bool IsHold => string.Equals(Kind, SettingsManager.TONE_PRESET_STEP_KIND_HOLD, StringComparison.OrdinalIgnoreCase);

            public event PropertyChangedEventHandler PropertyChanged;
        }

        public sealed class DtmfPresetManagerItem : INotifyPropertyChanged
        {
            private string displayName = string.Empty;
            private string targetResourceKey = string.Empty;
            public string Id { get; set; } = Guid.NewGuid().ToString("N");
            public ObservableCollection<DtmfPresetStepItem> Steps { get; } = new ObservableCollection<DtmfPresetStepItem>();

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

            public event PropertyChangedEventHandler PropertyChanged;
        }

        public sealed class DtmfPresetTargetItem
        {
            public string Key { get; set; } = string.Empty;
            public string DisplayName { get; set; } = string.Empty;
            public IReadOnlyList<ChannelBox> Channels { get; set; } = Array.Empty<ChannelBox>();
            public bool ClearPageStateAfterSend { get; set; }
            /// <summary>
            /// Another resource has the same system and talkgroup, so a saved preset cannot tell them apart.
            /// </summary>
            public bool IsAmbiguous { get; set; }
        }

        private DtmfPresetManagerItem selectedPreset;
        private DtmfPresetTargetItem selectedTarget;

        private readonly Action<IReadOnlyList<DtmfPresetManagerItem>> saveCallback;
        private readonly Func<DtmfPresetManagerItem, DtmfPresetTargetItem, Task<bool>> sendCallback;

        private const string FIELD_NOT_VALID = "Not saved or sent. Correct the highlighted field first.";

        public ObservableCollection<DtmfPresetManagerItem> Presets { get; }
        public List<DtmfPresetTargetItem> Targets { get; }

        public DtmfPresetManagerItem SelectedPreset
        {
            get => selectedPreset;
            set
            {
                if (selectedPreset == value)
                    return;

                selectedPreset = value;
                // Loading a preset must not replace its saved destination with a fallback.
                selectedTarget = ResolveTargetForPreset(selectedPreset);
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedTarget)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedPreset)));
            }
        }

        public DtmfPresetTargetItem SelectedTarget
        {
            get => selectedTarget;
            set
            {
                if (selectedTarget == value)
                    return;

                selectedTarget = value;
                if (selectedPreset != null && selectedTarget != null)
                    selectedPreset.TargetResourceKey = selectedTarget.Key;

                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedTarget)));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public DtmfPresetManagerWindow(
            IEnumerable<SettingsManager.DtmfPresetConfig> presets,
            IEnumerable<DtmfPresetTargetItem> targets,
            Action<IReadOnlyList<DtmfPresetManagerItem>> saveCallback,
            Func<DtmfPresetManagerItem, DtmfPresetTargetItem, Task<bool>> sendCallback)
        {
            InitializeComponent();

            this.saveCallback = saveCallback;
            this.sendCallback = sendCallback;

            Presets = new ObservableCollection<DtmfPresetManagerItem>(
                (presets ?? Enumerable.Empty<SettingsManager.DtmfPresetConfig>())
                .OrderBy(preset => preset.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Select(CreateManagerItem));

            Targets = (targets ?? Enumerable.Empty<DtmfPresetTargetItem>())
                .Where(target => target != null)
                .ToList();

            if (Presets.Count > 0)
                SelectedPreset = Presets[0];
            if (Presets.Count == 0 && SelectedTarget == null && Targets.Count > 0)
                SelectedTarget = Targets[0];

            DataContext = this;
            Buttons.Edit(() => Presets, Save, CommitGridEdits);
        }

        private void AddPreset_Click(object sender, RoutedEventArgs e)
        {
            DtmfPresetManagerItem item = new DtmfPresetManagerItem
            {
                Id = Guid.NewGuid().ToString("N"),
                DisplayName = "New DTMF Preset",
                TargetResourceKey = SelectedTarget?.Key ?? string.Empty
            };
            item.Steps.Add(new DtmfPresetStepItem { Kind = SettingsManager.DTMF_PRESET_STEP_KIND_DIGIT, Digit = "1", DurationSeconds = SettingsManager.TONE_PRESET_MIN_DURATION_SECONDS });

            Presets.Add(item);
            SelectedPreset = item;
            PresetGrid.SelectedItem = item;
            PresetGrid.ScrollIntoView(item);
        }

        private void DeletePreset_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedPreset == null)
                return;

            if (!ConfirmWindow.Ask(this, $"Delete preset '{SelectedPreset.DisplayName}'?", null, "Delete"))
                return;

            int removedIndex = Presets.IndexOf(SelectedPreset);
            Presets.Remove(SelectedPreset);
            SelectedPreset = Presets.ElementAtOrDefault(Math.Min(removedIndex, Presets.Count - 1));
        }

        private void AddDigit_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedPreset == null)
                AddPreset_Click(sender, e);

            SelectedPreset?.Steps.Add(new DtmfPresetStepItem { Kind = SettingsManager.DTMF_PRESET_STEP_KIND_DIGIT, Digit = "1", DurationSeconds = SettingsManager.TONE_PRESET_MIN_DURATION_SECONDS });
        }

        private void AddHold_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedPreset == null)
                AddPreset_Click(sender, e);

            SelectedPreset?.Steps.Add(new DtmfPresetStepItem { Kind = SettingsManager.TONE_PRESET_STEP_KIND_HOLD, Digit = string.Empty, DurationSeconds = 0.75 });
        }

        private void DeleteStep_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedPreset == null || DtmfStepGrid.SelectedItem is not DtmfPresetStepItem step)
                return;

            if (ConfirmWindow.Ask(this, "Delete the selected step?", null, "Delete"))
                SelectedPreset.Steps.Remove(step);
        }

        private void MoveStepUp_Click(object sender, RoutedEventArgs e)
        {
            MoveSelectedStep(-1);
        }

        private void MoveStepDown_Click(object sender, RoutedEventArgs e)
        {
            MoveSelectedStep(1);
        }

        private string Save()
        {
            if (!CommitGridEdits())
                return FIELD_NOT_VALID;
            if (Presets.FirstOrDefault(preset => SanitizePreset(preset) == null) is DtmfPresetManagerItem empty)
                return $"Not saved. '{empty.DisplayName}' has no steps.";
            saveCallback?.Invoke(SanitizePresets());
            return null;
        }

        private async void Send_Click(object sender, RoutedEventArgs e)
        {
            if (!CommitGridEdits())
            {
                Buttons.ShowError(FIELD_NOT_VALID);
                return;
            }
            Buttons.HideNote();

            if (SelectedPreset == null || SanitizePreset(SelectedPreset) == null)
            {
                MessageBox.Show("Select or create a DTMF preset first.", "DTMF", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (SelectedTarget == null || SelectedTarget.Channels == null || SelectedTarget.Channels.Count == 0)
            {
                MessageBox.Show("Select at least one resource before sending a DTMF preset.", "DTMF", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                bool sent = await sendCallback(SelectedPreset, SelectedTarget);
                if (sent)
                    Buttons.ShowInfo("Preset sent.");
                else
                    Buttons.ShowError("Not sent. No eligible resource completed the transmission.");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to send DTMF preset: {ex.Message}", "DTMF", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void MoveSelectedStep(int direction)
        {
            if (SelectedPreset == null || DtmfStepGrid.SelectedItem is not DtmfPresetStepItem step)
                return;

            int oldIndex = SelectedPreset.Steps.IndexOf(step);
            int newIndex = oldIndex + direction;
            if (oldIndex < 0 || newIndex < 0 || newIndex >= SelectedPreset.Steps.Count)
                return;

            SelectedPreset.Steps.Move(oldIndex, newIndex);
            DtmfStepGrid.SelectedItem = step;
        }

        private IReadOnlyList<DtmfPresetManagerItem> SanitizePresets()
        {
            return Presets
                .Select(SanitizePreset)
                .Where(preset => preset != null)
                .ToList();
        }

        private static DtmfPresetManagerItem SanitizePreset(DtmfPresetManagerItem preset)
        {
            if (preset == null)
                return null;

            List<DtmfPresetStepItem> steps = preset.Steps
                .Where(step => step != null)
                .Select(step =>
                {
                    bool isHold = string.Equals(step.Kind, SettingsManager.TONE_PRESET_STEP_KIND_HOLD, StringComparison.OrdinalIgnoreCase);
                    return new DtmfPresetStepItem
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

            if (steps.Count == 0)
                return null;

            DtmfPresetManagerItem sanitized = new DtmfPresetManagerItem
            {
                Id = string.IsNullOrWhiteSpace(preset.Id) ? Guid.NewGuid().ToString("N") : preset.Id,
                DisplayName = string.IsNullOrWhiteSpace(preset.DisplayName) ? "DTMF Preset" : preset.DisplayName.Trim(),
                TargetResourceKey = preset.TargetResourceKey
            };

            foreach (DtmfPresetStepItem step in steps)
                sanitized.Steps.Add(step);

            return sanitized;
        }

        private static DtmfPresetManagerItem CreateManagerItem(SettingsManager.DtmfPresetConfig config)
        {
            DtmfPresetManagerItem item = new DtmfPresetManagerItem
            {
                Id = string.IsNullOrWhiteSpace(config?.Id) ? Guid.NewGuid().ToString("N") : config.Id,
                DisplayName = string.IsNullOrWhiteSpace(config?.DisplayName) ? "DTMF Preset" : config.DisplayName,
                TargetResourceKey = config?.TargetResourceKey ?? string.Empty
            };

            foreach (SettingsManager.DtmfPresetStep step in config?.Steps ?? new List<SettingsManager.DtmfPresetStep>())
            {
                bool isHold = string.Equals(step.Kind, SettingsManager.TONE_PRESET_STEP_KIND_HOLD, StringComparison.OrdinalIgnoreCase);
                item.Steps.Add(new DtmfPresetStepItem
                {
                    Kind = isHold ? SettingsManager.TONE_PRESET_STEP_KIND_HOLD : SettingsManager.DTMF_PRESET_STEP_KIND_DIGIT,
                    Digit = isHold ? string.Empty : NormalizeDtmfDigit(step.Digit),
                    DurationSeconds = step.DurationSeconds
                });
            }

            return item;
        }

        private DtmfPresetTargetItem ResolveTargetForPreset(DtmfPresetManagerItem preset)
        {
            if (preset == null)
                return Targets.FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(preset.TargetResourceKey))
            {
                DtmfPresetTargetItem saved = Targets.FirstOrDefault(target =>
                    string.Equals(target.Key, preset.TargetResourceKey, StringComparison.OrdinalIgnoreCase));
                // The saved key fits more than one resource: leave the target empty so the operator picks it.
                return saved?.IsAmbiguous == true ? null : saved;
            }

            return selectedTarget ?? Targets.FirstOrDefault();
        }

        private bool CommitGridEdits()
        {
            return PresetGrid.CommitEdit(DataGridEditingUnit.Cell, true) &&
                   PresetGrid.CommitEdit(DataGridEditingUnit.Row, true) &&
                   DtmfStepGrid.CommitEdit(DataGridEditingUnit.Cell, true) &&
                   DtmfStepGrid.CommitEdit(DataGridEditingUnit.Row, true);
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
    }
}
