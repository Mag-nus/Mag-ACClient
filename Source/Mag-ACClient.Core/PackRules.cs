using System;
using System.Collections.Generic;

using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Where in the character's packs the retail client puts an item that its player picks up.<para />
    /// It tries the stacks and the side packs in the order its player has them in. The object table doesn't keep that order, so where more than
    /// one would do, this may choose another.
    /// </summary>
    internal static class PackRules
    {
        /// <summary>
        /// Why the retail client wouldn't put an item in the character's packs, or null.
        /// retail: ItemHolder::AttemptToPlaceInContainer_IsItemLegal
        /// </summary>
        public static string WhyNotPlaced(KnownObject item, uint playerId)
        {
            if (item.Id == playerId)
                return "You cannot place yourself within a container!";

            if (item.Weenie.Type == ItemType.Creature)
                return "You cannot pick up creatures!";

            if ((item.Weenie.ObjectFlags & ObjectDescriptionFlag.Stuck) != 0 && item.ContainerId == 0 && item.WielderId == 0)
                return $"The {item.AppropriateName} cannot be picked up!";

            if (item.WielderId != 0 && item.WielderId != playerId)
                return $"The {item.AppropriateName} is being wielded by someone else!";

            // A container that can hold containers.
            if ((item.Weenie.ContainersCapacity ?? 0) != 0)
                return $"The {item.AppropriateName} can't be picked up!";

            return null;
        }

        /// <summary>
        /// Why the retail client wouldn't put an item in a container, or null.
        /// retail: ItemHolder::AttemptToPlaceInContainer_IsContainerLegal, ItemHolder::AttemptToPlaceInContainer
        /// </summary>
        /// <param name="container">The character, for its main pack, or another container.</param>
        /// <param name="traded">What the character offers in a trade.</param>
        /// <param name="takesSlot">Whether it takes a slot of its own there even if it comes from the same container, as a part of a stack does.</param>
        public static string WhyNotPlacedIn(ObjectTable objects, KnownObject container, KnownObject item, uint playerId, uint[] traded, bool takesSlot)
        {
            if (container.Id == item.Id)
                return "You cannot place an object within itself!";

            if (container.Id != playerId && (container.Weenie.ObjectFlags & ObjectDescriptionFlag.Openable) == 0)
                return $"The {container.AppropriateName} is locked";

            if (Array.IndexOf(traded, container.Id) >= 0)
                return $"The {container.AppropriateName} is being traded";

            if (WhyNotHooked(container, item) is string problem)
                return problem;

            if (item.ContainerId == container.Id && !takesSlot || GetFreeSlots(objects, container, item.IsContainer) > 0)
                return null;

            if (container.Id == playerId)
                return WhyNoRoom(container, item);

            return item.IsContainer ? $"The {container.AppropriateName} can fit no more containers!" : $"The {container.AppropriateName} is completely full!";
        }

        /// <summary>
        /// Why a house's hook doesn't take an item, or null, also for a container that isn't a hook.
        /// retail: ItemHolder::CheckHookStatus
        /// </summary>
        internal static string WhyNotHooked(KnownObject container, KnownObject item)
        {
            var hook = container.Weenie.HookType ?? HookType.Undef;
            var types = container.Weenie.HookItemTypes ?? ItemType.None;

            if (hook == HookType.Undef || types == ItemType.None)
                return null;

            if ((container.Weenie.HouseOwnerId ?? 0) == 0)
                return "That item cannot be placed on the hook. You must own the house to manipulate the hook.";

            return ((item.Weenie.HookType ?? HookType.Undef) & hook) == 0 || (item.Weenie.Type & types) == 0 ? "That item cannot be placed on the hook." : null;
        }

        /// <summary>
        /// What the retail client says when none of the character's packs has room for an item.
        /// </summary>
        public static string WhyNoRoom(KnownObject player, KnownObject item)
        {
            return item.IsContainer ? $"{player.Name} can carry no more containers!" : "Backpack is completely full!";
        }

        /// <summary>
        /// The stack in the character's packs that an item is added to: one of its kind, with room for all of it. Null when there is none.
        /// retail: ItemHolder::AttemptAutoMerge, ItemHolder::IsMergeAttemptLegal
        /// </summary>
        /// <param name="traded">What the character offers in a trade, which is added to nothing and has nothing added to it.</param>
        /// <param name="moved">How many of the item are added, or null for all of it.</param>
        public static KnownObject FindStack(ObjectTable objects, KnownObject player, KnownObject item, uint[] traded, int? moved = null)
        {
            if ((item.Weenie.MaxStackSize ?? 0) <= 1 || Array.IndexOf(traded, item.Id) >= 0)
                return null;

            var amount = moved ?? StackRules.GetSize(item);

            foreach (var pack in GetPacks(objects, player))
            {
                foreach (var stack in objects.GetContents(pack.Id))
                {
                    var most = stack.Weenie.MaxStackSize ?? 0;

                    if (stack.Id != item.Id && most > 1 && stack.Weenie.ClassId == item.Weenie.ClassId && Math.Max(1, stack.StackSize) + amount <= most
                        && Array.IndexOf(traded, stack.Id) < 0)
                        return stack;
                }
            }

            return null;
        }

        /// <summary>
        /// The pack that an item goes in: the main pack, or else the first side pack with room. Null when all are full.
        /// retail: ItemHolder::AttemptToPlaceInContainer, ItemHolder::WillItemFitInContainer
        /// </summary>
        /// <param name="traded">What the character offers in a trade: a pack among it takes nothing.</param>
        /// <param name="preferredId">A pack that is tried before the others, or 0.</param>
        public static KnownObject FindPack(ObjectTable objects, KnownObject player, KnownObject item, uint[] traded, uint preferredId = 0)
        {
            var packs = GetPacks(objects, player);
            packs.RemoveAll(pack => Array.IndexOf(traded, pack.Id) >= 0);

            if (packs.Find(pack => pack.Id == preferredId) is { } preferred && GetFreeSlots(objects, preferred, item.IsContainer) > 0)
                return preferred;

            foreach (var pack in packs)
            {
                if (pack.Id != player.Id && (pack.Weenie.ObjectFlags & ObjectDescriptionFlag.Openable) == 0)
                    continue;

                if (GetFreeSlots(objects, pack, item.IsContainer) > 0)
                    return pack;
            }

            return null;
        }

        /// <summary>
        /// How many more things a pack can hold. The packs in a pack are counted apart from the rest.
        /// retail: ACCWeenieObject::GetNumContainedItems, ACCWeenieObject::GetNumContainedContainers
        /// </summary>
        public static int GetFreeSlots(ObjectTable objects, KnownObject pack, bool forContainers)
        {
            var free = (int)((forContainers ? pack.Weenie.ContainersCapacity : pack.Weenie.ItemsCapacity) ?? 0);

            foreach (var held in objects.GetContents(pack.Id))
            {
                if (held.IsContainer == forContainers)
                    free--;
            }

            return Math.Max(0, free);
        }

        /// <summary>
        /// Whether the character has an item on it: in its pack or a side pack, or worn.
        /// </summary>
        public static bool IsCarried(ObjectTable objects, KnownObject item, uint playerId)
        {
            if (item.ContainerId == playerId || item.WielderId == playerId)
                return true;

            return item.ContainerId != 0 && objects.TryGet(item.ContainerId, out var pack) && pack.ContainerId == playerId;
        }

        private static List<KnownObject> GetPacks(ObjectTable objects, KnownObject player)
        {
            var packs = new List<KnownObject> { player };

            foreach (var carried in objects.GetContents(player.Id))
            {
                if (carried.IsContainer)
                    packs.Add(carried);
            }

            return packs;
        }
    }
}
