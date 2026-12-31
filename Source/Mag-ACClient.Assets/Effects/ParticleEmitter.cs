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
        /// <summary>The age at <see cref="BirthTime"/>, which an emitter without end moves on with each step.</summary>
        public double Lifetime;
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

        // retail: MIN_QUANTUM, MAX_QUANTUM and the gap after which CPhysicsObj::update_object skips the time that passed
        private const double MinQuantum = 1.0 / 30.0;
        private const double MaxQuantum = 1.0 / 5.0;
        private const double HugeQuantum = 2.0;

        private double elapsed;
        private double stepTime;
        private double lastEmitTime;
        private Vector3 lastEmitOrigin;
        private int totalEmitted;
        private bool stopped;
        private bool initialized;

        public uint EmitterId { get; }
        public int PartIndex { get; }
        public Vector3 LocalOffset { get; }
        // Retail hardware renderer uses HwGfxObjId directly (0 skips software-only duplicate emitters such as 0x320002D6 on portals).
        public uint GfxObjId => info.HwGfxObjId;
        public bool Indoor { get; set; }
        public uint CellId { get; set; }
        public float DegradeDistance { get; set; }
        public Vector3 Origin { get; private set; }
        public bool DegradedOut { get; private set; }
        public IReadOnlyList<ParticleInstance> Particles => particles;
        public bool IsFinished => stopped && particles.Count == 0;
        private bool IsPersistent => info.TotalParticles == 0 && info.TotalSeconds == 0.0;
        public bool IsEndless => IsPersistent && !stopped;

        public ParticleEmitter(ParticleEmitterInfo info, uint emitterId = 0, int partIndex = -1, Vector3 localOffset = default, Func<double> nextRandom = null)
        {
            this.info = info ?? throw new ArgumentNullException(nameof(info));
            EmitterId = emitterId;
            PartIndex = partIndex;
            LocalOffset = localOffset;
            this.nextRandom = nextRandom ?? (() => Random.Shared.NextDouble());
        }

        public static ParticleEmitter FromDat(uint emitterInfoId, uint emitterId = 0, int partIndex = -1, Vector3 localOffset = default)
        {
            if (emitterInfoId == 0 || DatManager.PortalDat == null || !DatManager.PortalDat.AllFiles.ContainsKey(emitterInfoId))
                return null;

            return new ParticleEmitter(DatManager.PortalDat.ReadFromDat<ParticleEmitterInfo>(emitterInfoId), emitterId, partIndex, localOffset);
        }

        public void Stop() => stopped = true;

        public void Update(double dt, Vector3 parentOrigin, Quaternion parentOrientation, bool shouldDraw = true)
        {
            Origin = GetEmitterOrigin(parentOrigin, parentOrientation);
            if (!initialized)
            {
                initialized = true;
                lastEmitOrigin = Origin;
                for (var i = 0; i < info.InitialParticles; i++)
                    EmitOne(parentOrigin, parentOrientation);
            }

            // A longer gap is skipped by retail's update too, but its particles still age by it, so that all of them end at once. Here the time stands still.
            if (dt is > 0.0 and <= HugeQuantum)
                elapsed += dt;

            // retail: CPhysicsObj::update_object. Particles are born and die in the object's updates only, which sets how dense a fast emitter is.
            DegradedOut = !shouldDraw;
            while (elapsed - stepTime > MaxQuantum)
            {
                stepTime += MaxQuantum;
                Step(parentOrigin, parentOrientation);
            }
            if (elapsed - stepTime > MinQuantum)
            {
                stepTime = elapsed;
                Step(parentOrigin, parentOrientation);
            }

            if (DegradedOut)
                return;

            for (var i = 0; i < particles.Count; i++)
            {
                var p = particles[i];
                Evaluate(ref p, parentOrigin, parentOrientation);
                particles[i] = p;
            }
        }

        /// <summary>
        /// One update of the emitter's object. Retail: ParticleEmitter::UpdateParticles.
        /// </summary>
        private void Step(Vector3 parentOrigin, Quaternion parentOrientation)
        {
            for (var i = particles.Count - 1; i >= 0; i--)
            {
                var p = particles[i];
                if (IsPersistent)
                {
                    // Out of range, the particles of an emitter without end stay as old as they are.
                    if (!DegradedOut)
                        p.Lifetime += stepTime - p.BirthTime;
                    p.BirthTime = stepTime;
                    particles[i] = p;
                    if (DegradedOut)
                        continue;
                }
                if (p.Lifetime + (stepTime - p.BirthTime) >= p.Lifespan)
                    particles.RemoveAt(i);
            }

            if (stopped || DegradedOut && IsPersistent)
                return;

            var emitterOrigin = GetEmitterOrigin(parentOrigin, parentOrientation);
            if (ShouldEmitParticle(emitterOrigin))
            {
                lastEmitTime = stepTime;
                lastEmitOrigin = emitterOrigin;
                if (DegradedOut)
                    totalEmitted++;
                else
                    EmitOne(parentOrigin, parentOrientation);
            }

            // retail: ParticleEmitter::StopEmitter
            if (info.TotalSeconds > 0.0 && info.TotalSeconds < stepTime || info.TotalParticles > 0 && totalEmitted >= info.TotalParticles)
                stopped = true;
        }

        private Vector3 GetEmitterOrigin(Vector3 parentOrigin, Quaternion parentOrientation) =>
            Vector3.Transform(LocalOffset, parentOrientation) + parentOrigin;

        // retail: ParticleEmitterInfo::ShouldEmitParticle
        private bool ShouldEmitParticle(Vector3 emitterOrigin)
        {
            if (info.TotalParticles > 0 && totalEmitted >= info.TotalParticles || particles.Count >= info.MaxParticles)
                return false;

            // retail tests the type bit by bit
            if (info.EmitterType.HasFlag(EmitterType.BirthratePerSec))
                return stepTime - lastEmitTime > info.Birthrate;

            return info.EmitterType.HasFlag(EmitterType.BirthratePerMeter) && Vector3.Distance(emitterOrigin, lastEmitOrigin) > info.Birthrate;
        }

        private void EmitOne(Vector3 parentOrigin, Quaternion parentOrientation)
        {
            if (info.MaxParticles <= 0 || particles.Count >= info.MaxParticles)
                return;

            // Retail birth draws: lifespan, finalTrans, startTrans, finalScale, startScale, c, b, a, offset.
            var lifespan = Math.Max(0.0, info.Lifespan + (nextRandom() * 2.0 - 1.0) * info.LifespanRand);
            var finalTrans = Math.Clamp(info.FinalTrans + (float)(nextRandom() * 2.0 - 1.0) * info.TransRand, 0f, 1f);
            var startTrans = Math.Clamp(info.StartTrans + (float)(nextRandom() * 2.0 - 1.0) * info.TransRand, 0f, 1f);
            var finalScale = Math.Clamp(info.FinalScale + (float)(nextRandom() * 2.0 - 1.0) * info.ScaleRand, 0.1f, 10f);
            var startScale = Math.Clamp(info.StartScale + (float)(nextRandom() * 2.0 - 1.0) * info.ScaleRand, 0.1f, 10f);

            var c = info.C * Lerp(info.MinC, info.MaxC);
            var b = info.B * Lerp(info.MinB, info.MaxB);
            var a = info.A * Lerp(info.MinA, info.MaxA);

            // retail: Particle::Init turns the offset (with the hook's own, whose orientation it leaves out), a, b and c into world space once, by the parent's frame
            var offset = Vector3.Transform(ComputeOffset() + LocalOffset, parentOrientation);
            if (IsLocalA(info.ParticleType))
                a = Vector3.Transform(a, parentOrientation);
            if (info.ParticleType == ParticleType.ParabolicLVLA || info.ParticleType == ParticleType.ParabolicLVLALR)
                b = Vector3.Transform(b, parentOrientation);
            if (info.ParticleType == ParticleType.ParabolicLVLALR)
                c = Vector3.Transform(c, parentOrientation);

            if (info.ParticleType == ParticleType.Explode)
            {
                var theta = (float)((nextRandom() * 2.0 - 1.0) * Math.PI);
                var phi = (float)((nextRandom() * 2.0 - 1.0) * Math.PI);
                c = NormalizeOrZero(new Vector3(c.X * MathF.Cos(theta) * MathF.Cos(phi), c.Y * MathF.Sin(theta) * MathF.Cos(phi), c.Z * MathF.Sin(phi)));
            }
            else if (info.ParticleType == ParticleType.Implode)
            {
                offset *= c;
                c = offset;
            }

            var instance = new ParticleInstance
            {
                BirthTime = stepTime,
                Lifespan = lifespan,
                StartOrigin = parentOrigin,
                StartOrientation = parentOrientation,
                Offset = offset,
                A = a,
                B = b,
                C = c,
                StartScale = startScale,
                FinalScale = finalScale,
                StartTrans = startTrans,
                FinalTrans = finalTrans
            };
            Evaluate(ref instance, parentOrigin, parentOrientation);
            particles.Add(instance);
            totalEmitted++;
        }

        // retail: Particle::Update
        private void Evaluate(ref ParticleInstance p, Vector3 parentOrigin, Quaternion parentOrientation)
        {
            var age = p.Lifetime + (elapsed - p.BirthTime);
            var frac = age < p.Lifespan ? (float)(age / p.Lifespan) : 1f;
            p.CurrentScale = p.StartScale + (p.FinalScale - p.StartScale) * frac;
            p.CurrentTrans = p.StartTrans + (p.FinalTrans - p.StartTrans) * frac;

            var baseOrigin = info.IsParentLocal != 0 ? parentOrigin : p.StartOrigin;
            var t = (float)age;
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
                var baseRot = info.IsParentLocal != 0 ? parentOrientation : p.StartOrientation;
                var ang = c * t;
                var len = ang.Length();
                p.WorldOrientation = len > 1e-5f
                    ? Quaternion.Normalize(Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(ang / len, len), baseRot))
                    : baseRot;
            }
            else
                p.WorldOrientation = Quaternion.Identity;
        }

        private Vector3 ComputeOffset()
        {
            // Retail draws z, y, x in that order.
            var z = (float)(nextRandom() * 2.0 - 1.0);
            var y = (float)(nextRandom() * 2.0 - 1.0);
            var x = (float)(nextRandom() * 2.0 - 1.0);
            var dir = new Vector3(x, y, z);
            // retail: ParticleEmitterInfo::GetRandomOffset takes OffsetDir as the dat has it, unit length or not
            dir = NormalizeOrZero(dir - info.OffsetDir * Vector3.Dot(dir, info.OffsetDir));
            return dir == Vector3.Zero ? dir : dir * Lerp(info.MinOffset, info.MaxOffset);
        }

        // retail: Vector3::normalize_check_small
        private static Vector3 NormalizeOrZero(Vector3 v)
        {
            var length = v.Length();
            return length < 0.0002f ? Vector3.Zero : v / length;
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
