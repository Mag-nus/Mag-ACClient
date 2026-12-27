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
    /// TextInputConfirm <c>0x2C</c>, Wait <c>0x31</c>, ConfirmMenu <c>0x1F</c>) with automatic text-fit centering and hover/press states.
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
        internal UiElement InputElement => inputFieldEl;
        private UiElement menuEl;
        private UiElement buttonStripEl;
        private UiElement primaryBtnEl;
        private UiElement secondaryBtnEl;
        private UiElement hoveredBtnEl;
        private UiElement pressedBtnEl;
        private bool selectingInput;

        private string message = string.Empty;
        private string requiredInput;
        private int authoredFrameHeight;
        private int authoredTextHeight;
        private int authoredInputY;
        private int authoredButtonsY;
        private Action onConfirm;
        private Action<string> onConfirmText;
        private Action onCancel;

        public RetailDialogKind Kind { get; private set; }
        public bool IsOpen => Kind != RetailDialogKind.None;
        public bool RetailDialogLoaded => activeRoot != null && frameEl != null;
        public TextEditor Input { get; } = new TextEditor();
        public string Message => message;
        public Action<uint, uint> UiSoundTriggered { get; set; }

        // The pick list of a ConfirmMenu dialog, null without the retail layout.
        public UiElement Menu => menuEl;
        public UiElement RootElement => activeRoot;
        public Action MenuPressed { get; set; }

        public RetailDialogHost(bool loadRetailLayouts = true)
        {
            this.loadRetailLayouts = loadRetailLayouts;
        }

        public void ShowMessage(string body, Action onDismiss = null)
        {
            Open(RetailDialogKind.Message, MessageRootId, body, null, onDismiss, onDismiss);
        }

        public void ShowConfirm(string body, Action onYes, Action onNo = null)
        {
            Open(RetailDialogKind.Confirm, ConfirmRootId, body, null, onYes, onNo);
        }

        public void ShowTextInputConfirm(string body, string requiredWord, Action onDone, Action onCancelAction = null)
        {
            Open(RetailDialogKind.TextInputConfirm, TextInputRootId, body, requiredWord, onDone, onCancelAction);
        }

        public void ShowTextPrompt(string body, string initialText, Action<string> onDone, Action onCancelAction = null, int maxLength = 64)
        {
            Open(RetailDialogKind.TextInputConfirm, TextInputRootId, body, null, null, onCancelAction);
            onConfirmText = onDone;
            Input.MaxLength = Math.Max(1, maxLength);
            Input.SetText(initialText);
        }

        public void ShowConfirmMenu(string body, Action onAccept, Action onCancelAction = null)
        {
            Open(RetailDialogKind.ConfirmMenu, MenuRootId, body, null, onAccept, onCancelAction);
        }

        public void UpdateMessage(string body)
        {
            message = string.IsNullOrWhiteSpace(body) ? string.Empty : body;
            if (bodyTextEl != null)
                bodyTextEl.Text = message;
        }

        public void ShowWait(string body)
        {
            Open(RetailDialogKind.Wait, WaitRootId, body, null, null, null);
        }

        public void Dismiss(bool invokeCancel = false)
        {
            var cb = invokeCancel ? onCancel : null;
            ClearState();
            cb?.Invoke();
        }

        private void Open(RetailDialogKind kind, uint rootId, string body, string requiredWord, Action confirmCb, Action cancelCb)
        {
            ClearState();
            Kind = kind;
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
            message = string.Empty;
            requiredInput = null;
            Input.MaxLength = 16;
            Input.SetText(null);
            onConfirm = null;
            onConfirmText = null;
            onCancel = null;
        }

        public void Draw(
            UiDrawList list,
            int viewportWidth,
            int viewportHeight,
            Func<uint, (int Width, int Height)> getTextureSize,
            Func<uint, UiFont> resolveFont,
            UiRect fullClip)
        {
            if (!RetailDialogLoaded)
                return;

            LayoutRetailDialog(viewportWidth, viewportHeight, resolveFont);
            SyncButtonStates();
            activeRoot.EmitDraws(list, getTextureSize, resolveFont, fullClip);
        }

        private void LayoutRetailDialog(int viewportWidth, int viewportHeight, Func<uint, UiFont> resolveFont)
        {
            var dialogWidth = (int)frameEl.AuthoredWidth;

            // retail: Dialog::UpdatePopupSizeAndPosition only grows the box, by what the text needs over its authored height
            var textFont = resolveFont(bodyTextEl?.FontId ?? PregameController.DefaultFontId);
            var textHeight = textFont != null && bodyTextEl != null ? textFont.Measure(message, bodyTextEl.AuthoredWidth, oneLine: false).Height : 0;
            var frameH = Math.Max(authoredFrameHeight + textHeight - authoredTextHeight, authoredFrameHeight);
            if (frameEl.MaxHeight > 0)
                frameH = Math.Min(frameH, frameEl.MaxHeight);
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

            frameEl.AuthoredHeight = frameH;
            frameEl.AuthoredX = Math.Max(0, (viewportWidth - dialogWidth) / 2);
            frameEl.AuthoredY = Math.Max(0, (viewportHeight - frameH) / 2);

            // Re-pin the 8 retail border pieces on frameEl to its resized width/height and size activeRoot to the full viewport.
            SyncFrameBorders(frameEl, dialogWidth, frameH);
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

        public void HandleMouseMove(int x, int y)
        {
            if (!IsOpen || !RetailDialogLoaded)
                return;

            if (selectingInput)
                Input.MoveCaret(inputFieldEl.GetTextIndexAt(x, y), extendSelection: true);
            hoveredBtnEl = HitButton(x, y);
        }

        public bool Contains(int x, int y) => RetailDialogLoaded && frameEl.Bounds.Contains(x, y);

        public bool HandleMouseDown(int x, int y, bool extendSelection = false)
        {
            if (!IsOpen)
                return false;
            if (Kind == RetailDialogKind.Wait)
                return true;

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
