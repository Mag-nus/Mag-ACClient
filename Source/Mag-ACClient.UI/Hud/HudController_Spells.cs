using System;
using System.Collections.Generic;
using System.Globalization;

using ACE.Entity.Enum;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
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

            if (newestSpellId != 0)
            {
                SelectedSpellbookSpellId = newestSpellId;
                var filtered = GetFilteredSpellbookEntries();
                var idx = filtered.FindIndex(s => (s.SpellId & 0xFFFFu) == (newestSpellId & 0xFFFFu));
                if (idx >= 0)
                    spellbookScrollOffset = idx;
            }
            else if (SelectedSpellbookSpellId != 0 && !spellbookById.ContainsKey(SelectedSpellbookSpellId & 0xFFFFu))
                SelectedSpellbookSpellId = 0;
            spellbookScrollOffset = Math.Clamp(spellbookScrollOffset, 0, Math.Max(0, GetFilteredSpellbookEntries().Count - 1));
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

            spellbarScrollOffset = Math.Clamp(spellbarScrollOffset, 0, Math.Max(0, GetDrawableSpellBar(ActiveSpellBarIndex).Count - 1));
            ReconcileSpellbarSelection();
        }

        public IReadOnlyList<uint> GetSpellBar(int tabIndex) =>
            tabIndex >= 0 && tabIndex < spellBars.Length ? spellBars[tabIndex] : Array.Empty<uint>();

        public void SetSpellComponents(IEnumerable<SpellComponentEntry> components)
        {
            spellComponents.Clear();
            if (components != null)
                spellComponents.AddRange(components);
            componentScrollOffset = Math.Clamp(componentScrollOffset, 0, Math.Max(0, spellComponents.Count));
        }

        public void SetActiveEnchantments(IEnumerable<HudEnchantmentEntry> enchantments)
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

            if (selectedBuffSpellId != 0 && !beneficialEnchantments.Exists(e => e.SpellId == selectedBuffSpellId))
                selectedBuffSpellId = 0;
            if (selectedDebuffSpellId != 0 && !harmfulEnchantments.Exists(e => e.SpellId == selectedDebuffSpellId))
                selectedDebuffSpellId = 0;
        }

        public void SelectSpellBarTab(int tabIndex)
        {
            if (tabIndex < 0 || tabIndex >= spellBars.Length)
                return;

            ActiveSpellBarIndex = tabIndex;
            spellbarScrollOffset = 0;
            ReconcileSpellbarSelection();
        }

        public void SelectFirstSpellBarTab() => SelectSpellBarTab(0);

        public void SelectLastSpellBarTab() => SelectSpellBarTab(spellBars.Length - 1);

        public void SelectFirstSpellBarSelection()
        {
            var drawable = GetDrawableSpellBar(ActiveSpellBarIndex);
            if (CurrentEndowment.HasValue)
            {
                EndowmentSelected = true;
                return;
            }
            EndowmentSelected = false;
            SelectedSpellBarSpellId = drawable.Count > 0 ? drawable[0] : 0u;
            spellbarScrollOffset = 0;
        }

        public void SelectLastSpellBarSelection()
        {
            var drawable = GetDrawableSpellBar(ActiveSpellBarIndex);
            if (drawable.Count > 0)
            {
                EndowmentSelected = false;
                SelectedSpellBarSpellId = drawable[drawable.Count - 1];
            }
            else if (CurrentEndowment.HasValue)
                EndowmentSelected = true;
            else
                SelectedSpellBarSpellId = 0u;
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
                EndowmentSelected = hasEndow;
                SelectedSpellBarSpellId = 0;
                return;
            }

            // Include Endowment as slot -1 before the spellbar rows when a caster endowment is present.
            var total = drawable.Count + (hasEndow ? 1 : 0);
            var cur = EndowmentSelected && hasEndow
                ? 0
                : drawable.FindIndex(id => (id & 0xFFFFu) == (SelectedSpellBarSpellId & 0xFFFFu)) is int found && found >= 0
                    ? found + (hasEndow ? 1 : 0)
                    : -1;
            var next = cur < 0
                ? (delta >= 0 ? 0 : total - 1)
                : (cur + delta + total) % total;

            if (hasEndow && next == 0)
            {
                EndowmentSelected = true;
                return;
            }

            EndowmentSelected = false;
            var spellIdx = next - (hasEndow ? 1 : 0);
            SelectedSpellBarSpellId = drawable[spellIdx];
            if (spellIdx < spellbarScrollOffset)
                spellbarScrollOffset = spellIdx;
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

            EndowmentSelected = false;
            SelectedSpellBarSpellId = drawable[slotIndex];
            SpellCastRequested?.Invoke(SelectedSpellBarSpellId);
        }

        private void BindIndicatorPanelCloseButton(UiElement page)
        {
            var closeBtn = page?.FindById(0x100000FCu);
            if (closeBtn == null)
                return;
            if (closeBtn.ImageTextureId == 0)
            {
                closeBtn.ImageTextureId = 0x06001283u;
                closeBtn.StateImages[UiElement.StateNormal] = 0x06001283u;
                closeBtn.StateImages[UiElement.StatePressed] = 0x06001282u;
            }
            closeBtn.Clicked = _ => CloseDockOrRestorePrevious();
        }

        private void ToggleIndicatorPanel(HudPanelTab tab)
        {
            if (ShowPanelsDock && ActiveTab == tab)
                CloseDockOrRestorePrevious();
            else
            {
                if (ShowPanelsDock && !IsTransientDockTab(ActiveTab))
                    previouslyShownPanelTab = ActiveTab;
                ShowPanelsDock = true;
                SelectTab(tab);
                if (tab == HudPanelTab.LinkStatus)
                    RequestLinkPingNow();
            }
        }

        private void RequestLinkPingNow()
        {
            lastLinkPingRequestSeconds = hudElapsedSeconds;
            PingRequested?.Invoke();
        }

        private static string FormatLinkStatusTemplate(uint tableId, uint stringId, string value, string fallback)
        {
            var parts = UiElement.ResolveStringTableParts(tableId, stringId);
            if (parts != null && parts.Count > 0)
                return string.Join(value, parts);
            return fallback;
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
                spellbookScrollOffset = 0;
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

            var isDouble = hudElapsedSeconds - lastEndowmentClickTime <= 0.35;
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

            if (drawable.Count == 0)
            {
                SelectedSpellBarSpellId = 0;
                if (CurrentEndowment.HasValue)
                    EndowmentSelected = true;
                return;
            }

            if (SelectedSpellBarSpellId != 0 && drawable.Exists(id => (id & 0xFFFFu) == (SelectedSpellBarSpellId & 0xFFFFu)))
                return;

            SelectedSpellBarSpellId = drawable[0];
        }

        private void ScrollSpellbook(int delta)
        {
            var count = GetFilteredSpellbookEntries().Count;
            spellbookScrollOffset = Math.Clamp(spellbookScrollOffset - delta, 0, Math.Max(0, count - 1));
        }

        private void ScrollSpellComponents(int delta)
        {
            componentScrollOffset = Math.Clamp(componentScrollOffset - delta, 0, Math.Max(0, spellComponents.Count + ComponentCategoryNames.Length - 1));
        }

        private void ScrollSpellbar(int delta)
        {
            var count = GetDrawableSpellBar(ActiveSpellBarIndex).Count;
            var activeList = ActiveSpellBarIndex >= 0 && ActiveSpellBarIndex < spellbarTabLists.Length ? spellbarTabLists[ActiveSpellBarIndex] : null;
            var visible = activeList != null && activeList.Children.Count > 0 ? activeList.Children.Count : 1;
            spellbarScrollOffset = Math.Clamp(spellbarScrollOffset - delta, 0, Math.Max(0, count - visible));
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
                var slotCount = activeList.Children.Count;
                spellbarScrollOffset = Math.Clamp(spellbarScrollOffset, 0, Math.Max(0, drawable.Count - slotCount));
                for (var s = 0; s < slotCount; s++)
                {
                    var slot = activeList.Children[s];
                    var idx = spellbarScrollOffset + s;
                    if (idx < drawable.Count)
                    {
                        var spellId = drawable[idx];
                        var entry = spellbookById.GetValueOrDefault(spellId & 0xFFFFu);
                        var isDragged = activeSpellDrag.HasValue && activeSpellDrag.Value.FromSpellbar && activeSpellDrag.Value.SourceBarIndex == ActiveSpellBarIndex && activeSpellDrag.Value.SourceSlotIndex == idx;
                        var isSelected = !EndowmentSelected && (SelectedSpellBarSpellId & 0xFFFFu) == (spellId & 0xFFFFu);
                        var tip = entry == null ? null : $"{entry.Name}\nDouble-click to cast this spell";
                        UiElement.SetItemSlotContent(
                            slot,
                            ResolveSpellIcon(spellId, entry?.IconId ?? 0u),
                            selected: isSelected,
                            ghosted: isDragged,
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
                    castTip = $"USE the {endow.ItemName}";
                    castEnabled = true;
                }
                else if (!hasTarget)
                    castTip = $"You must select a target for {endow.ItemName}";
                else if (!IsSelectedSpellTargetCompatible)
                    castTip = $"You must select an appropriate target for {endow.ItemName}";
                else
                {
                    castTip = $"USE the {endow.ItemName} on {TargetName}";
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
                var loss = Math.Clamp(LinkPacketLossPercent, 0f, 100f);
                var pingTip = LinkRoundTripMs.HasValue ? $"{LinkRoundTripMs.Value:F0} ms" : "----";
                linkLampEl.TooltipText = silence > 5.0
                    ? $"Connection silence: {silence:F0}s (Loss: {loss:F1}%)"
                    : $"Connection: Good (Ping: {pingTip}, Loss: {loss:F1}%)";
            }

            if (linkStatusTextEl != null)
            {
                if (ShowPanelsDock && ActiveTab == HudPanelTab.LinkStatus
                    && (lastLinkPingRequestSeconds < 0.0 || hudElapsedSeconds - lastLinkPingRequestSeconds >= 120.0))
                    RequestLinkPingNow();

                const uint StrTable = 0x23000001u;
                var info = UiElement.ResolveStringTableText(StrTable, 0x0D632F7Fu, "The Link Indicator shows the current status of your connection to the game servers.");
                var colors = UiElement.ResolveStringTableText(StrTable, 0x038FABF3u, "\n\nGREEN = your link is good.\nYELLOW = no packets for at least 5 sec.\nRED = no packets for at least 20 sec.");
                var disc = UiElement.ResolveStringTableText(StrTable, 0x05481084u, "\n\nIf approximately forty seconds pass without receiving a packet, you will be disconnected from the server.");
                var lossVal = string.Create(CultureInfo.InvariantCulture, $"{Math.Clamp(LinkPacketLossPercent, 0f, 100f):F2}");
                var pingVal = LinkRoundTripMs.HasValue
                    ? string.Create(CultureInfo.InvariantCulture, $"{LinkRoundTripMs.Value:F0}")
                    : "????";
                var lossLine = FormatLinkStatusTemplate(StrTable, 0x0CADBA93u, lossVal, $"\n\n\nPacket loss for the last 10 sec: {lossVal}%");
                var pingLine = FormatLinkStatusTemplate(StrTable, 0x0D6485F7u, pingVal, $"\n\nRoundtrip Ping time to Server: {pingVal} ms\n(Includes Internet latency)");
                linkStatusTextEl.Text = info + colors + disc + lossLine + pingLine;
            }

            if (buffsLampEl != null)
            {
                var state = beneficialEnchantments.Count > 0 ? UiElement.StateNormal : UiElement.StateDisabled;
                if (buffsLampEl.HasState(state))
                    buffsLampEl.SetState(state);
                buffsLampEl.TooltipText = beneficialEnchantments.Count > 0
                    ? $"Beneficial Enchantments ({beneficialEnchantments.Count})"
                    : "No Beneficial Enchantments";
            }

            if (debuffsLampEl != null)
            {
                var state = harmfulEnchantments.Count > 0 ? UiElement.StateNormal : UiElement.StateDisabled;
                if (debuffsLampEl.HasState(state))
                    debuffsLampEl.SetState(state);
                debuffsLampEl.TooltipText = harmfulEnchantments.Count > 0
                    ? $"Harmful Enchantments ({harmfulEnchantments.Count})"
                    : "No Harmful Enchantments";
            }

            if (vitaeLampEl != null)
            {
                var hasPenalty = VitaeMultiplier < 1f;
                var state = hasPenalty ? UiElement.StateNormal : UiElement.StateDisabled;
                if (vitaeLampEl.HasState(state))
                    vitaeLampEl.SetState(state);
                vitaeLampEl.TooltipText = hasPenalty ? $"Vitae Penalty: {VitaePenaltyPercent}%" : "Vitae: Full Strength";
            }

            if (burdenLampEl != null)
            {
                var state = BurdenPercent >= 200 ? BurdenStateWayOver : BurdenPercent >= 100 ? BurdenStateOver : BurdenStateUnder;
                if (burdenLampEl.HasState(state))
                    burdenLampEl.SetState(state);
                burdenLampEl.TooltipText = $"Burden: {BurdenPercent}%";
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

        private static void SyncEffectsInfoText(UiElement infoEl, List<HudEnchantmentEntry> list, uint selectedId)
        {
            if (infoEl == null)
                return;

            if (list.Count == 0)
            {
                infoEl.Text = "NO SPELLS";
                return;
            }

            var selected = selectedId != 0 ? list.Find(e => e.SpellId == selectedId) : null;
            if (selected == null)
            {
                infoEl.Text = "SELECT A SPELL";
                return;
            }

            infoEl.Text = string.IsNullOrEmpty(selected.Description)
                ? selected.Name
                : $"{selected.Name}\n\n{selected.Description}";
        }

        private void HandleSpellClick(HudSpellDragPayload clicked)
        {
            if (clicked.FromSpellbar)
            {
                var isDouble = hudElapsedSeconds - lastSpellbarClickTime <= 0.45 && lastSpellbarClickSpellId == clicked.SpellId;
                lastSpellbarClickTime = isDouble ? -10.0 : hudElapsedSeconds;
                lastSpellbarClickSpellId = clicked.SpellId;
                EndowmentSelected = false;
                SelectedSpellBarSpellId = clicked.SpellId;
                if (isDouble)
                    SpellCastRequested?.Invoke(clicked.SpellId);
                return;
            }

            var isBookDouble = hudElapsedSeconds - lastSpellbookClickTime <= 0.45 && lastSpellbookClickSpellId == clicked.SpellId;
            lastSpellbookClickTime = isBookDouble ? -10.0 : hudElapsedSeconds;
            lastSpellbookClickSpellId = clicked.SpellId;
            SelectedSpellbookSpellId = clicked.SpellId;
            // Retail SpellbookPanel double-click adds the spell to the active spellbar tab if not already present there.
            if (isBookDouble && !spellBars[ActiveSpellBarIndex].Exists(id => (id & 0xFFFFu) == (clicked.SpellId & 0xFFFFu)))
                SpellAddedToBar?.Invoke(clicked.SpellId, ActiveSpellBarIndex, -1);
        }

        private void ResolveSpellDrop(HudSpellDragPayload payload, int x, int y)
        {
            // 1. Dropped onto a toolbar shortcut slot 1..9.
            if (TryFindItemSlotAt(x, y, out var shortcutHit) && shortcutHit.Source == HudItemDragSource.ToolbarShortcut)
            {
                SpellDroppedOnShortcut?.Invoke(payload.SpellId, shortcutHit.SlotIndex);
                return;
            }

            // 2. Dropped onto the SpellcastingPanel (<COMB> -> 0x10000061): tab button, spell slot, or background.
            if (combPanel != null && combPanel.Visible && spellcastingPage != null && spellcastingPage.Visible && combPanel.Bounds.Contains(x, y))
            {
                var baseId = payload.SpellId & 0xFFFFu;
                for (var i = 0; i < spellbarTabButtons.Length; i++)
                    if (spellbarTabButtons[i] != null && spellbarTabButtons[i].Visible && spellbarTabButtons[i].Bounds.Contains(x, y))
                    {
                        if (payload.FromSpellbar && payload.SourceBarIndex == i)
                            return;
                        if (payload.FromSpellbar)
                            SpellRemovedFromBar?.Invoke(payload.SpellId, payload.SourceBarIndex);
                        if (!spellBars[i].Exists(id => (id & 0xFFFFu) == baseId))
                            SpellAddedToBar?.Invoke(payload.SpellId, i, -1);
                        return;
                    }

                foreach (var (slot, fallbackRect, _, slotIdx) in visibleSpellbarSlots)
                    if (HitSlotOrRect(slot, fallbackRect, x, y, out var rect))
                    {
                        if (!payload.FromSpellbar && spellBars[ActiveSpellBarIndex].Exists(id => (id & 0xFFFFu) == baseId))
                            return;
                        var insertIdx = x >= rect.X + rect.Width / 2 ? slotIdx + 1 : slotIdx;
                        if (payload.FromSpellbar && payload.SourceBarIndex == ActiveSpellBarIndex && payload.SourceSlotIndex < insertIdx)
                            insertIdx--;
                        SpellAddedToBar?.Invoke(payload.SpellId, ActiveSpellBarIndex, Math.Max(0, insertIdx));
                        return;
                    }

                var activeList = spellbarTabLists[ActiveSpellBarIndex];
                if ((activeList != null && activeList.Visible && activeList.Bounds.Contains(x, y))
                    || (spellcastingBackgroundEl != null && spellcastingBackgroundEl.Visible && spellcastingBackgroundEl.Bounds.Contains(x, y)))
                {
                    if (!spellBars[ActiveSpellBarIndex].Exists(id => (id & 0xFFFFu) == baseId))
                        SpellAddedToBar?.Invoke(payload.SpellId, ActiveSpellBarIndex, -1);
                    return;
                }
            }

            // 3. Dragging a spell off the spellbar removes it from that bar (retail 0x01E4).
            if (payload.FromSpellbar && payload.SourceBarIndex >= 0 && payload.SourceBarIndex < spellBars.Length)
                SpellRemovedFromBar?.Invoke(payload.SpellId, payload.SourceBarIndex);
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
            const int RowH = 32;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, filtered.Count - visibleRows);
            spellbookScrollOffset = Math.Clamp(spellbookScrollOffset, 0, maxScroll);
            if (spellbookScrollEl != null)
            {
                spellbookScrollEl.Visible = true;
                UiElement.SyncVerticalScrollbarThumb(spellbookScrollEl, spellbookScrollOffset, maxScroll, visibleRows);
            }
            var start = spellbookScrollOffset;
            var y = el.Bounds.Y;
            var listClip = el.Bounds.Intersect(clip);
            var fullUv = new System.Numerics.Vector4(0f, 0f, 1f, 1f);
            for (var i = start; i < filtered.Count; i++)
            {
                if (y + RowH > el.Bounds.Bottom)
                    break;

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

                catItems.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                flat.Add((true, ComponentCategoryNames[cat], null));
                foreach (var c in catItems)
                    flat.Add((false, null, c));
            }

            if (flat.Count == 0)
            {
                if (spellComponentScrollEl != null)
                    spellComponentScrollEl.Visible = false;
                return;
            }

            const int RowH = 22;
            var visibleRows = Math.Max(1, (el.Bounds.Height - 2) / RowH);
            var maxScroll = Math.Max(0, flat.Count - visibleRows);
            componentScrollOffset = Math.Clamp(componentScrollOffset, 0, maxScroll);
            if (spellComponentScrollEl != null)
            {
                spellComponentScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(spellComponentScrollEl, componentScrollOffset, maxScroll, visibleRows);
            }

            var start = componentScrollOffset;
            var y = el.Bounds.Y + 2;
            for (var i = start; i < flat.Count; i++)
            {
                if (y + RowH > el.Bounds.Bottom)
                    break;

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

                    var editingThis = componentKeepFocusedWcid == comp.WeenieClassId;
                    var borderColor = editingThis ? new UiColor(220, 196, 108, 255) : new UiColor(110, 98, 70, 200);
                    list.AddSolid(desiredRect, new UiColor(26, 22, 16, editingThis ? (byte)240 : (byte)185), clip);
                    list.AddSolid(new UiRect(desiredRect.X, desiredRect.Y, desiredRect.Width, 1), borderColor, clip);
                    list.AddSolid(new UiRect(desiredRect.X, desiredRect.Bottom - 1, desiredRect.Width, 1), borderColor, clip);
                    list.AddSolid(new UiRect(desiredRect.X, desiredRect.Y, 1, desiredRect.Height), borderColor, clip);
                    list.AddSolid(new UiRect(desiredRect.Right - 1, desiredRect.Y, 1, desiredRect.Height), borderColor, clip);
                    var desiredText = editingThis ? componentKeepEditText : comp.DesiredCount.ToString();
                    var desiredColor = new UiColor(240, 225, 165, 255);
                    font.EmitText(list, desiredText, desiredRect.X + 3, y + 3, desiredRect.Width - 6, desiredColor, UiColor.Black, clip, oneLine: true);
                    if (editingThis)
                    {
                        var caretW = font.Measure(desiredText, desiredRect.Width - 6, oneLine: true).Width;
                        list.AddSolid(new UiRect(desiredRect.X + 3 + Math.Min(desiredRect.Width - 6, caretW), y + 3, 1, font.LineHeight), desiredColor, clip);
                    }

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
            var start = Math.Clamp(spellbarScrollOffset, 0, Math.Max(0, drawable.Count - 1));
            var x = el.Bounds.X + 2;
            var y = el.Bounds.Y + Math.Max(0, (el.Bounds.Height - SlotSize) / 2);
            for (var i = start; i < drawable.Count; i++)
            {
                if (x + SlotSize > el.Bounds.Right)
                    break;

                var spellId = drawable[i];
                var entry = spellbookById.GetValueOrDefault(spellId & 0xFFFFu);
                var dest = new UiRect(x, y, SlotSize, SlotSize);
                var iconId = ResolveSpellIcon(spellId, entry?.IconId ?? 0u);
                var isDragged = activeSpellDrag.HasValue && activeSpellDrag.Value.FromSpellbar && activeSpellDrag.Value.SourceBarIndex == tabIndex && activeSpellDrag.Value.SourceSlotIndex == i;
                var tint = isDragged ? UiColor.White.WithAlpha(0.45f) : UiColor.White;
                if (iconId != 0)
                    list.AddImage(iconId, dest, new System.Numerics.Vector4(0f, 0f, 1f, 1f), tint, clip);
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

        private void DrawEffectsList(List<HudEnchantmentEntry> entries, bool isBeneficial, UiElement el, UiDrawList list, UiRect clip)
        {
            var scrollEl = isBeneficial ? buffsScrollEl : debuffsScrollEl;
            const int RowH = 22;
            var visibleRows = Math.Max(1, (el.Bounds.Height - 4) / RowH);
            var maxScroll = Math.Max(0, entries.Count - visibleRows);
            var start = Math.Clamp(isBeneficial ? buffsScrollOffset : debuffsScrollOffset, 0, maxScroll);
            if (isBeneficial)
                buffsScrollOffset = start;
            else
                debuffsScrollOffset = start;
            if (scrollEl != null)
            {
                scrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(scrollEl, start, maxScroll, visibleRows);
            }

            var font = currentFontResolver?.Invoke(DefaultFontId);
            if (font == null || entries.Count == 0)
                return;

            var selectedId = isBeneficial ? selectedBuffSpellId : selectedDebuffSpellId;
            var y = el.Bounds.Y + 2;
            for (var i = start; i < entries.Count; i++)
            {
                if (y + RowH > el.Bounds.Bottom)
                    break;

                var eff = entries[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 4), RowH);
                var selected = selectedId == eff.SpellId;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var effIconId = ResolveSpellIcon(eff.SpellId, eff.IconId);
                if (effIconId != 0)
                    list.AddImage(effIconId, new UiRect(rowRect.X + 2, y + 1, 20, 20), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);

                var durText = SpellFormulaResolver.FormatEnchantmentDuration(eff.RemainingSeconds, ShowSpellDurations);
                var durW = string.IsNullOrEmpty(durText) ? 0 : Math.Max(42, font.Measure(durText, 72, oneLine: true).Width + 4);
                var nameW = Math.Max(20, rowRect.Width - 28 - durW);
                var nameColor = selected
                    ? new UiColor(255, 240, 175, 255)
                    : isBeneficial ? new UiColor(210, 245, 215, 255) : new UiColor(255, 185, 185, 255);
                font.EmitText(list, eff.Name, rowRect.X + 26, y + 3, nameW, nameColor, UiColor.Black, clip, oneLine: true);
                if (!string.IsNullOrEmpty(durText))
                    font.EmitText(list, durText, rowRect.Right - durW, y + 3, durW - 2, new UiColor(235, 220, 165, 255), UiColor.Black, clip, oneLine: true);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleEffectRows.Add((clipped, eff.SpellId, isBeneficial));
                y += RowH;
            }
        }
    }
}
