using System;

namespace Mag_ACClient.Physics
{
    /// <summary>
    /// Retail movement, burden, run-rate, and jump formulas (matches retail client and ACE server rules).
    /// </summary>
    public static class MovementRules
    {
        public static float GetBurdenCapacity(uint strength, uint encumberAugs = 0, int strengthBonus = 0)
        {
            var effectiveStrength = (long)strength + strengthBonus;
            if (effectiveStrength <= 0)
                return 0f;

            return (150u + Math.Min(encumberAugs * 30u, 150u)) * effectiveStrength;
        }

        public static float GetLoadMod(float load)
        {
            if (load < 1.0f)
                return 1.0f;
            if (load < 2.0f)
                return 2.0f - load;
            return 0.0f;
        }

        /// <summary>
        /// Retail get_run_rate: returns 4.5 at exact skill 800, otherwise ((skill / (skill + 200)) * 11 * loadMod + 4) / (scale * rateDivisor) / 4.
        /// </summary>
        public static float GetRunRate(float load, uint runSkill, float scale = 1.0f, float rateDivisor = 1.0f)
        {
            if (scale <= 0f)
                scale = 1f;
            if (rateDivisor <= 0f)
                rateDivisor = 1f;

            var s = (float)runSkill;
            if (s == 800.0f)
                return 4.5f;

            var loadMod = GetLoadMod(load);
            return ((s / (s + 200.0f)) * 11.0f * loadMod + 4.0f) / (scale * rateDivisor) / 4.0f;
        }

        /// <summary>
        /// Retail jump height in meters (computed in double precision with 0.35 m floor applied last).
        /// </summary>
        public static double GetJumpHeight(float load, uint jumpSkill, float extent, float scale = 1.0f, float heightDivisor = 1.0f)
        {
            if (scale <= 0f)
                scale = 1f;
            if (heightDivisor <= 0f)
                heightDivisor = 1f;

            var clampedExtent = Math.Clamp((double)extent, 0.001, 1.0);
            var s = (double)jumpSkill;
            var h = ((s / (s + 1300.0)) * 22.2 + 0.05) * GetLoadMod(load) * clampedExtent / (scale * heightDivisor);
            return Math.Max(h, 0.35);
        }

        public static float GetJumpVelocity(float load, uint jumpSkill, float extent, float scale = 1.0f, float heightDivisor = 1.0f) =>
            (float)Math.Sqrt(GetJumpHeight(load, jumpSkill, extent, scale, heightDivisor) * (-2.0 * PhysicsConstants.Gravity));

        public static int GetJumpStaminaCost(float load, float extent)
        {
            var clampedExtent = Math.Clamp((double)extent, 0.001, 1.0);
            return (int)Math.Ceiling((load + 0.5) * clampedExtent * 8.0 + 2.0);
        }

        /// <summary>
        /// Computes local-space forward/strafe velocity (m/s) and yaw angular velocity (rad/s) from directional input and run state.
        /// </summary>
        public static (float ForwardSpeed, float StrafeSpeed, float YawOmega) ComputeLocalSpeeds(
            int forwardInput,
            int strafeInput,
            int turnInput,
            bool running,
            float runRate)
        {
            var fwd = 0f;
            if (forwardInput > 0)
                fwd = running ? PhysicsConstants.RunBaseSpeed * runRate : PhysicsConstants.WalkSpeed;
            else if (forwardInput < 0)
                fwd = PhysicsConstants.WalkSpeed * PhysicsConstants.BackwardsMultiplier * (running ? runRate : 1f);

            var strafe = 0f;
            if (strafeInput != 0)
            {
                var mult = PhysicsConstants.SidestepMultiplier;
                if (running)
                    mult = MathF.Min(mult * runRate, PhysicsConstants.SidestepRunClamp);
                strafe = strafeInput * PhysicsConstants.SidestepBaseSpeed * mult;
            }

            // Retail CMotionInterp::get_state_velocity caps combined horizontal run speed at 4.0 * runRate.
            if (running && forwardInput != 0 && strafeInput != 0)
            {
                var maxSpeed = PhysicsConstants.RunBaseSpeed * runRate;
                var lenSq = fwd * fwd + strafe * strafe;
                if (lenSq > maxSpeed * maxSpeed)
                {
                    var factor = maxSpeed / MathF.Sqrt(lenSq);
                    fwd *= factor;
                    strafe *= factor;
                }
            }

            var omega = -turnInput * PhysicsConstants.TurnBaseOmega * (running ? PhysicsConstants.TurnRunMultiplier : 1f);
            return (fwd, strafe, omega);
        }
    }
}
