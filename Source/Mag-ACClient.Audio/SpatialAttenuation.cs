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
            // Retail uses source-to-listener delta (listener - source).
            var delta = listenerPos - sourcePos;
            var dist = delta.Length();
            if (Math.Abs((int)dist) < 5)
                return 0;

            var bearing = MathF.Atan2(delta.X, delta.Y);
            var pan = (int)(-15f * MathF.Sin(bearing - listenerHeadingRad));
            return Math.Clamp(pan, -15, 15);
        }

        /// <summary>
        /// Converts a retail DirectSound pan value in dB [-15, 15] into (Left, Right) linear channel gains.
        /// Positive pan attenuates the left channel by 10^(-panDb/20); negative pan attenuates the right channel.
        /// </summary>
        public static (float Left, float Right) ComputePanGains(int panDb)
        {
            var clamped = Math.Clamp(panDb, -15, 15);
            if (clamped == 0)
                return (1f, 1f);

            var atten = MathF.Pow(10f, -MathF.Abs(clamped) / 20f);
            return clamped > 0 ? (atten, 1f) : (1f, atten);
        }

        /// <summary>
        /// Maps a retail DirectSound pan in dB [-15, 15] to a listener-relative OpenAL unit vector (X right, -Z forward)
        /// matching the DirectSound stereo balance curve (dead-center at 0 dB, preserving ~-15 dB on the far ear at full pan).
        /// </summary>
        public static Vector3 ComputeDirectSoundPanPosition(int panDb)
        {
            var clamped = Math.Clamp(panDb, -15, 15);
            if (clamped == 0)
                return new Vector3(0f, 0f, -1f);

            var atten = MathF.Pow(10f, -MathF.Abs(clamped) / 20f);
            var x = MathF.Sign(clamped) * (1f - atten) / (1f + atten);
            var z = -MathF.Sqrt(MathF.Max(0f, 1f - x * x));
            return new Vector3(x, 0f, z);
        }
    }
}
