using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using ACE.DatLoader;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;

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

            var compEntries = new List<SpellComponentEntry>(ownedByWcid.Count);
            foreach (var (wcid, info) in ownedByWcid)
            {
                compEntries.Add(new SpellComponentEntry
                {
                    WeenieClassId = wcid,
                    Name = info.Name,
                    Category = ClassifyComponentCategory(wcid, info.Name),
                    Icon = info.Icon,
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
            var ammoCount = 0;
            foreach (var worn in client.Objects.GetWielded(playerId))
                if ((worn.WieldLocation & EquipMask.MissileAmmo) != 0
                    || ((worn.WieldLocation & EquipMask.MissileWeapon) != 0 && worn.StackSize > 1))
                    ammoCount += Math.Max(1, (int)worn.StackSize);
            hud.MissileAmmoCount = ammoCount > 0 ? ammoCount : null;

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
                    : Math.Max(0.0, (receivedAt + ench.StartTime + ench.Duration) - nowElapsed);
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
            hud.SetActiveEnchantments(active);
        }

        private static uint ClassifyComponentCategory(uint wcid, string name)
        {
            var table = DatManager.PortalDat?.SpellComponentsTable;
            if (table != null)
            {
                var scid = SpellFormulaResolver.WcidToScid(wcid);
                if (scid != 0 && table.SpellComponents.TryGetValue(scid, out var byScid))
                    return byScid.Category < 7 ? byScid.Category : 3u;
                if (!string.IsNullOrEmpty(name))
                    foreach (var comp in table.SpellComponents.Values)
                        if (string.Equals(comp.Name, name, StringComparison.OrdinalIgnoreCase))
                            return comp.Category < 7 ? comp.Category : 3u;
            }

            if (string.IsNullOrEmpty(name))
                return 3;
            if (name.Contains("Scarab", StringComparison.OrdinalIgnoreCase))
                return 0;
            if (name.Contains("Taper", StringComparison.OrdinalIgnoreCase))
                return 5;
            if (name.Contains("Talisman", StringComparison.OrdinalIgnoreCase))
                return 4;
            if (name.Contains("Pea", StringComparison.OrdinalIgnoreCase))
                return 6;
            return 3;
        }

        private void OnCombatModeChanged(CombatMode mode)
        {
            if (mode == CombatMode.NonCombat)
            {
                queuedAttack = null;
                heldAttackHeight = null;
                attackCancelTime = -1.0;
                lastAttackTargetId = 0;
                client?.Combat.AbandonAttack();
                hud?.CancelAttackCharge();
                return;
            }

            if (mode != CombatMode.Melee && mode != CombatMode.Missile)
                return;

            // Retail SetCombatMode clears non-attackable selection (unless self) and auto-targets when entering Melee/Missile.
            if (selectedTargetId != 0 && selectedTargetId != client.Objects.PlayerId && !IsValidCombatTarget(selectedTargetId))
                ClearSelection(willinglyLost: true);

            if (selectedTargetId == 0 && client.Character.HasOption(CharacterOptions1.AutoTarget))
                TryAutoSelectCombatTarget();
        }

        private void ToggleCombatMode()
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            var targetMode = client.Combat.Mode != CombatMode.NonCombat
                ? CombatMode.NonCombat
                : client.Combat.GetDefaultMode();
            if (client.Combat.Mode == CombatMode.NonCombat && targetMode == CombatMode.NonCombat)
            {
                var err = client.Combat.ToggleMode();
                if (!string.IsNullOrEmpty(err))
                    EnqueueFeedback(err);
                return;
            }

            // Retail ClientCombatSystem::SetCombatMode defers player-requested switches while !PlayerInReadyPosition(false).
            if (!IsPlayerInReadyPosition(considerAttackingReady: false))
            {
                pendingCombatMode = targetMode;
                return;
            }

            pendingCombatMode = null;
            ApplyCombatModeChange(targetMode);
        }

        private void ApplyCombatModeChange(CombatMode targetMode)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            var error = client.Combat.SetMode(targetMode);
            if (!string.IsNullOrEmpty(error))
            {
                EnqueueFeedback(error);
                return;
            }

            lastSyncedCombatMode = client.Combat.Mode;
            OnCombatModeChanged(client.Combat.Mode);
        }

        // retail: ClientUISystem::OnAction, the Escape key: stops the character and ends a repeating attack
        private bool InterruptAction()
        {
            if (client == null || client.Session.State != ClientSessionState.InWorld)
                return false;

            var moving = !client.Motion.IsStandingStill;
            var attacking = queuedAttack.HasValue || client.Combat.IsAttackInProgress || (hud != null && hud.IsChargingAttack);
            if (!moving && !attacking)
                return false;

            client.Motion.StopAll();
            if (moving)
                hud?.AddChatMessage("Action interrupted", null, (ChatMessageType)ChatManager.TransientNoticeChannel);

            if (attacking)
            {
                queuedAttack = null;
                attackCancelTime = inWorldSeconds;
                client.Combat.CancelAttack();
                hud?.CancelAttackCharge();
            }

            return true;
        }

        private bool TryClearSelectedTarget()
        {
            if (selectedTargetId == 0)
                return false;

            ClearSelection(willinglyLost: true);
            return true;
        }

        private bool IsPlayerInReadyPosition(bool considerAttackingReady = true) =>
            client == null || !client.Motion.IsAvailable || client.Motion.IsPlayerInReadyPosition(client.Combat.Mode, considerAttackingReady);

        private bool ValidateAndPrepareAttackStart(bool newRequest)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || client.Session.State != ClientSessionState.InWorld)
                return false;

            var mode = client.Combat.Mode;
            if (mode != CombatMode.Melee && mode != CombatMode.Missile)
                return false;

            // Retail StartAttackRequest allows pre-charging <PBAR> without a target in Advanced Combat, deferring validation to release.
            if (hud?.AdvancedCombatUi != true && !IsValidCombatTarget(selectedTargetId))
            {
                EnqueueFeedback("You must select a valid combat target before attacking");
                return false;
            }

            // retail: ClientCombatSystem::StartAttackRequest stops a new request; a key still held builds again without
            if (newRequest)
            {
                client.Motion.CancelJump();
                client.Motion.MaybeStopCompletely();
            }

            return IsPlayerInReadyPosition();
        }

        private void OnAttackKey(AttackHeight height, bool pressed)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || hud == null)
                return;

            if (pressed)
            {
                heldAttackHeight = height;
                hud.BeginAttackCharge(height);
            }
            else
            {
                if (heldAttackHeight == height)
                    heldAttackHeight = null;
                hud.ReleaseAttackCharge();
            }
        }

        private void ExecuteCombatAttack(AttackHeight height, float power)
        {
            if (phase != Phase.InWorld || inPortalSpace || client == null || client.Session.State != ClientSessionState.InWorld)
                return;

            var mode = client.Combat.Mode;
            if (mode != CombatMode.Melee && mode != CombatMode.Missile)
                return;

            if (!IsValidCombatTarget(selectedTargetId))
            {
                EnqueueFeedback("You must select a valid combat target before attacking");
                hud?.CancelAttackCharge();
                return;
            }

            if (!IsPlayerInReadyPosition())
            {
                hud?.CancelAttackCharge();
                return;
            }

            // Retail EndAttackRequest queues attacks pressed while a server response is pending for replay in AttackDone.
            if (client.Combat.IsAttackInProgress)
            {
                queuedAttack = (height, power);
                return;
            }

            lastSentAttackPower = power;
            lastAttackTargetId = selectedTargetId;
            lastAttackActivityTime = inWorldSeconds;
            attackCancelTime = -1.0;
            var task = mode == CombatMode.Missile
                ? client.Combat.FireMissileAsync(selectedTargetId, height, power)
                : client.Combat.AttackAsync(selectedTargetId, height, power);
            WatchAttackTask(task);
        }

        private void OnOverchargeRepeatFollowUp(AttackHeight height, float desiredPower)
        {
            if (client == null || !client.Combat.RepeatsAttacks || !IsValidCombatTarget(selectedTargetId))
                return;

            lastSentAttackPower = desiredPower;
            client.Combat.SendRepeatPowerUpdate(selectedTargetId, height, desiredPower, allowWhileAwaitingDone: true);
        }

        private void OnDesiredAttackPowerChanged(float power)
        {
            // Retail applies slider changes on the next AttackDone while auto-repeating rather than cancelling the in-flight swing.
        }

        private void WatchAttackTask(Task<AttackResult> task)
        {
            _ = task.ContinueWith((Task<AttackResult> t) =>
            {
                if (t.IsCompletedSuccessfully)
                {
                    var res = t.Result;
                    if (res.Outcome == AttackOutcome.Declined && !string.IsNullOrEmpty(res.Message))
                        EnqueueFeedback(res.Message);
                }
            }, TaskScheduler.Default);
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
            if (attackerId == 0 || attackerId == client.Objects.PlayerId)
                return null;
            if (!client.Objects.TryGet(attackerId, out var byId) || !byId.Position.IsInWorld || byId.ContainerId != 0)
                return null;
            if (!bridge.TryGetVisual(attackerId, out var vis) || vis.NoDraw)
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

            var playerId = client.Objects.PlayerId;
            foreach (var item in client.Objects.GetContainerItems(playerId))
                if (item.Weenie.ClassId == focusWcid)
                    return true;
            foreach (var pack in client.Objects.GetSubContainers(playerId))
                foreach (var item in client.Objects.GetContainerItems(pack.Id))
                    if (item.Weenie.ClassId == focusWcid)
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
                    endowTarget.Name ?? string.Empty) == null;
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
                target.Name ?? string.Empty) == null;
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

            if (!HasRequiredSpellComponents(spellTable, baseSpellId, sb))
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

            if (selectedTargetId == 0 || !client.Objects.TryGet(selectedTargetId, out var target))
            {
                EnqueueFeedback("You must select a target for that spell.");
                return;
            }

            var compatError = SpellFormulaResolver.CheckTargetCompatibility(
                targetType,
                target.Weenie.Type,
                target.Weenie.ObjectFlags,
                target.Id == client.Objects.PlayerId,
                target.StackSize,
                target.Name ?? string.Empty);
            if (compatError != null)
            {
                EnqueueFeedback(compatError);
                return;
            }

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

            if (EndowmentRequiresTarget(endow) && selectedTargetId != 0)
                WatchUseTask(client.ItemUse.UseAsync(endow.ItemObjectId, selectedTargetId, shutdownCts.Token));
            else
                WatchUseTask(client.ItemUse.UseAsync(endow.ItemObjectId, shutdownCts.Token));
        }

        private void ExamineSpell(uint spellId)
        {
            var spellTable = DatManager.PortalDat?.SpellTable;
            if (hud == null || spellTable == null || !spellTable.Spells.TryGetValue(spellId & 0xFFFFu, out var sb))
                return;

            var level = SpellFormulaResolver.GetSpellLevel(sb);
            var compTable = DatManager.PortalDat?.SpellComponentsTable;
            var formula = HasFocusOrInfusedMagic(sb.School)
                ? SpellFormulaResolver.ResolveScarabOnly(sb.Formula)
                : SpellFormulaResolver.Resolve(spellTable, spellId & 0xFFFFu, options.Account ?? string.Empty);
            var words = compTable != null
                ? ACE.DatLoader.FileTypes.SpellComponentsTable.GetSpellWords(compTable, formula)
                : string.Empty;

            var schoolSkill = sb.School switch
            {
                MagicSchool.WarMagic => Skill.WarMagic,
                MagicSchool.LifeMagic => Skill.LifeMagic,
                MagicSchool.ItemEnchantment => Skill.ItemEnchantment,
                MagicSchool.CreatureEnchantment => Skill.CreatureEnchantment,
                MagicSchool.VoidMagic => Skill.VoidMagic,
                _ => Skill.None
            };
            var casterSkill = schoolSkill != Skill.None && client != null ? ComputeEffectiveSkill(client.Character, schoolSkill, 0) : 0u;
            var rangeMeters = sb.BaseRangeConstant > 0 ? Math.Min(75.0, sb.BaseRangeConstant + sb.BaseRangeMod * casterSkill) : 0.0;

            var data = new AppraisalData
            {
                ObjectId = 0x80000000u | (spellId & 0xFFFFu),
                Kind = AppraisalKind.Spell,
                Name = sb.Name ?? $"Spell {spellId}",
                SpellSchoolName = FormatMagicSchoolName(sb.School),
                SpellLevel = level,
                SpellManaCost = sb.BaseMana,
                SpellManaMod = sb.ManaMod,
                SpellDurationText = sb.Duration > 0 ? SpellFormulaResolver.FormatEnchantmentDuration(sb.Duration) : string.Empty,
                SpellRangeText = rangeMeters > 0 ? $"{rangeMeters / 0.9144:0.#} yds" : string.Empty,
                SpellWords = words,
                Description = sb.Desc ?? string.Empty
            };

            if (compTable != null)
            {
                var componentsRequired = client?.Character.GetBool(PropertyBool.SpellComponentsRequired) ?? true;
                var ownedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in hud.SpellComponents)
                    if (c.OwnedCount > 0)
                        ownedNames.Add(c.Name);

                foreach (var compId in formula)
                {
                    if (compId == 0 || !compTable.SpellComponents.TryGetValue(compId, out var compBase))
                        continue;
                    var compName = compBase.Name ?? $"Component {compId}";
                    var missing = componentsRequired && !ownedNames.Contains(compName);
                    data.SpellComponents.Add(new SpellComponentRequirement(compName, compBase.Icon, missing));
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
