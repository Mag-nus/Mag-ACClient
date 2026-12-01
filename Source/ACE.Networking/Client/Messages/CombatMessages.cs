using System;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The arguments of the game actions a client fights with.
    /// Send each with <see cref="ClientSession.SendGameAction"/>, under the action named.
    /// <c>CancelAttack</c> has no arguments.
    /// </summary>
    public static class CombatMessages
    {
        /// <summary>
        /// For <c>ChangeCombatMode</c>: into peace, melee, missile or magic.
        /// retail: CM_Combat::Event_ChangeCombatMode
        /// </summary>
        public static byte[] ChangeCombatMode(CombatMode mode)
        {
            return BitConverter.GetBytes((uint)mode);
        }

        /// <summary>
        /// For <c>TargetedMeleeAttack</c>: a blow at a creature.
        /// retail: CM_Combat::Event_TargetedMeleeAttack
        /// </summary>
        /// <param name="power">How far the power bar had filled, from 0 to 1.</param>
        public static byte[] TargetedMeleeAttack(uint targetId, AttackHeight height, float power)
        {
            var arguments = new byte[12];
            var writer = new MessageWriter(arguments);
            writer.WriteUInt32(targetId);
            writer.WriteUInt32((uint)height);
            writer.WriteSingle(power);

            return arguments;
        }

        /// <summary>
        /// For <c>QueryHealth</c>: asks how much of its health a creature has, which the retail client does when one is selected.
        /// retail: CM_Combat::Event_QueryHealth
        /// </summary>
        public static byte[] QueryHealth(uint objectId)
        {
            return BitConverter.GetBytes(objectId);
        }
    }
}
