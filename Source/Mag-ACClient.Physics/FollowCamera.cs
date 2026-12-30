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
    /// Retail follow camera (CameraSet and CameraManager): an offset from a pivot 1.5 m up, placed in a frame the player, the ground or the target
    /// gives, with look-down, map and first-person views and a 0.3 m collision sphere.
    /// </summary>
    public sealed class FollowCamera
    {
        public static readonly Vector3 PivotOffset = new Vector3(0f, 0f, 1.5f);
        /// <summary>retail: (0, -2.5, 0.75) at the game's camera scale of 1.1</summary>
        public static readonly Vector3 DefaultThirdPersonOffset = new Vector3(0f, -2.75f, 0.825f);
        public static readonly Vector3 CloseFollowOffset = new Vector3(0f, -0.60f, 0.50f);
        public static readonly Vector3 LookDownOffset = new Vector3(0f, -2.0f, 0.75f);
        public static readonly Vector3 InHeadOffset = new Vector3(0f, 0.18f, 0f);
        private static readonly Vector3 LookDownDirection = new Vector3(0f, 0.5f, -1.8f);
        /// <summary>retail: the angle of one unit of camera adjustment, 8 degrees</summary>
        public const float AdjustmentAngle = 8f * MathF.PI / 180f;
        public const float DefaultStiffness = 0.45f;
        public const float DefaultAdjustmentSpeed = 40f;
        public const float MinDistance = 0.5f;
        public const float LocalRigHideDistance = 0.20f;
        public const float LocalRigFadeDistance = 0.45f;
        public const float SettleDistance = 0.0004f;
        public const float SettleRotation = 0.0002f;

        private bool initialized;
        private bool lookingDown;
        private bool mapMode;
        private Vector3 savedOffset;
        private Vector3 savedDirection;
        /// <summary>The way the camera looks in the player's frame, when it doesn't look at the pivot.</summary>
        private Vector3 direction = Vector3.UnitY;
        private readonly Vector3[] velocities = new Vector3[5];
        private int velocityCount;
        private Quaternion realizedOrientation = Quaternion.Identity;

        public CameraMode Mode =>
            mapMode ? CameraMode.MapMode
            : lookingDown ? CameraMode.LookDown
            : Offset == InHeadOffset ? CameraMode.FirstPerson
            : CameraMode.Follow;

        public bool FirstPerson => Mode == CameraMode.FirstPerson;

        /// <summary>retail: CameraManager::viewer_offset</summary>
        public Vector3 Offset { get; private set; } = DefaultThirdPersonOffset;

        /// <summary>A point in the world the camera keeps behind the pivot, or null.</summary>
        public Vector3? TrackPoint { get; set; }

        public float Stiffness { get; set; } = DefaultStiffness;
        public float AdjustmentSpeed { get; set; } = DefaultAdjustmentSpeed;
        public bool AlignToSlope { get; set; } = true;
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
        public bool HideLocalRig => FirstPerson || DistanceToPivot <= LocalRigHideDistance;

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
            SetLookDown(false);
            direction = Vector3.UnitY;
            Offset = DefaultThirdPersonOffset;
        }

        public void EnterInHead()
        {
            SetLookDown(false);
            direction = Vector3.UnitY;
            Offset = InHeadOffset;
        }

        public void ToggleLookDown()
        {
            SetLookDown(!lookingDown);
        }

        public void ToggleMapMode()
        {
            if (mapMode)
            {
                SetLookDown(false);
                return;
            }

            mapMode = true;
            SetLookDown(true);
            Offset = new Vector3(Offset.X, -450f, Offset.Z);
        }

        private void SetLookDown(bool lookDown)
        {
            if (lookDown == lookingDown)
                return;

            lookingDown = lookDown;
            if (lookDown)
            {
                savedOffset = Offset;
                savedDirection = direction;
                direction = LookDownDirection;
                Offset = LookDownOffset;
            }
            else
            {
                mapMode = false;
                direction = savedDirection;
                Offset = savedOffset;
            }
        }

        /// <summary>
        /// Orbits the camera around the player; positive moves it to the player's right. In first person there is nothing to orbit.
        /// </summary>
        public void AdjustYaw(float radians)
        {
            if (radians == 0f)
                return;

            SetLookDown(false);
            if (FirstPerson)
                return;

            Offset = Vector3.Transform(Offset, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, radians));
            direction = Vector3.UnitY;
        }

        /// <summary>
        /// Raises (positive) or lowers the camera by <paramref name="radians"/> around the pivot.
        /// Looking down and in first person retail moves by a fixed step a frame instead, <paramref name="steps"/> of them.
        /// </summary>
        public void AdjustPitch(float radians, float steps = 1f)
        {
            if (radians == 0f)
                return;

            var step = MathF.CopySign(0.2f * steps, radians);
            if (lookingDown)
            {
                if (step > 0f ? Offset.Y >= -9.8f : Offset.Y <= 0.8f)
                    Offset = new Vector3(Offset.X, Offset.Y - step, Offset.Z);
                return;
            }

            if (FirstPerson)
            {
                // retail: CameraSet::Raise clamps the height, then CameraManager::SetTargetDirection normalizes
                direction = Vector3.Normalize(new Vector3(direction.X, direction.Y, Math.Clamp(direction.Z - step, -0.8f, 0.8f)));
                return;
            }

            var radius = Offset.Length();
            var horizontal = MathF.Sqrt(Offset.X * Offset.X + Offset.Y * Offset.Y);
            var pitch = MathF.Atan2(Offset.Z, horizontal) + radians;
            var reach = radius * MathF.Cos(pitch);
            if (reach <= 0f || (radians < 0f && reach < 1.2f && MathF.Sin(pitch) < 0f))
                return;

            var scale = reach / horizontal;
            Offset = new Vector3(Offset.X * scale, Offset.Y * scale, radius * MathF.Sin(pitch));
            direction = Vector3.UnitY;
        }

        /// <summary>
        /// Moves the camera away (positive) or closer by retail's share of the distance, a fifth for each unit of <paramref name="amount"/>.
        /// A step that would leave the camera's range is not taken.
        /// </summary>
        public void Zoom(float amount)
        {
            if (amount == 0f)
                return;

            SetLookDown(false);
            if (FirstPerson)
            {
                if (amount > 0f)
                    Offset = CloseFollowOffset;
                return;
            }

            var factor = 1f + 0.2f * amount;
            var zoomed = Offset * factor;
            if (amount < 0f ? factor > 0f && zoomed.Length() >= MinDistance : MathF.Abs(zoomed.X) <= 10f && MathF.Abs(zoomed.Y) <= 10f && zoomed.Z <= 450f)
                Offset = zoomed;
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

        public void Update(PhysicsBody target, IWorldCollision world, float dt)
        {
            var pivotLocal = target.Origin + Vector3.Transform(PivotOffset, target.Orientation);
            var inHead = Offset == InHeadOffset;
            var tracking = TrackPoint.HasValue && !lookingDown && !inHead;

            // retail: CameraSet::SetTargetForOffset
            var align = false;
            var lookInDirection = false;
            var lookAtPivot = false;
            if (lookingDown)
                lookInDirection = true;
            else if (inHead)
                align = lookInDirection = true;
            else if (tracking || MathF.Abs(Offset.X) > 1f || Offset.Y > 0f)
                lookAtPivot = true;
            else
            {
                align = true;
                lookInDirection = Offset.Y <= -0.5f && Offset.Z >= -0.5f;
                lookAtPivot = Offset.Z > 0.75f || Offset.Z < -0.5f;
            }

            var forward = Vector3.Normalize(Vector3.Transform(direction, target.Orientation));
            if (align && AlignToSlope && TryGetSlopeForward(target, out var slopeForward))
                forward = lookInDirection ? Vector3.Normalize(Vector3.Transform(direction, DirectionToOrientation(slopeForward))) : slopeForward;

            var pivotDir = forward;
            if (tracking)
            {
                var toTarget = TrackPoint.Value - DatWorldCollision.ToWorldSpace(target.CellId, pivotLocal);
                if (toTarget.LengthSquared() > 1e-6f)
                    pivotDir = Vector3.Normalize(toTarget);
            }

            var soughtLocal = pivotLocal + Vector3.Transform(Offset, DirectionToOrientation(pivotDir));
            var soughtDir = lookAtPivot ? Vector3.Normalize(pivotLocal - soughtLocal) : forward;

            var soughtQuat = DirectionToOrientation(soughtDir);
            var prevLocal = initialized ? RebaseToBlock(LocalPosition, ViewerCellId, target.CellId) : soughtLocal;

            // retail: CameraManager::UpdateCamera moves the camera by min(1, 10 * stiffness * dt) of the way once per physics step, then collides it.
            // Drawn frames are shorter, so walls and settling are judged by the step: a shorter sweep can end past the wall that stops the step.
            var stepLocal = soughtLocal;
            var stepShare = 1f;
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
                var effectiveStiffness = mapMode || Offset.Z <= -1.8f ? 1f : Stiffness;
                var alpha = BlendShare(effectiveStiffness, dt);
                var stepAlpha = BlendShare(effectiveStiffness, MathF.Max(dt, PhysicsConstants.MinQuantum));
                blendedLocal = inHead || alpha >= 1f ? soughtLocal : Vector3.Lerp(prevLocal, soughtLocal, alpha);
                blendedOrientation = alpha >= 1f ? soughtQuat : Quaternion.Slerp(realizedOrientation, soughtQuat, alpha);
                if (!inHead && stepAlpha < 1f)
                {
                    stepLocal = Vector3.Lerp(prevLocal, soughtLocal, stepAlpha);
                    stepShare = alpha / stepAlpha;
                }
                if (!inHead
                    && Vector3.DistanceSquared(stepLocal, prevLocal) < SettleDistance * SettleDistance
                    && CloseRotation(stepAlpha >= 1f ? soughtQuat : Quaternion.Slerp(realizedOrientation, soughtQuat, stepAlpha), realizedOrientation, SettleRotation))
                {
                    stepLocal = blendedLocal = prevLocal;
                    blendedOrientation = realizedOrientation;
                }
            }

            realizedOrientation = blendedOrientation;
            SweepViewer(target.CellId, world, pivotLocal, stepLocal, soughtQuat, out var resolvedLocal, out var resolvedCell);
            if (blendedLocal != stepLocal)
            {
                var stepEnd = RebaseToBlock(resolvedLocal, resolvedCell, target.CellId);
                if (Vector3.DistanceSquared(stepEnd, stepLocal) >= SettleDistance * SettleDistance)
                    blendedLocal = Vector3.Lerp(prevLocal, stepEnd, stepShare);
                SweepViewer(target.CellId, world, pivotLocal, blendedLocal, soughtQuat, out resolvedLocal, out resolvedCell);
            }

            ViewerCellId = resolvedCell;
            LocalPosition = resolvedLocal;
            Position = DatWorldCollision.ToWorldSpace(ViewerCellId, LocalPosition);
            DistanceToPivot = Vector3.Distance(RebaseToBlock(LocalPosition, ViewerCellId, target.CellId), pivotLocal);
            Forward = Vector3.Normalize(Vector3.Transform(Vector3.UnitY, realizedOrientation));
            Up = Vector3.UnitZ;
        }

        private static float BlendShare(float stiffness, float dt)
        {
            return stiffness > 0.9998f ? 1f : Math.Clamp(10f * stiffness * dt, 0f, 1f);
        }

        /// <summary>
        /// Sweeps the camera's sphere from the pivot and returns where it stops, in the block of the cell it stops in.
        /// </summary>
        private void SweepViewer(uint pivotCell, IWorldCollision world, Vector3 pivotLocal, Vector3 endLocal, Quaternion orientation, out Vector3 resolvedLocal, out uint resolvedCell)
        {
            resolvedCell = pivotCell;
            resolvedLocal = endLocal;
            if (LocalViewerSweep != null)
            {
                if (LocalViewerSweep(pivotCell, pivotLocal, endLocal, orientation, PhysicsConstants.ViewerSphereRadius, out var realizedLocal, out var realizedCell))
                {
                    resolvedLocal = realizedLocal;
                    if (realizedCell != 0)
                        resolvedCell = realizedCell;
                }
            }
            else if (CustomViewerSweep != null)
            {
                var pivotWorld = DatWorldCollision.ToWorldSpace(pivotCell, pivotLocal);
                var endWorld = DatWorldCollision.ToWorldSpace(pivotCell, endLocal);
                if (CustomViewerSweep(pivotWorld, endWorld, orientation, PhysicsConstants.ViewerSphereRadius, out var realizedWorld, out var realizedCell))
                {
                    if (realizedCell != 0)
                        resolvedCell = realizedCell;
                    resolvedLocal = realizedWorld - DatWorldCollision.ToWorldSpace(resolvedCell, Vector3.Zero);
                }
            }
            else if (world != null)
            {
                if (world.SweepViewer(pivotCell, pivotLocal, endLocal, orientation, PhysicsConstants.ViewerSphereRadius, out var realizedLocal, out var realizedCell))
                    resolvedLocal = realizedLocal;
                if (realizedCell != 0)
                {
                    resolvedLocal = RebaseToBlock(resolvedLocal, pivotCell, realizedCell);
                    resolvedCell = realizedCell;
                }
            }
        }

        /// <summary>
        /// retail: CameraManager::UpdateCamera: while the player moves, the camera follows their forward laid onto the ground, or onto the plane
        /// of their flight, by the velocity averaged over five frames.
        /// </summary>
        private bool TryGetSlopeForward(PhysicsBody target, out Vector3 slopeForward)
        {
            slopeForward = default;
            Array.Copy(velocities, 1, velocities, 0, velocities.Length - 1);
            velocities[velocities.Length - 1] = target.Velocity;
            velocityCount = Math.Min(velocityCount + 1, velocities.Length);

            var sum = Vector3.Zero;
            foreach (var velocity in velocities)
                sum += velocity;
            var average = sum / velocityCount;
            if (average.LengthSquared() < 4e-8f)
                return false;

            var heading = Vector3.Normalize(average);
            if (MathF.Abs(heading.X) < 2e-4f || MathF.Abs(heading.Y) < 2e-4f)
                return false;

            var normal = target.ContactPlaneNormal;
            if (!target.InContact)
                normal = Vector3.Transform(Vector3.UnitZ, DirectionToOrientation(Vector3.Normalize(heading with { Z = heading.Z * 0.1f })));

            var forward = Vector3.Transform(Vector3.UnitY, target.Orientation);
            var projected = forward - Vector3.Dot(forward, normal) * normal;
            if (projected.LengthSquared() < 1e-6f)
                return false;

            slopeForward = Vector3.Normalize(projected);
            return true;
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
