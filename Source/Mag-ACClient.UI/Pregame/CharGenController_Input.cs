using System;

namespace Mag_ACClient.UI
{
    public sealed partial class CharGenController
    {
        public bool ContainsPoint(int x, int y) => true;

        public bool HandleMouseDown(int x, int y)
        {
            lastMouseX = x;
            lastMouseY = y;
            hoverIdleSeconds = 0.0;
            ActiveTooltipText = null;
            if (HasActiveModal)
                return dialog.HandleMouseDown(x, y);

            if (showHelp)
            {
                showHelp = false;
                return true;
            }

            // Custom-drawn inline regions (skill +/- arrows, fallback controls) take priority if hit.
            for (var i = regions.Count - 1; i >= 0; i--)
                if (regions[i].Rect.Contains(x, y))
                {
                    regions[i].OnClick();
                    return true;
                }

            // Retail gmCGSummaryPage 3D preview is fixed at 180 deg and non-draggable; only Appearance turntable drags.
            var activePreviewRect = RetailLayoutsLoaded
                ? (CurrentPage == CharGenPage.Appearance ? appViewportEl?.Bounds ?? default : default)
                : (CurrentPage == CharGenPage.Appearance ? previewViewportRect : default);
            if (!activePreviewRect.IsEmpty && activePreviewRect.Contains(x, y))
            {
                rotateDirection = 0;
                draggingTurntable = true;
                dragStartX = x;
                dragStartHeading = headingDegrees;
                return true;
            }

            if (RetailLayoutsLoaded && root != null)
            {
                if (CurrentPage == CharGenPage.Summary && summaryNameEl != null && summaryNameEl.Visible)
                {
                    if (summaryNameEl.Bounds.Contains(x, y))
                    {
                        summaryNameFocused = true;
                        summaryNamePromptPending = false;
                        return true;
                    }
                    summaryNameFocused = false;
                    if (string.IsNullOrEmpty(Model.Name))
                        summaryNamePromptPending = true;
                }

                if (CurrentPage == CharGenPage.Profession)
                {
                    foreach (var (attr, _, _, slider, valEl) in retailAttrRows)
                    {
                        if (valEl != null && valEl.Visible && valEl.Bounds.Contains(x, y))
                        {
                            if (!Model.IsLocked(attr))
                            {
                                CommitFocusedAttrInput();
                                focusedAttrInput = attr;
                                attrInputDraft = Model.GetAttribute(attr).ToString();
                                attrInputSelectAll = true;
                            }
                            return true;
                        }
                        if (slider != null && slider.Visible && slider.Bounds.Contains(x, y))
                        {
                            CommitFocusedAttrInput();
                            if (!Model.IsLocked(attr))
                            {
                                draggingAttrSlider = attr;
                                ApplyAttrSliderAtX(attr, slider, x);
                            }
                            return true;
                        }
                    }
                    CommitFocusedAttrInput();
                }

                if (CurrentPage == CharGenPage.Appearance && appShadeSliderEl != null && appShadeSliderEl.Visible && appShadeSliderEl.Bounds.Contains(x, y))
                {
                    draggingShadeSlider = true;
                    ApplyShadeSliderAtY(y);
                    return true;
                }

                if (CurrentPage == CharGenPage.Skills && skillsScrollEl != null && skillsScrollEl.Visible && skillsScrollEl.Bounds.Contains(x, y))
                {
                    if (TryBeginListScrollbarInteraction(skillsScrollEl, isSummary: false, x, y))
                        return true;
                }

                if (CurrentPage == CharGenPage.Summary && summaryScrollEl != null && summaryScrollEl.Visible && summaryScrollEl.Bounds.Contains(x, y))
                {
                    if (TryBeginListScrollbarInteraction(summaryScrollEl, isSummary: true, x, y))
                        return true;
                }

                var scrollTextEl = GetActiveScrollableTextElement();
                var textSb = scrollTextEl?.FindTextScrollbar();
                if (textSb != null && textSb.Visible && textSb.Bounds.Contains(x, y))
                {
                    if (TryBeginTextScrollbarInteraction(scrollTextEl, textSb, x, y))
                        return true;
                }

                var btn = FindRetailButtonAt(x, y);
                if (btn != null)
                {
                    if (!btn.Enabled)
                        return true;

                    pressedBtnEl = btn;
                    hoveredBtnEl = btn;

                    // Retail UIElement_Scrollbar enables HotClick (0.5s initial, 0.125s repeat) on scrollbar arrows.
                    if (btn.ElementId == 0x10000071u || btn.ElementId == 0x10000072u)
                    {
                        btn.Clicked?.Invoke(btn);
                        StartRepeat(btn, () => btn.Clicked?.Invoke(btn));
                        pressedBtnEl = null;
                    }

                    foreach (var (tableOrWaveId, soundType) in btn.GetPressSounds())
                        UiSoundTriggered?.Invoke(tableOrWaveId, soundType);
                    return true;
                }
            }

            return true;
        }

        public void HandleMouseMove(int x, int y)
        {
            if (x != lastMouseX || y != lastMouseY)
            {
                hoverIdleSeconds = 0.0;
                ActiveTooltipText = null;
            }
            lastMouseX = x;
            lastMouseY = y;
            if (HasActiveModal)
            {
                hoveredBtnEl = null;
                dialog.HandleMouseMove(x, y);
                return;
            }

            if (draggingTurntable)
            {
                headingDegrees = (dragStartHeading - (x - dragStartX) * 0.75f) % 360f;
                if (headingDegrees < 0f)
                    headingDegrees += 360f;
                return;
            }

            if (draggingAttrSlider is CharGenAttr attr)
            {
                foreach (var row in retailAttrRows)
                    if (row.Attr == attr && row.Slider != null)
                    {
                        ApplyAttrSliderAtX(attr, row.Slider, x);
                        return;
                    }
            }

            if (draggingShadeSlider && appShadeSliderEl != null)
            {
                ApplyShadeSliderAtY(y);
                return;
            }

            if (draggingTextScrollEl != null)
            {
                DragTextScrollbar(draggingTextScrollEl, x, y);
                return;
            }

            if (draggingListScroll == 1 && skillsScrollEl != null)
            {
                DragListScrollbar(skillsScrollEl, isSummary: false, x, y);
                return;
            }

            if (draggingListScroll == 2 && summaryScrollEl != null)
            {
                DragListScrollbar(summaryScrollEl, isSummary: true, x, y);
                return;
            }

            if (RetailLayoutsLoaded)
                hoveredBtnEl = FindRetailButtonAt(x, y);
        }

        public void HandleMouseUp()
        {
            draggingTurntable = false;
            draggingAttrSlider = null;
            draggingShadeSlider = false;
            draggingTextScrollEl = null;
            draggingListScroll = 0;
            repeatAction = null;
            repeatElement = null;

            if (HasActiveModal)
            {
                dialog.HandleMouseUp(lastMouseX, lastMouseY);
                return;
            }

            var released = pressedBtnEl;
            pressedBtnEl = null;
            if (released != null && released.Enabled && FindRetailButtonAt(lastMouseX, lastMouseY) == released)
                released.Clicked?.Invoke(released);
        }

        public bool HandleScroll(int x, int y, int delta)
        {
            if (HasActiveModal)
                return true;

            var scrollTextEl = GetActiveScrollableTextElement();
            if (scrollTextEl != null && scrollTextEl.Bounds.Contains(x, y) && scrollTextEl.MaxTextScrollPx > 0)
            {
                scrollTextEl.ScrollText(-delta * 48);
                return true;
            }

            if (CurrentPage == CharGenPage.Skills)
            {
                skillScrollOffset = Math.Max(0, skillScrollOffset - delta * 2);
                return true;
            }
            if (CurrentPage == CharGenPage.Summary)
            {
                summaryScrollOffset = Math.Max(0, summaryScrollOffset - delta * 2);
                return true;
            }
            return false;
        }

        public bool HandleChar(char c)
        {
            if (HasActiveModal)
                return dialog.HandleChar(c);

            if (showHelp && c == '\x1B')
            {
                showHelp = false;
                return true;
            }

            // Retail gmCharGenMainUI::ListenToGlobalMessage maps Escape directly to DoExit() from any page.
            if (c == '\x1B')
            {
                focusedAttrInput = null;
                RequestExitConfirmation();
                return true;
            }

            if (CurrentPage == CharGenPage.Profession && focusedAttrInput is CharGenAttr editAttr)
            {
                if (c == '\r' || c == '\n')
                {
                    CommitFocusedAttrInput();
                    return true;
                }
                if (c == '\b')
                {
                    if (attrInputSelectAll)
                    {
                        attrInputDraft = string.Empty;
                        attrInputSelectAll = false;
                    }
                    else if (attrInputDraft.Length > 0)
                        attrInputDraft = attrInputDraft.Substring(0, attrInputDraft.Length - 1);
                    return true;
                }
                if (c >= '0' && c <= '9')
                {
                    if (attrInputSelectAll)
                    {
                        attrInputDraft = string.Empty;
                        attrInputSelectAll = false;
                    }
                    if (attrInputDraft.Length < 3)
                        attrInputDraft += c;
                    return true;
                }
                return true;
            }

            if (CurrentPage == CharGenPage.Summary)
            {
                if (c == '\r' || c == '\n')
                {
                    // Retail gmCGSummaryPage validates and commits the name on Enter instead of triggering Finish.
                    var formatted = CharGenModel.FormatName(Model.Name);
                    if (string.IsNullOrEmpty(formatted))
                        ShowError("Name Required", PregameController.GetRetailString(StrCharGenNoNameWarning, "You must enter a name for this character!"));
                    else
                    {
                        Model.TrySetName(formatted);
                        summaryNameFocused = false;
                    }
                    return true;
                }
                if (c == '\b')
                {
                    summaryNameFocused = true;
                    summaryNamePromptPending = false;
                    if (Model.Name.Length > 0)
                        Model.SetRawNameDraft(Model.Name.Substring(0, Model.Name.Length - 1));
                    return true;
                }
                // Retail NameInputFilter accepts ASCII letters, space, hyphen, and apostrophe; >32 chars triggers ID_CharGen_NameTooLong.
                if ((c < 128 && char.IsAsciiLetter(c)) || c == ' ' || c == '-' || c == '\'')
                {
                    summaryNameFocused = true;
                    summaryNamePromptPending = false;
                    if (Model.Name.Length >= MaxCharacterNameLength)
                    {
                        ShowError("Name Too Long", PregameController.GetRetailString(ComputeRetailStringHash("ID_CharGen_NameTooLong"), "Character names cannot exceed 32 characters."));
                        return true;
                    }
                    Model.SetRawNameDraft(Model.Name + c);
                    return true;
                }
            }

            return false;
        }

        private void CommitFocusedAttrInput()
        {
            if (focusedAttrInput is not CharGenAttr attr)
                return;

            focusedAttrInput = null;
            attrInputSelectAll = false;
            if (!Model.IsLocked(attr) && int.TryParse(attrInputDraft, out var parsed))
            {
                Model.SetAttribute(attr, Math.Clamp(parsed, CharGenModel.AttrMin, CharGenModel.AttrMax));
                Model.FitTemplateToCharacter();
            }
        }

        private void StartRepeat(UiElement target, Action action)
        {
            repeatElement = target;
            repeatAction = action;
            repeatHoldElapsed = 0.0;
            repeatNextFire = 0.5;
        }

        private void ApplyAttrSliderAtX(CharGenAttr attr, UiElement slider, int x)
        {
            if (slider.Bounds.Width <= 0 || Model.IsLocked(attr))
                return;

            // Retail UIElement_Scrollbar::PointToPosition centers on thumb half-width.
            var thumb = slider.FindById(0x00000001u);
            var thumbW = thumb != null ? thumb.Bounds.Width : 0;
            var activeW = Math.Max(1, slider.Bounds.Width - thumbW);
            var frac = Math.Clamp((x - slider.Bounds.X - thumbW * 0.5f) / activeW, 0f, 1f);
            var targetVal = Math.Clamp((int)MathF.Round(frac * CharGenModel.AttrMax), CharGenModel.AttrMin, CharGenModel.AttrMax);
            Model.SetAttribute(attr, targetVal);
            Model.FitTemplateToCharacter();
        }

        private void ApplyShadeSliderAtY(int y)
        {
            if (appShadeSliderEl == null || appShadeSliderEl.Bounds.Height <= 0)
                return;

            var thumb = appShadeSliderEl.FindById(0x00000001u);
            var thumbH = thumb != null ? thumb.Bounds.Height : 0;
            var activeH = Math.Max(1, appShadeSliderEl.Bounds.Height - thumbH);
            var frac = Math.Clamp((y - appShadeSliderEl.Bounds.Y - thumbH * 0.5f) / activeH, 0f, 1f);
            ApplyShadeFraction(frac);
        }

        private bool TryBeginListScrollbarInteraction(UiElement scrollEl, bool isSummary, int x, int y)
        {
            var upBtn = scrollEl.FindById(0x10000072u);
            var downBtn = scrollEl.FindById(0x10000071u);
            if ((upBtn != null && upBtn.Bounds.Contains(x, y)) || (downBtn != null && downBtn.Bounds.Contains(x, y)))
                return false;

            var thumb = scrollEl.FindById(0x00000001u);
            if (thumb != null && thumb.Visible && thumb.Bounds.Contains(x, y))
            {
                draggingListScroll = isSummary ? 2 : 1;
                scrollDragGrabY = y;
                scrollDragResetOffset = isSummary ? summaryScrollOffset : skillScrollOffset;
                scrollDragCenterX = scrollEl.Bounds.X + scrollEl.Bounds.Width / 2;
                return true;
            }

            // Retail UIElement_Scrollbar::HandlePageClick pages up/down when clicking the track above or below the thumb.
            var pageDir = thumb != null && y < thumb.Bounds.Y ? -1 : 1;
            Action pageStep = () => PageListScrollbar(isSummary, pageDir);
            pageStep();
            StartRepeat(scrollEl, pageStep);
            return true;
        }

        private void PageListScrollbar(bool isSummary, int dir)
        {
            if (!isSummary)
            {
                var rows = BuildGroupedSkillRows();
                var listH = skillsListEl != null && skillsListEl.Bounds.Height > 0 ? skillsListEl.Bounds.Height : skillsListEl?.AuthoredHeight ?? 300;
                var visibleRows = Math.Max(1, listH / SkillRowHeight);
                var maxScroll = Math.Max(0, rows.Count - visibleRows);
                skillScrollOffset = Math.Clamp(skillScrollOffset + dir * Math.Max(1, visibleRows - 1), 0, maxScroll);
            }
            else
            {
                var lines = BuildSummaryLines();
                var listH = summaryListEl != null && summaryListEl.Bounds.Height > 0 ? summaryListEl.Bounds.Height : summaryListEl?.AuthoredHeight ?? 435;
                var visibleRows = Math.Max(1, listH / 20);
                var maxScroll = Math.Max(0, lines.Count - visibleRows);
                summaryScrollOffset = Math.Clamp(summaryScrollOffset + dir * Math.Max(1, visibleRows - 1), 0, maxScroll);
            }
        }

        private void DragListScrollbar(UiElement scrollEl, bool isSummary, int x, int y)
        {
            // Retail UIElement_Scrollbar::ScrollNPixelsFromReset snaps back if cursor pulls >100px off-axis.
            if (Math.Abs(x - scrollDragCenterX) > 100)
            {
                if (isSummary)
                    summaryScrollOffset = scrollDragResetOffset;
                else
                    skillScrollOffset = scrollDragResetOffset;
                return;
            }

            var btnA = scrollEl.FindById(0x10000072u);
            var btnB = scrollEl.FindById(0x10000071u);
            var topBtn = btnA != null && btnB != null ? (btnA.Bounds.Y <= btnB.Bounds.Y ? btnA : btnB) : btnA ?? btnB;
            var botBtn = btnA != null && btnB != null ? (btnA.Bounds.Y <= btnB.Bounds.Y ? btnB : btnA) : null;
            var thumb = scrollEl.FindById(0x00000001u);
            var trackTop = topBtn != null ? topBtn.Bounds.Bottom : scrollEl.Bounds.Y;
            var trackBottom = botBtn != null ? botBtn.Bounds.Y : scrollEl.Bounds.Bottom;
            var activeH = Math.Max(1, trackBottom - trackTop - (thumb?.Bounds.Height ?? 0));
            var deltaFrac = (y - scrollDragGrabY) / (float)activeH;

            if (!isSummary)
            {
                var rows = BuildGroupedSkillRows();
                var listH = skillsListEl != null && skillsListEl.Bounds.Height > 0 ? skillsListEl.Bounds.Height : skillsListEl?.AuthoredHeight ?? 300;
                var visibleRows = Math.Max(1, listH / SkillRowHeight);
                var maxScroll = Math.Max(0, rows.Count - visibleRows);
                skillScrollOffset = Math.Clamp(scrollDragResetOffset + (int)MathF.Round(deltaFrac * maxScroll), 0, maxScroll);
            }
            else
            {
                var lines = BuildSummaryLines();
                var listH = summaryListEl != null && summaryListEl.Bounds.Height > 0 ? summaryListEl.Bounds.Height : summaryListEl?.AuthoredHeight ?? 435;
                var visibleRows = Math.Max(1, listH / 20);
                var maxScroll = Math.Max(0, lines.Count - visibleRows);
                summaryScrollOffset = Math.Clamp(scrollDragResetOffset + (int)MathF.Round(deltaFrac * maxScroll), 0, maxScroll);
            }
        }

        private bool TryBeginTextScrollbarInteraction(UiElement textEl, UiElement textSb, int x, int y)
        {
            var upBtn = textSb.FindById(0x10000072u);
            var downBtn = textSb.FindById(0x10000071u);
            if ((upBtn != null && upBtn.Bounds.Contains(x, y)) || (downBtn != null && downBtn.Bounds.Contains(x, y)))
                return false;

            var thumb = textSb.FindById(0x00000001u);
            if (thumb != null && thumb.Visible && thumb.Bounds.Contains(x, y))
            {
                draggingTextScrollEl = textEl;
                scrollDragGrabY = y;
                scrollDragResetOffset = textEl.TextScrollOffsetPx;
                scrollDragCenterX = textSb.Bounds.X + textSb.Bounds.Width / 2;
                return true;
            }

            var pageDir = thumb != null && y < thumb.Bounds.Y ? -1 : 1;
            var pagePx = Math.Max(48, textEl.Bounds.Height - 24);
            Action pageStep = () => textEl.ScrollText(pageDir * pagePx);
            pageStep();
            StartRepeat(textSb, pageStep);
            return true;
        }

        private void DragTextScrollbar(UiElement textEl, int x, int y)
        {
            var sb = textEl.FindTextScrollbar();
            if (sb == null || textEl.MaxTextScrollPx <= 0)
                return;

            if (Math.Abs(x - scrollDragCenterX) > 100)
            {
                textEl.TextScrollOffsetPx = scrollDragResetOffset;
                return;
            }

            var btnA = sb.FindById(0x10000072u);
            var btnB = sb.FindById(0x10000071u);
            var topBtn = btnA != null && btnB != null ? (btnA.Bounds.Y <= btnB.Bounds.Y ? btnA : btnB) : btnA ?? btnB;
            var botBtn = btnA != null && btnB != null ? (btnA.Bounds.Y <= btnB.Bounds.Y ? btnB : btnA) : null;
            var thumb = sb.FindById(0x00000001u);
            var trackTop = topBtn != null ? topBtn.Bounds.Bottom : sb.Bounds.Y;
            var trackBottom = botBtn != null ? botBtn.Bounds.Y : sb.Bounds.Bottom;
            var activeH = Math.Max(1, trackBottom - trackTop - (thumb?.Bounds.Height ?? 0));
            var deltaPx = (int)MathF.Round((y - scrollDragGrabY) / (float)activeH * textEl.MaxTextScrollPx);
            textEl.TextScrollOffsetPx = Math.Clamp(scrollDragResetOffset + deltaPx, 0, textEl.MaxTextScrollPx);
        }

        private UiElement FindRetailButtonAt(int x, int y)
        {
            var hit = root?.HitTest(x, y);
            for (var cur = hit; cur != null; cur = cur.Parent)
                if (retailButtons.Contains(cur))
                    return cur;
            return null;
        }
    }
}
