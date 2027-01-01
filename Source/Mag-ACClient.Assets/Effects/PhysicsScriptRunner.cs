using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.Entity.AnimationHooks;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// Executes retail <see cref="PhysicsScript"/> (0x33) timelines: spawns/stops/destroys <see cref="ParticleEmitter"/>s, triggers visual hooks, and emits audio events.
    /// </summary>
    public sealed class PhysicsScriptRunner
    {
        private sealed class QueuedScript
        {
            public List<PhysicsScriptData> Events;
            public int NextIndex;
            public double StartTime;
        }

        private readonly List<QueuedScript> scripts = new List<QueuedScript>();
        // retail: the FPHooks of CPhysicsObj::CallPES. A script that waits for its time doesn't hold up the ones queued after it.
        private readonly List<(uint ScriptId, double DueTime)> delayedCalls = new List<(uint, double)>();
        private readonly List<ParticleEmitter> emitters = new List<ParticleEmitter>();
        private readonly Func<uint, PhysicsScript> loadScript;
        private readonly Func<uint, ParticleEmitterInfo> loadEmitterInfo;
        private readonly bool ownsHooks;
        private double now;

        public VisualHookState Hooks { get; }
        public IReadOnlyList<ParticleEmitter> Emitters => emitters;
        public bool IsActive => scripts.Count > 0 || delayedCalls.Count > 0 || emitters.Count > 0;

        public void ClearEmitters() => emitters.Clear();

        /// <summary>Whether something that ends by itself is still playing: an emitter that runs until it is told to stop doesn't count.</summary>
        public bool IsPlayingOut => scripts.Count > 0 || emitters.Any(emitter => !emitter.IsEndless);
        /// <summary>Wave and volume (null for a plain SoundHook).</summary>
        public Action<uint, float?> SoundTriggered { get; set; }
        public Action<Sound> SoundTableTriggered { get; set; }
        /// <summary>A hook that changes the object itself and not only its look.</summary>
        public Action<AnimationHook> ObjectHookTriggered { get; set; }

        public PhysicsScriptRunner(Func<uint, PhysicsScript> loadScript = null, Func<uint, ParticleEmitterInfo> loadEmitterInfo = null, VisualHookState sharedHooks = null)
        {
            this.loadScript = loadScript ?? LoadDatScript;
            this.loadEmitterInfo = loadEmitterInfo ?? LoadDatEmitterInfo;
            ownsHooks = sharedHooks == null;
            Hooks = sharedHooks ?? new VisualHookState();
        }

        /// <summary>
        /// Selects a script from a <see cref="PhysicsScriptTable"/> (0x34) by picking the first row with <paramref name="modIntensity"/> &lt;= entry.Mod (retail order).
        /// </summary>
        public static uint ResolveFromTable(PhysicsScriptTable table, PlayScript scriptType, float modIntensity = 0f)
        {
            if (table == null || !table.ScriptTable.TryGetValue((uint)scriptType, out var data) || data.Scripts.Count == 0)
                return 0;

            foreach (var entry in data.Scripts)
                if (modIntensity <= entry.Mod)
                    return entry.ScriptId;

            return 0;
        }

        public bool QueueFromTable(uint scriptTableId, PlayScript scriptType, float modIntensity = 0f)
        {
            if (scriptTableId == 0 || DatManager.PortalDat == null || !DatManager.PortalDat.AllFiles.ContainsKey(scriptTableId))
                return false;

            var table = DatManager.PortalDat.ReadFromDat<PhysicsScriptTable>(scriptTableId);
            var scriptId = ResolveFromTable(table, scriptType, modIntensity);
            return scriptId != 0 && QueueScript(scriptId);
        }

        public bool QueueScript(uint scriptId)
        {
            var script = loadScript(scriptId);
            if (script == null || script.ScriptData.Count == 0)
                return false;

            var ordered = script.ScriptData.OrderBy(d => d.StartTime).ToList();
            var startTime = now;
            // Retail ScriptManager::AddScriptInternal always tail-chains behind any already-queued script.
            if (scripts.Count > 0)
            {
                var last = scripts[scripts.Count - 1];
                var lastEnd = last.StartTime + (last.Events.Count > 0 ? last.Events[last.Events.Count - 1].StartTime : 0.0);
                if (lastEnd > startTime)
                    startTime = lastEnd;
            }
            scripts.Add(new QueuedScript { Events = ordered, NextIndex = 0, StartTime = startTime });
            return true;
        }

        public void Update(
            double dt,
            Vector3 parentOrigin,
            Quaternion parentOrientation,
            bool indoor = false,
            uint cellId = 0,
            Func<int, (Vector3 Origin, Quaternion Orientation)?> getPartPose = null,
            Vector3? viewerOrigin = null,
            bool drawParticles = true,
            bool attached = false,
            Predicate<Vector3> landInView = null)
        {
            if (dt > 0.0)
            {
                now += dt;
                if (ownsHooks)
                    Hooks.Advance((float)dt);
            }

            // retail: CPhysicsObj::UpdateChild plays the scripts of an attached object, but process_hooks, which ends the wait of a call, isn't run for it.
            if (!attached)
                for (var i = delayedCalls.Count - 1; i >= 0; i--)
                    if (delayedCalls[i].DueTime <= now)
                    {
                        var scriptId = delayedCalls[i].ScriptId;
                        delayedCalls.RemoveAt(i);
                        QueueScript(scriptId);
                    }

            // Process queued scripts in FIFO order so co-due scripts and pause==0 CallPESHook children fire in retail order on the same frame.
            for (var i = 0; i < scripts.Count;)
            {
                var q = scripts[i];
                while (q.NextIndex < q.Events.Count && q.StartTime + q.Events[q.NextIndex].StartTime <= now + 1e-6)
                {
                    FireHook(q.Events[q.NextIndex].Hook, indoor, cellId);
                    q.NextIndex++;
                }

                if (q.NextIndex >= q.Events.Count)
                    scripts.RemoveAt(i);
                else
                    i++;
            }

            // retail: CPhysicsObj::ShouldDrawParticles also asks whether the object's cell is in view, which an indoor cell always is
            var cellInView = indoor || landInView == null || emitters.Count == 0 || landInView(parentOrigin);

            for (var i = emitters.Count - 1; i >= 0; i--)
            {
                var emitter = emitters[i];
                emitter.Indoor = indoor;
                emitter.CellId = cellId;
                var emitOrigin = parentOrigin;
                var emitRot = parentOrientation;
                if (emitter.PartIndex >= 0 && getPartPose != null && getPartPose(emitter.PartIndex) is (var partOrigin, var partRot))
                {
                    emitOrigin = partOrigin;
                    emitRot = partRot;
                }
                var shouldDraw = drawParticles && cellInView
                    && (!viewerOrigin.HasValue
                        || Vector3.DistanceSquared(viewerOrigin.Value, emitOrigin) <= emitter.DegradeDistance * emitter.DegradeDistance);
                emitter.Update(dt, emitOrigin, emitRot, shouldDraw);
                if (emitter.IsFinished)
                    emitters.RemoveAt(i);
            }
        }

        public void ApplyHook(AnimationHook hook, bool indoor = false, uint cellId = 0)
        {
            if (hook != null)
                FireHook(hook, indoor, cellId);
        }

        private void FireHook(AnimationHook hook, bool indoor, uint cellId)
        {
            switch (hook)
            {
                case CreateParticleHook cp:
                    SpawnEmitter(cp.EmitterInfoId, cp.EmitterId, (int)cp.PartIndex, cp.Offset.Origin, blocking: hook is CreateBlockingParticle, indoor, cellId);
                    break;
                case DestroyParticleHook dp:
                    if (dp.EmitterId != 0)
                        emitters.RemoveAll(e => e.EmitterId == dp.EmitterId);
                    break;
                case StopParticleHook sp:
                    if (sp.EmitterId != 0)
                        foreach (var e in emitters)
                            if (e.EmitterId == sp.EmitterId)
                                e.Stop();
                    break;
                case SoundHook s:
                    SoundTriggered?.Invoke(s.Id, null);
                    break;
                case SoundTweakedHook st:
                    // ACE.DatLoader unpacks retail Probability into Priority and retail Priority into Probability.
                    var prob = st.Priority;
                    if (prob > 0f && (prob >= 1f || Random.Shared.NextDouble() < prob))
                        SoundTriggered?.Invoke(st.SoundID, st.Volume);
                    break;
                case SoundTableHook stb:
                    SoundTableTriggered?.Invoke((Sound)stb.SoundType);
                    break;
                case CallPESHook pes:
                    if (pes.PES != 0 && pes.Pause >= 0.0002f)
                        delayedCalls.Add((pes.PES, now + Random.Shared.NextDouble() * pes.Pause));
                    else if (pes.PES != 0)
                        QueueScript(pes.PES);
                    break;
                default:
                    Hooks.Apply(hook);
                    if (hook is SetOmegaHook or ScaleHook or EtherealHook)
                        ObjectHookTriggered?.Invoke(hook);
                    break;
            }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, float> degradeDistCache = new System.Collections.Concurrent.ConcurrentDictionary<uint, float>();

        public static float ResolveGfxObjMaxDegradeDistance(uint gfxObjId)
        {
            if (gfxObjId == 0)
                return 0f;
            if (degradeDistCache.TryGetValue(gfxObjId, out var cached))
                return cached;

            // Retail CPhysicsPart::GetMaxDegradeDistance defaults to 100.0f when no GfxObjDegradeInfo is attached,
            // and GfxObjDegradeInfo::get_max_degrade_distance returns degrades[count <= 2 ? 0 : count - 2].MaxDist
            // (skipping the final sentinel/cull band).
            var maxDist = 100f;
            var portal = DatManager.PortalDat;
            if (portal != null && portal.AllFiles.ContainsKey(gfxObjId))
            {
                var gfx = portal.ReadFromDat<GfxObj>(gfxObjId);
                if (gfx != null && gfx.DIDDegrade != 0 && portal.AllFiles.ContainsKey(gfx.DIDDegrade))
                {
                    var deg = portal.ReadFromDat<GfxObjDegradeInfo>(gfx.DIDDegrade);
                    if (deg?.Degrades != null && deg.Degrades.Count > 0)
                    {
                        var idx = deg.Degrades.Count <= 2 ? 0 : deg.Degrades.Count - 2;
                        maxDist = deg.Degrades[idx].MaxDist;
                    }
                }
            }

            degradeDistCache[gfxObjId] = maxDist;
            return maxDist;
        }

        private void SpawnEmitter(uint emitterInfoId, uint emitterId, int partIndex, Vector3 offset, bool blocking, bool indoor, uint cellId)
        {
            if (emitterId != 0)
            {
                var existing = emitters.FindIndex(e => e.EmitterId == emitterId);
                if (existing >= 0)
                {
                    if (blocking)
                        return;
                    emitters.RemoveAt(existing);
                }
            }

            var info = loadEmitterInfo(emitterInfoId);
            if (info == null || info.HwGfxObjId == 0)
                return;

            var degradeDist = ResolveGfxObjMaxDegradeDistance(info.HwGfxObjId);
            emitters.Add(new ParticleEmitter(info, emitterId, partIndex, offset)
            {
                Indoor = indoor,
                CellId = cellId,
                DegradeDistance = degradeDist
            });
        }

        private static PhysicsScript LoadDatScript(uint id) =>
            id != 0 && DatManager.PortalDat != null && DatManager.PortalDat.AllFiles.ContainsKey(id)
                ? DatManager.PortalDat.ReadFromDat<PhysicsScript>(id)
                : null;

        private static ParticleEmitterInfo LoadDatEmitterInfo(uint id) =>
            id != 0 && DatManager.PortalDat != null && DatManager.PortalDat.AllFiles.ContainsKey(id)
                ? DatManager.PortalDat.ReadFromDat<ParticleEmitterInfo>(id)
                : null;
    }
}
