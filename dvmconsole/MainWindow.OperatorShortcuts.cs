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

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace dvmconsole
{
    public partial class MainWindow
    {
        /// <summary>
        /// Handles the console's own shortcuts. The PTT keys are separate and work from any application.
        /// </summary>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            // Drawing a region and picking a PTT resource use Esc themselves and have already handled it.
            if (!e.Handled && !editingPttKeybinds && !isShuttingDown && !isReloadingResources)
                e.Handled = RunShortcut(e.Key, Keyboard.Modifiers, e.IsRepeat);
        }

        private bool RunShortcut(Key key, ModifierKeys modifiers, bool isRepeat)
        {
            // Also with Shift or another modifier, which may be the PTT key being held.
            if (key == Key.Escape)
            {
                ReleaseAllPtt(keepHeldInputs: true);
                return true;
            }
            // A Ctrl key that is transmitting is not a shortcut modifier.
            if (modifiers.HasFlag(ModifierKeys.Control) &&
                (IsHoldingPtt(System.Windows.Forms.Keys.LControlKey) || IsHoldingPtt(System.Windows.Forms.Keys.RControlKey)))
                return false;
            if (modifiers == ModifierKeys.None && key == Key.F1)
                return isRepeat || Run(true, Documentation_Click);
            if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
                return key switch
                {
                    Key.A => isRepeat || Run(menuSelectAll.IsEnabled, SelectAllOnTab_Click),
                    Key.D => isRepeat || Run(menuDeselectAll.IsEnabled, DeselectAllOnTab_Click),
                    Key.K => isRepeat || Run(true, (_, _) => menuToggleLockWidgets.IsChecked = !menuToggleLockWidgets.IsChecked),
                    Key.P => isRepeat || Run(menuPageSubscriber.IsEnabled, PageRID_Click),
                    Key.Y => isRepeat || Run(true, TarViewer_Click),
                    _ => false
                };
            if (modifiers != ModifierKeys.Control)
                return false;

            int tab = key is >= Key.D1 and <= Key.D9 ? key - Key.D1 : key is >= Key.NumPad1 and <= Key.NumPad9 ? key - Key.NumPad1 : -1;
            if (tab >= 0)
                return SelectVisibleTab(tab);

            return key switch
            {
                Key.R => isRepeat || Run(menuReloadCodeplug.IsEnabled, ReloadCodeplug_Click),
                Key.G => isRepeat || Run(btnPatchGroups.IsEnabled, PatchGroups_Click),
                Key.Y => isRepeat || Run(btnCallHistory.IsEnabled, CallHist_Click),
                Key.T => isRepeat || Run(btnToneboard.IsEnabled, Toneboard_Click),
                Key.L => isRepeat || Run(true, DebugLogs_Click),
                _ => false
            };
        }

        private bool Run(bool enabled, RoutedEventHandler action)
        {
            if (enabled)
                action(this, new RoutedEventArgs());
            return true;
        }

        private bool SelectVisibleTab(int index)
        {
            TabItem tab = GetZoneTabs().ElementAtOrDefault(index);
            if (tab == null)
                return false;
            resourceTabs.SelectedItem = tab;
            return true;
        }

        private void ReleaseAllPtt_Click(object sender, RoutedEventArgs e) => ReleaseAllPtt(keepHeldInputs: true);

        /// <summary>
        /// Ends every transmission the operator started by PTT, including group PTT. Patches keep forwarding and
        /// tones keep playing.
        /// </summary>
        /// <param name="keepHeldInputs">A key or switch still held down has to be released before it transmits again, and a
        /// switch that mutes receive audio goes on doing so.</param>
        private void ReleaseAllPtt(bool keepHeldInputs)
        {
            ReleaseAllOperatorPttInputs(keepHeldInputs);
            StopAllPatchPttTargets();
            patchGroupsWindow?.ReleaseAllPtt();
        }

        /// <summary>
        /// For Esc in the other windows, which closes them unless there is PTT to release.
        /// </summary>
        /// <returns>False when nothing was keyed.</returns>
        internal bool ReleasePttIfKeyed()
        {
            bool isKeyed = globalPttState || patchGroupsWindow?.IsAnyPttActive == true || GetPttResourceCards().Any(card => card.PttState);
            lock (patchPttSync)
                isKeyed |= activePatchPttTargets.Count > 0;
            if (isKeyed)
                ReleaseAllPtt(keepHeldInputs: true);
            return isKeyed;
        }

        /// <summary>
        /// Gets the single codeplug file being dragged, or null when the drag is something else.
        /// </summary>
        private static string GetDraggedCodeplug(DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } files)
                return null;
            return Path.GetExtension(files[0]).ToLowerInvariant() is ".yml" or ".yaml" or ".json" or ".zip" ? files[0] : null;
        }

        private void Codeplug_PreviewDragOver(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop))
                return;
            e.Effects = GetDraggedCodeplug(e) != null && !isReloadingResources ? DragDropEffects.Copy : DragDropEffects.None;
            emptyConsoleOutline.Opacity = e.Effects == DragDropEffects.None ? 0.4 : 1;
            e.Handled = true;
        }

        private void Codeplug_DragLeave(object sender, DragEventArgs e) => emptyConsoleOutline.Opacity = 0.4;

        private void Codeplug_Drop(object sender, DragEventArgs e)
        {
            string file = GetDraggedCodeplug(e);
            emptyConsoleOutline.Opacity = 0.4;
            if (file == null || isReloadingResources || isShuttingDown)
                return;
            e.Handled = true;
            // Explorer waits for the drop to return, so ask afterwards.
            Dispatcher.BeginInvoke(new Action(async () =>
            {
                Activate();
                await OpenCodeplugFileAsync(file);
            }));
        }
    }
}
