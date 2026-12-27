using System;

using ACE.Entity.Enum;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What the retail client looks at before it asks the server for an attack.
    /// </summary>
    internal static class CombatRules
    {
        /// <summary>
        /// How near a creature has to be for the server to have the character strike where it stands, in meters between the two.
        /// For one further off ACE's server first moves the character there. ACE: Player.StickyDistance
        /// </summary>
        public const float MeleeReach = 4;

        private const ObjectDescriptionFlag AnyPlayerKiller = ObjectDescriptionFlag.PlayerKiller | ObjectDescriptionFlag.PkLiteStatus;

        /// <summary>
        /// Whether the character may attack something: a monster that is nobody's pet, or a player killer when it is one of the same kind.
        /// retail: ClientCombatSystem::ObjectIsAttackable
        /// </summary>
        public static bool IsAttackable(ObjectTable objects, uint targetId)
        {
            if (!objects.TryGet(targetId, out var target))
                return false;

            return targetId == objects.PlayerId || IsAttackable(target, objects.Player?.Weenie.ObjectFlags);
        }

        /// <summary>
        /// The same for something that isn't the character itself.
        /// </summary>
        /// <param name="ownFlags">The character's own flags, or null before the server has described it.</param>
        public static bool IsAttackable(KnownObject target, ObjectDescriptionFlag? ownFlags)
        {
            if ((target.Weenie.Type & ItemType.Creature) == 0)
                return false;

            var flags = target.Weenie.ObjectFlags;
            if ((flags & ObjectDescriptionFlag.FreePkStatus) != 0)
                return true;

            if (ownFlags == null)
                return false;

            if ((ownFlags & ObjectDescriptionFlag.FreePkStatus) != 0)
                return true;

            if ((flags & ObjectDescriptionFlag.Player) != 0)
                return (flags & ownFlags.Value & AnyPlayerKiller) != 0;

            return (target.Weenie.PetOwnerId ?? 0) == 0 && (flags & ObjectDescriptionFlag.Attackable) != 0;
        }

        /// <summary>
        /// An object's flags when the server has said anew whether it is a player killer.
        /// retail: PublicWeenieDesc::SetPlayerKillerStatus
        /// </summary>
        public static ObjectDescriptionFlag WithKillerStatus(ObjectDescriptionFlag flags, PlayerKillerStatus status)
        {
            flags &= ~(AnyPlayerKiller | ObjectDescriptionFlag.FreePkStatus);

            switch (status)
            {
                case PlayerKillerStatus.PK:
                    return flags | ObjectDescriptionFlag.PlayerKiller;

                case PlayerKillerStatus.PKLite:
                    return flags | ObjectDescriptionFlag.PkLiteStatus;

                case PlayerKillerStatus.Free:
                    return flags | ObjectDescriptionFlag.FreePkStatus;

                default:
                    return flags;
            }
        }

        /// <summary>
        /// How long the power bar takes to fill.
        /// retail: ClientCombatSystem::GetPowerBarLevel
        /// </summary>
        public static TimeSpan GetBarFillTime(MotionStance stance)
        {
            return TimeSpan.FromSeconds(stance == MotionStance.DualWieldCombat ? 0.8 : 1);
        }

        /// <summary>
        /// Whether a character in this motion can shoot: standing still, with its missile weapon up and loaded.
        /// retail: ClientCombatSystem::PlayerInReadyPosition, for missile mode
        /// </summary>
        public static bool IsReadyToShoot(MotionStance stance, MotionCommand forward)
        {
            switch (stance)
            {
                case MotionStance.BowCombat:
                case MotionStance.CrossbowCombat:
                case MotionStance.SlingCombat:
                case MotionStance.ThrownWeaponCombat:
                case MotionStance.AtlatlCombat:
                case MotionStance.ThrownShieldCombat:
                    return forward == MotionCommand.Ready;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Whether the character holds a bow or the like and has nothing to shoot with it.
        /// </summary>
        public static bool IsOutOfAmmunition(ObjectTable objects)
        {
            var takesAmmunition = false;

            foreach (var item in objects.GetWielded(objects.PlayerId))
            {
                if ((item.WieldLocation & EquipMask.MissileAmmo) != 0)
                    return false;

                if ((item.WieldLocation & EquipMask.MissileWeapon) != 0)
                    takesAmmunition = (item.Weenie.AmmoType ?? AmmoType.None) != AmmoType.None;
            }

            return takesAmmunition;
        }
    }
}
