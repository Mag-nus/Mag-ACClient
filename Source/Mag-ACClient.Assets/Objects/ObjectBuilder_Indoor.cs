using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Assets
{
    public sealed partial class ObjectBuilder
    {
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
    }
}
