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
using System.Windows.Media;
using System.Windows.Threading;

namespace dvmconsole.Controls
{
    /// <summary>
    /// A resource tab's canvas. It asks for the space its cards and region frames take up, so the tab scrolls to any of
    /// them that lie outside the window and fills the window otherwise.
    /// </summary>
    public class ResourceCanvas : Canvas
    {
        private const double EDGE_MARGIN = 16;
        private const double MIN_FIT_SCALE = 0.3;

        private Size contentSize;
        private ScrollViewer viewer;
        private bool fitToWindow;
        private bool isScaleQueued;

        /// <summary>
        /// Flag indicating the tab is scaled down so everything on it fits the window.
        /// </summary>
        public bool FitToWindow
        {
            get => fitToWindow;
            set
            {
                fitToWindow = value;
                UpdateScale();
            }
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ResourceCanvas"/> class.
        /// </summary>
        public ResourceCanvas()
        {
            Loaded += (_, _) =>
            {
                if (viewer != null)
                    viewer.SizeChanged -= Viewer_SizeChanged;
                viewer = Parent as ScrollViewer;
                if (viewer != null)
                    viewer.SizeChanged += Viewer_SizeChanged;
                UpdateScale();
            };
            Unloaded += (_, _) =>
            {
                if (viewer != null)
                    viewer.SizeChanged -= Viewer_SizeChanged;
                viewer = null;
            };
        }

        private void Viewer_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateScale();

        private void UpdateScale()
        {
            isScaleQueued = false;
            double scale = 1;
            if (fitToWindow && viewer?.ActualWidth > 0 && viewer.ActualHeight > 0 && contentSize.Width > 0 && contentSize.Height > 0)
                scale = Math.Clamp(Math.Min(viewer.ActualWidth / contentSize.Width, viewer.ActualHeight / contentSize.Height), MIN_FIT_SCALE, 1);
            // Rounded down, so rounding never brings the scroll bars back.
            scale = Math.Floor(scale * 1000) / 1000;
            if ((LayoutTransform as ScaleTransform)?.ScaleX is double current ? current != scale : scale != 1)
                LayoutTransform = scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale);
        }

        /// <inheritdoc />
        protected override Size MeasureOverride(Size constraint)
        {
            base.MeasureOverride(constraint);
            Size size = GetContentSize();
            if (size != contentSize && fitToWindow && !isScaleQueued)
            {
                // The scale is a layout property of its own, so change it after this pass.
                isScaleQueued = true;
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(UpdateScale));
            }
            return contentSize = size;
        }

        /// <inheritdoc />
        protected override Size ArrangeOverride(Size arrangeSize)
        {
            // Moving a card only rearranges its canvas, so ask to be measured again when the content has grown or shrunk.
            if (GetContentSize() != contentSize)
                InvalidateMeasure();

            return base.ArrangeOverride(arrangeSize);
        }

        private Size GetContentSize()
        {
            double width = 0, height = 0;

            foreach (UIElement child in InternalChildren)
            {
                // Selection and region drawing overlays take their size from the canvas.
                if (child is not (UserControl or RegionFrameView) || child.Visibility == Visibility.Collapsed)
                    continue;

                double left = GetLeft(child), top = GetTop(child);
                width = Math.Max(width, (double.IsNaN(left) ? 0 : left) + child.DesiredSize.Width + EDGE_MARGIN);
                height = Math.Max(height, (double.IsNaN(top) ? 0 : top) + child.DesiredSize.Height + EDGE_MARGIN);
            }

            return new Size(width, height);
        }
    } // public class ResourceCanvas : Canvas
} // namespace dvmconsole.Controls
