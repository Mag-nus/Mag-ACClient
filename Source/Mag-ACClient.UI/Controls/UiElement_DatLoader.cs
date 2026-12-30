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

            // A button's pieces leave the mouse to it: hovered alone, one lights by itself and keeps that look after the button is ghosted.
            if (HasPressedState && stateVisuals.Values.Any(v => v.PassToChildren))
                foreach (var child in Children)
                    if (child.Type == 3u && !child.BlocksClicks && child.Children.Count == 0 && string.IsNullOrEmpty(child.Text) && string.IsNullOrEmpty(child.TooltipText))
                        child.MouseVisible = false;
        }

        private static void MergeStateIntoVisual(StateVisual target, StateDesc state)
        {
            // retail: StateDesc::Incorporate, where the flag is set the value replaces the base's, false too
            if (state.UiIncorporationFlags.HasFlag(IncorporationFlags.PassToChildren))
                target.PassToChildren = state.PassToChildren;

            if (state.Media.Count > 0)
                (target.Media ??= new List<MediaDesc>()).AddRange(state.Media);

            foreach (var media in state.Media)
            {
                if (media.Type == MediaType.Alpha && media.File != 0)
                {
                    // MediaType.Alpha is a mouse hit-test cutout mask only, never drawn.
                    target.AlphaMaskTextureId = media.File;
                }
            }

            if (state.Properties.TryGetValue(0x3Au, out var pDraggable))
                target.Draggable = pDraggable.ValueBool;

            if (state.Properties.TryGetValue(0x3Bu, out var pHidden))
                target.Visible = !pHidden.ValueBool;

            // Retail UIElement_ResizeBar border edge booleans: 0x2A Bottom, 0x2B Left, 0x2C Right, 0x2D Top.
            byte resizeEdges = target.ResizeEdges ?? 0;
            var hasResizeEdge = false;
            if (state.Properties.TryGetValue(0x2Au, out var pEdgeB))
            {
                hasResizeEdge = true;
                if (pEdgeB.ValueBool) resizeEdges |= ResizeEdgeBottom; else resizeEdges &= unchecked((byte)~ResizeEdgeBottom);
            }
            if (state.Properties.TryGetValue(0x2Bu, out var pEdgeL))
            {
                hasResizeEdge = true;
                if (pEdgeL.ValueBool) resizeEdges |= ResizeEdgeLeft; else resizeEdges &= unchecked((byte)~ResizeEdgeLeft);
            }
            if (state.Properties.TryGetValue(0x2Cu, out var pEdgeR))
            {
                hasResizeEdge = true;
                if (pEdgeR.ValueBool) resizeEdges |= ResizeEdgeRight; else resizeEdges &= unchecked((byte)~ResizeEdgeRight);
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
            {
                var tip = ResolveStringInfo(pTip.ValueString);
                if (!string.IsNullOrEmpty(tip))
                    target.TooltipText = tip;
            }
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

        private void ApplyVisual(StateVisual sv)
        {
            if (sv.Media != null)
                StartMedia(sv.Media);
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
            if (sv.OwnsSurface.HasValue)
                OwnsSurface = sv.OwnsSurface.Value;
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
            if (sv.MaxTextLength.HasValue)
                MaxTextLength = sv.MaxTextLength.Value;
            if (sv.TextTrimsFromTop.HasValue)
                TextTrimsFromTop = sv.TextTrimsFromTop.Value;
            if (sv.Text != null)
                Text = sv.Text;
            if (sv.FontId.HasValue)
                FontId = sv.FontId.Value;
            if (sv.TextColor.HasValue)
                TextColor = sv.TextColor.Value;
            if (sv.FontColors != null)
                FontColors = sv.FontColors;
            if (sv.GameIntegers != null)
                foreach (var (id, value) in sv.GameIntegers)
                    (GameIntegers ??= new Dictionary<uint, int>())[id] = value;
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
            if (sv.TooltipRootId.HasValue)
                TooltipRootId = sv.TooltipRootId.Value;
            if (sv.TooltipLayoutId.HasValue)
                TooltipLayoutId = sv.TooltipLayoutId.Value;
            if (sv.TooltipEnabled.HasValue)
                TooltipEnabled = sv.TooltipEnabled.Value;
            if (sv.TooltipDelay.HasValue)
                TooltipDelay = sv.TooltipDelay.Value;
            if (sv.MenuListId.HasValue)
                MenuListId = sv.MenuListId.Value;
            if (sv.MenuCentersPopup.HasValue)
                MenuCentersPopup = sv.MenuCentersPopup.Value;
            if (sv.MenuOpensUpward.HasValue)
                MenuOpensUpward = sv.MenuOpensUpward.Value;
            if (sv.ListFillsRowsFirst.HasValue)
                ListFillsRowsFirst = sv.ListFillsRowsFirst.Value;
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
            if (sv.ScrollbarGhostWhenDisabled.HasValue)
                ScrollbarGhostWhenDisabled = sv.ScrollbarGhostWhenDisabled.Value;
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
            if (sv.InputAction.HasValue)
                InputAction = sv.InputAction.Value;
            if (sv.ScrollbarId.HasValue)
                ScrollbarId = sv.ScrollbarId.Value;
            if (sv.HorizontalScrollbarId.HasValue)
                HorizontalScrollbarId = sv.HorizontalScrollbarId.Value;
            if (sv.TooltipTextId.HasValue)
                TooltipTextId = sv.TooltipTextId.Value;
            if (sv.GameElementIds != null)
                foreach (var (id, value) in sv.GameElementIds)
                    (GameElementIds ??= new Dictionary<uint, uint>())[id] = value;
            if (sv.GameDataIds != null)
                foreach (var (id, value) in sv.GameDataIds)
                    (GameDataIds ??= new Dictionary<uint, uint>())[id] = value;
            if (sv.ActionKeyCellIds != null)
                ActionKeyCellIds = sv.ActionKeyCellIds;
            if (sv.RowTemplates != null)
                RowTemplates = sv.RowTemplates;
            if (sv.BoardPieceTextures != null)
                BoardPieceTextures = sv.BoardPieceTextures;
        }

        // Retail StringInfo::InqString order: PSUtils::TrimExcessSpaces (strip leading whitespace + collapse space/tab runs unless {{keepspaces}}) before StringTableMetaLanguage::UnescapeString (\n/\r/\t/\q).
        public static string NormalizeRetailStringTableText(string raw, bool trimLeadingWhitespace = true)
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
                if (trimLeadingWhitespace)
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
                                    arr[i] = NormalizeRetailStringTableText(entry.Strings[i] ?? string.Empty, trimLeadingWhitespace: i == 0);
                                map[entry.Id] = arr;
                            }
                }
                StringTablePartsCache[tableId] = map;
            }

            return map.TryGetValue(stringId, out var parts) ? parts : null;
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

            const uint masterDidMapperId = 0x25000000u;
            var resolved = 0u;
            if (DatManager.PortalDat == null)
                return resolved;
            if (DatManager.PortalDat.AllFiles.ContainsKey(masterDidMapperId)
                && DatManager.PortalDat.ReadFromDat<DidMapper>(masterDidMapperId).ClientEnumToID.TryGetValue(category, out var uiAssetId)
                && DatManager.PortalDat.AllFiles.ContainsKey(uiAssetId))
                DatManager.PortalDat.ReadFromDat<DidMapper>(uiAssetId).ClientEnumToID.TryGetValue(enumId, out resolved);
            UiAssetDidCache[(category, enumId)] = resolved;
            return resolved;
        }

        public static string ResolveStringTableText(uint tableId, uint stringId, string fallback = null)
        {
            var parts = ResolveStringTableParts(tableId, stringId);
            if (parts == null || parts.Count == 0)
                return fallback;

            return string.Concat(parts);
        }

        /// <summary>
        /// Reads a text that has one variable, and puts a value in its place.
        /// </summary>
        public static string FormatStringTableText(uint tableId, uint stringId, string value, string fallback)
        {
            var parts = ResolveStringTableParts(tableId, stringId);
            return parts != null && parts.Count > 0 ? string.Join(value, parts) : fallback;
        }

        /// <summary>
        /// Reads a text with variables, and puts the values in their places in order.
        /// </summary>
        public static string FormatStringTableText(uint tableId, uint stringId, string[] values, string fallback)
        {
            var parts = ResolveStringTableParts(tableId, stringId);
            if (parts == null || parts.Count == 0)
                return fallback;

            var text = parts[0];
            for (var i = 1; i < parts.Count; i++)
                text += (i <= values.Length ? values[i - 1] : string.Empty) + parts[i];
            return text;
        }
    }
}
