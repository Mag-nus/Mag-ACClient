using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.DatLoader.FileTypes;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// One object of the sky at a moment of a day group (the sun, the moon, the stars, the cloud layers): its model, its rotation around the viewer,
    /// how fast its texture scrolls and how it is blended; as the retail client's SkyDesc::GetSky and GameSky::UseTime compute them.
    /// </summary>
    public sealed class SkyPiece
    {
        public uint ModelId;
        public Quaternion Rotation = Quaternion.Identity;
        public Vector2 TexVelocity;

        /// <summary>
        /// Percent, -1 when the day group does not set it.
        /// </summary>
        public float Transparent = -1f;
        public float Luminosity = -1f;
        public float MaxBright = -1f;

        /// <summary>
        /// Drawn after the landscape rather than before it.
        /// </summary>
        public bool After;

        /// <summary>
        /// Bit 4 marks the weather objects (rain, snow, storm layers), which the client only creates when its weather effects are on.
        /// </summary>
        public uint Properties;
        public bool IsWeather => (Properties & 4) != 0;

        /// <summary>
        /// Weather layers without bit 3 sit at z = -120 relative to the eye so rain curtains reach below the horizon.
        /// </summary>
        public bool DropWeather => IsWeather && (Properties & 8) == 0;
    }

    public static class SkyBuilder
    {
        public static List<SkyPiece> Get(RegionDesc region, int dayGroup, float t)
        {
            var group = region.SkyInfo.DayGroups[dayGroup];
            var pieces = new List<SkyPiece>();
            var headings = new float[group.SkyObjects.Count];
            var models = new uint[group.SkyObjects.Count];
            var transparent = new float[group.SkyObjects.Count];
            var luminosity = new float[group.SkyObjects.Count];
            var maxBright = new float[group.SkyObjects.Count];
            for (var i = 0; i < group.SkyObjects.Count; i++)
            {
                var o = group.SkyObjects[i];
                models[i] = o.BeginTime == o.EndTime || (t > o.BeginTime && t < o.EndTime) ? o.DefaultGFXObjectId : 0;
                transparent[i] = luminosity[i] = maxBright[i] = -1f;
            }

            var times = group.SkyTime;
            if (times.Count > 0)
            {
                var i = 0;
                while (i < times.Count - 1 && t >= times[i + 1].Begin)
                    i++;

                var a = times[i];
                var b = times[(i + 1) % times.Count];
                var f = i == times.Count - 1 ? (t - a.Begin) / (1f - a.Begin) : (t - a.Begin) / (b.Begin - a.Begin);
                foreach (var r in a.SkyObjReplace)
                {
                    var index = (int)r.ObjectIndex;
                    if (index >= models.Length)
                        continue;

                    if (r.GFXObjId != 0)
                        models[index] = r.GFXObjId;
                    if (r.Rotate != 0)
                        headings[index] = r.Rotate;

                    SkyObjectReplaceOf(b, r.ObjectIndex, out var rb);
                    if (rb == null)
                        continue;

                    if (r.Transparent >= 0 && rb.Transparent >= 0)
                        transparent[index] = (rb.Transparent - r.Transparent) * f + r.Transparent;
                    if (r.Luminosity > 0 && rb.Luminosity > 0)
                        luminosity[index] = (rb.Luminosity - r.Luminosity) * f + r.Luminosity;
                    if (r.MaxBright > 0 && rb.MaxBright > 0)
                        maxBright[index] = (rb.MaxBright - r.MaxBright) * f + r.MaxBright;
                }
            }

            for (var i = 0; i < group.SkyObjects.Count; i++)
            {
                if (models[i] == 0 || transparent[i] >= 100f)
                    continue;

                var o = group.SkyObjects[i];
                var rotation = o.BeginTime == o.EndTime ? o.BeginAngle : (o.EndAngle - o.BeginAngle) * (t - o.BeginTime) / (o.EndTime - o.BeginTime) + o.BeginAngle;
                var q = Quaternion.Identity;
                if (headings[i] != 0)
                    q = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -headings[i] * MathF.PI / 180f);
                if (rotation != 0)
                    q = Quaternion.Concatenate(q, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -rotation * MathF.PI / 180f));

                pieces.Add(new SkyPiece
                {
                    ModelId = models[i],
                    Rotation = q,
                    TexVelocity = new Vector2(o.TexVelocityX, o.TexVelocityY),
                    Transparent = transparent[i],
                    Luminosity = luminosity[i],
                    MaxBright = maxBright[i],
                    After = (o.Properties & 1) != 0,
                    Properties = o.Properties
                });
            }

            return pieces;
        }

        private static void SkyObjectReplaceOf(ACE.DatLoader.Entity.SkyTimeOfDay time, uint objectIndex, out ACE.DatLoader.Entity.SkyObjectReplace found)
        {
            found = null;
            foreach (var r in time.SkyObjReplace)
            {
                if (r.ObjectIndex == objectIndex)
                {
                    found = r;
                    return;
                }
            }
        }
    }
}
