using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;

namespace Mag_ACClient.UI
{
    public sealed partial class HudController
    {
        private void ClearAwaitingStatRaise()
        {
            statRaiseAnswered = null;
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
                    charAttrListEl.ClipChildren = true;
                BindScroll(charAttrListEl, charAttrScrollEl, charAttrScroll);
                BindStatFooterButtons(charAttrPageEl, () => TriggerRaiseSelectedAttribute(raiseTen: false), () => TriggerRaiseSelectedAttribute(raiseTen: true));
            }

            charSkillPageEl = charPage.FindById(CharSkillPageId);
            if (charSkillPageEl != null)
            {
                charSkillListEl = charSkillPageEl.FindById(CharStatListId);
                charSkillScrollEl = charSkillPageEl.FindById(CharStatScrollId);
                if (charSkillListEl != null)
                    charSkillListEl.ClipChildren = true;
                BindScroll(charSkillListEl, charSkillScrollEl, charSkillScroll);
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
                    charTitleListEl.ClipChildren = true;
                BindScroll(charTitleListEl, charTitleScrollEl, charTitleScroll);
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
                charInfoTextEl.Text = CharacterSheet.InfoSummaryText;
                charInfoScrollEl?.SyncScrollbar(charInfoTextEl.TextScroll);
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
                var frac = sheet.IsMaxLevel ? 0f : Math.Clamp(sheet.LevelProgressFraction, 0f, 1f);
                xpMeter.FillFraction = frac;
                xpMeter.UpdateMeterFrame();
            }

            var xpRemain = pageEl.FindById(CharHeaderXpRemainId);
            if (xpRemain != null)
                xpRemain.Text = sheet.IsMaxLevel ? HudCharacterSheetState.StatManagementText("Header_XPToLevelMeterInfinity") : sheet.XpToNextLevel.ToString("N0", CultureInfo.InvariantCulture);

            var levelEl = pageEl.FindById(CharHeaderLevelId);
            if (levelEl != null)
                levelEl.Text = sheet.Level > 0 ? sheet.Level.ToString(CultureInfo.InvariantCulture) : "???";
        }

        private void SyncCharacterAttributesPage()
        {
            SyncStatManagementHeader(charAttrPageEl);
            var sheet = CharacterSheet;
            SyncListRows(charAttrListEl, charAttrScrollEl, charAttrScroll, sheet.Attributes, LayoutStatRow, StatRowTemplateId,
                a => sheet.SelectedAttributeIndex == sheet.Attributes.IndexOf(a),
                (row, a) => FillStatRow(row, a.IconId, a.Name, a.IsVital ? $"{a.CurrentValue}/{a.EffectiveValue}" : a.EffectiveValue.ToString(), a.Tone));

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
                }
                if (l1 != null)
                    l1.Text = HudCharacterSheetState.StatManagementText("Footer_XPToRaiseLabel");
                if (v1 != null)
                    v1.Text = entry.CostPlus1 > 0 ? entry.CostPlus1.ToString("N0", CultureInfo.InvariantCulture) : HudCharacterSheetState.StatManagementText("Header_XPToLevelMeterInfinity");
                if (l2 != null)
                    l2.Text = HudCharacterSheetState.StatManagementText("Footer_ExperienceLabel");
                if (v2 != null)
                    v2.Text = sheet.UnassignedExperience.ToString("N0", CultureInfo.InvariantCulture);

                var can1 = !IsRaiseOut(ten: false) && entry.CostPlus1 > 0 && sheet.UnassignedExperience >= entry.CostPlus1;
                var can10 = !IsRaiseOut(ten: true) && entry.CostPlus10 > 0 && sheet.UnassignedExperience >= entry.CostPlus10;
                if (raiseBtn != null)
                {
                    raiseBtn.Visible = true;
                    raiseBtn.SyncButtonState(can1, ReferenceEquals(hoveredElement, raiseBtn), ReferenceEquals(pressedElement, raiseBtn));
                }
                if (raise10Btn != null)
                {
                    raise10Btn.Visible = true;
                    raise10Btn.SyncButtonState(can10, ReferenceEquals(hoveredElement, raise10Btn), ReferenceEquals(pressedElement, raise10Btn));
                }
            }
            else
            {
                if (titleEl != null)
                {
                    titleEl.Text = HudCharacterSheetState.StatManagementText("Footer_DefaultAttributeTitle");
                    titleEl.TextColorRuns = null;
                }
                if (l1 != null)
                    l1.Text = HudCharacterSheetState.StatManagementText("Footer_SkillCreditsLabel");
                if (v1 != null)
                    v1.Text = sheet.AvailableSkillCredits.ToString("N0", CultureInfo.InvariantCulture);
                if (l2 != null)
                    l2.Text = HudCharacterSheetState.StatManagementText("Footer_ExperienceLabel");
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
            BuildCharacterSkillRows();
            SyncListRows(charSkillListEl, charSkillScrollEl, charSkillScroll, charSkillRows, LayoutStatRow, r => r.TemplateId,
                r => r.Skill.SkillId != 0 && r.Skill.SkillId == CharacterSheet.SelectedSkillId,
                (row, r) =>
                {
                    if (r.Skill.SkillId != 0)
                        FillStatRow(row, r.Skill.IconId, r.Skill.Name, r.Skill.EffectiveValue.ToString(), r.Skill.Tone);
                });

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
                    }
                    else
                    {
                        titleEl.Text = sk.Name;
                        titleEl.TextColorRuns = null;
                    }
                }

                if (isTrained)
                {
                    if (l1 != null)
                        l1.Text = HudCharacterSheetState.StatManagementText("Footer_XPToRaiseLabel");
                    if (v1 != null)
                        v1.Text = sk.CostPlus1 > 0 ? sk.CostPlus1.ToString("N0", CultureInfo.InvariantCulture) : HudCharacterSheetState.StatManagementText("Header_XPToLevelMeterInfinity");
                    if (l2 != null)
                        l2.Text = HudCharacterSheetState.StatManagementText("Footer_ExperienceLabel");
                    if (v2 != null)
                        v2.Text = sheet.UnassignedExperience.ToString("N0", CultureInfo.InvariantCulture);
                    if (progEl != null)
                    {
                        progEl.Visible = true;
                        progEl.FillFraction = Math.Clamp(sk.NextRankProgress, 0f, 1f);
                        progEl.UpdateMeterFrame();
                    }

                    var can1 = !IsRaiseOut(ten: false) && sk.CostPlus1 > 0 && sheet.UnassignedExperience >= sk.CostPlus1;
                    var can10 = !IsRaiseOut(ten: true) && sk.CostPlus10 > 0 && sheet.UnassignedExperience >= sk.CostPlus10;
                    if (raiseBtn != null)
                    {
                        raiseBtn.Visible = true;
                        raiseBtn.SyncButtonState(can1, ReferenceEquals(hoveredElement, raiseBtn), ReferenceEquals(pressedElement, raiseBtn));
                    }
                    if (raise10Btn != null)
                    {
                        raise10Btn.Visible = true;
                        raise10Btn.SyncButtonState(can10, ReferenceEquals(hoveredElement, raise10Btn), ReferenceEquals(pressedElement, raise10Btn));
                    }
                }
                else
                {
                    if (l1 != null)
                        l1.Text = HudCharacterSheetState.StatManagementText("Footer_SkillCreditsToRaiseLabel");
                    if (v1 != null)
                        v1.Text = sk.TrainCreditCost.ToString(CultureInfo.InvariantCulture);
                    if (l2 != null)
                        l2.Text = HudCharacterSheetState.StatManagementText("Footer_SkillCreditsLabel");
                    if (v2 != null)
                        v2.Text = sheet.AvailableSkillCredits.ToString(CultureInfo.InvariantCulture);
                    if (progEl != null)
                        progEl.Visible = false;

                    var canTrain = sk.TrainCreditCost > 0 && sheet.AvailableSkillCredits >= sk.TrainCreditCost;
                    if (raiseBtn != null)
                    {
                        raiseBtn.Visible = true;
                        raiseBtn.SyncButtonState(canTrain, ReferenceEquals(hoveredElement, raiseBtn), ReferenceEquals(pressedElement, raiseBtn));
                    }
                    if (raise10Btn != null)
                        raise10Btn.Visible = false;
                }
            }
            else
            {
                if (titleEl != null)
                {
                    titleEl.Text = HudCharacterSheetState.StatManagementText("Footer_DefaultSkillTitle");
                    titleEl.TextColorRuns = null;
                }
                if (l1 != null)
                    l1.Text = HudCharacterSheetState.StatManagementText("Footer_SkillCreditsLabel");
                if (v1 != null)
                    v1.Text = sheet.AvailableSkillCredits.ToString("N0", CultureInfo.InvariantCulture);
                if (l2 != null)
                    l2.Text = HudCharacterSheetState.StatManagementText("Footer_ExperienceLabel");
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
            SyncListRows(charTitleListEl, charTitleScrollEl, charTitleScroll, sheet.Titles, LayoutTitleRow, TitleRowTemplateId,
                t => t.TitleId == sheet.SelectedTitleId,
                (row, t) => SetChildText(row, TitleRowTextId, t.Name));
            if (charCurrentTitleEl != null)
                charCurrentTitleEl.Text = string.IsNullOrWhiteSpace(sheet.DisplayTitleName) ? "Unknown" : sheet.DisplayTitleName;

            if (charSetTitleBtn != null)
            {
                var canSet = sheet.SelectedTitleId != 0 && sheet.SelectedTitleId != sheet.DisplayTitleId;
                charSetTitleBtn.SyncButtonState(canSet, ReferenceEquals(hoveredElement, charSetTitleBtn), ReferenceEquals(pressedElement, charSetTitleBtn));
            }
        }

        // Retail ghosts only the button that was pressed, and takes no click on any of them.
        private bool IsRaiseOut(bool ten) => statRaiseAnswered != null && statRaiseIsTen == ten;

        private void AwaitStatRaise(bool raiseTen, Func<bool> answered)
        {
            statRaiseAnswered = answered;
            statRaiseIsTen = raiseTen;
            awaitingStatRaiseElapsed = 0.0;
        }

        private void TriggerRaiseSelectedAttribute(bool raiseTen)
        {
            if (statRaiseAnswered != null)
                return;
            var sheet = CharacterSheet;
            if (sheet.SelectedAttributeIndex < 0 || sheet.SelectedAttributeIndex >= sheet.Attributes.Count)
                return;

            var entry = sheet.Attributes[sheet.SelectedAttributeIndex];
            var cost = raiseTen ? entry.CostPlus10 : entry.CostPlus1;
            if (cost == 0 || sheet.UnassignedExperience < cost)
                return;

            var (id, isVital, spent) = (entry.Id, entry.IsVital, entry.XpSpent);
            AwaitStatRaise(raiseTen, () => CharacterSheet.Attributes.Any(a => a.Id == id && a.IsVital == isVital && a.XpSpent != spent));
            if (entry.IsVital)
                RaiseVitalRequested?.Invoke((PropertyAttribute2nd)entry.Id, cost);
            else
                RaiseAttributeRequested?.Invoke((PropertyAttribute)entry.Id, cost);
        }

        private void TriggerRaiseOrTrainSelectedSkill(bool raiseTen)
        {
            var sheet = CharacterSheet;
            var idx = sheet.Skills.FindIndex(s => s.SkillId == sheet.SelectedSkillId);
            if (idx < 0 || statRaiseAnswered != null)
                return;

            var sk = sheet.Skills[idx];
            var isTrained = sk.Advancement == SkillAdvancementClass.Trained || sk.Advancement == SkillAdvancementClass.Specialized;
            if (isTrained)
            {
                var cost = raiseTen ? sk.CostPlus10 : sk.CostPlus1;
                if (cost == 0 || sheet.UnassignedExperience < cost)
                    return;

                var (skillId, spent) = (sk.SkillId, sk.XpSpent);
                AwaitStatRaise(raiseTen, () => CharacterSheet.Skills.Any(s => s.SkillId == skillId && s.XpSpent != spent));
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

            // the dat's color list for this element is in HudStatTone order
            var text = baseText;
            var runs = new List<(int Start, int Length, UiColor Color)>(2);
            if (vitaeDelta < 0)
            {
                var vitaeSuffix = $" ({vitaeDelta})";
                runs.Add((text.Length, vitaeSuffix.Length, ToneColor(titleEl.FontColors, HudStatTone.Vitae)));
                text += vitaeSuffix;
            }
            if (buffDelta != 0)
            {
                var buffSuffix = buffDelta > 0 ? $" (+{buffDelta})" : $" ({buffDelta})";
                var buffTone = buffDelta > 0 ? HudStatTone.Buffed : HudStatTone.Debuffed;
                runs.Add((text.Length, buffSuffix.Length, ToneColor(titleEl.FontColors, buffTone)));
                text += buffSuffix;
            }
            titleEl.Text = text;
            titleEl.TextColorRuns = runs.ToArray();
        }

        private static UiColor ToneColor(IReadOnlyList<UiColor> colors, HudStatTone tone) =>
            colors != null && (int)tone < colors.Count ? colors[(int)tone] : UiColor.White;

        private static void FillStatRow(UiElement row, uint iconId, string name, string value, HudStatTone tone)
        {
            if (row.FindById(StatRowIconId) is { } iconEl)
                iconEl.ImageTextureId = iconId;
            SetChildText(row, StatRowNameId, name);
            if (row.FindById(StatRowValueId) is { } valueEl)
            {
                valueEl.Text = value;
                valueEl.TextColor = ToneColor(valueEl.FontColors, tone);
            }
        }

        // retail: gmSkillUI::UpdateSkillList, a header template of its own for each group, then the group's skills
        private void BuildCharacterSkillRows()
        {
            charSkillRows.Clear();
            void AddGroup(uint headerId, SkillAdvancementClass cls)
            {
                charSkillRows.Add((headerId, default));
                foreach (var skill in CharacterSheet.Skills)
                    if (skill.Advancement == cls)
                        charSkillRows.Add((StatRowTemplateId, skill));
            }

            AddGroup(SpecializedHeaderTemplateId, SkillAdvancementClass.Specialized);
            AddGroup(TrainedHeaderTemplateId, SkillAdvancementClass.Trained);
            AddGroup(UntrainedHeaderTemplateId, SkillAdvancementClass.Untrained);
            AddGroup(UnusableHeaderTemplateId, SkillAdvancementClass.Inactive);
        }

        // The character panel's list row under a point, or -1.
        private int CharacterRowAt(UiElement pageEl, UiElement listEl, int x, int y)
        {
            return ShowPanelsDock && ActiveTab == HudPanelTab.Paperdoll && pageEl?.Visible == true ? ListRowAt(listEl, x, y) : -1;
        }

        private bool TryFindAttributeRowAt(int x, int y, out int attrIdx)
        {
            attrIdx = CharacterRowAt(charAttrPageEl, charAttrListEl, x, y);
            return attrIdx >= 0 && attrIdx < CharacterSheet.Attributes.Count;
        }

        private bool TryFindSkillRowAt(int x, int y, out HudSkillEntry skill)
        {
            var rowIdx = CharacterRowAt(charSkillPageEl, charSkillListEl, x, y);
            skill = rowIdx >= 0 && rowIdx < charSkillRows.Count ? charSkillRows[rowIdx].Skill : default;
            return skill.SkillId != 0;
        }

        private const uint PanelsCharSlotId = 0x1000018Eu;
        private const uint PanelsCharInfoSlotId = 0x10000183u;
        public const uint CharAttrPageId = 0x1000022Bu;
        public const uint CharSkillPageId = 0x1000022Cu;
        private const uint CharTitlePageId = 0x10000539u;
        private const uint CharHeaderNameId = 0x10000231u;
        private const uint CharHeaderTitleId = 0x10000232u;
        private const uint CharHeaderPkId = 0x10000233u;
        private const uint CharHeaderLumLabelId = 0x100005C5u;
        private const uint CharHeaderLumValueId = 0x100005C6u;
        private const uint CharHeaderTotalXpId = 0x10000235u;
        private const uint CharHeaderXpMeterId = 0x10000236u;
        private const uint CharHeaderXpRemainId = 0x10000238u;
        private const uint CharHeaderLevelId = 0x1000023Bu;
        private const uint CharStatListId = 0x1000023Du;
        private const uint LayoutStatRow = 0x21000045u;
        private const uint StatRowTemplateId = 0x10000248u;
        private const uint StatRowIconId = 0x10000129u;
        private const uint StatRowNameId = 0x1000012Au;
        private const uint StatRowValueId = 0x1000012Bu;
        private const uint SpecializedHeaderTemplateId = 0x10000249u;
        private const uint TrainedHeaderTemplateId = 0x1000024Au;
        private const uint UntrainedHeaderTemplateId = 0x1000024Bu;
        private const uint UnusableHeaderTemplateId = 0x1000024Cu;
        private const uint LayoutTitleRow = 0x2100005Eu;
        private const uint TitleRowTemplateId = 0x10000536u;
        private const uint TitleRowTextId = 0x10000537u;
        private const uint CharStatScrollId = 0x1000023Eu;
        private const uint CharFooterDefaultContainerId = 0x10000240u;
        private const uint CharFooterBasicContainerId = 0x10000241u;
        private const uint CharFooterSkillContainerId = 0x10000247u;
        private const uint CharFooterTitleId = 0x1000024Eu;
        private const uint CharFooterLine1LabelId = 0x10000242u;
        private const uint CharFooterLine1ValId = 0x10000243u;
        private const uint CharFooterLine2LabelId = 0x10000244u;
        private const uint CharFooterLine2ValId = 0x10000245u;
        private const uint CharFooterProgressId = 0x10000247u;
        private const uint CharFooterRaiseBtnId = 0x10000246u;
        private const uint CharFooterRaise10BtnId = 0x100005EBu;
        private const uint CharFooterStateDefault = 0x10000011u;
        private const uint CharFooterStateBasic = 0x10000012u;
        private const uint CharFooterStateSkill = 0x10000013u;
        private const uint CharCurrentTitleId = 0x1000052Fu;
        private const uint CharTitleListId = 0x10000532u;
        private const uint CharTitleScrollId = 0x10000533u;
        private const uint CharSetTitleBtnId = 0x10000535u;
        private const uint CharInfoTitleId = 0x100000FEu;
        private const uint CharInfoTextId = 0x1000011Du;
        private const uint CharInfoScrollId = 0x1000011Eu;

        // kept as last laid out, so that a click finds the skill shown under it
        private readonly List<(uint TemplateId, HudSkillEntry Skill)> charSkillRows = new List<(uint, HudSkillEntry)>();

        // retail: gmStatManagementUI::m_bAwaitingRaise; true once the raised stat has changed, null while no raise is out.
        private Func<bool> statRaiseAnswered;

        private bool statRaiseIsTen;
        private double awaitingStatRaiseElapsed;

        private UiElement charAttrPageEl;
        private UiElement charAttrListEl;
        private UiElement charAttrScrollEl;
        private UiElement charSkillPageEl;
        private UiElement charSkillListEl;
        private UiElement charSkillScrollEl;
        private UiElement charTitlePageEl;
        private UiElement charCurrentTitleEl;
        private UiElement charTitleListEl;
        private UiElement charTitleScrollEl;
        private UiElement charSetTitleBtn;
        private UiElement charInfoTitleEl;
        private UiElement charInfoTextEl;
        private UiElement charInfoScrollEl;
        private readonly ScrollState charAttrScroll = new ScrollState();
        private readonly ScrollState charSkillScroll = new ScrollState();
        private readonly ScrollState charTitleScroll = new ScrollState();

        public string CharacterName { get; set; } = "Character";

        public HudCharacterSheetState CharacterSheet { get; } = new HudCharacterSheetState();

        public Action<PropertyAttribute, uint> RaiseAttributeRequested { get; set; }
        public Action<PropertyAttribute2nd, uint> RaiseVitalRequested { get; set; }
        public Action<Skill, uint> RaiseSkillRequested { get; set; }
        public Action<Skill, int> TrainSkillRequested { get; set; }
        public Action<uint> SetDisplayTitleRequested { get; set; }

        private static UiElement FindDescendantById(UiElement parent, uint elementId)
        {
            foreach (var child in parent.Children)
            {
                var found = child.FindById(elementId);
                if (found != null)
                    return found;
            }
            return null;
        }

        private void BindCharacterInfoPanelElements(UiElement charInfoPage)
        {
            charInfoTitleEl = charInfoPage.FindById(CharInfoTitleId);
            charInfoTextEl = charInfoPage.FindById(CharInfoTextId);
            charInfoScrollEl = charInfoPage.FindById(CharInfoScrollId);
            if (charInfoTitleEl != null && string.IsNullOrWhiteSpace(charInfoTitleEl.Text))
                charInfoTitleEl.Text = "Character Information";
            if (charInfoTextEl != null)
            {
                charInfoTextEl.ClipChildren = true;
                charInfoTextEl.HorizontalJustification = 1u;
                charInfoTextEl.VerticalJustification = 0u;
                BindScroll(charInfoTextEl, charInfoScrollEl, charInfoTextEl.TextScroll);
            }
            if (charInfoScrollEl != null)
                charInfoScrollEl.Visible = false;
        }
    }
}
