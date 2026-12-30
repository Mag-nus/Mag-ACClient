using System;

using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What the retail client looks at before it asks the server to use one thing on another.
    /// </summary>
    internal static class UseRules
    {
        /// <summary>
        /// Why the retail client wouldn't ask the server to use a thing on a target, or null.
        /// retail: ItemHolder::TargetCompatibleWithObject
        /// </summary>
        /// <param name="tradedItems">What the character offers in its trade.</param>
        public static string WhyNotUsedOn(ObjectTable objects, KnownObject item, KnownObject target, uint[] tradedItems)
        {
            var uses = UsableOf(item) & Usable.SourceMask;
            var targetUses = (Usable)((uint)(UsableOf(item) & Usable.TargetMask) >> 16);

            if (!IsOwnedByPlayer(objects, item))
            {
                switch (LeastLimited(uses))
                {
                    case Usable.Contained:
                        return $"You must own the {item.AppropriateName} to use it";

                    case Usable.Wielded:
                        return $"You must wield the {item.AppropriateName} to use it";
                }
            }

            if (Array.IndexOf(tradedItems, target.Id) >= 0)
                return $"You can't use the {item.AppropriateName} on an item you are trading";

            // The character is its own, so these are about something else.
            if (!IsOwnedByPlayer(objects, target))
            {
                switch (LeastLimited(targetUses))
                {
                    case Usable.Contained:
                        return $"You can't use the {item.AppropriateName} on what you don't own";

                    case Usable.Wielded:
                        return $"You can't use the {item.AppropriateName} on what you aren't wielding";
                }
            }

            if (target.Id == objects.PlayerId && !CanBeUsedOnSelf(item))
                return $"Cannot use the {item.AppropriateName} on yourself";

            if ((target.Weenie.Type & (item.Weenie.TargetType ?? ItemType.None)) == 0)
                return $"Cannot use the {item.AppropriateName} with the {target.AppropriateName}";

            return null;
        }

        /// <summary>
        /// How a thing may be used, which the server leaves out when it has nothing to say about it.
        /// </summary>
        public static Usable UsableOf(KnownObject item)
        {
            return item.Weenie.Usable ?? Usable.Undef;
        }

        /// <summary>
        /// The widest of the ways a thing may be used or used on: from afar, in view, carried, wielded.
        /// retail: ItemUses::GetLeastLimitedSourceUse, ItemUses::GetLeastLimitedTargetUse
        /// </summary>
        public static Usable LeastLimited(Usable uses)
        {
            if ((uses & Usable.Remote) != 0)
                return Usable.Remote;

            if ((uses & Usable.Viewed) != 0)
                return Usable.Viewed;

            if ((uses & Usable.Contained) != 0)
                return Usable.Contained;

            if ((uses & Usable.Wielded) != 0)
                return Usable.Wielded;

            return uses & Usable.Self;
        }

        /// <summary>
        /// Whether a thing that takes a target may be used on the character itself.
        /// retail: ItemUses::IsUseable_SelfTarget
        /// </summary>
        public static bool CanBeUsedOnSelf(KnownObject item)
        {
            return ((Usable)((uint)(UsableOf(item) & Usable.TargetMask) >> 16) & Usable.Self) != 0;
        }

        /// <summary>
        /// Whether using a thing casts the spell that is in it: a wand, an orb or the like with a spell of its own.
        /// retail: gmSpellcastingUI::UpdateEndowmentIcon
        /// </summary>
        public static bool CastsSpell(KnownObject item)
        {
            return (item.Weenie.Type & ItemType.Caster) != 0 && (item.Weenie.SpellId ?? 0) != 0;
        }

        /// <summary>
        /// Whether a thing is the character, or on it: in its pack or a side pack, or worn.
        /// retail: ACCWeenieObject::IsOwnedByPlayer
        /// </summary>
        public static bool IsOwnedByPlayer(ObjectTable objects, KnownObject thing)
        {
            var playerId = objects.PlayerId;

            if (thing.Id == playerId || thing.ContainerId == playerId || thing.WielderId == playerId)
                return true;

            return thing.ContainerId != 0 && objects.TryGet(thing.ContainerId, out var pack) && pack.ContainerId == playerId;
        }
    }
}
