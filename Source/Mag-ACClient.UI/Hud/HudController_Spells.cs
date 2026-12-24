using System;
using System.Collections.Generic;
using System.Globalization;

using ACE.Entity.Enum;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        private const int SpellbookRowHeight = 32;

        public void SetSpellbookEntries(IEnumerable<SpellbookEntry> spells)
        {
            var hadPrevious = spellbookById.Count > 0;
            HashSet<uint> previousIds = hadPrevious ? new HashSet<uint>(spellbookById.Keys) : null;
            spellbookEntries.Clear();
            spellbookById.Clear();
            uint newestSpellId = 0;
            if (spells != null)
                foreach (var entry in spells)
                    if (entry != null)
                    {
                        spellbookEntries.Add(entry);
                        var baseId = entry.SpellId & 0xFFFFu;
                        spellbookById[baseId] = entry;
                        if (previousIds != null && !previousIds.Contains(baseId))
                            newestSpellId = entry.SpellId;
                    }

            // retail: gmSpellbookUI selects a newly learned spell only when the filters show it.
            var newestIndex = newestSpellId != 0 ? GetFilteredSpellbookEntries().FindIndex(s => s.SpellId == newestSpellId) : -1;
            if (newestIndex >= 0)
            {
                SelectedSpellbookSpellId = newestSpellId;
                ScrollSpellbookToSelection();
            }
            else if (SelectedSpellbookSpellId != 0 && !spellbookById.ContainsKey(SelectedSpellbookSpellId & 0xFFFFu))
                SelectedSpellbookSpellId = 0;
            ReconcileSpellbarSelection();
        }

        public void SetSpellBars(uint[][] bars)
        {
            for (var i = 0; i < spellBars.Length; i++)
            {
                spellBars[i].Clear();
                if (bars != null && i < bars.Length && bars[i] != null)
                    spellBars[i].AddRange(bars[i]);
            }

            ReconcileSpellbarSelection();
        }

        public IReadOnlyList<uint> GetSpellBar(int tabIndex) =>
            tabIndex >= 0 && tabIndex < spellBars.Length ? spellBars[tabIndex] : Array.Empty<uint>();

        public void SetSpellComponents(IEnumerable<SpellComponentEntry> components)
        {
            spellComponents.Clear();
            if (components != null)
                spellComponents.AddRange(components);
        }

        /// <param name="isEnchanted">Whether a spell is still on the character, in effect or not.</param>
        public void SetActiveEnchantments(IEnumerable<HudEnchantmentEntry> enchantments, Func<uint, bool> isEnchanted = null)
        {
            beneficialEnchantments.Clear();
            harmfulEnchantments.Clear();
            if (enchantments != null)
                foreach (var entry in enchantments)
                {
                    if (entry == null)
                        continue;
                    if (entry.IsBeneficial)
                        beneficialEnchantments.Add(entry);
                    else
                        harmfulEnchantments.Add(entry);
                }

            beneficialEnchantments.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.Ordinal));
            harmfulEnchantments.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.Ordinal));

            // retail: gmEffectsUI keeps the selection while the spell is still on the character, though another now overrides it.
            if (selectedBuffSpellId != 0 && !beneficialEnchantments.Exists(e => e.SpellId == selectedBuffSpellId)
                && !(isEnchanted?.Invoke(selectedBuffSpellId) ?? false))
                selectedBuffSpellId = 0;
            if (selectedDebuffSpellId != 0 && !harmfulEnchantments.Exists(e => e.SpellId == selectedDebuffSpellId)
                && !(isEnchanted?.Invoke(selectedDebuffSpellId) ?? false))
                selectedDebuffSpellId = 0;
        }

        public void SelectSpellBarTab(int tabIndex)
        {
            if (tabIndex < 0 || tabIndex >= spellBars.Length)
                return;

            ActiveSpellBarIndex = tabIndex;
            spellbarScroll.Offset = 0;
            ReconcileSpellbarSelection();
            ScrollSpellBarToSelection();
        }

        // retail: SpellCastSubMenu::SetSelected
        private void SelectSpellBarSpell(uint spellId)
        {
            EndowmentSelected = false;
            SelectedSpellBarSpellId = spellId;
            ScrollSpellBarToSelection();
        }

        private void SelectEndowment()
        {
            EndowmentSelected = true;
            SelectedSpellBarSpellId = 0;
        }

        private void ScrollSpellbookToSelection()
        {
            var filtered = GetFilteredSpellbookEntries();
            var index = filtered.FindIndex(s => (s.SpellId & 0xFFFFu) == (SelectedSpellbookSpellId & 0xFFFFu));
            if (index < 0 || spellbookListEl == null)
                return;

            spellbookScroll.Measure(filtered.Count * SpellbookRowHeight, SpellbookRowHeight, spellbookListEl.Bounds.Height);
            spellbookScroll.Show(index * SpellbookRowHeight, SpellbookRowHeight);
        }

        private void ScrollSpellBarToSelection()
        {
            var drawable = GetDrawableSpellBar(ActiveSpellBarIndex);
            var index = drawable.FindIndex(id => (id & 0xFFFFu) == (SelectedSpellBarSpellId & 0xFFFFu));
            var activeList = spellbarTabLists[ActiveSpellBarIndex];
            if (index < 0 || activeList == null || activeList.Children.Count == 0)
                return;

            activeList.ScrollItemListSlots(spellbarScroll, drawable.Count);
            var slotWidth = activeList.Children[0].AuthoredWidth;
            spellbarScroll.Show(index * slotWidth, slotWidth);
        }

        // retail: SpellCastSubMenu::AddFavorite, a spell already on the bar moves, and the added one is selected.
        private void AddSpellToBar(uint spellId, int barIndex, int insertIndex)
        {
            SpellAddedToBar?.Invoke(spellId, barIndex, insertIndex);

            var bar = spellBars[barIndex];
            bar.RemoveAll(id => (id & 0xFFFFu) == (spellId & 0xFFFFu));
            bar.Insert(insertIndex < 0 ? bar.Count : Math.Min(insertIndex, bar.Count), spellId);
            selectedSpellPerTab[barIndex] = spellId;
            endowmentSelectedPerTab[barIndex] = false;
            if (barIndex == ActiveSpellBarIndex)
                ScrollSpellBarToSelection();
        }

        // retail: SpellCastSubMenu::RemoveSpellFromMenu
        private void RemoveSpellFromBar(uint spellId, int barIndex)
        {
            SpellRemovedFromBar?.Invoke(spellId, barIndex);

            spellBars[barIndex].RemoveAll(id => (id & 0xFFFFu) == (spellId & 0xFFFFu));
            if ((selectedSpellPerTab[barIndex] & 0xFFFFu) == (spellId & 0xFFFFu))
                selectedSpellPerTab[barIndex] = 0;
            ReconcileSpellbarSelection();
        }

        public void SelectFirstSpellBarTab() => SelectSpellBarTab(0);

        public void SelectLastSpellBarTab() => SelectSpellBarTab(spellBars.Length - 1);

        public void SelectFirstSpellBarSelection()
        {
            var drawable = GetDrawableSpellBar(ActiveSpellBarIndex);
            if (CurrentEndowment.HasValue)
                SelectEndowment();
            else
                SelectSpellBarSpell(drawable.Count > 0 ? drawable[0] : 0u);
        }

        public void SelectLastSpellBarSelection()
        {
            var drawable = GetDrawableSpellBar(ActiveSpellBarIndex);
            if (drawable.Count > 0)
                SelectSpellBarSpell(drawable[drawable.Count - 1]);
            else if (CurrentEndowment.HasValue)
                SelectEndowment();
        }

        public void StepSpellBarTab(int delta)
        {
            var next = (ActiveSpellBarIndex + delta) % spellBars.Length;
            if (next < 0)
                next += spellBars.Length;
            SelectSpellBarTab(next);
        }

        public void StepSpellBarSelection(int delta)
        {
            var drawable = GetDrawableSpellBar(ActiveSpellBarIndex);
            var hasEndow = CurrentEndowment.HasValue;
            if (drawable.Count == 0)
            {
                if (hasEndow)
                    SelectEndowment();
                return;
            }

            // Include Endowment as slot -1 before the spellbar rows when a caster endowment is present.
            var total = drawable.Count + (hasEndow ? 1 : 0);
            var cur = EndowmentSelected && hasEndow
                ? 0
                : drawable.FindIndex(id => (id & 0xFFFFu) == (SelectedSpellBarSpellId & 0xFFFFu)) is int found && found >= 0
                    ? found + (hasEndow ? 1 : 0)
                    : -1;
            // With nothing selected both directions go to the first spell.
            var next = cur < 0
                ? (hasEndow ? 1 : 0)
                : (cur + delta + total) % total;

            if (hasEndow && next == 0)
                SelectEndowment();
            else
                SelectSpellBarSpell(drawable[next - (hasEndow ? 1 : 0)]);
        }

        public void CastSelectedSpell()
        {
            if (EndowmentSelected && CurrentEndowment.HasValue)
            {
                EndowmentUseRequested?.Invoke();
                return;
            }

            if (SelectedSpellBarSpellId == 0)
            {
                AddChatMessage("You must select a spell to cast", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return;
            }

            SpellCastRequested?.Invoke(SelectedSpellBarSpellId);
        }

        public void CastSpellBarQuickSlot(int slotIndex)
        {
            var drawable = GetDrawableSpellBar(ActiveSpellBarIndex);
            if (slotIndex < 0 || slotIndex >= drawable.Count)
                return;

            SelectSpellBarSpell(drawable[slotIndex]);
            SpellCastRequested?.Invoke(SelectedSpellBarSpellId);
        }

        private void BindSpellbookFilterButton(UiElement panel, uint elementId, SpellBookFilterOptions bit, string tooltip)
        {
            var btn = panel.FindById(elementId);
            if (btn == null)
                return;

            if (string.IsNullOrEmpty(btn.TooltipText))
                btn.TooltipText = tooltip;
            btn.Clicked = _ =>
            {
                SpellbookFilterMask ^= bit;
                spellbookScroll.Offset = 0;
                SpellbookFilterChanged?.Invoke(SpellbookFilterMask);
            };
            spellbookFilterButtons.Add((btn, bit));
        }

        private void RequestDeleteSelectedSpell()
        {
            if (SelectedSpellbookSpellId == 0 || !spellbookById.TryGetValue(SelectedSpellbookSpellId & 0xFFFFu, out var entry))
                return;

            var spellId = entry.SpellId;
            ShowLocalConfirmation(
                $"Are you sure you want to remove {entry.Name} from your spellbook? You will no longer be able to cast this spell unless you learn it again!",
                accepted =>
                {
                    if (accepted)
                        SpellRemoveRequested?.Invoke(spellId);
                });
        }

        private void HandleEndowmentClick()
        {
            if (!CurrentEndowment.HasValue)
                return;

            var isDouble = hudElapsedSeconds - lastEndowmentClickTime <= InputSettings.DoubleClickSeconds;
            lastEndowmentClickTime = isDouble ? -10.0 : hudElapsedSeconds;
            EndowmentSelected = true;
            if (isDouble)
                EndowmentUseRequested?.Invoke();
        }

        private List<SpellbookEntry> GetFilteredSpellbookEntries()
        {
            var filtered = new List<SpellbookEntry>(spellbookEntries.Count);
            foreach (var spell in spellbookEntries)
            {
                if (SpellbookFilter != MagicSchool.None && spell.School != SpellbookFilter)
                    continue;
                if (!SpellFormulaResolver.AcceptsFilter(SpellbookFilterMask, spell.School, spell.Level))
                    continue;
                filtered.Add(spell);
            }
            return filtered;
        }

        private List<uint> GetDrawableSpellBar(int tabIndex)
        {
            var result = new List<uint>();
            if (tabIndex < 0 || tabIndex >= spellBars.Length)
                return result;

            foreach (var rawId in spellBars[tabIndex])
                if (spellbookById.ContainsKey(rawId & 0xFFFFu))
                    result.Add(rawId);
            return result;
        }

        private void ReconcileSpellbarSelection()
        {
            var drawable = GetDrawableSpellBar(ActiveSpellBarIndex);
            if (EndowmentSelected && !CurrentEndowment.HasValue)
                EndowmentSelected = false;

            if (SelectedSpellBarSpellId != 0 && !drawable.Exists(id => (id & 0xFFFFu) == (SelectedSpellBarSpellId & 0xFFFFu)))
                SelectedSpellBarSpellId = 0;

            // retail: gmSpellcastingUI::UpdateEndowmentIcon takes the endowment when no spell is selected.
            if (SelectedSpellBarSpellId == 0 && CurrentEndowment.HasValue)
                EndowmentSelected = true;
        }

        private static List<uint>[] CreateEmptySpellBars()
        {
            var bars = new List<uint>[8];
            for (var i = 0; i < bars.Length; i++)
                bars[i] = new List<uint>();
            return bars;
        }

        private void SyncSpellcastingElements()
        {
            if (spellcastingPage == null)
                return;

            var showMagic = CurrentCombatMode == CombatMode.Magic;
            spellcastingPage.Visible = showMagic;
            if (!showMagic)
                return;

            for (var i = 0; i < spellbarTabButtons.Length; i++)
            {
                var active = i == ActiveSpellBarIndex;
                SyncButtonSelected(spellbarTabButtons[i], active);
                if (spellbarTabPages[i] != null)
                    spellbarTabPages[i].Visible = active;
                if (spellbarTabScrolls[i] != null)
                    spellbarTabScrolls[i].Visible = active;
            }

            // Populate active spellbar's real UIElement_ItemList child slots (0x10000341) so background grid, spell icons, selection ring, and 1..9 numerals render cleanly.
            var activeList = ActiveSpellBarIndex >= 0 && ActiveSpellBarIndex < spellbarTabLists.Length ? spellbarTabLists[ActiveSpellBarIndex] : null;
            if (activeList != null && activeList.Children.Count > 0)
            {
                var drawable = GetDrawableSpellBar(ActiveSpellBarIndex);
                activeList.ScrollItemListSlots(spellbarScroll, drawable.Count);
                for (var s = 0; s < activeList.Children.Count; s++)
                {
                    var slot = activeList.Children[s];
                    var idx = activeList.ItemListFirstIndex + s;
                    if (idx < drawable.Count)
                    {
                        var spellId = drawable[idx];
                        var entry = spellbookById.GetValueOrDefault(spellId & 0xFFFFu);
                        var isSelected = !EndowmentSelected && (SelectedSpellBarSpellId & 0xFFFFu) == (spellId & 0xFFFFu);
                        var tip = entry == null ? null : $"{entry.Name}\nDouble-click to cast this spell";
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveSpellIcon(spellId, entry?.IconId ?? 0u),
                            selected: isSelected,
                            shortcutNumeral: idx < 9 ? idx + 1 : 0,
                            tooltip: tip);
                        visibleSpellbarSlots.Add((slot, default, spellId, idx));
                    }
                    else
                        UiElement.ResetItemSlotEmpty(slot);
                }
            }

            if (spellcastingEndowmentEl != null)
            {
                var hasEndow = CurrentEndowment.HasValue;
                spellcastingEndowmentEl.Visible = hasEndow;
                if (hasEndow)
                {
                    var endow = CurrentEndowment.Value;
                    if (spellcastingEndowmentUnderlayEl != null)
                        spellcastingEndowmentUnderlayEl.ImageTextureId = ResolveSpellIcon(endow.SpellId, endow.SpellIconId);
                    if (spellcastingEndowmentOverlayEl != null)
                        spellcastingEndowmentOverlayEl.ImageTextureId = ResolveIcon(endow.ItemIcon);
                    if (spellcastingEndowmentSelectedEl != null)
                        spellcastingEndowmentSelectedEl.Visible = EndowmentSelected;
                    spellcastingEndowmentEl.TooltipText = $"{endow.ItemName} ({endow.SpellName})\nDouble-click to cast this spell";
                }
            }

            var hasAnySpell = CurrentEndowment.HasValue;
            if (!hasAnySpell)
                for (var i = 0; i < spellBars.Length; i++)
                    if (GetDrawableSpellBar(i).Count > 0)
                    {
                        hasAnySpell = true;
                        break;
                    }

            string caption = string.Empty;
            string castTip;
            var castEnabled = false;
            var hasTarget = !string.IsNullOrEmpty(TargetName);
            if (EndowmentSelected && CurrentEndowment.HasValue)
            {
                var endow = CurrentEndowment.Value;
                caption = $"{endow.ItemName} ({endow.SpellName})";
                var needsTarget = endow.TargetType != ItemType.None && !endow.IsSelfTargeted;
                if (!needsTarget)
                {
                    castTip = $"USE the {caption}";
                    castEnabled = true;
                }
                else if (!hasTarget)
                    castTip = $"You must select a target for the {caption}";
                else if (!IsSelectedSpellTargetCompatible)
                    castTip = $"You must select an appropriate\ntarget for the {caption}";
                else
                {
                    castTip = $"USE the {caption} on {TargetName}";
                    castEnabled = true;
                }
            }
            else if (SelectedSpellBarSpellId != 0 && spellbookById.TryGetValue(SelectedSpellBarSpellId & 0xFFFFu, out var selSpell))
            {
                caption = selSpell.Name;
                if (!SelectedSpellRequiresTarget)
                {
                    castTip = $"CAST {selSpell.Name}";
                    castEnabled = true;
                }
                else if (!hasTarget)
                    castTip = $"You must select a target for {selSpell.Name}";
                else if (!IsSelectedSpellTargetCompatible)
                    castTip = $"You must select an appropriate target for {selSpell.Name}";
                else
                {
                    castTip = $"CAST {selSpell.Name} on {TargetName}";
                    castEnabled = true;
                }
            }
            else
                castTip = hasAnySpell ? "Select a spell to cast" : "You have no spells ready to cast";

            if (spellcastingCaptionEl != null)
                spellcastingCaptionEl.Text = caption;
            if (spellcastingCastBtn != null)
            {
                if (!ReferenceEquals(pressedElement, spellcastingCastBtn))
                {
                    var state = castEnabled ? UiElement.StateNormal : UiElement.StateDisabled;
                    if (spellcastingCastBtn.HasState(state))
                        spellcastingCastBtn.SetState(state);
                }
                spellcastingCastBtn.TooltipText = castTip;
            }
        }

        private void SyncIndicatorAndSpellbookElements()
        {
            if (linkLampEl != null)
            {
                var silence = SecondsSinceLastServerPacket;
                // Retail gmUIElement_LinkStatusIndicator::UseTime: <=5s Green, <=20s Yellow, <=40s Flashing, >40s Dead.
                uint linkState;
                if (silence > 40.0)
                    linkState = LinkStateDead;
                else if (silence > 20.0)
                    linkState = ((int)(hudElapsedSeconds / 0.75) & 1) == 0 ? LinkStateYellow : LinkStateWarn;
                else if (silence > 5.0)
                    linkState = LinkStateYellow;
                else
                    linkState = LinkStateGood;

                if (linkLampEl.HasState(linkState))
                    linkLampEl.SetState(linkState);
            }

            if (linkStatusTextEl != null)
            {
                // retail: gmLinkStatusUI::Update, which runs every 5 s while the panel shows
                if (ShowPanelsDock && ActiveTab == HudPanelTab.LinkStatus
                    && (lastLinkPingRequestSeconds < 0.0 || hudElapsedSeconds - lastLinkPingRequestSeconds >= (linkPingAnswered ? 5.0 : 120.0)))
                    RequestLinkPingNow();

                const uint StrTable = 0x23000001u;
                var info = UiElement.ResolveStringTableText(StrTable, 0x0D632F7Fu, "The Link Indicator shows the current status of your connection to the game servers.");
                var colors = UiElement.ResolveStringTableText(StrTable, 0x038FABF3u, "\n\nGREEN = your link is good.\nYELLOW = no packets for at least 5 sec.\nRED = no packets for at least 20 sec.");
                var disc = UiElement.ResolveStringTableText(StrTable, 0x05481084u, "\n\nIf approximately forty seconds pass without receiving a packet, you will be disconnected from the server.");
                var lossVal = string.Create(CultureInfo.InvariantCulture, $"{LinkPacketLoss:F2}");
                var pingVal = LinkRoundTripMs.HasValue
                    ? string.Create(CultureInfo.InvariantCulture, $"{LinkRoundTripMs.Value:F0}")
                    : "????";
                var lossLine = UiElement.FormatStringTableText(StrTable, 0x0CADBA93u, lossVal, $"\n\n\nPacket loss for the last 10 sec: {lossVal}%");
                var pingLine = UiElement.FormatStringTableText(StrTable, 0x0D6485F7u, pingVal, $"\n\nRoundtrip Ping time to Server: {pingVal} ms\n(Includes Internet latency)");
                linkStatusTextEl.Text = info + colors + disc + lossLine + pingLine;
            }

            if (buffsLampEl != null)
            {
                var state = beneficialEnchantments.Count > 0 ? UiElement.StateNormal : UiElement.StateDisabled;
                if (buffsLampEl.HasState(state))
                    buffsLampEl.SetState(state);
            }

            if (debuffsLampEl != null)
            {
                var state = harmfulEnchantments.Count > 0 ? UiElement.StateNormal : UiElement.StateDisabled;
                if (debuffsLampEl.HasState(state))
                    debuffsLampEl.SetState(state);
            }

            if (vitaeLampEl != null)
            {
                var hasPenalty = VitaeMultiplier < 1f;
                var state = hasPenalty ? UiElement.StateNormal : UiElement.StateDisabled;
                if (vitaeLampEl.HasState(state))
                    vitaeLampEl.SetState(state);
            }

            if (burdenLampEl != null)
            {
                var state = BurdenPercent >= 200 ? BurdenStateWayOver : BurdenPercent >= 100 ? BurdenStateOver : BurdenStateUnder;
                if (burdenLampEl.HasState(state))
                    burdenLampEl.SetState(state);
            }

            if (miniGameLampEl != null)
            {
                var state = MiniGameActive ? UiElement.StateNormal : UiElement.StateDisabled;
                if (miniGameLampEl.HasState(state))
                    miniGameLampEl.SetState(state);
            }

            if (vitaeTextEl != null)
                vitaeTextEl.Text = VitaePanelText;

            SyncEffectsInfoText(buffsInfoEl, beneficialEnchantments, selectedBuffSpellId);
            SyncEffectsInfoText(debuffsInfoEl, harmfulEnchantments, selectedDebuffSpellId);

            foreach (var (tabKey, tabBtn) in toolbarTabButtons)
                SyncButtonSelected(tabBtn, ShowPanelsDock && ActiveTab == tabKey);

            foreach (var (btn, bit) in spellbookFilterButtons)
                SyncButtonSelected(btn, (SpellbookFilterMask & bit) != 0);

            if (spellbookDeleteBtn != null)
            {
                var state = SelectedSpellbookSpellId != 0 ? UiElement.StateNormal : UiElement.StateDisabled;
                if (spellbookDeleteBtn.HasState(state))
                    spellbookDeleteBtn.SetState(state);
            }

            SyncCharacterPanels();
            SyncSocialPanels();
            SyncRadarOverlay();
            SyncMapPanel();
            SyncQuestPanels();
            SyncOptionsPanels();
            SyncKeyboardModal();
            SyncBarberModal();
        }

        private void HandleSpellClick(HudSpellDragPayload clicked)
        {
            if (clicked.FromSpellbar)
            {
                var isDouble = hudElapsedSeconds - lastSpellbarClickTime <= InputSettings.DoubleClickSeconds && lastSpellbarClickSpellId == clicked.SpellId;
                lastSpellbarClickTime = isDouble ? -10.0 : hudElapsedSeconds;
                lastSpellbarClickSpellId = clicked.SpellId;
                SelectSpellBarSpell(clicked.SpellId);
                if (isDouble)
                    SpellCastRequested?.Invoke(clicked.SpellId);
                return;
            }

            var isBookDouble = hudElapsedSeconds - lastSpellbookClickTime <= InputSettings.DoubleClickSeconds && lastSpellbookClickSpellId == clicked.SpellId;
            lastSpellbookClickTime = isBookDouble ? -10.0 : hudElapsedSeconds;
            lastSpellbookClickSpellId = clicked.SpellId;
            SelectedSpellbookSpellId = clicked.SpellId;
            ScrollSpellbookToSelection();
            // Retail SpellbookPanel double-click adds the spell to the active spellbar tab if not already present there.
            if (isBookDouble && !spellBars[ActiveSpellBarIndex].Exists(id => (id & 0xFFFFu) == (clicked.SpellId & 0xFFFFu)))
                AddSpellToBar(clicked.SpellId, ActiveSpellBarIndex, -1);
        }

        private void ResolveSpellDrop(HudSpellDragPayload payload, int x, int y)
        {
            // 1. retail: the toolbar takes items only.
            if (TryFindItemSlotAt(x, y, out var shortcutHit) && shortcutHit.Source == HudItemDragSource.ToolbarShortcut)
                return;

            // 2. Dropped onto the SpellcastingPanel (<COMB> -> 0x10000061): tab button, spell slot, or background.
            if (combPanel != null && combPanel.Visible && spellcastingPage != null && spellcastingPage.Visible && combPanel.Bounds.Contains(x, y))
            {
                var baseId = payload.SpellId & 0xFFFFu;
                for (var i = 0; i < spellbarTabButtons.Length; i++)
                    if (spellbarTabButtons[i] != null && spellbarTabButtons[i].Visible && spellbarTabButtons[i].Bounds.Contains(x, y))
                    {
                        AddSpellToBar(payload.SpellId, i, -1);
                        return;
                    }

                foreach (var (slot, fallbackRect, _, slotIdx) in visibleSpellbarSlots)
                    if (HitSlotOrRect(slot, fallbackRect, x, y, out _))
                    {
                        var existing = spellBars[ActiveSpellBarIndex].FindIndex(id => (id & 0xFFFFu) == baseId);
                        var insertIdx = existing >= 0 && existing < slotIdx ? slotIdx - 1 : slotIdx;
                        AddSpellToBar(payload.SpellId, ActiveSpellBarIndex, insertIdx);
                        return;
                    }

                var activeList = spellbarTabLists[ActiveSpellBarIndex];
                if ((activeList != null && activeList.Visible && activeList.Bounds.Contains(x, y))
                    || (spellcastingBackgroundEl != null && spellcastingBackgroundEl.Visible && spellcastingBackgroundEl.Bounds.Contains(x, y)))
                {
                    AddSpellToBar(payload.SpellId, ActiveSpellBarIndex, -1);
                    return;
                }
            }

            // Anywhere else: a spell dragged off a bar was taken off it when the drag began.
        }

        private void UpdateLocalComponentDesired(uint wcid, int desired)
        {
            foreach (var comp in spellComponents)
                if (comp.WeenieClassId == wcid)
                {
                    comp.DesiredCount = desired;
                    break;
                }
        }

        private void DrawSpellbookList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            var filtered = GetFilteredSpellbookEntries();
            // Retail 0x21000037:0x10000343 spellbook row template: 280x32 using 0x06001396 (normal) / 0x06001397 (selected), 32x32 icon at (0,0), text at X=42.
            const uint SpellbookRowNormalTexId = 0x06001396u;
            const uint SpellbookRowSelectedTexId = 0x06001397u;
            const int RowH = SpellbookRowHeight;
            SyncScroll(spellbookScroll, spellbookScrollEl, filtered.Count * RowH, RowH, el.Bounds.Height);
            var y = el.Bounds.Y - spellbookScroll.Offset % RowH;
            var listClip = el.Bounds.Intersect(clip);
            var fullUv = new System.Numerics.Vector4(0f, 0f, 1f, 1f);
            for (var i = spellbookScroll.Offset / RowH; i < filtered.Count && y < el.Bounds.Bottom; i++)
            {
                var spell = filtered[i];
                var rowRect = new UiRect(el.Bounds.X, y, Math.Max(0, el.Bounds.Width), RowH);
                var selected = (SelectedSpellbookSpellId & 0xFFFFu) == (spell.SpellId & 0xFFFFu);
                list.AddImage(selected ? SpellbookRowSelectedTexId : SpellbookRowNormalTexId, rowRect, fullUv, UiColor.White, listClip);

                var spellIconId = ResolveSpellIcon(spell.SpellId, spell.IconId);
                if (spellIconId != 0)
                    list.AddImage(spellIconId, new UiRect(rowRect.X, y, 32, 32), fullUv, UiColor.White, listClip);

                var textColor = selected ? new UiColor(255, 240, 175, 255) : UiColor.White;
                var textY = y + Math.Max(0, (RowH - font.LineHeight) / 2);
                font.EmitText(list, spell.Name, rowRect.X + 42, textY, Math.Max(0, rowRect.Width - 46), textColor, UiColor.Black, listClip, oneLine: true);

                var clipped = rowRect.Intersect(listClip);
                if (!clipped.IsEmpty)
                    visibleSpellbookRows.Add((clipped, spell.SpellId));
                y += RowH;
            }
        }

        private void DrawSpellComponentsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            if (font == null)
                return;

            // Flatten into retail's 7 component categories (header + sorted component rows).
            var flat = new List<(bool IsHeader, string Title, SpellComponentEntry Comp)>();
            for (var cat = 0; cat < ComponentCategoryNames.Length; cat++)
            {
                var catItems = spellComponents.FindAll(c => c.Category == (uint)cat);
                if (catItems.Count == 0)
                    continue;

                catItems.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.Ordinal));
                flat.Add((true, ComponentCategoryNames[cat], null));
                foreach (var c in catItems)
                    flat.Add((false, null, c));
            }

            const int RowH = 22;
            SyncScroll(componentScroll, spellComponentScrollEl, flat.Count * RowH, RowH, el.Bounds.Height);
            if (flat.Count == 0)
                return;

            var y = el.Bounds.Y - componentScroll.Offset % RowH;
            for (var i = componentScroll.Offset / RowH; i < flat.Count && y < el.Bounds.Bottom; i++)
            {
                var item = flat[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 4), RowH);
                if (item.IsHeader)
                {
                    list.AddSolid(rowRect, new UiColor(42, 38, 28, 215), clip);
                    font.EmitText(list, item.Title, rowRect.X + 4, y + 3, Math.Max(0, rowRect.Width - 8), new UiColor(245, 222, 145, 255), UiColor.Black, clip, oneLine: true);
                }
                else
                {
                    var comp = item.Comp;
                    var isSelected = (comp.SampleObjectId != 0 && comp.SampleObjectId == selectedItemObjectId)
                        || (SelectedItemWeenieClassId != 0 && comp.WeenieClassId == SelectedItemWeenieClassId);
                    if (isSelected)
                        list.AddSolid(rowRect, new UiColor(72, 62, 34, 210), clip);
                    var iconId = ResolveIcon(comp.Icon);
                    if (iconId != 0)
                        list.AddImage(iconId, new UiRect(rowRect.X + 2, y + 1, 20, 20), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);

                    // Retail gmSpellComponentUI uses an inline numeric keep-count editbox (0x1000046B) without +/- buttons.
                    var desiredRect = new UiRect(rowRect.Right - 42, y + 1, 40, RowH - 2);
                    var ownedX = desiredRect.X - 38;
                    var nameW = Math.Max(20, ownedX - (rowRect.X + 26) - 4);

                    font.EmitText(list, comp.Name, rowRect.X + 26, y + 3, nameW, UiColor.White, UiColor.Black, clip, oneLine: true);
                    var lowStock = comp.DesiredCount > 0 && comp.OwnedCount < comp.DesiredCount;
                    var ownedColor = lowStock ? new UiColor(255, 130, 120, 255) : new UiColor(180, 235, 180, 255);
                    font.EmitText(list, comp.OwnedCount.ToString(), ownedX, y + 3, 34, ownedColor, UiColor.Black, clip, oneLine: true);

                    var editingThis = ComponentKeepFocused && componentKeepWcid == comp.WeenieClassId;
                    var borderColor = editingThis ? new UiColor(220, 196, 108, 255) : new UiColor(110, 98, 70, 200);
                    list.AddSolid(desiredRect, new UiColor(26, 22, 16, editingThis ? (byte)240 : (byte)185), clip);
                    list.AddSolid(new UiRect(desiredRect.X, desiredRect.Y, desiredRect.Width, 1), borderColor, clip);
                    list.AddSolid(new UiRect(desiredRect.X, desiredRect.Bottom - 1, desiredRect.Width, 1), borderColor, clip);
                    list.AddSolid(new UiRect(desiredRect.X, desiredRect.Y, 1, desiredRect.Height), borderColor, clip);
                    list.AddSolid(new UiRect(desiredRect.Right - 1, desiredRect.Y, 1, desiredRect.Height), borderColor, clip);
                    var desiredText = editingThis ? fieldEditor.Text : comp.DesiredCount.ToString();
                    var (selStart, selEnd) = editingThis && fieldEditor.HasSelection ? fieldEditor.SelectionRange : (-1, -1);
                    font.EmitText(
                        list, desiredText, desiredRect.X + 3, y + 3, desiredRect.Width - 6, new UiColor(240, 225, 165, 255), UiColor.Black, clip, oneLine: true,
                        selectionStart: selStart, selectionEnd: selEnd,
                        caretIndex: editingThis ? fieldEditor.CaretIndex : -1, caretVisible: editingThis && IsCaretBlinkedOn);

                    var clippedRow = rowRect.Intersect(clip);
                    if (!clippedRow.IsEmpty)
                        visibleComponentRows.Add((clippedRow, default, desiredRect.Intersect(clip), default, comp.WeenieClassId, comp.DesiredCount, comp.SampleObjectId));
                }
                y += RowH;
            }
        }

        private void DrawSpellbarStrip(int tabIndex, UiElement el, UiDrawList list, UiRect clip)
        {
            if (tabIndex != ActiveSpellBarIndex)
                return;

            var drawable = GetDrawableSpellBar(tabIndex);
            if (drawable.Count == 0)
                return;

            const int SlotSize = 32;
            const int Step = 34;
            var x = el.Bounds.X + 2;
            var y = el.Bounds.Y + Math.Max(0, (el.Bounds.Height - SlotSize) / 2);
            for (var i = 0; i < drawable.Count; i++)
            {
                if (x + SlotSize > el.Bounds.Right)
                    break;

                var spellId = drawable[i];
                var entry = spellbookById.GetValueOrDefault(spellId & 0xFFFFu);
                var dest = new UiRect(x, y, SlotSize, SlotSize);
                var iconId = ResolveSpellIcon(spellId, entry?.IconId ?? 0u);
                if (iconId != 0)
                    list.AddImage(iconId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                else
                    list.AddSolid(dest, new UiColor(48, 42, 74, 220), clip);

                if (!EndowmentSelected && (SelectedSpellBarSpellId & 0xFFFFu) == (spellId & 0xFFFFu))
                    list.AddImage(SelectionBorderTextureId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);

                var clipped = dest.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleSpellbarSlots.Add((null, clipped, spellId, i));
                x += Step;
            }
        }

        private const uint ExamineSpellComponentTemplateId = 0x1000032Eu;
        private const uint ExamineSpellComponentGhostId = 0x10000330u;

        private const uint SpellcastingPageId = 0x10000061u;

        // Retail Spellbook (0x100002AC), SpellComponent (0x10000464), and SpellcastingPanel (0x10000061 -> 0x100000A2) ElementIds.
        private const uint SpellbookListId = 0x10000295u;

        private const uint SpellbookScrollId = 0x10000296u;
        private const uint SpellbookDeleteBtnId = 0x100002A5u;
        private const uint SpellComponentListId = 0x10000464u;
        private const uint SpellComponentScrollId = 0x10000465u;

        private static readonly (uint ElementId, SpellBookFilterOptions Bit, string Tooltip)[] SpellbookSchoolButtons =
        {
            (0x10000298u, SpellBookFilterOptions.Creature, "Creature Enchantment"),
            (0x10000299u, SpellBookFilterOptions.Item, "Item Enchantment"),
            (0x1000029Au, SpellBookFilterOptions.Life, "Life Magic"),
            (0x1000029Bu, SpellBookFilterOptions.War, "War Magic"),
            (0x100005C0u, SpellBookFilterOptions.Void, "Void Magic")
        };

        private static readonly (uint ElementId, SpellBookFilterOptions Bit, string Tooltip)[] SpellbookLevelButtons =
        {
            (0x1000029Cu, SpellBookFilterOptions.Level1, "Level 1 Spells"),
            (0x1000029Du, SpellBookFilterOptions.Level2, "Level 2 Spells"),
            (0x1000029Eu, SpellBookFilterOptions.Level3, "Level 3 Spells"),
            (0x1000029Fu, SpellBookFilterOptions.Level4, "Level 4 Spells"),
            (0x100002A0u, SpellBookFilterOptions.Level5, "Level 5 Spells"),
            (0x100002A1u, SpellBookFilterOptions.Level6, "Level 6 Spells"),
            (0x100002A2u, SpellBookFilterOptions.Level7, "Level 7 Spells"),
            (0x1000054Eu, SpellBookFilterOptions.Level8, "Level 8 Spells")
        };

        private static readonly string[] ComponentCategoryNames =
        {
            "Scarabs", "Herbs", "Gems", "Alchemical", "Talismans", "Tapers", "Peas"
        };

        private const uint SpellcastingBackgroundId = 0x100000A0u;
        private const uint SpellcastingCaptionId = 0x1000048Bu;
        private const uint SpellcastingCastBtnId = 0x100000B2u;
        private const uint SpellcastingEndowmentId = 0x100000B1u;
        private const uint SpellcastingEndowmentUnderlayId = 0x10000452u;
        private const uint SpellcastingEndowmentOverlayId = 0x10000453u;
        private const uint SpellcastingEndowmentSelectedId = 0x10000454u;
        private const uint SpellcastingSubMenuScrollId = 0x100000B5u;
        private const uint SpellcastingSubMenuListId = 0x100000B6u;

        private static readonly uint[] SpellbarTabButtonIds =
        {
            0x100000A3u, 0x100000A4u, 0x100000A5u, 0x100000A6u,
            0x100000A7u, 0x100000A8u, 0x100000A9u, 0x100005C2u
        };

        private static readonly uint[] SpellbarTabPageIds =
        {
            0x100000AAu, 0x100000ABu, 0x100000ACu, 0x100000ADu,
            0x100000AEu, 0x100000AFu, 0x100000B0u, 0x100005C3u
        };

        public const uint SpellbookPageContentId = 0x100002ACu;
        public const uint SpellComponentsPageId = 0x100002ADu;

        private readonly List<SpellbookEntry> spellbookEntries = new List<SpellbookEntry>();
        private readonly Dictionary<uint, SpellbookEntry> spellbookById = new Dictionary<uint, SpellbookEntry>();
        private readonly List<SpellComponentEntry> spellComponents = new List<SpellComponentEntry>();
        private readonly List<uint>[] spellBars = CreateEmptySpellBars();
        private readonly uint[] selectedSpellPerTab = new uint[8];
        private readonly bool[] endowmentSelectedPerTab = new bool[8];
        private readonly List<(UiRect Rect, uint SpellId)> visibleSpellbookRows = new List<(UiRect, uint)>();
        private readonly List<(UiElement Slot, UiRect FallbackRect, uint SpellId, int SlotIndex)> visibleSpellbarSlots = new List<(UiElement, UiRect, uint, int)>();
        private readonly List<(UiRect RowRect, UiRect MinusRect, UiRect DesiredRect, UiRect PlusRect, uint Wcid, int CurrentDesired, uint SampleObjectId)> visibleComponentRows = new List<(UiRect, UiRect, UiRect, UiRect, uint, int, uint)>();
        private readonly List<(UiRect Rect, uint SpellId, bool IsBeneficial)> visibleEffectRows = new List<(UiRect, uint, bool)>();

        private UiElement spellcastingPage;

        private UiElement spellbookPanelEl;
        private UiElement spellbookListEl;
        private UiElement spellbookScrollEl;
        private UiElement spellbookDeleteBtn;
        private readonly List<(UiElement Button, SpellBookFilterOptions Bit)> spellbookFilterButtons = new List<(UiElement, SpellBookFilterOptions)>();
        private UiElement spellComponentListEl;
        private UiElement spellComponentScrollEl;

        private UiElement spellcastingBackgroundEl;
        private UiElement spellcastingCaptionEl;
        private UiElement spellcastingCastBtn;
        private UiElement spellcastingEndowmentEl;
        private UiElement spellcastingEndowmentUnderlayEl;
        private UiElement spellcastingEndowmentOverlayEl;
        private UiElement spellcastingEndowmentSelectedEl;
        private readonly UiElement[] spellbarTabButtons = new UiElement[8];
        private readonly UiElement[] spellbarTabPages = new UiElement[8];
        private readonly UiElement[] spellbarTabLists = new UiElement[8];
        private readonly UiElement[] spellbarTabScrolls = new UiElement[8];

        private double lastLinkPingRequestSeconds = -1000.0;

        private PendingSpellDrag? pendingSpellDrag;
        private HudSpellDragPayload? activeSpellDrag;

        private readonly ScrollState spellbookScroll = new ScrollState();
        private readonly ScrollState componentScroll = new ScrollState();
        private readonly ScrollState spellbarScroll = new ScrollState();
        private HudEndowmentInfo? currentEndowment;
        private double lastSpellbookClickTime = -10.0;
        private uint lastSpellbookClickSpellId;
        private double lastSpellbarClickTime = -10.0;
        private uint lastSpellbarClickSpellId;
        private double lastEndowmentClickTime = -10.0;

        private uint componentKeepWcid;

        private readonly record struct PendingSpellDrag(
            HudSpellDragPayload Payload,
            int StartX,
            int StartY);

        public MagicSchool SpellbookFilter { get; set; } = MagicSchool.None;
        public SpellBookFilterOptions SpellbookFilterMask { get; set; } = (SpellBookFilterOptions)0x3FFFu;
        public uint SelectedSpellbookSpellId { get; set; }
        public int ActiveSpellBarIndex { get; private set; }

        public uint SelectedSpellBarSpellId
        {
            get => selectedSpellPerTab[ActiveSpellBarIndex];
            private set => selectedSpellPerTab[ActiveSpellBarIndex] = value;
        }

        public bool EndowmentSelected
        {
            get => endowmentSelectedPerTab[ActiveSpellBarIndex];
            private set => endowmentSelectedPerTab[ActiveSpellBarIndex] = value;
        }

        public bool SelectedSpellRequiresTarget { get; set; }
        public bool IsSelectedSpellTargetCompatible { get; set; } = true;

        public HudEndowmentInfo? CurrentEndowment
        {
            get => currentEndowment;
            set
            {
                currentEndowment = value;
                ReconcileSpellbarSelection();
            }
        }

        public bool IsDraggingSpell => activeSpellDrag.HasValue;

        public Action<SpellBookFilterOptions> SpellbookFilterChanged { get; set; }
        public Action<uint, int, int> SpellAddedToBar { get; set; }
        public Action<uint, int> SpellRemovedFromBar { get; set; }
        public Action<uint> SpellRemoveRequested { get; set; }
        public Action<uint> SpellCastRequested { get; set; }
        public Action<uint> SpellRightClicked { get; set; }
        public Action<uint> EndowmentRightClicked { get; set; }
        public Action EndowmentUseRequested { get; set; }
        public Action<uint> ComponentRowClicked { get; set; }
        public Action<uint> SpellComponentIconClicked { get; set; }
        public Action<uint, uint> DesiredComponentLevelChanged { get; set; }

        public uint SelectedItemWeenieClassId { get; set; }

        public IReadOnlyList<SpellbookEntry> SpellbookEntries => spellbookEntries;
        public IReadOnlyList<SpellComponentEntry> SpellComponents => spellComponents;

        private uint ResolveSpellIcon(uint spellId, uint fallbackIconId)
        {
            var baseId = spellId & 0xFFFFu;
            return baseId != 0 ? ResolveIcon(new ItemIconSpec(fallbackIconId, SpellId: baseId)) : fallbackIconId;
        }

        private void BindSpellbookPanelElements(UiElement body)
        {
            var magicPage = body.FindById(PanelsMagicSlotId);
            if (magicPage != null)
            {
                spellbookPanelEl = magicPage.FindById(SpellbookPageContentId);
                if (spellbookPanelEl != null)
                {
                    spellbookFilterButtons.Clear();
                    foreach (var (btnId, bit, tip) in SpellbookSchoolButtons)
                        BindSpellbookFilterButton(spellbookPanelEl, btnId, bit, tip);
                    foreach (var (btnId, bit, tip) in SpellbookLevelButtons)
                    {
                        BindSpellbookFilterButton(spellbookPanelEl, btnId, bit, tip);
                        // Retail level checkboxes inherit a 90px template whose empty right half overlaps Delete (0x100002A5).
                        var lvlBtn = spellbookPanelEl.FindById(btnId);
                        if (lvlBtn != null && lvlBtn.AuthoredWidth > 38)
                            lvlBtn.AuthoredWidth = 38;
                    }

                    spellbookDeleteBtn = spellbookPanelEl.FindById(SpellbookDeleteBtnId);
                    if (spellbookDeleteBtn != null)
                    {
                        if (string.IsNullOrEmpty(spellbookDeleteBtn.TooltipText))
                            spellbookDeleteBtn.TooltipText = "Remove selected spell from spellbook";
                        spellbookDeleteBtn.Clicked = _ => RequestDeleteSelectedSpell();
                    }

                    spellbookListEl = spellbookPanelEl.FindById(SpellbookListId) ?? spellbookPanelEl;
                    spellbookListEl.ClipChildren = true;
                    spellbookListEl.PostCustomDraw = DrawSpellbookList;
                    ShowScrollbar(spellbookPanelEl, SpellbookScrollId);
                    spellbookScrollEl = spellbookPanelEl.FindById(SpellbookScrollId);
                    BindScroll(spellbookListEl, spellbookScrollEl, spellbookScroll);
                }

                spellComponentListEl = magicPage.FindById(SpellComponentListId);
                if (spellComponentListEl != null)
                {
                    spellComponentListEl.ClipChildren = true;
                    spellComponentListEl.CustomDraw = DrawSpellComponentsList;
                }
                spellComponentScrollEl = magicPage.FindById(SpellComponentScrollId);
                BindScroll(spellComponentListEl, spellComponentScrollEl, componentScroll);
            }
        }

        private void BindSpellcastingElements(UiElement comb)
        {
            spellcastingPage.Visible = false;
            spellcastingBackgroundEl = spellcastingPage.FindById(SpellcastingBackgroundId) ?? comb.FindById(SpellcastingBackgroundId);
            spellcastingCaptionEl = spellcastingPage.FindById(SpellcastingCaptionId) ?? comb.FindById(SpellcastingCaptionId);
            spellcastingCastBtn = spellcastingPage.FindById(SpellcastingCastBtnId) ?? comb.FindById(SpellcastingCastBtnId);
            if (spellcastingCastBtn != null)
                spellcastingCastBtn.Clicked = _ => CastSelectedSpell();

            spellcastingEndowmentEl = spellcastingPage.FindById(SpellcastingEndowmentId) ?? comb.FindById(SpellcastingEndowmentId);
            if (spellcastingEndowmentEl != null)
            {
                spellcastingEndowmentUnderlayEl = spellcastingEndowmentEl.FindById(SpellcastingEndowmentUnderlayId);
                spellcastingEndowmentOverlayEl = spellcastingEndowmentEl.FindById(SpellcastingEndowmentOverlayId);
                spellcastingEndowmentSelectedEl = spellcastingEndowmentEl.FindById(SpellcastingEndowmentSelectedId);
                spellcastingEndowmentEl.MouseVisible = true;
                spellcastingEndowmentEl.Visible = false;
                spellcastingEndowmentEl.Clicked = _ => HandleEndowmentClick();
            }

            for (var i = 0; i < SpellbarTabButtonIds.Length; i++)
            {
                var tabIdx = i;
                var tabBtn = spellcastingPage.FindById(SpellbarTabButtonIds[i]) ?? comb.FindById(SpellbarTabButtonIds[i]);
                spellbarTabButtons[i] = tabBtn;
                if (tabBtn != null)
                {
                    if (string.IsNullOrEmpty(tabBtn.TooltipText))
                        tabBtn.TooltipText = $"Spell Bar Tab {i + 1}";
                    tabBtn.Clicked = _ => SelectSpellBarTab(tabIdx);
                }

                var tabPage = spellcastingPage.FindById(SpellbarTabPageIds[i]) ?? comb.FindById(SpellbarTabPageIds[i]);
                spellbarTabPages[i] = tabPage;
                if (tabPage != null)
                {
                    tabPage.Visible = i == ActiveSpellBarIndex;
                    var scrollEl = tabPage.FindById(SpellcastingSubMenuScrollId);
                    spellbarTabScrolls[i] = scrollEl;
                    if (scrollEl != null)
                    {
                        scrollEl.Visible = true;
                        scrollEl.MouseVisible = false;
                        scrollEl.BindScrollbar(spellbarScroll);
                    }

                    var listEl = tabPage.FindById(SpellcastingSubMenuListId);
                    spellbarTabLists[i] = listEl;
                    if (listEl != null)
                    {
                        listEl.ClipChildren = true;
                        if (listEl.Children.Count == 0)
                            listEl.PostCustomDraw = (el, list, clip) => DrawSpellbarStrip(tabIdx, el, list, clip);
                    }
                }
            }
        }

        private bool HandleSpellbarMouseDown(int x, int y)
        {
            // Spellbar slot clicks / drags (<COMB> -> 0x10000061 -> 0x100000B6).
            if (combPanel != null && combPanel.Visible && spellcastingPage != null && spellcastingPage.Visible)
            {
                foreach (var (slot, fallbackRect, spellId, slotIdx) in visibleSpellbarSlots)
                {
                    if (!HitSlotOrRect(slot, fallbackRect, x, y, out _))
                        continue;

                    ChatFocused = false;
                    var entry = spellbookById.GetValueOrDefault(spellId & 0xFFFFu);
                    var payload = new HudSpellDragPayload(spellId, entry?.Name ?? $"Spell {spellId}", entry?.IconId ?? 0u, FromSpellbar: true, ActiveSpellBarIndex);
                    pendingSpellDrag = new PendingSpellDrag(payload, x, y);
                    return true;
                }
            }
            return false;
        }

        private bool HandleSpellbookListMouseDown(int x, int y)
        {
            foreach (var (rect, spellId) in visibleSpellbookRows)
            {
                if (!rect.Contains(x, y))
                    continue;

                ChatFocused = false;
                var entry = spellbookById.GetValueOrDefault(spellId & 0xFFFFu);
                var payload = new HudSpellDragPayload(spellId, entry?.Name ?? $"Spell {spellId}", entry?.IconId ?? 0u, FromSpellbar: false, -1);
                pendingSpellDrag = new PendingSpellDrag(payload, x, y);
                return true;
            }

            foreach (var (rowRect, _, desiredRect, _, wcid, desired, sampleObjectId) in visibleComponentRows)
            {
                if (!rowRect.Contains(x, y))
                    continue;

                if (desiredRect.Contains(x, y))
                {
                    FocusComponentKeepEntry(wcid, desired);
                    return true;
                }
                BlurTextInputs();
                if (sampleObjectId != 0)
                    ComponentRowClicked?.Invoke(sampleObjectId);
                return true;
            }
            return false;
        }

        private bool HandleSpellbarRightClick(int x, int y)
        {
            if (combPanel != null && combPanel.Visible && spellcastingPage != null && spellcastingPage.Visible)
            {
                if (spellcastingEndowmentEl != null && spellcastingEndowmentEl.Visible && spellcastingEndowmentEl.Bounds.Contains(x, y) && CurrentEndowment.HasValue)
                {
                    if (EndowmentRightClicked != null)
                        EndowmentRightClicked(CurrentEndowment.Value.ItemObjectId);
                    else
                        SpellRightClicked?.Invoke(CurrentEndowment.Value.SpellId);
                    return true;
                }
                foreach (var (slot, fallbackRect, spellId, _) in visibleSpellbarSlots)
                    if (HitSlotOrRect(slot, fallbackRect, x, y, out _))
                    {
                        SpellRightClicked?.Invoke(spellId);
                        return true;
                    }
            }
            return false;
        }

        private bool HandleSpellbookListRightClick(int x, int y)
        {
            if (dockPanel != null && dockPanel.Visible && ActiveTab == HudPanelTab.Spellbook)
            {
                foreach (var (rect, spellId) in visibleSpellbookRows)
                    if (rect.Contains(x, y))
                    {
                        SelectedSpellbookSpellId = spellId;
                        ScrollSpellbookToSelection();
                        SpellRightClicked?.Invoke(spellId);
                        return true;
                    }
            }
            return false;
        }
    }
}
