using System;
using System.Numerics;

namespace Mag_ACClient.Physics
{
    /// <summary>
    /// Retail third-person and first-person follow camera (pivot 1.5 m, offset (0, -2.75, 0.825), stiffness 0.45, sphere pull-in 0.3 m).
    /// </summary>
    public sealed class FollowCamera
    {
        public static readonly Vector3 PivotOffset = new Vector3(0f, 0f, 1.5f);
        public static readonly Vector3 DefaultThirdPersonOffset = new Vector3(0f, -2.75f, 0.825f);
        public static readonly Vector3 InHeadOffset = new Vector3(0f, 0.18f, 0f);
        public const float DefaultStiffness = 0.45f;
        public const float MinDistance = 0.5f;
        public const float MaxDistance = 10.0f;

        private bool initialized;

        public bool FirstPerson { get; set; }
        public float Distance { get; private set; } = DefaultThirdPersonOffset.Length();
        public float PitchOffset { get; private set; } = MathF.Atan2(-DefaultThirdPersonOffset.Z, -DefaultThirdPersonOffset.Y);
        public float YawOffset { get; set; }
        public Vector3 Position { get; private set; }
        public Vector3 Forward { get; private set; } = Vector3.UnitY;
        public Vector3 Up { get; private set; } = Vector3.UnitZ;

        public void Zoom(float delta)
        {
            Distance = Math.Clamp(Distance + delta, MinDistance, MaxDistance);
        }

        public void AdjustPitch(float deltaRadians)
        {
            var limit = FirstPerson ? 0.927f : 1.35f; // ~sin(0.8) in first person
            PitchOffset = Math.Clamp(PitchOffset + deltaRadians, -limit, limit);
        }

        public void Update(PhysicsBody target, IWorldCollision world, float dt)
        {
            var pivot = target.WorldOrigin + PivotOffset * target.Scale;
            var heading = Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, YawOffset), target.Orientation);

            Vector3 desiredPos;
            Vector3 lookDir;
            if (FirstPerson)
            {
                desiredPos = pivot + Vector3.Transform(InHeadOffset * target.Scale, target.Orientation);
                var localDir = new Vector3(0f, MathF.Cos(PitchOffset), MathF.Sin(PitchOffset));
                lookDir = Vector3.Normalize(Vector3.Transform(localDir, heading));
            }
            else
            {
                var cosPitch = MathF.Cos(PitchOffset);
                var sinPitch = MathF.Sin(PitchOffset);
                var localOffset = new Vector3(0f, -Distance * cosPitch, -Distance * sinPitch);
                var rawPos = pivot + Vector3.Transform(localOffset, heading);

                if (world != null)
                {
                    var blockOrigin = DatWorldCollision.ToWorldSpace(target.CellId, Vector3.Zero);
                    if (world.RaycastWorld(target.CellId, pivot - blockOrigin, rawPos - blockOrigin, PhysicsConstants.ViewerSphereRadius, out var hitFrac))
                        rawPos = Vector3.Lerp(pivot, rawPos, hitFrac);
                }

                desiredPos = rawPos;
                var toPivot = pivot - desiredPos;
                lookDir = toPivot.LengthSquared() > 1e-6f ? Vector3.Normalize(toPivot) : Vector3.Transform(Vector3.UnitY, heading);
            }

            if (!initialized || FirstPerson || dt <= 0f)
            {
                Position = desiredPos;
                initialized = true;
            }
            else
            {
                var alpha = 1f - MathF.Pow(1f - DefaultStiffness, MathF.Min(dt * 30f, 10f));
                Position = Vector3.Lerp(Position, desiredPos, alpha);
            }

            Forward = lookDir;
            Up = Vector3.UnitZ;
        }
    }
}
