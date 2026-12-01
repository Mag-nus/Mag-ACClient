using System;

using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameMessages;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// The messages a client sends about its own character's movement.
    /// Each method writes one whole message and returns its length.
    /// </summary>
    internal static class MovementMessages
    {
        /// <summary>
        /// Room for a movement state with no commands in it.
        /// </summary>
        public const int MoveToStateLength = 60;

        public const int PositionReportLength = 56;

        /// <summary>
        /// Reports the movement state and position of a character that is standing still and doing nothing.
        /// The retail client sends one as soon as its character's object has been created, with the position and sequences from that message.
        /// The state is the client's own: which keys are held and which stance is set.
        /// Only what differs from standing still is sent, so here it is its flags alone, all zero.
        /// retail: CommandInterpreter::SendMovementEvent, MoveToStatePack::Pack, RawMotionState::Pack
        /// </summary>
        /// <param name="sequence">The action's number in this world session.</param>
        /// <param name="isGrounded">
        /// Whether the character is standing on something.
        /// On entering the world the retail client says it isn't.
        /// </param>
        public static int WriteStandingStill(Span<byte> destination, uint sequence, WorldPosition position, ObjectSequences sequences, bool isGrounded)
        {
            var writer = new MessageWriter(destination);
            writer.WriteUInt32((uint)GameMessageOpcode.GameAction);
            writer.WriteUInt32(sequence);
            writer.WriteUInt32((uint)GameActionType.MoveToState);

            // The raw motion state.
            writer.WriteUInt32(0);

            writer.WriteUInt32(position.Cell);
            writer.WriteSingle(position.Origin.X);
            writer.WriteSingle(position.Origin.Y);
            writer.WriteSingle(position.Origin.Z);
            writer.WriteSingle(position.Orientation.W);
            writer.WriteSingle(position.Orientation.X);
            writer.WriteSingle(position.Orientation.Y);
            writer.WriteSingle(position.Orientation.Z);

            // The sequences tell the server which of its own changes the client had seen when it sent this.
            writer.WriteUInt16(sequences.Instance);
            writer.WriteUInt16(sequences.ServerControlledMove);
            writer.WriteUInt16(sequences.Teleport);
            writer.WriteUInt16(sequences.ForcePosition);

            // Bit 0 is contact with the ground, and bit 1 a standing long jump.
            writer.WriteByte((byte)(isGrounded ? 1 : 0));
            writer.Align();

            return writer.Length;
        }

        /// <summary>
        /// Reports where the character is.
        /// The retail client sends one whenever its character, standing or walking on the ground, isn't where it last said it was.
        /// The first follows the movement state, once the client's physics has found ground under the character.
        /// A character that stands still sends no more.
        /// retail: CommandInterpreter::ShouldSendPositionEvent, CommandInterpreter::SendPositionEvent, AutonomousPositionPack::Pack
        /// </summary>
        /// <param name="sequence">The action's number in this world session.</param>
        /// <param name="isGrounded">Whether the character is standing on something, which it always is when the retail client sends this.</param>
        public static int WritePositionReport(Span<byte> destination, uint sequence, WorldPosition position, ObjectSequences sequences, bool isGrounded)
        {
            var writer = new MessageWriter(destination);
            writer.WriteUInt32((uint)GameMessageOpcode.GameAction);
            writer.WriteUInt32(sequence);
            writer.WriteUInt32((uint)GameActionType.AutonomousPosition);

            writer.WriteUInt32(position.Cell);
            writer.WriteSingle(position.Origin.X);
            writer.WriteSingle(position.Origin.Y);
            writer.WriteSingle(position.Origin.Z);
            writer.WriteSingle(position.Orientation.W);
            writer.WriteSingle(position.Orientation.X);
            writer.WriteSingle(position.Orientation.Y);
            writer.WriteSingle(position.Orientation.Z);

            writer.WriteUInt16(sequences.Instance);
            writer.WriteUInt16(sequences.ServerControlledMove);
            writer.WriteUInt16(sequences.Teleport);
            writer.WriteUInt16(sequences.ForcePosition);

            writer.WriteByte((byte)(isGrounded ? 1 : 0));
            writer.Align();

            return writer.Length;
        }
    }
}
