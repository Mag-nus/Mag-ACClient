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
        public void RenderCharacterPreview(AnimatedObject character, AnimatedObject background, Vector3 cameraPos, float headingDegrees, float vfovRadians, float aspect, bool sharp)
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
                // retail: gmCG3DView and gmPaperDollUI light along (0.3, 1.9, 0.65), so this is the way back to it
                SunVector = Vector3.Normalize(new Vector3(-0.3f, -1.9f, -0.65f)) * 2f,
                SunColor = Vector3.One,
                FogStart = 0f,
                FogEnd = 0f,
                FogColor = Vector3.Zero
            };

            // Retail Frame::set_heading uses clockwise-from-North heading: positive heading rotates CW from above (-angle around +Z).
            var rot = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -headingDegrees * (MathF.PI / 180f));
            Begin(viewProj, cameraPos, previewSky, skyPass: false, applySunAmbientBoost: false);
            // retail: CreatureMode::UseSharpMode, for bilinear and trilinear filtering
            if (sharp && !anisotropicFiltering)
                gl.Uniform1(uLodBiasLoc, SharpLodBias);
            gl.Enable(EnableCap.DepthTest);
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            if (background != null)
                DrawAnimatedObject(background, Vector3.Zero, background.WorldOrientation);
            DrawAnimatedObject(character, Vector3.Zero, character.WorldOrientation * rot);
            FlushAlphaLists();
            End();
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
                // retail: gmSmartBoxUI lights the tunnel along (0.3, -1.9, 0.65), so this is the way back to it
                SunVector = Vector3.Normalize(new Vector3(-0.3f, 1.9f, -0.65f)) * 2f,
                SunColor = Vector3.One,
                FogStart = 0f,
                FogEnd = 0f,
                FogColor = Vector3.Zero
            };

            Begin(viewProj, eyePos, portalSky, skyPass: false, applySunAmbientBoost: false);
            gl.Disable(EnableCap.CullFace);
            DrawAnimatedObject(tunnel, Vector3.Zero, tunnel.WorldOrientation);
            FlushAlphaLists();
            End();
        }

        private static readonly Vector2[][] FullView = [PortalVisibility.FullNdcQuad];
        private readonly List<WorldPicker.DrawnPart> drawnParts = new List<WorldPicker.DrawnPart>();
        // what the current pass of the world is seen through, null in any other pass
        private IReadOnlyList<Vector2[]> passViews;
        // the visible rooms the object being drawn is in, none for one that is not in a room
        private readonly List<uint> roomCells = new List<uint>();
        // what the rooms of the current pass are seen through
        private readonly List<(uint CellId, Vector2[] View)> roomOpenings = new List<(uint, Vector2[])>();
        // what the object being drawn is seen through, the objects it holds too
        private readonly List<Vector2[]> objectViews = new List<Vector2[]>();

        /// <summary>
        /// What the last frame drew of the objects with an ID, relative to the camera.
        /// </summary>
        public IReadOnlyList<WorldPicker.DrawnPart> DrawnParts => drawnParts;

        /// <summary>
        /// The parts of the screen the outside is seen through.
        /// </summary>
        public IReadOnlyList<Vector2[]> OutdoorViews { get; set; } = FullView;

        private void BeginRooms(IReadOnlyList<Vector2[]> views, List<(uint CellId, Vector2[] View)> openings)
        {
            passViews = views;
            roomOpenings.Clear();
            foreach (var view in views)
                foreach (var (cellId, opening) in openings)
                    if ((view == PortalVisibility.FullNdcQuad ? opening : PortalVisibility.ClipConvexPolygonsNdc(opening, view)) is { } seen)
                        roomOpenings.Add((cellId, seen));
        }

        private void FindObjectViews()
        {
            objectViews.Clear();
            if (passViews == null)
                return;

            if (roomCells.Count == 0)
                objectViews.AddRange(passViews);
            else
                foreach (var (cellId, view) in roomOpenings)
                    if (roomCells.Contains(cellId))
                        objectViews.Add(view);
        }

        private void RecordDrawnPart(uint objectId, uint gfxId, in Matrix4x4 model)
        {
            if (objectId == 0 || passViews == null)
                return;

            foreach (var view in objectViews)
                drawnParts.Add(new WorldPicker.DrawnPart(objectId, gfxId, model, view));
        }

        private void DrawAnimatedList(List<AnimatedObject> objects, Func<AnimatedObject, bool> filter = null, Vector4[] frustumPlanes = null)
        {
            if (objects.Count == 0 || animatedBuilder == null)
                return;

            foreach (var obj in objects)
            {
                roomCells.Clear();
                if (filter != null && !filter(obj))
                    continue;

                var rootOrigin = ResolveAnimatedOrigin(obj);
                if (frustumPlanes != null && !obj.IsLocalPlayer && !SphereInFrustum(frustumPlanes, obj, rootOrigin))
                    continue;

                currentOrder = GetDrawOrder(obj.CellId, obj.ShadowCellIds, rootOrigin, obj.IsLocalPlayer);
                FindObjectViews();
                DrawAnimatedObject(obj, rootOrigin, obj.WorldOrientation);
            }
            ResetPart();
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

        private void DrawAnimatedObject(AnimatedObject obj, Vector3 rootOrigin, Quaternion rootOrientation, float inheritedFadeAlpha = 1f)
        {
            var hooks = obj.Sequencer.Hooks;
            ApplyTexVelocities(hooks, obj.Parts, cachedFirstLevelOf);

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

                    var emissiveOverride = hooks.GetPartLuminosity(i);
                    var diffuseOverride = hooks.GetPartDiffusion(i);
                    var clicked = obj.ClickFlashRemaining > 0.0;
                    if (clicked || (i < 32 && (obj.FlashedParts & (1u << i)) != 0))
                    {
                        // retail: UIElement_SmartBoxWrapper::ApplyLighting flashes a clicked object bright and dim, 0.2 s each, twice over
                        var bright = clicked ? ((int)((0.8 - obj.ClickFlashRemaining) / 0.2) & 1) == 0 : obj.FlashedPartsBright;
                        emissiveOverride = bright ? 0.99f : 0f;
                        diffuseOverride = bright ? 1f : 0.35f;
                    }
                    uint drawnGfxId;
                    List<Draw> partDraws;
                    Matrix4x4 model;
                    if (partEntry.Bands != null)
                    {
                        var part = obj.Parts[i];
                        var (partPos, partRot) = obj.GetPartWorldPose(i, rootOrigin, rootOrientation, obj.Scale);
                        var sortCenter = partPos + Vector3.Transform(partEntry.Bounds.SortCenter * part.DefaultScale * effectiveScale, partRot);
                        // retail: DrawBuilding always goes by the shell's own distance
                        var (band, target) = SelectDegradeBand(partEntry.Bands, obj.IsBuilding ? sortCenter : rootOrigin, sortCenter, eye, part.DefaultScale.Z * effectiveScale, !obj.Indoor && !obj.IsBuilding, cameraRelative ? renderOrigin.Local : Vector3.Zero);
                        if (band.GfxId == 0)
                            continue;

                        drawnGfxId = band.GfxId;
                        partDraws = GetOrCreateAnimatedBandDraws(obj, part, partEntry, band.GfxId);
                        var meshScale = part.DefaultScale * effectiveScale;
                        model = band.Mode != 1
                            ? BuildBillboardMatrix(partPos, partRot, meshScale, band.Mode, target)
                            : Matrix4x4.CreateScale(meshScale) * Matrix4x4.CreateFromQuaternion(partRot) * Matrix4x4.CreateTranslation(partPos);
                    }
                    else
                    {
                        if (partEntry.DefaultGfxId == 0)
                            continue;

                        drawnGfxId = partEntry.DefaultGfxId;
                        partDraws = partEntry.DefaultDraws;
                        model = obj.GetPartWorldMatrix(i, rootOrigin, rootOrientation, obj.Scale);
                    }

                    RecordDrawnPart(obj.ObjectId, drawnGfxId, model);
                    if (partDraws.Count == 0)
                        continue;

                    if (obj.Indoor)
                        BindObjectLights(Vector3.Transform(partEntry.Bounds.SphereCenter, model), partEntry.Bounds.SphereRadius * Vector3.TransformNormal(Vector3.UnitX, model).Length());
                    SetModel(model);
                    // retail: CSortCell draws its building before its objects
                    currentDistSq = obj.IsBuilding ? float.MaxValue : Vector3.DistanceSquared(Vector3.Transform(partEntry.Bounds.SortCenter, model), eye);
                    var forceWrap = UploadTexScroll(drawnGfxId);

                    foreach (var draw in partDraws)
                    {
                        draw.Indoor = obj.Indoor;
                        DrawOne(draw, null, partTrans > 0f ? 1f - partTrans : null, emissiveOverride, diffuseOverride, useDetailOverride: obj.IsBuilding, forceWrap: forceWrap);
                    }
                }
            }

            foreach (var attached in obj.Children)
            {
                var (childOrigin, childRot) = obj.GetChildWorldTransform(attached.Location, rootOrigin, rootOrientation, obj.Scale);
                DrawAnimatedObject(attached.Child, childOrigin, childRot, effectiveFade);
            }
        }

        private List<Draw> GetOrCreateAnimatedBandDraws(AnimatedObject obj, ResolvedPart part, AnimatedPartEntry partEntry, uint bandGfxId)
        {
            partEntry.BandDraws ??= new Dictionary<uint, List<Draw>>();
            if (partEntry.BandDraws.TryGetValue(bandGfxId, out var cached))
                return cached;

            var list = CreatePartDraws(obj, part, bandGfxId);
            partEntry.BandDraws[bandGfxId] = list;
            return list;
        }

        private List<Draw> CreatePartDraws(AnimatedObject obj, ResolvedPart part, uint gfxId)
        {
            var list = new List<Draw>();
            foreach (var d in animatedBuilder.BuildGfxDraws(gfxId, part.TextureMap, obj.Appearance.PaletteId, obj.CompositePalette))
            {
                if (obj.IsBuilding && ObjectBuilder.IsUntexturedHelperSurface(d.Surface.Flags))
                    continue;

                var created = CreateDraw(d, null);
                if (created != null)
                    list.Add(created);
            }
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

            var bands = !obj.IsLocalPlayer ? animatedBuilder.GetDegradeBands(part.GfxId) : null;
            if (bands != null && (bands.Length > 1 || bands[0].Mode != 1))
            {
                var partEntry = new AnimatedPartEntry { Bands = bands, Bounds = ReadGfxBounds(part.GfxId) };
                entry.Parts[partIndex] = partEntry;
                if (prewarmPrimaryBand && bands[0].GfxId != 0)
                    GetOrCreateAnimatedBandDraws(obj, part, partEntry, bands[0].GfxId);
                return partEntry;
            }

            var defaultGfxId = animatedBuilder.ResolveDegradeLevel0(part.GfxId);
            var defaultEntry = new AnimatedPartEntry { DefaultGfxId = defaultGfxId, DefaultDraws = CreatePartDraws(obj, part, defaultGfxId), Bounds = ReadGfxBounds(part.GfxId) };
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
