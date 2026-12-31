using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Silk.NET.OpenGL;

using ACE.DatLoader;

using Mag_ACClient.Assets;
using Mag_ACClient.Physics;

namespace Mag_ACClient.Render
{
    public sealed unsafe partial class GameWindow
    {
        // retail: CellManager::ChangePosition centres the landscape on the player's block, while the rooms drawn follow the camera's cell
        internal void StreamWorldAround(uint cellId, Vector3 worldOrigin, uint playerCellId = 0)
        {
            EnsureWorldInitialized();
            options.CameraCell = cellId;
            var centerCell = playerCellId != 0 ? playerCellId : cellId;
            var blockX = centerCell != 0 ? (int)(centerCell >> 24) : (int)MathF.Floor(worldOrigin.X / TerrainBuilder.BlockLength);
            var blockY = centerCell != 0 ? (int)((centerCell >> 16) & 0xFF) : (int)MathF.Floor(worldOrigin.Y / TerrainBuilder.BlockLength);
            var isIndoor = (cellId & 0xFFFF) >= 0x0100;

            if (isIndoor)
            {
                // a room on its way is asked for again in the next frame
                if (cellId != currentIndoorCell && !DatManager.CellDat.AwaitsLandblock(cellId)
                    || indoorCellWithoutRecords && cellId == currentIndoorCell && DatManager.CellDat.IsWhole(cellId))
                {
                    StreamIndoorCell(cellId);
                    indoorCellWithoutRecords = !DatManager.CellDat.IsWhole(cellId);
                }
            }
            else if (currentIndoorCell != 0)
            {
                var wasIndoorOnly = indoorOnly;
                currentIndoorCell = 0;
                viewerIndoorScene = null;
                indoorOnly = false;
                indoorOnlyEnteredAt = -1.0;
                indoorCellAnimated.Clear();
                indoorCellScripts.Clear();
                indoorAnimated.Clear();
                indoorScripts.Clear();
                objectLayer?.SetViewerIndoorScene(null, null);
                SyncStaticAnimatedObjects();
                if (wasIndoorOnly && objectLayer != null && options.SkyGroup != null && options.SkyObjects)
                    RebuildSkyObjects(options.SkyGroup.Value, options.SkyTime);
            }

            StreamTerrainAndObjects(blockX, blockY, isIndoor);
        }

        private Vector3? StreamIndoorCell(uint cellId)
        {
            var wasIndoorOnly = indoorOnly;
            currentIndoorCell = cellId;

            // Seed the cell cache from any already-built outdoor building in the same landblock so doorway entry reuses CPU+GPU cells.
            var bx = (int)(cellId >> 24);
            var by = (int)(cellId >> 16 & 0xFFu);
            if (blockBuildingScenes.TryGetValue((bx, by), out var bldScene) && bldScene != null)
                foreach (var (cId, cData) in bldScene.Cells)
                    cachedIndoorCells.TryAdd(cId, cData);

            viewerIndoorScene = objectBuilder.BuildIndoorScene(cellId, localToBlock: true, existingCells: cachedIndoorCells);
            indoorOnly = viewerIndoorScene != null && !viewerIndoorScene.RootSeenOutside;
            if (!indoorOnly)
                indoorOnlyEnteredAt = -1.0;
            else if (indoorOnlyEnteredAt < 0.0)
                indoorOnlyEnteredAt = elapsedSeconds;

            if (viewerIndoorScene != null)
            {
                foreach (var (cId, cData) in viewerIndoorScene.Cells)
                    cachedIndoorCells[cId] = cData;

                // Preserve active animateds and script runners for cells that remain in PVS across doorway steps.
                staleIndoorCellScratch.Clear();
                foreach (var existingId in indoorCellAnimated.Keys)
                    if (!viewerIndoorScene.Cells.ContainsKey(existingId))
                        staleIndoorCellScratch.Add(existingId);
                for (var i = 0; i < staleIndoorCellScratch.Count; i++)
                    indoorCellAnimated.Remove(staleIndoorCellScratch[i]);

                staleIndoorCellScratch.Clear();
                foreach (var existingId in indoorCellScripts.Keys)
                    if (!viewerIndoorScene.Cells.ContainsKey(existingId))
                        staleIndoorCellScratch.Add(existingId);
                for (var i = 0; i < staleIndoorCellScratch.Count; i++)
                    indoorCellScripts.Remove(staleIndoorCellScratch[i]);

                foreach (var (cId, cell) in viewerIndoorScene.Cells)
                {
                    if (cell.AnimatedObjects.Count > 0 && !indoorCellAnimated.ContainsKey(cId))
                        indoorCellAnimated[cId] = cell.AnimatedObjects;

                    if (cell.StaticScripts.Count > 0 && !indoorCellScripts.ContainsKey(cId) && !IsCellInResidentBlockBuildings(cId))
                    {
                        var runners = new List<(PhysicsScriptRunner, StaticScriptPlacement)>(cell.StaticScripts.Count);
                        foreach (var placement in cell.StaticScripts)
                            AddStaticScript(runners, placement);
                        if (runners.Count > 0)
                            indoorCellScripts[cId] = runners;
                    }
                }

                TrimCachedIndoorCells();
            }
            else
            {
                indoorCellAnimated.Clear();
                indoorCellScripts.Clear();
            }

            RebuildIndoorLists();
            objectLayer?.SetViewerIndoorScene(viewerIndoorScene, objectBuilder.BuildGfxDraws);
            SyncStaticAnimatedObjects();
            if (wasIndoorOnly && !indoorOnly && objectLayer != null && options.SkyGroup != null && options.SkyObjects)
                RebuildSkyObjects(options.SkyGroup.Value, options.SkyTime);
            if (viewerIndoorScene == null)
                return null;

            return new Vector3(bx * TerrainBuilder.BlockLength, by * TerrainBuilder.BlockLength, 0f) + viewerIndoorScene.RootOrigin;
        }

        /// <summary>
        /// Retail CellManager::ChangePosition: a change of the player's cell chooses the ambient light and collects the static lights of the cells visible from there, those of the buildings near by included when it sees the outside.
        /// </summary>
        private void UpdateVisibleLights()
        {
            var cellId = options.PlayerBody?.CellId ?? CurrentCameraCell;
            if (objectLayer == null || (cellId == lightsCellId && !visibleLightsDirty))
                return;

            lightsCellId = cellId;
            visibleLightsDirty = false;
            visibleCells.Clear();
            visibleLights.Clear();

            var landCell = (int)(cellId & 0xFFFF) - 1;
            var origin = new Vector3((landCell >> 3) * 24f + 12f, (landCell & 7) * 24f + 12f, 0f);
            var seesOutside = true;
            if (DatWorldCollision.IsIndoor(cellId))
            {
                var scene = cellId == currentIndoorCell ? viewerIndoorScene : objectBuilder.BuildIndoorScene(cellId, localToBlock: true, existingCells: cachedIndoorCells);
                if (scene != null)
                {
                    origin = scene.RootOrigin;
                    seesOutside = scene.RootSeenOutside;
                    AddVisibleCells(scene.Cells);
                }
            }
            if (seesOutside)
                foreach (var (key, buildings) in blockBuildingScenes)
                    if (desiredObjectTargets.Contains(key))
                        AddVisibleCells(buildings.Cells);

            objectLayer.PlayerSealedIn = !seesOutside;
            objectLayer.SetStaticLights(visibleCells, visibleLights, new Vector3((cellId >> 24) * TerrainBuilder.BlockLength, (cellId >> 16 & 0xFF) * TerrainBuilder.BlockLength, 0f) + origin);
        }

        private void AddVisibleCells(Dictionary<uint, IndoorCellData> cells)
        {
            foreach (var (cellId, cell) in cells)
                if (visibleCells.Add(cellId))
                    // retail: a light turned off by its object's script is gone the next time the lights are collected
                    visibleLights.AddRange(cell.Lights.Where(light => light.Owner?.EffectiveLightsEnabled != false));
        }

        private bool IsCellInResidentBlockBuildings(uint cellId)
        {
            var bx = (int)(cellId >> 24);
            var by = (int)(cellId >> 16 & 0xFFu);
            return blockBuildingScenes.TryGetValue((bx, by), out var scene) && scene != null && scene.Cells.ContainsKey(cellId);
        }

        // In a sealed room the desired blocks stay those of the last place outdoors, which may not include the room's own.
        private bool RunsBlockScripts((int X, int Y) key) =>
            desiredObjectTargets.Contains(key) || (currentIndoorCell != 0 && key == ((int)(currentIndoorCell >> 24), (int)(currentIndoorCell >> 16 & 0xFFu)));

        private void RebuildIndoorLists()
        {
            indoorAnimated.Clear();
            foreach (var list in indoorCellAnimated.Values)
                indoorAnimated.AddRange(list);

            indoorScripts.Clear();
            foreach (var list in indoorCellScripts.Values)
                indoorScripts.AddRange(list);
        }

        private void AddStaticScript(List<(PhysicsScriptRunner Runner, StaticScriptPlacement Placement)> target, StaticScriptPlacement placement)
        {
            var runner = new PhysicsScriptRunner();
            if (!runner.QueueScript(placement.ScriptId))
                return;

            // Wired before the first step, which already plays the sounds of hooks at time zero.
            WireStaticScriptAudio(runner, placement);
            // Advance one tiny step so initial emitters materialize even on single-frame headless screenshots.
            runner.Update(0.016, placement.Origin, placement.Orientation, placement.Indoor, placement.CellId, ResolveStaticPartPose(placement));
            target.Add((runner, placement));
        }

        private void SyncStaticAnimatedObjects()
        {
            combinedStaticAnimated.Clear();
            combinedStaticAnimSet.Clear();
            foreach (var (key, list) in blockAnimated)
                foreach (var anim in list)
                    if (desiredObjectTargets.Contains(key) && combinedStaticAnimSet.Add(anim))
                    {
                        WireAnimatedAudio(anim);
                        combinedStaticAnimated.Add(anim);
                    }
            foreach (var anim in indoorAnimated)
                if (combinedStaticAnimSet.Add(anim))
                {
                    WireAnimatedAudio(anim);
                    combinedStaticAnimated.Add(anim);
                }

            objectLayer?.SetStaticAnimatedObjects(combinedStaticAnimated);
        }

        private void EvictOutdoorBlocks()
        {
            if (terrainBlocks.Count > 0)
            {
                foreach (var old in terrainBlocks.Values)
                {
                    gl.DeleteVertexArray(old.Vao);
                    gl.DeleteBuffer(old.Vbo);
                }
                terrainBlocks.Clear();
                blocks.Clear();
            }

            if (pendingTerrainBlocks.Count > 0)
            {
                foreach (var pending in pendingTerrainBlocks.Values)
                {
                    gl.DeleteVertexArray(pending.Vao);
                    gl.DeleteBuffer(pending.Vbo);
                }
                pendingTerrainBlocks.Clear();
            }

            if (objectLayer != null)
            {
                objectLayer.CancelPendingBlockUpload();
                if (objectBlocks.Count > 0)
                {
                    foreach (var key in objectBlocks.Keys)
                    {
                        objectLayer.RemoveBlockObjects(key.X, key.Y, deferRebuild: true);
                        objectLayer.RemoveBlockBuildings(key.X, key.Y);
                    }
                    objectLayer.CommitBlockChanges();
                    objectBlocks.Clear();
                    blockBuildingScenes.Clear();
                    visibleLightsDirty = true;
                    blockAnimated.Clear();
                    KeepViewerRoomScripts();
                    blockScripts.Clear();
                    SyncStaticAnimatedObjects();
                }
            }

            streamedBlockX = int.MinValue;
            streamedBlockY = int.MinValue;
            desiredTerrainTargets.Clear();
            desiredObjectTargets.Clear();
        }

        /// <summary>
        /// Hands the running scripts of the rooms in view over from their landblock, the reverse of what <see cref="FinalizeBuiltObjectBlock"/> does when it loads.
        /// </summary>
        private void KeepViewerRoomScripts()
        {
            if (viewerIndoorScene == null)
                return;

            foreach (var list in blockScripts.Values)
                foreach (var script in list)
                    if (script.Placement.Indoor && viewerIndoorScene.Cells.ContainsKey(script.Placement.CellId))
                    {
                        if (!indoorCellScripts.TryGetValue(script.Placement.CellId, out var runners))
                            indoorCellScripts[script.Placement.CellId] = runners = new List<(PhysicsScriptRunner, StaticScriptPlacement)>();
                        runners.Add(script);
                    }
            RebuildIndoorLists();
        }

        private void StreamTerrainAndObjects(int centerX, int centerY, bool isIndoor)
        {
            if (indoorOnly)
            {
                if (worldStreamer == null)
                    EvictOutdoorBlocks();
                else if (indoorOnlyEnteredAt < 0.0)
                    indoorOnlyEnteredAt = elapsedSeconds;
                return;
            }

            indoorOnlyEnteredAt = -1.0;
            var radius = Math.Max(0, options.Radius);
            var objRadius = Math.Max(0, options.ObjectRadius);

            if (worldStreamer != null)
            {
                // Blocks left out below for want of their records are taken up again when records arrive or are given up.
                var records = DatManager.CellDat.RecordChanges;
                if (centerX == streamedBlockX && centerY == streamedBlockY && desiredTerrainTargets.Count > 0 && records == streamedRecords)
                    return;

                streamedRecords = records;
                RebuildBlocksWithRecordsAtLast();

                if (streamedBlockX != int.MinValue && (Math.Abs(centerX - streamedBlockX) > radius + 2 || Math.Abs(centerY - streamedBlockY) > radius + 2))
                    worldStreamer.Reset();

                worldCollision?.EvictOutsideRadius(centerX, centerY, Math.Max(radius + 1, 4));
                streamedBlockX = centerX;
                streamedBlockY = centerY;
                options.BlockX = centerX;
                options.BlockY = centerY;

                desiredTerrainTargets.Clear();
                for (var x = centerX - radius; x <= centerX + radius; x++)
                    for (var y = centerY - radius; y <= centerY + radius; y++)
                        if (x >= 0 && x < 255 && y >= 0 && y < 255)
                        {
                            var (lodDiv, stitch) = options.Lod ? TerrainBuilder.GetLod(x - centerX, y - centerY) : (1, BlockSides.None);
                            desiredTerrainTargets[(x, y)] = (lodDiv, stitch);
                            var matchesLive = terrainBlocks.TryGetValue((x, y), out var existing) && existing.LodDiv == lodDiv && existing.Stitch == stitch;
                            var matchesPending = pendingTerrainBlocks.TryGetValue((x, y), out var pending) && pending.LodDiv == lodDiv && pending.Stitch == stitch;
                            if (!matchesLive && !matchesPending && !DatManager.CellDat.Awaits(DatFileType.LandBlock, (uint)(x << 24 | y << 16 | 0xFFFF)))
                            {
                                var distSq = (x - centerX) * (x - centerX) + (y - centerY) * (y - centerY);
                                var prio = lodDiv == 1 ? distSq : 100 + distSq;
                                worldStreamer.EnqueueTerrain(x, y, lodDiv, stitch, prio);
                                if (!DatManager.CellDat.Contains((uint)(x << 24 | y << 16 | 0xFFFF)))
                                    blocksWithoutRecords.Add((x, y));
                            }
                        }

                RebuildVisibleTerrainBlockList();

                desiredObjectTargets.Clear();
                if (options.Objects && objectLayer != null)
                    for (var x = centerX - objRadius; x <= centerX + objRadius; x++)
                        for (var y = centerY - objRadius; y <= centerY + objRadius; y++)
                            if (x >= 0 && x < 255 && y >= 0 && y < 255)
                            {
                                desiredObjectTargets.Add((x, y));
                                if (!objectBlocks.ContainsKey((x, y)) && objectLayer.PendingBlockUploadKey != (x, y)
                                    && !DatManager.CellDat.AwaitsLandblock((uint)(x << 24 | y << 16 | 0xFFFF)))
                                {
                                    var distSq = (x - centerX) * (x - centerX) + (y - centerY) * (y - centerY);
                                    worldStreamer.EnqueueObjectBlock(x, y, includeBuildings: true, 10 + distSq);
                                    if (!DatManager.CellDat.IsWhole((uint)(x << 24 | y << 16 | 0xFFFF)))
                                        blocksWithoutRecords.Add((x, y));
                                }
                            }
                visibleLightsDirty = true;
                objectLayer?.RefreshDrawnBlocks();
                SyncStaticAnimatedObjects();
                return;
            }

            // Synchronous path used for deterministic headless single-frame screenshots.
            if (centerX != streamedBlockX || centerY != streamedBlockY || terrainBlocks.Count == 0)
            {
                streamedBlockX = centerX;
                streamedBlockY = centerY;
                options.BlockX = centerX;
                options.BlockY = centerY;

                desiredTerrainTargets.Clear();
                for (var x = centerX - radius; x <= centerX + radius; x++)
                    for (var y = centerY - radius; y <= centerY + radius; y++)
                        if (x >= 0 && x < 255 && y >= 0 && y < 255)
                        {
                            var (lodDiv, stitch) = options.Lod ? TerrainBuilder.GetLod(x - centerX, y - centerY) : (1, BlockSides.None);
                            desiredTerrainTargets[(x, y)] = (lodDiv, stitch);
                        }

                staleBlockKeysScratch.Clear();
                foreach (var key in terrainBlocks.Keys)
                    if (!desiredTerrainTargets.ContainsKey(key))
                        staleBlockKeysScratch.Add(key);

                for (var i = 0; i < staleBlockKeysScratch.Count; i++)
                {
                    var key = staleBlockKeysScratch[i];
                    var old = terrainBlocks[key];
                    gl.DeleteVertexArray(old.Vao);
                    gl.DeleteBuffer(old.Vbo);
                    terrainBlocks.Remove(key);
                }

                foreach (var ((x, y), (lodDiv, stitch)) in desiredTerrainTargets)
                {
                    if (terrainBlocks.TryGetValue((x, y), out var existing) && existing.LodDiv == lodDiv && existing.Stitch == stitch)
                        continue;

                    if (existing != null)
                    {
                        gl.DeleteVertexArray(existing.Vao);
                        gl.DeleteBuffer(existing.Vbo);
                    }

                    var built = builder.Build(x, y, lodDiv, stitch);
                    terrainBlocks[(x, y)] = UploadBlock(built, lodDiv, stitch);
                }

                RebuildVisibleTerrainBlockList();
            }

            if (!options.Objects || objectLayer == null)
                return;

            desiredObjectTargets.Clear();
            for (var x = centerX - objRadius; x <= centerX + objRadius; x++)
                for (var y = centerY - objRadius; y <= centerY + objRadius; y++)
                    if (x >= 0 && x < 255 && y >= 0 && y < 255)
                        desiredObjectTargets.Add((x, y));

            staleBlockKeysScratch.Clear();
            foreach (var key in objectBlocks.Keys)
                if (!desiredObjectTargets.Contains(key))
                    staleBlockKeysScratch.Add(key);

            var staticAnimChanged = false;
            var objectChanged = false;
            for (var i = 0; i < staleBlockKeysScratch.Count; i++)
            {
                var key = staleBlockKeysScratch[i];
                objectLayer.RemoveBlockObjects(key.X, key.Y, deferRebuild: true);
                objectLayer.RemoveBlockBuildings(key.X, key.Y);
                objectBlocks.Remove(key);
                blockBuildingScenes.Remove(key);
                if (blockAnimated.Remove(key))
                    staticAnimChanged = true;
                blockScripts.Remove(key);
                objectChanged = true;
            }

            foreach (var (x, y) in desiredObjectTargets)
            {
                if (objectBlocks.ContainsKey((x, y)))
                    continue;

                var payload = objectBuilder.BuildBlockPayload(x, y, includeBuildings: true, localToBlock: true);
                ApplyBuiltObjectBlock(payload, deferRebuild: true, ref staticAnimChanged);
                objectChanged = true;
            }

            if (objectChanged)
                objectLayer.CommitBlockChanges();
            if (staticAnimChanged)
                SyncStaticAnimatedObjects();
        }

        // retail waits for a landblock's records however long they take: a block built after they were given up is built again once they are here
        private void RebuildBlocksWithRecordsAtLast()
        {
            staleBlockKeysScratch.Clear();
            foreach (var key in blocksWithoutRecords)
                if (!pendingTerrainBlocks.ContainsKey(key) && objectLayer?.PendingBlockUploadKey != key
                    && DatManager.CellDat.IsWhole((uint)(key.X << 24 | key.Y << 16 | 0xFFFF)))
                    staleBlockKeysScratch.Add(key);

            if (staleBlockKeysScratch.Count == 0)
                return;

            // a job that found the records missing must not be uploaded after this
            worldStreamer.Reset();

            var objectChanged = false;
            foreach (var key in staleBlockKeysScratch)
            {
                blocksWithoutRecords.Remove(key);
                if (terrainBlocks.Remove(key, out var old))
                {
                    gl.DeleteVertexArray(old.Vao);
                    gl.DeleteBuffer(old.Vbo);
                }

                if (!objectBlocks.Remove(key))
                    continue;

                objectLayer.RemoveBlockObjects(key.X, key.Y, deferRebuild: true);
                objectLayer.RemoveBlockBuildings(key.X, key.Y);
                blockBuildingScenes.Remove(key);
                blockAnimated.Remove(key);
                blockScripts.Remove(key);
                objectChanged = true;
            }

            if (objectChanged)
            {
                objectLayer.CommitBlockChanges();
                SyncStaticAnimatedObjects();
            }
        }

        private void ApplyBuiltObjectBlock(BuiltObjectBlock payload, bool deferRebuild, ref bool staticAnimChanged)
        {
            objectLayer.SetBlockObjects(payload.BlockX, payload.BlockY, payload.Draws, payload.DynamicObjects, payload.BuildingCells, objectBuilder.BuildGfxDraws, deferRebuild);
            objectLayer.SetBlockBuildings(payload.BlockX, payload.BlockY, payload.Buildings, objectBuilder.BuildGfxDraws);
            FinalizeBuiltObjectBlock(payload, ref staticAnimChanged);
        }

        private void FinalizeBuiltObjectBlock(BuiltObjectBlock payload, ref bool staticAnimChanged)
        {
            var key = (payload.BlockX, payload.BlockY);
            var blockAnims = payload.StaticAnimatedObjects;
            var blockStaticScripts = payload.StaticScripts;
            var transferredRunners = (List<(PhysicsScriptRunner, StaticScriptPlacement)>)null;

            if (payload.Buildings != null)
            {
                blockBuildingScenes[key] = payload.Buildings;
                var indoorListsDirty = false;
                foreach (var (cId, cell) in payload.Buildings.Cells)
                {
                    // the newest build of a cell is the one in use, so that its lights follow the objects that are updated
                    cachedIndoorCells[cId] = cell;
                    if (viewerIndoorScene != null && viewerIndoorScene.Cells.ContainsKey(cId))
                        viewerIndoorScene.Cells[cId] = cell;
                    if (indoorCellAnimated.Remove(cId))
                        indoorListsDirty = true;
                    if (cell.AnimatedObjects.Count > 0)
                        (blockAnims ??= new List<AnimatedObject>()).AddRange(cell.AnimatedObjects);

                    if (indoorCellScripts.Remove(cId, out var existingRunners))
                    {
                        (transferredRunners ??= new List<(PhysicsScriptRunner, StaticScriptPlacement)>()).AddRange(existingRunners);
                        indoorListsDirty = true;
                    }
                    else if (cell.StaticScripts.Count > 0)
                        (blockStaticScripts ??= new List<StaticScriptPlacement>()).AddRange(cell.StaticScripts);
                }
                if (indoorListsDirty)
                    RebuildIndoorLists();
                TrimCachedIndoorCells();
            }
            else
                blockBuildingScenes.Remove(key);

            visibleLightsDirty = true;
            objectBlocks[key] = false;

            if (blockAnims != null && blockAnims.Count > 0)
            {
                blockAnimated[key] = blockAnims;
                staticAnimChanged = true;
            }
            else if (blockAnimated.Remove(key))
                staticAnimChanged = true;

            if ((blockStaticScripts != null && blockStaticScripts.Count > 0) || (transferredRunners != null && transferredRunners.Count > 0))
            {
                var runners = transferredRunners ?? new List<(PhysicsScriptRunner, StaticScriptPlacement)>(blockStaticScripts.Count);
                if (blockStaticScripts != null)
                    foreach (var placement in blockStaticScripts)
                        AddStaticScript(runners, placement);
                if (runners.Count > 0)
                    blockScripts[key] = runners;
                else
                    blockScripts.Remove(key);
            }
            else
                blockScripts.Remove(key);
        }

        private void RebuildVisibleTerrainBlockList()
        {
            blocks.Clear();
            foreach (var key in desiredTerrainTargets.Keys)
                if (terrainBlocks.TryGetValue(key, out var block))
                    blocks.Add(block);
        }

        private void DrainStreamingUploads(double budgetMs)
        {
            objectLayer?.BeginFrame();
            fullCache?.BeginFrame();
            coarseCache?.BeginFrame();

            if (worldStreamer == null)
                return;

            var sw = System.Diagnostics.Stopwatch.StartNew();

            if (indoorOnly)
            {
                if (indoorOnlyEnteredAt < 0.0)
                    indoorOnlyEnteredAt = elapsedSeconds;
                else if ((terrainBlocks.Count > 0 || objectBlocks.Count > 0) && elapsedSeconds - indoorOnlyEnteredAt >= IndoorOutdoorEvictDelaySeconds)
                    EvictOutdoorBlocks();

                while (worldStreamer.TryDequeueSurface(out var discarded))
                    discarded.ReturnToPool();

                if (inPortalSpace && objectLayer != null)
                {
                    var remaining = Math.Max(0.5, budgetMs - sw.Elapsed.TotalMilliseconds);
                    var viewerWorld = options.PlayerBody != null ? options.PlayerBody.WorldOrigin : position;
                    objectLayer.PrewarmAnimatedObjects(remaining, streamedBlockX, streamedBlockY, viewerWorld, indoorOnly: true);
                }
                return;
            }

            if (inPortalSpace)
                EnqueueMissingPortalSurfaces();

            // Pin active desired full-detail ring surfaces first so LRU eviction reclaims downgraded Ring-2 blocks behind the player instead of evicting live Ring-1 blocks.
            if (fullCache != null && terrainBlocks.Count > 0)
                foreach (var (key, target) in desiredTerrainTargets)
                    if (target.LodDiv == 1 && terrainBlocks.TryGetValue(key, out var live) && !live.Coarse)
                        fullCache.TouchOrCollectMissing(live.Surfaces, null);

            var terrainChanged = false;
            var objectChanged = false;
            var staticAnimChanged = false;
            var surfaceUploaded = false;

            while (sw.Elapsed.TotalMilliseconds < budgetMs && worldStreamer.TryDequeueTerrain(out var done))
            {
                var key = (done.Block.BlockX, done.Block.BlockY);
                if (!desiredTerrainTargets.TryGetValue(key, out var target) || target.LodDiv != done.LodDiv || target.Stitch != done.Stitch)
                    continue;

                var uploaded = UploadBlock(done.Block, done.LodDiv, done.Stitch);
                var cache = uploaded.Coarse ? coarseCache : fullCache;
                var allResident = true;
                if (cache != null)
                {
                    missingSurfacesScratch.Clear();
                    allResident = cache.TouchOrCollectMissing(uploaded.Surfaces, missingSurfacesScratch);
                    if (!allResident)
                    {
                        var distSq = (uploaded.BlockX - streamedBlockX) * (uploaded.BlockX - streamedBlockX)
                            + (uploaded.BlockY - streamedBlockY) * (uploaded.BlockY - streamedBlockY);
                        var priority = uploaded.Coarse ? 150 + distSq : distSq;
                        for (var i = 0; i < missingSurfacesScratch.Count; i++)
                            worldStreamer.EnqueueSurface(uploaded.Coarse, missingSurfacesScratch[i], cache.Size, priority);
                    }
                }

                // Keep any already-rendered block visible until all replacement surfaces are resident so LOD transitions never open holes in the ground.
                if (!allResident && terrainBlocks.ContainsKey(key))
                {
                    if (pendingTerrainBlocks.TryGetValue(key, out var prevPending))
                    {
                        gl.DeleteVertexArray(prevPending.Vao);
                        gl.DeleteBuffer(prevPending.Vbo);
                    }
                    pendingTerrainBlocks[key] = uploaded;
                    continue;
                }

                if (pendingTerrainBlocks.Remove(key, out var supersededPending))
                {
                    gl.DeleteVertexArray(supersededPending.Vao);
                    gl.DeleteBuffer(supersededPending.Vbo);
                }
                if (terrainBlocks.TryGetValue(key, out var old))
                {
                    gl.DeleteVertexArray(old.Vao);
                    gl.DeleteBuffer(old.Vbo);
                }
                terrainBlocks[key] = uploaded;
                terrainChanged = true;
            }

            if (fullCache != null || coarseCache != null)
            {
                gl.ActiveTexture(TextureUnit.Texture0);
                // Reserve part of the frame budget for object/building uploads while uploading up to 4 full surfaces per frame so Ring-1 upgrades complete swiftly at the border.
                var hasObjWork = worldStreamer.HasCompletedObjects || (objectLayer != null && objectLayer.HasPendingBlockUpload);
                var surfaceBudgetMs = hasObjWork ? budgetMs * 0.65 : budgetMs;
                var fullSurfacesThisFrame = 0;
                while (sw.Elapsed.TotalMilliseconds < surfaceBudgetMs && worldStreamer.TryDequeueSurface(out var prepared))
                {
                    var cache = prepared.Coarse ? coarseCache : fullCache;
                    if (cache == null)
                    {
                        prepared.ReturnToPool();
                        continue;
                    }

                    if (cache.UploadPrepared(prepared))
                    {
                        surfaceUploaded = true;
                        if (!prepared.Coarse)
                            fullSurfacesThisFrame++;
                    }
                    else if (!prepared.Coarse && inPortalSpace)
                        prewarmStalled = true;

                    if (!inPortalSpace && fullSurfacesThisFrame >= 4)
                        break;
                }

                if (surfaceUploaded)
                {
                    fullCache?.Flush();
                    coarseCache?.Flush();
                }
            }

            if (pendingTerrainBlocks.Count > 0)
            {
                readyPendingKeysScratch.Clear();
                foreach (var (key, pending) in pendingTerrainBlocks)
                {
                    if (!desiredTerrainTargets.TryGetValue(key, out var target) || target.LodDiv != pending.LodDiv || target.Stitch != pending.Stitch)
                    {
                        readyPendingKeysScratch.Add(key);
                        continue;
                    }

                    var cache = pending.Coarse ? coarseCache : fullCache;
                    missingSurfacesScratch.Clear();
                    if (cache == null || cache.TouchOrCollectMissing(pending.Surfaces, missingSurfacesScratch))
                    {
                        if (terrainBlocks.TryGetValue(key, out var old))
                        {
                            gl.DeleteVertexArray(old.Vao);
                            gl.DeleteBuffer(old.Vbo);
                        }
                        terrainBlocks[key] = pending;
                        readyPendingKeysScratch.Add(key);
                        terrainChanged = true;
                    }
                    else
                    {
                        var distSq = (pending.BlockX - streamedBlockX) * (pending.BlockX - streamedBlockX)
                            + (pending.BlockY - streamedBlockY) * (pending.BlockY - streamedBlockY);
                        var priority = pending.Coarse ? 150 + distSq : distSq;
                        for (var i = 0; i < missingSurfacesScratch.Count; i++)
                            worldStreamer.EnqueueSurface(pending.Coarse, missingSurfacesScratch[i], cache.Size, priority);
                    }
                }

                for (var i = 0; i < readyPendingKeysScratch.Count; i++)
                {
                    var key = readyPendingKeysScratch[i];
                    var removed = pendingTerrainBlocks[key];
                    pendingTerrainBlocks.Remove(key);
                    if (!terrainBlocks.TryGetValue(key, out var active) || !ReferenceEquals(active, removed))
                    {
                        gl.DeleteVertexArray(removed.Vao);
                        gl.DeleteBuffer(removed.Vbo);
                    }
                }
            }

            if (options.Objects && objectLayer != null)
            {
                // Always allow at least a small step when object work is queued so surface uploads never starve block completion, while sharing the total frame budget.
                var objDeadlineMs = Math.Max(budgetMs, sw.Elapsed.TotalMilliseconds + (inPortalSpace ? 2.5 : 1.0));
                while (sw.Elapsed.TotalMilliseconds < objDeadlineMs)
                {
                    if (!objectLayer.HasPendingBlockUpload)
                    {
                        BuiltObjectBlock nextPayload = null;
                        while (worldStreamer.TryDequeueObjectBlock(out var candidate))
                        {
                            if (desiredObjectTargets.Contains((candidate.BlockX, candidate.BlockY)))
                            {
                                nextPayload = candidate;
                                break;
                            }
                        }
                        if (nextPayload == null)
                            break;

                        objectLayer.BeginBlockUpload(nextPayload, objectBuilder.BuildGfxDraws);
                    }
                    else if (objectLayer.PendingBlockUploadKey is (int, int) pendingKey && !desiredObjectTargets.Contains(pendingKey))
                    {
                        objectLayer.CancelPendingBlockUpload();
                        continue;
                    }

                    if (objectLayer.StepBlockUpload(sw, objDeadlineMs, out var completedPayload))
                    {
                        FinalizeBuiltObjectBlock(completedPayload, ref staticAnimChanged);
                        objectChanged = true;
                    }
                    else
                        break;
                }
            }

            // Evict blocks outside the +1 hysteresis ring only after draining new uploads so moving across a landblock boundary never leaves a gap.
            if (streamedBlockX != int.MinValue)
            {
                var terrainKeepRadius = Math.Max(0, options.Radius) + HysteresisRing;
                staleBlockKeysScratch.Clear();
                foreach (var key in terrainBlocks.Keys)
                    if (Math.Max(Math.Abs(key.X - streamedBlockX), Math.Abs(key.Y - streamedBlockY)) > terrainKeepRadius)
                        staleBlockKeysScratch.Add(key);

                for (var i = 0; i < staleBlockKeysScratch.Count; i++)
                {
                    var key = staleBlockKeysScratch[i];
                    var old = terrainBlocks[key];
                    gl.DeleteVertexArray(old.Vao);
                    gl.DeleteBuffer(old.Vbo);
                    terrainBlocks.Remove(key);
                    terrainChanged = true;
                }

                if (objectLayer != null && objectBlocks.Count > 0)
                {
                    var objKeepRadius = Math.Max(0, options.ObjectRadius) + HysteresisRing;
                    staleBlockKeysScratch.Clear();
                    foreach (var key in objectBlocks.Keys)
                        if (Math.Max(Math.Abs(key.X - streamedBlockX), Math.Abs(key.Y - streamedBlockY)) > objKeepRadius)
                            staleBlockKeysScratch.Add(key);

                    for (var i = 0; i < staleBlockKeysScratch.Count; i++)
                    {
                        var key = staleBlockKeysScratch[i];
                        objectLayer.RemoveBlockObjects(key.X, key.Y, deferRebuild: true);
                        objectLayer.RemoveBlockBuildings(key.X, key.Y);
                        objectBlocks.Remove(key);
                        blockBuildingScenes.Remove(key);
                        if (blockAnimated.Remove(key))
                            staticAnimChanged = true;
                        blockScripts.Remove(key);
                        objectChanged = true;
                    }
                }
            }

            if (terrainChanged)
                RebuildVisibleTerrainBlockList();
            if (objectChanged)
            {
                objectLayer?.CommitBlockChanges();
                objectBuilder?.TrimCaches();
                ACE.DatLoader.DatManager.CellDat?.TrimFileCache(2048);
            }
            if (staticAnimChanged)
                SyncStaticAnimatedObjects();

            if (objectLayer != null && sw.Elapsed.TotalMilliseconds < budgetMs)
            {
                var remaining = budgetMs - sw.Elapsed.TotalMilliseconds;
                if (remaining > 0.25)
                {
                    var viewerWorld = options.PlayerBody != null ? options.PlayerBody.WorldOrigin : position;
                    objectLayer.PrewarmAnimatedObjects(remaining, streamedBlockX, streamedBlockY, viewerWorld, indoorOnly: false);
                }
            }
            else if (inPortalSpace && objectLayer != null && !surfaceUploaded && !objectChanged && !objectLayer.HasPendingBlockUpload)
            {
                var viewerWorld = options.PlayerBody != null ? options.PlayerBody.WorldOrigin : position;
                objectLayer.PrewarmAnimatedObjects(2.0, streamedBlockX, streamedBlockY, viewerWorld, indoorOnly: false);
            }
        }

        private void EnqueueMissingPortalSurfaces()
        {
            if (fullCache == null || coarseCache == null || blocks.Count == 0)
                return;

            var prewarmOrigin = followCamera != null && followCamera.ViewerCellId != 0
                ? RenderOrigin.FromCell(followCamera.ViewerCellId, followCamera.LocalPosition)
                : RenderOrigin.FromWorld(position);
            PopulateSortedBlocks(prewarmOrigin);

            for (var i = 0; i < sortedBlocks.Count; i++)
            {
                var block = sortedBlocks[i];
                var cache = block.Coarse ? coarseCache : fullCache;
                missingSurfacesScratch.Clear();
                if (!cache.TouchOrCollectMissing(block.Surfaces, missingSurfacesScratch))
                {
                    var priority = (block.Coarse ? 200 : 20) + i;
                    for (var j = 0; j < missingSurfacesScratch.Count; j++)
                        worldStreamer.EnqueueSurface(block.Coarse, missingSurfacesScratch[j], cache.Size, priority);
                }
            }
        }

        private const int MergesPerFrame = 8;
        private const int PortalPrewarmMergesPerFrame = 16;

        private void PopulateSortedBlocks(RenderOrigin origin)
        {
            sortedBlocks.Clear();
            sortedBlocks.AddRange(blocks);
            blockDistanceComparer.Origin = origin;
            sortedBlocks.Sort(blockDistanceComparer);
        }

        private static float BlockDistanceSq(DrawBlock block, RenderOrigin origin)
        {
            var offset = origin.BlockOffset(block.BlockX, block.BlockY);
            var min = block.Min + offset;
            var max = block.Max + offset;
            var cx = Math.Clamp(0f, min.X, max.X);
            var cy = Math.Clamp(0f, min.Y, max.Y);
            var cz = Math.Clamp(0f, min.Z, max.Z);
            return cx * cx + cy * cy + cz * cz;
        }

        private void PrewarmTerrain(int maxMerges)
        {
            if (indoorOnly || fullCache == null || coarseCache == null || blocks.Count == 0)
                return;

            gl.ActiveTexture(TextureUnit.Texture0);
            var prewarmOrigin = followCamera != null && followCamera.ViewerCellId != 0
                ? RenderOrigin.FromCell(followCamera.ViewerCellId, followCamera.LocalPosition)
                : RenderOrigin.FromWorld(position);
            PopulateSortedBlocks(prewarmOrigin);
            var budget = maxMerges;
            var hitSlotLimit = false;
            foreach (var block in sortedBlocks)
            {
                if (budget <= 0)
                    break;
                if (block.Coarse)
                    continue;
                var before = budget;
                if (!fullCache.Ensure(block.Surfaces, ref budget) && budget > 0)
                {
                    hitSlotLimit = true;
                    break;
                }
                if (budget == before && !fullCache.IsResident(block.Surfaces))
                {
                    hitSlotLimit = true;
                    break;
                }
            }
            if (hitSlotLimit)
                prewarmStalled = true;

            foreach (var block in sortedBlocks)
            {
                if (budget <= 0)
                    break;
                if (!block.Coarse)
                    continue;
                coarseCache.Ensure(block.Surfaces, ref budget);
            }

            fullCache.Flush();
            coarseCache.Flush();
        }

        private void TrimCachedIndoorCells()
        {
            if (cachedIndoorCells.Count <= MaxCachedIndoorCells)
                return;

            staleIndoorCellScratch.Clear();
            foreach (var cachedId in cachedIndoorCells.Keys)
                if ((viewerIndoorScene == null || !viewerIndoorScene.Cells.ContainsKey(cachedId)) && !IsCellInResidentBlockBuildings(cachedId))
                    staleIndoorCellScratch.Add(cachedId);
            var excess = cachedIndoorCells.Count - MaxCachedIndoorCells;
            for (var i = 0; i < staleIndoorCellScratch.Count && i < excess; i++)
                cachedIndoorCells.Remove(staleIndoorCellScratch[i]);
        }
    }
}
