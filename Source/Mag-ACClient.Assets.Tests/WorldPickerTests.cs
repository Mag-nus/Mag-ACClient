using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.DatLoader.Entity;
using ACE.DatLoader.FileTypes;
using ACE.Entity.Enum;

using Mag_ACClient.Assets;

namespace Mag_ACClient.Assets.Tests
{
    [TestClass]
    public class WorldPickerTests
    {
        [TestMethod]
        public void TryIntersectSphere_ExcludesRayInsideSphereAndReturnsNearPositiveRoot()
        {
            var center = new Vector3(0f, 10f, 0f);
            Assert.IsTrue(WorldPicker.TryIntersectSphere(Vector3.Zero, Vector3.UnitY, center, 2f, out var t));
            Assert.AreEqual(8f, t, 1e-4f);

            // Retail CSphere::sphere_intersects_ray (0x5384E0): origin inside or on sphere is excluded.
            Assert.IsFalse(WorldPicker.TryIntersectSphere(new Vector3(0f, 9f, 0f), Vector3.UnitY, center, 2f, out _));
            Assert.IsFalse(WorldPicker.TryIntersectSphere(new Vector3(0f, 8f, 0f), Vector3.UnitY, center, 2f, out _));
        }

        [TestMethod]
        public void Pick_ExactPolygonBeatsNearerSphereFallbackAndRespectsAdmissionFilter()
        {
            // Object A sits closer at Y=5 with a large bounding sphere (radius 2) but NO hit polygon at the ray center (polygon offset at X=+5).
            var objA = new AnimatedObject(0x01000001u) { WorldOrigin = new Vector3(0f, 5f, 0f) };
            // Object B sits farther at Y=10 with a front-facing quad directly on the ray at (0, 10, 0).
            var objB = new AnimatedObject(0x01000002u) { WorldOrigin = new Vector3(0f, 10f, 0f) };

            var gfxA = MakeQuadGfx(new Vector3(4f, 0f, -1f), new Vector3(6f, 0f, -1f), new Vector3(6f, 0f, 1f), new Vector3(4f, 0f, 1f));
            var gfxB = MakeQuadGfx(new Vector3(-1f, 0f, -1f), new Vector3(1f, 0f, -1f), new Vector3(1f, 0f, 1f), new Vector3(-1f, 0f, 1f));

            WorldPicker.PickCandidateGfx Resolver(uint id) => id switch
            {
                0x01000001u => new WorldPicker.PickCandidateGfx { SphereCenter = Vector3.Zero, SphereRadius = 2f, Gfx = gfxA },
                0x01000002u => new WorldPicker.PickCandidateGfx { SphereCenter = Vector3.Zero, SphereRadius = 1.5f, Gfx = gfxB },
                _ => null
            };

            var candidates = new (uint, AnimatedObject)[] { (101u, objA), (202u, objB) };

            // Exact polygon hit on B (t=10) must beat sphere-only fallback on A (t=3).
            var picked = WorldPicker.Pick(Vector3.Zero, Vector3.UnitY, candidates, gfxResolver: Resolver);
            Assert.AreEqual(202u, picked);

            // When admissionFilter excludes B (e.g. unreached indoor room), sphere fallback A wins.
            var admitted = WorldPicker.Pick(Vector3.Zero, Vector3.UnitY, candidates, admissionFilter: o => ReferenceEquals(o, objA), gfxResolver: Resolver);
            Assert.AreEqual(101u, admitted);
        }

        [TestMethod]
        public void PortalSpaceTunnelAssets_ExistAndAnimateAt40FpsWhenDatsPresent()
        {
            var dats = FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("DAT files not found in workspace.");

            if (DatManager.PortalDat == null || DatManager.CellDat == null)
                DatManager.Initialize(dats, true);

            Assert.IsTrue(DatManager.PortalDat.AllFiles.ContainsKey(0x02000306u), "Expected portal tunnel setup 0x02000306 in portal.dat.");
            Assert.IsTrue(DatManager.PortalDat.AllFiles.ContainsKey(0x030005ACu), "Expected portal tunnel anim 0x030005AC in portal.dat.");

            var tunnel = new AnimatedObject(0x02000306u) { IsLocalPlayer = true };
            var anim = DatManager.PortalDat.ReadFromDat<Animation>(0x030005ACu);
            Assert.IsTrue(anim.PartFrames.Count > 0);
            tunnel.Sequencer.Clear();
            tunnel.Sequencer.Append(new AnimSequenceNode(0x030005ACu, anim.PartFrames, anim.PosFrames, 0, -1, 40f, cyclic: true));
            tunnel.Update(0.1);
            Assert.IsTrue(tunnel.Sequencer.IsPlaying);
            Assert.AreEqual(4, tunnel.Sequencer.CurrentFrameIndex);
        }

        private static GfxObj MakeQuadGfx(Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3)
        {
            var gfx = new GfxObj
            {
                VertexArray = new CVertexArray
                {
                    Vertices = new Dictionary<ushort, SWVertex>
                    {
                        [0] = new SWVertex { Origin = v0 },
                        [1] = new SWVertex { Origin = v1 },
                        [2] = new SWVertex { Origin = v2 },
                        [3] = new SWVertex { Origin = v3 }
                    }
                },
                Polygons = new Dictionary<ushort, Polygon>
                {
                    [0] = new Polygon
                    {
                        SidesType = CullMode.None,
                        VertexIds = new List<short> { 0, 1, 2, 3 }
                    }
                }
            };
            return gfx;
        }

        private static string FindDatsFolder()
        {
            var dir = AppContext.BaseDirectory;
            for (var i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                var candidate = Path.Combine(dir, "Dats");
                if (File.Exists(Path.Combine(candidate, "client_portal.dat")) && File.Exists(Path.Combine(candidate, "client_cell_1.dat")))
                    return candidate;
                dir = Directory.GetParent(dir)?.FullName;
            }
            return null;
        }
    }
}
