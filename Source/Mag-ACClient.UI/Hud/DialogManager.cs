using System;
using System.Collections.Generic;

using ACE.Entity.Enum;

namespace Mag_ACClient.UI
{
    internal sealed class HudDialog
    {
        public HudConfirmationRequest Request { get; init; }
        public string Choice { get; set; }
        public RetailDialogHost Host { get; init; }
        public double RemainingSeconds { get; set; }
        public int DisplaySeconds { get; set; }

        public void SetChoice(string choice)
        {
            Choice = choice;
            if (Host.Menu != null)
                Host.Menu.Text = choice;
        }
    }

    // retail: DialogFactory::MakeDialog. A queue shows one dialog at a time; dialogs in queue 1 never wait.
    internal sealed class DialogManager
    {
        private readonly bool loadRetailLayouts;
        private readonly List<HudDialog> open = new List<HudDialog>();
        private readonly List<HudConfirmationRequest> waiting = new List<HudConfirmationRequest>();

        public DialogManager(bool loadRetailLayouts)
        {
            this.loadRetailLayouts = loadRetailLayouts;
        }

        public Action<uint, uint> SoundTriggered { get; init; }
        public Action<ConfirmationType, uint, bool> Responded { get; init; }
        public Action<HudDialog> MenuPressed { get; init; }
        public Action ChoiceDialogClosed { get; init; }

        public IReadOnlyList<HudDialog> Open => open;
        public HudDialog Top => open.Count > 0 ? open[^1] : null;

        /// <summary>
        /// The dialog that has the mouse button down.
        /// </summary>
        public HudDialog Pressed { get; set; }

        /// <summary>
        /// The dialog that takes a click at this point: the topmost one there, or a modal one anywhere.
        /// </summary>
        public HudDialog FindAt(int x, int y) => open.FindLast(d => d.Request.Modal || d.Host.Contains(x, y));

        public HudDialog FindInQueue(uint queue) => open.FindLast(d => d.Request.Queue == queue);

        public bool IsAsking(Action<bool> callback) =>
            open.Exists(d => d.Request.LocalCallback == callback) || waiting.Exists(r => r.LocalCallback == callback);

        public void Add(HudConfirmationRequest request)
        {
            if (request.Queue != HudController.DialogQueueNone && open.Exists(d => d.Request.Queue == request.Queue))
                waiting.Add(request);
            else
                OpenDialog(request);
        }

        public void CloseWait()
        {
            waiting.RemoveAll(r => r.IsWait);
            var dialog = open.Find(d => d.Request.IsWait);
            if (dialog != null)
                Close(dialog);
        }

        public void Cancel(ConfirmationType type, uint contextId)
        {
            bool Matches(HudConfirmationRequest request) =>
                !request.IsLocal && request.Type == type && (contextId == 0 || request.ContextId == contextId);

            waiting.RemoveAll(Matches);
            foreach (var dialog in open.FindAll(d => Matches(d.Request)))
                Close(dialog);
        }

        public void Respond(HudDialog dialog, bool accepted, string text = null)
        {
            Close(dialog);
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
                Responded?.Invoke(request.Type, request.ContextId, accepted);
        }

        public void Update(double dt)
        {
            foreach (var dialog in open)
            {
                if (!dialog.Request.AutoCancelSeconds.HasValue)
                    continue;

                dialog.RemainingSeconds -= dt;
                if (dialog.RemainingSeconds <= 0.0)
                {
                    // This changes the list; any other dialog is updated in the next frame.
                    Respond(dialog, false);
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

        private void OpenDialog(HudConfirmationRequest request)
        {
            var dialog = new HudDialog
            {
                Request = request,
                Host = new RetailDialogHost(loadRetailLayouts) { UiSoundTriggered = SoundTriggered }
            };
            open.Add(dialog);

            if (request.IsTextPrompt)
                dialog.Host.ShowTextPrompt("Input", request.Text, request.InitialInput, text => Respond(dialog, true, text), () => Respond(dialog, false));
            else if (request.IsWait)
                dialog.Host.ShowWait(request.Text);
            else if (request.Choices != null)
            {
                dialog.Host.ShowConfirmMenu("Confirmation", request.Text, () => Respond(dialog, true), () => Respond(dialog, false));
                dialog.SetChoice(request.InitialChoice ?? (request.Choices.Count > 0 ? request.Choices[0] : null));
                dialog.Host.MenuPressed = () => MenuPressed?.Invoke(dialog);
            }
            else if (request.IsMessageOnly)
                dialog.Host.ShowMessage("Notice", request.Text, () => Respond(dialog, true));
            else
            {
                var text = request.Text;
                if (request.AutoCancelSeconds.HasValue)
                {
                    dialog.RemainingSeconds = Math.Max(1.0, request.AutoCancelSeconds.Value);
                    dialog.DisplaySeconds = (int)Math.Ceiling(dialog.RemainingSeconds);
                    text = FormatTimedConfirmation(text, dialog.DisplaySeconds);
                }
                dialog.Host.ShowConfirm("Confirmation", text, () => Respond(dialog, true), () => Respond(dialog, false));
            }
        }

        private void Close(HudDialog dialog)
        {
            if (!open.Remove(dialog))
                return;

            if (Pressed == dialog)
                Pressed = null;
            if (dialog.Request.Choices != null)
                ChoiceDialogClosed?.Invoke();
            var next = waiting.FindIndex(r => r.Queue == dialog.Request.Queue);
            if (next < 0)
                return;

            var request = waiting[next];
            waiting.RemoveAt(next);
            OpenDialog(request);
        }

        private static string FormatTimedConfirmation(string baseText, int secondsRemaining) =>
            $"{baseText}\n\nReverting in {Math.Max(0, secondsRemaining)} seconds...";
    }
}
