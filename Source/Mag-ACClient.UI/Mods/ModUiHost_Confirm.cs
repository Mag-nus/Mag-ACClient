using System;
using System.Collections.Generic;

namespace Mag_ACClient.UI
{
    public sealed partial class ModUiHost
    {
        // the first is on screen
        private readonly List<(string ModId, string Text, Action<bool> Answered)> confirms = new();
        private readonly RetailDialogHost confirm = new RetailDialogHost();

        public void ShowConfirm(string modId, string text, Action<bool> answered)
        {
            confirms.Add((modId, text, answered));
            if (confirms.Count == 1)
                OpenConfirm();
        }

        private void OpenConfirm()
        {
            if (confirms.Count == 0)
            {
                confirm.Dismiss();
                return;
            }

            popup = null;
            focusedTextBox = null;
            pressedElement = null;
            confirm.ShowConfirm(confirms[0].Text?.Trim(), () => Answer(true), () => Answer(false));
        }

        private void Answer(bool accepted)
        {
            var answered = confirms[0].Answered;
            confirms.RemoveAt(0);
            OpenConfirm();
            answered?.Invoke(accepted);
        }

        /// <summary>Drops a mod's questions unanswered, or all of them.</summary>
        public void DropConfirms(string modId = null)
        {
            var shown = confirms.Count > 0 ? confirms[0] : default;
            confirms.RemoveAll(c => modId == null || string.Equals(c.ModId, modId, StringComparison.OrdinalIgnoreCase));
            if (confirms.Count == 0 || confirms[0] != shown)
                OpenConfirm();
        }
    }
}
