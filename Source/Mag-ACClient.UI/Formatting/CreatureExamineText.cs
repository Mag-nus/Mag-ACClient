using System;
using System.Collections.Generic;
using System.Linq;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// The attribute rows and the two-column list of an examined creature or character. retail: CreatureExamineUI, CharExamineUI
    /// </summary>
    public static class CreatureExamineText
    {
        private const uint Unenchantable = 9999;

        public static void Fill(AppraisalData data, GameEventIdentifyObjectResponse appraisal, int viewerFactionBits)
        {
            var ints = new Dictionary<PropertyInt, int>();
            foreach (var entry in appraisal.Ints ?? [])
                ints[entry.Property] = entry.Value;
            var strings = new Dictionary<PropertyString, string>();
            foreach (var entry in appraisal.Strings ?? [])
                strings[entry.Property] = entry.Value;

            if (appraisal.Creature is { } creature)
                Stats(data.CreatureStats, creature, appraisal.Success);

            var rows = data.CreatureRows;
            if (data.IsCharacterPage)
                Character(rows, appraisal, ints, strings, viewerFactionBits);
            else
                Ratings(rows, ints, character: false);
        }

        // retail: AttributeInfoRegion::Update, Attribute2ndInfoRegion::Update
        private static void Stats(List<AppraisalStatRow> rows, CreatureProfile creature, bool success)
        {
            var highlight = creature.Highlight;
            AppraisalTone Tone(AttributeMask mask) =>
                !success ? AppraisalTone.AssessFailed
                    : highlight is { } h && (h.Highlights & mask) != 0 ? ((h.Colors & mask) != 0 ? AppraisalTone.ModHigh : AppraisalTone.ModLow)
                    : AppraisalTone.Normal;

            var attributes = creature.Attributes;
            void Attribute(string name, uint? value, AttributeMask mask) =>
                rows.Add(new AppraisalStatRow(name, value is > 0 ? value.ToString() : "???", Tone(mask)));

            // A failed assessment shows health only as a percentage.
            void Vital(string name, uint? current, uint? maximum, bool percent, AttributeMask mask)
            {
                var text = "???";
                if (current is > 0 && maximum is > 0)
                {
                    var share = (int)((current.Value * 100UL + maximum.Value / 2UL) / maximum.Value);
                    if (success)
                        text = percent ? $"{current}/{maximum} ({share} %)" : $"{current}/{maximum}";
                    else if (percent)
                        text = $"{share} %";
                }
                rows.Add(new AppraisalStatRow(name, text, Tone(mask)));
            }

            Attribute("Strength", attributes?.Strength, AttributeMask.Strength);
            Attribute("Endurance", attributes?.Endurance, AttributeMask.Endurance);
            Attribute("Coordination", attributes?.Coordination, AttributeMask.Coordination);
            Attribute("Quickness", attributes?.Quickness, AttributeMask.Quickness);
            Attribute("Focus", attributes?.Focus, AttributeMask.Focus);
            Attribute("Self", attributes?.Self, AttributeMask.Self);
            Vital("Health", creature.Health, creature.MaxHealth, true, AttributeMask.Health);
            Vital("Stamina", attributes?.Stamina, attributes?.MaxStamina, false, AttributeMask.Stamina);
            Vital("Mana", attributes?.Mana, attributes?.MaxMana, false, AttributeMask.Mana);
        }

        private static AppraisalStatRow Blank => new(string.Empty, string.Empty);

        // The two pages list the overpower and PK lines in opposite orders.
        private static void Ratings(List<AppraisalStatRow> rows, Dictionary<PropertyInt, int> ints, bool character)
        {
            var ratings = new List<AppraisalStatRow>();
            void Line(string label, string format, PropertyInt first, PropertyInt second, PropertyInt alsoShows = PropertyInt.Undef)
            {
                var a = ints.GetValueOrDefault(first);
                var b = ints.GetValueOrDefault(second);
                if (a > 0 || b > 0 || ints.GetValueOrDefault(alsoShows) > 0)
                    ratings.Add(new AppraisalStatRow(label, string.Format(format, a, b)));
            }

            Line("Dmg/CritDmg", "Rating: {0}/{1}", PropertyInt.DamageRating, PropertyInt.CritDamageRating, PropertyInt.CritRating);
            Line("Dmg/CritDmg", "Resist: {0}/{1}", PropertyInt.DamageResistRating, PropertyInt.CritDamageResistRating, PropertyInt.CritResistRating);
            if (character)
                Line("PK Dmg/Res", "Rating: {0}/{1}", PropertyInt.PKDamageRating, PropertyInt.PKDamageResistRating);
            Line("Overpower %", "+{0}/-{1}", PropertyInt.Overpower, PropertyInt.OverpowerResist);
            if (!character)
                Line("PK Dmg/Res", "Rating: {0}/{1}", PropertyInt.PKDamageRating, PropertyInt.PKDamageResistRating);
            Line("DoT/Life:", "Resist: {0}/{1}", PropertyInt.DotResistRating, PropertyInt.LifeResistRating);

            if (ratings.Count == 0)
                return;
            rows.Add(Blank);
            rows.AddRange(ratings);
            rows.Add(Blank);
        }

        // retail: CharExamineUI::SetAppraiseInfo
        private static void Character(List<AppraisalStatRow> rows, GameEventIdentifyObjectResponse appraisal,
            Dictionary<PropertyInt, int> ints, Dictionary<PropertyString, string> strings, int viewerFactionBits)
        {
            void Row(string label, string value, AppraisalTone tone = AppraisalTone.Normal) =>
                rows.Add(new AppraisalStatRow(label, value, tone));

            if (ints.TryGetValue(PropertyInt.Faction1Bits, out var faction))
                rows.Add(Society(faction, ints, viewerFactionBits));

            if (ints.GetValueOrDefault(PropertyInt.AllegianceRank) >= 1)
            {
                if (!strings.TryGetValue(PropertyString.MonarchsTitle, out var monarch))
                {
                    var followers = Math.Max(0, ints.GetValueOrDefault(PropertyInt.AllegianceFollowers));
                    Row("Alleg. Monarch:", followers == 1 ? "1 Follower" : $"{followers} Followers");
                }
                else if (!strings.TryGetValue(PropertyString.PatronsTitle, out var patron))
                    Row("Monarch:", monarch);
                else if (monarch == patron)
                    Row("Monarch/Patron:", monarch);
                else
                {
                    Row("Monarch:", monarch);
                    Row("Patron:", patron);
                }
            }

            if (appraisal.ArmorLevels is { } armor && new[] { armor.Head, armor.Chest, armor.Abdomen, armor.UpperArm, armor.LowerArm, armor.Hand, armor.UpperLeg, armor.LowerLeg, armor.Foot }.Any(l => l > 0))
            {
                static string Level(uint level) => level < Unenchantable ? level.ToString() : $"*{level - Unenchantable}";
                rows.Add(Blank);
                Row("Head/Chest/Groin", $"AL: {Level(armor.Head)}/{Level(armor.Chest)}/{Level(armor.Abdomen)}");
                Row("Bicep/Wrist/Hand", $"AL: {Level(armor.UpperArm)}/{Level(armor.LowerArm)}/{Level(armor.Hand)}");
                Row("Thigh/Shin/Foot", $"AL: {Level(armor.UpperLeg)}/{Level(armor.LowerLeg)}/{Level(armor.Foot)}");
            }

            Ratings(rows, ints, character: true);

            if (strings.TryGetValue(PropertyString.Fellowship, out var fellowship))
                Row("Fellowship:", fellowship);
            if (strings.TryGetValue(PropertyString.DateOfBirth, out var born))
                Row("Arrived in Dereth:", born);
            if (ints.TryGetValue(PropertyInt.Age, out var age))
                Row("Time in Dereth:", AppraisalSystem.DeltaTime(age));
            if (ints.TryGetValue(PropertyInt.ChessRank, out var chess))
                Row("Chess Rank:", chess.ToString());
            if (ints.TryGetValue(PropertyInt.FakeFishingSkill, out var fishing))
                Row("Fishing Skill:", fishing.ToString());
            if (ints.TryGetValue(PropertyInt.NumDeaths, out var deaths))
                Row("Deaths:", deaths <= 0 ? "Has never died" : deaths.ToString());
            if (ints.TryGetValue(PropertyInt.NumCharacterTitles, out var titles))
                Row("Titles Earned:", titles.ToString());
            if (ints.TryGetValue(PropertyInt.Enlightenment, out var enlightenment))
                Row("Enlightenment:", enlightenment.ToString());
            Row("* = Unenchantable", string.Empty);
        }

        private static AppraisalStatRow Society(int faction, Dictionary<PropertyInt, int> ints, int viewerFactionBits)
        {
            var (bit, others, name, rankProperty) = (faction & 1) != 0 ? (1, 6, "Celestial Hand", PropertyInt.SocietyRankCelhan)
                : (faction & 2) != 0 ? (2, 5, "Eldrytch Web", PropertyInt.SocietyRankEldweb)
                : (faction & 4) != 0 ? (4, 3, "Radiant Blood", PropertyInt.SocietyRankRadblo)
                : (0, 0, "???", PropertyInt.Undef);
            var rank = ints.GetValueOrDefault(rankProperty) switch
            {
                >= 1 and <= 100 => " ~ Initiate",
                >= 101 and <= 300 => " ~ Adept",
                >= 301 and <= 600 => " ~ Knight",
                >= 601 and <= 1000 => " ~ Lord",
                >= 1001 and <= 1500 => " ~ Master",
                _ => string.Empty
            };
            var tone = (viewerFactionBits & bit) != 0 ? AppraisalTone.ModHigh
                : (viewerFactionBits & others) != 0 ? AppraisalTone.ModLow : AppraisalTone.Normal;
            return new AppraisalStatRow("Society:", name + rank, tone);
        }
    }
}
