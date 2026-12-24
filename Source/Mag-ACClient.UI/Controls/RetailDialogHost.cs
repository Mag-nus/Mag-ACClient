using System;

namespace Mag_ACClient.UI
{
    public enum RetailDialogKind
    {
        None = 0,
        Message = 1,
        Confirm = 2,
        TextInputConfirm = 3,
        Wait = 4,
        ConfirmMenu = 5
    }

    /// <summary>
    /// Reusable modal dialog overlay backed by retail layout <c>0x2100003C</c> (Confirmation <c>0x15</c>, Message <c>0x24</c>,
    /// TextInputConfirm <c>0x2C</c>, Wait <c>0x31</c>, ConfirmMenu <c>0x1F</c>) with automatic text-fit centering, hover/press states, and headless fallback.
    /// </summary>
    public sealed class RetailDialogHost
    {
        public const uint LayoutDialogs = 0x2100003Cu;
        public const uint ConfirmRootId = 0x00000015u;
        public const uint ConfirmYesBtnId = 0x00000017u;
        public const uint ConfirmNoBtnId = 0x00000019u;
        public const uint MessageRootId = 0x00000024u;
        public const uint MessageOkBtnId = 0x00000026u;
        public const uint TextInputRootId = 0x0000002Cu;
        public const uint TextInputFieldId = 0x0000002Cu;
        public const uint TextInputBoxId = 0x1000047Eu;
        public const uint TextInputDoneBtnId = 0x0000002Eu;
        public const uint TextInputCancelBtnId = 0x0000002Fu;
        public const uint WaitRootId = 0x00000031u;
        public const uint MenuRootId = 0x0000001Fu;
        public const uint MenuFieldId = 0x00000021u;
        public const uint MenuAcceptBtnId = 0x00000022u;
        public const uint MenuCancelBtnId = 0x00000023u;

        private const uint FrameElementId = 0x0000003Du;
        private const uint BodyTextElementId = 0x0000003Eu;
        private const uint ConfirmButtonsId = 0x1000032Fu;
        private const uint MessageButtonsId = 0x10000338u;
        private const uint TextInputButtonsId = 0x10000332u;
        private const uint MenuButtonsId = 0x10000336u;

        private readonly bool loadRetailLayouts;
        private UiElement activeRoot;
        private UiElement frameEl;
        private UiElement bodyTextEl;
        private UiElement inputBoxEl;
        private UiElement inputFieldEl;
        private UiElement menuEl;
        private UiElement buttonStripEl;
        private UiElement primaryBtnEl;
        private UiElement secondaryBtnEl;
        private UiElement hoveredBtnEl;
        private UiElement pressedBtnEl;
        private bool selectingInput;

        private string title = string.Empty;
        private string message = string.Empty;
        private string requiredInput;
        private int authoredFrameHeight;
        private int authoredTextHeight;
        private int authoredInputY;
        private int authoredButtonsY;
        private Action onConfirm;
        private Action<string> onConfirmText;
        private Action onCancel;
        private UiRect fallbackBox;
        private UiRect fallbackOkRect;
        private UiRect fallbackCancelRect;

        public RetailDialogKind Kind { get; private set; }
        public bool IsOpen => Kind != RetailDialogKind.None;
        public bool RetailDialogLoaded => activeRoot != null && frameEl != null;
        public TextEditor Input { get; } = new TextEditor();
        public string Message => message;
        public Action<uint, uint> UiSoundTriggered { get; set; }

        // The pick list of a ConfirmMenu dialog, null without the retail layout.
        public UiElement Menu => menuEl;
        public Action MenuPressed { get; set; }

        public RetailDialogHost(bool loadRetailLayouts = true)
        {
            this.loadRetailLayouts = loadRetailLayouts;
        }

        public void ShowMessage(string dialogTitle, string body, Action onDismiss = null)
        {
            Open(RetailDialogKind.Message, MessageRootId, dialogTitle, body, null, onDismiss, onDismiss);
        }

        public void ShowConfirm(string dialogTitle, string body, Action onYes, Action onNo = null)
        {
            Open(RetailDialogKind.Confirm, ConfirmRootId, dialogTitle, body, null, onYes, onNo);
        }

        public void ShowTextInputConfirm(string dialogTitle, string body, string requiredWord, Action onDone, Action onCancelAction = null)
        {
            Open(RetailDialogKind.TextInputConfirm, TextInputRootId, dialogTitle, body, requiredWord, onDone, onCancelAction);
        }

        public void ShowTextPrompt(string dialogTitle, string body, string initialText, Action<string> onDone, Action onCancelAction = null, int maxLength = 64)
        {
            Open(RetailDialogKind.TextInputConfirm, TextInputRootId, dialogTitle, body, null, null, onCancelAction);
            onConfirmText = onDone;
            Input.MaxLength = Math.Max(1, maxLength);
            Input.SetText(initialText);
        }

        public void ShowConfirmMenu(string dialogTitle, string body, Action onAccept, Action onCancelAction = null)
        {
            Open(RetailDialogKind.ConfirmMenu, MenuRootId, dialogTitle, body, null, onAccept, onCancelAction);
        }

        public void UpdateMessage(string body)
        {
            message = string.IsNullOrWhiteSpace(body) ? string.Empty : body;
            if (bodyTextEl != null)
                bodyTextEl.Text = message;
        }

        public void ShowWait(string body)
        {
            Open(RetailDialogKind.Wait, WaitRootId, "Please Wait", body, null, null, null);
        }

        public void Dismiss(bool invokeCancel = false)
        {
            var cb = invokeCancel ? onCancel : null;
            ClearState();
            cb?.Invoke();
        }

        private void Open(RetailDialogKind kind, uint rootId, string dialogTitle, string body, string requiredWord, Action confirmCb, Action cancelCb)
        {
            ClearState();
            Kind = kind;
            title = string.IsNullOrWhiteSpace(dialogTitle) ? "Notice" : dialogTitle;
            message = string.IsNullOrWhiteSpace(body) ? string.Empty : body;
            requiredInput = requiredWord;
            onConfirm = confirmCb;
            onCancel = cancelCb;

            if (!loadRetailLayouts)
                return;

            var mounted = UiElement.FromLayout(LayoutDialogs, out _, out _, rootId);
            if (mounted == null)
                return;

            activeRoot = mounted;
            frameEl = activeRoot.FindById(FrameElementId);
            bodyTextEl = frameEl?.FindById(BodyTextElementId);
            if (bodyTextEl != null)
            {
                bodyTextEl.Text = message;
                bodyTextEl.TextOneLine = false;
            }

            if (kind == RetailDialogKind.Confirm)
            {
                buttonStripEl = frameEl?.FindById(ConfirmButtonsId);
                primaryBtnEl = frameEl?.FindById(ConfirmYesBtnId);
                secondaryBtnEl = frameEl?.FindById(ConfirmNoBtnId);
            }
            else if (kind == RetailDialogKind.Message)
            {
                buttonStripEl = frameEl?.FindById(MessageButtonsId);
                primaryBtnEl = frameEl?.FindById(MessageOkBtnId);
            }
            else if (kind == RetailDialogKind.ConfirmMenu)
            {
                buttonStripEl = frameEl?.FindById(MenuButtonsId);
                menuEl = frameEl?.FindById(MenuFieldId);
                primaryBtnEl = frameEl?.FindById(MenuAcceptBtnId);
                secondaryBtnEl = frameEl?.FindById(MenuCancelBtnId);
            }
            else if (kind == RetailDialogKind.TextInputConfirm)
            {
                inputBoxEl = frameEl?.FindById(TextInputBoxId);
                inputFieldEl = inputBoxEl?.FindById(TextInputFieldId);
                buttonStripEl = frameEl?.FindById(TextInputButtonsId);
                primaryBtnEl = frameEl?.FindById(TextInputDoneBtnId);
                secondaryBtnEl = frameEl?.FindById(TextInputCancelBtnId);
            }

            authoredFrameHeight = frameEl?.AuthoredHeight ?? 0;
            authoredTextHeight = bodyTextEl?.AuthoredHeight ?? 0;
            authoredInputY = inputBoxEl?.AuthoredY ?? 0;
            authoredButtonsY = buttonStripEl?.AuthoredY ?? 0;
        }

        private void ClearState()
        {
            Kind = RetailDialogKind.None;
            activeRoot = null;
            frameEl = null;
            bodyTextEl = null;
            inputBoxEl = null;
            inputFieldEl = null;
            menuEl = null;
            buttonStripEl = null;
            primaryBtnEl = null;
            secondaryBtnEl = null;
            hoveredBtnEl = null;
            pressedBtnEl = null;
            selectingInput = false;
            title = string.Empty;
            message = string.Empty;
            requiredInput = null;
            Input.MaxLength = 16;
            Input.SetText(null);
            onConfirm = null;
            onConfirmText = null;
            onCancel = null;
            fallbackBox = default;
            fallbackOkRect = default;
            fallbackCancelRect = default;
        }

        public void Draw(
            UiDrawList list,
            int viewportWidth,
            int viewportHeight,
            Func<uint, (int Width, int Height)> getTextureSize,
            Func<uint, UiFont> resolveFont,
            UiRect fullClip)
        {
            if (!IsOpen)
                return;

            if (activeRoot != null && frameEl != null)
            {
                LayoutRetailDialog(viewportWidth, viewportHeight, resolveFont);
                SyncButtonStates();
                activeRoot.EmitDraws(list, getTextureSize, resolveFont, fullClip);
                return;
            }

            DrawFallback(list, viewportWidth, viewportHeight, resolveFont(PregameController.DefaultFontId), fullClip);
        }

        private void LayoutRetailDialog(int viewportWidth, int viewportHeight, Func<uint, UiFont> resolveFont)
        {
            const int DialogWidth = 400;
            const int MaxDialogHeight = 400;

            // retail: Dialog::UpdatePopupSizeAndPosition only grows the box, by what the text needs over its authored height
            var textFont = resolveFont(bodyTextEl?.FontId ?? PregameController.DefaultFontId);
            var textHeight = textFont != null && bodyTextEl != null ? textFont.Measure(message, bodyTextEl.AuthoredWidth, oneLine: false).Height : 0;
            var frameH = Math.Clamp(authoredFrameHeight + textHeight - authoredTextHeight, authoredFrameHeight, Math.Max(authoredFrameHeight, MaxDialogHeight));
            var growth = frameH - authoredFrameHeight;

            if (bodyTextEl != null)
            {
                bodyTextEl.Text = message;
                bodyTextEl.AuthoredHeight = authoredTextHeight + growth;
                if (Kind == RetailDialogKind.Wait)
                {
                    bodyTextEl.HorizontalJustification = 1u;
                    bodyTextEl.VerticalJustification = 1u;
                }
            }

            if (inputBoxEl != null)
                inputBoxEl.AuthoredY = authoredInputY + growth;

            if (inputFieldEl != null)
            {
                inputFieldEl.TextOneLine = true;
                inputFieldEl.ShowEditor(Input, caretVisible: true);
            }

            if (buttonStripEl != null)
                buttonStripEl.AuthoredY = authoredButtonsY + growth;

            frameEl.AuthoredWidth = DialogWidth;
            frameEl.AuthoredHeight = frameH;
            frameEl.AuthoredX = Math.Max(0, (viewportWidth - DialogWidth) / 2);
            frameEl.AuthoredY = Math.Max(0, (viewportHeight - frameH) / 2);

            // Re-pin the 8 retail border pieces on frameEl to its resized width/height and size activeRoot to the full viewport.
            SyncFrameBorders(frameEl, DialogWidth, frameH);
            activeRoot.AuthoredWidth = viewportWidth;
            activeRoot.AuthoredHeight = viewportHeight;
            if (activeRoot.Children.Count > 0)
            {
                activeRoot.Children[0].AuthoredWidth = viewportWidth;
                activeRoot.Children[0].AuthoredHeight = viewportHeight;
            }
            activeRoot.Layout(new UiRect(0, 0, viewportWidth, viewportHeight), viewportWidth, viewportHeight);
        }

        private static void SyncFrameBorders(UiElement frame, int w, int h)
        {
            foreach (var child in frame.Children)
            {
                switch (child.ElementId)
                {
                    case 0x100002B1u: child.AuthoredX = 0; child.AuthoredY = 0; break;
                    case 0x100002B2u: child.AuthoredX = w - child.AuthoredWidth; child.AuthoredY = 0; break;
                    case 0x100002B3u: child.AuthoredX = 0; child.AuthoredY = h - child.AuthoredHeight; break;
                    case 0x100002B4u: child.AuthoredX = w - child.AuthoredWidth; child.AuthoredY = h - child.AuthoredHeight; break;
                    case 0x100002B5u: child.AuthoredX = 13; child.AuthoredY = 0; child.AuthoredWidth = Math.Max(0, w - 26); break;
                    case 0x1000020Bu: child.AuthoredX = 13; child.AuthoredY = h - child.AuthoredHeight; child.AuthoredWidth = Math.Max(0, w - 26); break;
                    case 0x10000209u: child.AuthoredX = 0; child.AuthoredY = 13; child.AuthoredHeight = Math.Max(0, h - 26); break;
                    case 0x1000020Au: child.AuthoredX = w - child.AuthoredWidth; child.AuthoredY = 13; child.AuthoredHeight = Math.Max(0, h - 26); break;
                }
            }
        }

        private void SyncButtonStates()
        {
            if (primaryBtnEl != null)
                primaryBtnEl.SyncButtonState(true, hoveredBtnEl == primaryBtnEl, pressedBtnEl == primaryBtnEl);
            if (secondaryBtnEl != null)
                secondaryBtnEl.SyncButtonState(true, hoveredBtnEl == secondaryBtnEl, pressedBtnEl == secondaryBtnEl);
        }

        private void DrawFallback(UiDrawList list, int viewportWidth, int viewportHeight, UiFont font, UiRect fullClip)
        {
            var boxW = Math.Min(420, Math.Max(260, viewportWidth - 40));
            var boxH = Kind == RetailDialogKind.TextInputConfirm ? 170 : Kind == RetailDialogKind.Wait ? 100 : 140;
            var bx = (viewportWidth - boxW) / 2;
            var by = (viewportHeight - boxH) / 2;
            var box = new UiRect(bx, by, boxW, boxH);
            fallbackBox = box;

            list.AddSolid(box, new UiColor(24, 22, 28, 245), fullClip);
            var border = new UiColor(168, 145, 92, 255);
            list.AddSolid(new UiRect(bx, by, boxW, 2), border, fullClip);
            list.AddSolid(new UiRect(bx, by + boxH - 2, boxW, 2), border, fullClip);
            list.AddSolid(new UiRect(bx, by, 2, boxH), border, fullClip);
            list.AddSolid(new UiRect(bx + boxW - 2, by, 2, boxH), border, fullClip);

            if (Kind == RetailDialogKind.Wait)
            {
                var lineH = font?.LineHeight ?? 16;
                var textY = by + Math.Max(12, (boxH - lineH) / 2);
                font?.EmitText(list, message, bx + 14, textY, boxW - 28, UiColor.White, null, box, horizontalJustification: 1u, oneLine: false);
                fallbackOkRect = default;
                fallbackCancelRect = default;
                return;
            }

            font?.EmitText(list, title, bx + 14, by + 12, boxW - 28, new UiColor(245, 220, 150, 255), null, box, oneLine: true);
            font?.EmitText(list, message, bx + 14, by + 38, boxW - 28, UiColor.White, null, new UiRect(bx + 14, by + 38, boxW - 28, boxH - 80), oneLine: false);

            fallbackOkRect = default;
            fallbackCancelRect = default;

            if (Kind == RetailDialogKind.TextInputConfirm)
            {
                var inputRect = new UiRect(bx + 14, by + boxH - 72, boxW - 28, 26);
                list.AddSolid(inputRect, new UiColor(10, 10, 14, 255), box);
                font?.EmitText(list, Input.Text + "_", inputRect.X + 6, inputRect.Y + 5, inputRect.Width - 12, UiColor.White, null, inputRect, oneLine: true);

                fallbackOkRect = new UiRect(bx + boxW - 186, by + boxH - 38, 80, 26);
                fallbackCancelRect = new UiRect(bx + boxW - 96, by + boxH - 38, 80, 26);
                list.AddSolid(fallbackOkRect, new UiColor(135, 45, 40, 255), box);
                list.AddSolid(fallbackCancelRect, new UiColor(55, 58, 72, 255), box);
                font?.EmitText(list, "Done", fallbackOkRect.X + 20, fallbackOkRect.Y + 6, fallbackOkRect.Width - 8, UiColor.White, null, fallbackOkRect, oneLine: true);
                font?.EmitText(list, "Cancel", fallbackCancelRect.X + 16, fallbackCancelRect.Y + 6, fallbackCancelRect.Width - 8, UiColor.White, null, fallbackCancelRect, oneLine: true);
                return;
            }

            if (Kind is RetailDialogKind.Confirm or RetailDialogKind.ConfirmMenu)
            {
                fallbackOkRect = new UiRect(bx + boxW - 186, by + boxH - 38, 80, 26);
                fallbackCancelRect = new UiRect(bx + boxW - 96, by + boxH - 38, 80, 26);
                list.AddSolid(fallbackOkRect, new UiColor(65, 88, 65, 255), box);
                list.AddSolid(fallbackCancelRect, new UiColor(65, 58, 72, 255), box);
                font?.EmitText(list, "Yes", fallbackOkRect.X + 26, fallbackOkRect.Y + 6, fallbackOkRect.Width - 8, UiColor.White, null, fallbackOkRect, oneLine: true);
                font?.EmitText(list, "No", fallbackCancelRect.X + 30, fallbackCancelRect.Y + 6, fallbackCancelRect.Width - 8, UiColor.White, null, fallbackCancelRect, oneLine: true);
                return;
            }

            fallbackOkRect = new UiRect(bx + (boxW - 84) / 2, by + boxH - 38, 84, 26);
            list.AddSolid(fallbackOkRect, new UiColor(65, 72, 92, 255), box);
            font?.EmitText(list, "OK", fallbackOkRect.X + 30, fallbackOkRect.Y + 6, fallbackOkRect.Width - 8, UiColor.White, null, fallbackOkRect, oneLine: true);
        }

        public void HandleMouseMove(int x, int y)
        {
            if (!IsOpen || !RetailDialogLoaded)
                return;

            if (selectingInput)
                Input.MoveCaret(inputFieldEl.GetTextIndexAt(x, y), extendSelection: true);
            hoveredBtnEl = HitButton(x, y);
        }

        public bool Contains(int x, int y) => IsOpen && (RetailDialogLoaded ? frameEl.Bounds : fallbackBox).Contains(x, y);

        public bool HandleMouseDown(int x, int y, bool extendSelection = false)
        {
            if (!IsOpen)
                return false;
            if (Kind == RetailDialogKind.Wait)
                return true;

            if (RetailDialogLoaded)
            {
                var btn = HitButton(x, y);
                if (btn != null && btn.Enabled)
                {
                    pressedBtnEl = btn;
                    hoveredBtnEl = btn;
                    foreach (var (tableOrWaveId, soundType) in btn.GetPressSounds())
                        UiSoundTriggered?.Invoke(tableOrWaveId, soundType);
                }
                else if (menuEl != null && menuEl.Bounds.Contains(x, y))
                    MenuPressed?.Invoke();
                else if (inputFieldEl != null && inputFieldEl.Bounds.Contains(x, y))
                {
                    Input.MoveCaret(inputFieldEl.GetTextIndexAt(x, y), extendSelection);
                    selectingInput = true;
                }
                return true;
            }

            if (fallbackOkRect.Contains(x, y))
                TriggerConfirm();
            else if (fallbackCancelRect.Contains(x, y))
                TriggerCancel();
            return true;
        }

        public void HandleMouseUp(int x, int y)
        {
            selectingInput = false;
            if (!IsOpen || !RetailDialogLoaded)
            {
                pressedBtnEl = null;
                return;
            }

            var released = pressedBtnEl;
            pressedBtnEl = null;
            if (released == null || !released.Enabled || HitButton(x, y) != released)
                return;

            if (released == primaryBtnEl)
                TriggerConfirm();
            else if (released == secondaryBtnEl)
                TriggerCancel();
        }

        public bool HandleChar(char c)
        {
            if (!IsOpen)
                return false;
            // retail: only the text dialog takes keys, the others are answered with the mouse
            if (Kind != RetailDialogKind.TextInputConfirm)
                return true;

            if (c == '\x1B')
                TriggerCancel();
            else if (c is '\r' or '\n')
                TriggerConfirm();
            else if (c == '\b')
                Input.Backspace();
            else
                Input.InsertChar(c);
            return true;
        }

        private UiElement HitButton(int x, int y)
        {
            if (primaryBtnEl != null && primaryBtnEl.Visible && primaryBtnEl.Bounds.Contains(x, y))
                return primaryBtnEl;
            if (secondaryBtnEl != null && secondaryBtnEl.Visible && secondaryBtnEl.Bounds.Contains(x, y))
                return secondaryBtnEl;
            return null;
        }

        private void TriggerConfirm()
        {
            // retail: the dialog always closes, and a wrong word only makes the caller do nothing
            if (!string.IsNullOrEmpty(requiredInput) && !string.Equals(Input.Text, requiredInput, StringComparison.OrdinalIgnoreCase))
            {
                TriggerCancel();
                return;
            }

            var cb = onConfirm;
            var textCb = onConfirmText;
            var text = Input.Text;
            ClearState();
            textCb?.Invoke(text);
            cb?.Invoke();
        }

        private void TriggerCancel()
        {
            var cb = onCancel;
            ClearState();
            cb?.Invoke();
        }
    }
}
