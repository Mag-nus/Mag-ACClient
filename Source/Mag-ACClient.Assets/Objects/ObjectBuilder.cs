using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// Builds the static objects of a landblock (the placed objects and the buildings of its landblock info) from the dats: each setup's parts
    /// are posed in the setup's default placement, each part's polygons are triangulated, and everything is transformed to world space and grouped by surface.
    /// </summary>
    public sealed partial class ObjectBuilder
    {
        private const uint DefaultPlacement = 0x65;

        private const float RoadWidth = 5f;
        private const float TileLength = 24f;

        private readonly TerrainBuilder terrain;
        private readonly ConcurrentDictionary<uint, Dictionary<(uint SurfaceId, bool Tiled), List<float>>> gfxMeshes = new ConcurrentDictionary<uint, Dictionary<(uint SurfaceId, bool Tiled), List<float>>>();
        private readonly ConcurrentDictionary<uint, DegradeBand[]> degradeBands = new ConcurrentDictionary<uint, DegradeBand[]>();
        private readonly ConcurrentDictionary<uint, ACE.DatLoader.FileTypes.Environment> environments = new ConcurrentDictionary<uint, ACE.DatLoader.FileTypes.Environment>();
        private readonly ConcurrentDictionary<uint, ObjectSurface> surfaces = new ConcurrentDictionary<uint, ObjectSurface>();
        private readonly ConcurrentDictionary<uint, uint> originalPaletteIds = new ConcurrentDictionary<uint, uint>();
        private readonly ConcurrentDictionary<(uint SurfaceId, uint TexOverrideId, ulong PaletteHash), ObjectSurface> customizedSurfaces = new ConcurrentDictionary<(uint, uint, ulong), ObjectSurface>();

        private const int MaxCachedCustomSurfaces = 1024;
        private const int MaxCachedGfxMeshes = 2048;
        private const int MaxCachedSurfaces = 1024;

        public int CachedGfxMeshCount => gfxMeshes.Count;
        public int CachedSurfaceCount => surfaces.Count;
        public int CachedCustomSurfaceCount => customizedSurfaces.Count;
        public int CachedEnvironmentCount => environments.Count;

        /// <summary>
        /// Clears transient geometry and decoded surface caches (called on world teardown so multi-hour sessions stay bounded).
        /// </summary>
        public void ClearTransientCaches()
        {
            customizedSurfaces.Clear();
            surfaces.Clear();
            gfxMeshes.Clear();
            environments.Clear();
        }

        /// <summary>
        /// Enforces soft bounds on transient decoded mesh/surface caches during long streaming sessions.
        /// </summary>
        public void TrimCaches(int maxCustomSurfaces = MaxCachedCustomSurfaces, int maxGfxMeshes = MaxCachedGfxMeshes, int maxSurfaces = MaxCachedSurfaces)
        {
            if (customizedSurfaces.Count > maxCustomSurfaces)
                customizedSurfaces.Clear();
            if (surfaces.Count > maxSurfaces)
                surfaces.Clear();
            if (gfxMeshes.Count > maxGfxMeshes)
                gfxMeshes.Clear();
        }

        /// <summary>
        /// Point lights collected from the SetupModels placed in EnvCells.
        /// </summary>
        public List<PointLight> Lights { get; } = new List<PointLight>();

        /// <summary>
        /// Placed parts with multi-level DIDDegrade chains or billboard modes (2..5), resolved per frame by <see cref="ObjectLayer"/>.
        /// </summary>
        public List<DynamicObject> DynamicObjects { get; } = new List<DynamicObject>();

        /// <summary>
        /// Placed static setups whose SetupModel specifies a DefaultAnimation (e.g. spinning windmills, animated scenery).
        /// </summary>
        public List<AnimatedObject> StaticAnimatedObjects { get; } = new List<AnimatedObject>();

        /// <summary>
        /// Placed static setups whose SetupModel specifies a persistent DefaultScript (e.g. torches, hearths, lanterns, candles, fountains).
        /// </summary>
        public List<StaticScriptPlacement> StaticScripts { get; } = new List<StaticScriptPlacement>();

        /// <summary>
        /// Local-space triangles of a single GfxObj grouped by surface, used by the renderer to upload shared meshes for <see cref="DynamicObjects"/>.
        /// </summary>
        public List<ObjectDraw> BuildGfxDraws(uint gfxId)
        {
            var draws = new List<ObjectDraw>();
            foreach (var ((surfaceId, tiled), vertices) in GetGfxMesh(gfxId))
            {
                var surface = GetSurface(surfaceId);
                draws.Add(new ObjectDraw { Surface = surface, Vertices = vertices.ToArray(), Tiled = tiled || surface.Flags.HasFlag(SurfaceType.Stippled) });
            }
            return draws;
        }

        /// <summary>
        /// Local-space triangles of a GfxObj (at degrade level 0 if degraded) with optional ObjDesc texture overrides and composited palette.
        /// </summary>
        public List<ObjectDraw> BuildGfxDraws(uint gfxId, IReadOnlyDictionary<uint, uint> textureMap, uint matchPaletteId, uint[] compositePalette)
        {
            var resolvedId = ResolveDegradeLevel0(gfxId);
            if (resolvedId == 0)
                return new List<ObjectDraw>();

            var applyPalette = compositePalette != null && matchPaletteId != 0 && GetOriginalPaletteId(resolvedId) == matchPaletteId;
            var hasTexMap = textureMap != null && textureMap.Count > 0;
            if (!applyPalette && !hasTexMap)
                return BuildGfxDraws(resolvedId);

            var draws = new List<ObjectDraw>();
            foreach (var ((surfaceId, tiled), vertices) in GetGfxMesh(resolvedId))
            {
                var surface = GetSurface(surfaceId, textureMap, applyPalette ? compositePalette : null);
                draws.Add(new ObjectDraw { Surface = surface, Vertices = vertices.ToArray(), Tiled = tiled || surface.Flags.HasFlag(SurfaceType.Stippled) });
            }
            return draws;
        }

        /// <summary>
        /// Resolves a GfxObj id to its degrade level 0 GfxObj id, or returns <paramref name="gfxId"/> if it has no degrade table.
        /// </summary>
        public uint ResolveDegradeLevel0(uint gfxId)
        {
            var bands = GetDegradeBands(gfxId);
            if (bands == null || bands.Length == 0)
                return gfxId;

            foreach (var band in bands)
                if (band.GfxId != 0)
                    return band.GfxId;

            return 0;
        }

        /// <summary>
        /// Retail original palette id of a GfxObj (CSurface::InitEnd 0x537140): Surface.OrigPaletteId takes precedence; paletted texture.DefaultPaletteId is fallback when 0.
        /// </summary>
        public uint GetOriginalPaletteId(uint gfxId)
        {
            if (originalPaletteIds.TryGetValue(gfxId, out var cached))
                return cached;

            uint found = 0;
            if (DatManager.PortalDat.AllFiles.ContainsKey(gfxId))
            {
                var gfx = DatManager.PortalDat.ReadFromDat<GfxObj>(gfxId);
                foreach (var surfaceId in gfx.Surfaces)
                {
                    if (!DatManager.PortalDat.AllFiles.ContainsKey(surfaceId))
                        continue;

                    var surface = DatManager.PortalDat.ReadFromDat<Surface>(surfaceId);
                    if (surface.OrigPaletteId != 0)
                    {
                        found = surface.OrigPaletteId;
                        break;
                    }

                    if (surface.Type.HasFlag(SurfaceType.Base1Image) || surface.Type.HasFlag(SurfaceType.Base1ClipMap))
                    {
                        if (TextureDecoder.TryReadTexture(surface.OrigTextureId, out var texture) && (texture.Format == SurfacePixelFormat.PFID_P8 || texture.Format == SurfacePixelFormat.PFID_INDEX16) && texture.DefaultPaletteId.HasValue && texture.DefaultPaletteId.Value != 0)
                        {
                            found = texture.DefaultPaletteId.Value;
                            break;
                        }
                    }
                }
            }

            return originalPaletteIds.GetOrAdd(gfxId, found);
        }

        /// <summary>
        /// The triangles of a model in its own space, grouped by surface (for the sky objects, which are placed by the sky code).
        /// </summary>
        public List<ObjectDraw> BuildModel(uint modelId)
        {
            var groups = new Dictionary<(uint SurfaceId, bool Tiled), List<float>>();
            AddObject(groups, modelId, new Frame(Vector3.Zero, Quaternion.Identity), Vector3.Zero, 1f, false);
            var draws = new List<ObjectDraw>();
            foreach (var ((surfaceId, tiled), vertices) in groups)
            {
                var surface = GetSurface(surfaceId);
                draws.Add(new ObjectDraw { Surface = surface, Vertices = vertices.ToArray(), Tiled = tiled || surface.Flags.HasFlag(SurfaceType.Stippled) });
            }
            return draws;
        }

        public ObjectBuilder(TerrainBuilder terrain)
        {
            this.terrain = terrain;
        }

        /// <summary>
        /// The objects, buildings, outdoor-visible EnvCells and generated scenery of a landblock.
        /// </summary>
        public List<ObjectDraw> Build(int blockX, int blockY, bool includeEnvCells = true, bool localToBlock = false)
        {
            var blockPrefix = (uint)(blockX << 24 | blockY << 16);
            var infoId = blockPrefix | 0xFFFEu;
            var draws = new List<ObjectDraw>();
            var outdoorGroups = new Dictionary<(uint SurfaceId, bool Tiled), List<float>>();
            var buildingGroups = new Dictionary<(uint SurfaceId, bool Tiled), List<float>>();
            var indoorGroups = new Dictionary<(uint SurfaceId, bool Tiled), List<float>>();
            var worldBlockOrigin = new Vector3(blockX * 192f, blockY * 192f, 0f);
            var geomOrigin = localToBlock ? Vector3.Zero : worldBlockOrigin;
            var buildingCells = new HashSet<(int, int)>();
            if (DatManager.CellDat.AllFiles.ContainsKey(infoId))
            {
                var info = DatManager.CellDat.ReadFromDat<LandblockInfo>(infoId);
                // Retail outdoors uses sun + ambient only; static point lights belong strictly to indoor EnvCells.
                foreach (var stab in info.Objects)
                    AddObject(outdoorGroups, stab.Id, stab.Frame, geomOrigin, 1f, indoor: false, DynamicObjects, StaticAnimatedObjects, StaticScripts, blockPrefix, collectLights: false, worldBlockOrigin: worldBlockOrigin, blockX: blockX, blockY: blockY);

                foreach (var building in info.Buildings)
                {
                    AddObject(buildingGroups, building.ModelId, building.Frame, geomOrigin, 1f, indoor: false, DynamicObjects, StaticAnimatedObjects, StaticScripts, blockPrefix, collectLights: false, skipUntexturedHelpers: true, worldBlockOrigin: worldBlockOrigin, blockX: blockX, blockY: blockY, isBuilding: true);
                    var cx = (int)Math.Floor(building.Frame.Origin.X / TileLength);
                    var cy = (int)Math.Floor(building.Frame.Origin.Y / TileLength);
                    if (cx >= 0 && cx < 8 && cy >= 0 && cy < 8)
                        buildingCells.Add((cx, cy));
                }

                if (includeEnvCells)
                    AddEnvCells(indoorGroups, blockX, blockY, info, geomOrigin, worldBlockOrigin);
            }

            AddScenery(outdoorGroups, blockX, blockY, geomOrigin, buildingCells, worldBlockOrigin);

            foreach (var ((surfaceId, tiled), vertices) in outdoorGroups)
            {
                var surface = GetSurface(surfaceId);
                draws.Add(new ObjectDraw { Surface = surface, Vertices = vertices.ToArray(), Indoor = false, Tiled = tiled || surface.Flags.HasFlag(SurfaceType.Stippled) });
            }
            foreach (var ((surfaceId, tiled), vertices) in buildingGroups)
            {
                var surface = GetSurface(surfaceId);
                draws.Add(new ObjectDraw { Surface = surface, Vertices = vertices.ToArray(), Indoor = false, IsBuilding = true, Tiled = tiled || surface.Flags.HasFlag(SurfaceType.Stippled) });
            }

            if (indoorGroups.Count > 0)
            {
                var indoorDraws = new List<ObjectDraw>(indoorGroups.Count);
                foreach (var ((surfaceId, tiled), vertices) in indoorGroups)
                {
                    var surface = GetSurface(surfaceId);
                    indoorDraws.Add(new ObjectDraw { Surface = surface, Vertices = vertices.ToArray(), Indoor = true, IsBuilding = true, Tiled = tiled || surface.Flags.HasFlag(SurfaceType.Stippled) });
                }
                BakeStaticPointLights(indoorDraws, Lights, worldBlockOrigin, localToBlock);
                draws.AddRange(indoorDraws);
            }

            return draws;
        }

        /// <summary>
        /// Thread-safe per-block build returning isolated lists and optional building interiors without touching shared builder accumulators.
        /// </summary>
        public BuiltObjectBlock BuildBlockPayload(int blockX, int blockY, bool includeBuildings = true, bool localToBlock = true)
        {
            var blockPrefix = (uint)(blockX << 24 | blockY << 16);
            var infoId = blockPrefix | 0xFFFEu;
            var draws = new List<ObjectDraw>();
            var outdoorGroups = new Dictionary<(uint SurfaceId, bool Tiled), List<float>>();
            var buildingGroups = new Dictionary<(uint SurfaceId, bool Tiled), List<float>>();
            var dynList = new List<DynamicObject>();
            var lightList = new List<PointLight>();
            var animList = new List<AnimatedObject>();
            var scriptList = new List<StaticScriptPlacement>();
            var worldBlockOrigin = new Vector3(blockX * 192f, blockY * 192f, 0f);
            var geomOrigin = localToBlock ? Vector3.Zero : worldBlockOrigin;
            var buildingCells = new HashSet<(int, int)>();

            if (DatManager.CellDat.AllFiles.ContainsKey(infoId))
            {
                var info = DatManager.CellDat.ReadFromDat<LandblockInfo>(infoId);
                foreach (var stab in info.Objects)
                    AddObject(outdoorGroups, stab.Id, stab.Frame, geomOrigin, 1f, indoor: false, dynList, animList, scriptList, blockPrefix, collectLights: false, worldBlockOrigin: worldBlockOrigin, blockX: blockX, blockY: blockY, lightsTarget: lightList);

                foreach (var building in info.Buildings)
                {
                    AddObject(buildingGroups, building.ModelId, building.Frame, geomOrigin, 1f, indoor: false, dynList, animList, scriptList, blockPrefix, collectLights: false, skipUntexturedHelpers: true, worldBlockOrigin: worldBlockOrigin, blockX: blockX, blockY: blockY, lightsTarget: lightList, isBuilding: true);
                    var cx = (int)Math.Floor(building.Frame.Origin.X / TileLength);
                    var cy = (int)Math.Floor(building.Frame.Origin.Y / TileLength);
                    if (cx >= 0 && cx < 8 && cy >= 0 && cy < 8)
                        buildingCells.Add((cx, cy));
                }
            }

            AddScenery(outdoorGroups, blockX, blockY, geomOrigin, buildingCells, worldBlockOrigin, dynList, animList, scriptList, lightList);

            foreach (var ((surfaceId, tiled), vertices) in outdoorGroups)
            {
                var surface = GetSurface(surfaceId);
                draws.Add(new ObjectDraw { Surface = surface, Vertices = vertices.ToArray(), Indoor = false, Tiled = tiled || surface.Flags.HasFlag(SurfaceType.Stippled) });
            }
            foreach (var ((surfaceId, tiled), vertices) in buildingGroups)
            {
                var surface = GetSurface(surfaceId);
                draws.Add(new ObjectDraw { Surface = surface, Vertices = vertices.ToArray(), Indoor = false, IsBuilding = true, Tiled = tiled || surface.Flags.HasFlag(SurfaceType.Stippled) });
            }

            var buildings = includeBuildings ? BuildBlockBuildings(blockX, blockY, localToBlock) : null;
            return new BuiltObjectBlock
            {
                BlockX = blockX,
                BlockY = blockY,
                Draws = draws,
                DynamicObjects = dynList,
                Lights = lightList,
                StaticAnimatedObjects = animList,
                StaticScripts = scriptList,
                Buildings = buildings
            };
        }


        private void AddObject(
            Dictionary<(uint SurfaceId, bool Tiled), List<float>> groups,
            uint modelId,
            Frame frame,
            Vector3 blockOrigin,
            float objectScale,
            bool indoor,
            List<DynamicObject> dynamicTarget = null,
            List<AnimatedObject> animatedTarget = null,
            List<StaticScriptPlacement> scriptTarget = null,
            uint cellId = 0,
            bool? collectLights = null,
            bool skipUntexturedHelpers = false,
            Vector3? worldBlockOrigin = null,
            int blockX = 0,
            int blockY = 0,
            List<PointLight> lightsTarget = null,
            bool isBuilding = false)
        {
            var worldOriginBase = worldBlockOrigin ?? blockOrigin;
            var shouldCollectLights = collectLights ?? indoor;
            var targetLights = lightsTarget ?? Lights;
            if (modelId >> 24 == 0x02 && DatManager.PortalDat.AllFiles.ContainsKey(modelId))
            {
                var setup = DatManager.PortalDat.ReadFromDat<SetupModel>(modelId);
                if (animatedTarget != null && setup.DefaultAnimation != 0 && DatManager.PortalDat.AllFiles.ContainsKey(setup.DefaultAnimation))
                {
                    if (shouldCollectLights)
                        CollectSetupLights(setup, frame, worldOriginBase, targetLights);

                    var anim = new AnimatedObject(modelId, placementId: (int)DefaultPlacement)
                    {
                        Scale = objectScale
                    };
                    if (cellId != 0)
                        anim.SetCellPose(cellId, frame.Origin, frame.Orientation);
                    else
                    {
                        anim.WorldOrigin = frame.Origin + worldOriginBase;
                        anim.WorldOrientation = frame.Orientation;
                        anim.Indoor = indoor;
                    }
                    animatedTarget.Add(anim);
                    return;
                }

                if (scriptTarget != null && setup.DefaultScript != 0)
                {
                    if (!setup.PlacementFrames.TryGetValue((int)DefaultPlacement, out var placement))
                        setup.PlacementFrames.TryGetValue(0, out placement);

                    (Vector3 Origin, Quaternion Orientation)[] partPoses = null;
                    if (placement != null && placement.AnimFrame.Frames.Count > 0)
                    {
                        partPoses = new (Vector3, Quaternion)[placement.AnimFrame.Frames.Count];
                        for (var i = 0; i < partPoses.Length; i++)
                        {
                            var pf = placement.AnimFrame.Frames[i];
                            partPoses[i] = (
                                Vector3.Transform(pf.Origin * objectScale, frame.Orientation) + frame.Origin + worldOriginBase,
                                Quaternion.Concatenate(pf.Orientation, frame.Orientation));
                        }
                    }

                    scriptTarget.Add(new StaticScriptPlacement
                    {
                        ScriptId = setup.DefaultScript,
                        SoundTableId = setup.DefaultSoundTable,
                        Origin = frame.Origin + worldOriginBase,
                        Orientation = frame.Orientation,
                        Indoor = indoor,
                        CellId = cellId,
                        PartPoses = partPoses
                    });
                }
            }

            var parts = GetParts(modelId, frame, worldOriginBase, shouldCollectLights, targetLights);
            foreach (var (gfxId, partOrigin, partOrientation, scale) in parts)
            {
                var bands = GetDegradeBands(gfxId);
                // Zero when every band is empty (collision-only markers).
                var firstId = bands == null ? gfxId : Array.Find(bands, b => b.GfxId != 0).GfxId;
                if (firstId == 0 || GetGfxMesh(firstId).Count == 0)
                    continue;

                // Drawn one by one: what changes with the distance or turns to the camera, clip-mapped and translucent parts, which are sorted, and everything in a cell, where each part has its own lights.
                if (dynamicTarget != null && (indoor || NeedsSorting(firstId, skipUntexturedHelpers) || (bands != null && (bands.Length > 1 || bands[0].Mode != 1))))
                {
                    var partOffset = Vector3.Transform(partOrigin * objectScale, frame.Orientation);
                    var localOrigin = partOffset + frame.Origin;
                    var worldOrigin = localOrigin + worldOriginBase;
                    var worldOrientation = Quaternion.Concatenate(partOrientation, frame.Orientation);
                    dynamicTarget.Add(new DynamicObject
                    {
                        WorldOrigin = worldOrigin,
                        BlockX = blockX,
                        BlockY = blockY,
                        LocalOrigin = localOrigin,
                        HasLocalOrigin = worldBlockOrigin.HasValue,
                        WorldOrientation = worldOrientation,
                        Scale = scale * objectScale,
                        Indoor = indoor,
                        IsBuilding = isBuilding,
                        Bands = bands ?? SingleBand(gfxId),
                        ObjectOffset = -partOffset,
                        SortCenterOffset = Vector3.Transform(DatManager.PortalDat.ReadFromDat<GfxObj>(gfxId).SortCenter * scale * objectScale, worldOrientation)
                    });
                    continue;
                }

                foreach (var (key, local) in GetGfxMesh(firstId))
                    if (!skipUntexturedHelpers || !IsUntexturedHelperSurface(key.SurfaceId))
                        EmitTransformed(groups, key, local, scale, partOrigin, partOrientation, objectScale, frame, blockOrigin);
            }
        }

        /// <summary>
        /// Whether a part has surfaces the renderer sorts by distance. One with helper surfaces to skip can't be drawn on its own.
        /// </summary>
        private bool NeedsSorting(uint gfxId, bool skipUntexturedHelpers)
        {
            const SurfaceType Sorted = SurfaceType.Base1ClipMap | SurfaceType.Translucent | SurfaceType.Alpha | SurfaceType.InvAlpha | SurfaceType.Additive;
            var sorted = false;
            foreach (var (surfaceId, _) in GetGfxMesh(gfxId).Keys)
            {
                if (skipUntexturedHelpers && IsUntexturedHelperSurface(surfaceId))
                    return false;
                sorted |= (GetSurface(surfaceId).Flags & Sorted) != 0;
            }
            return sorted;
        }

        private bool IsUntexturedHelperSurface(uint surfaceId)
        {
            var flags = GetSurface(surfaceId).Flags;
            return !flags.HasFlag(SurfaceType.Base1Image) && !flags.HasFlag(SurfaceType.Base1ClipMap);
        }

        private static void EmitTransformed(Dictionary<(uint SurfaceId, bool Tiled), List<float>> groups, (uint SurfaceId, bool Tiled) key, List<float> local, Vector3 scale, Vector3 partOrigin, Quaternion partOrientation, float objectScale, Frame frame, Vector3 blockOrigin)
        {
            if (!groups.TryGetValue(key, out var list))
                groups[key] = list = new List<float>();

            var nonUniform = MathF.Abs(scale.X - scale.Y) > 1e-5f || MathF.Abs(scale.Y - scale.Z) > 1e-5f;
            var invScale = nonUniform
                ? new Vector3(
                    MathF.Abs(scale.X) > 1e-6f ? 1f / scale.X : 1f,
                    MathF.Abs(scale.Y) > 1e-6f ? 1f / scale.Y : 1f,
                    MathF.Abs(scale.Z) > 1e-6f ? 1f / scale.Z : 1f)
                : Vector3.One;

            for (var i = 0; i < local.Count; i += ObjectDraw.FloatsPerVertex)
            {
                var p = new Vector3(local[i], local[i + 1], local[i + 2]) * scale;
                var n = new Vector3(local[i + 3], local[i + 4], local[i + 5]);
                if (nonUniform)
                {
                    n *= invScale;
                    var lenSq = n.LengthSquared();
                    if (lenSq > 1e-12f)
                        n /= MathF.Sqrt(lenSq);
                }
                p = (Vector3.Transform(p, partOrientation) + partOrigin) * objectScale;
                n = Vector3.Transform(n, partOrientation);
                p = Vector3.Transform(p, frame.Orientation) + frame.Origin + blockOrigin;
                n = Vector3.Transform(n, frame.Orientation);
                AppendVertex(list, p, n, local[i + 6], local[i + 7]);
            }
        }

        private static void AppendVertex(List<float> list, Vector3 p, Vector3 n, float u, float v)
        {
            list.Add(p.X);
            list.Add(p.Y);
            list.Add(p.Z);
            list.Add(n.X);
            list.Add(n.Y);
            list.Add(n.Z);
            list.Add(u);
            list.Add(v);
        }


        /// <summary>
        /// The parts of a model with their pose: a setup (0x02) lists its parts in the default placement, a bare graphics object (0x01) is its own part.
        /// Also collects any static <see cref="LightInfo"/> attached to the setup.
        /// </summary>
        private List<(uint gfx, Vector3 origin, Quaternion orientation, Vector3 scale)> GetParts(uint modelId, Frame frame, Vector3 blockOrigin, bool collectLights, List<PointLight> lightsTarget)
        {
            var parts = new List<(uint, Vector3, Quaternion, Vector3)>();
            if (modelId >> 24 == 0x01)
            {
                parts.Add((modelId, Vector3.Zero, Quaternion.Identity, Vector3.One));
                return parts;
            }

            if (modelId >> 24 != 0x02 || !DatManager.PortalDat.AllFiles.ContainsKey(modelId))
                return parts;

            var setup = DatManager.PortalDat.ReadFromDat<SetupModel>(modelId);
            if (!setup.PlacementFrames.TryGetValue((int)DefaultPlacement, out var placement))
                setup.PlacementFrames.TryGetValue(0, out placement);
            for (var i = 0; i < setup.Parts.Count; i++)
            {
                var partFrame = placement != null && i < placement.AnimFrame.Frames.Count ? placement.AnimFrame.Frames[i] : null;
                var scale = i < setup.DefaultScale.Count ? setup.DefaultScale[i] : Vector3.One;
                parts.Add((setup.Parts[i], partFrame?.Origin ?? Vector3.Zero, partFrame?.Orientation ?? Quaternion.Identity, scale));
            }

            if (collectLights)
                CollectSetupLights(setup, frame, blockOrigin, lightsTarget);

            return parts;
        }

        private static void CollectSetupLights(SetupModel setup, Frame frame, Vector3 blockOrigin, List<PointLight> target)
        {
            foreach (var light in setup.Lights.Values)
            {
                if (light.Falloff <= 0f || light.Intensity <= 0f)
                    continue;

                var c = light.Color;
                // Retail transforms LightInfo.offset.Origin by the object frame without multiplying by objectScale.
                var pos = Vector3.Transform(light.ViewerSpaceLocation.Origin, frame.Orientation) + frame.Origin + blockOrigin;
                target.Add(new PointLight
                {
                    Position = pos,
                    Color = new Vector3((c >> 16 & 0xFF) / 255f, (c >> 8 & 0xFF) / 255f, (c & 0xFF) / 255f),
                    Intensity = light.Intensity,
                    Falloff = light.Falloff
                });
            }
        }

        /// <summary>
        /// Reads the retail DIDDegrade band table for a GfxObj, or null if the GfxObj has no degrade chain.
        /// </summary>
        public DegradeBand[] GetDegradeBandsPublic(uint gfxId) => GetDegradeBands(gfxId);

        /// <summary>
        /// The band of a GfxObj without a degrade chain, drawn at any distance.
        /// </summary>
        public static DegradeBand[] SingleBand(uint gfxId) => [new DegradeBand { GfxId = gfxId, Mode = 1, IdealDist = float.MaxValue, MaxDist = float.MaxValue }];

        private DegradeBand[] GetDegradeBands(uint gfxId)
        {
            if (degradeBands.TryGetValue(gfxId, out var cached))
                return cached;

            DegradeBand[] result = null;
            if (DatManager.PortalDat.AllFiles.ContainsKey(gfxId))
            {
                var gfx = DatManager.PortalDat.ReadFromDat<GfxObj>(gfxId);
                if (gfx.DIDDegrade != 0 && DatManager.PortalDat.AllFiles.ContainsKey(gfx.DIDDegrade))
                {
                    var info = DatManager.PortalDat.ReadFromDat<GfxObjDegradeInfo>(gfx.DIDDegrade);
                    if (info.Degrades.Count > 0)
                    {
                        result = new DegradeBand[info.Degrades.Count];
                        for (var i = 0; i < info.Degrades.Count; i++)
                        {
                            var d = info.Degrades[i];
                            result[i] = new DegradeBand
                            {
                                GfxId = d.Id,
                                Mode = (int)d.DegradeMode,
                                MinDist = d.MinDist,
                                IdealDist = d.IdealDist,
                                MaxDist = d.MaxDist
                            };
                        }
                    }
                }
            }

            return degradeBands.GetOrAdd(gfxId, result);
        }

        /// <summary>
        /// The triangles of a graphics object by surface, in its own space; a polygon with a surface on its back also gives the reversed triangle with that surface.
        /// </summary>
        private Dictionary<(uint SurfaceId, bool Tiled), List<float>> GetGfxMesh(uint gfxId)
        {
            if (gfxMeshes.TryGetValue(gfxId, out var existing))
                return existing;

            var mesh = new Dictionary<(uint SurfaceId, bool Tiled), List<float>>();
            if (DatManager.PortalDat.AllFiles.ContainsKey(gfxId))
            {
                var gfx = DatManager.PortalDat.ReadFromDat<GfxObj>(gfxId);
                var portalPolys = CollectPortalPolys(gfx.DrawingBSP?.RootNode);
                foreach (var (polyId, polygon) in gfx.Polygons)
                {
                    if (portalPolys != null && portalPolys.Contains(polyId))
                        continue;

                    AddPolygonSides(mesh, gfx.VertexArray, gfx.Surfaces, polygon);
                }
            }

            return gfxMeshes.GetOrAdd(gfxId, mesh);
        }

        private static void AddPolygonSides(Dictionary<(uint SurfaceId, bool Tiled), List<float>> mesh, CVertexArray vertexArray, List<uint> surfaceIds, Polygon polygon)
        {
            var posTiled = ((int)polygon.Stippling & (int)StipplingType.Positive) != 0;
            var negTiled = ((int)polygon.Stippling & (int)StipplingType.Negative) != 0;
            switch (polygon.SidesType)
            {
                case CullMode.None:
                    AddPolygon(mesh, vertexArray, surfaceIds, polygon, polygon.PosSurface, polygon.PosUVIndices, false, posTiled);
                    AddPolygon(mesh, vertexArray, surfaceIds, polygon, polygon.PosSurface, polygon.PosUVIndices, true, posTiled);
                    break;
                case CullMode.Clockwise:
                    AddPolygon(mesh, vertexArray, surfaceIds, polygon, polygon.PosSurface, polygon.PosUVIndices, false, posTiled);
                    if (polygon.NegSurface >= 0)
                        AddPolygon(mesh, vertexArray, surfaceIds, polygon, polygon.NegSurface, polygon.NegUVIndices, true, negTiled);
                    break;
                case CullMode.CounterClockwise:
                    AddPolygon(mesh, vertexArray, surfaceIds, polygon, polygon.PosSurface, polygon.PosUVIndices, true, posTiled);
                    break;
                default:
                    AddPolygon(mesh, vertexArray, surfaceIds, polygon, polygon.PosSurface, polygon.PosUVIndices, false, posTiled);
                    break;
            }
        }

        private static HashSet<ushort> CollectPortalPolys(BSPNode node, HashSet<ushort> result = null)
        {
            if (node == null)
                return result;

            if (node is BSPPortal portal && portal.InPortals.Count > 0)
            {
                result ??= new HashSet<ushort>();
                foreach (var p in portal.InPortals)
                    result.Add((ushort)p.PolygonId);
            }

            result = CollectPortalPolys(node.PosNode, result);
            result = CollectPortalPolys(node.NegNode, result);
            return result;
        }

        private static void AddPolygon(Dictionary<(uint SurfaceId, bool Tiled), List<float>> mesh, CVertexArray vertexArray, List<uint> surfaceIds, Polygon polygon, short surfaceIndex, List<byte> uvIndices, bool back, bool tiled)
        {
            if (surfaceIndex < 0 || surfaceIndex >= surfaceIds.Count || polygon.VertexIds.Count < 3)
                return;

            var key = (surfaceIds[surfaceIndex], tiled);
            if (!mesh.TryGetValue(key, out var list))
                mesh[key] = list = new List<float>();

            void Add(int corner)
            {
                var vertex = vertexArray.Vertices[(ushort)polygon.VertexIds[corner]];
                var uv = vertex.UVs.Count > 0 ? vertex.UVs[Math.Min(corner < uvIndices.Count ? uvIndices[corner] : 0, vertex.UVs.Count - 1)] : null;
                var normal = back ? -vertex.Normal : vertex.Normal;
                AppendVertex(list, vertex.Origin, normal, uv?.U ?? 0f, uv?.V ?? 0f);
            }

            // Retail polygons wind counter-clockwise seen from the front; reverse for the back face.
            var count = polygon.VertexIds.Count;
            for (var i = 1; i < count - 1; i++)
            {
                if (back)
                {
                    Add(0);
                    Add(i + 1);
                    Add(i);
                }
                else
                {
                    Add(0);
                    Add(i);
                    Add(i + 1);
                }
            }
        }

        private ObjectSurface GetSurface(uint surfaceId)
        {
            if (surfaces.TryGetValue(surfaceId, out var existing))
                return existing;

            return surfaces.GetOrAdd(surfaceId, BuildSurface(surfaceId, null, null));
        }

        private ObjectSurface GetSurface(uint surfaceId, IReadOnlyDictionary<uint, uint> textureMap, uint[] paletteOverride)
        {
            var surface = DatManager.PortalDat.ReadFromDat<Surface>(surfaceId);
            uint? texOverride = null;
            if (textureMap != null && textureMap.TryGetValue(surface.OrigTextureId, out var mapped) && mapped != surface.OrigTextureId)
                texOverride = mapped;

            if (texOverride == null && paletteOverride == null)
                return GetSurface(surfaceId);

            var key = (surfaceId, texOverride ?? 0u, HashPalette(paletteOverride));
            if (customizedSurfaces.TryGetValue(key, out var cached))
                return cached;

            return customizedSurfaces.GetOrAdd(key, BuildSurface(surfaceId, texOverride, paletteOverride));
        }

        private static ulong HashPalette(uint[] palette)
        {
            if (palette == null || palette.Length == 0)
                return 0UL;

            var hash = 14695981039346656037UL;
            for (var i = 0; i < palette.Length; i++)
            {
                hash ^= palette[i];
                hash *= 1099511628211UL;
            }
            return hash;
        }

        private static ObjectSurface BuildSurface(uint surfaceId, uint? textureOverrideId, uint[] paletteOverride)
        {
            var surface = DatManager.PortalDat.ReadFromDat<Surface>(surfaceId);
            var texId = textureOverrideId ?? surface.OrigTextureId;
            var flags = surface.Type;
            // Retail CSurface::InitEnd promotes any translucency > 0.0002 to SurfaceType.Translucent (0x10).
            if (surface.Translucency > 0.0002f)
                flags |= SurfaceType.Translucent;
            var result = new ObjectSurface { Id = surfaceId, Flags = flags, Alpha = flags.HasFlag(SurfaceType.Translucent) ? 1f - Math.Clamp(surface.Translucency, 0f, 1f) : 1f };
            if (flags.HasFlag(SurfaceType.Base1Image) || flags.HasFlag(SurfaceType.Base1ClipMap))
            {
                var clipMap = flags.HasFlag(SurfaceType.Base1ClipMap);
                if (TextureDecoder.TryReadRgba(texId, out var rgba, out var width, out var height, out var format, surface.OrigPaletteId != 0 ? surface.OrigPaletteId : null, paletteOverride, clipMap))
                {
                    result.Rgba = rgba;
                    result.Width = width;
                    result.Height = height;
                    result.Paletted = format == SurfacePixelFormat.PFID_P8 || format == SurfacePixelFormat.PFID_INDEX16;
                }
                else
                {
                    result.Rgba = [128, 128, 128, 255];
                    result.Width = result.Height = 1;
                }
            }
            else
            {
                var c = surface.ColorValue;
                result.Rgba = [(byte)(c >> 16), (byte)(c >> 8), (byte)c, 255];
                result.Width = result.Height = 1;
            }

            result.Description = $"{surfaceId:X8} type {flags} tex {texId:X8} pal {surface.OrigPaletteId:X8} color {surface.ColorValue:X8} transl {surface.Translucency} lum {surface.Luminosity} diff {surface.Diffuse}";
            result.Emissive = surface.Luminosity;
            result.Diffuse = surface.Diffuse;
            return result;
        }
    }
}
