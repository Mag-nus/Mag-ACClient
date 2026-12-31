using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;

using Mag_ACClient.Mods;
using Mag_ACClient.Mods.UI;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public sealed partial class ModUiHost
    {
        // Mod controls are built from the game's own dat elements.
        private static uint ChatWindowsLayoutId => HudController.LayoutMainHud;
        private const uint ChatWindowId = 0x10000505u;
        private const uint ChatWindowTitleId = 0x100004D9u;
        private const uint ChatWindowCloseId = 0x1000052Au;
        private const uint ChatWindowContentId = 0x10000010u;
        private const uint ChatWindowScrollbarId = 0x10000012u;
        private const uint ChatWindowEntryRowId = 0x10000509u;
        private const uint ChatEntryFrameId = 0x1000052Bu;
        private const uint LampId = 0x10000328u;
        private const uint LabelId = 0x10000377u;

        private static uint OptionsLayoutId => DatIds.Layout(0x1000002C);
        private static uint FriendsLayoutId => DatIds.Layout(0x10000094);

        // the layouts written as numbers are not in the master map
        private static readonly (uint Layout, uint Element) LabelElement = (0x2100003Fu, LabelId);
        private static readonly (uint Layout, uint Element) HeaderElement = (0x21000045u, 0x10000249u);
        private static (uint Layout, uint Element) DividerElement => (OptionsLayoutId, 0x10000217u);
        private static readonly (uint Layout, uint Element) ButtonElement = (0x21000040u, 0x100002CDu);
        private static (uint Layout, uint Element) CheckboxElement => (OptionsLayoutId, 0x10000219u);
        private static (uint Layout, uint Element) TextFieldElement => (FriendsLayoutId, 0x1000051Bu);
        private static readonly (uint Layout, uint Element) ComboElement = (0x21000043u, 0x10000353u);
        private static readonly (uint Layout, uint Element) SliderElement = (0x2100003Eu, 0x1000036Eu);
        private static (uint Layout, uint Element) TabElement => (OptionsLayoutId, 0x1000020Du);
        private static (uint Layout, uint Element) ListElement => (FriendsLayoutId, 0x10000517u);
        private static (uint Layout, uint Element) ScrollbarElement => (HudController.LayoutKeyboard, 0x10000026u);

        private const int ScrollStep = 24;
        private const int TabEndsWidth = 34;
        private const int ListCellInset = 4;
        private const int SliderValueWidth = 44;
        private static readonly UiColor PlaceholderColor = new UiColor(164, 156, 138, 255);

        /// <summary>
        /// What draws one mod control.
        /// </summary>
        private sealed class ModView
        {
            public ModControl Control;
            public UiElement Element;
            public int DatHeight;

            // a scroll panel's or a list's
            public readonly ScrollState Scroll = new ScrollState();
            public UiElement Scrollbar;
            public int SyncedOffset;

            public UiElement List;
            public int RowHeight;
            public UiElement Header;
            public readonly List<UiElement> Titles = new List<UiElement>();
            public UiElement Slider;
            public UiElement ValueLabel;
            public readonly List<UiElement> Tabs = new List<UiElement>();
            public UiColor DatTextColor;
            public uint DatFontId;
        }

        private readonly UiElement root = new UiElement { MouseVisible = false };
        private readonly HudWindowManager windowManager;

        // weak: a view holds its control, which must stay collectible once its mod is unloaded
        private readonly ConditionalWeakTable<ModControl, ModView> views = new ConditionalWeakTable<ModControl, ModView>();
        private readonly ConditionalWeakTable<UiElement, ModView> viewsByElement = new ConditionalWeakTable<UiElement, ModView>();
        private readonly List<ModView> arranged = new List<ModView>();

        private static UiElement Load((uint Layout, uint Element) source)
        {
            var element = UiElement.FromLayoutChild(source.Layout, source.Element);
            return element == null ? null : Unplaced(element);
        }

        // placed by the host, and drawn in the order it is added
        private static UiElement Unplaced(UiElement element)
        {
            element.LeftEdge = element.TopEdge = element.RightEdge = element.BottomEdge = 0;
            element.ZLevel = 0;
            element.UiReadOrder = 0;
            return element;
        }

        // the whole picture over the element, where the dat's draw modes would repeat it past its own size
        private static void Stretch(UiElement element)
        {
            element.ImageDrawnByOwner = true;
            element.CustomDraw = static (el, list, clip) =>
                list.AddImage(el.ImageTextureId, el.Bounds, new Vector4(0f, 0f, 1f, 1f), UiColor.White, clip, el.ImageDrawMode == 1u ? (byte)0 : (byte)2);
        }

        private static void PassMouseThrough(UiElement element)
        {
            element.MouseVisible = false;
            foreach (var child in element.Children)
                PassMouseThrough(child);
        }

        private static void PassChildrenThrough(UiElement element)
        {
            foreach (var child in element.Children)
                PassMouseThrough(child);
        }

        private static void Put(UiElement parent, UiElement element, UiRect parentRect, UiRect rect)
        {
            element.AuthoredX = rect.X - parentRect.X;
            element.AuthoredY = rect.Y - parentRect.Y;
            element.ResizeAuthored(rect.Width, rect.Height);
            parent.AddChild(element);
        }

        private UiFont FontOf(uint fontId) => activeFontResolver?.Invoke(fontId);

        private ModView ViewFor(ModControl control)
        {
            if (views.TryGetValue(control, out var view))
                return view;

            view = CreateView(control);
            if (view == null)
                return null;

            view.Control = control;
            view.DatHeight = view.Element.AuthoredHeight;
            view.DatTextColor = view.Element.TextColor;
            view.DatFontId = view.Element.FontId;
            views.Add(control, view);
            viewsByElement.Add(view.List ?? view.Element, view);
            if (view.Header != null)
                viewsByElement.Add(view.Header, view);
            return view;
        }

        private ModView CreateView(ModControl control)
        {
            switch (control)
            {
                case ModScrollPanel:
                {
                    var view = new ModView { Element = new UiElement { ClipChildren = true }, Scrollbar = Load(ScrollbarElement) };
                    view.Element.Scrolled = (_, delta) => view.Scroll.StepBy(-delta);
                    return view;
                }

                case ModPanel:
                case ModTabControl:
                    return new ModView { Element = new UiElement() };

                case ModCanvas canvas:
                {
                    var element = new UiElement
                    {
                        CustomDraw = (el, list, clip) =>
                        {
                            var bounds = clip.Intersect(el.Bounds);
                            if (!bounds.IsEmpty)
                                DrawModCanvas(canvas, new ModCanvas2DAdapter(list, el.Bounds, bounds, activeFontResolver));
                        }
                    };
                    element.Scrolled = (el, delta) => canvas.RaiseMouseWheel(lastMouseX - el.Bounds.X, lastMouseY - el.Bounds.Y, delta, lastMods);
                    return new ModView { Element = element };
                }

                case ModListView:
                {
                    var list = Load(ListElement);
                    var scrollbar = Load(ScrollbarElement);
                    var header = Load(HeaderElement);
                    if (list == null || scrollbar == null || header == null)
                        return null;

                    var (layout, row) = list.RowTemplate(0);
                    var view = new ModView
                    {
                        Element = new UiElement(), List = list, Scrollbar = scrollbar, Header = header,
                        RowHeight = UiElement.FromLayoutElement(layout, row)?.AuthoredHeight ?? 0
                    };
                    header.Text = string.Empty;
                    Stretch(header);
                    list.ClipChildren = true;
                    list.Scrolled = (_, delta) => view.Scroll.StepBy(-delta);
                    return view;
                }

                case ModSlider:
                {
                    var slider = Load(SliderElement);
                    var value = Load(LabelElement);
                    if (slider == null || value == null)
                        return null;

                    PassMouseThrough(slider);
                    slider.MouseVisible = true;
                    value.TextOneLine = true;
                    value.VerticalJustification = 1u;
                    return new ModView { Element = new UiElement { AuthoredHeight = slider.AuthoredHeight }, Slider = slider, ValueLabel = value };
                }

                case ModTextBox:
                {
                    var field = Load(TextFieldElement);
                    if (field == null)
                        return null;

                    // the frame the chat entry shows
                    if (Load((ChatWindowsLayoutId, ChatEntryFrameId)) is { } frame)
                    {
                        frame.Visible = true;
                        frame.ResizeAuthored(field.AuthoredWidth, field.AuthoredHeight);
                        frame.LeftEdge = frame.TopEdge = frame.RightEdge = frame.BottomEdge = 1;
                        PassMouseThrough(frame);
                        field.AddChild(frame);
                    }
                    return new ModView { Element = field };
                }

                case ModCheckbox or ModButton:
                {
                    var element = Load(control is ModButton ? ButtonElement : CheckboxElement);
                    if (element == null)
                        return null;

                    PassChildrenThrough(element);
                    element.Clicked = control is ModButton button
                        ? _ => button.RaiseClick()
                        : _ => ((ModCheckbox)control).IsChecked ^= true;
                    return new ModView { Element = element };
                }

                default:
                {
                    var source = control switch
                    {
                        ModLabel => LabelElement,
                        ModSectionHeader => HeaderElement,
                        ModDivider => DividerElement,
                        ModComboBox => ComboElement,
                        _ => default
                    };
                    var element = source.Layout != 0 ? Load(source) : null;
                    if (element == null)
                        return null;

                    if (control is ModSectionHeader)
                        Stretch(element);
                    return new ModView { Element = element };
                }
            }
        }

        /// <summary>
        /// Brings the game elements up to date with what the mods describe, and lays them out.
        /// </summary>
        private void ArrangeViews()
        {
            root.Children.Clear();
            arranged.Clear();
            root.AuthoredWidth = viewportWidth;
            root.AuthoredHeight = viewportHeight;
            var screen = new UiRect(0, 0, viewportWidth, viewportHeight);

            for (var i = 0; i < overlays.Count; i++)
            {
                var overlay = overlays[i];
                if (!IsShown(overlay))
                    continue;

                ClampOverlayToViewport(overlay);
                var rect = new UiRect(overlay.X, overlay.Y, overlay.Width, overlay.Height);
                var element = overlay.Element ??= new UiElement { OwnsSurface = true };
                element.MouseVisible = !overlay.ClickThrough;
                element.SurfaceOpacity = overlay.Opacity;
                element.Children.Clear();
                Put(root, element, screen, rect);
                Arrange(overlay.Content, rect, element, rect);
            }

            for (var i = 0; i < windows.Count; i++)
                if (IsShown(windows[i]))
                    ArrangeWindow(windows[i]);

            ArrangeBar(screen);
            ArrangePopup(screen);
            // before the layout, which places the rows where they are scrolled to
            popup?.Dropdown.Sync(lastMouseX, lastMouseY);
            root.Layout(screen, viewportWidth, viewportHeight);
        }

        private bool IsShown(ManagedWindow win) => win.Visible && (currentPhase == ClientPhase.InWorld || win.ShowInPregame);

        private bool IsShown(ManagedHudOverlay overlay) => overlay.Visible && (currentPhase == ClientPhase.InWorld || overlay.ShowInPregame);

        private bool BuildWindow(ManagedWindow win)
        {
            if (win.Element != null)
                return true;

            var element = Load((ChatWindowsLayoutId, ChatWindowId));
            var title = element?.FindById(ChatWindowTitleId);
            var close = element?.FindById(ChatWindowCloseId);
            var content = element?.FindById(ChatWindowContentId);
            if (title == null || close == null || content == null)
                return false;

            element.Visible = true;
            element.MinWidth = win.MinWidth;
            element.MinHeight = win.MinHeight;
            element.MaxWidth = 0;
            element.MaxHeight = 0;
            element.Children.RemoveAll(child => child.ElementId is ChatWindowScrollbarId or ChatWindowEntryRowId);

            // the background under the chat log takes the room of its scrollbar and entry row too
            content.Children.Clear();
            content.AuthoredWidth = element.AuthoredWidth - content.AuthoredX * 2;
            content.AuthoredHeight = element.AuthoredHeight - content.AuthoredY - content.AuthoredX;

            // the drag bar is over the title
            title.MouseVisible = false;
            title.TextOneLine = true;
            close.Clicked = _ => win.Visible = false;
            win.Element = element;
            win.TitleElement = title;
            win.CloseElement = close;
            win.ContentElement = content;
            return true;
        }

        private void ArrangeWindow(ManagedWindow win)
        {
            if (!BuildWindow(win))
                return;

            var shown = ShownRect(win);
            var element = win.Element;
            var content = win.ContentElement;
            content.Children.Clear();
            element.LeftEdge = element.TopEdge = 1;
            element.RightEdge = element.BottomEdge = 0;
            element.AuthoredX = shown.X;
            element.AuthoredY = shown.Y;
            element.ResizeAuthored(shown.Width, shown.Height);
            element.SurfaceOpacity = ReferenceEquals(activeWindow, win) ? win.ActiveOpacity : win.InactiveOpacity;
            foreach (var part in element.Children)
            {
                if (part != content)
                    part.ApplyFloatyLockState(IsLayoutLocked);
                if (part.Type == UiElement.ResizeBarElementType)
                    part.MouseVisible = win.Resizable;
            }
            win.TitleElement.Text = win.Title;
            win.CloseElement.Visible = win.Closable;
            root.AddChild(element);

            var rect = new UiRect(shown.X + content.AuthoredX, shown.Y + content.AuthoredY, content.AuthoredWidth, content.AuthoredHeight);
            Arrange(win.Content, rect, content, rect);
        }

        // The height a control takes in a stack that doesn't fill it out.
        private int NaturalHeight(ModControl control, int width)
        {
            switch (control)
            {
                case ModPanel panel:
                    return panel.Height > 0 ? panel.Height : StackHeight(panel, width);
                case ModListView list:
                    return list.Height;
                case ModCanvas canvas:
                    return canvas.Height;
                case ModTabControl tabs:
                    return TabHeight() + (tabs.SelectedPage?.Content is { } page ? NaturalHeight(page, width) : 0);
                case ModLabel label:
                {
                    if (ViewFor(label) is not { } view || FontOf(label.FontId != 0 ? label.FontId : view.DatFontId) is not { } font)
                        return 0;
                    return label.Wrap && !string.IsNullOrEmpty(label.Text)
                        ? font.Measure(label.Text, Math.Max(20, width), oneLine: false).Height
                        : font.LineHeight;
                }
                default:
                    return ViewFor(control)?.DatHeight ?? 0;
            }
        }

        private int StackHeight(ModPanel panel, int width)
        {
            var inner = Math.Max(0, width - panel.Padding * 2);
            var total = 0;
            var tallest = 0;
            var count = 0;
            var rowShare = panel.LayoutMode == ModLayoutMode.HorizontalStack ? FillShare(panel, inner, 0) : 0;
            foreach (var child in panel.Children)
            {
                if (!child.Visible)
                    continue;

                var childWidth = panel.LayoutMode != ModLayoutMode.HorizontalStack
                    ? child.Width > 0 ? Math.Min(child.Width, inner) : inner
                    : child.FillWidth ? rowShare : child.Width > 0 ? child.Width : 80;
                var height = NaturalHeight(child, childWidth);
                if (panel.LayoutMode == ModLayoutMode.Fixed)
                    height += child.Y;
                total += height;
                tallest = Math.Max(tallest, height);
                count++;
            }
            var content = panel.LayoutMode == ModLayoutMode.VerticalStack ? total + Math.Max(0, count - 1) * panel.Spacing : tallest;
            return content + panel.Padding * 2;
        }

        private int TabHeight() => tabHeight ??= Load(TabElement)?.AuthoredHeight ?? 0;
        private int? tabHeight;

        private void Arrange(ModControl control, UiRect available, UiElement parent, UiRect parentRect)
        {
            if (control == null || !control.Visible || ViewFor(control) is not { } view)
                return;

            var fixedHeight = control switch
            {
                ModPanel p => p.Height,
                ModListView l => l.Height,
                ModCanvas c => c.Height,
                _ => 0
            };
            var width = control.FillWidth || control.Width <= 0 ? available.Width : Math.Min(control.Width, available.Width);
            var height = control.FillHeight || fixedHeight <= 0 ? available.Height : fixedHeight;
            // a wrapped label grows to the height the panel measured for its text
            if (control is ModLabel { Wrap: true })
                height = Math.Max(height, available.Height);
            var rect = new UiRect(available.X, available.Y, Math.Max(0, width), Math.Max(0, height));
            control.ComputedBounds = new ModRect(rect.X, rect.Y, rect.Width, rect.Height);

            var element = view.Element;
            if (control is ModPanel or ModTabControl or ModSlider or ModListView)
                element.Children.Clear();
            element.TooltipText = (control as ModCanvas)?.DynamicTooltip is { Length: > 0 } dynamic ? dynamic : control.Tooltip;
            Put(parent, element, parentRect, rect);
            arranged.Add(view);

            switch (control)
            {
                case ModTabControl tabs:
                    ArrangeTabs(view, tabs, rect);
                    break;
                case ModPanel panel:
                    ArrangeChildren(panel, view, rect);
                    if (panel is ModScrollPanel scroll)
                        ArrangeScroll(view, scroll, rect);
                    break;
                case ModListView list:
                    ArrangeList(view, list, rect);
                    break;
                case ModSlider slider:
                    ArrangeSlider(view, slider, rect);
                    break;
                case ModLabel label:
                    element.Text = label.Text;
                    element.FontId = label.FontId != 0 ? label.FontId : view.DatFontId;
                    element.TextColor = ModCanvas2DAdapter.ToUiColor(label.Color);
                    element.TextOneLine = !label.Wrap;
                    element.HorizontalJustification = label.Alignment == ModTextAlignment.Center ? 1u : label.Alignment == ModTextAlignment.Right ? 3u : 2u;
                    element.VerticalJustification = label.Wrap ? 4u : 1u;
                    break;
                case ModSectionHeader header:
                    element.Text = header.Text;
                    break;
                case ModButton button:
                    ArrangeButtonIcon(element, button);
                    element.Text = button.Text;
                    break;
                case ModCheckbox checkbox:
                    element.Text = checkbox.Label;
                    break;
                case ModComboBox combo:
                    (element.MenuDisplay ?? element).Text = combo.SelectedItem;
                    break;
                case ModTextBox box:
                    ArrangeTextBox(view, box);
                    break;
            }
        }

        private void ArrangeChildren(ModPanel panel, ModView view, UiRect rect)
        {
            var element = view.Element;
            var scroll = panel as ModScrollPanel;
            var pad = panel.Padding;
            var innerX = rect.X + pad;
            var innerY = rect.Y + pad;
            var reserved = scroll != null && scroll.ContentHeight > Math.Max(1, rect.Height - pad * 2)
                ? (view.Scrollbar?.AuthoredWidth ?? 0) + 2
                : 0;
            var innerW = Math.Max(0, rect.Width - pad * 2 - reserved);
            var innerH = Math.Max(0, rect.Height - pad * 2);
            var children = panel.Children;

            if (panel.LayoutMode == ModLayoutMode.Fixed)
            {
                foreach (var child in children)
                {
                    if (!child.Visible)
                        continue;
                    var width = child.FillWidth ? Math.Max(0, innerW - child.X) : child.Width > 0 ? child.Width : innerW;
                    var height = child.FillHeight ? Math.Max(0, innerH - child.Y) : NaturalHeight(child, width);
                    Arrange(child, new UiRect(innerX + child.X, innerY + child.Y, width, height), element, rect);
                }
                return;
            }

            var vertical = panel.LayoutMode == ModLayoutMode.VerticalStack;
            var fillEach = FillShare(panel, innerW, innerH);
            var cursor = vertical ? innerY - (scroll?.ScrollOffset ?? 0) : innerX;
            var start = cursor;

            foreach (var child in children)
            {
                if (!child.Visible)
                    continue;

                if (vertical)
                {
                    var width = child.FillWidth || child.Width <= 0 ? innerW : Math.Min(child.Width, innerW);
                    var height = child.FillHeight && scroll == null ? fillEach : NaturalHeight(child, width);
                    Arrange(child, new UiRect(innerX, cursor, width, height), element, rect);
                    cursor += height + panel.Spacing;
                }
                else
                {
                    var width = child.FillWidth ? fillEach : child.Width > 0 ? child.Width : 80;
                    var height = child.FillHeight || child is ModTabControl or ModPanel { Height: <= 0 } ? innerH : Math.Min(NaturalHeight(child, width), innerH);
                    // controls of different heights share the row's middle
                    var y = child is ModPanel or ModListView or ModCanvas or ModTabControl ? innerY : innerY + (innerH - height) / 2;
                    Arrange(child, new UiRect(cursor, y, width, height), element, rect);
                    cursor += width + panel.Spacing;
                }
            }

            if (scroll != null)
            {
                scroll.ContentHeight = Math.Max(0, cursor - start - panel.Spacing);
                scroll.ScrollOffset = Math.Clamp(scroll.ScrollOffset, 0, Math.Max(0, scroll.ContentHeight - innerH));
            }
        }

        // What each child that fills a stack gets of it.
        private int FillShare(ModPanel panel, int innerW, int innerH)
        {
            var vertical = panel.LayoutMode == ModLayoutMode.VerticalStack;
            bool Fills(ModControl child) => vertical ? child.FillHeight && panel is not ModScrollPanel : child.FillWidth;

            var fillCount = 0;
            var visibleCount = 0;
            foreach (var child in panel.Children)
            {
                if (!child.Visible)
                    continue;
                visibleCount++;
                if (Fills(child))
                    fillCount++;
            }
            // measuring the others costs text layout, and nothing reads the share
            if (fillCount == 0)
                return 0;

            var taken = 0;
            foreach (var child in panel.Children)
                if (child.Visible && !Fills(child))
                    taken += vertical ? NaturalHeight(child, child.FillWidth || child.Width <= 0 ? innerW : Math.Min(child.Width, innerW)) : child.Width > 0 ? child.Width : 80;

            var room = (vertical ? innerH : innerW) - taken - panel.Spacing * (visibleCount - 1);
            return Math.Max(vertical ? 20 : 24, room / fillCount);
        }

        private void ArrangeScroll(ModView view, ModScrollPanel scroll, UiRect rect)
        {
            if (view.Scrollbar is not { } bar)
                return;

            if (scroll.ScrollOffset != view.SyncedOffset)
                view.Scroll.Offset = scroll.ScrollOffset;
            view.Scroll.Measure(scroll.ContentHeight, ScrollStep, Math.Max(1, rect.Height - scroll.Padding * 2));
            CommitScroll(view);

            Put(view.Element, bar, rect, new UiRect(rect.Right - bar.AuthoredWidth, rect.Y + 1, bar.AuthoredWidth, Math.Max(0, rect.Height - 2)));
            bar.SyncScrollbar(view.Scroll);
            bar.Visible = view.Scroll.MaxOffset > 0;
        }

        // A list counts its scroll offset in rows, a scroll panel in pixels.
        private static void CommitScroll(ModView view)
        {
            if (view.Control is ModListView list)
                view.SyncedOffset = list.ScrollOffset = view.Scroll.Offset / Math.Max(1, view.RowHeight);
            else if (view.Control is ModScrollPanel panel)
                view.SyncedOffset = panel.ScrollOffset = view.Scroll.Offset;
        }

        private void ArrangeList(ModView view, ModListView list, UiRect rect)
        {
            var listEl = view.List;
            var bar = view.Scrollbar;
            var headerHeight = list.ShowHeader && list.Columns.Count > 0 ? view.Header.AuthoredHeight : 0;
            var body = new UiRect(rect.X, rect.Y + headerHeight, rect.Width, Math.Max(0, rect.Height - headerHeight));
            var rowHeight = Math.Max(1, view.RowHeight);
            var barWidth = list.Rows.Count * rowHeight > body.Height ? bar.AuthoredWidth : 0;
            var listRect = new UiRect(body.X, body.Y, Math.Max(0, body.Width - barWidth), body.Height);

            if (headerHeight > 0)
            {
                var headerRect = new UiRect(rect.X, rect.Y, rect.Width, headerHeight);
                view.Header.Children.Clear();
                view.Header.ResizeAuthored(headerRect.Width, headerRect.Height);
                var x = headerRect.X + ListCellInset;
                for (var c = 0; c < list.Columns.Count; c++)
                {
                    var column = list.Columns[c];
                    if (c == view.Titles.Count)
                    {
                        var created = Load(LabelElement);
                        if (created == null)
                            break;
                        created.TextOneLine = true;
                        created.HorizontalJustification = 2u;
                        created.VerticalJustification = 1u;
                        created.MouseVisible = false;
                        view.Titles.Add(created);
                    }
                    view.Titles[c].Text = column.Title;
                    var titleWidth = c == list.Columns.Count - 1 ? headerRect.Right - x : column.Width - ListCellInset;
                    Put(view.Header, view.Titles[c], headerRect, new UiRect(x, headerRect.Y, Math.Max(1, titleWidth), headerRect.Height));
                    x += column.Width;
                }
                Put(view.Element, view.Header, rect, headerRect);
            }

            listEl.TooltipText = list.Tooltip;
            Put(view.Element, listEl, rect, listRect);
            Put(view.Element, bar, rect, new UiRect(body.Right - bar.AuthoredWidth, body.Y, bar.AuthoredWidth, body.Height));

            if (list.ScrollOffset != view.SyncedOffset)
                view.Scroll.Offset = list.ScrollOffset * rowHeight;
            var selected = list.SelectedIndex >= 0 && list.SelectedIndex < list.Rows.Count ? list.Rows[list.SelectedIndex] : null;
            HudController.SyncListRows(listEl, bar, view.Scroll, list.Rows, row => row == selected,
                (element, row) => FillRow(element, list, row, listRect.Width));
            CommitScroll(view);
            bar.Visible = view.Scroll.MaxOffset > 0;
        }

        private void FillRow(UiElement element, ModListView list, ModListRow row, int width)
        {
            var columns = list.Columns.Count > 0 ? list.Columns.Count : row.Cells.Count;
            var matches = element.Children.Count == columns;
            for (var c = 0; matches && c < columns; c++)
                matches = element.Children[c].ElementId == (KindOf(list, c) == ModListColumnKind.Text ? LabelId : LampId);
            if (!matches)
            {
                element.Children.Clear();
                for (var c = 0; c < columns; c++)
                {
                    var cellElement = KindOf(list, c) == ModListColumnKind.Text ? Load(LabelElement) : Load(CheckboxElement)?.FindById(LampId);
                    if (cellElement == null)
                        return;
                    cellElement.MouseVisible = false;
                    // the list takes the press on a lamp, so it is no button of its own
                    cellElement.HasPressedState = false;
                    if (KindOf(list, c) == ModListColumnKind.Icon)
                        Stretch(cellElement);
                    element.AddChild(Unplaced(cellElement));
                }
            }

            element.ResizeAuthored(width, element.AuthoredHeight);
            var x = ListCellInset;
            var cutOff = false;
            for (var c = 0; c < columns; c++)
            {
                var kind = KindOf(list, c);
                // the last column takes the rest of the row
                var columnWidth = c == columns - 1 ? width - x : list.Columns.Count > 0 ? list.Columns[c].Width : width - ListCellInset * 2;
                var cell = c < row.Cells.Count ? row.Cells[c] : null;
                var part = element.Children[c];
                part.Visible = cell != null;
                part.AuthoredX = x;
                x += columnWidth;
                if (cell == null)
                    continue;

                if (kind == ModListColumnKind.Text)
                {
                    part.AuthoredY = 0;
                    part.ResizeAuthored(Math.Max(1, columnWidth - ListCellInset), element.AuthoredHeight);
                    part.Text = cell.Text;
                    part.TextColor = cell.Color is { } color ? ModCanvas2DAdapter.ToUiColor(color) : UiColor.White;
                    part.TextOneLine = true;
                    part.HorizontalJustification = 2u;
                    part.VerticalJustification = 1u;
                    cutOff |= FontOf(part.FontId)?.Measure(cell.Text, int.MaxValue, oneLine: true).Width > part.AuthoredWidth;
                    continue;
                }

                part.AuthoredY = (element.AuthoredHeight - part.AuthoredHeight) / 2;
                if (kind == ModListColumnKind.Checkbox)
                    part.SetState(cell.Checked ? UiElement.StateSelected : UiElement.StateNormal);
                else
                {
                    part.ImageTextureId = cell.IconTexture is { IsValid: true } ? cell.IconTexture.TextureId : cell.IconTextureId;
                    part.Visible = part.ImageTextureId != 0;
                }
            }
            // only the row under the mouse is read, and this runs for every row each frame
            element.TooltipText = cutOff && element.Bounds.Contains(lastMouseX, lastMouseY) ? string.Join("  |  ", row.Cells.Select(cell => cell?.Text).Where(text => !string.IsNullOrEmpty(text))) : null;
        }

        private static ModListColumnKind KindOf(ModListView list, int column) =>
            column < list.Columns.Count ? list.Columns[column].Kind : ModListColumnKind.Text;

        private void ArrangeSlider(ModView view, ModSlider slider, UiRect rect)
        {
            var track = view.Slider;
            var valueWidth = slider.ShowValue ? SliderValueWidth : 0;
            var trackRect = new UiRect(rect.X, rect.Y + (rect.Height - view.DatHeight) / 2, Math.Max(20, rect.Width - valueWidth - 4), view.DatHeight);
            Put(view.Element, track, rect, trackRect);
            if (track.ScrollbarThumb is { } thumb)
            {
                var fraction = slider.Max > slider.Min ? Math.Clamp((slider.Value - slider.Min) / (slider.Max - slider.Min), 0f, 1f) : 0f;
                thumb.AuthoredX = (int)MathF.Round((track.AuthoredWidth - thumb.AuthoredWidth) * fraction);
            }

            if (!slider.ShowValue)
                return;

            view.ValueLabel.Text = slider.Value.ToString(slider.ValueFormat, CultureInfo.InvariantCulture);
            // the track is lower than a line of text
            var textHeight = Math.Max(rect.Height, FontOf(view.ValueLabel.FontId)?.LineHeight ?? 0);
            Put(view.Element, view.ValueLabel, rect, new UiRect(trackRect.Right + 6, rect.Y + (rect.Height - textHeight) / 2, valueWidth, textHeight));
        }

        private void ArrangeTabs(ModView view, ModTabControl tabs, UiRect rect)
        {
            var x = rect.X;
            var tabHeight = TabHeight();
            for (var i = 0; i < tabs.Pages.Count; i++)
            {
                if (i == view.Tabs.Count)
                {
                    var created = Load(TabElement);
                    if (created == null)
                        return;
                    PassChildrenThrough(created);
                    var index = i;
                    created.Clicked = _ => tabs.SelectTab(index);
                    view.Tabs.Add(created);
                }

                var tab = view.Tabs[i];
                tab.SetState(i == tabs.SelectedIndex ? UiElement.StateTabSelected : UiElement.StateTabUnselected);
                tab.Text = tabs.Pages[i].Title;
                var width = (FontOf(tab.FontId)?.Measure(tab.Text, int.MaxValue, oneLine: true).Width ?? tab.Text.Length * 7) + TabEndsWidth;
                Put(view.Element, tab, rect, new UiRect(x, rect.Y, width, tabHeight));
                x += width;
            }

            if (tabs.SelectedPage?.Content is { } page)
                Arrange(page, new UiRect(rect.X, rect.Y + tabHeight, rect.Width, Math.Max(0, rect.Height - tabHeight)), view.Element, rect);
        }

        private static void ArrangeButtonIcon(UiElement element, ModButton button)
        {
            var textureId = button.IconTexture is { IsValid: true } ? button.IconTexture.TextureId : button.IconTextureId;
            var icon = element.Children.Find(child => child.ElementId == 0);
            if (textureId == 0)
            {
                if (icon != null)
                    element.Children.Remove(icon);
                return;
            }

            if (icon == null)
            {
                element.AddChild(icon = new UiElement { MouseVisible = false, ZLevel = -1 });
                Stretch(icon);
            }
            icon.ImageTextureId = textureId;
            icon.AuthoredWidth = icon.AuthoredHeight = button.IconSize;
            icon.AuthoredX = 8;
            icon.AuthoredY = (element.AuthoredHeight - button.IconSize) / 2;
        }

        private void ArrangeTextBox(ModView view, ModTextBox box)
        {
            var element = view.Element;
            var focused = ReferenceEquals(focusedTextBox, box);
            var placeholder = !focused && string.IsNullOrEmpty(box.Text);
            element.TextColor = placeholder ? PlaceholderColor : view.DatTextColor;
            if (focused)
                element.ShowEditor(EditorFor(box), IsCaretBlinkedOn);
            else
            {
                element.HideEditor();
                element.Text = placeholder ? box.Placeholder : box.Text;
            }
        }

        private static bool IsCaretBlinkedOn =>
            InputSettings.CaretBlinkSeconds <= 0.0 || ((long)(Environment.TickCount64 / 1000.0 / InputSettings.CaretBlinkSeconds) & 1) == 0;

        private static bool IsEnabled(ModControl control)
        {
            for (var cur = control; cur != null; cur = cur.Parent)
                if (!cur.Enabled)
                    return false;
            return true;
        }

        // The hover, pressed and selected looks, which go by where the elements were laid out.
        private void SyncLooks(UiElement hovered)
        {
            foreach (var view in arranged)
            {
                var element = view.Element;
                var isOver = UiAutomation.IsDescendantOrSelf(hovered, element);
                switch (view.Control)
                {
                    case ModButton button:
                        element.SyncButtonState(IsEnabled(button), isOver, pressedElement == element);
                        break;
                    case ModCheckbox checkbox:
                        element.SyncButtonState(IsEnabled(checkbox), isOver, pressedElement == element, checkbox.IsChecked);
                        break;
                    case ModComboBox combo:
                        element.SyncButtonState(IsEnabled(combo), isOver, heldElement == element, ReferenceEquals(popup?.Combo, combo));
                        break;
                }

                if (view.Scrollbar is { } bar)
                {
                    var (first, last) = bar.GetScrollbarButtons();
                    SetPartState(first, repeatElement == first);
                    SetPartState(last, repeatElement == last);
                    SetPartState(bar.ScrollbarThumb, scrollbarDrag.IsActive && ReferenceEquals(pressedScrollView, view));
                }
            }

            foreach (var win in windows)
                win.CloseElement?.SyncButtonState(true, UiAutomation.IsDescendantOrSelf(hovered, win.CloseElement), pressedElement == win.CloseElement);

            SyncBarLooks(hovered);
            if (popup != null)
            {
                if (popup.Dropdown.Scrollbar is { } popupBar)
                {
                    var (up, down) = popupBar.GetScrollbarButtons();
                    SetPartState(up, repeatElement == up);
                    SetPartState(down, repeatElement == down);
                    SetPartState(popupBar.ScrollbarThumb, scrollbarDrag.IsActive && pressedScrollView == null);
                }
            }

            void SetPartState(UiElement part, bool pressed)
            {
                part?.SetState(pressed ? UiElement.StatePressed : part.Bounds.Contains(lastMouseX, lastMouseY) ? UiElement.StateHover : UiElement.StateNormal);
            }
        }
    }
}
