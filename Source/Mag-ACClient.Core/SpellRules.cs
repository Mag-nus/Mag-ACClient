using System;
using System.Collections.Generic;

using ACE.DatLoader.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What the retail client checks before it asks the server to cast a spell, and who it then asks to have it cast on.
    /// The rest is the server's to say: whether there is mana enough, how far away the target is, and whether the spell comes off.
    /// retail: ClientMagicSystem::CastSpell
    /// </summary>
    internal sealed class SpellRules
    {
        private readonly SpellCatalog spells;
        private readonly ObjectTable objects;
        private readonly CharacterState character;

        public SpellRules(SpellCatalog spells, ObjectTable objects, CharacterState character)
        {
            this.spells = spells;
            this.objects = objects;
            this.character = character;
        }

        /// <summary>
        /// Why the retail client wouldn't cast a spell, or null.
        /// </summary>
        /// <param name="targetId">What the player has selected, or 0. It says nothing for a spell that takes no target, or only the caster.</param>
        /// <param name="castOn">Who the server is to be asked to cast it on, or 0 for a spell with no target.</param>
        public string WhyNotCast(uint spellId, uint targetId, string accountName, out uint castOn)
        {
            castOn = 0;

            if (!spells.TryGet(spellId, out var spell))
                return $"There is no spell {spellId}.";

            // The retail client's player casts from the spell bar, which has only spells the character knows.
            if (!character.KnowsSpell(spellId))
                return $"The character doesn't know {spell.Name}.";

            if (!HasComponents(spellId, spell, accountName))
                return "You do not have all of this spell's components";

            if (((SpellFlags)spell.Bitfield).HasFlag(SpellFlags.SelfTargeted))
            {
                castOn = objects.PlayerId;
                return null;
            }

            var targetType = SpellCatalog.GetTargetType(spell);
            if (targetType == ItemType.None)
                return null;

            if (targetId == 0)
                return "You must select a suitable target before casting this spell";

            castOn = targetId;
            return WhyNotCastOn(targetType, targetId);
        }

        /// <summary>
        /// retail: ClientMagicSystem::ObjectCompatibleWithSpellTargetType
        /// </summary>
        private string WhyNotCastOn(ItemType targetType, uint targetId)
        {
            // An enchantment for arms or armor can be cast on whoever has them on, and what else it is cast on is left to the server.
            var isForGear = (targetType & ItemType.RedirectableItemEnchantmentTarget) != 0;

            if (!isForGear && targetId == objects.PlayerId)
                return "You cannot cast this spell upon yourself";

            if (!objects.TryGet(targetId, out var target))
                return "The client doesn't know of the target.";

            if (target.StackSize > 1)
                return "Cannot cast spell on a stack of items.";

            var isRightType = isForGear || (target.Weenie.Type & targetType) != 0;
            var canBeCastOn = (target.Weenie.ObjectFlags & (ObjectDescriptionFlag.Player | ObjectDescriptionFlag.Attackable)) != 0;

            if (!isRightType || !canBeCastOn || (target.Weenie.PetOwnerId ?? 0) != 0)
                return $"This spell cannot be cast on {target.Name}";

            return null;
        }

        /// <summary>
        /// Whether the character has one of each of a spell's components. How many it takes of each is the server's to check.
        /// retail: ClientMagicSystem::AreSpellComponentsRequired, ComponentTracker::ComponentIsOwned
        /// </summary>
        private bool HasComponents(uint spellId, SpellBase spell, string accountName)
        {
            if (character.GetBool(PropertyBool.SpellComponentsRequired) == false)
                return true;

            var carried = new HashSet<uint>();
            foreach (var item in ObjectSearch.GetCarried(objects))
                carried.Add(item.Weenie.ClassId);

            foreach (var component in spells.GetComponentClasses(spellId, accountName, HasFocus(spell.School)))
            {
                if (!carried.Contains(component))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Whether the character has a school's focus among its packs, or the augmentation that stands in for it.
        /// retail: ClientMagicSystem::GetAppropriateSpellFormula, ACCWeenieObject::MagicPackIsOwned
        /// </summary>
        private bool HasFocus(MagicSchool school)
        {
            if (GetAugmentation(school) is PropertyInt augmentation && character.GetInt(augmentation) > 0)
                return true;

            var focus = spells.GetFocusClass(school);

            foreach (var item in objects.GetContents(objects.PlayerId))
            {
                if (item.Weenie.ClassId == focus)
                    return true;
            }

            return false;
        }

        private static PropertyInt? GetAugmentation(MagicSchool school)
        {
            switch (school)
            {
                case MagicSchool.WarMagic:
                    return PropertyInt.AugmentationInfusedWarMagic;

                case MagicSchool.LifeMagic:
                    return PropertyInt.AugmentationInfusedLifeMagic;

                case MagicSchool.ItemEnchantment:
                    return PropertyInt.AugmentationInfusedItemMagic;

                case MagicSchool.CreatureEnchantment:
                    return PropertyInt.AugmentationInfusedCreatureMagic;

                case MagicSchool.VoidMagic:
                    return PropertyInt.AugmentationInfusedVoidMagic;

                default:
                    return null;
            }
        }
    }
}
