using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui
{
    /// <summary>
    /// Turns what the server tells about an examined object into lines for the context window.
    /// The properties are shown under the names the code has for them: the retail client's wording is in the dat files.
    /// </summary>
    internal static class AppraisalText
    {
        public static List<ChatLine> Build(in GameEventIdentifyObjectResponse appraisal, string name)
        {
            var lines = new List<ChatLine>();

            Add(lines, name ?? $"Object {appraisal.ObjectId:X8}", Color.Yellow);
            if (!appraisal.Success)
                Add(lines, "The appraisal failed: this is what anyone can see.", Color.LightYellow);

            var strings = appraisal.Strings ?? [];

            foreach (var description in new[] { PropertyString.ShortDesc, PropertyString.LongDesc })
            {
                var text = strings.FirstOrDefault(one => one.Property == description).Value;

                if (!string.IsNullOrWhiteSpace(text))
                {
                    Add(lines, string.Empty);
                    Add(lines, text);
                }
            }

            if (appraisal.Creature is CreatureProfile creature)
            {
                Section(lines, "Creature");
                Add(lines, $"  Health        {creature.Health}/{creature.MaxHealth}");

                if (creature.Attributes is CreatureAttributes attributes)
                {
                    Add(lines, $"  Stamina       {attributes.Stamina}/{attributes.MaxStamina}");
                    Add(lines, $"  Mana          {attributes.Mana}/{attributes.MaxMana}");
                    Add(lines, $"  Strength      {attributes.Strength}");
                    Add(lines, $"  Endurance     {attributes.Endurance}");
                    Add(lines, $"  Coordination  {attributes.Coordination}");
                    Add(lines, $"  Quickness     {attributes.Quickness}");
                    Add(lines, $"  Focus         {attributes.Focus}");
                    Add(lines, $"  Self          {attributes.Self}");
                }
            }

            if (appraisal.Weapon is WeaponProfile weapon)
            {
                // The damage sent is the most the weapon does, and the variance how far below that it can fall.
                var least = weapon.Damage * (1 - weapon.DamageVariance);

                Section(lines, "Weapon");
                Add(lines, string.Create(CultureInfo.InvariantCulture, $"  Damage        {least:0.##} - {weapon.Damage} ({weapon.DamageType})"));
                Add(lines, $"  Speed         {weapon.Time}");
                Add(lines, $"  Skill         {weapon.Skill}");
                Add(lines, string.Create(CultureInfo.InvariantCulture, $"  Attack bonus  {(weapon.Offense - 1) * 100:+0.#;-0.#;0}%"));
            }

            if (appraisal.Armor is ArmorProfile armor)
            {
                Section(lines, "Armor, against each kind of damage");
                Add(lines, string.Create(CultureInfo.InvariantCulture, $"  Slash {armor.Slashing:0.##}  Pierce {armor.Piercing:0.##}  Bludgeon {armor.Bludgeoning:0.##}"));
                Add(lines, string.Create(CultureInfo.InvariantCulture, $"  Fire {armor.Fire:0.##}  Cold {armor.Cold:0.##}  Acid {armor.Acid:0.##}  Electric {armor.Lightning:0.##}"));
            }

            if (appraisal.ArmorLevels is BodyArmorLevels levels)
            {
                Section(lines, "Armor level");
                AddLevel(lines, "Head", levels.Head);
                AddLevel(lines, "Chest", levels.Chest);
                AddLevel(lines, "Abdomen", levels.Abdomen);
                AddLevel(lines, "Upper arm", levels.UpperArm);
                AddLevel(lines, "Lower arm", levels.LowerArm);
                AddLevel(lines, "Hand", levels.Hand);
                AddLevel(lines, "Upper leg", levels.UpperLeg);
                AddLevel(lines, "Lower leg", levels.LowerLeg);
                AddLevel(lines, "Foot", levels.Foot);
            }

            if (appraisal.Spells?.Count > 0)
            {
                // The top bit marks a spell an enchantment gives the object, and isn't part of the spell's number.
                Section(lines, "Spells, by number");
                Add(lines, "  " + string.Join(", ", appraisal.Spells.Select(spell => (spell & 0x7FFFFFFF).ToString(CultureInfo.InvariantCulture))));
            }

            var properties = new List<string>();
            properties.AddRange((appraisal.Ints ?? []).Select(one => $"  {one.Property}: {one.Value}"));
            properties.AddRange((appraisal.Int64s ?? []).Select(one => $"  {one.Property}: {one.Value}"));
            properties.AddRange((appraisal.Bools ?? []).Select(one => $"  {one.Property}: {(one.Value ? "yes" : "no")}"));
            properties.AddRange((appraisal.Floats ?? []).Select(one => string.Create(CultureInfo.InvariantCulture, $"  {one.Property}: {one.Value:0.###}")));
            properties.AddRange((appraisal.DataIds ?? []).Select(one => $"  {one.Property}: {one.Value:X8}"));
            properties.AddRange(strings
                .Where(one => one.Property != PropertyString.ShortDesc && one.Property != PropertyString.LongDesc && one.Property != PropertyString.Name)
                .Select(one => $"  {one.Property}: {one.Value}"));

            if (properties.Count > 0)
            {
                properties.Sort(string.CompareOrdinal);
                Section(lines, "Properties");

                foreach (var property in properties)
                    Add(lines, property);
            }

            return lines;
        }

        private static void AddLevel(List<ChatLine> lines, string part, uint level)
        {
            if (level != 0)
                Add(lines, $"  {part,-13} {level}");
        }

        private static void Section(List<ChatLine> lines, string title)
        {
            Add(lines, string.Empty);
            Add(lines, title, Color.Cyan);
        }

        private static void Add(List<ChatLine> lines, string text, Color color = Color.Default)
        {
            lines.Add(new ChatLine(text, color, ChatLineKind.Chat));
        }
    }
}
