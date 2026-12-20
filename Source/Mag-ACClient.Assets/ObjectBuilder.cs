using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// A material of the static objects: the texels of its surface (RGBA) and how it is blended.
    /// </summary>
    public sealed class ObjectSurface
    {
        public uint Id;
        public byte[] Rgba;
        public int Width;
        public int Height;

        /// <summary>
        /// 1 is opaque, from the surface's translucency.
        /// </summary>
        public float Alpha = 1f;

        /// <summary>
        /// The retail surface flags (used to choose alpha test and blend factors as D3DPolyRender::SetSurface does).
        /// </summary>
        public SurfaceType Flags;

        /// <summary>
        /// True for paletted textures (P8/INDEX16), which retail alpha-tests at 100/255 instead of 200/255.
        /// </summary>
        public bool Paletted;

        /// <summary>
        /// The material's emissive and diffuse factors (the retail surface's luminosity and diffuse values).
        /// </summary>
        public float Emissive;
        public float Diffuse = 1f;
        public string Description;
    }

    /// <summary>
    /// A static point light attached to a placed SetupModel (e.g. a torch, brazier, or wall sconce).
    /// </summary>
    public readonly struct PointLight
    {
        public Vector3 Position { get; init; }
        public Vector3 Color { get; init; }
        public float Intensity { get; init; }
        public float Falloff { get; init; }
    }

    /// <summary>
    /// One level of a retail GfxObjDegradeInfo chain: distance thresholds, billboarding mode (1..5), and the GfxObj id (0 = draw nothing).
    /// </summary>
    public readonly struct DegradeBand
    {
        public uint GfxId { get; init; }
        public int Mode { get; init; }
        public float MinDist { get; init; }
        public float IdealDist { get; init; }
        public float MaxDist { get; init; }
    }

    /// <summary>
    /// A placed part whose GfxObj has a multi-level DIDDegrade chain or billboard mode (2..5), evaluated per frame against the camera.
    /// </summary>
    public sealed class DynamicObject
    {
        public Vector3 WorldOrigin;
        public int BlockX;
        public int BlockY;
        public Vector3 LocalOrigin;
        public bool HasLocalOrigin;
        public Quaternion WorldOrientation;
        public Vector3 Scale;
        public bool Indoor;
        public bool IsBuilding;
        public DegradeBand[] Bands;
    }

    /// <summary>
    /// The triangles of one surface in a landblock's static objects, in world space: x y z, normal, uv (8 floats per vertex).
    /// </summary>
    public sealed class ObjectDraw
    {
        public const int FloatsPerVertex = 8;

        public ObjectSurface Surface;
        public float[] Vertices;

        /// <summary>
        /// True for EnvCell geometry and static objects inside EnvCells, which retail lights with point lights and no sun (useSunlightSet(0)).
        /// </summary>
        public bool Indoor;

        /// <summary>
        /// True for exterior building shells eligible for retail building detail texturing (TerrainDesc[1], 0x05001787).
        /// </summary>
        public bool IsBuilding;

        /// <summary>
        /// True for EnvCell wall/floor/ceiling geometry eligible for retail environment detail texturing (TerrainDesc[2], 0x05001787).
        /// </summary>
        public bool IsEnvCell;

        /// <summary>
        /// True when the polygon's Stippling bit (or SurfaceType.Stippled) enables tiled UV wrapping (D3DTADDRESS_WRAP); false uses CLAMP_TO_EDGE.
        /// </summary>
        public bool Tiled;

        /// <summary>
        /// Optional pre-baked per-vertex static point lighting (3 floats RGB per vertex, matching retail calc_point_light) for indoor EnvCell meshes.
        /// </summary>
        public float[] BakedLights;

        public int VertexCount => Vertices.Length / FloatsPerVertex;
    }

    /// <summary>
    /// Self-contained, thread-safe build output for one landblock's outdoor static objects, dynamic billboards, lights, scripts, animated scenery, and building interiors.
    /// </summary>
    public sealed class BuiltObjectBlock
    {
        public int BlockX { get; init; }
        public int BlockY { get; init; }
        public List<ObjectDraw> Draws { get; init; }
        public List<DynamicObject> DynamicObjects { get; init; }
        public List<PointLight> Lights { get; init; }
        public List<AnimatedObject> StaticAnimatedObjects { get; init; }
        public List<StaticScriptPlacement> StaticScripts { get; init; }
        public BlockBuildingScene Buildings { get; init; }
    }

    /// <summary>
    /// Builds the static objects of a landblock (the placed objects and the buildings of its landblock info) from the dats: each setup's parts
    /// are posed in the setup's default placement, each part's polygons are triangulated, and everything is transformed to world space and grouped by surface.
    /// </summary>
    public sealed class ObjectBuilder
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
                        var texture = TerrainBuilder.ReadTexture(surface.OrigTextureId);
                        if (texture != null && (texture.Format == SurfacePixelFormat.PFID_P8 || texture.Format == SurfacePixelFormat.PFID_INDEX16) && texture.DefaultPaletteId.HasValue && texture.DefaultPaletteId.Value != 0)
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

        /// <summary>
        /// Builds the indoor scene topology rooted at <paramref name="cellId"/>, optionally reusing already-built cell data from <paramref name="existingCells"/>.
        /// </summary>
        public IndoorScene BuildIndoorScene(uint cellId, bool localToBlock = false, IReadOnlyDictionary<uint, IndoorCellData> existingCells = null)
        {
            if (!DatManager.CellDat.AllFiles.ContainsKey(cellId))
                return null;

            var blockX = (int)(cellId >> 24);
            var blockY = (int)(cellId >> 16 & 0xFF);
            var blockPrefix = cellId & 0xFFFF0000u;
            var worldBlockOrigin = new Vector3(blockX * 192f, blockY * 192f, 0f);
            var geomOrigin = localToBlock ? Vector3.Zero : worldBlockOrigin;
            var infoId = blockPrefix | 0xFFFEu;
            var cutoff = DatManager.CellDat.AllFiles.ContainsKey(infoId) ? 0x0100u + DatManager.CellDat.ReadFromDat<LandblockInfo>(infoId).NumCells : 0xFFFEu;

            var startCell = DatManager.CellDat.ReadFromDat<EnvCell>(cellId);
            var scene = new IndoorScene
            {
                RootCellId = cellId,
                BlockPrefix = blockPrefix,
                RootSeenOutside = startCell.SeenOutside,
                RootOrigin = geomOrigin + startCell.Position.Origin
            };

            var visible = new HashSet<uint>
            {
                cellId & 0xFFFFu
            };
            foreach (var other in startCell.VisibleCells)
                if (other >= 0x0100 && other < cutoff)
                    visible.Add(other);
            foreach (var portal in startCell.CellPortals)
            {
                var otherCellId = ((ushort)portal.Flags & 4) != 0 ? (ushort)0xFFFF : portal.OtherCellId;
                if (otherCellId >= 0x0100 && otherCellId < cutoff)
                    visible.Add(otherCellId);
            }

            var cellLightsCache = new Dictionary<uint, List<PointLight>>();
            var newlyBuilt = new List<(uint Id, EnvCell EnvCell, IndoorCellData Data)>();
            foreach (var index in visible)
            {
                var id = blockPrefix | index;
                if (existingCells != null && existingCells.TryGetValue(id, out var reused))
                {
                    scene.Cells[id] = reused;
                    cellLightsCache[id] = reused.Lights;
                    continue;
                }
                if (!DatManager.CellDat.AllFiles.ContainsKey(id))
                    continue;

                var cell = index == (cellId & 0xFFFFu) ? startCell : DatManager.CellDat.ReadFromDat<EnvCell>(id);
                var built = BuildIndoorCellData(id, cell, geomOrigin, worldBlockOrigin, blockX, blockY);
                scene.Cells[id] = built;
                cellLightsCache[id] = built.Lights;
                newlyBuilt.Add((id, cell, built));
            }

            // Bake each newly built cell using its own invariant PVS (self + VisibleCells + portal neighbors) so caching never drops lights behind doorways.
            for (var i = 0; i < newlyBuilt.Count; i++)
            {
                var (id, cell, data) = newlyBuilt[i];
                var pvsLights = GatherCellPvsLights(id, cell, blockPrefix, cutoff, worldBlockOrigin, cellLightsCache);
                BakeStaticPointLights(data.Draws, pvsLights, worldBlockOrigin, localToBlock);
            }

            return scene;
        }

        /// <summary>
        /// Builds the portal-clipped outdoor building interiors for one landblock: extracts doorway/window portal polygons from each building's
        /// DrawingBSP and builds every EnvCell reachable through those building portals without baking them into the outdoor static batch.
        /// </summary>
        public BlockBuildingScene BuildBlockBuildings(int blockX, int blockY, bool localToBlock = false)
        {
            var blockPrefix = (uint)(blockX << 24 | blockY << 16);
            var infoId = blockPrefix | 0xFFFEu;
            if (!DatManager.CellDat.AllFiles.ContainsKey(infoId))
                return null;

            var info = DatManager.CellDat.ReadFromDat<LandblockInfo>(infoId);
            if (info.Buildings.Count == 0 || info.NumCells == 0)
                return null;

            var worldBlockOrigin = new Vector3(blockX * 192f, blockY * 192f, 0f);
            var geomOrigin = localToBlock ? Vector3.Zero : worldBlockOrigin;
            var cutoff = 0x0100u + info.NumCells;
            var scene = new BlockBuildingScene { BlockPrefix = blockPrefix };
            var cellIndices = new HashSet<uint>();

            for (var buildingIndex = 0; buildingIndex < info.Buildings.Count; buildingIndex++)
            {
                var building = info.Buildings[buildingIndex];
                if (building.Portals.Count == 0)
                    continue;

                foreach (var bp in building.Portals)
                {
                    if (bp.OtherCellId >= 0x0100 && bp.OtherCellId < cutoff)
                        cellIndices.Add(bp.OtherCellId);
                    foreach (var stabCell in bp.StabList)
                        if (stabCell >= 0x0100 && stabCell < cutoff)
                            cellIndices.Add(stabCell);
                }

                CollectBuildingPortals(scene.Portals, building, buildingIndex, blockPrefix, cutoff, geomOrigin);
            }

            if (scene.Portals.Count == 0 || cellIndices.Count == 0)
                return null;

            var loadedCells = new Dictionary<uint, EnvCell>();
            var queue = new Queue<uint>(cellIndices);
            while (queue.Count > 0)
            {
                var idx = queue.Dequeue();
                var id = blockPrefix | idx;
                if (!DatManager.CellDat.AllFiles.ContainsKey(id))
                    continue;

                var cell = DatManager.CellDat.ReadFromDat<EnvCell>(id);
                loadedCells[idx] = cell;
                foreach (var other in cell.VisibleCells)
                    if (other >= 0x0100 && other < cutoff && cellIndices.Add(other))
                        queue.Enqueue(other);
            }

            var cellLightsCache = new Dictionary<uint, List<PointLight>>(loadedCells.Count);
            foreach (var (idx, cell) in loadedCells)
            {
                var id = blockPrefix | idx;
                var built = BuildIndoorCellData(id, cell, geomOrigin, worldBlockOrigin, blockX, blockY);
                scene.Cells[id] = built;
                cellLightsCache[id] = built.Lights;
            }

            // Bake each building cell using only its own PVS lights so adjacent buildings in the same landblock never bleed light into each other.
            foreach (var (idx, cell) in loadedCells)
            {
                var id = blockPrefix | idx;
                var pvsLights = GatherCellPvsLights(id, cell, blockPrefix, cutoff, worldBlockOrigin, cellLightsCache);
                BakeStaticPointLights(scene.Cells[id].Draws, pvsLights, worldBlockOrigin, localToBlock);
            }

            return scene.Cells.Count > 0 ? scene : null;
        }

        private List<PointLight> GatherCellPvsLights(uint cellId, EnvCell cell, uint blockPrefix, uint cutoff, Vector3 worldBlockOrigin, Dictionary<uint, List<PointLight>> cellLightsCache)
        {
            var result = new List<PointLight>();
            var visited = new HashSet<uint> { cellId };
            if (cellLightsCache.TryGetValue(cellId, out var selfLights) && selfLights.Count > 0)
                result.AddRange(selfLights);

            foreach (var otherIdx in cell.VisibleCells)
                if (otherIdx >= 0x0100 && otherIdx < cutoff)
                    AppendCachedOrReadCellLights(blockPrefix | otherIdx, worldBlockOrigin, visited, cellLightsCache, result);

            foreach (var portal in cell.CellPortals)
            {
                var otherIdx = ((ushort)portal.Flags & 4) != 0 ? (ushort)0xFFFF : portal.OtherCellId;
                if (otherIdx >= 0x0100 && otherIdx < cutoff)
                    AppendCachedOrReadCellLights(blockPrefix | otherIdx, worldBlockOrigin, visited, cellLightsCache, result);
            }

            return result;
        }

        private static void AppendCachedOrReadCellLights(uint otherId, Vector3 worldBlockOrigin, HashSet<uint> visited, Dictionary<uint, List<PointLight>> cellLightsCache, List<PointLight> target)
        {
            if (!visited.Add(otherId))
                return;

            if (!cellLightsCache.TryGetValue(otherId, out var lights))
            {
                lights = new List<PointLight>();
                if (DatManager.CellDat.AllFiles.ContainsKey(otherId))
                {
                    var otherCell = DatManager.CellDat.ReadFromDat<EnvCell>(otherId);
                    foreach (var stab in otherCell.StaticObjects)
                        if (stab.Id >> 24 == 0x02 && DatManager.PortalDat.AllFiles.ContainsKey(stab.Id))
                            CollectSetupLights(DatManager.PortalDat.ReadFromDat<SetupModel>(stab.Id), stab.Frame, worldBlockOrigin, lights);
                }
                cellLightsCache[otherId] = lights;
            }

            if (lights.Count > 0)
                target.AddRange(lights);
        }

        private IndoorCellData BuildIndoorCellData(uint cellId, EnvCell cell, Vector3 geomOrigin, Vector3 worldBlockOrigin, int blockX, int blockY)
        {
            var cellData = new IndoorCellData
            {
                CellId = cellId,
                SeenOutside = cell.SeenOutside,
                Origin = geomOrigin + cell.Position.Origin
            };

            var envGroups = new Dictionary<(uint SurfaceId, bool Tiled), List<float>>();
            AddEnvCellGeometry(envGroups, cell, geomOrigin, cellData.Portals);

            // Retail DrawEnvCell enables environment detail only for EnvCell structure geometry, resetting curr_detail_surface before StaticObjects (DrawPartCell).
            var staticGroups = new Dictionary<(uint SurfaceId, bool Tiled), List<float>>();
            foreach (var stab in cell.StaticObjects)
                AddObject(staticGroups, stab.Id, stab.Frame, geomOrigin, 1f, true, cellData.DynamicObjects, cellData.AnimatedObjects, cellData.StaticScripts, cellId, worldBlockOrigin: worldBlockOrigin, blockX: blockX, blockY: blockY, lightsTarget: cellData.Lights);

            foreach (var ((surfaceId, tiled), vertices) in envGroups)
            {
                var surface = GetSurface(surfaceId);
                cellData.Draws.Add(new ObjectDraw
                {
                    Surface = surface,
                    Vertices = vertices.ToArray(),
                    Indoor = true,
                    IsEnvCell = true,
                    Tiled = tiled || surface.Flags.HasFlag(SurfaceType.Stippled)
                });
            }

            foreach (var ((surfaceId, tiled), vertices) in staticGroups)
            {
                var surface = GetSurface(surfaceId);
                cellData.Draws.Add(new ObjectDraw
                {
                    Surface = surface,
                    Vertices = vertices.ToArray(),
                    Indoor = true,
                    Tiled = tiled || surface.Flags.HasFlag(SurfaceType.Stippled)
                });
            }

            return cellData;
        }

        /// <summary>
        /// Retail calc_point_light static vertex light baking for indoor EnvCells: evaluates all static lights in range
        /// (no 8-light cap) using wrapped lambert (N.d + dist*0.5)*(2/3) and inverse-cube falloff past 1 m, clamped to [0, 1].
        /// </summary>
        public static void BakeStaticPointLights(IReadOnlyList<ObjectDraw> draws, IReadOnlyList<PointLight> lights, Vector3 worldBlockOrigin, bool localToBlock)
        {
            if (draws == null || draws.Count == 0)
                return;

            var lightOriginOffset = localToBlock ? worldBlockOrigin : Vector3.Zero;
            var lightCount = lights?.Count ?? 0;

            for (var d = 0; d < draws.Count; d++)
            {
                var draw = draws[d];
                var vertCount = draw.VertexCount;
                if (vertCount == 0)
                    continue;

                var baked = new float[vertCount * 3];
                if (lightCount > 0)
                {
                    var verts = draw.Vertices;
                    for (var v = 0; v < vertCount; v++)
                    {
                        var vi = v * ObjectDraw.FloatsPerVertex;
                        var px = verts[vi];
                        var py = verts[vi + 1];
                        var pz = verts[vi + 2];
                        var nx = verts[vi + 3];
                        var ny = verts[vi + 4];
                        var nz = verts[vi + 5];
                        var nLenSq = nx * nx + ny * ny + nz * nz;
                        if (nLenSq > 1e-12f && MathF.Abs(nLenSq - 1f) > 1e-4f)
                        {
                            var invLen = 1f / MathF.Sqrt(nLenSq);
                            nx *= invLen;
                            ny *= invLen;
                            nz *= invLen;
                        }

                        var r = 0f;
                        var g = 0f;
                        var b = 0f;
                        for (var li = 0; li < lightCount; li++)
                        {
                            var light = lights[li];
                            var range = light.Falloff * 1.3f;
                            if (range <= 0f || light.Intensity <= 0f)
                                continue;

                            var dx = (light.Position.X - lightOriginOffset.X) - px;
                            var dy = (light.Position.Y - lightOriginOffset.Y) - py;
                            var dz = (light.Position.Z - lightOriginOffset.Z) - pz;
                            var d2 = dx * dx + dy * dy + dz * dz;
                            if (d2 >= range * range)
                                continue;

                            var dist = MathF.Sqrt(d2);
                            if (dist <= 1e-6f)
                                continue;

                            var ndot = (nx * dx + ny * dy + nz * dz + dist * 0.5f) * (2f / 3f);
                            if (ndot <= 0f)
                                continue;

                            var denom = d2 > 1f ? d2 * dist : dist;
                            var s = (1f - dist / range) * light.Intensity * (ndot / denom);
                            r += MathF.Min(s * light.Color.X, light.Color.X);
                            g += MathF.Min(s * light.Color.Y, light.Color.Y);
                            b += MathF.Min(s * light.Color.Z, light.Color.Z);
                        }

                        var bi = v * 3;
                        baked[bi] = MathF.Min(r, 1f);
                        baked[bi + 1] = MathF.Min(g, 1f);
                        baked[bi + 2] = MathF.Min(b, 1f);
                    }
                }
                draw.BakedLights = baked;
            }
        }

        private void CollectBuildingPortals(List<OutdoorBuildingPortal> target, BuildInfo building, int buildingIndex, uint blockPrefix, uint cutoff, Vector3 blockOrigin)
        {
            var parts = GetParts(building.ModelId, building.Frame, blockOrigin, collectLights: false, lightsTarget: null);
            foreach (var (gfxId, partOrigin, partOrientation, scale) in parts)
            {
                var resolvedId = ResolveDegradeLevel0(gfxId);
                if (resolvedId == 0 || !DatManager.PortalDat.AllFiles.ContainsKey(resolvedId))
                    continue;

                var gfx = DatManager.PortalDat.ReadFromDat<GfxObj>(resolvedId);
                var portalPolys = CollectPortalPolyEntries(gfx.DrawingBSP?.RootNode);
                if (portalPolys == null || portalPolys.Count == 0)
                    continue;

                foreach (var entry in portalPolys)
                {
                    if (entry.PortalIndex < 0 || entry.PortalIndex >= building.Portals.Count)
                        continue;

                    var bp = building.Portals[entry.PortalIndex];
                    if (bp.OtherCellId < 0x0100 || bp.OtherCellId >= cutoff)
                        continue;
                    if (!gfx.Polygons.TryGetValue((ushort)entry.PolygonId, out var poly) || poly.VertexIds.Count < 3)
                        continue;

                    var verts = new Vector3[poly.VertexIds.Count];
                    for (var v = 0; v < verts.Length; v++)
                    {
                        var p = gfx.VertexArray.Vertices[(ushort)poly.VertexIds[v]].Origin * scale;
                        p = Vector3.Transform(p, partOrientation) + partOrigin;
                        verts[v] = Vector3.Transform(p, building.Frame.Orientation) + building.Frame.Origin + blockOrigin;
                    }

                    // Skip retail dummy/degenerate building portals (zero area).
                    if (ComputePolygonArea(verts) < 1e-4f)
                        continue;

                    var (normal, d, center) = PortalVisibility.ComputePortalPlane(verts);
                    var otherCellId = blockPrefix | bp.OtherCellId;
                    var stabSet = new HashSet<uint> { otherCellId };
                    foreach (var stabCell in bp.StabList)
                        if (stabCell >= 0x0100 && stabCell < cutoff)
                            stabSet.Add(blockPrefix | stabCell);

                    target.Add(new OutdoorBuildingPortal
                    {
                        BuildingIndex = buildingIndex,
                        PortalIndex = entry.PortalIndex,
                        OtherCellId = otherCellId,
                        OtherPortalIndex = bp.OtherPortalId == 0xFFFF ? -1 : bp.OtherPortalId,
                        ExactMatch = bp.ExactMatch,
                        OutgoingFromPositiveSide = bp.Flags.HasFlag(PortalFlags.PortalSide),
                        StabCells = stabSet,
                        WorldVertices = verts,
                        PlaneNormal = normal,
                        PlaneD = d,
                        Center = center
                    });
                }
            }
        }

        private static List<PortalPoly> CollectPortalPolyEntries(BSPNode node, List<PortalPoly> result = null)
        {
            if (node == null)
                return result;

            if (node is BSPPortal portal && portal.InPortals.Count > 0)
            {
                result ??= new List<PortalPoly>();
                result.AddRange(portal.InPortals);
            }

            result = CollectPortalPolyEntries(node.PosNode, result);
            result = CollectPortalPolyEntries(node.NegNode, result);
            return result;
        }

        private static float ComputePolygonArea(Vector3[] vertices)
        {
            var area = Vector3.Zero;
            for (var i = 1; i < vertices.Length - 1; i++)
                area += Vector3.Cross(vertices[i] - vertices[0], vertices[i + 1] - vertices[0]);
            return area.Length() * 0.5f;
        }

        private void AddEnvCells(Dictionary<(uint SurfaceId, bool Tiled), List<float>> groups, int blockX, int blockY, LandblockInfo info, Vector3 blockOrigin, Vector3 worldBlockOrigin)
        {
            if (info.NumCells == 0)
                return;

            var blockPrefix = (uint)(blockX << 24 | blockY << 16);
            var cutoff = 0x0100u + info.NumCells;

            // Collect real EnvCells visible from outdoors: SeenOutside cells, cells linked by building portals, and their VisibleCells.
            var visible = new HashSet<uint>();
            foreach (var building in info.Buildings)
            {
                foreach (var portal in building.Portals)
                {
                    if (portal.OtherCellId >= 0x0100 && portal.OtherCellId < cutoff)
                        visible.Add(portal.OtherCellId);
                    foreach (var stabCell in portal.StabList)
                        if (stabCell >= 0x0100 && stabCell < cutoff)
                            visible.Add(stabCell);
                }
            }

            var cells = new Dictionary<uint, EnvCell>();
            for (var cellIndex = 0x0100u; cellIndex < cutoff; cellIndex++)
            {
                var cellId = blockPrefix | cellIndex;
                if (!DatManager.CellDat.AllFiles.ContainsKey(cellId))
                    continue;

                var cell = DatManager.CellDat.ReadFromDat<EnvCell>(cellId);
                cells[cellIndex] = cell;
                if (cell.SeenOutside)
                    visible.Add(cellIndex);
            }

            var queue = new Queue<uint>(visible);
            while (queue.Count > 0)
            {
                if (!cells.TryGetValue(queue.Dequeue(), out var cell))
                    continue;

                foreach (var other in cell.VisibleCells)
                    if (other >= 0x0100 && other < cutoff && visible.Add(other))
                        queue.Enqueue(other);
            }

            foreach (var cellIndex in visible)
            {
                if (!cells.TryGetValue(cellIndex, out var cell))
                    continue;

                AddEnvCellGeometry(groups, cell, blockOrigin);

                // EnvCell.StaticObjects frames are already landblock-local, not cell-local.
                var cellId = blockPrefix | cellIndex;
                foreach (var stab in cell.StaticObjects)
                    AddObject(groups, stab.Id, stab.Frame, blockOrigin, 1f, true, DynamicObjects, StaticAnimatedObjects, StaticScripts, cellId, worldBlockOrigin: worldBlockOrigin, blockX: blockX, blockY: blockY);
            }
        }

        private void AddEnvCellGeometry(Dictionary<(uint SurfaceId, bool Tiled), List<float>> groups, EnvCell cell, Vector3 blockOrigin, List<IndoorPortalPoly> portalsOut = null)
        {
            if (!environments.TryGetValue(cell.EnvironmentId, out var env))
            {
                var loaded = DatManager.PortalDat.AllFiles.ContainsKey(cell.EnvironmentId)
                    ? DatManager.PortalDat.ReadFromDat<ACE.DatLoader.FileTypes.Environment>(cell.EnvironmentId)
                    : null;
                env = environments.GetOrAdd(cell.EnvironmentId, loaded);
            }

            if (env == null || !env.Cells.TryGetValue(cell.CellStructure, out var cellStruct))
                return;

            var portalPolys = cellStruct.Portals.Count > 0 ? new HashSet<ushort>(cellStruct.Portals) : null;
            var localMesh = new Dictionary<(uint SurfaceId, bool Tiled), List<float>>();
            foreach (var (polyId, polygon) in cellStruct.Polygons)
            {
                if (portalPolys != null && portalPolys.Contains(polyId))
                    continue;

                AddPolygonSides(localMesh, cellStruct.VertexArray, cell.Surfaces, polygon);
            }

            var frame = cell.Position;
            if (portalsOut != null && cell.CellPortals.Count > 0)
            {
                for (var pIdx = 0; pIdx < cell.CellPortals.Count; pIdx++)
                {
                    var cp = cell.CellPortals[pIdx];
                    if (!cellStruct.Polygons.TryGetValue(cp.PolygonId, out var poly) || poly.VertexIds.Count < 3)
                        continue;

                    var verts = new Vector3[poly.VertexIds.Count];
                    var allPosX = true;
                    var allNegX = true;
                    var allPosY = true;
                    var allNegY = true;
                    for (var v = 0; v < poly.VertexIds.Count; v++)
                    {
                        var localPt = cellStruct.VertexArray.Vertices[(ushort)poly.VertexIds[v]].Origin;
                        if (localPt.X != 12f)
                            allPosX = false;
                        if (localPt.X != -12f)
                            allNegX = false;
                        if (localPt.Y != 12f)
                            allPosY = false;
                        if (localPt.Y != -12f)
                            allNegY = false;
                        verts[v] = Vector3.Transform(localPt, frame.Orientation) + frame.Origin + blockOrigin;
                    }

                    var (normal, d, center) = PortalVisibility.ComputePortalPlane(verts);
                    // Retail CCellPortal::UnPack (0x53C810): bit 4 marks an outdoor portal regardless of OtherCellId.
                    var otherCellIndex = ((ushort)cp.Flags & 4) != 0 ? (ushort)0xFFFF : cp.OtherCellId;
                    portalsOut.Add(new IndoorPortalPoly
                    {
                        PortalIndex = pIdx,
                        OtherCellIndex = otherCellIndex,
                        OtherPortalIndex = cp.OtherPortalId == 0xFFFF ? -1 : cp.OtherPortalId,
                        ExactMatch = cp.ExactMatch,
                        OutgoingFromPositiveSide = (cp.Flags & PortalFlags.PortalSide) != 0,
                        IsCellBoundaryDummy = allPosX || allNegX || allPosY || allNegY,
                        WorldVertices = verts,
                        PlaneNormal = normal,
                        PlaneD = d,
                        Center = center
                    });
                }
            }

            foreach (var (key, local) in localMesh)
            {
                // Retail DrawEnvCell skips untextured surfaces ((type & 6) == 0), removing untextured filler slabs.
                var surf = GetSurface(key.SurfaceId);
                if (!surf.Flags.HasFlag(SurfaceType.Base1Image) && !surf.Flags.HasFlag(SurfaceType.Base1ClipMap))
                    continue;

                if (!groups.TryGetValue(key, out var list))
                    groups[key] = list = new List<float>();

                for (var i = 0; i < local.Count; i += ObjectDraw.FloatsPerVertex)
                {
                    var p = new Vector3(local[i], local[i + 1], local[i + 2]);
                    var n = new Vector3(local[i + 3], local[i + 4], local[i + 5]);
                    p = Vector3.Transform(p, frame.Orientation) + frame.Origin + blockOrigin;
                    n = Vector3.Transform(n, frame.Orientation);
                    AppendVertex(list, p, n, local[i + 6], local[i + 7]);
                }
            }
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
                if (bands != null)
                {
                    // Skip objects whose bands all resolve to 0 (collision-only markers).
                    var firstId = 0u;
                    foreach (var b in bands)
                        if (b.GfxId != 0)
                        {
                            firstId = b.GfxId;
                            break;
                        }
                    if (firstId == 0)
                        continue;

                    // Multi-level degrade chains or billboarded parts (modes 2..5) are evaluated per frame against the camera.
                    if (dynamicTarget != null && (bands.Length > 1 || bands[0].Mode != 1))
                    {
                        var localOrigin = Vector3.Transform(partOrigin * objectScale, frame.Orientation) + frame.Origin;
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
                            Bands = bands
                        });
                        continue;
                    }

                    // Single-level non-billboarded degrade (or sky model): bake directly into the static batch.
                    foreach (var (key, local) in GetGfxMesh(firstId))
                        if (!skipUntexturedHelpers || !IsUntexturedHelperSurface(key.SurfaceId))
                            EmitTransformed(groups, key, local, scale, partOrigin, partOrientation, objectScale, frame, blockOrigin);
                    continue;
                }

                foreach (var (key, local) in GetGfxMesh(gfxId))
                    if (!skipUntexturedHelpers || !IsUntexturedHelperSurface(key.SurfaceId))
                        EmitTransformed(groups, key, local, scale, partOrigin, partOrientation, objectScale, frame, blockOrigin);
            }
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
        /// The scenery the terrain types generate: trees, plants and rocks at pseudo-random places of each cell, a port of ACE's Landblock.get_land_scenes
        /// (which ports the retail client's), kept off the roads, steep ground and the cells of buildings.
        /// </summary>
        private void AddScenery(
            Dictionary<(uint SurfaceId, bool Tiled), List<float>> groups,
            int blockX,
            int blockY,
            Vector3 blockOrigin,
            HashSet<(int, int)> buildingCells,
            Vector3 worldBlockOrigin,
            List<DynamicObject> dynamicTarget = null,
            List<AnimatedObject> animatedTarget = null,
            List<StaticScriptPlacement> scriptTarget = null,
            List<PointLight> lightsTarget = null)
        {
            var blockPrefix = (uint)(blockX << 24 | blockY << 16);
            var landblock = DatManager.CellDat.ReadFromDat<CellLandblock>((uint)(blockX << 24 | blockY << 16 | 0xFFFF));
            var region = DatManager.PortalDat.RegionDesc;
            var globalBlockX = (uint)blockX * 8;
            var globalBlockY = (uint)blockY * 8;
            for (uint i = 0; i < landblock.Terrain.Count; i++)
            {
                var word = landblock.Terrain[(int)i];
                var terrainType = word >> 2 & 0x1F;
                var sceneType = word >> 11;
                var sceneInfo = (int)region.TerrainInfo.TerrainTypes[(int)terrainType].SceneTypes[(int)sceneType];
                var scenes = region.SceneInfo.SceneTypes[sceneInfo].Scenes;
                if (scenes.Count == 0)
                    continue;

                var cellX = i / TerrainBuilder.VertexDim;
                var cellY = i % TerrainBuilder.VertexDim;
                var globalCellX = cellX + globalBlockX;
                var globalCellY = cellY + globalBlockY;

                var cellMat = globalCellY * (712977289 * globalCellX + 1813693831) - 1109124029 * globalCellX + 2139937281;
                var offset = cellMat * 2.3283064e-10;
                var sceneIndex = (int)(scenes.Count * offset);
                if (sceneIndex >= scenes.Count)
                    sceneIndex = 0;

                var scene = DatManager.PortalDat.ReadFromDat<Scene>(scenes[sceneIndex]);
                var cellXMat = -1109124029 * globalCellX;
                var cellYMat = 1813693831 * globalCellY;
                cellMat = 1360117743 * globalCellX * globalCellY + 1888038839;

                for (uint j = 0; j < scene.Objects.Count; j++)
                {
                    var obj = scene.Objects[(int)j];
                    var noise = (uint)(cellXMat + cellYMat - cellMat * (23399 + j)) * 2.3283064e-10;
                    if (noise >= obj.Freq || obj.WeenieObj != 0)
                        continue;

                    var position = Displace(obj, globalCellX, globalCellY, j);
                    var lx = cellX * TerrainBuilder.CellLength + position.X;
                    var ly = cellY * TerrainBuilder.CellLength + position.Y;
                    if (lx < 0 || ly < 0 || lx >= TerrainBuilder.BlockLength || ly >= TerrainBuilder.BlockLength || OnRoad(landblock, lx, ly))
                        continue;

                    if (buildingCells.Contains(((int)(lx / TileLength), (int)(ly / TileLength))))
                        continue;

                    var z = terrain.GetGround(blockX, blockY, lx, ly, out var normal);
                    if (normal.Z < obj.MinSlope || normal.Z > obj.MaxSlope)
                        continue;

                    var origin = new Vector3(lx, ly, z);
                    var orientation = obj.Align != 0 ? Heading(obj.BaseLoc.Orientation, SlopeHeading(normal))
                        : obj.MaxRotation > 0f ? Heading(obj.BaseLoc.Orientation, (float)((1813693831 * globalCellY - (j + 63127) * (1360117743 * globalCellY * globalCellX + 1888038839) - 1109124029 * globalCellX) * 2.3283064e-10 * obj.MaxRotation))
                        : obj.BaseLoc.Orientation;
                    if (!WithinBlock(obj.ObjId, origin, orientation))
                        continue;

                    var frame = new Frame(origin, orientation);
                    AddObject(groups, obj.ObjId, frame, blockOrigin, Scale(obj, globalCellX, globalCellY, j), false, dynamicTarget ?? DynamicObjects, animatedTarget ?? StaticAnimatedObjects, scriptTarget ?? StaticScripts, blockPrefix, worldBlockOrigin: worldBlockOrigin, blockX: blockX, blockY: blockY, lightsTarget: lightsTarget);
                }
            }
        }

        private static float SlopeHeading(Vector3 normal)
        {
            if (normal.X * normal.X + normal.Y * normal.Y < 0.0002f * 0.0002f)
                return 0f;

            return (450f - MathF.Atan2(-normal.Y, -normal.X) * 180f / MathF.PI) % 360f;
        }

        // Replaces yaw (clockwise from north) while preserving only baseOrientation's forward pitch, matching retail Frame::set_heading.
        private static Quaternion Heading(Quaternion baseOrientation, float degrees)
        {
            var forward = Vector3.Transform(Vector3.UnitY, baseOrientation);
            var pitch = MathF.Atan(forward.Z);
            var yaw = -degrees * MathF.PI / 180f;
            return Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, yaw));
        }

        // Retail obj_within_block: rejects unscaled scenery whose sorting sphere or collision cylinders extend outside [0, 192).
        private static bool WithinBlock(uint modelId, Vector3 origin, Quaternion orientation)
        {
            if (modelId >> 24 != 0x02 || !DatManager.PortalDat.AllFiles.ContainsKey(modelId))
                return true;

            var setup = DatManager.PortalDat.ReadFromDat<SetupModel>(modelId);
            if (setup.CylSpheres.Count > 0)
            {
                foreach (var cyl in setup.CylSpheres)
                {
                    var center = origin + Vector3.Transform(cyl.Origin, orientation);
                    if (center.X - cyl.Radius < 0f || center.X + cyl.Radius >= TerrainBuilder.BlockLength || center.Y - cyl.Radius < 0f || center.Y + cyl.Radius >= TerrainBuilder.BlockLength)
                        return false;
                }
            }
            else if (setup.Spheres.Count > 0)
            {
                foreach (var sphere in setup.Spheres)
                {
                    var center = origin + Vector3.Transform(sphere.Origin, orientation);
                    if (center.X - sphere.Radius < 0f || center.X + sphere.Radius >= TerrainBuilder.BlockLength || center.Y - sphere.Radius < 0f || center.Y + sphere.Radius >= TerrainBuilder.BlockLength)
                        return false;
                }
            }
            else if (setup.SortingSphere != null && setup.SortingSphere.Radius > 0f)
            {
                var center = origin + Vector3.Transform(setup.SortingSphere.Origin, orientation);
                if (center.X - setup.SortingSphere.Radius < 0f || center.X + setup.SortingSphere.Radius >= TerrainBuilder.BlockLength || center.Y - setup.SortingSphere.Radius < 0f || center.Y + setup.SortingSphere.Radius >= TerrainBuilder.BlockLength)
                    return false;
            }

            return true;
        }

        private static Vector3 Displace(ObjectDesc obj, uint ix, uint iy, uint iq)
        {
            float x;
            float y;
            var loc = obj.BaseLoc.Origin;
            if (obj.DisplaceX <= 0)
                x = loc.X;
            else
                x = (float)((1813693831 * iy - (iq + 45773) * (1360117743 * iy * ix + 1888038839) - 1109124029 * ix) * 2.3283064e-10 * obj.DisplaceX + loc.X);

            if (obj.DisplaceY <= 0)
                y = loc.Y;
            else
                y = (float)((1813693831 * iy - (iq + 72719) * (1360117743 * iy * ix + 1888038839) - 1109124029 * ix) * 2.3283064e-10 * obj.DisplaceY + loc.Y);

            var z = loc.Z;
            var quadrant = (1813693831 * iy - ix * (1870387557 * iy + 1109124029) - 402451965) * 2.3283064e-10;
            if (quadrant >= 0.75)
                return new Vector3(y, -x, z);
            if (quadrant >= 0.5)
                return new Vector3(-x, -y, z);
            if (quadrant >= 0.25)
                return new Vector3(-y, x, z);
            return new Vector3(x, y, z);
        }

        private static float Scale(ObjectDesc obj, uint x, uint y, uint k)
        {
            if (obj.MinScale == obj.MaxScale)
                return obj.MaxScale;

            return (float)(Math.Pow(obj.MaxScale / obj.MinScale, (1813693831 * y - (k + 32593) * (1360117743 * y * x + 1888038839) - 1109124029 * x) * 2.3283064e-10) * obj.MinScale);
        }

        private static uint GetRoad(CellLandblock landblock, int x, int y) => (uint)(landblock.Terrain[x * 9 + y] & 3);

        private static bool OnRoad(CellLandblock landblock, float px, float py)
        {
            var x = Math.Clamp((int)(px / TileLength), 0, 8);
            var y = Math.Clamp((int)(py / TileLength), 0, 8);
            var rMin = RoadWidth;
            var rMax = TileLength - RoadWidth;
            var x1 = Math.Clamp(x + 1, 0, 8);
            var y1 = Math.Clamp(y + 1, 0, 8);
            var r0 = GetRoad(landblock, x, y);
            var r1 = GetRoad(landblock, x, y1);
            var r2 = GetRoad(landblock, x1, y);
            var r3 = GetRoad(landblock, x1, y1);
            if (r0 == 0 && r1 == 0 && r2 == 0 && r3 == 0)
                return false;

            var dx = px - x * TileLength;
            var dy = py - y * TileLength;
            if (r0 > 0)
            {
                if (r1 > 0)
                {
                    if (r2 > 0)
                        return r3 > 0 || dx < rMin || dy < rMin;
                    return r3 > 0 ? dx < rMin || dy > rMax : dx < rMin;
                }

                if (r2 > 0)
                    return r3 > 0 ? dx > rMax || dy < rMin : dy < rMin;
                return r3 > 0 ? Math.Abs(dx - dy) < rMin : dx + dy < rMin;
            }

            if (r1 > 0)
            {
                if (r2 > 0)
                    return r3 > 0 ? dx > rMax || dy > rMax : Math.Abs(dx + dy - TileLength) < rMin;
                return r3 > 0 ? dy > rMax : TileLength + dx - dy < rMin;
            }

            if (r2 > 0)
                return r3 > 0 ? dx > rMax : TileLength - dx + dy < rMin;
            return r3 > 0 && TileLength * 2f - dx - dy < rMin;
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
                var texture = TerrainBuilder.ReadTexture(texId);
                var clipMap = flags.HasFlag(SurfaceType.Base1ClipMap);
                result.Rgba = TextureDecoder.ToRgba(texture, surface.OrigPaletteId != 0 ? surface.OrigPaletteId : null, paletteOverride, clipMap);
                result.Width = texture.Width;
                result.Height = texture.Height;
                result.Paletted = texture.Format == SurfacePixelFormat.PFID_P8 || texture.Format == SurfacePixelFormat.PFID_INDEX16;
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
