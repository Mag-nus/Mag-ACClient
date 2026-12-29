using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.OpenGL;

using Mag_ACClient.Assets;

namespace Mag_ACClient.Render
{
    public sealed unsafe partial class ObjectLayer
    {
        private const float ViewerLightFalloff = 10f;
        private const float ViewerLightIntensity = 2.25f;
        private const float ViewerLightHeight = 2f;
        private const int MaxShaderLights = 8;

        // retail: Render::world_lights, one list of each kind for everything drawn in the frame, both nearest to the player first
        private readonly List<PointLight> worldStaticLights = new List<PointLight>();
        private readonly List<PointLight> staticLights = new List<PointLight>();
        private readonly List<PointLight> dynamicLights = new List<PointLight>();
        private readonly List<PointLight> activeLights = new List<PointLight>(MaxShaderLights);
        private readonly List<PointLight> uploadedLights = new List<PointLight>(MaxShaderLights);
        private readonly List<(PointLight Light, float DistSq)> lightScratch = new List<(PointLight, float)>();
        private static readonly IComparer<(PointLight Light, float DistSq)> LightDistAscComparer =
            Comparer<(PointLight Light, float DistSq)>.Create((a, b) => a.DistSq.CompareTo(b.DistSq));
        private IReadOnlySet<uint> litCells;

        /// <summary>
        /// The player is in a cell that doesn't see the outside: retail then uses a plain white ambient light for everything instead of the landscape's.
        /// </summary>
        public bool PlayerSealedIn { get; set; }

        // retail: Render::SetDegradeLevelInternal
        private int MaxStaticLights => (int)(40f + DegradeBias * 20f);
        private int MaxDynamicLights => (int)(7f + DegradeBias * (DegradeBias < 0f ? 2f : 3f));

        /// <summary>
        /// Takes the static lights of the cells visible from the player's cell. <paramref name="sortOrigin"/> is the origin of that cell, so the choice only changes from cell to cell.
        /// </summary>
        public void SetStaticLights(IReadOnlySet<uint> cells, IReadOnlyList<PointLight> lights, Vector3 sortOrigin)
        {
            litCells = cells;
            lightScratch.Clear();
            for (var i = 0; i < lights.Count; i++)
                lightScratch.Add((lights[i], Vector3.DistanceSquared(lights[i].Position, sortOrigin)));
            TakeNearestLights(worldStaticLights, MaxStaticLights);
        }

        /// <summary>
        /// Collects the lights of the frame: the player's own and those of the live objects in the lit cells, nearest the camera first.
        /// </summary>
        public void UpdateFrameLights(RenderOrigin cameraOrigin, Vector3? playerRelPos)
        {
            cameraRelative = true;
            renderOrigin = cameraOrigin;

            staticLights.Clear();
            foreach (var light in worldStaticLights)
                staticLights.Add(light with { Position = cameraOrigin.ToRelativeWorld(light.Position) });

            // positions are relative to the camera, so their length is the distance retail sorts by (Render::insert_light)
            var viewerLightPos = playerRelPos is { } player ? player + new Vector3(0f, 0f, ViewerLightHeight) : Vector3.Zero;
            lightScratch.Clear();
            lightScratch.Add((new PointLight
            {
                Position = viewerLightPos,
                Color = Vector3.One,
                Intensity = ViewerLightIntensity,
                Falloff = ViewerLightFalloff
            }, viewerLightPos.LengthSquared()));
            foreach (var obj in animatedObjects)
                if (obj.Indoor && (obj.CellId == 0 || litCells == null || litCells.Contains(obj.CellId)))
                    CollectAnimatedDynamicLights(obj, ResolveAnimatedOrigin(obj), obj.WorldOrientation);
            TakeNearestLights(dynamicLights, MaxDynamicLights);
        }

        private void TakeNearestLights(List<PointLight> target, int max)
        {
            lightScratch.Sort(LightDistAscComparer);
            target.Clear();
            for (var i = 0; i < lightScratch.Count && i < max; i++)
                target.Add(lightScratch[i].Light);
        }

        private void CollectAnimatedDynamicLights(AnimatedObject obj, Vector3 rootOrigin, Quaternion rootOrientation)
        {
            if (obj == null)
                return;

            if (!obj.EffectiveNoDraw && obj.EffectiveLightsEnabled && obj.SetupLights != null)
                foreach (var info in obj.SetupLights)
                {
                    if (info.Falloff <= 0f || info.Intensity <= 0f)
                        continue;

                    var c = info.Color;
                    var pos = rootOrigin + Vector3.Transform(info.ViewerSpaceLocation.Origin, rootOrientation);
                    lightScratch.Add((new PointLight
                    {
                        Position = pos,
                        Color = new Vector3((c >> 16 & 0xFF) / 255f, (c >> 8 & 0xFF) / 255f, (c & 0xFF) / 255f),
                        Intensity = info.Intensity,
                        Falloff = info.Falloff
                    }, pos.LengthSquared()));
                }

            foreach (var attached in obj.Children)
            {
                var (childOrigin, childRot) = obj.GetChildWorldTransform(attached.Location, rootOrigin, rootOrientation, obj.Scale);
                CollectAnimatedDynamicLights(attached.Child, childOrigin, childRot);
            }
        }

        // retail: D3DPolyRender::SetStaticLightingVertexColors lights a cell when it is first drawn, and again only when the number of static lights has changed
        private void LightCell(uint cellId, UploadedIndoorCell cell)
        {
            if (cell.LitLightCount == worldStaticLights.Count)
                return;

            cell.LitLightCount = worldStaticLights.Count;
            var blockOrigin = new Vector3((cellId >> 24) * RenderOrigin.BlockLength, (cellId >> 16 & 0xFF) * RenderOrigin.BlockLength, 0f);
            foreach (var draw in cell.Draws)
            {
                ObjectBuilder.BakeStaticPointLights(draw.Source, worldStaticLights, blockOrigin, localToBlock: true);
                var colors = draw.Source.BakedLights;
                gl.BindBuffer(BufferTargetARB.ArrayBuffer, draw.LightVbo);
                fixed (float* p = colors)
                    gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(colors.Length * sizeof(float)), p, BufferUsageARB.DynamicDraw);
            }
        }

        // retail: Render::minimize_envcell_lighting, a cell has its static light baked in
        private void BindCellLights()
        {
            activeLights.Clear();
            for (var i = 0; i < dynamicLights.Count && i < MaxShaderLights; i++)
                activeLights.Add(dynamicLights[i]);
            UploadActiveLights();
        }

        // retail: Render::minimize_object_lighting takes the first eight in reach in the order of the lists, not the nearest to the object
        private void BindObjectLights(Vector3 center, float radius)
        {
            activeLights.Clear();
            AddLightsInReach(dynamicLights, center, radius);
            AddLightsInReach(staticLights, center, radius);
            UploadActiveLights();
        }

        private void AddLightsInReach(List<PointLight> lights, Vector3 center, float radius)
        {
            for (var i = 0; i < lights.Count && activeLights.Count < MaxShaderLights; i++)
            {
                var reach = lights[i].Falloff + radius;
                if (Vector3.DistanceSquared(lights[i].Position, center) <= reach * reach)
                    activeLights.Add(lights[i]);
            }
        }

        private void UploadActiveLights()
        {
            if (CollectionsMarshal.AsSpan(activeLights).SequenceEqual(CollectionsMarshal.AsSpan(uploadedLights)))
                return;

            uploadedLights.Clear();
            uploadedLights.AddRange(activeLights);
            for (var i = 0; i < activeLights.Count; i++)
            {
                var light = activeLights[i];
                gl.Uniform3(uLightPosLoc[i], light.Position.X, light.Position.Y, light.Position.Z);
                gl.Uniform3(uLightColorLoc[i], light.Color.X, light.Color.Y, light.Color.Z);
                gl.Uniform1(uLightIntensityLoc[i], light.Intensity);
                gl.Uniform1(uLightFalloffLoc[i], light.Falloff);
            }
        }
    }
}
