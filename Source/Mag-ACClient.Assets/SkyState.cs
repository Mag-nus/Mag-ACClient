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
        public bool FogEnabled = true;

        /// <summary>
        /// The client's own lighting before any sky has been set (landscape lighting constructed with ambient 0.4 and sun (1.2, 0, 0.5)).
        /// </summary>
        public static SkyState Default => new SkyState();

        /// <summary>
        /// Retail D3D9 default indoor fog state before any exterior sky has drawn (0x00AAAAAA, 400..2000 m, disabled).
        /// </summary>
        public static SkyState DefaultIndoorFog => new SkyState
        {
            AmbientLevel = 0.2f,
            AmbientColor = Vector3.One,
            SunVector = -Vector3.UnitZ,
            SunColor = Vector3.One,
            FogStart = 400f,
            FogEnd = 2000f,
            FogColor = new Vector3(0xAA / 255f),
            FogEnabled = false
        };

        /// <summary>
        /// Retail GameTime::CalcDayBegin (0x5A7510) + SkyDesc::CalcPresentDayGroup (0x501990): resolves the current day group index and 0..1 day phase from synchronized server time.
        /// </summary>
        public static (int DayGroup, float TimeOfDay) ComputeDayGroupAndPhase(RegionDesc region, double gameTime)
        {
            var groupCount = region?.SkyInfo?.DayGroups?.Count ?? 0;
            var gt = region?.GameTime;
            if (groupCount <= 0 || gt == null || gt.DayLength <= 0f)
                return (0, 0.5f);

            var shifted = gameTime + gt.ZeroTimeOfYear;
            var dayIndex = (long)Math.Floor(shifted / gt.DayLength);
            var phase = (float)((shifted - dayIndex * (double)gt.DayLength) / gt.DayLength);
            phase = Math.Clamp(phase, 0f, 1f - 1e-6f);

            var absDay = unchecked((uint)((long)gt.ZeroYear * gt.DaysPerYear + dayIndex));
            var hash = unchecked(absDay * 0x6A42FDB2u - 0x7541E9AEu);
            var dayGroup = (int)(((ulong)hash * (ulong)groupCount) >> 32);
            return (dayGroup, phase);
        }

        /// <summary>
        /// Retail DayGroup::GetTimeOfDay (0x501530): picks the last key at or before timeOfDay (first interval before times[0], last key wraps to times[0] at 1.0).
        /// </summary>
        internal static (int BeforeIndex, int AfterIndex, float Factor) FindTimeOfDayInterval(System.Collections.Generic.IReadOnlyList<ACE.DatLoader.Entity.SkyTimeOfDay> times, float timeOfDay)
        {
            var last = times.Count - 1;
            var i = 0;
            while (i < last && timeOfDay >= times[i + 1].Begin)
                i++;

            var next = i == last ? 0 : i + 1;
            var nextBegin = i == last ? 1f : times[next].Begin;
            var span = nextBegin - times[i].Begin;
            var f = span > 1e-6f ? (timeOfDay - times[i].Begin) / span : 0f;
            return (i, next, f);
        }

        public static SkyState Get(RegionDesc region, int dayGroup, float timeOfDay, SkyState previousFog = null, float? lightingTimeOfDay = null)
        {
            var times = region.SkyInfo.DayGroups[dayGroup].SkyTime;
            var state = new SkyState();
            if (times.Count == 0)
            {
                state.AmbientLevel = 0.3f;
                state.SunVector = new Vector3(0.5f, 0f, 0.8f);
                return state;
            }

            // Retail /day (PersistentAtDay) overrides only sun/ambient at noon while fog still samples live day phase (LScape::UseTime 0x5062E0).
            var (lightIdx, lightNext, lightF) = FindTimeOfDayInterval(times, lightingTimeOfDay ?? timeOfDay);
            var la = times[lightIdx];
            var lb = times[lightNext];

            static float Lerp(float x, float y, float t) => x + (y - x) * t;

            var bright = Lerp(la.DirBright, lb.DirBright, lightF);
            var pitch = Lerp(la.DirPitch, lb.DirPitch, lightF) * Math.PI / 180;
            var heading = Lerp(la.DirHeading, lb.DirHeading, lightF) * Math.PI / 180;
            state.SunVector = new Vector3(bright * (float)(Math.Sin(heading) * Math.Cos(pitch)), bright * (float)(Math.Cos(heading) * Math.Cos(pitch)), bright * (float)Math.Sin(pitch));
            state.SunColor = LerpColor(la.DirColor, lb.DirColor, lightF);
            state.AmbientLevel = Math.Max(Lerp(la.AmbBright, lb.AmbBright, lightF), 0.2f);
            state.AmbientColor = LerpColor(la.AmbColor, lb.AmbColor, lightF);

            var (fogIdx, fogNext, fogF) = lightingTimeOfDay.HasValue
                ? FindTimeOfDayInterval(times, timeOfDay)
                : (lightIdx, lightNext, lightF);
            var fa = times[fogIdx];
            var fb = times[fogNext];

            if (fa.WorldFog != 0 && fb.WorldFog != 0)
            {
                state.FogStart = Lerp(fa.MinWorldFog, fb.MinWorldFog, fogF);
                state.FogEnd = Lerp(fa.MaxWorldFog, fb.MaxWorldFog, fogF);
                state.FogColor = LerpColor(fa.WorldFogColor, fb.WorldFogColor, fogF);
                state.FogEnabled = true;
            }
            else if (previousFog != null && previousFog.FogEnabled && previousFog.FogEnd > 0f)
            {
                // Retail keeps the last drawn device fog across intervals where either keyframe disables fog.
                state.FogStart = previousFog.FogStart;
                state.FogEnd = previousFog.FogEnd;
                state.FogColor = previousFog.FogColor;
                state.FogEnabled = true;
            }
            else
                state.FogEnabled = false;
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
                FogColor = fogColor,
                FogEnabled = fogEnd > 0f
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
