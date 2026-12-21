using System;
using System.Collections.Generic;
using System.Globalization;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        public void ClearAwaitingStatRaise()
        {
            awaitingStatRaise = false;
            awaitingStatRaiseElapsed = 0.0;
        }

        private void BindCharacterPanelElements(UiElement charPage)
        {
            charAttrPageEl = charPage.FindById(CharAttrPageId);
            if (charAttrPageEl != null)
            {
                charAttrListEl = charAttrPageEl.FindById(CharStatListId);
                charAttrScrollEl = charAttrPageEl.FindById(CharStatScrollId);
                if (charAttrListEl != null)
                {
                    charAttrListEl.ClipChildren = true;
                    charAttrListEl.CustomDraw = DrawCharacterAttributesList;
                    charAttrListEl.Scrolled = (_, delta) => charAttrScrollOffset = Math.Max(0, charAttrScrollOffset - delta);
                }
                BindScrollbarArrows(charAttrScrollEl, () => charAttrScrollOffset = Math.Max(0, charAttrScrollOffset - 1), () => charAttrScrollOffset++);
                BindStatFooterButtons(charAttrPageEl, () => TriggerRaiseSelectedAttribute(raiseTen: false), () => TriggerRaiseSelectedAttribute(raiseTen: true));
            }

            charSkillPageEl = charPage.FindById(CharSkillPageId);
            if (charSkillPageEl != null)
            {
                charSkillListEl = charSkillPageEl.FindById(CharStatListId);
                charSkillScrollEl = charSkillPageEl.FindById(CharStatScrollId);
                if (charSkillListEl != null)
                {
                    charSkillListEl.ClipChildren = true;
                    charSkillListEl.CustomDraw = DrawCharacterSkillsList;
                    charSkillListEl.Scrolled = (_, delta) => charSkillScrollOffset = Math.Max(0, charSkillScrollOffset - delta * 2);
                }
                BindScrollbarArrows(charSkillScrollEl, () => charSkillScrollOffset = Math.Max(0, charSkillScrollOffset - 1), () => charSkillScrollOffset++);
                BindStatFooterButtons(charSkillPageEl, () => TriggerRaiseOrTrainSelectedSkill(raiseTen: false), () => TriggerRaiseOrTrainSelectedSkill(raiseTen: true));
            }

            charTitlePageEl = charPage.FindById(CharTitlePageId);
            if (charTitlePageEl != null)
            {
                charCurrentTitleEl = charTitlePageEl.FindById(CharCurrentTitleId);
                charTitleListEl = charTitlePageEl.FindById(CharTitleListId);
                charTitleScrollEl = charTitlePageEl.FindById(CharTitleScrollId);
                charSetTitleBtn = charTitlePageEl.FindById(CharSetTitleBtnId);
                if (charTitleListEl != null)
                {
                    charTitleListEl.ClipChildren = true;
                    charTitleListEl.CustomDraw = DrawCharacterTitlesList;
                    charTitleListEl.Scrolled = (_, delta) => charTitleScrollOffset = Math.Max(0, charTitleScrollOffset - delta * 2);
                }
                BindScrollbarArrows(charTitleScrollEl, () => charTitleScrollOffset = Math.Max(0, charTitleScrollOffset - 1), () => charTitleScrollOffset++);
                if (charSetTitleBtn != null)
                    charSetTitleBtn.Clicked = _ => TriggerSetSelectedDisplayTitle();
            }
        }

        private static void BindStatFooterButtons(UiElement pageEl, Action onRaise1, Action onRaise10)
        {
            var containerIds = new[] { CharFooterDefaultContainerId, CharFooterBasicContainerId, CharFooterSkillContainerId };
            foreach (var cid in containerIds)
            {
                var container = pageEl.FindById(cid);
                if (container == null)
                    continue;
                var btn1 = FindDescendantById(container, CharFooterRaiseBtnId);
                var btn10 = FindDescendantById(container, CharFooterRaise10BtnId);
                if (btn1 != null)
                    btn1.Clicked = _ => onRaise1();
                if (btn10 != null)
                    btn10.Clicked = _ => onRaise10();
                var meter = FindDescendantById(container, CharFooterProgressId);
                if (meter != null && container.Children.Remove(meter))
                {
                    meter.UiReadOrder = 0;
                    container.Children.Insert(0, meter);
                }
            }
        }

        private static UiElement GetActiveStatFooter(UiElement pageEl)
        {
            var containerId = pageEl.StateId switch
            {
                CharFooterStateBasic => CharFooterBasicContainerId,
                CharFooterStateSkill => CharFooterSkillContainerId,
                _ => CharFooterDefaultContainerId
            };
            return pageEl.FindById(containerId) ?? pageEl;
        }

        private void SyncCharacterPanels()
        {
            if (charInfoTextEl != null)
            {
                charInfoTextEl.Text = string.IsNullOrWhiteSpace(CharacterSheet.InfoSummaryText)
                    ? $"Name: {CharacterName}\nLevel: {CharacterSheet.Level}\nBurden: {BurdenPercent}%"
                    : CharacterSheet.InfoSummaryText;
                if (charInfoScrollEl != null)
                {
                    var scrollable = charInfoTextEl.MaxTextScrollPx > 0;
                    charInfoScrollEl.Visible = scrollable;
                    if (scrollable)
                        UiElement.SyncVerticalScrollbarThumb(charInfoScrollEl, charInfoTextEl.TextScrollOffsetPx, charInfoTextEl.MaxTextScrollPx);
                }
            }

            if (charAttrPageEl != null && charAttrPageEl.Visible)
                SyncCharacterAttributesPage();
            if (charSkillPageEl != null && charSkillPageEl.Visible)
                SyncCharacterSkillsPage();
            if (charTitlePageEl != null && charTitlePageEl.Visible)
                SyncCharacterTitlesPage();
        }

        private void SyncStatManagementHeader(UiElement pageEl)
        {
            var sheet = CharacterSheet;
            var nameEl = pageEl.FindById(CharHeaderNameId);
            if (nameEl != null)
                nameEl.Text = string.IsNullOrEmpty(sheet.Name) ? CharacterName : sheet.Name;

            var titleEl = pageEl.FindById(CharHeaderTitleId);
            if (titleEl != null)
            {
                var line = sheet.HeritageGenderText;
                if (!string.IsNullOrWhiteSpace(sheet.DisplayTitleName))
                    line = string.IsNullOrWhiteSpace(line) ? sheet.DisplayTitleName : $"{line} {sheet.DisplayTitleName}";
                titleEl.Text = line;
            }

            var pkEl = pageEl.FindById(CharHeaderPkId);
            if (pkEl != null)
                pkEl.Text = sheet.PkStatusText;

            var showLum = sheet.Level >= 200 && sheet.MaxLuminance > 0;
            var lumLabel = pageEl.FindById(CharHeaderLumLabelId);
            var lumVal = pageEl.FindById(CharHeaderLumValueId);
            if (lumLabel != null)
            {
                lumLabel.Visible = showLum;
                if (showLum)
                    lumLabel.Text = "Luminance:";
            }
            if (lumVal != null)
            {
                lumVal.Visible = showLum;
                if (showLum)
                    lumVal.Text = string.Create(CultureInfo.InvariantCulture, $"{sheet.Luminance:N0} / {sheet.MaxLuminance:N0}");
            }

            var totalXpEl = pageEl.FindById(CharHeaderTotalXpId);
            if (totalXpEl != null)
                totalXpEl.Text = sheet.TotalExperience.ToString("N0", CultureInfo.InvariantCulture);

            var xpMeter = pageEl.FindById(CharHeaderXpMeterId);
            if (xpMeter != null)
            {
                var frac = sheet.IsMaxLevel ? 1f : Math.Clamp(sheet.LevelProgressFraction, 0f, 1f);
                xpMeter.FillFraction = frac;
                xpMeter.UpdateMeterFrame();
            }

            var xpRemain = pageEl.FindById(CharHeaderXpRemainId);
            if (xpRemain != null)
                xpRemain.Text = sheet.IsMaxLevel ? "Infinity!" : sheet.XpToNextLevel.ToString("N0", CultureInfo.InvariantCulture);

            var levelEl = pageEl.FindById(CharHeaderLevelId);
            if (levelEl != null)
                levelEl.Text = sheet.Level.ToString(CultureInfo.InvariantCulture);
        }

        private void SyncCharacterAttributesPage()
        {
            SyncStatManagementHeader(charAttrPageEl);

            var sheet = CharacterSheet;
            var hasSel = sheet.SelectedAttributeIndex >= 0 && sheet.SelectedAttributeIndex < sheet.Attributes.Count;

            var targetState = hasSel ? CharFooterStateBasic : CharFooterStateDefault;
            if (charAttrPageEl.HasState(targetState) && charAttrPageEl.StateId != targetState)
                charAttrPageEl.SetState(targetState);

            var footer = GetActiveStatFooter(charAttrPageEl);
            var titleEl = FindDescendantById(footer, CharFooterTitleId);
            var l1 = FindDescendantById(footer, CharFooterLine1LabelId);
            var v1 = FindDescendantById(footer, CharFooterLine1ValId);
            var l2 = FindDescendantById(footer, CharFooterLine2LabelId);
            var v2 = FindDescendantById(footer, CharFooterLine2ValId);
            var raiseBtn = FindDescendantById(footer, CharFooterRaiseBtnId);
            var raise10Btn = FindDescendantById(footer, CharFooterRaise10BtnId);
            if (l1 != null)
                l1.HorizontalJustification = 2u;
            if (l2 != null)
                l2.HorizontalJustification = 2u;
            if (v1 != null)
                v1.HorizontalJustification = 3u;
            if (v2 != null)
                v2.HorizontalJustification = 3u;
            if (hasSel)
            {
                var entry = sheet.Attributes[sheet.SelectedAttributeIndex];
                if (titleEl != null)
                {
                    // Retail gmAttributeUI::DisplaySelectionFooter_Attribute/Attribute2nd: "Name: Val (-vitae) (+mod)" or "Name: Cur/Max (-vitae) (+mod)".
                    var baseText = entry.IsVital
                        ? $"{entry.Name}: {entry.CurrentValue}/{entry.EffectiveValue}"
                        : $"{entry.Name}: {entry.EffectiveValue}";
                    var buffDelta = entry.VitaeDelta != 0 || entry.BuffDelta != 0
                        ? entry.BuffDelta
                        : entry.EffectiveValue - entry.BaseValue;
                    ApplyStatFooterTitle(titleEl, baseText, entry.VitaeDelta, buffDelta);
                    titleEl.AuthoredWidth = 258;
                }
                if (l1 != null)
                    l1.Text = "XP to Raise:";
                if (v1 != null)
                    v1.Text = entry.CostPlus1 > 0 ? entry.CostPlus1.ToString("N0", CultureInfo.InvariantCulture) : "MAX";
                if (l2 != null)
                    l2.Text = "Unassigned Experience:";
                if (v2 != null)
                    v2.Text = sheet.UnassignedExperience.ToString("N0", CultureInfo.InvariantCulture);

                var can1 = !awaitingStatRaise && entry.CostPlus1 > 0 && sheet.UnassignedExperience >= entry.CostPlus1;
                var can10 = !awaitingStatRaise && entry.CostPlus10 > 0 && sheet.UnassignedExperience >= entry.CostPlus10;
                if (raiseBtn != null)
                {
                    raiseBtn.Visible = true;
                    raiseBtn.SyncButtonState(can1, ReferenceEquals(hoveredElement, raiseBtn), ReferenceEquals(pressedElement, raiseBtn));
                    raiseBtn.TooltipText = entry.CostPlus1 > 0 ? string.Create(CultureInfo.InvariantCulture, $"Raise {entry.Name} +1 ({entry.CostPlus1:N0} XP)") : $"{entry.Name} is at maximum ranks";
                }
                if (raise10Btn != null)
                {
                    raise10Btn.Visible = true;
                    raise10Btn.SyncButtonState(can10, ReferenceEquals(hoveredElement, raise10Btn), ReferenceEquals(pressedElement, raise10Btn));
                    raise10Btn.TooltipText = entry.CostPlus10 > 0 ? string.Create(CultureInfo.InvariantCulture, $"Raise {entry.Name} +10 ({entry.CostPlus10:N0} XP)") : $"{entry.Name} is at maximum ranks";
                }
            }
            else
            {
                if (titleEl != null)
                {
                    titleEl.Text = "Select an Attribute to Improve";
                    titleEl.TextColorRuns = null;
                    titleEl.AuthoredWidth = 300;
                }
                if (l1 != null)
                    l1.Text = "Skill Credits Available:";
                if (v1 != null)
                    v1.Text = sheet.AvailableSkillCredits.ToString("N0", CultureInfo.InvariantCulture);
                if (l2 != null)
                    l2.Text = "Unassigned Experience:";
                if (v2 != null)
                    v2.Text = sheet.UnassignedExperience.ToString("N0", CultureInfo.InvariantCulture);
                if (raiseBtn != null)
                    raiseBtn.SyncButtonState(false, false, false);
                if (raise10Btn != null)
                    raise10Btn.SyncButtonState(false, false, false);
            }
        }

        private void SyncCharacterSkillsPage()
        {
            SyncStatManagementHeader(charSkillPageEl);

            var sheet = CharacterSheet;
            var selIdx = sheet.Skills.FindIndex(s => s.SkillId == sheet.SelectedSkillId);

            var hasSel = selIdx >= 0;
            var isTrained = hasSel && (sheet.Skills[selIdx].Advancement == SkillAdvancementClass.Trained || sheet.Skills[selIdx].Advancement == SkillAdvancementClass.Specialized);
            var targetState = !hasSel ? CharFooterStateDefault : isTrained ? CharFooterStateSkill : CharFooterStateBasic;
            if (charSkillPageEl.HasState(targetState) && charSkillPageEl.StateId != targetState)
                charSkillPageEl.SetState(targetState);

            var footer = GetActiveStatFooter(charSkillPageEl);
            var titleEl = FindDescendantById(footer, CharFooterTitleId);
            var l1 = FindDescendantById(footer, CharFooterLine1LabelId);
            var v1 = FindDescendantById(footer, CharFooterLine1ValId);
            var l2 = FindDescendantById(footer, CharFooterLine2LabelId);
            var v2 = FindDescendantById(footer, CharFooterLine2ValId);
            var progEl = FindDescendantById(footer, CharFooterProgressId);
            var raiseBtn = FindDescendantById(footer, CharFooterRaiseBtnId);
            var raise10Btn = FindDescendantById(footer, CharFooterRaise10BtnId);
            if (l1 != null)
                l1.HorizontalJustification = 2u;
            if (l2 != null)
                l2.HorizontalJustification = 2u;
            if (v1 != null)
                v1.HorizontalJustification = 3u;
            if (v2 != null)
                v2.HorizontalJustification = 3u;

            if (hasSel)
            {
                var sk = sheet.Skills[selIdx];
                if (titleEl != null)
                {
                    if (isTrained)
                    {
                        // Retail gmSkillUI::DisplaySelectionFooter: "Skill: Val" + separate purple vitae and blue/red buff/debuff suffixes.
                        var buffDelta = sk.VitaeDelta != 0 || sk.BuffDelta != 0
                            ? sk.BuffDelta
                            : sk.EffectiveValue - sk.BaseValue;
                        ApplyStatFooterTitle(titleEl, $"{sk.Name}: {sk.EffectiveValue}", sk.VitaeDelta, buffDelta);
                        titleEl.AuthoredWidth = 258;
                    }
                    else
                    {
                        titleEl.Text = sk.Name;
                        titleEl.TextColorRuns = null;
                        titleEl.AuthoredWidth = 258;
                    }
                }

                if (isTrained)
                {
                    if (l1 != null)
                        l1.Text = "XP to Raise:";
                    if (v1 != null)
                        v1.Text = sk.CostPlus1 > 0 ? sk.CostPlus1.ToString("N0", CultureInfo.InvariantCulture) : "MAX";
                    if (l2 != null)
                        l2.Text = "Unassigned Experience:";
                    if (v2 != null)
                        v2.Text = sheet.UnassignedExperience.ToString("N0", CultureInfo.InvariantCulture);
                    if (progEl != null)
                    {
                        progEl.Visible = true;
                        progEl.FillFraction = Math.Clamp(sk.NextRankProgress, 0f, 1f);
                        progEl.UpdateMeterFrame();
                    }

                    var can1 = !awaitingStatRaise && sk.CostPlus1 > 0 && sheet.UnassignedExperience >= sk.CostPlus1;
                    var can10 = !awaitingStatRaise && sk.CostPlus10 > 0 && sheet.UnassignedExperience >= sk.CostPlus10;
                    if (raiseBtn != null)
                    {
                        raiseBtn.Visible = true;
                        raiseBtn.SyncButtonState(can1, ReferenceEquals(hoveredElement, raiseBtn), ReferenceEquals(pressedElement, raiseBtn));
                        raiseBtn.TooltipText = sk.CostPlus1 > 0 ? string.Create(CultureInfo.InvariantCulture, $"Raise {sk.Name} +1 ({sk.CostPlus1:N0} XP)") : $"{sk.Name} is at maximum ranks";
                    }
                    if (raise10Btn != null)
                    {
                        raise10Btn.Visible = true;
                        raise10Btn.SyncButtonState(can10, ReferenceEquals(hoveredElement, raise10Btn), ReferenceEquals(pressedElement, raise10Btn));
                        raise10Btn.TooltipText = sk.CostPlus10 > 0 ? string.Create(CultureInfo.InvariantCulture, $"Raise {sk.Name} +10 ({sk.CostPlus10:N0} XP)") : $"{sk.Name} is at maximum ranks";
                    }
                }
                else
                {
                    if (l1 != null)
                        l1.Text = "Credits to Train:";
                    if (v1 != null)
                        v1.Text = sk.TrainCreditCost > 0 ? sk.TrainCreditCost.ToString(CultureInfo.InvariantCulture) : "-";
                    if (l2 != null)
                        l2.Text = "Skill Credits Available:";
                    if (v2 != null)
                        v2.Text = sheet.AvailableSkillCredits.ToString(CultureInfo.InvariantCulture);
                    if (progEl != null)
                        progEl.Visible = false;

                    var canTrain = sk.TrainCreditCost > 0 && sheet.AvailableSkillCredits >= sk.TrainCreditCost;
                    if (raiseBtn != null)
                    {
                        raiseBtn.Visible = true;
                        raiseBtn.SyncButtonState(canTrain, ReferenceEquals(hoveredElement, raiseBtn), ReferenceEquals(pressedElement, raiseBtn));
                        raiseBtn.TooltipText = sk.TrainCreditCost > 0 ? $"Train {sk.Name} ({sk.TrainCreditCost} credits)" : $"{sk.Name} cannot be trained";
                    }
                    if (raise10Btn != null)
                        raise10Btn.Visible = false;
                }
            }
            else
            {
                if (titleEl != null)
                {
                    titleEl.Text = "Select a Skill to Improve";
                    titleEl.TextColorRuns = null;
                    titleEl.AuthoredWidth = 300;
                }
                if (l1 != null)
                    l1.Text = "Skill Credits Available:";
                if (v1 != null)
                    v1.Text = sheet.AvailableSkillCredits.ToString("N0", CultureInfo.InvariantCulture);
                if (l2 != null)
                    l2.Text = "Unassigned Experience:";
                if (v2 != null)
                    v2.Text = sheet.UnassignedExperience.ToString("N0", CultureInfo.InvariantCulture);
                if (progEl != null)
                    progEl.Visible = false;
                if (raiseBtn != null)
                    raiseBtn.SyncButtonState(false, false, false);
                if (raise10Btn != null)
                    raise10Btn.Visible = false;
            }
        }

        private void SyncCharacterTitlesPage()
        {
            var sheet = CharacterSheet;
            if (charCurrentTitleEl != null)
                charCurrentTitleEl.Text = string.IsNullOrWhiteSpace(sheet.DisplayTitleName) ? "(None)" : sheet.DisplayTitleName;

            if (charSetTitleBtn != null)
            {
                var canSet = sheet.SelectedTitleId != 0 && sheet.SelectedTitleId != sheet.DisplayTitleId;
                charSetTitleBtn.SyncButtonState(canSet, ReferenceEquals(hoveredElement, charSetTitleBtn), ReferenceEquals(pressedElement, charSetTitleBtn));
            }
        }

        private void TriggerRaiseSelectedAttribute(bool raiseTen)
        {
            if (awaitingStatRaise)
                return;
            var sheet = CharacterSheet;
            if (sheet.SelectedAttributeIndex < 0 || sheet.SelectedAttributeIndex >= sheet.Attributes.Count)
                return;

            var entry = sheet.Attributes[sheet.SelectedAttributeIndex];
            var cost = raiseTen ? entry.CostPlus10 : entry.CostPlus1;
            if (cost == 0 || sheet.UnassignedExperience < cost)
                return;

            awaitingStatRaise = true;
            awaitingStatRaiseElapsed = 0.0;
            if (entry.IsVital)
                RaiseVitalRequested?.Invoke((PropertyAttribute2nd)entry.Id, cost);
            else
                RaiseAttributeRequested?.Invoke((PropertyAttribute)entry.Id, cost);
        }

        private void TriggerRaiseOrTrainSelectedSkill(bool raiseTen)
        {
            var sheet = CharacterSheet;
            var idx = sheet.Skills.FindIndex(s => s.SkillId == sheet.SelectedSkillId);
            if (idx < 0)
                return;

            var sk = sheet.Skills[idx];
            var isTrained = sk.Advancement == SkillAdvancementClass.Trained || sk.Advancement == SkillAdvancementClass.Specialized;
            if (isTrained)
            {
                if (awaitingStatRaise)
                    return;
                var cost = raiseTen ? sk.CostPlus10 : sk.CostPlus1;
                if (cost == 0 || sheet.UnassignedExperience < cost)
                    return;

                awaitingStatRaise = true;
                awaitingStatRaiseElapsed = 0.0;
                RaiseSkillRequested?.Invoke((Skill)sk.SkillId, cost);
                return;
            }

            if (raiseTen || sk.TrainCreditCost <= 0 || sheet.AvailableSkillCredits < sk.TrainCreditCost)
                return;

            var skillEnum = (Skill)sk.SkillId;
            var credits = sk.TrainCreditCost;
            ShowLocalConfirmation($"Are you sure you want to spend {credits} credits to train {sk.Name}?", accepted =>
            {
                if (accepted)
                    TrainSkillRequested?.Invoke(skillEnum, credits);
            });
        }

        private void TriggerSetSelectedDisplayTitle()
        {
            var titleId = CharacterSheet.SelectedTitleId;
            if (titleId == 0 || titleId == CharacterSheet.DisplayTitleId)
                return;

            SetDisplayTitleRequested?.Invoke(titleId);
        }

        private static void ApplyStatFooterTitle(UiElement titleEl, string baseText, int vitaeDelta, int buffDelta)
        {
            if (vitaeDelta >= 0 && buffDelta == 0)
            {
                titleEl.Text = baseText;
                titleEl.TextColorRuns = null;
                return;
            }

            var text = baseText;
            var runs = new List<(int Start, int Length, UiColor Color)>(2);
            if (vitaeDelta < 0)
            {
                var vitaeSuffix = $" ({vitaeDelta})";
                runs.Add((text.Length, vitaeSuffix.Length, StatToneColor(HudStatTone.Vitae)));
                text += vitaeSuffix;
            }
            if (buffDelta != 0)
            {
                var buffSuffix = buffDelta > 0 ? $" (+{buffDelta})" : $" ({buffDelta})";
                var buffColor = StatToneColor(buffDelta > 0 ? HudStatTone.Buffed : HudStatTone.Debuffed);
                runs.Add((text.Length, buffSuffix.Length, buffColor));
                text += buffSuffix;
            }
            titleEl.Text = text;
            titleEl.TextColorRuns = runs.ToArray();
        }

        private static UiColor StatToneColor(HudStatTone tone) => tone switch
        {
            HudStatTone.Buffed => new UiColor(135, 206, 255, 255),
            HudStatTone.Debuffed => new UiColor(255, 110, 110, 255),
            HudStatTone.Vitae => new UiColor(215, 140, 255, 255),
            _ => UiColor.White
        };

        private void DrawCharacterAttributesList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var attrs = CharacterSheet.Attributes;
            if (font == null || attrs.Count == 0)
                return;

            const int RowH = 20;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, attrs.Count - visibleRows);
            charAttrScrollOffset = Math.Clamp(charAttrScrollOffset, 0, maxScroll);
            if (charAttrScrollEl != null)
            {
                charAttrScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(charAttrScrollEl, charAttrScrollOffset, maxScroll, visibleRows);
            }

            var rightInset = charAttrScrollEl != null && maxScroll > 0 ? charAttrScrollEl.Bounds.Width + 4 : 4;
            var y = el.Bounds.Y;
            for (var i = charAttrScrollOffset; i < attrs.Count && y + RowH <= el.Bounds.Bottom; i++)
            {
                var entry = attrs[i];
                var rowRect = new UiRect(el.Bounds.X, y, Math.Max(0, el.Bounds.Width - rightInset), RowH);
                var selected = CharacterSheet.SelectedAttributeIndex == i;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var textX = rowRect.X + 4;
                if (entry.IconId != 0)
                {
                    list.AddImage(entry.IconId, new UiRect(rowRect.X, y, 20, 20), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                    textX = rowRect.X + 25;
                }

                var valText = entry.IsVital ? $"{entry.CurrentValue}/{entry.EffectiveValue}" : entry.EffectiveValue.ToString();
                var valW = Math.Max(48, font.Measure(valText, 100, oneLine: true).Width + 4);
                var nameW = Math.Max(20, rowRect.Right - textX - valW - 4);
                font.EmitText(list, entry.Name, textX, y + 2, nameW, selected ? new UiColor(255, 240, 175, 255) : UiColor.White, UiColor.Black, clip, oneLine: true);
                font.EmitText(list, valText, rowRect.Right - valW - 2, y + 2, valW, StatToneColor(entry.Tone), UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleCharAttrRows.Add((clipped, i));
                y += RowH;
            }
        }

        private List<(bool IsHeader, string Title, HudSkillEntry Entry)> BuildCharacterSkillRows()
        {
            var rows = new List<(bool, string, HudSkillEntry)>();
            var skills = CharacterSheet.Skills;
            void AddGroup(string title, SkillAdvancementClass cls)
            {
                var addedHeader = false;
                for (var i = 0; i < skills.Count; i++)
                {
                    if (skills[i].Advancement != cls)
                        continue;
                    if (!addedHeader)
                    {
                        rows.Add((true, title, default));
                        addedHeader = true;
                    }
                    rows.Add((false, null, skills[i]));
                }
            }

            AddGroup("Specialized Skills", SkillAdvancementClass.Specialized);
            AddGroup("Trained Skills", SkillAdvancementClass.Trained);
            AddGroup("Untrained Skills", SkillAdvancementClass.Untrained);
            AddGroup("Unusable Skills", SkillAdvancementClass.Inactive);
            return rows;
        }

        private void DrawCharacterSkillsList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var rows = BuildCharacterSkillRows();
            if (font == null || rows.Count == 0)
                return;

            const int RowH = 20;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, rows.Count - visibleRows);
            charSkillScrollOffset = Math.Clamp(charSkillScrollOffset, 0, maxScroll);
            if (charSkillScrollEl != null)
            {
                charSkillScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(charSkillScrollEl, charSkillScrollOffset, maxScroll, visibleRows);
            }

            var rightInset = charSkillScrollEl != null && maxScroll > 0 ? charSkillScrollEl.Bounds.Width + 4 : 4;
            var y = el.Bounds.Y + 2;
            for (var i = charSkillScrollOffset; i < rows.Count && y + RowH <= el.Bounds.Bottom; i++)
            {
                var (isHeader, headerTitle, sk) = rows[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 2 - rightInset), RowH);
                if (isHeader)
                {
                    list.AddImage(SkillGroupHeaderTexId, rowRect, new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                    font.EmitText(list, headerTitle, rowRect.X + 4, y + 2, rowRect.Width - 8, UiColor.White, UiColor.Black, clip, oneLine: true);
                    y += RowH;
                    continue;
                }

                var selected = CharacterSheet.SelectedSkillId == sk.SkillId;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var textX = rowRect.X + 4;
                if (sk.IconId != 0)
                {
                    list.AddImage(sk.IconId, new UiRect(rowRect.X + 2, y + 1, 18, 18), new System.Numerics.Vector4(0f, 0f, 1f, 1f), UiColor.White, clip);
                    textX = rowRect.X + 24;
                }

                var valText = sk.Advancement == SkillAdvancementClass.Inactive ? "-" : sk.EffectiveValue.ToString();
                var valW = 42;
                var nameW = Math.Max(20, rowRect.Right - textX - valW - 4);
                var nameColor = selected
                    ? new UiColor(255, 240, 175, 255)
                    : sk.Advancement == SkillAdvancementClass.Inactive ? new UiColor(150, 150, 155, 255) : UiColor.White;
                font.EmitText(list, sk.Name, textX, y + 2, nameW, nameColor, UiColor.Black, clip, oneLine: true);
                font.EmitText(list, valText, rowRect.Right - valW - 2, y + 2, valW, StatToneColor(sk.Tone), UiColor.Black, clip, horizontalJustification: 3u, oneLine: true);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleCharSkillRows.Add((clipped, sk.SkillId));
                y += RowH;
            }
        }

        private void DrawCharacterTitlesList(UiElement el, UiDrawList list, UiRect clip)
        {
            var font = currentFontResolver?.Invoke(DefaultFontId);
            var titles = CharacterSheet.Titles;
            if (font == null || titles.Count == 0)
                return;

            const int RowH = 20;
            var visibleRows = Math.Max(1, el.Bounds.Height / RowH);
            var maxScroll = Math.Max(0, titles.Count - visibleRows);
            charTitleScrollOffset = Math.Clamp(charTitleScrollOffset, 0, maxScroll);
            if (charTitleScrollEl != null)
            {
                charTitleScrollEl.Visible = maxScroll > 0;
                if (maxScroll > 0)
                    UiElement.SyncVerticalScrollbarThumb(charTitleScrollEl, charTitleScrollOffset, maxScroll);
            }

            var rightInset = charTitleScrollEl != null && maxScroll > 0 ? charTitleScrollEl.Bounds.Width + 4 : 4;
            var y = el.Bounds.Y + 2;
            for (var i = charTitleScrollOffset; i < titles.Count && y + RowH <= el.Bounds.Bottom; i++)
            {
                var entry = titles[i];
                var rowRect = new UiRect(el.Bounds.X + 2, y, Math.Max(0, el.Bounds.Width - 2 - rightInset), RowH);
                var selected = CharacterSheet.SelectedTitleId == entry.TitleId;
                if (selected)
                    list.AddSolid(rowRect, new UiColor(72, 62, 34, 215), clip);

                var color = selected ? new UiColor(255, 240, 175, 255) : UiColor.White;
                font.EmitText(list, entry.Name, rowRect.X + 4, y + 2, rowRect.Width - 8, color, UiColor.Black, clip, oneLine: true);

                var clipped = rowRect.Intersect(clip);
                if (!clipped.IsEmpty)
                    visibleCharTitleRows.Add((clipped, entry.TitleId));
                y += RowH;
            }
        }
    }
}
