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

        public bool ContainsCell(uint cellId)
        {
            for (var i = 0; i < VisibleCells.Count; i++)
                if (VisibleCells[i].CellId == cellId)
                    return true;
            return false;
        }
    }

    /// <summary>
    /// Retail PView::ConstructView (0x5A68C0) + ClipPortals (0x5A6630) + OtherPortalClip (0x5A6510) portal-clipped indoor visibility solver.
    /// </summary>
    public static class PortalVisibility
    {
        private const float PlaneBand = 0.0002f;
        private const float NearClipW = 1e-4f;
        private const int MaxTraversalDepth = 24;

        public static PortalVisibilityResult Compute(IndoorScene scene, Vector3 eye, in Matrix4x4 viewProjection)
        {
            if (scene == null || !scene.Cells.TryGetValue(scene.RootCellId, out _))
                return new PortalVisibilityResult();

            var result = TraversePortals(scene.Cells, scene.BlockPrefix, scene.RootCellId, -1, null, ScreenRect.Full, eye, in viewProjection);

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

            return result;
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
            in Matrix4x4 viewProjection)
        {
            if (cells == null || entryView.IsEmpty || !cells.ContainsKey(entryCellId))
                return new PortalVisibilityResult();

            return TraversePortals(cells, blockPrefix, entryCellId, entryPortalIndex, allowedCells, entryView, eye, in viewProjection);
        }

        private static PortalVisibilityResult TraversePortals(
            IReadOnlyDictionary<uint, IndoorCellData> cells,
            uint blockPrefix,
            uint rootCellId,
            int rootEntryPortal,
            IReadOnlySet<uint> allowedCells,
            ScreenRect rootView,
            Vector3 eye,
            in Matrix4x4 viewProjection)
        {
            var result = new PortalVisibilityResult();
            var cellOrder = new List<uint>();
            var cellViews = new Dictionary<uint, ScreenRect>();
            var expandedPortals = new Dictionary<(uint CellId, int PortalIndex), ScreenRect>();
            var pending = new PriorityQueue<(uint CellId, int EntryPortal, ScreenRect View, int Depth), (float DistSq, int Seq)>();
            var seq = 0;

            cellOrder.Add(rootCellId);
            cellViews[rootCellId] = rootView;
            pending.Enqueue((rootCellId, rootEntryPortal, rootView, 0), (0f, seq++));

            while (pending.Count > 0)
            {
                var (cellId, entryPortal, view, depth) = pending.Dequeue();
                if (depth >= MaxTraversalDepth || !cells.TryGetValue(cellId, out var cell))
                    continue;

                foreach (var portal in cell.Portals)
                {
                    if (portal.PortalIndex == entryPortal || portal.WorldVertices == null || portal.WorldVertices.Length < 3)
                        continue;

                    // Retail portal plane classification (0x5A5C80): in-plane band leaves either side eligible.
                    var dist = Vector3.Dot(eye, portal.PlaneNormal) + portal.PlaneD;
                    if (portal.OutgoingFromPositiveSide)
                    {
                        if (dist < -PlaneBand)
                            continue;
                    }
                    else
                    {
                        if (dist > PlaneBand)
                            continue;
                    }

                    var projected = ProjectPolygonNdc(portal.WorldVertices, viewProjection);
                    var clipped = view.Intersect(projected);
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

                    // Retail PView::OtherPortalClip (0x5A6510): intersect with reciprocal opening when ExactMatch is clear.
                    if (!portal.ExactMatch && portal.OtherPortalIndex >= 0)
                    {
                        var otherPortal = FindPortalByIndex(otherCell, portal.OtherPortalIndex);
                        if (otherPortal?.WorldVertices != null && otherPortal.WorldVertices.Length >= 3)
                        {
                            clipped = clipped.Intersect(ProjectPolygonNdc(otherPortal.WorldVertices, viewProjection));
                            if (clipped.IsEmpty)
                                continue;
                        }
                    }

                    // Track expanded views per outgoing portal so re-entering a cell via another portal still traverses its prior entry portal outward.
                    var portalKey = (cellId, portal.PortalIndex);
                    if (expandedPortals.TryGetValue(portalKey, out var prevPortalClip) && prevPortalClip.Contains(clipped))
                        continue;
                    expandedPortals[portalKey] = prevPortalClip.IsEmpty ? clipped : prevPortalClip.Union(clipped);

                    if (!cellViews.TryGetValue(otherCellId, out var existing))
                    {
                        cellOrder.Add(otherCellId);
                        cellViews[otherCellId] = clipped;
                    }
                    else
                    {
                        var united = existing.Union(clipped);
                        cellViews[otherCellId] = united;
                    }

                    var portalDistSq = Vector3.DistanceSquared(eye, portal.Center);
                    pending.Enqueue((otherCellId, portal.OtherPortalIndex, clipped, depth + 1), (portalDistSq, seq++));
                }
            }

            foreach (var cellId in cellOrder)
                result.VisibleCells.Add((cellId, cellViews[cellId]));

            return result;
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
            var count = vertices.Length;
            if (count < 3)
                return ScreenRect.Empty;

            var clip = new List<Vector4>(count + 2);
            for (var i = 0; i < count; i++)
                clip.Add(Vector4.Transform(new Vector4(vertices[i], 1f), viewProjection));

            var clipped = new List<Vector4>(clip.Count + 2);
            for (var i = 0; i < clip.Count; i++)
            {
                var a = clip[i];
                var b = clip[(i + 1) % clip.Count];
                var aIn = a.W >= NearClipW;
                var bIn = b.W >= NearClipW;

                if (aIn)
                    clipped.Add(a);

                if (aIn != bIn)
                {
                    var t = (NearClipW - a.W) / (b.W - a.W);
                    clipped.Add(Vector4.Lerp(a, b, t));
                }
            }

            if (clipped.Count < 3)
                return ScreenRect.Empty;

            var minX = float.PositiveInfinity;
            var minY = float.PositiveInfinity;
            var maxX = float.NegativeInfinity;
            var maxY = float.NegativeInfinity;
            var anyInDepth = false;

            for (var i = 0; i < clipped.Count; i++)
            {
                var invW = 1f / clipped[i].W;
                var x = clipped[i].X * invW;
                var y = clipped[i].Y * invW;
                var z = clipped[i].Z * invW;
                if (z <= 1f)
                    anyInDepth = true;
                if (x < minX)
                    minX = x;
                if (y < minY)
                    minY = y;
                if (x > maxX)
                    maxX = x;
                if (y > maxY)
                    maxY = y;
            }

            if (!anyInDepth)
                return ScreenRect.Empty;

            minX = Math.Clamp(minX, -1f, 1f);
            minY = Math.Clamp(minY, -1f, 1f);
            maxX = Math.Clamp(maxX, -1f, 1f);
            maxY = Math.Clamp(maxY, -1f, 1f);
            return minX < maxX && minY < maxY
                ? new ScreenRect { MinX = minX, MinY = minY, MaxX = maxX, MaxY = maxY }
                : ScreenRect.Empty;
        }
    }
}
