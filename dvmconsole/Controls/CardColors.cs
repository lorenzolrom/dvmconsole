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

using System.Windows.Media;

namespace dvmconsole.Controls
{
    /// <summary>
    /// The text and icon colors of resource cards, and of the system and web stream tiles beside them, by what they are
    /// for. They are the same in light and dark mode and on every card size: a layout picks the name, never a color of its
    /// own. The Mac console's are in UI/CardColors.swift, under the same names. Card backgrounds are the gradients in
    /// <see cref="ChannelBox"/>.
    /// </summary>
    public static class CardColors
    {
        /*
        ** Text
        */

        public static Brush NameText { get; } = Brushes.White;
        /// <summary>
        /// The last ID and the system, and a tile's status.
        /// </summary>
        public static Brush IdText { get; } = Brushes.Gold;
        public static Brush InactiveText { get; } = Brushes.Orange;
        public static Brush EmergencyText { get; } = Brushes.White;
        public static Brush TarTag { get; } = Create(0xFF, 0xD7, 0xB2, 0xFF);
        public static Brush FneTag { get; } = Create(0xFF, 0xFF, 0x5A, 0x5A);
        public static Brush ModeTag { get; } = Create(0xD9, 0xFF, 0xFF, 0xFF);

        /*
        ** Icons beside the name
        */

        public static Brush Speaker { get; } = Brushes.White;
        public static Brush Lock { get; } = Brushes.Yellow;
        /// <summary>
        /// An encrypted call that can't be heard.
        /// </summary>
        public static Brush LockMuted { get; } = Brushes.White;
        public static Brush KeyLoaded { get; } = Create(0xFF, 0x5C, 0xF0, 0x8A);
        public static Brush KeyMissing { get; } = Create(0xFF, 0xFF, 0x5A, 0x5A);
        /// <summary>
        /// The card transmits clear, so its key is not in use.
        /// </summary>
        public static Brush KeyIdle { get; } = Brushes.White;

        /*
        ** Methods
        */

        private static Brush Create(byte a, byte r, byte g, byte b)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }
    } // public static class CardColors
} // namespace dvmconsole.Controls
