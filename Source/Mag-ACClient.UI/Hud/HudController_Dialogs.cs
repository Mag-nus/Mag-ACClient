using System;
using System.Collections.Generic;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        // retail: DialogFactory::MakeDialog. A queue shows one dialog at a time; dialogs in queue 1 never wait.
        public const uint DialogQueueNone = 1u;
        public const uint DialogQueueDefault = 2u;
        public const uint DialogQueueKeymap = 0x10000001u;

        private sealed class HudDialog
        {
            public HudConfirmationRequest Request { get; init; }
            public string Choice { get; set; }
            public RetailDialogHost Host { get; init; }
            public double RemainingSeconds { get; set; }
            public int DisplaySeconds { get; set; }
        }

        private readonly bool loadRetailLayouts;
        private readonly List<HudDialog> openDialogs = new List<HudDialog>();
        private readonly List<HudConfirmationRequest> waitingDialogs = new List<HudConfirmationRequest>();
        private HudDialog pressedDialog;
        private bool logoutDialogOpen;

        private HudDialog TopDialog => openDialogs.Count > 0 ? openDialogs[^1] : null;
        public bool HasActiveConfirmation => openDialogs.Count > 0;
        public string ActiveConfirmationText => TopDialog?.Request.Text;
        private RetailDialogHost ActiveTextPrompt => TopDialog?.Request.IsTextPrompt == true ? TopDialog.Host : null;

        public void ShowPopupNotice(string text, bool modal = false, uint queue = DialogQueueNone)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            AddDialog(new HudConfirmationRequest(ConfirmationType.Undefined, 0, text.Trim(), IsLocal: true, IsMessageOnly: true, Modal: modal, Queue: queue));
        }

        public void ShowConfirmation(ConfirmationType type, uint contextId, string text)
        {
            // retail: gmGamePlayUI::MakeGameplayConfirmationDialog blocks clicks, the fellowship and allegiance requests don't
            var modal = type != ConfirmationType.Fellowship && type != ConfirmationType.SwearAllegiance;
            AddDialog(new HudConfirmationRequest(type, contextId, string.IsNullOrWhiteSpace(text) ? "Confirm action?" : text.Trim(), Modal: modal));
        }

        public void ShowLocalConfirmation(string text, Action<bool> callback, double? autoCancelSeconds = null, bool modal = false, uint queue = DialogQueueDefault)
        {
            AddDialog(new HudConfirmationRequest(
                ConfirmationType.Undefined,
                0,
                string.IsNullOrWhiteSpace(text) ? "Confirm action?" : text.Trim(),
                IsLocal: true,
                LocalCallback: callback,
                AutoCancelSeconds: autoCancelSeconds,
                Modal: modal,
                Queue: queue));
        }

        public void ShowLocalTextPrompt(string text, string initialInput, Action<string> onAccept)
        {
            AddDialog(new HudConfirmationRequest(
                ConfirmationType.Undefined,
                0,
                string.IsNullOrWhiteSpace(text) ? "Enter value:" : text.Trim(),
                IsLocal: true,
                IsTextPrompt: true,
                InitialInput: initialInput ?? string.Empty,
                TextPromptCallback: onAccept,
                Modal: true,
                Queue: DialogQueueKeymap));
        }

        // A box without buttons, which stays until CloseWaitDialog.
        private void ShowWaitDialog(string text, uint queue) =>
            AddDialog(new HudConfirmationRequest(ConfirmationType.Undefined, 0, text, IsLocal: true, Modal: true, Queue: queue, IsWait: true));

        private void CloseWaitDialog()
        {
            waitingDialogs.RemoveAll(r => r.IsWait);
            var dialog = openDialogs.Find(d => d.Request.IsWait);
            if (dialog != null)
                CloseDialog(dialog);
        }

        // retail: gmKeyboardUI::MakeLoadKeymapDialog, a message with a pick list
        private void ShowLocalChoice(string text, IReadOnlyList<string> choices, string initialChoice, Action<string> onAccept, uint queue) =>
            AddDialog(new HudConfirmationRequest(ConfirmationType.Undefined, 0, text, IsLocal: true, Modal: true, Queue: queue,
                Choices: choices, ChoiceCallback: onAccept, InitialChoice: initialChoice));

        private void SetDialogChoice(HudDialog dialog, string choice)
        {
            dialog.Choice = choice;
            if (dialog.Host.Menu != null)
                dialog.Host.Menu.Text = choice;
        }

        private void OpenDialogMenu(HudDialog dialog)
        {
            var choices = dialog.Request.Choices;
            var entries = new List<DropdownEntry>(choices.Count);
            for (var i = 0; i < choices.Count; i++)
                entries.Add(new DropdownEntry(choices[i], string.Empty, i, choices[i] == dialog.Choice));
            OpenDropdown(new ActiveDropdownState
            {
                Anchor = dialog.Host.Menu,
                Entries = entries,
                AboveDialogs = true,
                OnSelected = i => SetDialogChoice(dialog, choices[i])
            });
        }

        public void CancelConfirmation(ConfirmationType type, uint contextId)
        {
            bool Matches(HudConfirmationRequest request) =>
                !request.IsLocal && request.Type == type && (contextId == 0 || request.ContextId == contextId);

            waitingDialogs.RemoveAll(Matches);
            foreach (var dialog in openDialogs.FindAll(d => Matches(d.Request)))
                CloseDialog(dialog);
        }

        public void RespondToConfirmation(bool accepted, string enteredText = null)
        {
            if (TopDialog != null)
                RespondToDialog(TopDialog, accepted, enteredText ?? TopDialog.Host.Input.Text);
        }

        private void RespondToDialog(HudDialog dialog, bool accepted, string text = null)
        {
            CloseDialog(dialog);
            var request = dialog.Request;
            if (request.IsTextPrompt)
            {
                if (accepted)
                    request.TextPromptCallback?.Invoke(text);
            }
            else if (request.Choices != null)
            {
                if (accepted && dialog.Choice != null)
                    request.ChoiceCallback?.Invoke(dialog.Choice);
            }
            else if (request.IsLocal)
                request.LocalCallback?.Invoke(accepted);
            else
                ConfirmationResponded?.Invoke(request.Type, request.ContextId, accepted);
        }

        private void AddDialog(HudConfirmationRequest request)
        {
            if (request.Queue != DialogQueueNone && openDialogs.Exists(d => d.Request.Queue == request.Queue))
                waitingDialogs.Add(request);
            else
                OpenDialog(request);
        }

        private void OpenDialog(HudConfirmationRequest request)
        {
            var dialog = new HudDialog
            {
                Request = request,
                Host = new RetailDialogHost(loadRetailLayouts) { UiSoundTriggered = (a, b) => UiSoundTriggered?.Invoke(a, b) }
            };
            openDialogs.Add(dialog);

            if (request.IsTextPrompt)
                dialog.Host.ShowTextPrompt("Input", request.Text, request.InitialInput, text => RespondToDialog(dialog, true, text), () => RespondToDialog(dialog, false));
            else if (request.IsWait)
                dialog.Host.ShowWait(request.Text);
            else if (request.Choices != null)
            {
                dialog.Host.ShowConfirmMenu("Confirmation", request.Text, () => RespondToDialog(dialog, true), () => RespondToDialog(dialog, false));
                SetDialogChoice(dialog, request.InitialChoice ?? (request.Choices.Count > 0 ? request.Choices[0] : null));
                dialog.Host.MenuPressed = () => OpenDialogMenu(dialog);
            }
            else if (request.IsMessageOnly)
                dialog.Host.ShowMessage("Notice", request.Text, () => RespondToDialog(dialog, true));
            else
            {
                var text = request.Text;
                if (request.AutoCancelSeconds.HasValue)
                {
                    dialog.RemainingSeconds = Math.Max(1.0, request.AutoCancelSeconds.Value);
                    dialog.DisplaySeconds = (int)Math.Ceiling(dialog.RemainingSeconds);
                    text = FormatTimedConfirmation(text, dialog.DisplaySeconds);
                }
                dialog.Host.ShowConfirm("Confirmation", text, () => RespondToDialog(dialog, true), () => RespondToDialog(dialog, false));
            }
        }

        private void CloseDialog(HudDialog dialog)
        {
            if (!openDialogs.Remove(dialog))
                return;

            if (pressedDialog == dialog)
                pressedDialog = null;
            if (dialog.Request.Choices != null && activeDropdown?.AboveDialogs == true)
                CloseDropdown();
            var next = waitingDialogs.FindIndex(r => r.Queue == dialog.Request.Queue);
            if (next < 0)
                return;

            var request = waitingDialogs[next];
            waitingDialogs.RemoveAt(next);
            OpenDialog(request);
        }

        /// <summary>
        /// The dialog that takes a click at this point: the topmost one there, or a modal one anywhere.
        /// </summary>
        private HudDialog FindDialogAt(int x, int y) => openDialogs.FindLast(d => d.Request.Modal || d.Host.Contains(x, y));

        private void UpdateDialogs(double dt)
        {
            foreach (var dialog in openDialogs)
            {
                if (!dialog.Request.AutoCancelSeconds.HasValue)
                    continue;

                dialog.RemainingSeconds -= dt;
                if (dialog.RemainingSeconds <= 0.0)
                {
                    // This changes the list; any other dialog is updated in the next frame.
                    RespondToDialog(dialog, false);
                    return;
                }

                var seconds = (int)Math.Ceiling(dialog.RemainingSeconds);
                if (seconds != dialog.DisplaySeconds)
                {
                    dialog.DisplaySeconds = seconds;
                    dialog.Host.UpdateMessage(FormatTimedConfirmation(dialog.Request.Text, seconds));
                }
            }
        }

        private static string FormatTimedConfirmation(string baseText, int secondsRemaining) =>
            $"{baseText}\n\nReverting in {Math.Max(0, secondsRemaining)} seconds...";
    }
}
