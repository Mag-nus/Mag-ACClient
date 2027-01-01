using System;
using System.Numerics;

using ACE.Entity;
using ACE.Entity.Enum;

namespace ACE.Physics.Common
{
    /// <summary>
    /// A cell of land: one of the 64 squares of a landblock, 24 by 24, made of two triangles.
    /// </summary>
    public sealed class LandCell : ObjCell
    {
        /// <summary>
        /// The two triangles of the terrain.
        /// </summary>
        public readonly Polygon[] Polygons = new Polygon[2];

        /// <summary>
        /// The building that stands on this cell, if any.
        /// </summary>
        public BuildingObj Building;

        public LandCell(Landblock landblock, uint id)
        {
            CurLandblock = landblock;
            Id = id;
            Pos.Cell = id;
        }

        public bool HasBuilding => Building != null;

        public override TransitionState FindCollisions(Transition transition)
        {
            var transitState = FindEnvCollisions(transition);

            if (transitState == TransitionState.OK)
            {
                if (Building != null)
                    transitState = Building.FindBuildingCollisions(transition);

                if (transitState == TransitionState.OK)
                    transitState = FindObjCollisions(transition);
            }

            return transitState;
        }

        public override TransitionState FindEnvCollisions(Transition transition)
        {
            var transitState = CheckEntryRestrictions(transition);

            if (transitState != TransitionState.OK)
                return transitState;

            var path = transition.SpherePath;

            var blockOffset = WorldPosition.GetBlockOffset(path.CheckPos.Cell, Id);
            var localPoint = path.GlobalLowPoint - blockOffset;

            var walkable = FindTerrainPoly(localPoint);

            if (walkable == null)
                return transitState;

            var objInfo = transition.ObjectInfo;

            if (GetBlockWaterType() == WaterType.EntirelyWater &&
                (objInfo.State & ObjectInfoState.IsViewer) == 0 && (objInfo.Object.State & PhysicsState.Missile) == 0)
            {
                return TransitionState.Collided;
            }

            var waterDepth = GetWaterDepth(localPoint);

            var checkPos = path.GlobalSphere[0];
            checkPos.Center -= WorldPosition.GetBlockOffset(path.CheckPos.Cell, Id);

            return objInfo.ValidateWalkable(checkPos, walkable.Plane, WaterType != WaterType.NotWater, waterDepth, transition, Id);
        }

        /// <summary>
        /// Adds the land cells that the spheres reach into: the one under each sphere and the neighbours it overlaps.
        /// </summary>
        public static void AddAllOutsideCells(PhysicsWorld world, in WorldPosition position, int numSphere, ReadOnlySpan<Sphere> spheres, CellArray cellArray)
        {
            if (cellArray.AddedOutside)
                return;

            cellArray.AddedOutside = true;

            if (numSphere != 0)
            {
                foreach (ref readonly var sphere in spheres)
                {
                    var cellPoint = position.Cell;
                    var center = sphere.Center;

                    if (!LandDefs.AdjustToOutside(ref cellPoint, ref center))
                        break;

                    var point = new Vector2();

                    point.X = center.X - (float)Math.Floor(center.X / 24.0f) * 24.0f;
                    point.Y = center.Y - (float)Math.Floor(center.Y / 24.0f) * 24.0f;

                    var minRad = sphere.Radius;
                    var maxRad = 24.0f - minRad;

                    var lcoord = LandDefs.GidToLcoord(cellPoint);

                    if (lcoord != null)
                    {
                        AddOutsideCell(world, cellArray, lcoord.Value.X, lcoord.Value.Y, position.Cell);
                        CheckAddCellBoundary(world, cellArray, point, lcoord.Value, minRad, maxRad, position.Cell);
                    }
                }
            }
            else
            {
                var adjusted = position;

                if (!LandDefs.AdjustToOutside(ref adjusted))
                    return;

                var lcoord = LandDefs.GidToLcoord(adjusted.Cell);

                if (lcoord != null)
                    AddOutsideCell(world, cellArray, lcoord.Value.X, lcoord.Value.Y, position.Cell);
            }
        }

        /// <summary>
        /// Adds the land cells that the bounding boxes of an object's parts reach into: those of one landblock,
        /// and in a client's world those of the landblocks around it that are held.
        /// </summary>
        /// <param name="id">A cell of the object's own landblock.</param>
        public static void AddAllOutsideCells(PhysicsWorld world, PartArray parts, CellArray cellArray, uint id)
        {
            if (cellArray.AddedOutside)
                return;

            cellArray.AddedOutside = true;

            var firstPart = Array.Find(parts.Parts, part => part != null);

            if (firstPart == null)
                return;

            var loc = firstPart.Pos;

            if (!LandDefs.AdjustToOutside(ref loc))
                return;

            if (!world.IsServer && GetBlockCell(world, loc.Cell, id) == null)
            {
                // missing, so that the object is worked out again when that landblock comes (retail does so for all it holds)
                cellArray.AddCell(loc.Cell, null);
                return;
            }

            var lcoordOrNull = LandDefs.GidToLcoord(loc.Cell);

            if (lcoordOrNull == null)
                return;

            var lcoord = lcoordOrNull.Value;

            var lx = (int)(((loc.Cell & 0xFFFF) - 1) / 8);
            var ly = (int)(((loc.Cell & 0xFFFF) - 1) % 8);

            var minX = 0;
            var minY = 0;
            var maxX = 0;
            var maxY = 0;

            foreach (var part in parts.Parts)
            {
                if (part == null)
                    continue;

                var bbox = new BBox();
                var sphere = part.GfxObj.PhysicsSphere ?? part.GfxObj.DrawingSphere;

                if (part.GfxObj.Always2D && sphere != null)
                {
                    // a part that turns to the viewer reaches as far on every side
                    var reach = new Vector3(sphere.Value.Radius);

                    bbox.Min = part.Pos.Frame.Origin - reach;
                    bbox.Max = part.Pos.Frame.Origin + reach;
                }
                else
                    bbox.LocalToGlobal(part.GetBoundingBox(), part.Pos, loc);

                minX = Math.Min((int)Math.Floor(bbox.Min.X / 24.0f) - lx, minX);
                minY = Math.Min((int)Math.Floor(bbox.Min.Y / 24.0f) - ly, minY);
                maxX = Math.Max((int)Math.Floor(bbox.Max.X / 24.0f) - lx, maxX);
                maxY = Math.Max((int)Math.Floor(bbox.Max.Y / 24.0f) - ly, maxY);
            }

            AddCellBlock(world, minX + (int)lcoord.X, minY + (int)lcoord.Y, maxX + (int)lcoord.X, maxY + (int)lcoord.Y, cellArray, id);
        }

        /// <summary>
        /// A land cell of an object's own landblock, or of another one that is held already. Asking for it the usual way would load the landblock.
        /// </summary>
        private static ObjCell GetBlockCell(PhysicsWorld world, uint cellId, uint ownCellId)
        {
            if (cellId >> 16 == ownCellId >> 16)
                return world.GetLandCell(cellId);

            return world.FindLandblock(cellId)?.GetLandCell(cellId);
        }

        private static void AddCellBlock(PhysicsWorld world, int minX, int minY, int maxX, int maxY, CellArray cellArray, uint id)
        {
            for (var i = minX; i <= maxX; i++)
            {
                for (var j = minY; j <= maxY; j++)
                {
                    if (i < 0 || j < 0 || i >= LandDefs.LandLength || j >= LandDefs.LandLength)
                        continue;

                    var ui = (uint)i;
                    var uj = (uint)j;

                    var cellId = (((uj >> 3) | 32 * (ui & 0xFFFFFFF8)) << 16) | ((uj & 7) + 8 * (ui & 7) + 1);

                    // a server's landblocks come and go one at a time, so its objects keep to their own
                    if (world.IsServer && id >> 16 != cellId >> 16)
                        continue;

                    cellArray.AddCell(cellId, GetBlockCell(world, cellId, id));
                }
            }
        }

        /// <param name="id">A cell of the object's own landblock.</param>
        private static void AddOutsideCell(PhysicsWorld world, CellArray cellArray, float lcoordX, float lcoordY, uint id)
        {
            var cellId = (uint)LandDefs.LcoordToGid(lcoordX, lcoordY);

            if (cellId == 0)
                return;

            // what stands still waits for the landblock beside it (Landblock.PostInit), or one landblock would load the next. A server's never hears of it
            var loads = cellArray.LoadCells || world.IsServer;

            cellArray.AddCell(cellId, loads ? world.GetLandCell(cellId) : GetBlockCell(world, cellId, id));
        }

        private static void CheckAddCellBoundary(PhysicsWorld world, CellArray cellArray, Vector2 point, Vector2 lcoord, float minRad, float maxRad, uint id)
        {
            float x = lcoord.X, y = lcoord.Y;

            if (point.X > maxRad)
            {
                AddOutsideCell(world, cellArray, x + 1, y, id);

                if (point.Y > maxRad)
                    AddOutsideCell(world, cellArray, x + 1, y + 1, id);

                if (point.Y < minRad)
                    AddOutsideCell(world, cellArray, x + 1, y - 1, id);
            }

            if (point.X < minRad)
            {
                AddOutsideCell(world, cellArray, x - 1, y, id);

                if (point.Y > maxRad)
                    AddOutsideCell(world, cellArray, x - 1, y + 1, id);

                if (point.Y < minRad)
                    AddOutsideCell(world, cellArray, x - 1, y - 1, id);
            }

            if (point.Y > maxRad)
                AddOutsideCell(world, cellArray, x, y + 1, id);

            if (point.Y < minRad)
                AddOutsideCell(world, cellArray, x, y - 1, id);
        }

        /// <summary>
        /// The triangle of the terrain under a point, or null when the point is outside the cell.
        /// </summary>
        public Polygon FindTerrainPoly(Vector3 origin)
        {
            for (var i = 0; i < 2; i++)
            {
                if (Polygons[i].PointInPoly2D(origin, Sidedness.Positive))
                    return Polygons[i];
            }

            return null;
        }

        public override void FindTransitCells(PartArray parts, CellArray cellArray)
        {
            AddAllOutsideCells(World, parts, cellArray, Id);

            if (Building != null)
                Building.FindBuildingTransitCells(parts, cellArray);
        }

        public override void FindTransitCells(in WorldPosition position, int numSphere, ReadOnlySpan<Sphere> spheres, CellArray cellArray, SpherePath path)
        {
            AddAllOutsideCells(World, position, numSphere, spheres, cellArray);

            if (Building != null)
                Building.FindBuildingTransitCells(position, numSphere, spheres, cellArray, path);
        }

        public override bool PointInCell(Vector3 point)
        {
            return FindTerrainPoly(point) != null;
        }

        /// <summary>
        /// Pushes a mover that may not enter back, away from the centre of the cell.
        /// </summary>
        public override bool HandleMoveRestriction(Transition transition)
        {
            var offset = Pos.GetOffset(transition.SpherePath.CurPos);

            if (offset.Y >= -LandDefs.HalfSquareLength)
            {
                if (offset.Y <= LandDefs.HalfSquareLength)
                {
                    offset.Y = 0;

                    if (offset.X < -LandDefs.HalfSquareLength)
                        offset.X = -1.0f;
                    else
                        offset.X = 1.0f;
                }
                else
                {
                    offset.X = 0;
                    offset.Y = 1.0f;
                }
            }
            else
            {
                offset.X = 0;
                offset.Y = -1.0f;
            }

            var normal = new Vector3(offset.X, offset.Y, 0);
            transition.CollisionInfo.SetCollisionNormal(normal);

            return true;
        }
    }
}
