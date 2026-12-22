using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;

using Mag_ACClient.Assets;

namespace Mag_ACClient.Render
{
    public sealed unsafe partial class ObjectLayer
    {
        private sealed class PendingBlockUpload
        {
            public BuiltObjectBlock Payload;
            public Func<uint, List<ObjectDraw>> BuildGfx;
            public readonly BlockBucket Bucket = new BlockBucket();
            public Vector3 Min = new Vector3(float.MaxValue);
            public Vector3 Max = new Vector3(float.MinValue);
            public bool HasVerts;
            public int Stage;
            public int DrawIndex;
            public int DynIndex;
            public int DynBandIndex;
            public UploadedBlockBuildings Buildings;
            public List<(uint CellId, IndoorCellData Cell)> CellEntries;
            public int CellIndex;
            public UploadedIndoorCell InProgressCell;
            public int CellDrawIndex;
        }

        private PendingBlockUpload pendingBlockUpload;

        public bool HasPendingBlockUpload => pendingBlockUpload != null;
        public (int X, int Y)? PendingBlockUploadKey => pendingBlockUpload != null ? (pendingBlockUpload.Payload.BlockX, pendingBlockUpload.Payload.BlockY) : null;

        /// <summary>
        /// Starts an incremental, time-budgeted GPU upload for one landblock's static objects and building interiors.
        /// </summary>
        public void BeginBlockUpload(BuiltObjectBlock payload, Func<uint, List<ObjectDraw>> buildGfx)
        {
            CancelPendingBlockUpload();
            if (payload == null)
                return;

            var pending = new PendingBlockUpload
            {
                Payload = payload,
                BuildGfx = buildGfx
            };
            if (payload.Buildings != null && payload.Buildings.Portals.Count > 0 && payload.Buildings.Cells.Count > 0)
            {
                pending.Buildings = new UploadedBlockBuildings { Scene = payload.Buildings };
                pending.CellEntries = new List<(uint, IndoorCellData)>(payload.Buildings.Cells.Count);
                foreach (var (cellId, cell) in payload.Buildings.Cells)
                    pending.CellEntries.Add((cellId, cell));
            }
            pendingBlockUpload = pending;
        }

        /// <summary>
        /// Cancels any in-progress incremental block upload and frees its partially uploaded GPU buffers.
        /// </summary>
        public void CancelPendingBlockUpload()
        {
            var pending = pendingBlockUpload;
            if (pending == null)
                return;

            pendingBlockUpload = null;
            DeleteDraws(pending.Bucket.Draws);
            if (pending.InProgressCell != null)
                DeleteDraws(pending.InProgressCell.Draws);
            if (pending.Buildings != null)
                DeleteBlockBuildings(pending.Buildings);
        }

        /// <summary>
        /// Advances the active incremental block upload within <paramref name="budgetMs"/>, publishing the block atomically when complete.
        /// </summary>
        public bool StepBlockUpload(Stopwatch sw, double budgetMs, out BuiltObjectBlock completed)
        {
            completed = null;
            var pending = pendingBlockUpload;
            if (pending == null)
                return false;

            var payload = pending.Payload;

            // Stage 0: static outdoor draws.
            if (pending.Stage == 0)
            {
                var drawsList = payload.Draws;
                if (drawsList != null)
                {
                    while (pending.DrawIndex < drawsList.Count)
                    {
                        var d = drawsList[pending.DrawIndex++];
                        var created = CreateDraw(d, null);
                        if (created != null)
                        {
                            pending.Bucket.Draws.Add(created);
                            (created.BaseDepthWrite ? pending.Bucket.OpaqueDraws : pending.Bucket.TranslucentDraws).Add(created);
                            if (created.IsClipMap)
                                pending.Bucket.TranslucentDraws.Add(created);
                            for (var i = 0; i < d.Vertices.Length; i += ObjectDraw.FloatsPerVertex)
                            {
                                var v = new Vector3(d.Vertices[i], d.Vertices[i + 1], d.Vertices[i + 2]);
                                pending.Min = Vector3.Min(pending.Min, v);
                                pending.Max = Vector3.Max(pending.Max, v);
                                pending.HasVerts = true;
                            }
                        }

                        if (sw.Elapsed.TotalMilliseconds >= budgetMs)
                            return false;
                    }
                }

                if (pending.HasVerts)
                {
                    pending.Bucket.Min = pending.Min;
                    pending.Bucket.Max = pending.Max;
                }
                pending.Bucket.OpaqueDraws.Sort(OpaqueDrawStateComparer);
                if (payload.Lights != null)
                    pending.Bucket.Lights.AddRange(payload.Lights);
                pending.Stage = 1;
            }

            // Stage 1: dynamic objects and shared GfxObj meshes.
            if (pending.Stage == 1)
            {
                var dynList = payload.DynamicObjects;
                if (dynList != null)
                {
                    while (pending.DynIndex < dynList.Count)
                    {
                        var obj = dynList[pending.DynIndex];
                        if (pending.DynBandIndex == 0)
                            pending.Bucket.DynamicObjects.Add(obj);

                        while (pending.DynBandIndex < obj.Bands.Length)
                        {
                            var gfxId = obj.Bands[pending.DynBandIndex++].GfxId;
                            if (gfxId != 0 && !sharedGfxDraws.ContainsKey(gfxId))
                            {
                                RegisterSharedGfxBand(gfxId, pending.BuildGfx);
                                if (sw.Elapsed.TotalMilliseconds >= budgetMs)
                                    return false;
                            }
                        }

                        pending.DynIndex++;
                        pending.DynBandIndex = 0;
                    }
                }
                pending.Stage = 2;
            }

            // Stage 2: outdoor building interior cells (reusing already-resident GPU cells instantly).
            if (pending.Stage == 2)
            {
                if (pending.CellEntries != null)
                {
                    while (pending.CellIndex < pending.CellEntries.Count)
                    {
                        var (cellId, cellData) = pending.CellEntries[pending.CellIndex];
                        if (pending.InProgressCell == null && indoorCellCache.TryGetValue(cellId, out var cached))
                        {
                            cached.RefCount++;
                            pending.Buildings.Cells[cellId] = cached;
                            pending.CellIndex++;
                            continue;
                        }

                        var uploadedCell = pending.InProgressCell ??= new UploadedIndoorCell { RefCount = 1 };
                        while (pending.CellDrawIndex < cellData.Draws.Count)
                        {
                            var created = CreateDraw(cellData.Draws[pending.CellDrawIndex++], null);
                            if (created != null)
                            {
                                uploadedCell.Draws.Add(created);
                                (created.BaseDepthWrite ? uploadedCell.OpaqueDraws : uploadedCell.TranslucentDraws).Add(created);
                                if (created.IsClipMap)
                                    uploadedCell.TranslucentDraws.Add(created);
                            }

                            if (sw.Elapsed.TotalMilliseconds >= budgetMs)
                                return false;
                        }

                        uploadedCell.OpaqueDraws.Sort(OpaqueDrawStateComparer);
                        foreach (var dynObj in cellData.DynamicObjects)
                        {
                            uploadedCell.DynamicObjects.Add(dynObj);
                            RegisterSharedGfx(dynObj, pending.BuildGfx);
                        }
                        uploadedCell.Lights.AddRange(cellData.Lights);
                        indoorCellCache[cellId] = uploadedCell;
                        pending.Buildings.Cells[cellId] = uploadedCell;
                        pending.InProgressCell = null;
                        pending.CellDrawIndex = 0;
                        pending.CellIndex++;

                        if (sw.Elapsed.TotalMilliseconds >= budgetMs)
                            return false;
                    }
                }
                pending.Stage = 3;
            }

            // Stage 3: doorway portals and atomic commit into active scene dictionaries.
            for (var i = 0; i < pending.Bucket.DynamicObjects.Count; i++)
                RegisterSharedGfx(pending.Bucket.DynamicObjects[i], pending.BuildGfx);
            var key = (payload.BlockX, payload.BlockY);
            if (blockBuckets.Remove(key, out var oldBucket))
                DeleteDraws(oldBucket.Draws);
            blockBuckets[key] = pending.Bucket;
            blockListsDirty = true;

            uploadedBlockBuildings.Remove(key, out var oldBuildings);
            if (pending.Buildings != null)
            {
                BuildOutdoorBuildingPortals(pending.Buildings);
                if (oldBuildings != null)
                    DeleteBlockBuildings(oldBuildings);

                if (pending.Buildings.Portals.Count > 0)
                    uploadedBlockBuildings[key] = pending.Buildings;
                else
                    DeleteBlockBuildings(pending.Buildings);
                RebuildOutdoorBuildingCellIds();
            }
            else if (oldBuildings != null)
            {
                DeleteBlockBuildings(oldBuildings);
                RebuildOutdoorBuildingCellIds();
            }

            pendingBlockUpload = null;
            completed = payload;
            return true;
        }

        private void BuildOutdoorBuildingPortals(UploadedBlockBuildings uploaded)
        {
            var scene = uploaded.Scene;
            var buildingQueue = new Queue<uint>();
            foreach (var portal in scene.Portals)
            {
                if (!uploaded.BuildingCells.TryGetValue(portal.BuildingIndex, out var cellSet))
                {
                    cellSet = new HashSet<uint>();
                    uploaded.BuildingCells[portal.BuildingIndex] = cellSet;
                }
                if (uploaded.Cells.ContainsKey(portal.OtherCellId) && cellSet.Add(portal.OtherCellId))
                    buildingQueue.Enqueue(portal.OtherCellId);
                if (portal.StabCells != null)
                    foreach (var stabId in portal.StabCells)
                        if (uploaded.Cells.ContainsKey(stabId) && cellSet.Add(stabId))
                            buildingQueue.Enqueue(stabId);

                while (buildingQueue.Count > 0)
                {
                    var cid = buildingQueue.Dequeue();
                    if (!scene.Cells.TryGetValue(cid, out var cellData))
                        continue;

                    foreach (var cp in cellData.Portals)
                    {
                        if (cp.IsOutdoorExit)
                            continue;

                        var nextId = scene.BlockPrefix | cp.OtherCellIndex;
                        if (uploaded.Cells.ContainsKey(nextId) && cellSet.Add(nextId))
                            buildingQueue.Enqueue(nextId);
                    }
                }

                if (portal.WorldVertices == null || portal.WorldVertices.Length < 3)
                    continue;

                var mesh = UploadPortalPolygon(portal.WorldVertices);
                if (mesh.Count > 0)
                {
                    uploaded.Portals.Add((portal, mesh.Vao, mesh.Vbo, mesh.Count));
                    for (var vi = 0; vi < portal.WorldVertices.Length; vi++)
                    {
                        var v = portal.WorldVertices[vi];
                        uploaded.Min = Vector3.Min(uploaded.Min, v);
                        uploaded.Max = Vector3.Max(uploaded.Max, v);
                    }
                }
            }
        }
        public void SetPointLights(IEnumerable<PointLight> lights)
        {
            staticPointLights.Clear();
            staticPointLights.AddRange(lights);
            RebuildBlockLists();
        }

        /// <summary>
        /// Uploads and replaces all static draws, dynamic billboard/degrade objects, and point lights belonging to one landblock.
        /// </summary>
        public void SetBlockObjects(int blockX, int blockY, IEnumerable<ObjectDraw> objectDraws, IEnumerable<DynamicObject> dynObjs, IEnumerable<PointLight> lights, Func<uint, List<ObjectDraw>> buildGfx, bool deferRebuild = false)
        {
            if (blockBuckets.Remove((blockX, blockY), out var oldBucket))
                DeleteDraws(oldBucket.Draws);

            var bucket = new BlockBucket();
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            var hasVerts = false;
            if (objectDraws != null)
                foreach (var d in objectDraws)
                {
                    var created = CreateDraw(d, null);
                    if (created != null)
                    {
                        bucket.Draws.Add(created);
                        (created.BaseDepthWrite ? bucket.OpaqueDraws : bucket.TranslucentDraws).Add(created);
                        if (created.IsClipMap)
                            bucket.TranslucentDraws.Add(created);
                        for (var i = 0; i < d.Vertices.Length; i += ObjectDraw.FloatsPerVertex)
                        {
                            var v = new Vector3(d.Vertices[i], d.Vertices[i + 1], d.Vertices[i + 2]);
                            min = Vector3.Min(min, v);
                            max = Vector3.Max(max, v);
                            hasVerts = true;
                        }
                    }
                }

            if (hasVerts)
            {
                bucket.Min = min;
                bucket.Max = max;
            }
            bucket.OpaqueDraws.Sort(OpaqueDrawStateComparer);

            if (dynObjs != null)
                foreach (var obj in dynObjs)
                {
                    bucket.DynamicObjects.Add(obj);
                    RegisterSharedGfx(obj, buildGfx);
                }

            if (lights != null)
                bucket.Lights.AddRange(lights);

            blockBuckets[(blockX, blockY)] = bucket;
            if (deferRebuild)
                blockListsDirty = true;
            else
                RebuildBlockLists();
        }

        /// <summary>
        /// Frees all GPU buffers and lights owned by a streamed-out landblock.
        /// </summary>
        public bool RemoveBlockObjects(int blockX, int blockY, bool deferRebuild = false)
        {
            if (!blockBuckets.Remove((blockX, blockY), out var bucket))
                return false;

            DeleteDraws(bucket.Draws);
            if (deferRebuild)
                blockListsDirty = true;
            else
                RebuildBlockLists();
            return true;
        }

        public void CommitBlockChanges()
        {
            if (blockListsDirty)
                RebuildBlockLists();
            PruneUnusedSharedGfx();
        }

        /// <summary>
        /// Uploads and replaces the portal-clipped building interiors belonging to one outdoor landblock, sharing GPU cells with the viewer indoor scene.
        /// </summary>
        public void SetBlockBuildings(int blockX, int blockY, BlockBuildingScene scene, Func<uint, List<ObjectDraw>> buildGfx)
        {
            uploadedBlockBuildings.Remove((blockX, blockY), out var old);
            if (scene == null || scene.Portals.Count == 0 || scene.Cells.Count == 0)
            {
                if (old != null)
                {
                    DeleteBlockBuildings(old);
                    RebuildOutdoorBuildingCellIds();
                }
                return;
            }

            var uploaded = new UploadedBlockBuildings { Scene = scene };
            foreach (var (cellId, cell) in scene.Cells)
            {
                uploaded.Cells[cellId] = AcquireIndoorCell(cellId, cell, buildGfx, uploadOutdoorPortals: false);
                outdoorBuildingCellIds.Add(cellId);
            }

            BuildOutdoorBuildingPortals(uploaded);

            if (old != null)
                DeleteBlockBuildings(old);

            if (uploaded.Portals.Count == 0)
            {
                DeleteBlockBuildings(uploaded);
                RebuildOutdoorBuildingCellIds();
                return;
            }

            uploadedBlockBuildings[(blockX, blockY)] = uploaded;
            RebuildOutdoorBuildingCellIds();
        }

        /// <summary>
        /// Frees all GPU buffers belonging to a landblock's outdoor building interiors.
        /// </summary>
        public void RemoveBlockBuildings(int blockX, int blockY)
        {
            if (!uploadedBlockBuildings.Remove((blockX, blockY), out var old))
                return;

            DeleteBlockBuildings(old);
            RebuildOutdoorBuildingCellIds();
        }

        /// <summary>
        /// True when <paramref name="cellId"/> belongs to a resident outdoor building interior rendered through doorway portals.
        /// </summary>
        public bool ContainsOutdoorBuildingCell(uint cellId) => cellId != 0 && outdoorBuildingCellIds.Contains(cellId);

        private void DeleteBlockBuildings(UploadedBlockBuildings uploaded)
        {
            foreach (var cellId in uploaded.Cells.Keys)
                ReleaseIndoorCell(cellId);
            foreach (var (_, vao, vbo, _) in uploaded.Portals)
            {
                gl.DeleteVertexArray(vao);
                gl.DeleteBuffer(vbo);
            }
        }

        private void RebuildOutdoorBuildingCellIds()
        {
            outdoorBuildingCellIds.Clear();
            foreach (var block in uploadedBlockBuildings.Values)
                foreach (var cellId in block.Cells.Keys)
                    outdoorBuildingCellIds.Add(cellId);
        }

        /// <summary>
        /// Diff-updates the viewer's resident indoor scene so cells shared across doorway steps or already resident in outdoor buildings are reused without GPU teardown.
        /// </summary>
        public void SetViewerIndoorScene(IndoorScene scene, Func<uint, List<ObjectDraw>> buildGfx)
        {
            if (scene == null)
            {
                activeViewerIndoorScene = null;
                ClearUploadedIndoorCells();
                RebuildBlockLists();
                return;
            }

            activeViewerIndoorScene = scene;
            viewerIndoorBlockX = (int)(scene.BlockPrefix >> 24);
            viewerIndoorBlockY = (int)(scene.BlockPrefix >> 16 & 0xFFu);

            // Acquire new cells first so shared cells and textures stay live with RefCount > 0 across room transitions.
            var nextCells = new Dictionary<uint, UploadedIndoorCell>(scene.Cells.Count);
            foreach (var (cellId, cell) in scene.Cells)
            {
                if (uploadedIndoorCells.TryGetValue(cellId, out var existing))
                {
                    EnsureIndoorCellPortalMeshes(existing, cell);
                    nextCells[cellId] = existing;
                }
                else
                    nextCells[cellId] = AcquireIndoorCell(cellId, cell, buildGfx, uploadOutdoorPortals: true);
            }

            foreach (var cellId in uploadedIndoorCells.Keys)
                if (!nextCells.ContainsKey(cellId))
                    ReleaseIndoorCell(cellId);

            uploadedIndoorCells.Clear();
            foreach (var (cellId, cellGpu) in nextCells)
                uploadedIndoorCells[cellId] = cellGpu;

            RebuildBlockLists();
        }

        private UploadedIndoorCell AcquireIndoorCell(uint cellId, IndoorCellData cell, Func<uint, List<ObjectDraw>> buildGfx, bool uploadOutdoorPortals)
        {
            if (indoorCellCache.TryGetValue(cellId, out var cached))
            {
                cached.RefCount++;
                if (uploadOutdoorPortals)
                    EnsureIndoorCellPortalMeshes(cached, cell);
                return cached;
            }

            var uploaded = new UploadedIndoorCell { RefCount = 1 };
            foreach (var d in cell.Draws)
            {
                var created = CreateDraw(d, null);
                if (created != null)
                {
                    uploaded.Draws.Add(created);
                    (created.BaseDepthWrite ? uploaded.OpaqueDraws : uploaded.TranslucentDraws).Add(created);
                    if (created.IsClipMap)
                        uploaded.TranslucentDraws.Add(created);
                }
            }
            uploaded.OpaqueDraws.Sort(OpaqueDrawStateComparer);

            foreach (var obj in cell.DynamicObjects)
            {
                uploaded.DynamicObjects.Add(obj);
                RegisterSharedGfx(obj, buildGfx);
            }

            uploaded.Lights.AddRange(cell.Lights);
            if (uploadOutdoorPortals)
                EnsureIndoorCellPortalMeshes(uploaded, cell);

            indoorCellCache[cellId] = uploaded;
            return uploaded;
        }

        private void EnsureIndoorCellPortalMeshes(UploadedIndoorCell uploaded, IndoorCellData cell)
        {
            if (uploaded.PortalMeshesUploaded)
                return;

            uploaded.PortalMeshesUploaded = true;
            foreach (var portal in cell.Portals)
            {
                if (!portal.IsOutdoorExit || portal.WorldVertices == null || portal.WorldVertices.Length < 3)
                    continue;

                var mesh = UploadPortalPolygon(portal.WorldVertices);
                if (mesh.Count > 0)
                    uploaded.PortalMeshes[portal.PortalIndex] = mesh;
            }
        }

        private void ReleaseIndoorCell(uint cellId)
        {
            if (!indoorCellCache.TryGetValue(cellId, out var cell))
                return;

            cell.RefCount--;
            if (cell.RefCount > 0)
                return;

            indoorCellCache.Remove(cellId);
            DeleteDraws(cell.Draws);
            foreach (var (vao, vbo, _) in cell.PortalMeshes.Values)
            {
                gl.DeleteVertexArray(vao);
                gl.DeleteBuffer(vbo);
            }
        }

        private void ClearUploadedIndoorCells()
        {
            foreach (var cellId in uploadedIndoorCells.Keys)
                ReleaseIndoorCell(cellId);
            uploadedIndoorCells.Clear();
        }

        private static void WritePortalVertex(float[] buffer, ref int offset, Vector3 v)
        {
            buffer[offset++] = v.X;
            buffer[offset++] = v.Y;
            buffer[offset++] = v.Z;
            buffer[offset++] = 0f;
            buffer[offset++] = 0f;
            buffer[offset++] = 1f;
            buffer[offset++] = 0f;
            buffer[offset++] = 0f;
        }

        /// <summary>
        /// Removes all sky draws before rebuilding sky layers for a new time or day group, preserving accumulated UV scroll by default.
        /// </summary>
        public void ClearSky(bool resetScroll = false)
        {
            DeleteDraws(skyDraws);
            skyDraws.Clear();
            skyPieceRanges.Clear();
            texVelocities.Clear();
            if (resetScroll)
                texTotals.Clear();
        }

        /// <summary>
        /// Updates per-piece sky parameters in place when the active sky model sequence matches the currently uploaded buffers, avoiding GPU buffer churn.
        /// </summary>
        public bool TryUpdateSkyPieces(IReadOnlyList<SkyPiece> pieces)
        {
            if (pieces == null || pieces.Count != skyPieceRanges.Count)
                return false;

            for (var i = 0; i < pieces.Count; i++)
                if (pieces[i].ModelId != skyPieceRanges[i].ModelId)
                    return false;

            texVelocities.Clear();
            for (var i = 0; i < pieces.Count; i++)
            {
                var piece = pieces[i];
                var (_, start, count) = skyPieceRanges[i];
                for (var j = 0; j < count; j++)
                    skyDraws[start + j].Piece = piece;

                if (piece.TexVelocity != Vector2.Zero)
                {
                    texTotals.TryAdd(piece.ModelId, Vector2.Zero);
                    texVelocities[piece.ModelId] = piece.TexVelocity;
                }
            }

            return true;
        }

        public void BeginSkyPiece(uint modelId)
        {
            skyPieceRanges.Add((modelId, skyDraws.Count, 0));
        }

        public void EndSkyPiece()
        {
            if (skyPieceRanges.Count == 0)
                return;

            var last = skyPieceRanges.Count - 1;
            var (modelId, start, _) = skyPieceRanges[last];
            skyPieceRanges[last] = (modelId, start, skyDraws.Count - start);
        }

        private void RebuildBlockLists()
        {
            blockListsDirty = false;
            draws.Clear();
            draws.AddRange(staticDraws);
            dynamicObjects.Clear();
            dynamicObjects.AddRange(staticDynamicObjects);
            pointLights.Clear();
            pointLights.AddRange(staticPointLights);

            foreach (var bucket in blockBuckets.Values)
            {
                draws.AddRange(bucket.Draws);
                dynamicObjects.AddRange(bucket.DynamicObjects);
                pointLights.AddRange(bucket.Lights);
            }
        }

        private void DeleteDraws(List<Draw> list)
        {
            foreach (var draw in list)
            {
                gl.DeleteVertexArray(draw.Vao);
                gl.DeleteBuffer(draw.Vbo);
                if (draw.Surface != null && textures.TryGetValue(draw.Surface, out var texEntry))
                {
                    var nextRef = Math.Max(0, texEntry.RefCount - 1);
                    textures[draw.Surface] = (texEntry.Handle, nextRef, nextRef == 0 ? frameCounter : 0, texEntry.MaxMipLevel);
                }
            }
        }

        /// <summary>
        /// Releases all world-scoped shared billboard/degrade draws, particle band caches, and zero-refcount GPU textures on world exit.
        /// </summary>
        public void ResetWorldResources()
        {
            CancelPendingBlockUpload();
            ClearSky(resetScroll: true);
            particleBands.Clear();
            PruneUnusedSharedGfx();
            PurgeUnusedTextures(forceAll: true);
        }

        /// <summary>
        /// Deletes GPU VAOs/VBOs and releases texture refcounts for shared GfxObj meshes no longer referenced by any active block, indoor cell, static dynamic object, or particle band.
        /// </summary>
        public int PruneUnusedSharedGfx()
        {
            if (sharedGfxDraws.Count == 0)
                return 0;

            var referenced = new HashSet<uint>();
            for (var i = 0; i < staticDynamicObjects.Count; i++)
                CollectDynamicGfxIds(staticDynamicObjects[i], referenced);
            foreach (var bucket in blockBuckets.Values)
                for (var i = 0; i < bucket.DynamicObjects.Count; i++)
                    CollectDynamicGfxIds(bucket.DynamicObjects[i], referenced);
            foreach (var cell in indoorCellCache.Values)
                for (var i = 0; i < cell.DynamicObjects.Count; i++)
                    CollectDynamicGfxIds(cell.DynamicObjects[i], referenced);
            if (pendingBlockUpload != null)
            {
                for (var i = 0; i < pendingBlockUpload.Bucket.DynamicObjects.Count; i++)
                    CollectDynamicGfxIds(pendingBlockUpload.Bucket.DynamicObjects[i], referenced);
                if (pendingBlockUpload.InProgressCell != null)
                    for (var i = 0; i < pendingBlockUpload.InProgressCell.DynamicObjects.Count; i++)
                        CollectDynamicGfxIds(pendingBlockUpload.InProgressCell.DynamicObjects[i], referenced);
                if (pendingBlockUpload.Buildings != null)
                    foreach (var cell in pendingBlockUpload.Buildings.Cells.Values)
                        for (var i = 0; i < cell.DynamicObjects.Count; i++)
                            CollectDynamicGfxIds(cell.DynamicObjects[i], referenced);
            }
            foreach (var bands in particleBands.Values)
                for (var i = 0; i < bands.Length; i++)
                    if (bands[i].GfxId != 0)
                        referenced.Add(bands[i].GfxId);

            List<uint> stale = null;
            foreach (var gfxId in sharedGfxDraws.Keys)
                if (!referenced.Contains(gfxId))
                    (stale ??= new List<uint>()).Add(gfxId);

            if (stale == null)
                return 0;

            for (var i = 0; i < stale.Count; i++)
            {
                sharedGfxMeta.Remove(stale[i]);
                if (sharedGfxDraws.Remove(stale[i], out var list))
                    DeleteDraws(list);
            }
            return stale.Count;
        }

        private static void CollectDynamicGfxIds(DynamicObject obj, HashSet<uint> target)
        {
            if (obj?.Bands == null)
                return;
            for (var i = 0; i < obj.Bands.Length; i++)
                if (obj.Bands[i].GfxId != 0)
                    target.Add(obj.Bands[i].GfxId);
        }

        private void PurgeUnusedTextures(bool forceAll)
        {
            unusedTextureScratch.Clear();
            foreach (var (surface, entry) in textures)
                if (entry.RefCount <= 0 && (forceAll || frameCounter - entry.UnusedSinceFrame >= TextureEvictDelayFrames))
                {
                    unusedTextureScratch.Add(surface);
                    if (!forceAll && unusedTextureScratch.Count >= MaxTextureDeletesPerFrame)
                        break;
                }

            for (var i = 0; i < unusedTextureScratch.Count; i++)
            {
                var surface = unusedTextureScratch[i];
                if (textures.Remove(surface, out var entry))
                {
                    textureWrap.Remove(entry.Handle);
                    gl.DeleteTexture(entry.Handle);
                }
            }
        }

        private static float ComputeMaxVertexRadius(float[] vertices)
        {
            if (vertices == null || vertices.Length < ObjectDraw.FloatsPerVertex)
                return 1f;

            var maxSq = 0f;
            for (var i = 0; i < vertices.Length; i += ObjectDraw.FloatsPerVertex)
            {
                var x = vertices[i];
                var y = vertices[i + 1];
                var z = vertices[i + 2];
                var sq = x * x + y * y + z * z;
                if (sq > maxSq)
                    maxSq = sq;
            }
            return MathF.Sqrt(maxSq) + 0.5f;
        }

        private void RegisterSharedGfx(DynamicObject obj, Func<uint, List<ObjectDraw>> buildGfx)
        {
            foreach (var band in obj.Bands)
                if (band.GfxId != 0 && !sharedGfxDraws.ContainsKey(band.GfxId))
                    RegisterSharedGfxBand(band.GfxId, buildGfx);
        }

        private void RegisterSharedGfxBand(uint gfxId, Func<uint, List<ObjectDraw>> buildGfx)
        {
            var list = new List<Draw>();
            var maxRadius = 1f;
            var hasOpaque = false;
            var hasTranslucent = false;
            foreach (var d in buildGfx(gfxId))
            {
                var created = CreateDraw(d, null);
                if (created != null)
                {
                    list.Add(created);
                    maxRadius = MathF.Max(maxRadius, ComputeMaxVertexRadius(d.Vertices));
                    if (created.BaseDepthWrite)
                        hasOpaque = true;
                    else
                        hasTranslucent = true;
                    if (created.IsClipMap)
                        hasTranslucent = true;
                }
            }
            sharedGfxDraws[gfxId] = list;
            sharedGfxMeta[gfxId] = (maxRadius, hasOpaque, hasTranslucent, ReadGfxSortCenter(gfxId));
        }

        public void SetObjectBuilder(ObjectBuilder builder)
        {
            animatedBuilder = builder;
        }

        /// <summary>
        /// Registers dynamic DIDDegrade / billboarded objects and uploads their shared GfxObj meshes once.
        /// </summary>
        public void AddDynamicObjects(IEnumerable<DynamicObject> objects, Func<uint, List<ObjectDraw>> buildGfx)
        {
            foreach (var obj in objects)
            {
                staticDynamicObjects.Add(obj);
                RegisterSharedGfx(obj, buildGfx);
            }
            RebuildBlockLists();
        }

        public int DrawCount => draws.Count;
        public int LastFrameDrawCalls { get; private set; }
        private int currentFrameDrawCalls;

        public void ResetFrameDrawCalls()
        {
            LastFrameDrawCalls = currentFrameDrawCalls;
            currentFrameDrawCalls = 0;
        }
        public int SkyDrawCount => skyDraws.Count;
        public int TextureCount => textures.Count;
        public int SharedGfxCount => sharedGfxDraws.Count;
        public int AnimatedCacheCount => animatedCache.Count;
        public int IndoorCellCacheCount => indoorCellCache.Count;
        public int UploadedIndoorCellCount => uploadedIndoorCells.Count;
        public int BuildingBlockCount => uploadedBlockBuildings.Count;
    }
}
