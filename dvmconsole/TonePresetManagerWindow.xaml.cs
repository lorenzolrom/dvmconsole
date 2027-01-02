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
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

using dvmconsole.Controls;

namespace dvmconsole
{
    /// <summary>
    /// Interaction logic for TonePresetManagerWindow.xaml
    /// </summary>
    public partial class TonePresetManagerWindow : Window, INotifyPropertyChanged
    {
        public sealed class TonePresetStepItem : INotifyPropertyChanged, ITextChecked
        {
            private string kind = "Tone";
            private double frequencyHz = 1000;
            private double durationSeconds = 1;

            public string Kind
            {
                get => kind;
                set
                {
                    string normalizedKind = string.Equals(value, "Hold", StringComparison.OrdinalIgnoreCase) ? "Hold" : "Tone";
                    if (kind == normalizedKind)
                        return;

                    kind = normalizedKind;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Kind)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FrequencyDisplay)));
                }
            }

            public string FrequencyDisplay
            {
                get => IsHold ? "Hold" : FrequencyHz.ToString("F1");
                set
                {
                    if (IsHold)
                        return;

                    if (!TryParseFrequency(value, out double parsedFrequency))
                        throw new FormatException(FREQUENCY_NOT_VALID);
                    FrequencyHz = parsedFrequency;
                }
            }

            private const string FREQUENCY_NOT_VALID = "Enter a frequency from 1 to 4000 Hz.";

            private static bool TryParseFrequency(string text, out double frequency) =>
                double.TryParse(text, out frequency) && double.IsFinite(frequency) && frequency >= 1 && frequency <= 4000;

            string ITextChecked.CheckText(string property, string text) => property switch
            {
                nameof(FrequencyDisplay) when !IsHold && !TryParseFrequency(text, out _) => FREQUENCY_NOT_VALID,
                nameof(DurationSeconds) when double.TryParse(text, out double seconds) && !double.IsFinite(seconds) => "Enter a finite duration in seconds.",
                _ => null
            };

            private bool IsHold => string.Equals(Kind, "Hold", StringComparison.OrdinalIgnoreCase);

            public double FrequencyHz
            {
                get => frequencyHz;
                set
                {
                    if (Math.Abs(frequencyHz - value) < 0.0001)
                        return;

                    frequencyHz = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FrequencyHz)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FrequencyDisplay)));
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

            public event PropertyChangedEventHandler PropertyChanged;
        }

        public sealed class TonePresetManagerItem : INotifyPropertyChanged
        {
            private string displayName = string.Empty;
            private string targetResourceKey = string.Empty;
            public string Id { get; set; } = Guid.NewGuid().ToString("N");
            public ObservableCollection<TonePresetStepItem> Steps { get; } = new ObservableCollection<TonePresetStepItem>();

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

        public sealed class TonePresetTargetItem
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

        private TonePresetManagerItem selectedPreset;
        private TonePresetTargetItem selectedTarget;

        private readonly Action<IReadOnlyList<TonePresetManagerItem>> saveCallback;
        private readonly Func<TonePresetManagerItem, TonePresetTargetItem, Task<bool>> sendCallback;

        private const string FIELD_NOT_VALID = "Not saved or sent. Correct the highlighted field first.";

        public ObservableCollection<TonePresetManagerItem> Presets { get; }
        public List<TonePresetTargetItem> Targets { get; }

        public TonePresetManagerItem SelectedPreset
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

        public TonePresetTargetItem SelectedTarget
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

        public TonePresetManagerWindow(
            IEnumerable<SettingsManager.TonePresetConfig> presets,
            IEnumerable<TonePresetTargetItem> targets,
            Action<IReadOnlyList<TonePresetManagerItem>> saveCallback,
            Func<TonePresetManagerItem, TonePresetTargetItem, Task<bool>> sendCallback)
        {
            InitializeComponent();

            this.saveCallback = saveCallback;
            this.sendCallback = sendCallback;

            Presets = new ObservableCollection<TonePresetManagerItem>(
                (presets ?? Enumerable.Empty<SettingsManager.TonePresetConfig>())
                .OrderBy(preset => preset.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Select(CreateManagerItem));

            Targets = (targets ?? Enumerable.Empty<TonePresetTargetItem>())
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
            TonePresetManagerItem item = new TonePresetManagerItem
            {
                Id = Guid.NewGuid().ToString("N"),
                DisplayName = "New Tone Preset",
                TargetResourceKey = SelectedTarget?.Key ?? string.Empty
            };
            item.Steps.Add(new TonePresetStepItem { Kind = "Tone", FrequencyHz = 1000, DurationSeconds = 1 });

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

        private void ImportFile_Click(object sender, RoutedEventArgs e)
        {
            CommitGridEdits();
            OpenFileDialog dialog = new OpenFileDialog
            {
                Title = "Import Tone File",
                Filter = "Tone files (*.mid;*.midi)|*.mid;*.midi|All files (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false
            };

            if (dialog.ShowDialog(this) != true)
                return;

            try
            {
                ImportedTonePreset importedPreset = TonePresetFileImporter.Import(dialog.FileName);
                TonePresetManagerItem item = CreateImportedManagerItem(importedPreset);

                Presets.Add(item);
                SelectedPreset = item;
                PresetGrid.SelectedItem = item;
                PresetGrid.ScrollIntoView(item);
                ToneStepGrid.SelectedIndex = item.Steps.Count > 0 ? 0 : -1;

                string warningText = importedPreset.Warnings.Count > 0 ? $" {importedPreset.Warnings[0]}" : string.Empty;
                Buttons.ShowInfo($"Imported {item.Steps.Count} steps from {Path.GetFileName(dialog.FileName)}.{warningText}");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to import tone file: {ex.Message}", "QCII", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void AddTone_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedPreset == null)
                AddPreset_Click(sender, e);

            SelectedPreset?.Steps.Add(new TonePresetStepItem { Kind = "Tone", FrequencyHz = 1000, DurationSeconds = 1 });
        }

        private void AddHold_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedPreset == null)
                AddPreset_Click(sender, e);

            SelectedPreset?.Steps.Add(new TonePresetStepItem { Kind = "Hold", FrequencyHz = 0, DurationSeconds = 0.75 });
        }

        private void DeleteTone_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedPreset == null || ToneStepGrid.SelectedItem is not TonePresetStepItem step)
                return;

            if (ConfirmWindow.Ask(this, "Delete the selected step?", null, "Delete"))
                SelectedPreset.Steps.Remove(step);
        }

        private void MoveToneUp_Click(object sender, RoutedEventArgs e)
        {
            MoveSelectedTone(-1);
        }

        private void MoveToneDown_Click(object sender, RoutedEventArgs e)
        {
            MoveSelectedTone(1);
        }

        private string Save()
        {
            if (!CommitGridEdits())
                return FIELD_NOT_VALID;
            if (Presets.FirstOrDefault(preset => SanitizePreset(preset) == null) is TonePresetManagerItem empty)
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
                MessageBox.Show("Select or create a tone preset first.", "QCII", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (SelectedTarget == null || SelectedTarget.Channels == null || SelectedTarget.Channels.Count == 0)
            {
                MessageBox.Show("Select at least one resource before sending a tone preset.", "QCII", MessageBoxButton.OK, MessageBoxImage.Information);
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
                MessageBox.Show($"Failed to send tone preset: {ex.Message}", "QCII", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void MoveSelectedTone(int direction)
        {
            if (SelectedPreset == null || ToneStepGrid.SelectedItem is not TonePresetStepItem step)
                return;

            int oldIndex = SelectedPreset.Steps.IndexOf(step);
            int newIndex = oldIndex + direction;
            if (oldIndex < 0 || newIndex < 0 || newIndex >= SelectedPreset.Steps.Count)
                return;

            SelectedPreset.Steps.Move(oldIndex, newIndex);
            ToneStepGrid.SelectedItem = step;
        }

        private IReadOnlyList<TonePresetManagerItem> SanitizePresets()
        {
            return Presets
                .Select(SanitizePreset)
                .Where(preset => preset != null)
                .ToList();
        }

        private static TonePresetManagerItem SanitizePreset(TonePresetManagerItem preset)
        {
            if (preset == null)
                return null;

            List<TonePresetStepItem> steps = preset.Steps
                .Where(step => step != null)
                .Select(step =>
                {
                    bool isHold = string.Equals(step.Kind, "Hold", StringComparison.OrdinalIgnoreCase);
                    return new TonePresetStepItem
                    {
                        Kind = isHold ? "Hold" : "Tone",
                        FrequencyHz = isHold ? 0 : Math.Clamp(step.FrequencyHz, 1, 4000),
                        DurationSeconds = Math.Clamp(
                            step.DurationSeconds,
                            SettingsManager.TONE_PRESET_MIN_DURATION_SECONDS,
                            SettingsManager.TONE_PRESET_MAX_DURATION_SECONDS)
                    };
                })
                .ToList();

            if (steps.Count == 0)
                return null;

            TonePresetManagerItem sanitized = new TonePresetManagerItem
            {
                Id = string.IsNullOrWhiteSpace(preset.Id) ? Guid.NewGuid().ToString("N") : preset.Id,
                DisplayName = string.IsNullOrWhiteSpace(preset.DisplayName) ? "Tone Preset" : preset.DisplayName.Trim(),
                TargetResourceKey = preset.TargetResourceKey
            };

            foreach (TonePresetStepItem step in steps)
                sanitized.Steps.Add(step);

            return sanitized;
        }

        private static TonePresetManagerItem CreateManagerItem(SettingsManager.TonePresetConfig config)
        {
            TonePresetManagerItem item = new TonePresetManagerItem
            {
                Id = string.IsNullOrWhiteSpace(config?.Id) ? Guid.NewGuid().ToString("N") : config.Id,
                DisplayName = string.IsNullOrWhiteSpace(config?.DisplayName) ? "Tone Preset" : config.DisplayName,
                TargetResourceKey = config?.TargetResourceKey ?? string.Empty
            };

            foreach (SettingsManager.TonePresetStep step in config?.Steps ?? new List<SettingsManager.TonePresetStep>())
            {
                item.Steps.Add(new TonePresetStepItem
                {
                    Kind = string.Equals(step.Kind, SettingsManager.TONE_PRESET_STEP_KIND_HOLD, StringComparison.OrdinalIgnoreCase)
                        ? "Hold"
                        : "Tone",
                    FrequencyHz = step.FrequencyHz,
                    DurationSeconds = step.DurationSeconds
                });
            }

            return item;
        }

        private TonePresetTargetItem ResolveTargetForPreset(TonePresetManagerItem preset)
        {
            if (preset == null)
                return Targets.FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(preset.TargetResourceKey))
            {
                TonePresetTargetItem saved = Targets.FirstOrDefault(target =>
                    string.Equals(target.Key, preset.TargetResourceKey, StringComparison.OrdinalIgnoreCase));
                // The saved key fits more than one resource: leave the target empty so the operator picks it.
                return saved?.IsAmbiguous == true ? null : saved;
            }

            return selectedTarget ?? Targets.FirstOrDefault();
        }

        private TonePresetManagerItem CreateImportedManagerItem(ImportedTonePreset importedPreset)
        {
            TonePresetManagerItem item = new TonePresetManagerItem
            {
                Id = Guid.NewGuid().ToString("N"),
                DisplayName = GetUniquePresetName(importedPreset?.DisplayName),
                TargetResourceKey = SelectedTarget?.Key ?? selectedPreset?.TargetResourceKey ?? string.Empty
            };

            foreach (ImportedTonePresetStep importedStep in importedPreset?.Steps ?? new List<ImportedTonePresetStep>())
            {
                item.Steps.Add(new TonePresetStepItem
                {
                    Kind = importedStep.IsHold ? "Hold" : "Tone",
                    FrequencyHz = importedStep.IsHold ? 0 : importedStep.FrequencyHz,
                    DurationSeconds = importedStep.DurationSeconds
                });
            }

            return item;
        }

        private string GetUniquePresetName(string importedName)
        {
            string baseName = string.IsNullOrWhiteSpace(importedName) ? "Imported Tone" : importedName.Trim();
            string candidate = baseName;
            int suffix = 2;

            while (Presets.Any(preset => string.Equals(preset.DisplayName, candidate, StringComparison.OrdinalIgnoreCase)))
            {
                candidate = $"{baseName} {suffix}";
                suffix++;
            }

            return candidate;
        }

        private bool CommitGridEdits()
        {
            return PresetGrid.CommitEdit(DataGridEditingUnit.Cell, true) &&
                   PresetGrid.CommitEdit(DataGridEditingUnit.Row, true) &&
                   ToneStepGrid.CommitEdit(DataGridEditingUnit.Cell, true) &&
                   ToneStepGrid.CommitEdit(DataGridEditingUnit.Row, true);
        }
    }
}
