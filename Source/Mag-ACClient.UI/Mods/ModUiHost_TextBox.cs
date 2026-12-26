using System;

using Mag_ACClient.Mods;
using Mag_ACClient.Mods.UI;

namespace Mag_ACClient.UI
{
    public sealed partial class ModUiHost
    {
        private readonly TextEditor textEditor = new TextEditor();
        private ModTextBox editedBox;
        private ModTextBox selectingTextBox;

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

        private void PressTextBox(ModView view, ModTextBox box, int x, int y, bool extendSelection)
        {
            var index = view.Element.GetTextIndexAt(x, y);
            // an empty box draws its placeholder
            if (string.IsNullOrEmpty(box.Text))
                index = 0;
            focusedTextBox = box;
            selectingTextBox = box;
            EditorFor(box).MoveCaret(index, extendSelection);
            CommitEdit(box);
        }

        private void DragTextSelection(int x, int y)
        {
            if (!views.TryGetValue(selectingTextBox, out var view))
                return;
            EditorFor(selectingTextBox).MoveCaret(view.Element.GetTextIndexAt(x, y), extendSelection: true);
            CommitEdit(selectingTextBox);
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
