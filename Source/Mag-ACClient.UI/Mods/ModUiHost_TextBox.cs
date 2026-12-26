using System;

using Mag_ACClient.Mods;
using Mag_ACClient.Mods.UI;

namespace Mag_ACClient.UI
{
    public sealed partial class ModUiHost
    {
        private const int TextBoxInset = 5;

        private readonly TextEditor textEditor = new TextEditor();
        private ModTextBox editedBox;
        private ModTextBox selectingTextBox;

        private void DrawTextBox(UiDrawList list, UiFont font, ModTextBox box, UiRect rect, UiRect clip, float alpha)
        {
            var focused = ReferenceEquals(focusedTextBox, box);
            ModAcTheme.DrawRecessedBox(list, rect, ModAcTheme.InputBg, clip, alpha, focused);
            var textRect = new UiRect(rect.X + TextBoxInset, rect.Y + 3, Math.Max(1, rect.Width - TextBoxInset * 2), Math.Max(1, rect.Height - 6)).Intersect(clip);
            if (string.IsNullOrEmpty(box.Text) && !focused)
            {
                ModAcTheme.DrawText(list, font, box.Placeholder, textRect.X, textRect.Y, textRect.Width, ModAcTheme.TextMuted.WithAlpha(alpha), textRect, outlined: false);
                return;
            }

            if (font == null)
                return;

            var selection = focused && ReferenceEquals(editedBox, box) && textEditor.Text == box.Text && textEditor.HasSelection
                ? textEditor.SelectionRange
                : (Start: -1, End: -1);
            var caret = focused ? Math.Clamp(box.CaretIndex, 0, box.Text.Length) : -1;
            font.EmitText(list, box.Text, textRect.X, textRect.Y, textRect.Width, ModAcTheme.TextNormal.WithAlpha(alpha), null, textRect, oneLine: true,
                selectionStart: selection.Start, selectionEnd: selection.End, caretIndex: caret, caretVisible: focused);
        }

        // The mod can change the box between two keys, which drops the selection.
        private TextEditor EditorFor(ModTextBox box)
        {
            if (!ReferenceEquals(editedBox, box) || textEditor.Text != box.Text || textEditor.CaretIndex != box.CaretIndex)
            {
                editedBox = box;
                textEditor.MaxLength = box.MaxLength > 0 ? box.MaxLength : int.MaxValue;
                textEditor.SetText(box.Text);
                textEditor.MoveCaret(box.CaretIndex);
            }
            return textEditor;
        }

        private void CommitEdit(ModTextBox box)
        {
            var caret = textEditor.CaretIndex;
            box.Text = textEditor.Text;
            box.CaretIndex = Math.Min(box.Text.Length, caret);
        }

        private void PressTextBox(ModTextBox box, int x, bool extendSelection)
        {
            focusedTextBox = box;
            selectingTextBox = box;
            EditorFor(box).MoveCaret(CaretIndexAt(box, x), extendSelection);
            CommitEdit(box);
        }

        private void DragTextSelection(int x)
        {
            EditorFor(selectingTextBox).MoveCaret(CaretIndexAt(selectingTextBox, x), extendSelection: true);
            CommitEdit(selectingTextBox);
        }

        private int CaretIndexAt(ModTextBox box, int x)
        {
            var font = activeFontResolver?.Invoke(ModAcTheme.DefaultFontId);
            if (font == null)
                return box.Text.Length;

            var left = box.ComputedBounds.X + TextBoxInset;
            var previous = 0;
            for (var i = 1; i <= box.Text.Length; i++)
            {
                var width = font.Measure(box.Text.Substring(0, i), int.MaxValue, oneLine: true).Width;
                if (x < left + (previous + width) / 2)
                    return i - 1;
                previous = width;
            }
            return box.Text.Length;
        }

        public bool HandleChar(char c)
        {
            if (!HasTextInputFocus || focusedTextBox.ReadOnly)
                return false;

            if (!char.IsControl(c))
            {
                EditorFor(focusedTextBox).InsertChar(c);
                CommitEdit(focusedTextBox);
            }
            return true;
        }

        private void HandleTextBoxKey(ModTextBox box, string keyName, ModKeyModifiers mods)
        {
            var shift = (mods & ModKeyModifiers.Shift) != 0;
            // not with AltGr, which arrives as Ctrl+Alt and types a character
            var ctrl = (mods & ModKeyModifiers.Control) != 0 && (mods & ModKeyModifiers.Alt) == 0;
            var editor = EditorFor(box);
            var editable = !box.ReadOnly;

            switch (keyName)
            {
                case "Enter":
                    box.RaiseSubmitted();
                    return;
                case "A" when ctrl:
                    editor.SelectAll();
                    break;
                case "X" when ctrl:
                case "Delete" when shift:
                    Copy(editable ? editor.CutSelection() : editor.SelectedText);
                    break;
                case "C" when ctrl:
                case "Insert" when ctrl:
                    Copy(editor.SelectedText);
                    break;
                case "V" when ctrl && editable:
                case "Insert" when shift && editable:
                    editor.InsertText(ClipboardGetter?.Invoke());
                    break;
                case "Backspace" when editable:
                    editor.Backspace();
                    break;
                case "Delete" when editable:
                    editor.Delete();
                    break;
                case "Left" when ctrl:
                    editor.MoveWordLeft(shift);
                    break;
                case "Left":
                    editor.MoveLeft(shift);
                    break;
                case "Right" when ctrl:
                    editor.MoveWordRight(shift);
                    break;
                case "Right":
                    editor.MoveRight(shift);
                    break;
                case "Home":
                    editor.MoveCaret(0, shift);
                    break;
                case "End":
                    editor.MoveCaret(editor.Length, shift);
                    break;
                default:
                    return;
            }
            CommitEdit(box);

            void Copy(string text)
            {
                if (!string.IsNullOrEmpty(text))
                    ClipboardSetter?.Invoke(text);
            }
        }
    }
}
