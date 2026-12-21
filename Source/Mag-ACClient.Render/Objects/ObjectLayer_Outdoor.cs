using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.OpenGL;

using Mag_ACClient.Assets;

namespace Mag_ACClient.Render
{
    public sealed unsafe partial class ObjectLayer
    {
        /// <summary>
        /// Draws active particles from <paramref name="emitters"/> sorted far-to-near with dynamic retail DIDDegrade LOD selection, billboard alignment, and per-particle transparency.
        /// </summary>
        public void RenderParticles(IReadOnlyList<ParticleEmitter> emitters, Matrix4x4 viewProjection, Vector3 eye, SkyState sky, bool indoorOnly = false, Func<ParticleEmitter, bool> filter = null, IReadOnlyList<PointLight> overrideLights = null, RenderOrigin? cameraOrigin = null, Vector3? viewerLightOrigin = null, Func<uint, bool> visibleCellFilter = null)
        {
            if (animatedBuilder == null || emitters == null || emitters.Count == 0)
                return;

            var eyePos = cameraOrigin.HasValue ? Vector3.Zero : eye;
            var cellOriginLocal = cameraOrigin?.Local ?? Vector3.Zero;
            var batch = particleBatchScratch;
            batch.Clear();
            for (var ei = 0; ei < emitters.Count; ei++)
            {
                var emitter = emitters[ei];
                if (filter != null && !filter(emitter))
                    continue;

                var gfxId = emitter.GfxObjId;
                var particles = emitter.Particles;
                if (gfxId == 0 || emitter.DegradedOut || particles.Count == 0)
                    continue;

                var bands = EnsureParticleBands(gfxId);
                if (bands == null || bands.Length == 0)
                    continue;

                for (var pi = 0; pi < particles.Count; pi++)
                {
                    var p = particles[pi];
                    if (p.CurrentTrans >= 1f)
                        continue;

                    var renderPos = cameraOrigin.HasValue ? cameraOrigin.Value.ToRelativeWorld(p.WorldOrigin) : p.WorldOrigin;
                    var (band, target) = SelectDegradeBand(bands, renderPos, eyePos, p.CurrentScale, emitter.Indoor, cellOriginLocal);
                    if (band.GfxId == 0)
                        continue;

                    batch.Add((band.GfxId, band.Mode, emitter.Indoor, renderPos, p.WorldOrientation, p.CurrentScale, p.CurrentTrans, target, Vector3.DistanceSquared(renderPos, eyePos)));
                }
            }

            if (batch.Count == 0)
                return;

            batch.Sort(ParticleDistDescComparer);
            Begin(viewProjection, eye, sky, false, indoorOnly, overrideLights, includeViewerLight: overrideLights != null || indoorOnly, cameraOrigin: cameraOrigin, viewerLightOrigin: viewerLightOrigin, visibleCellFilter: visibleCellFilter);
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            gl.Enable(EnableCap.Blend);
            gl.DepthMask(false);

            foreach (var (gfxId, mode, indoor, renderPos, orientation, scale, trans, target, _) in batch)
            {
                if (!sharedGfxDraws.TryGetValue(gfxId, out var meshDraws) || meshDraws.Count == 0)
                    continue;

                var model = BuildBillboardMatrix(renderPos, orientation, new Vector3(scale), mode, target);
                gl.UniformMatrix4(uModelLoc, 1, false, (float*)&model);
                var alpha = Math.Clamp(1f - trans, 0f, 1f);
                foreach (var draw in meshDraws)
                {
                    draw.Indoor = indoor;
                    DrawOne(draw, null, null, alpha);
                }
            }

            var identity = Matrix4x4.Identity;
            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&identity);
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            gl.Disable(EnableCap.CullFace);
        }

        /// <summary>
        /// Advances per-model sky texture UV scrolling, wrapping both positive and negative velocities modulo 1.0.
        /// </summary>
        public void Update(float deltaTime)
        {
            foreach (var (modelId, velocity) in texVelocities)
            {
                var total = texTotals[modelId];
                texTotals[modelId] = WrapSkyUvOffset(total, velocity, deltaTime);
            }
        }

        internal static Vector2 WrapSkyUvOffset(Vector2 total, Vector2 velocity, float deltaTime)
        {
            var x = total.X + deltaTime * velocity.X;
            var y = total.Y + deltaTime * velocity.Y;
            x -= MathF.Truncate(x);
            y -= MathF.Truncate(y);
            return new Vector2(x, y);
        }

        /// <summary>
        /// The sky objects drawn either before (<paramref name="after"/> = false) or after (<paramref name="after"/> = true) the landscape, without depth.
        /// Retail GameSky::Draw(0) (0x507A50) draws before-sky pieces in DayGroup order, including child particle emitters (e.g. 0x02000714 sky aurora/nebula) before clouds.
        /// </summary>
        public void RenderSky(Matrix4x4 viewProjection, Vector3 eye, SkyState sky, bool after, RenderOrigin? cameraOrigin = null, IReadOnlyDictionary<uint, List<ParticleEmitter>> beforeSkyEmitters = null, bool fogOverride = false)
        {
            if (skyDraws.Count == 0 && (after || beforeSkyEmitters == null || beforeSkyEmitters.Count == 0))
                return;

            Begin(viewProjection, eye, sky, true, cameraOrigin: cameraOrigin, skyFogOverride: fogOverride);
            gl.Disable(EnableCap.DepthTest);
            gl.DepthMask(false);
            // Retail GameSky::Draw keeps back-face culling enabled so dual-winding cloud meshes never double-blend.
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            gl.Enable(EnableCap.Blend);
            if (!after && beforeSkyEmitters != null && beforeSkyEmitters.Count > 0 && skyPieceRanges.Count > 0)
            {
                for (var pi = 0; pi < skyPieceRanges.Count; pi++)
                {
                    var (modelId, start, count) = skyPieceRanges[pi];
                    for (var di = 0; di < count; di++)
                        DrawOne(skyDraws[start + di], null, false);
                    if (beforeSkyEmitters.TryGetValue(modelId, out var emitters) && emitters.Count > 0)
                        DrawSkyParticles(emitters, eye, cameraOrigin);
                }
            }
            else
                DrawList(skyDraws, null, after);

            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            gl.Disable(EnableCap.CullFace);
            gl.Enable(EnableCap.DepthTest);
        }

        private void DrawSkyParticles(IReadOnlyList<ParticleEmitter> emitters, Vector3 eye, RenderOrigin? cameraOrigin)
        {
            if (animatedBuilder == null || emitters == null || emitters.Count == 0)
                return;

            var eyePos = cameraOrigin.HasValue ? Vector3.Zero : eye;
            var skyOrigin = cameraOrigin.HasValue ? new Vector3(0f, 0f, -cameraOrigin.Value.Local.Z) : new Vector3(eye.X, eye.Y, 0f);
            var cellOriginLocal = cameraOrigin?.Local ?? Vector3.Zero;
            var batch = particleBatchScratch;
            batch.Clear();
            for (var ei = 0; ei < emitters.Count; ei++)
            {
                var emitter = emitters[ei];
                var gfxId = emitter.GfxObjId;
                var particles = emitter.Particles;
                if (gfxId == 0 || emitter.DegradedOut || particles.Count == 0)
                    continue;

                var bands = EnsureParticleBands(gfxId);
                if (bands == null || bands.Length == 0)
                    continue;

                for (var pi = 0; pi < particles.Count; pi++)
                {
                    var p = particles[pi];
                    if (p.CurrentTrans >= 1f)
                        continue;

                    var renderPos = p.WorldOrigin + skyOrigin;
                    // Pass indoor: true so distant sky billboards face the viewer smoothly without outdoor 24 m landcell quantization snapping.
                    var (band, target) = SelectDegradeBand(bands, renderPos, eyePos, p.CurrentScale, true, cellOriginLocal);
                    if (band.GfxId == 0)
                        continue;

                    batch.Add((band.GfxId, band.Mode, false, renderPos, p.WorldOrientation, p.CurrentScale, p.CurrentTrans, target, Vector3.DistanceSquared(renderPos, eyePos)));
                }
            }

            if (batch.Count == 0)
                return;

            batch.Sort(ParticleDistDescComparer);
            gl.Uniform2(uUvOffsetLoc, 0f, 0f);
            foreach (var (gfxId, mode, _, renderPos, orientation, scale, trans, target, _) in batch)
            {
                if (!sharedGfxDraws.TryGetValue(gfxId, out var meshDraws) || meshDraws.Count == 0)
                    continue;

                var model = BuildBillboardMatrix(renderPos, orientation, new Vector3(scale), mode, target);
                gl.UniformMatrix4(uModelLoc, 1, false, (float*)&model);
                var alpha = Math.Clamp(1f - trans, 0f, 1f);
                foreach (var draw in meshDraws)
                {
                    draw.Indoor = false;
                    DrawOne(draw, null, null, alpha);
                }
            }

            var identity = Matrix4x4.Identity;
            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&identity);
        }

        public void Render(Matrix4x4 viewProjection, Vector3 eye, SkyState sky, bool indoorOnly = false, Func<AnimatedObject, bool> animatedFilter = null)
        {
            if (draws.Count == 0 && dynamicObjects.Count == 0 && animatedObjects.Count == 0 && staticAnimatedObjects.Count == 0)
                return;

            Begin(viewProjection, eye, sky, false, indoorOnly);
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            DrawList(draws, false, null);
            DrawDynamic(dynamicObjects, false);
            DrawAnimatedList(staticAnimatedObjects, false, animatedFilter);
            DrawAnimatedList(animatedObjects, false, animatedFilter);

            gl.Enable(EnableCap.Blend);
            gl.DepthMask(false);
            InvalidateDrawState();
            DrawList(draws, true, null);
            DrawDynamic(dynamicObjects, true);
            DrawAnimatedList(staticAnimatedObjects, true, animatedFilter);
            DrawAnimatedList(animatedObjects, true, animatedFilter);
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            gl.Disable(EnableCap.CullFace);
        }

        public void RenderOutdoorStaticOpaque(Matrix4x4 viewProjection, RenderOrigin cameraOrigin, SkyState sky, Func<AnimatedObject, bool> animatedFilter = null, Vector4[] frustumPlanes = null)
        {
            if (draws.Count == 0 && dynamicObjects.Count == 0 && staticAnimatedObjects.Count == 0)
                return;

            Begin(viewProjection, Vector3.Zero, sky, false, false, cameraOrigin: cameraOrigin);
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            DrawOutdoorStaticBuckets(false, frustumPlanes);
            DrawDynamic(dynamicObjects, false, frustumPlanes);
            DrawAnimatedList(staticAnimatedObjects, false, animatedFilter, frustumPlanes);
            gl.Disable(EnableCap.CullFace);
        }

        public void RenderOutdoorDynamicOpaque(Matrix4x4 viewProjection, RenderOrigin cameraOrigin, SkyState sky, Func<AnimatedObject, bool> animatedFilter = null, Vector4[] frustumPlanes = null)
        {
            if (animatedObjects.Count == 0)
                return;

            Begin(viewProjection, Vector3.Zero, sky, false, false, cameraOrigin: cameraOrigin);
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            DrawAnimatedList(animatedObjects, false, animatedFilter, frustumPlanes);
            gl.Disable(EnableCap.CullFace);
        }

        public void RenderOutdoorTranslucent(Matrix4x4 viewProjection, RenderOrigin cameraOrigin, SkyState sky, Func<AnimatedObject, bool> animatedFilter = null, Vector4[] frustumPlanes = null)
        {
            if (draws.Count == 0 && dynamicObjects.Count == 0 && animatedObjects.Count == 0 && staticAnimatedObjects.Count == 0)
                return;

            Begin(viewProjection, Vector3.Zero, sky, false, false, cameraOrigin: cameraOrigin);
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            gl.Enable(EnableCap.Blend);
            gl.DepthMask(false);
            DrawOutdoorStaticBuckets(true, frustumPlanes);
            DrawDynamic(dynamicObjects, true, frustumPlanes);
            DrawAnimatedList(staticAnimatedObjects, true, animatedFilter, frustumPlanes);
            DrawAnimatedList(animatedObjects, true, animatedFilter, frustumPlanes);
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            gl.Disable(EnableCap.CullFace);
        }

        private void DrawOutdoorStaticBuckets(bool translucent, Vector4[] frustumPlanes)
        {
            if (staticDraws.Count > 0)
            {
                var staticModel = cameraRelative ? Matrix4x4.CreateTranslation(renderOrigin.ToRelativeWorld(Vector3.Zero)) : Matrix4x4.Identity;
                gl.UniformMatrix4(uModelLoc, 1, false, (float*)&staticModel);
                DrawList(staticDraws, translucent, null);
            }

            if (translucent)
            {
                translucentBucketScratch.Clear();
                foreach (var ((bx, by), bucket) in blockBuckets)
                {
                    if (bucket.TranslucentDraws.Count == 0)
                        continue;

                    var offset = cameraRelative ? renderOrigin.BlockOffset(bx, by) : Vector3.Zero;
                    if (frustumPlanes != null && !BoxInFrustum(frustumPlanes, bucket.Min + offset, bucket.Max + offset))
                        continue;

                    var center = (bucket.Min + bucket.Max) * 0.5f + offset;
                    translucentBucketScratch.Add((bx, by, bucket, offset, Vector3.DistanceSquared(center, eye)));
                }
                translucentBucketScratch.Sort(BucketDistDescComparer);
                for (var i = 0; i < translucentBucketScratch.Count; i++)
                {
                    var (_, _, bucket, offset, _) = translucentBucketScratch[i];
                    var model = cameraRelative ? Matrix4x4.CreateTranslation(offset) : Matrix4x4.Identity;
                    gl.UniformMatrix4(uModelLoc, 1, false, (float*)&model);
                    DrawList(bucket.TranslucentDraws, true, null);
                }
            }
            else
            {
                foreach (var ((bx, by), bucket) in blockBuckets)
                {
                    var list = bucket.OpaqueDraws;
                    if (list.Count == 0)
                        continue;

                    var offset = cameraRelative ? renderOrigin.BlockOffset(bx, by) : Vector3.Zero;
                    if (frustumPlanes != null && !BoxInFrustum(frustumPlanes, bucket.Min + offset, bucket.Max + offset))
                        continue;

                    var model = cameraRelative ? Matrix4x4.CreateTranslation(offset) : Matrix4x4.Identity;
                    gl.UniformMatrix4(uModelLoc, 1, false, (float*)&model);
                    DrawList(list, false, null);
                }
            }

            var identity = Matrix4x4.Identity;
            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&identity);
        }

        private static bool BoxInFrustum(Vector4[] planes, Vector3 min, Vector3 max)
        {
            for (var i = 0; i < planes.Length; i++)
            {
                var p = planes[i];
                var x = p.X >= 0f ? max.X : min.X;
                var y = p.Y >= 0f ? max.Y : min.Y;
                var z = p.Z >= 0f ? max.Z : min.Z;
                if (p.X * x + p.Y * y + p.Z * z + p.W < 0f)
                    return false;
            }
            return true;
        }

        private static bool SphereInFrustum(Vector4[] planes, Vector3 center, float radius)
        {
            for (var i = 0; i < planes.Length; i++)
            {
                var p = planes[i];
                var len = MathF.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z);
                if (p.X * center.X + p.Y * center.Y + p.Z * center.Z + p.W < -radius * len)
                    return false;
            }
            return true;
        }

        private void DrawDynamic(List<DynamicObject> objects, bool translucent, Vector4[] frustumPlanes = null)
        {
            if (objects.Count == 0)
                return;

            var cellOffset = cameraRelative ? renderOrigin.Local : Vector3.Zero;
            var uploadedModel = false;
            if (translucent)
            {
                translucentDynamicScratch.Clear();
                for (var i = 0; i < objects.Count; i++)
                {
                    var obj = objects[i];
                    var pos = cameraRelative
                        ? (obj.HasLocalOrigin ? renderOrigin.ToRelative(obj.BlockX, obj.BlockY, obj.LocalOrigin) : renderOrigin.ToRelativeWorld(obj.WorldOrigin))
                        : obj.WorldOrigin;
                    var (band, _) = SelectDegradeBand(obj.Bands, pos, eye, obj.Scale.Z, obj.Indoor, cellOffset);
                    if (band.GfxId == 0 || !sharedGfxMeta.TryGetValue(band.GfxId, out var meta) || !meta.HasTranslucent)
                        continue;

                    if (frustumPlanes != null)
                    {
                        var maxScale = MathF.Max(MathF.Abs(obj.Scale.X), MathF.Max(MathF.Abs(obj.Scale.Y), MathF.Abs(obj.Scale.Z)));
                        if (!SphereInFrustum(frustumPlanes, pos, meta.BoundRadius * maxScale))
                            continue;
                    }

                    var sortPos = meta.SortCenter != Vector3.Zero
                        ? pos + Vector3.Transform(meta.SortCenter * obj.Scale, obj.WorldOrientation)
                        : pos;
                    translucentDynamicScratch.Add((obj, pos, Vector3.DistanceSquared(sortPos, eye)));
                }
                if (translucentDynamicScratch.Count == 0)
                    return;

                translucentDynamicScratch.Sort(DynamicDistDescComparer);
                for (var i = 0; i < translucentDynamicScratch.Count; i++)
                {
                    var (obj, pos, _) = translucentDynamicScratch[i];
                    var (band, target) = SelectDegradeBand(obj.Bands, pos, eye, obj.Scale.Z, obj.Indoor, cellOffset);
                    if (band.GfxId == 0 || !sharedGfxDraws.TryGetValue(band.GfxId, out var meshDraws) || meshDraws.Count == 0)
                        continue;

                    var model = BuildBillboardMatrix(pos, obj.WorldOrientation, obj.Scale, band.Mode, target);
                    if (obj.Indoor && indoorLightPoolActive)
                        BindLightsForObject(pos, sharedGfxMeta.TryGetValue(band.GfxId, out var tMeta) ? tMeta.BoundRadius * MathF.Max(MathF.Abs(obj.Scale.X), MathF.Max(MathF.Abs(obj.Scale.Y), MathF.Abs(obj.Scale.Z))) : 2f);
                    gl.UniformMatrix4(uModelLoc, 1, false, (float*)&model);
                    uploadedModel = true;
                    for (var j = 0; j < meshDraws.Count; j++)
                    {
                        var draw = meshDraws[j];
                        draw.Indoor = obj.Indoor;
                        DrawOne(draw, true, null, useDetailOverride: obj.IsBuilding && !draw.BaseBlend);
                    }
                }
            }
            else
            {
                for (var i = 0; i < objects.Count; i++)
                {
                    var obj = objects[i];
                    var pos = cameraRelative
                        ? (obj.HasLocalOrigin ? renderOrigin.ToRelative(obj.BlockX, obj.BlockY, obj.LocalOrigin) : renderOrigin.ToRelativeWorld(obj.WorldOrigin))
                        : obj.WorldOrigin;
                    var (band, target) = SelectDegradeBand(obj.Bands, pos, eye, obj.Scale.Z, obj.Indoor, cellOffset);
                    if (band.GfxId == 0 || !sharedGfxMeta.TryGetValue(band.GfxId, out var meta) || !meta.HasOpaque)
                        continue;

                    if (frustumPlanes != null)
                    {
                        var maxScale = MathF.Max(MathF.Abs(obj.Scale.X), MathF.Max(MathF.Abs(obj.Scale.Y), MathF.Abs(obj.Scale.Z)));
                        if (!SphereInFrustum(frustumPlanes, pos, meta.BoundRadius * maxScale))
                            continue;
                    }

                    if (!sharedGfxDraws.TryGetValue(band.GfxId, out var meshDraws) || meshDraws.Count == 0)
                        continue;

                    var model = BuildBillboardMatrix(pos, obj.WorldOrientation, obj.Scale, band.Mode, target);
                    if (obj.Indoor && indoorLightPoolActive)
                        BindLightsForObject(pos, sharedGfxMeta.TryGetValue(band.GfxId, out var tMeta) ? tMeta.BoundRadius * MathF.Max(MathF.Abs(obj.Scale.X), MathF.Max(MathF.Abs(obj.Scale.Y), MathF.Abs(obj.Scale.Z))) : 2f);
                    gl.UniformMatrix4(uModelLoc, 1, false, (float*)&model);
                    uploadedModel = true;
                    for (var j = 0; j < meshDraws.Count; j++)
                    {
                        var draw = meshDraws[j];
                        draw.Indoor = obj.Indoor;
                        DrawOne(draw, false, null, useDetailOverride: obj.IsBuilding && !draw.BaseBlend);
                    }
                }
            }

            if (uploadedModel)
            {
                var identity = Matrix4x4.Identity;
                gl.UniformMatrix4(uModelLoc, 1, false, (float*)&identity);
            }
        }

        private static Matrix4x4 BuildBillboardMatrix(Vector3 origin, Quaternion orientation, Vector3 scale, int mode, Vector3 target)
        {
            var rot = Matrix4x4.CreateFromQuaternion(orientation);
            if (mode == 2)
            {
                // Full billboard: align local +Y away from viewer so front faces (-Y) face the camera, keeping +Z upright.
                var y = target;
                var x = Vector3.Cross(y, Vector3.UnitZ);
                if (x.LengthSquared() < 1e-6f)
                    x = Vector3.UnitX;
                else
                    x = Vector3.Normalize(x);
                var z = Vector3.Cross(x, y);
                rot = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
            }
            else if (mode >= 3 && mode <= 5)
            {
                // Retail rotate_around_axis_to_vector (axis 0=X, 1=Y, 2=Z; mode 5 = upright foliage card).
                var r0 = new Vector3(rot.M11, rot.M12, rot.M13);
                var r1 = new Vector3(rot.M21, rot.M22, rot.M23);
                var r2 = new Vector3(rot.M31, rot.M32, rot.M33);
                var a = mode == 3 ? r0 : mode == 4 ? r1 : r2;
                var p = target - a * Vector3.Dot(a, target);
                if (p.LengthSquared() > 1e-8f)
                {
                    p = Vector3.Normalize(p);
                    if (MathF.Abs(Vector3.Dot(p, a)) <= 0.001f)
                    {
                        var cross = Vector3.Cross(p, a);
                        if (mode == 3)
                        {
                            r2 = p;
                            r1 = cross;
                        }
                        else if (mode == 4)
                        {
                            r0 = p;
                            r2 = cross;
                        }
                        else
                        {
                            r1 = p;
                            r0 = cross;
                        }
                        rot = new Matrix4x4(
                            r0.X, r0.Y, r0.Z, 0,
                            r1.X, r1.Y, r1.Z, 0,
                            r2.X, r2.Y, r2.Z, 0,
                            0, 0, 0, 1);
                    }
                }
            }

            return Matrix4x4.CreateScale(scale) * rot * Matrix4x4.CreateTranslation(origin);
        }
    }
}
