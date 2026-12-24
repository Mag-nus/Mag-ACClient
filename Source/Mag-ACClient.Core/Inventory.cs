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

        private const EquipMask ArmorSlots = (EquipMask)0x00007E00;

        private const EquipMask JewelrySlots = (EquipMask)0x740F8000;

        // The order the retail client tries them in: right before left.
        private static readonly EquipMask[] JewelryOrder =
        {
            EquipMask.NeckWear,
            EquipMask.TrinketOne,
            EquipMask.SigilOne,
            EquipMask.SigilTwo,
            EquipMask.SigilThree,
            EquipMask.WristWearRight,
            EquipMask.WristWearLeft,
            EquipMask.FingerWearRight,
            EquipMask.FingerWearLeft
        };

        // How many things in the way the client will put in the pack for one item: a weapon, then a shield or the ammunition.
        private const int MostUnblocking = 3;

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly Trade trade;
        private readonly Combat combat;
        private readonly Lock gate = new Lock();

        private uint pendingItem;
        private Request pendingRequest;
        private TaskCompletionSource<InventoryResult> pending;

        internal Inventory(ClientSession session, ObjectTable objects, Trade trade, Combat combat)
        {
            this.session = session;
            this.objects = objects;
            this.trade = trade;
            this.combat = combat;
        }

        // What the request in hand is, which a refusal is worded after. retail: InventoryRequest
        private enum Request
        {
            None,
            Merge,
            Split,
            Move,
            PickUp,
            PutInContainer,
            Drop,
            Wield,
            Give = 9,
            ShopEvent
        }

        /// <summary>
        /// Raised when a stack is sent onto another, with both IDs: the destination takes the source's place in the selection and on the
        /// shortcut bar.
        /// retail: ItemHolder::AttemptMerge, CM_UI::SendNotice_FullMergingItem
        /// </summary>
        public event Action<uint, uint> Merging;

        /// <summary>
        /// Raised with the retail client's text when something worn is put in the pack to make way.
        /// </summary>
        public event Action<string> Moving;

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
            var request = IsInWorld(itemId) ? Request.PickUp : Request.PutInContainer;
            return RequestAsync(itemId, new GameActionPutItemInContainer(itemId, containerId, (int)slot), request);
        }

        /// <summary>
        /// Picks an item up or takes it off, into a stack the character carries, the preferred pack or the first with room.
        /// retail: CPlayerSystem::PlaceInBackpack
        /// </summary>
        /// <param name="preferredContainerId">The open pack, or 0 for the main pack.</param>
        /// <param name="splitAmount">How much of a stack, or 0 for all of it.</param>
        public Task<InventoryResult> PickUpAsync(uint itemId, uint preferredContainerId = 0, int splitAmount = 0)
        {
            var playerId = session.CharacterId;
            return PlaceAsync(itemId, playerId, preferredContainerId != 0 ? preferredContainerId : playerId, merge: true, splitAmount: splitAmount);
        }

        /// <summary>
        /// Puts an item into a container as the retail client does on a pick-up, an unequip or a drop on a pack: onto a stack of its kind
        /// if asked, else into the preferred container, the top one, or the first of the top one's packs with room.
        /// retail: ItemHolder::AttemptToPlaceInContainer
        /// </summary>
        /// <param name="topContainerId">The character's ID, or the pack or ground container dropped on.</param>
        /// <param name="slot">Where in the container, counting from 0.</param>
        /// <param name="splitAmount">How much of a stack, or 0 for all of it.</param>
        public Task<InventoryResult> PlaceAsync(uint itemId, uint topContainerId, uint preferredContainerId = 0, bool merge = false, uint slot = 0,
            int splitAmount = 0)
        {
            if (IsRequestPending)
                return Task.FromResult(new InventoryResult(InventoryOutcome.Busy, WeenieError.None));

            var problem = WhyNotPlaced(itemId, topContainerId);
            if (problem != null)
                return Declined(problem);

            objects.TryGet(itemId, out var item);
            var count = (int)Math.Max(1, item.StackSize);
            var isSplit = splitAmount > 0 && splitAmount < count;
            var amount = isSplit ? splitAmount : count;

            if (merge && FindStackWithRoom(item, topContainerId, amount) is KnownObject stack)
                return MergeAsync(itemId, stack.Id, amount);

            var target = FindContainerWithRoom(item, topContainerId, preferredContainerId, isSplit);
            if (target == 0)
                return Declined(FullMessage(item, topContainerId));

            return isSplit ? SplitToContainerAsync(itemId, target, slot, splitAmount) : PutInContainerAsync(itemId, target, slot);
        }

        // retail: ItemHolder::AttemptToPlaceInContainer_IsItemLegal, ItemHolder::AttemptToPlaceInContainer_IsContainerLegal
        private string WhyNotPlaced(uint itemId, uint containerId)
        {
            var playerId = session.CharacterId;

            if (!objects.TryGet(itemId, out var item))
                return "That item is not valid!";

            if (itemId == playerId)
                return "You cannot place yourself within a container!";

            if (item.Weenie.Type == ItemType.Creature)
                return "You cannot pick up creatures!";

            if ((item.Weenie.ObjectFlags & ObjectDescriptionFlag.Stuck) != 0 && item.ContainerId == 0 && item.WielderId == 0)
                return $"The {item.AppropriateName} cannot be picked up!";

            if (item.WielderId != 0 && !IsCarried(item, playerId))
                return $"The {item.AppropriateName} is being wielded by someone else!";

            if (ObjectTable.IsContainerObject(item) && (item.Weenie.ContainersCapacity ?? 0) != 0)
                return $"The {item.AppropriateName} can't be picked up!";

            // The character's own object may not be followed, and then the server has the say on it.
            var isFollowed = objects.TryGet(containerId, out var container);
            if (!isFollowed && containerId != playerId)
                return "The destination container is not valid!";

            if (containerId == itemId)
                return "You cannot place an object within itself!";

            if (!isFollowed)
                return null;

            if (containerId != playerId && (container.Weenie.ObjectFlags & ObjectDescriptionFlag.Openable) == 0)
                return $"The {container.AppropriateName} is locked";

            if (IsBeingTraded(containerId))
                return $"The {container.AppropriateName} is being traded";

            return WhyNotOnHook(item, container);
        }

        // retail: ItemHolder::CheckHookStatus
        private static string WhyNotOnHook(KnownObject item, KnownObject container)
        {
            var hook = container.Weenie.HookType ?? 0;
            var types = container.Weenie.HookItemTypes ?? ItemType.None;
            if (hook == 0 || types == ItemType.None)
                return null;

            if (container.Weenie.HouseOwnerId is null or 0)
                return "That item cannot be placed on the hook. You must own the house to manipulate the hook.";

            return ((item.Weenie.HookType ?? 0) & hook) != 0 && (types & item.Weenie.Type) != 0 ? null : "That item cannot be placed on the hook.";
        }

        // The first stack the character has, in the top container or its packs, that takes the whole amount. retail: ItemHolder::AttemptAutoMerge
        private KnownObject FindStackWithRoom(KnownObject item, uint topContainerId, int amount)
        {
            foreach (var other in objects.GetContainerItems(topContainerId))
            {
                if (CanMergeStacks(item, other, out var room) && room >= amount && !IsBeingTraded(other.Id))
                    return other;
            }

            foreach (var pack in objects.GetSubContainers(topContainerId))
            {
                foreach (var other in objects.GetContainerItems(pack.Id))
                {
                    if (CanMergeStacks(item, other, out var room) && room >= amount && !IsBeingTraded(other.Id))
                        return other;
                }
            }

            return null;
        }

        private uint FindContainerWithRoom(KnownObject item, uint topContainerId, uint preferredContainerId, bool isSplit)
        {
            if (preferredContainerId != 0 && Fits(item, preferredContainerId, isSplit))
                return preferredContainerId;

            if (Fits(item, topContainerId, isSplit))
                return topContainerId;

            foreach (var pack in objects.GetSubContainers(topContainerId))
            {
                if (Fits(item, pack.Id, isSplit))
                    return pack.Id;
            }

            return 0;
        }

        // retail: ItemHolder::WillItemFitInContainer
        private bool Fits(KnownObject item, uint containerId, bool isSplit)
        {
            if (containerId == item.Id)
                return false;

            if (!objects.TryGet(containerId, out var container))
                return containerId == session.CharacterId;

            if (containerId != session.CharacterId && (container.Weenie.ObjectFlags & ObjectDescriptionFlag.Openable) == 0)
                return false;

            if (IsBeingTraded(containerId) || WhyNotOnHook(item, container) != null)
                return false;

            var isPack = ObjectTable.IsContainerObject(item);
            var capacity = (isPack ? container.Weenie.ContainersCapacity : container.Weenie.ItemsCapacity) ?? 0;
            var contents = isPack ? objects.GetSubContainers(containerId) : objects.GetContainerItems(containerId);

            // A capacity of -1 is no limit.
            if (capacity == byte.MaxValue || contents.Count < capacity)
                return true;

            return (isPack || !isSplit) && contents.Exists(other => other.Id == item.Id);
        }

        private string FullMessage(KnownObject item, uint topContainerId)
        {
            objects.TryGet(topContainerId, out var top);
            var name = top?.AppropriateName;

            if (topContainerId == session.CharacterId)
                return ObjectTable.IsContainerObject(item) ? $"{name} can carry no more containers!" : $"{name} is completely full!";

            return ObjectTable.IsContainerObject(item) ? $"The {name} can fit no more containers!" : $"The {name} is completely full!";
        }

        private bool IsBeingTraded(uint objectId)
        {
            return trade.IsOpen && (trade.GetOwnItems().AsSpan().Contains(objectId) || trade.GetPartnerItems().AsSpan().Contains(objectId));
        }

        private static Task<InventoryResult> Declined(string message)
        {
            return Task.FromResult(new InventoryResult(InventoryOutcome.Declined, WeenieError.None, message));
        }

        // Loose in the world, which a refusal words as picking up or moving.
        private bool IsInWorld(uint itemId)
        {
            return objects.TryGet(itemId, out var item) && item.ContainerId == 0 && item.WielderId == 0;
        }

        /// <summary>
        /// Wears or wields an item.
        /// retail: ACCWeenieObject::UIAttemptWield
        /// </summary>
        /// <param name="location">Where on the character.</param>
        public Task<InventoryResult> WieldAsync(uint itemId, EquipMask location)
        {
            return RequestAsync(itemId, new GameActionGetAndWieldItem(itemId, location), Request.Wield);
        }

        /// <summary>
        /// Wears or wields an item the character carries, as the retail client does when its player uses the item.
        /// </summary>
        public Task<EquipResult> EquipAsync(uint itemId)
        {
            return AutoEquipAsync(itemId);
        }

        /// <summary>
        /// Whether the character may wear or wield an item as things stand. retail: CPlayerSystem::AutoWieldIsLegal
        /// </summary>
        public bool IsWieldLegal(uint itemId)
        {
            return objects.TryGet(itemId, out var item)
                && WhyNotWielded(item, objects.GetWielded(session.CharacterId), item.Weenie.ValidLocations ?? EquipMask.None) == null;
        }

        /// <summary>
        /// Whether an item can be put on over what the character wears. retail: CPlayerSystem::AutoWearIsLegal
        /// </summary>
        public bool IsWearLegal(uint itemId)
        {
            if (!objects.TryGet(itemId, out var item))
                return false;

            var valid = item.Weenie.ValidLocations ?? EquipMask.None;
            return (valid & WornInLayers) != 0 && LayerInTheWay(objects.GetWielded(session.CharacterId), item, valid) == null;
        }

        // Nothing goes over the same layer of the same part of the body.
        private static KnownObject LayerInTheWay(List<KnownObject> wielded, KnownObject item, EquipMask valid)
        {
            return wielded.Find(worn => worn.Id != item.Id && (worn.WieldLocation & WornInLayers) != 0
                && (((worn.Weenie.Priority ?? 0) & (item.Weenie.Priority ?? 0)) != 0 || (worn.WieldLocation & valid & EquipMask.Cloak) != 0));
        }

        /// <summary>
        /// Wears or wields an item, as a use of one the character carries or a drop on the paper doll does.
        /// What is in the way is put in the pack first, one request at a time, where the retail client does that, and refused where it does that.
        /// One lying in the world or in a chest is picked up into its place.
        /// retail: CPlayerSystem::AutoWear, CPlayerSystem::AutoWield, CPlayerSystem::AutoSort
        /// </summary>
        /// <param name="targetSlot">The slot dropped on, or null for a use.</param>
        /// <param name="splitAmount">How much of a stack, or 0 for all of it.</param>
        public async Task<EquipResult> AutoEquipAsync(
            uint itemId,
            EquipMask? targetSlot = null,
            bool preferLeftHand = false,
            int splitAmount = 0)
        {
            var playerId = session.CharacterId;

            for (var round = 0; ; round++)
            {
                if (!objects.TryGet(itemId, out var item))
                    return EquipResult.Declined("There is no such item.");

                // What isn't carried is picked up, and is checked before anything is moved out of its way.
                if (!IsCarried(item, playerId) && WhyNotPlaced(itemId, playerId) is { } refusal)
                    return EquipResult.Declined(refusal);

                var valid = item.Weenie.ValidLocations ?? EquipMask.None;
                if (valid == EquipMask.None)
                    return EquipResult.Declined($"You cannot equip the {item.Name}.");

                if (item.WielderId == playerId && (!targetSlot.HasValue || (item.WieldLocation & targetSlot.Value) != 0))
                    return EquipResult.Declined($"The {item.Name} is already being worn");

                if (targetSlot.HasValue && (valid & targetSlot.Value) == 0 && !(targetSlot == EquipMask.Shield && (valid & EquipMask.MeleeWeapon) != 0))
                    return EquipResult.Declined($"You cannot equip the {item.Name} there.");

                var wielded = objects.GetWielded(playerId);
                wielded.RemoveAll(worn => worn.Id == itemId);

                KnownObject blocker;
                EquipMask location;

                if ((valid & WornInLayers) != 0)
                {
                    // Armor dropped on the doll takes the place of what is there; anything else is refused.
                    blocker = LayerInTheWay(wielded, item, valid);
                    if (blocker != null && !(targetSlot.HasValue && (targetSlot.Value & ArmorSlots) != 0))
                        return EquipResult.Declined($"You must remove your {blocker.Name} to wear that");

                    location = valid;
                }
                else if ((valid & JewelrySlots) != 0)
                {
                    location = JewelryLocation(wielded, valid, targetSlot, out blocker);
                    if (blocker != null && !targetSlot.HasValue)
                        return EquipResult.Declined(AlreadyWearing(blocker.WieldLocation));
                }
                else
                {
                    var toOffHand = (valid & EquipMask.MeleeWeapon) != 0
                        && (targetSlot == EquipMask.Shield
                            || (!targetSlot.HasValue && (preferLeftHand || (item.Weenie.ObjectFlags & ObjectDescriptionFlag.WieldLeft) != 0)));
                    var problem = WhyNotWielded(item, wielded, valid);
                    if (problem != null)
                        return EquipResult.Declined(problem);

                    if ((valid & EquipMask.Shield) != 0 || toOffHand)
                    {
                        location = EquipMask.Shield;
                        blocker = FindWornAt(wielded, EquipMask.Shield, itemId);
                    }
                    else if ((valid & EquipMask.MissileAmmo) != 0)
                    {
                        location = EquipMask.MissileAmmo;
                        blocker = FindWornAt(wielded, EquipMask.MissileAmmo, itemId);
                        if (blocker != null && CanMergeStacks(item, blocker, out var mergeCount))
                            return EquipResult.From(await MergeAsync(itemId, blocker.Id, Math.Min(Amount(splitAmount, item), mergeCount)).ConfigureAwait(false));

                        if (blocker != null && blocker.Weenie.ClassId == item.Weenie.ClassId)
                            return EquipResult.Declined($"You cannot wield more {item.PluralName}");
                    }
                    else
                    {
                        location = valid & WeaponSlot;
                        if (location == EquipMask.None)
                            return EquipResult.Declined($"You cannot equip the {item.Name} there.");

                        var inHand = FindWornAt(wielded, WeaponSlot, itemId);
                        if (inHand != null && CanMergeStacks(item, inHand, out var mergeCount))
                            return EquipResult.From(await MergeAsync(itemId, inHand.Id, Math.Min(Amount(splitAmount, item), mergeCount)).ConfigureAwait(false));

                        blocker = FindBlockerForAutoEquip(item, wielded, itemId);
                    }
                }

                if (blocker == null)
                    return EquipResult.From(await WieldOrSplitAsync(item, location, splitAmount).ConfigureAwait(false));

                if (round >= MostUnblocking)
                    return EquipResult.Declined($"The {blocker.Name} is still in the way of the {item.Name}.");

                Moving?.Invoke($"Moving {blocker.Name} to your backpack");
                var moved = await PlaceAsync(blocker.Id, playerId, merge: true).ConfigureAwait(false);
                if (moved.Outcome == InventoryOutcome.Declined)
                    return EquipResult.Declined($"Moving {blocker.Name} to your backpack - cannot unwield the {blocker.Name}");

                if (moved.Outcome != InventoryOutcome.Moved)
                    return EquipResult.From(moved);
            }
        }

        // The finger or wrist a ring or bracelet goes on, right before left unless a slot was dropped on, and what is there if it isn't free.
        private static EquipMask JewelryLocation(List<KnownObject> wielded, EquipMask valid, EquipMask? requested, out KnownObject blocker)
        {
            blocker = null;
            var wanted = requested.HasValue ? valid & requested.Value : valid;
            foreach (var slot in JewelryOrder)
            {
                if ((wanted & slot) == 0)
                    continue;

                var worn = FindWornAt(wielded, slot, 0);
                if (worn == null)
                {
                    blocker = null;
                    return slot;
                }
                blocker = worn;
            }

            return blocker?.WieldLocation ?? EquipMask.None;
        }

        // retail: CPlayerSystem::AutoWield
        private static string AlreadyWearing(EquipMask slot)
        {
            return slot switch
            {
                EquipMask.NeckWear => "You're already wearing jewelry on your neck.",
                EquipMask.TrinketOne => "You're already wearing a trinket.",
                EquipMask.SigilOne => "You're already using aetheria of Lyr.",
                EquipMask.SigilTwo => "You're already using aetheria of Kor.",
                EquipMask.SigilThree => "You're already using aetheria of Tem.",
                EquipMask.WristWearLeft or EquipMask.WristWearRight => "You're already wearing jewelry on both wrists.",
                _ => "You're already wearing jewelry on both hands."
            };
        }

        // retail: CPlayerSystem::AutoWieldIsLegal
        private string WhyNotWielded(KnownObject item, List<KnownObject> wielded, EquipMask valid)
        {
            var weapon = FindWornAt(wielded, WeaponSlot, item.Id);
            if ((valid & EquipMask.MissileAmmo) != 0 && weapon?.Weenie.AmmoType is AmmoType launches && launches != AmmoType.None
                && launches != (item.Weenie.AmmoType ?? AmmoType.None))
                return $"Cannot be used with {weapon.Name}";

            if ((valid & EquipMask.Shield) != 0 && weapon != null && BlocksUseOfShield(weapon))
                return $"A shield may not be worn with the {weapon.Name}";

            if ((valid & EquipMask.Held) != 0 && combat.Mode != CombatMode.NonCombat && (item.Weenie.Type & ItemType.Caster) == 0)
                return $"Cannot hold {item.Name} while in combat";

            return null;
        }

        // A launcher that takes ammunition, a two-handed weapon and a caster leave no hand for a shield. retail: ACCWeenieObject::BlocksUseOfShield
        private static bool BlocksUseOfShield(KnownObject weapon)
        {
            return weapon.Weenie.CombatUse == CombatUse.Missile && (weapon.Weenie.AmmoType ?? AmmoType.None) != AmmoType.None
                || weapon.Weenie.CombatUse == CombatUse.TwoHanded
                || (weapon.Weenie.Type & ItemType.Caster) != 0;
        }

        private static int Amount(int splitAmount, KnownObject item)
        {
            var count = (int)Math.Max(1, item.StackSize);
            return splitAmount > 0 && splitAmount < count ? splitAmount : count;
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

        private static KnownObject FindBlockerForAutoEquip(KnownObject weapon, List<KnownObject> wielded, uint ignoreId)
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
            var needsBothHands = BlocksUseOfShield(weapon);

            if (shield != null && needsBothHands)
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
        /// Takes off something the character wears or wields, into its packs, as the retail client does when its player uses the item.
        /// retail: CPlayerSystem::PlaceInBackpack
        /// </summary>
        public async Task<EquipResult> UnequipAsync(uint itemId, uint preferredContainerId = 0, int splitAmount = 0)
        {
            var playerId = session.CharacterId;

            if (!objects.TryGet(itemId, out var item) || item.WielderId != playerId)
                return EquipResult.Declined("The character isn't wearing or wielding that.");

            return EquipResult.From(await PlaceAsync(itemId, playerId, preferredContainerId, merge: true, splitAmount: splitAmount).ConfigureAwait(false));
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
            return RequestAsync(itemId, new GameActionDropItem(itemId), IsInWorld(itemId) ? Request.Move : Request.Drop);
        }

        /// <summary>
        /// Gives an item (or stack portion) to a creature or player.
        /// retail: ACCWeenieObject::UIAttemptGiveObject -> GameActionGiveObjectRequest (0x00CD)
        /// </summary>
        public Task<InventoryResult> GiveAsync(uint targetId, uint itemId, int amount = 1)
        {
            return RequestAsync(itemId, new GameActionGiveObjectRequest(targetId, itemId, Math.Max(1, amount)), Request.Give);
        }

        /// <summary>
        /// Splits a stack into a container slot.
        /// retail: GameActionStackableSplitToContainer (0x0055)
        /// </summary>
        public Task<InventoryResult> SplitToContainerAsync(uint stackId, uint containerId, uint slot, int amount)
        {
            return RequestAsync(stackId, new GameActionStackableSplitToContainer(stackId, containerId, (int)slot, Math.Max(1, amount)), Request.Split);
        }

        /// <summary>
        /// Splits a stack and drops the split portion on the ground.
        /// retail: GameActionStackableSplitTo3D (0x0056)
        /// </summary>
        public Task<InventoryResult> SplitTo3DAsync(uint stackId, int amount)
        {
            return RequestAsync(stackId, new GameActionStackableSplitTo3D(stackId, Math.Max(1, amount)), Request.Split);
        }

        /// <summary>
        /// Splits a stack and wields the split portion.
        /// retail: GameActionStackableSplitToWield (0x019B)
        /// </summary>
        public Task<InventoryResult> SplitToWieldAsync(uint stackId, EquipMask location, int amount)
        {
            return RequestAsync(stackId, new GameActionStackableSplitToWield(stackId, location, Math.Max(1, amount)), Request.Wield);
        }

        /// <summary>
        /// Merges part or all of one stack into another stack of the same class.
        /// retail: GameActionStackableMerge (0x0054)
        /// </summary>
        public Task<InventoryResult> MergeAsync(uint fromId, uint toId, int amount)
        {
            var task = RequestAsync(fromId, new GameActionStackableMerge(fromId, toId, Math.Max(1, amount)), Request.Merge);
            if (!task.IsCompletedSuccessfully || task.Result.Outcome != InventoryOutcome.Busy)
                Merging?.Invoke(fromId, toId);

            return task;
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
                    else if (message.TryReadEvent(out GameEventApproachVendor vendor))
                        Complete(vendor.VendorId, new InventoryResult(InventoryOutcome.Moved, WeenieError.None));

                    break;
            }
        }

        /// <summary>
        /// Holds the request slot for a purchase or sale until the vendor shows its goods again, or the server refuses.
        /// retail: ACCWeenieObject::RecordRequest(IR_SHOP_EVENT), gmVendorUI::OpenVendor
        /// </summary>
        internal void RecordShopEvent(uint vendorId)
        {
            lock (gate)
            {
                if (pending != null)
                    return;

                pending = new TaskCompletionSource<InventoryResult>(async);
                pendingItem = vendorId;
                pendingRequest = Request.ShopEvent;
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
                pendingRequest = Request.None;
            }

            abandoned?.TrySetCanceled();
        }

        private Task<InventoryResult> RequestAsync<T>(uint itemId, in T action, Request kind) where T : IGameAction<T>
        {
            TaskCompletionSource<InventoryResult> request;

            lock (gate)
            {
                if (pending != null)
                    return Task.FromResult(new InventoryResult(InventoryOutcome.Busy, WeenieError.None));

                request = pending = new TaskCompletionSource<InventoryResult>(async);
                pendingItem = itemId;
                pendingRequest = kind;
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
            uint itemId;
            Request request;

            lock (gate)
            {
                answered = pending;
                itemId = pendingItem;
                request = pendingRequest;
                pending = null;
                pendingItem = 0;
                pendingRequest = Request.None;
            }

            answered?.TrySetResult(new InventoryResult(InventoryOutcome.Refused, error, FailureMessage(itemId, request, error)));
        }

        // retail: ACCWeenieObject::ServerSaysAttemptFailed
        private string FailureMessage(uint itemId, Request request, WeenieError error)
        {
            if (!objects.TryGet(itemId, out var item))
                return null;

            var refused = request switch
            {
                Request.Merge => $"The {item.PluralName} can't be merged",
                Request.Split => $"The {item.PluralName} can't be split",
                Request.Move => $"The {item.AppropriateName} can't be moved",
                Request.PickUp => $"The {item.AppropriateName} can't be picked up",
                Request.PutInContainer => $"The {item.AppropriateName} can't be put in the container",
                Request.Drop => $"The {item.AppropriateName} can't be dropped",
                Request.Wield => $"The {item.AppropriateName} can't be wielded",
                Request.Give => $"The {item.AppropriateName} can't be given",
                _ => null
            };

            if (refused == null)
                return null;

            return refused + (int)error switch
            {
                0x2A => " - you are too encumbered",
                0x1D => " - you're too busy",
                0x20 => " - you must control both objects",
                0x28 => " - the item is under someone else's control",
                0x36 => " - action cancelled",
                >= 0x37 and <= 0x39 => " - unable to move to object",
                1006 => " - the container is closed",
                _ => string.Empty
            };
        }
    }
}
