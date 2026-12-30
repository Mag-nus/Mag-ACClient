using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;

using Mag_ACClient.Assets;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        private Task<GameEventIdentifyObjectResponse> appraisalTask;
        private uint appraisalTargetId;
        private long appraisalSentAt;
        private bool appraisalIsRefresh;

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

        // retail: gmExaminationUI::RecvNotice_ServerSaysMoveItem, an item that is picked up or leaves changes whether it can be inscribed
        private void RefreshInscriptionEditable()
        {
            // retail: ItemExamineUI::SetInscriptionEditableState, which goes by the examined object's own flag, a hook's too
            if (hud?.CurrentExamine is { IsInscribable: true } examined)
                examined.CanEditInscription = ((examined.Object?.ObjectFlags ?? 0) & ObjectDescriptionFlag.Inscribable) != 0
                    && (IsPlayerPsr() || IsObjectOwnedByPlayer(examined.ObjectId)
                        && (string.IsNullOrEmpty(examined.ScribeName)
                            || string.Equals(examined.ScribeName, hud.CharacterName, StringComparison.OrdinalIgnoreCase)));
        }

        private void PollAppraisalResult()
        {
            RefreshExamine();
            RefreshInscriptionEditable();
            if (appraisalTask == null || !appraisalTask.IsCompleted)
                return;

            var task = appraisalTask;
            var targetId = appraisalTargetId;
            appraisalTask = null;
            if (task.IsFaulted || task.IsCanceled || hud == null || (appraisalIsRefresh && !hud.ShowExaminePanel))
                return;

            client.Objects.TryGet(targetId, out var known);
            var examData = ToAppraisalData(task.Result, known, client?.Character, client?.Titles);
            if (client == null || !IsPlayerPsr())
                examData.ScribeAccount = null;
            // retail: ItemExamineUI::Appraisal_ShowSpecialProperties goes by the appraisal's cooldown, so a hooked item's too.
            var cooldown = task.Result.Ints?.Where(p => p.Property == PropertyInt.SharedCooldown).Select(p => (uint?)p.Value).FirstOrDefault();
            if (cooldown is uint id && client?.SharedCooldownLeft(id) is > 0 and var left)
                examData.CooldownRemaining = left;
            hud.CurrentExamine = examData;
            RefreshInscriptionEditable();
            hud.CurrentExamineIcon = known != null
                ? new ItemIconSpec(known.Weenie.IconId, OverlayId: known.Weenie.IconOverlayId ?? 0, UnderlayId: known.Weenie.IconUnderlayId ?? 0, known.Weenie.Type, known.Weenie.UiEffects ?? UiEffects.Undef)
                : default;
            hud.ShowExaminePanel = true;
        }

        public static AppraisalData ToAppraisalData(GameEventIdentifyObjectResponse appraisal, KnownObject known, CharacterState viewer = null, Titles titles = null)
        {
            var ints = new Dictionary<PropertyInt, int>();
            foreach (var entry in appraisal.Ints ?? [])
                ints[entry.Property] = entry.Value;
            var strings = new Dictionary<PropertyString, string>();
            foreach (var entry in appraisal.Strings ?? [])
                strings[entry.Property] = entry.Value;

            var weenie = known?.Weenie;
            var flags = weenie?.ObjectFlags ?? 0;
            var isCreature = appraisal.Creature.HasValue;
            var title = ints.TryGetValue(PropertyInt.CharacterTitleId, out var titleId) && titleId > 0
                ? titles?.FindName((uint)titleId)
                : null;
            var heritage = ints.GetValueOrDefault(PropertyInt.HeritageGroup);
            var gender = ints.GetValueOrDefault(PropertyInt.Gender);
            var species = ints.TryGetValue(PropertyInt.CreatureType, out var creatureType) && creatureType > 0
                ? AppraisalSystem.CreatureName(creatureType)
                : null;

            // retail: gmExaminationUI::SetAppraiseInfo titles the panel with the gear plating's name, or else the object's. CharExamineUI
            // then puts a character's own name there, with its allegiance rank title in front.
            var isCharacterPage = appraisal.Creature.HasValue && (strings.ContainsKey(PropertyString.Template) || ints.ContainsKey(PropertyInt.CharacterTitleId));
            var platingName = isCharacterPage ? null : strings.GetValueOrDefault(PropertyString.GearPlatingName);
            var name = platingName
                ?? (weenie?.Name != null ? known.Name : strings.GetValueOrDefault(PropertyString.Name) ?? $"Object 0x{appraisal.ObjectId:X8}");
            var rank = ints.GetValueOrDefault(PropertyInt.AllegianceRank);
            if (isCharacterPage && rank > 0 && (Gender)gender is Gender.Male or Gender.Female)
            {
                var rankTitle = HudSocialState.ResolveAllegianceRankTitle((HeritageGroup)heritage, (Gender)gender, (ushort)rank);
                if (!string.IsNullOrWhiteSpace(rankTitle))
                    name = $"{rankTitle} {name}";
            }

            var data = new AppraisalData
            {
                ObjectId = appraisal.ObjectId,
                Kind = isCreature ? AppraisalKind.Creature : AppraisalKind.Item,
                Name = name,
                PluralName = platingName != null ? null : known?.PluralName,
                StackSize = Math.Max(1, (int)(known?.StackSize ?? 1)),
                AppraisalFailed = !appraisal.Success,
                Appraisal = appraisal,
                Object = weenie,
                ShieldSkill = viewer != null ? (int)ComputeEffectiveSkill(viewer, Skill.Shield, fallback: 0u) : 0,
                ShieldAdvancement = viewer?.GetSkill(Skill.Shield)?.Advancement ?? SkillAdvancementClass.Untrained,
                Inscription = strings.GetValueOrDefault(PropertyString.Inscription),
                ScribeName = strings.GetValueOrDefault(PropertyString.ScribeName),
                ScribeAccount = strings.GetValueOrDefault(PropertyString.ScribeAccount),
                // retail: ItemExamineUI::SetInscription, a hook goes by the item on it (ACCWeenieObject::IsHook)
                IsInscribable = KnownObject.IsHook(weenie)
                    ? appraisal.Hook?.Flags.HasFlag(HookFlags.Inscribable) == true
                    : (flags & ObjectDescriptionFlag.Inscribable) != 0,
                IsCreature = isCreature,
                IsPlayer = (flags & ObjectDescriptionFlag.Player) != 0,
                IsCharacterPage = isCharacterPage,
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
