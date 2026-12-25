using System;
using System.Collections.Generic;
using System.Globalization;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core;
using Mag_ACClient.Tui.Drawing;

namespace Mag_ACClient.Tui
{
    /// <summary>
    /// What the windows show of the world, read from the client at one moment.
    /// It is taken a few times a second, so that drawing a frame reads nothing from the client and every window agrees with the others.
    /// </summary>
    internal sealed class WorldSnapshot
    {
        // How far away an object can be and still be listed as nearby, in meters.
        private const float NearbyRange = 300f;

        private static readonly PropertyAttribute[] attributes =
        {
            PropertyAttribute.Strength, PropertyAttribute.Endurance, PropertyAttribute.Coordination, PropertyAttribute.Quickness, PropertyAttribute.Focus, PropertyAttribute.Self,
        };

        public static WorldSnapshot Empty { get; } = new WorldSnapshot();

        public string CharacterName { get; init; }

        public int? Level { get; init; }

        public uint? Health { get; init; }

        public uint? Stamina { get; init; }

        public uint? Mana { get; init; }

        /// <summary>
        /// Where the character is: map coordinates outdoors, and the cell indoors.
        /// </summary>
        public string Place { get; init; }

        /// <summary>
        /// The way the character faces, in degrees clockwise from north.
        /// </summary>
        public double? Heading { get; init; }

        /// <summary>
        /// Whether the character is between places, in portal space.
        /// </summary>
        public bool IsTeleporting { get; init; }

        public IReadOnlyList<ObjectRow> Nearby { get; init; } = Array.Empty<ObjectRow>();

        public IReadOnlyList<ObjectRow> Inventory { get; init; } = Array.Empty<ObjectRow>();

        public IReadOnlyList<ObjectRow> Equipment { get; init; } = Array.Empty<ObjectRow>();

        public IReadOnlyList<ObjectRow> Character { get; init; } = Array.Empty<ObjectRow>();

        public IReadOnlyList<ObjectRow> Spells { get; init; } = Array.Empty<ObjectRow>();

        public IReadOnlyList<ObjectRow> GetRows(DashboardTab tab)
        {
            switch (tab)
            {
                case DashboardTab.Near:
                    return Nearby;

                case DashboardTab.Inventory:
                    return Inventory;

                case DashboardTab.Character:
                    return Character;

                case DashboardTab.Spells:
                    return Spells;

                default:
                    return Equipment;
            }
        }

        public static WorldSnapshot From(GameClient client, string characterName)
        {
            var player = client.Objects.Player;
            var playerId = client.Objects.PlayerId;
            var here = player != null && player.Position.IsInWorld ? player.Position : (WorldPosition?)null;

            return new WorldSnapshot
            {
                CharacterName = characterName ?? player?.Name,
                Level = client.Character.GetInt(PropertyInt.Level),
                Health = client.Character.Health?.Current,
                Stamina = client.Character.Stamina?.Current,
                Mana = client.Character.Mana?.Current,
                Place = here == null ? null : WorldGeometry.FormatMapCoordinates(here.Value) ?? $"Indoors {here.Value.Cell:X8}",
                Heading = here == null ? null : WorldGeometry.GetHeading(here.Value),
                IsTeleporting = client.Session.IsTeleporting,
                Nearby = ListNearby(client, playerId, here),
                Inventory = ListInventory(client, playerId),
                Equipment = ListEquipment(client, playerId),
                Character = ListCharacter(client, characterName ?? player?.Name),
                Spells = ListSpells(client),
            };
        }

        /// <summary>
        /// What is out in the world around the character, nearest first.
        /// </summary>
        private static List<ObjectRow> ListNearby(GameClient client, uint playerId, WorldPosition? here)
        {
            var rows = new List<ObjectRow>();

            foreach (var known in client.Objects.ToArray())
            {
                if (known.Id == playerId || !known.Position.IsInWorld || known.ParentId != 0 || known.ContainerId != 0 || known.WielderId != 0)
                    continue;

                float? distance = here == null ? null : WorldGeometry.GetDistance(here.Value, known.Position);
                if (distance > NearbyRange)
                    continue;

                var (symbol, color) = ObjectKind.Of(known);
                rows.Add(new ObjectRow(known.Id, known.Name, symbol, color, distance, 0, ObjectKind.IsItem(known)));
            }

            rows.Sort((a, b) =>
            {
                var byDistance = (a.Distance ?? float.MaxValue).CompareTo(b.Distance ?? float.MaxValue);
                return byDistance != 0 ? byDistance : string.CompareOrdinal(a.Text, b.Text);
            });

            return rows;
        }

        /// <summary>
        /// What the character carries: the main pack's things by name, and under each side pack what is in it.
        /// </summary>
        private static List<ObjectRow> ListInventory(GameClient client, uint playerId)
        {
            var rows = new List<ObjectRow>();
            if (playerId == 0)
                return rows;

            foreach (var item in Sorted(client.Objects.GetContents(playerId)))
            {
                rows.Add(ItemRow(item, 0));

                foreach (var inside in Sorted(client.Objects.GetContents(item.Id)))
                    rows.Add(ItemRow(inside, 1));
            }

            return rows;
        }

        private static List<ObjectRow> ListEquipment(GameClient client, uint playerId)
        {
            var rows = new List<ObjectRow>();
            if (playerId == 0)
                return rows;

            foreach (var item in Sorted(client.Objects.GetWielded(playerId)))
            {
                var (symbol, color) = ObjectKind.Of(item);
                rows.Add(new ObjectRow(item.Id, $"{item.Name}  [{item.WieldLocation}]", symbol, color));
            }

            return rows;
        }

        private static List<ObjectRow> ListCharacter(GameClient client, string name)
        {
            var rows = new List<ObjectRow>();
            var character = client.Character;
            if (character.Description == null)
                return rows;

            rows.Add(ObjectRow.Plain(name ?? "(unnamed)", Color.Yellow));
            rows.Add(ObjectRow.Plain($"Level {character.GetInt(PropertyInt.Level)?.ToString(CultureInfo.InvariantCulture) ?? "?"}"));
            rows.Add(ObjectRow.Plain(string.Empty));

            // The character's own numbers, before enchantments: what it started with and what it has raised.
            rows.Add(ObjectRow.Plain("Attributes", Color.Cyan));
            foreach (var attribute in attributes)
            {
                if (character.GetAttribute(attribute) is AttributeState state)
                    rows.Add(ObjectRow.Plain($"  {attribute,-14}{state.Initial + state.Ranks,5}"));
            }

            rows.Add(ObjectRow.Plain(string.Empty));
            rows.Add(ObjectRow.Plain("Vitals", Color.Cyan));
            AddVital(rows, "Health", character.Health);
            AddVital(rows, "Stamina", character.Stamina);
            AddVital(rows, "Mana", character.Mana);

            foreach (var training in new[] { SkillAdvancementClass.Specialized, SkillAdvancementClass.Trained })
            {
                var skills = new List<string>();
                foreach (var pair in character.GetSkills())
                {
                    if (pair.Value.Advancement == training)
                        skills.Add($"  {pair.Key,-22}{pair.Value.Ranks,5}");
                }

                if (skills.Count == 0)
                    continue;

                skills.Sort(string.CompareOrdinal);
                rows.Add(ObjectRow.Plain(string.Empty));
                rows.Add(ObjectRow.Plain($"{training} skills, by ranks raised", Color.Cyan));

                foreach (var skill in skills)
                    rows.Add(ObjectRow.Plain(skill));
            }

            return rows;
        }

        private static List<ObjectRow> ListSpells(GameClient client)
        {
            var rows = new List<ObjectRow>();
            var character = client.Character;
            if (character.Description == null)
                return rows;

            rows.Add(ObjectRow.Plain($"Spells known: {character.GetSpells().Length}", Color.Cyan));
            rows.Add(ObjectRow.Plain(string.Empty));

            var enchantments = character.GetEnchantments();
            rows.Add(ObjectRow.Plain($"Enchantments: {enchantments.Length}", Color.Cyan));

            // Spells are shown by number: their names are in the dat files, which this client doesn't read yet.
            foreach (var enchantment in enchantments)
            {
                var lasts = enchantment.Duration < 0 ? "permanent" : string.Create(CultureInfo.InvariantCulture, $"{enchantment.Duration:0} s");
                var helps = (enchantment.StatModType & EnchantmentTypeFlags.Beneficial) != 0;
                rows.Add(ObjectRow.Plain($"  Spell {enchantment.SpellId,-6} layer {enchantment.Layer,-3} {lasts}", helps ? Color.LightGreen : Color.LightRed));
            }

            return rows;
        }

        private static void AddVital(List<ObjectRow> rows, string name, VitalState? vital)
        {
            if (vital is VitalState state)
                rows.Add(ObjectRow.Plain($"  {name,-14}{state.Current,5}"));
        }

        private static ObjectRow ItemRow(KnownObject item, int indent)
        {
            var (symbol, color) = ObjectKind.Of(item);
            var text = item.StackSize > 1 ? $"{item.Name} (x{item.StackSize})" : item.Name;
            return new ObjectRow(item.Id, text, symbol, color, null, indent);
        }

        private static List<KnownObject> Sorted(List<KnownObject> objects)
        {
            objects.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return objects;
        }
    }
}
