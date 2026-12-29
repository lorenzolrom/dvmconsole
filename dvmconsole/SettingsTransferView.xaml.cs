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

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace dvmconsole
{
    /// <summary>
    /// Interaction logic for SettingsTransferView.xaml
    /// </summary>
    public partial class SettingsTransferView : UserControl
    {
        public sealed class SettingsTransferCategoryItem : INotifyPropertyChanged
        {
            private bool isSelected = true;

            private bool isAvailable = true;

            public string Id { get; init; } = string.Empty;
            public string DisplayName { get; init; } = string.Empty;
            public string Description { get; init; } = string.Empty;

            public bool IsSelected
            {
                get => isSelected;
                set
                {
                    if (isSelected == value)
                        return;

                    isSelected = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                }
            }

            /// <summary>
            /// False while importing a file that does not hold this category.
            /// </summary>
            public bool IsAvailable
            {
                get => isAvailable;
                set
                {
                    isAvailable = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsAvailable)));
                }
            }

            public event PropertyChangedEventHandler PropertyChanged;
        }

        public sealed class SettingsTransferZoneItem : INotifyPropertyChanged
        {
            private bool isSelected = true;

            public string ZoneName { get; init; } = string.Empty;

            public bool IsSelected
            {
                get => isSelected;
                set
                {
                    if (isSelected == value)
                        return;

                    isSelected = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                }
            }

            public event PropertyChangedEventHandler PropertyChanged;
        }

        public ObservableCollection<SettingsTransferCategoryItem> CategoryItems { get; }
        public ObservableCollection<SettingsTransferZoneItem> ZoneItems { get; }
        public bool HasZoneItems => ZoneItems.Count > 0;
        public string ZoneScopeHint => HasZoneItems
            ? "Leave this unchecked for a full profile transfer. Enable it to export/import only resource-scoped settings for the checked zone tabs."
            : "Load a codeplug before opening this window to limit a transfer to specific zone tabs.";

        /// <summary>
        /// Raised after settings were imported.
        /// </summary>
        public event EventHandler Imported;

        private readonly SettingsManager settingsManager;
        private readonly Func<Codeplug, Task> importedCallback;
        private readonly Action resetAll;
        private string importFilePath;
        private readonly Func<IEnumerable<string>, SettingsManager.SettingsTransferScope> zoneScopeFactory;

        public SettingsTransferView(
            SettingsManager settingsManager,
            Func<Codeplug, Task> importedCallback,
            IEnumerable<string> zoneNames = null,
            Func<IEnumerable<string>, SettingsManager.SettingsTransferScope> zoneScopeFactory = null,
            Action resetAll = null)
        {
            InitializeComponent();

            this.settingsManager = settingsManager;
            this.importedCallback = importedCallback;
            this.zoneScopeFactory = zoneScopeFactory;
            this.resetAll = resetAll;

            CategoryItems = new ObservableCollection<SettingsTransferCategoryItem>(
                SettingsManager.GetSettingsTransferCategories()
                .Select(category => new SettingsTransferCategoryItem
                {
                    Id = category.Id,
                    DisplayName = category.DisplayName,
                    Description = category.Description,
                    IsSelected = true
                }));

            ZoneItems = new ObservableCollection<SettingsTransferZoneItem>(
                (zoneNames ?? Enumerable.Empty<string>())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(name => new SettingsTransferZoneItem
                {
                    ZoneName = name.Trim(),
                    IsSelected = true
                }));

            DataContext = this;
            ShowImportFile(null);
        }

        /// <summary>
        /// Lists the tabs of the codeplug that is open now.
        /// </summary>
        internal void SetZones(IEnumerable<string> zoneNames)
        {
            HashSet<string> off = ZoneItems.Where(zone => !zone.IsSelected).Select(zone => zone.ZoneName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            List<string> names = zoneNames.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (names.SequenceEqual(ZoneItems.Select(zone => zone.ZoneName)))
                return;
            ZoneItems.Clear();
            foreach (string name in names)
                ZoneItems.Add(new SettingsTransferZoneItem { ZoneName = name, IsSelected = !off.Contains(name) });
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            SetAllCategoriesSelected(true);
        }

        private void SelectNone_Click(object sender, RoutedEventArgs e)
        {
            SetAllCategoriesSelected(false);
        }

        private void SelectAllZones_Click(object sender, RoutedEventArgs e)
        {
            SetAllZonesSelected(true);
        }

        private void SelectNoZones_Click(object sender, RoutedEventArgs e)
        {
            SetAllZonesSelected(false);
        }

        private void ExportSelected_Click(object sender, RoutedEventArgs e)
        {
            List<string> selectedCategories = GetSelectedCategoryIds();
            if (selectedCategories.Count == 0)
            {
                ShowError("Select at least one settings category to export.");
                return;
            }

            SaveFileDialog dialog = new SaveFileDialog
            {
                Title = "Export Settings",
                Filter = "dvmconsole Settings (*.json)|*.json|All Files (*.*)|*.*",
                FileName = $"dvmconsole-settings-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json",
                DefaultExt = ".json",
                AddExtension = true,
                OverwritePrompt = true
            };

            if (dialog.ShowDialog(Window.GetWindow(this)) != true)
                return;

            try
            {
                SettingsManager.SettingsTransferScope zoneScope = GetSelectedZoneScope();
                settingsManager.ExportSettingsTransfer(dialog.FileName, selectedCategories, zoneScope);
                string scopeText = zoneScope?.HasScope == true
                    ? $" scoped to {zoneScope.ZoneNames.Count} zone tab(s)"
                    : string.Empty;
                ShowStatus($"Exported {selectedCategories.Count} settings categories{scopeText} to {dialog.FileName}");
            }
            catch (Exception ex)
            {
                ShowError($"Unable to export settings. {ex.Message}");
                Log.StackTrace(ex, false);
            }
        }

        private async void ImportSelected_Click(object sender, RoutedEventArgs e)
        {
            List<string> selectedCategories = GetSelectedCategoryIds();
            if (selectedCategories.Count == 0)
            {
                ShowError("Select at least one settings category to import.");
                return;
            }

            MessageBoxResult confirm = MessageBox.Show(
                "Importing settings will overwrite the selected categories in this console profile. Continue?",
                "Import Settings",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes)
                return;

            try
            {
                IsEnabled = false;
                SettingsManager.SettingsTransferScope zoneScope = GetSelectedZoneScope();
                List<string> skippedPatches = new List<string>();
                List<string> importedCategories = settingsManager.ImportSettingsTransfer(importFilePath, selectedCategories, zoneScope, skippedPatches, out Codeplug codeplug);
                if (importedCallback != null)
                    await importedCallback(codeplug);
                Imported?.Invoke(this, EventArgs.Empty);
                string scopeText = zoneScope?.HasScope == true
                    ? $" scoped to {zoneScope.ZoneNames.Count} zone tab(s)"
                    : string.Empty;
                ShowImportFile(null);
                ShowStatus($"Imported{scopeText}: {string.Join(", ", importedCategories)}");
                ShowSkippedPatches(skippedPatches);
            }
            catch (System.IO.InvalidDataException ex)
            {
                MessageBox.Show(Window.GetWindow(this), $"Settings not imported. Unable to open the codeplug.\n\n{ex.Message}",
                    "Codeplug Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception ex)
            {
                ShowError($"Unable to import settings. {ex.Message}");
                Log.StackTrace(ex, false);
            }
            finally { IsEnabled = true; }
        }

        private void ShowSkippedPatches(List<string> skippedPatches)
        {
            if (skippedPatches.Count == 0)
                return;

            MessageBox.Show(Window.GetWindow(this),
                "These patches were left unchanged because the imported patch has a different source or direction:\n\n- " +
                string.Join("\n- ", skippedPatches) +
                "\n\nTo replace a patch, select the zones of all its current members and import again.",
                "Import Settings", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void ChooseImportFile_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog
            {
                Title = "Import Settings",
                Filter = "dvmconsole Settings (*.json)|*.json|All Files (*.*)|*.*",
                DefaultExt = ".json",
                CheckFileExists = true
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true)
                ShowImportFile(dialog.FileName);
        }

        private void CancelImport_Click(object sender, RoutedEventArgs e) => ShowImportFile(null);

        private void ResetAll_Click(object sender, RoutedEventArgs e) => resetAll?.Invoke();

        /// <summary>
        /// Offers the categories a chosen file holds, or every category for export when there is no file.
        /// </summary>
        private void ShowImportFile(string filePath)
        {
            List<string> held = null;
            HideStatus();
            if (filePath != null)
            {
                try
                {
                    held = SettingsManager.ReadSettingsTransferCategories(filePath);
                }
                catch (Exception ex)
                {
                    Log.WriteWarning($"Settings file not imported: {ex.Message}");
                    ShowError("That file was not imported: it contains no console settings. Your current settings are unchanged.");
                    filePath = null;
                }
            }

            importFilePath = filePath;
            foreach (SettingsTransferCategoryItem item in CategoryItems)
            {
                item.IsAvailable = held?.Contains(item.Id, StringComparer.OrdinalIgnoreCase) ?? true;
                item.IsSelected = item.IsAvailable;
            }
            IntroTextBlock.Text = filePath == null
                ? "Choose what to export, or import a settings file and choose what to take from it. Settings outside the chosen categories are left as they are."
                : $"Importing {System.IO.Path.GetFileName(filePath)}: choose the categories to replace.";
            ResetButton.Visibility = ExportButton.Visibility = ImportButton.Visibility = filePath == null ? Visibility.Visible : Visibility.Collapsed;
            CancelImportButton.Visibility = ImportSelectedButton.Visibility = filePath == null ? Visibility.Collapsed : Visibility.Visible;
        }

        private void View_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.A)
            {
                SetAllCategoriesSelected(true);
                SetAllZonesSelected(true);
                e.Handled = true;
            }
        }

        private List<string> GetSelectedCategoryIds()
        {
            return CategoryItems
                .Where(item => item.IsSelected && item.IsAvailable)
                .Select(item => item.Id)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .ToList();
        }

        private void SetAllCategoriesSelected(bool selected)
        {
            foreach (SettingsTransferCategoryItem item in CategoryItems)
                item.IsSelected = selected && item.IsAvailable;

            HideStatus();
        }

        private void SetAllZonesSelected(bool selected)
        {
            foreach (SettingsTransferZoneItem item in ZoneItems)
                item.IsSelected = selected;

            HideStatus();
        }

        private SettingsManager.SettingsTransferScope GetSelectedZoneScope()
        {
            if (LimitToZonesCheckBox.IsChecked != true)
                return null;

            List<string> selectedZones = ZoneItems
                .Where(item => item.IsSelected)
                .Select(item => item.ZoneName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .ToList();

            if (selectedZones.Count == 0)
                throw new InvalidOperationException("Select at least one zone tab, or turn off zone-scoped transfer.");

            SettingsManager.SettingsTransferScope scope = zoneScopeFactory?.Invoke(selectedZones) ??
                new SettingsManager.SettingsTransferScope { ZoneNames = selectedZones };
            if (scope?.HasScope != true)
                throw new InvalidOperationException("The selected zone tabs do not contain any scoped settings targets.");

            return scope;
        }

        private void LimitToZones_CheckedChanged(object sender, RoutedEventArgs e)
        {
            HideStatus();
        }

        private void ShowStatus(string message)
        {
            StatusTextBlock.Foreground = System.Windows.Media.Brushes.LightGreen;
            StatusTextBlock.Text = message;
            StatusTextBlock.Visibility = Visibility.Visible;
        }

        private void ShowError(string message)
        {
            StatusTextBlock.Foreground = System.Windows.Media.Brushes.OrangeRed;
            StatusTextBlock.Text = message;
            StatusTextBlock.Visibility = Visibility.Visible;
        }

        private void HideStatus()
        {
            StatusTextBlock.Visibility = Visibility.Collapsed;
            StatusTextBlock.Text = string.Empty;
        }
    }
}
