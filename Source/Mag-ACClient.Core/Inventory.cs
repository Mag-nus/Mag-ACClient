using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;
using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Moves the character's items: into a pack, onto the character, onto the ground.
    /// Where the items are is in <see cref="GameClient.Objects"/>, which follows the server's word and not the request.<para />
    /// Like the retail client, it makes one request at a time, and waits for the server to say the item has moved or that it won't move it.
    /// The retail client never gives up on an answer, and neither does this: a request the server never answers stays in the way until the
    /// character leaves the world.
    /// retail: ACCWeenieObject::IsPlayerReadyToMakeInventoryRequest, ACCWeenieObject::RecordRequest
    /// </summary>
    public sealed class Inventory
    {
        private static readonly TaskCreationOptions async = TaskCreationOptions.RunContinuationsAsynchronously;

        // The places a weapon is held: melee, missile, held and two-handed. retail: CInvSlotModule's weaponReadySlot
        private const EquipMask WeaponSlot = (EquipMask)0x3500000;

        // Clothing, armor and a cloak, which are worn in layers. retail: CPlayerSystem::AutoWearIsLegal
        private const EquipMask WornInLayers = (EquipMask)0x8007FFF;

        // Clothing and armor slots (excluding Cloak which has its own dedicated slot).
        private const EquipMask ClothingAndArmor = (EquipMask)0x00007FFF;

        // Single-slot jewelry and aetheria slots.
        private static readonly EquipMask[] SingleAccessorySlots =
        {
            EquipMask.NeckWear,
            EquipMask.TrinketOne,
            EquipMask.SigilOne,
            EquipMask.SigilTwo,
            EquipMask.SigilThree
        };

        // How many things in the way the client will put in the pack for one item: a weapon, then a shield or the ammunition.
        private const int MostUnblocking = 3;

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly Lock gate = new Lock();

        private uint pendingItem;
        private TaskCompletionSource<InventoryResult> pending;

        internal Inventory(ClientSession session, ObjectTable objects)
        {
            this.session = session;
            this.objects = objects;
        }

        /// <summary>
        /// Whether a request is waiting for the server's answer, so that another would be refused.
        /// </summary>
        public bool IsRequestPending
        {
            get
            {
                lock (gate)
                    return pending != null;
            }
        }

        /// <summary>
        /// Puts an item in a container: the character's main pack, by the character's ID, or a side pack.
        /// It is how an item on the ground is picked up, and how one that is worn or wielded is taken off.
        /// retail: ACCWeenieObject::UIAttemptPutInContainer
        /// </summary>
        /// <param name="slot">Where in the container, counting from 0.</param>
        public Task<InventoryResult> PutInContainerAsync(uint itemId, uint containerId, uint slot = 0)
        {
            return RequestAsync(itemId, new GameActionPutItemInContainer(itemId, containerId, (int)slot));
        }

        /// <summary>
        /// Picks an item up into the character's main pack.
        /// </summary>
        public Task<InventoryResult> PickUpAsync(uint itemId)
        {
            return PutInContainerAsync(itemId, session.CharacterId);
        }

        /// <summary>
        /// Wears or wields an item.
        /// retail: ACCWeenieObject::UIAttemptWield
        /// </summary>
        /// <param name="location">Where on the character.</param>
        public Task<InventoryResult> WieldAsync(uint itemId, EquipMask location)
        {
            return RequestAsync(itemId, new GameActionGetAndWieldItem(itemId, location));
        }

        /// <summary>
        /// Wears or wields an item the character carries, as the retail client does when its player uses the item.
        /// Clothing and armor go on wherever they fit, unless something worn is in the way.
        /// A weapon goes in the hand: what is in the way of it, a weapon or a shield or ammunition of another kind, is put in the pack first, one
        /// request at a time.
        /// Jewelry, shields and ammunition aren't done yet, and nor are stacks, which the retail client merges or splits.
        /// retail: ItemHolder::DetermineUseResult, CPlayerSystem::AutoWear, CPlayerSystem::AutoWield
        /// </summary>
        public async Task<EquipResult> EquipAsync(uint itemId)
        {
            var playerId = session.CharacterId;

            for (var round = 0; ; round++)
            {
                if (!objects.TryGet(itemId, out var item) || !IsCarried(item, playerId))
                    return EquipResult.Declined("The character doesn't carry that.");

                if (item.WielderId == playerId)
                    return EquipResult.Declined($"The {item.Name} is already being worn");

                var valid = item.Weenie.ValidLocations ?? EquipMask.None;
                var wielded = objects.GetWielded(playerId);

                // retail: anything with a use in combat, a caster, or an item marked to be wielded when used goes to the hand.
                var isForTheHand = (item.Weenie.CombatUse ?? CombatUse.None) != CombatUse.None || (item.Weenie.Type & ItemType.Caster) != 0 ||
                    (item.Weenie.ObjectFlags & ObjectDescriptionFlag.WieldOnUse) != 0;

                if (!isForTheHand)
                {
                    if ((valid & WornInLayers) == 0)
                        return EquipResult.Declined($"This client doesn't put on the {item.Name} yet: only clothing, armor and weapons.");

                    // retail: nothing may be worn over the same layer of the same part of the body.
                    foreach (var worn in wielded)
                    {
                        if ((worn.WieldLocation & WornInLayers) != 0 && ((worn.Weenie.Priority ?? 0) & (item.Weenie.Priority ?? 0)) != 0)
                            return EquipResult.Declined($"You must remove your {worn.Name} to wear that");
                    }

                    // The whole of where it may go: the server works out which parts it covers.
                    return EquipResult.From(await WieldAsync(itemId, valid).ConfigureAwait(false));
                }

                var hand = valid & WeaponSlot;
                if (hand == 0)
                    return EquipResult.Declined($"This client doesn't wield the {item.Name} yet: only weapons that go in the hand.");

                var blocker = FindBlocker(item, wielded);
                if (blocker == null)
                    return EquipResult.From(await WieldAsync(itemId, hand).ConfigureAwait(false));

                if (round >= MostUnblocking)
                    return EquipResult.Declined($"The {blocker.Name} is still in the way of the {item.Name}.");

                // retail: "Moving %s to your backpack", and the wielding is tried again when the server has moved it.
                var moved = await PutInContainerAsync(blocker.Id, playerId).ConfigureAwait(false);
                if (moved.Outcome != InventoryOutcome.Moved)
                    return EquipResult.From(moved);
            }
        }

        /// <summary>
        /// Wears or wields any equippable item (clothing, armor, cloak, jewelry, aetheria, shield, ammo, main-hand or off-hand weapon),
        /// unblocking conflicting worn items to the main pack and supporting partial stack splits or stack merges on ammo/thrown weapons.
        /// retail: CPlayerSystem::AutoWear, CPlayerSystem::AutoWield, CInvSlotModule::DropItem
        /// </summary>
        public async Task<EquipResult> AutoEquipAsync(
            uint itemId,
            EquipMask? targetSlot = null,
            bool preferLeftHand = false,
            bool allowShieldWithAnyWeapon = false,
            bool allowTrinketSwitching = false,
            int splitAmount = 0)
        {
            var playerId = session.CharacterId;

            for (var round = 0; ; round++)
            {
                if (!objects.TryGet(itemId, out var item) || !IsCarried(item, playerId))
                    return EquipResult.Declined("The character doesn't carry that.");

                var valid = item.Weenie.ValidLocations ?? EquipMask.None;
                if (valid == EquipMask.None)
                    return EquipResult.Declined($"You cannot equip the {item.Name}.");

                var wielded = objects.GetWielded(playerId);
                var wantOffhandMelee = (valid & EquipMask.MeleeWeapon) != 0
                    && (targetSlot == EquipMask.Shield
                        || (!targetSlot.HasValue && (preferLeftHand || (item.Weenie.ObjectFlags & ObjectDescriptionFlag.WieldLeft) != 0)));

                if (item.WielderId == playerId && (!targetSlot.HasValue || (item.WieldLocation & targetSlot.Value) != 0))
                    return EquipResult.Declined($"The {item.Name} is already being worn");

                // 1. Clothing & armor layers (retail gmPaperDollUI::AcceptDragObject requires valid & targetSlot != 0).
                if ((valid & ClothingAndArmor) != 0 && (!targetSlot.HasValue || (valid & targetSlot.Value) != 0))
                {
                    foreach (var worn in wielded)
                        if (worn.Id != itemId && (worn.WieldLocation & WornInLayers) != 0 && ((worn.Weenie.Priority ?? 0) & (item.Weenie.Priority ?? 0)) != 0)
                            return EquipResult.Declined($"You must remove your {worn.Name} to wear that");

                    return EquipResult.From(await WieldOrSplitAsync(item, valid, splitAmount).ConfigureAwait(false));
                }

                // 2. Cloak.
                if ((valid & EquipMask.Cloak) != 0 && (!targetSlot.HasValue || targetSlot.Value == EquipMask.Cloak))
                {
                    var wornCloak = FindWornAt(wielded, EquipMask.Cloak, itemId);
                    if (wornCloak != null)
                    {
                        if (targetSlot.HasValue)
                        {
                            if (round >= MostUnblocking)
                                return EquipResult.Declined($"The {wornCloak.Name} is still in the way of the {item.Name}.");

                            var unblocked = await PutInContainerAsync(wornCloak.Id, playerId).ConfigureAwait(false);
                            if (unblocked.Outcome != InventoryOutcome.Moved)
                                return EquipResult.From(unblocked);
                            goto NextRound;
                        }
                        return EquipResult.Declined($"You must remove your {wornCloak.Name} to wear that");
                    }

                    return EquipResult.From(await WieldOrSplitAsync(item, EquipMask.Cloak, splitAmount).ConfigureAwait(false));
                }

                // 3. Single-slot jewelry & Aetheria sigils (Neck, Trinket, Sigil 1-3).
                foreach (var singleSlot in SingleAccessorySlots)
                {
                    if ((valid & singleSlot) == 0 || (targetSlot.HasValue && targetSlot.Value != singleSlot))
                        continue;

                    var worn = FindWornAt(wielded, singleSlot, itemId);
                    if (worn != null)
                    {
                        if (targetSlot.HasValue || (singleSlot == EquipMask.TrinketOne && allowTrinketSwitching))
                        {
                            if (round >= MostUnblocking)
                                return EquipResult.Declined($"The {worn.Name} is still in the way of the {item.Name}.");

                            var unblocked = await PutInContainerAsync(worn.Id, playerId).ConfigureAwait(false);
                            if (unblocked.Outcome != InventoryOutcome.Moved)
                                return EquipResult.From(unblocked);
                            goto NextRound;
                        }
                        return EquipResult.Declined($"You must remove your {worn.Name} to wear that");
                    }

                    return EquipResult.From(await WieldOrSplitAsync(item, singleSlot, splitAmount).ConfigureAwait(false));
                }

                // 4. Paired jewelry (Wrists / Rings).
                if ((valid & EquipMask.WristWear) != 0 && (!targetSlot.HasValue || (targetSlot.Value & EquipMask.WristWear) != 0))
                {
                    var chosen = ChoosePairedSlot(wielded, itemId, EquipMask.WristWearLeft, EquipMask.WristWearRight, targetSlot, out var blockerObj);
                    if (chosen == EquipMask.None)
                    {
                        if (targetSlot.HasValue && blockerObj != null)
                        {
                            if (round >= MostUnblocking)
                                return EquipResult.Declined($"The {blockerObj.Name} is still in the way of the {item.Name}.");

                            var unblocked = await PutInContainerAsync(blockerObj.Id, playerId).ConfigureAwait(false);
                            if (unblocked.Outcome != InventoryOutcome.Moved)
                                return EquipResult.From(unblocked);
                            goto NextRound;
                        }
                        return EquipResult.Declined(blockerObj != null ? $"You must remove your {blockerObj.Name} to wear that" : "You must remove one of your bracelets to wear that");
                    }

                    return EquipResult.From(await WieldOrSplitAsync(item, chosen, splitAmount).ConfigureAwait(false));
                }

                if ((valid & EquipMask.FingerWear) != 0 && (!targetSlot.HasValue || (targetSlot.Value & EquipMask.FingerWear) != 0))
                {
                    var chosen = ChoosePairedSlot(wielded, itemId, EquipMask.FingerWearLeft, EquipMask.FingerWearRight, targetSlot, out var blockerObj);
                    if (chosen == EquipMask.None)
                    {
                        if (targetSlot.HasValue && blockerObj != null)
                        {
                            if (round >= MostUnblocking)
                                return EquipResult.Declined($"The {blockerObj.Name} is still in the way of the {item.Name}.");

                            var unblocked = await PutInContainerAsync(blockerObj.Id, playerId).ConfigureAwait(false);
                            if (unblocked.Outcome != InventoryOutcome.Moved)
                                return EquipResult.From(unblocked);
                            goto NextRound;
                        }
                        return EquipResult.Declined(blockerObj != null ? $"You must remove your {blockerObj.Name} to wear that" : "You must remove one of your rings to wear that");
                    }

                    return EquipResult.From(await WieldOrSplitAsync(item, chosen, splitAmount).ConfigureAwait(false));
                }

                // 5. Shield or off-hand dual-wield weapon (EquipMask.Shield slot).
                if (((valid & EquipMask.Shield) != 0 && (!targetSlot.HasValue || targetSlot.Value == EquipMask.Shield)) || wantOffhandMelee)
                {
                    // Retail refuses equipping a shield/offhand while wielding a 2H weapon, caster, or ammo launcher.
                    if (!allowShieldWithAnyWeapon)
                    {
                        var mainBlocker = FindMainHandBlockingShield(wielded, itemId);
                        if (mainBlocker != null)
                            return EquipResult.Declined($"You cannot use the {item.Name} while wielding the {mainBlocker.Name}");
                    }

                    var existingOffhand = FindWornAt(wielded, EquipMask.Shield, itemId);
                    if (existingOffhand == null)
                        return EquipResult.From(await WieldOrSplitAsync(item, EquipMask.Shield, splitAmount).ConfigureAwait(false));

                    if (round >= MostUnblocking)
                        return EquipResult.Declined($"The {existingOffhand.Name} is still in the way of the {item.Name}.");

                    var moved = await PutInContainerAsync(existingOffhand.Id, playerId).ConfigureAwait(false);
                    if (moved.Outcome != InventoryOutcome.Moved)
                        return EquipResult.From(moved);
                    goto NextRound;
                }

                // 6. Missile ammunition.
                if ((valid & EquipMask.MissileAmmo) != 0 && (!targetSlot.HasValue || targetSlot.Value == EquipMask.MissileAmmo))
                {
                    // Retail refuses mismatched ammunition rather than unwielding the launcher.
                    var itemAmmoType = item.Weenie.AmmoType ?? AmmoType.None;
                    var weaponBlocker = FindIncompatibleLauncher(wielded, itemAmmoType, itemId);
                    if (weaponBlocker != null)
                        return EquipResult.Declined($"Your {weaponBlocker.Name} cannot use the {item.Name}");

                    var wornAmmo = FindWornAt(wielded, EquipMask.MissileAmmo, itemId);
                    if (wornAmmo != null)
                    {
                        if (CanMergeStacks(item, wornAmmo, out var mergeCount))
                        {
                            var amount = splitAmount > 0 ? Math.Min(splitAmount, mergeCount) : mergeCount;
                            return EquipResult.From(await MergeAsync(itemId, wornAmmo.Id, amount).ConfigureAwait(false));
                        }

                        if (round >= MostUnblocking)
                            return EquipResult.Declined($"The {wornAmmo.Name} is still in the way of the {item.Name}.");

                        var moved = await PutInContainerAsync(wornAmmo.Id, playerId).ConfigureAwait(false);
                        if (moved.Outcome != InventoryOutcome.Moved)
                            return EquipResult.From(moved);
                        goto NextRound;
                    }

                    return EquipResult.From(await WieldOrSplitAsync(item, EquipMask.MissileAmmo, splitAmount).ConfigureAwait(false));
                }

                // 7. Main-hand weapon / caster / held item.
                var hand = valid & WeaponSlot;
                if (hand != EquipMask.None && (!targetSlot.HasValue || (targetSlot.Value & WeaponSlot) != 0))
                {
                    var wornWeapon = FindWornAt(wielded, WeaponSlot, itemId);
                    if (wornWeapon != null && CanMergeStacks(item, wornWeapon, out var mergeCount))
                    {
                        var amount = splitAmount > 0 ? Math.Min(splitAmount, mergeCount) : mergeCount;
                        return EquipResult.From(await MergeAsync(itemId, wornWeapon.Id, amount).ConfigureAwait(false));
                    }

                    var blocker = FindBlockerForAutoEquip(item, wielded, itemId, allowShieldWithAnyWeapon);
                    if (blocker == null)
                        return EquipResult.From(await WieldOrSplitAsync(item, hand, splitAmount).ConfigureAwait(false));

                    if (round >= MostUnblocking)
                        return EquipResult.Declined($"The {blocker.Name} is still in the way of the {item.Name}.");

                    var moved = await PutInContainerAsync(blocker.Id, playerId).ConfigureAwait(false);
                    if (moved.Outcome != InventoryOutcome.Moved)
                        return EquipResult.From(moved);
                    goto NextRound;
                }

                return EquipResult.Declined($"You cannot equip the {item.Name} there.");

                NextRound: ;
            }
        }

        private Task<InventoryResult> WieldOrSplitAsync(KnownObject item, EquipMask location, int splitAmount)
        {
            if (splitAmount > 0 && item.StackSize > 1 && splitAmount < item.StackSize)
                return SplitToWieldAsync(item.Id, location, splitAmount);
            return WieldAsync(item.Id, location);
        }

        private static KnownObject FindWornAt(List<KnownObject> wielded, EquipMask slot, uint ignoreId)
        {
            foreach (var worn in wielded)
                if (worn.Id != ignoreId && (worn.WieldLocation & slot) != 0)
                    return worn;
            return null;
        }

        private static EquipMask ChoosePairedSlot(List<KnownObject> wielded, uint itemId, EquipMask left, EquipMask right, EquipMask? requested, out KnownObject blocker)
        {
            blocker = null;
            if (requested == left)
            {
                var worn = FindWornAt(wielded, left, itemId);
                if (worn == null)
                    return left;
                blocker = worn;
                return EquipMask.None;
            }
            if (requested == right)
            {
                var worn = FindWornAt(wielded, right, itemId);
                if (worn == null)
                    return right;
                blocker = worn;
                return EquipMask.None;
            }

            if (FindWornAt(wielded, left, itemId) == null)
                return left;
            if (FindWornAt(wielded, right, itemId) == null)
                return right;
            return EquipMask.None;
        }

        private static KnownObject FindMainHandBlockingShield(List<KnownObject> wielded, uint ignoreId)
        {
            var mainWeapon = FindWornAt(wielded, WeaponSlot, ignoreId);
            if (mainWeapon == null)
                return null;

            var ammoType = mainWeapon.Weenie.AmmoType ?? AmmoType.None;
            var blocksShield = (mainWeapon.Weenie.CombatUse == CombatUse.Missile && ammoType != AmmoType.None)
                || mainWeapon.Weenie.CombatUse == CombatUse.TwoHanded
                || (mainWeapon.Weenie.Type & ItemType.Caster) != 0;
            return blocksShield ? mainWeapon : null;
        }

        private static KnownObject FindIncompatibleLauncher(List<KnownObject> wielded, AmmoType itemAmmoType, uint ignoreId)
        {
            if (itemAmmoType == AmmoType.None)
                return null;

            var mainWeapon = FindWornAt(wielded, WeaponSlot, ignoreId);
            if (mainWeapon == null)
                return null;

            var launcherAmmo = mainWeapon.Weenie.AmmoType ?? AmmoType.None;
            return launcherAmmo != AmmoType.None && launcherAmmo != itemAmmoType ? mainWeapon : null;
        }

        private static KnownObject FindBlockerForAutoEquip(KnownObject weapon, List<KnownObject> wielded, uint ignoreId, bool allowShieldWithAnyWeapon)
        {
            KnownObject shield = null;
            KnownObject ammunition = null;

            foreach (var worn in wielded)
            {
                if (worn.Id == ignoreId)
                    continue;
                if ((worn.WieldLocation & WeaponSlot) != 0)
                    return worn;
                if ((worn.WieldLocation & EquipMask.Shield) != 0)
                    shield = worn;
                else if ((worn.WieldLocation & EquipMask.MissileAmmo) != 0)
                    ammunition = worn;
            }

            var ammoType = weapon.Weenie.AmmoType ?? AmmoType.None;
            var needsBothHands = (weapon.Weenie.CombatUse == CombatUse.Missile && ammoType != AmmoType.None)
                || weapon.Weenie.CombatUse == CombatUse.TwoHanded
                || (weapon.Weenie.Type & ItemType.Caster) != 0;

            if (shield != null && needsBothHands && !allowShieldWithAnyWeapon)
                return shield;

            if (ammunition != null && ammoType != AmmoType.None && (ammunition.Weenie.AmmoType ?? AmmoType.None) != ammoType)
                return ammunition;

            return null;
        }

        public static bool CanMergeStacks(KnownObject source, KnownObject dest, out int mergeAmount)
        {
            mergeAmount = 0;
            if (source == null || dest == null || source.Id == dest.Id)
                return false;

            var maxStack = dest.Weenie.MaxStackSize ?? 0;
            if (maxStack <= 1 || source.StackSize == 0 || dest.StackSize == 0 || dest.StackSize >= maxStack)
                return false;

            if (source.Weenie.ClassId != dest.Weenie.ClassId)
                return false;

            var room = (int)(maxStack - dest.StackSize);
            mergeAmount = (int)Math.Min(source.StackSize, (uint)room);
            return mergeAmount > 0;
        }

        /// <summary>
        /// Takes off something the character wears or wields, into its main pack, as the retail client does when its player uses the item.
        /// retail: CPlayerSystem::PlaceInBackpack
        /// </summary>
        public async Task<EquipResult> UnequipAsync(uint itemId)
        {
            var playerId = session.CharacterId;

            if (!objects.TryGet(itemId, out var item) || item.WielderId != playerId)
                return EquipResult.Declined("The character isn't wearing or wielding that.");

            return EquipResult.From(await PutInContainerAsync(itemId, playerId).ConfigureAwait(false));
        }

        /// <summary>
        /// What the character wields that has to come off before a weapon can go in its hand, or null.
        /// retail: CPlayerSystem::AutoWield, ACCWeenieObject::BlocksUseOfShield
        /// </summary>
        private static KnownObject FindBlocker(KnownObject weapon, List<KnownObject> wielded)
        {
            KnownObject shield = null;
            KnownObject ammunition = null;

            foreach (var worn in wielded)
            {
                if ((worn.WieldLocation & WeaponSlot) != 0)
                    return worn;

                if ((worn.WieldLocation & EquipMask.Shield) != 0)
                    shield = worn;
                else if ((worn.WieldLocation & EquipMask.MissileAmmo) != 0)
                    ammunition = worn;
            }

            var ammoType = weapon.Weenie.AmmoType ?? AmmoType.None;

            // A launcher that takes ammunition, a two-handed weapon and a caster leave no hand for a shield.
            var needsBothHands = weapon.Weenie.CombatUse == CombatUse.Missile && ammoType != AmmoType.None || weapon.Weenie.CombatUse == CombatUse.TwoHanded ||
                (weapon.Weenie.Type & ItemType.Caster) != 0;

            if (shield != null && needsBothHands)
                return shield;

            if (ammunition != null && ammoType != AmmoType.None && (ammunition.Weenie.AmmoType ?? AmmoType.None) != ammoType)
                return ammunition;

            return null;
        }

        /// <summary>
        /// Whether the character has the item on it: in its pack or a side pack, or worn.
        /// </summary>
        private bool IsCarried(KnownObject item, uint playerId)
        {
            if (item.ContainerId == playerId || item.WielderId == playerId)
                return true;

            return item.ContainerId != 0 && objects.TryGet(item.ContainerId, out var pack) && pack.ContainerId == playerId;
        }

        /// <summary>
        /// Drops an item on the ground.
        /// retail: ACCWeenieObject::UIAttemptPutIn3D
        /// </summary>
        public Task<InventoryResult> DropAsync(uint itemId)
        {
            return RequestAsync(itemId, new GameActionDropItem(itemId));
        }

        /// <summary>
        /// Gives an item (or stack portion) to a creature or player.
        /// retail: ACCWeenieObject::UIAttemptGiveObject -> GameActionGiveObjectRequest (0x00CD)
        /// </summary>
        public Task<InventoryResult> GiveAsync(uint targetId, uint itemId, int amount = 1)
        {
            return RequestAsync(itemId, new GameActionGiveObjectRequest(targetId, itemId, Math.Max(1, amount)));
        }

        /// <summary>
        /// Splits a stack into a container slot.
        /// retail: GameActionStackableSplitToContainer (0x0055)
        /// </summary>
        public Task<InventoryResult> SplitToContainerAsync(uint stackId, uint containerId, uint slot, int amount)
        {
            return RequestAsync(stackId, new GameActionStackableSplitToContainer(stackId, containerId, (int)slot, Math.Max(1, amount)));
        }

        /// <summary>
        /// Splits a stack and drops the split portion on the ground.
        /// retail: GameActionStackableSplitTo3D (0x0056)
        /// </summary>
        public Task<InventoryResult> SplitTo3DAsync(uint stackId, int amount)
        {
            return RequestAsync(stackId, new GameActionStackableSplitTo3D(stackId, Math.Max(1, amount)));
        }

        /// <summary>
        /// Splits a stack and wields the split portion.
        /// retail: GameActionStackableSplitToWield (0x019B)
        /// </summary>
        public Task<InventoryResult> SplitToWieldAsync(uint stackId, EquipMask location, int amount)
        {
            return RequestAsync(stackId, new GameActionStackableSplitToWield(stackId, location, Math.Max(1, amount)));
        }

        /// <summary>
        /// Merges part or all of one stack into another stack of the same class.
        /// retail: GameActionStackableMerge (0x0054)
        /// </summary>
        public Task<InventoryResult> MergeAsync(uint fromId, uint toId, int amount)
        {
            return RequestAsync(fromId, new GameActionStackableMerge(fromId, toId, Math.Max(1, amount)));
        }

        /// <summary>
        /// Notifies the server that the player closed a ground container.
        /// retail: GameActionNoLongerViewingContents (0x0195)
        /// </summary>
        public void CloseGroundContainer(uint containerId)
        {
            if (containerId != 0)
                session.SendAction(new GameActionNoLongerViewingContents(containerId));
        }

        /// <summary>
        /// Takes the server's answers.
        /// </summary>
        internal void Process(ArrivedMessage message)
        {
            switch ((GameMessageOpcode)message.Opcode)
            {
                // retail: ACCWeenieObject::Remove
                case GameMessageOpcode.InventoryRemoveObject:
                    if (message.TryRead(out GameMessageInventoryRemoveObject removed))
                        Complete(removed.ObjectId, new InventoryResult(InventoryOutcome.Moved, WeenieError.None));

                    break;

                // An item put on a stack of its kind isn't moved: the server changes the stacks' sizes.
                // retail: ACCWeenieObject::ServerSaysSetStackSize
                case GameMessageOpcode.SetStackSize:
                    if (message.TryRead(out GameMessageSetStackSize stack))
                        Complete(stack.ObjectId, new InventoryResult(InventoryOutcome.Moved, WeenieError.None));

                    break;

                // retail: ACCWeenieObject::ServerSaysMoveItem ends the request if it was for this item.
                case GameMessageOpcode.GameEvent:
                    if (ItemMove.TryRead(message, out var move))
                        Complete(move.ItemId, new InventoryResult(InventoryOutcome.Moved, WeenieError.None));
                    else if (message.TryReadEvent(out GameEventInventoryServerSaveFailed failed))
                        Fail(failed.Error);

                    break;
            }
        }

        /// <summary>
        /// Completes when no request is waiting for the server's answer.
        /// </summary>
        internal async Task WhenIdleAsync(CancellationToken cancellationToken)
        {
            Task request;

            lock (gate)
                request = pending?.Task;

            if (request == null)
                return;

            await request.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            cancellationToken.ThrowIfCancellationRequested();
        }

        /// <summary>
        /// Forgets a request that belongs to a world session that is over.
        /// </summary>
        internal void Reset()
        {
            TaskCompletionSource<InventoryResult> abandoned;

            lock (gate)
            {
                abandoned = pending;
                pending = null;
                pendingItem = 0;
            }

            abandoned?.TrySetCanceled();
        }

        private Task<InventoryResult> RequestAsync<T>(uint itemId, in T action) where T : IGameAction<T>
        {
            TaskCompletionSource<InventoryResult> request;

            lock (gate)
            {
                if (pending != null)
                    return Task.FromResult(new InventoryResult(InventoryOutcome.Busy, WeenieError.None));

                request = pending = new TaskCompletionSource<InventoryResult>(async);
                pendingItem = itemId;
            }

            try
            {
                session.SendAction(action);
            }
            catch
            {
                Reset();
                throw;
            }

            return request.Task;
        }

        private void Complete(uint itemId, InventoryResult result)
        {
            TaskCompletionSource<InventoryResult> answered;

            lock (gate)
            {
                if (pending == null || itemId != pendingItem)
                    return;

                answered = pending;
                pending = null;
                pendingItem = 0;
            }

            answered.TrySetResult(result);
        }

        /// <summary>
        /// The server's refusal is taken to be about the request in hand, whichever item it names.
        /// retail: the InventoryServerSaveFailed case in the event dispatch, ACCWeenieObject::ServerSaysAttemptFailed
        /// </summary>
        private void Fail(WeenieError error)
        {
            TaskCompletionSource<InventoryResult> answered;

            lock (gate)
            {
                answered = pending;
                pending = null;
                pendingItem = 0;
            }

            answered?.TrySetResult(new InventoryResult(InventoryOutcome.Refused, error));
        }
    }
}
