using System;
using System.Collections.Generic;
using System.Numerics;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// Normalized device coordinate rectangle ([-1, 1] on X and Y) used for portal-clipped view windows.
    /// </summary>
    public readonly struct ScreenRect
    {
        public float MinX { get; init; }
        public float MinY { get; init; }
        public float MaxX { get; init; }
        public float MaxY { get; init; }

        public static ScreenRect Full => new ScreenRect { MinX = -1f, MinY = -1f, MaxX = 1f, MaxY = 1f };

        public static ScreenRect Empty => new ScreenRect { MinX = 1f, MinY = 1f, MaxX = -1f, MaxY = -1f };

        public bool IsEmpty => MinX >= MaxX || MinY >= MaxY;

        public ScreenRect Intersect(in ScreenRect other)
        {
            var minX = MathF.Max(MinX, other.MinX);
            var minY = MathF.Max(MinY, other.MinY);
            var maxX = MathF.Min(MaxX, other.MaxX);
            var maxY = MathF.Min(MaxY, other.MaxY);
            return minX < maxX && minY < maxY
                ? new ScreenRect { MinX = minX, MinY = minY, MaxX = maxX, MaxY = maxY }
                : Empty;
        }

        public ScreenRect Union(in ScreenRect other)
        {
            if (IsEmpty)
                return other;
            if (other.IsEmpty)
                return this;

            return new ScreenRect
            {
                MinX = MathF.Min(MinX, other.MinX),
                MinY = MathF.Min(MinY, other.MinY),
                MaxX = MathF.Max(MaxX, other.MaxX),
                MaxY = MathF.Max(MaxY, other.MaxY)
            };
        }

        public bool Contains(in ScreenRect other, float epsilon = 1e-4f)
        {
            if (other.IsEmpty)
                return true;
            if (IsEmpty)
                return false;

            return other.MinX >= MinX - epsilon && other.MinY >= MinY - epsilon
                && other.MaxX <= MaxX + epsilon && other.MaxY <= MaxY + epsilon;
        }
    }

    /// <summary>
    /// One portal opening polygon belonging to an indoor EnvCell, in world space.
    /// </summary>
    public sealed class IndoorPortalPoly
    {
        public int PortalIndex;
        public ushort OtherCellIndex;
        public int OtherPortalIndex;
        public bool ExactMatch;

        /// <summary>
        /// True when PortalFlags.PortalSide (bit 1) is set: outgoing when the viewer lies on the positive side of the polygon plane.
        /// </summary>
        public bool OutgoingFromPositiveSide;

        /// <summary>
        /// True when all cell-local vertices lie on a ±12 m cell boundary plane (skipped by retail D3DPolyRender::DrawPortalPolyInternal).
        /// </summary>
        public bool IsCellBoundaryDummy;
        public Vector3[] WorldVertices;
        public Vector3 PlaneNormal;
        public float PlaneD;
        public Vector3 Center;

        public bool IsOutdoorExit => OtherCellIndex < 0x0100 || OtherCellIndex == 0xFFFF;
    }

    /// <summary>
    /// One exterior doorway/window portal opening on a landblock building (extracted from the building model's DrawingBSP BSPPortal nodes).
    /// </summary>
    public sealed class OutdoorBuildingPortal
    {
        public int BuildingIndex;
        public int PortalIndex;
        public uint OtherCellId;
        public int OtherPortalIndex;
        public bool ExactMatch;
        public bool OutgoingFromPositiveSide;
        public HashSet<uint> StabCells;
        public Vector3[] WorldVertices;
        public Vector3 PlaneNormal;
        public float PlaneD;
        public Vector3 Center;
    }

    /// <summary>
    /// Resident building portal openings and reachable interior EnvCells for one outdoor landblock, drawn through stencil-masked doorway portals.
    /// </summary>
    public sealed class BlockBuildingScene
    {
        public uint BlockPrefix;
        public List<OutdoorBuildingPortal> Portals = new List<OutdoorBuildingPortal>();
        public Dictionary<uint, IndoorCellData> Cells = new Dictionary<uint, IndoorCellData>();
    }

    /// <summary>
    /// Static world or EnvCell object placement whose SetupModel carries a persistent DefaultScript (e.g. torches, hearths, lanterns, fountains).
    /// </summary>
    public sealed class StaticScriptPlacement
    {
        public uint ScriptId;
        public uint SoundTableId;
        public Vector3 Origin;
        public Quaternion Orientation;
        public bool Indoor;
        public uint CellId;
        public (Vector3 Origin, Quaternion Orientation)[] PartPoses;
    }

    /// <summary>
    /// Built geometry, dynamic objects, static point lights, scripts, animated statics, and portal openings for one indoor EnvCell.
    /// </summary>
    public sealed class IndoorCellData
    {
        public uint CellId;
        public bool SeenOutside;
        public Vector3 Origin;
        public List<ObjectDraw> Draws = new List<ObjectDraw>();
        public List<DynamicObject> DynamicObjects = new List<DynamicObject>();
        public List<PointLight> Lights = new List<PointLight>();
        public List<IndoorPortalPoly> Portals = new List<IndoorPortalPoly>();
        public List<AnimatedObject> AnimatedObjects = new List<AnimatedObject>();
        public List<StaticScriptPlacement> StaticScripts = new List<StaticScriptPlacement>();
    }

    /// <summary>
    /// Resident indoor scene rooted at the viewer's current EnvCell plus its PVS candidate cells.
    /// </summary>
    public sealed class IndoorScene
    {
        public uint RootCellId;
        public uint BlockPrefix;
        public bool RootSeenOutside;
        public Vector3 RootOrigin;
        public Dictionary<uint, IndoorCellData> Cells = new Dictionary<uint, IndoorCellData>();
    }

    /// <summary>
    /// Result of retail-style portal-clipped visibility traversal from the viewer's indoor cell (PView::ConstructView / ClipPortals).
    /// </summary>
    public sealed class PortalVisibilityResult
    {
        public List<(uint CellId, ScreenRect ViewRect)> VisibleCells { get; } = new List<(uint, ScreenRect)>();
        public bool SeesOutside { get; set; }
        public ScreenRect OutdoorViewRect { get; set; } = ScreenRect.Empty;
        public List<(uint CellId, IndoorPortalPoly Portal, ScreenRect ClipRect)> VisibleOutsidePortals { get; } = new List<(uint, IndoorPortalPoly, ScreenRect)>();

        public void Reset()
        {
            VisibleCells.Clear();
            SeesOutside = false;
            OutdoorViewRect = ScreenRect.Empty;
            VisibleOutsidePortals.Clear();
        }

        public bool ContainsCell(uint cellId)
        {
            for (var i = 0; i < VisibleCells.Count; i++)
                if (VisibleCells[i].CellId == cellId)
                    return true;
            return false;
        }
    }

    /// <summary>
    /// Retail PView::ConstructView (0x5A68C0) + ClipPortals (0x5A6630) + OtherPortalClip (0x5A6510) + AdjustDrawList/AdjustCellPlace
    /// convex-polygon portal-clipped indoor visibility solver and cross-cell shadow object query.
    /// </summary>
    public static class PortalVisibility
    {
        private const float PlaneBand = 0.0002f;
        private const float NearClipW = 1e-4f;
        private const float MinClipPolyArea = 1e-6f;
        private const int MaxTraversalDepth = 24;

        private sealed class Workspace
        {
            public readonly List<uint> CellOrder = new List<uint>(32);
            public readonly Dictionary<uint, ScreenRect> CellViews = new Dictionary<uint, ScreenRect>(32);
            public readonly Dictionary<uint, HashSet<uint>> InEdges = new Dictionary<uint, HashSet<uint>>(32);
            public readonly Stack<HashSet<uint>> EdgeSetPool = new Stack<HashSet<uint>>(32);
            public readonly HashSet<uint> AdjustVisited = new HashSet<uint>(32);
            public readonly Dictionary<(uint CellId, int PortalIndex), ScreenRect> ExpandedPortals = new Dictionary<(uint, int), ScreenRect>(64);
            public readonly PriorityQueue<(uint CellId, int EntryPortal, int PolyStart, int PolyCount, ScreenRect View, int Depth), (float DistSq, int Seq)> Pending = new();
            public readonly List<Vector2> PolyArena = new List<Vector2>(256);
            public Vector4[] ClipBuf = new Vector4[64];
            public Vector4[] NearBuf = new Vector4[64];
            public Vector2[] NdcBuf = new Vector2[64];
            public Vector2[] WorkA = new Vector2[64];
            public Vector2[] WorkB = new Vector2[64];
            public Vector2[] ProjBuf = new Vector2[64];

            public void Reset()
            {
                CellOrder.Clear();
                CellViews.Clear();
                foreach (var set in InEdges.Values)
                {
                    set.Clear();
                    EdgeSetPool.Push(set);
                }
                InEdges.Clear();
                AdjustVisited.Clear();
                ExpandedPortals.Clear();
                Pending.Clear();
                PolyArena.Clear();
            }

            public (int Start, int Count) PushPolygon(ReadOnlySpan<Vector2> poly)
            {
                var start = PolyArena.Count;
                for (var i = 0; i < poly.Length; i++)
                    PolyArena.Add(poly[i]);
                return (start, poly.Length);
            }

            public static void EnsureCapacity<T>(ref T[] buf, int needed)
            {
                if (buf.Length < needed)
                    buf = new T[Math.Max(needed, buf.Length * 2)];
            }
        }

        [ThreadStatic]
        private static Workspace threadWorkspace;

        private static Workspace GetWorkspace() => threadWorkspace ??= new Workspace();

        private static readonly Vector2[] FullNdcQuad =
        [
            new Vector2(-1f, -1f),
            new Vector2(1f, -1f),
            new Vector2(1f, 1f),
            new Vector2(-1f, 1f)
        ];

        public static PortalVisibilityResult Compute(IndoorScene scene, Vector3 eye, in Matrix4x4 viewProjection)
        {
            var result = new PortalVisibilityResult();
            Compute(scene, eye, in viewProjection, result);
            return result;
        }

        public static void Compute(IndoorScene scene, Vector3 eye, in Matrix4x4 viewProjection, PortalVisibilityResult result)
        {
            result.Reset();
            if (scene == null || !scene.Cells.TryGetValue(scene.RootCellId, out _))
                return;

            var ws = GetWorkspace();
            ws.Reset();
            var (rootStart, rootCount) = ws.PushPolygon(FullNdcQuad);
            TraversePortals(ws, scene.Cells, scene.BlockPrefix, scene.RootCellId, -1, null, ScreenRect.Full, rootStart, rootCount, eye, in viewProjection, result);

            // Open-air SeenOutside cells (courtyards/balconies) with no explicit outdoor portal polygons still see the landscape.
            if (scene.RootSeenOutside && !result.SeesOutside)
            {
                var hasAnyOutdoorPortal = false;
                foreach (var cell in scene.Cells.Values)
                {
                    foreach (var p in cell.Portals)
                        if (p.IsOutdoorExit)
                        {
                            hasAnyOutdoorPortal = true;
                            break;
                        }
                    if (hasAnyOutdoorPortal)
                        break;
                }

                if (!hasAnyOutdoorPortal)
                {
                    result.SeesOutside = true;
                    result.OutdoorViewRect = ScreenRect.Full;
                }
            }
        }

        /// <summary>
        /// Computes portal-clipped indoor cell visibility starting from a building's exterior doorway/window opening.
        /// </summary>
        public static PortalVisibilityResult ComputeFromEntry(
            IReadOnlyDictionary<uint, IndoorCellData> cells,
            uint blockPrefix,
            uint entryCellId,
            int entryPortalIndex,
            IReadOnlySet<uint> allowedCells,
            ScreenRect entryView,
            Vector3 eye,
            in Matrix4x4 viewProjection,
            Vector2[] entryPolygon = null)
        {
            var result = new PortalVisibilityResult();
            if (cells == null || entryView.IsEmpty || !cells.ContainsKey(entryCellId))
                return result;

            var ws = GetWorkspace();
            ws.Reset();
            int rootStart, rootCount;
            if (entryPolygon != null && entryPolygon.Length >= 3)
                (rootStart, rootCount) = ws.PushPolygon(entryPolygon);
            else
            {
                Span<Vector2> rectPoly = stackalloc Vector2[4];
                rectPoly[0] = new Vector2(entryView.MinX, entryView.MinY);
                rectPoly[1] = new Vector2(entryView.MaxX, entryView.MinY);
                rectPoly[2] = new Vector2(entryView.MaxX, entryView.MaxY);
                rectPoly[3] = new Vector2(entryView.MinX, entryView.MaxY);
                (rootStart, rootCount) = ws.PushPolygon(rectPoly);
            }

            TraversePortals(ws, cells, blockPrefix, entryCellId, entryPortalIndex, allowedCells, entryView, rootStart, rootCount, eye, in viewProjection, result);
            return result;
        }

        /// <summary>
        /// Zero-allocation exterior doorway/window projection + sub-pixel cull + indoor portal traversal into <paramref name="result"/>.
        /// </summary>
        public static bool ComputeFromOutdoorPortal(
            IReadOnlyDictionary<uint, IndoorCellData> cells,
            uint blockPrefix,
            OutdoorBuildingPortal portal,
            Vector3 eye,
            in Matrix4x4 viewProjection,
            int viewportW,
            int viewportH,
            PortalVisibilityResult result,
            out ScreenRect entryClip)
        {
            result.Reset();
            entryClip = ScreenRect.Empty;
            if (cells == null || portal == null || portal.WorldVertices == null || portal.WorldVertices.Length < 3 || !cells.ContainsKey(portal.OtherCellId))
                return false;

            var ws = GetWorkspace();
            ws.Reset();
            var polyCount = ProjectPolygonVerticesNdcInto(ws, portal.WorldVertices, in viewProjection, out var polyBuf);
            if (polyCount < 3)
                return false;

            entryClip = BoundsOfPolygon(polyBuf.AsSpan(0, polyCount));
            if (entryClip.IsEmpty)
                return false;

            // Lossless sub-pixel cull: an opening narrower or shorter than half a pixel covers no framebuffer pixels.
            if ((entryClip.MaxX - entryClip.MinX) * 0.5f * viewportW < 0.5f || (entryClip.MaxY - entryClip.MinY) * 0.5f * viewportH < 0.5f)
                return false;

            var (rootStart, rootCount) = ws.PushPolygon(polyBuf.AsSpan(0, polyCount));
            TraversePortals(ws, cells, blockPrefix, portal.OtherCellId, portal.OtherPortalIndex, portal.StabCells, entryClip, rootStart, rootCount, eye, in viewProjection, result);
            return result.VisibleCells.Count > 0;
        }

        /// <summary>
        /// Traverses from an outdoor doorway portal using the full viewport when the camera eye straddles the doorway threshold plane.
        /// </summary>
        public static bool ComputeFromStraddledOutdoorPortal(
            IReadOnlyDictionary<uint, IndoorCellData> cells,
            uint blockPrefix,
            OutdoorBuildingPortal portal,
            Vector3 eye,
            in Matrix4x4 viewProjection,
            PortalVisibilityResult result)
        {
            result.Reset();
            if (cells == null || portal == null || !cells.ContainsKey(portal.OtherCellId))
                return false;

            var ws = GetWorkspace();
            ws.Reset();
            var (rootStart, rootCount) = ws.PushPolygon(FullNdcQuad);
            TraversePortals(ws, cells, blockPrefix, portal.OtherCellId, portal.OtherPortalIndex, portal.StabCells, ScreenRect.Full, rootStart, rootCount, eye, in viewProjection, result);
            return result.VisibleCells.Count > 0;
        }

        /// <summary>
        /// Retail CPhysicsObj/CShadowObj cross-cell shadow admission: finds adjacent indoor cells whose connecting portal opening
        /// intersects the object's bounding sphere so doorway-straddling objects render and pick seamlessly from either cell.
        /// </summary>
        public static void CollectShadowCells(
            IReadOnlyDictionary<uint, IndoorCellData> cells,
            uint blockPrefix,
            uint primaryCellId,
            Vector3 sphereCenterInScene,
            float boundingRadius,
            List<uint> shadowCellIds)
        {
            shadowCellIds.Clear();
            if (cells == null || primaryCellId == 0 || boundingRadius <= 0f || !cells.TryGetValue(primaryCellId, out var primaryCell))
                return;

            var radiusSq = boundingRadius * boundingRadius;
            for (var i = 0; i < primaryCell.Portals.Count; i++)
            {
                var portal = primaryCell.Portals[i];
                if (portal.IsOutdoorExit || portal.WorldVertices == null || portal.WorldVertices.Length < 3)
                    continue;

                var signedDist = Vector3.Dot(sphereCenterInScene, portal.PlaneNormal) + portal.PlaneD;
                var absDist = MathF.Abs(signedDist);
                if (absDist > boundingRadius)
                    continue;

                var sliceRadiusSq = MathF.Max(0f, radiusSq - signedDist * signedDist);
                var projected = sphereCenterInScene - portal.PlaneNormal * signedDist;
                if (!IsPointWithinPolygonDistanceSq(projected, portal.WorldVertices, portal.PlaneNormal, sliceRadiusSq))
                    continue;

                var otherCellId = blockPrefix | portal.OtherCellIndex;
                if (otherCellId != primaryCellId && cells.ContainsKey(otherCellId) && !shadowCellIds.Contains(otherCellId))
                    shadowCellIds.Add(otherCellId);
            }
        }

        public static bool IsPointWithinPolygonDistanceSq(Vector3 pointOnPlane, Vector3[] vertices, Vector3 planeNormal, float maxDistSq)
        {
            var n = vertices.Length;
            var allNonNeg = true;
            var allNonPos = true;
            var minEdgeDistSq = float.PositiveInfinity;

            for (var i = 0; i < n; i++)
            {
                var a = vertices[i];
                var b = vertices[(i + 1) % n];
                var edge = b - a;
                var toP = pointOnPlane - a;
                var side = Vector3.Dot(Vector3.Cross(edge, toP), planeNormal);
                if (side < -1e-4f)
                    allNonNeg = false;
                if (side > 1e-4f)
                    allNonPos = false;

                var edgeLenSq = edge.LengthSquared();
                var t = edgeLenSq > 1e-8f ? Math.Clamp(Vector3.Dot(toP, edge) / edgeLenSq, 0f, 1f) : 0f;
                var closest = a + edge * t;
                var dSq = Vector3.DistanceSquared(pointOnPlane, closest);
                if (dSq < minEdgeDistSq)
                    minEdgeDistSq = dSq;
            }

            return allNonNeg || allNonPos || minEdgeDistSq <= maxDistSq;
        }

        private static void TraversePortals(
            Workspace ws,
            IReadOnlyDictionary<uint, IndoorCellData> cells,
            uint blockPrefix,
            uint rootCellId,
            int rootEntryPortal,
            IReadOnlySet<uint> allowedCells,
            ScreenRect rootView,
            int rootPolyStart,
            int rootPolyCount,
            Vector3 eye,
            in Matrix4x4 viewProjection,
            PortalVisibilityResult result)
        {
            var cellOrder = ws.CellOrder;
            var cellViews = ws.CellViews;
            var inEdges = ws.InEdges;
            var adjustVisited = ws.AdjustVisited;
            var expandedPortals = ws.ExpandedPortals;
            var pending = ws.Pending;
            var seq = 0;

            cellOrder.Add(rootCellId);
            cellViews[rootCellId] = rootView;
            pending.Enqueue((rootCellId, rootEntryPortal, rootPolyStart, rootPolyCount, rootView, 0), (0f, seq++));

            while (pending.Count > 0)
            {
                var (cellId, entryPortal, viewPolyStart, viewPolyCount, view, depth) = pending.Dequeue();
                if (depth >= MaxTraversalDepth || !cells.TryGetValue(cellId, out var cell))
                    continue;

                var portals = cell.Portals;
                for (var pi = 0; pi < portals.Count; pi++)
                {
                    var portal = portals[pi];
                    if (portal.PortalIndex == entryPortal || portal.WorldVertices == null || portal.WorldVertices.Length < 3)
                        continue;

                    // Retail portal plane classification (0x5A5C80): in-plane band leaves either side eligible.
                    // At depth 0 (viewer root cell), allow a wider threshold so crossing a doorway never drops the outgoing portal before ViewerCellId updates.
                    var dist = Vector3.Dot(eye, portal.PlaneNormal) + portal.PlaneD;
                    var band = depth == 0 ? 0.45f : PlaneBand;
                    if (portal.OutgoingFromPositiveSide)
                    {
                        if (dist < -band)
                            continue;
                    }
                    else
                    {
                        if (dist > band)
                            continue;
                    }

                    var portalPolyCount = ProjectPolygonVerticesNdcInto(ws, portal.WorldVertices, in viewProjection, out var portalPolyBuf);
                    if (portalPolyCount < 3)
                        continue;

                    // Copy view polygon slice from PolyArena into WorkA/Clip and clip against portalPolyBuf.
                    var arenaSpan = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(ws.PolyArena);
                    var clippedCount = ClipConvexPolygonsInto(ws, arenaSpan.Slice(viewPolyStart, viewPolyCount), portalPolyBuf.AsSpan(0, portalPolyCount), out var clippedBuf);
                    if (clippedCount < 3)
                        continue;

                    var clipped = BoundsOfPolygon(clippedBuf.AsSpan(0, clippedCount));
                    if (clipped.IsEmpty)
                        continue;

                    if (portal.IsOutdoorExit)
                    {
                        result.SeesOutside = true;
                        result.OutdoorViewRect = result.OutdoorViewRect.Union(clipped);
                        result.VisibleOutsidePortals.Add((cellId, portal, clipped));
                        continue;
                    }

                    var otherCellId = blockPrefix | portal.OtherCellIndex;
                    if (allowedCells != null && !allowedCells.Contains(otherCellId))
                        continue;
                    if (!cells.TryGetValue(otherCellId, out var otherCell))
                        continue;

                    // Retail PView::OtherPortalClip (0x5A6510): intersect convex polygons with reciprocal opening when ExactMatch is clear.
                    var finalPolyStart = -1;
                    var finalPolyCount = 0;
                    if (!portal.ExactMatch && portal.OtherPortalIndex >= 0)
                    {
                        var otherPortal = FindPortalByIndex(otherCell, portal.OtherPortalIndex);
                        if (otherPortal?.WorldVertices != null && otherPortal.WorldVertices.Length >= 3)
                        {
                            // Stash clippedBuf into PolyArena before reusing workspace scratch buffers for otherPortal projection.
                            var (tmpStart, tmpCount) = ws.PushPolygon(clippedBuf.AsSpan(0, clippedCount));
                            var otherPolyCount = ProjectPolygonVerticesNdcInto(ws, otherPortal.WorldVertices, in viewProjection, out var otherPolyBuf);
                            if (otherPolyCount < 3)
                                continue;
                            arenaSpan = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(ws.PolyArena);
                            clippedCount = ClipConvexPolygonsInto(ws, arenaSpan.Slice(tmpStart, tmpCount), otherPolyBuf.AsSpan(0, otherPolyCount), out clippedBuf);
                            if (clippedCount < 3)
                                continue;
                            clipped = BoundsOfPolygon(clippedBuf.AsSpan(0, clippedCount));
                            if (clipped.IsEmpty)
                                continue;
                        }
                    }

                    // Track expanded views per outgoing portal so re-entering a cell via another portal still traverses its prior entry portal outward.
                    var portalKey = (cellId, portal.PortalIndex);
                    if (expandedPortals.TryGetValue(portalKey, out var prevPortalClip) && prevPortalClip.Contains(clipped))
                        continue;
                    expandedPortals[portalKey] = prevPortalClip.IsEmpty ? clipped : prevPortalClip.Union(clipped);

                    if (!inEdges.TryGetValue(otherCellId, out var preds))
                    {
                        preds = ws.EdgeSetPool.Count > 0 ? ws.EdgeSetPool.Pop() : new HashSet<uint>();
                        inEdges[otherCellId] = preds;
                    }
                    preds.Add(cellId);

                    if (!cellViews.TryGetValue(otherCellId, out var existing))
                    {
                        cellOrder.Add(otherCellId);
                        cellViews[otherCellId] = clipped;
                    }
                    else
                    {
                        cellViews[otherCellId] = existing.Union(clipped);
                        // Retail PView::FixCellList / AdjustCellPlace (0x5A4E90 / 0x5A5010): keep cellId ahead of otherCellId so reverse draw renders otherCellId behind cellId.
                        adjustVisited.Clear();
                        AdjustCellOrder(cellOrder, inEdges, otherCellId, cellId, adjustVisited);
                    }

                    (finalPolyStart, finalPolyCount) = ws.PushPolygon(clippedBuf.AsSpan(0, clippedCount));
                    var portalDistSq = Vector3.DistanceSquared(eye, portal.Center);
                    pending.Enqueue((otherCellId, portal.OtherPortalIndex, finalPolyStart, finalPolyCount, clipped, depth + 1), (portalDistSq, seq++));
                }
            }

            for (var i = 0; i < cellOrder.Count; i++)
            {
                var cellId = cellOrder[i];
                result.VisibleCells.Add((cellId, cellViews[cellId]));
            }
        }

        private static void AdjustCellOrder(
            List<uint> cellOrder,
            Dictionary<uint, HashSet<uint>> inEdges,
            uint cellInList,
            uint newCell,
            HashSet<uint> visited)
        {
            if (cellInList == newCell || !visited.Add(newCell))
                return;

            var idxInList = cellOrder.IndexOf(cellInList);
            var idxNew = cellOrder.IndexOf(newCell);
            if (idxInList < 0 || idxNew < 0 || idxNew <= idxInList)
                return;

            cellOrder.RemoveAt(idxNew);
            cellOrder.Insert(idxInList, newCell);

            if (inEdges.TryGetValue(newCell, out var preds))
                foreach (var pred in preds)
                    AdjustCellOrder(cellOrder, inEdges, newCell, pred, visited);
        }

        private static IndoorPortalPoly FindPortalByIndex(IndoorCellData cell, int portalIndex)
        {
            for (var i = 0; i < cell.Portals.Count; i++)
                if (cell.Portals[i].PortalIndex == portalIndex)
                    return cell.Portals[i];
            return null;
        }

        /// <summary>
        /// Computes polygon plane normal and D using retail's winding normal and negative average vertex projection (0x539110).
        /// </summary>
        public static (Vector3 Normal, float D, Vector3 Center) ComputePortalPlane(Vector3[] vertices)
        {
            var normal = Vector3.Zero;
            var center = Vector3.Zero;
            var n = vertices.Length;
            for (var i = 0; i < n; i++)
            {
                var a = vertices[i];
                var b = vertices[(i + 1) % n];
                center += a;
                normal += Vector3.Cross(a - vertices[0], b - vertices[0]);
            }

            center /= MathF.Max(1, n);
            var lenSq = normal.LengthSquared();
            if (lenSq > 1e-12f)
                normal /= MathF.Sqrt(lenSq);
            else
                normal = Vector3.UnitZ;

            var avgDot = 0f;
            for (var i = 0; i < n; i++)
                avgDot += Vector3.Dot(vertices[i], normal);

            return (normal, -(avgDot / MathF.Max(1, n)), center);
        }

        /// <summary>
        /// Projects a 3D convex portal polygon into NDC, clipping edges crossing the camera near plane (w = NearClipW) first.
        /// </summary>
        public static ScreenRect ProjectPolygonNdc(Vector3[] vertices, in Matrix4x4 viewProjection)
        {
            var ws = GetWorkspace();
            var count = ProjectPolygonVerticesNdcInto(ws, vertices, in viewProjection, out var buf);
            return count >= 3 ? BoundsOfPolygon(buf.AsSpan(0, count)) : ScreenRect.Empty;
        }

        /// <summary>
        /// Projects a 3D convex polygon to a 2D NDC convex polygon clipped against the near plane and NDC viewport [-1, 1]^2.
        /// </summary>
        public static Vector2[] ProjectPolygonVerticesNdc(Vector3[] vertices, in Matrix4x4 viewProjection)
        {
            var ws = GetWorkspace();
            var count = ProjectPolygonVerticesNdcInto(ws, vertices, in viewProjection, out var buf);
            if (count < 3)
                return null;

            var result = new Vector2[count];
            buf.AsSpan(0, count).CopyTo(result);
            return result;
        }

        private static int ProjectPolygonVerticesNdcInto(Workspace ws, Vector3[] vertices, in Matrix4x4 viewProjection, out Vector2[] output)
        {
            output = null;
            if (vertices == null || vertices.Length < 3)
                return 0;

            var count = vertices.Length;
            Workspace.EnsureCapacity(ref ws.ClipBuf, count);
            Workspace.EnsureCapacity(ref ws.NearBuf, count * 2 + 2);
            var clip = ws.ClipBuf;
            for (var i = 0; i < count; i++)
                clip[i] = Vector4.Transform(new Vector4(vertices[i], 1f), viewProjection);

            var nearClipped = ws.NearBuf;
            var nearCount = 0;
            for (var i = 0; i < count; i++)
            {
                var a = clip[i];
                var b = clip[(i + 1) % count];
                var aIn = a.W >= NearClipW;
                var bIn = b.W >= NearClipW;

                if (aIn)
                    nearClipped[nearCount++] = a;

                if (aIn != bIn)
                {
                    var t = (NearClipW - a.W) / (b.W - a.W);
                    nearClipped[nearCount++] = Vector4.Lerp(a, b, t);
                }
            }

            if (nearCount < 3)
                return 0;

            Workspace.EnsureCapacity(ref ws.NdcBuf, nearCount);
            var ndc = ws.NdcBuf;
            var anyInDepth = false;
            for (var i = 0; i < nearCount; i++)
            {
                var invW = 1f / nearClipped[i].W;
                ndc[i] = new Vector2(nearClipped[i].X * invW, nearClipped[i].Y * invW);
                if (nearClipped[i].Z * invW <= 1f)
                    anyInDepth = true;
            }

            if (!anyInDepth)
                return 0;

            var outCount = ClipConvexPolygonsInto(ws, ndc.AsSpan(0, nearCount), FullNdcQuad, out var clipped);
            if (outCount < 3)
                return 0;

            Workspace.EnsureCapacity(ref ws.ProjBuf, outCount);
            clipped.AsSpan(0, outCount).CopyTo(ws.ProjBuf);
            output = ws.ProjBuf;
            return outCount;
        }

        /// <summary>
        /// Clips a 2D convex subject polygon against a 2D convex clip polygon (Sutherland-Hodgman, winding-agnostic).
        /// </summary>
        public static Vector2[] ClipConvexPolygonsNdc(IReadOnlyList<Vector2> subject, IReadOnlyList<Vector2> clip)
        {
            if (subject == null || clip == null || subject.Count < 3 || clip.Count < 3)
                return null;

            var ws = GetWorkspace();
            Workspace.EnsureCapacity(ref ws.NdcBuf, subject.Count);
            for (var i = 0; i < subject.Count; i++)
                ws.NdcBuf[i] = subject[i];

            Span<Vector2> clipSpan = clip.Count <= 32 ? stackalloc Vector2[clip.Count] : new Vector2[clip.Count];
            for (var i = 0; i < clip.Count; i++)
                clipSpan[i] = clip[i];

            var count = ClipConvexPolygonsInto(ws, ws.NdcBuf.AsSpan(0, subject.Count), clipSpan, out var buf);
            if (count < 3)
                return null;

            var result = new Vector2[count];
            buf.AsSpan(0, count).CopyTo(result);
            return result;
        }

        private static int ClipConvexPolygonsInto(Workspace ws, ReadOnlySpan<Vector2> subject, ReadOnlySpan<Vector2> clip, out Vector2[] output)
        {
            output = null;
            if (subject.Length < 3 || clip.Length < 3)
                return 0;

            var clipArea = SignedPolygonArea(clip);
            if (MathF.Abs(clipArea) <= MinClipPolyArea)
                return 0;

            var windingSign = clipArea > 0f ? 1f : -1f;
            var maxVerts = subject.Length + clip.Length + 4;
            Workspace.EnsureCapacity(ref ws.WorkA, maxVerts);
            Workspace.EnsureCapacity(ref ws.WorkB, maxVerts);

            var current = ws.WorkA;
            var next = ws.WorkB;
            subject.CopyTo(current);
            var curCount = subject.Length;

            for (var e = 0; e < clip.Length; e++)
            {
                var c0 = clip[e];
                var c1 = clip[(e + 1) % clip.Length];
                var edge = c1 - c0;
                if (edge.LengthSquared() <= 1e-12f)
                    continue;

                var nextCount = 0;
                var prev = current[curCount - 1];
                var prevDist = ((edge.X * (prev.Y - c0.Y)) - (edge.Y * (prev.X - c0.X))) * windingSign;
                var prevInside = prevDist >= -1e-6f;

                for (var i = 0; i < curCount; i++)
                {
                    var curr = current[i];
                    var currDist = ((edge.X * (curr.Y - c0.Y)) - (edge.Y * (curr.X - c0.X))) * windingSign;
                    var currInside = currDist >= -1e-6f;

                    if (currInside)
                    {
                        if (!prevInside)
                        {
                            var denom = prevDist - currDist;
                            var t = MathF.Abs(denom) > 1e-9f ? Math.Clamp(prevDist / denom, 0f, 1f) : 0f;
                            if (nextCount >= next.Length)
                                Array.Resize(ref next, next.Length * 2);
                            next[nextCount++] = Vector2.Lerp(prev, curr, t);
                        }
                        if (nextCount >= next.Length)
                            Array.Resize(ref next, next.Length * 2);
                        next[nextCount++] = curr;
                    }
                    else if (prevInside)
                    {
                        var denom = prevDist - currDist;
                        var t = MathF.Abs(denom) > 1e-9f ? Math.Clamp(prevDist / denom, 0f, 1f) : 0f;
                        if (nextCount >= next.Length)
                            Array.Resize(ref next, next.Length * 2);
                        next[nextCount++] = Vector2.Lerp(prev, curr, t);
                    }

                    prev = curr;
                    prevDist = currDist;
                    prevInside = currInside;
                }

                if (nextCount < 3)
                    return 0;

                (current, next) = (next, current);
                curCount = nextCount;
            }

            if (MathF.Abs(SignedPolygonArea(current.AsSpan(0, curCount))) <= MinClipPolyArea)
                return 0;

            output = current;
            return curCount;
        }

        public static ScreenRect BoundsOfPolygon(IReadOnlyList<Vector2> poly)
        {
            if (poly == null || poly.Count < 3)
                return ScreenRect.Empty;

            var minX = float.PositiveInfinity;
            var minY = float.PositiveInfinity;
            var maxX = float.NegativeInfinity;
            var maxY = float.NegativeInfinity;
            for (var i = 0; i < poly.Count; i++)
            {
                var p = poly[i];
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
            }

            minX = Math.Clamp(minX, -1f, 1f);
            minY = Math.Clamp(minY, -1f, 1f);
            maxX = Math.Clamp(maxX, -1f, 1f);
            maxY = Math.Clamp(maxY, -1f, 1f);
            return minX < maxX && minY < maxY
                ? new ScreenRect { MinX = minX, MinY = minY, MaxX = maxX, MaxY = maxY }
                : ScreenRect.Empty;
        }

        public static ScreenRect BoundsOfPolygon(ReadOnlySpan<Vector2> poly)
        {
            if (poly.Length < 3)
                return ScreenRect.Empty;

            var minX = float.PositiveInfinity;
            var minY = float.PositiveInfinity;
            var maxX = float.NegativeInfinity;
            var maxY = float.NegativeInfinity;
            for (var i = 0; i < poly.Length; i++)
            {
                var p = poly[i];
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
            }

            minX = Math.Clamp(minX, -1f, 1f);
            minY = Math.Clamp(minY, -1f, 1f);
            maxX = Math.Clamp(maxX, -1f, 1f);
            maxY = Math.Clamp(maxY, -1f, 1f);
            return minX < maxX && minY < maxY
                ? new ScreenRect { MinX = minX, MinY = minY, MaxX = maxX, MaxY = maxY }
                : ScreenRect.Empty;
        }

        private static float SignedPolygonArea(ReadOnlySpan<Vector2> poly)
        {
            var area2 = 0f;
            for (var i = 0; i < poly.Length; i++)
            {
                var a = poly[i];
                var b = poly[(i + 1) % poly.Length];
                area2 += a.X * b.Y - b.X * a.Y;
            }
            return area2 * 0.5f;
        }
    }
}
