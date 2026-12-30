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
    public sealed partial class ObjectBuilder
    {
        // retail: CObjCell::find_cell_list looks at no more of an object's cylinders
        private const int MaxCylinders = 10;

        private readonly ConcurrentDictionary<uint, (Vector3 Min, Vector3 Max)> vertexBoxes = new ConcurrentDictionary<uint, (Vector3, Vector3)>();

        // Within its block, as the frame's origin counts from there.
        private static uint GetLandCell(int blockX, int blockY, Vector3 origin) => LandDrawOrder.GetCellId(
            blockX * TerrainBuilder.BlockSide + Math.Clamp(LandCell(origin.X), 0, TerrainBuilder.BlockSide - 1),
            blockY * TerrainBuilder.BlockSide + Math.Clamp(LandCell(origin.Y), 0, TerrainBuilder.BlockSide - 1));

        private static int LandCell(float coordinate) => (int)MathF.Floor(coordinate / TerrainBuilder.CellLength);

        /// <summary>
        /// The land cells a placed object reaches.
        /// The dat's cylinders, boxes and spheres count in their own size, whatever the scale of the object.
        /// Retail: CPhysicsObj::calc_cross_cells_static, CLandCell::add_all_outside_cells.
        /// </summary>
        public uint[] GetLandCells(uint modelId, Frame frame, float objectScale, int blockX, int blockY)
        {
            var cells = new HashSet<uint>();
            void Add(int cellX, int cellY)
            {
                var x = blockX * TerrainBuilder.BlockSide + cellX;
                var y = blockY * TerrainBuilder.BlockSide + cellY;
                if (x is >= 0 and < LandDrawOrder.MapSide && y is >= 0 and < LandDrawOrder.MapSide)
                    cells.Add(LandDrawOrder.GetCellId(x, y));
            }

            if (modelId >> 24 == 0x02 && DatManager.PortalDat.AllFiles.ContainsKey(modelId))
            {
                var setup = DatManager.PortalDat.ReadFromDat<SetupModel>(modelId);
                if (setup.CylSpheres.Count > 0 && !HasPhysicsBsp(setup))
                {
                    foreach (var cylinder in setup.CylSpheres.Take(MaxCylinders))
                    {
                        var center = Vector3.Transform(cylinder.Origin, frame.Orientation) + frame.Origin;
                        var cellX = LandCell(center.X);
                        var cellY = LandCell(center.Y);
                        for (var dx = -1; dx <= 1; dx++)
                            for (var dy = -1; dy <= 1; dy++)
                                if (ReachesNeighbor(center.X - cellX * TerrainBuilder.CellLength, dx, cylinder.Radius) && ReachesNeighbor(center.Y - cellY * TerrainBuilder.CellLength, dy, cylinder.Radius))
                                    Add(cellX + dx, cellY + dy);
                    }
                    return cells.ToArray();
                }
            }

            (int X, int Y)? min = null;
            (int X, int Y) max = default;
            void Join(float lowX, float lowY, float highX, float highY)
            {
                min = (Math.Min(min.Value.X, LandCell(lowX)), Math.Min(min.Value.Y, LandCell(lowY)));
                max = (Math.Max(max.X, LandCell(highX)), Math.Max(max.Y, LandCell(highY)));
            }

            foreach (var (gfxId, gfxObj, origin, orientation) in GetPlacedParts(modelId, frame, objectScale))
            {
                min ??= max = (LandCell(origin.X), LandCell(origin.Y));

                // retail: CPhysicsPart::Always2D, one that turns to the viewer
                if (GetDegradeBands(gfxId) is { Length: > 0 } bands && bands[0].Mode != 1)
                {
                    var radius = GetPartSphere(gfxObj)?.Radius ?? 0f;
                    Join(origin.X - radius, origin.Y - radius, origin.X + radius, origin.Y + radius);
                    continue;
                }

                var box = GetVertexBox(gfxObj);
                var low = new Vector3(float.PositiveInfinity);
                var high = new Vector3(float.NegativeInfinity);
                for (var corner = 0; corner < 8; corner++)
                {
                    var local = new Vector3((corner & 1) == 0 ? box.Min.X : box.Max.X, (corner & 2) == 0 ? box.Min.Y : box.Max.Y, (corner & 4) == 0 ? box.Min.Z : box.Max.Z);
                    var point = Vector3.Transform(local, orientation) + origin;
                    low = Vector3.Min(low, point);
                    high = Vector3.Max(high, point);
                }
                Join(low.X, low.Y, high.X, high.Y);
            }

            if (min == null)
                return null;

            for (var x = min.Value.X; x <= max.X; x++)
                for (var y = min.Value.Y; y <= max.Y; y++)
                    Add(x, y);
            return cells.ToArray();
        }

        private static bool ReachesNeighbor(float offset, int direction, float radius) =>
            direction == 0 || (direction > 0 ? offset > TerrainBuilder.CellLength - radius : offset < radius);

        /// <summary>
        /// The rooms next to <paramref name="cell"/> that a placed object reaches through their openings, by its parts' spheres.
        /// Retail (CEnvCell::find_transit_cells) also tests the parts' boxes against the walls of the other room.
        /// </summary>
        private uint[] GetRoomCells(IndoorCellData cell, uint modelId, Frame frame, Vector3 blockOrigin)
        {
            var cells = new HashSet<uint>();
            var reached = new List<uint>();
            foreach (var (_, gfxObj, origin, orientation) in GetPlacedParts(modelId, frame, 1f))
            {
                if (GetPartSphere(gfxObj) is not { } sphere)
                    continue;

                PortalVisibility.CollectShadowCells(cell, null, Vector3.Transform(sphere.Origin, orientation) + origin + blockOrigin, sphere.Radius, reached);
                cells.UnionWith(reached);
            }
            return cells.Count > 0 ? cells.ToArray() : null;
        }

        // The parts as they stand in the block, by their first level of detail.
        private IEnumerable<(uint GfxId, GfxObj GfxObj, Vector3 Origin, Quaternion Orientation)> GetPlacedParts(uint modelId, Frame frame, float objectScale)
        {
            foreach (var (gfxId, partOrigin, partOrientation, _) in GetParts(modelId, frame, Vector3.Zero, collectLights: false, lightsTarget: null))
            {
                var firstId = ResolveDegradeLevel0(gfxId);
                if (firstId != 0 && DatManager.PortalDat.AllFiles.ContainsKey(firstId))
                    yield return (gfxId, DatManager.PortalDat.ReadFromDat<GfxObj>(firstId), Vector3.Transform(partOrigin * objectScale, frame.Orientation) + frame.Origin, Quaternion.Concatenate(partOrientation, frame.Orientation));
            }
        }

        private static bool HasPhysicsBsp(SetupModel setup) => setup.Parts.Exists(p => DatManager.PortalDat.ReadFromDat<GfxObj>(p).Flags.HasFlag(GfxObjFlags.HasPhysics));

        private static Sphere GetPartSphere(GfxObj gfxObj) => gfxObj.PhysicsBSP.RootNode?.Sphere ?? gfxObj.DrawingBSP.RootNode?.Sphere;

        private (Vector3 Min, Vector3 Max) GetVertexBox(GfxObj gfxObj)
        {
            if (vertexBoxes.TryGetValue(gfxObj.Id, out var cached))
                return cached;

            var min = Vector3.Zero;
            var max = Vector3.Zero;
            if (gfxObj.VertexArray.Vertices.Count > 0)
            {
                min = new Vector3(float.PositiveInfinity);
                max = new Vector3(float.NegativeInfinity);
                foreach (var vertex in gfxObj.VertexArray.Vertices.Values)
                {
                    min = Vector3.Min(min, vertex.Origin);
                    max = Vector3.Max(max, vertex.Origin);
                }
            }
            return vertexBoxes.GetOrAdd(gfxObj.Id, (min, max));
        }
    }
}
