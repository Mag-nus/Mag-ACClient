using System;
using System.Numerics;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// Smoothly interpolates an entity's world position and orientation between discrete server updates, snapping on teleports or large jumps.
    /// </summary>
    public sealed class EntityInterpolator
    {
        public const float DefaultDuration = 0.15f;
        public const float DefaultSnapDistance = 24f;

        private bool initialized;
        private ushort lastTeleportSequence;
        private ushort lastPositionSequence;
        private Vector3 fromOrigin;
        private Quaternion fromOrientation = Quaternion.Identity;
        private Vector3 targetOrigin;
        private Quaternion targetOrientation = Quaternion.Identity;
        private float elapsed;
        private float duration = DefaultDuration;

        public Vector3 CurrentOrigin { get; private set; }
        public Quaternion CurrentOrientation { get; private set; } = Quaternion.Identity;
        public Vector3 Velocity { get; set; }
        public Vector3 AngularVelocity { get; set; }
        public float SnapDistance { get; set; } = DefaultSnapDistance;

        public void SetTarget(Vector3 origin, Quaternion orientation, ushort positionSequence, ushort teleportSequence, float blendDuration = DefaultDuration)
        {
            orientation = Quaternion.Normalize(orientation);

            if (!initialized || teleportSequence != lastTeleportSequence || Vector3.DistanceSquared(CurrentOrigin, origin) > SnapDistance * SnapDistance)
            {
                initialized = true;
                lastTeleportSequence = teleportSequence;
                lastPositionSequence = positionSequence;
                fromOrigin = targetOrigin = CurrentOrigin = origin;
                fromOrientation = targetOrientation = CurrentOrientation = orientation;
                elapsed = 0f;
                duration = 0f;
                return;
            }

            if (positionSequence == lastPositionSequence && origin == targetOrigin && orientation == targetOrientation)
                return;

            lastPositionSequence = positionSequence;
            fromOrigin = CurrentOrigin;
            fromOrientation = CurrentOrientation;
            targetOrigin = origin;
            targetOrientation = orientation;
            elapsed = 0f;
            duration = Math.Clamp(blendDuration, 0.01f, 0.5f);
        }

        public void Update(float dt)
        {
            if (!initialized || dt <= 0f)
                return;

            if (duration > 0f && elapsed < duration)
            {
                elapsed = MathF.Min(elapsed + dt, duration);
                var t = elapsed / duration;
                CurrentOrigin = Vector3.Lerp(fromOrigin, targetOrigin, t);
                CurrentOrientation = Quaternion.Slerp(fromOrientation, targetOrientation, t);
                return;
            }

            if (Velocity != Vector3.Zero)
                CurrentOrigin += Velocity * dt;

            if (AngularVelocity != Vector3.Zero)
            {
                var speed = AngularVelocity.Length();
                if (speed > 1e-5f)
                {
                    var deltaRot = Quaternion.CreateFromAxisAngle(AngularVelocity / speed, speed * dt);
                    CurrentOrientation = Quaternion.Normalize(Quaternion.Concatenate(deltaRot, CurrentOrientation));
                }
            }
        }
    }
}
