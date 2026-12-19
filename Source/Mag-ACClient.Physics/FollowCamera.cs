using System;
using System.Numerics;

namespace Mag_ACClient.Physics
{
    public enum CameraMode
    {
        Follow,
        FirstPerson,
        LookDown
    }

    public delegate bool ViewerSweepHandler(
        Vector3 pivotWorld,
        Vector3 soughtWorld,
        Quaternion soughtOrientation,
        float radius,
        out Vector3 realizedWorld,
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

        private bool initialized;
        private CameraMode mode = CameraMode.Follow;
        private CameraMode modeBeforeLookDown = CameraMode.Follow;
        private Quaternion realizedOrientation = Quaternion.Identity;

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
        public float Distance { get; private set; } = DefaultThirdPersonOffset.Length();
        public float PitchOffset { get; private set; } = MathF.Atan2(-DefaultThirdPersonOffset.Z, -DefaultThirdPersonOffset.Y);
        public float YawOffset { get; set; }
        public Vector3 Position { get; private set; }
        public Vector3 Forward { get; private set; } = Vector3.UnitY;
        public Vector3 Up { get; private set; } = Vector3.UnitZ;
        public float DistanceToPivot { get; private set; } = DefaultThirdPersonOffset.Length();
        public uint ViewerCellId { get; private set; }
        public ViewerSweepHandler CustomViewerSweep { get; set; }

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

        /// <summary>
        /// Reseeds camera history on teleport or large forced correction (retail puts viewer at player origin and eases back out).
        /// </summary>
        public void Reseed(PhysicsBody target)
        {
            if (target == null)
                return;

            Position = target.WorldOrigin;
            ViewerCellId = target.CellId;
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

            if (mode == CameraMode.LookDown)
                mode = CameraMode.Follow;

            var factor = MathF.Pow(1.15f, steps);
            Distance = Math.Clamp(Distance * factor, MinDistance, MaxDistance);
        }

        public void AdjustPitch(float deltaRadians)
        {
            var limit = mode == CameraMode.FirstPerson ? 0.927f : 1.35f; // ~asin(0.8) in first person
            PitchOffset = Math.Clamp(PitchOffset + deltaRadians, -limit, limit);
        }

        public void Update(PhysicsBody target, IWorldCollision world, float dt)
        {
            var pivot = target.WorldOrigin + Vector3.Transform(PivotOffset * target.Scale, target.Orientation);
            var yawRot = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, YawOffset);
            var heading = mode == CameraMode.FirstPerson
                ? target.Orientation
                : Quaternion.Normalize(Quaternion.Concatenate(target.Orientation, yawRot));

            Vector3 soughtPos;
            Vector3 soughtDir;
            var immediateTranslation = false;

            if (mode == CameraMode.FirstPerson)
            {
                immediateTranslation = true;
                var localDir = new Vector3(0f, MathF.Cos(PitchOffset), MathF.Sin(PitchOffset));
                soughtDir = Vector3.Normalize(Vector3.Transform(localDir, target.Orientation));
                soughtPos = pivot + soughtDir * (InHeadForwardOffset * target.Scale);
            }
            else if (mode == CameraMode.LookDown)
            {
                // Retail LookDown places offset (0, -2.0, 0.75) in the downward-tilted view frame, lifting the camera above the player.
                soughtDir = Vector3.Normalize(Vector3.Transform(LookDownLocalDir, heading));
                var lookFrame = DirectionToOrientation(soughtDir);
                soughtPos = pivot + Vector3.Transform(LookDownOffset * target.Scale, lookFrame);
            }
            else
            {
                var cosPitch = MathF.Cos(PitchOffset);
                var sinPitch = MathF.Sin(PitchOffset);
                var localOffset = new Vector3(0f, -Distance * cosPitch, -Distance * sinPitch);
                soughtPos = pivot + Vector3.Transform(localOffset, heading);
                var toPivot = pivot - soughtPos;
                soughtDir = toPivot.LengthSquared() > 1e-6f ? Vector3.Normalize(toPivot) : Vector3.Transform(Vector3.UnitY, heading);
            }

            var soughtQuat = DirectionToOrientation(soughtDir);

            // Retail blends realized -> sought FIRST with min(1, 10 * stiffness * dt), then resolves camera collision.
            Vector3 blendedPos;
            if (!initialized || immediateTranslation || dt <= 0f || Stiffness > 0.9998f)
            {
                blendedPos = soughtPos;
                realizedOrientation = soughtQuat;
                initialized = true;
            }
            else
            {
                var alpha = Math.Clamp(10f * Stiffness * dt, 0f, 1f);
                blendedPos = Vector3.DistanceSquared(Position, soughtPos) < 1.6e-7f
                    ? soughtPos
                    : Vector3.Lerp(Position, soughtPos, alpha);
                realizedOrientation = MathF.Abs(Quaternion.Dot(realizedOrientation, soughtQuat)) > 0.9999998f
                    ? soughtQuat
                    : Quaternion.Slerp(realizedOrientation, soughtQuat, alpha);
            }

            ViewerCellId = target.CellId;
            if (mode != CameraMode.FirstPerson)
            {
                if (CustomViewerSweep != null)
                {
                    if (CustomViewerSweep(pivot, blendedPos, soughtQuat, PhysicsConstants.ViewerSphereRadius, out var realizedWorld, out var realizedCell))
                    {
                        blendedPos = realizedWorld;
                        if (realizedCell != 0)
                            ViewerCellId = realizedCell;
                    }
                }
                else if (world != null)
                {
                    var blockOrigin = DatWorldCollision.ToWorldSpace(target.CellId, Vector3.Zero);
                    var hit = world.SweepViewer(
                        target.CellId,
                        pivot - blockOrigin,
                        blendedPos - blockOrigin,
                        soughtQuat,
                        PhysicsConstants.ViewerSphereRadius,
                        out var realizedLocal,
                        out var realizedCell);
                    if (hit)
                        blendedPos = blockOrigin + realizedLocal;
                    if (realizedCell != 0)
                        ViewerCellId = realizedCell;
                }
            }

            Position = blendedPos;
            DistanceToPivot = Vector3.Distance(Position, pivot);

            if (mode == CameraMode.Follow)
            {
                var toPivot = pivot - Position;
                if (toPivot.LengthSquared() > 1e-6f)
                    Forward = Vector3.Normalize(toPivot);
                else
                    Forward = Vector3.Normalize(Vector3.Transform(Vector3.UnitY, realizedOrientation));
            }
            else
                Forward = Vector3.Normalize(Vector3.Transform(Vector3.UnitY, realizedOrientation));

            Up = Vector3.UnitZ;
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
