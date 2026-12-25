using System;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core.LootProfiles
{
    /// <summary>
    /// Sorts objects as Decal does, from what the server says of each before anybody examines it.
    /// </summary>
    internal static class DecalObjectClasses
    {
        // The first type that an object has decides.
        private static readonly (ItemType Type, DecalObjectClass Class)[] byType =
        {
            (ItemType.MeleeWeapon, DecalObjectClass.MeleeWeapon),
            (ItemType.Armor, DecalObjectClass.Armor),
            (ItemType.Clothing, DecalObjectClass.Clothing),
            (ItemType.Jewelry, DecalObjectClass.Jewelry),
            (ItemType.Creature, DecalObjectClass.Monster),
            (ItemType.Food, DecalObjectClass.Food),
            (ItemType.Money, DecalObjectClass.Money),
            (ItemType.Misc, DecalObjectClass.Misc),
            (ItemType.MissileWeapon, DecalObjectClass.MissileWeapon),
            (ItemType.Container, DecalObjectClass.Container),
            (ItemType.Useless, DecalObjectClass.Bundle),
            (ItemType.Gem, DecalObjectClass.Gem),
            (ItemType.SpellComponents, DecalObjectClass.SpellComponent),
            (ItemType.Key, DecalObjectClass.Key),
            (ItemType.Caster, DecalObjectClass.WandStaffOrb),
            (ItemType.Portal, DecalObjectClass.Portal),
            (ItemType.PromissoryNote, DecalObjectClass.TradeNote),
            (ItemType.ManaStone, DecalObjectClass.ManaStone),
            (ItemType.Service, DecalObjectClass.Services),
            (ItemType.MagicWieldable, DecalObjectClass.Plant),
            (ItemType.CraftCookingBase, DecalObjectClass.BaseCooking),
            (ItemType.CraftAlchemyBase, DecalObjectClass.BaseAlchemy),
            ((ItemType)0x01000000, DecalObjectClass.BaseFletching),

            // Decal's names for these are one off from ACE's.
            (ItemType.CraftFletchingBase, DecalObjectClass.CraftedCooking),
            (ItemType.CraftAlchemyIntermediate, DecalObjectClass.CraftedAlchemy),
            (ItemType.CraftFletchingIntermediate, DecalObjectClass.CraftedFletching),
            (ItemType.TinkeringTool, DecalObjectClass.Ust),
            (ItemType.TinkeringMaterial, DecalObjectClass.Salvage),
        };

        // These go before the type, and again the first decides.
        private static readonly (ObjectDescriptionFlag Flag, DecalObjectClass Class)[] byFlag =
        {
            (ObjectDescriptionFlag.Player, DecalObjectClass.Player),
            (ObjectDescriptionFlag.Vendor, DecalObjectClass.Vendor),
            (ObjectDescriptionFlag.Door, DecalObjectClass.Door),
            (ObjectDescriptionFlag.Corpse, DecalObjectClass.Corpse),
            (ObjectDescriptionFlag.LifeStone, DecalObjectClass.Lifestone),
            (ObjectDescriptionFlag.Food, DecalObjectClass.Food),
            (ObjectDescriptionFlag.Healer, DecalObjectClass.HealingKit),
            (ObjectDescriptionFlag.Lockpick, DecalObjectClass.Lockpick),
            (ObjectDescriptionFlag.Portal, DecalObjectClass.Portal),
            (ObjectDescriptionFlag.RequiresPackSlot, DecalObjectClass.Foci),
            (ObjectDescriptionFlag.Openable, DecalObjectClass.Container),
        };

        public static DecalObjectClass Of(KnownObject known)
        {
            var type = known.Weenie.Type;
            var flags = known.Weenie.ObjectFlags;
            var found = DecalObjectClass.Unknown;

            foreach (var (bit, one) in byType)
            {
                if ((type & bit) != 0)
                {
                    found = one;
                    break;
                }
            }

            foreach (var (bit, one) in byFlag)
            {
                if ((flags & bit) != 0)
                {
                    found = one;
                    break;
                }
            }

            if ((type & ItemType.Writable) != 0 && (flags & ObjectDescriptionFlag.Book) != 0 && found == DecalObjectClass.Unknown)
            {
                if ((flags & ObjectDescriptionFlag.Inscribable) != 0)
                    found = DecalObjectClass.Journal;
                else if ((flags & ObjectDescriptionFlag.Stuck) != 0)
                    found = DecalObjectClass.Sign;
                else
                    found = DecalObjectClass.Book;
            }

            if ((type & ItemType.Writable) != 0 && (known.Weenie.SpellId ?? 0) != 0)
                found = DecalObjectClass.Scroll;

            if (found == DecalObjectClass.Monster && (flags & ObjectDescriptionFlag.Attackable) == 0)
                found = DecalObjectClass.Npc;
            else if (found == DecalObjectClass.Monster && (known.Weenie.PetOwnerId ?? 0) != 0)
                found = DecalObjectClass.CombatPet;

            return found;
        }
    }
}
