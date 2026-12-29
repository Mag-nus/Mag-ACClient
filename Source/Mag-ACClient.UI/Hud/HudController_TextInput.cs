using System;
using System.Globalization;
using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        private enum HudTextField
        {
            None,
            Chat,
            Inscription,
            Book,
            StackSplit,
            ComponentKeep,
            FellowshipName,
            FriendName,
            SquelchName,
            JournalLabel,
            JournalTitle,
            JournalNotes,
            JournalDays,
            JournalHours,
            JournalMinutes,
            JournalSearch
        }

        private HudTextField focusedField;
        private readonly TextEditor fieldEditor = new TextEditor();
        private bool selectingFieldText;
        private double caretBlinkElapsed;

        public bool AnyTextInputFocused => focusedField != HudTextField.None || ActiveTextPrompt != null || Help.HasFocus;
        public bool HasTextPrompt => ActiveTextPrompt != null;

        // Setting these to false drops the focus without sending what was typed.
        public bool ChatFocused
        {
            get => focusedField == HudTextField.Chat;
            set
            {
                // Asking for the chat from outside means the main window's entry.
                if (value)
                    Chat.InputWindow = 0;
                SetFieldFocus(HudTextField.Chat, value);
            }
        }

        public bool InscriptionFocused
        {
            get => focusedField == HudTextField.Inscription;
            set => SetFieldFocus(HudTextField.Inscription, value);
        }

        public bool BookEditFocused
        {
            get => focusedField == HudTextField.Book;
            set => SetFieldFocus(HudTextField.Book, value);
        }

        public bool StackSplitFocused
        {
            get => focusedField == HudTextField.StackSplit;
            set => SetFieldFocus(HudTextField.StackSplit, value);
        }

        public bool ComponentKeepFocused => focusedField == HudTextField.ComponentKeep;

        private TextEditor ActiveEditor => ActiveTextPrompt?.Input ?? (ChatFocused ? Chat.Input : focusedField != HudTextField.None ? fieldEditor : null);

        private void SetFieldFocus(HudTextField field, bool focused)
        {
            if (focused)
                FocusTextField(field);
            else if (focusedField == field)
                focusedField = HudTextField.None;
        }

        private void FocusTextField(HudTextField field)
        {
            if (focusedField == field)
                return;

            BlurTextInputs();
            focusedField = field;
            caretBlinkElapsed = 0.0;
            if (field == HudTextField.Chat)
                return;

            (fieldEditor.OneLine, fieldEditor.DigitsOnly) = field switch
            {
                HudTextField.Inscription or HudTextField.Book or HudTextField.JournalNotes => (false, false),
                HudTextField.StackSplit or HudTextField.ComponentKeep => (true, true),
                HudTextField.JournalDays or HudTextField.JournalHours or HudTextField.JournalMinutes => (true, true),
                _ => (true, false)
            };
            // retail: UIElement_Text's longest text, as the layout gives it, and GlyphList's 0xFFFF where it gives none
            fieldEditor.MaxLength = GetFieldElement(field)?.MaxTextLength is int datLength and > 0 ? datLength
                : field == HudTextField.Book ? Book.MaxCharactersPerPage : 0xFFFF;
            fieldEditor.Edited = StoreFieldText;
            fieldEditor.SetText(GetFieldText(field) ?? field switch
            {
                HudTextField.StackSplit => Math.Clamp(SelectedStackSplitAmount, 1, SelectedItemStackCount).ToString(CultureInfo.InvariantCulture),
                HudTextField.JournalDays => Journal.CurrentPage.Days.ToString(CultureInfo.InvariantCulture),
                HudTextField.JournalHours => Journal.CurrentPage.Hours.ToString(CultureInfo.InvariantCulture),
                HudTextField.JournalMinutes => Journal.CurrentPage.Minutes.ToString(CultureInfo.InvariantCulture),
                _ => string.Empty
            });
        }

        public void FocusComponentKeepEntry(uint wcid, int currentDesired)
        {
            BlurTextInputs();
            componentKeepWcid = wcid;
            FocusTextField(HudTextField.ComponentKeep);
            fieldEditor.SetText(Math.Clamp(currentDesired, 0, 5000).ToString(CultureInfo.InvariantCulture));
            fieldEditor.SelectAll();
        }

        /// <summary>
        /// Takes the focus from the field that has it, which sends or applies what was typed.
        /// </summary>
        private void BlurTextInputs()
        {
            var field = focusedField;
            focusedField = HudTextField.None;
            selectingFieldText = false;
            switch (field)
            {
                case HudTextField.Inscription:
                    CommitInscriptionIfChanged();
                    break;
                case HudTextField.StackSplit:
                    // retail: gmToolbarUI takes an empty box or 0 as 1
                    if (SelectedItemStackCount > 1)
                        SelectedStackSplitAmount = Math.Clamp(int.TryParse(fieldEditor.Text, out var amount) ? amount : 0, 1, SelectedItemStackCount);
                    break;
                case HudTextField.ComponentKeep:
                    // retail: gmSpellComponentUI puts the old number back and sends nothing for one outside 0..5000.
                    var desired = int.TryParse(fieldEditor.Text, out var typed) ? typed : 0;
                    if (desired > 5000)
                        break;
                    UpdateLocalComponentDesired(componentKeepWcid, desired);
                    DesiredComponentLevelChanged?.Invoke(componentKeepWcid, (uint)desired);
                    break;
                case >= HudTextField.JournalLabel:
                    if (Journal.Dirty)
                        JournalChanged?.Invoke();
                    break;
            }
        }

        // The number fields keep what is typed in the editor, so they have no text here.
        private string GetFieldText(HudTextField field) => field switch
        {
            HudTextField.Inscription => inscriptionEditText,
            HudTextField.Book => Book.EditText,
            HudTextField.FellowshipName => Social.FellowshipNameInput,
            HudTextField.FriendName => Social.FriendNameInput,
            HudTextField.SquelchName => Social.SquelchNameInput,
            HudTextField.JournalLabel => Journal.CurrentPage.Label,
            HudTextField.JournalTitle => Journal.CurrentPage.Title,
            HudTextField.JournalNotes => Journal.CurrentPage.Notes,
            HudTextField.JournalSearch => Journal.SearchQuery,
            _ => null
        };

        private void StoreFieldText()
        {
            var text = fieldEditor.Text;
            var page = Journal.CurrentPage;
            _ = int.TryParse(text, out var number);
            switch (focusedField)
            {
                case HudTextField.Inscription:
                    inscriptionEditText = text;
                    return;
                case HudTextField.Book:
                    Book.EditText = text;
                    return;
                case HudTextField.FellowshipName:
                    Social.FellowshipNameInput = text;
                    return;
                case HudTextField.FriendName:
                    Social.FriendNameInput = text;
                    return;
                case HudTextField.SquelchName:
                    Social.SquelchNameInput = text;
                    return;
                case HudTextField.JournalSearch:
                    Journal.SearchQuery = text;
                    return;
                case HudTextField.JournalLabel:
                    page.Label = text;
                    break;
                case HudTextField.JournalTitle:
                    page.Title = text;
                    break;
                case HudTextField.JournalNotes:
                    page.Notes = text;
                    break;
                case HudTextField.JournalDays:
                    page.Days = number;
                    break;
                case HudTextField.JournalHours:
                    page.Hours = number;
                    break;
                case HudTextField.JournalMinutes:
                    page.Minutes = number;
                    break;
                default:
                    return;
            }
            Journal.Dirty = true;
        }

        /// <summary>
        /// Drops the focus of a field that can't be edited any more, and follows a text changed from outside (another page).
        /// </summary>
        private void RefreshFieldEditor()
        {
            if (focusedField != HudTextField.None && !CanFocusField(focusedField))
            {
                BlurTextInputs();
                return;
            }

            var stored = GetFieldText(focusedField);
            // SetText cuts what is over the field's limit
            if (stored != null && !stored.AsSpan(0, Math.Min(stored.Length, fieldEditor.MaxLength)).SequenceEqual(fieldEditor.Text))
                fieldEditor.SetText(stored);
        }

        private UiElement GetFieldElement(HudTextField field) => field switch
        {
            HudTextField.Chat => ChatEntryElement(Chat.InputWindow),
            HudTextField.Inscription => examineInscriptionEl,
            HudTextField.Book => bookTextEl,
            HudTextField.StackSplit => targetStackEntryEl,
            HudTextField.ComponentKeep => ComponentKeepElement(),
            HudTextField.FellowshipName => fellowNameEntryEl,
            HudTextField.FriendName => friendsNameEntryEl,
            HudTextField.SquelchName => squelchNameEntryEl,
            HudTextField.JournalLabel => journalLabelEntryEl,
            HudTextField.JournalTitle => journalTitleEntryEl,
            HudTextField.JournalNotes => journalNotesEntryEl,
            HudTextField.JournalDays => journalDaysEntryEl,
            HudTextField.JournalHours => journalHoursEntryEl,
            HudTextField.JournalMinutes => journalMinutesEntryEl,
            HudTextField.JournalSearch => pageListSearchEntryEl,
            _ => null
        };

        private UiElement ChatEntryElement(int window) => window == 0 ? chatInputBox : floatingChatEntries[window - 1];

        // Picking another window's entry moves the focus there.
        private void PickChatEntry(UiElement el)
        {
            var window = FindChatEntry(el);
            if (window < 0 || window == Chat.InputWindow)
                return;

            if (ChatFocused)
                BlurTextInputs();
            Chat.InputWindow = window;
        }

        // The chat window whose entry the element is, or -1.
        private int FindChatEntry(UiElement el)
        {
            for (; el != null; el = el.Parent)
                for (var window = 0; window <= floatingChatEntries.Length; window++)
                    if (ChatEntryElement(window) == el)
                        return window;
            return -1;
        }

        private HudTextField FindTextField(UiElement el)
        {
            if (FindChatEntry(el) >= 0)
                return HudTextField.Chat;

            for (; el != null; el = el.Parent)
                for (var field = HudTextField.Chat; field <= HudTextField.JournalSearch; field++)
                    if (GetFieldElement(field) == el)
                        return field;
            return HudTextField.None;
        }

        private bool CanFocusField(HudTextField field) => field switch
        {
            HudTextField.None => false,
            HudTextField.Inscription => CurrentExamine != null && CurrentExamine.CanEditInscription,
            HudTextField.Book => Book.IsOpen && Book.CanEditCurrentPage,
            HudTextField.StackSplit => SelectedItemStackCount > 1,
            HudTextField.JournalDays or HudTextField.JournalHours or HudTextField.JournalMinutes => !Journal.CurrentPage.TimerRunning,
            _ => true
        };

        // retail: UIElement_Text::MouseDown
        private bool TryBeginFieldSelection(HudTextField field, int x, int y)
        {
            if (!CanFocusField(field))
            {
                if (field == HudTextField.Book && Book.CurrentPage is { Loaded: true } page)
                {
                    // retail: gmBookUI::ListenToElementMessage, a click on a page of someone else
                    AddChatMessage(string.IsNullOrWhiteSpace(page.AuthorName) ? "You cannot change this page" : $"Only {page.AuthorName} can change this page",
                        null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                    return true;
                }
                if (field != HudTextField.Inscription || CurrentExamine == null)
                    return false;
                ExplainLockedInscription();
                return true;
            }

            var wasFocused = focusedField == field;
            FocusTextField(field);
            if (field == HudTextField.StackSplit && !wasFocused)
            {
                fieldEditor.SelectAll();
                return true;
            }

            ActiveEditor.MoveCaret(GetFieldElement(field).GetTextIndexAt(x, y), wasFocused && ShiftHeld);
            selectingFieldText = true;
            caretBlinkElapsed = 0.0;
            return true;
        }

        /// <summary>
        /// Shows a field's text, with the caret, selection and focused look (retail state 4) while it has the focus.
        /// </summary>
        private void SyncTextField(HudTextField field, string text)
        {
            var el = GetFieldElement(field);
            if (el == null)
                return;

            var focused = focusedField == field;
            if (focused)
            {
                RefreshFieldEditor();
                focused = focusedField == field;
            }
            if (focused)
                el.ShowEditor(ActiveEditor, IsCaretBlinkedOn);
            else
            {
                el.Text = CutToLimit(el, text);
                el.HideEditor();
            }

            if (focused && el.StateId != UiElement.StateFocused && el.HasState(UiElement.StateFocused))
                el.SetState(UiElement.StateFocused);
            else if (!focused && el.StateId == UiElement.StateFocused)
                el.SetState(UiElement.StateNormal);
        }

        // retail: GlyphList::AddText cuts what is over the box's limit, however the text got there
        private static string CutToLimit(UiElement el, string text)
            => el?.MaxTextLength is int max and > 0 && text?.Length > max ? text[..max] : text;

        // retail: UIElement_Text::Global_Loop blinks at the Windows caret rate, and starts over at each edit or move
        private bool IsCaretBlinkedOn => InputSettings.CaretBlinkSeconds <= 0.0 || ((int)(caretBlinkElapsed / InputSettings.CaretBlinkSeconds) & 1) == 0;

        /// <summary>
        /// Returns the selected text (or the selected chat log lines), and removes it from the field when cutting.
        /// </summary>
        public string CopySelectedText(bool cut)
        {
            if (Help.HasFocus)
                return Help.CopySelectedText(cut);

            var editor = ActiveEditor;
            if (editor == null)
                return null;

            caretBlinkElapsed = 0.0;
            if (cut)
                return editor.CutSelection();
            return editor.HasSelection || !ChatFocused ? editor.SelectedText : CopyChatLogSelection();
        }

        public void PasteText(string text)
        {
            if (Help.HasFocus)
            {
                Help.PasteText(text);
                return;
            }

            RefreshFieldEditor();
            ActiveEditor?.InsertText(text);
            RevealCaret();
        }

        public bool HandleChar(char c)
        {
            if (Help.HandleChar(c))
                return true;
            if (c is '\r' or '\n')
                return HandleChatKey(ChatEditKey.Enter);
            if (c == '\b')
                return HandleChatKey(ChatEditKey.Backspace);
            if (c == '\x1B')
                return HandleChatKey(ChatEditKey.Escape);

            RefreshFieldEditor();
            if (ActiveEditor == null)
                return false;

            if (char.IsControl(c))
                return true;
            if (ActiveTextPrompt == null && ChatFocused)
                Chat.InsertChar(c);
            else
                ActiveEditor.InsertChar(c);
            RevealCaret();
            return true;
        }

        // retail: ChatInterface::HandleReplyKey and HandleCommandOrAliasKey
        public void HandleChatAction(string actionKey)
        {
            if (actionKey == "StartCommand")
            {
                ChatFocused = true;
                Chat.Input.SetText("/");
                return;
            }

            BeginTellEntry(actionKey switch
            {
                "ReplyMonarch" => Chat.LastMonarchSender,
                "ReplyPatron" => Chat.LastPatronSender,
                _ => Chat.LastTellSender
            });
        }

        /// <summary>Opens the chat entry on a tell to the given character, if there is one.</summary>
        public void BeginTellEntry(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return;

            ChatFocused = true;
            Chat.BeginTell(name);
        }

        public bool HandleChatKey(ChatEditKey key, bool extendSelection = false)
        {
            if (Help.HandleEditKey(key, extendSelection))
                return true;

            var prompt = ActiveTextPrompt;
            if (prompt != null && key is ChatEditKey.Enter or ChatEditKey.Escape)
                return prompt.HandleChar(key == ChatEditKey.Enter ? '\r' : '\x1B');

            if (Barber.IsOpen && key == ChatEditKey.Escape)
            {
                CloseBarberModal(notifyCancelled: true);
                return true;
            }

            RefreshFieldEditor();
            var editor = ActiveEditor;
            if (editor == null)
                return false;

            var el = prompt == null ? GetFieldElement(focusedField) : null;
            var multiLine = el != null && !editor.OneLine;
            if (multiLine)
                el.ShowEditor(editor, caretVisible: true);
            switch (key)
            {
                case ChatEditKey.Enter:
                    AcceptField();
                    break;
                case ChatEditKey.Escape:
                    // retail: the stack size field swallows the key, so gmToolbarUI::ListenToGlobalMessage never puts the old number back
                    if (focusedField != HudTextField.StackSplit)
                        BlurTextInputs();
                    break;
                case ChatEditKey.Backspace:
                    editor.Backspace();
                    break;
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
                case ChatEditKey.Home:
                    editor.MoveCaret(multiLine ? el.GetTextLineAt(editor.CaretIndex).Start : 0, extendSelection);
                    break;
                case ChatEditKey.End:
                    editor.MoveCaret(multiLine ? el.GetTextLineAt(editor.CaretIndex).End : editor.Length, extendSelection);
                    break;
                // retail: ChatInterface::OnChildAction, these move the window's chat log while its entry has the keys
                case ChatEditKey.TextStart or ChatEditKey.TextEnd when focusedField == HudTextField.Chat && prompt == null:
                    var log = Chat.Tabs[Chat.InputWindow].Scroll;
                    log.MoveTo(key == ChatEditKey.TextStart ? 0 : log.MaxOffset);
                    break;
                case ChatEditKey.TextStart:
                    editor.MoveCaret(0, extendSelection);
                    break;
                case ChatEditKey.TextEnd:
                    editor.MoveCaret(editor.Length, extendSelection);
                    break;
                case ChatEditKey.SelectAll:
                    editor.SelectAll();
                    break;
                case ChatEditKey.Up when prompt == null && ChatFocused:
                    Chat.HistoryUp();
                    break;
                case ChatEditKey.Down when prompt == null && ChatFocused:
                    Chat.HistoryDown();
                    break;
                case ChatEditKey.PageUp or ChatEditKey.PageDown:
                    if (focusedField == HudTextField.Chat && prompt == null)
                        Chat.Tabs[Chat.InputWindow].Scroll.PageBy(key == ChatEditKey.PageUp ? -1 : 1);
                    else if ((el ?? prompt?.InputElement) is { } paged)
                        editor.MoveCaret(paged.PageText(key == ChatEditKey.PageUp ? -1 : 1), extendSelection);
                    break;
                default:
                    if (multiLine)
                        editor.MoveCaret(el.MoveTextIndexByLines(editor.CaretIndex, key == ChatEditKey.Up ? -1 : 1), extendSelection);
                    break;
            }
            RevealCaret();
            return true;
        }

        private void AcceptField()
        {
            switch (focusedField)
            {
                case HudTextField.Chat:
                    SubmitCurrentChatInput();
                    return;
                case HudTextField.Inscription:
                case HudTextField.Book:
                case HudTextField.JournalNotes:
                    fieldEditor.InsertChar('\n');
                    return;
                case HudTextField.JournalSearch:
                    RebuildPageList(Journal.SearchQuery);
                    break;
            }
            BlurTextInputs();
        }

        private void RevealCaret()
        {
            caretBlinkElapsed = 0.0;
            var el = GetFieldElement(focusedField);
            if (ActiveTextPrompt != null || el == null || fieldEditor.OneLine || ChatFocused)
                return;

            el.ShowEditor(fieldEditor, caretVisible: true);
            el.ScrollTextIntoView(fieldEditor.CaretIndex);
        }
    }
}
