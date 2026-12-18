using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Physics
{
    public enum WaterType
    {
        NotWater = 0,
        PartiallyWater = 1,
        EntirelyWater = 2
    }

    public readonly struct GroundSample
    {
        public float Height { get; init; }
        public Vector3 Normal { get; init; }
        public WaterType Water { get; init; }
        public float WaterDepth { get; init; }
        public bool LandblockEntirelyWater { get; init; }
    }

    public readonly struct SphereHit
    {
        public bool Hit { get; init; }
        public Vector3 Normal { get; init; }
        public float Penetration { get; init; }
        public Vector3 ContactPoint { get; init; }
    }

    /// <summary>
    /// Collision queries against outdoor terrain and indoor EnvCell geometry.
    /// </summary>
    public interface IWorldCollision
    {
        GroundSample SampleGround(int blockX, int blockY, float localX, float localY);
        uint ResolveCell(uint currentCellId, Vector3 origin, float radius);
        List<SphereHit> CollideIndoorSphere(uint cellId, Vector3 origin, float radius);
        bool RaycastWorld(uint startCellId, Vector3 from, Vector3 to, float radius, out float hitFraction);
    }

    /// <summary>
    /// DAT-backed <see cref="IWorldCollision"/> reading CellLandblock, LandblockInfo, EnvCell, Environment, and RegionDesc.
    /// </summary>
    public sealed class DatWorldCollision : IWorldCollision
    {
        private readonly Dictionary<uint, CellLandblock> landblocks = new Dictionary<uint, CellLandblock>();
        private readonly Dictionary<uint, LandblockInfo> landblockInfos = new Dictionary<uint, LandblockInfo>();
        private readonly Dictionary<uint, EnvCell> envCells = new Dictionary<uint, EnvCell>();
        private readonly Dictionary<uint, ACE.DatLoader.FileTypes.Environment> environments = new Dictionary<uint, ACE.DatLoader.FileTypes.Environment>();

        public static bool IsIndoor(uint cellId) => (cellId & 0xFFFFu) >= 0x0100u;

        /// <summary>
        /// Wraps an outdoor landblock-local origin into [0, 192) and computes the outdoor cell id (retail adjust_to_outside).
        /// </summary>
        public static (uint CellId, Vector3 Origin) WrapOutdoorCell(uint cellId, Vector3 origin)
        {
            var blockX = (int)(cellId >> 24);
            var blockY = (int)(cellId >> 16 & 0xFF);

            while (origin.X < 0f && blockX > 0)
            {
                origin.X += PhysicsConstants.BlockLength;
                blockX--;
            }
            while (origin.X >= PhysicsConstants.BlockLength && blockX < 254)
            {
                origin.X -= PhysicsConstants.BlockLength;
                blockX++;
            }
            while (origin.Y < 0f && blockY > 0)
            {
                origin.Y += PhysicsConstants.BlockLength;
                blockY--;
            }
            while (origin.Y >= PhysicsConstants.BlockLength && blockY < 254)
            {
                origin.Y -= PhysicsConstants.BlockLength;
                blockY++;
            }

            if (MathF.Abs(origin.X) < PhysicsConstants.Epsilon)
                origin.X = 0f;
            if (MathF.Abs(origin.Y) < PhysicsConstants.Epsilon)
                origin.Y = 0f;

            origin.X = Math.Clamp(origin.X, 0f, PhysicsConstants.BlockLength - PhysicsConstants.Epsilon);
            origin.Y = Math.Clamp(origin.Y, 0f, PhysicsConstants.BlockLength - PhysicsConstants.Epsilon);

            var cx = Math.Clamp((int)(origin.X / PhysicsConstants.CellLength), 0, PhysicsConstants.CellsPerSide - 1);
            var cy = Math.Clamp((int)(origin.Y / PhysicsConstants.CellLength), 0, PhysicsConstants.CellsPerSide - 1);
            var lcell = (uint)(1 + cx * PhysicsConstants.CellsPerSide + cy);
            return ((uint)(blockX << 24 | blockY << 16) | lcell, origin);
        }

        public static Vector3 ToWorldSpace(uint cellId, Vector3 localOrigin)
        {
            var blockX = (int)(cellId >> 24);
            var blockY = (int)(cellId >> 16 & 0xFF);
            return new Vector3(blockX * PhysicsConstants.BlockLength + localOrigin.X, blockY * PhysicsConstants.BlockLength + localOrigin.Y, localOrigin.Z);
        }

        public GroundSample SampleGround(int blockX, int blockY, float localX, float localY)
        {
            var x = Math.Clamp(localX, 0f, PhysicsConstants.BlockLength - PhysicsConstants.Epsilon);
            var y = Math.Clamp(localY, 0f, PhysicsConstants.BlockLength - PhysicsConstants.Epsilon);
            var cellX = Math.Min((int)(x / PhysicsConstants.CellLength), PhysicsConstants.CellsPerSide - 1);
            var cellY = Math.Min((int)(y / PhysicsConstants.CellLength), PhysicsConstants.CellsPerSide - 1);
            var u = x / PhysicsConstants.CellLength - cellX;
            var v = y / PhysicsConstants.CellLength - cellY;

            var globalX = blockX * PhysicsConstants.CellsPerSide + cellX;
            var globalY = blockY * PhysicsConstants.CellsPerSide + cellY;
            float sw = GetHeight(globalX, globalY), se = GetHeight(globalX + 1, globalY), ne = GetHeight(globalX + 1, globalY + 1), nw = GetHeight(globalX, globalY + 1);

            var cell = PhysicsConstants.CellLength;
            Vector3 a, b, c;
            float height;
            if (IsSwToNeCut(globalX, globalY))
            {
                if (u >= v)
                {
                    a = new Vector3(0, 0, sw);
                    b = new Vector3(cell, 0, se);
                    c = new Vector3(cell, cell, ne);
                    height = sw + (se - sw) * u + (ne - se) * v;
                }
                else
                {
                    a = new Vector3(0, 0, sw);
                    b = new Vector3(cell, cell, ne);
                    c = new Vector3(0, cell, nw);
                    height = sw + (ne - nw) * u + (nw - sw) * v;
                }
            }
            else if (u + v <= 1f)
            {
                a = new Vector3(0, 0, sw);
                b = new Vector3(cell, 0, se);
                c = new Vector3(0, cell, nw);
                height = sw + (se - sw) * u + (nw - sw) * v;
            }
            else
            {
                a = new Vector3(cell, 0, se);
                b = new Vector3(cell, cell, ne);
                c = new Vector3(0, cell, nw);
                height = ne + (nw - ne) * (1f - u) + (se - ne) * (1f - v);
            }

            var normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            if (normal.Z < 0f)
                normal = -normal;

            var water = GetWaterType(blockX, blockY, cellX, cellY, u, v, out var waterDepth, out var blockAllWater);
            return new GroundSample { Height = height, Normal = normal, Water = water, WaterDepth = waterDepth, LandblockEntirelyWater = blockAllWater };
        }

        public uint ResolveCell(uint currentCellId, Vector3 origin, float radius)
        {
            var blockPrefix = currentCellId & 0xFFFF0000u;
            var info = GetLandblockInfo(blockPrefix | 0xFFFEu);
            if (info == null || info.NumCells == 0)
                return currentCellId;

            if (IsIndoor(currentCellId))
            {
                var cell = GetEnvCell(currentCellId);
                if (cell == null)
                    return currentCellId;

                if (PointInsideCell(cell, origin, radius))
                    return currentCellId;

                foreach (var portal in cell.CellPortals)
                {
                    if (portal.OtherCellId == 0xFFFF)
                        continue;

                    var otherId = blockPrefix | portal.OtherCellId;
                    var other = GetEnvCell(otherId);
                    if (other != null && PointInsideCell(other, origin, radius))
                        return otherId;
                }

                // Exited through an outdoor portal back to the landblock.
                foreach (var portal in cell.CellPortals)
                    if (portal.OtherCellId == 0xFFFF)
                    {
                        var (outdoorId, _) = WrapOutdoorCell(blockPrefix | 1u, origin);
                        return outdoorId;
                    }

                return currentCellId;
            }

            // Outdoors: test cells referenced by building portals.
            var cutoff = 0x0100u + info.NumCells;
            foreach (var building in info.Buildings)
                foreach (var portal in building.Portals)
                {
                    if (portal.OtherCellId < 0x0100 || portal.OtherCellId >= cutoff)
                        continue;

                    var candidateId = blockPrefix | portal.OtherCellId;
                    var candidate = GetEnvCell(candidateId);
                    if (candidate != null && PointInsideCell(candidate, origin, 0f))
                        return candidateId;
                }

            return currentCellId;
        }

        public List<SphereHit> CollideIndoorSphere(uint cellId, Vector3 origin, float radius)
        {
            var hits = new List<SphereHit>();
            if (!IsIndoor(cellId))
                return hits;

            var cell = GetEnvCell(cellId);
            if (cell == null)
                return hits;

            var env = GetEnvironment(cell.EnvironmentId);
            if (env == null || !env.Cells.TryGetValue(cell.CellStructure, out var cellStruct))
                return hits;

            var invRot = Quaternion.Inverse(cell.Position.Orientation);
            var localCenter = Vector3.Transform(origin - cell.Position.Origin, invRot);
            var portalPolys = cellStruct.Portals.Count > 0 ? new HashSet<ushort>(cellStruct.Portals) : null;

            foreach (var (polyId, poly) in cellStruct.Polygons)
            {
                if (portalPolys != null && portalPolys.Contains(polyId))
                    continue;
                if (poly.VertexIds.Count < 3)
                    continue;

                var v0 = cellStruct.VertexArray.Vertices[(ushort)poly.VertexIds[0]].Origin;
                var v1 = cellStruct.VertexArray.Vertices[(ushort)poly.VertexIds[1]].Origin;
                var v2 = cellStruct.VertexArray.Vertices[(ushort)poly.VertexIds[2]].Origin;
                var localNormal = Vector3.Cross(v1 - v0, v2 - v0);
                var lenSq = localNormal.LengthSquared();
                if (lenSq < 1e-10f)
                    continue;
                localNormal /= MathF.Sqrt(lenSq);

                var dist = Vector3.Dot(localCenter - v0, localNormal);
                if (dist < -radius || dist >= radius)
                    continue;

                var projected = localCenter - localNormal * dist;
                if (!PointInPolygon(projected, cellStruct.VertexArray, poly, localNormal, radius))
                    continue;

                var worldNormal = Vector3.Normalize(Vector3.Transform(localNormal, cell.Position.Orientation));
                var worldContact = Vector3.Transform(projected, cell.Position.Orientation) + cell.Position.Origin;
                hits.Add(new SphereHit
                {
                    Hit = true,
                    Normal = worldNormal,
                    Penetration = radius - dist,
                    ContactPoint = worldContact
                });
            }

            return hits;
        }

        public bool RaycastWorld(uint startCellId, Vector3 from, Vector3 to, float radius, out float hitFraction)
        {
            hitFraction = 1f;
            var steps = Math.Max(4, (int)MathF.Ceiling(Vector3.Distance(from, to) / MathF.Max(radius, 0.25f)));
            var blockX = (int)(startCellId >> 24);
            var blockY = (int)(startCellId >> 16 & 0xFF);
            var indoor = IsIndoor(startCellId);

            for (var i = 1; i <= steps; i++)
            {
                var t = i / (float)steps;
                var p = Vector3.Lerp(from, to, t);
                if (indoor)
                {
                    var hits = CollideIndoorSphere(startCellId, p, radius);
                    if (hits.Count > 0)
                    {
                        hitFraction = MathF.Max(0f, (i - 1) / (float)steps);
                        return true;
                    }
                }
                else
                {
                    var (wrappedCell, wrappedPos) = WrapOutdoorCell(startCellId, p);
                    var ground = SampleGround((int)(wrappedCell >> 24), (int)(wrappedCell >> 16 & 0xFF), wrappedPos.X, wrappedPos.Y);
                    if (wrappedPos.Z < ground.Height + radius)
                    {
                        hitFraction = MathF.Max(0f, (i - 1) / (float)steps);
                        return true;
                    }
                }
            }

            return false;
        }

        private bool PointInsideCell(EnvCell cell, Vector3 worldLocalOrigin, float margin)
        {
            var env = GetEnvironment(cell.EnvironmentId);
            if (env == null || !env.Cells.TryGetValue(cell.CellStructure, out var cellStruct))
                return false;

            var local = Vector3.Transform(worldLocalOrigin - cell.Position.Origin, Quaternion.Inverse(cell.Position.Orientation));
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var v in cellStruct.VertexArray.Vertices.Values)
            {
                min = Vector3.Min(min, v.Origin);
                max = Vector3.Max(max, v.Origin);
            }

            return local.X >= min.X - margin && local.X <= max.X + margin
                && local.Y >= min.Y - margin && local.Y <= max.Y + margin
                && local.Z >= min.Z - margin && local.Z <= max.Z + margin;
        }

        private static bool PointInPolygon(Vector3 point, CVertexArray vertices, Polygon poly, Vector3 normal, float tolerance)
        {
            var count = poly.VertexIds.Count;
            for (var i = 0; i < count; i++)
            {
                var a = vertices.Vertices[(ushort)poly.VertexIds[i]].Origin;
                var b = vertices.Vertices[(ushort)poly.VertexIds[(i + 1) % count]].Origin;
                var edge = b - a;
                var edgeNormal = Vector3.Cross(normal, edge);
                var len = edgeNormal.Length();
                if (len < 1e-6f)
                    continue;
                if (Vector3.Dot(point - a, edgeNormal / len) < -tolerance)
                    return false;
            }
            return true;
        }

        private float GetHeight(int globalCellX, int globalCellY)
        {
            var blockX = Math.Clamp(globalCellX / PhysicsConstants.CellsPerSide, 0, 254);
            var blockY = Math.Clamp(globalCellY / PhysicsConstants.CellsPerSide, 0, 254);
            var lx = globalCellX - blockX * PhysicsConstants.CellsPerSide;
            var ly = globalCellY - blockY * PhysicsConstants.CellsPerSide;
            var lb = GetLandblock((uint)(blockX << 24 | blockY << 16 | 0xFFFF));
            if (lb == null)
                return 0f;

            var heightIndex = lb.Height[lx * 9 + ly];
            return DatManager.PortalDat.RegionDesc.LandDefs.LandHeightTable[heightIndex];
        }

        private WaterType GetWaterType(int blockX, int blockY, int cellX, int cellY, float u, float v, out float depth, out bool blockAllWater)
        {
            depth = 0f;
            blockAllWater = false;
            var lb = GetLandblock((uint)(blockX << 24 | blockY << 16 | 0xFFFF));
            if (lb == null)
                return WaterType.NotWater;

            var waterCount = 0;
            int[] idx = { cellX * 9 + cellY, (cellX + 1) * 9 + cellY, (cellX + 1) * 9 + cellY + 1, cellX * 9 + cellY + 1 };
            foreach (var i in idx)
                if (IsWaterTerrain(lb.Terrain[i]))
                    waterCount++;

            if (waterCount == 4)
            {
                depth = PhysicsConstants.WaterDepthEntirely;
                blockAllWater = true;
                for (var i = 0; i < lb.Terrain.Count; i++)
                    if (!IsWaterTerrain(lb.Terrain[i]))
                    {
                        blockAllWater = false;
                        break;
                    }
                return WaterType.EntirelyWater;
            }

            if (waterCount > 0)
            {
                var nearestX = u >= 0.5f ? cellX + 1 : cellX;
                var nearestY = v >= 0.5f ? cellY + 1 : cellY;
                depth = IsWaterTerrain(lb.Terrain[nearestX * 9 + nearestY]) ? PhysicsConstants.WaterDepthPartially : PhysicsConstants.WaterDepthSolid;
                return WaterType.PartiallyWater;
            }

            return WaterType.NotWater;
        }

        private static bool IsWaterTerrain(ushort terrainWord)
        {
            var terrainType = (terrainWord >> 2) & 0x1F;
            return terrainType >= 16 && terrainType <= 20;
        }

        private static bool IsSwToNeCut(int globalCellX, int globalCellY)
        {
            unchecked
            {
                var magicA = (uint)globalCellX * 214614067u + 1813693831u;
                var magicB = (uint)globalCellX * 1109124029u;
                var split = (uint)globalCellY * magicA - magicB - 1369149221u;
                return split >= 0x80000000u;
            }
        }

        private CellLandblock GetLandblock(uint id)
        {
            if (landblocks.TryGetValue(id, out var lb))
                return lb;

            lb = DatManager.CellDat.AllFiles.ContainsKey(id) ? DatManager.CellDat.ReadFromDat<CellLandblock>(id) : null;
            landblocks[id] = lb;
            return lb;
        }

        private LandblockInfo GetLandblockInfo(uint id)
        {
            if (landblockInfos.TryGetValue(id, out var info))
                return info;

            info = DatManager.CellDat.AllFiles.ContainsKey(id) ? DatManager.CellDat.ReadFromDat<LandblockInfo>(id) : null;
            landblockInfos[id] = info;
            return info;
        }

        private EnvCell GetEnvCell(uint id)
        {
            if (envCells.TryGetValue(id, out var cell))
                return cell;

            cell = DatManager.CellDat.AllFiles.ContainsKey(id) ? DatManager.CellDat.ReadFromDat<EnvCell>(id) : null;
            envCells[id] = cell;
            return cell;
        }

        private ACE.DatLoader.FileTypes.Environment GetEnvironment(uint id)
        {
            if (environments.TryGetValue(id, out var env))
                return env;

            env = DatManager.PortalDat.AllFiles.ContainsKey(id) ? DatManager.PortalDat.ReadFromDat<ACE.DatLoader.FileTypes.Environment>(id) : null;
            environments[id] = env;
            return env;
        }
    }
}
