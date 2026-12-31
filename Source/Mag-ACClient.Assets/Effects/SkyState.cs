using System;
using System.Numerics;

using ACE.DatLoader.FileTypes;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// Retail <c>LScape::m_override_*</c> state driven by <c>CPlayerSystem::Handle_Admin__Environs</c> (PlayerSystem.c:728-855)
    /// and blended per tick in <c>LScape::UseTime</c> (LScape.c:969-1035).
    /// </summary>
    public struct SkyOverrideState
    {
        public bool Enabled;
        public float Transition;
        public float AmbientLevel;
        public uint AmbientColor;
        public float FogMin;
        public float FogMax;
        public uint FogColor;
        public bool RadarBlank;

        /// <summary>
        /// Maps a retail <c>EnvironChangeType</c> integer to its exact <c>LScape</c> override state, or null for sound-only codes (101..124).
        /// </summary>
        public static SkyOverrideState? FromEnvironChange(int environOption) => environOption switch
        {
            0 => new SkyOverrideState { Enabled = false },
            1 => new SkyOverrideState { Enabled = true, AmbientLevel = 0.4f, AmbientColor = 0x64960000u, FogMin = 0f, FogMax = 50f, FogColor = 0x64960000u },
            2 => new SkyOverrideState { Enabled = true, AmbientLevel = 0.3f, AmbientColor = 0x64320096u, FogMin = 0f, FogMax = 50f, FogColor = 0x64320096u },
            3 => new SkyOverrideState { Enabled = true, AmbientLevel = 0.4f, AmbientColor = 0x64646464u, FogMin = 0f, FogMax = 30f, FogColor = 0x64646464u },
            4 => new SkyOverrideState { Enabled = true, AmbientLevel = 0.3f, AmbientColor = 0x641E6400u, FogMin = 0f, FogMax = 50f, FogColor = 0x641E6400u },
            5 => new SkyOverrideState { Enabled = true, AmbientLevel = 0.8f, AmbientColor = 0x64969696u, FogMin = 0f, FogMax = 40f, FogColor = 0x64000000u },
            6 => new SkyOverrideState { Enabled = true, AmbientLevel = 0.8f, AmbientColor = 0x64969696u, FogMin = 0f, FogMax = 40f, FogColor = 0x64000000u, RadarBlank = true },
            9999 => new SkyOverrideState { Enabled = true, AmbientLevel = 0.4f, AmbientColor = 0x32646464u, FogMin = 0f, FogMax = 30f, FogColor = 0x64646464u },
            _ => null
        };

        /// <summary>
        /// Advances retail <c>m_override_transition</c>, once for each update of the fog and once for each update of the lighting.
        /// </summary>
        public void Advance()
        {
            if (Enabled)
                Transition = MathF.Min(1f, Transition + 0.04f);
        }
    }

    public readonly record struct GameDateTimeInfo(string DateString, string TimeString, string SeasonName, int Year, int DayOfSeason);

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
        /// <summary>Whether the times of day around this one have fog of their own.</summary>
        public bool HasWorldFog;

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
        /// Retail <c>GameTime::CalcDayBegin</c> + <c>CalcTimeOfDay</c> + <c>GetDateTimeString</c> (GameTime.c:59-195):
        /// formats Dereth's calendar date (<c>"Season Day, Year YearSpec"</c>) and time-of-day label.
        /// </summary>
        public static GameDateTimeInfo FormatGameDateTime(RegionDesc region, double gameTime)
        {
            var gt = region?.GameTime;
            if (gt == null || gt.DayLength <= 0f || gt.DaysPerYear <= 0)
                return new GameDateTimeInfo(string.Empty, string.Empty, string.Empty, 0, 1);

            var yearLength = (double)gt.DayLength * gt.DaysPerYear;
            var totalTime = gameTime + gt.ZeroTimeOfYear;
            var yearOffset = (long)Math.Floor(totalTime / yearLength);
            var offsetInYear = totalTime - yearOffset * yearLength;
            var year = (int)gt.ZeroYear + (int)yearOffset;
            var dayOfYear = (int)Math.Floor(offsetInYear / gt.DayLength);
            var dayPhase = (float)((offsetInYear - dayOfYear * (double)gt.DayLength) / gt.DayLength);

            var seasonIdx = 0;
            if (gt.Seasons != null && gt.Seasons.Count > 1)
                for (var i = 1; i < gt.Seasons.Count; i++)
                {
                    if (dayOfYear < gt.Seasons[i].StartDate)
                        break;
                    seasonIdx = i;
                }

            var seasonName = gt.Seasons != null && seasonIdx < gt.Seasons.Count ? (gt.Seasons[seasonIdx].Name ?? string.Empty) : string.Empty;
            var seasonBegin = gt.Seasons != null && seasonIdx < gt.Seasons.Count ? (int)gt.Seasons[seasonIdx].StartDate : 0;
            var dayOfSeason = dayOfYear - seasonBegin + 1;

            var todIdx = 0;
            if (gt.TimesOfDay != null && gt.TimesOfDay.Count > 1)
                for (var i = 1; i < gt.TimesOfDay.Count; i++)
                {
                    if (dayPhase < gt.TimesOfDay[i].Start)
                        break;
                    todIdx = i;
                }

            var timeStr = gt.TimesOfDay != null && todIdx < gt.TimesOfDay.Count ? (gt.TimesOfDay[todIdx].Name ?? string.Empty) : string.Empty;
            var yearSpec = gt.YearSpec ?? string.Empty;
            var dateStr = string.IsNullOrEmpty(yearSpec)
                ? $"{seasonName} {dayOfSeason}, {year}"
                : $"{seasonName} {dayOfSeason}, {year} {yearSpec}";
            return new GameDateTimeInfo(dateStr, timeStr, seasonName, year, dayOfSeason);
        }

        /// <summary>
        /// Applies the ambient part of retail's <c>LScape::m_override_enabled</c> (LScape.c:969-1035).
        /// </summary>
        public void ApplyAmbientOverride(in SkyOverrideState ov)
        {
            if (!ov.Enabled)
                return;

            AmbientLevel -= (AmbientLevel - ov.AmbientLevel) * ov.Transition;
            AmbientColor = Vector3.Lerp(AmbientColor, ColorToVec3(ov.AmbientColor), ov.Transition);
        }

        /// <summary>
        /// Applies the fog part of retail's <c>LScape::m_override_enabled</c> (LScape.c:969-1035).
        /// </summary>
        public void ApplyFogOverride(in SkyOverrideState ov)
        {
            // retail leaves the fog alone, the override's included, where the time of day has none
            if (!ov.Enabled || !HasWorldFog)
                return;

            FogStart -= (FogStart - ov.FogMin) * ov.Transition;
            FogEnd -= (FogEnd - ov.FogMax) * ov.Transition;
            FogColor = Vector3.Lerp(FogColor, ColorToVec3(ov.FogColor), ov.Transition);
            FogEnabled = true;
        }

        /// <summary>
        /// Takes the sun and ambient light of another state and keeps the fog.
        /// </summary>
        public void CopyLighting(SkyState other)
        {
            AmbientLevel = other.AmbientLevel;
            AmbientColor = other.AmbientColor;
            SunVector = other.SunVector;
            SunColor = other.SunColor;
        }

        private static Vector3 ColorToVec3(uint argb) =>
            new Vector3(((argb >> 16) & 0xFF) / 255f, ((argb >> 8) & 0xFF) / 255f, (argb & 0xFF) / 255f);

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
                state.HasWorldFog = true;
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
