using System;
using System.Numerics;

using ACE.Entity.Enum;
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

        public const int MaxMoveToStateLength = 104;

        public const int PositionReportLength = 56;

        public const int JumpLength = 68;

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
        /// Writes a full MoveToState (0xF61C) with RawMotionState flags, stance, directional commands, and speeds.
        /// retail: CommandInterpreter::SendMovementEvent, MoveToStatePack::Pack, RawMotionState::Pack
        /// </summary>
        public static int WriteMoveToState(
            Span<byte> destination,
            uint sequence,
            HoldKey holdKey,
            MotionStance stance,
            MotionCommand forwardCommand,
            float forwardSpeed,
            MotionCommand sidestepCommand,
            float sidestepSpeed,
            MotionCommand turnCommand,
            float turnSpeed,
            WorldPosition position,
            ObjectSequences sequences,
            bool isGrounded,
            bool isLongJump = false)
        {
            var writer = new MessageWriter(destination);
            writer.WriteUInt32((uint)GameMessageOpcode.GameAction);
            writer.WriteUInt32(sequence);
            writer.WriteUInt32((uint)GameActionType.MoveToState);

            uint flags = 0;
            if (holdKey != HoldKey.None && holdKey != HoldKey.Invalid)
                flags |= 0x001;
            if (stance != MotionStance.Invalid && stance != MotionStance.NonCombat)
                flags |= 0x002;
            var hasForward = forwardCommand != MotionCommand.Invalid && forwardCommand != MotionCommand.Ready;
            if (hasForward)
                flags |= 0x004;
            if (hasForward && MathF.Abs(forwardSpeed - 1f) > 1e-4f)
                flags |= 0x010;
            if (sidestepCommand != MotionCommand.Invalid)
                flags |= 0x020;
            if (sidestepCommand != MotionCommand.Invalid && MathF.Abs(sidestepSpeed - 1f) > 1e-4f)
                flags |= 0x080;
            if (turnCommand != MotionCommand.Invalid)
                flags |= 0x100;
            if (turnCommand != MotionCommand.Invalid && MathF.Abs(turnSpeed - 1f) > 1e-4f)
                flags |= 0x400;

            writer.WriteUInt32(flags);
            if ((flags & 0x001) != 0)
                writer.WriteUInt32((uint)holdKey);
            if ((flags & 0x002) != 0)
                writer.WriteUInt32((uint)stance);
            if ((flags & 0x004) != 0)
                writer.WriteUInt32((uint)forwardCommand);
            if ((flags & 0x010) != 0)
                writer.WriteSingle(forwardSpeed);
            if ((flags & 0x020) != 0)
                writer.WriteUInt32((uint)sidestepCommand);
            if ((flags & 0x080) != 0)
                writer.WriteSingle(sidestepSpeed);
            if ((flags & 0x100) != 0)
                writer.WriteUInt32((uint)turnCommand);
            if ((flags & 0x400) != 0)
                writer.WriteSingle(turnSpeed);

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

            writer.WriteByte((byte)((isGrounded ? 1 : 0) | (isLongJump ? 2 : 0)));
            writer.Align();
            return writer.Length;
        }

        /// <summary>
        /// Writes a Jump (0xF61B) game action packet matching retail JumpPack::Pack.
        /// </summary>
        public static int WriteJump(Span<byte> destination, uint sequence, float extent, Vector3 velocity, WorldPosition position, ObjectSequences sequences)
        {
            var writer = new MessageWriter(destination);
            writer.WriteUInt32((uint)GameMessageOpcode.GameAction);
            writer.WriteUInt32(sequence);
            writer.WriteUInt32((uint)GameActionType.Jump);

            writer.WriteSingle(extent);
            writer.WriteSingle(velocity.X);
            writer.WriteSingle(velocity.Y);
            writer.WriteSingle(velocity.Z);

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
