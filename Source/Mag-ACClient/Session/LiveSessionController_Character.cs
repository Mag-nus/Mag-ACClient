using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using ACE.DatLoader;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Assets;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Physics;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        private void RequestExamine(uint objectId)
        {
            if (objectId == 0 || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            appraisalTargetId = objectId;
            appraisalIsRefresh = false;
            appraisalSentAt = Environment.TickCount64;
            appraisalTask = client.AppraiseAsync(objectId, shutdownCts.Token);
            _ = appraisalTask.ContinueWith(t => log.LogError(t.Exception, "The appraisal failed"), TaskContinuationOptions.OnlyOnFaulted);
        }

        // retail: gmExaminationUI::UseTime assesses a creature again while its page is open in combat.
        private void RefreshExamine()
        {
            const long RefreshMilliseconds = 750;
            if (appraisalTask != null || hud?.ShowExaminePanel != true || hud.CurrentExamine is not { } examined
                || examined.EffectiveKind != AppraisalKind.Creature || client == null || client.Combat.Mode == CombatMode.NonCombat
                || Environment.TickCount64 - appraisalSentAt < RefreshMilliseconds)
                return;

            RequestExamine(examined.ObjectId);
            appraisalIsRefresh = true;
        }

        private void PollAppraisalResult()
        {
            RefreshExamine();
            if (appraisalTask == null || !appraisalTask.IsCompleted)
                return;

            var task = appraisalTask;
            var targetId = appraisalTargetId;
            appraisalTask = null;
            if (task.IsFaulted || task.IsCanceled || hud == null || (appraisalIsRefresh && !hud.ShowExaminePanel))
                return;

            client.Objects.TryGet(targetId, out var known);
            var examData = ToAppraisalData(task.Result, known, client?.Character);
            if (known?.Weenie.CooldownId is uint cooldown && cooldown != 0 && client.SharedCooldownLeft(cooldown) is var left && left > 0)
                examData.CooldownRemaining = left;
            examData.CanEditInscription = examData.IsInscribable
                && IsObjectOwnedByPlayer(targetId)
                && (string.IsNullOrEmpty(examData.ScribeName)
                    || string.Equals(examData.ScribeName, hud.CharacterName, StringComparison.OrdinalIgnoreCase));
            hud.CurrentExamine = examData;
            hud.CurrentExamineIcon = known != null
                ? new ItemIconSpec(known.Weenie.IconId, OverlayId: known.Weenie.IconOverlayId ?? 0, UnderlayId: known.Weenie.IconUnderlayId ?? 0, known.Weenie.Type, known.Weenie.UiEffects ?? UiEffects.Undef)
                : default;
            hud.ShowExaminePanel = true;
        }

        public static HudVitals ComputeVitals(CharacterState character)
        {
            if (character == null)
                return new HudVitals(0, 1, 0, 1, 0, 1);

            var endurance = GetEffectiveAttribute(character, PropertyAttribute.Endurance, 10);
            var self = GetEffectiveAttribute(character, PropertyAttribute.Self, 10);

            var hp = character.Health;
            var stam = character.Stamina;
            var mana = character.Mana;

            var gearMaxHp = Math.Max(0, character.GetInt(PropertyInt.GearMaxHealth) ?? 0);
            // Retail EoR 11.6096 CACQualities::InqAttribute2nd adds 2 * Enlightenment (0x186) to Max Health only.
            var enlightenment = Math.Max(0, character.GetInt(PropertyInt.Enlightenment) ?? 0);
            var baseMaxHp = hp.HasValue ? (endurance + 1) / 2 + (int)hp.Value.Initial + (int)hp.Value.Ranks + gearMaxHp + 2 * enlightenment : 100;
            var baseMaxStam = stam.HasValue ? endurance + (int)stam.Value.Initial + (int)stam.Value.Ranks : 100;
            var baseMaxMana = mana.HasValue ? self + (int)mana.Value.Initial + (int)mana.Value.Ranks : 100;

            var maxHp = ApplyVitalModifiers(character, PropertyAttribute2nd.MaxHealth, baseMaxHp);
            var maxStam = ApplyVitalModifiers(character, PropertyAttribute2nd.MaxStamina, baseMaxStam);
            var maxMana = ApplyVitalModifiers(character, PropertyAttribute2nd.MaxMana, baseMaxMana);

            var curHp = hp.HasValue ? (int)hp.Value.Current : maxHp;
            var curStam = stam.HasValue ? (int)stam.Value.Current : maxStam;
            var curMana = mana.HasValue ? (int)mana.Value.Current : maxMana;

            return new HudVitals(curHp, Math.Max(1, maxHp), curStam, Math.Max(1, maxStam), curMana, Math.Max(1, maxMana));
        }

        private static int ApplyVitalModifiers(CharacterState character, PropertyAttribute2nd vital, int baseMax, bool applyVitae = true)
        {
            var (mult, add) = character.GetDueledModifiers(EnchantmentTypeFlags.SecondAtt, (uint)vital);
            // Retail and ACE multiply base * mult * vitae left-to-right in single-precision float before rounding.
            var scaled = (float)baseMax * (float)mult;
            if (applyVitae && character.Vitae is Enchantment vitae && vitae.StatModValue > 0f && vitae.StatModValue < 1f)
                scaled *= vitae.StatModValue;
            // retail: CEnchantmentRegistry::EnchantAttribute2nd never takes a vital of 5 or more below 5.
            return Math.Max(baseMax >= 5 ? 5 : 1, RoundHalfUp(scaled + (float)add));
        }

        // retail: SkillInfoRegion::GetVitaeModifier; vitae is counted on the raw value, and the rest of the difference is enchantment.
        private static int VitaeModifier(CharacterState character, int raw) =>
            character.Vitae is Enchantment vitae && vitae.StatModValue > 0f && vitae.StatModValue < 1f
                ? RoundHalfUp((float)raw * vitae.StatModValue) - raw
                : 0;

        private static int GetRawAttribute(CharacterState character, PropertyAttribute attr, int fallback)
        {
            var state = character.GetAttribute(attr);
            return state.HasValue ? (int)(state.Value.Initial + state.Value.Ranks) : fallback;
        }

        internal static int GetEffectiveAttribute(CharacterState character, PropertyAttribute attr, int fallback)
        {
            var state = character.GetAttribute(attr);
            if (!state.HasValue)
                return fallback;

            double value = state.Value.Initial + state.Value.Ranks;
            var (mult, add) = character.GetDueledModifiers(EnchantmentTypeFlags.Attribute, (uint)attr);
            // Retail does not apply Vitae to primary attributes (only skills and vitals).
            // retail: CEnchantmentRegistry::EnchantAttribute never takes an attribute of 10 or more below 10.
            return Math.Max(value >= 10 ? 10 : 1, RoundHalfUp(value * mult + add));
        }

        public static uint ComputeEffectiveSkill(CharacterState character, Skill skill, uint fallback = 20, bool applyVitae = true)
        {
            if (character == null)
                return fallback;

            var state = character.GetSkill(skill);
            var skillTable = DatManager.PortalDat?.SkillTable;
            ACE.DatLoader.Entity.SkillBase skillBase = null;
            var hasBase = skillTable != null && skillTable.SkillBaseHash.TryGetValue((uint)skill, out skillBase);
            var adv = state?.Advancement ?? SkillAdvancementClass.Untrained;
            if (hasBase && (uint)adv < skillBase.MinLevel)
                return 0;
            if (!state.HasValue && !hasBase)
                return fallback;

            double baseVal = state.HasValue ? state.Value.Initial + state.Value.Ranks : 0.0;
            if (hasBase && skillBase.Formula.Z > 0)
            {
                var f = skillBase.Formula;
                var a1 = f.Attr1 != 0 ? GetEffectiveAttribute(character, (PropertyAttribute)f.Attr1, 10) : 0;
                var a2 = f.Attr2 != 0 ? GetEffectiveAttribute(character, (PropertyAttribute)f.Attr2, 10) : 0;
                baseVal += RoundHalfUp((f.W + a1 * (double)f.X + a2 * (double)f.Y) / f.Z);
            }
            else if (skill == Skill.Run)
                baseVal += GetEffectiveAttribute(character, PropertyAttribute.Quickness, 10);
            else if (skill == Skill.Jump)
                baseVal += RoundHalfUp((GetEffectiveAttribute(character, PropertyAttribute.Strength, 10) + GetEffectiveAttribute(character, PropertyAttribute.Coordination, 10)) / 2.0);

            baseVal += Math.Max(0, character.GetInt(PropertyInt.LumAugAllSkills) ?? 0);
            baseVal += GetSkilledAugmentationBonus(character, skill);
            // Retail EoR 11.6096 CACQualities::InqSkill adds Enlightenment (0x186) to every Trained+ skill before EnchantSkill.
            if (adv >= SkillAdvancementClass.Trained)
                baseVal += Math.Max(0, character.GetInt(PropertyInt.Enlightenment) ?? 0);

            var (mult, add) = character.GetDueledModifiers(EnchantmentTypeFlags.Skill, (uint)skill);
            var scaled = (float)baseVal * (float)mult;
            if (applyVitae && character.Vitae is Enchantment vitae && vitae.StatModValue > 0f && vitae.StatModValue < 1f)
                scaled *= vitae.StatModValue;

            var eff = RoundHalfUp(scaled + (float)add);
            if ((character.GetInt(PropertyInt.AugmentationJackOfAllTrades) ?? 0) > 0)
                eff += 5;
            if (adv == SkillAdvancementClass.Specialized)
                eff += 2 * Math.Max(0, character.GetInt(PropertyInt.LumAugSkilledSpec) ?? 0);

            return (uint)Math.Max(0, eff);
        }

        private static int GetSkilledAugmentationBonus(CharacterState ch, Skill skill) => skill switch
        {
            Skill.HeavyWeapons or Skill.LightWeapons or Skill.FinesseWeapons or Skill.TwoHandedCombat or Skill.DualWield
                => (ch.GetInt(PropertyInt.AugmentationSkilledMelee) ?? 0) > 0 ? 10 : 0,
            Skill.MissileWeapons
                => (ch.GetInt(PropertyInt.AugmentationSkilledMissile) ?? 0) > 0 ? 10 : 0,
            Skill.CreatureEnchantment or Skill.ItemEnchantment or Skill.LifeMagic or Skill.WarMagic or Skill.VoidMagic
                => (ch.GetInt(PropertyInt.AugmentationSkilledMagic) ?? 0) > 0 ? 10 : 0,
            _ => 0
        };

        private void SyncCharacterSheet()
        {
            if (client == null || hud == null)
                return;

            var ch = client.Character;
            var sheet = hud.CharacterSheet;
            var portal = DatManager.PortalDat;
            var xpTable = portal != null && portal.AllFiles.ContainsKey(ACE.DatLoader.FileTypes.XpTable.FILE_ID)
                ? portal.ReadFromDat<ACE.DatLoader.FileTypes.XpTable>(ACE.DatLoader.FileTypes.XpTable.FILE_ID)
                : null;
            var skillTable = portal?.SkillTable;
            var charGenTable = portal != null && portal.AllFiles.ContainsKey(ACE.DatLoader.FileTypes.CharGen.FILE_ID)
                ? portal.ReadFromDat<ACE.DatLoader.FileTypes.CharGen>(ACE.DatLoader.FileTypes.CharGen.FILE_ID)
                : null;

            var baseName = ch.GetString(PropertyString.Name) ?? hud.CharacterName;
            var heritageId = (uint)Math.Max(0, ch.GetInt(PropertyInt.HeritageGroup) ?? 0);
            var genderId = ch.GetInt(PropertyInt.Gender) ?? 0;
            var allegRank = Math.Max(0, ch.GetInt(PropertyInt.AllegianceRank) ?? 0);
            var rankTitle = allegRank > 0
                ? HudSocialState.ResolveAllegianceRankTitle((HeritageGroup)heritageId, (Gender)genderId, (ushort)allegRank)
                : string.Empty;
            // Retail gmStatManagementUI::UpdateCharacterInfo prefixes character name with AllegianceData::GetFullName rank title.
            sheet.Name = !string.IsNullOrWhiteSpace(rankTitle) ? $"{rankTitle} {baseName}" : baseName;
            var heritageName = charGenTable != null && charGenTable.HeritageGroups.TryGetValue(heritageId, out var hg)
                ? hg.Name
                : ((HeritageGroup)heritageId).ToString();
            // retail: gmStatManagementUI::UpdateCharacterInfo leaves out what the character has no property for.
            var genderName = genderId == 2 ? "Female" : genderId == 1 ? "Male" : null;
            sheet.HeritageGenderText = string.Join(' ', new[] { genderName, heritageId > 0 ? heritageName : null }.Where(part => part != null));

            // retail: gmCharacterTitleUI rebuilds its list with nothing selected when the server changes the title.
            if (sheet.DisplayTitleId != ch.DisplayTitle)
                sheet.SelectedTitleId = 0;
            sheet.DisplayTitleId = ch.DisplayTitle;
            sheet.DisplayTitleName = HudCharacterSheetState.ResolveTitleName(ch.DisplayTitle);
            // Retail gmStatManagementUI::UpdatePKStatus checks ACCWeenieObject PK/PKL flags (and PropertyInt.PlayerKillerStatus fallback).
            sheet.PkStatusText = IsPlayerCurrentlyPk()
                ? "Player Killer"
                : IsPlayerCurrentlyPkLite()
                    ? "Player Killer Lite"
                    : "Non-Player Killer";

            sheet.Level = ch.GetInt(PropertyInt.Level) ?? 0;
            sheet.TotalExperience = (ulong)Math.Max(0L, ch.GetInt64(PropertyInt64.TotalExperience) ?? 0L);
            sheet.UnassignedExperience = (ulong)Math.Max(0L, ch.GetInt64(PropertyInt64.AvailableExperience) ?? 0L);
            sheet.AvailableSkillCredits = ch.GetInt(PropertyInt.AvailableSkillCredits) ?? 0;
            sheet.Luminance = ch.GetInt64(PropertyInt64.AvailableLuminance) ?? 0L;
            sheet.MaxLuminance = ch.GetInt64(PropertyInt64.MaximumLuminance) ?? 0L;

            if (xpTable?.CharacterLevelXPList != null && xpTable.CharacterLevelXPList.Count > 1)
            {
                var maxLvl = xpTable.CharacterLevelXPList.Count - 1;
                if (sheet.Level >= maxLvl)
                {
                    sheet.IsMaxLevel = true;
                    sheet.XpToNextLevel = 0;
                    sheet.LevelProgressFraction = 1f;
                }
                else
                {
                    sheet.IsMaxLevel = false;
                    var curFloor = sheet.Level > 0 && sheet.Level < xpTable.CharacterLevelXPList.Count ? xpTable.CharacterLevelXPList[sheet.Level] : 0ul;
                    var nextFloor = xpTable.CharacterLevelXPList[Math.Min(maxLvl, sheet.Level + 1)];
                    sheet.XpToNextLevel = nextFloor > sheet.TotalExperience ? nextFloor - sheet.TotalExperience : 0ul;
                    var span = nextFloor > curFloor ? nextFloor - curFloor : 1ul;
                    var gained = sheet.TotalExperience > curFloor ? sheet.TotalExperience - curFloor : 0ul;
                    sheet.LevelProgressFraction = Math.Clamp((float)(gained / (double)span), 0f, 1f);
                }
            }

            sheet.Attributes.Clear();
            // retail: SkillSystem::InqAttributeDescription and InqAttribute2ndDescription
            var attrOrder = new (PropertyAttribute Attr, string Name, string Description)[]
            {
                (PropertyAttribute.Strength, "Strength", "Measures your character's muscular power."),
                (PropertyAttribute.Endurance, "Endurance", "Measures how healthy your character is."),
                (PropertyAttribute.Coordination, "Coordination", "Measures your character's reflexes"),
                (PropertyAttribute.Quickness, "Quickness", "Measures how fast your character is."),
                (PropertyAttribute.Focus, "Focus", "Measures your character's mind and senses."),
                (PropertyAttribute.Self, "Self", "Measures your character's willpower.")
            };
            var attrTable = xpTable?.AttributeXpList;
            var attrMaxRanks = attrTable != null && attrTable.Count > 0 ? attrTable.Count - 1 : 190;
            foreach (var (attr, label, description) in attrOrder)
            {
                var st = ch.GetAttribute(attr);
                var baseVal = st.HasValue ? (int)(st.Value.Initial + st.Value.Ranks) : 10;
                var effVal = GetEffectiveAttribute(ch, attr, baseVal);
                var buffDelta = effVal - baseVal;
                var ranks = st.HasValue ? (int)st.Value.Ranks : 0;
                var xpSpent = st.HasValue ? st.Value.ExperienceSpent : 0u;
                var cost1 = HudCharacterSheetState.ComputeXpCost(attrTable, ranks, xpSpent, 1, out _);
                var cost10 = HudCharacterSheetState.ComputeXpCost(attrTable, ranks, xpSpent, 10, out _);
                var tone = buffDelta > 0 ? HudStatTone.Buffed : buffDelta < 0 ? HudStatTone.Debuffed : HudStatTone.Base;
                sheet.Attributes.Add(new HudAttributeEntry(
                    (uint)attr, false, label, HudCharacterSheetState.ResolveStatIcon(false, (uint)attr),
                    baseVal, effVal, effVal, ranks, xpSpent, cost1, cost10, attrMaxRanks, tone, description,
                    VitaeDelta: 0, BuffDelta: buffDelta));
            }

            var vitals = ComputeVitals(ch);
            var endRaw = GetRawAttribute(ch, PropertyAttribute.Endurance, 10);
            var selfRaw = GetRawAttribute(ch, PropertyAttribute.Self, 10);
            var vitalTable = xpTable?.VitalXpList;
            var vitalMaxRanks = vitalTable != null && vitalTable.Count > 0 ? vitalTable.Count - 1 : 196;
            var gearMaxHp = Math.Max(0, ch.GetInt(PropertyInt.GearMaxHealth) ?? 0);
            var enlightenment = Math.Max(0, ch.GetInt(PropertyInt.Enlightenment) ?? 0);
            var vitalDefs = new (PropertyAttribute2nd Vital, string Name, string Description, VitalState? State, int RawBaseAttr, int Cur, int Max)[]
            {
                (PropertyAttribute2nd.MaxHealth, "Health", "(Endurance/2)\nIf you run out of health, you will die!", ch.Health, (endRaw + 1) / 2 + gearMaxHp + 2 * enlightenment, vitals.Health, vitals.MaxHealth),
                (PropertyAttribute2nd.MaxStamina, "Stamina", "(Endurance)\nAffects your actions and movement.", ch.Stamina, endRaw, vitals.Stamina, vitals.MaxStamina),
                (PropertyAttribute2nd.MaxMana, "Mana", "(Self)\nAffects how much magic you can cast.", ch.Mana, selfRaw, vitals.Mana, vitals.MaxMana)
            };
            foreach (var (vital, label, description, st, rawBaseAttr, cur, max) in vitalDefs)
            {
                var ranks = st.HasValue ? (int)st.Value.Ranks : 0;
                var xpSpent = st.HasValue ? st.Value.ExperienceSpent : 0u;
                var innateAndRanks = st.HasValue ? (int)st.Value.Initial + ranks : 0;
                var baseMax = rawBaseAttr + innateAndRanks;
                var vitaeDelta = VitaeModifier(ch, baseMax);
                var buffDelta = max - baseMax - vitaeDelta;
                var cost1 = HudCharacterSheetState.ComputeXpCost(vitalTable, ranks, xpSpent, 1, out _);
                var cost10 = HudCharacterSheetState.ComputeXpCost(vitalTable, ranks, xpSpent, 10, out _);
                var tone = buffDelta > 0 ? HudStatTone.Buffed : buffDelta < 0 ? HudStatTone.Debuffed : HudStatTone.Base;
                sheet.Attributes.Add(new HudAttributeEntry(
                    (uint)vital, true, label, HudCharacterSheetState.ResolveStatIcon(true, (uint)vital),
                    baseMax, max, cur, ranks, xpSpent, cost1, cost10, vitalMaxRanks, tone, description,
                    VitaeDelta: vitaeDelta, BuffDelta: buffDelta));
            }

            sheet.Skills.Clear();
            if (skillTable?.SkillBaseHash != null)
            {
                var skillsTmp = new List<HudSkillEntry>();
                foreach (var (skillId, sb) in skillTable.SkillBaseHash)
                {
                    if (string.IsNullOrEmpty(sb.Name))
                        continue;

                    var skillEnum = (Skill)skillId;
                    var st = ch.GetSkill(skillEnum);
                    // retail: gmSkillUI::RebuildSkillList, which takes a skill the server never sent as unusable.
                    var adv = st?.Advancement ?? SkillAdvancementClass.Inactive;
                    if (adv == SkillAdvancementClass.Untrained && sb.MinLevel > 1)
                        adv = SkillAdvancementClass.Inactive;

                    var ranks = st.HasValue ? (int)st.Value.Ranks : 0;
                    var xpSpent = st.HasValue ? st.Value.ExperienceSpent : 0u;
                    var table = adv == SkillAdvancementClass.Specialized ? xpTable?.SpecializedSkillXpList : xpTable?.TrainedSkillXpList;
                    var maxRanks = table != null && table.Count > 0 ? table.Count - 1 : (adv == SkillAdvancementClass.Specialized ? 226 : 208);
                    var cost1 = adv == SkillAdvancementClass.Trained || adv == SkillAdvancementClass.Specialized
                        ? HudCharacterSheetState.ComputeXpCost(table, ranks, xpSpent, 1, out _)
                        : 0u;
                    var cost10 = adv == SkillAdvancementClass.Trained || adv == SkillAdvancementClass.Specialized
                        ? HudCharacterSheetState.ComputeXpCost(table, ranks, xpSpent, 10, out _)
                        : 0u;

                    var nextProg = 0f;
                    if (table != null && ranks >= 0 && ranks + 1 < table.Count)
                    {
                        var floorXp = table[ranks];
                        var ceilXp = table[ranks + 1];
                        var span = ceilXp > floorXp ? ceilXp - floorXp : 1u;
                        nextProg = xpSpent > floorXp ? Math.Clamp((xpSpent - floorXp) / (float)span, 0f, 1f) : 0f;
                    }

                    // Post-chargen skill training always uses SkillBase.TrainedCost (retail gmSkillUI::GetCostToRaise).
                    var trainCost = sb.TrainedCost;

                    var baseSkill = 0;
                    if ((uint)adv >= sb.MinLevel && sb.Formula != null && sb.Formula.Z > 0)
                    {
                        var a1 = sb.Formula.Attr1 != 0 ? GetRawAttribute(ch, (PropertyAttribute)sb.Formula.Attr1, 10) : 0;
                        var a2 = sb.Formula.Attr2 != 0 ? GetRawAttribute(ch, (PropertyAttribute)sb.Formula.Attr2, 10) : 0;
                        baseSkill = RoundHalfUp((sb.Formula.W + a1 * (double)sb.Formula.X + a2 * (double)sb.Formula.Y) / sb.Formula.Z);
                    }
                    baseSkill += st.HasValue ? (int)(st.Value.Initial + st.Value.Ranks) : 0;
                    if ((uint)adv >= sb.MinLevel)
                        baseSkill += Math.Max(0, ch.GetInt(PropertyInt.LumAugAllSkills) ?? 0) + GetSkilledAugmentationBonus(ch, skillEnum);
                    if (adv >= SkillAdvancementClass.Trained)
                        baseSkill += enlightenment;
                    var effSkill = (int)ComputeEffectiveSkill(ch, skillEnum, fallback: (uint)Math.Max(0, baseSkill));
                    var vitaeDelta = VitaeModifier(ch, baseSkill);
                    var buffDelta = effSkill - baseSkill - vitaeDelta;
                    var tone = adv == SkillAdvancementClass.Inactive
                        ? HudStatTone.Base
                        : buffDelta > 0 ? HudStatTone.Buffed : buffDelta < 0 ? HudStatTone.Debuffed : HudStatTone.Base;

                    var formulaText = FormatSkillFormula(sb.Formula);
                    skillsTmp.Add(new HudSkillEntry(
                        skillId, sb.Name, sb.IconId, adv, baseSkill, effSkill, ranks, xpSpent,
                        cost1, cost10, maxRanks, trainCost, nextProg, tone, formulaText, sb.Description ?? string.Empty,
                        VitaeDelta: vitaeDelta, BuffDelta: buffDelta));
                }
                skillsTmp.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                sheet.Skills.AddRange(skillsTmp);
            }

            sheet.Titles.Clear();
            var rawTitles = ch.GetTitles();
            var titlesTmp = new List<HudTitleEntry>(rawTitles.Length);
            for (var i = 0; i < rawTitles.Length; i++)
                // retail: gmCharacterTitleUI::AddTitleToList leaves out a title it has no name for.
                if (HudCharacterSheetState.ResolveTitleName(rawTitles[i]) is { } titleName)
                    titlesTmp.Add(new HudTitleEntry(rawTitles[i], titleName));
            titlesTmp.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            sheet.Titles.AddRange(titlesTmp);

            var rawStr = GetRawAttribute(ch, PropertyAttribute.Strength, 10);
            var rawEnd = GetRawAttribute(ch, PropertyAttribute.Endurance, 10);
            var effStr = GetEffectiveAttribute(ch, PropertyAttribute.Strength, 10);
            var initStr = (int)(ch.GetAttribute(PropertyAttribute.Strength)?.Initial ?? 10u);
            var initEnd = (int)(ch.GetAttribute(PropertyAttribute.Endurance)?.Initial ?? 10u);
            var initCoord = (int)(ch.GetAttribute(PropertyAttribute.Coordination)?.Initial ?? 10u);
            var initQuick = (int)(ch.GetAttribute(PropertyAttribute.Quickness)?.Initial ?? 10u);
            var initFocus = (int)(ch.GetAttribute(PropertyAttribute.Focus)?.Initial ?? 10u);
            var initSelf = (int)(ch.GetAttribute(PropertyAttribute.Self)?.Initial ?? 10u);
            var encVal = ch.GetInt(PropertyInt.EncumbranceVal) ?? 0;
            var encAugs = (uint)Math.Max(0, ch.GetInt(PropertyInt.AugmentationIncreasedCarryingCapacity) ?? 0);
            var encCap = MovementRules.GetBurdenCapacity((uint)Math.Max(0, effStr), encAugs);
            var loadRatio = encCap > 0f ? encVal / encCap : 0f;
            sheet.InfoSummaryText = HudCharacterSheetState.BuildCharacterInfoSummary(
                ch.GetInt,
                rawStr,
                rawEnd,
                initStr,
                initEnd,
                initCoord,
                initQuick,
                initFocus,
                initSelf,
                encVal,
                (int)MathF.Round(encCap),
                loadRatio);
        }

        private void SyncSocialState()
        {
            if (client == null || hud == null)
                return;

            var s = hud.Social;
            var ch = client.Character;
            var selfId = client.Objects.PlayerId;
            s.SelfId = selfId;
            s.UseTurbineChat = client.Session.Characters is { UseTurbineChat: true };
            s.WorldTargetId = selectedTargetId;
            if (selectedTargetId != 0 && client.Objects.TryGet(selectedTargetId, out var targetObj))
            {
                s.WorldTargetName = targetObj.Name ?? string.Empty;
                s.IsWorldTargetPlayer = targetObj.Weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Player);
            }
            else
            {
                s.WorldTargetName = string.Empty;
                s.IsWorldTargetPlayer = false;
            }

            var playerHeritage = (HeritageGroup)(ch.GetInt(PropertyInt.HeritageGroup) ?? 0);
            hud.IsPlayerOlthoi = playerHeritage == HeritageGroup.Olthoi || playerHeritage == HeritageGroup.OlthoiAcid;
            var opt1 = ch.Options1;
            var opt2 = ch.Options2;
            s.IgnoreAllegianceRequests = opt1.HasFlag(CharacterOptions1.IgnoreAllegianceRequests);
            s.IgnoreFellowshipRequests = opt1.HasFlag(CharacterOptions1.IgnoreFellowshipRequests);
            s.AutoAcceptFellowship = opt1.HasFlag(CharacterOptions1.AutoAcceptFellowRequest);
            s.ShareFellowshipXpOption = opt1.HasFlag(CharacterOptions1.FellowshipShareXP);
            s.ShareFellowshipLootOption = opt1.HasFlag(CharacterOptions1.FellowshipShareLoot);
            s.AppearOffline = opt2.HasFlag(CharacterOptions2.AppearOffline);

            var fellowSnap = client.Social.GetFellowship();
            s.InFellowship = fellowSnap.InFellowship;
            s.FellowshipName = fellowSnap.Name;
            s.FellowshipLeaderId = fellowSnap.LeaderId;
            s.FellowshipShareXp = fellowSnap.ShareExperience;
            s.FellowshipEvenShare = fellowSnap.EvenShare;
            s.FellowshipIsOpen = fellowSnap.IsOpen;
            s.FellowshipIsLocked = fellowSnap.IsLocked;
            s.Fellows.Clear();
            if (fellowSnap.InFellowship && fellowSnap.Fellows.Length > 0)
            {
                var xpList = DatManager.PortalDat != null && DatManager.PortalDat.AllFiles.ContainsKey(ACE.DatLoader.FileTypes.XpTable.FILE_ID)
                    ? DatManager.PortalDat.ReadFromDat<ACE.DatLoader.FileTypes.XpTable>(ACE.DatLoader.FileTypes.XpTable.FILE_ID)?.CharacterLevelXPList
                    : null;
                var evenPct = HudSocialState.ComputeEvenSplitXpPercent(fellowSnap.Fellows.Length);
                double totalLevelDelta = 0;
                if (fellowSnap.ShareExperience && !fellowSnap.EvenShare && xpList != null && xpList.Count > 1)
                    foreach (var f in fellowSnap.Fellows)
                        totalLevelDelta += LevelXpDelta(xpList, (int)f.Level);

                foreach (var f in fellowSnap.Fellows)
                {
                    var pct = 0;
                    if (fellowSnap.ShareExperience)
                    {
                        if (fellowSnap.EvenShare || totalLevelDelta <= 0)
                            pct = evenPct;
                        else
                            pct = Math.Clamp((int)(100.0 * LevelXpDelta(xpList, (int)f.Level) / totalLevelDelta), 0, 100);
                    }
                    s.Fellows.Add(new HudFellowEntry(f.CharacterId, f.Name ?? string.Empty, f.Level, pct, f.Health, f.MaxHealth, f.Stamina, f.MaxStamina, f.Mana, f.MaxMana));
                }
            }

            var allegSnap = client.Social.GetAllegiance();
            // retail: gmAllegianceUI rebuilds the vassal list on an update with nothing selected
            if (allegSnap.Updates != shownAllegianceUpdates)
            {
                shownAllegianceUpdates = allegSnap.Updates;
                s.SelectedVassalId = 0;
            }
            s.Vassals.Clear();
            s.Monarch = null;
            s.Patron = null;
            s.WorldTargetInAllegiance = false;
            if (allegSnap.Profile is AllegianceProfile profile && profile.Hierarchy.Monarch is AllegianceData monarchData)
            {
                s.HasAllegiance = true;
                s.AllegianceName = profile.Hierarchy.AllegianceName ?? string.Empty;
                s.TotalMembers = profile.TotalMembers;
                s.TotalVassals = profile.TotalVassals;
                s.Monarch = ToHudAllegianceMember(monarchData);
                if (selectedTargetId == monarchData.CharacterId)
                    s.WorldTargetInAllegiance = true;

                uint patronId = 0;
                AllegianceData selfData = monarchData.CharacterId == selfId ? monarchData : default;
                var foundSelf = monarchData.CharacterId == selfId;
                var recs = profile.Hierarchy.Records;
                if (recs != null)
                {
                    for (var i = 0; i < recs.Count; i++)
                    {
                        var rec = recs[i];
                        if (rec.Data.CharacterId == selectedTargetId)
                            s.WorldTargetInAllegiance = true;
                        if (rec.Data.CharacterId == selfId)
                        {
                            selfData = rec.Data;
                            patronId = rec.TreeParentId;
                            foundSelf = true;
                        }
                        else if (rec.TreeParentId == selfId)
                            s.Vassals.Add(ToHudAllegianceMember(rec.Data));
                    }

                    if (patronId != 0)
                    {
                        if (patronId == monarchData.CharacterId)
                            s.Patron = s.Monarch;
                        else
                            for (var i = 0; i < recs.Count; i++)
                                if (recs[i].Data.CharacterId == patronId)
                                {
                                    s.Patron = ToHudAllegianceMember(recs[i].Data);
                                    break;
                                }
                    }
                }

                // retail: AllegianceHierarchy puts each new vassal first
                s.Vassals.Reverse();
                var rawRank = foundSelf ? selfData.Rank : (ushort)allegSnap.Rank;
                // retail: gmAllegianceUI shows the buffed line whenever the property differs from the real rank and isn't -1
                var rankProperty = ch.GetInt(PropertyInt.AllegianceRank) ?? rawRank;
                var buffedRank = rankProperty == -1 ? rawRank : (ushort)rankProperty;
                var heritage = foundSelf ? selfData.Heritage : (HeritageGroup)(ch.GetInt(PropertyInt.HeritageGroup) ?? 1);
                var gender = foundSelf ? selfData.Gender : (Gender)(ch.GetInt(PropertyInt.Gender) ?? 1);
                s.PlayerRank = rawRank;
                s.PlayerBuffedRank = buffedRank;
                s.PlayerRankTitle = HudSocialState.ResolveAllegianceRankTitle(heritage, gender, rawRank);
                s.PlayerCpTithed = foundSelf ? selfData.CpTithed : 0u;
            }
            else
            {
                s.HasAllegiance = false;
                s.AllegianceName = string.Empty;
                s.TotalMembers = 0;
                s.TotalVassals = 0;
                s.PlayerRank = 0;
                s.PlayerBuffedRank = 0;
                s.PlayerRankTitle = string.Empty;
                s.PlayerCpTithed = 0;
            }

            s.Friends.Clear();
            var rawFriends = client.Social.GetFriends();
            for (var i = 0; i < rawFriends.Length; i++)
            {
                var f = rawFriends[i];
                s.Friends.Add(new HudFriendEntry(f.Id, f.Name ?? string.Empty, f.IsOnline && !f.AppearsOffline));
            }
            s.Friends.Sort((a, b) =>
            {
                var onlineCmp = b.IsOnline.CompareTo(a.IsOnline);
                return onlineCmp != 0 ? onlineCmp : string.CompareOrdinal(a.Name, b.Name);
            });

            s.Squelches.Clear();
            var rawSquelches = client.Social.GetSquelchedCharacters();
            for (var i = 0; i < rawSquelches.Length; i++)
            {
                var sq = rawSquelches[i];
                s.Squelches.Add(new HudSquelchEntry(sq.CharacterId, sq.Info.Name ?? string.Empty, sq.Info.IsAccount));
            }
            s.Squelches.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        }

        private static double LevelXpDelta(List<ulong> xpList, int level)
        {
            if (xpList == null || xpList.Count < 2)
                return 1.0;
            var cur = Math.Clamp(level, 0, xpList.Count - 2);
            var delta = xpList[cur + 1] > xpList[cur] ? xpList[cur + 1] - xpList[cur] : 1ul;
            return delta;
        }

        private static HudAllegianceMember ToHudAllegianceMember(AllegianceData d) =>
            new HudAllegianceMember(
                d.CharacterId,
                d.Name ?? string.Empty,
                HudSocialState.ResolveAllegianceRankTitle(d.Heritage, d.Gender, d.Rank),
                d.Rank,
                d.CpTithed,
                d.Flags.HasFlag(AllegianceIndex.LoggedIn));

        // retail: SkillSystem::InqSkillFormula
        private static string FormatSkillFormula(ACE.DatLoader.Entity.SkillFormula formula)
        {
            if (formula == null)
                return string.Empty;

            var first = formula.X >= 1 && formula.Attr1 != 0;
            var second = formula.Y >= 1 && formula.Attr2 != 0;
            if (!first && !second)
                return string.Empty;

            static string Term(uint times, uint attribute) =>
                times > 1 ? $"({times} x {(PropertyAttribute)attribute})" : ((PropertyAttribute)attribute).ToString();

            var sum = first && second ? $"({Term(formula.X, formula.Attr1)} + {Term(formula.Y, formula.Attr2)})"
                : first ? Term(formula.X, formula.Attr1)
                : Term(formula.Y, formula.Attr2);
            var divisor = formula.Z != 1 ? $" / {formula.Z}" : string.Empty;
            var bonus = formula.W != 0 ? $"+{formula.W}" : string.Empty;
            return $"( {sum}{divisor}{bonus} )";
        }

        private static int RoundHalfUp(double value) => (int)Math.Floor(value + 0.5);

        public static AppraisalData ToAppraisalData(GameEventIdentifyObjectResponse appraisal, KnownObject known, CharacterState viewer = null)
        {
            var ints = new Dictionary<PropertyInt, int>();
            foreach (var entry in appraisal.Ints ?? [])
                ints[entry.Property] = entry.Value;
            var strings = new Dictionary<PropertyString, string>();
            foreach (var entry in appraisal.Strings ?? [])
                strings[entry.Property] = entry.Value;

            var weenie = known?.Weenie;
            var flags = weenie?.ObjectFlags ?? 0;
            var isCreature = appraisal.Creature.HasValue || ((weenie?.Type ?? 0) & ItemType.Creature) != 0;
            var title = ints.TryGetValue(PropertyInt.CharacterTitleId, out var titleId) && titleId > 0
                ? HudCharacterSheetState.ResolveTitleName((uint)titleId)
                : null;
            var heritage = ints.GetValueOrDefault(PropertyInt.HeritageGroup);
            var gender = ints.GetValueOrDefault(PropertyInt.Gender);
            var species = ints.TryGetValue(PropertyInt.CreatureType, out var creatureType) && creatureType > 0
                ? AppraisalSystem.CreatureName(creatureType)
                : null;

            // A character's panel is titled with its allegiance rank title.
            var name = strings.GetValueOrDefault(PropertyString.GearPlatingName) ?? weenie?.Name
                ?? strings.GetValueOrDefault(PropertyString.Name) ?? $"Object 0x{appraisal.ObjectId:X8}";
            var rank = ints.GetValueOrDefault(PropertyInt.AllegianceRank);
            if (isCreature && rank > 0)
            {
                var rankTitle = HudSocialState.ResolveAllegianceRankTitle((HeritageGroup)heritage, gender > 0 ? (Gender)gender : Gender.Male, (ushort)rank);
                if (!string.IsNullOrWhiteSpace(rankTitle))
                    name = $"{rankTitle} {name}";
            }

            var data = new AppraisalData
            {
                ObjectId = appraisal.ObjectId,
                Kind = isCreature ? AppraisalKind.Creature : AppraisalKind.Item,
                Name = name,
                PluralName = strings.ContainsKey(PropertyString.GearPlatingName) ? null : known?.PluralName,
                StackSize = Math.Max(1, (int)(known?.StackSize ?? 1)),
                AppraisalFailed = !appraisal.Success,
                Appraisal = appraisal,
                Object = weenie,
                ShieldSkill = viewer != null ? (int)ComputeEffectiveSkill(viewer, Skill.Shield, fallback: 0u) : 0,
                ShieldAdvancement = viewer?.GetSkill(Skill.Shield)?.Advancement ?? SkillAdvancementClass.Untrained,
                Inscription = strings.GetValueOrDefault(PropertyString.Inscription),
                ScribeName = strings.GetValueOrDefault(PropertyString.ScribeName),
                IsInscribable = (flags & ObjectDescriptionFlag.Inscribable) != 0,
                IsCreature = isCreature,
                IsPlayer = (flags & ObjectDescriptionFlag.Player) != 0,
                IsCharacterPage = appraisal.Creature.HasValue && (strings.ContainsKey(PropertyString.Template) || ints.ContainsKey(PropertyInt.CharacterTitleId)),
                Level = ints.TryGetValue(PropertyInt.Level, out var level) ? level : null,
                Species = species,
                Heritage = string.Join(" ", new[]
                {
                    gender > 0 ? AppraisalSystem.GenderName(gender) : null,
                    heritage > 0 ? AppraisalSystem.HeritageName(heritage) : species
                }.Where(part => !string.IsNullOrEmpty(part))),
                Profession = !string.IsNullOrEmpty(title) ? title : strings.GetValueOrDefault(PropertyString.Template),
                AllegianceName = rank > 0 ? strings.GetValueOrDefault(PropertyString.AllegianceName) : null,
                IsPlayerKillerLite = (flags & ObjectDescriptionFlag.PkLiteStatus) != 0,
                PkStatusText = (flags & ObjectDescriptionFlag.PlayerKiller) != 0 ? "Player Killer"
                    : (flags & ObjectDescriptionFlag.PkLiteStatus) != 0 ? "Player Killer Lite" : "Non-Player Killer"
            };

            if (isCreature)
                CreatureExamineText.Fill(data, appraisal, viewer?.GetInt(PropertyInt.Faction1Bits) ?? 0);
            return data;
        }
    }
}
