using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.Entity.Enum;

namespace ACE.Networking.Client.Messages
{
    /// <summary>
    /// What an object is doing: its stance, and either its motion as a whole or a move or turn toward something.
    /// It comes in an object's creation and in each motion update.
    /// retail: MovementManager::unpack_movement
    /// </summary>
    public sealed class MotionData
    {
        // Commands are sent as their low 16 bits, which the retail client looks up in a table of them all.
        private static readonly Dictionary<ushort, MotionCommand> commands = BuildCommands();

        private MotionData()
        {
        }

        /// <summary>
        /// Which kind this is.
        /// The usual one is 0, the object's motion as a whole.
        /// The others are a move to an object or a place, and a turn to an object or a heading.
        /// </summary>
        public MovementType Type { get; private set; }

        /// <summary>
        /// The stance the object is left in.
        /// For its motion as a whole that is the stance the state names, or the peaceful one if it names none; the stance sent ahead of the state,
        /// which retail servers always make the same, is passed over.
        /// retail: MovementManager::unpack_movement, CMotionInterp::move_to_interpreted_state
        /// </summary>
        public MotionStance Stance { get; private set; }

        /// <summary>
        /// The object this one is stuck to, and moves with, or 0.
        /// </summary>
        public uint StickyObjectId { get; private set; }

        public bool IsStandingLongJump { get; private set; }

        /// <summary>
        /// What the object is doing going forward: standing ready, walking, running and so on.
        /// </summary>
        public MotionCommand ForwardCommand { get; private set; } = MotionCommand.Ready;

        public float ForwardSpeed { get; private set; } = 1f;

        public MotionCommand SidestepCommand { get; private set; }

        public float SidestepSpeed { get; private set; } = 1f;

        public MotionCommand TurnCommand { get; private set; }

        public float TurnSpeed { get; private set; } = 1f;

        public IReadOnlyList<MotionAction> Actions { get; private set; } = Array.Empty<MotionAction>();

        /// <summary>
        /// The object moved or turned toward, for those two kinds.
        /// </summary>
        public uint TargetId { get; private set; }

        /// <summary>
        /// The place moved toward: for a move to an object, where the object was.
        /// </summary>
        public uint TargetCell { get; private set; }

        public Vector3 TargetOrigin { get; private set; }

        /// <summary>
        /// How the move or turn is to be made, as the retail client's movement parameter bits.
        /// </summary>
        public uint ParameterFlags { get; private set; }

        public float DistanceToObject { get; private set; }

        public float MinDistance { get; private set; }

        public float FailDistance { get; private set; }

        public float Speed { get; private set; }

        public float WalkRunThreshold { get; private set; }

        public float DesiredHeading { get; private set; }

        public float RunRate { get; private set; }

        /// <summary>
        /// Reads the movement data of an object's creation, which <see cref="PhysicsDescription.Movement"/> holds.
        /// </summary>
        public static bool TryParse(ReadOnlySpan<byte> movement, out MotionData motion)
        {
            return TryParse(movement, out motion, out _);
        }

        /// <param name="length">How much was read.</param>
        internal static bool TryParse(ReadOnlySpan<byte> movement, out MotionData motion, out int length)
        {
            var reader = new MessageReader(movement);
            motion = Read(ref reader);
            length = reader.Position;

            if (reader.Failed)
                motion = null;

            return !reader.Failed;
        }

        /// <summary>
        /// The reader must be at a multiple of 4 bytes into its message.
        /// </summary>
        internal static MotionData Read(ref MessageReader reader)
        {
            // The kind in the low byte, and two flags above it.
            var packed = reader.ReadUInt16();
            var stance = reader.ReadUInt16();

            var motion = new MotionData
            {
                Type = (MovementType)(packed & 0xFF),
                IsStandingLongJump = (packed & 0x200) != 0,
                Stance = stance == 0 ? MotionStance.Invalid : (MotionStance)(0x80000000 | stance),
            };

            switch (motion.Type)
            {
                case MovementType.Invalid:
                    motion.ReadState(ref reader);
                    if ((packed & 0x100) != 0)
                        motion.StickyObjectId = reader.ReadUInt32();

                    break;

                case MovementType.MoveToObject:
                    motion.TargetId = reader.ReadUInt32();
                    motion.ReadOrigin(ref reader);
                    motion.ReadMoveParameters(ref reader);
                    motion.RunRate = reader.ReadSingle();
                    break;

                case MovementType.MoveToPosition:
                    motion.ReadOrigin(ref reader);
                    motion.ReadMoveParameters(ref reader);
                    motion.RunRate = reader.ReadSingle();
                    break;

                case MovementType.TurnToObject:
                    motion.TargetId = reader.ReadUInt32();

                    // The heading to turn to if the object isn't known, which the parameters then repeat.
                    reader.Skip(4);
                    motion.ReadTurnParameters(ref reader);
                    break;

                case MovementType.TurnToHeading:
                    motion.ReadTurnParameters(ref reader);
                    break;

                default:
                    reader.Fail();
                    break;
            }

            return motion;
        }

        /// <summary>
        /// The commands come first and then their speeds, each only if its bit is set, and then the actions.
        /// retail: InterpretedMotionState::UnPack
        /// </summary>
        private void ReadState(ref MessageReader reader)
        {
            var flags = reader.ReadUInt32();

            // retail: an InterpretedMotionState starts out in the peaceful stance
            Stance = MotionStance.NonCombat;

            if ((flags & 0x01) != 0)
            {
                var stance = reader.ReadUInt16();
                Stance = stance == 0 ? MotionStance.Invalid : (MotionStance)(0x80000000 | stance);
            }

            if ((flags & 0x02) != 0)
                ForwardCommand = ToCommand(reader.ReadUInt16());

            if ((flags & 0x08) != 0)
                SidestepCommand = ToCommand(reader.ReadUInt16());

            if ((flags & 0x20) != 0)
                TurnCommand = ToCommand(reader.ReadUInt16());

            if ((flags & 0x04) != 0)
                ForwardSpeed = reader.ReadSingle();

            if ((flags & 0x10) != 0)
                SidestepSpeed = reader.ReadSingle();

            if ((flags & 0x40) != 0)
                TurnSpeed = reader.ReadSingle();

            var count = (int)((flags >> 7) & 0x1F);
            if (count > 0)
            {
                var actions = new MotionAction[count];
                for (var i = 0; i < count; i++)
                {
                    var command = ToCommand(reader.ReadUInt16());
                    var stamp = reader.ReadUInt16();
                    actions[i] = new MotionAction(command, (ushort)(stamp & 0x7FFF), (stamp & 0x8000) != 0, reader.ReadSingle());
                }

                Actions = actions;
            }

            reader.Align();
        }

        /// <summary>
        /// retail: Position::UnPackOrigin
        /// </summary>
        private void ReadOrigin(ref MessageReader reader)
        {
            TargetCell = reader.ReadUInt32();
            TargetOrigin = reader.ReadVector3();
        }

        /// <summary>
        /// retail: MovementParameters::UnPackNet, for a move
        /// </summary>
        private void ReadMoveParameters(ref MessageReader reader)
        {
            ParameterFlags = reader.ReadUInt32();
            DistanceToObject = reader.ReadSingle();
            MinDistance = reader.ReadSingle();
            FailDistance = reader.ReadSingle();
            Speed = reader.ReadSingle();
            WalkRunThreshold = reader.ReadSingle();
            DesiredHeading = reader.ReadSingle();
        }

        /// <summary>
        /// retail: MovementParameters::UnPackNet, for a turn
        /// </summary>
        private void ReadTurnParameters(ref MessageReader reader)
        {
            ParameterFlags = reader.ReadUInt32();
            Speed = reader.ReadSingle();
            DesiredHeading = reader.ReadSingle();
        }

        private static MotionCommand ToCommand(ushort sent)
        {
            return commands.TryGetValue(sent, out var command) ? command : (MotionCommand)sent;
        }

        private static Dictionary<ushort, MotionCommand> BuildCommands()
        {
            var table = new Dictionary<ushort, MotionCommand>();
            foreach (var command in Enum.GetValues<MotionCommand>())
                table.TryAdd((ushort)command, command);

            return table;
        }
    }
}
