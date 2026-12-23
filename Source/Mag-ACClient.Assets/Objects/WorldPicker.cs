using System;
using System.Collections.Generic;
using System.Numerics;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

namespace Mag_ACClient.Assets
{
    /// <summary>
    /// Retail two-tier posed GfxObj ray picker (Render part scorer 0x54D350, CSphere::sphere_intersects_ray 0x5384E0, CPolygon::polygon_hits_ray 0x53A320).
    /// Evaluates every posed part of admitted root objects and their attached children; any exact drawing-polygon hit beats any BSP-sphere fallback.
    /// </summary>
    public static class WorldPicker
    {
        private const float MinRayDot = 0.0002f;
        private const float MinDirLenSq = 0.0002f;

        public sealed class PickCandidateGfx
        {
            public Vector3 SphereCenter;
            public float SphereRadius;
            public GfxObj Gfx;
        }

        private static readonly Dictionary<uint, PickCandidateGfx> GfxCache = new Dictionary<uint, PickCandidateGfx>();

        /// <summary>
        /// Picks the closest world object intersecting the ray (<paramref name="rayOrigin"/>, <paramref name="rayDir"/>).
        /// Returns 0 when nothing is hit. Callers validate UI-hidden flags on the winning ID afterward (canceling rather than falling through).
        /// </summary>
        public static uint Pick(
            Vector3 rayOrigin,
            Vector3 rayDir,
            IEnumerable<(uint ObjectId, AnimatedObject Visual)> candidates,
            Func<AnimatedObject, bool> admissionFilter = null,
            uint excludeObjectId = 0,
            Func<uint, PickCandidateGfx> gfxResolver = null)
        {
            if (candidates == null)
                return 0;

            var resolver = gfxResolver ?? ResolveDatGfx;
            var bestExactId = 0u;
            var bestExactT = float.PositiveInfinity;
            var bestSphereId = 0u;
            var bestSphereT = float.PositiveInfinity;

            foreach (var (objectId, visual) in candidates)
            {
                if (objectId == 0 || objectId == excludeObjectId || visual == null || visual.NoDraw || visual.Sequencer.Hooks.NoDraw)
                    continue;
                if (admissionFilter != null && !admissionFilter(visual))
                    continue;

                TestObjectTree(
                    objectId,
                    visual,
                    visual.WorldOrigin,
                    visual.WorldOrientation,
                    rayOrigin,
                    rayDir,
                    resolver,
                    ref bestExactId,
                    ref bestExactT,
                    ref bestSphereId,
                    ref bestSphereT);
            }

            return bestExactId != 0 ? bestExactId : bestSphereId;
        }

        private static void TestObjectTree(
            uint ownerObjectId,
            AnimatedObject obj,
            Vector3 rootOrigin,
            Quaternion rootOrientation,
            Vector3 rayOrigin,
            Vector3 rayDir,
            Func<uint, PickCandidateGfx> resolver,
            ref uint bestExactId,
            ref float bestExactT,
            ref uint bestSphereId,
            ref float bestSphereT)
        {
            if (obj.NoDraw || obj.Sequencer.Hooks.NoDraw)
                return;

            for (var i = 0; i < obj.Parts.Count; i++)
            {
                var part = obj.Parts[i];
                if (part.GfxId == 0)
                    continue;

                var candidate = resolver(part.GfxId);
                if (candidate == null)
                    continue;

                var model = obj.GetPartWorldMatrix(i, rootOrigin, rootOrientation, obj.Scale);
                if (!Matrix4x4.Invert(model, out var invModel))
                    continue;

                var localOrigin = Vector3.Transform(rayOrigin, invModel);
                var localDir = Vector3.TransformNormal(rayDir, invModel);
                if (localDir.LengthSquared() < MinDirLenSq)
                    continue;

                if (!TryIntersectSphere(localOrigin, localDir, candidate.SphereCenter, candidate.SphereRadius, out var tSphere))
                    continue;

                // Prune any part whose drawing sphere lies farther than an existing exact polygon hit.
                if (tSphere >= bestExactT)
                    continue;

                if (tSphere < bestSphereT)
                {
                    bestSphereT = tSphere;
                    bestSphereId = ownerObjectId;
                }

                if (candidate.Gfx != null && TryIntersectGfxPolygons(localOrigin, localDir, candidate.Gfx, out var tPoly) && tPoly < bestExactT)
                {
                    bestExactT = tPoly;
                    bestExactId = ownerObjectId;
                }
            }

            foreach (var attached in obj.Children)
            {
                var (childOrigin, childRot) = obj.GetChildWorldTransform(attached.Location, rootOrigin, rootOrientation, obj.Scale);
                TestObjectTree(attached.Child.ObjectId != 0 ? attached.Child.ObjectId : ownerObjectId, attached.Child, childOrigin, childRot, rayOrigin, rayDir, resolver, ref bestExactId, ref bestExactT, ref bestSphereId, ref bestSphereT);
            }
        }

        /// <summary>
        /// Retail CSphere::sphere_intersects_ray (0x5384E0): excludes rays starting inside or on the sphere and returns near positive root (or far root if near &lt;= 0).
        /// </summary>
        public static bool TryIntersectSphere(Vector3 rayOrigin, Vector3 rayDir, Vector3 center, float radius, out float t)
        {
            t = 0f;
            if (radius <= 0f)
                return false;

            var a = rayDir.LengthSquared();
            if (a < MinDirLenSq)
                return false;

            var oc = rayOrigin - center;
            var c = oc.LengthSquared() - radius * radius;
            if (c <= 0f)
                return false;

            var b = Vector3.Dot(oc, rayDir);
            var disc = b * b - a * c;
            if (disc < 0f)
                return false;

            var sqrtDisc = MathF.Sqrt(disc);
            var tNear = (-b - sqrtDisc) / a;
            if (tNear > 0f)
            {
                t = tNear;
                return true;
            }

            var tFar = (-b + sqrtDisc) / a;
            if (tFar > 0f)
            {
                t = tFar;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Retail CPolygon::polygon_hits_ray (0x53A320): walks drawing polygons in stored order and returns the first valid hit distance.
        /// </summary>
        public static bool TryIntersectGfxPolygons(Vector3 localOrigin, Vector3 localDir, GfxObj gfx, out float tHit)
        {
            tHit = 0f;
            if (gfx?.Polygons == null || gfx.VertexArray?.Vertices == null)
                return false;

            var verts = gfx.VertexArray.Vertices;
            foreach (var poly in gfx.Polygons.Values)
            {
                var count = poly.VertexIds.Count;
                if (count < 3)
                    continue;

                var v0 = verts[(ushort)poly.VertexIds[0]].Origin;
                var v1 = verts[(ushort)poly.VertexIds[1]].Origin;
                var v2 = verts[(ushort)poly.VertexIds[2]].Origin;
                var normal = Vector3.Cross(v1 - v0, v2 - v0);
                var nLenSq = normal.LengthSquared();
                if (nLenSq < 1e-12f)
                    continue;
                normal /= MathF.Sqrt(nLenSq);

                var denom = Vector3.Dot(localDir, normal);
                // Retail CPolygon::polygon_hits_ray (0x53A320): sides_type != 0 (anything other than Landblock/0) is double-sided.
                var doubleSided = poly.SidesType != CullMode.Landblock;
                if (!doubleSided)
                {
                    if (denom > -MinRayDot)
                        continue;
                }
                else if (MathF.Abs(denom) < MinRayDot)
                    continue;

                var t = Vector3.Dot(v0 - localOrigin, normal) / denom;
                if (t < 0f)
                    continue;

                var hit = localOrigin + localDir * t;
                if (PointInConvexPolygon(hit, normal, poly.VertexIds, verts))
                {
                    tHit = t;
                    return true;
                }
            }

            return false;
        }

        private static bool PointInConvexPolygon(Vector3 point, Vector3 normal, List<short> vertexIds, Dictionary<ushort, SWVertex> verts)
        {
            var n = vertexIds.Count;
            for (var i = 0; i < n; i++)
            {
                var a = verts[(ushort)vertexIds[i]].Origin;
                var b = verts[(ushort)vertexIds[(i + 1) % n]].Origin;
                if (Vector3.Dot(Vector3.Cross(b - a, point - a), normal) < -1e-4f)
                    return false;
            }
            return true;
        }

        private static PickCandidateGfx ResolveDatGfx(uint gfxId)
        {
            if (GfxCache.TryGetValue(gfxId, out var cached))
                return cached;

            if (DatManager.PortalDat == null || !DatManager.PortalDat.AllFiles.ContainsKey(gfxId))
            {
                GfxCache[gfxId] = null;
                return null;
            }

            var gfx = DatManager.PortalDat.ReadFromDat<GfxObj>(gfxId);
            if (gfx.DIDDegrade != 0 && DatManager.PortalDat.AllFiles.ContainsKey(gfx.DIDDegrade))
            {
                var deg = DatManager.PortalDat.ReadFromDat<GfxObjDegradeInfo>(gfx.DIDDegrade);
                if (deg.Degrades.Count > 0 && deg.Degrades[0].Id != 0 && DatManager.PortalDat.AllFiles.ContainsKey(deg.Degrades[0].Id))
                    gfx = DatManager.PortalDat.ReadFromDat<GfxObj>(deg.Degrades[0].Id);
            }

            Vector3 center;
            float radius;
            if (gfx.DrawingBSP?.RootNode?.Sphere is Sphere rootSphere && rootSphere.Radius > 0f)
            {
                center = rootSphere.Origin;
                radius = rootSphere.Radius;
            }
            else
                (center, radius) = ComputeVertexBounds(gfx);

            var entry = new PickCandidateGfx { SphereCenter = center, SphereRadius = radius, Gfx = gfx };
            GfxCache[gfxId] = entry;
            return entry;
        }

        private static (Vector3 Center, float Radius) ComputeVertexBounds(GfxObj gfx)
        {
            if (gfx?.VertexArray?.Vertices == null || gfx.VertexArray.Vertices.Count == 0)
                return (Vector3.Zero, 0f);

            var min = new Vector3(float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity);
            foreach (var v in gfx.VertexArray.Vertices.Values)
            {
                min = Vector3.Min(min, v.Origin);
                max = Vector3.Max(max, v.Origin);
            }
            var center = (min + max) * 0.5f;
            var radius = (max - center).Length();
            return (center, radius);
        }
    }
}
