using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using ACE.Entity.Enum.Properties;
using ACE.Networking.Client.Messages;
using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui
{
    /// <summary>
    /// Turns what the server tells about an examined object into lines for the context window.
    /// The properties are shown under the names the code has for them: the retail client's wording is in the dat files.
    /// </summary>
    internal static class AppraisalText
    {
        private static readonly string[] bodyParts = { "Head", "Chest", "Abdomen", "Upper arm", "Lower arm", "Hand", "Upper leg", "Lower leg", "Foot" };

        public static List<ChatLine> Build(Appraisal appraisal, string name)
        {
            var lines = new List<ChatLine>();

            Add(lines, name ?? $"Object {appraisal.ObjectId:X8}", Color.Yellow);
            if (!appraisal.Succeeded)
                Add(lines, "The appraisal failed: this is what anyone can see.", Color.LightYellow);

            foreach (var description in new[] { PropertyString.ShortDesc, PropertyString.LongDesc })
            {
                if (appraisal.Strings.TryGetValue(description, out var text) && !string.IsNullOrWhiteSpace(text))
                {
                    Add(lines, string.Empty);
                    Add(lines, text);
                }
            }

            if (appraisal.Creature is AppraisedCreature creature)
            {
                Section(lines, "Creature");
                Add(lines, $"  Health        {creature.Health}/{creature.MaxHealth}");

                if (creature.HasAttributes)
                {
                    Add(lines, $"  Stamina       {creature.Stamina}/{creature.MaxStamina}");
                    Add(lines, $"  Mana          {creature.Mana}/{creature.MaxMana}");
                    Add(lines, $"  Strength      {creature.Strength}");
                    Add(lines, $"  Endurance     {creature.Endurance}");
                    Add(lines, $"  Coordination  {creature.Coordination}");
                    Add(lines, $"  Quickness     {creature.Quickness}");
                    Add(lines, $"  Focus         {creature.Focus}");
                    Add(lines, $"  Self          {creature.Self}");
                }
            }

            if (appraisal.Weapon is AppraisedWeapon weapon)
            {
                // The damage sent is the most the weapon does, and the variance how far below that it can fall.
                var least = weapon.Damage * (1 - weapon.DamageVariance);

                Section(lines, "Weapon");
                Add(lines, string.Create(CultureInfo.InvariantCulture, $"  Damage        {least:0.##} - {weapon.Damage} ({weapon.DamageType})"));
                Add(lines, $"  Speed         {weapon.Time}");
                Add(lines, $"  Skill         {weapon.Skill}");
                Add(lines, string.Create(CultureInfo.InvariantCulture, $"  Attack bonus  {(weapon.Offense - 1) * 100:+0.#;-0.#;0}%"));
            }

            if (appraisal.Armor is AppraisedArmor armor)
            {
                Section(lines, "Armor, against each kind of damage");
                Add(lines, string.Create(CultureInfo.InvariantCulture, $"  Slash {armor.Slash:0.##}  Pierce {armor.Pierce:0.##}  Bludgeon {armor.Bludgeon:0.##}"));
                Add(lines, string.Create(CultureInfo.InvariantCulture, $"  Fire {armor.Fire:0.##}  Cold {armor.Cold:0.##}  Acid {armor.Acid:0.##}  Electric {armor.Electric:0.##}"));
            }

            if (appraisal.ArmorLevels.Count == bodyParts.Length)
            {
                Section(lines, "Armor level");
                for (var i = 0; i < bodyParts.Length; i++)
                {
                    if (appraisal.ArmorLevels[i] != 0)
                        Add(lines, $"  {bodyParts[i],-13} {appraisal.ArmorLevels[i]}");
                }
            }

            if (appraisal.Spells.Count > 0)
            {
                // The top bit marks a spell an enchantment gives the object, and isn't part of the spell's number.
                Section(lines, "Spells, by number");
                Add(lines, "  " + string.Join(", ", appraisal.Spells.Select(spell => (spell & 0x7FFFFFFF).ToString(CultureInfo.InvariantCulture))));
            }

            var properties = new List<string>();
            properties.AddRange(appraisal.Ints.Select(pair => $"  {pair.Key}: {pair.Value}"));
            properties.AddRange(appraisal.Int64s.Select(pair => $"  {pair.Key}: {pair.Value}"));
            properties.AddRange(appraisal.Bools.Select(pair => $"  {pair.Key}: {(pair.Value ? "yes" : "no")}"));
            properties.AddRange(appraisal.Floats.Select(pair => string.Create(CultureInfo.InvariantCulture, $"  {pair.Key}: {pair.Value:0.###}")));
            properties.AddRange(appraisal.DataIds.Select(pair => $"  {pair.Key}: {pair.Value:X8}"));
            properties.AddRange(appraisal.Strings
                .Where(pair => pair.Key != PropertyString.ShortDesc && pair.Key != PropertyString.LongDesc && pair.Key != PropertyString.Name)
                .Select(pair => $"  {pair.Key}: {pair.Value}"));

            if (properties.Count > 0)
            {
                properties.Sort(string.CompareOrdinal);
                Section(lines, "Properties");

                foreach (var property in properties)
                    Add(lines, property);
            }

            return lines;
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
