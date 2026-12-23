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
        /// Registers animated characters or creatures drawn per frame with their current pose, ObjDesc overrides, and attached children.
        /// </summary>
        public void AddAnimatedObjects(IEnumerable<AnimatedObject> objects, ObjectBuilder builder)
        {
            animatedBuilder = builder;
            animatedObjects.AddRange(objects);
        }

        /// <summary>
        /// Replaces the active animated object list and frees GPU buffers for any object (or attached child) no longer live.
        /// </summary>
        public void SyncAnimatedObjects(IEnumerable<AnimatedObject> liveObjects)
        {
            var changed = false;
            if (liveObjects is IReadOnlyList<AnimatedObject> list)
            {
                if (list.Count != animatedObjects.Count)
                    changed = true;
                else
                {
                    for (var i = 0; i < list.Count; i++)
                        if (!ReferenceEquals(list[i], animatedObjects[i]))
                        {
                            changed = true;
                            break;
                        }
                }
                if (!changed)
                    return;

                animatedObjects.Clear();
                for (var i = 0; i < list.Count; i++)
                    animatedObjects.Add(list[i]);
            }
            else
            {
                animatedObjects.Clear();
                if (liveObjects != null)
                    animatedObjects.AddRange(liveObjects);
                changed = true;
            }

            if (changed)
                PruneAnimatedCache();
        }

        public void SetStaticAnimatedObjects(IEnumerable<AnimatedObject> staticObjects)
        {
            staticAnimatedObjects.Clear();
            if (staticObjects != null)
                staticAnimatedObjects.AddRange(staticObjects);

            PruneAnimatedCache();
        }

        /// <summary>
        /// Advances the texture-eviction frame counter and frees a bounded number of expired zero-refcount GPU textures.
        /// </summary>
        public void BeginFrame()
        {
            frameCounter++;
            if (blockListsDirty)
                RebuildBlockLists();
            PurgeUnusedTextures(forceAll: false);
        }

        /// <summary>
        /// Incrementally pre-uploads GPU meshes/textures (one part at a time, including level-0 degrade bands, attached children, and static animated scenery)
        /// for objects near the viewer within a strict wall-clock budget so neither portal space nor the first world frame hitches.
        /// </summary>
        public bool PrewarmAnimatedObjects(double maxMilliseconds, int centerBlockX = int.MinValue, int centerBlockY = int.MinValue, Vector3 viewerWorldOrigin = default, bool indoorOnly = false)
        {
            if (animatedBuilder == null || (animatedObjects.Count == 0 && staticAnimatedObjects.Count == 0))
                return true;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < animatedObjects.Count; i++)
            {
                var obj = animatedObjects[i];
                if (IsPrewarmCandidate(obj, centerBlockX, centerBlockY, viewerWorldOrigin, indoorOnly, out var prewarmBands) && !PrewarmAnimatedTree(obj, prewarmBands, sw, maxMilliseconds))
                    return false;
            }
            for (var i = 0; i < staticAnimatedObjects.Count; i++)
            {
                var obj = staticAnimatedObjects[i];
                if (IsPrewarmCandidate(obj, centerBlockX, centerBlockY, viewerWorldOrigin, indoorOnly, out var prewarmBands) && !PrewarmAnimatedTree(obj, prewarmBands, sw, maxMilliseconds))
                    return false;
            }
            return true;
        }

        private bool PrewarmAnimatedTree(AnimatedObject obj, bool prewarmPrimaryBands, System.Diagnostics.Stopwatch sw, double maxMilliseconds)
        {
            if (obj == null)
                return true;

            var entry = GetOrCreateEntryShell(obj);
            if (entry.Prewarmed && (!prewarmPrimaryBands || entry.BandsPrewarmed))
            {
                for (var i = 0; i < obj.Children.Count; i++)
                    if (!PrewarmAnimatedTree(obj.Children[i].Child, prewarmPrimaryBands, sw, maxMilliseconds))
                        return false;
                return true;
            }

            if (entry.Prewarmed && prewarmPrimaryBands && !entry.BandsPrewarmed)
                entry.NextPrewarmPart = 0;

            while (entry.NextPrewarmPart < entry.Parts.Length)
            {
                var partIdx = entry.NextPrewarmPart++;
                var partEntry = EnsureAnimatedPart(obj, entry, partIdx, prewarmPrimaryBands);
                if (partEntry != null && sw.Elapsed.TotalMilliseconds >= maxMilliseconds)
                    return false;
            }
            entry.Prewarmed = true;
            if (prewarmPrimaryBands)
                entry.BandsPrewarmed = true;

            for (var i = 0; i < obj.Children.Count; i++)
                if (!PrewarmAnimatedTree(obj.Children[i].Child, prewarmPrimaryBands, sw, maxMilliseconds))
                    return false;
            return true;
        }

        private void PruneAnimatedCache()
        {
            if (animatedCache.Count == 0)
                return;

            liveAnimScratch.Clear();
            foreach (var obj in animatedObjects)
                CollectAnimatedTree(obj, liveAnimScratch);
            foreach (var obj in staticAnimatedObjects)
                CollectAnimatedTree(obj, liveAnimScratch);
            if (portalTunnelObject != null)
                CollectAnimatedTree(portalTunnelObject, liveAnimScratch);
            foreach (var pObj in previewObjects)
                CollectAnimatedTree(pObj, liveAnimScratch);

            staleAnimScratch.Clear();
            foreach (var cached in animatedCache.Keys)
                if (!liveAnimScratch.Contains(cached))
                    staleAnimScratch.Add(cached);

            for (var i = 0; i < staleAnimScratch.Count; i++)
            {
                var obj = staleAnimScratch[i];
                DeleteAnimatedEntry(animatedCache[obj]);
                animatedCache.Remove(obj);
            }
        }

        private static void CollectAnimatedTree(AnimatedObject obj, HashSet<AnimatedObject> set)
        {
            if (obj == null || !set.Add(obj))
                return;

            foreach (var attached in obj.Children)
                CollectAnimatedTree(attached.Child, set);
        }

        public void ClearPortalTunnel()
        {
            portalTunnelObject = null;
            PruneAnimatedCache();
        }

        /// <summary>
        /// Clears cached character-creation preview references and prunes their GPU entries.
        /// </summary>
        public void ClearCharacterPreview()
        {
            previewObjects.Clear();
            PruneAnimatedCache();
        }

        public void RemoveCharacterPreview(AnimatedObject obj)
        {
            if (obj != null && previewObjects.Remove(obj))
                PruneAnimatedCache();
        }

        /// <summary>
        /// Right-handed OpenGL perspective projection mapping [near, far] to NDC [-1, +1] (full depth buffer precision).
        /// </summary>
        public static Matrix4x4 CreateOpenGlPerspective(float fovY, float aspect, float near, float far)
        {
            var yScale = 1f / MathF.Tan(fovY * 0.5f);
            var xScale = yScale / aspect;
            var range = near - far;
            return new Matrix4x4(
                xScale, 0f, 0f, 0f,
                0f, yScale, 0f, 0f,
                0f, 0f, (far + near) / range, -1f,
                0f, 0f, 2f * far * near / range, 0f);
        }

        /// <summary>
        /// Renders the 3D Character Creation preview turntable inside the currently active GL viewport/scissor box.
        /// </summary>
        public void RenderCharacterPreview(AnimatedObject character, AnimatedObject background, Vector3 cameraPos, float headingDegrees, float vfovRadians, float aspect)
        {
            if (character == null || animatedBuilder == null)
                return;

            previewObjects.Add(character);
            if (background != null)
                previewObjects.Add(background);

            var view = Matrix4x4.CreateLookAt(cameraPos, cameraPos + Vector3.UnitY, Vector3.UnitZ);
            var proj = CreateOpenGlPerspective(vfovRadians, Math.Max(0.1f, aspect), 0.1f, 200f);
            var viewProj = view * proj;
            // Retail gmCG3DView::Update / CreatureMode::CreatureMode lighting: ambient 0.30 white, directional light (0.3, -1.9, 0.65) intensity 2.0 white.
            var previewSky = new SkyState
            {
                AmbientLevel = 0.3f,
                AmbientColor = Vector3.One,
                SunVector = Vector3.Normalize(new Vector3(0.30f, -1.90f, 0.65f)) * 2f,
                SunColor = Vector3.One,
                FogStart = 0f,
                FogEnd = 0f,
                FogColor = Vector3.Zero
            };

            // Retail Frame::set_heading uses clockwise-from-North heading: positive heading rotates CW from above (-angle around +Z).
            var rot = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -headingDegrees * (MathF.PI / 180f));
            Begin(viewProj, cameraPos, previewSky, skyPass: false, indoorOnly: false, overrideLights: Array.Empty<PointLight>(), applySunAmbientBoost: false);
            gl.Enable(EnableCap.DepthTest);
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            if (background != null)
                DrawAnimatedObject(background, Vector3.Zero, Quaternion.Identity, translucent: false);
            DrawAnimatedObject(character, Vector3.Zero, rot, translucent: false);

            gl.Enable(EnableCap.Blend);
            gl.DepthMask(false);
            stateBlendValid = false;
            if (background != null)
                DrawAnimatedObject(background, Vector3.Zero, Quaternion.Identity, translucent: true);
            DrawAnimatedObject(character, Vector3.Zero, rot, translucent: true);
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            gl.Disable(EnableCap.CullFace);

            var identity = Matrix4x4.Identity;
            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&identity);
            gl.Uniform2(uUvOffsetLoc, 0f, 0f);
            gl.Uniform1(uForceFarDepthLoc, 0);
        }

        /// <summary>
        /// Draws the 3D retail Portal Space tunnel (0x02000306 / 0x030005AC) using retail's CreatureMode camera at (0.24, -2.7, 0.88) looking +Y,
        /// rolled by <paramref name="rollDegrees"/> around +Y with retail CreatureMode directional light (0.3, -1.9, 0.65) intensity 2.0.
        /// </summary>
        public void RenderPortalTunnel(AnimatedObject tunnel, float vfovRadians, float aspect, float zNear = 0.1f, float rollDegrees = 0f)
        {
            if (tunnel == null || animatedBuilder == null)
                return;

            portalTunnelObject = tunnel;
            var eyePos = new Vector3(0.24f, -2.7f, 0.88f);
            var rollRad = rollDegrees * (MathF.PI / 180f);
            var up = new Vector3(-MathF.Sin(rollRad), 0f, MathF.Cos(rollRad));
            var view = Matrix4x4.CreateLookAt(eyePos, eyePos + Vector3.UnitY, up);
            var proj = CreateOpenGlPerspective(vfovRadians, aspect, MathF.Max(0.0002f, zNear), 2000f);
            var viewProj = view * proj;
            var portalSky = new SkyState
            {
                AmbientLevel = 0.3f,
                AmbientColor = Vector3.One,
                SunVector = Vector3.Normalize(new Vector3(0.3f, -1.9f, 0.65f)) * 2f,
                SunColor = Vector3.One,
                FogStart = 0f,
                FogEnd = 0f,
                FogColor = Vector3.Zero
            };

            Begin(viewProj, eyePos, portalSky, skyPass: false, indoorOnly: false, overrideLights: Array.Empty<PointLight>(), applySunAmbientBoost: false);
            gl.Disable(EnableCap.CullFace);
            DrawAnimatedObject(tunnel, Vector3.Zero, Quaternion.Identity, translucent: false);

            gl.Enable(EnableCap.Blend);
            gl.DepthMask(false);
            stateBlendValid = false;
            DrawAnimatedObject(tunnel, Vector3.Zero, Quaternion.Identity, translucent: true);
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);

            var identity = Matrix4x4.Identity;
            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&identity);
            gl.Uniform2(uUvOffsetLoc, 0f, 0f);
            gl.Uniform1(uForceFarDepthLoc, 0);
        }

        private void CollectAnimatedDynamicLights(AnimatedObject obj, Vector3 rootOrigin, Quaternion rootOrientation, Vector3 shaderEye)
        {
            if (obj == null)
                return;

            if (!obj.EffectiveNoDraw && obj.EffectiveLightsEnabled && obj.SetupLights != null)
            {
                var lights = obj.SetupLights;
                for (var li = 0; li < lights.Length; li++)
                {
                    var info = lights[li];
                    if (info.Falloff <= 0f || info.Intensity <= 0f)
                        continue;

                    var lPos = rootOrigin + Vector3.Transform(info.ViewerSpaceLocation.Origin, rootOrientation);
                    var distSq = Vector3.DistanceSquared(lPos, shaderEye);
                    var maxRange = info.Falloff * 1.5f + 32f;
                    if (distSq <= maxRange * maxRange)
                    {
                        var c = info.Color;
                        lightScratch.Add((new PointLight
                        {
                            Position = lPos,
                            Color = new Vector3((c >> 16 & 0xFF) / 255f, (c >> 8 & 0xFF) / 255f, (c & 0xFF) / 255f),
                            Intensity = info.Intensity,
                            Falloff = info.Falloff
                        }, distSq));
                    }
                }
            }

            foreach (var attached in obj.Children)
            {
                var (childOrigin, childRot) = obj.GetChildWorldTransform(attached.Location, rootOrigin, rootOrientation, obj.Scale);
                CollectAnimatedDynamicLights(attached.Child, childOrigin, childRot, shaderEye);
            }
        }

        private void DrawAnimatedList(List<AnimatedObject> objects, bool translucent, Func<AnimatedObject, bool> filter = null, Vector4[] frustumPlanes = null)
        {
            if (objects.Count == 0 || animatedBuilder == null)
                return;

            if (translucent)
            {
                translucentAnimatedScratch.Clear();
                for (var i = 0; i < objects.Count; i++)
                {
                    var obj = objects[i];
                    if (filter != null && !filter(obj))
                        continue;

                    var rootOrigin = ResolveAnimatedOrigin(obj);
                    if (frustumPlanes != null && !obj.IsLocalPlayer && !SphereInFrustum(frustumPlanes, obj, rootOrigin))
                        continue;

                    translucentAnimatedScratch.Add((obj, rootOrigin, Vector3.DistanceSquared(rootOrigin, eye)));
                }
                translucentAnimatedScratch.Sort(AnimatedDistDescComparer);
                for (var i = 0; i < translucentAnimatedScratch.Count; i++)
                {
                    var (obj, rootOrigin, _) = translucentAnimatedScratch[i];
                    DrawAnimatedObject(obj, rootOrigin, obj.WorldOrientation, true);
                }
            }
            else
            {
                foreach (var obj in objects)
                {
                    if (filter != null && !filter(obj))
                        continue;

                    var rootOrigin = ResolveAnimatedOrigin(obj);
                    if (frustumPlanes != null && !obj.IsLocalPlayer && !SphereInFrustum(frustumPlanes, obj, rootOrigin))
                        continue;

                    DrawAnimatedObject(obj, rootOrigin, obj.WorldOrientation, false);
                }
            }

            var identity = Matrix4x4.Identity;
            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&identity);
            gl.Uniform2(uUvOffsetLoc, 0f, 0f);
            gl.Uniform1(uForceFarDepthLoc, 0);
        }

        private static bool SphereInFrustum(Vector4[] planes, AnimatedObject obj, Vector3 rootOrigin)
        {
            var (center, radius) = obj.GetSelectionSphere(rootOrigin);
            var pad = MathF.Max(radius, 1f) + 2f;
            for (var i = 0; i < planes.Length; i++)
            {
                var p = planes[i];
                var len = MathF.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z);
                if (p.X * center.X + p.Y * center.Y + p.Z * center.Z + p.W < -pad * len)
                    return false;
            }
            return true;
        }

        private void DrawAnimatedObject(AnimatedObject obj, Vector3 rootOrigin, Quaternion rootOrientation, bool translucent, float inheritedFadeAlpha = 1f)
        {
            var hooks = obj.Sequencer.Hooks;
            var effectiveFade = Math.Clamp(obj.LocalFadeAlpha * inheritedFadeAlpha, 0f, 1f);
            var localFadeTrans = 1f - effectiveFade;

            // Retail CPartArray::SetNoDrawInternal and SetTranslucencyInternal are non-hierarchical; children still draw when only parent NoDraw/translucency hides the parent.
            if (!obj.NoDraw && localFadeTrans < 1f)
            {
                var effectiveScale = obj.EffectiveScale;
                var entry = EnsureAnimatedEntry(obj);
                for (var i = 0; i < obj.Parts.Count; i++)
                {
                    var partEntry = entry.Parts[i];
                    if (partEntry == null || hooks.IsPartHidden(i))
                        continue;

                    var partTrans = Math.Clamp(MathF.Max(hooks.GetPartTranslucency(i), localFadeTrans), 0f, 1f);
                    if (partTrans >= 1f)
                        continue;

                    float? emissiveOverride = hooks.PartLuminous.TryGetValue(i, out var pLum) && pLum.Active ? pLum.Value : hooks.CurrentLuminous;
                    float? diffuseOverride = hooks.PartDiffuse.TryGetValue(i, out var pDiff) && pDiff.Active ? pDiff.Value : hooks.CurrentDiffuse;
                    if (obj.ClickFlashRemaining > 0.0)
                    {
                        // retail: UIElement_SmartBoxWrapper::ApplyLighting flashes a clicked object bright and dim, 0.2 s each, five times over
                        var bright = ((int)((1.0 - obj.ClickFlashRemaining) / 0.2) & 1) == 0;
                        emissiveOverride = bright ? 0.99f : 0f;
                        diffuseOverride = bright ? 1f : 0.35f;
                    }
                    var hasPartUv = hooks.PartTexOffset.TryGetValue(i, out var pUv);
                    var uvOffset = hasPartUv ? pUv : hooks.TexOffset;
                    var forceWrap = uvOffset != Vector2.Zero || hooks.TexVelocity != Vector2.Zero || hooks.PartTexVelocity.ContainsKey(i);

                    List<Draw> partDraws;
                    Matrix4x4 model;
                    if (partEntry.Bands != null)
                    {
                        var part = obj.Parts[i];
                        var (partPos, partRot) = obj.GetPartWorldPose(i, rootOrigin, rootOrientation, obj.Scale);
                        // retail: CPhysicsObj::UpdateViewerDistance goes by each part's sort centre near the viewer, and by the object's own place further off
                        var toRoot = rootOrigin - eye;
                        var distanceOrigin = toRoot.X * toRoot.X + toRoot.Y * toRoot.Y >= DegradeDistance * DegradeDistance
                            ? rootOrigin
                            : partPos + Vector3.Transform(partEntry.SortCenter * part.DefaultScale * effectiveScale, partRot);
                        var (band, target) = SelectDegradeBand(partEntry.Bands, distanceOrigin, eye, part.DefaultScale.Z * effectiveScale, obj.Indoor, cameraRelative ? renderOrigin.Local : Vector3.Zero);
                        if (band.GfxId == 0)
                            continue;

                        partDraws = GetOrCreateAnimatedBandDraws(obj, part, partEntry, band.GfxId);
                        if (partDraws == null || partDraws.Count == 0)
                            continue;

                        var meshScale = part.DefaultScale * effectiveScale;
                        model = band.Mode != 1
                            ? BuildBillboardMatrix(partPos, partRot, meshScale, band.Mode, target)
                            : Matrix4x4.CreateScale(meshScale) * Matrix4x4.CreateFromQuaternion(partRot) * Matrix4x4.CreateTranslation(partPos);
                    }
                    else
                    {
                        partDraws = partEntry.DefaultDraws;
                        if (partDraws == null || partDraws.Count == 0)
                            continue;

                        model = obj.GetPartWorldMatrix(i, rootOrigin, rootOrientation, obj.Scale);
                    }

                    gl.UniformMatrix4(uModelLoc, 1, false, (float*)&model);
                    gl.Uniform2(uUvOffsetLoc, uvOffset.X, uvOffset.Y);

                    foreach (var draw in partDraws)
                    {
                        draw.Indoor = obj.Indoor;
                        DrawOne(draw, translucent, null, partTrans > 0f ? 1f - partTrans : null, emissiveOverride, diffuseOverride, forceWrap: forceWrap);
                    }
                }
            }

            foreach (var attached in obj.Children)
            {
                var (childOrigin, childRot) = obj.GetChildWorldTransform(attached.Location, rootOrigin, rootOrientation, obj.Scale);
                DrawAnimatedObject(attached.Child, childOrigin, childRot, translucent, effectiveFade);
            }
        }

        private List<Draw> GetOrCreateAnimatedBandDraws(AnimatedObject obj, ResolvedPart part, AnimatedPartEntry partEntry, uint bandGfxId)
        {
            partEntry.BandDraws ??= new Dictionary<uint, List<Draw>>();
            if (partEntry.BandDraws.TryGetValue(bandGfxId, out var cached))
                return cached;

            var list = new List<Draw>();
            foreach (var d in animatedBuilder.BuildGfxDraws(bandGfxId, part.TextureMap, obj.Appearance.PaletteId, obj.CompositePalette))
            {
                var created = CreateDraw(d, null);
                if (created != null)
                    list.Add(created);
            }
            partEntry.BandDraws[bandGfxId] = list;
            return list;
        }

        private AnimatedEntry GetOrCreateEntryShell(AnimatedObject obj)
        {
            if (animatedCache.TryGetValue(obj, out var entry) && entry.Version == obj.AppearanceVersion && entry.IsLocalPlayer == obj.IsLocalPlayer)
                return entry;

            if (entry != null)
                DeleteAnimatedEntry(entry);

            entry = new AnimatedEntry
            {
                Version = obj.AppearanceVersion,
                IsLocalPlayer = obj.IsLocalPlayer,
                Parts = new AnimatedPartEntry[obj.Parts.Count]
            };
            animatedCache[obj] = entry;
            return entry;
        }

        private AnimatedPartEntry EnsureAnimatedPart(AnimatedObject obj, AnimatedEntry entry, int partIndex, bool prewarmPrimaryBand)
        {
            var existing = entry.Parts[partIndex];
            if (existing != null)
            {
                if (prewarmPrimaryBand && existing.Bands != null && existing.Bands[0].GfxId != 0)
                    GetOrCreateAnimatedBandDraws(obj, obj.Parts[partIndex], existing, existing.Bands[0].GfxId);
                return existing;
            }

            var part = obj.Parts[partIndex];
            if (part.GfxId == 0)
                return null;

            var bands = !obj.IsLocalPlayer ? animatedBuilder.GetDegradeBandsPublic(part.GfxId) : null;
            if (bands != null && (bands.Length > 1 || bands[0].Mode != 1))
            {
                var partEntry = new AnimatedPartEntry { Bands = bands, SortCenter = ReadGfxSortCenter(part.GfxId) };
                entry.Parts[partIndex] = partEntry;
                if (prewarmPrimaryBand && bands[0].GfxId != 0)
                    GetOrCreateAnimatedBandDraws(obj, part, partEntry, bands[0].GfxId);
                return partEntry;
            }

            var list = new List<Draw>();
            foreach (var d in animatedBuilder.BuildGfxDraws(part.GfxId, part.TextureMap, obj.Appearance.PaletteId, obj.CompositePalette))
            {
                var created = CreateDraw(d, null);
                if (created != null)
                    list.Add(created);
            }
            var defaultEntry = new AnimatedPartEntry { DefaultDraws = list };
            entry.Parts[partIndex] = defaultEntry;
            return defaultEntry;
        }

        private AnimatedEntry EnsureAnimatedEntry(AnimatedObject obj)
        {
            var entry = GetOrCreateEntryShell(obj);
            if (entry.Prewarmed)
                return entry;

            for (var i = entry.NextPrewarmPart; i < entry.Parts.Length; i++)
                EnsureAnimatedPart(obj, entry, i, prewarmPrimaryBand: false);
            entry.NextPrewarmPart = entry.Parts.Length;
            entry.Prewarmed = true;
            return entry;
        }

        private void DeleteAnimatedEntry(AnimatedEntry entry)
        {
            foreach (var part in entry.Parts)
            {
                if (part == null)
                    continue;
                if (part.DefaultDraws != null)
                    DeleteDraws(part.DefaultDraws);
                if (part.BandDraws != null)
                    foreach (var list in part.BandDraws.Values)
                        DeleteDraws(list);
            }
        }
    }
}
