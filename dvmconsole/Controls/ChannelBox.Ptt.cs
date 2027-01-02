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

using System.Windows.Controls;
using System.Windows.Media;
using Path = System.Windows.Shapes.Path;

namespace dvmconsole.Controls
{
    public partial class ChannelBox
    {
        private readonly HashSet<object> pttInputs = new();
        // One mouse for every card, so a click can end a press that started on another card of the same patch.
        private static readonly object mousePttInput = new();
        private readonly object legacyPttInput = new();

        private static readonly Geometry PATCH_PTT_ICON = CreatePatchPttIcon();
        private static readonly Brush PTT_ICON_IDLE = new SolidColorBrush(Color.FromRgb(0x28, 0x2D, 0x37));   // the bolt's color
        private Image pttIcon;
        private Viewbox patchPttIcon;
        private Path patchPttPath;
        private List<string> patchPttGroups = new();
        private bool transmitsOnOtherCard;

        /// <summary>
        /// An input pressed on another card that this card transmits for: it is in that card's patch, or it is the same
        /// resource's card on another tab and was on the air first.
        /// </summary>
        internal sealed record PttForCard(ChannelBox Source, object Input);

        /// <summary>
        /// Keys this card for an input, with whatever else its PTT covers. Set by the main window.
        /// </summary>
        internal Action<object> PressPtt { get; set; }

        /// <summary>
        /// Ends an input's press, on every card it keyed. Set by the main window.
        /// </summary>
        internal Action<object> ReleasePtt { get; set; }

        /// <summary>
        /// Whether an input's press holds anything through this card. Set by the main window.
        /// </summary>
        internal Func<object, bool> IsPttHeld { get; set; }

        /// <summary>
        /// Whether PTT is held here while the same resource's card on another tab transmits for it.
        /// </summary>
        internal bool TransmitsOnOtherCard
        {
            get => transmitsOnOtherCard;
            set
            {
                if (transmitsOnOtherCard == value)
                    return;
                transmitsOnOtherCard = value;
                UpdatePTTColor();
            }
        }

        /// <summary>
        /// Whether this card's voice or tone is on the air from here or the other card. A transmission's encryption is fixed
        /// when it starts, so the secure/clear button must wait: it would show secure over clear voice.
        /// </summary>
        private bool IsEncryptionFixed => PttState || IsTransmitting || TransmitsOnOtherCard;

        /// <summary>
        /// Each input owns its request; the final release ends the call.
        /// </summary>
        internal bool SetPttInput(object source, bool active)
        {
            if (active)
            {
                if (pttInputs.Contains(source))
                    return PttState && !PttTimedOut;
                if (IsLocalPlayback || IsRxOnly || !IsSelected || (CanStartPtt != null && !CanStartPtt(this)))
                    return false;
                ApplyPttState(true);
                if (!PttState || PttTimedOut)
                    return false;
                pttInputs.Add(source);
                return true;
            }

            if (!pttInputs.Remove(source))
                return false;
            if (pttInputs.Count == 0)
                ApplyPttState(false);
            return true;
        }

        /// <summary>
        /// Whether the given input is holding PTT and the call has not timed out or been released.
        /// </summary>
        internal bool IsTransmittingFor(object source) => IsOperatorTransmitting && pttInputs.Contains(source);

        internal bool HasPttInput(object source) => pttInputs.Contains(source);

        /// <summary>
        /// Gets the presses on other cards that hold this one.
        /// </summary>
        internal List<PttForCard> GetPttForCards() => pttInputs.OfType<PttForCard>().ToList();

        /// <summary>
        /// Gets the cards the operator pressed with this input that hold this card, itself included.
        /// </summary>
        internal List<ChannelBox> GetPttSources(object source)
        {
            List<ChannelBox> sources = GetPttForCards().Where(hold => hold.Input == source).Select(hold => hold.Source).ToList();
            if (pttInputs.Contains(source))
                sources.Add(this);
            return sources;
        }

        private void SetMousePtt(bool active)
        {
            Action<object> apply = active ? PressPtt : ReleasePtt;
            if (apply != null)
                apply(mousePttInput);
            else
                SetPttInput(mousePttInput, active);
        }

        private bool IsMousePttHeld => IsPttHeld?.Invoke(mousePttInput) ?? pttInputs.Contains(mousePttInput);

        /// <summary>
        /// Gets the patches this card's PTT transmits on.
        /// </summary>
        internal IReadOnlyList<string> PatchPttGroups => patchPttGroups;

        /// <summary>
        /// Creates the patch icon for another button, in that button's foreground color.
        /// </summary>
        internal static System.Windows.FrameworkElement CreatePatchPttView(Button button, double width, double height)
        {
            Path path = new Path { Data = PATCH_PTT_ICON };
            path.SetBinding(Path.FillProperty, new System.Windows.Data.Binding(nameof(button.Foreground)) { Source = button });
            return new Viewbox
            {
                Width = width,
                Height = height,
                Child = new Canvas { Width = 32, Height = 32, Children = { path } },
                IsHitTestVisible = false
            };
        }

        /// <summary>
        /// Names the patches this card's PTT transmits on. With any, the button shows the patch icon instead of the bolt.
        /// </summary>
        internal void SetPatchPtt(List<string> groups)
        {
            if (groups.SequenceEqual(patchPttGroups))
                return;
            patchPttGroups = groups;
            pttIcon ??= (Image)PttButton.Content;
            patchPttPath ??= new Path { Data = PATCH_PTT_ICON };
            patchPttIcon ??= new Viewbox
            {
                Child = new Canvas { Width = 32, Height = 32, Children = { patchPttPath } },
                IsHitTestVisible = false
            };
            PttButton.Content = groups.Count > 0 ? patchPttIcon : pttIcon;
            UpdatePTTColor();
            UpdatePttKeyLabels();
        }

        /// <summary>
        /// Draws the Groups window's Patch PTT icon in one color: four corners around a center square, and the bolt over it.
        /// </summary>
        private static Geometry CreatePatchPttIcon()
        {
            static Pen Round(double width) => new(Brushes.Black, width)
                { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            Geometry corners = Geometry.Parse("M7.5,12 H4 V4 H12 V7.5 M20,7.5 V4 H28 V12 H24.5 M24.5,20 H28 V28 H20 V24.5 M12,24.5 V28 H4 V20 H7.5");
            Geometry patch = Geometry.Combine(corners.GetWidenedPathGeometry(Round(1.9)),
                new RectangleGeometry(new System.Windows.Rect(10, 10, 12, 12), 1, 1), GeometryCombineMode.Union, null);
            foreach ((double x, double y) in new (double, double)[] { (16, 5.3), (16, 26.7), (5.3, 16), (26.7, 16) })
                patch = Geometry.Combine(patch, new EllipseGeometry(new System.Windows.Point(x, y), 1.2, 1.2), GeometryCombineMode.Union, null);

            Geometry bolt = Geometry.Parse("M25,7 L16,19.5 H21.5 L19,30 L30,16 H24 L28,7 Z");
            Geometry gap = Geometry.Combine(bolt, bolt.GetWidenedPathGeometry(Round(3.2)), GeometryCombineMode.Union, null);
            Geometry icon = Geometry.Combine(Geometry.Combine(patch, gap, GeometryCombineMode.Exclude, null), bolt, GeometryCombineMode.Union, null);
            icon.Freeze();
            return icon;
        }

        /// <summary>
        /// Releases operator inputs immediately for deselection, reload, or shutdown.
        /// </summary>
        internal void ReleaseAllPttInputs()
        {
            pttInputs.Clear();
            CancelPendingPttRelease();
            if (!PttState)
                return;
            PttState = false;
            PTTButtonClicked?.Invoke(null, this);
        }
    }
}
