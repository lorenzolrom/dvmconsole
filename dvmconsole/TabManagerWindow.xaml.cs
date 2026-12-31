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

namespace dvmconsole
{
    /// <summary>
    /// Shows, hides and reorders the tabs. Changes apply at once.
    /// </summary>
    public partial class TabManagerWindow : Window
    {
        public sealed class ZoneItem : INotifyPropertyChanged
        {
            private bool isVisible = true;

            public string ZoneName { get; init; } = string.Empty;

            public bool IsVisible
            {
                get => isVisible;
                set
                {
                    isVisible = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsVisible)));
                }
            }

            public event PropertyChangedEventHandler PropertyChanged;
        }

        private readonly MainWindow console;
        private System.Windows.Point dragStart;
        private ZoneItem dragged;

        public ObservableCollection<ZoneItem> Zones { get; } = new ObservableCollection<ZoneItem>();

        public TabManagerWindow(MainWindow console)
        {
            this.console = console;
            Owner = console;
            InitializeComponent();
            DataContext = this;
            Reload();
        }

        /// <summary>
        /// Lists the open codeplug's zones, in the operator's order.
        /// </summary>
        internal void Reload()
        {
            Zones.Clear();
            foreach ((string name, bool visible) in console.GetZoneVisibility())
                Zones.Add(new ZoneItem { ZoneName = name, IsVisible = visible });
        }

        private async void Zone_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not ZoneItem zone)
                return;

            // The last visible tab stays: the box is put back.
            if (zone.IsVisible && Zones.Count(item => item.IsVisible) <= 1)
            {
                (sender as System.Windows.Controls.Primitives.ToggleButton).IsChecked = true;
                return;
            }

            IsEnabled = false;
            try
            {
                await console.SetZoneHiddenAsync(zone.ZoneName, zone.IsVisible);
            }
            finally
            {
                IsEnabled = true;
                Reload();
            }
        }

        private async void ResetOrder_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmWindow.Ask(this, "Reset the order of the tabs?", "The tabs go back to the codeplug's order.", "Reset"))
                return;
            await console.SetZoneOrderAsync(Array.Empty<string>());
            Reload();
        }

        private void ZoneList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            dragStart = e.GetPosition(ZoneList);
            dragged = (e.OriginalSource as FrameworkElement)?.DataContext as ZoneItem;
        }

        private void ZoneList_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || dragged == null)
                return;
            Vector moved = e.GetPosition(ZoneList) - dragStart;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;

            ZoneItem item = dragged;
            dragged = null;
            DragDrop.DoDragDrop(ZoneList, item, System.Windows.DragDropEffects.Move);
        }

        private void ZoneList_DragOver(object sender, System.Windows.DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(typeof(ZoneItem)) ? System.Windows.DragDropEffects.Move : System.Windows.DragDropEffects.None;
            e.Handled = true;
        }

        private async void ZoneList_Drop(object sender, System.Windows.DragEventArgs e)
        {
            if (e.Data.GetData(typeof(ZoneItem)) is not ZoneItem item)
                return;

            // Dropped on the upper half of a row it goes above it, else below.
            int target = Zones.Count;
            for (int i = 0; i < Zones.Count; i++)
            {
                if (ZoneList.ItemContainerGenerator.ContainerFromIndex(i) is ListBoxItem row && e.GetPosition(row).Y < row.ActualHeight / 2)
                {
                    target = i;
                    break;
                }
            }
            await MoveAsync(item, target);
        }

        private async void ZoneList_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (Keyboard.Modifiers != ModifierKeys.Alt || key is not (Key.Up or Key.Down) || ZoneList.SelectedItem is not ZoneItem item)
                return;
            e.Handled = true;
            int index = Zones.IndexOf(item);
            await MoveAsync(item, key == Key.Up ? index - 1 : index + 2);
        }

        /// <summary>
        /// Moves a zone to before the row that is now at the given place.
        /// </summary>
        private async Task MoveAsync(ZoneItem item, int before)
        {
            int from = Zones.IndexOf(item);
            int to = before > from ? before - 1 : before;
            if (from < 0 || to < 0 || to >= Zones.Count || to == from)
                return;

            Zones.Move(from, to);
            ZoneList.SelectedItem = item;
            await console.SetZoneOrderAsync(Zones.Select(zone => zone.ZoneName));
        }
    }
}
