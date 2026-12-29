using System;
using System.Linq;

namespace Mag_ACClient.UI
{
    public sealed partial class CharGenController
    {
        public bool ContainsPoint(int x, int y) => true;

        public HelpWindow Help { get; } = new HelpWindow();

        // retail: gmCharGenMainUI's OpenHelp action, which the Help button carries too
        public void OpenHelp()
        {
            if (!HasActiveModal && !Help.HasFocus && !Help.Open())
                ShowError(Help.MissingMessage);
        }

        public bool HandleMouseDown(int x, int y)
        {
            lastMouseX = x;
            lastMouseY = y;
            hoverIdleSeconds = 0.0;
            ActiveTooltipText = null;
            if (HasActiveModal)
                return dialog.HandleMouseDown(x, y);

            if (Help.HandleMouseDown(x, y))
                return true;

            // Retail gmCGSummaryPage 3D preview is fixed at 180 deg and non-draggable; only Appearance turntable drags.
            var activePreviewRect = CurrentPage == CharGenPage.Appearance ? appViewportEl?.Bounds ?? default : default;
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
                        SyncedNameEditor().MoveCaret(summaryNameEl.GetTextIndexAt(x, y));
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
                                attrEditor.SetText(Model.GetAttribute(attr).ToString());
                                attrEditor.SelectAll();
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

                if (TryBeginScrollbarInteraction(GetActiveScrollbar(), x, y))
                    return true;

                // a press anywhere on a skill's row selects it, a header's clears the info box
                if (CurrentPage == CharGenPage.Skills && HudController.ListRowAt(skillsListEl, x, y) is var row and >= 0)
                    selectedSkillId = skillRows[row].SkillId;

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

            Help.HandleMouseMove(x, y, viewportWidth, viewportHeight);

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

            if (scrollbarDrag.IsActive)
            {
                scrollbarDrag.Move(x, y);
                return;
            }

            if (RetailLayoutsLoaded)
                hoveredBtnEl = Help.Contains(x, y) ? null : FindRetailButtonAt(x, y);
        }

        public void HandleMouseUp()
        {
            draggingTurntable = false;
            draggingAttrSlider = null;
            draggingShadeSlider = false;
            scrollbarDrag.End();
            Help.HandleMouseUp();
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
            if (HasActiveModal || Help.HandleScroll(x, y, delta))
                return true;

            var scrollTextEl = GetActiveScrollableTextElement();
            if (scrollTextEl != null && scrollTextEl.Bounds.Contains(x, y) && scrollTextEl.TextScroll.MaxOffset > 0)
            {
                scrollTextEl.TextScroll.StepBy(-delta);
                return true;
            }

            if (CurrentPage == CharGenPage.Skills)
            {
                skillScroll.StepBy(-delta);
                return true;
            }
            if (CurrentPage == CharGenPage.Summary)
            {
                summaryScroll.StepBy(-delta);
                return true;
            }
            return false;
        }

        public bool HandleChar(char c)
        {
            if (HasActiveModal)
                return dialog.HandleChar(c);

            if (Help.HandleChar(c))
                return true;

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
                    attrEditor.Backspace();
                else if (char.IsAsciiDigit(c))
                    attrEditor.InsertChar(c);
                return true;
            }

            if (CurrentPage == CharGenPage.Summary)
            {
                if (c == '\r' || c == '\n')
                {
                    // retail: gmCGSummaryPage only stores the name on Enter, and says nothing about an empty one until Finish
                    var formatted = CharGenModel.FormatName(Model.Name);
                    if (!string.IsNullOrEmpty(formatted))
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
                    SyncedNameEditor().Backspace();
                    return true;
                }
                // Retail NameInputFilter accepts ASCII letters, space, hyphen, and apostrophe; >32 chars triggers ID_CharGen_NameTooLong.
                if (IsNameCharacter(c))
                {
                    summaryNameFocused = true;
                    summaryNamePromptPending = false;
                    var editor = SyncedNameEditor();
                    if (editor.Length >= MaxCharacterNameLength && !editor.HasSelection)
                    {
                        ShowError(PregameController.GetRetailString(ComputeRetailStringHash("ID_CharGen_NameTooLong"), "Character names cannot exceed 32 characters."));
                        return true;
                    }
                    editor.InsertChar(c);
                    return true;
                }
            }

            return false;
        }

        private static bool IsNameCharacter(char c) => char.IsAsciiLetter(c) || c is ' ' or '-' or '\'';

        // The name editor holds the model's name, which randomizing and formatting change behind its back.
        private TextEditor SyncedNameEditor()
        {
            if (nameEditor.Text != Model.Name)
                nameEditor.SetText(Model.Name);
            return nameEditor;
        }

        private TextEditor ActiveEditor => HasActiveModal ? null
            : CurrentPage == CharGenPage.Profession && focusedAttrInput != null ? attrEditor
            : CurrentPage == CharGenPage.Summary && summaryNameFocused ? SyncedNameEditor()
            : null;

        public bool HandleChatKey(ChatEditKey key, bool extendSelection = false)
        {
            if (!HasActiveModal && Help.HandleEditKey(key, extendSelection))
                return true;

            if (key is ChatEditKey.Enter or ChatEditKey.Escape or ChatEditKey.Backspace)
                return HandleChar(key == ChatEditKey.Enter ? '\r' : key == ChatEditKey.Escape ? '\x1B' : '\b');

            var editor = ActiveEditor;
            if (editor == null)
                return false;

            switch (key)
            {
                case ChatEditKey.Delete:
                    editor.Delete();
                    break;
                case ChatEditKey.Left:
                    editor.MoveLeft(extendSelection);
                    break;
                case ChatEditKey.Right:
                    editor.MoveRight(extendSelection);
                    break;
                case ChatEditKey.WordLeft:
                    editor.MoveWordLeft(extendSelection);
                    break;
                case ChatEditKey.WordRight:
                    editor.MoveWordRight(extendSelection);
                    break;
                case ChatEditKey.Home or ChatEditKey.TextStart:
                    editor.MoveCaret(0, extendSelection);
                    break;
                case ChatEditKey.End or ChatEditKey.TextEnd:
                    editor.MoveCaret(editor.Length, extendSelection);
                    break;
                case ChatEditKey.SelectAll:
                    editor.SelectAll();
                    break;
                default:
                    return false;
            }
            return true;
        }

        public string CopySelectedText(bool cut)
        {
            if (Help.HasFocus)
                return Help.CopySelectedText(cut);
            return ActiveEditor is { } editor ? cut ? editor.CutSelection() : editor.SelectedText : null;
        }

        public void PasteText(string text)
        {
            if (Help.HasFocus)
            {
                Help.PasteText(text);
                return;
            }

            var editor = ActiveEditor;
            if (editor == null || text == null)
                return;

            editor.InsertText(editor == nameEditor ? string.Concat(text.Where(IsNameCharacter)) : text);
        }

        private void CommitFocusedAttrInput()
        {
            if (focusedAttrInput is not CharGenAttr attr)
                return;

            focusedAttrInput = null;
            if (!Model.IsLocked(attr) && int.TryParse(attrEditor.Text, out var parsed))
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

            ApplyShadeFraction(appShadeSliderEl.VerticalSliderPosition(y));
        }

        private UiElement GetActiveScrollbar() => CurrentPage switch
        {
            CharGenPage.Skills => skillsScrollEl,
            CharGenPage.Summary when summaryScrollEl != null && summaryScrollEl.Bounds.Contains(lastMouseX, lastMouseY) => summaryScrollEl,
            _ => GetActiveScrollableTextElement()?.FindTextScrollbar()
        };

        private bool TryBeginScrollbarInteraction(UiElement scrollEl, int x, int y)
        {
            return scrollEl != null && scrollEl.Visible && scrollEl.Bounds.Contains(x, y)
                && scrollbarDrag.TryPress(scrollEl, x, y, () => (lastMouseX, lastMouseY), StartRepeat);
        }

        private UiElement FindRetailButtonAt(int x, int y)
        {
            var hit = root?.HitTest(x, y);
            for (var cur = hit; cur != null; cur = cur.Parent)
                // the skill rows' arrows come and go with the rows, so they aren't registered
                if (retailButtons.Contains(cur) || cur.Clicked != null && skillsListEl != null && cur.Parent?.Parent == skillsListEl)
                    return cur;
            return null;
        }
    }
}
