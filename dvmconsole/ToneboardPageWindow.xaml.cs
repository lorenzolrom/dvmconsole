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

namespace dvmconsole
{
    /// <summary>Choose one fixed resource or a set of radio IDs on one system.</summary>
    public partial class ToneboardPageWindow : Window
    {
        private record PresetChoice(string Name, string Id);
        private record TargetChoice(string Name, Codeplug.System System, Codeplug.Channel Channel);

        private readonly SettingsManager settings;
        private readonly List<TargetChoice> resources;
        private readonly List<TargetChoice> systems;
        private readonly Func<ToneboardPage, string> savePage;

        /// <param name="page">The page to edit; null for a new one.</param>
        /// <param name="savePage">Puts the page on the Toneboard, in place of what this window saved before. Returns why it can't.</param>
        internal ToneboardPageWindow(SettingsManager settings, IEnumerable<Codeplug.System> systems, IEnumerable<Codeplug.Channel> channels,
            IEnumerable<string> tabs, string selectedTab, ToneboardPage page, Func<ToneboardPage, string> savePage)
        {
            InitializeComponent();
            this.savePage = savePage;
            this.settings = settings;
            this.systems = systems.Select(s => new TargetChoice(s.Name, s, null)).OrderBy(s => s.Name).ToList();
            resources = channels.Select(c =>
            {
                var mode = c.GetChannelMode();
                string slot = mode == Codeplug.ChannelMode.DMR ? $" TS{Math.Max(1, c.Slot)}" : "";
                return new TargetChoice($"{c.Name} / {c.System} / TG {c.Tgid} / {mode}{slot}", null, c);
            }).OrderBy(c => c.Name).ToList();

            TabName.ItemsSource = tabs;
            TabName.Text = page?.TabName ?? selectedTab ?? "Pages";
            PageKind.ItemsSource = new[] { ToneboardPage.Qcii, ToneboardPage.Dtmf, ToneboardPage.Radio };
            PageKind.SelectionChanged += (_, _) => LoadChoices();
            PageKind.SelectedItem = page?.Kind ?? ToneboardPage.Qcii;
            if (page != null)
            {
                Title = "Edit Page";
                PageLabel.Text = page.DisplayName;
                RadioId.Text = page.Rid;
                Preset.SelectedValue = page.PresetId;
                Target.SelectedItem = page.Kind == ToneboardPage.Radio
                    ? this.systems.FirstOrDefault(s => ResourceIdentity.SystemMatches(page.SystemName, s.System.Name))
                    : resources.FirstOrDefault(c => page.Matches(c.Channel));
            }
            Buttons.Edit(() => new
            {
                Label = PageLabel.Text.Trim(),
                Tab = TabName.Text.Trim(),
                Kind = PageKind.SelectedItem,
                Preset = Preset.SelectedValue,
                Target = (Target.SelectedItem as TargetChoice)?.Name,
                RadioId = RadioId.Text.Trim()
            }, Save);
        }

        private void LoadChoices()
        {
            string kind = PageKind.SelectedItem as string;
            bool radio = kind == ToneboardPage.Radio;
            PresetPanel.Visibility = radio ? Visibility.Collapsed : Visibility.Visible;
            RadioPanel.Visibility = radio ? Visibility.Visible : Visibility.Collapsed;
            TargetLabel.Text = radio ? "System" : "Fixed resource";
            Target.ItemsSource = radio ? systems : resources;
            Target.SelectedIndex = -1;
            Preset.ItemsSource = kind switch
            {
                ToneboardPage.Qcii => settings.GetTonePresetConfigs().Select(p => new PresetChoice(p.DisplayName, p.Id)).ToList(),
                ToneboardPage.Dtmf => settings.GetDtmfPresetConfigs().Select(p => new PresetChoice(p.DisplayName, p.Id)).ToList(),
                _ => null
            };
            Preset.SelectedIndex = -1;
            Hint.Text = !radio && Preset.Items.Count == 0
                ? $"Save a preset under Tones > {kind} first."
                : radio ? "Example: 101, 102, 103. One click pages each radio once on the selected system."
                : "One click sends the current preset to this resource only. The resource must be enabled.";
        }

        private string Save()
        {
            string kind = PageKind.SelectedItem as string;
            var target = Target.SelectedItem as TargetChoice;
            var preset = Preset.SelectedItem as PresetChoice;
            var radio = kind == ToneboardPage.Radio;
            List<string> ids = null;
            string error = null;
            if (string.IsNullOrWhiteSpace(PageLabel.Text) || string.IsNullOrWhiteSpace(TabName.Text))
                error = "Enter a button label and tab name.";
            else if (!radio && preset == null)
                error = "Choose a saved preset.";
            else if (target == null)
                error = radio ? "Choose a system." : "Choose a fixed resource.";
            else if (radio)
                ToneboardPage.TryParseRadioIds(target.System, RadioId.Text, out ids, out error);

            if (error != null)
                return error;

            error = savePage(new ToneboardPage
            {
                TabName = TabName.Text.Trim(),
                DisplayName = PageLabel.Text.Trim(),
                Kind = kind,
                SystemName = radio ? target.System.Name : target.Channel.System,
                Rid = radio ? string.Join(", ", ids) : null,
                PresetId = preset?.Id,
                Tgid = target.Channel?.Tgid,
                Mode = target.Channel?.GetChannelMode(),
                Timeslot = target.Channel == null ? 0 : Math.Max(1, target.Channel.Slot)
            });
            if (error == null)
                Title = "Edit Page";
            return error;
        }
    }
}
