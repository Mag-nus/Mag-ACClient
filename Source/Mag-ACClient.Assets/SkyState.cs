using System;
using System.Numerics;

using ACE.DatLoader.FileTypes;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// The lighting and fog of one moment of one day group of the region's sky, as the retail client computes them: the two bracketing
    /// times of day are blended, and the sun is a vector whose length is its brightness.
    /// </summary>
    public sealed class SkyState
    {
        public float AmbientLevel = 0.4f;
        public Vector3 AmbientColor = Vector3.One;

        /// <summary>
        /// Points to the sun; its length is the sun's brightness, so a dot product with a normal already carries it.
        /// </summary>
        public Vector3 SunVector = new Vector3(1.2f, 0f, 0.5f);

        public Vector3 SunColor = Vector3.One;

        /// <summary>
        /// Linear fog over the distance from the eye, between these two distances; the end is 0 when the day group has no fog.
        /// </summary>
        public float FogStart;
        public float FogEnd;
        public Vector3 FogColor;

        /// <summary>
        /// The client's own lighting before any sky has been set (landscape lighting constructed with ambient 0.4 and sun (1.2, 0, 0.5)).
        /// </summary>
        public static SkyState Default => new SkyState();

        public static SkyState Get(RegionDesc region, int dayGroup, float timeOfDay)
        {
            var times = region.SkyInfo.DayGroups[dayGroup].SkyTime;
            var state = new SkyState();
            if (times.Count == 0)
            {
                state.AmbientLevel = 0.3f;
                state.SunVector = new Vector3(0.5f, 0f, 0.8f);
                return state;
            }

            // The last entry wraps to the first, with 1.0 as its end.
            var i = 0;
            while (i < times.Count - 1 && timeOfDay >= times[i + 1].Begin)
                i++;

            var a = times[i];
            var b = times[(i + 1) % times.Count];
            var f = i == times.Count - 1 ? (timeOfDay - a.Begin) / (1f - a.Begin) : (timeOfDay - a.Begin) / (b.Begin - a.Begin);

            float Lerp(float x, float y) => x + (y - x) * f;

            var bright = Lerp(a.DirBright, b.DirBright);
            var pitch = Lerp(a.DirPitch, b.DirPitch) * Math.PI / 180;
            var heading = Lerp(a.DirHeading, b.DirHeading) * Math.PI / 180;
            state.SunVector = new Vector3(bright * (float)(Math.Sin(heading) * Math.Cos(pitch)), bright * (float)(Math.Cos(heading) * Math.Cos(pitch)), bright * (float)Math.Sin(pitch));
            state.SunColor = LerpColor(a.DirColor, b.DirColor, f);
            state.AmbientLevel = Math.Max(Lerp(a.AmbBright, b.AmbBright), 0.2f);
            state.AmbientColor = LerpColor(a.AmbColor, b.AmbColor, f);

            if (a.WorldFog != 0 && b.WorldFog != 0)
            {
                state.FogStart = Lerp(a.MinWorldFog, b.MinWorldFog);
                state.FogEnd = Lerp(a.MaxWorldFog, b.MaxWorldFog);
                state.FogColor = LerpColor(a.WorldFogColor, b.WorldFogColor, f);
            }
            return state;
        }

        /// <summary>
        /// The state the retail client held, as the Decal plugin read it: colours as 0xAARRGGBB.
        /// </summary>
        public static SkyState FromMeasured(float ambientLevel, uint ambientColor, Vector3 sunVector, uint sunColor, float fogStart, float fogEnd, Vector3 fogColor)
        {
            return new SkyState
            {
                AmbientLevel = ambientLevel,
                AmbientColor = LerpColor(ambientColor, ambientColor, 0),
                SunVector = sunVector,
                SunColor = LerpColor(sunColor, sunColor, 0),
                FogStart = fogStart,
                FogEnd = fogEnd,
                FogColor = fogColor
            };
        }

        /// <summary>
        /// Per channel, truncated to a byte as the client stores it.
        /// </summary>
        private static Vector3 LerpColor(uint a, uint b, float f)
        {
            float Channel(int shift)
            {
                float x = a >> shift & 0xFF, y = b >> shift & 0xFF;
                return (int)(x + (y - x) * f) / 255f;
            }
            return new Vector3(Channel(16), Channel(8), Channel(0));
        }
    }
}
