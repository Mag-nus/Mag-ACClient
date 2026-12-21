using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.OpenGL;

using Mag_ACClient.Assets;

namespace Mag_ACClient.Render
{
    public sealed unsafe partial class ObjectLayer
    {
        /// <summary>
        /// Draws the portal-clipped indoor scene (retail PView::DrawCells): stamps visible outside-exit portals into depth after the SeenOutside Z clear,
        /// renders reached rooms in reverse order scissored to their portal views with PVS-scoped lights and retained indoor fog, and draws indoor animated entities and particles.
        /// </summary>
        public void RenderViewerIndoorScene(
            Matrix4x4 viewProjection,
            RenderOrigin cameraOrigin,
            SkyState sky,
            SkyState indoorFog,
            bool indoorOnly,
            int viewportW,
            int viewportH,
            PortalVisibilityResult visibility,
            IReadOnlyList<ParticleEmitter> indoorEmitters = null,
            Vector3? playerRelPos = null)
        {
            if (uploadedIndoorCells.Count == 0 || visibility == null || visibility.VisibleCells.Count == 0)
                return;

            var fogState = indoorFog ?? sky;
            var indoorSky = new SkyState
            {
                AmbientLevel = sky.AmbientLevel,
                AmbientColor = sky.AmbientColor,
                SunVector = sky.SunVector,
                SunColor = sky.SunColor,
                FogStart = fogState.FogStart,
                FogEnd = fogState.FogEnd,
                FogColor = fogState.FogColor,
                FogEnabled = fogState.FogEnabled
            };

            // Collect lights from the viewer cell's full static PVS (not frustum-clipped portals) so off-screen/overhead lights never pop.
            pvsLightScratch.Clear();
            foreach (var cell in uploadedIndoorCells.Values)
                pvsLightScratch.AddRange(cell.Lights);

            var viewerLightPos = playerRelPos.HasValue ? playerRelPos.Value + new Vector3(0f, 0f, ViewerLightHeight) : Vector3.Zero;
            Begin(viewProjection, Vector3.Zero, indoorSky, false, indoorOnly, pvsLightScratch, includeViewerLight: true, cameraOrigin: cameraOrigin, viewerLightOrigin: viewerLightPos, visibleCellFilter: cachedPvsCellFilter);
            var blockModel = Matrix4x4.CreateTranslation(cameraOrigin.BlockOffset(viewerIndoorBlockX, viewerIndoorBlockY));

            // Retail PView::DrawCells: stamp visible non-dummy outside-exit portals into depth only so walls behind doorways cannot overwrite outdoor scenery.
            if (!indoorOnly && visibility.VisibleOutsidePortals.Count > 0)
            {
                gl.ColorMask(false, false, false, false);
                gl.DepthMask(true);
                gl.Disable(EnableCap.CullFace);
                gl.Disable(EnableCap.Blend);
                gl.Uniform1(uClipLoc, 0);
                gl.Uniform1(uAlphaLoc, 1f);
                gl.UniformMatrix4(uModelLoc, 1, false, (float*)&blockModel);
                gl.Enable(EnableCap.ScissorTest);

                foreach (var (cellId, portal, clipRect) in visibility.VisibleOutsidePortals)
                {
                    if (portal.IsCellBoundaryDummy || !uploadedIndoorCells.TryGetValue(cellId, out var cell) || !cell.PortalMeshes.TryGetValue(portal.PortalIndex, out var mesh))
                        continue;

                    ApplyScissor(clipRect, viewportW, viewportH);
                    gl.BindVertexArray(mesh.Vao);
                    gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)mesh.Count);
                }

                gl.Disable(EnableCap.ScissorTest);
                gl.ColorMask(true, true, true, true);
            }

            var cellRects = cellRectsScratch;
            cellRects.Clear();
            foreach (var (cellId, rect) in visibility.VisibleCells)
                cellRects[cellId] = rect;

            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            gl.Enable(EnableCap.ScissorTest);

            // Opaque pass: reverse traversal order (far-to-near) clipped per cell view rect for EnvCell walls.
            for (var i = visibility.VisibleCells.Count - 1; i >= 0; i--)
            {
                var (cellId, rect) = visibility.VisibleCells[i];
                if (!uploadedIndoorCells.TryGetValue(cellId, out var cell))
                    continue;

                ApplyScissor(rect, viewportW, viewportH);
                if (cell.OpaqueDraws.Count > 0)
                {
                    gl.UniformMatrix4(uModelLoc, 1, false, (float*)&blockModel);
                    DrawList(cell.OpaqueDraws, false, null);
                }
            }

            // Draw indoor static props and animated objects un-scissored against the EnvCell wall Z-buffer (retail DrawObjCellForDummies)
            // plus 1-hop neighbor cells connected via visible portals so doorway-straddling props never pop across cell seams.
            gl.Disable(EnableCap.ScissorTest);
            DrawIndoorCellDynamicObjects(visibility, activeViewerIndoorScene, translucent: false);

            var viewerSceneOffset = cameraOrigin.BlockOffset(viewerIndoorBlockX, viewerIndoorBlockY);
            DrawIndoorAnimatedList(staticAnimatedObjects, false, activeViewerIndoorScene?.Cells, activeViewerIndoorScene?.BlockPrefix ?? 0u, viewerSceneOffset, cellRects, viewportW, viewportH);
            DrawIndoorAnimatedList(animatedObjects, false, activeViewerIndoorScene?.Cells, activeViewerIndoorScene?.BlockPrefix ?? 0u, viewerSceneOffset, cellRects, viewportW, viewportH);

            gl.Enable(EnableCap.Blend);
            gl.DepthMask(false);
            stateBlendValid = false;
            gl.Enable(EnableCap.ScissorTest);

            for (var i = visibility.VisibleCells.Count - 1; i >= 0; i--)
            {
                var (cellId, rect) = visibility.VisibleCells[i];
                if (!uploadedIndoorCells.TryGetValue(cellId, out var cell))
                    continue;

                ApplyScissor(rect, viewportW, viewportH);
                if (cell.TranslucentDraws.Count > 0)
                {
                    gl.UniformMatrix4(uModelLoc, 1, false, (float*)&blockModel);
                    DrawList(cell.TranslucentDraws, true, null);
                }
            }

            gl.Disable(EnableCap.ScissorTest);
            DrawIndoorCellDynamicObjects(visibility, activeViewerIndoorScene, translucent: true);
            DrawIndoorAnimatedList(staticAnimatedObjects, true, activeViewerIndoorScene?.Cells, activeViewerIndoorScene?.BlockPrefix ?? 0u, viewerSceneOffset, cellRects, viewportW, viewportH);
            DrawIndoorAnimatedList(animatedObjects, true, activeViewerIndoorScene?.Cells, activeViewerIndoorScene?.BlockPrefix ?? 0u, viewerSceneOffset, cellRects, viewportW, viewportH);
            gl.Disable(EnableCap.ScissorTest);
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            gl.Disable(EnableCap.CullFace);

            if (indoorEmitters != null)
            {
                activeIndoorVis = visibility;
                RenderParticles(indoorEmitters, viewProjection, Vector3.Zero, indoorSky, indoorOnly, cachedIndoorParticleFilter, pvsLightScratch, cameraOrigin, viewerLightPos, cachedPvsCellFilter);
            }
        }

        /// <summary>
        /// Draws exterior buildings' interior EnvCells strictly through their visible doorway/window portals using stencil masking and
        /// retail's far-plane depth reset inside each visible opening, returning true when at least one building portal was drawn.
        /// </summary>
        public bool RenderOutdoorBuildingInteriors(
            Matrix4x4 viewProjection,
            RenderOrigin cameraOrigin,
            SkyState sky,
            SkyState indoorFog,
            int viewportW,
            int viewportH,
            IReadOnlySet<uint> skipCells = null,
            IReadOnlyList<ParticleEmitter> indoorEmitters = null,
            Vector3? playerRelPos = null,
            Vector4[] frustumPlanes = null)
        {
            if (uploadedBlockBuildings.Count == 0 || viewportW <= 0 || viewportH <= 0)
                return false;

            const float PlaneBand = 0.0002f;
            const float DoorwayStraddleMargin = 0.65f;

            var fogState = indoorFog ?? sky;
            var indoorSky = new SkyState
            {
                AmbientLevel = sky.AmbientLevel,
                AmbientColor = sky.AmbientColor,
                SunVector = sky.SunVector,
                SunColor = sky.SunColor,
                FogStart = fogState.FogStart,
                FogEnd = fogState.FogEnd,
                FogColor = fogState.FogColor,
                FogEnabled = fogState.FogEnabled
            };

            var viewerLightPos = playerRelPos.HasValue ? playerRelPos.Value + new Vector3(0f, 0f, ViewerLightHeight) : Vector3.Zero;

            // Pre-filter indoor animated objects and indoor emitters once per frame so per-building passes never scan outdoor crowds.
            indoorStaticAnimScratch.Clear();
            for (var i = 0; i < staticAnimatedObjects.Count; i++)
                if (staticAnimatedObjects[i].Indoor)
                    indoorStaticAnimScratch.Add(staticAnimatedObjects[i]);

            indoorLiveAnimScratch.Clear();
            for (var i = 0; i < animatedObjects.Count; i++)
                if (animatedObjects[i].Indoor)
                    indoorLiveAnimScratch.Add(animatedObjects[i]);

            var hasIndoorEmitters = false;
            if (indoorEmitters != null)
                for (var i = 0; i < indoorEmitters.Count; i++)
                    if (indoorEmitters[i].Indoor && indoorEmitters[i].CellId != 0 && !indoorEmitters[i].DegradedOut && indoorEmitters[i].Particles.Count > 0)
                    {
                        hasIndoorEmitters = true;
                        break;
                    }

            var stencilRef = 0;
            var usedStencil = false;
            var buildingPassBegun = false;
            var pvsLights = pvsLightScratch;
            var visibleBuildings = visibleBuildingsScratch;

            foreach (var ((bx, by), block) in uploadedBlockBuildings)
            {
                var blockOffset = cameraOrigin.BlockOffset(bx, by);
                if (frustumPlanes != null && !BoxInFrustum(frustumPlanes, block.Min + blockOffset, block.Max + blockOffset))
                    continue;

                var viewerInBlock = new Vector3((cameraOrigin.BlockX - bx) * RenderOrigin.BlockLength + cameraOrigin.Local.X, (cameraOrigin.BlockY - by) * RenderOrigin.BlockLength + cameraOrigin.Local.Y, cameraOrigin.Local.Z);
                var blockModel = Matrix4x4.CreateTranslation(blockOffset);
                var blockViewProj = blockModel * viewProjection;

                foreach (var pooled in visibleBuildings.Values)
                {
                    pooled.Reset();
                    buildingGroupPool.Push(pooled);
                }
                visibleBuildings.Clear();
                for (var pi = 0; pi < block.Portals.Count; pi++)
                {
                    var (portal, vao, _, count) = block.Portals[pi];
                    if (skipCells != null && skipCells.Contains(portal.OtherCellId))
                        continue;

                    var dist = Vector3.Dot(viewerInBlock, portal.PlaneNormal) + portal.PlaneD;
                    var outsideDist = portal.OutgoingFromPositiveSide ? dist : -dist;
                    var projectedEye = viewerInBlock - portal.PlaneNormal * dist;
                    var straddling = MathF.Abs(dist) <= DoorwayStraddleMargin
                        && PortalVisibility.IsPointWithinPolygonDistanceSq(projectedEye, portal.WorldVertices, portal.PlaneNormal, DoorwayStraddleMargin * DoorwayStraddleMargin);

                    var projected = false;
                    var clipped = ScreenRect.Empty;
                    if (outsideDist > PlaneBand)
                        projected = PortalVisibility.ComputeFromOutdoorPortal(
                            block.Scene.Cells,
                            block.Scene.BlockPrefix,
                            portal,
                            viewerInBlock,
                            in blockViewProj,
                            viewportW,
                            viewportH,
                            buildingPortalVisScratch,
                            out clipped);

                    var useStraddled = false;
                    if (!projected)
                    {
                        if (!straddling || !PortalVisibility.ComputeFromStraddledOutdoorPortal(
                            block.Scene.Cells,
                            block.Scene.BlockPrefix,
                            portal,
                            viewerInBlock,
                            in blockViewProj,
                            buildingPortalVisScratch))
                            continue;

                        useStraddled = true;
                        clipped = ScreenRect.Full;
                    }

                    if (!visibleBuildings.TryGetValue(portal.BuildingIndex, out var group))
                    {
                        group = buildingGroupPool.Count > 0 ? buildingGroupPool.Pop() : new BuildingPortalGroup();
                        visibleBuildings[portal.BuildingIndex] = group;
                    }

                    if (useStraddled)
                    {
                        group.IsStraddled = true;
                        group.UnionClip = ScreenRect.Full;
                    }
                    else
                    {
                        group.Portals.Add((vao, count, clipped));
                        group.UnionClip = group.UnionClip.Union(clipped);
                    }
                    var visCells = buildingPortalVisScratch.VisibleCells;
                    for (var ci = 0; ci < visCells.Count; ci++)
                    {
                        var (cellId, rect) = visCells[ci];
                        if (group.CellRects.TryGetValue(cellId, out var existing))
                            group.CellRects[cellId] = existing.Union(rect);
                        else
                        {
                            group.CellRects[cellId] = rect;
                            group.CellOrder.Add(cellId);
                        }
                    }
                }

                // Group openings per building so Pass B resets depth once across all visible doorways/windows without clobbering sibling portals.
                foreach (var (buildingIndex, group) in visibleBuildings)
                {
                    pvsLights.Clear();
                    var buildingPvs = block.BuildingCells.TryGetValue(buildingIndex, out var fullCells) && fullCells.Count > 0 ? fullCells : null;
                    if (buildingPvs != null)
                    {
                        foreach (var cellId in buildingPvs)
                            if (block.Cells.TryGetValue(cellId, out var c))
                                pvsLights.AddRange(c.Lights);
                    }
                    else
                    {
                        foreach (var cellId in group.CellOrder)
                            if (block.Cells.TryGetValue(cellId, out var c))
                                pvsLights.AddRange(c.Lights);
                    }

                    activeBuildingPvs = buildingPvs;
                    activeBuildingCellRects = group.CellRects;
                    if (!buildingPassBegun)
                    {
                        Begin(viewProjection, Vector3.Zero, indoorSky, false, false, overrideLights: null, includeViewerLight: false, cameraOrigin: cameraOrigin);
                        buildingPassBegun = true;
                    }
                    UploadPointLights(Vector3.Zero, indoorOnly: false, overrideLights: pvsLights, includeViewerLight: true, viewerLightOrigin: viewerLightPos, visibleCellFilter: cachedBuildingCellFilter, indoorAnimSource: indoorLiveAnimScratch);

                    var useStencil = !group.IsStraddled;
                    if (useStencil)
                    {
                        if (++stencilRef > 255)
                        {
                            gl.Disable(EnableCap.ScissorTest);
                            gl.StencilMask(0xFF);
                            gl.Clear(ClearBufferMask.StencilBufferBit);
                            stencilRef = 1;
                        }

                        usedStencil = true;
                        gl.Enable(EnableCap.StencilTest);
                        gl.Enable(EnableCap.ScissorTest);
                        // Clamp near-plane depth during doorway portal passes so cameras within zNear of a threshold never clip away the opening mask.
                        gl.Enable(EnableCap.DepthClamp);

                        // Pass A: mark unoccluded pixels of all visible doorway/window openings of this building into stencil.
                        gl.ColorMask(false, false, false, false);
                        gl.DepthMask(false);
                        gl.DepthFunc(DepthFunction.Lequal);
                        gl.Disable(EnableCap.CullFace);
                        gl.Disable(EnableCap.Blend);
                        gl.Uniform1(uClipLoc, 0);
                        gl.Uniform1(uAlphaLoc, 1f);
                        gl.UniformMatrix4(uModelLoc, 1, false, (float*)&blockModel);
                        gl.StencilMask(0xFF);
                        gl.StencilFunc(StencilFunction.Always, stencilRef, 0xFF);
                        gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Replace);
                        foreach (var (vao, count, clip) in group.Portals)
                        {
                            ApplyScissor(clip, viewportW, viewportH);
                            gl.BindVertexArray(vao);
                            gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)count);
                        }

                        // Pass B: reset depth to far plane (0.999999) inside visible opening pixels so outdoor terrain behind doorways never hides basements.
                        gl.DepthMask(true);
                        gl.DepthFunc(DepthFunction.Always);
                        gl.StencilMask(0x00);
                        gl.StencilFunc(StencilFunction.Equal, stencilRef, 0xFF);
                        gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Keep);
                        gl.Uniform1(uForceFarDepthLoc, 1);
                        foreach (var (vao, count, clip) in group.Portals)
                        {
                            ApplyScissor(clip, viewportW, viewportH);
                            gl.BindVertexArray(vao);
                            gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)count);
                        }
                        gl.Uniform1(uForceFarDepthLoc, 0);
                        gl.Disable(EnableCap.DepthClamp);
                    }
                    else
                    {
                        gl.Disable(EnableCap.StencilTest);
                        gl.Disable(EnableCap.ScissorTest);
                    }

                    // Pass C: draw portal-clipped interior cells and indoor objects once inside the building's stenciled openings.
                    gl.ColorMask(true, true, true, true);
                    gl.DepthMask(true);
                    gl.DepthFunc(DepthFunction.Lequal);
                    gl.Enable(EnableCap.CullFace);
                    gl.CullFace(TriangleFace.Back);
                    InvalidateDrawState();

                    for (var i = group.CellOrder.Count - 1; i >= 0; i--)
                    {
                        var cellId = group.CellOrder[i];
                        if (!block.Cells.TryGetValue(cellId, out var cell))
                            continue;

                        if (useStencil)
                            ApplyScissor(group.CellRects[cellId], viewportW, viewportH);
                        if (cell.OpaqueDraws.Count > 0)
                        {
                            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&blockModel);
                            DrawList(cell.OpaqueDraws, false, null);
                        }
                        if (cell.DynamicObjects.Count > 0)
                            DrawDynamic(cell.DynamicObjects, false);
                    }

                    if (useStencil)
                        ApplyScissor(group.UnionClip, viewportW, viewportH);
                    activeBuildingScene = block.Scene;
                    activeBuildingOffset = blockOffset;
                    buildingPortalStaticScratch.Clear();
                    buildingPortalLiveScratch.Clear();
                    doorwayStraddleStaticScratch.Clear();
                    doorwayStraddleLiveScratch.Clear();
                    PartitionBuildingAnimatedObjects(block, buildingIndex, blockOffset, useStencil, indoorStaticAnimScratch, buildingPortalStaticScratch, doorwayStraddleStaticScratch);
                    PartitionBuildingAnimatedObjects(block, buildingIndex, blockOffset, useStencil, indoorLiveAnimScratch, buildingPortalLiveScratch, doorwayStraddleLiveScratch);

                    if (buildingPortalStaticScratch.Count > 0)
                        DrawAnimatedList(buildingPortalStaticScratch, false);
                    if (buildingPortalLiveScratch.Count > 0)
                        DrawAnimatedList(buildingPortalLiveScratch, false);

                    gl.Enable(EnableCap.Blend);
                    gl.DepthMask(false);
                    InvalidateDrawState();
                    for (var i = group.CellOrder.Count - 1; i >= 0; i--)
                    {
                        var cellId = group.CellOrder[i];
                        if (!block.Cells.TryGetValue(cellId, out var cell))
                            continue;

                        if (useStencil)
                            ApplyScissor(group.CellRects[cellId], viewportW, viewportH);
                        if (cell.TranslucentDraws.Count > 0)
                        {
                            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&blockModel);
                            DrawList(cell.TranslucentDraws, true, null);
                        }
                        if (cell.DynamicObjects.Count > 0)
                            DrawDynamic(cell.DynamicObjects, true);
                    }

                    if (useStencil)
                        ApplyScissor(group.UnionClip, viewportW, viewportH);
                    if (buildingPortalStaticScratch.Count > 0)
                        DrawAnimatedList(buildingPortalStaticScratch, true);
                    if (buildingPortalLiveScratch.Count > 0)
                        DrawAnimatedList(buildingPortalLiveScratch, true);

                    // Draw indoor objects straddling an exterior doorway (such as indoor-cell doors) without doorway stencil clipping so doorframe overlap is depth-tested rather than sliced off.
                    if (doorwayStraddleStaticScratch.Count > 0 || doorwayStraddleLiveScratch.Count > 0)
                    {
                        gl.Disable(EnableCap.StencilTest);
                        gl.Disable(EnableCap.ScissorTest);
                        gl.Disable(EnableCap.Blend);
                        gl.DepthMask(true);
                        InvalidateDrawState();
                        if (doorwayStraddleStaticScratch.Count > 0)
                            DrawAnimatedList(doorwayStraddleStaticScratch, false);
                        if (doorwayStraddleLiveScratch.Count > 0)
                            DrawAnimatedList(doorwayStraddleLiveScratch, false);

                        gl.Enable(EnableCap.Blend);
                        gl.DepthMask(false);
                        InvalidateDrawState();
                        if (doorwayStraddleStaticScratch.Count > 0)
                            DrawAnimatedList(doorwayStraddleStaticScratch, true);
                        if (doorwayStraddleLiveScratch.Count > 0)
                            DrawAnimatedList(doorwayStraddleLiveScratch, true);
                    }

                    gl.DepthMask(true);
                    gl.Disable(EnableCap.Blend);
                    gl.Disable(EnableCap.CullFace);

                    if (hasIndoorEmitters)
                    {
                        RenderParticles(indoorEmitters, viewProjection, Vector3.Zero, indoorSky, false, cachedBuildingParticleFilter, pvsLights, cameraOrigin, viewerLightPos, cachedBuildingCellFilter);
                        buildingPassBegun = false;
                    }
                }
            }

            if (usedStencil)
            {
                gl.Disable(EnableCap.ScissorTest);
                gl.Disable(EnableCap.StencilTest);
                gl.StencilMask(0xFF);
                gl.DepthFunc(DepthFunction.Lequal);
                gl.ColorMask(true, true, true, true);
                gl.DepthMask(true);
            }

            return usedStencil;
        }

        private void PartitionBuildingAnimatedObjects(
            UploadedBlockBuildings block,
            int buildingIndex,
            Vector3 blockOffset,
            bool splitDoorwayStraddlers,
            List<AnimatedObject> source,
            List<AnimatedObject> interiorTarget,
            List<AnimatedObject> doorwayTarget)
        {
            for (var i = 0; i < source.Count; i++)
            {
                var obj = source[i];
                if (!cachedPortalAnimFilter(obj))
                    continue;

                if (splitDoorwayStraddlers && OverlapsBuildingOutdoorPortal(block, buildingIndex, obj, blockOffset))
                    doorwayTarget.Add(obj);
                else
                    interiorTarget.Add(obj);
            }
        }

        private bool OverlapsBuildingOutdoorPortal(UploadedBlockBuildings block, int buildingIndex, AnimatedObject obj, Vector3 blockOffset)
        {
            var originInBlock = ResolveAnimatedOrigin(obj) - blockOffset;
            var (center, radius) = obj.GetSelectionSphere(originInBlock);
            var testRadius = MathF.Max(0.5f, radius);
            var radiusSq = testRadius * testRadius;
            for (var i = 0; i < block.Portals.Count; i++)
            {
                var portal = block.Portals[i].Portal;
                if (portal.BuildingIndex != buildingIndex || portal.WorldVertices == null || portal.WorldVertices.Length < 3)
                    continue;

                var signedDist = Vector3.Dot(center, portal.PlaneNormal) + portal.PlaneD;
                if (MathF.Abs(signedDist) > testRadius)
                    continue;

                var sliceRadiusSq = MathF.Max(0f, radiusSq - signedDist * signedDist);
                var projected = center - portal.PlaneNormal * signedDist;
                if (PortalVisibility.IsPointWithinPolygonDistanceSq(projected, portal.WorldVertices, portal.PlaneNormal, sliceRadiusSq))
                    return true;
            }
            return false;
        }

        private static bool SphereTouchesAnyCellPortal(IndoorCellData cell, Vector3 center, float testRadius)
        {
            var radiusSq = testRadius * testRadius;
            for (var i = 0; i < cell.Portals.Count; i++)
            {
                var portal = cell.Portals[i];
                if (portal.IsOutdoorExit || portal.WorldVertices == null || portal.WorldVertices.Length < 3)
                    continue;

                var signedDist = Vector3.Dot(center, portal.PlaneNormal) + portal.PlaneD;
                if (MathF.Abs(signedDist) > testRadius)
                    continue;

                var sliceRadiusSq = MathF.Max(0f, radiusSq - signedDist * signedDist);
                var projected = center - portal.PlaneNormal * signedDist;
                if (PortalVisibility.IsPointWithinPolygonDistanceSq(projected, portal.WorldVertices, portal.PlaneNormal, sliceRadiusSq))
                    return true;
            }
            return false;
        }

        private void ApplyScissor(in ScreenRect rect, int viewportW, int viewportH)
        {
            var x0 = Math.Clamp((int)MathF.Floor((rect.MinX * 0.5f + 0.5f) * viewportW) - 1, 0, viewportW);
            var y0 = Math.Clamp((int)MathF.Floor((rect.MinY * 0.5f + 0.5f) * viewportH) - 1, 0, viewportH);
            var x1 = Math.Clamp((int)MathF.Ceiling((rect.MaxX * 0.5f + 0.5f) * viewportW) + 1, 0, viewportW);
            var y1 = Math.Clamp((int)MathF.Ceiling((rect.MaxY * 0.5f + 0.5f) * viewportH) + 1, 0, viewportH);
            gl.Scissor(x0, y0, (uint)Math.Max(0, x1 - x0), (uint)Math.Max(0, y1 - y0));
        }

        private readonly HashSet<uint> drawnDynamicCellsScratch = new HashSet<uint>();

        private void DrawIndoorCellDynamicObjects(PortalVisibilityResult visibility, IndoorScene scene, bool translucent)
        {
            drawnDynamicCellsScratch.Clear();
            for (var i = visibility.VisibleCells.Count - 1; i >= 0; i--)
            {
                var cellId = visibility.VisibleCells[i].CellId;
                if (drawnDynamicCellsScratch.Add(cellId) && uploadedIndoorCells.TryGetValue(cellId, out var cell) && cell.DynamicObjects.Count > 0)
                    DrawDynamic(cell.DynamicObjects, translucent);
            }

            if (scene != null)
            {
                var blockPrefix = scene.BlockPrefix;
                for (var i = visibility.VisibleCells.Count - 1; i >= 0; i--)
                {
                    var cellId = visibility.VisibleCells[i].CellId;
                    if (!scene.Cells.TryGetValue(cellId, out var cellData))
                        continue;

                    for (var pi = 0; pi < cellData.Portals.Count; pi++)
                    {
                        var portal = cellData.Portals[pi];
                        if (portal.IsOutdoorExit)
                            continue;
                        var neighborId = blockPrefix | portal.OtherCellIndex;
                        if (drawnDynamicCellsScratch.Add(neighborId) && uploadedIndoorCells.TryGetValue(neighborId, out var neighbor) && neighbor.DynamicObjects.Count > 0)
                            DrawDynamic(neighbor.DynamicObjects, translucent);
                    }
                }
            }
            RestoreFrameDefaultLights();
        }

        private bool TryResolveIndoorObjectRect(
            AnimatedObject obj,
            Vector3 cameraRelOrigin,
            IReadOnlyDictionary<uint, IndoorCellData> sceneCells,
            uint blockPrefix,
            Vector3 sceneBlockOffset,
            Dictionary<uint, ScreenRect> cellRects,
            out ScreenRect rect)
        {
            rect = ScreenRect.Empty;
            if (!obj.Indoor)
                return false;
            if (obj.CellId == 0)
                return true;

            var matched = cellRects.TryGetValue(obj.CellId, out rect);
            if (!matched)
                rect = ScreenRect.Empty;

            if (obj.ShadowCellIds != null)
                for (var i = 0; i < obj.ShadowCellIds.Length; i++)
                    if (cellRects.TryGetValue(obj.ShadowCellIds[i], out var physShadowRect))
                    {
                        matched = true;
                        rect = rect.Union(physShadowRect);
                    }

            if (sceneCells != null)
            {
                var originInScene = cameraRelOrigin - sceneBlockOffset;
                var (sphereCenter, sphereRadius) = obj.GetSelectionSphere(originInScene);
                if (sceneCells.ContainsKey(obj.CellId))
                {
                    PortalVisibility.CollectShadowCells(sceneCells, blockPrefix, obj.CellId, sphereCenter, MathF.Max(0.5f, sphereRadius), shadowCellScratch);
                    for (var i = 0; i < shadowCellScratch.Count; i++)
                        if (cellRects.TryGetValue(shadowCellScratch[i], out var shadowRect))
                        {
                            matched = true;
                            rect = rect.Union(shadowRect);
                        }
                }
                else if (!matched && (obj.CellId & 0xFFFF0000u) == blockPrefix)
                {
                    // Fallback when an indoor object's cell momentarily falls outside the loaded root PVS: admit if its bounding sphere overlaps any visible cell's portal.
                    var testRadius = MathF.Max(0.75f, sphereRadius);
                    foreach (var (visCellId, visRect) in cellRects)
                    {
                        if (!sceneCells.TryGetValue(visCellId, out var visCell))
                            continue;
                        if (SphereTouchesAnyCellPortal(visCell, sphereCenter, testRadius))
                        {
                            matched = true;
                            rect = rect.Union(visRect);
                            break;
                        }
                    }
                }
            }

            return matched;
        }

        private void DrawIndoorAnimatedList(
            List<AnimatedObject> objects,
            bool translucent,
            IReadOnlyDictionary<uint, IndoorCellData> sceneCells,
            uint blockPrefix,
            Vector3 sceneBlockOffset,
            Dictionary<uint, ScreenRect> cellRects,
            int viewportW,
            int viewportH)
        {
            if (objects.Count == 0 || animatedBuilder == null)
                return;

            // Retail DrawObjCellForDummies relies on the EnvCell Z-buffer rather than 2D scissor rects so doorway-straddling models never clip.
            gl.Disable(EnableCap.ScissorTest);

            if (translucent)
            {
                translucentAnimatedScratch.Clear();
                for (var i = 0; i < objects.Count; i++)
                {
                    var obj = objects[i];
                    var origin = ResolveAnimatedOrigin(obj);
                    if (!TryResolveIndoorObjectRect(obj, origin, sceneCells, blockPrefix, sceneBlockOffset, cellRects, out _))
                        continue;
                    translucentAnimatedScratch.Add((obj, origin, Vector3.DistanceSquared(origin, eye)));
                }
                translucentAnimatedScratch.Sort(AnimatedDistDescComparer);
                for (var i = 0; i < translucentAnimatedScratch.Count; i++)
                {
                    var (obj, origin, _) = translucentAnimatedScratch[i];
                    var (center, radius) = obj.GetSelectionSphere(origin);
                    BindLightsForObject(center, radius);
                    DrawAnimatedObject(obj, origin, obj.WorldOrientation, true);
                }
            }
            else
            {
                foreach (var obj in objects)
                {
                    var origin = ResolveAnimatedOrigin(obj);
                    if (!TryResolveIndoorObjectRect(obj, origin, sceneCells, blockPrefix, sceneBlockOffset, cellRects, out _))
                        continue;

                    var (center, radius) = obj.GetSelectionSphere(origin);
                    BindLightsForObject(center, radius);
                    DrawAnimatedObject(obj, origin, obj.WorldOrientation, false);
                }
            }

            RestoreFrameDefaultLights();
            var identity = Matrix4x4.Identity;
            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&identity);
            gl.Uniform2(uUvOffsetLoc, 0f, 0f);
            gl.Uniform1(uForceFarDepthLoc, 0);
        }
    }
}
