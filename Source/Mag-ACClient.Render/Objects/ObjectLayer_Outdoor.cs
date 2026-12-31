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
        /// Puts the active particles into the alpha lists with dynamic retail DIDDegrade LOD selection, billboard alignment, and per-particle transparency.
        /// </summary>
        private void QueueParticles(IReadOnlyList<ParticleEmitter> emitters, Func<ParticleEmitter, bool> filter)
        {
            if (animatedBuilder == null || emitters == null)
                return;

            for (var ei = 0; ei < emitters.Count; ei++)
            {
                var emitter = emitters[ei];
                var gfxId = emitter.GfxObjId;
                var particles = emitter.Particles;
                if (gfxId == 0 || emitter.DegradedOut || particles.Count == 0 || !filter(emitter))
                    continue;

                var bands = EnsureParticleBands(gfxId);
                var emitterPos = renderOrigin.ToRelativeWorld(emitter.Origin);
                var bounds = sharedGfxMeta.TryGetValue(bands[0].GfxId, out var meta) ? meta.Bounds : default;
                currentOrder = GetDrawOrder(emitter.CellId, null, emitterPos);
                for (var pi = 0; pi < particles.Count; pi++)
                {
                    var p = particles[pi];
                    if (p.CurrentTrans >= 1f)
                        continue;

                    var pos = renderOrigin.ToRelativeWorld(p.WorldOrigin);
                    var sortCenter = pos + Vector3.Transform(bounds.SortCenter * p.CurrentScale, p.WorldOrientation);
                    var (band, target) = SelectDegradeBand(bands, emitterPos, sortCenter, eye, p.CurrentScale, !emitter.Indoor, renderOrigin.Local, particle: true);
                    if (band.GfxId == 0 || !sharedGfxDraws.TryGetValue(band.GfxId, out var meshDraws))
                        continue;

                    var model = BuildBillboardMatrix(pos, p.WorldOrientation, new Vector3(p.CurrentScale), band.Mode, target);
                    if (emitter.Indoor)
                        BindObjectLights(Vector3.Transform(bounds.SphereCenter, model), bounds.SphereRadius * p.CurrentScale);
                    SetModel(model);
                    currentDistSq = Vector3.DistanceSquared(sortCenter, eye);
                    var scrolls = UploadTexScroll(band.GfxId);
                    foreach (var draw in meshDraws)
                    {
                        draw.Indoor = emitter.Indoor;
                        DrawOne(draw, null, Math.Clamp(1f - p.CurrentTrans, 0f, 1f), forceWrap: scrolls);
                    }
                }
            }
            ResetPart();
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
            foreach (var (gfxId, scroll) in GfxTexScroll)
                GfxTexScroll[gfxId] = (scroll.Velocity, WrapSkyUvOffset(scroll.Offset, scroll.Velocity, deltaTime));
        }

        public void ApplyTexVelocities(VisualHookState hooks, uint[] partGfxIds) => ApplyTexVelocities(hooks, partGfxIds, static id => id);

        // retail: CPhysicsObj::SetTextureVelocity, CPhysicsObj::SetPartTextureVelocity
        private void ApplyTexVelocities<T>(VisualHookState hooks, IReadOnlyList<T> parts, Func<T, uint> gfxIdOf)
        {
            foreach (var (part, velocity) in hooks.NewTexVelocities)
                for (var i = 0; i < parts.Count; i++)
                    if (part == i || part == VisualHookState.AllParts)
                        SetGfxTexVelocity(gfxIdOf(parts[i]), velocity);
            hooks.NewTexVelocities.Clear();
        }

        // retail: CPhysics::AddGfxVelocity
        private void SetGfxTexVelocity(uint gfxId, Vector2 velocity)
        {
            if (velocity == Vector2.Zero)
                GfxTexScroll.Remove(gfxId);
            else
                GfxTexScroll[gfxId] = (velocity, GfxTexScroll.TryGetValue(gfxId, out var scroll) ? scroll.Offset : Vector2.Zero);
        }

        private bool UploadTexScroll(uint gfxId)
        {
            var scrolls = GfxTexScroll.TryGetValue(gfxId, out var scroll);
            SetUvOffset(scroll.Offset);
            return scrolls;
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

            Begin(viewProjection, eye, sky, skyPass: true, cameraOrigin: cameraOrigin, skyFogOverride: fogOverride);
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
                        DrawOne(skyDraws[start + di], false);
                    if (beforeSkyEmitters.TryGetValue(modelId, out var emitters) && emitters.Count > 0)
                        DrawSkyParticles(emitters, eye, cameraOrigin);
                }
            }
            else
                DrawList(skyDraws, after);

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

                var sortOffset = sharedGfxMeta.TryGetValue(bands[0].GfxId, out var meta) ? meta.Bounds.SortCenter : Vector3.Zero;
                for (var pi = 0; pi < particles.Count; pi++)
                {
                    var p = particles[pi];
                    if (p.CurrentTrans >= 1f)
                        continue;

                    var renderPos = p.WorldOrigin + skyOrigin;
                    var sortCenter = renderPos + Vector3.Transform(sortOffset * p.CurrentScale, p.WorldOrientation);
                    // each faces the viewer by itself, as retail's do only near their emitter (RETAIL-BUGS 21)
                    var (band, target) = SelectDegradeBand(bands, sortCenter, sortCenter, eyePos, p.CurrentScale, false, particle: true);
                    if (band.GfxId == 0)
                        continue;

                    batch.Add((band.GfxId, band.Mode, renderPos, p.WorldOrientation, p.CurrentScale, p.CurrentTrans, target, Vector3.DistanceSquared(sortCenter, eyePos)));
                }
            }

            if (batch.Count == 0)
                return;

            batch.Sort(ParticleDistDescComparer);
            SetUvOffset(Vector2.Zero);
            foreach (var (gfxId, mode, renderPos, orientation, scale, trans, target, _) in batch)
            {
                if (!sharedGfxDraws.TryGetValue(gfxId, out var meshDraws) || meshDraws.Count == 0)
                    continue;

                SetModel(BuildBillboardMatrix(renderPos, orientation, new Vector3(scale), mode, target));
                var alpha = Math.Clamp(1f - trans, 0f, 1f);
                foreach (var draw in meshDraws)
                {
                    draw.Indoor = false;
                    DrawOne(draw, null, alpha);
                }
            }

            SetModel(Matrix4x4.Identity);
        }

        /// <summary>
        /// Draws the static outdoor objects. Their clip-mapped and translucent surfaces wait for <see cref="RenderOutdoorTranslucent"/>.
        /// </summary>
        public void RenderOutdoorStatic(Matrix4x4 viewProjection, RenderOrigin cameraOrigin, SkyState sky, Func<AnimatedObject, bool> animatedFilter = null, Vector4[] frustumPlanes = null)
        {
            buildingOrders.Clear();
            if (draws.Count == 0 && dynamicObjects.Count == 0 && staticAnimatedObjects.Count == 0)
                return;

            BeginOutdoor(viewProjection, cameraOrigin, sky);
            foreach (var ((bx, by), bucket) in blockBuckets)
            {
                if (bucket.Draws.Count == 0 || !IsBlockDrawn(bx, by))
                    continue;

                foreach (var cellId in bucket.BuildingCells)
                    if (TryGetCellOrder(cellId, out var order))
                        buildingOrders.Add(order);

                var offset = renderOrigin.BlockOffset(bx, by);
                if (frustumPlanes != null && !BoxInFrustum(frustumPlanes, bucket.Min + offset, bucket.Max + offset))
                    continue;

                SetModel(Matrix4x4.CreateTranslation(offset));
                DrawList(bucket.Draws);
            }
            DrawDynamic(dynamicObjects, frustumPlanes);
            DrawAnimatedList(staticAnimatedObjects, animatedFilter, frustumPlanes);
            End();
        }

        public void RenderOutdoorLive(Matrix4x4 viewProjection, RenderOrigin cameraOrigin, SkyState sky, Func<AnimatedObject, bool> animatedFilter = null, Vector4[] frustumPlanes = null)
        {
            if (animatedObjects.Count == 0)
                return;

            BeginOutdoor(viewProjection, cameraOrigin, sky);
            DrawAnimatedList(animatedObjects, animatedFilter, frustumPlanes);
            End();
        }

        /// <summary>
        /// Draws the clip-mapped and translucent surfaces left by the outdoor passes together with the particles, far to near, up to the last group.
        /// That one waits for <see cref="RenderOutdoorLastTranslucent"/>, as retail draws the weather before it.
        /// </summary>
        public void RenderOutdoorTranslucent(Matrix4x4 viewProjection, RenderOrigin cameraOrigin, SkyState sky, IReadOnlyList<ParticleEmitter> emitters, Func<ParticleEmitter, bool> emitterFilter)
        {
            BeginOutdoor(viewProjection, cameraOrigin, sky);
            QueueParticles(emitters, emitterFilter);
            FlushLandGroups();
            End();
        }

        public void RenderOutdoorLastTranslucent(Matrix4x4 viewProjection, RenderOrigin cameraOrigin, SkyState sky)
        {
            BeginOutdoor(viewProjection, cameraOrigin, sky);
            FlushAlphaLists();
            End();
        }

        private void BeginOutdoor(Matrix4x4 viewProjection, RenderOrigin cameraOrigin, SkyState sky)
        {
            Begin(viewProjection, Vector3.Zero, sky, skyPass: false, cameraOrigin: cameraOrigin);
            passViews = OutdoorViews;
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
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

        // retail: DrawBuilding always goes by the shell's own distance
        private (DegradeBand Band, Vector3 Target) SelectDynamicBand(DynamicObject obj, Vector3 pos, Vector3 cellOffset) =>
            SelectDegradeBand(obj.Bands, obj.IsBuilding ? pos + obj.SortCenterOffset : pos + obj.ObjectOffset, pos + obj.SortCenterOffset, eye, obj.Scale.Z, !obj.Indoor && !obj.IsBuilding, cellOffset);

        private readonly record struct DynamicDraw(DynamicObject Object, DegradeBand Band, Vector3 Target, Vector3 Position, List<Draw> Draws, int Order, float DistSq, int Sequence);

        private static readonly IComparer<DynamicDraw> DynamicDrawComparer =
            Comparer<DynamicDraw>.Create((a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.DistSq != b.DistSq ? b.DistSq.CompareTo(a.DistSq) : a.Sequence.CompareTo(b.Sequence));

        private readonly List<DynamicDraw> dynamicDrawScratch = new List<DynamicDraw>();

        /// <summary>
        /// Draws the parts in retail's order.
        /// It shows where two are in one place, as in some plants: the first drawn stays.
        /// </summary>
        private void DrawDynamic(List<DynamicObject> objects, Vector4[] frustumPlanes = null)
        {
            if (objects.Count == 0)
                return;

            dynamicDrawScratch.Clear();
            var cellOffset = cameraRelative ? renderOrigin.Local : Vector3.Zero;
            for (var i = 0; i < objects.Count; i++)
            {
                var obj = objects[i];
                var pos = cameraRelative
                    ? (obj.HasLocalOrigin ? renderOrigin.ToRelative(obj.BlockX, obj.BlockY, obj.LocalOrigin) : renderOrigin.ToRelativeWorld(obj.WorldOrigin))
                    : obj.WorldOrigin;
                var (band, target) = SelectDynamicBand(obj, pos, cellOffset);
                if (band.GfxId == 0 || !sharedGfxDraws.TryGetValue(band.GfxId, out var meshDraws) || meshDraws.Count == 0)
                    continue;

                if (obj.IsBuilding && TryGetCellOrder(obj.CellId, out var buildingOrder))
                    buildingOrders.Add(buildingOrder);

                if (frustumPlanes != null && !SphereInFrustum(frustumPlanes, pos, sharedGfxMeta[band.GfxId].BoundRadius * MaxScale(obj)))
                    continue;

                // retail: CSortCell draws its building before its objects
                var distSq = obj.IsBuilding ? float.MaxValue : Vector3.DistanceSquared(pos + obj.SortCenterOffset, eye);
                dynamicDrawScratch.Add(new DynamicDraw(obj, band, target, pos, meshDraws, GetDrawOrder(obj.CellId, obj.ShadowCellIds, pos + obj.ObjectOffset), distSq, i));
            }

            dynamicDrawScratch.Sort(DynamicDrawComparer);
            foreach (var (obj, band, target, pos, meshDraws, order, distSq, _) in dynamicDrawScratch)
            {
                var model = BuildBillboardMatrix(pos, obj.WorldOrientation, obj.Scale, band.Mode, target);
                if (obj.Indoor)
                {
                    var bounds = sharedGfxMeta[band.GfxId].Bounds;
                    BindObjectLights(Vector3.Transform(bounds.SphereCenter, model), bounds.SphereRadius * MaxScale(obj));
                }
                SetModel(model);
                currentOrder = order;
                currentDistSq = distSq;
                var scrolls = UploadTexScroll(band.GfxId);
                for (var j = 0; j < meshDraws.Count; j++)
                {
                    var draw = meshDraws[j];
                    // retail: D3DPolyRender::DrawMesh leaves out a building's surfaces without a texture
                    if (obj.IsBuilding && ObjectBuilder.IsUntexturedHelperSurface(draw.Surface.Flags))
                        continue;
                    draw.Indoor = obj.Indoor;
                    DrawOne(draw, useDetailOverride: obj.IsBuilding, forceWrap: scrolls);
                }
            }
            ResetPart();
        }

        private static float MaxScale(DynamicObject obj) => MathF.Max(MathF.Abs(obj.Scale.X), MathF.Max(MathF.Abs(obj.Scale.Y), MathF.Abs(obj.Scale.Z)));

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
