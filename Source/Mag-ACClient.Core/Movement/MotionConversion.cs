using System;
using System.Collections.Generic;

using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Networking.Common.Messages.Structures;
using ACE.Physics.Common;

using SentInterpretedState = ACE.Networking.Common.Messages.Structures.InterpretedMotionState;
using SentRawState = ACE.Networking.Common.Messages.Structures.RawMotionState;

namespace Mag_ACClient.Core.Movement
{
    /// <summary>
    /// Turns the movements of the network messages into those of the physics, and back.
    /// A message leaves out what is as it is for an object that stands still, and the physics has every value.
    /// </summary>
    internal static class MotionConversion
    {
        /// <summary>
        /// Has an object do what the server says it does.
        /// retail: MovementManager::unpack_movement
        /// </summary>
        /// <param name="sticks">Whether it is drawn up to the object it strikes at.</param>
        public static void Apply(PhysicsObj body, in MovementData movement, bool sticks = true)
        {
            var style = (uint)movement.CurrentStyle;

            switch (movement.Type)
            {
                case MovementType.Invalid:
                    body.ApplyInterpretedMovement(style, ToPhysics(movement.State), sticks ? movement.StickyObjectId ?? 0 : 0, movement.StandingLongJump);
                    break;

                case MovementType.MoveToObject:
                    body.ApplyMoveToObject(style, movement.TargetId, TargetOf(movement), ParametersOf(movement), movement.RunRate);
                    break;

                case MovementType.MoveToPosition:
                    body.ApplyMoveToPosition(style, TargetOf(movement), ParametersOf(movement), movement.RunRate);
                    break;

                case MovementType.TurnToObject:
                    body.ApplyTurnToObject(style, movement.TargetId, movement.TargetHeading, ParametersOf(movement));
                    break;

                case MovementType.TurnToHeading:
                    body.ApplyTurnToHeading(style, ParametersOf(movement));
                    break;
            }
        }

        /// <summary>
        /// What the server is told the character does: only what differs from standing still, out of combat.
        /// retail: RawMotionState::Pack
        /// </summary>
        public static SentRawState ToMessage(ACE.Physics.Common.RawMotionState state)
        {
            MotionItem[] commands = null;

            if (state.Actions.Count > 0)
            {
                commands = new MotionItem[state.Actions.Count];

                for (var i = 0; i < commands.Length; i++)
                {
                    var action = state.Actions[i];
                    commands[i] = new MotionItem((MotionCommand)action.Action, (ushort)(action.Stamp & 0x7FFF), action.Autonomous, action.Speed);
                }
            }

            return new SentRawState
            {
                CurrentHoldKey = state.CurrentHoldKey != HoldKey.None ? state.CurrentHoldKey : null,
                CurrentStyle = state.CurrentStyle != (uint)MotionCommand.NonCombat ? (MotionStance)state.CurrentStyle : null,
                ForwardCommand = state.ForwardCommand != (uint)MotionCommand.Ready ? (MotionCommand)state.ForwardCommand : null,
                ForwardHoldKey = UnlessInvalid(state.ForwardHoldKey),
                ForwardSpeed = UnlessNormal(state.ForwardSpeed),
                SidestepCommand = state.SideStepCommand != 0 ? (MotionCommand)state.SideStepCommand : null,
                SidestepHoldKey = UnlessInvalid(state.SideStepHoldKey),
                SidestepSpeed = UnlessNormal(state.SideStepSpeed),
                TurnCommand = state.TurnCommand != 0 ? (MotionCommand)state.TurnCommand : null,
                TurnHoldKey = UnlessInvalid(state.TurnHoldKey),
                TurnSpeed = UnlessNormal(state.TurnSpeed),
                Commands = commands ?? (IReadOnlyList<MotionItem>)Array.Empty<MotionItem>(),
            };
        }

        private static HoldKey? UnlessInvalid(HoldKey key)
        {
            return key != HoldKey.Invalid ? key : null;
        }

        private static float? UnlessNormal(float speed)
        {
            return speed != 1.0f ? speed : null;
        }

        /// <summary>
        /// retail: InterpretedMotionState::UnPack, which starts from an object that stands still.
        /// </summary>
        private static ACE.Physics.Common.InterpretedMotionState ToPhysics(in SentInterpretedState sent)
        {
            var state = new ACE.Physics.Common.InterpretedMotionState();

            if (sent.CurrentStyle is MotionStance style)
                state.CurrentStyle = (uint)style;

            if (sent.ForwardCommand is MotionCommand forward)
                state.ForwardCommand = (uint)forward;

            if (sent.SidestepCommand is MotionCommand sidestep)
                state.SideStepCommand = (uint)sidestep;

            if (sent.TurnCommand is MotionCommand turn)
                state.TurnCommand = (uint)turn;

            state.ForwardSpeed = sent.ForwardSpeed ?? 1.0f;
            state.SideStepSpeed = sent.SidestepSpeed ?? 1.0f;
            state.TurnSpeed = sent.TurnSpeed ?? 1.0f;

            if (sent.Commands != null)
            {
                foreach (var item in sent.Commands)
                    state.AddAction((uint)item.Command, item.Speed, item.Sequence, item.IsAutonomous);
            }

            return state;
        }

        private static WorldPosition TargetOf(in MovementData movement)
        {
            return new WorldPosition(movement.TargetCell, movement.TargetOrigin, WorldFrame.Identity.Orientation);
        }

        /// <summary>
        /// retail: MovementParameters::UnPackNet
        /// </summary>
        private static MovementParameters ParametersOf(in MovementData movement)
        {
            var parameters = new MovementParameters
            {
                Flags = movement.Parameters,
                Speed = movement.Speed,
                DesiredHeading = movement.DesiredHeading,
            };

            if (movement.Type is MovementType.MoveToObject or MovementType.MoveToPosition)
            {
                parameters.DistanceToObject = movement.DistanceToObject;
                parameters.MinDistance = movement.MinDistance;
                parameters.FailDistance = movement.FailDistance;
                parameters.WalkRunThreshold = movement.WalkRunThreshold;
            }

            return parameters;
        }
    }
}
