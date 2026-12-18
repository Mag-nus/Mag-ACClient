using System;
using System.Numerics;

namespace Mag_ACClient.Audio
{
    /// <summary>
    /// Retail 3D sound attenuation and stereo pan (flat &lt;= 5 m, 25*vol/d^2 past 5 m, dropped below -50 dB).
    /// </summary>
    public static class SpatialAttenuation
    {
        public const float FlatRadius = 5.0f;
        public const float MinDecibels = -50.0f;

        /// <summary>
        /// Computes retail linear gain in [0, 1] for a sound at <paramref name="distance"/> meters, or 0 if culled below -50 dB.
        /// </summary>
        public static float ComputeGain(float distance, float volume, float categoryVolume = 1.0f)
        {
            var cat = Math.Clamp(categoryVolume, 0f, 1f);
            if (volume <= 0f || cat <= 0f)
                return 0f;

            var a = distance <= FlatRadius ? MathF.Min(1f, volume) : MathF.Min(1f, 25f * volume / (distance * distance));
            a *= cat;
            if (a <= 1e-6f)
                return 0f;

            var db = MathF.Ceiling(20f * MathF.Log10(a));
            if (db < MinDecibels)
                return 0f;

            return MathF.Pow(10f, db / 20f);
        }

        /// <summary>
        /// Computes retail stereo pan in dB [-15, 15] (0 inside 5 m; positive = right, negative = left).
        /// </summary>
        public static int ComputePanDb(Vector3 listenerPos, float listenerHeadingRad, Vector3 sourcePos)
        {
            // Retail uses source-to-listener delta (listener - source) in atten.rs.
            var delta = listenerPos - sourcePos;
            var dist = delta.Length();
            if (Math.Abs((int)dist) < 5)
                return 0;

            var bearing = MathF.Atan2(delta.X, delta.Y);
            var pan = (int)(-15f * MathF.Sin(bearing - listenerHeadingRad));
            return Math.Clamp(pan, -15, 15);
        }
    }
}
