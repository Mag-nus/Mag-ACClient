using System;

namespace Mag_ACClient.UI
{
    public enum RetailDialogKind
    {
        None = 0,
        Message = 1,
        Confirm = 2,
        TextInputConfirm = 3,
        Wait = 4
    }

    /// <summary>
    /// Reusable modal dialog overlay backed by retail layout <c>0x2100003C</c> (Confirmation <c>0x15</c>, Message <c>0x24</c>,
    /// TextInputConfirm <c>0x2C</c>, Wait <c>0x31</c>) with automatic text-fit centering, hover/press states, and headless fallback.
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

        private const uint FrameElementId = 0x0000003Du;
        private const uint BodyTextElementId = 0x0000003Eu;
        private const uint ConfirmButtonsId = 0x1000032Fu;
        private const uint MessageButtonsId = 0x10000338u;
        private const uint TextInputButtonsId = 0x10000332u;

        private readonly bool loadRetailLayouts;
        private UiElement activeRoot;
        private UiElement frameEl;
        private UiElement bodyTextEl;
        private UiElement inputBoxEl;
        private UiElement inputFieldEl;
        private UiElement buttonStripEl;
        private UiElement primaryBtnEl;
        private UiElement secondaryBtnEl;
        private UiElement hoveredBtnEl;
        private UiElement pressedBtnEl;

        private string title = string.Empty;
        private string message = string.Empty;
        private string requiredInput;
        private string inputText = string.Empty;
        private int maxInputLength = 16;
        private Action onConfirm;
        private Action<string> onConfirmText;
        private Action onCancel;
        private UiRect fallbackOkRect;
        private UiRect fallbackCancelRect;

        public RetailDialogKind Kind { get; private set; }
        public bool IsOpen => Kind != RetailDialogKind.None;
        public bool RetailDialogLoaded => activeRoot != null && frameEl != null;
        public string InputText => inputText;
        public string Message => message;
        public Action<uint, uint> UiSoundTriggered { get; set; }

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
            maxInputLength = Math.Max(1, maxLength);
            inputText = initialText ?? string.Empty;
            if (inputText.Length > maxInputLength)
                inputText = inputText.Substring(0, maxInputLength);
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
            else if (kind == RetailDialogKind.TextInputConfirm)
            {
                inputBoxEl = frameEl?.FindById(TextInputBoxId);
                inputFieldEl = inputBoxEl?.FindById(TextInputFieldId);
                buttonStripEl = frameEl?.FindById(TextInputButtonsId);
                primaryBtnEl = frameEl?.FindById(TextInputDoneBtnId);
                secondaryBtnEl = frameEl?.FindById(TextInputCancelBtnId);
            }
        }

        private void ClearState()
        {
            Kind = RetailDialogKind.None;
            activeRoot = null;
            frameEl = null;
            bodyTextEl = null;
            inputBoxEl = null;
            inputFieldEl = null;
            buttonStripEl = null;
            primaryBtnEl = null;
            secondaryBtnEl = null;
            hoveredBtnEl = null;
            pressedBtnEl = null;
            title = string.Empty;
            message = string.Empty;
            requiredInput = null;
            inputText = string.Empty;
            maxInputLength = 16;
            onConfirm = null;
            onConfirmText = null;
            onCancel = null;
            fallbackOkRect = default;
            fallbackCancelRect = default;
        }

        private bool CanConfirmPrimary()
        {
            if (Kind != RetailDialogKind.TextInputConfirm)
                return Kind != RetailDialogKind.Wait;
            if (string.IsNullOrEmpty(requiredInput))
                return inputText.Length > 0;
            return string.Equals(inputText, requiredInput, StringComparison.OrdinalIgnoreCase);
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
            const int TextInsetX = 15;
            const int TextInsetTop = 15;
            var textWidth = DialogWidth - TextInsetX * 2;

            var textFont = bodyTextEl != null ? resolveFont(bodyTextEl.FontId) : resolveFont(PregameController.DefaultFontId);
            var measuredH = textFont != null ? textFont.Measure(message, textWidth, oneLine: false).Height : 36;
            var bodyH = Math.Max(24, measuredH + 4);

            var frameH = TextInsetTop + bodyH + TextInsetTop;
            if (Kind == RetailDialogKind.TextInputConfirm)
                frameH += 24 + 10 + 32 + 12;
            else if (Kind != RetailDialogKind.Wait)
                frameH += 32 + 12;
            var minFrameH = Kind switch
            {
                RetailDialogKind.Wait => 84,
                RetailDialogKind.TextInputConfirm => 125,
                _ => 95
            };
            frameH = Math.Clamp(frameH, minFrameH, Math.Max(125, viewportHeight - 40));

            if (bodyTextEl != null)
            {
                bodyTextEl.Text = message;
                bodyTextEl.AuthoredX = TextInsetX;
                bodyTextEl.AuthoredY = TextInsetTop;
                bodyTextEl.AuthoredWidth = textWidth;
                // Wait dialog (0x2100003C:0x31) spans full interior height (54px inside 84px frame) so VerticalJustification=1 centers text.
                bodyTextEl.AuthoredHeight = Kind == RetailDialogKind.Wait ? Math.Max(bodyH, frameH - TextInsetTop * 2) : bodyH;
                if (Kind == RetailDialogKind.Wait)
                {
                    bodyTextEl.HorizontalJustification = 1u;
                    bodyTextEl.VerticalJustification = 1u;
                }
            }

            if (inputBoxEl != null)
            {
                inputBoxEl.AuthoredX = (DialogWidth - inputBoxEl.AuthoredWidth) / 2;
                inputBoxEl.AuthoredY = TextInsetTop + bodyH + 8;
            }

            if (inputFieldEl != null)
            {
                inputFieldEl.Text = inputText;
                inputFieldEl.TextOneLine = true;
                inputFieldEl.CaretVisible = true;
                inputFieldEl.CaretIndex = inputText.Length;
            }

            if (buttonStripEl != null)
                buttonStripEl.AuthoredY = frameH - buttonStripEl.AuthoredHeight - 14;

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
                primaryBtnEl.SyncButtonState(CanConfirmPrimary(), hoveredBtnEl == primaryBtnEl, pressedBtnEl == primaryBtnEl);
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
                font?.EmitText(list, inputText + "_", inputRect.X + 6, inputRect.Y + 5, inputRect.Width - 12, UiColor.White, null, inputRect, oneLine: true);

                var canConfirm = CanConfirmPrimary();
                fallbackOkRect = new UiRect(bx + boxW - 186, by + boxH - 38, 80, 26);
                fallbackCancelRect = new UiRect(bx + boxW - 96, by + boxH - 38, 80, 26);
                list.AddSolid(fallbackOkRect, canConfirm ? new UiColor(135, 45, 40, 255) : new UiColor(60, 55, 55, 220), box);
                list.AddSolid(fallbackCancelRect, new UiColor(55, 58, 72, 255), box);
                font?.EmitText(list, "Done", fallbackOkRect.X + 20, fallbackOkRect.Y + 6, fallbackOkRect.Width - 8, canConfirm ? UiColor.White : new UiColor(150, 150, 150, 255), null, fallbackOkRect, oneLine: true);
                font?.EmitText(list, "Cancel", fallbackCancelRect.X + 16, fallbackCancelRect.Y + 6, fallbackCancelRect.Width - 8, UiColor.White, null, fallbackCancelRect, oneLine: true);
                return;
            }

            if (Kind == RetailDialogKind.Confirm)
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

            hoveredBtnEl = HitButton(x, y);
        }

        public bool HandleMouseDown(int x, int y)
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
                return true;
            }

            if (fallbackOkRect.Contains(x, y) && CanConfirmPrimary())
                TriggerConfirm();
            else if (fallbackCancelRect.Contains(x, y))
                TriggerCancel();
            return true;
        }

        public void HandleMouseUp(int x, int y)
        {
            if (!IsOpen || !RetailDialogLoaded)
            {
                pressedBtnEl = null;
                return;
            }

            var released = pressedBtnEl;
            pressedBtnEl = null;
            if (released == null || !released.Enabled || HitButton(x, y) != released)
                return;

            if (released == primaryBtnEl && CanConfirmPrimary())
                TriggerConfirm();
            else if (released == secondaryBtnEl)
                TriggerCancel();
        }

        public bool HandleChar(char c)
        {
            if (!IsOpen)
                return false;
            if (Kind == RetailDialogKind.Wait)
                return true;

            if (c == '\x1B')
            {
                TriggerCancel();
                return true;
            }

            if (Kind == RetailDialogKind.TextInputConfirm)
            {
                if (c == '\r' || c == '\n')
                {
                    if (CanConfirmPrimary())
                        TriggerConfirm();
                    return true;
                }
                if (c == '\b')
                {
                    if (inputText.Length > 0)
                        inputText = inputText.Substring(0, inputText.Length - 1);
                    return true;
                }
                if (!char.IsControl(c) && inputText.Length < maxInputLength)
                    inputText += c;
                return true;
            }

            if (c == '\r' || c == '\n')
                TriggerConfirm();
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
            var cb = onConfirm;
            var textCb = onConfirmText;
            var text = inputText;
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
