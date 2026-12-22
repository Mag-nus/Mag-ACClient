using System;
using System.Numerics;

namespace Mag_ACClient.Physics
{
    public enum CameraMode
    {
        Follow,
        FirstPerson,
        LookDown,
        MapMode
    }

    public delegate bool ViewerSweepHandler(
        Vector3 pivotWorld,
        Vector3 soughtWorld,
        Quaternion soughtOrientation,
        float radius,
        out Vector3 realizedWorld,
        out uint realizedCellId);

    public delegate bool LocalViewerSweepHandler(
        uint pivotCellId,
        Vector3 pivotLocal,
        Vector3 soughtLocal,
        Quaternion soughtOrientation,
        float radius,
        out Vector3 realizedLocal,
        out uint realizedCellId);

    /// <summary>
    /// Retail third-person, first-person (In-Head), and look-down follow camera
    /// (pivot 1.5 m, default offset (0, -2.75, 0.825), stiffness 0.45, sphere pull-in 0.3 m).
    /// </summary>
    public sealed class FollowCamera
    {
        public static readonly Vector3 PivotOffset = new Vector3(0f, 0f, 1.5f);
        public static readonly Vector3 DefaultThirdPersonOffset = new Vector3(0f, -2.75f, 0.825f);
        public static readonly Vector3 CloseFollowOffset = new Vector3(0f, -0.60f, 0.50f);
        public static readonly Vector3 LookDownOffset = new Vector3(0f, -2.0f, 0.75f);
        public static readonly Vector3 LookDownLocalDir = Vector3.Normalize(new Vector3(0f, 0.5f, -1.8f));
        public const float InHeadForwardOffset = 0.18f;
        public const float DefaultStiffness = 0.45f;
        public const float DefaultAdjustmentSpeed = 40f;
        public const float MinDistance = 0.5f;
        public const float MaxDistance = 10.0f;
        public const float LocalRigHideDistance = 0.20f;
        public const float LocalRigFadeDistance = 0.45f;
        public const float SettleDistance = 0.0004f;
        public const float SettleRotation = 0.0002f;

        private bool initialized;
        private CameraMode mode = CameraMode.Follow;
        private CameraMode modeBeforeLookDown = CameraMode.Follow;
        private Quaternion realizedOrientation = Quaternion.Identity;
        private float slopePitchOffset;

        public CameraMode Mode
        {
            get => mode;
            set
            {
                if (value == CameraMode.LookDown && mode != CameraMode.LookDown)
                    modeBeforeLookDown = mode;
                mode = value;
            }
        }

        public bool FirstPerson
        {
            get => mode == CameraMode.FirstPerson;
            set => mode = value ? CameraMode.FirstPerson : CameraMode.Follow;
        }

        public float Stiffness { get; set; } = DefaultStiffness;
        public float AdjustmentSpeed { get; set; } = DefaultAdjustmentSpeed;
        public bool AlignToSlope { get; set; } = true;
        public float Distance { get; private set; } = DefaultThirdPersonOffset.Length();
        public float PitchOffset { get; private set; } = MathF.Atan2(-DefaultThirdPersonOffset.Z, -DefaultThirdPersonOffset.Y);
        public float YawOffset { get; set; }
        public Vector3 Position { get; private set; }
        public Vector3 LocalPosition { get; private set; }
        public Vector3 Forward { get; private set; } = Vector3.UnitY;
        public Vector3 Up { get; private set; } = Vector3.UnitZ;
        public float DistanceToPivot { get; private set; } = DefaultThirdPersonOffset.Length();
        public uint ViewerCellId { get; private set; }
        public ViewerSweepHandler CustomViewerSweep { get; set; }
        public LocalViewerSweepHandler LocalViewerSweep { get; set; }

        /// <summary>
        /// Retail rig fade: hidden at <= 0.20 m, linear fade between 0.20 m and 0.45 m, opaque at >= 0.45 m.
        /// </summary>
        public bool HideLocalRig => mode == CameraMode.FirstPerson || DistanceToPivot <= LocalRigHideDistance;

        public float LocalRigAlpha
        {
            get
            {
                if (HideLocalRig)
                    return 0f;
                if (DistanceToPivot >= LocalRigFadeDistance)
                    return 1f;
                return Math.Clamp((DistanceToPivot - LocalRigHideDistance) / (LocalRigFadeDistance - LocalRigHideDistance), 0f, 1f);
            }
        }

        public void ResetToDefault()
        {
            mode = CameraMode.Follow;
            Distance = DefaultThirdPersonOffset.Length();
            PitchOffset = MathF.Atan2(-DefaultThirdPersonOffset.Z, -DefaultThirdPersonOffset.Y);
            YawOffset = 0f;
        }

        public void EnterInHead()
        {
            mode = CameraMode.FirstPerson;
            YawOffset = 0f;
            PitchOffset = 0f;
        }

        public void ToggleLookDown()
        {
            if (mode == CameraMode.LookDown)
                mode = modeBeforeLookDown;
            else
            {
                modeBeforeLookDown = mode;
                mode = CameraMode.LookDown;
            }
        }

        public void ToggleMapMode()
        {
            if (mode == CameraMode.MapMode)
                mode = modeBeforeLookDown == CameraMode.MapMode ? CameraMode.Follow : modeBeforeLookDown;
            else
            {
                modeBeforeLookDown = mode;
                mode = CameraMode.MapMode;
            }
        }

        /// <summary>
        /// Reseeds camera history on teleport or large forced correction (retail puts viewer at player origin and eases back out).
        /// </summary>
        public void Reseed(PhysicsBody target)
        {
            if (target == null)
                return;

            ViewerCellId = target.CellId;
            LocalPosition = target.Origin;
            Position = DatWorldCollision.ToWorldSpace(ViewerCellId, LocalPosition);
            realizedOrientation = target.Orientation;
            Forward = Vector3.Transform(Vector3.UnitY, realizedOrientation);
            Up = Vector3.UnitZ;
            initialized = true;
        }

        /// <summary>
        /// Additive zoom helper kept for compatibility; positive zooms out, negative zooms in.
        /// </summary>
        public void Zoom(float delta)
        {
            if (mode == CameraMode.FirstPerson && delta > 0f)
            {
                mode = CameraMode.Follow;
                Distance = CloseFollowOffset.Length();
                return;
            }

            if (mode == CameraMode.FirstPerson)
                return;

            Distance = Math.Clamp(Distance + delta, MinDistance, MaxDistance);
        }

        /// <summary>
        /// Retail multiplicative zoom step: scales distance proportionally to current distance.
        /// Positive steps zoom out, negative steps zoom in (clamping at MinDistance without entering In-Head).
        /// </summary>
        public void ZoomStep(float steps)
        {
            if (MathF.Abs(steps) < 1e-5f)
                return;

            if (mode == CameraMode.FirstPerson)
            {
                if (steps > 0f)
                {
                    mode = CameraMode.Follow;
                    Distance = CloseFollowOffset.Length();
                }
                return;
            }

            if (mode == CameraMode.LookDown || mode == CameraMode.MapMode)
                mode = CameraMode.Follow;

            var factor = MathF.Pow(1.15f, steps);
            Distance = Math.Clamp(Distance * factor, MinDistance, MaxDistance);
        }

        public void AdjustYaw(float deltaRadians)
        {
            if (MathF.Abs(deltaRadians) < 1e-5f)
                return;

            if (mode == CameraMode.LookDown || mode == CameraMode.MapMode)
                mode = CameraMode.Follow;

            YawOffset += deltaRadians;
        }

        public void AdjustPitch(float deltaRadians)
        {
            if (MathF.Abs(deltaRadians) > 1e-5f && (mode == CameraMode.LookDown || mode == CameraMode.MapMode))
                mode = CameraMode.Follow;

            var limit = mode == CameraMode.FirstPerson ? 0.927f : 1.35f; // ~asin(0.8) in first person
            PitchOffset = Math.Clamp(PitchOffset + deltaRadians, -limit, limit);
        }

        public void Update(PhysicsBody target, IWorldCollision world, float dt)
        {
            if (mode == CameraMode.FirstPerson)
                YawOffset = 0f;

            var pivotLocal = target.Origin + Vector3.Transform(PivotOffset * target.Scale, target.Orientation);
            var yawRot = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, YawOffset);
            var heading = mode == CameraMode.FirstPerson
                ? target.Orientation
                : Quaternion.Normalize(Quaternion.Concatenate(target.Orientation, yawRot));

            Vector3 soughtLocal;
            Vector3 soughtDir;
            var immediateTranslation = false;

            if (mode == CameraMode.FirstPerson)
            {
                immediateTranslation = true;
                var localDir = new Vector3(0f, MathF.Cos(PitchOffset), MathF.Sin(PitchOffset));
                soughtDir = Vector3.Normalize(Vector3.Transform(localDir, target.Orientation));
                soughtLocal = pivotLocal + soughtDir * (InHeadForwardOffset * target.Scale);
            }
            else if (mode == CameraMode.MapMode)
            {
                // Retail CameraSet::SetMapMode(1): offset (0, -450, 0.75) in the LookDown frame with stiffness 1.0.
                soughtDir = Vector3.Normalize(Vector3.Transform(LookDownLocalDir, heading));
                var lookFrame = DirectionToOrientation(soughtDir);
                soughtLocal = pivotLocal + Vector3.Transform(new Vector3(0f, -450f, 0.75f), lookFrame);
            }
            else if (mode == CameraMode.LookDown)
            {
                // Retail LookDown places offset (0, -2.0, 0.75) in the downward-tilted view frame, lifting the camera above the player.
                soughtDir = Vector3.Normalize(Vector3.Transform(LookDownLocalDir, heading));
                var lookFrame = DirectionToOrientation(soughtDir);
                soughtLocal = pivotLocal + Vector3.Transform(LookDownOffset * target.Scale, lookFrame);
            }
            else
            {
                var targetSlope = 0f;
                if (AlignToSlope)
                {
                    var fwd = Vector3.Transform(Vector3.UnitY, heading);
                    var horizLen = MathF.Sqrt(fwd.X * fwd.X + fwd.Y * fwd.Y);
                    if (horizLen > 1e-4f)
                    {
                        var fwdHoriz = new Vector3(fwd.X / horizLen, fwd.Y / horizLen, 0f);
                        if (target.HasContactPlane)
                        {
                            // Retail CameraManager: align to the physics contact plane normal (covers bridges, buildings, indoor ramps, and terrain).
                            if (target.InContact && target.ContactPlaneNormal.LengthSquared() > 1e-4f)
                            {
                                var n = Vector3.Normalize(target.ContactPlaneNormal);
                                var proj = fwdHoriz - Vector3.Dot(fwdHoriz, n) * n;
                                var projHoriz = MathF.Sqrt(proj.X * proj.X + proj.Y * proj.Y);
                                if (projHoriz > 1e-4f)
                                    targetSlope = Math.Clamp(MathF.Atan2(proj.Z, projHoriz), -0.45f, 0.45f);
                            }
                        }
                        else if (world != null && target.CellId != 0 && (target.CellId & 0xFFFFu) < 0x100u)
                        {
                            var bx = (int)(target.CellId >> 24);
                            var by = (int)((target.CellId >> 16) & 0xFFu);
                            var g0 = world.SampleGround(bx, by, target.Origin.X, target.Origin.Y);
                            if (g0.Normal.LengthSquared() > 0f && MathF.Abs(target.Origin.Z - g0.Height) < 0.75f)
                            {
                                var g1 = world.SampleGround(bx, by, target.Origin.X + fwdHoriz.X * 2.0f, target.Origin.Y + fwdHoriz.Y * 2.0f);
                                if (g1.Normal.LengthSquared() > 0f)
                                    targetSlope = Math.Clamp(MathF.Atan2(g1.Height - g0.Height, 2.0f), -0.45f, 0.45f);
                            }
                        }
                    }
                }
                slopePitchOffset = dt > 0f ? slopePitchOffset + (targetSlope - slopePitchOffset) * Math.Clamp(dt * 6f, 0f, 1f) : targetSlope;

                var effectivePitch = Math.Clamp(PitchOffset + slopePitchOffset, -1.35f, 1.35f);
                var cosPitch = MathF.Cos(effectivePitch);
                var sinPitch = MathF.Sin(effectivePitch);
                var localOffset = new Vector3(0f, -Distance * cosPitch, -Distance * sinPitch);
                soughtLocal = pivotLocal + Vector3.Transform(localOffset, heading);
                var toPivot = pivotLocal - soughtLocal;
                soughtDir = toPivot.LengthSquared() > 1e-6f ? Vector3.Normalize(toPivot) : Vector3.Transform(Vector3.UnitY, heading);
            }

            var soughtQuat = DirectionToOrientation(soughtDir);
            var prevLocal = initialized ? RebaseToBlock(LocalPosition, ViewerCellId, target.CellId) : soughtLocal;

            // Retail blends realized -> sought in cell-local space with min(1, 10 * stiffness * dt), applies the settle deadband, then resolves collision.
            Vector3 blendedLocal;
            Quaternion blendedOrientation;
            if (!initialized || dt <= 0f)
            {
                blendedLocal = soughtLocal;
                blendedOrientation = soughtQuat;
                initialized = true;
            }
            else
            {
                var effectiveStiffness = mode == CameraMode.MapMode ? 1f : Stiffness;
                var alpha = effectiveStiffness > 0.9998f ? 1f : Math.Clamp(10f * effectiveStiffness * dt, 0f, 1f);
                blendedLocal = immediateTranslation || alpha >= 1f ? soughtLocal : Vector3.Lerp(prevLocal, soughtLocal, alpha);
                blendedOrientation = alpha >= 1f ? soughtQuat : Quaternion.Slerp(realizedOrientation, soughtQuat, alpha);
                if (!immediateTranslation
                    && Vector3.DistanceSquared(blendedLocal, prevLocal) < SettleDistance * SettleDistance
                    && CloseRotation(blendedOrientation, realizedOrientation, SettleRotation))
                {
                    blendedLocal = prevLocal;
                    blendedOrientation = realizedOrientation;
                }
            }

            realizedOrientation = blendedOrientation;
            var resolvedCell = target.CellId;
            var resolvedLocal = blendedLocal;
            if (mode != CameraMode.FirstPerson)
            {
                if (LocalViewerSweep != null)
                {
                    if (LocalViewerSweep(target.CellId, pivotLocal, blendedLocal, soughtQuat, PhysicsConstants.ViewerSphereRadius, out var realizedLocal, out var realizedCell))
                    {
                        resolvedLocal = realizedLocal;
                        if (realizedCell != 0)
                            resolvedCell = realizedCell;
                    }
                }
                else if (CustomViewerSweep != null)
                {
                    var pivotWorld = DatWorldCollision.ToWorldSpace(target.CellId, pivotLocal);
                    var blendedWorld = DatWorldCollision.ToWorldSpace(target.CellId, blendedLocal);
                    if (CustomViewerSweep(pivotWorld, blendedWorld, soughtQuat, PhysicsConstants.ViewerSphereRadius, out var realizedWorld, out var realizedCell))
                    {
                        if (realizedCell != 0)
                            resolvedCell = realizedCell;
                        resolvedLocal = realizedWorld - DatWorldCollision.ToWorldSpace(resolvedCell, Vector3.Zero);
                    }
                }
                else if (world != null)
                {
                    var hit = world.SweepViewer(
                        target.CellId,
                        pivotLocal,
                        blendedLocal,
                        soughtQuat,
                        PhysicsConstants.ViewerSphereRadius,
                        out var realizedLocal,
                        out var realizedCell);
                    if (hit)
                        resolvedLocal = realizedLocal;
                    if (realizedCell != 0)
                    {
                        resolvedLocal = RebaseToBlock(resolvedLocal, target.CellId, realizedCell);
                        resolvedCell = realizedCell;
                    }
                }
            }

            ViewerCellId = resolvedCell;
            LocalPosition = resolvedLocal;
            Position = DatWorldCollision.ToWorldSpace(ViewerCellId, LocalPosition);
            DistanceToPivot = Vector3.Distance(RebaseToBlock(LocalPosition, ViewerCellId, target.CellId), pivotLocal);
            Forward = Vector3.Normalize(Vector3.Transform(Vector3.UnitY, realizedOrientation));
            Up = Vector3.UnitZ;
        }

        private static bool CloseRotation(Quaternion a, Quaternion b, float tolerance)
        {
            if (Quaternion.Dot(a, b) < 0f)
                b = -b;
            return MathF.Abs(a.X - b.X) < tolerance
                && MathF.Abs(a.Y - b.Y) < tolerance
                && MathF.Abs(a.Z - b.Z) < tolerance
                && MathF.Abs(a.W - b.W) < tolerance;
        }

        private static Vector3 RebaseToBlock(Vector3 local, uint fromCell, uint toCell)
        {
            var dx = ((int)(fromCell >> 24) - (int)(toCell >> 24)) * PhysicsConstants.BlockLength;
            var dy = ((int)(fromCell >> 16 & 0xFFu) - (int)(toCell >> 16 & 0xFFu)) * PhysicsConstants.BlockLength;
            return new Vector3(local.X + dx, local.Y + dy, local.Z);
        }

        private static Quaternion DirectionToOrientation(Vector3 forward)
        {
            var f = Vector3.Normalize(forward);
            var yaw = MathF.Atan2(-f.X, f.Y);
            var horiz = MathF.Sqrt(f.X * f.X + f.Y * f.Y);
            var pitch = MathF.Atan2(f.Z, horiz);
            var qYaw = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, yaw);
            var qPitch = Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch);
            return Quaternion.Normalize(Quaternion.Concatenate(qPitch, qYaw));
        }
    }
}
