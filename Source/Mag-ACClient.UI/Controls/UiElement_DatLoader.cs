using System;
using System.Collections.Generic;
using System.Linq;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public sealed partial class UiElement
    {
        // retail: the IntrusiveHashTable sizes that a dat bucket size index selects
        private static readonly uint[] ChildBucketCounts = { 11, 23, 47, 89, 191, 383, 761, 1531, 3067, 6143 };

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
            el.LayoutId = currentLayout?.Id ?? 0;
            el.InitializeVisualState();
            return el;
        }

        // Retail ElementDesc::Incorporate (acclient.c:691494): overlays derived geometry/edges/states/children and re-anchors untouched base children on size change.
        private static void IncorporateDesc(UiElement el, ElementDesc desc, LayoutDesc currentLayout, int childDepth, bool isFresh)
        {
            var oldW = el.AuthoredWidth;
            var oldH = el.AuthoredHeight;
            var flags = desc.UiIncorporationFlags;

            if (desc.BaseElement != 0)
                el.baseRef = (desc.BaseLayout, desc.BaseElement);
            if (desc.ElementId != 0 || isFresh)
                el.ElementId = desc.ElementId;
            el.UiReadOrder = desc.UiReadOrder;
            if (isFresh || desc.Type != 0)
                el.Type = desc.Type;
            if (isFresh || desc.DefaultState != 0)
                el.StateId = desc.DefaultState;
            if (isFresh || desc.Type != 0)
                el.childBucketCount = ChildBucketCounts[desc.ChildrenBucketSizeIndex];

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
                        // retail: ElementDesc::Incorporate keeps what an inherited child was given, so only another base starts it over
                        if (childDesc.BaseElement != 0 && childDesc.Type == 0 && existing.baseRef != (childDesc.BaseLayout, childDesc.BaseElement))
                        {
                            var replaced = FromElementDesc(childDesc, currentLayout, baseDepth: 0, childDepth: childDepth + 1);
                            replaced.creationOrder = existing.creationOrder;
                            el.ReplaceChild(el.Children.IndexOf(existing), replaced);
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
                        // retail: ElementDesc::Incorporate puts an added child at the head of its bucket, ahead of the base's
                        created.creationOrder = childDesc.ElementId % el.childBucketCount * 2 + (isFresh ? 1u : 0u);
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
            var current = new AnchoredBox(
                node.AuthoredX, node.AuthoredY, beforeW, beforeH,
                node.LeftEdge, node.TopEdge, node.RightEdge, node.BottomEdge,
                oldParentW, oldParentH);
            if (current != node.anchorResult)
                node.anchorSource = current;

            var source = node.anchorSource;
            var resolved = UiAnchor.Resolve(
                source.X, source.Y, source.Width, source.Height,
                source.LeftEdge, source.TopEdge, source.RightEdge, source.BottomEdge,
                source.ParentWidth, source.ParentHeight,
                newParentW, newParentH);
            node.AuthoredX = resolved.X;
            node.AuthoredY = resolved.Y;
            node.AuthoredWidth = resolved.Width;
            node.AuthoredHeight = resolved.Height;
            node.anchorResult = current with
            {
                X = resolved.X, Y = resolved.Y, Width = resolved.Width, Height = resolved.Height,
                ParentWidth = newParentW, ParentHeight = newParentH
            };

            if (node.Type == ItemListElementType && node.ItemSlotTemplateId != 0 && node.Children.Count > 0)
            {
                node.ReflowItemListSlots();
                return;
            }

            foreach (var child in node.Children)
                ReanchorSubtree(child, beforeW, beforeH, node.AuthoredWidth, node.AuthoredHeight);
        }

        /// <summary>
        /// A size kept within the retail <c>0x3C..0x3F</c> max/min limits.
        /// </summary>
        public (int Width, int Height) ClampSize(int width, int height)
        {
            if (MaxWidth > 0 && width > MaxWidth)
                width = MaxWidth;
            if (MaxHeight > 0 && height > MaxHeight)
                height = MaxHeight;
            if (MinWidth > 0 && width < MinWidth)
                width = MinWidth;
            if (MinHeight > 0 && height < MinHeight)
                height = MinHeight;

            return (width, height);
        }

        /// <summary>
        /// Resizes this element's authored dimensions (clamped to retail <c>0x3C..0x3F</c> max/min limits) and re-anchors all descendant elements using their retail edge rules.
        /// </summary>
        public void ResizeAuthored(int newWidth, int newHeight)
        {
            (newWidth, newHeight) = ClampSize(newWidth, newHeight);

            var oldW = AuthoredWidth;
            var oldH = AuthoredHeight;
            if (oldW == newWidth && oldH == newHeight)
                return;

            AuthoredWidth = newWidth;
            AuthoredHeight = newHeight;
            foreach (var child in Children)
                ReanchorSubtree(child, oldW, oldH, newWidth, newHeight);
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
            fillFraction = 1f;
            fillSetByOwner = false;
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
            tooltipText = null;
            tooltipSetByOwner = false;
            TooltipEnabled = true;
            TooltipRootId = 0;
            TooltipLayoutId = 0;
            TooltipDelay = null;
            MenuListId = 0;
            MenuCentersPopup = false;
            MenuOpensUpward = false;
            ListFillsRowsFirst = false;
            MenuPopupElementId = 0;
            MenuPopupLayoutId = 0;
            MenuDisplayElementId = 0;
            MenuRowTemplateId = 0;
            MenuRowTemplateLayoutId = 0;
            ScrollbarDecButtonId = 0;
            ScrollbarIncButtonId = 0;
            ScrollbarIsHorizontal = false;
            ScrollbarHideDisabled = false;
            ScrollbarGhostWhenDisabled = false;
            ScrollbarMoveToTouched = false;
            ScrollbarProportional = false;
            ScrollbarMinThumbSize = 0;
            ResizeEdges = 0;
            ButtonIsCheckBox = false;
            ButtonClickWhenDisabled = false;
            ButtonHotClick = false;
            ButtonHotClickDelay = null;
            ButtonHotClickRepeat = null;
            ShortcutNumeralTextures = null;
            ShortcutNumeralAltTextures = null;
            ShortcutNumeralEmptyTextures = null;
            PanelTabPairs = null;
            InputAction = 0;
            ScrollbarId = 0;
            HorizontalScrollbarId = 0;
            TooltipTextId = 0;
            GameElementIds = null;
            GameDataIds = null;
            ActionKeyCellIds = null;
            RowTemplates = null;
            BoardPieceTextures = null;

            var first = stateVisuals.GetValueOrDefault(StateId);
            // retail: UIElement::Initialize sets the base's properties after those of the first state
            ApplyReadProperties(NoVisual, NoVisual, first ?? baseVisual);
            ApplySetProperties(NoVisual, NoVisual, baseVisual, first ?? baseVisual);
            earlySounds = null;
            StartMedia(baseVisual.Media);
            if (first != null)
            {
                StartMedia(first.Media);
                if (first.PassToChildren)
                    foreach (var child in Children)
                        child.SetState(StateId);
            }
            else
            {
                StateId = 0;
                // what a button or tab turns to once it is made
                SetState(HasState(StateNormal) ? StateNormal : StateTabUnselected);
            }
            UpdateMeterFrame();

            // Retail UIElement_Field (Type 3), tab hosts (Type 8), and CharGen page fields (0x10000039..3E) start mouse-transparent unless they block clicks or draw/press themselves, so overlapping containers never mask lower-Z sibling bars.
            var isContainerField = Type == 3u || Type == 8u || (Type >= 0x10000039u && Type <= 0x1000003Eu);
            if (isContainerField && !BlocksClicks && !HasPressedState && ImageTextureId == 0 && string.IsNullOrEmpty(Text) && string.IsNullOrEmpty(TooltipText) && Children.Count > 0)
                MouseVisible = false;

            // A button's pieces leave the mouse to it: hovered alone, one lights by itself and keeps that look after the button is ghosted.
            if (HasPressedState && stateVisuals.Values.Any(v => v.PassToChildren))
                foreach (var child in Children)
                    if (child.Type == 3u && !child.BlocksClicks && child.Children.Count == 0 && string.IsNullOrEmpty(child.Text) && string.IsNullOrEmpty(child.TooltipText))
                        child.MouseVisible = false;
        }

        private static readonly (uint Property, byte Edge)[] ResizeEdgeProperties =
            { (0x2Au, ResizeEdgeBottom), (0x2Bu, ResizeEdgeLeft), (0x2Cu, ResizeEdgeRight), (0x2Du, ResizeEdgeTop) };

        private static void MergeStateIntoVisual(StateVisual target, StateDesc state)
        {
            // retail: StateDesc::Incorporate, where the flag is set the value replaces the base's, false too
            if (state.UiIncorporationFlags.HasFlag(IncorporationFlags.PassToChildren))
                target.PassToChildren = state.PassToChildren;

            if (state.Media.Count > 0)
                (target.Media ??= new List<MediaDesc>()).AddRange(state.Media);

            if (state.Properties.TryGetValue(0x3Au, out var pDraggable))
                target.Draggable = pDraggable.ValueBool;

            if (state.Properties.TryGetValue(0x3Bu, out var pHidden))
                target.Visible = !pHidden.ValueBool;

            // Retail UIElement_ResizeBar border edge booleans.
            foreach (var (property, edge) in ResizeEdgeProperties)
                if (state.Properties.TryGetValue(property, out var pEdge))
                {
                    target.ResizeEdgesSet |= edge;
                    target.ResizeEdges = (byte)(pEdge.ValueBool ? target.ResizeEdges | edge : target.ResizeEdges & ~edge);
                }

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

            if (state.Properties.TryGetValue(0xCDu, out var pObjectMode))
                target.OwnsSurface = (pObjectMode.ValueEnum != 0 ? pObjectMode.ValueEnum : (uint)pObjectMode.ValueInt) != 0;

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
                target.Text = ResolveStringInfo(pText.ValueString);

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
                target.TruncateString = ResolveValidStringInfo(pTrunc.ValueString);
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

            if (state.Properties.TryGetValue(0x1Eu, out var pMaxLength))
                target.MaxTextLength = pMaxLength.ValueInt;
            if (state.Properties.TryGetValue(0x28u, out var pTrimTop))
                target.TextTrimsFromTop = pTrimTop.ValueBool;

            foreach (var (id, property) in state.Properties)
            {
                // 0x47 and 0x48 are the element and layout of a map's notes
                if (id < 0x10000000u && id is not (0x47u or 0x48u))
                    continue;
                // the radar's centre is a point of two numbers
                if (id == 0x1000002Eu && property.ValueStruct != null)
                    foreach (var (axis, coordinate) in property.ValueStruct)
                        (target.GameIntegers ??= new Dictionary<uint, int>())[axis] = coordinate.ValueInt;
                else if (property.PropertyType == BasePropertyType.Integer)
                    (target.GameIntegers ??= new Dictionary<uint, int>())[id] = property.ValueInt;
                else if (property.PropertyType == BasePropertyType.Enum)
                    (target.GameElementIds ??= new Dictionary<uint, uint>())[id] = property.ValueEnum;
                else if (property.PropertyType == BasePropertyType.DataFile)
                    (target.GameDataIds ??= new Dictionary<uint, uint>())[id] = property.ValueDataFile;
            }

            if (state.Properties.TryGetValue(0x4Au, out var pTipText))
                target.TooltipTextId = pTipText.ValueEnum;
            // retail: UIOption_ActionKeyMap::PostInit, a keymap row lists its binding cells
            if (state.Properties.TryGetValue(0x1000002Bu, out var pKeyCells) && pKeyCells.ValueArray != null)
                target.ActionKeyCellIds = pKeyCells.ValueArray.Select(c => c.ValueEnum).ToArray();

            if (state.Properties.TryGetValue(0x1Bu, out var pColor))
            {
                var argb = pColor.PropertyType == BasePropertyType.Array && pColor.ValueArray?.Count > 0
                    ? pColor.ValueArray[0].ValueColor
                    : pColor.ValueColor;
                if (argb != 0)
                    target.TextColor = FromArgb(argb);
                if (pColor.ValueArray?.Count > 1)
                    target.FontColors = pColor.ValueArray.Select(c => FromArgb(c.ValueColor)).ToArray();
            }

            if (state.Properties.TryGetValue(0x21u, out var pOutline))
                target.TextOutlineEnabled = pOutline.ValueBool;

            if (state.Properties.TryGetValue(0x22u, out var pOutlineColor) && pOutlineColor.ValueColor != 0)
                target.TextOutlineColor = FromArgb(pOutlineColor.ValueColor);

            // Retail tooltip properties: 0x47/0x48 the box's element and layout, 0x49 StringInfo text, 0x4B enabled, 0x50 per-element delay seconds.
            if (state.Properties.TryGetValue(0x49u, out var pTip) && pTip.PropertyType == BasePropertyType.StringInfo && pTip.ValueString != null)
                target.TooltipText = ResolveValidStringInfo(pTip.ValueString);
            if (state.Properties.TryGetValue(0x47u, out var pTipRoot))
                target.TooltipRootId = pTipRoot.ValueEnum;
            if (state.Properties.TryGetValue(0x48u, out var pTipLayout))
                target.TooltipLayoutId = pTipLayout.ValueDataFile;
            if (state.Properties.TryGetValue(0x4Bu, out var pTipOn))
                target.TooltipEnabled = pTipOn.ValueBool;
            if (state.Properties.TryGetValue(0x50u, out var pTipDelay) && pTipDelay.ValueFloat >= 0f)
                target.TooltipDelay = pTipDelay.ValueFloat;

            // Retail UIElement_Menu (Type 6) properties: 0x2 list, 0x6/0x7 popup, 0x8 display, 0x9/0xA row template.
            if (state.Properties.TryGetValue(0x2u, out var pMenuList))
                target.MenuListId = pMenuList.ValueEnum != 0 ? pMenuList.ValueEnum : (uint)pMenuList.ValueInt;
            if (state.Properties.TryGetValue(0x3u, out var pMenuCentre))
                target.MenuCentersPopup = pMenuCentre.ValueBool;
            if (state.Properties.TryGetValue(0x5u, out var pMenuUp))
                target.MenuOpensUpward = pMenuUp.ValueBool;
            if (state.Properties.TryGetValue(0x5Cu, out var pListRowsFirst))
                target.ListFillsRowsFirst = pListRowsFirst.ValueBool;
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

            // 0x12 is the input action a button sends, 0x72 and 0x71 the upright and level scrollbars of a list or text, 0x64 a list's row templates (0x63 layout, 0x62 element).
            if (state.Properties.TryGetValue(0x12u, out var pAction))
                target.InputAction = pAction.ValueEnum;
            if (state.Properties.TryGetValue(0x72u, out var pScrollbar))
                target.ScrollbarId = pScrollbar.ValueEnum;
            if (state.Properties.TryGetValue(0x71u, out var pHorizontalScrollbar))
                target.HorizontalScrollbarId = pHorizontalScrollbar.ValueEnum;
            if (state.Properties.TryGetValue(0x64u, out var pTemplates) && pTemplates.ValueArray != null)
                target.RowTemplates = pTemplates.ValueArray
                    .Where(t => t.ValueStruct != null && t.ValueStruct.ContainsKey(0x63u) && t.ValueStruct.ContainsKey(0x62u))
                    .Select(t => (t.ValueStruct[0x63u].ValueDataFile, t.ValueStruct[0x62u].ValueEnum))
                    .ToArray();
            if (state.Properties.TryGetValue(0x10000021u, out var pPieces))
                target.BoardPieceTextures = ExtractDataFileArray(pPieces);

            // Retail UIElement_Scrollbar (Type 11) properties: 0x77 dec button, 0x78 inc button, 0x79 hideDisabled, 0x7B horizontal, 0x7C moveToTouched, 0x82 proportional, 0x89 minThumbSize.
            if (state.Properties.TryGetValue(0x77u, out var pScrollDec))
                target.ScrollbarDecButtonId = pScrollDec.ValueEnum != 0 ? pScrollDec.ValueEnum : (uint)pScrollDec.ValueInt;
            if (state.Properties.TryGetValue(0x78u, out var pScrollInc))
                target.ScrollbarIncButtonId = pScrollInc.ValueEnum != 0 ? pScrollInc.ValueEnum : (uint)pScrollInc.ValueInt;
            if (state.Properties.TryGetValue(0x79u, out var pScrollHideDis))
                target.ScrollbarHideDisabled = pScrollHideDis.ValueBool;
            if (state.Properties.TryGetValue(0x7Au, out var pScrollGhost))
                target.ScrollbarGhostWhenDisabled = pScrollGhost.ValueBool;
            if (state.Properties.TryGetValue(0x7Bu, out var pScrollHoriz))
                target.ScrollbarIsHorizontal = pScrollHoriz.ValueBool;
            if (state.Properties.TryGetValue(0x7Cu, out var pScrollTouch))
                target.ScrollbarMoveToTouched = pScrollTouch.ValueBool;
            // retail: UIElement_Scrollbar::OnSetAttribute, the page repeat of the track is the scrollbar's own hot click
            if (state.Properties.TryGetValue(0x80u, out var pPageDelay))
                target.ButtonHotClickDelay = pPageDelay.ValueFloat;
            if (state.Properties.TryGetValue(0x81u, out var pPageRepeat))
                target.ButtonHotClickRepeat = pPageRepeat.ValueFloat;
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

        // retail: UIElement::SetState compares the properties of the two states, each laid over the base's, and sets only those that differ:
        // what the game itself set stays under a state that says the same as the last, and one no longer there takes the MasterProperty's default.
        private void ApplyVisual(StateVisual from, StateVisual to)
        {
            ApplyReadProperties(from, baseVisual, to);
            ApplySetProperties(from, baseVisual, to, baseVisual);
        }

        // Those retail hands to OnSetAttribute when they change.
        private void ApplySetProperties(StateVisual from, StateVisual fromBase, StateVisual to, StateVisual toBase)
        {
            Visible = Changed(from.Visible ?? fromBase.Visible, to.Visible ?? toBase.Visible, Visible, true);
            BlocksClicks = Changed(from.BlocksClicks ?? fromBase.BlocksClicks, to.BlocksClicks ?? toBase.BlocksClicks, BlocksClicks);
            Draggable = Changed(from.Draggable ?? fromBase.Draggable, to.Draggable ?? toBase.Draggable, Draggable);
            Alpha = Changed(from.Alpha ?? fromBase.Alpha, to.Alpha ?? toBase.Alpha, Alpha, 0f);
            OwnsSurface = Changed(from.OwnsSurface ?? fromBase.OwnsSurface, to.OwnsSurface ?? toBase.OwnsSurface, OwnsSurface);
            TilingOffsetX = Changed(from.TilingOffsetX ?? fromBase.TilingOffsetX, to.TilingOffsetX ?? toBase.TilingOffsetX, TilingOffsetX);
            TilingOffsetY = Changed(from.TilingOffsetY ?? fromBase.TilingOffsetY, to.TilingOffsetY ?? toBase.TilingOffsetY, TilingOffsetY);
            MaxTextLength = Changed(from.MaxTextLength ?? fromBase.MaxTextLength, to.MaxTextLength ?? toBase.MaxTextLength, MaxTextLength);
            TextTrimsFromTop = Changed(from.TextTrimsFromTop ?? fromBase.TextTrimsFromTop, to.TextTrimsFromTop ?? toBase.TextTrimsFromTop, TextTrimsFromTop);
            TextOneLine = Changed(from.TextOneLine ?? fromBase.TextOneLine, to.TextOneLine ?? toBase.TextOneLine, TextOneLine);
            TextEditable = Changed(from.TextEditable ?? fromBase.TextEditable, to.TextEditable ?? toBase.TextEditable, TextEditable);
            TextSelectable = Changed(from.TextSelectable ?? fromBase.TextSelectable, to.TextSelectable ?? toBase.TextSelectable, TextSelectable);
            TruncateString = Changed(from.TruncateString ?? fromBase.TruncateString, to.TruncateString ?? toBase.TruncateString, TruncateString);
            TextOutlineEnabled = Changed(from.TextOutlineEnabled ?? fromBase.TextOutlineEnabled, to.TextOutlineEnabled ?? toBase.TextOutlineEnabled, TextOutlineEnabled);
            HorizontalJustification = Changed(from.HorizontalJustification ?? fromBase.HorizontalJustification, to.HorizontalJustification ?? toBase.HorizontalJustification, HorizontalJustification);
            VerticalJustification = Changed(from.VerticalJustification ?? fromBase.VerticalJustification, to.VerticalJustification ?? toBase.VerticalJustification, VerticalJustification);
            MarginLeft = Changed(from.MarginLeft ?? fromBase.MarginLeft, to.MarginLeft ?? toBase.MarginLeft, MarginLeft);
            MarginRight = Changed(from.MarginRight ?? fromBase.MarginRight, to.MarginRight ?? toBase.MarginRight, MarginRight);
            MarginTop = Changed(from.MarginTop ?? fromBase.MarginTop, to.MarginTop ?? toBase.MarginTop, MarginTop);
            MarginBottom = Changed(from.MarginBottom ?? fromBase.MarginBottom, to.MarginBottom ?? toBase.MarginBottom, MarginBottom);
            TooltipEnabled = Changed(from.TooltipEnabled ?? fromBase.TooltipEnabled, to.TooltipEnabled ?? toBase.TooltipEnabled, TooltipEnabled, false);
            ListFillsRowsFirst = Changed(from.ListFillsRowsFirst ?? fromBase.ListFillsRowsFirst, to.ListFillsRowsFirst ?? toBase.ListFillsRowsFirst, ListFillsRowsFirst);
            ScrollbarDecButtonId = Changed(from.ScrollbarDecButtonId ?? fromBase.ScrollbarDecButtonId, to.ScrollbarDecButtonId ?? toBase.ScrollbarDecButtonId, ScrollbarDecButtonId);
            ScrollbarIncButtonId = Changed(from.ScrollbarIncButtonId ?? fromBase.ScrollbarIncButtonId, to.ScrollbarIncButtonId ?? toBase.ScrollbarIncButtonId, ScrollbarIncButtonId);
            ScrollbarIsHorizontal = Changed(from.ScrollbarIsHorizontal ?? fromBase.ScrollbarIsHorizontal, to.ScrollbarIsHorizontal ?? toBase.ScrollbarIsHorizontal, ScrollbarIsHorizontal);
            ScrollbarHideDisabled = Changed(from.ScrollbarHideDisabled ?? fromBase.ScrollbarHideDisabled, to.ScrollbarHideDisabled ?? toBase.ScrollbarHideDisabled, ScrollbarHideDisabled);
            ScrollbarGhostWhenDisabled = Changed(from.ScrollbarGhostWhenDisabled ?? fromBase.ScrollbarGhostWhenDisabled, to.ScrollbarGhostWhenDisabled ?? toBase.ScrollbarGhostWhenDisabled, ScrollbarGhostWhenDisabled);
            ScrollbarMoveToTouched = Changed(from.ScrollbarMoveToTouched ?? fromBase.ScrollbarMoveToTouched, to.ScrollbarMoveToTouched ?? toBase.ScrollbarMoveToTouched, ScrollbarMoveToTouched);
            ScrollbarProportional = Changed(from.ScrollbarProportional ?? fromBase.ScrollbarProportional, to.ScrollbarProportional ?? toBase.ScrollbarProportional, ScrollbarProportional);
            ScrollbarId = Changed(from.ScrollbarId ?? fromBase.ScrollbarId, to.ScrollbarId ?? toBase.ScrollbarId, ScrollbarId);
            HorizontalScrollbarId = Changed(from.HorizontalScrollbarId ?? fromBase.HorizontalScrollbarId, to.HorizontalScrollbarId ?? toBase.HorizontalScrollbarId, HorizontalScrollbarId);

            // retail: UIElement::OnSetAttribute turns it on whatever the value, and nothing turns it off
            DrawAfterChildren |= (from.DrawAfterChildren ?? fromBase.DrawAfterChildren) != (to.DrawAfterChildren ?? toBase.DrawAfterChildren);

            TextOutlineColor = Changed(from.TextOutlineColor ?? fromBase.TextOutlineColor, to.TextOutlineColor ?? toBase.TextOutlineColor, TextOutlineColor);
            var toText = to.Text ?? toBase.Text;
            if (toText != (from.Text ?? fromBase.Text))
            {
                Text = toText;
                TextColorRuns = null;
            }

            // The game's own meter level goes ahead of any state's.
            if (!fillSetByOwner)
                fillFraction = Changed(from.MeterPosition ?? fromBase.MeterPosition, to.MeterPosition ?? toBase.MeterPosition, fillFraction);
            var toTarget = to.MeterTargetPosition ?? toBase.MeterTargetPosition;
            if (toTarget != (from.MeterTargetPosition ?? fromBase.MeterTargetPosition))
                SetMeterTarget(toTarget ?? 0f);
        }

        // Those retail looks up when it needs them.
        private void ApplyReadProperties(StateVisual from, StateVisual fromBase, StateVisual to)
        {
            ButtonIsCheckBox = Changed(from.ButtonIsCheckBox ?? fromBase.ButtonIsCheckBox, to.ButtonIsCheckBox ?? baseVisual.ButtonIsCheckBox, ButtonIsCheckBox);
            ButtonClickWhenDisabled = Changed(from.ButtonClickWhenDisabled ?? fromBase.ButtonClickWhenDisabled, to.ButtonClickWhenDisabled ?? baseVisual.ButtonClickWhenDisabled, ButtonClickWhenDisabled);
            ButtonHotClick = Changed(from.ButtonHotClick ?? fromBase.ButtonHotClick, to.ButtonHotClick ?? baseVisual.ButtonHotClick, ButtonHotClick);
            ButtonHotClickDelay = Changed(from.ButtonHotClickDelay ?? fromBase.ButtonHotClickDelay, to.ButtonHotClickDelay ?? baseVisual.ButtonHotClickDelay, ButtonHotClickDelay);
            ButtonHotClickRepeat = Changed(from.ButtonHotClickRepeat ?? fromBase.ButtonHotClickRepeat, to.ButtonHotClickRepeat ?? baseVisual.ButtonHotClickRepeat, ButtonHotClickRepeat);
            FillDirection = Changed(from.MeterDirection ?? fromBase.MeterDirection, to.MeterDirection ?? baseVisual.MeterDirection, FillDirection, MeterDirectionLeft);
            MeterFrameMode = Changed(from.MeterFrameMode ?? fromBase.MeterFrameMode, to.MeterFrameMode ?? baseVisual.MeterFrameMode, MeterFrameMode);
            MeterMoveFill = Changed(from.MeterMoveFill ?? fromBase.MeterMoveFill, to.MeterMoveFill ?? baseVisual.MeterMoveFill, MeterMoveFill);
            MeterAnimate = Changed(from.MeterAnimate ?? fromBase.MeterAnimate, to.MeterAnimate ?? baseVisual.MeterAnimate, MeterAnimate);
            MeterAnimDuration = Changed(from.MeterAnimDuration ?? fromBase.MeterAnimDuration, to.MeterAnimDuration ?? baseVisual.MeterAnimDuration, MeterAnimDuration);
            MeterFrameTextures = Changed(from.MeterFrameTextures ?? fromBase.MeterFrameTextures, to.MeterFrameTextures ?? baseVisual.MeterFrameTextures, MeterFrameTextures);
            MeterFrameDrawMode = Changed(from.MeterFrameDrawMode ?? fromBase.MeterFrameDrawMode, to.MeterFrameDrawMode ?? baseVisual.MeterFrameDrawMode, MeterFrameDrawMode, 0u);
            MaxWidth = Changed(from.MaxWidth ?? fromBase.MaxWidth, to.MaxWidth ?? baseVisual.MaxWidth, MaxWidth);
            MaxHeight = Changed(from.MaxHeight ?? fromBase.MaxHeight, to.MaxHeight ?? baseVisual.MaxHeight, MaxHeight);
            MinWidth = Changed(from.MinWidth ?? fromBase.MinWidth, to.MinWidth ?? baseVisual.MinWidth, MinWidth);
            MinHeight = Changed(from.MinHeight ?? fromBase.MinHeight, to.MinHeight ?? baseVisual.MinHeight, MinHeight);
            ItemSlotTemplateId = Changed(from.ItemSlotTemplateId ?? fromBase.ItemSlotTemplateId, to.ItemSlotTemplateId ?? baseVisual.ItemSlotTemplateId, ItemSlotTemplateId);
            ItemListColumns = Changed(from.ItemListColumns ?? fromBase.ItemListColumns, to.ItemListColumns ?? baseVisual.ItemListColumns, ItemListColumns);
            ItemListSlotCount = Changed(from.ItemListSlotCount ?? fromBase.ItemListSlotCount, to.ItemListSlotCount ?? baseVisual.ItemListSlotCount, ItemListSlotCount);
            AutoTooltipOnTruncate = Changed(from.AutoTooltipOnTruncate ?? fromBase.AutoTooltipOnTruncate, to.AutoTooltipOnTruncate ?? baseVisual.AutoTooltipOnTruncate, AutoTooltipOnTruncate);
            TooltipRootId = Changed(from.TooltipRootId ?? fromBase.TooltipRootId, to.TooltipRootId ?? baseVisual.TooltipRootId, TooltipRootId);
            TooltipLayoutId = Changed(from.TooltipLayoutId ?? fromBase.TooltipLayoutId, to.TooltipLayoutId ?? baseVisual.TooltipLayoutId, TooltipLayoutId);
            TooltipDelay = Changed(from.TooltipDelay ?? fromBase.TooltipDelay, to.TooltipDelay ?? baseVisual.TooltipDelay, TooltipDelay);
            MenuListId = Changed(from.MenuListId ?? fromBase.MenuListId, to.MenuListId ?? baseVisual.MenuListId, MenuListId);
            MenuCentersPopup = Changed(from.MenuCentersPopup ?? fromBase.MenuCentersPopup, to.MenuCentersPopup ?? baseVisual.MenuCentersPopup, MenuCentersPopup);
            MenuOpensUpward = Changed(from.MenuOpensUpward ?? fromBase.MenuOpensUpward, to.MenuOpensUpward ?? baseVisual.MenuOpensUpward, MenuOpensUpward);
            MenuPopupElementId = Changed(from.MenuPopupElementId ?? fromBase.MenuPopupElementId, to.MenuPopupElementId ?? baseVisual.MenuPopupElementId, MenuPopupElementId);
            MenuPopupLayoutId = Changed(from.MenuPopupLayoutId ?? fromBase.MenuPopupLayoutId, to.MenuPopupLayoutId ?? baseVisual.MenuPopupLayoutId, MenuPopupLayoutId);
            MenuDisplayElementId = Changed(from.MenuDisplayElementId ?? fromBase.MenuDisplayElementId, to.MenuDisplayElementId ?? baseVisual.MenuDisplayElementId, MenuDisplayElementId);
            MenuRowTemplateId = Changed(from.MenuRowTemplateId ?? fromBase.MenuRowTemplateId, to.MenuRowTemplateId ?? baseVisual.MenuRowTemplateId, MenuRowTemplateId);
            MenuRowTemplateLayoutId = Changed(from.MenuRowTemplateLayoutId ?? fromBase.MenuRowTemplateLayoutId, to.MenuRowTemplateLayoutId ?? baseVisual.MenuRowTemplateLayoutId, MenuRowTemplateLayoutId);
            ScrollbarMinThumbSize = Changed(from.ScrollbarMinThumbSize ?? fromBase.ScrollbarMinThumbSize, to.ScrollbarMinThumbSize ?? baseVisual.ScrollbarMinThumbSize, ScrollbarMinThumbSize);
            ShortcutNumeralTextures = Changed(from.ShortcutNumeralTextures ?? fromBase.ShortcutNumeralTextures, to.ShortcutNumeralTextures ?? baseVisual.ShortcutNumeralTextures, ShortcutNumeralTextures);
            ShortcutNumeralAltTextures = Changed(from.ShortcutNumeralAltTextures ?? fromBase.ShortcutNumeralAltTextures, to.ShortcutNumeralAltTextures ?? baseVisual.ShortcutNumeralAltTextures, ShortcutNumeralAltTextures);
            ShortcutNumeralEmptyTextures = Changed(from.ShortcutNumeralEmptyTextures ?? fromBase.ShortcutNumeralEmptyTextures, to.ShortcutNumeralEmptyTextures ?? baseVisual.ShortcutNumeralEmptyTextures, ShortcutNumeralEmptyTextures);
            PanelTabPairs = Changed(from.PanelTabPairs ?? fromBase.PanelTabPairs, to.PanelTabPairs ?? baseVisual.PanelTabPairs, PanelTabPairs);
            InputAction = Changed(from.InputAction ?? fromBase.InputAction, to.InputAction ?? baseVisual.InputAction, InputAction);
            TooltipTextId = Changed(from.TooltipTextId ?? fromBase.TooltipTextId, to.TooltipTextId ?? baseVisual.TooltipTextId, TooltipTextId);
            ActionKeyCellIds = Changed(from.ActionKeyCellIds ?? fromBase.ActionKeyCellIds, to.ActionKeyCellIds ?? baseVisual.ActionKeyCellIds, ActionKeyCellIds);
            RowTemplates = Changed(from.RowTemplates ?? fromBase.RowTemplates, to.RowTemplates ?? baseVisual.RowTemplates, RowTemplates);
            BoardPieceTextures = Changed(from.BoardPieceTextures ?? fromBase.BoardPieceTextures, to.BoardPieceTextures ?? baseVisual.BoardPieceTextures, BoardPieceTextures);

            // a set of flags, each a property of its own
            ResizeEdges = Changed<byte>(from.ResizeEdgesOver(fromBase), to.ResizeEdgesOver(baseVisual), ResizeEdges);
            // retail: UIElement_Text::DoFontReset, where a font or colour no longer given stays as it was
            FontColors = to.FontColors ?? baseVisual.FontColors;
            var font = (to.FontId ?? baseVisual.FontId, to.TextColor ?? baseVisual.TextColor, to.TextOutlineColor ?? baseVisual.TextOutlineColor);
            if (font != (from.FontId ?? fromBase.FontId, from.TextColor ?? fromBase.TextColor, from.TextOutlineColor ?? fromBase.TextOutlineColor))
            {
                FontId = font.Item1 ?? FontId;
                TextColor = font.Item2 ?? TextColor;
                TextColorRuns = null;
            }

            // The game's own tooltip goes ahead of any state's.
            if (!tooltipSetByOwner)
                tooltipText = to.TooltipText ?? baseVisual.TooltipText;

            GameIntegers = Merged(baseVisual.GameIntegers, to.GameIntegers);
            GameElementIds = Merged(baseVisual.GameElementIds, to.GameElementIds);
            GameDataIds = Merged(baseVisual.GameDataIds, to.GameDataIds);
        }

        private static T Changed<T>(T? from, T? to, T current, T removed = default) where T : struct =>
            EqualityComparer<T?>.Default.Equals(from, to) ? current : to ?? removed;

        private static T? Changed<T>(T? from, T? to, T? current) where T : struct =>
            EqualityComparer<T?>.Default.Equals(from, to) ? current : to;

        private static T Changed<T>(T from, T to, T current) where T : class => Equals(from, to) ? current : to;

        private static Dictionary<uint, T> Merged<T>(Dictionary<uint, T> under, Dictionary<uint, T> over)
        {
            if (under == null || over == null)
                return over ?? under;
            var merged = new Dictionary<uint, T>(under);
            foreach (var (id, value) in over)
                merged[id] = value;
            return merged;
        }

        // retail: UIElement_Text::OnSetAttribute 0x17, which clears the text only when the property names no string at all
        private static string ResolveStringInfo(StringInfo info) =>
            info.m_strToken != StringInfo.LiteralToken && info.StringId == 0 && info.TableId == 0 ? string.Empty : StringTableText.Get(info);

        // Truncation and tooltips take only a string that exists
        private static string ResolveValidStringInfo(StringInfo info) => StringTableText.IsValid(info) ? StringTableText.Get(info) : string.Empty;

        private static UiColor FromArgb(uint argb)
        {
            var a = (byte)(argb >> 24);
            if (a == 0)
                a = 255;
            return new UiColor((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, a);
        }

        // The colour wheel images of gmCGAppearancePage and gmBarberUI.
        public const uint ColorBulletEnum = 0x1000000Du;
        public const uint ColorRingEnum = 0x1000000Eu;
        public const uint ColorEmptyEnum = 0x1000000Fu;
        public const uint GradientPlugEnum = 0x10000010u;

        private static readonly Dictionary<(uint Category, uint Id), uint> UiAssetDidCache = new Dictionary<(uint, uint), uint>();

        // retail: DBObj::GetDIDByEnum, category 7 (UI assets)
        public static uint ResolveUiAssetDid(uint enumId, uint category = 7u)
        {
            if (UiAssetDidCache.TryGetValue((category, enumId), out var cached))
                return cached;

            if (DatManager.PortalDat == null)
                return 0;
            var resolved = DatManager.PortalDat.GetDidByEnum(enumId, category);
            UiAssetDidCache[(category, enumId)] = resolved;
            return resolved;
        }

        public static string ResolveStringTableText(uint tableId, uint stringId) => FormatStringTableText(tableId, stringId);

        /// <summary>
        /// Reads a text with variables, and fills them in by name. See <see cref="StringTableText.Create"/> for the values.
        /// </summary>
        public static string FormatStringTableText(uint tableId, uint stringId, params (string Name, object Value)[] variables) =>
            StringTableText.Get(StringTableText.Create(tableId, stringId, variables));

        /// <summary>
        /// For a text that need not be there: null when the dat lacks it, in place of retail's error text.
        /// </summary>
        public static string FindStringTableText(uint tableId, uint stringId, params (string Name, object Value)[] variables)
        {
            var info = StringTableText.Create(tableId, stringId, variables);
            return StringTableText.IsValid(info) ? StringTableText.Get(info) : null;
        }
    }
}
