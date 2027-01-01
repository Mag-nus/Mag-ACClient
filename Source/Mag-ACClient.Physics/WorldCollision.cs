using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.FileTypes;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Physics.Common;

using AceEnvCell = ACE.Physics.Common.EnvCell;
using AceSphere = ACE.Physics.Common.Sphere;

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
    /// Collision queries against outdoor terrain, static/scenery/building geometry, and indoor EnvCells.
    /// </summary>
    public interface IWorldCollision
    {
        GroundSample SampleGround(int blockX, int blockY, float localX, float localY);
        uint ResolveCell(uint currentCellId, Vector3 origin, float radius);
        List<SphereHit> CollideIndoorSphere(uint cellId, Vector3 origin, float radius);
        bool RaycastWorld(uint startCellId, Vector3 from, Vector3 to, float radius, out float hitFraction);

        bool SweepViewer(uint playerCellId, Vector3 pivotLocal, Vector3 soughtLocal, Quaternion soughtOrientation, float radius, out Vector3 realizedLocal, out uint realizedCellId)
        {
            realizedCellId = playerCellId;
            if (RaycastWorld(playerCellId, pivotLocal, soughtLocal, radius, out var hitFrac))
            {
                realizedLocal = Vector3.Lerp(pivotLocal, soughtLocal, hitFrac);
                return true;
            }
            realizedLocal = soughtLocal;
            return false;
        }
    }

    /// <summary>
    /// DAT-backed <see cref="IWorldCollision"/> built on top of <see cref="PhysicsWorld"/> (CellBSP, PhysicsBSP, buildings, statics, scenery, and PerfectClip viewer transitions).
    /// </summary>
    public sealed class DatWorldCollision : IWorldCollision
    {
        private const ObjectInfoState ViewerFlags = ObjectInfoState.IsViewer | ObjectInfoState.PathClipped | ObjectInfoState.FreeRotate | ObjectInfoState.PerfectClip;
        private static readonly AceSphere[] DefaultViewerSpheres =
        {
            new AceSphere(Vector3.Zero, PhysicsConstants.ViewerSphereRadius)
        };

        private readonly Dictionary<uint, CellLandblock> landblocks = new Dictionary<uint, CellLandblock>();
        private readonly Dictionary<uint, Landblock> physicsLandblocks = new Dictionary<uint, Landblock>();
        private PhysicsWorld physicsWorld;
        private PhysicsObj viewerProbe;
        private PhysicsObj rayProbe;

        public static bool IsIndoor(uint cellId) => (cellId & 0xFFFFu) >= 0x0100u;

        /// <summary>
        /// Retail LandDefs::adjust_to_outside (VA 0x5AAC70): zeroes near-zero XY before floor-wrapping across landblocks, without upper-edge clamping.
        /// </summary>
        public static (uint CellId, Vector3 Origin) WrapOutdoorCell(uint cellId, Vector3 origin)
        {
            var adjustedCell = cellId;
            var adjustedOrigin = origin;
            if (LandDefs.AdjustToOutside(ref adjustedCell, ref adjustedOrigin))
                return (adjustedCell, adjustedOrigin);

            // Off-map fallback clamps to the 255x255 landblock grid so offline free-cam never resolves cell 0.
            var blockX = (int)(cellId >> 24);
            var blockY = (int)((cellId >> 16) & 0xFF);
            var globalX = Math.Clamp(blockX * PhysicsConstants.CellsPerSide + (int)MathF.Floor(origin.X / PhysicsConstants.CellLength), 0, LandDefs.LandLength - 1);
            var globalY = Math.Clamp(blockY * PhysicsConstants.CellsPerSide + (int)MathF.Floor(origin.Y / PhysicsConstants.CellLength), 0, LandDefs.LandLength - 1);
            var newBlockX = globalX / PhysicsConstants.CellsPerSide;
            var newBlockY = globalY / PhysicsConstants.CellsPerSide;
            origin.X -= (newBlockX - blockX) * PhysicsConstants.BlockLength;
            origin.Y -= (newBlockY - blockY) * PhysicsConstants.BlockLength;
            var lcell = (uint)LandDefs.LcoordToGid(globalX, globalY);
            return (lcell, origin);
        }

        public static Vector3 ToWorldSpace(uint cellId, Vector3 localOrigin)
        {
            var blockX = (int)(cellId >> 24);
            var blockY = (int)((cellId >> 16) & 0xFF);
            return new Vector3(blockX * PhysicsConstants.BlockLength + localOrigin.X, blockY * PhysicsConstants.BlockLength + localOrigin.Y, localOrigin.Z);
        }

        internal PhysicsWorld GetOrCreatePhysicsWorld()
        {
            if (physicsWorld != null)
                return physicsWorld;
            if (DatManager.PortalDat == null || DatManager.CellDat == null)
                return null;

            physicsWorld = new PhysicsWorld(new PhysicsData(DatManager.PortalDat, DatManager.CellDat), PhysicsRole.Client)
            {
                LandblockSource = LoadSafeLandblock,
                HeldLandblockSource = id => physicsLandblocks.GetValueOrDefault(id)
            };
            return physicsWorld;
        }

        private Landblock LoadSafeLandblock(uint landblockId)
        {
            if (physicsLandblocks.TryGetValue(landblockId, out var cached))
                return cached;

            if (DatManager.CellDat == null || !DatManager.CellDat.HasLandblock(landblockId))
                return null;

            // Added before PostInit so scenery and cross-cell lookups during PostInit find this landblock instead of recursing.
            var lb = physicsWorld.CreateLandblock(landblockId);
            physicsLandblocks.Add(landblockId, lb);
            lb.PostInit();
            return lb;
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
            var world = GetOrCreatePhysicsWorld();
            if (world == null)
                return IsIndoor(currentCellId) ? currentCellId : WrapOutdoorCell(currentCellId, origin).CellId;

            Span<AceSphere> spheres = stackalloc AceSphere[1];
            spheres[0] = new AceSphere(origin, MathF.Max(0.01f, radius));
            var cellArray = new CellArray();
            var curPos = new WorldPosition(currentCellId, new WorldFrame(origin, Quaternion.Identity));
            var resolved = ObjCell.FindCellList(world, curPos, 1, spheres, cellArray, wantCell: true, path: null);
            if (resolved != null)
                return resolved.Id;

            return IsIndoor(currentCellId) ? currentCellId : WrapOutdoorCell(currentCellId, origin).CellId;
        }

        public List<SphereHit> CollideIndoorSphere(uint cellId, Vector3 origin, float radius)
        {
            var hits = new List<SphereHit>();
            if (!IsIndoor(cellId))
                return hits;

            var world = GetOrCreatePhysicsWorld();
            if (world?.GetLandCell(cellId) is not AceEnvCell env || env.CellStructure?.PhysicsBsp == null)
                return hits;

            var invRot = Quaternion.Inverse(env.Pos.Frame.Orientation);
            var localCenter = Vector3.Transform(origin - env.Pos.Frame.Origin, invRot);
            var localSphere = new AceSphere(localCenter, radius);
            CollectBspSphereHits(env.CellStructure.PhysicsBsp.RootNode, localSphere, env.Pos.Frame, hits);
            return hits;
        }

        public bool SweepViewer(uint playerCellId, Vector3 pivotLocal, Vector3 soughtLocal, Quaternion soughtOrientation, float radius, out Vector3 realizedLocal, out uint realizedCellId)
            => SweepProbe(playerCellId, pivotLocal, soughtLocal, soughtOrientation, radius, sightRay: false, out realizedLocal, out realizedCellId);

        public bool RaycastWorld(uint startCellId, Vector3 from, Vector3 to, float radius, out float hitFraction)
        {
            hitFraction = 1f;
            var totalDist = Vector3.Distance(from, to);
            if (totalDist <= PhysicsConstants.Epsilon)
                return false;

            if (SweepProbe(startCellId, from, to, Quaternion.Identity, radius, sightRay: true, out var realized, out _))
            {
                hitFraction = Math.Clamp(Vector3.Distance(from, realized) / totalDist, 0f, 1f);
                return hitFraction < 0.9999f;
            }

            return false;
        }

        private static PhysicsObj CreateProbeObject(PhysicsWorld world, uint objectId, bool sightObj)
        {
            var probe = new PhysicsObj(world)
            {
                Id = objectId,
                IsSightObj = sightObj
            };
            probe.State &= ~PhysicsState.Static;
            return probe;
        }

        private bool SweepProbe(uint playerCellId, Vector3 pivotLocal, Vector3 soughtLocal, Quaternion soughtOrientation, float radius, bool sightRay, out Vector3 realizedLocal, out uint realizedCellId)
        {
            realizedLocal = soughtLocal;
            realizedCellId = playerCellId;

            var world = GetOrCreatePhysicsWorld();
            if (world == null)
                return false;

            var rawStartCell = world.GetLandCell(playerCellId);
            if (rawStartCell == null)
                return false;

            var beginPos = new WorldPosition(playerCellId, new WorldFrame(pivotLocal, soughtOrientation));
            var startCell = IsIndoor(playerCellId)
                ? ResolveViewerCell(world, rawStartCell, ref beginPos) ?? rawStartCell
                : rawStartCell;

            var startOffset = WorldPosition.GetBlockOffset(playerCellId, beginPos.Cell);
            var endPos = new WorldPosition(beginPos.Cell, new WorldFrame(soughtLocal - startOffset, soughtOrientation));

            // Non-zero Id ensures ObjCell.FindObjCollisions does not skip DAT buildings and scenery (whose Id is 0).
            var probe = sightRay
                ? (rayProbe ??= CreateProbeObject(world, 0xFFFFFFFE, sightObj: true))
                : (viewerProbe ??= CreateProbeObject(world, 0xFFFFFFFF, sightObj: false));
            AceSphere[] spheres;
            if (MathF.Abs(radius - PhysicsConstants.ViewerSphereRadius) < 1e-5f)
                spheres = DefaultViewerSpheres;
            else
            {
                spheres = new[]
                {
                    new AceSphere(Vector3.Zero, MathF.Max(0.01f, radius))
                };
            }

            var trans = Transition.MakeTransition();
            try
            {
                trans.InitObject(probe, ViewerFlags);
                trans.InitSphere(1, spheres, 1f);
                trans.InitPath(startCell, beginPos, endPos);
                if (trans.FindValidPosition())
                {
                    var cur = trans.SpherePath.CurPos;
                    realizedCellId = trans.SpherePath.CurCell?.Id ?? cur.Cell;
                    var blockOffset = WorldPosition.GetBlockOffset(cur.Cell, playerCellId);
                    realizedLocal = cur.Frame.Origin - blockOffset;
                    return Vector3.DistanceSquared(realizedLocal, soughtLocal) > PhysicsConstants.EpsilonSq;
                }
            }
            finally
            {
                Transition.Release(trans);
            }

            if (sightRay)
                return false;

            var fallbackPos = endPos;
            var fallbackCell = ResolveViewerCell(world, startCell, ref fallbackPos);
            if (fallbackCell != null)
            {
                realizedCellId = fallbackCell.Id;
                var blockOffset = WorldPosition.GetBlockOffset(fallbackPos.Cell, playerCellId);
                realizedLocal = fallbackPos.Frame.Origin - blockOffset;
                return Vector3.DistanceSquared(realizedLocal, soughtLocal) > PhysicsConstants.EpsilonSq;
            }

            realizedCellId = 0;
            realizedLocal = pivotLocal;
            return Vector3.DistanceSquared(realizedLocal, soughtLocal) > PhysicsConstants.EpsilonSq;
        }

        private static ObjCell ResolveViewerCell(PhysicsWorld world, ObjCell originCell, ref WorldPosition pos)
        {
            if (!IsIndoor(pos.Cell))
            {
                LandDefs.AdjustToOutside(ref pos);
                return pos.Cell == 0 ? null : world.GetLandCell(pos.Cell);
            }

            var env = originCell as AceEnvCell ?? world.GetLandCell(pos.Cell) as AceEnvCell;
            if (env == null)
                return null;

            var child = env.FindVisibleChildCell(pos.Frame.Origin, searchCells: true);
            if (child != null)
            {
                var blockOffset = WorldPosition.GetBlockOffset(pos.Cell, child.Id);
                pos = new WorldPosition(child.Id, new WorldFrame(pos.Frame.Origin - blockOffset, pos.Frame.Orientation));
                return child;
            }

            if (!env.SeenOutside)
                return null;

            LandDefs.AdjustToOutside(ref pos);
            return pos.Cell == 0 ? null : world.GetLandCell(pos.Cell);
        }

        private static void CollectBspSphereHits(BspNode node, in AceSphere localSphere, in WorldFrame cellFrame, List<SphereHit> hits)
        {
            if (node == null)
                return;

            if (node.Sphere.Radius > 0f)
            {
                var rSum = localSphere.Radius + node.Sphere.Radius;
                if (Vector3.DistanceSquared(localSphere.Center, node.Sphere.Center) - rSum * rSum >= PhysicsConstants.Epsilon)
                    return;
            }

            if (node.IsLeaf)
            {
                if (node.Polygons.Length == 0)
                    return;

                foreach (var poly in node.Polygons)
                {
                    Vector3 contact = Vector3.Zero;
                    if (!poly.PolygonHitsSpherePrecise(localSphere, ref contact))
                        continue;

                    var signedDist = Vector3.Dot(localSphere.Center, poly.Plane.Normal) + poly.Plane.D;
                    var worldNormal = Vector3.Normalize(Vector3.Transform(poly.Plane.Normal, cellFrame.Orientation));
                    var worldContact = Vector3.Transform(contact, cellFrame.Orientation) + cellFrame.Origin;
                    hits.Add(new SphereHit
                    {
                        Hit = true,
                        Normal = worldNormal,
                        Penetration = MathF.Max(0f, localSphere.Radius - signedDist),
                        ContactPoint = worldContact
                    });
                }
                return;
            }

            var dist = Vector3.Dot(node.SplittingPlane.Normal, localSphere.Center) + node.SplittingPlane.D;
            var reach = localSphere.Radius - PhysicsConstants.Epsilon;
            if (dist >= reach)
            {
                CollectBspSphereHits(node.PosNode, localSphere, cellFrame, hits);
                return;
            }
            if (dist <= -reach)
            {
                CollectBspSphereHits(node.NegNode, localSphere, cellFrame, hits);
                return;
            }

            CollectBspSphereHits(node.PosNode, localSphere, cellFrame, hits);
            CollectBspSphereHits(node.NegNode, localSphere, cellFrame, hits);
        }

        private float GetHeight(int globalCellX, int globalCellY)
        {
            var blockX = Math.Clamp(globalCellX / PhysicsConstants.CellsPerSide, 0, 254);
            var blockY = Math.Clamp(globalCellY / PhysicsConstants.CellsPerSide, 0, 254);
            var lx = globalCellX - blockX * PhysicsConstants.CellsPerSide;
            var ly = globalCellY - blockY * PhysicsConstants.CellsPerSide;
            var lb = GetLandblock((uint)((blockX << 24) | (blockY << 16) | 0xFFFF));
            if (lb == null)
                return 0f;

            var heightIndex = lb.Height[lx * 9 + ly];
            return DatManager.PortalDat.RegionDesc.LandDefs.LandHeightTable[heightIndex];
        }

        private WaterType GetWaterType(int blockX, int blockY, int cellX, int cellY, float u, float v, out float depth, out bool blockAllWater)
        {
            depth = 0f;
            blockAllWater = false;
            var lb = GetLandblock((uint)((blockX << 24) | (blockY << 16) | 0xFFFF));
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
                // Retail calc_water_depth (VA 0x532330): West on X midpoint equality, South on Y midpoint equality.
                var nearestX = u > 0.5f ? cellX + 1 : cellX;
                var nearestY = v > 0.5f ? cellY + 1 : cellY;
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

            var cellDat = DatManager.CellDat;

            if (cellDat != null)
            {
                // not kept while it is on its way
                if (cellDat.Awaits(DatFileType.LandBlock, id))
                    return null;

                if (cellDat.Contains(id))
                    lb = cellDat.ReadFromDat<CellLandblock>(id);
            }

            // one that isn't there is looked for again: the server may still send it
            if (lb != null)
                landblocks[id] = lb;
            return lb;
        }

        /// <summary>
        /// Evicts cached collision landblocks outside <paramref name="keepRadius"/> of the player's current block so multi-zone sessions stay bounded.
        /// </summary>
        public void EvictOutsideRadius(int centerBlockX, int centerBlockY, int keepRadius = 4)
        {
            if (landblocks.Count == 0 && physicsLandblocks.Count == 0)
                return;

            List<uint> stale = null;
            foreach (var id in landblocks.Keys)
            {
                var bx = (int)(id >> 24);
                var by = (int)((id >> 16) & 0xFF);
                if (Math.Abs(bx - centerBlockX) > keepRadius || Math.Abs(by - centerBlockY) > keepRadius)
                    (stale ??= new List<uint>()).Add(id);
            }
            if (stale != null)
                for (var i = 0; i < stale.Count; i++)
                    landblocks.Remove(stale[i]);

            stale?.Clear();
            foreach (var id in physicsLandblocks.Keys)
            {
                var bx = (int)(id >> 24);
                var by = (int)((id >> 16) & 0xFF);
                if (Math.Abs(bx - centerBlockX) > keepRadius || Math.Abs(by - centerBlockY) > keepRadius)
                    (stale ??= new List<uint>()).Add(id);
            }
            if (stale != null && stale.Count > 0)
            {
                foreach (var id in stale)
                {
                    // the landblocks that stay would otherwise keep its objects, and get them a second time when it is read again
                    physicsLandblocks[id].ReleaseShadowObjs();
                    physicsLandblocks.Remove(id);
                }
                viewerProbe = null;
                rayProbe = null;
            }
        }

        /// <summary>
        /// Releases all cached collision landblocks and physics probes (called on world teardown).
        /// </summary>
        public void ClearCaches()
        {
            landblocks.Clear();
            physicsLandblocks.Clear();
            viewerProbe = null;
            rayProbe = null;
            physicsWorld = null;
        }
    }
}
