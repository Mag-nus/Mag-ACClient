using System;
using System.Collections.Generic;

using ACE.DatLoader.Entity;
using ACE.Entity.Enum;

using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public sealed partial class UiElement
    {
        /// <summary>
        /// Instantiates retail empty <c>UiItemWidget</c> slot children from layout <c>0x21000037</c> for every
        /// <c>UIElement_ItemList</c> (<c>0x10000031</c>) in this subtree (toolbar shortcuts, paperdoll slots, pack strips, backpack grid).
        /// </summary>
        public void PopulateItemListSlots()
        {
            if (Type == ItemListElementType && ItemSlotTemplateId != 0)
            {
                ReflowItemListSlots();
                return;
            }

            foreach (var child in Children)
                child.PopulateItemListSlots();
        }

        /// <summary>
        /// Reflows an <c>UIElement_ItemList</c> grid when its authored dimensions change (adding/removing slots and updating column/row positions).
        /// </summary>
        public void ReflowItemListSlots()
        {
            if (Type != ItemListElementType || ItemSlotTemplateId == 0)
                return;

            var probe = Children.Count > 0 ? Children[0] : FromLayoutElement(LayoutItemSlot, ItemSlotTemplateId);
            if (probe == null || probe.AuthoredWidth <= 0 || probe.AuthoredHeight <= 0)
                return;

            var slotW = probe.AuthoredWidth;
            var slotH = probe.AuthoredHeight;
            var cols = GetItemListColumns(slotW);
            var rows = Math.Max(1, AuthoredHeight / slotH);
            var maxVisible = cols * rows;
            var targetCount = ItemListSlotCount > 0 ? Math.Min(ItemListSlotCount, maxVisible) : maxVisible;
            ClipChildren = true;

            if (Children.Count == 0 && targetCount > 0)
            {
                ResetItemSlotEmpty(probe);
                AddChild(probe);
            }

            ArrangeItemListSlots(targetCount, cols, 0, 0);
        }

        private int GetItemListColumns(int slotWidth) =>
            ItemListSlotCount > 0 && ItemListColumns > 0 ? ItemListColumns : Math.Max(1, AuthoredWidth / slotWidth);

        private void ArrangeItemListSlots(int count, int columns, int offsetX, int offsetY)
        {
            while (Children.Count < count)
            {
                var slot = FromLayoutElement(LayoutItemSlot, ItemSlotTemplateId);
                if (slot == null)
                    break;
                ResetItemSlotEmpty(slot);
                AddChild(slot);
            }

            if (Children.Count > count)
            {
                for (var i = Children.Count - 1; i >= count; i--)
                    Children[i].Parent = null;
                Children.RemoveRange(count, Children.Count - count);
            }

            for (var i = 0; i < Children.Count; i++)
            {
                var slot = Children[i];
                slot.AuthoredX = (i % columns) * slot.AuthoredWidth - offsetX;
                slot.AuthoredY = (i / columns) * slot.AuthoredHeight - offsetY;
                slot.LeftEdge = 0;
                slot.TopEdge = 0;
                slot.RightEdge = 0;
                slot.BottomEdge = 0;
            }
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
            // the empty state may be the one shown already, whose picture SetState does not put back
            if (icon != null && icon.StateId != ItemSlotEmptyState)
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
            int stackCount = -1,
            float? capacityFraction = null,
            float? structureFraction = null,
            bool ghosted = false,
            int shortcutNumeral = 0,
            uint dragAcceptState = 0,
            string tooltip = null,
            bool useAltNumeral = false,
            int cooldownPhase = 0,
            bool forSale = false,
            bool forTrade = false)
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

            // retail: UIElement_UIItem::UpdateQuantityDisplay; only the vendor's selected shop item has a number.
            var quantity = slot.FindById(ItemSlotQuantityId);
            if (quantity != null)
            {
                quantity.Text = stackCount >= 0 ? stackCount.ToString() : string.Empty;
                quantity.Visible = stackCount >= 0;
            }
            HideItemSlotOverlays(slot);
            // retail: UIElement_UIItem shows these for a thing's sell and trade states
            if (slot.FindById(ItemSlotStatusOverlay1Id) is { } saleMark)
                saleMark.Visible = forSale;
            if (slot.FindById(ItemSlotStatusOverlay2Id) is { } tradeMark)
                tradeMark.Visible = forTrade;

            // retail: UIElement_UIItem::UpdateCooldownDisplay
            if (cooldownPhase > 0 && cooldownPhase <= ItemSlotCooldownLastId - ItemSlotCooldownFirstId + 1)
            {
                var overlay = slot.FindById(ItemSlotCooldownFirstId + (uint)cooldownPhase - 1);
                if (overlay != null)
                    overlay.Visible = true;
            }

            var numeral = slot.FindById(ItemSlotNumeralId);
            if (numeral != null)
            {
                numeral.Text = null;
                if (shortcutNumeral > 0)
                {
                    var idx = shortcutNumeral - 1;
                    var arr = useAltNumeral && numeral.ShortcutNumeralAltTextures is { Length: > 0 }
                        ? numeral.ShortcutNumeralAltTextures
                        : numeral.ShortcutNumeralTextures;
                    var texId = arr is { Length: > 0 } ? arr[Math.Min(idx, arr.Length - 1)] : 0u;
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

            // Only the meter gets the fraction: it clips the fill child itself.
            bar.FillFraction = Math.Clamp(fraction, 0f, 1f);
        }

        private static void HideChild(UiElement parent, uint id)
        {
            var el = parent.FindById(id);
            if (el != null)
                el.Visible = false;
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
            // retail: an element stretched with its parent is resized, and so kept within its limits
            var (width, height) = ClampSize(rel.Width, rel.Height);
            Bounds = new UiRect(parentBounds.X + rel.X, parentBounds.Y + rel.Y, width, height);

            var childOrigW = AuthoredWidth > 0 ? AuthoredWidth : Bounds.Width;
            var childOrigH = AuthoredHeight > 0 ? AuthoredHeight : Bounds.Height;
            for (var i = 0; i < Children.Count; i++)
                Children[i].Layout(Bounds, childOrigW, childOrigH);
        }

        private static readonly Dictionary<uint, (byte[] Rgba, int Width, int Height)> AlphaMasks = new Dictionary<uint, (byte[] Rgba, int Width, int Height)>();

        /// <summary>
        /// Returns the frontmost visible element under (<paramref name="x"/>, <paramref name="y"/>); lower ZLevel is frontmost (disabled controls still absorb hit-tests per retail).
        /// </summary>
        public UiElement HitTest(int x, int y)
        {
            if (!Visible)
                return null;

            // retail: UIRegion::PointIsOverRegion
            if (!Bounds.Contains(x, y) || IsMaskedOut(x - Bounds.X, y - Bounds.Y))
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
            return MouseVisible || BlocksClicks ? this : null;
        }

        // retail: SurfaceWindow::PointTestOverlay; the mouse passes through every pixel of the mask that isn't black.
        private bool IsMaskedOut(int x, int y)
        {
            if (AlphaMaskTextureId == 0)
                return false;

            if (!AlphaMasks.TryGetValue(AlphaMaskTextureId, out var mask))
                AlphaMasks[AlphaMaskTextureId] = mask = CursorResolver.DecodeCursorRgba(AlphaMaskTextureId);

            if (mask.Rgba == null || x >= mask.Width || y >= mask.Height)
                return false;

            var pixel = (y * mask.Width + x) * 4;
            return (mask.Rgba[pixel] | mask.Rgba[pixel + 1] | mask.Rgba[pixel + 2]) != 0;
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
                if (DrawsAfter(prev, curr))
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
                while (j >= 0 && DrawsAfter(drawOrderScratch[j], key))
                {
                    drawOrderScratch[j + 1] = drawOrderScratch[j];
                    j--;
                }
                drawOrderScratch[j + 1] = key;
            }
            return drawOrderScratch;
        }

        // retail: UIElement::CompareZLevel, lower ZLevel is frontmost, then read order, then the order of creation
        private static bool DrawsAfter(UiElement a, UiElement b)
        {
            return a.ZLevel != b.ZLevel
                ? a.ZLevel < b.ZLevel
                : (a.UiReadOrder, a.creationOrder).CompareTo((b.UiReadOrder, b.creationOrder)) > 0;
        }

        private bool HasDescendantById(uint elementId)
        {
            for (var i = 0; i < Children.Count; i++)
            {
                var child = Children[i];
                if (child.ElementId == elementId || child.HasDescendantById(elementId))
                    return true;
            }
            return false;
        }

        private void OffsetSubtreeBounds(int dx, int dy)
        {
            if (dx == 0 && dy == 0)
                return;
            Bounds = new UiRect(Bounds.X + dx, Bounds.Y + dy, Bounds.Width, Bounds.Height);
            for (var i = 0; i < Children.Count; i++)
                Children[i].OffsetSubtreeBounds(dx, dy);
        }

        // The element's own picture, for EmitDraws or for an owner that draws it under something else.
        public void EmitImage(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, UiRect effectiveClip)
        {
            var hasMeterChild = HasDescendantById(2u);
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
        }

        public void EmitDraws(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> getFont, UiRect clip, UiElement activeMeterOwner = null)
        {
            if (!Visible)
                return;

            // Retail UIRegion::DrawChildren clips every region and its descendants to its own Bounds; UIRegion.Alpha modulates only this region's image, never hiding children.
            var effectiveClip = Bounds.Width > 0 && Bounds.Height > 0 ? clip.Intersect(Bounds) : clip;
            if (effectiveClip.IsEmpty)
                return;

            if (!OwnsSurface)
                EmitTree(list, getTextureSize, getFont, effectiveClip, activeMeterOwner);
            // retail: UIRegion::DrawChildren skips a child with its own surface.
            // UIElementManager::DrawRegion draws it over the parent's, in tree order.
            else if (list.InSurface)
                list.DeferredSurfaces.Add((this, effectiveClip));
            else
                EmitSurface(list, getTextureSize, getFont, effectiveClip, activeMeterOwner);
        }

        private void EmitSurface(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> getFont, UiRect effectiveClip, UiElement activeMeterOwner)
        {
            var mark = list.DeferredSurfaces.Count;
            list.BeginSurface(effectiveClip, SurfaceOpacity);
            EmitTree(list, getTextureSize, getFont, effectiveClip, activeMeterOwner);
            list.EndSurface();

            var count = list.DeferredSurfaces.Count;
            for (var i = mark; i < count; i++)
            {
                var (child, clip) = list.DeferredSurfaces[i];
                child.EmitSurface(list, getTextureSize, getFont, clip, activeMeterOwner: null);
            }
            list.DeferredSurfaces.RemoveRange(mark, count - mark);
        }

        private void EmitTree(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> getFont, UiRect effectiveClip, UiElement activeMeterOwner)
        {
            var childMeterOwner = activeMeterOwner ?? (FillFraction < 1f && HasDescendantById(2u) ? this : null);

            if (DrawAfterChildren)
            {
                EmitChildren(list, getTextureSize, getFont, effectiveClip, childMeterOwner);
                EmitSelf(list, getTextureSize, getFont, effectiveClip);
            }
            else
            {
                EmitSelf(list, getTextureSize, getFont, effectiveClip);
                EmitChildren(list, getTextureSize, getFont, effectiveClip, childMeterOwner);
            }

            PostCustomDraw?.Invoke(this, list, effectiveClip);
        }

        private void EmitSelf(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> getFont, UiRect effectiveClip)
        {
            if (BackgroundColor.A > 0)
                list.AddSolid(Bounds, BackgroundColor.WithAlpha(Alpha), effectiveClip);

            if (!ImageDrawnByOwner)
                EmitImage(list, getTextureSize, effectiveClip);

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
                    TextScroll.Measure(0, 1, Bounds.Height);
                    TextScrollOffsetX = 0;
                    FindTextScrollbar()?.SyncScrollbar(TextScroll);
                }
                if (CaretVisible && CaretIndex >= 0)
                {
                    var caretFont = getFont(FontId);
                    var caretClip = effectiveClip.Intersect(Bounds);
                    if (caretFont != null && !caretClip.IsEmpty)
                    {
                        var mt = Math.Min(Math.Max(0, MarginTop), Math.Max(0, Bounds.Height));
                        var mb = Math.Min(Math.Max(0, MarginBottom), Math.Max(0, Bounds.Height - mt));
                        var ml = Math.Min(Math.Max(0, MarginLeft), Math.Max(0, Bounds.Width));
                        var mr = Math.Min(Math.Max(0, MarginRight), Math.Max(0, Bounds.Width - ml));
                        var availW = Math.Max(0, Bounds.Width - ml - mr);
                        var scrollableH = caretFont.LineHeight + mt + mb;
                        var paperH = Math.Max(scrollableH, Bounds.Height);
                        var oy = CalcJustification(paperH - mt - mb, Math.Max(scrollableH, caretFont.LineHeight), VerticalJustification);
                        var lineOffsetX = HorizontalJustification switch
                        {
                            1u => availW >> 1,
                            3u or 5u => availW,
                            _ => 0
                        };
                        list.AddSolid(new UiRect(Bounds.X + ml + lineOffsetX, Bounds.Y + mt + oy, 1, caretFont.LineHeight), TextColor, caretClip);
                    }
                }
            }
            else
            {
                var font = getFont(FontId);
                if (font != null)
                {
                    // Retail UIElement_Text::DetermineMarginValues (acclient.c:161057): clamp margins to box dimensions.
                    var mt = Math.Min(Math.Max(0, MarginTop), Math.Max(0, Bounds.Height));
                    var mb = Math.Min(Math.Max(0, MarginBottom), Math.Max(0, Bounds.Height - mt));
                    var ml = Math.Min(Math.Max(0, MarginLeft), Math.Max(0, Bounds.Width));
                    var mr = Math.Min(Math.Max(0, MarginRight), Math.Max(0, Bounds.Width - ml));
                    var availW = Math.Max(0, Bounds.Width - ml - mr);
                    var availH = Math.Max(0, Bounds.Height - mt - mb);
                    // measured before wrapping: Measure reuses the list of lines that WrapLinesIntoScratch returns
                    var widthToCaret = TextOneLine && CaretIndex > 0
                        ? font.Measure(Text.Substring(0, Math.Min(CaretIndex, Text.Length)), int.MaxValue, oneLine: true).Width
                        : 0;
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
                        TextScroll.Measure(availH > 0 ? th : 0, font.LineHeight, Math.Max(0, availH));
                        // retail: UIElement_Text::SetCursorPosition scrolls to a cursor that left the view
                        if (CaretIndex != followedCaret && availH > 0)
                        {
                            followedCaret = CaretIndex;
                            if (CaretIndex >= 0 && (TextEditable || FindTextScrollbar() != null))
                            {
                                // the line the cursor is drawn on
                                var caretLine = 0;
                                while (caretLine < wrappedLines.Count - 1 && CaretIndex > wrappedLines[caretLine].StartIndex + wrappedLines[caretLine].Length)
                                    caretLine++;
                                TextScroll.Show(caretLine * font.LineHeight, Math.Min(font.LineHeight, availH));
                            }
                        }
                        scrollY = TextScroll.Offset;
                        FindTextScrollbar()?.SyncScrollbar(TextScroll);
                    }

                    var scrollX = 0;
                    if (TextOneLine && (TextEditable || CaretIndex >= 0) && availW > 0)
                    {
                        var totalW = wrappedLines.Count > 0 ? wrappedLines[0].Width : 0;
                        var maxScrollX = Math.Max(0, totalW - availW + 2);
                        if (maxScrollX == 0)
                            TextScrollOffsetX = 0;
                        else
                        {
                            var caretPx = CaretIndex >= 0 ? widthToCaret : totalW;
                            var viewW = Math.Max(1, availW - 2);
                            var curScrollX = Math.Clamp(TextScrollOffsetX, 0, maxScrollX);
                            if (caretPx < curScrollX)
                                curScrollX = caretPx;
                            else if (caretPx > curScrollX + viewW)
                                curScrollX = caretPx - viewW;
                            TextScrollOffsetX = Math.Clamp(curScrollX, 0, maxScrollX);
                            scrollX = TextScrollOffsetX;
                        }
                    }
                    else
                        TextScrollOffsetX = 0;

                    // Retail UIElement_Text::DrawSelf (acclient.c:162500-162555) clips glyphs to full Bounds (never margin-inset),
                    // passes max(scrollableHeight, fontHeight) including top+bottom margins to CalcJustification, and does not modulate glyph alpha by UIRegion.Alpha.
                    var textClip = effectiveClip.Intersect(Bounds);
                    if (!textClip.IsEmpty)
                    {
                        var effectiveTh = truncLine >= 0 ? (truncLine + 1) * font.LineHeight : th;
                        var scrollableH = effectiveTh + mt + mb;
                        var paperH = Math.Max(scrollableH, Bounds.Height);
                        var contentArg = Math.Max(scrollableH, font.LineHeight);
                        var oy = CalcJustification(paperH - mt - mb, contentArg, VerticalJustification) - scrollY;
                        var outline = TextOutlineEnabled && TextOutlineColor.HasValue ? TextOutlineColor.Value : (UiColor?)null;
                        SetTextLayout(font, Bounds.X + ml - scrollX, Bounds.Y + mt + oy, availW);
                        font.EmitTextFromLines(
                            list, Text, wrappedLines, Bounds.X + ml - scrollX, Bounds.Y + mt + oy, availW, TextColor, outline, textClip,
                            HorizontalJustification, TextColorRuns,
                            SelectionStart, SelectionEnd, TruncateString, truncLine, truncChar, truncWidth,
                            CaretIndex, CaretVisible);
                    }
                }
            }
        }

        /// <summary>
        /// Advances the state's media and smooth UIElement_Meter target fills across this subtree.
        /// </summary>
        public void UpdateAnimations(double dt)
        {
            if (dt <= 0.0)
                return;

            initialized = true;
            if (earlySounds != null)
            {
                foreach (var sound in earlySounds)
                    PlayMediaSound(sound);
                earlySounds = null;
            }
            // retail: media steps run on the global loop, shown or not
            if (media != null)
            {
                mediaElapsed += dt;
                RunMedia();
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

        private void StartMedia(List<MediaDesc> newMedia)
        {
            if (newMedia == null || newMedia.Count == 0)
                return;
            media = newMedia;
            mediaIndex = 0;
            mediaElapsed = 0.0;
            mediaPause = null;
            RunMedia();
        }

        // retail: MediaMachine::Update (0x00465BA0), which runs a state's media as a list of steps.
        // Movies are played by the intro screen.
        private void RunMedia()
        {
            while (mediaIndex < media.Count)
            {
                var step = media[mediaIndex];
                // These reach beyond the element, so they wait for it to be in its tree
                if (!initialized && step.Type is MediaType.Fade or MediaType.Message)
                    return;
                switch (step.Type)
                {
                    case MediaType.Image:
                        SetImage(step.File, step.DrawMode);
                        break;
                    case MediaType.Alpha:
                        // a mask for the mouse alone, never drawn
                        AlphaMaskTextureId = step.File;
                        break;
                    case MediaType.Cursor:
                        // retail: MediaMachine::Update_Cursor, the cursor shown while the mouse is over this element
                        CursorMedia = step.File != 0 ? step : null;
                        break;
                    case MediaType.Animation:
                        var played = step.Duration > 0f ? Math.Min((float)(mediaElapsed / step.Duration), 1f) : 0f;
                        if (step.Frames.Count > 0)
                            SetImage(step.Frames[(int)((step.Frames.Count - 1) * played + 0.5f)], step.DrawMode);
                        if (played < 1f)
                            return;
                        break;
                    case MediaType.Pause:
                        mediaPause ??= step.MinDuration + Random.Shared.NextDouble() * (step.MaxDuration - step.MinDuration);
                        if (mediaElapsed < mediaPause)
                            return;
                        break;
                    case MediaType.Fade:
                        var faded = step.Duration > 0f ? Math.Min((float)(mediaElapsed / step.Duration), 1f) : 1f;
                        if (!ScreenRoot.ScreenPlaysFadesAndSounds)
                            FadeSurface(step.StartAlpha + (step.EndAlpha - step.StartAlpha) * faded);
                        if (faded < 1f)
                            return;
                        break;
                    case MediaType.Sound:
                        if (!initialized)
                            (earlySounds ??= new List<MediaDesc>()).Add(step);
                        else
                            PlayMediaSound(step);
                        break;
                    case MediaType.Message:
                        if (Random.Shared.NextDouble() <= step.Probability)
                        {
                            var running = media;
                            for (var cur = this; cur != null; cur = cur.Parent)
                                cur.MediaMessage?.Invoke(this, step.MessageId);
                            // a listener changed the state, and the new one's media runs already
                            if (media != running)
                                return;
                        }
                        break;
                    case MediaType.State:
                        // retail: a failed roll is tried again each frame, and setting the current state does nothing
                        if (Random.Shared.NextDouble() > step.Probability || step.StateId == StateId)
                            return;
                        media = null;
                        SetState(step.StateId);
                        return;
                    case MediaType.Jump:
                        if (Random.Shared.NextDouble() <= step.Probability)
                            mediaIndex = (int)step.JumpItemIndex - 1;
                        break;
                }
                mediaIndex++;
                mediaElapsed = 0.0;
                mediaPause = null;
            }
            media = null;
        }

        private void PlayMediaSound(MediaDesc sound)
        {
            if (sound.File != 0 && !ScreenRoot.ScreenPlaysFadesAndSounds)
                ScreenRoot.MediaSound?.Invoke(sound.File, sound.SType);
        }

        // retail: UIRegion::SetImageByDID, where any mode but these two is opaque. An image set without a mode is blended.
        private void SetImage(uint textureId, uint drawMode)
        {
            ImageTextureId = textureId;
            ImageDrawMode = drawMode is 2u or 3u ? drawMode : 1u;
        }

        private UiElement ScreenRoot => Parent?.ScreenRoot ?? this;

        // retail: MediaMachine::Update_Fade sets the opacity of the surface the element is drawn into, its own or an ancestor's
        private void FadeSurface(float opacity)
        {
            var target = this;
            while (!target.OwnsSurface && target.Parent?.Parent != null)
                target = target.Parent;
            target.OwnsSurface = true;
            target.SurfaceOpacity = opacity;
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
                // retail: a ghosted button without that state keeps its look
                if (!HasState(StateDisabled))
                    return;
                targetState = StateDisabled;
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

        private void EmitChildren(UiDrawList list, Func<uint, (int Width, int Height)> getTextureSize, Func<uint, UiFont> getFont, UiRect effectiveClip, UiElement activeMeterOwner = null)
        {
            if (Children.Count == 0)
                return;

            // Draw back-to-front: higher ZLevel drawn first, lower ZLevel (-1) drawn last (on top); tie-break as DrawsAfter.
            var drawOrder = GetDrawOrderChildren();
            for (var i = 0; i < drawOrder.Count; i++)
            {
                var child = drawOrder[i];
                var childClip = effectiveClip;
                if (child.ElementId == 2u && activeMeterOwner != null && activeMeterOwner.FillFraction < 1f)
                {
                    if (activeMeterOwner.MeterMoveFill)
                    {
                        var savedBounds = child.Bounds;
                        // Retail UIElement_Meter::UpdateChild shifts child 2 and its descendant subtree by parent meter Bounds dimensions.
                        var moved = ComputeMeterMovedBounds(savedBounds, activeMeterOwner.Bounds, activeMeterOwner.FillFraction, activeMeterOwner.FillDirection);
                        var dx = moved.X - savedBounds.X;
                        var dy = moved.Y - savedBounds.Y;
                        child.OffsetSubtreeBounds(dx, dy);
                        childClip = effectiveClip.Intersect(savedBounds);
                        if (!childClip.IsEmpty)
                            child.EmitDraws(list, getTextureSize, getFont, childClip, activeMeterOwner: null);
                        child.OffsetSubtreeBounds(-dx, -dy);
                        continue;
                    }
                    childClip = effectiveClip.Intersect(ComputeMeterClip(child.Bounds, activeMeterOwner.FillFraction, activeMeterOwner.FillDirection));
                    if (!childClip.IsEmpty)
                        child.EmitDraws(list, getTextureSize, getFont, childClip, activeMeterOwner: null);
                    continue;
                }
                if (!childClip.IsEmpty)
                    child.EmitDraws(list, getTextureSize, getFont, childClip, activeMeterOwner);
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
