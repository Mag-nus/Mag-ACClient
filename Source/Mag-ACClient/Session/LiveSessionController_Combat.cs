using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;

using ACE.DatLoader;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.GameActions;

using Mag_ACClient.Assets;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Physics;
using Mag_ACClient.UI;

namespace Mag_ACClient
{
    public sealed partial class LiveSessionController
    {
        private void SyncSpellComponentsAndEndowment(uint playerId, ACE.DatLoader.FileTypes.SpellTable spellTable)
        {
            var desired = client.Character.GetDesiredComponents();
            var ownedByWcid = new Dictionary<uint, (string Name, ItemIconSpec Icon, int Count, uint SampleId)>();
            ownedComponentWcids.Clear();

            // Retail ComponentTracker scans all owned containers recursively (including nested packs).
            var visitedContainers = new HashSet<uint>();
            var queue = new Queue<uint>();
            if (playerId != 0 && visitedContainers.Add(playerId))
                queue.Enqueue(playerId);

            while (queue.Count > 0)
            {
                var containerId = queue.Dequeue();
                foreach (var obj in client.Objects.GetContainerItems(containerId))
                {
                    if ((obj.Weenie.Type & ItemType.SpellComponents) != 0)
                    {
                        var wcid = obj.Weenie.ClassId;
                        ownedComponentWcids.Add(wcid);
                        var stack = Math.Max(1, (int)obj.StackSize);
                        if (ownedByWcid.TryGetValue(wcid, out var cur))
                            ownedByWcid[wcid] = (cur.Name, cur.Icon, cur.Count + stack, cur.SampleId);
                        else
                        {
                            var w = obj.Weenie;
                            var icon = new ItemIconSpec(w.IconId, OverlayId: w.IconOverlayId ?? 0, UnderlayId: w.IconUnderlayId ?? 0, w.Type, w.UiEffects ?? UiEffects.Undef);
                            ownedByWcid[wcid] = (w.Name ?? $"Component {wcid}", icon, stack, obj.Id);
                        }
                    }

                    if (ObjectTable.IsContainerObject(obj) && visitedContainers.Add(obj.Id))
                        queue.Enqueue(obj.Id);
                }

                foreach (var sub in client.Objects.GetSubContainers(containerId))
                    if (visitedContainers.Add(sub.Id))
                        queue.Enqueue(sub.Id);
            }

            var compTable = DatManager.PortalDat?.SpellComponentsTable;
            var compEntries = new List<SpellComponentEntry>(ownedByWcid.Count);
            foreach (var (wcid, info) in ownedByWcid)
            {
                // retail: gmSpellComponentUI draws the component table's icon, as a spell's formula does
                var rowIcon = compTable != null && compTable.SpellComponents.TryGetValue(SpellFormulaResolver.WcidToScid(wcid), out var component) && component.Icon != 0
                    ? new ItemIconSpec(component.Icon, IsSpellComponent: true)
                    : info.Icon;
                compEntries.Add(new SpellComponentEntry
                {
                    WeenieClassId = wcid,
                    Name = info.Name,
                    Category = ClassifyComponentCategory(wcid),
                    Icon = rowIcon,
                    OwnedCount = info.Count,
                    DesiredCount = (int)desired.GetValueOrDefault(wcid),
                    SampleObjectId = info.SampleId
                });
            }
            hud.SetSpellComponents(compEntries);

            HudEndowmentInfo? endowment = null;
            if (spellTable != null)
            {
                foreach (var item in client.Objects.GetWielded(playerId))
                {
                    if ((item.WieldLocation & EquipMask.Held) == 0
                        || (item.Weenie.Type & ItemType.Caster) == 0
                        || item.Weenie.SpellId is not ushort endowSpellId
                        || endowSpellId == 0)
                        continue;
                    if (!spellTable.Spells.TryGetValue(endowSpellId, out var endowSpell))
                        continue;

                    var w = item.Weenie;
                    var itemUsable = w.Usable ?? Usable.Undef;
                    var endowSelf = itemUsable != Usable.Undef
                        ? !UsableRequiresExternalTarget(itemUsable)
                        : (endowSpell.Bitfield & SpellFormulaResolver.SpellFlagSelfTargeted) != 0;
                    endowment = new HudEndowmentInfo(
                        item.Id,
                        w.Name ?? "Caster",
                        endowSpellId,
                        endowSpell.Name ?? $"Spell {endowSpellId}",
                        endowSpell.Icon,
                        new ItemIconSpec(w.IconId, OverlayId: w.IconOverlayId ?? 0, UnderlayId: w.IconUnderlayId ?? 0, w.Type, w.UiEffects ?? UiEffects.Undef),
                        SpellFormulaResolver.GetSpellTargetType(endowSpell),
                        endowSelf,
                        itemUsable);
                    break;
                }
            }
            // retail: gmToolbarUI::UpdateAmmoID, a stack of thrown weapons comes before the ammunition
            var wielded = client.Objects.GetWielded(playerId);
            var ammo = wielded.Find(w => (w.WieldLocation & EquipMask.MissileWeapon) != 0 && w.Weenie.MaxStackSize > 1)
                ?? wielded.Find(w => (w.WieldLocation & EquipMask.MissileAmmo) != 0);
            hud.MissileAmmoCount = ammo != null ? Math.Max(1, (int)ammo.StackSize) : null;

            hud.CurrentEndowment = endowment;
        }

        private void SyncEnchantments()
        {
            if (hud == null || client == null)
                return;

            var spellTable = DatManager.PortalDat?.SpellTable;
            if (spellTable == null)
            {
                hud.SetActiveEnchantments(Array.Empty<HudEnchantmentEntry>());
                return;
            }

            var nowElapsed = client.ElapsedSeconds;
            var timed = client.Character.GetEnchantmentsInEffect();
            var active = new List<HudEnchantmentEntry>(timed.Length);
            foreach (var (ench, receivedAt) in timed)
            {
                // Retail EffectsPanel omits vitae and cooldowns (spellId >= 0x8000 or Cooldown flag).
                if ((ench.StatModType & (EnchantmentTypeFlags.Vitae | EnchantmentTypeFlags.Cooldown)) != 0 || ench.SpellId >= 0x8000)
                    continue;
                if (!spellTable.Spells.TryGetValue(ench.SpellId, out var sb))
                    continue;

                double? remaining = ench.Duration < 0.0
                    ? null
                    : (receivedAt + ench.StartTime + ench.Duration) - nowElapsed;
                // retail: the time is left blank once it has run out.
                if (remaining <= 0.0)
                    remaining = null;
                active.Add(new HudEnchantmentEntry
                {
                    SpellId = ench.SpellId,
                    Layer = ench.Layer,
                    Name = sb.Name ?? $"Spell {ench.SpellId}",
                    Description = sb.Desc ?? string.Empty,
                    IconId = sb.Icon,
                    RemainingSeconds = remaining,
                    IsBeneficial = (sb.Bitfield & SpellFormulaResolver.SpellFlagBeneficial) != 0
                });
            }
            hud.SetActiveEnchantments(active, client.Character.IsEnchanted);
        }

        // retail: ComponentTracker::DetermineComponentCategory, 8 is no category.
        private static uint ClassifyComponentCategory(uint wcid)
        {
            var scid = SpellFormulaResolver.WcidToScid(wcid);
            var table = DatManager.PortalDat?.SpellComponentsTable;
            return scid != 0 && table != null && table.SpellComponents.TryGetValue(scid, out var component) ? component.Category : 8u;
        }

        private void OnCombatModeChanged(CombatMode mode)
        {
            if (mode != CombatMode.Melee && mode != CombatMode.Missile)
                return;

            // Retail SetCombatMode clears non-attackable selection (unless self) and auto-targets when entering Melee/Missile.
            if (selectedTargetId != 0 && selectedTargetId != client.Objects.PlayerId)
            {
                // the thing a creature holds gives way to the creature
                var target = GetAttackTarget();
                if (!IsValidCombatTarget(target) || !client.Objects.TryGet(target, out var known))
                    ClearSelection(willinglyLost: true);
                else if (target != selectedTargetId)
                    SelectTarget(target, known);
            }

            if (selectedTargetId == 0 && client.Character.HasOption(CharacterOptions1.AutoTarget))
                TryAutoSelectCombatTarget();
        }

        private void ToggleCombatMode()
        {
            if (phase != Phase.InWorld || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            EnqueueFeedback(inPortalSpace ? "You can't enter combat mode while in portal space" : client.Combat.RequestToggleMode());
        }

        // retail: ClientUISystem::OnAction, the Escape key: stops the character and ends a repeating attack
        private bool InterruptAction()
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return false;

            var moving = !client.Motion.IsStandingStill;
            if (!moving && !client.Combat.IsRepeatAttackInProgress)
                return false;

            client.Motion.StopAll();
            if (moving)
                hud?.AddChatMessage("Action interrupted", null, (ChatMessageType)ChatManager.TransientNoticeChannel);

            CancelRepeatAttack();
            return true;
        }

        private bool TryClearSelectedTarget()
        {
            if (selectedTargetId == 0)
                return false;

            ClearSelection(willinglyLost: true);
            return true;
        }

        private void OnAttackKey(AttackHeight height, bool pressed)
        {
            if (client == null)
                return;

            if (!pressed)
                client.Combat.ReleaseAttack();
            else if (phase == Phase.InWorld && !inPortalSpace && client.Session.State == ClientSessionState.InWorld)
                client.Combat.PressAttack(height);
        }

        // retail: ClientCombatSystem::GetAttackTarget
        private uint GetAttackTarget()
        {
            var selected = selectedTargetId;
            if (selected == 0 || client == null || !client.Objects.TryGet(selected, out var known) || IsObjectOwnedByPlayer(selected))
                return 0;

            return known.WielderId != 0 ? known.WielderId : selected;
        }

        private bool IsValidCombatTarget(uint objectId) =>
            client != null && client.Combat.IsAttackable(objectId);

        private void RecordAttackerAndAutoTarget(string attackerName)
        {
            var currentAttackerId = client?.Character.GetInstanceId(PropertyInstanceId.CurrentAttacker) ?? 0u;
            if (currentAttackerId != 0)
                lastAttackerId = currentAttackerId;
            if (!string.IsNullOrWhiteSpace(attackerName))
                lastAttackerName = attackerName;
            if (currentAttackerId != 0 || !string.IsNullOrWhiteSpace(attackerName))
                lastAttackerTime = inWorldSeconds;

            // Retail Defender/Evasion AutoTarget only triggers when nothing is currently selected (selectedID == 0).
            if (client != null
                && selectedTargetId == 0
                && (client.Combat.Mode == CombatMode.Melee || client.Combat.Mode == CombatMode.Missile)
                && client.Character.HasOption(CharacterOptions1.AutoTarget))
                TryAutoSelectCombatTarget();
        }

        private KnownObject ResolveLastAttackerObject()
        {
            var attackerId = client?.Character.GetInstanceId(PropertyInstanceId.CurrentAttacker) ?? 0u;
            // retail: the attacker only has to be known and within radar range, seen or not
            if (attackerId == 0 || !client.Objects.TryGet(attackerId, out var byId) || !byId.Position.IsInWorld || byId.ContainerId != 0)
                return null;
            if (playerBodyInitialized)
            {
                var playerIndoor = DatWorldCollision.IsIndoor(playerBody.CellId);
                if (!SelectionController.IsWithinSelectionRange(playerBody.WorldOrigin, ResolveObjectOrigin(byId), playerIndoor))
                    return null;
            }
            return byId;
        }

        private void NotifyEnchantmentExpired(uint rawSpellId)
        {
            var baseSpellId = (ushort)(rawSpellId & 0xFFFFu);
            if (baseSpellId == 0 || baseSpellId >= 0x8000 || hud == null || IsMessageTypeGloballySquelched(ChatMessageType.Magic))
                return;

            string text;
            if (baseSpellId == 666)
                text = "Vitae penalty has expired.";
            else if (DatManager.PortalDat?.SpellTable?.Spells.TryGetValue(baseSpellId, out var sb) == true && !string.IsNullOrEmpty(sb.Name))
                text = $"{sb.Name} has expired.";
            else
                return;

            hud.AddChatMessage(text, ChatManager.GetChannelColor(ChatMessageType.Magic), ChatMessageType.Magic);
        }

        private bool HasFocusOrInfusedMagic(MagicSchool school)
        {
            if (client == null)
                return false;

            if (SpellFormulaResolver.GetInfusedMagicProperty(school) is PropertyInt augProp
                && (client.Character.GetInt(augProp) ?? 0) > 0)
                return true;

            var focusWcid = SpellFormulaResolver.GetFocusWcidForSchool(school);
            if (focusWcid == 0)
                return false;

            // retail: ACCWeenieObject::MagicPackIsOwned, a focus takes one of the player's pack slots.
            foreach (var pack in client.Objects.GetSubContainers(client.Objects.PlayerId))
                if (pack.Weenie.ClassId == focusWcid)
                    return true;
            return false;
        }

        private static bool UsableRequiresExternalTarget(Usable usable)
        {
            var targetBits = (Usable)((uint)usable >> 16);
            return (targetBits & (Usable.Wielded | Usable.Contained | Usable.Viewed | Usable.Remote)) != 0;
        }

        private static bool EndowmentRequiresTarget(HudEndowmentInfo endow) =>
            endow.ItemUsable != Usable.Undef
                ? UsableRequiresExternalTarget(endow.ItemUsable)
                : !endow.IsSelfTargeted && endow.TargetType != ItemType.None;

        private void SyncSelectedSpellTargetCompatibility()
        {
            if (hud == null || client == null)
                return;

            ItemType targetType = ItemType.None;
            if (hud.EndowmentSelected && hud.CurrentEndowment is HudEndowmentInfo endow)
            {
                // Retail gmSpellcastingUI drives endowment targeting from the wielded caster's Usable flags.
                var needsTarget = EndowmentRequiresTarget(endow);
                hud.SelectedSpellRequiresTarget = needsTarget;
                if (!needsTarget)
                {
                    hud.IsSelectedSpellTargetCompatible = true;
                    return;
                }
                if (selectedTargetId == 0 || !client.Objects.TryGet(selectedTargetId, out var endowTarget))
                {
                    hud.IsSelectedSpellTargetCompatible = false;
                    return;
                }
                var endowTargetType = endow.TargetType != ItemType.None ? endow.TargetType : ItemType.Creature;
                hud.IsSelectedSpellTargetCompatible = SpellFormulaResolver.CheckTargetCompatibility(
                    endowTargetType,
                    endowTarget.Weenie.Type,
                    endowTarget.Weenie.ObjectFlags,
                    endowTarget.Id == client.Objects.PlayerId,
                    endowTarget.StackSize,
                    endowTarget.Name ?? string.Empty,
                    endowTarget.Weenie.PetOwnerId) == null;
                return;
            }
            else if (hud.SelectedSpellBarSpellId != 0
                && DatManager.PortalDat?.SpellTable?.Spells.TryGetValue(hud.SelectedSpellBarSpellId & 0xFFFFu, out var sb) == true)
                targetType = SpellFormulaResolver.GetSpellTargetType(sb);

            hud.SelectedSpellRequiresTarget = targetType != ItemType.None;
            if (targetType == ItemType.None)
            {
                hud.IsSelectedSpellTargetCompatible = true;
                return;
            }

            if (selectedTargetId == 0 || !client.Objects.TryGet(selectedTargetId, out var target))
            {
                hud.IsSelectedSpellTargetCompatible = false;
                return;
            }

            hud.IsSelectedSpellTargetCompatible = SpellFormulaResolver.CheckTargetCompatibility(
                targetType,
                target.Weenie.Type,
                target.Weenie.ObjectFlags,
                target.Id == client.Objects.PlayerId,
                target.StackSize,
                target.Name ?? string.Empty,
                target.Weenie.PetOwnerId) == null;
        }

        private void RequestCastSpell(uint spellId)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            var baseSpellId = spellId & 0xFFFFu;
            var spellTable = DatManager.PortalDat?.SpellTable;
            if (spellTable == null || !spellTable.Spells.TryGetValue(baseSpellId, out var sb))
                return;

            if (client.Combat.Mode != CombatMode.Magic)
            {
                EnqueueFeedback("You are unprepared to cast a spell");
                return;
            }

            if ((client.Character.GetBool(PropertyBool.SpellComponentsRequired) ?? true) && !HasRequiredSpellComponents(spellTable, baseSpellId, sb))
            {
                hud?.AddChatMessage("You do not have all of this spell's components", null, (ChatMessageType)ChatManager.TransientNoticeChannel);
                return;
            }

            if ((sb.Bitfield & SpellFormulaResolver.SpellFlagSelfTargeted) != 0)
            {
                client.Motion.MaybeStopCompletely();
                var selfId = client.Objects.PlayerId;
                WatchUseTask(selfId != 0
                    ? client.ItemUse.CastTargetedSpellAsync(selfId, baseSpellId, shutdownCts.Token)
                    : client.ItemUse.CastUntargetedSpellAsync(baseSpellId, shutdownCts.Token));
                return;
            }

            var targetType = SpellFormulaResolver.GetFormulaTargetType(sb.Formula);
            if (targetType == ItemType.None)
            {
                client.Motion.MaybeStopCompletely();
                WatchUseTask(client.ItemUse.CastUntargetedSpellAsync(baseSpellId, shutdownCts.Token));
                return;
            }

            if (selectedTargetId == 0)
            {
                EnqueueFeedback("You must select a suitable target before casting this spell");
                return;
            }

            if (!client.Objects.TryGet(selectedTargetId, out var target))
                return;

            var compatError = SpellFormulaResolver.CheckTargetCompatibility(
                targetType,
                target.Weenie.Type,
                target.Weenie.ObjectFlags,
                target.Id == client.Objects.PlayerId,
                target.StackSize,
                target.Name ?? string.Empty,
                target.Weenie.PetOwnerId);
            if (compatError != null)
            {
                EnqueueFeedback(compatError);
                return;
            }

            EnqueueFeedback($"Casting {sb.Name}", isError: false);

            client.Motion.MaybeStopCompletely();
            WatchUseTask(client.ItemUse.CastTargetedSpellAsync(selectedTargetId, baseSpellId, shutdownCts.Token));
        }

        private bool HasRequiredSpellComponents(ACE.DatLoader.FileTypes.SpellTable spellTable, uint baseSpellId, ACE.DatLoader.Entity.SpellBase sb)
        {
            if (sb.Formula == null || sb.Formula.Count == 0)
                return true;

            var formula = HasFocusOrInfusedMagic(sb.School)
                ? SpellFormulaResolver.ResolveScarabOnly(sb.Formula)
                : SpellFormulaResolver.Resolve(spellTable, baseSpellId, options.Account ?? string.Empty);
            for (var i = 0; i < formula.Count; i++)
            {
                var scid = formula[i];
                if (scid == 0)
                    continue;
                var wcid = SpellFormulaResolver.ScidToWcid(scid);
                if (wcid != 0 && !ownedComponentWcids.Contains(wcid))
                    return false;
            }
            return true;
        }

        private void RequestUseEndowment()
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || hud?.CurrentEndowment is not HudEndowmentInfo endow)
                return;

            if (!EndowmentRequiresTarget(endow))
                WatchUseTask(client.ItemUse.UseAsync(endow.ItemObjectId, shutdownCts.Token));
            else if (selectedTargetId != 0)
                WatchUseTask(client.ItemUse.UseAsync(endow.ItemObjectId, selectedTargetId, shutdownCts.Token));
            else
                EnqueueFeedback($"Select your target before using the {endow.ItemName}");
        }

        private void ExamineSpell(uint spellId)
        {
            var spellTable = DatManager.PortalDat?.SpellTable;
            if (hud == null || spellTable == null || !spellTable.Spells.TryGetValue(spellId & 0xFFFFu, out var sb))
                return;

            var level = SpellFormulaResolver.GetSpellLevel(sb);
            // retail: gmExaminationUI::ExamineSpell drops the object's examination, so a late answer can't replace the spell's page.
            if (client?.Session.State == ClientSessionState.InWorld
                && (appraisalTask != null || hud.CurrentExamine is { } shown && shown.EffectiveKind != AppraisalKind.Spell))
            {
                appraisalTask = null;
                client.Session.SendAction(new GameActionIdentifyObject(0));
            }

            var compTable = DatManager.PortalDat?.SpellComponentsTable;
            var formula = HasFocusOrInfusedMagic(sb.School)
                ? SpellFormulaResolver.ResolveScarabOnly(sb.Formula)
                : SpellFormulaResolver.Resolve(spellTable, spellId & 0xFFFFu, options.Account ?? string.Empty);
            var schoolSkill = sb.School switch
            {
                MagicSchool.WarMagic => Skill.WarMagic,
                MagicSchool.LifeMagic => Skill.LifeMagic,
                MagicSchool.ItemEnchantment => Skill.ItemEnchantment,
                MagicSchool.CreatureEnchantment => Skill.CreatureEnchantment,
                MagicSchool.VoidMagic => Skill.VoidMagic,
                _ => Skill.None
            };
            // retail: SpellExamineUI::DetermineSpellRange takes the best magic skill for a spell of no school.
            var casterSkill = 0u;
            if (client != null)
                foreach (var skill in schoolSkill != Skill.None
                    ? new[] { schoolSkill }
                    : new[] { Skill.CreatureEnchantment, Skill.ItemEnchantment, Skill.LifeMagic, Skill.WarMagic, Skill.VoidMagic })
                    casterSkill = Math.Max(casterSkill, ComputeEffectiveSkill(client.Character, skill, 0));
            var rangeMeters = Math.Min(75.0, sb.BaseRangeConstant + sb.BaseRangeMod * casterSkill);

            var data = new AppraisalData
            {
                ObjectId = 0x80000000u | (spellId & 0xFFFFu),
                Kind = AppraisalKind.Spell,
                Name = sb.Name ?? $"Spell {spellId}",
                SpellSchoolName = FormatMagicSchoolName(sb.School),
                SpellLevel = level,
                SpellManaCost = sb.BaseMana,
                SpellManaMod = sb.ManaMod,
                SpellDurationText = sb.Duration <= 0 ? string.Empty
                    : sb.Duration >= 60 ? $"{(uint)(sb.Duration / 60)} min."
                    : $"{(uint)sb.Duration} sec.",
                SpellRangeText = rangeMeters > 0 ? string.Create(CultureInfo.InvariantCulture, $"{rangeMeters / 0.9144:0.0} yds.") : string.Empty,
                Description = sb.Desc ?? string.Empty
            };

            if (compTable != null)
            {
                foreach (var compId in formula)
                {
                    if (compId == 0 || !compTable.SpellComponents.TryGetValue(compId, out var compBase))
                        continue;
                    var compName = compBase.Name ?? $"Component {compId}";
                    // retail: SpellExamineUI::ExamineSpell leaves out a component without an icon.
                    if (compBase.Icon != 0)
                        data.SpellComponents.Add(new SpellComponentRequirement(compName, compBase.Icon, SpellFormulaResolver.ScidToWcid(compId)));
                }
            }

            hud.CurrentExamine = data;
            hud.CurrentExamineIcon = new ItemIconSpec(sb.Icon, SpellId: spellId);
            hud.ShowExaminePanel = true;
        }

        private static string FormatMagicSchoolName(MagicSchool school) => school switch
        {
            MagicSchool.WarMagic => "War Magic",
            MagicSchool.LifeMagic => "Life Magic",
            MagicSchool.ItemEnchantment => "Item Enchantment",
            MagicSchool.CreatureEnchantment => "Creature Enchantment",
            MagicSchool.VoidMagic => "Void Magic",
            _ => school.ToString()
        };
    }
}
