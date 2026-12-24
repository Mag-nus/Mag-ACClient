using System;
using System.Collections.Generic;
using System.Globalization;

using Mag_ACClient.Mods;
using Mag_ACClient.Mods.UI;

namespace Mag_ACClient.UI
{
    public sealed partial class ModUiHost
    {
        private UiRect GetWindowContentRect(ManagedWindow win) =>
            win.IsClickThrough
                ? new UiRect(win.X, win.Y, win.Width, win.Height)
                : new UiRect(
                    win.X + ModAcTheme.WindowBorderThickness + 1,
                    win.Y + ModAcTheme.WindowBorderThickness + ModAcTheme.TitleBarHeight + 1,
                    Math.Max(0, win.Width - (ModAcTheme.WindowBorderThickness + 1) * 2),
                    Math.Max(0, win.Height - ModAcTheme.TitleBarHeight - ModAcTheme.WindowBorderThickness * 2 - 2));

        private (UiRect CloseRect, UiRect HudModeRect) GetWindowHeaderButtonRects(ManagedWindow win)
        {
            const int BtnSz = 14;
            var by = win.Y + ModAcTheme.WindowBorderThickness + (ModAcTheme.TitleBarHeight - 5 - BtnSz) / 2;
            var rightEdge = win.X + win.Width - ModAcTheme.WindowBorderThickness - 3;
            var closeRect = win.Closable ? new UiRect(rightEdge - BtnSz, by, BtnSz, BtnSz) : default;
            var hudRect = win.KeepContentVisibleWhenClosed
                ? new UiRect((win.Closable ? closeRect.X : rightEdge) - BtnSz - 3, by, BtnSz, BtnSz)
                : default;
            return (closeRect, hudRect);
        }

        private void DrawWindow(UiDrawList list, Func<uint, UiFont> resolveFont, UiFont font, ManagedWindow win, UiRect screenClip)
        {
            var winRect = new UiRect(win.X, win.Y, win.Width, win.Height);
            var isActive = ReferenceEquals(activeWindow, win);
            var alpha = isActive ? win.ActiveOpacity : win.InactiveOpacity;

            if (!win.IsClickThrough)
            {
                var unlocked = !IsLayoutLocked;
                ModAcTheme.DrawWindowFrame(list, winRect, screenClip, alpha, unlocked: unlocked);

                var b = ModAcTheme.WindowBorderThickness;
                var titleRect = new UiRect(win.X + b, win.Y + b, Math.Max(0, win.Width - b * 2), ModAcTheme.TitleBarHeight);
                ModAcTheme.DrawTitleBar(list, titleRect, screenClip, alpha, isActive);

                var (closeRect, hudRect) = GetWindowHeaderButtonRects(win);
                var titleMaxW = (hudRect.Width > 0 ? hudRect.X : (closeRect.Width > 0 ? closeRect.X : winRect.Right - b - 4)) - (titleRect.X + 6);
                ModAcTheme.DrawText(list, font, win.Title, titleRect.X + 6, titleRect.Y + 2, Math.Max(1, titleMaxW), ModAcTheme.TextGold.WithAlpha(alpha), screenClip);

                if (hudRect.Width > 0)
                {
                    var hov = hudRect.Contains(lastMouseX, lastMouseY);
                    var pressed = ReferenceEquals(pressedHudWindow, win) && hov;
                    if (ModAcTheme.UseRetailArt)
                    {
                        var lockTex = win.HudMode ? ModAcTheme.TexLockLocked : ModAcTheme.TexLockUnlocked;
                        var tint = (pressed ? new UiColor(220, 195, 130, 255) : (hov ? new UiColor(255, 240, 195, 255) : UiColor.White)).WithAlpha(alpha);
                        list.AddImage(lockTex, pressed ? new UiRect(hudRect.X + 1, hudRect.Y + 1, hudRect.Width, hudRect.Height) : hudRect, new System.Numerics.Vector4(0f, 0f, 1f, 1f), tint, screenClip);
                    }
                    else
                        ModAcTheme.DrawButton(list, font, hudRect, "H", 0, 0, screenClip, alpha, hov, pressed, win.HudMode, false, true);
                    if (hov)
                        activeTooltip = "Pin as minimalist click-through HUD";
                }
                if (closeRect.Width > 0)
                {
                    var hov = closeRect.Contains(lastMouseX, lastMouseY);
                    var pressed = ReferenceEquals(pressedCloseWindow, win) && hov;
                    ModAcTheme.DrawCloseButton(list, font, closeRect, screenClip, alpha, hov, pressed);
                }

                if (unlocked && win.Resizable)
                {
                    var gx = winRect.Right - ModAcTheme.ResizeGripSize - 2;
                    var gy = winRect.Bottom - ModAcTheme.ResizeGripSize - 2;
                    var gripCol = ModAcTheme.BorderGold.WithAlpha(alpha * 0.85f);
                    list.AddLine(new System.Numerics.Vector2(gx + 3, winRect.Bottom - 4), new System.Numerics.Vector2(winRect.Right - 4, gy + 3), 1.2f, gripCol, screenClip);
                    list.AddLine(new System.Numerics.Vector2(gx + 7, winRect.Bottom - 4), new System.Numerics.Vector2(winRect.Right - 4, gy + 7), 1.2f, gripCol, screenClip);
                }
            }

            if (win.Content != null)
            {
                var contentRect = GetWindowContentRect(win);
                if (!contentRect.IsEmpty)
                {
                    LayoutControl(win.Content, contentRect);
                    DrawControl(list, resolveFont, win.Content, contentRect.Intersect(screenClip), alpha);
                }
            }
        }

        private void LayoutControl(ModControl ctrl, UiRect available)
        {
            if (ctrl == null || !ctrl.Visible)
                return;

            var w = ctrl.FillWidth ? available.Width : (ctrl.Width > 0 ? Math.Min(ctrl.Width, available.Width) : available.Width);
            var h = ctrl.FillHeight ? available.Height : (ctrl.Height > 0 ? ctrl.Height : available.Height);
            ctrl.ComputedBounds = new ModRect(available.X, available.Y, Math.Max(0, w), Math.Max(0, h));

            if (ctrl is ModTabControl tabs)
            {
                var body = new UiRect(available.X + 2, available.Y + tabs.TabHeight + 2, Math.Max(0, ctrl.ComputedBounds.Width - 4), Math.Max(0, ctrl.ComputedBounds.Height - tabs.TabHeight - 4));
                var page = tabs.SelectedPage;
                if (page?.Content != null)
                    LayoutControl(page.Content, body);
                return;
            }

            if (ctrl is ModPanel panel)
                LayoutPanelChildren(panel);
        }

        private int MeasureControlHeight(ModControl ch, int availableWidth)
        {
            if (ch is ModLabel lbl && lbl.Wrap && !string.IsNullOrEmpty(lbl.Text))
            {
                var font = activeFontResolver?.Invoke(lbl.FontId != 0 ? lbl.FontId : ModAcTheme.DefaultFontId);
                if (font != null)
                {
                    var (_, measuredH) = font.Measure(lbl.Text, Math.Max(20, availableWidth), oneLine: false);
                    return Math.Max(ch.Height, measuredH + 6);
                }
            }
            return ch.Height > 0 ? ch.Height : 20;
        }

        private void LayoutPanelChildren(ModPanel panel)
        {
            var b = panel.ComputedBounds;
            var pad = panel.Padding;
            var scroll = panel as ModScrollPanel;
            var innerX = b.X + pad;
            var innerY = b.Y + pad;
            var reserveScroll = scroll != null && scroll.ContentHeight > Math.Max(1, b.Height - pad * 2);
            var innerW = Math.Max(0, b.Width - pad * 2 - (reserveScroll ? ModAcTheme.ScrollbarWidth + 2 : 0));
            var innerH = Math.Max(0, b.Height - pad * 2);

            if (panel.LayoutMode == ModLayoutMode.Fixed)
            {
                for (var i = 0; i < panel.Children.Count; i++)
                {
                    var ch = panel.Children[i];
                    if (!ch.Visible)
                        continue;
                    var cw = ch.FillWidth ? Math.Max(0, innerW - ch.X) : (ch.Width > 0 ? ch.Width : innerW);
                    var chH = ch.FillHeight ? Math.Max(0, innerH - ch.Y) : MeasureControlHeight(ch, cw);
                    LayoutControl(ch, new UiRect(innerX + ch.X, innerY + ch.Y, cw, chH));
                }
                return;
            }

            if (panel.LayoutMode == ModLayoutMode.VerticalStack)
            {
                var fixedH = 0;
                var fillCount = 0;
                var visibleCount = 0;
                for (var i = 0; i < panel.Children.Count; i++)
                {
                    var ch = panel.Children[i];
                    if (!ch.Visible)
                        continue;
                    visibleCount++;
                    if (ch.FillHeight && scroll == null)
                        fillCount++;
                    else
                    {
                        var chW = ch.FillWidth ? innerW : (ch.Width > 0 ? Math.Min(ch.Width, innerW) : innerW);
                        fixedH += MeasureControlHeight(ch, chW);
                    }
                }

                var totalSpacing = visibleCount > 1 ? panel.Spacing * (visibleCount - 1) : 0;
                var fillEach = fillCount > 0 ? Math.Max(20, (innerH - fixedH - totalSpacing) / fillCount) : 20;
                var cursorY = innerY - (scroll?.ScrollOffset ?? 0);
                var startY = cursorY;

                for (var i = 0; i < panel.Children.Count; i++)
                {
                    var ch = panel.Children[i];
                    if (!ch.Visible)
                        continue;
                    var chW = ch.FillWidth ? innerW : (ch.Width > 0 ? Math.Min(ch.Width, innerW) : innerW);
                    var chH = (ch.FillHeight && scroll == null) ? fillEach : MeasureControlHeight(ch, chW);
                    LayoutControl(ch, new UiRect(innerX, cursorY, chW, chH));
                    cursorY += chH + panel.Spacing;
                }

                if (scroll != null)
                {
                    scroll.ContentHeight = Math.Max(0, cursorY - startY - (visibleCount > 0 ? panel.Spacing : 0));
                    var maxScroll = Math.Max(0, scroll.ContentHeight - innerH);
                    if (scroll.ScrollOffset > maxScroll)
                        scroll.ScrollOffset = maxScroll;
                    if (scroll.ScrollOffset < 0)
                        scroll.ScrollOffset = 0;
                }
                return;
            }

            if (panel.LayoutMode == ModLayoutMode.HorizontalStack)
            {
                var fixedW = 0;
                var fillCount = 0;
                var visibleCount = 0;
                for (var i = 0; i < panel.Children.Count; i++)
                {
                    var ch = panel.Children[i];
                    if (!ch.Visible)
                        continue;
                    visibleCount++;
                    if (ch.FillWidth)
                        fillCount++;
                    else
                        fixedW += ch.Width > 0 ? ch.Width : 80;
                }

                var totalSpacing = visibleCount > 1 ? panel.Spacing * (visibleCount - 1) : 0;
                var fillEach = fillCount > 0 ? Math.Max(24, (innerW - fixedW - totalSpacing) / fillCount) : 80;
                var cursorX = innerX;

                for (var i = 0; i < panel.Children.Count; i++)
                {
                    var ch = panel.Children[i];
                    if (!ch.Visible)
                        continue;
                    var chW = ch.FillWidth ? fillEach : (ch.Width > 0 ? ch.Width : 80);
                    var chH = ch.FillHeight ? innerH : (ch.Height > 0 ? Math.Min(ch.Height, innerH) : innerH);
                    LayoutControl(ch, new UiRect(cursorX, innerY, chW, chH));
                    cursorX += chW + panel.Spacing;
                }
                return;
            }

            if (panel.LayoutMode == ModLayoutMode.Grid)
            {
                var cols = Math.Max(1, panel.GridColumns);
                var cellW = Math.Max(16, (innerW - panel.Spacing * (cols - 1)) / cols);
                var col = 0;
                var cursorY = innerY;
                var rowMaxH = 0;
                for (var i = 0; i < panel.Children.Count; i++)
                {
                    var ch = panel.Children[i];
                    if (!ch.Visible)
                        continue;
                    var chH = ch.Height > 0 ? ch.Height : 22;
                    LayoutControl(ch, new UiRect(innerX + col * (cellW + panel.Spacing), cursorY, cellW, chH));
                    rowMaxH = Math.Max(rowMaxH, chH);
                    col++;
                    if (col >= cols)
                    {
                        col = 0;
                        cursorY += rowMaxH + panel.Spacing;
                        rowMaxH = 0;
                    }
                }
            }
        }

        private void DrawControl(UiDrawList list, Func<uint, UiFont> resolveFont, ModControl ctrl, UiRect clip, float alpha)
        {
            if (ctrl == null || !ctrl.Visible || clip.IsEmpty)
                return;

            var rect = ModCanvas2DAdapter.ToUiRect(ctrl.ComputedBounds);
            if (rect.IsEmpty)
                return;

            var childClip = rect.Intersect(clip);
            if (childClip.IsEmpty)
                return;

            if (!string.IsNullOrEmpty(ctrl.Tooltip) && childClip.Contains(lastMouseX, lastMouseY))
                activeTooltip = ctrl.Tooltip;

            var font = resolveFont(ModAcTheme.DefaultFontId);

            switch (ctrl)
            {
                case ModTabControl tabs:
                    DrawTabControl(list, resolveFont, font, tabs, rect, childClip, alpha);
                    break;
                case ModScrollPanel scroll:
                    DrawScrollPanel(list, resolveFont, scroll, rect, childClip, alpha);
                    break;
                case ModPanel panel:
                    if (panel.BackgroundColor.A > 0)
                        list.AddSolid(rect, ModCanvas2DAdapter.ToUiColor(panel.BackgroundColor).WithAlpha(alpha), childClip);
                    if (panel.BorderColor.A > 0)
                        list.AddRectOutline(rect, 1f, ModCanvas2DAdapter.ToUiColor(panel.BorderColor).WithAlpha(alpha), childClip);
                    for (var i = 0; i < panel.Children.Count; i++)
                        DrawControl(list, resolveFont, panel.Children[i], childClip, alpha);
                    break;
                case ModLabel lbl:
                    var lblFont = lbl.FontId != 0 ? resolveFont(lbl.FontId) ?? font : font;
                    var justify = lbl.Alignment == ModTextAlignment.Center ? 1u : (lbl.Alignment == ModTextAlignment.Right ? 2u : 0u);
                    ModAcTheme.DrawText(list, lblFont, lbl.Text, rect.X, rect.Y + 2, rect.Width, ModCanvas2DAdapter.ToUiColor(lbl.Color).WithAlpha(alpha), childClip, lbl.Outlined, !lbl.Wrap, justify);
                    break;
                case ModButton btn:
                    var btnHov = childClip.Contains(lastMouseX, lastMouseY);
                    var btnPressed = ReferenceEquals(pressedControl, btn) && btnHov;
                    var btnIconId = btn.IconTexture is { IsValid: true } ? btn.IconTexture.TextureId : btn.IconTextureId;
                    ModAcTheme.DrawButton(list, font, rect, btn.Text, btnIconId, btn.IconSize, childClip, alpha, btnHov, btnPressed, false, btn.IsPrimary, btn.Enabled);
                    break;
                case ModToggleButton toggle:
                    var togHov = childClip.Contains(lastMouseX, lastMouseY);
                    var togPressed = ReferenceEquals(pressedControl, toggle) && togHov;
                    var togIconId = toggle.IconTexture is { IsValid: true } ? toggle.IconTexture.TextureId : toggle.IconTextureId;
                    ModAcTheme.DrawButton(list, font, rect, toggle.Text, togIconId, toggle.IconSize, childClip, alpha, togHov, togPressed, toggle.IsChecked, false, toggle.Enabled);
                    break;
                case ModCheckbox cb:
                    DrawCheckbox(list, font, cb, rect, childClip, alpha);
                    break;
                case ModTextBox box:
                    DrawTextBox(list, font, box, rect, childClip, alpha);
                    break;
                case ModComboBox combo:
                    DrawComboBox(list, font, combo, rect, childClip, alpha);
                    break;
                case ModSlider slider:
                    DrawSlider(list, font, slider, rect, childClip, alpha);
                    break;
                case ModProgressBar bar:
                    DrawProgressBar(list, font, bar, rect, childClip, alpha);
                    break;
                case ModListView listView:
                    DrawListView(list, font, listView, rect, childClip, alpha);
                    break;
                case ModCanvas canvas:
                    var adapter = new ModCanvas2DAdapter(list, rect, childClip, resolveFont);
                    DrawModCanvas(canvas, adapter);
                    if (!string.IsNullOrEmpty(canvas.DynamicTooltip) && childClip.Contains(lastMouseX, lastMouseY))
                        activeTooltip = canvas.DynamicTooltip;
                    break;
            }
        }

        private int MeasureTabWidth(string title, UiFont tabFont) =>
            tabFont != null ? Math.Max(46, tabFont.Measure(title, 0, oneLine: true).Width + 24) : Math.Max(52, title.Length * 7 + 22);

        private void DrawTabControl(UiDrawList list, Func<uint, UiFont> resolveFont, UiFont font, ModTabControl tabs, UiRect rect, UiRect clip, float alpha)
        {
            var tabFont = resolveFont(ModAcTheme.TabFontId) ?? font;
            var tabX = rect.X;
            for (var i = 0; i < tabs.Pages.Count; i++)
            {
                var p = tabs.Pages[i];
                var tw = MeasureTabWidth(p.Title, tabFont);
                var tabRect = new UiRect(tabX, rect.Y, tw, tabs.TabHeight);
                var selected = i == tabs.SelectedIndex;
                var hov = tabRect.Intersect(clip).Contains(lastMouseX, lastMouseY);
                ModAcTheme.DrawTab(list, tabFont, tabRect, p.Title, clip, alpha, selected, hov);
                tabX += tw;
            }

            var bodyRect = new UiRect(rect.X, rect.Y + tabs.TabHeight, rect.Width, Math.Max(0, rect.Height - tabs.TabHeight));
            ModAcTheme.DrawRecessedBox(list, bodyRect, ModAcTheme.PanelSubBg, clip, alpha);
            var active = tabs.SelectedPage;
            if (active?.Content != null)
                DrawControl(list, resolveFont, active.Content, bodyRect.Intersect(clip), alpha);
        }

        private void DrawScrollPanel(UiDrawList list, Func<uint, UiFont> resolveFont, ModScrollPanel scroll, UiRect rect, UiRect clip, float alpha)
        {
            if (scroll.BackgroundColor.A > 0)
                list.AddSolid(rect, ModCanvas2DAdapter.ToUiColor(scroll.BackgroundColor).WithAlpha(alpha), clip);
            if (scroll.BorderColor.A > 0)
                list.AddRectOutline(rect, 1f, ModCanvas2DAdapter.ToUiColor(scroll.BorderColor).WithAlpha(alpha), clip);

            var visibleH = Math.Max(1, rect.Height - scroll.Padding * 2);
            var maxScroll = Math.Max(0, scroll.ContentHeight - visibleH);
            var scrollW = maxScroll > 0 ? ModAcTheme.ScrollbarWidth + 2 : 0;
            var contentClip = new UiRect(rect.X, rect.Y, Math.Max(0, rect.Width - scrollW), rect.Height).Intersect(clip);
            for (var i = 0; i < scroll.Children.Count; i++)
                DrawControl(list, resolveFont, scroll.Children[i], contentClip, alpha);

            if (maxScroll > 0)
            {
                var track = new UiRect(rect.Right - ModAcTheme.ScrollbarWidth, rect.Y + 1, ModAcTheme.ScrollbarWidth - 1, Math.Max(0, rect.Height - 2));
                ModAcTheme.DrawScrollbar(list, track, scroll.ScrollOffset, maxScroll, visibleH, scroll.ContentHeight, clip, alpha, lastMouseX, lastMouseY, ReferenceEquals(draggingScrollPanel, scroll));
            }
        }

        private void DrawCheckbox(UiDrawList list, UiFont font, ModCheckbox cb, UiRect rect, UiRect clip, float alpha)
        {
            // Native 13x13 retail checkbox art (0x06004D15 / 0x06004D17) with zero scaling blur.
            const int BoxSz = 13;
            var boxRect = new UiRect(rect.X, rect.Y + (rect.Height - BoxSz) / 2, BoxSz, BoxSz);
            ModAcTheme.DrawCheckboxGlyph(list, boxRect, clip, alpha, cb.IsChecked, cb.Enabled);

            var textCol = (cb.Enabled ? ModAcTheme.TextNormal : ModAcTheme.TextMuted).WithAlpha(alpha);
            ModAcTheme.DrawText(list, font, cb.Label, boxRect.Right + 6, rect.Y + 2, Math.Max(1, rect.Right - boxRect.Right - 6), textCol, clip);
        }

        private void DrawTextBox(UiDrawList list, UiFont font, ModTextBox box, UiRect rect, UiRect clip, float alpha)
        {
            var focused = ReferenceEquals(focusedTextBox, box);
            ModAcTheme.DrawRecessedBox(list, rect, ModAcTheme.InputBg, clip, alpha, focused);
            var textRect = new UiRect(rect.X + 5, rect.Y + 3, Math.Max(1, rect.Width - 10), Math.Max(1, rect.Height - 6)).Intersect(clip);
            if (string.IsNullOrEmpty(box.Text) && !focused)
            {
                ModAcTheme.DrawText(list, font, box.Placeholder, textRect.X, textRect.Y, textRect.Width, ModAcTheme.TextMuted.WithAlpha(alpha), textRect, outlined: false);
                return;
            }

            if (font != null)
            {
                var caret = focused ? Math.Clamp(box.CaretIndex, 0, box.Text.Length) : -1;
                font.EmitText(list, box.Text, textRect.X, textRect.Y, textRect.Width, ModAcTheme.TextNormal.WithAlpha(alpha), null, textRect, oneLine: true, caretIndex: caret, caretVisible: focused);
            }
        }

        private void DrawComboBox(UiDrawList list, UiFont font, ModComboBox combo, UiRect rect, UiRect clip, float alpha)
        {
            var isOpen = ReferenceEquals(openCombo, combo);
            const int ArrowW = 17;
            const int ArrowH = 19;
            const int FieldH = 18;
            var boxRect = new UiRect(rect.X, rect.Y + (rect.Height - FieldH) / 2, Math.Max(1, rect.Width - ArrowW), FieldH);
            var arrowRect = new UiRect(rect.Right - ArrowW, rect.Y + (rect.Height - ArrowH) / 2, ArrowW, ArrowH);
            if (ModAcTheme.UseRetailArt)
            {
                var fullUv = new System.Numerics.Vector4(0f, 0f, 1f, 1f);
                var tint = (combo.Enabled ? UiColor.White : new UiColor(170, 170, 175, 255)).WithAlpha(alpha);
                list.AddImage(ModAcTheme.TexInputField, boxRect, fullUv, tint, clip);
                list.AddImage(isOpen ? ModAcTheme.TexDropdownOpen : ModAcTheme.TexDropdownClosed, arrowRect, fullUv, tint, clip);
            }
            else
            {
                ModAcTheme.DrawRecessedBox(list, rect, ModAcTheme.ButtonNormal, clip, alpha, focused: isOpen);
                ModAcTheme.DrawButton(list, font, new UiRect(rect.Right - 18, rect.Y + 1, 17, Math.Max(1, rect.Height - 2)), "v", 0, 0, clip, alpha, arrowRect.Contains(lastMouseX, lastMouseY), false, isOpen, false, combo.Enabled);
            }
            ModAcTheme.DrawText(list, font, combo.SelectedItem, rect.X + 5, boxRect.Y + 1, Math.Max(1, rect.Width - ArrowW - 8), ModAcTheme.TextNormal.WithAlpha(alpha), clip);
        }

        private void DrawSlider(UiDrawList list, UiFont font, ModSlider slider, UiRect rect, UiRect clip, float alpha)
        {
            var valueW = slider.ShowValue ? 44 : 0;
            var trackW = Math.Max(20, rect.Width - valueW - 4);
            var frac = slider.Max > slider.Min ? Math.Clamp((slider.Value - slider.Min) / (slider.Max - slider.Min), 0f, 1f) : 0f;

            if (ModAcTheme.UseRetailArt)
            {
                // Native 12px retail slider track (0x06001285) and 7x12 thumb (0x06001286).
                var fullUv = new System.Numerics.Vector4(0f, 0f, 1f, 1f);
                var tint = UiColor.White.WithAlpha(alpha);
                var trackRect = new UiRect(rect.X, rect.Y + (rect.Height - 12) / 2, trackW, 12);
                list.AddImage(ModAcTheme.TexSliderTrack, trackRect, fullUv, tint, clip);
                const int ThumbW = 7;
                const int ThumbH = 12;
                var thumbX = trackRect.X + (int)MathF.Round(Math.Max(0, trackRect.Width - ThumbW) * frac);
                var thumbTint = (ReferenceEquals(draggingSlider, slider) ? new UiColor(255, 235, 185, 255) : UiColor.White).WithAlpha(alpha);
                list.AddImage(ModAcTheme.TexSliderThumb, new UiRect(thumbX, rect.Y + (rect.Height - ThumbH) / 2, ThumbW, ThumbH), fullUv, thumbTint, clip);
            }
            else
            {
                var trackRect = new UiRect(rect.X, rect.Y + rect.Height / 2 - 3, trackW, 6);
                ModAcTheme.DrawRecessedBox(list, trackRect, ModAcTheme.InputBg, clip, alpha);
                var fillW = (int)MathF.Round(trackRect.Width * frac);
                if (fillW > 0)
                    list.AddSolid(new UiRect(trackRect.X + 1, trackRect.Y + 1, Math.Max(0, fillW - 1), trackRect.Height - 2), ModAcTheme.BorderGold.WithAlpha(alpha), clip);
                var thumbX = trackRect.X + (int)MathF.Round(Math.Max(0, trackRect.Width - 10) * frac);
                ModAcTheme.DrawBevelPanel(list, new UiRect(thumbX, rect.Y + 2, 10, Math.Max(10, rect.Height - 4)), ModAcTheme.ButtonHover, clip, alpha, highlighted: ReferenceEquals(draggingSlider, slider));
            }

            if (slider.ShowValue)
            {
                var txt = slider.Value.ToString(slider.ValueFormat, CultureInfo.InvariantCulture);
                ModAcTheme.DrawText(list, font, txt, rect.X + trackW + 6, rect.Y + 2, valueW, ModAcTheme.TextGold.WithAlpha(alpha), clip);
            }
        }

        private void DrawProgressBar(UiDrawList list, UiFont font, ModProgressBar bar, UiRect rect, UiRect clip, float alpha)
        {
            ModAcTheme.DrawRecessedBox(list, rect, ModAcTheme.InputBg, clip, alpha);
            var frac = Math.Clamp(bar.Value, 0f, 1f);
            var fillW = (int)MathF.Round(Math.Max(0, rect.Width - 2) * frac);
            if (fillW > 0)
                list.AddSolid(new UiRect(rect.X + 1, rect.Y + 1, fillW, Math.Max(0, rect.Height - 2)), ModCanvas2DAdapter.ToUiColor(bar.FillColor).WithAlpha(alpha), clip);
            if (!string.IsNullOrEmpty(bar.Text))
                ModAcTheme.DrawText(list, font, bar.Text, rect.X + 4, rect.Y + 1, Math.Max(1, rect.Width - 8), ModAcTheme.TextNormal.WithAlpha(alpha), clip, justify: 1);
        }

        private void DrawListView(UiDrawList list, UiFont font, ModListView lv, UiRect rect, UiRect clip, float alpha)
        {
            ModAcTheme.DrawRecessedBox(list, rect, ModAcTheme.PanelSubBg, clip, alpha);
            var headerH = lv.ShowHeader && lv.Columns.Count > 0 ? 20 : 0;
            var rowH = Math.Max(14, lv.RowHeight);
            var bodyH = Math.Max(0, rect.Height - headerH - 2);
            var visibleRows = Math.Max(1, bodyH / rowH);
            var maxScroll = Math.Max(0, lv.Rows.Count - visibleRows);
            lv.ScrollOffset = Math.Clamp(lv.ScrollOffset, 0, maxScroll);

            var scrollW = maxScroll > 0 ? ModAcTheme.ScrollbarWidth + 1 : 0;
            var contentW = Math.Max(1, rect.Width - scrollW - 2);
            var fullUv = new System.Numerics.Vector4(0f, 0f, 1f, 1f);

            if (headerH > 0)
            {
                var hdrRect = new UiRect(rect.X + 1, rect.Y + 1, contentW, headerH);
                if (ModAcTheme.UseRetailArt)
                    list.AddImage(ModAcTheme.TexHeaderBar, hdrRect, fullUv, UiColor.White.WithAlpha(alpha), clip);
                else
                {
                    list.AddSolid(hdrRect, ModAcTheme.TitleBgInactive.WithAlpha(alpha), clip);
                    list.AddSolid(new UiRect(hdrRect.X, hdrRect.Bottom - 1, hdrRect.Width, 1), ModAcTheme.BorderGold.WithAlpha(alpha), clip);
                }
                var cx = hdrRect.X + 4;
                for (var c = 0; c < lv.Columns.Count; c++)
                {
                    var col = lv.Columns[c];
                    ModAcTheme.DrawText(list, font, col.Title, cx, hdrRect.Y + 2, Math.Max(1, col.Width - 4), ModAcTheme.TextGold.WithAlpha(alpha), clip);
                    cx += col.Width;
                }
            }

            var bodyRect = new UiRect(rect.X + 1, rect.Y + 1 + headerH, contentW, bodyH);
            var bodyClip = bodyRect.Intersect(clip);

            for (var r = lv.ScrollOffset; r < lv.Rows.Count; r++)
            {
                var ry = bodyRect.Y + (r - lv.ScrollOffset) * rowH;
                if (ry >= bodyRect.Bottom)
                    break;

                var rowRect = new UiRect(bodyRect.X, ry, bodyRect.Width, rowH);
                if (r == lv.SelectedIndex)
                {
                    if (ModAcTheme.UseRetailArt)
                        list.AddImage(ModAcTheme.TexRowSelected, rowRect, fullUv, UiColor.White.WithAlpha(alpha), bodyClip);
                    else
                        list.AddSolid(rowRect, ModAcTheme.SelectionBg.WithAlpha(alpha), bodyClip);
                }
                else if ((r & 1) == 1)
                    list.AddSolid(rowRect, ModAcTheme.RowAltBg.WithAlpha(alpha), bodyClip);

                var row = lv.Rows[r];
                var cx = bodyRect.X + 4;
                var colCount = lv.Columns.Count > 0 ? lv.Columns.Count : row.Cells.Count;
                for (var c = 0; c < colCount; c++)
                {
                    var colW = c < lv.Columns.Count ? lv.Columns[c].Width : bodyRect.Width - 8;
                    var colKind = c < lv.Columns.Count ? lv.Columns[c].Kind : ModListColumnKind.Text;
                    if (c < row.Cells.Count)
                    {
                        var cell = row.Cells[c];
                        if (colKind == ModListColumnKind.Checkbox)
                        {
                            var box = new UiRect(cx, ry + (rowH - 13) / 2, 13, 13);
                            ModAcTheme.DrawCheckboxGlyph(list, box, bodyClip, alpha, cell.Checked);
                        }
                        else if (colKind == ModListColumnKind.Icon)
                        {
                            var cellIconId = cell.IconTexture is { IsValid: true } ? cell.IconTexture.TextureId : cell.IconTextureId;
                            if (cellIconId != 0)
                            {
                                var sz = Math.Min(16, rowH - 2);
                                list.AddImage(cellIconId, new UiRect(cx, ry + (rowH - sz) / 2, sz, sz), fullUv, UiColor.White.WithAlpha(alpha), bodyClip);
                            }
                        }
                        else
                        {
                            var tc = cell.Color.HasValue ? ModCanvas2DAdapter.ToUiColor(cell.Color.Value).WithAlpha(alpha) : ModAcTheme.TextNormal.WithAlpha(alpha);
                            ModAcTheme.DrawText(list, font, cell.Text, cx, ry + 2, Math.Max(1, colW - 4), tc, bodyClip);
                        }
                    }
                    cx += colW;
                }
            }

            var track = new UiRect(rect.Right - ModAcTheme.ScrollbarWidth, bodyRect.Y, ModAcTheme.ScrollbarWidth - 1, bodyRect.Height);
            ModAcTheme.DrawScrollbar(list, track, lv.ScrollOffset, maxScroll, visibleRows, lv.Rows.Count, clip, alpha, lastMouseX, lastMouseY, ReferenceEquals(draggingListViewScroll, lv));
        }

        private void DrawComboPopup(UiDrawList list, UiFont font, UiRect clip)
        {
            if (openCombo == null || openCombo.Items.Count == 0)
                return;

            var cbRect = ModCanvas2DAdapter.ToUiRect(openCombo.ComputedBounds);
            var itemCount = Math.Min(openCombo.Items.Count, Math.Max(1, openCombo.MaxDropdownItems));
            var h = itemCount * 20 + 10;
            var y = cbRect.Bottom + h <= viewportHeight ? cbRect.Bottom : Math.Max(2, cbRect.Y - h);
            openComboPopupRect = new UiRect(cbRect.X, y, Math.Max(90, cbRect.Width), h);
            ModAcTheme.DrawWindowFrame(list, openComboPopupRect, clip, 0.98f, unlocked: false, opaqueStone: true);

            var fullUv = new System.Numerics.Vector4(0f, 0f, 1f, 1f);
            for (var i = 0; i < itemCount; i++)
            {
                var row = new UiRect(openComboPopupRect.X + 5, openComboPopupRect.Y + 5 + i * 20, openComboPopupRect.Width - 10, 20);
                if (row.Contains(lastMouseX, lastMouseY) || i == openCombo.SelectedIndex)
                {
                    if (ModAcTheme.UseRetailArt)
                        list.AddImage(ModAcTheme.TexRowSelected, row, fullUv, UiColor.White, clip);
                    else
                        list.AddSolid(row, ModAcTheme.SelectionBg, clip);
                }
                ModAcTheme.DrawText(list, font, openCombo.Items[i], row.X + 5, row.Y + 3, row.Width - 8, ModAcTheme.TextNormal, clip);
            }
        }

        private void DrawContextMenu(UiDrawList list, UiFont font, UiRect clip)
        {
            if (activeContextMenu == null || activeContextMenu.Count == 0)
                return;

            ModAcTheme.DrawWindowFrame(list, activeContextMenuRect, clip, 0.98f, unlocked: false, opaqueStone: true);
            var fullUv = new System.Numerics.Vector4(0f, 0f, 1f, 1f);
            var y = activeContextMenuRect.Y + 5;
            for (var i = 0; i < activeContextMenu.Count; i++)
            {
                var item = activeContextMenu[i];
                if (item.IsSeparator)
                {
                    if (ModAcTheme.UseRetailArt)
                        list.AddImage(ModAcTheme.TexDivider, new UiRect(activeContextMenuRect.X + 8, y + 2, activeContextMenuRect.Width - 16, 2), fullUv, UiColor.White, clip);
                    else
                        list.AddSolid(new UiRect(activeContextMenuRect.X + 6, y + 2, activeContextMenuRect.Width - 12, 1), ModAcTheme.BorderShadow, clip);
                    y += 6;
                    continue;
                }

                var row = new UiRect(activeContextMenuRect.X + 5, y, activeContextMenuRect.Width - 10, 20);
                if (item.Enabled && row.Contains(lastMouseX, lastMouseY))
                {
                    if (ModAcTheme.UseRetailArt)
                        list.AddImage(ModAcTheme.TexRowSelected, row, fullUv, UiColor.White, clip);
                    else
                        list.AddSolid(row, ModAcTheme.SelectionBg, clip);
                }

                var prefix = item.IsChecked ? "* " : "  ";
                var col = item.Enabled ? ModAcTheme.TextNormal : ModAcTheme.TextMuted;
                ModAcTheme.DrawText(list, font, prefix + item.Label, row.X + 4, row.Y + 3, row.Width - 8, col, clip);
                y += 20;
            }
        }

        private void DrawTooltip(UiDrawList list, UiFont font, UiRect clip)
        {
            if (string.IsNullOrWhiteSpace(activeTooltip) || font == null)
                return;

            var (tw, th) = font.Measure(activeTooltip, 260, oneLine: false);
            var w = tw + 16;
            var h = th + 12;
            var x = Math.Clamp(lastMouseX + 14, 2, Math.Max(2, viewportWidth - w - 2));
            var y = Math.Clamp(lastMouseY + 18, 2, Math.Max(2, viewportHeight - h - 2));
            var rect = new UiRect(x, y, w, h);
            ModAcTheme.DrawWindowFrame(list, rect, clip, 0.96f, unlocked: false, opaqueStone: true);
            ModAcTheme.DrawText(list, font, activeTooltip, rect.X + 8, rect.Y + 6, 260, ModAcTheme.TextGold, clip, oneLine: false);
        }

        public bool HandleMouseDown(int x, int y, ModMouseButton button, ModKeyModifiers mods)
        {
            lastMouseX = x;
            lastMouseY = y;
            if (IsDormant || currentPhase is ClientPhase.EnteringWorld or ClientPhase.LoggingOut)
                return false;

            // 1. Active Context Menu.
            if (activeContextMenu != null)
            {
                if (activeContextMenuRect.Contains(x, y))
                {
                    if (button == ModMouseButton.Left)
                        ClickContextMenuItem(x, y);
                    return true;
                }
                activeContextMenu = null;
            }

            // 2. Active ComboBox dropdown popup.
            if (openCombo != null)
            {
                if (openComboPopupRect.Contains(x, y))
                {
                    if (button == ModMouseButton.Left)
                    {
                        var idx = (y - openComboPopupRect.Y - 5) / 20;
                        if (idx >= 0 && idx < openCombo.Items.Count)
                            openCombo.SelectedIndex = idx;
                        openCombo = null;
                    }
                    return true;
                }
                var clickedSameAnchor = openCombo.ComputedBounds.Contains(x, y);
                openCombo = null;
                if (clickedSameAnchor)
                    return true;
            }

            // 3. VVS Mod Bar & Flyout.
            if (HandleModBarMouseDown(x, y, button, mods))
                return true;

            // 4. Floating Windows (top-most first).
            for (var i = windows.Count - 1; i >= 0; i--)
            {
                var win = windows[i];
                if (!win.IsRendered || (currentPhase != ClientPhase.InWorld && !win.ShowInPregame))
                    continue;
                if (win.IsClickThrough)
                    continue;

                var winRect = new UiRect(win.X, win.Y, win.Width, win.Height);
                if (!winRect.Contains(x, y))
                    continue;

                BringWindowToFront(win);
                focusedTextBox = null;

                var (closeRect, hudRect) = GetWindowHeaderButtonRects(win);
                if (button == ModMouseButton.Left && closeRect.Width > 0 && closeRect.Contains(x, y))
                {
                    pressedCloseWindow = win;
                    return true;
                }
                if (button == ModMouseButton.Left && hudRect.Width > 0 && hudRect.Contains(x, y))
                {
                    pressedHudWindow = win;
                    return true;
                }

                if (button == ModMouseButton.Left && !IsLayoutLocked && win.Resizable)
                {
                    var edges = DetectResizeEdges(winRect, x, y);
                    if (edges != ResizeEdges.None)
                    {
                        resizingWindow = win;
                        resizingEdges = edges;
                        resizeStartX = win.X;
                        resizeStartY = win.Y;
                        resizeStartW = win.Width;
                        resizeStartH = win.Height;
                        resizeStartMouseX = x;
                        resizeStartMouseY = y;
                        return true;
                    }
                }

                var titleRect = new UiRect(win.X, win.Y, win.Width, ModAcTheme.WindowBorderThickness + ModAcTheme.TitleBarHeight);
                if (button == ModMouseButton.Left && !IsLayoutLocked && win.Draggable && titleRect.Contains(x, y))
                {
                    draggingWindow = win;
                    dragOffsetX = x - win.X;
                    dragOffsetY = y - win.Y;
                    return true;
                }

                if (win.Content != null)
                {
                    LayoutControl(win.Content, GetWindowContentRect(win));
                    HandleControlMouseDown(win.Content, x, y, button, mods);
                }
                return true;
            }

            // 5. Frameless HUD Overlays (top-most first; pass-through if ClickThrough unless Ctrl+Drag).
            for (var i = overlays.Count - 1; i >= 0; i--)
            {
                var ov = overlays[i];
                if (!ov.Visible || (currentPhase != ClientPhase.InWorld && !ov.ShowInPregame))
                    continue;

                var ovRect = new UiRect(ov.X, ov.Y, ov.Width, ov.Height);
                if (!ovRect.Contains(x, y))
                    continue;

                if (button == ModMouseButton.Left && ov.AllowCtrlDrag && (mods & ModKeyModifiers.Control) != 0)
                {
                    draggingOverlay = ov;
                    dragOffsetX = x - ov.X;
                    dragOffsetY = y - ov.Y;
                    return true;
                }

                if (ov.ClickThrough)
                    continue;

                focusedTextBox = null;
                if (ov.Content != null)
                {
                    LayoutControl(ov.Content, ovRect);
                    HandleControlMouseDown(ov.Content, x, y, button, mods);
                }
                return true;
            }

            focusedTextBox = null;
            return false;
        }

        public bool HandleMouseUp(int x, int y, ModMouseButton button, ModKeyModifiers mods)
        {
            lastMouseX = x;
            lastMouseY = y;
            if (IsDormant || currentPhase is ClientPhase.EnteringWorld or ClientPhase.LoggingOut)
                return false;

            if (HandleModBarMouseUp(x, y, button))
                return true;

            if (capturedCanvas != null)
            {
                var c = capturedCanvas;
                capturedCanvas = null;
                c.RaiseMouseUp(x - c.ComputedBounds.X, y - c.ComputedBounds.Y, button, mods);
                return true;
            }

            if (button == ModMouseButton.Left)
            {
                if (draggingListViewScroll != null)
                {
                    draggingListViewScroll = null;
                    return true;
                }
                if (draggingScrollPanel != null)
                {
                    draggingScrollPanel = null;
                    return true;
                }
                if (pressedCloseWindow != null)
                {
                    var w = pressedCloseWindow;
                    pressedCloseWindow = null;
                    var (closeRect, _) = GetWindowHeaderButtonRects(w);
                    if (closeRect.Width > 0 && closeRect.Contains(x, y))
                    {
                        w.HudMode = false;
                        w.Visible = false;
                    }
                    return true;
                }
                if (pressedHudWindow != null)
                {
                    var w = pressedHudWindow;
                    pressedHudWindow = null;
                    var (_, hudRect) = GetWindowHeaderButtonRects(w);
                    if (hudRect.Width > 0 && hudRect.Contains(x, y))
                        w.HudMode = true;
                    return true;
                }
                if (pressedControl != null)
                {
                    var ctrl = pressedControl;
                    pressedControl = null;
                    if (ctrl.Visible && ctrl.Enabled && ctrl.ComputedBounds.Contains(x, y))
                    {
                        if (ctrl is ModButton btn)
                            btn.RaiseClick();
                        else if (ctrl is ModToggleButton tog)
                            tog.IsChecked = !tog.IsChecked;
                    }
                    return true;
                }
                if (draggingSlider != null)
                {
                    draggingSlider = null;
                    return true;
                }
                if (draggingWindow != null)
                {
                    draggingWindow.RaiseBoundsChanged();
                    draggingWindow = null;
                    SaveLayout();
                    return true;
                }
                if (resizingWindow != null)
                {
                    resizingWindow.RaiseBoundsChanged();
                    resizingWindow = null;
                    resizingEdges = ResizeEdges.None;
                    SaveLayout();
                    return true;
                }
                if (draggingOverlay != null)
                {
                    draggingOverlay.RaiseBoundsChanged();
                    draggingOverlay = null;
                    SaveLayout();
                    return true;
                }
            }

            return false;
        }

        public bool HandleMouseMove(int x, int y, ModKeyModifiers mods)
        {
            lastMouseX = x;
            lastMouseY = y;
            if (IsDormant || currentPhase is ClientPhase.EnteringWorld or ClientPhase.LoggingOut)
                return false;

            if (HandleModBarMouseMove(x, y))
                return true;

            if (draggingScrollPanel != null)
            {
                if (scrollDragTravel > 0 && scrollDragMaxOffset > 0)
                {
                    var frac = Math.Clamp((y - scrollDragTrackTop - scrollDragGrabOffsetY) / (float)scrollDragTravel, 0f, 1f);
                    draggingScrollPanel.ScrollOffset = (int)MathF.Round(frac * scrollDragMaxOffset);
                }
                return true;
            }

            if (draggingListViewScroll != null)
            {
                if (scrollDragTravel > 0 && scrollDragMaxOffset > 0)
                {
                    var frac = Math.Clamp((y - scrollDragTrackTop - scrollDragGrabOffsetY) / (float)scrollDragTravel, 0f, 1f);
                    draggingListViewScroll.ScrollOffset = (int)MathF.Round(frac * scrollDragMaxOffset);
                }
                return true;
            }

            if (draggingWindow != null)
            {
                draggingWindow.X = x - dragOffsetX;
                draggingWindow.Y = y - dragOffsetY;
                ClampWindowToViewport(draggingWindow);
                return true;
            }

            if (resizingWindow != null)
            {
                var dx = x - resizeStartMouseX;
                var dy = y - resizeStartMouseY;
                var newX = resizeStartX;
                var newY = resizeStartY;
                var newW = resizeStartW;
                var newH = resizeStartH;

                if ((resizingEdges & ResizeEdges.Right) != 0)
                    newW = Math.Max(resizingWindow.MinWidth, resizeStartW + dx);
                if ((resizingEdges & ResizeEdges.Bottom) != 0)
                    newH = Math.Max(resizingWindow.MinHeight, resizeStartH + dy);
                if ((resizingEdges & ResizeEdges.Left) != 0)
                {
                    var clampedW = Math.Max(resizingWindow.MinWidth, resizeStartW - dx);
                    newX = resizeStartX + (resizeStartW - clampedW);
                    newW = clampedW;
                }
                if ((resizingEdges & ResizeEdges.Top) != 0)
                {
                    var clampedH = Math.Max(resizingWindow.MinHeight, resizeStartH - dy);
                    newY = resizeStartY + (resizeStartH - clampedH);
                    newH = clampedH;
                }

                resizingWindow.X = newX;
                resizingWindow.Y = newY;
                resizingWindow.Width = newW;
                resizingWindow.Height = newH;
                ClampWindowToViewport(resizingWindow);
                return true;
            }

            if (draggingOverlay != null)
            {
                draggingOverlay.X = x - dragOffsetX;
                draggingOverlay.Y = y - dragOffsetY;
                ClampOverlayToViewport(draggingOverlay);
                return true;
            }

            if (draggingSlider != null)
            {
                UpdateSliderFromMouse(draggingSlider, x);
                return true;
            }

            if (capturedCanvas != null)
            {
                capturedCanvas.RaiseMouseMove(x - capturedCanvas.ComputedBounds.X, y - capturedCanvas.ComputedBounds.Y, mods);
                return true;
            }

            for (var i = windows.Count - 1; i >= 0; i--)
            {
                var win = windows[i];
                if (!win.IsRendered || win.IsClickThrough || (currentPhase != ClientPhase.InWorld && !win.ShowInPregame))
                    continue;
                if (new UiRect(win.X, win.Y, win.Width, win.Height).Contains(x, y))
                {
                    if (win.Content != null)
                        NotifyCanvasMouseMove(win.Content, x, y, mods);
                    return false;
                }
            }

            return false;
        }

        public bool HandleScroll(int x, int y, int delta, ModKeyModifiers mods)
        {
            lastMouseX = x;
            lastMouseY = y;
            if (IsDormant || delta == 0)
                return false;

            for (var i = windows.Count - 1; i >= 0; i--)
            {
                var win = windows[i];
                if (!win.IsRendered || win.IsClickThrough || (currentPhase != ClientPhase.InWorld && !win.ShowInPregame))
                    continue;
                if (!new UiRect(win.X, win.Y, win.Width, win.Height).Contains(x, y))
                    continue;

                if (win.Content != null)
                    HandleControlScroll(win.Content, x, y, delta, mods);
                return true;
            }

            return false;
        }

        public bool HandleChar(char c)
        {
            if (!HasTextInputFocus || focusedTextBox.ReadOnly)
                return false;

            if (char.IsControl(c))
                return true;

            var box = focusedTextBox;
            var pos = Math.Clamp(box.CaretIndex, 0, box.Text.Length);
            if (box.MaxLength > 0 && box.Text.Length >= box.MaxLength)
                return true;

            box.Text = box.Text.Insert(pos, c.ToString());
            box.CaretIndex = Math.Min(box.Text.Length, pos + 1);
            return true;
        }

        public bool HandleKeyDown(string keyName, ModKeyModifiers mods)
        {
            if (IsDormant || currentPhase is ClientPhase.EnteringWorld or ClientPhase.LoggingOut)
                return false;

            if (string.Equals(keyName, "Escape", StringComparison.OrdinalIgnoreCase))
            {
                if (activeContextMenu != null)
                {
                    activeContextMenu = null;
                    return true;
                }
                if (openCombo != null)
                {
                    openCombo = null;
                    return true;
                }
                if (focusedTextBox != null)
                {
                    focusedTextBox = null;
                    return true;
                }
            }

            if (!HasTextInputFocus)
                return false;

            var box = focusedTextBox;
            var caret = Math.Clamp(box.CaretIndex, 0, box.Text.Length);

            if ((mods & ModKeyModifiers.Control) != 0 && string.Equals(keyName, "V", StringComparison.OrdinalIgnoreCase) && !box.ReadOnly)
            {
                var clip = ClipboardGetter?.Invoke();
                if (!string.IsNullOrEmpty(clip))
                {
                    box.Text = box.Text.Insert(caret, clip);
                    box.CaretIndex = Math.Min(box.Text.Length, caret + clip.Length);
                }
                return true;
            }
            if ((mods & ModKeyModifiers.Control) != 0 && string.Equals(keyName, "C", StringComparison.OrdinalIgnoreCase))
            {
                ClipboardSetter?.Invoke(box.Text);
                return true;
            }

            switch (keyName)
            {
                case "Enter":
                    box.RaiseSubmitted();
                    return true;
                case "Backspace":
                    if (!box.ReadOnly && caret > 0)
                    {
                        box.Text = box.Text.Remove(caret - 1, 1);
                        box.CaretIndex = caret - 1;
                    }
                    return true;
                case "Delete":
                    if (!box.ReadOnly && caret < box.Text.Length)
                        box.Text = box.Text.Remove(caret, 1);
                    return true;
                case "Left":
                    box.CaretIndex = Math.Max(0, caret - 1);
                    return true;
                case "Right":
                    box.CaretIndex = Math.Min(box.Text.Length, caret + 1);
                    return true;
                case "Home":
                    box.CaretIndex = 0;
                    return true;
                case "End":
                    box.CaretIndex = box.Text.Length;
                    return true;
            }

            return true;
        }

        private bool HandleControlMouseDown(ModControl ctrl, int x, int y, ModMouseButton button, ModKeyModifiers mods)
        {
            if (ctrl == null || !ctrl.Visible || !ctrl.Enabled)
                return false;
            if (!ctrl.ComputedBounds.Contains(x, y))
                return false;

            switch (ctrl)
            {
                case ModTabControl tabs:
                    if (y < tabs.ComputedBounds.Y + tabs.TabHeight)
                    {
                        if (button == ModMouseButton.Left)
                        {
                            var tabFont = activeFontResolver?.Invoke(ModAcTheme.TabFontId);
                            var tx = tabs.ComputedBounds.X;
                            for (var i = 0; i < tabs.Pages.Count; i++)
                            {
                                var tw = MeasureTabWidth(tabs.Pages[i].Title, tabFont);
                                if (x >= tx && x < tx + tw)
                                {
                                    tabs.SelectTab(i);
                                    return true;
                                }
                                tx += tw;
                            }
                        }
                        return true;
                    }
                    return tabs.SelectedPage?.Content != null && HandleControlMouseDown(tabs.SelectedPage.Content, x, y, button, mods);

                case ModScrollPanel scroll:
                    if (button == ModMouseButton.Left)
                    {
                        var visibleH = Math.Max(1, scroll.ComputedBounds.Height - scroll.Padding * 2);
                        var maxScroll = Math.Max(0, scroll.ContentHeight - visibleH);
                        if (maxScroll > 0 && x >= scroll.ComputedBounds.Right - ModAcTheme.ScrollbarWidth)
                        {
                            var track = new UiRect(scroll.ComputedBounds.Right - ModAcTheme.ScrollbarWidth, scroll.ComputedBounds.Y + 1, ModAcTheme.ScrollbarWidth - 1, Math.Max(0, scroll.ComputedBounds.Height - 2));
                            var (upRect, downRect, innerRect, thumbRect, travel) = ModAcTheme.ComputeScrollbarGeometry(track, scroll.ScrollOffset, maxScroll, visibleH, scroll.ContentHeight);
                            if (!upRect.IsEmpty && upRect.Contains(x, y))
                                scroll.ScrollOffset = Math.Max(0, scroll.ScrollOffset - 24);
                            else if (!downRect.IsEmpty && downRect.Contains(x, y))
                                scroll.ScrollOffset = Math.Min(maxScroll, scroll.ScrollOffset + 24);
                            else if (!thumbRect.IsEmpty && thumbRect.Contains(x, y))
                            {
                                draggingScrollPanel = scroll;
                                scrollDragGrabOffsetY = y - thumbRect.Y;
                                scrollDragTrackTop = innerRect.Y;
                                scrollDragTravel = travel;
                                scrollDragMaxOffset = maxScroll;
                            }
                            else if (!thumbRect.IsEmpty && y < thumbRect.Y)
                                scroll.ScrollOffset = Math.Max(0, scroll.ScrollOffset - visibleH);
                            else if (!thumbRect.IsEmpty && y >= thumbRect.Bottom)
                                scroll.ScrollOffset = Math.Min(maxScroll, scroll.ScrollOffset + visibleH);
                            return true;
                        }
                    }
                    for (var i = scroll.Children.Count - 1; i >= 0; i--)
                        if (HandleControlMouseDown(scroll.Children[i], x, y, button, mods))
                            return true;
                    return false;

                case ModPanel panel:
                    for (var i = panel.Children.Count - 1; i >= 0; i--)
                        if (HandleControlMouseDown(panel.Children[i], x, y, button, mods))
                            return true;
                    return false;

                case ModButton btn:
                    if (button == ModMouseButton.Left)
                        pressedControl = btn;
                    return true;

                case ModToggleButton toggle:
                    if (button == ModMouseButton.Left)
                        pressedControl = toggle;
                    return true;

                case ModCheckbox cb:
                    if (button == ModMouseButton.Left)
                        cb.IsChecked = !cb.IsChecked;
                    return true;

                case ModTextBox box:
                    if (button == ModMouseButton.Left)
                    {
                        focusedTextBox = box;
                        box.CaretIndex = box.Text.Length;
                    }
                    return true;

                case ModComboBox combo:
                    if (button == ModMouseButton.Left)
                        openCombo = ReferenceEquals(openCombo, combo) ? null : combo;
                    return true;

                case ModSlider slider:
                    if (button == ModMouseButton.Left)
                    {
                        draggingSlider = slider;
                        UpdateSliderFromMouse(slider, x);
                    }
                    return true;

                case ModListView lv:
                    if (button == ModMouseButton.Left)
                        HandleListViewClick(lv, x, y);
                    return true;

                case ModCanvas canvas:
                    capturedCanvas = canvas;
                    canvas.RaiseMouseDown(x - canvas.ComputedBounds.X, y - canvas.ComputedBounds.Y, button, mods);
                    return true;
            }

            return false;
        }

        private void HandleListViewClick(ModListView lv, int x, int y)
        {
            var headerH = lv.ShowHeader && lv.Columns.Count > 0 ? 20 : 0;
            var bodyY = lv.ComputedBounds.Y + 1 + headerH;
            var bodyH = Math.Max(0, lv.ComputedBounds.Height - headerH - 2);
            if (y < bodyY)
                return;

            var rowH = Math.Max(14, lv.RowHeight);
            var visibleRows = Math.Max(1, bodyH / rowH);
            var maxScroll = Math.Max(0, lv.Rows.Count - visibleRows);
            if (maxScroll > 0 && x >= lv.ComputedBounds.Right - ModAcTheme.ScrollbarWidth)
            {
                var track = new UiRect(lv.ComputedBounds.Right - ModAcTheme.ScrollbarWidth, bodyY, ModAcTheme.ScrollbarWidth - 1, bodyH);
                var (upRect, downRect, innerRect, thumbRect, travel) = ModAcTheme.ComputeScrollbarGeometry(track, lv.ScrollOffset, maxScroll, visibleRows, lv.Rows.Count);
                if (!upRect.IsEmpty && upRect.Contains(x, y))
                    lv.ScrollOffset = Math.Max(0, lv.ScrollOffset - 1);
                else if (!downRect.IsEmpty && downRect.Contains(x, y))
                    lv.ScrollOffset = Math.Min(maxScroll, lv.ScrollOffset + 1);
                else if (!thumbRect.IsEmpty && thumbRect.Contains(x, y))
                {
                    draggingListViewScroll = lv;
                    scrollDragGrabOffsetY = y - thumbRect.Y;
                    scrollDragTrackTop = innerRect.Y;
                    scrollDragTravel = travel;
                    scrollDragMaxOffset = maxScroll;
                }
                else if (!thumbRect.IsEmpty && y < thumbRect.Y)
                    lv.ScrollOffset = Math.Max(0, lv.ScrollOffset - visibleRows);
                else if (!thumbRect.IsEmpty && y >= thumbRect.Bottom)
                    lv.ScrollOffset = Math.Min(maxScroll, lv.ScrollOffset + visibleRows);
                return;
            }

            var rowIdx = lv.ScrollOffset + (y - bodyY) / rowH;
            if (rowIdx < 0 || rowIdx >= lv.Rows.Count)
                return;

            lv.SelectedIndex = rowIdx;
            var colIdx = 0;
            var cx = lv.ComputedBounds.X + 4;
            for (var c = 0; c < lv.Columns.Count; c++)
            {
                if (x >= cx && x < cx + lv.Columns[c].Width)
                {
                    colIdx = c;
                    break;
                }
                cx += lv.Columns[c].Width;
            }

            if (colIdx < lv.Columns.Count && lv.Columns[colIdx].Kind == ModListColumnKind.Checkbox && colIdx < lv.Rows[rowIdx].Cells.Count)
            {
                var cell = lv.Rows[rowIdx].Cells[colIdx];
                cell.Checked = !cell.Checked;
                lv.RaiseCellCheckboxChanged(rowIdx, colIdx, cell.Checked);
            }
            lv.RaiseCellClicked(rowIdx, colIdx);
        }

        private bool HandleControlScroll(ModControl ctrl, int x, int y, int delta, ModKeyModifiers mods)
        {
            if (ctrl == null || !ctrl.Visible || !ctrl.ComputedBounds.Contains(x, y))
                return false;

            if (ctrl is ModTabControl tabs && tabs.SelectedPage?.Content != null)
                return HandleControlScroll(tabs.SelectedPage.Content, x, y, delta, mods);

            if (ctrl is ModPanel panel)
            {
                for (var i = panel.Children.Count - 1; i >= 0; i--)
                    if (HandleControlScroll(panel.Children[i], x, y, delta, mods))
                        return true;

                if (panel is ModScrollPanel scroll)
                {
                    scroll.ScrollOffset = Math.Max(0, scroll.ScrollOffset - delta * 24);
                    return true;
                }
                return false;
            }

            if (ctrl is ModListView lv)
            {
                lv.ScrollOffset = Math.Max(0, lv.ScrollOffset - delta * 2);
                return true;
            }

            if (ctrl is ModCanvas canvas)
            {
                canvas.RaiseMouseWheel(x - canvas.ComputedBounds.X, y - canvas.ComputedBounds.Y, delta, mods);
                return true;
            }

            return false;
        }

        private static void NotifyCanvasMouseMove(ModControl ctrl, int x, int y, ModKeyModifiers mods)
        {
            if (ctrl == null || !ctrl.Visible || !ctrl.ComputedBounds.Contains(x, y))
                return;

            if (ctrl is ModCanvas canvas)
            {
                canvas.RaiseMouseMove(x - canvas.ComputedBounds.X, y - canvas.ComputedBounds.Y, mods);
                return;
            }
            if (ctrl is ModTabControl tabs && tabs.SelectedPage?.Content != null)
            {
                NotifyCanvasMouseMove(tabs.SelectedPage.Content, x, y, mods);
                return;
            }
            if (ctrl is ModPanel panel)
                for (var i = 0; i < panel.Children.Count; i++)
                    NotifyCanvasMouseMove(panel.Children[i], x, y, mods);
        }

        private static ResizeEdges DetectResizeEdges(UiRect winRect, int x, int y)
        {
            const int Edge = 6;
            var edges = ResizeEdges.None;
            if (x >= winRect.X && x < winRect.X + Edge)
                edges |= ResizeEdges.Left;
            else if (x >= winRect.Right - Edge && x < winRect.Right)
                edges |= ResizeEdges.Right;

            if (y >= winRect.Y && y < winRect.Y + Edge)
                edges |= ResizeEdges.Top;
            else if (y >= winRect.Bottom - Edge && y < winRect.Bottom)
                edges |= ResizeEdges.Bottom;

            // Also include the bottom-right corner grip area
            if (edges == ResizeEdges.None && x >= winRect.Right - ModAcTheme.ResizeGripSize && y >= winRect.Bottom - ModAcTheme.ResizeGripSize)
                edges = ResizeEdges.Right | ResizeEdges.Bottom;

            return edges;
        }

        private static void UpdateSliderFromMouse(ModSlider slider, int mouseX)
        {
            var valueW = slider.ShowValue ? 44 : 0;
            var trackW = Math.Max(20, slider.ComputedBounds.Width - valueW - 4);
            var frac = Math.Clamp((mouseX - slider.ComputedBounds.X) / (float)trackW, 0f, 1f);
            slider.Value = slider.Min + (slider.Max - slider.Min) * frac;
        }

        private void ClickContextMenuItem(int x, int y)
        {
            var items = activeContextMenu;
            activeContextMenu = null;
            if (items == null)
                return;

            var cy = activeContextMenuRect.Y + 5;
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item.IsSeparator)
                {
                    cy += 6;
                    continue;
                }
                if (y >= cy && y < cy + 20)
                {
                    if (item.Enabled)
                        item.OnClick?.Invoke();
                    return;
                }
                cy += 20;
            }
        }
    }
}
