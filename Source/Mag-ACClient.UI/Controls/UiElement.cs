using System;
using System.Collections.Generic;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// One UI widget/region in the retail layout tree: resolves edge anchors, z-order (lower ZLevel = frontmost), media images, text, and mouse/drag/click events.
    /// </summary>
    public sealed partial class UiElement
    {
        public const uint StateNormal = 1u;
        public const uint StateHover = 2u;
        public const uint StatePressed = 3u;
        public const uint StateSelected = 6u;
        public const uint StateSelectedHover = 7u;
        public const uint StateSelectedPressed = 8u;
        public const uint StateTabUnselected = 0xBu;
        public const uint StateTabSelected = 0xCu;
        public const uint StateDisabled = 0xDu;
        public const uint DragbarElementType = 2u;
        public const uint MenuElementType = 6u;
        public const uint ResizeBarElementType = 9u;
        public const uint ScrollbarElementType = 11u;

        // Retail UIElement_ResizeBar border edge flags (0x2A Bottom, 0x2B Left, 0x2C Right, 0x2D Top).
        public const byte ResizeEdgeBottom = 1;
        public const byte ResizeEdgeRight = 2;
        public const byte ResizeEdgeLeft = 4;
        public const byte ResizeEdgeTop = 8;
        public const uint ItemListElementType = 0x10000031u;
        public const uint LayoutItemSlot = 0x21000037u;
        public const uint ItemSlotEmptyState = 0x1000001Cu;
        public const uint ItemSlotOccupiedState = 0x1000001Du;
        public const uint ItemSlotIconChildId = 0x1000033Bu;
        public const uint ItemSlotSelectedChildId = 0x10000342u;
        public const uint ItemSlotTextId = 0x10000344u;
        public const uint ItemSlotCapacityBarId = 0x10000347u;
        public const uint ItemSlotStructureBarId = 0x10000348u;
        public const uint ItemSlotGhostId = 0x10000349u;
        public const uint ItemSlotNumeralId = 0x1000034Au;
        public const uint ItemSlotOpenContainerId = 0x10000450u;
        public const uint ItemSlotDragAcceptId = 0x1000045Au;
        public const uint ItemSlotQuantityId = 0x100004F5u;
        public const uint ItemSlotStatusOverlay1Id = 0x10000437u;
        public const uint ItemSlotStatusOverlay2Id = 0x10000438u;
        public const uint ItemSlotCooldownFirstId = 0x1000054Fu;
        public const uint ItemSlotCooldownLastId = 0x10000558u;
        public const uint DragAcceptStateNone = 0x1000003Fu;
        public const uint DragAcceptStateAccept = 0x10000040u;
        public const uint DragAcceptStateRefuse = 0x10000041u;
        public const uint DragAcceptStateIntoContainer = 0x10000046u;

        // Retail UIElement_Meter fill directions (attribute 0x6F).
        public const uint MeterDirectionLeft = 1u;
        public const uint MeterDirectionTop = 2u;
        public const uint MeterDirectionRight = 3u;
        public const uint MeterDirectionBottom = 4u;

        private sealed class StateVisual
        {
            public bool PassToChildren;
            public uint? ImageTextureId;
            public uint? ImageDrawMode;
            public uint[] AnimationFrames;
            public float? AnimationDuration;
            public bool AnimationLoops;
            public float? FadeStartAlpha;
            public float? FadeEndAlpha;
            public float? FadeDuration;
            public uint? AlphaMaskTextureId;
            public bool? Visible;
            public bool? BlocksClicks;
            public bool? Draggable;
            public byte? ResizeEdges;
            public bool? ButtonIsCheckBox;
            public bool? ButtonClickWhenDisabled;
            public bool? ButtonHotClick;
            public float? ButtonHotClickDelay;
            public float? ButtonHotClickRepeat;
            public float? Alpha;
            public bool? DrawAfterChildren;
            public int? TilingOffsetX;
            public int? TilingOffsetY;
            public float? MeterPosition;
            public float? MeterTargetPosition;
            public uint? MeterDirection;
            public bool? MeterFrameMode;
            public bool? MeterMoveFill;
            public bool? MeterAnimate;
            public float? MeterAnimDuration;
            public uint[] MeterFrameTextures;
            public uint? MeterFrameDrawMode;
            public int? MaxWidth;
            public int? MaxHeight;
            public int? MinWidth;
            public int? MinHeight;
            public uint? ItemSlotTemplateId;
            public int? ItemListColumns;
            public int? ItemListSlotCount;
            public string Text;
            public uint? FontId;
            public UiColor? TextColor;
            public bool? TextOneLine;
            public bool? TextEditable;
            public bool? TextSelectable;
            public string TruncateString;
            public bool? AutoTooltipOnTruncate;
            public bool? TextOutlineEnabled;
            public UiColor? TextOutlineColor;
            public uint? HorizontalJustification;
            public uint? VerticalJustification;
            public int? MarginLeft;
            public int? MarginRight;
            public int? MarginTop;
            public int? MarginBottom;
            public string TooltipText;
            public bool? TooltipEnabled;
            public float? TooltipDelay;
            public uint? MenuListId;
            public uint? MenuPopupElementId;
            public uint? MenuPopupLayoutId;
            public uint? MenuDisplayElementId;
            public uint? MenuRowTemplateId;
            public uint? MenuRowTemplateLayoutId;
            public uint? ScrollbarDecButtonId;
            public uint? ScrollbarIncButtonId;
            public bool? ScrollbarIsHorizontal;
            public bool? ScrollbarHideDisabled;
            public bool? ScrollbarMoveToTouched;
            public bool? ScrollbarProportional;
            public int? ScrollbarMinThumbSize;
            public uint[] ShortcutNumeralTextures;
            public uint[] ShortcutNumeralAltTextures;
            public uint[] ShortcutNumeralEmptyTextures;
            public List<(uint TabId, uint PageId, bool DefaultOpen)> PanelTabPairs;
            public List<(uint TableOrWaveId, uint SoundType)> Sounds;
        }

        private List<UiElement> drawOrderScratch;
        private bool isItemSlotEmpty;

        public uint ElementId { get; set; }
        public uint Type { get; set; }
        public uint UiReadOrder { get; set; }
        public int AuthoredX { get; set; }
        public int AuthoredY { get; set; }
        public int AuthoredWidth { get; set; }
        public int AuthoredHeight { get; set; }
        public int ZLevel { get; set; }
        public uint LeftEdge { get; set; }
        public uint TopEdge { get; set; }
        public uint RightEdge { get; set; }
        public uint BottomEdge { get; set; }

        public bool Visible { get; set; } = true;
        public bool Enabled { get; set; } = true;
        public bool MouseVisible { get; set; } = true;
        public bool BlocksClicks { get; set; }
        public bool ClipChildren { get; set; }
        public bool Draggable { get; set; }
        public byte ResizeEdges { get; set; }
        public bool ButtonIsCheckBox { get; set; }
        public bool ButtonClickWhenDisabled { get; set; }
        public bool ButtonHotClick { get; set; }
        public float ButtonHotClickDelay { get; set; } = 0.5f;
        public float ButtonHotClickRepeat { get; set; } = 0.125f;
        public bool DrawAfterChildren { get; set; }
        public int TilingOffsetX { get; set; }
        public int TilingOffsetY { get; set; }
        public string TooltipText { get; set; }
        public string AutoTooltipText { get; private set; }
        public string EffectiveTooltipText => !string.IsNullOrEmpty(TooltipText) ? TooltipText : AutoTooltipText;
        public bool TooltipEnabled { get; set; } = true;
        public float TooltipDelay { get; set; } = 0.25f;
        public float Alpha { get; set; } = 1f;
        public int MaxWidth { get; set; }
        public int MaxHeight { get; set; }
        public int MinWidth { get; set; }
        public int MinHeight { get; set; }
        public float FillFraction { get; set; } = 1f;
        public float? MeterTargetFraction { get; private set; }
        public bool MeterFrameMode { get; set; }
        public bool MeterMoveFill { get; set; }
        public bool MeterAnimate { get; set; }
        public float MeterAnimDuration { get; set; }
        public uint[] MeterFrameTextures { get; set; }
        public uint MeterFrameDrawMode { get; set; } = 1u;
        public uint FillDirection { get; set; } = MeterDirectionLeft;
        private float meterAnimStart;
        private double meterAnimElapsed;
        public uint[] AnimationFrames { get; private set; }
        public float AnimationDuration { get; private set; }
        public bool AnimationLoops { get; private set; }
        private double animationElapsed;
        private float fadeStartAlpha;
        private float fadeEndAlpha;
        private float fadeDuration;
        private double fadeElapsed;
        private bool fadeActive;
        public uint ItemSlotTemplateId { get; set; }
        public int ItemListColumns { get; set; }
        public int ItemListSlotCount { get; set; }
        public uint StateId { get; set; }
        public uint ImageTextureId { get; set; }
        public uint ImageDrawMode { get; set; }
        public uint AlphaMaskTextureId { get; set; }
        public bool HasPressedState { get; set; }
        public Dictionary<uint, uint> StateImages { get; } = new Dictionary<uint, uint>();
        public Dictionary<uint, List<(uint TableOrWaveId, uint SoundType)>> StateSounds { get; } = new Dictionary<uint, List<(uint, uint)>>();
        public UiColor BackgroundColor { get; set; } = UiColor.Transparent;
        public UiColor BorderColor { get; set; } = UiColor.Transparent;
        public string Text { get; set; }
        public IReadOnlyList<(int Start, int Length, UiColor Color)> TextColorRuns { get; set; }
        public uint FontId { get; set; } = 0x40000000u;
        public UiColor TextColor { get; set; } = UiColor.White;
        public bool TextOneLine { get; set; }
        public bool TextEditable { get; set; }
        public bool TextSelectable { get; set; }
        public string TruncateString { get; set; }
        public bool AutoTooltipOnTruncate { get; set; }
        public int SelectionStart { get; set; } = -1;
        public int SelectionEnd { get; set; } = -1;
        public int CaretIndex { get; set; } = -1;
        public bool CaretVisible { get; set; }
        public bool TextOutlineEnabled { get; set; }
        public UiColor? TextOutlineColor { get; set; } = UiColor.Black;
        public int TextPaddingX { get; set; }
        public int TextPaddingY { get; set; }
        public uint HorizontalJustification { get; set; } = 2u;
        public uint VerticalJustification { get; set; } = 4u;
        public int MarginLeft { get; set; }
        public int MarginTop { get; set; }
        public int MarginRight { get; set; }
        public int MarginBottom { get; set; }
        public int TextScrollOffsetPx { get; set; }
        public int TextScrollOffsetX { get; set; }
        public int MaxTextScrollPx { get; private set; }
        public uint MenuListId { get; set; }
        public uint MenuPopupElementId { get; set; }
        public uint MenuPopupLayoutId { get; set; }
        public uint MenuDisplayElementId { get; set; }
        public uint MenuRowTemplateId { get; set; }
        public uint MenuRowTemplateLayoutId { get; set; }
        public uint ScrollbarDecButtonId { get; set; }
        public uint ScrollbarIncButtonId { get; set; }
        public bool ScrollbarIsHorizontal { get; set; }
        public bool ScrollbarHideDisabled { get; set; }
        public bool ScrollbarMoveToTouched { get; set; }
        public bool ScrollbarProportional { get; set; }
        public int ScrollbarMinThumbSize { get; set; }
        public int ScrollbarLastOffset { get; private set; }
        public int ScrollbarLastMaxOffset { get; private set; }
        public int ScrollbarLastVisibleSpan { get; private set; }
        public Action ScrollbarStepUp { get; set; }
        public Action ScrollbarStepDown { get; set; }
        public uint[] ShortcutNumeralTextures { get; private set; }
        public uint[] ShortcutNumeralAltTextures { get; private set; }
        public uint[] ShortcutNumeralEmptyTextures { get; private set; }
        public List<(uint TabId, uint PageId, bool DefaultOpen)> PanelTabPairs { get; private set; }

        public UiRect Bounds { get; private set; }
        public UiElement Parent { get; private set; }
        public List<UiElement> Children { get; } = new List<UiElement>();

        public Action<UiElement> Clicked { get; set; }
        public Action<UiElement, int> Scrolled { get; set; }
        public Action<UiElement, UiDrawList, UiRect> CustomDraw { get; set; }
        public Action<UiElement, UiDrawList, UiRect> PostCustomDraw { get; set; }

        private readonly StateVisual baseVisual = new StateVisual();
        private readonly Dictionary<uint, StateVisual> stateVisuals = new Dictionary<uint, StateVisual>();

        private static readonly Dictionary<uint, Dictionary<uint, string>> StringTableCache = new Dictionary<uint, Dictionary<uint, string>>();
        private static readonly Dictionary<uint, Dictionary<uint, string[]>> StringTablePartsCache = new Dictionary<uint, Dictionary<uint, string[]>>();

        public void AddChild(UiElement child)
        {
            child.Parent = this;
            Children.Add(child);
        }

        public bool HasState(uint stateId) => stateVisuals.ContainsKey(stateId);

        public void SetState(uint stateId)
        {
            var prevHadState = stateVisuals.TryGetValue(StateId, out var prevSv);
            var prevPassedToChildren = prevHadState && prevSv.PassToChildren;
            var nextHasState = stateVisuals.TryGetValue(stateId, out var sv);

            if (prevHadState && stateId != StateId)
                RestoreOverriddenBaseProperties(prevSv);

            if (nextHasState)
            {
                StateId = stateId;
                ApplyVisual(sv);
                if (sv.PassToChildren)
                    foreach (var child in Children)
                        child.SetState(stateId);
                else if (prevPassedToChildren)
                    foreach (var child in Children)
                        child.SetState(StateNormal);
                return;
            }

            if (StateImages.TryGetValue(stateId, out var texId) && texId != 0)
            {
                StateId = stateId;
                ImageTextureId = texId;
                if (prevPassedToChildren)
                    foreach (var child in Children)
                        child.SetState(StateNormal);
                return;
            }

            // Retail UIElement::SetState falls back to state 0 when stateId is undefined (without clobbering runtime properties like Text).
            StateId = 0u;
            if (baseVisual.PassToChildren)
                foreach (var child in Children)
                    child.SetState(0u);
            else if (prevPassedToChildren)
                foreach (var child in Children)
                    child.SetState(StateNormal);
        }

        private void RestoreOverriddenBaseProperties(StateVisual prevSv)
        {
            stateVisuals.TryGetValue(StateNormal, out var normalSv);
            if (prevSv.ImageTextureId.HasValue)
                ImageTextureId = baseVisual.ImageTextureId ?? normalSv?.ImageTextureId ?? 0;
            if (prevSv.ImageDrawMode.HasValue)
                ImageDrawMode = baseVisual.ImageDrawMode ?? normalSv?.ImageDrawMode ?? 0;
            if (prevSv.Visible.HasValue)
                Visible = baseVisual.Visible ?? normalSv?.Visible ?? true;
            if (prevSv.Alpha.HasValue)
                Alpha = baseVisual.Alpha ?? normalSv?.Alpha ?? 1f;
            if (prevSv.DrawAfterChildren.HasValue)
                DrawAfterChildren = baseVisual.DrawAfterChildren ?? normalSv?.DrawAfterChildren ?? false;
            if (prevSv.TilingOffsetX.HasValue)
                TilingOffsetX = baseVisual.TilingOffsetX ?? normalSv?.TilingOffsetX ?? 0;
            if (prevSv.TilingOffsetY.HasValue)
                TilingOffsetY = baseVisual.TilingOffsetY ?? normalSv?.TilingOffsetY ?? 0;
            if (prevSv.FontId.HasValue)
                FontId = baseVisual.FontId ?? normalSv?.FontId ?? 0x40000000u;
            if (prevSv.TextColor.HasValue)
                TextColor = baseVisual.TextColor ?? normalSv?.TextColor ?? UiColor.White;
            if (prevSv.TextOneLine.HasValue)
                TextOneLine = baseVisual.TextOneLine ?? normalSv?.TextOneLine ?? false;
            if (prevSv.TextEditable.HasValue)
                TextEditable = baseVisual.TextEditable ?? normalSv?.TextEditable ?? false;
            if (prevSv.TextSelectable.HasValue)
                TextSelectable = baseVisual.TextSelectable ?? normalSv?.TextSelectable ?? false;
            if (prevSv.TruncateString != null)
                TruncateString = baseVisual.TruncateString ?? normalSv?.TruncateString;
            if (prevSv.AutoTooltipOnTruncate.HasValue)
                AutoTooltipOnTruncate = baseVisual.AutoTooltipOnTruncate ?? normalSv?.AutoTooltipOnTruncate ?? false;
            if (prevSv.TextOutlineEnabled.HasValue)
                TextOutlineEnabled = baseVisual.TextOutlineEnabled ?? normalSv?.TextOutlineEnabled ?? false;
            if (prevSv.TextOutlineColor.HasValue)
                TextOutlineColor = baseVisual.TextOutlineColor ?? normalSv?.TextOutlineColor ?? UiColor.Black;
            if (prevSv.HorizontalJustification.HasValue)
                HorizontalJustification = baseVisual.HorizontalJustification ?? normalSv?.HorizontalJustification ?? 2u;
            if (prevSv.VerticalJustification.HasValue)
                VerticalJustification = baseVisual.VerticalJustification ?? normalSv?.VerticalJustification ?? 4u;
            if (prevSv.MarginLeft.HasValue)
                MarginLeft = baseVisual.MarginLeft ?? normalSv?.MarginLeft ?? 0;
            if (prevSv.MarginRight.HasValue)
                MarginRight = baseVisual.MarginRight ?? normalSv?.MarginRight ?? 0;
            if (prevSv.MarginTop.HasValue)
                MarginTop = baseVisual.MarginTop ?? normalSv?.MarginTop ?? 0;
            if (prevSv.MarginBottom.HasValue)
                MarginBottom = baseVisual.MarginBottom ?? normalSv?.MarginBottom ?? 0;
        }

        /// <summary>
        /// Walks up from this element to the first ancestor with a Pressed state and returns its retail MediaType.Sound entries
        /// (MediaMachine::Update_Sound @ 0x004658B0). Elements without press sound media stay silent.
        /// </summary>
        public IReadOnlyList<(uint TableOrWaveId, uint SoundType)> GetPressSounds()
        {
            for (var cur = this; cur != null; cur = cur.Parent)
            {
                if (!cur.HasPressedState)
                    continue;
                if (!cur.Enabled || cur.StateId == StateDisabled)
                    return Array.Empty<(uint, uint)>();

                var targetState = cur.StateId >= StateSelected && cur.StateId <= StateSelectedPressed ? StateSelectedPressed : StatePressed;
                if (cur.StateSounds.TryGetValue(targetState, out var sounds) && sounds.Count > 0)
                    return sounds;
                return Array.Empty<(uint, uint)>();
            }
            return Array.Empty<(uint, uint)>();
        }

        /// <summary>
        /// Returns the direct vertical scrollbar child (Type 11) owned by a scrollable <c>UIElement_Text</c>, if present.
        /// </summary>
        public UiElement FindTextScrollbar()
        {
            for (var i = 0; i < Children.Count; i++)
                if (Children[i].Type == ScrollbarElementType && Children[i].AuthoredHeight >= Children[i].AuthoredWidth)
                    return Children[i];
            return null;
        }

        public bool ScrollText(int deltaPx)
        {
            if (MaxTextScrollPx <= 0)
                return false;

            var next = Math.Clamp(TextScrollOffsetPx + deltaPx, 0, MaxTextScrollPx);
            if (next == TextScrollOffsetPx)
                return false;

            TextScrollOffsetPx = next;
            var sb = FindTextScrollbar();
            if (sb != null)
                SyncVerticalScrollbarThumb(sb, TextScrollOffsetPx, MaxTextScrollPx);
            return true;
        }

        public static void SyncVerticalScrollbarThumb(UiElement scrollEl, int offset, int maxOffset, int visibleSpan = 0)
        {
            if (scrollEl == null)
                return;

            scrollEl.ScrollbarLastOffset = offset;
            scrollEl.ScrollbarLastMaxOffset = Math.Max(0, maxOffset);
            scrollEl.ScrollbarLastVisibleSpan = visibleSpan;

            var thumb = scrollEl.FindById(0x00000001u);
            var decId = scrollEl.ScrollbarDecButtonId != 0 ? scrollEl.ScrollbarDecButtonId : 0x10000072u;
            var incId = scrollEl.ScrollbarIncButtonId != 0 ? scrollEl.ScrollbarIncButtonId : 0x10000071u;
            var btnA = scrollEl.FindById(decId) ?? scrollEl.FindById(0x10000072u);
            var btnB = scrollEl.FindById(incId) ?? scrollEl.FindById(0x10000071u);
            if (btnA == btnB)
                btnB = null;
            if (thumb == null)
                return;

            // Retail scrollbar layouts vary in which arrow sits at top vs bottom; order by AuthoredY.
            var topBtn = btnA != null && btnB != null
                ? (btnA.AuthoredY <= btnB.AuthoredY ? btnA : btnB)
                : btnA ?? btnB;
            var botBtn = btnA != null && btnB != null
                ? (btnA.AuthoredY <= btnB.AuthoredY ? btnB : btnA)
                : null;

            var topY = topBtn != null ? topBtn.AuthoredY + topBtn.AuthoredHeight : 0;
            var botY = botBtn != null ? botBtn.AuthoredY : scrollEl.AuthoredHeight;
            var trackH = Math.Max(0, botY - topY);
            // Resize proportional / multi-part stretchable thumbs using DAT 0x82/0x89; fixed single-sprite thumbs keep authored height.
            var proportional = scrollEl.ScrollbarProportional || thumb.Children.Count > 0;
            if (visibleSpan > 0 && trackH > 0 && proportional)
            {
                var minH = Math.Min(scrollEl.ScrollbarMinThumbSize > 0 ? scrollEl.ScrollbarMinThumbSize : 16, trackH);
                var totalSpan = visibleSpan + Math.Max(0, maxOffset);
                var targetH = maxOffset <= 0
                    ? trackH
                    : Math.Clamp((int)MathF.Round(trackH * (visibleSpan / (float)totalSpan)), minH, trackH);
                if (thumb.AuthoredHeight != targetH)
                    thumb.ResizeAuthored(thumb.AuthoredWidth, targetH);
            }

            var travel = Math.Max(0, trackH - thumb.AuthoredHeight);
            var frac = maxOffset > 0 ? Math.Clamp(offset / (float)maxOffset, 0f, 1f) : 0f;
            thumb.AuthoredX = 0;
            thumb.AuthoredY = topY + (int)MathF.Round(travel * frac);
            if (scrollEl.Bounds.Width > 0 && scrollEl.Bounds.Height > 0)
                thumb.Layout(scrollEl.Bounds, scrollEl.AuthoredWidth > 0 ? scrollEl.AuthoredWidth : scrollEl.Bounds.Width, scrollEl.AuthoredHeight > 0 ? scrollEl.AuthoredHeight : scrollEl.Bounds.Height);
        }

        public static void SyncHorizontalScrollbarThumb(UiElement scrollEl, int offset, int maxOffset, int visibleSpan = 0)
        {
            if (scrollEl == null)
                return;

            scrollEl.ScrollbarLastOffset = offset;
            scrollEl.ScrollbarLastMaxOffset = Math.Max(0, maxOffset);
            scrollEl.ScrollbarLastVisibleSpan = visibleSpan;

            var thumb = scrollEl.FindById(0x00000001u);
            var decId = scrollEl.ScrollbarDecButtonId != 0 ? scrollEl.ScrollbarDecButtonId : 0x10000072u;
            var incId = scrollEl.ScrollbarIncButtonId != 0 ? scrollEl.ScrollbarIncButtonId : 0x10000071u;
            var btnA = scrollEl.FindById(decId) ?? scrollEl.FindById(0x10000072u);
            var btnB = scrollEl.FindById(incId) ?? scrollEl.FindById(0x10000071u);
            if (btnA == btnB)
                btnB = null;
            if (thumb == null)
                return;

            var leftBtn = btnA != null && btnB != null
                ? (btnA.AuthoredX <= btnB.AuthoredX ? btnA : btnB)
                : btnA ?? btnB;
            var rightBtn = btnA != null && btnB != null
                ? (btnA.AuthoredX <= btnB.AuthoredX ? btnB : btnA)
                : null;

            var leftX = leftBtn != null ? leftBtn.AuthoredX + leftBtn.AuthoredWidth : 0;
            var rightX = rightBtn != null ? rightBtn.AuthoredX : scrollEl.AuthoredWidth;
            var trackW = Math.Max(0, rightX - leftX);
            var proportional = scrollEl.ScrollbarProportional || thumb.Children.Count > 0;
            if (visibleSpan > 0 && trackW > 0 && proportional)
            {
                var minW = Math.Min(scrollEl.ScrollbarMinThumbSize > 0 ? scrollEl.ScrollbarMinThumbSize : 16, trackW);
                var totalSpan = visibleSpan + Math.Max(0, maxOffset);
                var targetW = maxOffset <= 0
                    ? trackW
                    : Math.Clamp((int)MathF.Round(trackW * (visibleSpan / (float)totalSpan)), minW, trackW);
                if (thumb.AuthoredWidth != targetW)
                    thumb.ResizeAuthored(targetW, thumb.AuthoredHeight);
            }

            var travel = Math.Max(0, trackW - thumb.AuthoredWidth);
            var frac = maxOffset > 0 ? Math.Clamp(offset / (float)maxOffset, 0f, 1f) : 0f;
            thumb.AuthoredX = leftX + (int)MathF.Round(travel * frac);
            thumb.AuthoredY = 0;
            if (scrollEl.Bounds.Width > 0 && scrollEl.Bounds.Height > 0)
                thumb.Layout(scrollEl.Bounds, scrollEl.AuthoredWidth > 0 ? scrollEl.AuthoredWidth : scrollEl.Bounds.Width, scrollEl.AuthoredHeight > 0 ? scrollEl.AuthoredHeight : scrollEl.Bounds.Height);
        }

        public UiElement FindById(uint elementId)
        {
            if (ElementId == elementId)
                return this;

            foreach (var child in Children)
            {
                var found = child.FindById(elementId);
                if (found != null)
                    return found;
            }
            return null;
        }

        /// <summary>
        /// Sets the retail <c>UIElement_Meter</c> target fill level (<c>0x66</c>); animates over <see cref="MeterAnimDuration"/> seconds when <see cref="MeterAnimate"/> (<c>0x6A</c>) is enabled, else snaps immediately.
        /// </summary>
        public void SetMeterTarget(float target)
        {
            var clamped = Math.Clamp(target, 0f, 1f);
            if (MeterAnimate && MeterAnimDuration > 0f)
            {
                if (MeterTargetFraction.HasValue && MathF.Abs(MeterTargetFraction.Value - clamped) < 1e-5f)
                    return;
                if (!MeterTargetFraction.HasValue && MathF.Abs(FillFraction - clamped) < 1e-5f)
                    return;

                meterAnimStart = FillFraction;
                meterAnimElapsed = 0.0;
                MeterTargetFraction = clamped;
            }
            else
            {
                FillFraction = clamped;
                MeterTargetFraction = null;
                meterAnimElapsed = 0.0;
                UpdateMeterFrame();
            }
        }

        public void UpdateMeterFrame()
        {
            if (MeterFrameTextures == null || MeterFrameTextures.Length == 0)
                return;
            if (!MeterFrameMode && ImageTextureId != 0 && Array.IndexOf(MeterFrameTextures, ImageTextureId) < 0)
                return;

            var idx = Math.Clamp((int)((MeterFrameTextures.Length - 1) * Math.Clamp(FillFraction, 0f, 1f) + 0.5f), 0, MeterFrameTextures.Length - 1);
            var tex = MeterFrameTextures[idx];
            if (tex != 0)
            {
                ImageTextureId = tex;
                ImageDrawMode = MeterFrameDrawMode;
            }
            else if (MeterFrameMode)
                ImageTextureId = 0;
        }

        /// <summary>
        /// Applies retail floaty-window LockUI border visibility (hides type 2/9 drag/resize borders when locked, or 0x060074BF..C6 locked borders when unlocked).
        /// </summary>
        public void ApplyFloatyLockState(bool locked)
        {
            if (Type == 2 || Type == 9)
                Visible = !locked;
            else if (ImageTextureId >= 0x060074BFu && ImageTextureId <= 0x060074C6u)
                Visible = locked;

            foreach (var child in Children)
                child.ApplyFloatyLockState(locked);
        }

        // Retail UIElement_Text::CalcJustification @ 0x004674F0: 1 = center, 3/5 = far edge, else near edge (may be negative when content exceeds boxAvail).
        private static int CalcJustification(int boxAvail, int contentSize, uint justification) => justification switch
        {
            1u => (boxAvail >> 1) - (contentSize >> 1),
            3u or 5u => boxAvail - contentSize,
            _ => 0
        };
    }
}
