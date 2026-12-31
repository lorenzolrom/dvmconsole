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
using System.Windows.Media;

namespace dvmconsole
{
    public partial class RegionFrameWindow : Window
    {
        private static readonly Dictionary<string, Brush> Palette = new()
        {
            ["SkyBlue"] = Brushes.SkyBlue,
            ["Turquoise"] = Brushes.Turquoise,
            ["LightGreen"] = Brushes.LightGreen,
            ["Gold"] = Brushes.Gold,
            ["Orange"] = Brushes.Orange,
            ["Salmon"] = Brushes.Salmon,
            ["Plum"] = Brushes.Plum,
            ["White"] = Brushes.White
        };

        internal static Brush GetBrush(string color) => Palette.GetValueOrDefault(color ?? "") ?? Brushes.SkyBlue;

        /// <summary>
        /// Initializes a new instance of the <see cref="RegionFrameWindow"/> class.
        /// </summary>
        /// <param name="frame">The region to name and color.</param>
        /// <param name="save">Saves the region with its new name and color. Returns why it can't.</param>
        public RegionFrameWindow(SettingsManager.RegionFrame frame, Func<string> save)
        {
            InitializeComponent();
            NameBox.Text = frame.Label;
            ColorBox.ItemsSource = Palette;
            ColorBox.SelectedValuePath = "Key";
            ColorBox.SelectedValue = Palette.ContainsKey(frame.Color ?? "") ? frame.Color : "SkyBlue";
            Buttons.Edit(() => new { Name = NameBox.Text.Trim(), Color = ColorBox.SelectedValue }, () =>
            {
                if (string.IsNullOrWhiteSpace(NameBox.Text))
                    return "Enter a region name.";
                (string label, string color) = (frame.Label, frame.Color);
                (frame.Label, frame.Color) = (NameBox.Text.Trim(), (string)ColorBox.SelectedValue);
                string problem = save();
                if (problem != null)
                    (frame.Label, frame.Color) = (label, color);
                return problem;
            });
            Loaded += (_, _) =>
            {
                NameBox.Focus();
                NameBox.SelectAll();
            };
        }
    }
}
