using System;
using System.Collections.Generic;

using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// How the retail client gets a weapon or a shield into the character's hands, ammunition to its weapon, and jewelry on, when its player uses it.
    /// retail: CPlayerSystem::AutoWield
    /// </summary>
    internal static class WieldRules
    {
        /// <summary>
        /// The places a weapon is held: melee, missile, held and two-handed. retail: CInvSlotModule's weaponReadySlot
        /// </summary>
        public const EquipMask WeaponSlot = (EquipMask)0x3500000;

        // What a weapon for the left hand would be in the right one: melee, missile or two-handed.
        private const EquipMask EitherHand = (EquipMask)0x2500000;

        // Where jewelry goes, in the order the retail client looks, and what it says when all of a kind of place is taken.
        // A ring and a bracelet go on the right side first.
        private static readonly (EquipMask First, EquipMask Second, string Taken)[] jewelryPlaces =
        {
            (EquipMask.NeckWear, EquipMask.None, "You're already wearing jewelry on your neck."),
            (EquipMask.TrinketOne, EquipMask.None, "You're already wearing a trinket."),
            (EquipMask.SigilOne, EquipMask.None, "You're already using aetheria of Lyr."),
            (EquipMask.SigilTwo, EquipMask.None, "You're already using aetheria of Kor."),
            (EquipMask.SigilThree, EquipMask.None, "You're already using aetheria of Tem."),
            (EquipMask.WristWearRight, EquipMask.WristWearLeft, "You're already wearing jewelry on both wrists."),
            (EquipMask.FingerWearRight, EquipMask.FingerWearLeft, "You're already wearing jewelry on both hands."),
        };

        /// <summary>
        /// Where a piece of jewelry goes: a place that is free. Nothing is taken off for it.
        /// retail: CPlayerSystem::AutoSort, which has AutoWield move nothing out of the way
        /// </summary>
        /// <param name="wielded">What the character wears and wields.</param>
        /// <param name="slot">The slot it is dropped on, where what is there makes way for it, or null.</param>
        public static WieldStep GetJewelryStep(KnownObject item, List<KnownObject> wielded, EquipMask? slot = null)
        {
            var valid = (item.Weenie.ValidLocations ?? EquipMask.None) & (slot ?? (EquipMask)uint.MaxValue);
            var taken = EquipMask.None;
            string problem = null;

            foreach (var worn in wielded)
                taken |= worn.WieldLocation;

            foreach (var place in jewelryPlaces)
            {
                if ((valid & (place.First | place.Second)) == 0)
                    continue;

                if ((taken & place.First) == 0)
                    return WieldStep.Wield(place.First);

                if (place.Second != EquipMask.None && (taken & place.Second) == 0)
                    return WieldStep.Wield(place.Second);

                problem ??= place.Taken;
            }

            if (slot != null && wielded.Find(worn => (worn.WieldLocation & valid) != 0) is { } occupant)
                return WieldStep.PutAway(occupant);

            return WieldStep.Decline(problem ?? $"The {item.Name} isn't something to wear or wield.");
        }

        /// <param name="wielded">What the character wears and wields.</param>
        /// <param name="traded">What the character offers in a trade, which is no part of a stack that is added to.</param>
        /// <param name="isInCombat">Whether the character is in another combat mode than peace.</param>
        /// <param name="inLeftHand">
        /// Whether a weapon goes in the left hand, as when the retail client's player drops it on the place of the shield, or in the right one.
        /// Null is for a player who only uses it.
        /// </param>
        public static WieldStep GetNextStep(KnownObject item, List<KnownObject> wielded, uint[] traded, bool isInCombat, bool? inLeftHand = null)
        {
            KnownObject weapon = null;
            KnownObject shield = null;
            KnownObject ammunition = null;

            foreach (var worn in wielded)
            {
                if ((worn.WieldLocation & WeaponSlot) != 0)
                    weapon = worn;
                else if ((worn.WieldLocation & EquipMask.Shield) != 0)
                    shield = worn;
                else if ((worn.WieldLocation & EquipMask.MissileAmmo) != 0)
                    ammunition = worn;
            }

            var valid = item.Weenie.ValidLocations ?? EquipMask.None;

            // retail: gmPaperDollUI::AcceptDragObject has only a melee weapon and what goes there anyway for the place of the shield.
            if (inLeftHand == true && (valid & (EquipMask.MeleeWeapon | EquipMask.Shield)) == 0 || inLeftHand == false && (valid & WeaponSlot) == 0)
                return WieldStep.Decline($"The {item.Name} can't be held in the {(inLeftHand.Value ? "left" : "right")} hand");

            if (WhyNotWielded(item, wielded, isInCombat) is { } refusal)
                return WieldStep.Decline(refusal);

            // retail: ItemHolder::DetermineUseResult has the left side for what is marked so.
            if ((valid & EitherHand) != 0 && (inLeftHand ?? (item.Weenie.ObjectFlags & ObjectDescriptionFlag.WieldLeft) != 0))
                valid = EquipMask.Shield;

            var hand = valid & WeaponSlot;

            if (hand != 0)
            {
                if (weapon != null)
                    return CanAddTo(weapon, item, traded) ? WieldStep.AddTo(weapon) : WieldStep.PutAway(weapon);

                if (shield != null && NeedsBothHands(item))
                    return WieldStep.PutAway(shield);

                if (ammunition != null && AmmoTypeOf(item) != AmmoType.None && AmmoTypeOf(ammunition) != AmmoTypeOf(item))
                    return WieldStep.PutAway(ammunition);

                return WieldStep.Wield(hand);
            }

            if ((valid & EquipMask.Shield) != 0)
                return shield == null ? WieldStep.Wield(EquipMask.Shield) : WieldStep.PutAway(shield);

            if ((valid & EquipMask.MissileAmmo) != 0)
            {
                if (ammunition == null)
                    return WieldStep.Wield(EquipMask.MissileAmmo);

                if (CanAddTo(ammunition, item, traded))
                    return WieldStep.AddTo(ammunition);

                if (ammunition.Weenie.ClassId == item.Weenie.ClassId)
                    return WieldStep.Decline($"You cannot wield more {GetPluralName(item)}");

                return WieldStep.PutAway(ammunition);
            }

            return GetJewelryStep(item, wielded);
        }

        /// <summary>
        /// Why the retail client wouldn't wear or wield something with what is worn and wielded, or null.
        /// retail: CPlayerSystem::AutoWieldIsLegal
        /// </summary>
        public static string WhyNotWielded(KnownObject item, List<KnownObject> wielded, bool isInCombat)
        {
            var valid = item.Weenie.ValidLocations ?? EquipMask.None;
            var weapon = wielded.Find(worn => worn.Id != item.Id && (worn.WieldLocation & WeaponSlot) != 0);

            if ((valid & EquipMask.MissileAmmo) != 0 && weapon != null && AmmoTypeOf(weapon) != AmmoType.None && AmmoTypeOf(weapon) != AmmoTypeOf(item))
                return $"Cannot be used with {weapon.Name}";

            if ((valid & EquipMask.Shield) != 0 && weapon != null && NeedsBothHands(weapon))
                return $"A shield may not be worn with the {weapon.Name}";

            if ((valid & EquipMask.Held) != 0 && isInCombat && (item.Weenie.Type & ItemType.Caster) == 0)
                return $"Cannot hold {item.Name} while in combat";

            return null;
        }

        /// <summary>
        /// Whether a weapon is in the left hand, where a shield would be.
        /// </summary>
        public static bool IsInLeftHand(KnownObject worn)
        {
            return (worn.WieldLocation & EquipMask.Shield) != 0 && ((worn.Weenie.ValidLocations ?? EquipMask.None) & EquipMask.Shield) == 0;
        }

        private static bool CanAddTo(KnownObject stack, KnownObject item, uint[] traded)
        {
            return StackRules.WhyNotMerged(stack, item, traded) == null;
        }

        /// <summary>
        /// Whether a weapon leaves no hand for a shield: a launcher that takes ammunition, a two-handed weapon and a caster.
        /// retail: ACCWeenieObject::BlocksUseOfShield
        /// </summary>
        private static bool NeedsBothHands(KnownObject weapon)
        {
            return weapon.Weenie.CombatUse == CombatUse.Missile && AmmoTypeOf(weapon) != AmmoType.None || weapon.Weenie.CombatUse == CombatUse.TwoHanded
                || (weapon.Weenie.Type & ItemType.Caster) != 0;
        }

        private static AmmoType AmmoTypeOf(KnownObject item)
        {
            return item.Weenie.AmmoType ?? AmmoType.None;
        }

        /// <summary>
        /// retail: ACCWeenieObject::GetObjectName
        /// </summary>
        private static string GetPluralName(KnownObject item)
        {
            if (!string.IsNullOrEmpty(item.Weenie.PluralName))
                return item.Weenie.PluralName;

            return item.Name + (item.Name.EndsWith('s') ? "es" : "s");
        }
    }
}
