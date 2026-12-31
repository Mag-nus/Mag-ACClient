using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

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

        /// <summary>
        /// Persistent DefaultScript ID on SetupModel sky/weather objects (e.g. rain/snow particle emitters), or 0.
        /// </summary>
        public uint DefaultScriptId;

        /// <summary>
        /// Default sound table on SetupModel sky/weather objects, or 0.
        /// </summary>
        public uint DefaultSoundTableId;

        /// <summary>
        /// Local part placement frames on SetupModel sky/weather objects so particle emitters attach to setup part origins.
        /// </summary>
        public (Vector3 Origin, Quaternion Orientation)[] LocalPartPoses;
    }

    /// <summary>
    /// What the sky object at an index was last set to, which retail keeps on the object itself.
    /// </summary>
    public record struct SkyObjectLook(uint ModelId, uint Properties, float Transparent, float Luminosity, float MaxBright);

    public static class SkyBuilder
    {
        /// <param name="looks">The sky objects' last values, kept by the caller from one call to the next.</param>
        public static List<SkyPiece> Get(RegionDesc region, int dayGroup, float t, List<SkyObjectLook> looks = null)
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
                var (i, next, f) = SkyState.FindTimeOfDayInterval(times, t);
                var a = times[i];
                var b = times[next];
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

            if (looks != null)
            {
                if (looks.Count > models.Length)
                    looks.RemoveRange(models.Length, looks.Count - models.Length);
                while (looks.Count < models.Length)
                    looks.Add(default);

                // retail: GameSky::UseTime sets only what the time of day gives, on an object that lasts while its model and properties do
                for (var i = 0; i < models.Length; i++)
                {
                    var last = looks[i];
                    var properties = group.SkyObjects[i].Properties;
                    if (last.ModelId == models[i] && last.Properties == properties && models[i] != 0)
                    {
                        if (transparent[i] < 0f)
                            transparent[i] = last.Transparent;
                        if (luminosity[i] <= 0f)
                            luminosity[i] = last.Luminosity;
                        if (maxBright[i] <= 0f)
                            maxBright[i] = last.MaxBright;
                    }
                    looks[i] = new SkyObjectLook(models[i], properties, transparent[i], luminosity[i], maxBright[i]);
                }
            }

            for (var i = 0; i < group.SkyObjects.Count; i++)
            {
                if (models[i] == 0)
                    continue;

                // retail: GameSky::MakeObject makes a see-through object too, so its script still runs
                var (scriptId, soundTableId, partPoses) = ResolveSetupScript(models[i]);
                if (transparent[i] >= 100f && scriptId == 0)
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
                    Properties = o.Properties,
                    DefaultScriptId = scriptId,
                    DefaultSoundTableId = soundTableId,
                    LocalPartPoses = partPoses
                });
            }

            return pieces;
        }

        /// <summary>
        /// Reads SetupModel.DefaultScript and placement frames for weather/sky Setup IDs (0x0200xxxx), matching retail GameSky::MakeObject -> CPhysicsObj::makeObject.
        /// </summary>
        public static (uint ScriptId, uint SoundTableId, (Vector3 Origin, Quaternion Orientation)[] LocalPartPoses) ResolveSetupScript(uint modelId)
        {
            if ((modelId & 0xFF000000u) != 0x02000000u || DatManager.PortalDat == null || !DatManager.PortalDat.AllFiles.ContainsKey(modelId))
                return (0u, 0u, null);

            var setup = DatManager.PortalDat.ReadFromDat<SetupModel>(modelId);
            if (setup == null || setup.DefaultScript == 0)
                return (0u, 0u, null);

            if (!setup.PlacementFrames.TryGetValue((int)Placement.Resting, out var placement))
                setup.PlacementFrames.TryGetValue(0, out placement);

            (Vector3 Origin, Quaternion Orientation)[] partPoses = null;
            if (placement != null && placement.AnimFrame.Frames.Count > 0)
            {
                partPoses = new (Vector3, Quaternion)[placement.AnimFrame.Frames.Count];
                for (var i = 0; i < partPoses.Length; i++)
                {
                    var pf = placement.AnimFrame.Frames[i];
                    partPoses[i] = (pf.Origin, pf.Orientation);
                }
            }

            return (setup.DefaultScript, setup.DefaultSoundTable, partPoses);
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
