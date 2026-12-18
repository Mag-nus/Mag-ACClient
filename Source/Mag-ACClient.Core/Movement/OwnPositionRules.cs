using System;

using ACE.Entity;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// The retail client's rules for a position update about its own character.
    /// For any other object the update says where the object is.
    /// For its own, the client is the one that knows, and the server's word counts only when it forces a position or teleports the character.
    /// retail: SmartBox::HandleReceivedPosition, CPhysicsObj::newer_event
    /// </summary>
    internal static class OwnPositionRules
    {
        /// <summary>
        /// Takes an update for the character's current creation, and changes the character's place and sequences as the retail client does.
        /// </summary>
        public static OwnPositionChange Apply(ref WorldPosition position, ref ObjectSequences sequences, in GameMessageUpdatePosition update)
        {
            // A newer force-position number is taken even if nothing more comes of the update.
            var forced = ObjectSequences.IsNewer(sequences.ForcePosition, update.ForcePositionSequence);
            if (forced)
                sequences = sequences with { ForcePosition = update.ForcePositionSequence };

            var teleportIsOlder = ObjectSequences.IsNewer(update.TeleportSequence, sequences.Teleport);

            // A forced position puts the character there, facing as it was, and leaves the teleport number alone.
            // retail: SmartBox::BlipPlayer
            if (forced && !teleportIsOlder)
            {
                position = new WorldPosition(update.Position.Cell, update.Position.Frame.Origin, position.Frame.Orientation);
                sequences = sequences with { Position = update.PositionSequence };
                return OwnPositionChange.Forced;
            }

            if (!ObjectSequences.IsNewer(sequences.Position, update.PositionSequence) || teleportIsOlder)
                return OwnPositionChange.None;

            sequences = sequences with { Position = update.PositionSequence };

            if (!ObjectSequences.IsNewer(sequences.Teleport, update.TeleportSequence))
                return OwnPositionChange.None;

            // retail: SmartBox::TeleportPlayer
            position = update.Position;
            sequences = sequences with { Teleport = update.TeleportSequence };
            return OwnPositionChange.Teleported;
        }
    }
}
