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

        public static HudVitals ComputeVitals(GameClient client)
        {
            if (client == null)
                return new HudVitals(0, 1, 0, 1, 0, 1);

            // The most is unknown until the character has been described.
            var maxHp = (int)(client.MaximumVitals.Health ?? 100);
            var maxStam = (int)(client.MaximumVitals.Stamina ?? 100);
            var maxMana = (int)(client.MaximumVitals.Mana ?? 100);

            var curHp = (int?)client.Character.Health?.Current ?? maxHp;
            var curStam = (int?)client.Character.Stamina?.Current ?? maxStam;
            var curMana = (int?)client.Character.Mana?.Current ?? maxMana;

            return new HudVitals(curHp, Math.Max(1, maxHp), curStam, Math.Max(1, maxStam), curMana, Math.Max(1, maxMana));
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
            return character.GetAttribute(attr).HasValue ? EnchantmentRules.GetAttribute(character, attr, character.GetEnchantments()) : fallback;
        }

        public static uint ComputeEffectiveSkill(CharacterState character, Skill skill, uint fallback = 20)
        {
            var skills = DatManager.PortalDat?.SkillTable;
            if (character == null || skills == null)
                return fallback;

            return (uint)Math.Max(0, SkillRules.GetSkill(character, skills, skill, character.GetEnchantments()));
        }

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

            var baseName = ch.GetString(PropertyString.Name) ?? hud.CharacterName;
            var heritageId = (uint)Math.Max(0, ch.GetInt(PropertyInt.HeritageGroup) ?? 0);
            var genderId = ch.GetInt(PropertyInt.Gender) ?? 0;
            var allegRank = Math.Max(0, ch.GetInt(PropertyInt.AllegianceRank, isRaw: true) ?? 0);
            var rankTitle = allegRank > 0
                ? HudSocialState.ResolveAllegianceRankTitle((HeritageGroup)heritageId, (Gender)genderId, (ushort)allegRank)
                : string.Empty;
            // Retail gmStatManagementUI::UpdateCharacterInfo prefixes character name with AllegianceData::GetFullName rank title.
            sheet.Name = !string.IsNullOrWhiteSpace(rankTitle) ? $"{rankTitle} {baseName}" : baseName;
            var heritageName = AppraisalSystem.HeritageName((int)heritageId);
            // retail: gmStatManagementUI::UpdateCharacterInfo leaves out what the character has no property for.
            var genderName = genderId != 0 ? AppraisalSystem.GenderName(genderId) : null;
            sheet.HeritageGenderText = string.Join(' ', new[] { genderName, heritageId > 0 ? heritageName : null }.Where(part => part != null));

            // retail: gmCharacterTitleUI rebuilds its list with nothing selected when the server changes the title.
            if (sheet.DisplayTitleId != client.Titles.Shown)
                sheet.SelectedTitleId = 0;
            sheet.DisplayTitleId = client.Titles.Shown;
            sheet.DisplayTitleName = client.Titles.FindName(sheet.DisplayTitleId);
            // Retail gmStatManagementUI::UpdatePKStatus checks ACCWeenieObject PK/PKL flags (and PropertyInt.PlayerKillerStatus fallback).
            sheet.PkStatusText = HudCharacterSheetState.StatManagementText(
                "Header_PKStatus_" + (IsPlayerCurrentlyPk() ? "PK" : IsPlayerCurrentlyPkLite() ? "PKL" : "NPK"));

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
            var attrMaxRanks = attrTable != null && attrTable.Count > 0 ? attrTable.Count - 1 : 0;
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
                    baseVal, effVal, effVal, ranks, xpSpent, cost1, cost10, attrMaxRanks, tone, HudCharacterSheetState.AttributeDescriptions[label],
                    VitaeDelta: 0, BuffDelta: buffDelta));
            }

            var vitals = ComputeVitals(client);
            var endRaw = GetRawAttribute(ch, PropertyAttribute.Endurance, 10);
            var selfRaw = GetRawAttribute(ch, PropertyAttribute.Self, 10);
            var vitalTable = xpTable?.VitalXpList;
            var vitalMaxRanks = vitalTable != null && vitalTable.Count > 0 ? vitalTable.Count - 1 : 0;
            var gearMaxHp = Math.Max(0, ch.GetInt(PropertyInt.GearMaxHealth) ?? 0);
            var enlightenment = Math.Max(0, ch.GetInt(PropertyInt.Enlightenment) ?? 0);
            var vitalDefs = new (PropertyAttribute2nd Vital, string Name, VitalState? State, int RawBaseAttr, int Cur, int Max)[]
            {
                (PropertyAttribute2nd.MaxHealth, "Health", ch.Health, (endRaw + 1) / 2 + gearMaxHp + 2 * enlightenment, vitals.Health, vitals.MaxHealth),
                (PropertyAttribute2nd.MaxStamina, "Stamina", ch.Stamina, endRaw, vitals.Stamina, vitals.MaxStamina),
                (PropertyAttribute2nd.MaxMana, "Mana", ch.Mana, selfRaw, vitals.Mana, vitals.MaxMana)
            };
            foreach (var (vital, label, st, rawBaseAttr, cur, max) in vitalDefs)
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
                    baseMax, max, cur, ranks, xpSpent, cost1, cost10, vitalMaxRanks, tone, HudCharacterSheetState.AttributeDescriptions[label],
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
                    var maxRanks = table != null && table.Count > 0 ? table.Count - 1 : 0;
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

                    var baseSkill = SkillRules.GetSkill(ch, skillTable, skillEnum, null);
                    var effSkill = (int)ComputeEffectiveSkill(ch, skillEnum);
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
            var rawTitles = client.Titles.All;
            var titlesTmp = new List<HudTitleEntry>(rawTitles.Count);
            for (var i = 0; i < rawTitles.Count; i++)
                // retail: gmCharacterTitleUI::AddTitleToList leaves out a title it has no name for.
                if (client.Titles.FindName(rawTitles[i]) is { Length: > 0 } titleName)
                    titlesTmp.Add(new HudTitleEntry(rawTitles[i], titleName));
            titlesTmp.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            sheet.Titles.AddRange(titlesTmp);

            var rawStr = GetRawAttribute(ch, PropertyAttribute.Strength, 10);
            var rawEnd = GetRawAttribute(ch, PropertyAttribute.Endurance, 10);
            var initStr = (int)(ch.GetAttribute(PropertyAttribute.Strength)?.Initial ?? 10u);
            var initEnd = (int)(ch.GetAttribute(PropertyAttribute.Endurance)?.Initial ?? 10u);
            var initCoord = (int)(ch.GetAttribute(PropertyAttribute.Coordination)?.Initial ?? 10u);
            var initQuick = (int)(ch.GetAttribute(PropertyAttribute.Quickness)?.Initial ?? 10u);
            var initFocus = (int)(ch.GetAttribute(PropertyAttribute.Focus)?.Initial ?? 10u);
            var initSelf = (int)(ch.GetAttribute(PropertyAttribute.Self)?.Initial ?? 10u);
            var encVal = ch.GetInt(PropertyInt.EncumbranceVal) ?? 0;
            var encCap = EnchantmentRules.GetCarryingCapacity(ch, ch.GetEnchantments());
            var loadRatio = encCap > 0 ? encVal / (float)encCap : 0f;
            sheet.InfoSummaryText = HudCharacterSheetState.BuildCharacterInfoSummary(
                property => ch.GetInt(property),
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

            var fellowship = client.Fellowship.Current;
            var fellowSnap = fellowship.GetValueOrDefault();
            var fellows = client.Fellowship.GetFellowsInOrder();
            s.InFellowship = fellowship != null;
            s.FellowshipName = fellowSnap.Name ?? string.Empty;
            s.FellowshipLeaderId = fellowSnap.LeaderId;
            s.FellowshipShareXp = fellowSnap.ShareExperience;
            s.FellowshipEvenShare = fellowSnap.EvenShare;
            s.FellowshipIsOpen = fellowSnap.IsOpen;
            s.FellowshipIsLocked = fellowSnap.IsLocked;
            s.Fellows.Clear();
            if (fellows.Length > 0)
            {
                var xpList = DatManager.PortalDat != null && DatManager.PortalDat.AllFiles.ContainsKey(ACE.DatLoader.FileTypes.XpTable.FILE_ID)
                    ? DatManager.PortalDat.ReadFromDat<ACE.DatLoader.FileTypes.XpTable>(ACE.DatLoader.FileTypes.XpTable.FILE_ID)?.CharacterLevelXPList
                    : null;
                var evenPct = HudSocialState.ComputeEvenSplitXpPercent(fellows.Length);
                double totalLevelDelta = 0;
                if (fellowSnap.ShareExperience && !fellowSnap.EvenShare && xpList != null && xpList.Count > 1)
                    foreach (var f in fellows)
                        totalLevelDelta += LevelXpDelta(xpList, (int)f.Level);

                foreach (var f in fellows)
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

            var allegiance = client.Allegiance.Current;
            var updates = client.Allegiance.Updates;
            // retail: gmAllegianceUI rebuilds the vassal list on an update with nothing selected
            if (updates != shownAllegianceUpdates)
            {
                shownAllegianceUpdates = updates;
                s.SelectedVassalId = 0;
            }
            s.Vassals.Clear();
            s.Monarch = null;
            s.Patron = null;
            s.WorldTargetInAllegiance = false;
            if (allegiance?.Profile is AllegianceProfile profile && profile.Hierarchy.Monarch is AllegianceData monarchData)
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
                var rawRank = foundSelf ? selfData.Rank : (ushort)allegiance.Value.Rank;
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
            var rawFriends = client.Friends.All;
            for (var i = 0; i < rawFriends.Count; i++)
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
            var rawSquelches = client.Squelches.Characters;
            for (var i = 0; i < rawSquelches.Count; i++)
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
    }
}
