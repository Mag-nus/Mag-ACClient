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
        public void Pick_ExactPolygonBeatsNearerSphereAndOnlyWhatIsSeenCounts()
        {
            // A is nearer with a large sphere but no polygon on the ray, B is farther with a polygon right on it.
            var gfxA = MakeQuadGfx(new Vector3(4f, 0f, -1f), new Vector3(6f, 0f, -1f), new Vector3(6f, 0f, 1f), new Vector3(4f, 0f, 1f));
            var gfxB = MakeQuadGfx(new Vector3(-1f, 0f, -1f), new Vector3(1f, 0f, -1f), new Vector3(1f, 0f, 1f), new Vector3(-1f, 0f, 1f));

            WorldPicker.PickCandidateGfx Resolver(uint id) => id switch
            {
                0x01000001u => new WorldPicker.PickCandidateGfx { SphereCenter = Vector3.Zero, SphereRadius = 2f, Gfx = gfxA },
                0x01000002u => new WorldPicker.PickCandidateGfx { SphereCenter = Vector3.Zero, SphereRadius = 1.5f, Gfx = gfxB },
                _ => null
            };

            var viewProjection = Matrix4x4.CreateLookAt(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ) * Matrix4x4.CreatePerspectiveFieldOfView(1.5f, 1f, 0.1f, 100f);
            static Vector2[] Rect(float minX, float maxX, float minY, float maxY) => [new Vector2(minX, minY), new Vector2(maxX, minY), new Vector2(maxX, maxY), new Vector2(minX, maxY)];
            uint Pick(Vector2[] viewOfB, float heightOfB = 1f) => WorldPicker.Pick(
                Vector3.Zero,
                Vector3.UnitY,
                [
                    new WorldPicker.DrawnPart(101u, 0x01000001u, Matrix4x4.CreateTranslation(0f, 5f, 0f), PortalVisibility.FullNdcQuad),
                    new WorldPicker.DrawnPart(202u, 0x01000002u, Matrix4x4.CreateScale(1f, 1f, heightOfB) * Matrix4x4.CreateTranslation(0f, 10f, 0f), viewOfB)
                ],
                viewProjection,
                Resolver);

            Assert.AreEqual(202u, Pick(PortalVisibility.FullNdcQuad));
            Assert.AreEqual(202u, Pick(Rect(0.1f, 0.3f, -1f, 1f)), "Its sphere reaches the doorway it is seen through, though the cursor is beside it.");
            Assert.AreEqual(101u, Pick(Rect(0.5f, 0.8f, -1f, 1f)), "Behind the wall beside the doorway.");

            Vector2[] slanted = [new Vector2(0f, 0.9f), new Vector2(0.9f, 0f), new Vector2(0.9f, 0.9f)];
            Assert.AreEqual(101u, Pick(slanted), "Inside the rectangle around the opening, but not in the opening.");
            Array.Reverse(slanted);
            Assert.AreEqual(101u, Pick(slanted), "The winding makes no difference.");

            var window = Rect(-1f, 1f, 0.3f, 0.6f);
            Assert.AreEqual(101u, Pick(window), "Below the window.");
            Assert.AreEqual(202u, Pick(window, heightOfB: 3f), "Stretched upwards, it reaches the window.");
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
