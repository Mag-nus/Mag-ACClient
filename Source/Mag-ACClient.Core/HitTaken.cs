using System;
using System.Globalization;
using System.Text.RegularExpressions;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// An attack that has hurt the character: a blow, a shot or a spell.
    /// </summary>
    /// <param name="Attacker">What the attacker is called.</param>
    /// <param name="Type">The kind of damage, or null for a spell: the server's line has only a word for it, such as "burns".</param>
    /// <param name="Location">Where on the body, or null for a spell.</param>
    /// <param name="Spell">The spell's name, or null for a blow or a shot.</param>
    internal readonly partial record struct HitTaken(string Attacker, uint Damage, DamageType? Type, DamageLocation? Location, bool IsCritical, string Spell)
    {
        /// <summary>
        /// Reads one of the server's messages as a hit on the character. It returns false for a message that isn't one.
        /// </summary>
        public static bool TryRead(ArrivedMessage message, out HitTaken hit)
        {
            hit = default;

            if (message.TryReadEvent(out GameEventDefenderNotification blow))
            {
                hit = new HitTaken(blow.AttackerName, blow.Damage, blow.DamageType, blow.Location, blow.CriticalHit, null);
                return true;
            }

            // A spell's damage comes only as a line of text.
            if (message.Opcode != (uint)GameMessageOpcode.ServerMessage || !message.TryRead(out GameMessageServerMessage line) || line.Type != ChatMessageType.Magic || line.Text == null)
                return false;

            var match = Bolt().Match(line.Text);

            if (!match.Success)
                match = Drain().Match(line.Text);

            if (!match.Success)
                match = Loss().Match(line.Text);

            if (!match.Success || !uint.TryParse(match.Groups["damage"].ValueSpan, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var damage))
                return false;

            hit = new HitTaken(match.Groups["who"].Value, damage, null, null, line.Text.Contains("Critical hit!", StringComparison.Ordinal), match.Groups["spell"].Value);
            return true;
        }

        /// <summary>
        /// Whether one of the server's messages tells of an attack on the character, whether or not that hurt it.
        /// </summary>
        public static bool IsAttack(ArrivedMessage message)
        {
            return TryRead(message, out _) || (AttackAvoided.TryRead(message, out var avoided) && !avoided.IsOwn);
        }

        // "Critical hit! Tusker Guard sears you for 44 points with Flame Bolt VI."
        [GeneratedRegex(@"^(?:[A-Z][A-Za-z ]*! +)*(?<who>.+) \w+ you for (?<damage>[\d,]+) points? with (?<spell>[^.!]+)[.!]", RegexOptions.CultureInvariant)]
        private static partial Regex Bolt();

        // "Tusker Guard casts Harm Other IV and drains 21 points of your health."
        [GeneratedRegex(@"^(?<who>.+?) casts (?<spell>.+) and drains (?<damage>[\d,]+) points? of your health[.!]", RegexOptions.CultureInvariant)]
        private static partial Regex Drain();

        // "You lose 40 points of health due to Apozim casting Drain Health Other III on you", which may begin with "Magical energies lose" instead.
        [GeneratedRegex(@"^(?:You|Magical energies) lose (?<damage>[\d,]+) points? of health due to (?<who>.+) casting (?<spell>.+) on you", RegexOptions.CultureInvariant)]
        private static partial Regex Loss();
    }
}
