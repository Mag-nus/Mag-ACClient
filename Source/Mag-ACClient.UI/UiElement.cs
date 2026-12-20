using System;
using System.Collections.Generic;
using System.Linq;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// One UI widget/region in the retail layout tree: resolves edge anchors, z-order (lower ZLevel = frontmost), media images, text, and mouse/drag/click events.
    /// </summary>
    public sealed class UiElement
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

        // Retail UIElement_ResizeBar border edge flags (0x2A Bottom, 0x2B Right, 0x2C Left, 0x2D Top).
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
        /// Builds a <see cref="UiElement"/> tree from a retail <see cref="LayoutDesc"/> (0x21xxxxxx) in <see cref="DatManager.LanguageDat"/>.
        /// When <paramref name="rootElementId"/> is non-zero, instantiates only that top-level element (ignoring sibling row/meter templates).
        /// </summary>
        public static UiElement FromLayout(uint layoutId, out int designWidth, out int designHeight, uint rootElementId = 0)
        {
            designWidth = 800;
            designHeight = 600;
            if (DatManager.LanguageDat == null || !DatManager.LanguageDat.AllFiles.ContainsKey(layoutId))
                return null;

            var layout = DatManager.LanguageDat.ReadFromDat<LayoutDesc>(layoutId);
            designWidth = layout.DisplayWidth > 0 ? layout.DisplayWidth : 800;
            designHeight = layout.DisplayHeight > 0 ? layout.DisplayHeight : 600;

            var root = new UiElement
            {
                ElementId = layoutId,
                AuthoredWidth = designWidth,
                AuthoredHeight = designHeight,
                RightEdge = 1,
                BottomEdge = 1
            };

            if (rootElementId != 0)
            {
                if (layout.Elements.TryGetValue(rootElementId, out var onlyDesc))
                    root.AddChild(FromElementDesc(onlyDesc, layout, 0));
                return root;
            }

            foreach (var desc in layout.Elements.Values.OrderBy(e => e.UiReadOrder))
                root.AddChild(FromElementDesc(desc, layout, 0));

            return root;
        }

        /// <summary>
        /// Loads a specific top-level element from a retail <see cref="LayoutDesc"/> (0x21xxxxxx), or the first element if <paramref name="rootElementId"/> is 0.
        /// </summary>
        public static UiElement FromLayoutElement(uint layoutId, uint rootElementId = 0)
        {
            if (DatManager.LanguageDat == null || !DatManager.LanguageDat.AllFiles.ContainsKey(layoutId))
                return null;

            var layout = DatManager.LanguageDat.ReadFromDat<LayoutDesc>(layoutId);
            ElementDesc desc = null;
            if (rootElementId != 0)
                layout.Elements.TryGetValue(rootElementId, out desc);
            desc ??= layout.Elements.Values.OrderBy(e => e.UiReadOrder).FirstOrDefault();
            return desc != null ? FromElementDesc(desc, layout, 0) : null;
        }

        /// <summary>
        /// Finds a specific element anywhere in a retail <see cref="LayoutDesc"/>'s element tree (including nested floaty windows inside <c>0x21000005</c>) and materializes only that subtree.
        /// </summary>
        public static UiElement FromLayoutChild(uint layoutId, uint elementId)
        {
            if (elementId == 0 || DatManager.LanguageDat == null || !DatManager.LanguageDat.AllFiles.ContainsKey(layoutId))
                return null;

            var layout = DatManager.LanguageDat.ReadFromDat<LayoutDesc>(layoutId);
            var desc = FindDescRecursive(layout.Elements.Values, elementId);
            return desc != null ? FromElementDesc(desc, layout, 0) : null;
        }

        private static ElementDesc FindDescRecursive(IEnumerable<ElementDesc> nodes, uint elementId)
        {
            foreach (var node in nodes)
            {
                if (node.ElementId == elementId)
                    return node;
                if (node.Children.Count > 0)
                {
                    var found = FindDescRecursive(node.Children.Values, elementId);
                    if (found != null)
                        return found;
                }
            }
            return null;
        }

        public static UiElement FromElementDesc(ElementDesc desc, LayoutDesc currentLayout = null, int baseDepth = 0, int childDepth = 0)
        {
            UiElement el = null;
            if (desc.BaseElement != 0 && baseDepth < 16)
            {
                var baseLayout = desc.BaseLayout != 0 && DatManager.LanguageDat != null && DatManager.LanguageDat.AllFiles.ContainsKey(desc.BaseLayout)
                    ? DatManager.LanguageDat.ReadFromDat<LayoutDesc>(desc.BaseLayout)
                    : currentLayout;
                if (baseLayout != null && baseLayout.Elements.TryGetValue(desc.BaseElement, out var baseDesc))
                    el = FromElementDesc(baseDesc, baseLayout, baseDepth + 1, childDepth);
            }

            var isFresh = el == null;
            el ??= new UiElement();
            IncorporateDesc(el, desc, currentLayout, childDepth, isFresh);
            el.InitializeVisualState();
            return el;
        }

        // Retail ElementDesc::Incorporate (acclient.c:691494): overlays derived geometry/edges/states/children and re-anchors untouched base children on size change.
        private static void IncorporateDesc(UiElement el, ElementDesc desc, LayoutDesc currentLayout, int childDepth, bool isFresh)
        {
            var oldW = el.AuthoredWidth;
            var oldH = el.AuthoredHeight;
            var flags = desc.UiIncorporationFlags;

            if (desc.ElementId != 0 || isFresh)
                el.ElementId = desc.ElementId;
            el.UiReadOrder = desc.UiReadOrder;
            if (isFresh || desc.Type != 0)
                el.Type = desc.Type;
            if (isFresh || desc.DefaultState != 0)
                el.StateId = desc.DefaultState;

            // Retail auto-hides inherited scrollbars (type 11 with BaseElement != 0) until content overflows.
            if (el.Type == ScrollbarElementType && desc.BaseElement != 0)
                el.baseVisual.Visible = false;

            if (isFresh || (flags & IncorporationFlags.X) != 0)
                el.AuthoredX = unchecked((int)desc.X);
            if (isFresh || (flags & IncorporationFlags.Y) != 0)
                el.AuthoredY = unchecked((int)desc.Y);
            if (isFresh || (flags & IncorporationFlags.Width) != 0)
                el.AuthoredWidth = unchecked((int)desc.Width);
            if (isFresh || (flags & IncorporationFlags.Height) != 0)
                el.AuthoredHeight = unchecked((int)desc.Height);
            if (isFresh || (flags & IncorporationFlags.ZLevel) != 0)
                el.ZLevel = unchecked((int)desc.ZLevel);

            // Retail copies all four edge modes unconditionally from derived ElementDesc.
            el.LeftEdge = desc.LeftEdge;
            el.TopEdge = desc.TopEdge;
            el.RightEdge = desc.RightEdge;
            el.BottomEdge = desc.BottomEdge;

            MergeStateIntoVisual(el.baseVisual, desc);
            foreach (var (stateKey, st) in desc.States)
            {
                if (stateKey == StatePressed || stateKey == StateSelectedPressed)
                    el.HasPressedState = true;
                if (!el.stateVisuals.TryGetValue(stateKey, out var sv))
                    el.stateVisuals[stateKey] = sv = new StateVisual();
                MergeStateIntoVisual(sv, st);
                if (sv.ImageTextureId.HasValue && sv.ImageTextureId.Value != 0)
                    el.StateImages[stateKey] = sv.ImageTextureId.Value;
                if (sv.Sounds != null && sv.Sounds.Count > 0)
                    el.StateSounds[stateKey] = sv.Sounds;
            }

            var touchedChildren = new HashSet<uint>();
            foreach (var childDesc in desc.Children.Values)
                if (childDesc.ElementId != 0)
                    touchedChildren.Add(childDesc.ElementId);

            var untouchedCount = (uint)el.Children.Count(c => !touchedChildren.Contains(c.ElementId));

            if (childDepth < 32)
                foreach (var childDesc in desc.Children.Values.OrderBy(c => c.UiReadOrder))
                {
                    var existing = childDesc.ElementId != 0
                        ? el.Children.FirstOrDefault(c => c.ElementId == childDesc.ElementId)
                        : null;

                    if (existing != null)
                    {
                        if (childDesc.BaseElement != 0 && childDesc.Type == 0)
                        {
                            var replaced = FromElementDesc(childDesc, currentLayout, baseDepth: 0, childDepth: childDepth + 1);
                            replaced.Parent = el;
                            el.Children[el.Children.IndexOf(existing)] = replaced;
                        }
                        else
                        {
                            IncorporateDesc(existing, childDesc, currentLayout, childDepth + 1, isFresh: false);
                            existing.InitializeVisualState();
                        }
                    }
                    else
                    {
                        var created = FromElementDesc(childDesc, currentLayout, baseDepth: 0, childDepth: childDepth + 1);
                        created.UiReadOrder += untouchedCount;
                        el.AddChild(created);
                    }
                }

            if (!isFresh && (oldW != el.AuthoredWidth || oldH != el.AuthoredHeight))
            {
                foreach (var child in el.Children)
                    if (!touchedChildren.Contains(child.ElementId))
                        ReanchorSubtree(child, oldW, oldH, el.AuthoredWidth, el.AuthoredHeight);

                // Retail UIElement_Scrollbar::UpdateScrollingArea pins dec (0x77) to (0,0) and inc (0x78) to (w-btnW, h-btnH) unconditionally.
                if (el.Type == ScrollbarElementType)
                {
                    var decId = el.baseVisual.ScrollbarDecButtonId ?? 0u;
                    var incId = el.baseVisual.ScrollbarIncButtonId ?? 0u;
                    foreach (var child in el.Children)
                    {
                        if (decId != 0 && child.ElementId == decId)
                        {
                            child.AuthoredX = 0;
                            child.AuthoredY = 0;
                            child.LeftEdge = 1;
                            child.RightEdge = 2;
                            child.TopEdge = 1;
                            child.BottomEdge = 2;
                        }
                        else if (incId != 0 && child.ElementId == incId)
                        {
                            child.AuthoredX = Math.Max(0, el.AuthoredWidth - child.AuthoredWidth);
                            child.AuthoredY = Math.Max(0, el.AuthoredHeight - child.AuthoredHeight);
                            child.LeftEdge = 2;
                            child.RightEdge = 1;
                            child.TopEdge = 2;
                            child.BottomEdge = 1;
                        }
                    }
                }
            }
        }

        // Retail ElementDesc::UpdateSizeAndPosition (acclient.c:690586): re-anchors each untouched base child using its own edges against its parent's size delta.
        private static void ReanchorSubtree(UiElement node, int oldParentW, int oldParentH, int newParentW, int newParentH)
        {
            var beforeW = node.AuthoredWidth;
            var beforeH = node.AuthoredHeight;
            var resolved = UiAnchor.Resolve(
                node.AuthoredX, node.AuthoredY, node.AuthoredWidth, node.AuthoredHeight,
                node.LeftEdge, node.TopEdge, node.RightEdge, node.BottomEdge,
                oldParentW, oldParentH,
                newParentW, newParentH);
            node.AuthoredX = resolved.X;
            node.AuthoredY = resolved.Y;
            node.AuthoredWidth = resolved.Width;
            node.AuthoredHeight = resolved.Height;

            foreach (var child in node.Children)
                ReanchorSubtree(child, beforeW, beforeH, node.AuthoredWidth, node.AuthoredHeight);
        }

        /// <summary>
        /// Resizes this element's authored dimensions (clamped to retail <c>0x3C..0x3F</c> max/min limits) and re-anchors all descendant elements using their retail edge rules.
        /// </summary>
        public void ResizeAuthored(int newWidth, int newHeight)
        {
            if (MaxWidth > 0 && newWidth > MaxWidth)
                newWidth = MaxWidth;
            if (MaxHeight > 0 && newHeight > MaxHeight)
                newHeight = MaxHeight;
            if (MinWidth > 0 && newWidth < MinWidth)
                newWidth = MinWidth;
            if (MinHeight > 0 && newHeight < MinHeight)
                newHeight = MinHeight;

            var oldW = AuthoredWidth;
            var oldH = AuthoredHeight;
            if (oldW == newWidth && oldH == newHeight)
                return;

            AuthoredWidth = newWidth;
            AuthoredHeight = newHeight;
            foreach (var child in Children)
                ReanchorSubtree(child, oldW, oldH, newWidth, newHeight);
        }

        /// <summary>
        /// Sets the retail <c>UIElement_Meter</c> target fill level (<c>0x66</c>); animates over <see cref="MeterAnimDuration"/> seconds when <see cref="MeterAnimate"/> (<c>0x6A</c>) is enabled, else snaps immediately.
        /// </summary>
        public void SetMeterTarget(float target)
        {
            var clamped = Math.Clamp(target, 0f, 1f);
            if (MeterAnimate && MeterAnimDuration > 0f)
            {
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
        /// Instantiates retail empty <c>UiItemWidget</c> slot children from layout <c>0x21000037</c> for every
        /// <c>UIElement_ItemList</c> (<c>0x10000031</c>) in this subtree (toolbar shortcuts, paperdoll slots, pack strips, backpack grid).
        /// </summary>
        public void PopulateItemListSlots()
        {
            if (Type == ItemListElementType && ItemSlotTemplateId != 0 && Children.Count == 0)
            {
                var probe = FromLayoutElement(LayoutItemSlot, ItemSlotTemplateId);
                if (probe != null && probe.AuthoredWidth > 0 && probe.AuthoredHeight > 0)
                {
                    var slotW = probe.AuthoredWidth;
                    var slotH = probe.AuthoredHeight;
                    var cols = ItemListColumns > 0 ? ItemListColumns : Math.Max(1, AuthoredWidth / slotW);
                    var rows = Math.Max(1, AuthoredHeight / slotH);
                    var maxVisible = cols * rows;
                    var count = ItemListSlotCount > 0 ? Math.Min(ItemListSlotCount, maxVisible) : maxVisible;
                    ClipChildren = true;

                    for (var i = 0; i < count; i++)
                    {
                        var slot = i == 0 ? probe : FromLayoutElement(LayoutItemSlot, ItemSlotTemplateId);
                        if (slot == null)
                            break;

                        slot.AuthoredX = (i % cols) * slotW;
                        slot.AuthoredY = (i / cols) * slotH;
                        slot.LeftEdge = 0;
                        slot.TopEdge = 0;
                        slot.RightEdge = 0;
                        slot.BottomEdge = 0;
                        ResetItemSlotEmpty(slot);
                        AddChild(slot);
                    }
                }
                return;
            }

            foreach (var child in Children)
                child.PopulateItemListSlots();
        }

        public static void MarkItemSlotDirty(UiElement slot)
        {
            if (slot != null)
                slot.isItemSlotEmpty = false;
        }

        public static void ResetItemSlotEmpty(UiElement slot)
        {
            if (slot.isItemSlotEmpty)
                return;

            var icon = slot.FindById(ItemSlotIconChildId);
            if (icon != null)
            {
                icon.ImageTextureId = 0;
                icon.SetState(ItemSlotEmptyState);
            }

            HideChild(slot, ItemSlotCapacityBarId);
            HideChild(slot, ItemSlotStructureBarId);
            HideChild(slot, ItemSlotSelectedChildId);
            HideChild(slot, ItemSlotOpenContainerId);
            HideChild(slot, ItemSlotGhostId);
            HideChild(slot, ItemSlotNumeralId);
            HideChild(slot, ItemSlotDragAcceptId);
            HideChild(slot, ItemSlotQuantityId);
            HideItemSlotOverlays(slot);
            var text = slot.FindById(ItemSlotTextId);
            if (text != null)
            {
                text.Text = string.Empty;
                text.Visible = false;
            }
            slot.TooltipText = null;
            slot.isItemSlotEmpty = true;
        }

        private static void HideItemSlotOverlays(UiElement slot)
        {
            HideChild(slot, ItemSlotStatusOverlay1Id);
            HideChild(slot, ItemSlotStatusOverlay2Id);
            for (var id = ItemSlotCooldownFirstId; id <= ItemSlotCooldownLastId; id++)
                HideChild(slot, id);
        }

        public static void SetItemSlotContent(
            UiElement slot,
            uint iconTextureId,
            bool selected = false,
            bool openContainer = false,
            int stackCount = 0,
            float? capacityFraction = null,
            float? structureFraction = null,
            bool ghosted = false,
            int shortcutNumeral = 0,
            uint dragAcceptState = 0,
            string tooltip = null)
        {
            slot.isItemSlotEmpty = false;
            var icon = slot.FindById(ItemSlotIconChildId);
            if (icon != null)
            {
                icon.SetState(ItemSlotOccupiedState);
                icon.ImageTextureId = iconTextureId;
            }

            SetSlotBar(slot, ItemSlotCapacityBarId, capacityFraction.HasValue && capacityFraction.Value > 0f, capacityFraction ?? 0f);
            SetSlotBar(slot, ItemSlotStructureBarId, structureFraction.HasValue && structureFraction.Value < 1f, structureFraction ?? 1f);

            var sel = slot.FindById(ItemSlotSelectedChildId);
            if (sel != null)
                sel.Visible = selected;
            var open = slot.FindById(ItemSlotOpenContainerId);
            if (open != null)
                open.Visible = openContainer;
            var ghost = slot.FindById(ItemSlotGhostId);
            if (ghost != null)
                ghost.Visible = ghosted;

            var countText = stackCount > 1 ? stackCount.ToString() : string.Empty;
            var textEl = slot.FindById(ItemSlotTextId);
            if (textEl != null)
            {
                textEl.Text = countText;
                textEl.Visible = stackCount > 1;
            }
            HideChild(slot, ItemSlotQuantityId);
            HideItemSlotOverlays(slot);

            var numeral = slot.FindById(ItemSlotNumeralId);
            if (numeral != null)
            {
                numeral.Text = null;
                if (shortcutNumeral > 0)
                {
                    var idx = shortcutNumeral - 1;
                    var arr = numeral.ShortcutNumeralTextures;
                    uint texId;
                    if (arr != null && arr.Length > 0)
                        texId = arr[Math.Min(idx, arr.Length - 1)];
                    else
                        texId = idx < 9 ? 0x060019EDu + (uint)idx : 0x060074D1u;
                    numeral.ImageTextureId = texId;
                    numeral.Visible = texId != 0;
                }
                else
                    numeral.Visible = false;
            }

            var dragEl = slot.FindById(ItemSlotDragAcceptId);
            if (dragEl != null)
            {
                if (dragAcceptState != 0 && dragAcceptState != DragAcceptStateNone)
                {
                    dragEl.Visible = true;
                    if (dragEl.HasState(dragAcceptState))
                        dragEl.SetState(dragAcceptState);
                }
                else
                    dragEl.Visible = false;
            }

            slot.TooltipText = tooltip;
        }

        private static void SetSlotBar(UiElement slot, uint barId, bool visible, float fraction)
        {
            var bar = slot.FindById(barId);
            if (bar == null)
                return;

            bar.Visible = visible;
            if (!visible)
                return;

            var clamped = Math.Clamp(fraction, 0f, 1f);
            bar.FillFraction = clamped;
            var fill = bar.FindById(2u);
            if (fill != null)
                fill.FillFraction = clamped;
        }

        private static void HideChild(UiElement parent, uint id)
        {
            var el = parent.FindById(id);
            if (el != null)
                el.Visible = false;
        }

        private void InitializeVisualState()
        {
            Visible = true;
            BlocksClicks = false;
            Alpha = 1f;
            MaxWidth = 0;
            MaxHeight = 0;
            MinWidth = 0;
            MinHeight = 0;
            DrawAfterChildren = false;
            TilingOffsetX = 0;
            TilingOffsetY = 0;
            FillFraction = 1f;
            MeterTargetFraction = null;
            MeterFrameMode = false;
            MeterMoveFill = false;
            MeterAnimate = false;
            MeterAnimDuration = 0f;
            MeterFrameTextures = null;
            MeterFrameDrawMode = 1u;
            meterAnimStart = 1f;
            meterAnimElapsed = 0.0;
            FillDirection = MeterDirectionLeft;
            ImageTextureId = 0;
            ImageDrawMode = 0;
            AlphaMaskTextureId = 0;
            Text = null;
            TextColorRuns = null;
            FontId = 0x40000000u;
            TextColor = UiColor.White;
            TextOneLine = false;
            TextEditable = false;
            TextSelectable = false;
            TruncateString = null;
            AutoTooltipOnTruncate = false;
            AutoTooltipText = null;
            SelectionStart = -1;
            SelectionEnd = -1;
            TextOutlineEnabled = false;
            TextOutlineColor = UiColor.Black;
            HorizontalJustification = 2u;
            VerticalJustification = 4u;
            MarginLeft = 0;
            MarginRight = 0;
            MarginTop = 0;
            MarginBottom = 0;
            TooltipText = null;
            TooltipEnabled = true;
            TooltipDelay = 0.25f;
            MenuListId = 0;
            MenuPopupElementId = 0;
            MenuPopupLayoutId = 0;
            MenuDisplayElementId = 0;
            MenuRowTemplateId = 0;
            MenuRowTemplateLayoutId = 0;
            ScrollbarDecButtonId = 0;
            ScrollbarIncButtonId = 0;
            ScrollbarIsHorizontal = false;
            ScrollbarHideDisabled = false;
            ScrollbarMoveToTouched = false;
            ScrollbarProportional = false;
            ScrollbarMinThumbSize = 0;
            ResizeEdges = 0;
            ButtonIsCheckBox = false;
            ButtonClickWhenDisabled = false;
            ButtonHotClick = false;
            ButtonHotClickDelay = 0.5f;
            ButtonHotClickRepeat = 0.125f;
            ShortcutNumeralTextures = null;
            ShortcutNumeralAltTextures = null;
            ShortcutNumeralEmptyTextures = null;
            PanelTabPairs = null;

            ApplyVisual(baseVisual);

            var initialState = StateId != 0 && stateVisuals.ContainsKey(StateId)
                ? StateId
                : stateVisuals.ContainsKey(StateNormal)
                    ? StateNormal
                    : stateVisuals.ContainsKey(StateTabUnselected) ? StateTabUnselected : 0u;
            if (initialState != 0 && stateVisuals.TryGetValue(initialState, out var sv))
            {
                StateId = initialState;
                ApplyVisual(sv);
                if (sv.PassToChildren)
                    foreach (var child in Children)
                        child.SetState(initialState);
            }
            UpdateMeterFrame();

            // Retail UIElement_Field (Type 3), tab hosts (Type 8), and CharGen page fields (0x10000039..3E) start mouse-transparent unless they block clicks or draw/press themselves, so overlapping containers never mask lower-Z sibling bars.
            var isContainerField = Type == 3u || Type == 8u || (Type >= 0x10000039u && Type <= 0x1000003Eu);
            if (isContainerField && !BlocksClicks && !HasPressedState && ImageTextureId == 0 && string.IsNullOrEmpty(Text) && string.IsNullOrEmpty(TooltipText) && Children.Count > 0)
                MouseVisible = false;
        }

        private static void MergeStateIntoVisual(StateVisual target, StateDesc state)
        {
            if (state.PassToChildren)
                target.PassToChildren = true;

            var hasAnim = false;
            foreach (var media in state.Media)
            {
                if (media.Type == MediaType.Image && media.File != 0)
                {
                    target.ImageTextureId = media.File;
                    target.ImageDrawMode = media.DrawMode;
                    target.AnimationFrames = null;
                    target.AnimationDuration = null;
                    target.AnimationLoops = false;
                }
                else if (media.Type == MediaType.Animation && media.Frames != null && media.Frames.Count > 0 && media.Frames[0] != 0)
                {
                    target.ImageTextureId = media.Frames[0];
                    target.ImageDrawMode = media.DrawMode;
                    target.AnimationFrames = media.Frames.ToArray();
                    target.AnimationDuration = media.Duration > 0f ? media.Duration : 1f;
                    hasAnim = true;
                }
                else if (media.Type == MediaType.Jump && hasAnim)
                    target.AnimationLoops = true;
                else if (media.Type == MediaType.Alpha && media.File != 0)
                {
                    // MediaType.Alpha is a mouse hit-test cutout mask only, never drawn.
                    target.AlphaMaskTextureId = media.File;
                }
                else if (media.Type == MediaType.Sound && (media.File != 0 || media.SType != 0))
                {
                    target.Sounds ??= new List<(uint, uint)>();
                    target.Sounds.Add((media.File, media.SType));
                }
                else if (media.Type == MediaType.Fade)
                {
                    target.FadeStartAlpha = Math.Clamp(media.StartAlpha, 0f, 1f);
                    target.FadeEndAlpha = Math.Clamp(media.EndAlpha, 0f, 1f);
                    target.FadeDuration = Math.Max(0f, media.Duration);
                }
            }

            if (state.Properties.TryGetValue(0x3Au, out var pDraggable))
                target.Draggable = pDraggable.ValueBool;

            if (state.Properties.TryGetValue(0x3Bu, out var pHidden))
                target.Visible = !pHidden.ValueBool;

            // Retail UIElement_ResizeBar border edge booleans: 0x2A Bottom, 0x2B Right, 0x2C Left, 0x2D Top.
            byte resizeEdges = target.ResizeEdges ?? 0;
            var hasResizeEdge = false;
            if (state.Properties.TryGetValue(0x2Au, out var pEdgeB))
            {
                hasResizeEdge = true;
                if (pEdgeB.ValueBool) resizeEdges |= ResizeEdgeBottom; else resizeEdges &= unchecked((byte)~ResizeEdgeBottom);
            }
            if (state.Properties.TryGetValue(0x2Bu, out var pEdgeR))
            {
                hasResizeEdge = true;
                if (pEdgeR.ValueBool) resizeEdges |= ResizeEdgeRight; else resizeEdges &= unchecked((byte)~ResizeEdgeRight);
            }
            if (state.Properties.TryGetValue(0x2Cu, out var pEdgeL))
            {
                hasResizeEdge = true;
                if (pEdgeL.ValueBool) resizeEdges |= ResizeEdgeLeft; else resizeEdges &= unchecked((byte)~ResizeEdgeLeft);
            }
            if (state.Properties.TryGetValue(0x2Du, out var pEdgeT))
            {
                hasResizeEdge = true;
                if (pEdgeT.ValueBool) resizeEdges |= ResizeEdgeTop; else resizeEdges &= unchecked((byte)~ResizeEdgeTop);
            }
            if (hasResizeEdge)
                target.ResizeEdges = resizeEdges;

            // Retail UIElement_Button properties: 0xB CheckBox, 0xC ClickWhenDisabled, 0xF HotClick, 0x10 Delay, 0x11 Repeat.
            if (state.Properties.TryGetValue(0xBu, out var pBtnCheck))
                target.ButtonIsCheckBox = pBtnCheck.ValueBool;
            if (state.Properties.TryGetValue(0xCu, out var pBtnClickDis))
                target.ButtonClickWhenDisabled = pBtnClickDis.ValueBool;
            if (state.Properties.TryGetValue(0xFu, out var pBtnHotClick))
                target.ButtonHotClick = pBtnHotClick.ValueBool;
            if (state.Properties.TryGetValue(0x10u, out var pBtnHotDelay) && pBtnHotDelay.ValueFloat >= 0f)
                target.ButtonHotClickDelay = pBtnHotDelay.ValueFloat;
            if (state.Properties.TryGetValue(0x11u, out var pBtnHotRepeat) && pBtnHotRepeat.ValueFloat > 0f)
                target.ButtonHotClickRepeat = pBtnHotRepeat.ValueFloat;

            // Retail UIElement::ResizeTo clamp limits: 0x3C maxHeight, 0x3D maxWidth, 0x3E minHeight, 0x3F minWidth.
            if (state.Properties.TryGetValue(0x3Cu, out var pMaxH))
                target.MaxHeight = pMaxH.ValueInt;
            if (state.Properties.TryGetValue(0x3Du, out var pMaxW))
                target.MaxWidth = pMaxW.ValueInt;
            if (state.Properties.TryGetValue(0x3Eu, out var pMinH))
                target.MinHeight = pMinH.ValueInt;
            if (state.Properties.TryGetValue(0x3Fu, out var pMinW))
                target.MinWidth = pMinW.ValueInt;

            if (state.Properties.TryGetValue(0x40u, out var pBlocksClicks))
                target.BlocksClicks = pBlocksClicks.ValueBool;

            if (state.Properties.TryGetValue(0x4Du, out var pAlpha))
                target.Alpha = Math.Clamp(pAlpha.ValueFloat, 0f, 1f);

            if (state.Properties.TryGetValue(0x53u, out var pDrawAfter))
                target.DrawAfterChildren = pDrawAfter.ValueBool;

            if (state.Properties.TryGetValue(0x54u, out var pTileX))
                target.TilingOffsetX = pTileX.ValueInt;
            if (state.Properties.TryGetValue(0x55u, out var pTileY))
                target.TilingOffsetY = pTileY.ValueInt;
            if (state.Properties.TryGetValue(0x56u, out var pTileStruct) && pTileStruct.PropertyType == BasePropertyType.Struct && pTileStruct.ValueStruct != null)
            {
                if (pTileStruct.ValueStruct.TryGetValue(0x54u, out var stx))
                    target.TilingOffsetX = stx.ValueInt;
                if (pTileStruct.ValueStruct.TryGetValue(0x55u, out var sty))
                    target.TilingOffsetY = sty.ValueInt;
            }

            // Retail UIElement_Meter properties: 0x66 target, 0x67 frameMode, 0x68 moveFill, 0x69 current, 0x6A animate(bool), 0x6B animDuration(sec), 0x6D frames, 0x6E frameDrawMode, 0x6F fillDir.
            if (state.Properties.TryGetValue(0x66u, out var pMeterTarget))
                target.MeterTargetPosition = pMeterTarget.ValueFloat;

            if (state.Properties.TryGetValue(0x67u, out var pMeterFrameMode))
                target.MeterFrameMode = pMeterFrameMode.ValueBool;

            if (state.Properties.TryGetValue(0x68u, out var pMeterMoveFill))
                target.MeterMoveFill = pMeterMoveFill.ValueBool;

            if (state.Properties.TryGetValue(0x69u, out var pMeterPos))
                target.MeterPosition = pMeterPos.ValueFloat;

            if (state.Properties.TryGetValue(0x6Au, out var pMeterAnimate))
                target.MeterAnimate = pMeterAnimate.ValueBool;

            if (state.Properties.TryGetValue(0x6Bu, out var pMeterAnimDur) && pMeterAnimDur.ValueFloat >= 0f)
                target.MeterAnimDuration = pMeterAnimDur.ValueFloat;

            if (state.Properties.TryGetValue(0x6Du, out var pMeterFrames))
                target.MeterFrameTextures = ExtractDataFileArray(pMeterFrames);

            if (state.Properties.TryGetValue(0x6Eu, out var pMeterFrameDrawMode))
                target.MeterFrameDrawMode = pMeterFrameDrawMode.ValueEnum != 0 ? pMeterFrameDrawMode.ValueEnum : (uint)pMeterFrameDrawMode.ValueInt;

            if (state.Properties.TryGetValue(0x6Fu, out var pMeterDir))
                target.MeterDirection = pMeterDir.ValueEnum != 0 ? pMeterDir.ValueEnum : (uint)pMeterDir.ValueInt;

            if (state.Properties.TryGetValue(0x1000000Eu, out var pSlotId))
                target.ItemSlotTemplateId = pSlotId.ValueEnum != 0 ? pSlotId.ValueEnum : (uint)pSlotId.ValueInt;

            if (state.Properties.TryGetValue(0x5Fu, out var pCols))
                target.ItemListColumns = pCols.ValueInt;

            if (state.Properties.TryGetValue(0x10000015u, out var pFixedSize))
                target.ItemListSlotCount = pFixedSize.ValueInt;

            if (state.Properties.TryGetValue(0x17u, out var pText) && pText.PropertyType == BasePropertyType.StringInfo && pText.ValueString != null)
            {
                var resolved = ResolveStringInfo(pText.ValueString);
                if (!string.IsNullOrEmpty(resolved))
                    target.Text = resolved;
            }

            // Retail UIElement_Text::OnSetAttribute uses 0x27 for Selectable (not 0x13).
            if (state.Properties.TryGetValue(0x27u, out var pSelectable))
                target.TextSelectable = pSelectable.ValueBool;
            if (state.Properties.TryGetValue(0x14u, out var pHJust))
                target.HorizontalJustification = pHJust.ValueEnum != 0 ? pHJust.ValueEnum : (uint)pHJust.ValueInt;
            if (state.Properties.TryGetValue(0x15u, out var pVJust))
                target.VerticalJustification = pVJust.ValueEnum != 0 ? pVJust.ValueEnum : (uint)pVJust.ValueInt;
            if (state.Properties.TryGetValue(0x16u, out var pEditable))
                target.TextEditable = pEditable.ValueBool;
            if (state.Properties.TryGetValue(0x20u, out var pOneLine))
                target.TextOneLine = pOneLine.ValueBool;
            if (state.Properties.TryGetValue(0xC7u, out var pTrunc) && pTrunc.PropertyType == BasePropertyType.StringInfo && pTrunc.ValueString != null)
            {
                var truncStr = ResolveStringInfo(pTrunc.ValueString);
                if (!string.IsNullOrEmpty(truncStr))
                    target.TruncateString = truncStr;
            }
            if (state.Properties.TryGetValue(0xD0u, out var pAutoTip))
                target.AutoTooltipOnTruncate = pAutoTip.ValueBool;

            // Retail margin attribute order: 0x23 Left, 0x24 Right, 0x25 Top, 0x26 Bottom.
            if (state.Properties.TryGetValue(0x23u, out var pML))
                target.MarginLeft = pML.ValueInt;
            if (state.Properties.TryGetValue(0x24u, out var pMR))
                target.MarginRight = pMR.ValueInt;
            if (state.Properties.TryGetValue(0x25u, out var pMT))
                target.MarginTop = pMT.ValueInt;
            if (state.Properties.TryGetValue(0x26u, out var pMB))
                target.MarginBottom = pMB.ValueInt;

            if (state.Properties.TryGetValue(0x1Au, out var pFont))
            {
                var fontDid = pFont.PropertyType == BasePropertyType.Array && pFont.ValueArray?.Count > 0
                    ? pFont.ValueArray[0].ValueDataFile
                    : pFont.ValueDataFile;
                if (fontDid != 0)
                    target.FontId = fontDid;
            }

            if (state.Properties.TryGetValue(0x1Bu, out var pColor))
            {
                var argb = pColor.PropertyType == BasePropertyType.Array && pColor.ValueArray?.Count > 0
                    ? pColor.ValueArray[0].ValueColor
                    : pColor.ValueColor;
                if (argb != 0)
                    target.TextColor = FromArgb(argb);
            }

            if (state.Properties.TryGetValue(0x21u, out var pOutline))
                target.TextOutlineEnabled = pOutline.ValueBool;

            if (state.Properties.TryGetValue(0x22u, out var pOutlineColor) && pOutlineColor.ValueColor != 0)
                target.TextOutlineColor = FromArgb(pOutlineColor.ValueColor);

            // Retail tooltip properties: 0x49 StringInfo text, 0x4B enabled, 0x50 per-element delay seconds.
            if (state.Properties.TryGetValue(0x49u, out var pTip) && pTip.PropertyType == BasePropertyType.StringInfo && pTip.ValueString != null)
            {
                var tip = ResolveStringInfo(pTip.ValueString);
                if (!string.IsNullOrEmpty(tip))
                    target.TooltipText = tip;
            }
            if (state.Properties.TryGetValue(0x4Bu, out var pTipOn))
                target.TooltipEnabled = pTipOn.ValueBool;
            if (state.Properties.TryGetValue(0x50u, out var pTipDelay) && pTipDelay.ValueFloat >= 0f)
                target.TooltipDelay = pTipDelay.ValueFloat;

            // Retail UIElement_Menu (Type 6) properties: 0x2 list, 0x6/0x7 popup, 0x8 display, 0x9/0xA row template.
            if (state.Properties.TryGetValue(0x2u, out var pMenuList))
                target.MenuListId = pMenuList.ValueEnum != 0 ? pMenuList.ValueEnum : (uint)pMenuList.ValueInt;
            if (state.Properties.TryGetValue(0x6u, out var pMenuPopup))
                target.MenuPopupElementId = pMenuPopup.ValueEnum != 0 ? pMenuPopup.ValueEnum : (uint)pMenuPopup.ValueInt;
            if (state.Properties.TryGetValue(0x7u, out var pMenuPopupLayout))
                target.MenuPopupLayoutId = pMenuPopupLayout.ValueDataFile;
            if (state.Properties.TryGetValue(0x8u, out var pMenuDisplay))
                target.MenuDisplayElementId = pMenuDisplay.ValueEnum != 0 ? pMenuDisplay.ValueEnum : (uint)pMenuDisplay.ValueInt;
            if (state.Properties.TryGetValue(0x9u, out var pMenuRow))
                target.MenuRowTemplateId = pMenuRow.ValueEnum != 0 ? pMenuRow.ValueEnum : (uint)pMenuRow.ValueInt;
            if (state.Properties.TryGetValue(0xAu, out var pMenuRowLayout))
                target.MenuRowTemplateLayoutId = pMenuRowLayout.ValueDataFile;

            // Retail UIElement_Scrollbar (Type 11) properties: 0x77 dec button, 0x78 inc button, 0x79 hideDisabled, 0x7B horizontal, 0x7C moveToTouched, 0x82 proportional, 0x89 minThumbSize.
            if (state.Properties.TryGetValue(0x77u, out var pScrollDec))
                target.ScrollbarDecButtonId = pScrollDec.ValueEnum != 0 ? pScrollDec.ValueEnum : (uint)pScrollDec.ValueInt;
            if (state.Properties.TryGetValue(0x78u, out var pScrollInc))
                target.ScrollbarIncButtonId = pScrollInc.ValueEnum != 0 ? pScrollInc.ValueEnum : (uint)pScrollInc.ValueInt;
            if (state.Properties.TryGetValue(0x79u, out var pScrollHideDis))
                target.ScrollbarHideDisabled = pScrollHideDis.ValueBool;
            if (state.Properties.TryGetValue(0x7Bu, out var pScrollHoriz))
                target.ScrollbarIsHorizontal = pScrollHoriz.ValueBool;
            if (state.Properties.TryGetValue(0x7Cu, out var pScrollTouch))
                target.ScrollbarMoveToTouched = pScrollTouch.ValueBool;
            if (state.Properties.TryGetValue(0x82u, out var pScrollProp))
                target.ScrollbarProportional = pScrollProp.ValueBool;
            if (state.Properties.TryGetValue(0x89u, out var pScrollMinThumb) && pScrollMinThumb.ValueInt > 0)
                target.ScrollbarMinThumbSize = pScrollMinThumb.ValueInt;

            // Retail UIElement_UIItem::SetShortcutNum numeral sprite arrays (0x10000042 normal, 0x10000043 alt, 0x1000005E empty).
            if (state.Properties.TryGetValue(0x10000042u, out var pNumNormal))
                target.ShortcutNumeralTextures = ExtractDataFileArray(pNumNormal);
            if (state.Properties.TryGetValue(0x10000043u, out var pNumAlt))
                target.ShortcutNumeralAltTextures = ExtractDataFileArray(pNumAlt);
            if (state.Properties.TryGetValue(0x1000005Eu, out var pNumEmpty))
                target.ShortcutNumeralEmptyTextures = ExtractDataFileArray(pNumEmpty);

            // Retail UIElement_Panel (Type 8) tab-to-page array: prop 46 (0x2E), items 47 (0x2F) with 48 tab, 49 page, 50 open.
            if (state.Properties.TryGetValue(46u, out var pTabPairs) && pTabPairs.PropertyType == BasePropertyType.Array && pTabPairs.ValueArray != null)
            {
                var pairs = new List<(uint TabId, uint PageId, bool DefaultOpen)>(pTabPairs.ValueArray.Count);
                foreach (var item in pTabPairs.ValueArray)
                {
                    if (item.PropertyType != BasePropertyType.Struct || item.ValueStruct == null)
                        continue;
                    if (!item.ValueStruct.TryGetValue(48u, out var pTab) || !item.ValueStruct.TryGetValue(49u, out var pPage))
                        continue;
                    var tabId = pTab.ValueEnum != 0 ? pTab.ValueEnum : (uint)pTab.ValueInt;
                    var pageId = pPage.ValueEnum != 0 ? pPage.ValueEnum : (uint)pPage.ValueInt;
                    var defaultOpen = item.ValueStruct.TryGetValue(50u, out var pOpen) && pOpen.ValueBool;
                    if (tabId != 0 && pageId != 0 && tabId != pageId)
                        pairs.Add((tabId, pageId, defaultOpen));
                }
                if (pairs.Count > 0)
                    target.PanelTabPairs = pairs;
            }
        }

        private static uint[] ExtractDataFileArray(BaseProperty prop)
        {
            if (prop == null || prop.PropertyType != BasePropertyType.Array || prop.ValueArray == null || prop.ValueArray.Count == 0)
                return null;

            var result = new uint[prop.ValueArray.Count];
            for (var i = 0; i < prop.ValueArray.Count; i++)
                result[i] = prop.ValueArray[i].ValueDataFile;
            return result;
        }

        private void ApplyVisual(StateVisual sv)
        {
            if (sv.ImageTextureId.HasValue)
                ImageTextureId = sv.ImageTextureId.Value;
            if (sv.ImageDrawMode.HasValue)
                ImageDrawMode = sv.ImageDrawMode.Value;
            if (sv.AnimationFrames != null)
            {
                AnimationFrames = sv.AnimationFrames;
                AnimationDuration = sv.AnimationDuration ?? 1f;
                AnimationLoops = sv.AnimationLoops;
                animationElapsed = 0.0;
            }
            else if (sv.ImageTextureId.HasValue)
            {
                AnimationFrames = null;
                AnimationDuration = 0f;
                AnimationLoops = false;
                animationElapsed = 0.0;
            }
            if (sv.FadeDuration.HasValue)
            {
                fadeStartAlpha = sv.FadeStartAlpha ?? Alpha;
                fadeEndAlpha = sv.FadeEndAlpha ?? 1f;
                fadeDuration = sv.FadeDuration.Value;
                fadeElapsed = 0.0;
                fadeActive = fadeDuration > 0f;
                Alpha = fadeActive ? fadeStartAlpha : fadeEndAlpha;
            }
            if (sv.AlphaMaskTextureId.HasValue)
                AlphaMaskTextureId = sv.AlphaMaskTextureId.Value;
            if (sv.Visible.HasValue)
                Visible = sv.Visible.Value;
            if (sv.BlocksClicks.HasValue)
                BlocksClicks = sv.BlocksClicks.Value;
            if (sv.Draggable.HasValue)
                Draggable = sv.Draggable.Value;
            if (sv.ResizeEdges.HasValue)
                ResizeEdges = sv.ResizeEdges.Value;
            if (sv.ButtonIsCheckBox.HasValue)
                ButtonIsCheckBox = sv.ButtonIsCheckBox.Value;
            if (sv.ButtonClickWhenDisabled.HasValue)
                ButtonClickWhenDisabled = sv.ButtonClickWhenDisabled.Value;
            if (sv.ButtonHotClick.HasValue)
                ButtonHotClick = sv.ButtonHotClick.Value;
            if (sv.ButtonHotClickDelay.HasValue)
                ButtonHotClickDelay = sv.ButtonHotClickDelay.Value;
            if (sv.ButtonHotClickRepeat.HasValue)
                ButtonHotClickRepeat = sv.ButtonHotClickRepeat.Value;
            if (sv.Alpha.HasValue)
                Alpha = sv.Alpha.Value;
            if (sv.MaxWidth.HasValue)
                MaxWidth = sv.MaxWidth.Value;
            if (sv.MaxHeight.HasValue)
                MaxHeight = sv.MaxHeight.Value;
            if (sv.MinWidth.HasValue)
                MinWidth = sv.MinWidth.Value;
            if (sv.MinHeight.HasValue)
                MinHeight = sv.MinHeight.Value;
            if (sv.DrawAfterChildren.HasValue)
                DrawAfterChildren = sv.DrawAfterChildren.Value;
            if (sv.TilingOffsetX.HasValue)
                TilingOffsetX = sv.TilingOffsetX.Value;
            if (sv.TilingOffsetY.HasValue)
                TilingOffsetY = sv.TilingOffsetY.Value;
            if (sv.MeterPosition.HasValue)
                FillFraction = sv.MeterPosition.Value;
            if (sv.MeterFrameMode.HasValue)
                MeterFrameMode = sv.MeterFrameMode.Value;
            if (sv.MeterMoveFill.HasValue)
                MeterMoveFill = sv.MeterMoveFill.Value;
            if (sv.MeterAnimate.HasValue)
                MeterAnimate = sv.MeterAnimate.Value;
            if (sv.MeterAnimDuration.HasValue)
                MeterAnimDuration = sv.MeterAnimDuration.Value;
            if (sv.MeterTargetPosition.HasValue)
                SetMeterTarget(sv.MeterTargetPosition.Value);
            if (sv.MeterFrameTextures != null)
                MeterFrameTextures = sv.MeterFrameTextures;
            if (sv.MeterFrameDrawMode.HasValue)
                MeterFrameDrawMode = sv.MeterFrameDrawMode.Value;
            if (sv.MeterDirection.HasValue && sv.MeterDirection.Value != 0)
                FillDirection = sv.MeterDirection.Value;
            if (sv.ItemSlotTemplateId.HasValue)
                ItemSlotTemplateId = sv.ItemSlotTemplateId.Value;
            if (sv.ItemListColumns.HasValue)
                ItemListColumns = sv.ItemListColumns.Value;
            if (sv.ItemListSlotCount.HasValue)
                ItemListSlotCount = sv.ItemListSlotCount.Value;
            if (sv.Text != null)
                Text = sv.Text;
            if (sv.FontId.HasValue)
                FontId = sv.FontId.Value;
            if (sv.TextColor.HasValue)
                TextColor = sv.TextColor.Value;
            if (sv.TextOneLine.HasValue)
                TextOneLine = sv.TextOneLine.Value;
            if (sv.TextEditable.HasValue)
                TextEditable = sv.TextEditable.Value;
            if (sv.TextSelectable.HasValue)
                TextSelectable = sv.TextSelectable.Value;
            if (sv.TruncateString != null)
                TruncateString = sv.TruncateString;
            if (sv.AutoTooltipOnTruncate.HasValue)
                AutoTooltipOnTruncate = sv.AutoTooltipOnTruncate.Value;
            if (sv.TextOutlineEnabled.HasValue)
                TextOutlineEnabled = sv.TextOutlineEnabled.Value;
            if (sv.TextOutlineColor.HasValue)
                TextOutlineColor = sv.TextOutlineColor.Value;
            if (sv.HorizontalJustification.HasValue)
                HorizontalJustification = sv.HorizontalJustification.Value;
            if (sv.VerticalJustification.HasValue)
                VerticalJustification = sv.VerticalJustification.Value;
            if (sv.MarginLeft.HasValue)
                MarginLeft = sv.MarginLeft.Value;
            if (sv.MarginRight.HasValue)
                MarginRight = sv.MarginRight.Value;
            if (sv.MarginTop.HasValue)
                MarginTop = sv.MarginTop.Value;
            if (sv.MarginBottom.HasValue)
                MarginBottom = sv.MarginBottom.Value;
            if (sv.TooltipText != null)
                TooltipText = sv.TooltipText;
            if (sv.TooltipEnabled.HasValue)
                TooltipEnabled = sv.TooltipEnabled.Value;
            if (sv.TooltipDelay.HasValue)
                TooltipDelay = sv.TooltipDelay.Value;
            if (sv.MenuListId.HasValue)
                MenuListId = sv.MenuListId.Value;
            if (sv.MenuPopupElementId.HasValue)
                MenuPopupElementId = sv.MenuPopupElementId.Value;
            if (sv.MenuPopupLayoutId.HasValue)
                MenuPopupLayoutId = sv.MenuPopupLayoutId.Value;
            if (sv.MenuDisplayElementId.HasValue)
                MenuDisplayElementId = sv.MenuDisplayElementId.Value;
            if (sv.MenuRowTemplateId.HasValue)
                MenuRowTemplateId = sv.MenuRowTemplateId.Value;
            if (sv.MenuRowTemplateLayoutId.HasValue)
                MenuRowTemplateLayoutId = sv.MenuRowTemplateLayoutId.Value;
            if (sv.ScrollbarDecButtonId.HasValue)
                ScrollbarDecButtonId = sv.ScrollbarDecButtonId.Value;
            if (sv.ScrollbarIncButtonId.HasValue)
                ScrollbarIncButtonId = sv.ScrollbarIncButtonId.Value;
            if (sv.ScrollbarIsHorizontal.HasValue)
                ScrollbarIsHorizontal = sv.ScrollbarIsHorizontal.Value;
            if (sv.ScrollbarHideDisabled.HasValue)
                ScrollbarHideDisabled = sv.ScrollbarHideDisabled.Value;
            if (sv.ScrollbarMoveToTouched.HasValue)
                ScrollbarMoveToTouched = sv.ScrollbarMoveToTouched.Value;
            if (sv.ScrollbarProportional.HasValue)
                ScrollbarProportional = sv.ScrollbarProportional.Value;
            if (sv.ScrollbarMinThumbSize.HasValue)
                ScrollbarMinThumbSize = sv.ScrollbarMinThumbSize.Value;
            if (sv.ShortcutNumeralTextures != null)
                ShortcutNumeralTextures = sv.ShortcutNumeralTextures;
            if (sv.ShortcutNumeralAltTextures != null)
                ShortcutNumeralAltTextures = sv.ShortcutNumeralAltTextures;
            if (sv.ShortcutNumeralEmptyTextures != null)
                ShortcutNumeralEmptyTextures = sv.ShortcutNumeralEmptyTextures;
            if (sv.PanelTabPairs != null)
                PanelTabPairs = sv.PanelTabPairs;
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

        // Retail StringInfo::InqString order: PSUtils::TrimExcessSpaces (strip leading whitespace + collapse space/tab runs unless {{keepspaces}}) before StringTableMetaLanguage::UnescapeString (\n/\r/\t/\q).
        public static string NormalizeRetailStringTableText(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return raw;

            const string KeepSpacesTag = "{{keepspaces}}";
            var keepSpaces = raw.IndexOf(KeepSpacesTag, StringComparison.OrdinalIgnoreCase) >= 0;
            var source = keepSpaces ? raw.Replace(KeepSpacesTag, string.Empty, StringComparison.OrdinalIgnoreCase) : raw;

            string trimmed;
            if (keepSpaces)
                trimmed = source;
            else
            {
                var start = 0;
                while (start < source.Length && (source[start] == ' ' || source[start] == '\t' || source[start] == '\n' || source[start] == '\r' || source[start] == '\f'))
                    start++;

                var trimSb = new System.Text.StringBuilder(source.Length - start);
                var prevSpace = false;
                for (var i = start; i < source.Length; i++)
                {
                    var ch = source[i];
                    if (ch == ' ' || ch == '\t')
                    {
                        if (!prevSpace)
                            trimSb.Append(ch);
                        prevSpace = true;
                    }
                    else
                    {
                        trimSb.Append(ch);
                        prevSpace = false;
                    }
                }
                trimmed = trimSb.ToString();
            }

            var sb = new System.Text.StringBuilder(trimmed.Length);
            for (var i = 0; i < trimmed.Length; i++)
            {
                var ch = trimmed[i];
                if (ch == '\\' && i + 1 < trimmed.Length)
                {
                    var next = trimmed[i + 1];
                    char unescaped = next switch
                    {
                        'n' => '\n',
                        'r' => '\r',
                        't' => '\t',
                        'q' => '"',
                        '[' or ']' or '!' or '{' or '}' or '#' or '\\' or '|' or '^' or '$' => next,
                        _ => '\0'
                    };
                    if (unescaped != '\0')
                    {
                        sb.Append(unescaped);
                        i++;
                        continue;
                    }
                }
                sb.Append(ch);
            }
            return sb.ToString();
        }

        private static string ResolveStringInfo(StringInfo info)
        {
            if (info == null || info.TableId == 0 || info.StringId == 0 || DatManager.LanguageDat == null)
                return null;

            if (!StringTableCache.TryGetValue(info.TableId, out var map))
            {
                map = new Dictionary<uint, string>();
                if (DatManager.LanguageDat.AllFiles.ContainsKey(info.TableId))
                {
                    var table = DatManager.LanguageDat.ReadFromDat<StringTable>(info.TableId);
                    foreach (var entry in table.StringTableData)
                        if (entry.Strings.Count > 0)
                            map[entry.Id] = NormalizeRetailStringTableText(string.Concat(entry.Strings));
                }
                StringTableCache[info.TableId] = map;
            }

            return map.TryGetValue(info.StringId, out var text) ? text : null;
        }

        private static UiColor FromArgb(uint argb)
        {
            var a = (byte)(argb >> 24);
            if (a == 0)
                a = 255;
            return new UiColor((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, a);
        }

        /// <summary>
        /// Resolves this element and its subtree for a parent rect resized from (<paramref name="origParentW"/>, <paramref name="origParentH"/>).
        /// </summary>
        public void Layout(UiRect parentBounds, int origParentW, int origParentH)
        {
            if (!Visible)
                return;

            var rel = UiAnchor.Resolve(
                AuthoredX, AuthoredY, AuthoredWidth, AuthoredHeight,
                LeftEdge, TopEdge, RightEdge, BottomEdge,
                origParentW, origParentH,
                parentBounds.Width, parentBounds.Height);
            Bounds = new UiRect(parentBounds.X + rel.X, parentBounds.Y + rel.Y, rel.Width, rel.Height);

            var childOrigW = AuthoredWidth > 0 ? AuthoredWidth : Bounds.Width;
            var childOrigH = AuthoredHeight > 0 ? AuthoredHeight : Bounds.Height;
            for (var i = 0; i < Children.Count; i++)
                Children[i].Layout(Bounds, childOrigW, childOrigH);
        }

        /// <summary>
        /// Returns the frontmost visible element under (<paramref name="x"/>, <paramref name="y"/>); lower ZLevel is frontmost (disabled controls still absorb hit-tests per retail).
        /// </summary>
        public UiElement HitTest(int x, int y)
        {
            if (!Visible)
                return null;

            if (ClipChildren && !Bounds.Contains(x, y))
                return null;

            // Hit-test in exact reverse of draw order so later equal-ZLevel siblings (drawn on top) receive clicks first.
            var drawOrder = GetDrawOrderChildren();
            for (var i = drawOrder.Count - 1; i >= 0; i--)
            {
                var hit = drawOrder[i].HitTest(x, y);
                if (hit != null)
                    return hit;
            }

            // Retail MouseHitTester::Recurse stops on m_bIsMouseVisible || ShouldBlockClicks (0x40).
            return (MouseVisible || BlocksClicks) && Bounds.Contains(x, y) ? this : null;
        }

        private List<UiElement> GetDrawOrderChildren()
        {
            var count = Children.Count;
            if (count <= 1)
                return Children;

            var alreadySorted = true;
            for (var i = 1; i < count; i++)
            {
                var prev = Children[i - 1];
                var curr = Children[i];
                if (prev.ZLevel < curr.ZLevel || (prev.ZLevel == curr.ZLevel && prev.UiReadOrder > curr.UiReadOrder))
                {
                    alreadySorted = false;
                    break;
                }
            }
            if (alreadySorted)
                return Children;

            drawOrderScratch ??= new List<UiElement>(count);
            drawOrderScratch.Clear();
            for (var i = 0; i < count; i++)
                drawOrderScratch.Add(Children[i]);

            for (var i = 1; i < count; i++)
            {
                var key = drawOrderScratch[i];
                var j = i - 1;
                while (j >= 0 && (drawOrderScratch[j].ZLevel < key.ZLevel || (drawOrderScratch[j].ZLevel == key.ZLevel && drawOrderScratch[j].UiReadOrder > key.UiReadOrder)))
                {
                    drawOrderScratch[j + 1] = drawOrderScratch[j];
                    j--;
                }
                drawOrderScratch[j + 1] = key;
            }
            return drawOrderScratch;
        }

        public void EmitDraws(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> getFont, UiRect clip)
        {
            if (!Visible)
                return;

            // Retail UIRegion::DrawChildren clips every region and its descendants to its own Bounds; UIRegion.Alpha modulates only this region's image, never hiding children.
            var effectiveClip = Bounds.Width > 0 && Bounds.Height > 0 ? clip.Intersect(Bounds) : clip;
            if (effectiveClip.IsEmpty)
                return;

            if (DrawAfterChildren)
            {
                EmitChildren(list, getTextureSize, getFont, effectiveClip);
                EmitSelf(list, getTextureSize, getFont, effectiveClip);
            }
            else
            {
                EmitSelf(list, getTextureSize, getFont, effectiveClip);
                EmitChildren(list, getTextureSize, getFont, effectiveClip);
            }

            PostCustomDraw?.Invoke(this, list, effectiveClip);
        }

        private void EmitSelf(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> getFont, UiRect effectiveClip)
        {
            if (BackgroundColor.A > 0)
                list.AddSolid(Bounds, BackgroundColor.WithAlpha(Alpha), effectiveClip);

            var hasMeterChild = false;
            for (var i = 0; i < Children.Count; i++)
                if (Children[i].ElementId == 2u)
                {
                    hasMeterChild = true;
                    break;
                }
            var isFrameMeter = MeterFrameMode && MeterFrameTextures != null && MeterFrameTextures.Length > 0;
            if (ImageTextureId != 0 && (hasMeterChild || isFrameMeter || FillFraction > 0f))
            {
                var (tw, th) = getTextureSize(ImageTextureId);
                if (tw > 0 && th > 0)
                {
                    var drawClip = effectiveClip;
                    if (!hasMeterChild && !isFrameMeter && FillFraction < 1f)
                        drawClip = effectiveClip.Intersect(ComputeMeterClip(Bounds, FillFraction, FillDirection));
                    // Retail UIRegion::SetImageByDID (acclient.c:674249): DrawMode 1 -> Blit_Normal (0, opaque), 2 -> Blit_3Alpha (1), 3 -> Blit_4Alpha (2); unset (0) defaults to Blit_4Alpha for programmatic sprites.
                    var blitMode = ImageDrawMode switch
                    {
                        1u => (byte)0,
                        2u => (byte)1,
                        _ => (byte)2
                    };
                    var alphaByte = (byte)Math.Clamp((int)(Alpha * 255f), 0, 255);
                    if (!drawClip.IsEmpty && alphaByte > 0)
                    {
                        var imgColor = blitMode == 0 ? UiColor.White : UiColor.White.WithAlpha(Alpha);
                        list.AddNativeTiled(ImageTextureId, tw, th, Bounds, imgColor, drawClip, TilingOffsetX, TilingOffsetY, blitMode);
                    }
                }
            }

            if (BorderColor.A > 0 && Bounds.Width >= 2 && Bounds.Height >= 2)
            {
                var bc = BorderColor.WithAlpha(Alpha);
                list.AddSolid(new UiRect(Bounds.X, Bounds.Y, Bounds.Width, 1), bc, effectiveClip);
                list.AddSolid(new UiRect(Bounds.X, Bounds.Bottom - 1, Bounds.Width, 1), bc, effectiveClip);
                list.AddSolid(new UiRect(Bounds.X, Bounds.Y, 1, Bounds.Height), bc, effectiveClip);
                list.AddSolid(new UiRect(Bounds.Right - 1, Bounds.Y, 1, Bounds.Height), bc, effectiveClip);
            }

            CustomDraw?.Invoke(this, list, effectiveClip);

            if (string.IsNullOrEmpty(Text))
            {
                AutoTooltipText = null;
                if (Type == 12u)
                {
                    MaxTextScrollPx = 0;
                    TextScrollOffsetPx = 0;
                    var emptySb = FindTextScrollbar();
                    if (emptySb != null)
                        emptySb.Visible = false;
                }
            }
            else
            {
                var font = getFont(FontId);
                if (font != null)
                {
                    // Retail UIElement_Text::DetermineMarginValues (acclient.c:161057): clamp margins to box dimensions.
                    var mt = Math.Min(Math.Max(0, MarginTop > 0 ? MarginTop : TextPaddingY), Math.Max(0, Bounds.Height));
                    var mb = Math.Min(Math.Max(0, MarginBottom > 0 ? MarginBottom : TextPaddingY), Math.Max(0, Bounds.Height - mt));
                    var ml = Math.Min(Math.Max(0, MarginLeft > 0 ? MarginLeft : TextPaddingX), Math.Max(0, Bounds.Width));
                    var mr = Math.Min(Math.Max(0, MarginRight > 0 ? MarginRight : TextPaddingX), Math.Max(0, Bounds.Width - ml));
                    var availW = Math.Max(0, Bounds.Width - ml - mr);
                    var availH = Math.Max(0, Bounds.Height - mt - mb);
                    var wrappedLines = font.WrapLinesIntoScratch(Text, availW, TextOneLine);
                    var (_, th) = font.MeasureWrappedLines(wrappedLines);

                    var truncLine = -1;
                    var truncChar = -1;
                    var truncWidth = 0;
                    if (!string.IsNullOrEmpty(TruncateString) && !TextEditable && !TextSelectable)
                        (truncLine, truncChar, truncWidth) = font.ComputeTruncationFromLines(Text, wrappedLines, availW, availH, TextOneLine, TruncateString);
                    AutoTooltipText = AutoTooltipOnTruncate && truncLine >= 0 ? Text : null;
                    if (AutoTooltipText != null)
                        TooltipEnabled = true;

                    var scrollY = 0;
                    if (!TextOneLine && Type == 12u)
                    {
                        var sb = FindTextScrollbar();
                        if (sb != null)
                        {
                            if (th > availH && availH > 0)
                            {
                                MaxTextScrollPx = Math.Max(0, th - availH);
                                TextScrollOffsetPx = Math.Clamp(TextScrollOffsetPx, 0, MaxTextScrollPx);
                                scrollY = TextScrollOffsetPx;
                                sb.Visible = true;
                                SyncVerticalScrollbarThumb(sb, TextScrollOffsetPx, MaxTextScrollPx, availH);
                            }
                            else
                            {
                                MaxTextScrollPx = 0;
                                TextScrollOffsetPx = 0;
                                sb.Visible = false;
                            }
                        }
                        else
                        {
                            MaxTextScrollPx = 0;
                            TextScrollOffsetPx = 0;
                        }
                    }

                    // Retail UIElement_Text::DrawSelf (acclient.c:162500-162555) clips glyphs to full Bounds (never margin-inset),
                    // passes max(scrollableHeight, fontHeight) including top+bottom margins to CalcJustification, and does not modulate glyph alpha by UIRegion.Alpha.
                    var textClip = effectiveClip.Intersect(Bounds);
                    if (!textClip.IsEmpty)
                    {
                        var scrollableH = th + mt + mb;
                        var paperH = Math.Max(scrollableH, Bounds.Height);
                        var contentArg = Math.Max(scrollableH, font.LineHeight);
                        var oy = CalcJustification(paperH - mt - mb, contentArg, VerticalJustification) - scrollY;
                        var outline = TextOutlineEnabled && TextOutlineColor.HasValue ? TextOutlineColor.Value : (UiColor?)null;
                        font.EmitTextFromLines(
                            list, Text, wrappedLines, Bounds.X + ml, Bounds.Y + mt + oy, availW, TextColor, outline, textClip,
                            HorizontalJustification, TextColorRuns,
                            SelectionStart, SelectionEnd, TruncateString, truncLine, truncChar, truncWidth);
                    }
                }
            }
        }

        /// <summary>
        /// Advances retail MediaType.Animation frame loops and smooth UIElement_Meter target fills across this subtree.
        /// </summary>
        public void UpdateAnimations(double dt)
        {
            if (dt <= 0.0 || !Visible)
                return;

            if (AnimationFrames != null && AnimationFrames.Length > 1 && AnimationDuration > 0f)
            {
                animationElapsed += dt;
                if (AnimationLoops)
                    animationElapsed %= AnimationDuration;
                else if (animationElapsed > AnimationDuration)
                    animationElapsed = AnimationDuration;

                var t = Math.Clamp((float)(animationElapsed / AnimationDuration), 0f, 1f);
                var idx = Math.Clamp((int)((AnimationFrames.Length - 1) * t + 0.5f), 0, AnimationFrames.Length - 1);
                var frameTex = AnimationFrames[idx];
                if (frameTex != 0)
                    ImageTextureId = frameTex;
            }

            if (fadeActive && fadeDuration > 0f)
            {
                fadeElapsed += dt;
                var t = Math.Clamp((float)(fadeElapsed / fadeDuration), 0f, 1f);
                Alpha = fadeStartAlpha + (fadeEndAlpha - fadeStartAlpha) * t;
                if (t >= 1f)
                    fadeActive = false;
            }

            if (MeterTargetFraction.HasValue)
            {
                var target = Math.Clamp(MeterTargetFraction.Value, 0f, 1f);
                if (MeterAnimate && MeterAnimDuration > 0f)
                {
                    meterAnimElapsed += dt;
                    var t = Math.Clamp((float)(meterAnimElapsed / MeterAnimDuration), 0f, 1f);
                    FillFraction = meterAnimStart + (target - meterAnimStart) * t;
                    if (t >= 1f)
                        MeterTargetFraction = null;
                }
                else
                {
                    FillFraction = target;
                    MeterTargetFraction = null;
                }
            }

            UpdateMeterFrame();

            for (var i = 0; i < Children.Count; i++)
                Children[i].UpdateAnimations(dt);
        }

        /// <summary>
        /// Updates a button's retail visual state (Disabled, Pressed, Hover, Selected, or Normal) when those states exist on the element.
        /// Retail UIElement_Button::UpdateState_ shows Hover (2/7) when pressed and dragged off, and Pressed (3/8) only while pressed and hovered.
        /// </summary>
        public void SyncButtonState(bool enabled, bool hovered, bool pressed, bool selected = false)
        {
            Enabled = enabled;
            uint targetState;
            if (!enabled)
            {
                if (HasState(StateDisabled))
                    targetState = StateDisabled;
                else if (selected && HasState(StateSelected))
                    targetState = StateSelected;
                else if (HasState(StateNormal))
                    targetState = StateNormal;
                else
                    return;
            }
            else if (pressed && hovered && selected && HasState(StateSelectedPressed))
                targetState = StateSelectedPressed;
            else if (pressed && hovered && HasState(StatePressed))
                targetState = StatePressed;
            else if ((hovered || pressed) && selected && HasState(StateSelectedHover))
                targetState = StateSelectedHover;
            else if ((hovered || pressed) && HasState(StateHover))
                targetState = StateHover;
            else if (selected && HasState(StateSelected))
                targetState = StateSelected;
            else if (HasState(StateNormal))
                targetState = StateNormal;
            else
                return;

            if (StateId != targetState)
                SetState(targetState);
        }

        /// <summary>
        /// Reads cached string parts for <paramref name="stringId"/> from <paramref name="tableId"/> in the loaded language DAT (with literal <c>\n</c> unescaped), or null if absent.
        /// </summary>
        public static IReadOnlyList<string> ResolveStringTableParts(uint tableId, uint stringId)
        {
            if (DatManager.LanguageDat == null)
                return null;

            if (!StringTablePartsCache.TryGetValue(tableId, out var map))
            {
                map = new Dictionary<uint, string[]>();
                if (DatManager.LanguageDat.AllFiles.ContainsKey(tableId))
                {
                    var table = DatManager.LanguageDat.ReadFromDat<StringTable>(tableId);
                    if (table?.StringTableData != null)
                        foreach (var entry in table.StringTableData)
                            if (entry.Strings != null && entry.Strings.Count > 0)
                            {
                                var arr = new string[entry.Strings.Count];
                                for (var i = 0; i < arr.Length; i++)
                                    arr[i] = NormalizeRetailStringTableText(entry.Strings[i] ?? string.Empty);
                                map[entry.Id] = arr;
                            }
                }
                StringTablePartsCache[tableId] = map;
            }

            return map.TryGetValue(stringId, out var parts) ? parts : null;
        }

        public static string ResolveStringTableText(uint tableId, uint stringId, string fallback = null)
        {
            var parts = ResolveStringTableParts(tableId, stringId);
            if (parts == null || parts.Count == 0)
                return fallback;

            return string.Concat(parts);
        }

        private void EmitChildren(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> getFont, UiRect effectiveClip)
        {
            if (Children.Count == 0)
                return;

            // Draw back-to-front: higher ZLevel drawn first, lower ZLevel (-1) drawn last (on top); tie-break by UiReadOrder.
            var drawOrder = GetDrawOrderChildren();
            for (var i = 0; i < drawOrder.Count; i++)
            {
                var child = drawOrder[i];
                var childClip = effectiveClip;
                if (child.ElementId == 2u && FillFraction < 1f)
                {
                    if (MeterMoveFill)
                    {
                        var savedBounds = child.Bounds;
                        // Retail UIElement_Meter::UpdateChild shifts child 2 by parent meter Bounds dimensions, not child bounds.
                        child.Bounds = ComputeMeterMovedBounds(savedBounds, Bounds, FillFraction, FillDirection);
                        childClip = effectiveClip.Intersect(savedBounds);
                        if (!childClip.IsEmpty)
                            child.EmitDraws(list, getTextureSize, getFont, childClip);
                        child.Bounds = savedBounds;
                        continue;
                    }
                    childClip = effectiveClip.Intersect(ComputeMeterClip(child.Bounds, FillFraction, FillDirection));
                }
                if (!childClip.IsEmpty)
                    child.EmitDraws(list, getTextureSize, getFont, childClip);
            }
        }

        private static UiRect ComputeMeterMovedBounds(UiRect rect, UiRect meterBounds, float fraction, uint direction)
        {
            var l = Math.Clamp(fraction, 0f, 1f);
            var spanW = meterBounds.Width > 0 ? meterBounds.Width : rect.Width;
            var spanH = meterBounds.Height > 0 ? meterBounds.Height : rect.Height;
            return direction switch
            {
                MeterDirectionTop => new UiRect(rect.X, rect.Y - (int)(spanH * (1f - l)), rect.Width, rect.Height),
                MeterDirectionRight => new UiRect(rect.X + (int)(spanW * (1f - l)), rect.Y, rect.Width, rect.Height),
                MeterDirectionBottom => new UiRect(rect.X, rect.Y + (int)(spanH * (1f - l)), rect.Width, rect.Height),
                _ => new UiRect(rect.X - (int)(spanW * (1f - l)), rect.Y, rect.Width, rect.Height)
            };
        }

        // Retail UIElement_Meter::DrawChildren (acclient.c:172694): clips fill rect in direction 1=L, 2=T, 3=R, 4=B.
        private static UiRect ComputeMeterClip(UiRect rect, float fraction, uint direction)
        {
            var l = Math.Clamp(fraction, 0f, 1f);
            if (l <= 0f)
                return new UiRect(rect.X, rect.Y, 0, 0);
            if (l >= 1f)
                return rect;

            return direction switch
            {
                MeterDirectionTop => new UiRect(rect.X, rect.Y, rect.Width, (int)(rect.Height * l)),
                MeterDirectionRight => new UiRect(rect.X + (int)(rect.Width * (1f - l)), rect.Y, (int)(rect.Width * l), rect.Height),
                MeterDirectionBottom => new UiRect(rect.X, rect.Y + (int)(rect.Height * (1f - l)), rect.Width, (int)(rect.Height * l)),
                _ => new UiRect(rect.X, rect.Y, (int)(rect.Width * l), rect.Height)
            };
        }
    }
}
