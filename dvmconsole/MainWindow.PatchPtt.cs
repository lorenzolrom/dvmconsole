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

using dvmconsole.Controls;

namespace dvmconsole
{
    /// <summary>
    /// Implements PTT Follows Patch: a resource's PTT also transmits wherever its patches would forward a call heard on it.
    /// </summary>
    public partial class MainWindow
    {
        private const string TG_IN_USE_MESSAGE = "This talkgroup is already transmitting from its card on another tab.";

        /// <summary>
        /// Cards whose PTT another card of the same resource is transmitting for.
        /// </summary>
        private HashSet<ChannelBox> sharedPttCards = new();
        private bool patchPttRefreshQueued;
        private System.Windows.FrameworkElement globalPatchPttIcon;

        /// <summary>
        /// Keys a card for an operator input. With PTT Follows Patch on, the input also holds the cards this one's patches
        /// forward to, and joins a transmission already running on the same resource's card on another tab.
        /// </summary>
        /// <param name="card">The card the operator pressed.</param>
        /// <param name="input">The mouse, key, Global PTT or GPIO input that was pressed.</param>
        /// <returns>True when the press holds something, even if the card itself could not transmit.</returns>
        private bool PressPtt(ChannelBox card, object input)
        {
            if (!settingsManager.PttFollowsPatch)
                return card.SetPttInput(input, true);
            if (card.IsLocalPlayback || card.IsRxOnly || !card.IsSelected)
                return false;

            ILookup<string, ChannelBox> cards = GetCardsByResource();
            HoldPtt(card, card, input, cards);
            // Nothing can transmit in these cases, and one refusal is enough.
            if (!App.NoAudio && !IsPatchEditModeActive())
            {
                foreach (ChannelBox member in GetPatchPttTargets(card, cards).Select(target => target.Card)
                    .Where(IsGroupTransmitAllowed).Distinct().ToList())
                {
                    // One member's failure must not leave the others keyed without an owner.
                    try { HoldPtt(member, card, input, cards); }
                    catch (Exception ex) { Log.WriteWarning($"PTT could not include patch member {member.ChannelName}: {ex.Message}"); }
                }
            }
            RefreshSharedPttCards();
            return IsPressHolding(card, input);
        }

        /// <summary>
        /// Holds one card for a press. A talkgroup has one transmission, so its card on another tab is joined when that one
        /// is already on the air and sends the same thing.
        /// </summary>
        private void HoldPtt(ChannelBox card, ChannelBox pressed, object input, ILookup<string, ChannelBox> cards)
        {
            ChannelBox sender = card;
            if (!card.PttState)
            {
                List<ChannelBox> onAir = cards[BuildPatchTargetKey(card.ResourceSystemName, card.DstId)]
                    .Where(other => other != card && IsSameResource(other, card) && (other.PttState || other.TxStreamId != 0)).ToList();
                if (onAir.Count > 0)
                {
                    sender = onAir.FirstOrDefault(other => other.PttState && SharesTransmission(other, card));
                    if (sender == null)
                    {
                        RefuseTransmit("TG IN USE", TG_IN_USE_MESSAGE, card);
                        return;
                    }
                }
            }
            sender.SetPttInput(sender == pressed ? input : new ChannelBox.PttForCard(pressed, input), true);
        }

        /// <summary>
        /// Releases an operator input. A press that keyed several cards ends as a whole, from whichever of them it is released.
        /// The same resource's card on another tab keeps its own press: a shared transmission ends when both let go.
        /// </summary>
        private void ReleasePtt(ChannelBox card, object input)
        {
            bool isPressed = IsPressHolding(card, input);
            var pressed = new HashSet<ChannelBox>(card.GetPttSources(input)
                .Where(source => !isPressed || !IsSameResource(source, card))) { card };
            foreach (ChannelBox held in GetPttResourceCards().Append(card).Distinct().ToList())
                foreach (ChannelBox source in pressed)
                    held.SetPttInput(held == source ? input : new ChannelBox.PttForCard(source, input), false);
            RefreshSharedPttCards();
        }

        /// <summary>
        /// Whether an input holds this card, or holds others through it. In toggle mode this is what a click ends; the card
        /// itself may not be transmitting.
        /// </summary>
        private bool IsPttHeld(ChannelBox card, object input) =>
            card.GetPttSources(input).Count > 0 || IsPressHolding(card, input);

        private bool IsPressHolding(ChannelBox card, object input) => card.HasPttInput(input) ||
            GetPttResourceCards().Any(other => other.HasPttInput(new ChannelBox.PttForCard(card, input)));

        private bool IsPressTransmitting(ChannelBox card, object input) => card.IsTransmittingFor(input) ||
            GetPttResourceCards().Any(other => other.IsTransmittingFor(new ChannelBox.PttForCard(card, input)));

        /// <summary>
        /// Releases cards held for another one.
        /// </summary>
        /// <param name="isGone">Receives the pressed card and the card held for it.</param>
        private void ReleasePttForCards(Func<ChannelBox, ChannelBox, bool> isGone)
        {
            bool released = false;
            foreach (ChannelBox card in GetPttResourceCards())
                foreach (ChannelBox.PttForCard hold in card.GetPttForCards().Where(hold => isGone(hold.Source, card)).ToList())
                    released |= card.SetPttInput(hold, false);
            if (!released)
                return;
            RefreshSharedPttCards();
            ForgetEndedPttPresses();
        }

        /// <summary>
        /// Unlatches the key and Global PTT presses that no longer hold anything, so the next press starts a call.
        /// </summary>
        private void ForgetEndedPttPresses()
        {
            foreach (int slot in keyboardPttTargets.Keys.ToArray())
            {
                keyboardPttTargets[slot].RemoveAll(card => !IsPressHolding(card, keyboardPttOwners[slot - 1]));
                if (keyboardPttTargets[slot].Count == 0)
                    keyboardPttTargets.Remove(slot);
            }
            if (globalMousePttTargets.RemoveAll(card => !IsPressHolding(card, globalMousePttOwner)) > 0 && globalMousePttTargets.Count == 0)
                globalPttState = false;
            RefreshGlobalPttIndicator();
        }

        /// <summary>
        /// Gets the cards this one's transmit state also covers: the same resource on another tab, pressed while this one
        /// was already on the air.
        /// </summary>
        private static List<ChannelBox> GetCardsSharingPtt(ChannelBox card) => card.GetPttForCards()
            .Select(hold => hold.Source).Where(source => IsSameResource(source, card)).Distinct().ToList();

        /// <summary>
        /// Gets the same resource's cards on other tabs that are transmitting. A talkgroup has one transmission, so nothing
        /// may start another on this card meanwhile.
        /// </summary>
        private IEnumerable<ChannelBox> GetTransmittingCopies(ChannelBox card) => GetPttResourceCards()
            .Where(other => other != card && (other.PttState || other.TxStreamId != 0) && IsSameResource(other, card));

        private void RefreshSharedPttCards()
        {
            List<ChannelBox> cards = GetPttResourceCards();
            sharedPttCards = cards.Where(card => card.IsOperatorTransmitting).SelectMany(GetCardsSharingPtt).ToHashSet();
            foreach (ChannelBox card in cards)
                card.TransmitsOnOtherCard = sharedPttCards.Contains(card);
        }

        /// <summary>
        /// Shows on each card what its PTT now covers, and releases held cards that the pressed card's patches no longer
        /// reach, or all of them with PTT Follows Patch off. Cards added to a patch join at the next press.
        /// </summary>
        private void RefreshPatchPtt()
        {
            ILookup<string, ChannelBox> cards = GetCardsByResource();
            var reach = new Dictionary<ChannelBox, HashSet<ChannelBox>>();
            foreach (ChannelBox card in GetPttResourceCards())
            {
                List<(string GroupName, ChannelBox Card)> targets = settingsManager.PttFollowsPatch ? GetPatchPttTargets(card, cards) : new();
                reach[card] = targets.SelectMany(target => cards[BuildPatchTargetKey(target.Card.ResourceSystemName, target.Card.DstId)]).ToHashSet();
                card.SetPatchPtt(targets.Where(target => target.Card.IsSelected).Select(target => target.GroupName).Distinct().ToList());
            }
            ReleasePttForCards((source, card) => !IsSameResource(source, card) &&
                !(reach.TryGetValue(source, out HashSet<ChannelBox> reached) && reached.Contains(card)));
            RefreshGlobalPttIcon();
        }

        /// <summary>
        /// Gives Global PTT the primary resource's PTT icon: the patch icon when a press would cover its patch.
        /// </summary>
        private void RefreshGlobalPttIcon()
        {
            IReadOnlyList<string> groups = ResolvePrimaryPttTargets().FirstOrDefault()?.PatchPttGroups ?? Array.Empty<string>();
            globalPatchPttIcon ??= ChannelBox.CreatePatchPttView(btnGlobalPtt, iconGlobalPtt.Width, iconGlobalPtt.Height);
            btnGlobalPtt.Content = groups.Count > 0 ? globalPatchPttIcon : iconGlobalPtt;
            btnGlobalPtt.ToolTip = groups.Count > 0 ? $"Push To Talk\nPatch PTT: {string.Join(", ", groups)}" : "Push To Talk";
        }

        /// <summary>
        /// Refreshes the PTT buttons once after a run of selection changes.
        /// </summary>
        private void QueuePatchPttRefresh()
        {
            if (patchPttRefreshQueued || isShuttingDown)
                return;
            patchPttRefreshQueued = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                patchPttRefreshQueued = false;
                if (!isShuttingDown)
                    RefreshPatchPtt();
            }));
        }

        private ILookup<string, ChannelBox> GetCardsByResource() => GetPttResourceCards().Where(card => !card.IsLocalPlayback)
            .ToLookup(card => BuildPatchTargetKey(card.ResourceSystemName, card.DstId));

        /// <summary>
        /// Gets the cards that the enabled patches would forward a call heard on this card to, each with its patch. Receive-only
        /// resources are left out.
        /// </summary>
        private List<(string GroupName, ChannelBox Card)> GetPatchPttTargets(ChannelBox card, ILookup<string, ChannelBox> cards)
        {
            if (card.IsLocalPlayback || card.IsRxOnly)
                return new();
            return patchManager.GetForwardTargets(card.ResourceSystemName, card.DstId)
                .Select(target => (target.GroupName, Card: ChoosePatchCard(cards[target.MemberKey])))
                .Where(target => target.Card != null && !target.Card.IsRxOnly).ToList();
        }

        private ChannelBox FindPatchCard(string systemName, string tgid) =>
            ChoosePatchCard(GetPttResourceCards().Where(card => ChannelMatchesResource(card, systemName, tgid)));

        /// <summary>
        /// Chooses the card a patch or group transmits on for a resource that has several: the first, or a selected one when
        /// the first is not. Selected ones that would transmit differently leave it to the first, which then sends nothing.
        /// </summary>
        /// <param name="copies">The resource's cards, in tab order.</param>
        private static ChannelBox ChoosePatchCard(IEnumerable<ChannelBox> copies)
        {
            List<ChannelBox> cards = copies.ToList();
            ChannelBox first = cards.FirstOrDefault();
            if (first == null || first.IsSelected || first.IsRxOnly)
                return first;
            List<ChannelBox> selected = cards.Where(card => IsGroupTransmitAllowed(card) && IsSameResource(card, first)).ToList();
            return selected.Count > 0 && selected.All(card => SharesTransmission(card, selected[0])) ? selected[0] : first;
        }

        /// <summary>
        /// Whether two cards are the same system, talkgroup, mode and DMR timeslot.
        /// </summary>
        private static bool IsSameResource(ChannelBox left, ChannelBox right)
        {
            Codeplug.Channel a = left.ConfiguredChannel, b = right.ConfiguredChannel;
            return a != null && b != null && BuildPatchTargetKey(a.System, a.Tgid) == BuildPatchTargetKey(b.System, b.Tgid) &&
                a.GetChannelMode() == b.GetChannelMode() &&
                (a.GetChannelMode() != Codeplug.ChannelMode.DMR || Math.Max(1, a.Slot) == Math.Max(1, b.Slot));
        }

        /// <summary>
        /// Whether one transmission serves both cards of a resource. Cards that differ in encryption never share, so a press
        /// cannot go out the other card's way.
        /// </summary>
        private static bool SharesTransmission(ChannelBox left, ChannelBox right)
        {
            Codeplug.Channel a = left.ConfiguredChannel, b = right.ConfiguredChannel;
            static string Text(string value) => (value ?? string.Empty).Trim();
            return !left.IsRxOnly && !right.IsRxOnly && left.IsTxEncrypted == right.IsTxEncrypted && a.Ran == b.Ran &&
                a.ScramblerCode == b.ScramblerCode && string.Equals(Text(a.Algo), Text(b.Algo), StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Text(a.KeyId), Text(b.KeyId), StringComparison.OrdinalIgnoreCase);
        }
    }
}
