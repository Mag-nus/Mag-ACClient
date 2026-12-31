using System;
using System.Collections.Generic;
using System.Linq;

using ACE.Entity.Enum;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        public const uint DialogQueueNone = 1u;
        public const uint DialogQueueDefault = 2u;
        public const uint DialogQueueKeymap = 0x10000001u;

        private readonly DialogManager dialogs;
        private bool logoutDialogOpen;

        public bool HasActiveConfirmation => dialogs.Top != null;
        public string ActiveConfirmationText => dialogs.Top?.Request.Text;
        public IEnumerable<HudConfirmationRequest> OpenDialogs => dialogs.Open.Select(d => d.Request);
        internal IReadOnlyList<HudDialog> DialogWindows => dialogs.Open;
        private RetailDialogHost ActiveTextPrompt => dialogs.Top?.Request.IsTextPrompt == true ? dialogs.Top.Host : null;

        private DialogManager CreateDialogManager(bool loadRetailLayouts) => new DialogManager(loadRetailLayouts)
        {
            SoundTriggered = (a, b) => UiSoundTriggered?.Invoke(a, b),
            Responded = (type, contextId, accepted) => ConfirmationResponded?.Invoke(type, contextId, accepted),
            MenuPressed = OpenDialogMenu,
            ChoiceDialogClosed = () =>
            {
                if (activeDropdown?.AboveDialogs == true)
                    CloseDropdown();
            }
        };

        public void ShowPopupNotice(string text, bool modal = false, uint queue = DialogQueueNone)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            dialogs.Add(new HudConfirmationRequest(ConfirmationType.Undefined, 0, text.Trim(), IsLocal: true, IsMessageOnly: true, Modal: modal, Queue: queue));
        }

        public void ShowConfirmation(ConfirmationType type, uint contextId, string text)
        {
            // retail: gmGamePlayUI::MakeGameplayConfirmationDialog blocks clicks, the fellowship and allegiance requests don't
            var modal = type != ConfirmationType.Fellowship && type != ConfirmationType.SwearAllegiance;
            dialogs.Add(new HudConfirmationRequest(type, contextId, text?.Trim() ?? string.Empty, Modal: modal));
        }

        public void ShowLocalConfirmation(string text, Action<bool> callback, double? autoCancelSeconds = null, bool modal = false, uint queue = DialogQueueDefault, Func<int, string> timedText = null)
        {
            dialogs.Add(new HudConfirmationRequest(
                ConfirmationType.Undefined,
                0,
                text?.Trim() ?? string.Empty,
                IsLocal: true,
                LocalCallback: callback,
                AutoCancelSeconds: autoCancelSeconds,
                Modal: modal,
                Queue: queue,
                TimedText: timedText));
        }

        public void ShowLocalTextPrompt(string text, string initialInput, Action<string> onAccept)
        {
            dialogs.Add(new HudConfirmationRequest(
                ConfirmationType.Undefined,
                0,
                text?.Trim() ?? string.Empty,
                IsLocal: true,
                IsTextPrompt: true,
                InitialInput: initialInput ?? string.Empty,
                TextPromptCallback: onAccept,
                Modal: true,
                Queue: DialogQueueKeymap));
        }

        // A box without buttons, which stays until DialogManager.CloseWait.
        private void ShowWaitDialog(string text, uint queue) =>
            dialogs.Add(new HudConfirmationRequest(ConfirmationType.Undefined, 0, text, IsLocal: true, Modal: true, Queue: queue, IsWait: true));

        // retail: gmKeyboardUI::MakeLoadKeymapDialog, a message with a pick list
        private void ShowLocalChoice(string text, IReadOnlyList<string> choices, string initialChoice, Action<string> onAccept, uint queue) =>
            dialogs.Add(new HudConfirmationRequest(ConfirmationType.Undefined, 0, text, IsLocal: true, Modal: true, Queue: queue,
                Choices: choices, ChoiceCallback: onAccept, InitialChoice: initialChoice));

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
                OnSelected = i => dialog.SetChoice(choices[i])
            });
        }

        public void CancelConfirmation(ConfirmationType type, uint contextId) => dialogs.Cancel(type, contextId);

        public void RespondToConfirmation(bool accepted, string enteredText = null)
        {
            if (dialogs.Top is { } top)
                dialogs.Respond(top, accepted, enteredText ?? top.Host.Input.Text);
        }

        // the stock layout's values, for a HUD without one
        private const int StockScreenNoticeLines = 4;
        private const double StockScreenNoticeSeconds = 5.0;
        private const uint ScreenNoticeExpiredMessage = 0x10000003u;
        private UiElement screenNoticeList;
        private readonly List<HudScreenNotice> screenNotices = new List<HudScreenNotice>();
        private const int MaxNoticeHistory = 50;
        private readonly Queue<string> noticeHistory = new Queue<string>();
        // Notices that have faded too, oldest first, for automation to read.
        public IReadOnlyCollection<string> NoticeHistory => noticeHistory;

        public float DefaultTooltipDelay { get; set; } = 0.25f;
        public string WorldHoverTooltip { get; set; }
        public IReadOnlyList<HudScreenNotice> ScreenNotices => screenNotices;

        private readonly RetailTooltip tooltip = new RetailTooltip();
        public Action<ConfirmationType, uint, bool> ConfirmationResponded { get; set; }

        public Action LeaveWorldRequested { get; set; }
        public Action QuitGameRequested { get; set; }

        private void RequestLogoffWithConfirmation()
        {
            var prompt = UiElement.ResolveStringTableText(
                DatIds.UiStrings,
                0x0EB1C41Du,
                "This will exit your character from the game world.\n\nAre you sure?");
            ShowLogoutConfirmation(prompt, () => LeaveWorldRequested?.Invoke());
        }

        private void RequestQuitWithConfirmation()
        {
            var prompt = UiElement.ResolveStringTableText(
                DatIds.UiStrings,
                0x09CF778Du,
                "This will exit your character from the game world and close the application.\n\nAre you sure?");
            ShowLogoutConfirmation(prompt, () => QuitGameRequested?.Invoke());
        }

        // retail: gmGamePlayUI::MakeLogoutConfirmationDialog asks only once at a time, for leaving the world and quitting together
        private void ShowLogoutConfirmation(string prompt, Action onAccepted)
        {
            if (logoutDialogOpen)
                return;

            logoutDialogOpen = true;
            ShowLocalConfirmation(prompt, accepted =>
            {
                logoutDialogOpen = false;
                if (accepted)
                    onAccepted();
            }, queue: DialogQueueNone);
        }

        public void AddScreenNotice(string text, UiColor? color = null)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            // retail: gmSpewBoxUI::Update trims the end only
            var trimmed = text.TrimEnd();
            noticeHistory.Enqueue(trimmed);
            if (noticeHistory.Count > MaxNoticeHistory)
                noticeHistory.Dequeue();

            // retail: gmSpewBoxUI::Update puts the newest on top in place of an equal one, whose time so starts again, and drops the oldest.
            if (screenNotices.Count > 0 && string.Equals(screenNotices[0].Text, trimmed, StringComparison.Ordinal))
                RemoveScreenNotice(screenNotices[0]);

            var notice = new HudScreenNotice
            {
                Text = trimmed,
                Color = color ?? new UiColor(255, 255, 0, 255),
                Row = screenNoticeList == null ? null
                    : UiElement.FromLayoutElement(ACE.DatLoader.DatManager.PortalDat?.GetDidByEnum(0x10000012u, 5) ?? 0, 0x1000004Au),
                RemainingSeconds = StockScreenNoticeSeconds
            };
            screenNotices.Insert(0, notice);
            if (notice.Row is { } row)
            {
                // placed by the list rather than by anchors
                row.LeftEdge = row.TopEdge = row.RightEdge = row.BottomEdge = 0;
                row.AuthoredWidth = screenNoticeList.Bounds.Width > 0 ? screenNoticeList.Bounds.Width : screenNoticeList.AuthoredWidth;
                row.Text = notice.Text;
                row.TextColor = notice.Color;
                PassMouseThrough(row);
                // retail: the row's media says when its time is over
                row.MediaMessage = (_, message) =>
                {
                    if (message == ScreenNoticeExpiredMessage)
                        notice.RemainingSeconds = 0.0;
                };
                screenNoticeList.InsertChild(0, row);
            }

            // retail: gmSpewBoxUI::PostInit, the list's line count, 1 when it has none
            var lines = screenNoticeList == null ? StockScreenNoticeLines
                : screenNoticeList.GameIntegers?.GetValueOrDefault(0x10000028u, 1) ?? 1;
            while (screenNotices.Count > lines)
                RemoveScreenNotice(screenNotices[^1]);
        }

        private void RemoveScreenNotice(HudScreenNotice notice)
        {
            screenNotices.Remove(notice);
            if (notice.Row != null)
                screenNoticeList.Children.Remove(notice.Row);
        }

        private void MountScreenNotices()
        {
            screenNoticeList = worldViewEl?.FindById(ScreenNoticeBoxId)?.FindById(0x10000049u);
        }

        // retail: gmSpewBoxUI::Update, a line per notice, as high as its wrapped text
        private void SyncScreenNotices()
        {
            var y = 0;
            foreach (var notice in screenNotices)
            {
                if (notice.Row is not { } row)
                    continue;

                var font = ResolveFontCached(row.FontId);
                row.AuthoredY = y;
                if (font != null)
                    row.AuthoredHeight = font.Measure(row.Text, row.AuthoredWidth - row.MarginLeft - row.MarginRight).Height + row.MarginTop + row.MarginBottom;
                y += row.AuthoredHeight;
            }
        }

        // The owner is the element retail sets the tooltip on, whose box it takes.
        private string ResolveDynamicTooltip(int x, int y, out UiElement owner)
        {
            owner = worldViewEl;
            // the keyboard page's cells carry their own, and nothing under the page has one
            if (Keyboard.IsOpen)
                return null;

            foreach (var (slot, fallbackRect, spellId, _) in visibleSpellbarSlots)
                if (!IsCovered(combPanel, x, y) && HitSlotOrRect(slot, fallbackRect, x, y, out _) && spellbookById.TryGetValue(spellId & 0xFFFFu, out var sb))
                {
                    owner = slot ?? worldViewEl;
                    return $"{sb.Name}\nDouble-click to cast this spell";
                }

            if (!IsCovered(dockPanel, x, y) && TryFindAttributeRowAt(x, y, out var attrIdx))
            {
                var attr = CharacterSheet.Attributes[attrIdx];
                owner = charAttrListEl.Children[attrIdx];
                return string.IsNullOrEmpty(attr.Description) ? attr.Name : attr.Description;
            }

            if (!IsCovered(dockPanel, x, y) && TryFindSkillRowAt(x, y, out var sk) && sk.SkillId != 0)
            {
                owner = charSkillListEl.Children[DockRowAt(HudPanelTab.Paperdoll, charSkillPageEl, charSkillListEl, x, y)];
                if (string.IsNullOrEmpty(sk.FormulaText))
                    return sk.Description;
                return string.IsNullOrEmpty(sk.Description) ? sk.FormulaText : $"{sk.FormulaText}\n{sk.Description}";
            }

            if (TryFindRadarBlipAt(x, y, out _, out var blipName) && !string.IsNullOrEmpty(blipName))
            {
                owner = radarPanel;
                return blipName;
            }

            return null;
        }
    }
}
