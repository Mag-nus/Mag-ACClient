using System;
using System.Collections.Generic;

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
            dialogs.Add(new HudConfirmationRequest(type, contextId, string.IsNullOrWhiteSpace(text) ? "Confirm action?" : text.Trim(), Modal: modal));
        }

        public void ShowLocalConfirmation(string text, Action<bool> callback, double? autoCancelSeconds = null, bool modal = false, uint queue = DialogQueueDefault)
        {
            dialogs.Add(new HudConfirmationRequest(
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
            dialogs.Add(new HudConfirmationRequest(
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

        private const int MaxScreenNotices = 4;
        private readonly List<HudScreenNotice> screenNotices = new List<HudScreenNotice>();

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
                0x23000001u,
                0x0EB1C41Du,
                "This will exit your character from the game world.\n\nAre you sure?");
            ShowLogoutConfirmation(prompt, () => LeaveWorldRequested?.Invoke());
        }

        private void RequestQuitWithConfirmation()
        {
            var prompt = UiElement.ResolveStringTableText(
                0x23000001u,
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

        public void AddScreenNotice(string text, UiColor? color = null, double durationSeconds = 5.0)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            var trimmed = text.Trim();
            var dur = Math.Max(0.5, durationSeconds);
            // retail: gmSpewBoxUI::Update puts the newest on top in place of an equal one, whose time so starts again, and drops the oldest.
            if (screenNotices.Count > 0 && string.Equals(screenNotices[0].Text, trimmed, StringComparison.Ordinal))
                screenNotices.RemoveAt(0);

            screenNotices.Insert(0, new HudScreenNotice
            {
                Text = trimmed,
                Color = color ?? new UiColor(255, 255, 0, 255),
                RemainingSeconds = dur,
                TotalSeconds = dur
            });
            // The layout's line count (dat property 0x10000028).
            while (screenNotices.Count > MaxScreenNotices)
                screenNotices.RemoveAt(screenNotices.Count - 1);
        }

        private void DrawScreenNotices(UiDrawList list, UiFont font, UiRect fullClip)
        {
            if (screenNotices.Count == 0 || font == null)
                return;

            // Retail gmSpewBoxUI draws centered floating yellow text with drop shadow and no background box.
            var y = 74;
            for (var i = 0; i < screenNotices.Count; i++)
            {
                var n = screenNotices[i];
                var maxW = Math.Max(120, viewportWidth - 40);
                var (measuredW, measuredH) = font.Measure(n.Text, maxW, oneLine: true);
                var textW = Math.Min(maxW, Math.Max(120, measuredW + 16));
                var lineH = Math.Max(font.LineHeight, measuredH);
                var x = (viewportWidth - textW) / 2;
                var rect = new UiRect(x, y, textW, lineH + 2);
                font.EmitText(list, n.Text, rect.X, rect.Y, rect.Width, n.Color, UiColor.Black, fullClip, horizontalJustification: 1, oneLine: true);
                y += rect.Height + 2;
            }
        }

        private string ResolveDynamicTooltip(int x, int y)
        {
            if (Keyboard.IsOpen)
                return ResolveKeybindTooltip(x, y);

            if (ResolveOptionTooltip(x, y) is string optionHelp)
                return optionHelp;

            foreach (var (slot, fallbackRect, spellId, _) in visibleSpellbarSlots)
                if (HitSlotOrRect(slot, fallbackRect, x, y, out _) && spellbookById.TryGetValue(spellId & 0xFFFFu, out var sb))
                    return $"{sb.Name}\nDouble-click to cast this spell";

            foreach (var (rect, spellId, isBeneficial) in visibleEffectRows)
                if (rect.Contains(x, y))
                {
                    var list = isBeneficial ? beneficialEnchantments : harmfulEnchantments;
                    var eff = list.Find(e => e.SpellId == spellId);
                    if (eff != null)
                    {
                        var dur = SpellFormulaResolver.FormatEnchantmentDuration(eff.RemainingSeconds, ShowSpellDurations);
                        return string.IsNullOrEmpty(dur) ? eff.Name : $"{eff.Name} ({dur})";
                    }
                }

            foreach (var (rect, attrIdx) in visibleCharAttrRows)
                if (rect.Contains(x, y) && attrIdx >= 0 && attrIdx < CharacterSheet.Attributes.Count)
                {
                    var attr = CharacterSheet.Attributes[attrIdx];
                    return string.IsNullOrEmpty(attr.Description) ? attr.Name : attr.Description;
                }

            foreach (var (rect, skillId) in visibleCharSkillRows)
                if (rect.Contains(x, y))
                {
                    var skIdx = CharacterSheet.Skills.FindIndex(s => s.SkillId == skillId);
                    if (skIdx >= 0)
                    {
                        var sk = CharacterSheet.Skills[skIdx];
                        if (string.IsNullOrEmpty(sk.FormulaText))
                            return sk.Description;
                        return string.IsNullOrEmpty(sk.Description) ? sk.FormulaText : $"{sk.FormulaText}\n{sk.Description}";
                    }
                }

            if (IsPaperdollViewportActive && PaperdollViewportRect.Contains(x, y) && (!TryFindItemSlotAt(x, y, out var pdTipSlot) || pdTipSlot.IsDropOnlyMask)
                && TryPickPaperdollModelItem(x, y, out var paperdollTipItem, out _))
                return FormatItemTooltip(paperdollTipItem);

            if (TryFindRadarBlipAt(x, y, out _, out var blipName) && !string.IsNullOrEmpty(blipName))
                return blipName;

            if (ShowPanelsDock && ActiveTab == HudPanelTab.Map && mapImageEl != null && mapImageEl.Visible && mapImageEl.Bounds.Contains(x, y))
            {
                var town = HudMapState.FindTownAt(x - mapImageEl.Bounds.X, y - mapImageEl.Bounds.Y);
                if (!string.IsNullOrEmpty(town))
                    return town;
            }

            return null;
        }
    }
}
