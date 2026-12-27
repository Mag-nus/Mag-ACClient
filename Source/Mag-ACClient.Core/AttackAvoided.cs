using System;

using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// An attack that did nothing: a blow or a shot that was evaded, or a spell that was resisted.
    /// </summary>
    /// <param name="Other">The other side's name: who evaded or resisted the character's attack, or whose attack the character did.</param>
    /// <param name="IsOwn">Whether it was the character's attack.</param>
    /// <param name="IsSpell">Whether it was a spell, which is resisted, and not a blow or a shot, which is evaded.</param>
    internal readonly record struct AttackAvoided(string Other, bool IsOwn, bool IsSpell)
    {
        // "You resist the spell cast by Drudge Sneaker"
        private const string OwnResistance = "You resist the spell cast by ";

        // "Drudge Sneaker resists your spell"
        private const string OthersResistance = " resists your spell";

        /// <summary>
        /// Reads one of the server's messages as such an attack. It returns false for a message that isn't one.
        /// </summary>
        public static bool TryRead(ArrivedMessage message, out AttackAvoided avoided)
        {
            avoided = default;

            if (message.TryReadEvent(out GameEventEvasionAttackerNotification evaded))
            {
                avoided = new AttackAvoided(evaded.DefenderName, true, false);
                return true;
            }

            if (message.TryReadEvent(out GameEventEvasionDefenderNotification missed))
            {
                avoided = new AttackAvoided(missed.AttackerName, false, false);
                return true;
            }

            if (message.Opcode != (uint)GameMessageOpcode.ServerMessage || !message.TryRead(out GameMessageServerMessage line) || line.Text == null)
                return false;

            if (line.Text.StartsWith(OwnResistance, StringComparison.Ordinal))
                avoided = new AttackAvoided(line.Text.Substring(OwnResistance.Length), false, true);
            else if (line.Text.EndsWith(OthersResistance, StringComparison.Ordinal))
                avoided = new AttackAvoided(line.Text.Substring(0, line.Text.Length - OthersResistance.Length), true, true);
            else
                return false;

            return true;
        }
    }
}
