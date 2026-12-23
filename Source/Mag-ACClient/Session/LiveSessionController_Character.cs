using System;
using System.Collections.Generic;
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
            appraisalTask = client.AppraiseAsync(objectId, shutdownCts.Token);
            _ = appraisalTask.ContinueWith(t => log.LogError(t.Exception, "The appraisal failed"), TaskContinuationOptions.OnlyOnFaulted);
        }

        private void PollAppraisalResult()
        {
            if (appraisalTask == null || !appraisalTask.IsCompleted)
                return;

            var task = appraisalTask;
            var targetId = appraisalTargetId;
            appraisalTask = null;
            if (task.IsFaulted || task.IsCanceled || hud == null)
                return;

            client.Objects.TryGet(targetId, out var known);
            var examData = ToAppraisalData(task.Result, known, client?.Character);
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
            var heritageId = (uint)Math.Max(0, ch.GetInt(PropertyInt.HeritageGroup) ?? 1);
            var genderId = ch.GetInt(PropertyInt.Gender) ?? 1;
            var allegRank = Math.Max(0, ch.GetInt(PropertyInt.AllegianceRank) ?? 0);
            var rankTitle = allegRank > 0
                ? HudSocialState.ResolveAllegianceRankTitle((HeritageGroup)heritageId, (Gender)genderId, (ushort)allegRank)
                : string.Empty;
            // Retail gmStatManagementUI::UpdateCharacterInfo prefixes character name with AllegianceData::GetFullName rank title.
            sheet.Name = !string.IsNullOrWhiteSpace(rankTitle) ? $"{rankTitle} {baseName}" : baseName;
            var heritageName = charGenTable != null && charGenTable.HeritageGroups.TryGetValue(heritageId, out var hg)
                ? hg.Name
                : ((HeritageGroup)heritageId).ToString();
            var genderName = genderId == 2 ? "Female" : "Male";
            sheet.HeritageGenderText = $"{genderName} {heritageName}";

            sheet.DisplayTitleId = ch.DisplayTitle;
            sheet.DisplayTitleName = HudCharacterSheetState.ResolveTitleName(ch.DisplayTitle);
            // Retail gmStatManagementUI::UpdatePKStatus checks ACCWeenieObject PK/PKL flags (and PropertyInt.PlayerKillerStatus fallback).
            sheet.PkStatusText = IsPlayerCurrentlyPk()
                ? "Player Killer"
                : IsPlayerCurrentlyPkLite()
                    ? "Player Killer Lite"
                    : "Non-Player Killer";

            sheet.Level = ch.GetInt(PropertyInt.Level) ?? 1;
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
            var attrOrder = new (PropertyAttribute Attr, string Name)[]
            {
                (PropertyAttribute.Strength, "Strength"),
                (PropertyAttribute.Endurance, "Endurance"),
                (PropertyAttribute.Coordination, "Coordination"),
                (PropertyAttribute.Quickness, "Quickness"),
                (PropertyAttribute.Focus, "Focus"),
                (PropertyAttribute.Self, "Self")
            };
            var attrTable = xpTable?.AttributeXpList;
            var attrMaxRanks = attrTable != null && attrTable.Count > 0 ? attrTable.Count - 1 : 190;
            foreach (var (attr, label) in attrOrder)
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
                    baseVal, effVal, effVal, ranks, xpSpent, cost1, cost10, attrMaxRanks, tone, string.Empty,
                    VitaeDelta: 0, BuffDelta: buffDelta));
            }

            var vitals = ComputeVitals(ch);
            var endRaw = GetRawAttribute(ch, PropertyAttribute.Endurance, 10);
            var selfRaw = GetRawAttribute(ch, PropertyAttribute.Self, 10);
            var endEff = GetEffectiveAttribute(ch, PropertyAttribute.Endurance, 10);
            var selfEff = GetEffectiveAttribute(ch, PropertyAttribute.Self, 10);
            var vitalTable = xpTable?.VitalXpList;
            var vitalMaxRanks = vitalTable != null && vitalTable.Count > 0 ? vitalTable.Count - 1 : 196;
            var gearMaxHp = Math.Max(0, ch.GetInt(PropertyInt.GearMaxHealth) ?? 0);
            var enlightenment = Math.Max(0, ch.GetInt(PropertyInt.Enlightenment) ?? 0);
            var vitalDefs = new (PropertyAttribute2nd Vital, string Name, VitalState? State, int RawBaseAttr, int EffBaseAttr, int Cur, int Max)[]
            {
                (PropertyAttribute2nd.MaxHealth, "Health", ch.Health, (endRaw + 1) / 2 + gearMaxHp + 2 * enlightenment, (endEff + 1) / 2 + gearMaxHp + 2 * enlightenment, vitals.Health, vitals.MaxHealth),
                (PropertyAttribute2nd.MaxStamina, "Stamina", ch.Stamina, endRaw, endEff, vitals.Stamina, vitals.MaxStamina),
                (PropertyAttribute2nd.MaxMana, "Mana", ch.Mana, selfRaw, selfEff, vitals.Mana, vitals.MaxMana)
            };
            foreach (var (vital, label, st, rawBaseAttr, effBaseAttr, cur, max) in vitalDefs)
            {
                var ranks = st.HasValue ? (int)st.Value.Ranks : 0;
                var xpSpent = st.HasValue ? st.Value.ExperienceSpent : 0u;
                var innateAndRanks = st.HasValue ? (int)st.Value.Initial + ranks : 0;
                var baseMax = rawBaseAttr + innateAndRanks;
                var effPreVitaeBase = st.HasValue ? effBaseAttr + innateAndRanks : 100;
                var maxNoVitae = ApplyVitalModifiers(ch, vital, effPreVitaeBase, applyVitae: false);
                var vitaeDelta = max - maxNoVitae;
                var buffDelta = maxNoVitae - baseMax;
                var cost1 = HudCharacterSheetState.ComputeXpCost(vitalTable, ranks, xpSpent, 1, out _);
                var cost10 = HudCharacterSheetState.ComputeXpCost(vitalTable, ranks, xpSpent, 10, out _);
                var tone = buffDelta > 0 ? HudStatTone.Buffed : buffDelta < 0 ? HudStatTone.Debuffed : HudStatTone.Base;
                sheet.Attributes.Add(new HudAttributeEntry(
                    (uint)vital, true, label, HudCharacterSheetState.ResolveStatIcon(true, (uint)vital),
                    baseMax, max, cur, ranks, xpSpent, cost1, cost10, vitalMaxRanks, tone, string.Empty,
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
                    var adv = st?.Advancement ?? SkillAdvancementClass.Untrained;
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
                    var effSkillNoVitae = (int)ComputeEffectiveSkill(ch, skillEnum, fallback: (uint)Math.Max(0, baseSkill), applyVitae: false);
                    var vitaeDelta = effSkill - effSkillNoVitae;
                    var buffDelta = effSkillNoVitae - baseSkill;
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
                titlesTmp.Add(new HudTitleEntry(rawTitles[i], HudCharacterSheetState.ResolveTitleName(rawTitles[i])));
            titlesTmp.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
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
                loadRatio,
                hud.Social.HasAllegiance ? hud.Social.PlayerRankTitle : null,
                sheet.Name);
        }

        private void SyncSocialState()
        {
            if (client == null || hud == null)
                return;

            var s = hud.Social;
            var ch = client.Character;
            var selfId = client.Objects.PlayerId;
            s.SelfId = selfId;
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
            if (hud.ActiveTalkFocus == HudChatTalkFocus.TellSelected && !s.IsWorldTargetPlayer)
                hud.SetTalkFocus(HudChatTalkFocus.Say);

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

                s.Vassals.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                var rawRank = foundSelf ? selfData.Rank : (ushort)allegSnap.Rank;
                var buffedRank = (ushort)Math.Max(rawRank, ch.GetInt(PropertyInt.AllegianceRank) ?? rawRank);
                var heritage = foundSelf ? selfData.Heritage : (HeritageGroup)(ch.GetInt(PropertyInt.HeritageGroup) ?? 1);
                var gender = foundSelf ? selfData.Gender : (Gender)(ch.GetInt(PropertyInt.Gender) ?? 1);
                s.PlayerRank = rawRank;
                s.PlayerBuffedRank = buffedRank;
                s.PlayerRankTitle = HudSocialState.ResolveAllegianceRankTitle(heritage, gender, buffedRank);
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
                return onlineCmp != 0 ? onlineCmp : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            s.Squelches.Clear();
            var rawSquelches = client.Social.GetSquelchedCharacters();
            for (var i = 0; i < rawSquelches.Length; i++)
            {
                var sq = rawSquelches[i];
                s.Squelches.Add(new HudSquelchEntry(sq.CharacterId, sq.Info.Name ?? string.Empty, sq.Info.IsAccount));
            }
            s.Squelches.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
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

        private static string FormatSkillFormula(ACE.DatLoader.Entity.SkillFormula formula)
        {
            if (formula == null || formula.Z == 0)
                return string.Empty;

            var parts = new List<string>(2);
            if (formula.Attr1 != 0 && formula.X != 0)
                parts.Add(ShortAttributeName((PropertyAttribute)formula.Attr1));
            if (formula.Attr2 != 0 && formula.Y != 0)
                parts.Add(ShortAttributeName((PropertyAttribute)formula.Attr2));
            if (parts.Count == 0)
                return string.Empty;

            var num = string.Join(" + ", parts);
            return formula.Z > 1 ? $"({num}) / {formula.Z}" : num;
        }

        private static string ShortAttributeName(PropertyAttribute attr) => attr switch
        {
            PropertyAttribute.Strength => "Str",
            PropertyAttribute.Endurance => "End",
            PropertyAttribute.Coordination => "Coord",
            PropertyAttribute.Quickness => "Quick",
            PropertyAttribute.Focus => "Focus",
            PropertyAttribute.Self => "Self",
            _ => attr.ToString()
        };

        private static int RoundHalfUp(double value) => (int)Math.Floor(value + 0.5);

        public static AppraisalData ToAppraisalData(GameEventIdentifyObjectResponse appraisal, KnownObject known, CharacterState viewer = null)
        {
            var ints = new Dictionary<PropertyInt, int>();
            if (appraisal.Ints != null)
                foreach (var entry in appraisal.Ints)
                    ints[entry.Property] = entry.Value;

            var int64s = new Dictionary<PropertyInt64, long>();
            if (appraisal.Int64s != null)
                foreach (var entry in appraisal.Int64s)
                    int64s[entry.Property] = entry.Value;

            var bools = new Dictionary<PropertyBool, bool>();
            if (appraisal.Bools != null)
                foreach (var entry in appraisal.Bools)
                    bools[entry.Property] = entry.Value;

            var floats = new Dictionary<PropertyFloat, double>();
            if (appraisal.Floats != null)
                foreach (var entry in appraisal.Floats)
                    floats[entry.Property] = entry.Value;

            var strings = new Dictionary<PropertyString, string>();
            if (appraisal.Strings != null)
                foreach (var entry in appraisal.Strings)
                    strings[entry.Property] = entry.Value;

            var dataIds = new Dictionary<PropertyDataId, uint>();
            if (appraisal.DataIds != null)
                foreach (var entry in appraisal.DataIds)
                    dataIds[entry.Property] = entry.Value;

            var hasWeenie = known != null;
            var weenie = hasWeenie ? known.Weenie : default;
            var validLocs = weenie.ValidLocations ?? EquipMask.None;
            var isCreature = appraisal.Creature.HasValue || (hasWeenie && (weenie.Type & ItemType.Creature) != 0);
            var isPlayer = hasWeenie && weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Player);

            var combinedImbue = (ints.TryGetValue(PropertyInt.ImbuedEffect, out var im1) ? (ImbuedEffectType)im1 : ImbuedEffectType.Undef)
                | (ints.TryGetValue(PropertyInt.ImbuedEffect2, out var im2) ? (ImbuedEffectType)im2 : ImbuedEffectType.Undef)
                | (ints.TryGetValue(PropertyInt.ImbuedEffect3, out var im3) ? (ImbuedEffectType)im3 : ImbuedEffectType.Undef)
                | (ints.TryGetValue(PropertyInt.ImbuedEffect4, out var im4) ? (ImbuedEffectType)im4 : ImbuedEffectType.Undef)
                | (ints.TryGetValue(PropertyInt.ImbuedEffect5, out var im5) ? (ImbuedEffectType)im5 : ImbuedEffectType.Undef);
            var isManaStone = hasWeenie && (weenie.Type & ItemType.ManaStone) != 0;
            var hasAllowedWielderOrActivator = (bools.TryGetValue(PropertyBool.AppraisalHasAllowedWielder, out var aw) && aw)
                || (bools.TryGetValue(PropertyBool.AppraisalHasAllowedActivator, out var aa) && aa);
            var baseName = (hasWeenie ? weenie.Name : null) ?? strings.GetValueOrDefault(PropertyString.Name) ?? $"Object 0x{appraisal.ObjectId:X8}";
            var allegRank = ints.TryGetValue(PropertyInt.AllegianceRank, out var arVal) ? arVal : 0;
            var targetHeritage = ints.TryGetValue(PropertyInt.HeritageGroup, out var hgVal) && hgVal > 0 ? (HeritageGroup)hgVal : HeritageGroup.Invalid;
            var targetGender = ints.TryGetValue(PropertyInt.Gender, out var genVal) && genVal > 0 ? (Gender)genVal : Gender.Male;
            var displayName = baseName;
            if (isPlayer && allegRank > 0)
            {
                var rankTitle = HudSocialState.ResolveAllegianceRankTitle(targetHeritage, targetGender, (ushort)allegRank);
                if (!string.IsNullOrWhiteSpace(rankTitle))
                    displayName = $"{rankTitle} {baseName}";
            }

            int? effectiveShieldLevel = null;
            if (validLocs.HasFlag(EquipMask.Shield) && ints.TryGetValue(PropertyInt.ArmorLevel, out var shieldAl))
            {
                if (viewer != null)
                {
                    var shSkill = viewer.GetSkill(Skill.Shield);
                    var adv = shSkill?.Advancement ?? SkillAdvancementClass.Untrained;
                    var effSkill = (int)ComputeEffectiveSkill(viewer, Skill.Shield, fallback: 0u);
                    if (adv < SkillAdvancementClass.Trained)
                        effSkill /= 2;
                    effectiveShieldLevel = Math.Min(effSkill, shieldAl);
                }
                else
                    effectiveShieldLevel = 0;
            }

            var resolvedCharTitle = ints.TryGetValue(PropertyInt.CharacterTitleId, out var charTitleId) && charTitleId > 0
                ? HudCharacterSheetState.ResolveTitleName((uint)charTitleId)
                : null;
            var data = new AppraisalData
            {
                ObjectId = appraisal.ObjectId,
                Kind = isCreature ? AppraisalKind.Creature : AppraisalKind.Item,
                Name = displayName,
                StackSize = hasWeenie ? Math.Max(1, (int)known.StackSize) : 1,
                AppraisalFailed = !appraisal.Success,
                Value = ints.TryGetValue(PropertyInt.Value, out var val) ? val : (hasWeenie && weenie.Value is uint wVal && wVal > 0 ? (int)wVal : null),
                Burden = ints.TryGetValue(PropertyInt.EncumbranceVal, out var burden) ? burden : (hasWeenie && weenie.Burden is ushort wBurden && wBurden > 0 ? wBurden : null),
                Workmanship = ints.TryGetValue(PropertyInt.ItemWorkmanship, out var itemWm) && itemWm > 0
                    ? (ints.TryGetValue(PropertyInt.NumItemsInMaterial, out var numMat) && numMat > 1 ? (double)itemWm / numMat : (double)itemWm)
                    : (hasWeenie ? weenie.Workmanship : null),
                SalvagedFromCount = ints.TryGetValue(PropertyInt.NumItemsInMaterial, out var salvCount) && salvCount > 0 ? salvCount : null,
                MaterialName = ints.TryGetValue(PropertyInt.MaterialType, out var mat) && mat > 0 ? ((MaterialType)mat).ToString() : null,
                TinkerCount = ints.TryGetValue(PropertyInt.NumTimesTinkered, out var tinks) && tinks > 0 ? tinks : null,
                TinkerName = strings.GetValueOrDefault(PropertyString.TinkerName),
                ImbuerName = strings.GetValueOrDefault(PropertyString.ImbuerName),
                EquipmentSetName = ints.TryGetValue(PropertyInt.EquipmentSetId, out var setId) && setId > 0 ? ((EquipmentSet)setId).ToString() : null,
                ArmorLevel = ints.TryGetValue(PropertyInt.ArmorLevel, out var al) ? al : null,
                ArmorLevelTone = ResolveHighlightTone(appraisal.ArmorEnchantments is ArmorHighlight armorLevelHi && armorLevelHi.Highlights.HasFlag(ArmorMask.ArmorLevel), appraisal.ArmorEnchantments?.Colors.HasFlag(ArmorMask.ArmorLevel) ?? false),
                CoverageText = FormatArmorCoverage(validLocs),
                IsShield = validLocs.HasFlag(EquipMask.Shield),
                ShieldLevel = ints.TryGetValue(PropertyInt.ArmorLevel, out var sl) && validLocs.HasFlag(EquipMask.Shield) ? sl : null,
                EffectiveShieldLevel = effectiveShieldLevel,
                IsMissileLauncher = validLocs.HasFlag(EquipMask.MissileWeapon),
                IsMissileAmmo = validLocs.HasFlag(EquipMask.MissileAmmo),
                AmmoType = hasWeenie && weenie.AmmoType is AmmoType wAmmo && wAmmo != AmmoType.None
                    ? (int)wAmmo
                    : (ints.TryGetValue(PropertyInt.AmmoType, out var iAmmo) && iAmmo != 0 ? iAmmo : null),
                WeaponSubtypeName = ints.TryGetValue(PropertyInt.WeaponType, out var wType) ? FormatWeaponSubtype(wType) : null,
                ImbuedEffect = combinedImbue,
                ResistanceCleaving = ints.TryGetValue(PropertyInt.ResistanceModifierType, out var rc) ? (DamageType)rc : DamageType.Undef,
                HasCrushingBlow = floats.TryGetValue(PropertyFloat.CriticalMultiplier, out var cbF) && cbF > 0,
                HasBitingStrike = floats.TryGetValue(PropertyFloat.CriticalFrequency, out var bsF) && bsF > 0,
                HasArmorCleaving = floats.TryGetValue(PropertyFloat.IgnoreArmor, out var acF) && acF > 0,
                IsDyeable = bools.TryGetValue(PropertyBool.Dyable, out var dye) && dye,
                IsUnique = ints.TryGetValue(PropertyInt.Unique, out var uniq) && uniq > 0,
                HasMultiStrike = ints.TryGetValue(PropertyInt.AttackType, out var atkType) && ((AttackType)atkType & (AttackType.MultiStrike | AttackType.DoubleSlash | AttackType.TripleSlash | AttackType.DoubleThrust | AttackType.TripleThrust)) != 0,
                HasCleave = ints.TryGetValue(PropertyInt.Cleaving, out var cleave) && cleave > 0,
                CastOnStrikeSpellName = dataIds.TryGetValue(PropertyDataId.ProcSpell, out var procId) && procId != 0 && DatManager.PortalDat?.SpellTable?.Spells.TryGetValue(procId, out var procSb) == true ? procSb.Name : null,
                CooldownDuration = floats.TryGetValue(PropertyFloat.CooldownDuration, out var cdDur) && cdDur > 0 ? cdDur : null,
                MinLevel = ints.TryGetValue(PropertyInt.MinLevel, out var minLvl) && minLvl > 0 ? minLvl : null,
                MaxLevel = ints.TryGetValue(PropertyInt.MaxLevel, out var maxLvl) && maxLvl > 0 ? maxLvl : null,
                SpellDamageType = ints.TryGetValue(PropertyInt.DamageType, out var sDmgType) ? (DamageType)sDmgType : DamageType.Undef,
                FlatElementalDamageBonus = ints.TryGetValue(PropertyInt.ElementalDamageBonus, out var flatElem) && flatElem != 0 ? flatElem : null,
                GearVitality = ints.TryGetValue(PropertyInt.GearMaxHealth, out var gearVit) && gearVit != 0 ? gearVit : null,
                ManaStoneStoredMana = isManaStone && ints.TryGetValue(PropertyInt.ItemCurMana, out var msMana) ? msMana : null,
                ManaStoneEfficiency = isManaStone && floats.TryGetValue(PropertyFloat.ItemEfficiency, out var msEff) ? msEff : null,
                ManaStoneDestroyChance = isManaStone && floats.TryGetValue(PropertyFloat.ManaStoneDestroyChance, out var msDest) ? msDest : null,
                SlayerCreatureName = ints.TryGetValue(PropertyInt.SlayerCreatureType, out var slayer) && slayer > 0 ? ((CreatureType)slayer).ToString() : null,
                SlayerBonus = floats.TryGetValue(PropertyFloat.SlayerDamageBonus, out var slayerBonus) && slayerBonus > 0 ? slayerBonus : null,
                IsAttuned = ints.TryGetValue(PropertyInt.Attuned, out var att) && att > 0,
                IsBonded = ints.TryGetValue(PropertyInt.Bonded, out var bond) && bond > 0,
                IsIvoryable = bools.TryGetValue(PropertyBool.Ivoryable, out var ivory) && ivory,
                IsRetained = bools.TryGetValue(PropertyBool.Retained, out var ret) && ret,
                IsUnenchantable = ints.TryGetValue(PropertyInt.ResistMagic, out var resMagic) && resMagic >= 9999,
                CannotBeSold = bools.TryGetValue(PropertyBool.IsSellable, out var sellable) && !sellable,
                RareId = ints.TryGetValue(PropertyInt.RareId, out var rareId) && rareId > 0 ? rareId : null,
                HasRareTimer = bools.TryGetValue(PropertyBool.RareUsesTimer, out var rareTimer) && rareTimer,
                ManaCurrent = !isManaStone && ints.TryGetValue(PropertyInt.ItemCurMana, out var mCur) ? mCur : null,
                ManaMax = !isManaStone && ints.TryGetValue(PropertyInt.ItemMaxMana, out var mMax) ? mMax : null,
                ManaRate = floats.TryGetValue(PropertyFloat.ManaRate, out var mRate) ? mRate : null,
                ItemManaCost = ints.TryGetValue(PropertyInt.ItemManaCost, out var iManaCost) ? iManaCost : null,
                Spellcraft = ints.TryGetValue(PropertyInt.ItemSpellcraft, out var sc) ? sc : null,
                HealKitSkillBonus = hasWeenie && weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Healer) && ints.TryGetValue(PropertyInt.BoostValue, out var healBoost) ? healBoost : null,
                BoostText = hasWeenie && !weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Healer) && ints.TryGetValue(PropertyInt.BoosterEnum, out var boostEnum) && ints.TryGetValue(PropertyInt.BoostValue, out var boostVal) && boostVal != 0
                    ? $"Restores {boostVal} {(PropertyAttribute2nd)boostEnum} when used." : null,
                HookText = appraisal.Hook is HookProfile hp && hp.Flags != 0 ? $"Usable on housing hooks ({hp.Flags})." : null,
                UsesRemaining = ints.TryGetValue(PropertyInt.Structure, out var appUse) ? appUse : (hasWeenie && weenie.Structure is ushort curUse && (weenie.MaxStructure ?? 0) > 0 ? curUse : null),
                UsesMax = ints.TryGetValue(PropertyInt.MaxStructure, out var appMaxUse) ? appMaxUse : (hasWeenie && weenie.MaxStructure is ushort maxUse && maxUse > 0 ? maxUse : null),
                LockpickDifficulty = ints.TryGetValue(PropertyInt.ResistLockpick, out var lockDiff) && lockDiff > 0 ? lockDiff : null,
                ItemsCapacity = hasWeenie && (weenie.ItemsCapacity ?? 0) > 0 ? weenie.ItemsCapacity : null,
                ContainersCapacity = hasWeenie && (weenie.ContainersCapacity ?? 0) > 0 ? weenie.ContainersCapacity : null,
                CraftsmanName = hasAllowedWielderOrActivator ? null : strings.GetValueOrDefault(PropertyString.CraftsmanName),
                LifespanRemaining = ints.TryGetValue(PropertyInt.RemainingLifespan, out var remLife) ? remLife : (ints.TryGetValue(PropertyInt.Lifespan, out var life) ? life : null),
                PortalDestination = strings.GetValueOrDefault(PropertyString.AppraisalPortalDestination),
                ShortDescription = strings.GetValueOrDefault(PropertyString.ShortDesc),
                Description = strings.GetValueOrDefault(PropertyString.LongDesc),
                Inscription = strings.GetValueOrDefault(PropertyString.Inscription),
                ScribeName = strings.GetValueOrDefault(PropertyString.ScribeName),
                IsInscribable = hasWeenie && weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.Inscribable),
                IsCreature = isCreature,
                IsPlayer = isPlayer,
                Level = ints.TryGetValue(PropertyInt.Level, out var lvl) ? lvl : null,
                Species = ints.TryGetValue(PropertyInt.CreatureType, out var ct) && ct > 0 ? ((CreatureType)ct).ToString() : null,
                Heritage = targetHeritage != HeritageGroup.Invalid ? targetHeritage.ToString() : null,
                Profession = !string.IsNullOrEmpty(resolvedCharTitle) ? resolvedCharTitle : strings.GetValueOrDefault(PropertyString.Template),
                AllegianceName = allegRank > 0 ? strings.GetValueOrDefault(PropertyString.AllegianceName) : null,
                IsPlayerKillerLite = hasWeenie && weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.PkLiteStatus),
                PkStatusText = hasWeenie && weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.PlayerKiller)
                    ? "Player Killer"
                    : hasWeenie && weenie.ObjectFlags.HasFlag(ObjectDescriptionFlag.PkLiteStatus) ? "Player Killer Lite" : "Non-Player Killer",
                ShowUnenchantableLegend = ints.TryGetValue(PropertyInt.ResistMagic, out var resMagic2) && resMagic2 >= 9999
            };

            // Retail EoR 11.6096 ItemExamineUI::Appraisal_ShowRatings (14 gear ratings).
            AddGearRating(data.GearRatings, ints, PropertyInt.GearDamage, "Dam");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearDamageResist, "Dam Resist");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearCrit, "Crit");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearCritDamage, "Crit Dam");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearCritResist, "Crit Resist");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearCritDamageResist, "Crit Dam Resist");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearOverpower, "Overpower%");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearOverpowerResist, "Overpower Reduction%");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearPKDamageRating, "PK Dam");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearPKDamageResistRating, "PK Dam Resist");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearHealingBoost, "Heal Boost");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearNetherResist, "Nether Resist");
            AddGearRating(data.GearRatings, ints, PropertyInt.GearLifeResist, "Life Resist");

            if (ints.TryGetValue(PropertyInt.ItemMaxLevel, out var itemMaxLvl) && itemMaxLvl > 0
                && int64s.TryGetValue(PropertyInt64.ItemBaseXp, out var itemBaseXp) && itemBaseXp > 0
                && ints.TryGetValue(PropertyInt.ItemXpStyle, out var itemXpStyleInt) && itemXpStyleInt > 0)
            {
                var itemTotalXp = int64s.TryGetValue(PropertyInt64.ItemTotalXp, out var totalXp) ? Math.Max(0L, totalXp) : 0L;
                var xpStyle = (ItemXpStyle)itemXpStyleInt;
                var curItemLevel = ComputeItemLevel((ulong)itemTotalXp, (ulong)itemBaseXp, itemMaxLvl, xpStyle);
                data.ItemLevel = curItemLevel;
                data.ItemXp = itemTotalXp;
                data.ItemMaxXp = (long)ComputeItemLevelTotalXp(Math.Min(curItemLevel + 1, itemMaxLvl), (ulong)itemBaseXp, itemMaxLvl, xpStyle);
            }

            AddWieldRequirementSlot(data, ints, PropertyInt.WieldRequirements, PropertyInt.WieldSkillType, PropertyInt.WieldDifficulty, isPrimarySlot: true);
            AddWieldRequirementSlot(data, ints, PropertyInt.WieldRequirements2, PropertyInt.WieldSkillType2, PropertyInt.WieldDifficulty2, isPrimarySlot: false);
            AddWieldRequirementSlot(data, ints, PropertyInt.WieldRequirements3, PropertyInt.WieldSkillType3, PropertyInt.WieldDifficulty3, isPrimarySlot: false);
            AddWieldRequirementSlot(data, ints, PropertyInt.WieldRequirements4, PropertyInt.WieldSkillType4, PropertyInt.WieldDifficulty4, isPrimarySlot: false);

            if (ints.TryGetValue(PropertyInt.ItemDifficulty, out var actLore) && actLore > 0)
                data.ActivationRequirements.Add($"Activation requires Arcane Lore: {actLore}");
            if (ints.TryGetValue(PropertyInt.ItemSkillLevelLimit, out var skillLvlLim) && skillLvlLim > 0)
            {
                if (ints.TryGetValue(PropertyInt.AppraisalItemSkill, out var appSkill) && appSkill > 0)
                    data.ActivationRequirements.Add($"Activation requires {(Skill)appSkill}: {skillLvlLim}");
                else if (dataIds.TryGetValue(PropertyDataId.ItemSkillLimit, out var skillLim) && skillLim > 0)
                    data.ActivationRequirements.Add($"Activation requires {(Skill)skillLim}: {skillLvlLim}");
            }

            var rh = appraisal.ResistEnchantments;
            if (floats.TryGetValue(PropertyFloat.WeaponDefense, out var meleeDef))
                data.MeleeDefenseBonus = meleeDef;
            if (floats.TryGetValue(PropertyFloat.WeaponMagicDefense, out var magicDef))
                data.MagicDefenseBonus = magicDef;
            if (floats.TryGetValue(PropertyFloat.WeaponMissileDefense, out var missileDef))
                data.MissileDefenseBonus = missileDef;
            if (floats.TryGetValue(PropertyFloat.ManaConversionMod, out var manaConv))
            {
                data.ManaConversionBonus = manaConv;
                data.ManaConversionBonusTone = ResolveHighlightTone(rh is ResistHighlight r1 && r1.Highlights.HasFlag(ResistMask.ManaConversionMod), rh?.Colors.HasFlag(ResistMask.ManaConversionMod) ?? false);
            }
            if (floats.TryGetValue(PropertyFloat.ElementalDamageMod, out var elemMod))
            {
                data.ElementalDamageBonus = elemMod;
                data.ElementalDamageBonusTone = ResolveHighlightTone(rh is ResistHighlight r2 && r2.Highlights.HasFlag(ResistMask.ElementalDamageMod), rh?.Colors.HasFlag(ResistMask.ElementalDamageMod) ?? false);
            }

            if (appraisal.Weapon is WeaponProfile w)
            {
                var wh = appraisal.WeaponEnchantments;
                data.WeaponSkillName = w.Skill != Skill.None ? w.Skill.ToString() : null;
                data.MaxDamage = (int)w.Damage;
                data.DamageVariance = w.DamageVariance;
                data.DamageType = w.DamageType;
                data.WeaponTime = (int)w.Time;
                data.AttackBonus = w.Offense;
                data.WeaponDamageMod = w.DamageModifier;
                if (data.IsMissileLauncher && w.MaxVelocity > 0.0)
                {
                    var yds = Math.Min(85.0, w.MaxVelocity * w.MaxVelocity * 0.1020408163265306 * 1.094);
                    data.MissileRangeYards = yds >= 10.0 ? (int)yds - ((int)yds % 5) : (int)Math.Ceiling(yds);
                    data.MissileRangeEstimated = w.MaxVelocityEstimated != 0;
                }
                var dmgHi = wh is WeaponHighlight h && (h.Highlights.HasFlag(WeaponMask.Damage) || h.Highlights.HasFlag(WeaponMask.DamageVariance));
                var dmgGood = wh is WeaponHighlight hGood && (hGood.Colors.HasFlag(WeaponMask.Damage) || hGood.Colors.HasFlag(WeaponMask.DamageVariance));
                data.DamageTone = ResolveHighlightTone(dmgHi, dmgGood);
                data.SpeedTone = ResolveHighlightTone(wh is WeaponHighlight h2 && h2.Highlights.HasFlag(WeaponMask.Speed), wh?.Colors.HasFlag(WeaponMask.Speed) ?? false);
                data.AttackBonusTone = ResolveHighlightTone(wh is WeaponHighlight h3 && h3.Highlights.HasFlag(WeaponMask.AttackSkill), wh?.Colors.HasFlag(WeaponMask.AttackSkill) ?? false);
                data.MeleeDefenseBonusTone = ResolveHighlightTone(wh is WeaponHighlight h4 && h4.Highlights.HasFlag(WeaponMask.MeleeDefense), wh?.Colors.HasFlag(WeaponMask.MeleeDefense) ?? false);
                data.WeaponDamageModTone = ResolveHighlightTone(wh is WeaponHighlight h5 && h5.Highlights.HasFlag(WeaponMask.DamageMod), wh?.Colors.HasFlag(WeaponMask.DamageMod) ?? false);
            }

            if (appraisal.Armor is ArmorProfile ap)
            {
                var armorHi = appraisal.ArmorEnchantments;
                var baseAl = data.ArmorLevel ?? 0;
                AddArmorProt(data.ArmorProtections, "Slashing", ap.Slashing, baseAl, armorHi, ArmorMask.SlashingProtection);
                AddArmorProt(data.ArmorProtections, "Piercing", ap.Piercing, baseAl, armorHi, ArmorMask.PiercingProtection);
                AddArmorProt(data.ArmorProtections, "Bludgeoning", ap.Bludgeoning, baseAl, armorHi, ArmorMask.BludgeoningProtection);
                AddArmorProt(data.ArmorProtections, "Fire", ap.Fire, baseAl, armorHi, ArmorMask.FireProtection);
                AddArmorProt(data.ArmorProtections, "Cold", ap.Cold, baseAl, armorHi, ArmorMask.ColdProtection);
                AddArmorProt(data.ArmorProtections, "Acid", ap.Acid, baseAl, armorHi, ArmorMask.AcidProtection);
                AddArmorProt(data.ArmorProtections, "Electric", ap.Lightning, baseAl, armorHi, ArmorMask.LightningProtection);
                if (ap.Nether > 0f)
                {
                    var netherTone = ResolveHighlightTone(rh is ResistHighlight rN && rN.Highlights.HasFlag(ResistMask.ResistNether), rh?.Colors.HasFlag(ResistMask.ResistNether) ?? false);
                    data.ArmorProtections.Add(new AppraisalStatRow("Nether", FormatArmorProtection(ap.Nether, baseAl), netherTone));
                }
            }

            if (appraisal.Creature is CreatureProfile cp)
            {
                var failedTone = !appraisal.Success ? AppraisalTone.AssessFailed : AppraisalTone.Normal;
                var ch = cp.Highlight;
                var healthPct = cp.MaxHealth > 0 ? $" ({(int)Math.Round(100.0 * cp.Health / cp.MaxHealth)}%)" : string.Empty;
                if (cp.Attributes is CreatureAttributes attrs)
                {
                    data.CreatureStats.Add(new AppraisalStatRow("Strength", attrs.Strength.ToString(), ResolveAttrTone(ch, AttributeMask.Strength, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Endurance", attrs.Endurance.ToString(), ResolveAttrTone(ch, AttributeMask.Endurance, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Coordination", attrs.Coordination.ToString(), ResolveAttrTone(ch, AttributeMask.Coordination, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Quickness", attrs.Quickness.ToString(), ResolveAttrTone(ch, AttributeMask.Quickness, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Focus", attrs.Focus.ToString(), ResolveAttrTone(ch, AttributeMask.Focus, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Self", attrs.Self.ToString(), ResolveAttrTone(ch, AttributeMask.Self, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Health", $"{cp.Health} / {cp.MaxHealth}{healthPct}", ResolveAttrTone(ch, AttributeMask.Health, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Stamina", $"{attrs.Stamina} / {attrs.MaxStamina}", ResolveAttrTone(ch, AttributeMask.Stamina, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Mana", $"{attrs.Mana} / {attrs.MaxMana}", ResolveAttrTone(ch, AttributeMask.Mana, failedTone)));
                }
                else
                {
                    foreach (var lbl in new[] { "Strength", "Endurance", "Coordination", "Quickness", "Focus", "Self" })
                        data.CreatureStats.Add(new AppraisalStatRow(lbl, "???", AppraisalTone.AssessFailed));
                    data.CreatureStats.Add(new AppraisalStatRow("Health", $"{cp.Health} / {cp.MaxHealth}{healthPct}", ResolveAttrTone(ch, AttributeMask.Health, failedTone)));
                    data.CreatureStats.Add(new AppraisalStatRow("Stamina", "???", AppraisalTone.AssessFailed));
                    data.CreatureStats.Add(new AppraisalStatRow("Mana", "???", AppraisalTone.AssessFailed));
                }

                if (appraisal.ArmorLevels is BodyArmorLevels bal)
                {
                    AddBodyArmor(data, "Head AL", bal.Head);
                    AddBodyArmor(data, "Chest AL", bal.Chest);
                    AddBodyArmor(data, "Abdomen AL", bal.Abdomen);
                    AddBodyArmor(data, "Upper Arm AL", bal.UpperArm);
                    AddBodyArmor(data, "Lower Arm AL", bal.LowerArm);
                    AddBodyArmor(data, "Hand AL", bal.Hand);
                    AddBodyArmor(data, "Upper Leg AL", bal.UpperLeg);
                    AddBodyArmor(data, "Lower Leg AL", bal.LowerLeg);
                    AddBodyArmor(data, "Foot AL", bal.Foot);
                }
                foreach (var prot in data.ArmorProtections)
                    data.CreatureExtraLines.Add(new AppraisalLine($"{prot.Label}: {prot.Value}", prot.Tone));

                // Retail EoR 11.6096 CreatureExamineUI / CharExamineUI combat ratings & Enlightenment.
                AddCreatureCombatRatings(data.CreatureExtraLines, ints);
                if (ints.TryGetValue(PropertyInt.Enlightenment, out var enlight) && enlight > 0)
                    data.CreatureExtraLines.Add(new AppraisalLine($"Enlightenment: {enlight}"));
                if (isPlayer)
                {
                    if (ints.TryGetValue(PropertyInt.Faction1Bits, out var factionBits) && factionBits != 0)
                    {
                        var myFactionBits = viewer?.GetInt(PropertyInt.Faction1Bits) ?? 0;
                        var societyLine = FormatSocietyExamineLine(factionBits, ints, myFactionBits, out var socTone);
                        if (!string.IsNullOrEmpty(societyLine))
                            data.CreatureExtraLines.Add(new AppraisalLine($"Society: {societyLine}", socTone));
                    }
                    if (ints.TryGetValue(PropertyInt.Gender, out var gen) && gen > 0)
                        data.CreatureExtraLines.Add(new AppraisalLine($"Gender: {(Gender)gen}"));
                    if (allegRank > 0)
                    {
                        var mon = strings.GetValueOrDefault(PropertyString.MonarchsTitle);
                        if (string.IsNullOrEmpty(mon))
                            mon = strings.GetValueOrDefault(PropertyString.MonarchsName);
                        var pat = strings.GetValueOrDefault(PropertyString.PatronsTitle);
                        if (!string.IsNullOrEmpty(mon))
                        {
                            if (!string.IsNullOrEmpty(pat))
                            {
                                if (string.Equals(mon, pat, StringComparison.Ordinal))
                                    data.CreatureExtraLines.Add(new AppraisalLine($"Monarch/Patron: {mon}"));
                                else
                                {
                                    data.CreatureExtraLines.Add(new AppraisalLine($"Monarch: {mon}"));
                                    data.CreatureExtraLines.Add(new AppraisalLine($"Patron: {pat}"));
                                }
                            }
                            else
                                data.CreatureExtraLines.Add(new AppraisalLine($"Monarch: {mon}"));
                        }
                        else
                        {
                            var followers = ints.TryGetValue(PropertyInt.AllegianceFollowers, out var fol) && fol > 0 ? fol : 0;
                            data.CreatureExtraLines.Add(new AppraisalLine(followers == 1 ? "Alleg. Monarch: 1 Follower" : $"Alleg. Monarch: {followers} Followers"));
                        }
                    }
                    if (strings.TryGetValue(PropertyString.Fellowship, out var fel) && !string.IsNullOrEmpty(fel))
                        data.CreatureExtraLines.Add(new AppraisalLine($"Fellowship: {fel}"));
                    if (strings.TryGetValue(PropertyString.DateOfBirth, out var dob) && !string.IsNullOrEmpty(dob))
                        data.CreatureExtraLines.Add(new AppraisalLine($"Arrived in Dereth: {dob}"));
                    if (ints.TryGetValue(PropertyInt.Age, out var ageSecs) && ageSecs >= 0)
                        data.CreatureExtraLines.Add(new AppraisalLine($"Time in Dereth: {SpellFormulaResolver.FormatEnchantmentDuration(ageSecs)}"));
                    if (ints.TryGetValue(PropertyInt.ChessRank, out var chessRank))
                        data.CreatureExtraLines.Add(new AppraisalLine($"Chess Rank: {chessRank}"));
                    if (ints.TryGetValue(PropertyInt.FakeFishingSkill, out var fishSkill))
                        data.CreatureExtraLines.Add(new AppraisalLine($"Fishing Skill: {fishSkill}"));
                    if (ints.TryGetValue(PropertyInt.NumDeaths, out var deaths))
                        data.CreatureExtraLines.Add(new AppraisalLine(deaths <= 0 ? "Deaths: Has never died" : $"Deaths: {deaths}"));
                    if (ints.TryGetValue(PropertyInt.NumCharacterTitles, out var numTitles))
                        data.CreatureExtraLines.Add(new AppraisalLine($"Titles Earned: {numTitles}"));
                }
                if (!string.IsNullOrEmpty(data.Description))
                    data.CreatureExtraLines.Add(new AppraisalLine(data.Description));
                if (data.ShowUnenchantableLegend)
                    data.CreatureExtraLines.Add(new AppraisalLine("* = Unenchantable"));
            }

            if (appraisal.Spells != null && appraisal.Spells.Count > 0 && DatManager.PortalDat?.SpellTable != null)
            {
                foreach (var rawSpell in appraisal.Spells)
                {
                    var isEnchantment = (rawSpell & 0x80000000u) != 0;
                    var spellId = rawSpell & 0x7FFFFFFFu;
                    if (DatManager.PortalDat.SpellTable.Spells.TryGetValue(spellId, out var sb) && !string.IsNullOrEmpty(sb.Name))
                    {
                        if (isEnchantment)
                        {
                            data.Enchantments.Add(sb.Name);
                            data.EnchantmentDescriptions.Add((sb.Name, sb.Desc ?? string.Empty));
                        }
                        else
                        {
                            data.Spells.Add(sb.Name);
                            data.SpellDescriptions.Add((sb.Name, sb.Desc ?? string.Empty));
                        }
                    }
                }
            }

            return data;
        }

        private static string FormatWeaponSubtype(int weaponType) => weaponType switch
        {
            1 => "Unarmed Weapon",
            2 => "Sword",
            3 => "Axe",
            4 => "Mace",
            5 => "Spear",
            6 => "Dagger",
            7 => "Staff",
            8 => "Bow",
            9 => "Crossbow",
            10 => "Thrown",
            _ => null
        };

        private static string FormatSocietyExamineLine(int factionBits, Dictionary<PropertyInt, int> ints, int myFactionBits, out AppraisalTone tone)
        {
            tone = AppraisalTone.Normal;
            string name;
            int rankVal = 0;
            if ((factionBits & 1) != 0)
            {
                ints.TryGetValue(PropertyInt.SocietyRankCelhan, out rankVal);
                name = "Celestial Hand";
                tone = (myFactionBits & 1) != 0 ? AppraisalTone.ModHigh : (myFactionBits & 6) != 0 ? AppraisalTone.ModLow : AppraisalTone.Normal;
            }
            else if ((factionBits & 2) != 0)
            {
                ints.TryGetValue(PropertyInt.SocietyRankEldweb, out rankVal);
                name = "Eldrytch Web";
                tone = (myFactionBits & 2) != 0 ? AppraisalTone.ModHigh : (myFactionBits & 5) != 0 ? AppraisalTone.ModLow : AppraisalTone.Normal;
            }
            else if ((factionBits & 4) != 0)
            {
                ints.TryGetValue(PropertyInt.SocietyRankRadblo, out rankVal);
                name = "Radiant Blood";
                tone = (myFactionBits & 4) != 0 ? AppraisalTone.ModHigh : (myFactionBits & 3) != 0 ? AppraisalTone.ModLow : AppraisalTone.Normal;
            }
            else
                name = "???";

            var rank = rankVal switch
            {
                >= 1 and <= 100 => "Initiate",
                >= 101 and <= 300 => "Adept",
                >= 301 and <= 600 => "Knight",
                >= 601 and <= 1000 => "Lord",
                >= 1001 and <= 1500 => "Master",
                _ => null
            };
            return rank != null ? $"{name} ~ {rank}" : name;
        }

        private static AppraisalTone ResolveHighlightTone(bool highlighted, bool beneficial) =>
            !highlighted ? AppraisalTone.Normal : beneficial ? AppraisalTone.ModHigh : AppraisalTone.ModLow;

        private static AppraisalTone ResolveAttrTone(AttributeHighlight? h, AttributeMask mask, AppraisalTone fallback) =>
            fallback == AppraisalTone.AssessFailed
                ? AppraisalTone.AssessFailed
                : h is AttributeHighlight ah && ah.Highlights.HasFlag(mask)
                    ? (ah.Colors.HasFlag(mask) ? AppraisalTone.ModHigh : AppraisalTone.ModLow)
                    : fallback;

        private static void AddArmorProt(List<AppraisalStatRow> list, string label, float value, int armorLevel, ArmorHighlight? h, ArmorMask mask)
        {
            var tone = ResolveHighlightTone(h is ArmorHighlight ah && ah.Highlights.HasFlag(mask), h?.Colors.HasFlag(mask) ?? false);
            list.Add(new AppraisalStatRow(label, FormatArmorProtection(value, armorLevel), tone));
        }

        private static string FormatArmorProtection(float mod, int armorLevel)
        {
            var rating = mod >= 2.0f ? "Unparalleled"
                : mod >= 1.6f ? "Excellent"
                : mod >= 1.2f ? "Above Average"
                : mod >= 0.8f ? "Average"
                : mod >= 0.4f ? "Below Average"
                : "Poor";
            return armorLevel > 0
                ? $"{rating} ({(int)Math.Round(armorLevel * mod)})"
                : $"{rating} ({mod:0.00})";
        }

        private static void AddWieldRequirementSlot(
            AppraisalData data,
            Dictionary<PropertyInt, int> ints,
            PropertyInt reqProp,
            PropertyInt typeProp,
            PropertyInt diffProp,
            bool isPrimarySlot)
        {
            if (!ints.TryGetValue(reqProp, out var reqInt) || reqInt <= 0)
                return;
            ints.TryGetValue(typeProp, out var typeVal);
            ints.TryGetValue(diffProp, out var diffVal);
            var req = (WieldRequirement)reqInt;
            if (isPrimarySlot && (req == WieldRequirement.Skill || req == WieldRequirement.RawSkill) && typeVal > 0 && diffVal > 0)
            {
                data.RequiredSkillId = typeVal;
                data.RequiredSkillName = ((Skill)typeVal).ToString();
                data.RequiredSkillLevel = diffVal;
                return;
            }

            var text = req switch
            {
                WieldRequirement.Skill => $"Wield requires {(Skill)typeVal} {diffVal}",
                WieldRequirement.RawSkill => $"Wield requires base {(Skill)typeVal} {diffVal}",
                WieldRequirement.Attrib => $"Wield requires {(PropertyAttribute)typeVal} {diffVal}",
                WieldRequirement.RawAttrib => $"Wield requires base {(PropertyAttribute)typeVal} {diffVal}",
                WieldRequirement.SecondaryAttrib => $"Wield requires {(PropertyAttribute2nd)typeVal} {diffVal}",
                WieldRequirement.RawSecondaryAttrib => $"Wield requires base {(PropertyAttribute2nd)typeVal} {diffVal}",
                WieldRequirement.Level => $"Wield requires level {diffVal}",
                WieldRequirement.Training => $"Wield requires {(Skill)typeVal} to be {(SkillAdvancementClass)diffVal}",
                WieldRequirement.CreatureType => $"Wield requires {(CreatureType)typeVal}",
                WieldRequirement.HeritageType => $"Wield requires {(HeritageGroup)typeVal}",
                _ => null
            };
            if (!string.IsNullOrEmpty(text))
                data.WieldRequirements.Add(text);
        }

        private static void AddGearRating(List<string> ratings, Dictionary<PropertyInt, int> ints, PropertyInt prop, string label)
        {
            if (ints.TryGetValue(prop, out var val) && val != 0)
                ratings.Add($"{label} {val}");
        }

        private static void AddCreatureCombatRatings(List<AppraisalLine> lines, Dictionary<PropertyInt, int> ints)
        {
            var dmg = ints.GetValueOrDefault(PropertyInt.DamageRating);
            var dmgRes = ints.GetValueOrDefault(PropertyInt.DamageResistRating);
            var crit = ints.GetValueOrDefault(PropertyInt.CritRating);
            var critDmg = ints.GetValueOrDefault(PropertyInt.CritDamageRating);
            var critRes = ints.GetValueOrDefault(PropertyInt.CritResistRating);
            var critDmgRes = ints.GetValueOrDefault(PropertyInt.CritDamageResistRating);
            if (dmg != 0 || critDmg != 0 || dmgRes != 0 || critDmgRes != 0)
                lines.Add(new AppraisalLine($"Dmg/CritDmg: Rating {dmg}/{critDmg}, Resist {dmgRes}/{critDmgRes}"));
            if (crit != 0 || critRes != 0)
                lines.Add(new AppraisalLine($"Crit: Rating {crit}, Resist {critRes}"));

            var op = ints.GetValueOrDefault(PropertyInt.Overpower);
            var opRes = ints.GetValueOrDefault(PropertyInt.OverpowerResist);
            if (op != 0 || opRes != 0)
                lines.Add(new AppraisalLine($"Overpower %: +{op}/-{opRes}"));

            var pkDmg = ints.GetValueOrDefault(PropertyInt.PKDamageRating);
            var pkRes = ints.GetValueOrDefault(PropertyInt.PKDamageResistRating);
            if (pkDmg != 0 || pkRes != 0)
                lines.Add(new AppraisalLine($"PK Dmg/Res: {pkDmg}/{pkRes}"));

            var dotRes = ints.GetValueOrDefault(PropertyInt.DotResistRating);
            var lifeRes = ints.GetValueOrDefault(PropertyInt.LifeResistRating);
            if (dotRes != 0 || lifeRes != 0)
                lines.Add(new AppraisalLine($"DoT/Life Resist: {dotRes}/{lifeRes}"));

            var healBoost = ints.GetValueOrDefault(PropertyInt.HealingBoostRating);
            if (healBoost != 0)
                lines.Add(new AppraisalLine($"Healing Boost: {healBoost}"));
        }

        private static string FormatArmorCoverage(EquipMask locs)
        {
            var cov = locs & (EquipMask.HeadWear | EquipMask.ChestArmor | EquipMask.AbdomenArmor | EquipMask.UpperArmArmor | EquipMask.LowerArmArmor | EquipMask.HandWear | EquipMask.UpperLegArmor | EquipMask.LowerLegArmor | EquipMask.FootWear);
            if (cov == EquipMask.None)
                return null;

            var parts = new List<string>();
            if (cov.HasFlag(EquipMask.HeadWear)) parts.Add("Head");
            if (cov.HasFlag(EquipMask.ChestArmor)) parts.Add("Chest");
            if (cov.HasFlag(EquipMask.AbdomenArmor)) parts.Add("Abdomen");
            if (cov.HasFlag(EquipMask.UpperArmArmor)) parts.Add("Upper Arms");
            if (cov.HasFlag(EquipMask.LowerArmArmor)) parts.Add("Lower Arms");
            if (cov.HasFlag(EquipMask.HandWear)) parts.Add("Hands");
            if (cov.HasFlag(EquipMask.UpperLegArmor)) parts.Add("Upper Legs");
            if (cov.HasFlag(EquipMask.LowerLegArmor)) parts.Add("Lower Legs");
            if (cov.HasFlag(EquipMask.FootWear)) parts.Add("Feet");
            return parts.Count > 0 ? string.Join(", ", parts) : null;
        }

        private static void AddBodyArmor(AppraisalData data, string label, uint level)
        {
            if (level == 0)
                return;
            // Retail CharExamineUI / CreatureExamineUI encodes unenchantable body AL as >= 9999 -> *(level - 9999).
            if (level >= 9999u)
            {
                data.ShowUnenchantableLegend = true;
                data.CreatureExtraLines.Add(new AppraisalLine($"{label}: *{level - 9999u}"));
            }
            else
                data.CreatureExtraLines.Add(new AppraisalLine($"{label}: {level}"));
        }

        private static int ComputeItemLevel(ulong gainedXp, ulong baseXp, int maxLevel, ItemXpStyle xpStyle)
        {
            if (baseXp == 0 || gainedXp < baseXp)
                return 0;

            int level;
            switch (xpStyle)
            {
                case ItemXpStyle.Fixed:
                    level = (int)Math.Floor((double)gainedXp / baseXp);
                    break;
                case ItemXpStyle.FixedPlusBase:
                    level = gainedXp < baseXp * 3 ? 1 : (int)Math.Floor((double)(gainedXp - baseXp) / baseXp);
                    break;
                default:
                    level = 0;
                    var levelXp = baseXp;
                    var remainXp = gainedXp;
                    while (remainXp >= levelXp)
                    {
                        level++;
                        remainXp -= levelXp;
                        levelXp *= 2;
                    }
                    break;
            }
            return Math.Min(level, maxLevel);
        }

        private static ulong ComputeItemLevelTotalXp(int itemLevel, ulong baseXp, int maxLevel, ItemXpStyle xpStyle)
        {
            if (itemLevel < 1)
                return 0;
            if (itemLevel > maxLevel)
                itemLevel = maxLevel;
            if (itemLevel == 1)
                return baseXp;

            switch (xpStyle)
            {
                case ItemXpStyle.Fixed:
                    return (ulong)itemLevel * baseXp;
                case ItemXpStyle.FixedPlusBase:
                    return (ulong)itemLevel * baseXp + baseXp;
                default:
                    var levelXp = baseXp;
                    var totalXp = baseXp;
                    for (var i = itemLevel - 1; i > 0; i--)
                    {
                        levelXp *= 2;
                        totalXp += levelXp;
                    }
                    return totalXp;
            }
        }
    }
}
