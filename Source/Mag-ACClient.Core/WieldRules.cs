using System;
using System.Collections.Generic;

using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// How the retail client gets a weapon into the character's hand, or ammunition to its weapon, when its player uses it.
    /// Shields and weapons for the left hand aren't here.
    /// retail: CPlayerSystem::AutoWield
    /// </summary>
    internal static class WieldRules
    {
        /// <summary>
        /// The places a weapon is held: melee, missile, held and two-handed. retail: CInvSlotModule's weaponReadySlot
        /// </summary>
        public const EquipMask WeaponSlot = (EquipMask)0x3500000;

        /// <param name="wielded">What the character wears and wields.</param>
        /// <param name="traded">What the character offers in a trade, which is no part of a stack that is added to.</param>
        public static WieldStep GetNextStep(KnownObject item, List<KnownObject> wielded, uint[] traded)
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

            if ((valid & EquipMask.MissileAmmo) != 0)
            {
                // retail: CPlayerSystem::AutoWieldIsLegal
                if (weapon != null && AmmoTypeOf(weapon) != AmmoType.None && AmmoTypeOf(weapon) != AmmoTypeOf(item))
                    return WieldStep.Decline($"Cannot be used with {weapon.Name}");

                if (ammunition == null)
                    return WieldStep.Wield(EquipMask.MissileAmmo);

                if (CanAddTo(ammunition, item, traded))
                    return WieldStep.AddTo(ammunition);

                if (ammunition.Weenie.ClassId == item.Weenie.ClassId)
                    return WieldStep.Decline($"You cannot wield more {GetPluralName(item)}");

                return WieldStep.PutAway(ammunition);
            }

            return WieldStep.Decline($"This client doesn't wield the {item.Name} yet: only weapons and ammunition.");
        }

        /// <summary>
        /// How many of a stack go on another: all of it, or as many as there is room for.
        /// retail: ItemHolder::AttemptMerge
        /// </summary>
        public static int GetAmountToAdd(KnownObject stack, KnownObject item)
        {
            return (int)Math.Min(Math.Max(1, item.StackSize), (stack.Weenie.MaxStackSize ?? 0) - Math.Max(1, stack.StackSize));
        }

        /// <summary>
        /// retail: ItemHolder::IsMergeAttemptLegal
        /// </summary>
        private static bool CanAddTo(KnownObject stack, KnownObject item, uint[] traded)
        {
            return stack.Id != item.Id && stack.Weenie.ClassId == item.Weenie.ClassId && (item.Weenie.MaxStackSize ?? 0) > 1 && (stack.Weenie.MaxStackSize ?? 0) > 1
                && GetAmountToAdd(stack, item) > 0 && Array.IndexOf(traded, stack.Id) < 0 && Array.IndexOf(traded, item.Id) < 0;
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
