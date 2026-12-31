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
    /// Evaluates the parts the last frame drew, as retail tests each one while drawing it; any exact drawing-polygon hit beats any BSP-sphere fallback.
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
        /// A part of an object with an ID as the last frame drew it: the mesh of its detail level, where it stood, and the opening it was seen through.
        /// </summary>
        public readonly record struct DrawnPart(uint ObjectId, uint GfxId, Matrix4x4 Model, Vector2[] View);

        /// <summary>
        /// Picks the closest drawn object intersecting the ray, which is in the same space as the parts.
        /// Returns 0 when nothing is hit. Callers validate UI-hidden flags on the winning ID afterward (canceling rather than falling through).
        /// </summary>
        public static uint Pick(Vector3 rayOrigin, Vector3 rayDir, IReadOnlyList<DrawnPart> parts, in Matrix4x4 viewProjection, Func<uint, PickCandidateGfx> gfxResolver = null)
        {
            var resolver = gfxResolver ?? ResolveDatGfx;
            var bestExactId = 0u;
            var bestExactT = float.PositiveInfinity;
            var bestSphereId = 0u;
            var bestSphereT = float.PositiveInfinity;

            for (var i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                var candidate = resolver(part.GfxId);
                if (candidate == null || !Matrix4x4.Invert(part.Model, out var invModel))
                    continue;

                var localOrigin = Vector3.Transform(rayOrigin, invModel);
                var localDir = Vector3.TransformNormal(rayDir, invModel);
                if (!TryIntersectSphere(localOrigin, localDir, candidate.SphereCenter, candidate.SphereRadius, out var tSphere))
                    continue;

                // Prune any part whose drawing sphere lies farther than an existing exact polygon hit.
                if (tSphere > bestExactT)
                    continue;

                // retail: Render::viewconeCheck. The cursor itself may be beside the opening the part is seen through.
                // The sphere is scaled by the part's largest axis, its center too.
                var scale = new Vector3(
                    Vector3.TransformNormal(Vector3.UnitX, part.Model).Length(),
                    Vector3.TransformNormal(Vector3.UnitY, part.Model).Length(),
                    Vector3.TransformNormal(Vector3.UnitZ, part.Model).Length());
                var largest = MathF.Max(scale.X, MathF.Max(scale.Y, scale.Z));
                var worldCenter = Vector3.Transform(candidate.SphereCenter * largest / scale, part.Model);
                if (!SphereInView(worldCenter, candidate.SphereRadius * largest, part.View, viewProjection))
                    continue;

                if (tSphere < bestSphereT)
                {
                    bestSphereT = tSphere;
                    bestSphereId = part.ObjectId;
                }

                if (candidate.Gfx != null && TryIntersectGfxPolygons(localOrigin, localDir, candidate.Gfx, out var tPoly) && tPoly < bestExactT)
                {
                    bestExactT = tPoly;
                    bestExactId = part.ObjectId;
                }
            }

            return bestExactId != 0 ? bestExactId : bestSphereId;
        }

        private static bool SphereInView(Vector3 center, float radius, Vector2[] view, in Matrix4x4 m)
        {
            var x = new Vector4(m.M11, m.M21, m.M31, m.M41);
            var y = new Vector4(m.M12, m.M22, m.M32, m.M42);
            var w = new Vector4(m.M14, m.M24, m.M34, m.M44);
            var winding = PortalVisibility.SignedPolygonArea(view) > 0f ? 1f : -1f;
            for (var i = 0; i < view.Length; i++)
            {
                var a = view[i];
                var edge = (view[(i + 1) % view.Length] - a) * winding;
                var plane = edge.X * (y - a.Y * w) - edge.Y * (x - a.X * w);
                if (Vector4.Dot(plane, new Vector4(center, 1f)) < -radius * new Vector3(plane.X, plane.Y, plane.Z).Length())
                    return false;
            }
            return true;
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
                if (Vector3.Dot(Vector3.Cross(b - a, point - a), normal) < 0f)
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
