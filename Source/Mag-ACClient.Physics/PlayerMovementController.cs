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
        public bool CancelJump;
        public float MouseTurnSpeed; // Signed turn speed from right/middle drag (rad/s multiplier, 0 = none)
    }

    /// <summary>
    /// Raw keyboard and mouse input snapshot forwarded from <c>TerrainViewer</c> to an external <c>CommandInterpreter</c> host.
    /// </summary>
    public struct HostPlayerInput
    {
        public bool HasKeyboardFocus;
        public bool WalkForward;
        public bool WalkBackwards;
        public bool TurnLeft;
        public bool TurnRight;
        public bool SideStepLeft;
        public bool SideStepRight;
        public bool HoldRun;
        public bool HoldSidestep;
        public bool ToggleAutoRunPressed;
        public bool JumpHeld;
        public bool CancelJumpPressed;
        public bool MouseLookActive;
        public bool MouseLeftDown;
        public float MouseTurnSpeed;
    }

    public readonly struct MovementSyncEvent
    {
        public bool SendMoveToState { get; init; }
        public bool SendPositionReport { get; init; }
        public bool SendJump { get; init; }
        public bool IsLongJump { get; init; }
        public float JumpExtent { get; init; }
        public Vector3 JumpLocalVelocity { get; init; }
        public uint JumpCellId { get; init; }
        public Vector3 JumpOrigin { get; init; }
        public Quaternion JumpOrientation { get; init; }

        // Raw motion state for wire MoveToState (0xF61C): WalkForward + HoldKey.Run, raw speeds 1.0 (or mouse turn rate).
        public HoldKey RawHoldKey { get; init; }
        public MotionStance Stance { get; init; }
        public MotionCommand RawForwardCommand { get; init; }
        public MotionCommand RawSidestepCommand { get; init; }
        public MotionCommand RawTurnCommand { get; init; }
        public float RawTurnSpeed { get; init; }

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
        private bool wasLongJump;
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
        public int CurrentStamina { get; set; } = 100;
        public float BurdenLoad { get; set; }
        public float RunRateDivisor { get; set; } = 1.0f;
        public float JumpHeightDivisor { get; set; } = 1.0f;
        public bool ImmediateHoldRunMoveToState { get; set; } = true;
        public bool LiveRunRateReissue { get; set; }

        /// <summary>
        /// Resets movement state after a teleport (clears jump charge, input history, and sync baseline).
        /// </summary>
        public void Reset(PhysicsBody body)
        {
            lastInput = default;
            wasJumpHeld = false;
            wasLongJump = false;
            jumpCharge = 0f;
            hasSentInitial = false;
            lastSentTime = -10.0;
            lastRunRate = -1f;
            if (body != null)
                SyncPosition(body);
        }

        /// <summary>
        /// Updates the last-sent position baseline after a server ForcePosition correction without re-emitting stale packets.
        /// </summary>
        public void SyncPosition(PhysicsBody body)
        {
            if (body == null)
                return;

            lastSentCell = body.CellId;
            lastSentOrigin = body.Origin;
            lastSentOrientation = body.Orientation;
            lastSentContactNormal = body.ContactPlaneNormal;
        }

        public MovementSyncEvent Update(PhysicsBody body, IWorldCollision world, MovementInput input, float dt, double nowSeconds)
        {
            if (input.CancelJump)
            {
                jumpCharge = 0f;
                wasJumpHeld = false;
                input.JumpHeld = false;
            }

            var groundedBefore = body.InContact && body.OnWalkable;
            var canJump = groundedBefore && BurdenLoad < 2.0f;
            var isLongJump = input.JumpHeld && canJump && input.Forward == 0 && input.Strafe == 0 && input.Turn == 0;

            var effectiveFwd = isLongJump ? 0 : input.Forward;
            var effectiveStrafe = isLongJump ? 0 : input.Strafe;
            var effectiveTurn = input.Turn;
            if (effectiveTurn == 0 && MathF.Abs(input.MouseTurnSpeed) >= 0.02f)
                effectiveTurn = input.MouseTurnSpeed > 0f ? 1 : -1;

            var effectiveRunSkill = CurrentStamina > 0 ? RunSkill : 0u;
            var runRate = MovementRules.GetRunRate(BurdenLoad, effectiveRunSkill, body.Scale, RunRateDivisor);
            var (fwdSpeed, strafeSpeed, yawOmega) = MovementRules.ComputeLocalSpeeds(effectiveFwd, effectiveStrafe, effectiveTurn, input.Run, runRate);
            if (input.Turn == 0 && MathF.Abs(input.MouseTurnSpeed) >= 0.02f)
                yawOmega = -input.MouseTurnSpeed * PhysicsConstants.TurnBaseOmega;

            var localVel = new Vector3(strafeSpeed, fwdSpeed, 0f);
            var worldHorizVel = Vector3.Transform(localVel, body.Orientation);
            body.AngularVelocity = new Vector3(0f, 0f, yawOmega);

            var sendJump = false;
            var jumpExtent = 0f;
            var jumpLocalVel = Vector3.Zero;
            var jumpCell = body.CellId;
            var jumpOrigin = body.Origin;
            var jumpOrientation = body.Orientation;

            if (input.JumpHeld)
            {
                if (canJump)
                    jumpCharge = MathF.Min(jumpCharge + dt, 1f);
                else
                    jumpCharge = 0f;
            }
            else if (wasJumpHeld)
            {
                if (canJump && jumpCharge > 0f)
                {
                    // Capture pre-flight launch pose before ApplyJump/Step (retail Jump 0xF61B carries ground launch pose).
                    jumpCell = body.CellId;
                    jumpOrigin = body.Origin;
                    jumpOrientation = body.Orientation;
                    jumpExtent = Math.Clamp(jumpCharge, 0.001f, 1f);
                    var effectiveJumpSkill = CurrentStamina > 0 ? JumpSkill : 0u;
                    var jumpZ = MovementRules.GetJumpVelocity(BurdenLoad, effectiveJumpSkill, jumpExtent, body.Scale, JumpHeightDivisor);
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
            var rawFwd = effectiveFwd > 0 ? MotionCommand.WalkForward
                : effectiveFwd < 0 ? MotionCommand.WalkBackwards
                : MotionCommand.Ready;
            var rawSide = effectiveStrafe < 0 ? MotionCommand.SideStepLeft
                : effectiveStrafe > 0 ? MotionCommand.SideStepRight
                : MotionCommand.Invalid;
            var rawTurn = effectiveTurn < 0 ? MotionCommand.TurnLeft
                : effectiveTurn > 0 ? MotionCommand.TurnRight
                : MotionCommand.Invalid;
            var rawTurnSpeed = input.Turn == 0 && MathF.Abs(input.MouseTurnSpeed) >= 0.02f
                ? Math.Clamp(MathF.Abs(input.MouseTurnSpeed), 0.02f, 1.5f)
                : 1.0f;

            // Interpreted motion state (retail adjust_motion folds left/backwards into right/forward with negative speeds).
            var interpFwd = effectiveFwd > 0 ? (input.Run ? MotionCommand.RunForward : MotionCommand.WalkForward)
                : effectiveFwd < 0 ? MotionCommand.WalkForward
                : MotionCommand.Ready;
            var interpFwdSpeed = effectiveFwd > 0 ? (input.Run ? runRate : 1f)
                : effectiveFwd < 0 ? PhysicsConstants.BackwardsMultiplier * (input.Run ? runRate : 1f)
                : 1f;
            var interpSide = effectiveStrafe != 0 ? MotionCommand.SideStepRight : MotionCommand.Invalid;
            var sideMag = input.Run ? MathF.Min(PhysicsConstants.SidestepMultiplier * runRate, PhysicsConstants.SidestepRunClamp) : PhysicsConstants.SidestepMultiplier;
            var interpSideSpeed = effectiveStrafe < 0 ? -sideMag : sideMag;
            var interpTurn = effectiveTurn != 0 ? MotionCommand.TurnRight : MotionCommand.Invalid;
            var turnMag = input.Turn == 0 && MathF.Abs(input.MouseTurnSpeed) >= 0.02f
                ? rawTurnSpeed
                : (input.Run ? PhysicsConstants.TurnRunMultiplier : 1f);
            var interpTurnSpeed = effectiveTurn < 0 ? -turnMag : turnMag;

            var moving = effectiveFwd != 0 || effectiveStrafe != 0 || effectiveTurn != 0;
            var directionOrStanceChanged = effectiveFwd != lastInput.Forward
                || effectiveStrafe != lastInput.Strafe
                || effectiveTurn != lastInput.Turn
                || Stance != lastStance
                || isLongJump != wasLongJump;
            // Retail (0x6B45D0) always emits MoveToState when toggling Run/Walk while moving.
            var holdRunChanged = ImmediateHoldRunMoveToState && moving && input.Run != lastInput.Run;
            var rateChanged = LiveRunRateReissue && input.Run && effectiveFwd > 0 && lastRunRate >= 0f && MathF.Abs(runRate - lastRunRate) > 1e-5f;

            lastInput = new MovementInput
            {
                Forward = effectiveFwd,
                Strafe = effectiveStrafe,
                Turn = effectiveTurn,
                Run = input.Run,
                JumpHeld = input.JumpHeld,
                MouseTurnSpeed = input.MouseTurnSpeed
            };
            lastStance = Stance;
            wasLongJump = isLongJump;
            lastRunRate = runRate;

            var sendMoveToState = !hasSentInitial || directionOrStanceChanged || holdRunChanged || rateChanged;
            if (sendMoveToState)
            {
                if (!hasSentInitial)
                {
                    hasSentInitial = true;
                    SyncPosition(body);
                }
                // Retail send_movement_event updates only lastSentTime, preserving immediate cell/contact AutonomousPosition triggers.
                lastSentTime = nowSeconds;
            }

            var sendPosition = false;
            var grounded = body.InContact && body.OnWalkable;
            if (grounded)
            {
                var cellChanged = body.CellId != lastSentCell;
                var contactChanged = DiffersInclusive(body.ContactPlaneNormal, lastSentContactNormal, PhysicsConstants.Epsilon);
                var movedOrTurned = DiffersInclusive(body.Origin, lastSentOrigin, PhysicsConstants.Epsilon)
                    || DiffersExclusive(body.Orientation, lastSentOrientation, PhysicsConstants.Epsilon);

                if (cellChanged || contactChanged || (nowSeconds >= lastSentTime + PositionReportInterval && movedOrTurned))
                {
                    sendPosition = true;
                    lastSentTime = nowSeconds;
                    SyncPosition(body);
                }
            }

            return new MovementSyncEvent
            {
                SendMoveToState = sendMoveToState,
                SendPositionReport = sendPosition,
                SendJump = sendJump,
                IsLongJump = isLongJump,
                JumpExtent = jumpExtent,
                JumpLocalVelocity = jumpLocalVel,
                JumpCellId = jumpCell,
                JumpOrigin = jumpOrigin,
                JumpOrientation = jumpOrientation,
                RawHoldKey = rawHoldKey,
                Stance = Stance,
                RawForwardCommand = rawFwd,
                RawSidestepCommand = rawSide,
                RawTurnCommand = rawTurn,
                RawTurnSpeed = rawTurnSpeed,
                ForwardCommand = interpFwd,
                ForwardSpeed = interpFwdSpeed,
                SidestepCommand = interpSide,
                SidestepSpeed = interpSideSpeed,
                TurnCommand = interpTurn,
                TurnSpeed = interpTurnSpeed
            };
        }

        private static bool DiffersInclusive(Vector3 a, Vector3 b, float eps) =>
            MathF.Abs(a.X - b.X) >= eps || MathF.Abs(a.Y - b.Y) >= eps || MathF.Abs(a.Z - b.Z) >= eps;

        private static bool DiffersExclusive(Quaternion a, Quaternion b, float eps) =>
            MathF.Abs(a.W - b.W) > eps || MathF.Abs(a.X - b.X) > eps || MathF.Abs(a.Y - b.Y) > eps || MathF.Abs(a.Z - b.Z) > eps;
    }
}
