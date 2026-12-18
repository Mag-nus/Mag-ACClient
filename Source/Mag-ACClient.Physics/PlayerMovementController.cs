using System;
using System.Numerics;

using ACE.Entity.Enum;

namespace Mag_ACClient.Physics
{
    public struct MovementInput
    {
        public int Forward;   // -1 back, 0 none, +1 forward
        public int Strafe;    // -1 left, 0 none, +1 right
        public int Turn;      // -1 left, 0 none, +1 right
        public bool Run;
        public bool JumpHeld;
    }

    public readonly struct MovementSyncEvent
    {
        public bool SendMoveToState { get; init; }
        public bool SendPositionReport { get; init; }
        public bool SendJump { get; init; }
        public float JumpExtent { get; init; }
        public Vector3 JumpLocalVelocity { get; init; }

        // Raw motion state for wire MoveToState (0xF61C): WalkForward + HoldKey.Run, raw speeds 1.0.
        public HoldKey RawHoldKey { get; init; }
        public MotionStance Stance { get; init; }
        public MotionCommand RawForwardCommand { get; init; }
        public MotionCommand RawSidestepCommand { get; init; }
        public MotionCommand RawTurnCommand { get; init; }

        // Interpreted motion state for local MotionController (folded WalkForward/SideStepRight/TurnRight with signed speeds).
        public MotionCommand ForwardCommand { get; init; }
        public float ForwardSpeed { get; init; }
        public MotionCommand SidestepCommand { get; init; }
        public float SidestepSpeed { get; init; }
        public MotionCommand TurnCommand { get; init; }
        public float TurnSpeed { get; init; }
    }

    /// <summary>
    /// Converts player input into physics motion and retail MoveToState (0xF61C) / AutonomousPosition (0xF753) / Jump (0xF61B) send triggers.
    /// </summary>
    public sealed class PlayerMovementController
    {
        public const float PositionReportInterval = 1.0f;

        private MovementInput lastInput;
        private MotionStance lastStance = MotionStance.NonCombat;
        private bool wasJumpHeld;
        private float jumpCharge;
        private double lastSentTime = -10.0;
        private uint lastSentCell;
        private Vector3 lastSentOrigin;
        private Quaternion lastSentOrientation = Quaternion.Identity;
        private Vector3 lastSentContactNormal = Vector3.UnitZ;
        private bool hasSentInitial;
        private float lastRunRate = -1f;

        public MotionStance Stance { get; set; } = MotionStance.NonCombat;
        public uint RunSkill { get; set; } = 200;
        public uint JumpSkill { get; set; } = 200;
        public float BurdenLoad { get; set; }
        public float RunRateDivisor { get; set; } = 1.0f;
        public float JumpHeightDivisor { get; set; } = 1.0f;
        public bool ImmediateHoldRunMoveToState { get; set; }
        public bool LiveRunRateReissue { get; set; }

        public MovementSyncEvent Update(PhysicsBody body, IWorldCollision world, MovementInput input, float dt, double nowSeconds)
        {
            var runRate = MovementRules.GetRunRate(BurdenLoad, RunSkill, body.Scale, RunRateDivisor);
            var (fwdSpeed, strafeSpeed, yawOmega) = MovementRules.ComputeLocalSpeeds(input.Forward, input.Strafe, input.Turn, input.Run, runRate);

            var localVel = new Vector3(strafeSpeed, fwdSpeed, 0f);
            var worldHorizVel = Vector3.Transform(localVel, body.Orientation);
            body.AngularVelocity = new Vector3(0f, 0f, yawOmega);

            var sendJump = false;
            var jumpExtent = 0f;
            var jumpLocalVel = Vector3.Zero;
            if (input.JumpHeld)
                jumpCharge = MathF.Min(jumpCharge + dt, 1f);
            else if (wasJumpHeld)
            {
                if (body.OnWalkable)
                {
                    jumpExtent = Math.Clamp(jumpCharge, 0.001f, 1f);
                    var jumpZ = MovementRules.GetJumpVelocity(BurdenLoad, JumpSkill, jumpExtent, body.Scale, JumpHeightDivisor);
                    body.ApplyJump(jumpZ);
                    jumpLocalVel = new Vector3(strafeSpeed, fwdSpeed, jumpZ);
                    sendJump = true;
                }
                jumpCharge = 0f;
            }
            wasJumpHeld = input.JumpHeld;

            body.Step(dt, world, worldHorizVel);

            // Raw wire commands (MoveToState sends WalkForward + HoldKey.Run, never RunForward).
            var rawHoldKey = input.Run ? HoldKey.Run : HoldKey.None;
            var rawFwd = input.Forward > 0 ? MotionCommand.WalkForward
                : input.Forward < 0 ? MotionCommand.WalkBackwards
                : MotionCommand.Ready;
            var rawSide = input.Strafe < 0 ? MotionCommand.SideStepLeft
                : input.Strafe > 0 ? MotionCommand.SideStepRight
                : MotionCommand.Invalid;
            var rawTurn = input.Turn < 0 ? MotionCommand.TurnLeft
                : input.Turn > 0 ? MotionCommand.TurnRight
                : MotionCommand.Invalid;

            // Interpreted motion state (retail adjust_motion folds left/backwards into right/forward with negative speeds).
            var interpFwd = input.Forward > 0 ? (input.Run ? MotionCommand.RunForward : MotionCommand.WalkForward)
                : input.Forward < 0 ? MotionCommand.WalkForward
                : MotionCommand.Ready;
            var interpFwdSpeed = input.Forward > 0 ? (input.Run ? runRate : 1f)
                : input.Forward < 0 ? PhysicsConstants.BackwardsMultiplier * (input.Run ? runRate : 1f)
                : 1f;
            var interpSide = input.Strafe != 0 ? MotionCommand.SideStepRight : MotionCommand.Invalid;
            var sideMag = input.Run ? MathF.Min(PhysicsConstants.SidestepMultiplier * runRate, PhysicsConstants.SidestepRunClamp) : PhysicsConstants.SidestepMultiplier;
            var interpSideSpeed = input.Strafe < 0 ? -sideMag : sideMag;
            var interpTurn = input.Turn != 0 ? MotionCommand.TurnRight : MotionCommand.Invalid;
            var turnMag = input.Run ? PhysicsConstants.TurnRunMultiplier : 1f;
            var interpTurnSpeed = input.Turn < 0 ? -turnMag : turnMag;

            var moving = input.Forward != 0 || input.Strafe != 0 || input.Turn != 0;
            var directionOrStanceChanged = input.Forward != lastInput.Forward
                || input.Strafe != lastInput.Strafe
                || input.Turn != lastInput.Turn
                || Stance != lastStance;
            var holdRunChanged = ImmediateHoldRunMoveToState && moving && input.Run != lastInput.Run;
            var rateChanged = LiveRunRateReissue && input.Run && input.Forward > 0 && lastRunRate >= 0f && MathF.Abs(runRate - lastRunRate) > 1e-5f;

            lastInput = input;
            lastStance = Stance;
            lastRunRate = runRate;

            var sendMoveToState = !hasSentInitial || directionOrStanceChanged || holdRunChanged || rateChanged;
            if (sendMoveToState)
            {
                if (!hasSentInitial)
                {
                    hasSentInitial = true;
                    lastSentCell = body.CellId;
                    lastSentOrigin = body.Origin;
                    lastSentOrientation = body.Orientation;
                    lastSentContactNormal = body.ContactPlaneNormal;
                }
                // Retail send_movement_event updates only lastSentTime, preserving immediate cell/contact AutonomousPosition triggers.
                lastSentTime = nowSeconds;
            }

            var sendPosition = false;
            var grounded = body.InContact && body.OnWalkable;
            if (grounded)
            {
                var cellChanged = body.CellId != lastSentCell;
                var contactChanged = Vector3.DistanceSquared(body.ContactPlaneNormal, lastSentContactNormal) >= PhysicsConstants.EpsilonSq;
                var movedOrTurned = Vector3.DistanceSquared(body.Origin, lastSentOrigin) >= PhysicsConstants.EpsilonSq
                    || MathF.Abs(Quaternion.Dot(body.Orientation, lastSentOrientation)) < 1f - PhysicsConstants.Epsilon;

                if (cellChanged || contactChanged || (nowSeconds > lastSentTime + PositionReportInterval && movedOrTurned))
                {
                    sendPosition = true;
                    lastSentTime = nowSeconds;
                    lastSentCell = body.CellId;
                    lastSentOrigin = body.Origin;
                    lastSentOrientation = body.Orientation;
                    lastSentContactNormal = body.ContactPlaneNormal;
                }
            }

            return new MovementSyncEvent
            {
                SendMoveToState = sendMoveToState,
                SendPositionReport = sendPosition,
                SendJump = sendJump,
                JumpExtent = jumpExtent,
                JumpLocalVelocity = jumpLocalVel,
                RawHoldKey = rawHoldKey,
                Stance = Stance,
                RawForwardCommand = rawFwd,
                RawSidestepCommand = rawSide,
                RawTurnCommand = rawTurn,
                ForwardCommand = interpFwd,
                ForwardSpeed = interpFwdSpeed,
                SidestepCommand = interpSide,
                SidestepSpeed = interpSideSpeed,
                TurnCommand = interpTurn,
                TurnSpeed = interpTurnSpeed
            };
        }
    }
}
