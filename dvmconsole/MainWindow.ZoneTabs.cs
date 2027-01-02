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
using dvmconsole.Controls;

namespace dvmconsole
{
    /// <summary>
    /// Hides, shows and reorders tabs in place. Only the cards of a tab that comes or goes are touched: FNE connections,
    /// calls and transmissions on other tabs carry on.
    /// </summary>
    public partial class MainWindow
    {
        private Task zoneTabTask = Task.CompletedTask;

        /// <summary>
        /// Hides a zone's tab or shows it again. The last visible tab is never hidden.
        /// </summary>
        internal async Task SetZoneHiddenAsync(string zoneName, bool hide)
        {
            List<string> hidden = settingsManager.GetHiddenResourceZones();
            hidden.RemoveAll(name => string.Equals(NormalizeZoneName(name), NormalizeZoneName(zoneName), StringComparison.OrdinalIgnoreCase));
            if (hide)
            {
                if (GetZoneVisibility().Count(zone => zone.Visible) <= 1)
                    return;
                hidden.Add(zoneName);
            }

            settingsManager.SaveHiddenResourceZones(hidden);
            await UpdateZoneTabsAsync();
            if (!hide)
                SelectResourceTabByName(zoneName);
        }

        private Task ShowAllZonesAsync()
        {
            settingsManager.SaveHiddenResourceZones(Array.Empty<string>());
            return UpdateZoneTabsAsync();
        }

        /// <summary>
        /// Saves the tab order and applies it. An empty list returns to the codeplug's order.
        /// </summary>
        internal Task SetZoneOrderAsync(IEnumerable<string> zoneNames)
        {
            settingsManager.SaveResourceZoneOrder(zoneNames);
            return UpdateZoneTabsAsync();
        }

        /// <summary>
        /// Brings the tabs in line with the saved hidden zones and order, one change after another. A codeplug reload in
        /// progress reads the same settings, so it needs nothing from here.
        /// </summary>
        private Task UpdateZoneTabsAsync() => zoneTabTask = UpdateZoneTabsCoreAsync(zoneTabTask);

        private async Task UpdateZoneTabsCoreAsync(Task previous)
        {
            await previous;
            if (isShuttingDown || isReloadingResources || Codeplug?.Zones == null || GetZoneTabs().Count == 0)
                return;

            try
            {
                HashSet<string> hidden = GetHiddenResourceZoneSet();
                List<TabItem> leaving = GetZoneTabs().Where(tab => hidden.Contains(NormalizeZoneName(GetTabDisplayName(tab)))).ToList();
                if (leaving.Count > 0)
                {
                    PruneHiddenZoneSelectedResourceState(hidden);
                    // Patches let go of the hidden cards before those stop.
                    ApplyVisibleGroupMembers();
                    await StopTabCardsAsync(leaving);
                    if (isShuttingDown || isReloadingResources)
                        return;
                }

                TabItem selected = resourceTabs.SelectedItem as TabItem;
                bool onHiddenZones = IsHiddenZonesOverflowTab(selected);
                List<TabItem> added = AddMissingZoneTabs(hidden);
                ArrangeZoneTabs(leaving);
                foreach (TabItem tab in leaving)
                    RemoveZoneTab(tab);
                RebuildHiddenZonesTab(hidden);
                if (onHiddenZones)
                    selected = resourceTabs.Items.OfType<TabItem>().FirstOrDefault(IsHiddenZonesOverflowTab);
                resourceTabs.SelectedItem = selected != null && resourceTabs.Items.Contains(selected) ? selected : resourceTabs.Items[0];

                if (leaving.Count > 0 || added.Count > 0)
                {
                    ApplyVisibleGroupMembers();
                    SynchronizeActivePatchReceiveStreams();
                    RefreshAllChannelConnectionVisuals();
                    RefreshTalkgroupAvailability();
                    RefreshPttKeyLabels();
                    ShowEmergencies(emergencyLit);
                    ApplyCurrentBackgroundToAllTabs();
                }
                RefreshAlertToneWidgets();
                UpdateResourceTabWidths();
                ApplyFitTabToWindow();
                tabManagerWindow?.Reload();
            }
            catch (Exception ex)
            {
                Log.WriteError($"Unable to update the tabs: {ex.Message}");
                Log.StackTrace(ex, false);
            }
        }

        /// <summary>
        /// Hiding or showing a tab changes which group members, and which one-way sources, are usable.
        /// </summary>
        private void ApplyVisibleGroupMembers()
        {
            patchManager.ApplyMemberships(FilterPatchMemberships(currentPatchMemberships, patchGroupEnabledStates), patchGroupModes);
            RefreshPatchPtt();
            PublishActiveGroups(publishImmediately: false, reason: "resource tabs changed");
            patchGroupsWindow.RefreshTheme();
            UpdatePatchMemberIndicators(FilterPatchMemberships(currentPatchMemberships), patchGroupEnabledStates);
            UpdateMultiSelectIndicators(FilterMultiSelectMemberships(currentPatchMemberships));
            UpdateTarIndicators();
        }

        /// <summary>
        /// Deselects and stops the cards and web streams of tabs about to go, and waits for their calls to end.
        /// </summary>
        private async Task StopTabCardsAsync(List<TabItem> tabs)
        {
            List<UIElement> elements = tabs.Where(tabCanvases.ContainsKey).SelectMany(tab => tabCanvases[tab].Children.Cast<UIElement>()).ToList();
            List<ChannelBox> cards = elements.OfType<ChannelBox>().Where(card => !card.IsLocalPlayback).ToList();
            List<Task> ending = elements.OfType<WebStreamChip>().Select(stream => stream.StopAsync()).ToList();
            lock (toneTransmitSync)
            {
                foreach (ChannelBox card in cards)
                {
                    if (activeToneTransmitCancels.TryGetValue(GetToneTransmitKey(card), out CancellationTokenSource tone) &&
                        toneTransmitCards.GetValueOrDefault(tone) == card &&
                        toneTransmitCompletions.TryGetValue(tone, out TaskCompletionSource completion))
                        ending.Add(completion.Task);
                }
            }

            foreach (ChannelBox card in cards)
            {
                card.CanStartPtt = _ => false;
                TryResourceCleanup(card.ReleaseAllPttInputs);
                TryResourceCleanup(() => StopTonePlaybackForChannel(card, sendFallbackEndSignal: card.PageState || card.HoldState, ownToneOnly: true));
                TryResourceCleanup(() => selectedChannelsManager.RemoveSelectedChannel(card));
            }
            await Task.WhenAll(ending);
            foreach (ChannelBox card in cards)
                StopCard(card);
            await WaitForCardsToEndAsync(cards);
        }

        /// <summary>
        /// Builds the tabs and cards of visible zones that have no tab yet. Cards come back deselected.
        /// </summary>
        private List<TabItem> AddMissingZoneTabs(HashSet<string> hidden)
        {
            HashSet<string> shown = GetZoneTabs().Select(tab => NormalizeZoneName(GetTabDisplayName(tab))).ToHashSet(StringComparer.OrdinalIgnoreCase);
            List<TabItem> added = new List<TabItem>();
            foreach (IGrouping<string, Codeplug.Zone> zones in Codeplug.Zones.Where(zone => !string.IsNullOrWhiteSpace(zone?.Name))
                .GroupBy(zone => NormalizeZoneName(zone.Name), StringComparer.OrdinalIgnoreCase))
            {
                if (hidden.Contains(zones.Key) || shown.Contains(zones.Key))
                    continue;

                Codeplug.Zone first = zones.First();
                TabItem tab = CreateNewTab(first.Name, first.TabColor, first.TabTextColor);
                added.Add(tab);
                RestoreRegionFrames(tab, tabCanvases[tab]);
                if (!settingsManager.ShowChannels)
                    continue;

                Dictionary<TabItem, Point> offsets = new Dictionary<TabItem, Point>();
                Dictionary<TabItem, double> rowHeights = new Dictionary<TabItem, double>();
                foreach (Codeplug.Zone zone in zones)
                    AddZoneWidgets(zone, tab, offsets, rowHeights);
            }
            return added;
        }

        /// <summary>
        /// Puts the tabs in the operator's order, with the playback and system cards on the first one.
        /// </summary>
        private void ArrangeZoneTabs(List<TabItem> leaving)
        {
            object selected = resourceTabs.SelectedItem;
            List<string> order = GetZoneVisibility().Where(zone => zone.Visible).Select(zone => zone.Name).ToList();
            List<TabItem> ordered = GetZoneTabs().Except(leaving).OrderBy(tab =>
            {
                int index = order.FindIndex(name => string.Equals(name, GetTabDisplayName(tab), StringComparison.OrdinalIgnoreCase));
                return index < 0 ? int.MaxValue : index;
            }).ToList();
            if (ordered.Count == 0)
                return;

            for (int i = 0; i < ordered.Count; i++)
            {
                if (ReferenceEquals(resourceTabs.Items[i], ordered[i]))
                    continue;
                resourceTabs.Items.Remove(ordered[i]);
                resourceTabs.Items.Insert(i, ordered[i]);
            }
            if (selected != null)
                resourceTabs.SelectedItem = selected;

            Canvas firstCanvas = tabCanvases[ordered[0]];
            foreach (Canvas canvas in tabCanvases.Values.Where(canvas => canvas != firstCanvas).ToList())
            {
                foreach (UIElement shared in canvas.Children.Cast<UIElement>()
                    .Where(element => element is SystemStatusBox || element == playbackChannelBox).ToList())
                {
                    canvas.Children.Remove(shared);
                    firstCanvas.Children.Add(shared);
                    elementToTabMap[shared] = ordered[0];
                }
            }
        }

        private void RemoveZoneTab(TabItem tab)
        {
            ClearLayoutSelection();
            if (tabCanvases.Remove(tab, out Canvas canvas))
            {
                foreach (UIElement element in canvas.Children.Cast<UIElement>().ToList())
                {
                    if (element is ChannelBox card)
                    {
                        DisposeCardCodecs(card);
                        systemStatuses.Remove(BuildReceiveStatusKey(card));
                        foreach (string key in receiveOutputOwners.Where(owner => ReferenceEquals(owner.Value, card)).Select(owner => owner.Key).ToList())
                            receiveOutputOwners.Remove(key);
                    }
                    else if (element is WebStreamChip stream)
                        TryResourceCleanup(stream.Dispose);
                    elementToTabMap.Remove(element);
                }
                canvas.Children.Clear();
            }
            tabScrollViewers.Remove(tab);
            tabHeaders.Remove(tab);
            tabTextColors.Remove(tab);
            resourceTabs.Items.Remove(tab);
        }

        /// <summary>
        /// Lists the hidden zones on the More tab, or drops that tab when none is hidden.
        /// </summary>
        private void RebuildHiddenZonesTab(HashSet<string> hidden)
        {
            foreach (TabItem overflow in resourceTabs.Items.OfType<TabItem>().Where(IsHiddenZonesOverflowTab).ToList())
                RemoveZoneTab(overflow);
            List<Codeplug.Zone> zones = settingsManager.OrderZones(Codeplug.Zones.Where(zone => !string.IsNullOrWhiteSpace(zone?.Name) && IsZoneHidden(zone, hidden)));
            if (zones.Count > 0)
                CreateHiddenZonesOverflowTab(zones);
        }
    }
}
