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
    /// An attack of the character's that has hurt something: a blow, a shot or a spell.
    /// The server reports a blow that kills only as the kill.
    /// </summary>
    /// <param name="Target">What it hit is called. The server doesn't say which object it is.</param>
    /// <param name="Part">The damage as a part of the target's health, from 0 to 1, or null for a spell.</param>
    /// <param name="Type">The kind of damage, or null for a spell: the server's line has only a word for it, such as "burn".</param>
    /// <param name="Spell">The spell's name, or null for a blow or a shot.</param>
    internal readonly partial record struct HitDealt(string Target, uint Damage, double? Part, DamageType? Type, bool IsCritical, string Spell)
    {
        /// <summary>
        /// Reads one of the server's messages as a hit of the character's. It returns false for a message that isn't one.
        /// </summary>
        public static bool TryRead(ArrivedMessage message, out HitDealt hit)
        {
            hit = default;

            if (message.TryReadEvent(out GameEventAttackerNotification blow))
            {
                hit = new HitDealt(blow.DefenderName, blow.Damage, blow.Percent, blow.DamageType, blow.CriticalHit, null);
                return true;
            }

            // A spell's damage comes only as a line of text.
            if (message.Opcode != (uint)GameMessageOpcode.ServerMessage || !message.TryRead(out GameMessageServerMessage line) || line.Type != ChatMessageType.Magic || line.Text == null)
                return false;

            var match = Bolt().Match(line.Text);

            if (!match.Success)
                match = Drain().Match(line.Text);

            if (!match.Success || !uint.TryParse(match.Groups["damage"].ValueSpan, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var damage))
                return false;

            hit = new HitDealt(match.Groups["who"].Value, damage, null, null, line.Text.Contains("Critical hit!", StringComparison.Ordinal), match.Groups["spell"].Value);
            return true;
        }

        // "Critical hit! You graze Olthoi Ripper for 88 points with Shock Wave IV."
        [GeneratedRegex(@"^(?:[A-Z][A-Za-z ]*! +)*You \w+ (?<who>.+) for (?<damage>[\d,]+) points? with (?<spell>[^.!]+)[.!]", RegexOptions.CultureInvariant)]
        private static partial Regex Bolt();

        // "With Harm Other IV you drain 21 points of health from Drudge Sneaker."
        [GeneratedRegex(@"^With (?<spell>.+) you drain (?<damage>[\d,]+) points? of health from (?<who>.+)\.$", RegexOptions.CultureInvariant)]
        private static partial Regex Drain();
    }
}
