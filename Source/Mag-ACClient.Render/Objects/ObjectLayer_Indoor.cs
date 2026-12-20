using System;
using System.Collections.Generic;
using System.Linq;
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
            IEnumerable<ParticleEmitter> indoorEmitters = null,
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
            Func<uint, bool> pvsCellFilter = cellId => cellId == 0 || uploadedIndoorCells.ContainsKey(cellId);
            Begin(viewProjection, Vector3.Zero, indoorSky, false, indoorOnly, pvsLightScratch, includeViewerLight: true, cameraOrigin: cameraOrigin, viewerLightOrigin: viewerLightPos, visibleCellFilter: pvsCellFilter);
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

            var cellRects = new Dictionary<uint, ScreenRect>(visibility.VisibleCells.Count);
            foreach (var (cellId, rect) in visibility.VisibleCells)
                cellRects[cellId] = rect;

            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
            gl.Enable(EnableCap.ScissorTest);

            // Opaque pass: reverse traversal order (far-to-near) clipped per cell view rect.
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
                DrawDynamic(cell.DynamicObjects, false);
            }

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
                DrawDynamic(cell.DynamicObjects, true);
            }

            DrawIndoorAnimatedList(staticAnimatedObjects, true, activeViewerIndoorScene?.Cells, activeViewerIndoorScene?.BlockPrefix ?? 0u, viewerSceneOffset, cellRects, viewportW, viewportH);
            DrawIndoorAnimatedList(animatedObjects, true, activeViewerIndoorScene?.Cells, activeViewerIndoorScene?.BlockPrefix ?? 0u, viewerSceneOffset, cellRects, viewportW, viewportH);
            gl.Disable(EnableCap.ScissorTest);
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            gl.Disable(EnableCap.CullFace);

            if (indoorEmitters != null)
                RenderParticles(indoorEmitters, viewProjection, Vector3.Zero, indoorSky, indoorOnly, e => e.Indoor && (e.CellId == 0 || visibility.ContainsCell(e.CellId)), pvsLightScratch, cameraOrigin, viewerLightPos, pvsCellFilter);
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
            IEnumerable<ParticleEmitter> indoorEmitters = null,
            Vector3? playerRelPos = null)
        {
            if (uploadedBlockBuildings.Count == 0 || viewportW <= 0 || viewportH <= 0)
                return false;

            const float PlaneBand = 0.0002f;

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

            var stencilRef = 0;
            var usedStencil = false;
            var pvsLights = pvsLightScratch;
            var visibleBuildings = visibleBuildingsScratch;

            foreach (var ((bx, by), block) in uploadedBlockBuildings)
            {
                var viewerInBlock = new Vector3((cameraOrigin.BlockX - bx) * RenderOrigin.BlockLength + cameraOrigin.Local.X, (cameraOrigin.BlockY - by) * RenderOrigin.BlockLength + cameraOrigin.Local.Y, cameraOrigin.Local.Z);
                var blockModel = Matrix4x4.CreateTranslation(cameraOrigin.BlockOffset(bx, by));
                var blockViewProj = blockModel * viewProjection;

                foreach (var pooled in visibleBuildings.Values)
                {
                    pooled.Reset();
                    buildingGroupPool.Push(pooled);
                }
                visibleBuildings.Clear();
                foreach (var (portal, vao, _, count) in block.Portals)
                {
                    if (skipCells != null && skipCells.Contains(portal.OtherCellId))
                        continue;

                    var dist = Vector3.Dot(viewerInBlock, portal.PlaneNormal) + portal.PlaneD;
                    if (portal.OutgoingFromPositiveSide ? dist <= PlaneBand : dist >= -PlaneBand)
                        continue;

                    var clippedPoly = PortalVisibility.ProjectPolygonVerticesNdc(portal.WorldVertices, in blockViewProj);
                    var clipped = clippedPoly != null ? PortalVisibility.BoundsOfPolygon(clippedPoly) : ScreenRect.Empty;
                    if (clipped.IsEmpty)
                        continue;

                    var vis = PortalVisibility.ComputeFromEntry(
                        block.Scene.Cells,
                        block.Scene.BlockPrefix,
                        portal.OtherCellId,
                        portal.OtherPortalIndex,
                        portal.StabCells,
                        clipped,
                        viewerInBlock,
                        in blockViewProj,
                        clippedPoly);
                    if (vis.VisibleCells.Count == 0)
                        continue;

                    if (!visibleBuildings.TryGetValue(portal.BuildingIndex, out var group))
                    {
                        group = buildingGroupPool.Count > 0 ? buildingGroupPool.Pop() : new BuildingPortalGroup();
                        visibleBuildings[portal.BuildingIndex] = group;
                    }

                    group.Portals.Add((vao, count, clipped));
                    group.UnionClip = group.UnionClip.Union(clipped);
                    foreach (var (cellId, rect) in vis.VisibleCells)
                    {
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
                    if (++stencilRef > 255)
                    {
                        gl.Disable(EnableCap.ScissorTest);
                        gl.StencilMask(0xFF);
                        gl.Clear(ClearBufferMask.StencilBufferBit);
                        stencilRef = 1;
                    }

                    usedStencil = true;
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

                    Func<uint, bool> buildingCellFilter = buildingPvs != null
                        ? cellId => cellId != 0 && buildingPvs.Contains(cellId)
                        : cellId => cellId != 0 && group.CellRects.ContainsKey(cellId);
                    Begin(viewProjection, Vector3.Zero, indoorSky, false, false, pvsLights, includeViewerLight: true, cameraOrigin: cameraOrigin, viewerLightOrigin: viewerLightPos, visibleCellFilter: buildingCellFilter);
                    gl.Enable(EnableCap.StencilTest);
                    gl.Enable(EnableCap.ScissorTest);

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

                    // Pass C: draw portal-clipped interior cells and indoor objects once inside the building's stenciled openings.
                    gl.ColorMask(true, true, true, true);
                    gl.DepthFunc(DepthFunction.Lequal);
                    gl.Enable(EnableCap.CullFace);
                    gl.CullFace(TriangleFace.Back);
                    InvalidateDrawState();

                    for (var i = group.CellOrder.Count - 1; i >= 0; i--)
                    {
                        var cellId = group.CellOrder[i];
                        if (!block.Cells.TryGetValue(cellId, out var cell))
                            continue;

                        ApplyScissor(group.CellRects[cellId], viewportW, viewportH);
                        if (cell.OpaqueDraws.Count > 0)
                        {
                            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&blockModel);
                            DrawList(cell.OpaqueDraws, false, null);
                        }
                        DrawDynamic(cell.DynamicObjects, false);
                    }

                    ApplyScissor(group.UnionClip, viewportW, viewportH);
                    var bldgOffset = cameraOrigin.BlockOffset(bx, by);
                    Func<AnimatedObject, bool> portalAnimFilter = obj =>
                        obj.Indoor && obj.CellId != 0
                        && TryResolveIndoorObjectRect(obj, ResolveAnimatedOrigin(obj), block.Scene.Cells, block.Scene.BlockPrefix, bldgOffset, group.CellRects, out _);
                    DrawAnimatedList(staticAnimatedObjects, false, portalAnimFilter);
                    DrawAnimatedList(animatedObjects, false, portalAnimFilter);

                    gl.Enable(EnableCap.Blend);
                    gl.DepthMask(false);
                    InvalidateDrawState();
                    for (var i = group.CellOrder.Count - 1; i >= 0; i--)
                    {
                        var cellId = group.CellOrder[i];
                        if (!block.Cells.TryGetValue(cellId, out var cell))
                            continue;

                        ApplyScissor(group.CellRects[cellId], viewportW, viewportH);
                        if (cell.TranslucentDraws.Count > 0)
                        {
                            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&blockModel);
                            DrawList(cell.TranslucentDraws, true, null);
                        }
                        DrawDynamic(cell.DynamicObjects, true);
                    }

                    ApplyScissor(group.UnionClip, viewportW, viewportH);
                    DrawAnimatedList(staticAnimatedObjects, true, portalAnimFilter);
                    DrawAnimatedList(animatedObjects, true, portalAnimFilter);
                    gl.DepthMask(true);
                    gl.Disable(EnableCap.Blend);
                    gl.Disable(EnableCap.CullFace);

                    if (indoorEmitters != null)
                        RenderParticles(indoorEmitters, viewProjection, Vector3.Zero, indoorSky, false, e => e.Indoor && e.CellId != 0 && group.CellRects.ContainsKey(e.CellId), pvsLights, cameraOrigin, viewerLightPos, buildingCellFilter);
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

        private void ApplyScissor(in ScreenRect rect, int viewportW, int viewportH)
        {
            var x0 = Math.Clamp((int)MathF.Floor((rect.MinX * 0.5f + 0.5f) * viewportW) - 1, 0, viewportW);
            var y0 = Math.Clamp((int)MathF.Floor((rect.MinY * 0.5f + 0.5f) * viewportH) - 1, 0, viewportH);
            var x1 = Math.Clamp((int)MathF.Ceiling((rect.MaxX * 0.5f + 0.5f) * viewportW) + 1, 0, viewportW);
            var y1 = Math.Clamp((int)MathF.Ceiling((rect.MaxY * 0.5f + 0.5f) * viewportH) + 1, 0, viewportH);
            gl.Scissor(x0, y0, (uint)Math.Max(0, x1 - x0), (uint)Math.Max(0, y1 - y0));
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

            if (sceneCells != null && sceneCells.ContainsKey(obj.CellId))
            {
                var originInScene = cameraRelOrigin - sceneBlockOffset;
                var (sphereCenter, sphereRadius) = obj.GetSelectionSphere(originInScene);
                PortalVisibility.CollectShadowCells(sceneCells, blockPrefix, obj.CellId, sphereCenter, MathF.Max(0.5f, sphereRadius), shadowCellScratch);
                for (var i = 0; i < shadowCellScratch.Count; i++)
                    if (cellRects.TryGetValue(shadowCellScratch[i], out var shadowRect))
                    {
                        matched = true;
                        rect = rect.Union(shadowRect);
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
                translucentAnimatedScratch.Sort((a, b) => b.DistSq.CompareTo(a.DistSq));
                for (var i = 0; i < translucentAnimatedScratch.Count; i++)
                {
                    var (obj, origin, _) = translucentAnimatedScratch[i];
                    if (obj.CellId != 0 && TryResolveIndoorObjectRect(obj, origin, sceneCells, blockPrefix, sceneBlockOffset, cellRects, out var rect) && !rect.IsEmpty)
                    {
                        gl.Enable(EnableCap.ScissorTest);
                        ApplyScissor(rect, viewportW, viewportH);
                    }
                    else
                        gl.Disable(EnableCap.ScissorTest);

                    DrawAnimatedObject(obj, origin, obj.WorldOrientation, true);
                }
            }
            else
            {
                foreach (var obj in objects)
                {
                    var origin = ResolveAnimatedOrigin(obj);
                    if (!TryResolveIndoorObjectRect(obj, origin, sceneCells, blockPrefix, sceneBlockOffset, cellRects, out var rect))
                        continue;

                    if (obj.CellId != 0 && !rect.IsEmpty)
                    {
                        gl.Enable(EnableCap.ScissorTest);
                        ApplyScissor(rect, viewportW, viewportH);
                    }
                    else
                        gl.Disable(EnableCap.ScissorTest);

                    DrawAnimatedObject(obj, origin, obj.WorldOrientation, false);
                }
            }

            var identity = Matrix4x4.Identity;
            gl.UniformMatrix4(uModelLoc, 1, false, (float*)&identity);
            gl.Uniform2(uUvOffsetLoc, 0f, 0f);
            gl.Uniform1(uForceFarDepthLoc, 0);
        }
    }
}
