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

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

using dvmconsole.Controls;
using RegionFrame = dvmconsole.SettingsManager.RegionFrame;

namespace dvmconsole
{
    public partial class MainWindow
    {
        private Canvas regionDrawingLayer;
        private bool editingRegionLabel;

        private void RestoreRegionFrames()
        {
            foreach (var (tab, canvas) in tabCanvases)
                RestoreRegionFrames(tab, canvas);
        }

        private void RestoreRegionFrames(TabItem tab, Canvas canvas)
        {
            string name = NormalizeZoneName(GetTabDisplayName(tab));
            if (settingsManager.RegionFrames.TryGetValue(name, out var frames))
            {
                foreach (RegionFrame frame in frames)
                    AddRegionView(canvas, name, frame);
            }
        }

        private void RegionCanvas_RightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (settingsManager.LockWidgets || isReloadingResources || sender is not Canvas canvas ||
                e.OriginalSource != canvas || resourceTabs.SelectedItem is not TabItem tab ||
                !tabCanvases.TryGetValue(tab, out var active) || active != canvas)
                return;

            string name = NormalizeZoneName(GetTabDisplayName(tab));
            var menu = new ContextMenu { PlacementTarget = canvas };
            var draw = new MenuItem { Header = "Draw Region" };
            draw.Click += (_, _) => BeginRegionDrawing(canvas, name);
            menu.Items.Add(draw);
            menu.IsOpen = true;
            e.Handled = true;
        }

        // A temporary input layer keeps drawing separate from both marquee selection and card clicks.
        private void BeginRegionDrawing(Canvas canvas, string name)
        {
            if (settingsManager.LockWidgets || isReloadingResources || canvas != GetActiveCanvas())
                return;

            CancelRegionDrawing();
            var layer = new Canvas
            {
                Width = canvas.ActualWidth,
                Height = canvas.ActualHeight,
                Background = Brushes.Transparent,
                Cursor = Cursors.Cross
            };
            var outline = new System.Windows.Shapes.Rectangle
            {
                Stroke = Brushes.SkyBlue,
                StrokeThickness = 2,
                RadiusX = 10,
                RadiusY = 10,
                IsHitTestVisible = false
            };
            Point start = default;
            Point Snap(Point point) => new Point(
                Math.Clamp(SnapToLayoutGrid(point.X), 0, layer.Width),
                Math.Clamp(SnapToLayoutGrid(point.Y), 0, layer.Height));

            layer.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                start = Snap(e.GetPosition(layer));
                if (!layer.CaptureMouse())
                    CancelRegionDrawing();
            };
            layer.MouseMove += (_, e) =>
            {
                if (!layer.IsMouseCaptured)
                    return;
                Rect rect = new Rect(start, Snap(e.GetPosition(layer)));
                Canvas.SetLeft(outline, rect.Left);
                Canvas.SetTop(outline, rect.Top + 9);
                outline.Width = rect.Width;
                outline.Height = Math.Max(0, rect.Height - 9);
            };
            layer.MouseLeftButtonUp += (_, e) =>
            {
                if (!layer.IsMouseCaptured)
                    return;
                e.Handled = true;
                Rect rect = new Rect(start, Snap(e.GetPosition(layer)));
                CancelRegionDrawing();
                if (rect.Width < RegionFrame.MinimumWidth || rect.Height < RegionFrame.MinimumHeight)
                    return;

                var frame = new RegionFrame { X = rect.Left, Y = rect.Top, Width = rect.Width, Height = rect.Height };
                RegionFrameView added = null;
                EditRegionLabel(canvas, frame, () =>
                {
                    // Save keeps the window open, so it can come again for the region it added.
                    if (added != null)
                    {
                        added.UpdateCaption();
                        return;
                    }
                    if (!settingsManager.RegionFrames.TryGetValue(name, out var frames))
                        settingsManager.RegionFrames[name] = frames = new();
                    frames.Add(frame);
                    added = AddRegionView(canvas, name, frame);
                });
            };
            layer.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                CancelRegionDrawing();
            };
            layer.LostMouseCapture += (_, _) => CancelRegionDrawing();
            PreviewKeyDown += RegionDrawing_KeyDown;
            regionDrawingLayer = layer;
            Canvas.SetZIndex(layer, int.MaxValue);
            layer.Children.Add(outline);
            canvas.Children.Add(layer);
        }

        private void RegionDrawing_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                CancelRegionDrawing();
                e.Handled = true;
            }
        }

        private void CancelRegionDrawing()
        {
            if (regionDrawingLayer == null)
                return;
            Canvas layer = regionDrawingLayer;
            regionDrawingLayer = null;
            PreviewKeyDown -= RegionDrawing_KeyDown;
            layer.ReleaseMouseCapture();
            (layer.Parent as Canvas)?.Children.Remove(layer);
        }

        /// <summary>
        /// Shows the window for a region's name and color.
        /// </summary>
        /// <param name="saved">Shows on the tab what Save put into the frame.</param>
        private void EditRegionLabel(Canvas canvas, RegionFrame frame, Action saved)
        {
            if (settingsManager.LockWidgets || canvas != GetActiveCanvas())
                return;
            editingRegionLabel = true;
            try
            {
                new RegionFrameWindow(frame, () =>
                {
                    if (canvas != GetActiveCanvas() || settingsManager.LockWidgets)
                        return "Not saved. The tab is no longer shown, or its widgets are locked.";
                    saved();
                    settingsManager.SaveSettings();
                    return null;
                }) { Owner = this }.ShowDialog();
            }
            finally
            {
                editingRegionLabel = false;
            }
        }

        private RegionFrameView AddRegionView(Canvas canvas, string name, RegionFrame frame)
        {
            var view = new RegionFrameView(frame, settingsManager.SaveSettings);
            view.MoveHandle.DragStarted += (_, _) => ClearLayoutSelection();
            view.ResizeHandle.DragStarted += (_, _) => ClearLayoutSelection();
            var edit = new MenuItem { Header = "Edit Region..." };
            edit.Click += (_, _) => EditRegionLabel(canvas, frame, view.UpdateCaption);
            var delete = new MenuItem { Header = "Delete Region" };
            delete.Click += (_, _) =>
            {
                if (settingsManager.LockWidgets || !ConfirmWindow.Ask(this, $"Delete region '{frame.Label}'?", "The resources inside it stay.", "Delete") ||
                    !settingsManager.RegionFrames.TryGetValue(name, out var frames))
                    return;
                if (layoutSelectedElements.Contains(view))
                    ClearLayoutSelection();
                frames.Remove(frame);
                if (frames.Count == 0)
                    settingsManager.RegionFrames.Remove(name);
                canvas.Children.Remove(view);
                settingsManager.SaveSettings();
            };
            view.ContextMenu = new ContextMenu { Items = { edit, delete } };
            view.SetLocked(settingsManager.LockWidgets);
            canvas.Children.Add(view);
            return view;
        }
    }
}
