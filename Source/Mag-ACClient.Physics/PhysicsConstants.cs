using System;

namespace Mag_ACClient.Physics
{
    /// <summary>
    /// Retail and ACE physics constants (meters, seconds, radians).
    /// </summary>
    public static class PhysicsConstants
    {
        public const float Epsilon = 0.0002f;
        public const float EpsilonSq = Epsilon * Epsilon;
        public const float Gravity = -9.8f;
        public const float DefaultFriction = 0.95f;
        public const float SledLowFriction = 0.2f;
        public const float SledMinSpeedSq = 1.5625f;
        public const float SledFastSpeedSq = 6.25f;
        public const float SledSlopeCos = 0.9848077f; // cos(10 deg)

        public const float MaxVelocity = 50.0f;
        public const float MaxVelocitySq = MaxVelocity * MaxVelocity;
        public const float SmallVelocity = 0.25f;
        public const float SmallVelocitySq = SmallVelocity * SmallVelocity;

        public const float MinQuantum = 1.0f / 30.0f;
        public const float MaxQuantum = 0.2f;
        public const float HugeQuantum = 2.0f;

        public const float FloorZ = 0.66417415f;
        public const float LandingZ = 0.0871557f;
        public const float DefaultStepHeight = 0.04f;
        public const float DefaultPlayerStepUp = 0.6f;
        public const float DefaultPlayerStepDown = 1.5f;
        public const float DefaultPlayerRadius = 0.35f;
        public const float DefaultPlayerHeight = 1.8f;
        public const float ViewerSphereRadius = 0.3f;

        public const float BlockLength = 192.0f;
        public const float CellLength = 24.0f;
        public const int CellsPerSide = 8;

        public const float WaterDepthEntirely = 0.9f;
        public const float WaterDepthPartially = 0.45f;
        public const float WaterDepthSolid = 0.1f;

        public const float WalkSpeed = 3.12f;
        public const float RunBaseSpeed = 4.0f;
        public const float SidestepBaseSpeed = 1.25f;
        public const float SidestepMultiplier = 1.248f;
        public const float SidestepRunClamp = 3.0f;
        public const float BackwardsMultiplier = -0.65f;
        public const float TurnBaseOmega = 1.5f;
        public const float TurnRunMultiplier = 1.5f;
    }
}
