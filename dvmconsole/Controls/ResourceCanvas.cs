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

namespace dvmconsole.Controls
{
    /// <summary>
    /// A resource tab's canvas. It asks for the space its cards and region frames take up, so the tab scrolls to any of
    /// them that lie outside the window and fills the window otherwise.
    /// </summary>
    public class ResourceCanvas : Canvas
    {
        private const double EDGE_MARGIN = 16;

        private Size contentSize;

        /// <inheritdoc />
        protected override Size MeasureOverride(Size constraint)
        {
            base.MeasureOverride(constraint);
            return contentSize = GetContentSize();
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
