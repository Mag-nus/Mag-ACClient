using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;

namespace Mag_ACClient.Assets
{
    public sealed partial class ObjectBuilder
    {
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
    }
}
