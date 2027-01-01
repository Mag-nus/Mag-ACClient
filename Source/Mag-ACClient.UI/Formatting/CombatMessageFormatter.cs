using System;
using System.Collections.Generic;
using System.Text;

using ACE.Entity.Enum;
using Mag_ACClient.Assets;

namespace Mag_ACClient.UI
{
    /// <summary>
    /// Retail End-of-Retail combat notification and Vitae panel text formatting.
    /// </summary>
    public static class CombatMessageFormatter
    {
        private const int NotificationDamageTypeBuffer = 0x40;
        private static uint StringTableId => DatIds.UiStrings;

        private static readonly (DamageType Mask, string Name)[] DamageTypeNames =
        {
            (DamageType.Slash, "Slashing"),
            (DamageType.Pierce, "Piercing"),
            (DamageType.Bludgeon, "Bludgeoning"),
            (DamageType.Cold, "Cold"),
            (DamageType.Fire, "Fire"),
            (DamageType.Acid, "Acid"),
            (DamageType.Electric, "Electrical"),
            (DamageType.Nether, "Nether"),
            (DamageType.Base, "Prismatic")
        };

        public static string FormatAttackerNotification(
            string defenderName,
            DamageType damageType,
            double percent,
            uint damage,
            bool criticalHit,
            AttackConditions conditions)
        {
            var (verb, _) = GetHitVerbs(damageType, percent);
            var sb = new StringBuilder();
            if (criticalHit)
                sb.Append("Critical hit!  ");
            if ((conditions & AttackConditions.Overpower) != 0)
                sb.Append("Overpower! ");
            if ((conditions & AttackConditions.SneakAttack) != 0)
                sb.Append("Sneak Attack! ");
            if ((conditions & AttackConditions.Recklessness) != 0)
                sb.Append("Recklessness! ");

            var typeWord = GetNotificationDamageWord(damageType);
            sb.Append($"You {verb} {defenderName} for {damage} point{(damage == 1 ? string.Empty : "s")} of {typeWord}damage!");
            if ((conditions & AttackConditions.CriticalProtectionAugmentation) != 0)
                sb.Append(" Your target's Critical Protection augmentation allows them to avoid your critical hit!");
            return sb.ToString();
        }

        public static string FormatDefenderNotification(
            string attackerName,
            DamageType damageType,
            double percent,
            uint damage,
            uint bodyPart,
            bool criticalHit,
            AttackConditions conditions)
        {
            var (_, verbs) = GetHitVerbs(damageType, percent);
            var sb = new StringBuilder();
            if (criticalHit)
                sb.Append("Critical hit! ");
            if ((conditions & AttackConditions.Overpower) != 0)
                sb.Append("Overpower! ");
            if ((conditions & AttackConditions.SneakAttack) != 0)
                sb.Append("Sneak Attack! ");
            if ((conditions & AttackConditions.Recklessness) != 0)
                sb.Append("Reckless! ");

            var typeWord = GetNotificationDamageWord(damageType);
            var part = FormatBodyPart(bodyPart);
            var target = string.IsNullOrEmpty(part) ? " you" : $" your {part}";
            sb.Append($"{attackerName} {verbs}{target} for {damage} point{(damage == 1 ? string.Empty : "s")} of {typeWord}damage!");
            if ((conditions & AttackConditions.CriticalProtectionAugmentation) != 0)
                sb.Append(" Your Critical Protection augmentation allows you to avoid a critical hit!");
            return sb.ToString();
        }

        public static string FormatEvasionAttacker(string defenderName) => $"{defenderName} evaded your attack.";

        public static string FormatEvasionDefender(string attackerName) => $"You evaded {attackerName}!";

        public static (string SelfVerb, string EnemyVerb) GetHitVerbs(DamageType damageType, double percent)
        {
            if (percent < 0.0)
                return ("", "");

            var bucket = percent <= 0.10 ? 0 : percent <= 0.25 ? 1 : percent <= 0.50 ? 2 : 3;
            return damageType switch
            {
                DamageType.Slash => bucket switch
                {
                    0 => ("scratch", "scratches"),
                    1 => ("cut", "cuts"),
                    2 => ("slash", "slashes"),
                    _ => ("mangle", "mangles")
                },
                DamageType.Pierce => bucket switch
                {
                    0 => ("nick", "nicks"),
                    1 => ("stab", "stabs"),
                    2 => ("impale", "impales"),
                    _ => ("gore", "gores")
                },
                DamageType.Bludgeon => bucket switch
                {
                    0 => ("graze", "grazes"),
                    1 => ("bash", "bashes"),
                    2 => ("smash", "smashes"),
                    _ => ("crush", "crushes")
                },
                DamageType.Cold => bucket switch
                {
                    0 => ("numb", "numbs"),
                    1 => ("chill", "chills"),
                    2 => ("frost", "frosts"),
                    _ => ("freeze", "freezes")
                },
                DamageType.Fire => bucket switch
                {
                    0 => ("singe", "singes"),
                    1 => ("scorch", "scorches"),
                    2 => ("burn", "burns"),
                    _ => ("incinerate", "incinerates")
                },
                DamageType.Acid => bucket switch
                {
                    0 => ("blister", "blisters"),
                    1 => ("sear", "sears"),
                    2 => ("corrode", "corrodes"),
                    _ => ("dissolve", "dissolves")
                },
                DamageType.Electric => bucket switch
                {
                    0 => ("spark", "sparks"),
                    1 => ("shock", "shocks"),
                    2 => ("jolt", "jolts"),
                    _ => ("blast", "blasts")
                },
                DamageType.Health => bucket switch
                {
                    0 => ("drain", "drains"),
                    1 => ("exhaust", "exhausts"),
                    2 => ("siphon", "siphons"),
                    _ => ("deplete", "depletes")
                },
                DamageType.Nether => bucket switch
                {
                    0 => ("scar", "scars"),
                    1 => ("twist", "twists"),
                    2 => ("wither", "withers"),
                    _ => ("eradicate", "eradicates")
                },
                _ => ("hit", "hits")
            };
        }

        public static string GetNotificationDamageWord(DamageType damageType)
        {
            var parts = new List<string>(4);
            foreach (var (mask, name) in DamageTypeNames)
                if ((damageType & mask) != 0)
                    parts.Add(name);

            if (parts.Count == 0)
                return string.Empty;

            var joined = string.Join("/", parts);
            if (joined.Length + 1 > NotificationDamageTypeBuffer)
                return string.Empty;

            return joined.ToLowerInvariant() + " ";
        }

        public static string FormatBodyPart(uint bodyPart)
        {
            var raw = bodyPart switch
            {
                0xFFFFFFFFu => "UNDEFINED",
                0u => "HEAD",
                1u => "CHEST",
                2u => "ABDOMEN",
                3u => "UPPER_ARM",
                4u => "LOWER_ARM",
                5u => "HAND",
                6u => "UPPER_LEG",
                7u => "LOWER_LEG",
                8u => "FOOT",
                9u => "HORN",
                10u => "FRONT_LEG",
                12u => "FRONT_FOOT",
                13u => "REAR_LEG",
                15u => "REAR_FOOT",
                16u => "TORSO",
                17u => "TAIL",
                18u => "ARM",
                19u => "LEG",
                20u => "CLAW",
                21u => "WINGS",
                22u => "BREATH",
                23u => "TENTACLE",
                24u => "UPPER_TENTACLE",
                25u => "LOWER_TENTACLE",
                26u => "CLOAK",
                27u => "NUM",
                _ => "Unknown"
            };
            return raw.ToLowerInvariant().Replace('_', ' ');
        }

        /// <summary>
        /// Computes retail Vitae penalty percent (0..40) and remaining XP to burn 1% off, then formats VitaePanel text.
        /// retail: VitaePanel::Update, vitae_cp_pool_threshold
        /// </summary>
        public static (int PenaltyPercent, long ExperienceNeeded, string Text) FormatVitaePanel(
            float vitaeMultiplier,
            int deathLevel,
            int characterLevel,
            long vitaeCpPool)
        {
            var clamped = Math.Clamp(vitaeMultiplier, 0f, 1f);
            // retail: rounded half up, in doubles
            var penaltyPct = Math.Max(0, 100 - (int)(clamped * 100.0 + 0.5));
            if (penaltyPct < 1)
                return (0, 0, UiElement.ResolveStringTableText(StringTableId, 0x0142DDEC, "Your Vitae, or life force, is at full strength."));

            var level = (uint)Math.Max(1, deathLevel > 0 ? deathLevel : characterLevel);
            var threshold = (long)((Math.Pow(level, 2.5) * 2.5 + 20.0) * Math.Pow(clamped, 5.0) + 0.5);
            var needed = threshold - vitaeCpPool;
            var neededText = needed.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
            // retail: gmVitaeUI, ID_Vitae_Text_Vitae, _Skills and _Experience
            var text = UiElement.FormatStringTableText(StringTableId, 0x045D7665, $"Due to your recent death, you have temporarily lost {penaltyPct}% of your Vitae, or life force.\n\n", ("PERCENT", penaltyPct)) +
                UiElement.FormatStringTableText(StringTableId, 0x05A64473, $"This means that your health, stamina, mana, and skills are temporarily reduced by {penaltyPct}%. A reduction of less than 15% will not hinder you much, but beware losing much more than that.\n\n", ("PERCENT", penaltyPct)) +
                UiElement.FormatStringTableText(StringTableId, 0x0DCD8C35, $"You will regain 1% of your Vitae once you earn {neededText} more experience.", ("EXPERIENCE", needed));
            return (penaltyPct, needed, text);
        }
    }
}
