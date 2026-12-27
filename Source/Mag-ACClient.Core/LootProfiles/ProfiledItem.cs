using System;
using System.Collections.Generic;

using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;

namespace Mag_ACClient.Core.LootProfiles
{
    /// <summary>
    /// An item as a Virindi Tank loot profile looks at it.
    /// The profile asks for values by Decal's numbers: most are the property's own, and what isn't a property has one that Decal made up.
    /// Some are known of any item, and the rest once it has been examined.
    /// </summary>
    internal sealed class ProfiledItem
    {
        // Decal's own numbers begin here.
        private const int IntBase = 218103808;
        private const int DoubleBase = 167772160;
        private const int PluralName = 184549376;

        public const int MaxDamageKey = IntBase + 34;
        public const int VarianceKey = DoubleBase + 11;
        public const int AttackBonusKey = DoubleBase + 12;
        public const int DamageModifierKey = DoubleBase + 14;

        private readonly KnownObject item;
        private readonly GameClient client;

        /// <param name="appraisal">What the server told when it was examined, or null if it hasn't been.</param>
        public ProfiledItem(KnownObject item, AppraisedItem appraisal, GameClient client)
        {
            this.item = item;
            this.client = client;
            Appraisal = appraisal;
            Class = DecalObjectClasses.Of(item);
        }

        public AppraisedItem Appraisal { get; }

        public DecalObjectClass Class { get; }

        public bool IsMagical => ((item.Weenie.UiEffects ?? 0) & UiEffects.Magical) != 0;

        public CharacterState Character => client.Character;

        /// <summary>
        /// A number by Decal's key for it, or null when the item doesn't have it.
        /// Returns false when that takes an examination.
        /// </summary>
        public bool TryGetInt(int key, out int? value)
        {
            if (IsDescribed(key))
            {
                value = GetDescribed(key);
                return true;
            }

            value = null;

            if (Appraisal == null)
                return false;

            value = key switch
            {
                IntBase + 30 => Appraisal.Spells.Count,
                IntBase + 31 => (int?)Appraisal.Weapon?.Time,
                IntBase + 32 => (int?)Appraisal.Weapon?.Skill,
                IntBase + 33 => (int?)Appraisal.Weapon?.DamageType,
                MaxDamageKey => (int?)Appraisal.Weapon?.Damage,
                _ => Appraisal.GetInt((PropertyInt)key),
            };

            return true;
        }

        /// <summary>
        /// Whether a key is one that this knows the meaning of. Of any other an item has no value.
        /// </summary>
        public static bool IsKnownInt(int key)
        {
            return key < IntBase || IsDescribed(key) || key >= IntBase + 30 && key <= MaxDamageKey;
        }

        public static bool IsKnownDouble(int key)
        {
            return key < DoubleBase || key <= DoubleBase + 6 || key == DoubleBase + 8 || key == DoubleBase + 9 || key >= VarianceKey && key <= DamageModifierKey;
        }

        /// <summary>
        /// Whether the server tells it of an item before anybody examines it.
        /// </summary>
        private static bool IsDescribed(int key)
        {
            switch (key)
            {
                case (int)PropertyInt.EncumbranceVal:
                case (int)PropertyInt.CurrentWieldedLocation:
                case (int)PropertyInt.Value:
                case (int)PropertyInt.MaxStructure:
                case (int)PropertyInt.Structure:
                case (int)PropertyInt.MaterialType:
                    return true;

                default:
                    var made = key - IntBase;

                    return made is 0 or 1 or 2 or 4 or 5 or 6 or 7 or 8 or 12 or 13 or 14 or 15 or 16 or 17 or 18 or 20 or 26 or 27 or 35 or 38 or 39 or 41 or 42 or 46;
            }
        }

        private int? GetDescribed(int key)
        {
            var weenie = item.Weenie;

            return key switch
            {
                (int)PropertyInt.EncumbranceVal => weenie.Burden,
                (int)PropertyInt.CurrentWieldedLocation => (int)item.WieldLocation,
                (int)PropertyInt.Value => (int)item.Value,
                (int)PropertyInt.MaxStructure => weenie.MaxStructure,
                (int)PropertyInt.Structure => weenie.Structure,
                (int)PropertyInt.MaterialType => (int?)weenie.Material,
                IntBase + 0 => (int)weenie.ClassId,
                IntBase + 1 => (int)(weenie.IconId & 0xFFFFFF),
                IntBase + 2 => (int)(item.ContainerId != 0 ? item.ContainerId : item.WielderId),
                IntBase + 4 => weenie.ItemsCapacity,
                IntBase + 5 => weenie.ContainersCapacity,
                IntBase + 6 => weenie.StackSize == null ? null : (int)item.StackSize,
                IntBase + 7 => weenie.MaxStackSize,
                IntBase + 8 => weenie.SpellId,
                IntBase + 12 => (int?)weenie.MonarchId,
                IntBase + 13 => (int?)weenie.Priority,
                IntBase + 14 => (int?)weenie.ValidLocations,
                IntBase + 15 => (int?)weenie.CombatUse,
                IntBase + 16 => (int?)weenie.UiEffects,
                IntBase + 17 => (int?)weenie.AmmoType,
                IntBase + 18 => (int?)weenie.TargetType,
                IntBase + 20 => (int?)weenie.HookItemTypes,
                IntBase + 26 => (int)weenie.Type,
                IntBase + 27 => (int)weenie.ObjectFlags,
                IntBase + 35 => (int?)weenie.Usable,
                IntBase + 38 => weenie.Script,
                IntBase + 39 => (int)item.State,
                IntBase + 41 => (int?)(weenie.IconOverlayId & 0xFFFFFF),
                IntBase + 42 => (int?)(weenie.IconUnderlayId & 0xFFFFFF),
                IntBase + 46 => (int?)weenie.HouseOwnerId,
                _ => null,
            };
        }

        public bool TryGetDouble(int key, out double? value)
        {
            value = null;

            if (key == DoubleBase + 8 || key == DoubleBase + 9)
            {
                value = key == DoubleBase + 8 ? item.Weenie.UseRadius : item.Weenie.Workmanship;
                return true;
            }

            if (Appraisal == null)
                return false;

            value = key switch
            {
                DoubleBase + 0 => Appraisal.Protection?.Slashing,
                DoubleBase + 1 => Appraisal.Protection?.Piercing,
                DoubleBase + 2 => Appraisal.Protection?.Bludgeoning,
                DoubleBase + 3 => Appraisal.Protection?.Acid,
                DoubleBase + 4 => Appraisal.Protection?.Lightning,
                DoubleBase + 5 => Appraisal.Protection?.Fire,
                DoubleBase + 6 => Appraisal.Protection?.Cold,
                VarianceKey => Appraisal.Weapon?.DamageVariance,
                AttackBonusKey => Appraisal.Weapon?.Offense,
                DoubleBase + 13 => Appraisal.Weapon?.MaxVelocity,
                DamageModifierKey => Appraisal.Weapon?.DamageModifier,
                _ => Appraisal.GetFloat((PropertyFloat)key),
            };

            return true;
        }

        public bool TryGetText(int key, out string value)
        {
            value = null;

            if (key == (int)PropertyString.Name || key == PluralName)
            {
                value = key == PluralName ? item.Weenie.PluralName : item.Weenie.Name;
                return true;
            }

            if (Appraisal == null)
                return false;

            value = Appraisal.GetString((PropertyString)key);
            return true;
        }

        /// <summary>
        /// The names of the item's own spells. They are in the dat files. The item has to have been examined.
        /// </summary>
        public List<string> GetSpellNames()
        {
            var names = new List<string>();

            foreach (var id in Appraisal.Spells)
            {
                if (client.Spellcasting.Spells != null && client.Spellcasting.Spells.TryGet(id, out var spell))
                    names.Add(spell.Name);
            }

            return names;
        }

        /// <summary>
        /// One of the character's skills, by what it is without enchantments and with them, or null without the dat files.
        /// </summary>
        public (int Base, int Current)? GetSkill(int skill)
        {
            return client.Advancement.GetValue(new Stat((Skill)skill));
        }

        /// <summary>
        /// How many more items fit in the character's main pack.
        /// </summary>
        public int GetFreeSlots()
        {
            return client.Objects.Player is KnownObject player ? PackRules.GetFreeSlots(client.Objects, player, false) : 0;
        }

        /// <summary>
        /// The palettes that color the item, in the server's order, each with the color in the middle of the part it colors.
        /// The color is null without the dat files.
        /// </summary>
        public List<(uint PaletteId, uint? Color)> GetPalettes()
        {
            var palettes = new List<(uint, uint?)>();

            foreach (var change in item.Appearance.SubPalettes ?? [])
            {
                uint? color = null;

                if (client.Palettes is Func<uint, Palette> read && read(change.PaletteId) is Palette palette)
                {
                    // Both are in eights of colors.
                    var middle = change.Offset * 8 + change.Length * 4;

                    if (middle < palette.Colors.Count)
                        color = palette.Colors[middle];
                }

                palettes.Add((change.PaletteId, color));
            }

            return palettes;
        }
    }
}
