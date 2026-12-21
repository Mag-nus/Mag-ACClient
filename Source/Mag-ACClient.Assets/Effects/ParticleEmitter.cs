using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Assets
{
    public struct ParticleInstance
    {
        public double BirthTime;
        public double FrozenLifetime;
        public double Lifespan;
        public Vector3 StartOrigin;
        public Quaternion StartOrientation;
        public Vector3 Offset;
        public Vector3 A;
        public Vector3 B;
        public Vector3 C;
        public float StartScale;
        public float FinalScale;
        public float StartTrans;
        public float FinalTrans;

        public Vector3 WorldOrigin;
        public Quaternion WorldOrientation;
        public float CurrentScale;
        public float CurrentTrans;
    }

    /// <summary>
    /// Retail closed-form particle emitter (0x32 ParticleEmitterInfo) supporting all 12 ParticleTypes and both BirthratePerSec/BirthratePerMeter modes.
    /// </summary>
    public sealed class ParticleEmitter
    {
        private readonly ParticleEmitterInfo info;
        private readonly Func<double> nextRandom;
        private readonly List<ParticleInstance> particles = new List<ParticleInstance>();

        private double elapsed;
        private double lastEmitTime;
        private Vector3 lastEmitOrigin;
        private int totalEmitted;
        private bool stopped;
        private bool initialized;

        public uint EmitterId { get; }
        public int PartIndex { get; }
        public Vector3 LocalOffset { get; }
        public Quaternion LocalOrientation { get; }
        // Retail hardware renderer uses HwGfxObjId directly (0 skips software-only duplicate emitters such as 0x320002D6 on portals).
        public uint GfxObjId => info.HwGfxObjId;
        public bool Indoor { get; set; }
        public uint CellId { get; set; }
        public float DegradeDistance { get; set; }
        public bool DegradedOut { get; private set; }
        public IReadOnlyList<ParticleInstance> Particles => particles;
        public bool IsFinished => (stopped || IsExhausted()) && particles.Count == 0;

        public ParticleEmitter(ParticleEmitterInfo info, uint emitterId = 0, int partIndex = -1, Vector3 localOffset = default, Quaternion? localOrientation = null, Func<double> nextRandom = null)
        {
            this.info = info ?? throw new ArgumentNullException(nameof(info));
            EmitterId = emitterId;
            PartIndex = partIndex;
            LocalOffset = localOffset;
            LocalOrientation = localOrientation ?? Quaternion.Identity;
            this.nextRandom = nextRandom ?? (() => Random.Shared.NextDouble());
        }

        public static ParticleEmitter FromDat(uint emitterInfoId, uint emitterId = 0, int partIndex = -1, Vector3 localOffset = default, Quaternion? localOrientation = null)
        {
            if (emitterInfoId == 0 || DatManager.PortalDat == null || !DatManager.PortalDat.AllFiles.ContainsKey(emitterInfoId))
                return null;

            return new ParticleEmitter(DatManager.PortalDat.ReadFromDat<ParticleEmitterInfo>(emitterInfoId), emitterId, partIndex, localOffset, localOrientation);
        }

        public void Stop() => stopped = true;

        public void Update(double dt, Vector3 parentOrigin, Quaternion parentOrientation, bool shouldDraw = true)
        {
            var emitterOrigin = Vector3.Transform(LocalOffset, parentOrientation) + parentOrigin;
            var emitterOrientation = Quaternion.Concatenate(LocalOrientation, parentOrientation);

            // Retail ParticleEmitter::UpdateParticles (0x0051D...): when degraded out past DegradeDistance,
            // finite emitters kill active particles and stop; infinite emitters freeze particle birth times until back in range.
            if (!shouldDraw)
            {
                var prevElapsed = elapsed;
                if (dt > 0.0)
                    elapsed += dt;
                DegradedOut = true;
                var finite = info.TotalParticles > 0 || info.TotalSeconds > 0.0;
                if (finite)
                {
                    particles.Clear();
                    if (!stopped)
                    {
                        if (ShouldRecordEmission(emitterOrigin))
                        {
                            lastEmitTime = elapsed;
                            lastEmitOrigin = emitterOrigin;
                            totalEmitted++;
                        }
                        if (IsExhausted())
                            stopped = true;
                    }
                }
                else
                {
                    // Freeze accumulated active age without resetting it to zero (retail CParticleEmitter::UpdateParticles).
                    for (var i = 0; i < particles.Count; i++)
                    {
                        var p = particles[i];
                        if (prevElapsed > p.BirthTime)
                            p.FrozenLifetime += prevElapsed - p.BirthTime;
                        p.BirthTime = elapsed;
                        particles[i] = p;
                    }
                }
                return;
            }

            DegradedOut = false;
            if (!initialized)
            {
                initialized = true;
                lastEmitOrigin = emitterOrigin;
                lastEmitTime = elapsed;
                for (var i = 0; i < info.InitialParticles; i++)
                    EmitOne(emitterOrigin, emitterOrientation);
            }

            if (dt > 0.0)
                elapsed += dt;

            // Retail CParticleEmitter::UpdateParticles updates and kills expired particles before checking ShouldEmitParticle.
            for (var i = particles.Count - 1; i >= 0; i--)
            {
                var p = particles[i];
                var age = p.FrozenLifetime + (elapsed - p.BirthTime);
                if (age >= p.Lifespan)
                {
                    particles.RemoveAt(i);
                    continue;
                }

                var t = (float)age;
                var frac = p.Lifespan > 1e-6 ? Math.Clamp((float)(age / p.Lifespan), 0f, 1f) : 1f;
                var baseOrigin = info.IsParentLocal != 0 ? emitterOrigin : p.StartOrigin;
                var baseRot = info.IsParentLocal != 0 ? emitterOrientation : p.StartOrientation;

                Evaluate(ref p, t, baseOrigin, baseRot);
                p.CurrentScale = p.StartScale + (p.FinalScale - p.StartScale) * frac;
                p.CurrentTrans = p.StartTrans + (p.FinalTrans - p.StartTrans) * frac;
                particles[i] = p;
            }

            // Retail ParticleEmitterInfo::ShouldEmitParticle checks particles.Count < MaxParticles before advancing lastEmitTime/lastEmitOrigin.
            if (!stopped && !IsExhausted() && particles.Count < info.MaxParticles)
            {
                if (info.EmitterType == EmitterType.BirthratePerSec && info.Birthrate >= 0.0)
                {
                    if (info.Birthrate <= 0.0)
                    {
                        if (elapsed - lastEmitTime > 0.0)
                        {
                            lastEmitTime = elapsed;
                            lastEmitOrigin = emitterOrigin;
                            EmitOne(emitterOrigin, emitterOrientation);
                        }
                    }
                    else
                    {
                        // For infinite emitters catching up after a long frame (e.g. login/portal load), skip past already-expired slots so live particles stay staggered.
                        var isInfinite = info.TotalParticles <= 0 && info.TotalSeconds <= 0.0;
                        if (isInfinite)
                        {
                            var minLiveBirth = elapsed - (info.Lifespan + info.LifespanRand);
                            if (lastEmitTime + info.Birthrate < minLiveBirth)
                            {
                                var skipSteps = Math.Floor((minLiveBirth - lastEmitTime) / info.Birthrate);
                                if (skipSteps > 0.0)
                                    lastEmitTime += skipSteps * info.Birthrate;
                            }
                        }

                        const int MaxEmissionsPerTick = 16;
                        var emittedThisTick = 0;
                        while (!stopped && !IsExhausted() && particles.Count < info.MaxParticles && elapsed - lastEmitTime > info.Birthrate && emittedThisTick < MaxEmissionsPerTick)
                        {
                            lastEmitTime += info.Birthrate;
                            EmitOne(emitterOrigin, emitterOrientation, lastEmitTime);
                            emittedThisTick++;
                        }
                        if (particles.Count >= info.MaxParticles || elapsed - lastEmitTime > info.Birthrate)
                            lastEmitTime = elapsed;
                    }
                }
                else if (info.EmitterType == EmitterType.BirthratePerMeter && info.Birthrate >= 0.0)
                {
                    var distSq = Vector3.DistanceSquared(emitterOrigin, lastEmitOrigin);
                    if (distSq >= info.Birthrate * info.Birthrate)
                    {
                        lastEmitOrigin = emitterOrigin;
                        lastEmitTime = elapsed;
                        EmitOne(emitterOrigin, emitterOrientation);
                    }
                }
            }
        }

        private bool ShouldRecordEmission(Vector3 emitterOrigin)
        {
            if (info.EmitterType == EmitterType.BirthratePerSec && info.Birthrate >= 0.0)
                return elapsed - lastEmitTime > info.Birthrate;
            if (info.EmitterType == EmitterType.BirthratePerMeter && info.Birthrate >= 0.0)
                return Vector3.DistanceSquared(emitterOrigin, lastEmitOrigin) >= info.Birthrate * info.Birthrate;
            return false;
        }

        private bool IsExhausted()
        {
            if (info.TotalParticles > 0 && totalEmitted >= info.TotalParticles)
                return true;
            if (info.TotalSeconds > 0.0 && elapsed >= info.TotalSeconds)
                return true;
            return false;
        }

        private void EmitOne(Vector3 emitterOrigin, Quaternion emitterOrientation, double? birthTimeOverride = null)
        {
            if (info.MaxParticles <= 0 || particles.Count >= info.MaxParticles)
                return;

            // Retail birth draws: lifespan, finalTrans, startTrans, finalScale, startScale, c, b, a, offset.
            var lifespan = Math.Max(0.01, info.Lifespan + (nextRandom() * 2.0 - 1.0) * info.LifespanRand);
            var finalTrans = Math.Clamp(info.FinalTrans + (float)(nextRandom() * 2.0 - 1.0) * info.TransRand, 0f, 1f);
            var startTrans = Math.Clamp(info.StartTrans + (float)(nextRandom() * 2.0 - 1.0) * info.TransRand, 0f, 1f);
            var finalScale = Math.Clamp(info.FinalScale + (float)(nextRandom() * 2.0 - 1.0) * info.ScaleRand, 0.1f, 10f);
            var startScale = Math.Clamp(info.StartScale + (float)(nextRandom() * 2.0 - 1.0) * info.ScaleRand, 0.1f, 10f);

            var c = info.C * Lerp(info.MinC, info.MaxC);
            var b = info.B * Lerp(info.MinB, info.MaxB);
            var a = info.A * Lerp(info.MinA, info.MaxA);
            var offset = ComputeOffset();

            var birthTime = birthTimeOverride ?? elapsed;
            var initialAge = Math.Max(0.0, elapsed - birthTime);
            if (initialAge >= lifespan)
            {
                totalEmitted++;
                return;
            }

            // Retail Particle::Init transforms offset/a/b/c into world space once at birth regardless of IsParentLocal; live tracking only updates baseOrigin.
            offset = Vector3.Transform(offset, emitterOrientation);
            if (IsLocalA(info.ParticleType))
                a = Vector3.Transform(a, emitterOrientation);
            if (info.ParticleType == ParticleType.ParabolicLVLA || info.ParticleType == ParticleType.ParabolicLVLALR)
                b = Vector3.Transform(b, emitterOrientation);
            if (info.ParticleType == ParticleType.ParabolicLVLALR)
                c = Vector3.Transform(c, emitterOrientation);

            if (info.ParticleType == ParticleType.Explode)
            {
                var theta = (float)((nextRandom() * 2.0 - 1.0) * Math.PI);
                var phi = (float)((nextRandom() * 2.0 - 1.0) * Math.PI);
                var dir = new Vector3(c.X * MathF.Cos(theta) * MathF.Cos(phi), c.Y * MathF.Sin(theta) * MathF.Cos(phi), c.Z * MathF.Sin(phi));
                var lenSq = dir.LengthSquared();
                c = lenSq > 1e-6f ? dir / MathF.Sqrt(lenSq) : Vector3.Zero;
            }
            else if (info.ParticleType == ParticleType.Implode)
            {
                offset *= c;
                c = offset;
            }

            var frac = lifespan > 1e-6 ? Math.Clamp((float)(initialAge / lifespan), 0f, 1f) : 1f;
            var instance = new ParticleInstance
            {
                BirthTime = birthTime,
                FrozenLifetime = 0.0,
                Lifespan = lifespan,
                StartOrigin = emitterOrigin,
                StartOrientation = emitterOrientation,
                Offset = offset,
                A = a,
                B = b,
                C = c,
                StartScale = startScale,
                FinalScale = finalScale,
                StartTrans = startTrans,
                FinalTrans = finalTrans,
                CurrentScale = startScale + (finalScale - startScale) * frac,
                CurrentTrans = startTrans + (finalTrans - startTrans) * frac
            };
            Evaluate(ref instance, (float)initialAge, emitterOrigin, emitterOrientation);
            particles.Add(instance);
            totalEmitted++;
        }

        private void Evaluate(ref ParticleInstance p, float t, Vector3 baseOrigin, Quaternion baseRot)
        {
            var offset = p.Offset;
            var a = p.A;
            var b = p.B;
            var c = p.C;

            p.WorldOrigin = info.ParticleType switch
            {
                ParticleType.Still => baseOrigin + offset,
                ParticleType.LocalVelocity or ParticleType.GlobalVelocity => baseOrigin + offset + a * t,
                ParticleType.ParabolicLVGA or ParticleType.ParabolicLVGAGR or ParticleType.ParabolicLVLA or ParticleType.ParabolicLVLALR or ParticleType.ParabolicGVGA or ParticleType.ParabolicGVGAGR
                    => baseOrigin + offset + a * t + 0.5f * b * (t * t),
                ParticleType.Swarm => baseOrigin + offset + a * t + new Vector3(c.X * MathF.Cos(b.X * t), c.Y * MathF.Sin(b.Y * t), c.Z * MathF.Cos(b.Z * t)),
                ParticleType.Explode => baseOrigin + offset + new Vector3((c.X * a.X + b.X * t) * t, (c.Y * a.X + b.Y * t) * t, (c.Z * a.X + b.Z * t + a.Z) * t),
                ParticleType.Implode => baseOrigin + offset + b * (t * t) + c * MathF.Cos(a.X * t),
                _ => baseOrigin + offset
            };

            if (info.ParticleType == ParticleType.ParabolicLVGAGR || info.ParticleType == ParticleType.ParabolicLVLALR || info.ParticleType == ParticleType.ParabolicGVGAGR)
            {
                var ang = c * t;
                var len = ang.Length();
                p.WorldOrientation = len > 1e-5f
                    ? Quaternion.Normalize(Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(ang / len, len), baseRot))
                    : baseRot;
            }
            else
                p.WorldOrientation = baseRot;
        }

        private Vector3 ComputeOffset()
        {
            // Retail draws z, y, x in that order.
            var z = (float)(nextRandom() * 2.0 - 1.0);
            var y = (float)(nextRandom() * 2.0 - 1.0);
            var x = (float)(nextRandom() * 2.0 - 1.0);
            var dir = new Vector3(x, y, z);
            if (info.OffsetDir.LengthSquared() > 1e-6f)
            {
                var n = Vector3.Normalize(info.OffsetDir);
                dir -= n * Vector3.Dot(dir, n);
            }
            var lenSq = dir.LengthSquared();
            if (lenSq < 1e-6f)
                return Vector3.Zero;

            return dir / MathF.Sqrt(lenSq) * Lerp(info.MinOffset, info.MaxOffset);
        }

        private float Lerp(float min, float max) => min + (max - min) * (float)nextRandom();

        private static bool IsLocalA(ParticleType type) => type switch
        {
            ParticleType.LocalVelocity or ParticleType.ParabolicLVGA or ParticleType.ParabolicLVGAGR
                or ParticleType.ParabolicLVLA or ParticleType.ParabolicLVLALR or ParticleType.Swarm => true,
            _ => false
        };
    }
}
