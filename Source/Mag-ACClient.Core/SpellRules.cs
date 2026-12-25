using System;
using System.Collections.Generic;

using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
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
        // How far a spell reaches at most, in meters. retail: RADAR_OUTDOOR_RADIUS
        private const double FarthestRange = 75;

        private static readonly Skill[] magicSkills = { Skill.CreatureEnchantment, Skill.ItemEnchantment, Skill.LifeMagic, Skill.WarMagic, Skill.VoidMagic };

        private readonly SpellCatalog spells;
        private readonly SkillTable skills;
        private readonly ObjectTable objects;
        private readonly CharacterState character;

        public SpellRules(SpellCatalog spells, SkillTable skills, ObjectTable objects, CharacterState character)
        {
            this.spells = spells;
            this.skills = skills;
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

            if (!HasComponents(spellId, accountName))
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
        /// The strongest spell of a kind that the character knows, has the mana and all the components for and is good enough to cast, or 0 and why
        /// there is none.
        /// The retail client leaves the choice to its player.
        /// </summary>
        /// <param name="spellId">Any spell of that kind.</param>
        /// <param name="leastChance">How likely the spell has to be to come off, from 0 to 1.</param>
        /// <param name="mana">The most mana it may cost. The skill Mana Conversion, which makes a spell cheaper now and then, isn't counted on.</param>
        public uint FindBest(uint spellId, double leastChance, double mana, string accountName, out string problem)
        {
            problem = null;

            foreach (var candidate in spells.GetKind(spellId))
            {
                if (!character.KnowsSpell(candidate))
                    continue;

                spells.TryGet(candidate, out var spell);
                var lacking = GetComponents(candidate, accountName).Find(component => component.Carried < component.Count);

                // Of several that can't be cast, the reason given is the weakest one's, which asks for the least.
                if (GetChance(spell) < leastChance)
                    problem = $"The character isn't good enough at {GetSkillName(spell)} for {spell.Name}.";
                else if (lacking.Count != 0)
                    problem = $"The character has {lacking.Carried} of the {lacking.Count} {lacking.Name}s for {spell.Name}.";
                else if (spell.BaseMana > mana)
                    problem = $"The character hasn't enough mana for {spell.Name}.";
                else
                    return candidate;
            }

            problem ??= spells.TryGet(spellId, out var asked) ? $"The character knows no spell like {asked.Name}." : $"There is no spell {spellId}.";
            return 0;
        }

        /// <summary>
        /// How likely the character is to get a spell off, from 0 to 1. A spell in a wand or another item always comes off.
        /// The retail client has no such number. It is what ACE goes by (SkillCheck.GetMagicSkillChance, Player.GetCastingPreCheckStatus), and it
        /// agrees with the retail captures: of 2,032 casts that might have fizzled 88 did, where this says 111, and one character who did better than
        /// its skill makes half of the difference.
        /// </summary>
        public double GetChance(SpellBase spell)
        {
            var margin = GetSkill(spell) - (int)spell.Power;

            return margin < -50 ? 0 : 1 / (1 + Math.Exp(-0.07 * margin));
        }

        /// <summary>
        /// How far the character can cast a spell, in meters. retail: SpellExamineUI::DetermineSpellRange
        /// </summary>
        public double GetRange(SpellBase spell)
        {
            return Math.Min(spell.BaseRangeConstant + (double)spell.BaseRangeMod * GetSkill(spell), FarthestRange);
        }

        /// <summary>
        /// How good the character is at a spell's school, or at its best one for a spell without a school.
        /// </summary>
        private int GetSkill(SpellBase spell)
        {
            var enchantments = character.GetEnchantments();
            var skill = GetSkillOf(spell.School);

            if (skill != Skill.None)
                return SkillRules.GetSkill(character, skills, skill, enchantments);

            var best = 0;
            foreach (var one in magicSkills)
                best = Math.Max(best, SkillRules.GetSkill(character, skills, one, enchantments));

            return best;
        }

        private string GetSkillName(SpellBase spell)
        {
            return skills.SkillBaseHash.TryGetValue((uint)GetSkillOf(spell.School), out var skill) ? skill.Name : "magic";
        }

        /// <summary>
        /// retail: CSpellBase::InqSkillForSpell
        /// </summary>
        private static Skill GetSkillOf(MagicSchool school)
        {
            switch (school)
            {
                case MagicSchool.WarMagic:
                    return Skill.WarMagic;

                case MagicSchool.LifeMagic:
                    return Skill.LifeMagic;

                case MagicSchool.ItemEnchantment:
                    return Skill.ItemEnchantment;

                case MagicSchool.CreatureEnchantment:
                    return Skill.CreatureEnchantment;

                case MagicSchool.VoidMagic:
                    return Skill.VoidMagic;

                default:
                    return Skill.None;
            }
        }

        /// <summary>
        /// The components the character needs for a spell, each once, with how many of it the spell takes and how many the character has.
        /// It is empty when the character needs none.
        /// </summary>
        public List<SpellComponent> GetComponents(uint spellId, string accountName)
        {
            var needed = new List<SpellComponent>();

            if (!AreComponentsRequired || !spells.TryGet(spellId, out var spell))
                return needed;

            var carried = CountCarried();

            foreach (var (classId, name) in spells.GetComponents(spellId, accountName, HasFocus(spell.School)))
            {
                var index = needed.FindIndex(component => component.ClassId == classId);

                if (index < 0)
                    needed.Add(new SpellComponent(classId, name, 1, carried.GetValueOrDefault(classId)));
                else
                    needed[index] = needed[index] with { Count = needed[index].Count + 1 };
            }

            return needed;
        }

        /// <summary>
        /// How many the character has of each spell component, by the class of the item.
        /// </summary>
        public Dictionary<uint, int> CountCarried()
        {
            var carried = new Dictionary<uint, int>();

            foreach (var item in ObjectSearch.GetCarried(objects))
            {
                if (spells.ComponentNames.ContainsKey(item.Weenie.ClassId))
                    carried[item.Weenie.ClassId] = carried.GetValueOrDefault(item.Weenie.ClassId) + Math.Max(1, (int)item.StackSize);
            }

            return carried;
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
        /// retail: ComponentTracker::ComponentIsOwned
        /// </summary>
        private bool HasComponents(uint spellId, string accountName)
        {
            return GetComponents(spellId, accountName).TrueForAll(component => component.Carried > 0);
        }

        /// <summary>
        /// retail: ClientMagicSystem::AreSpellComponentsRequired
        /// </summary>
        private bool AreComponentsRequired => character.GetBool(PropertyBool.SpellComponentsRequired) != false;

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
