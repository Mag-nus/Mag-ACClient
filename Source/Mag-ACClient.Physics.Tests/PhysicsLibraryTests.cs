using System;
using System.Linq;
using System.Numerics;
using System.Reflection;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.DatLoader;
using ACE.Entity;
using ACE.Entity.Enum;
using ACE.Physics.Common;

using BBox = ACE.Physics.Common.BBox;
using CylSphere = ACE.Physics.Common.CylSphere;
using GfxObj = ACE.Physics.Common.GfxObj;
using Plane = System.Numerics.Plane;
using Polygon = ACE.Physics.Common.Polygon;
using Sphere = ACE.Physics.Common.Sphere;

namespace Mag_ACClient.Physics.Tests
{
    /// <summary>
    /// What ACE.Physics does as the retail client, where the port it comes from did not.
    /// </summary>
    [TestClass]
    public class PhysicsLibraryTests
    {
        private const uint Holtburg = 0xA9B4FFFF;
        private const uint WestOfHoltburg = 0xA8B4FFFF;
        private const uint Human = 0x02000001;
        private const uint RoomInHoltburg = 0xA9B4016A;

        private static readonly Vector3 inTheRoom = new Vector3(78.7f, 37, 94.005f);

        // ten meters on a side, level, seen from above
        private static readonly Polygon floor = new Polygon(0, [new Vector3(0, 0, 0), new Vector3(10, 0, 0), new Vector3(10, 10, 0), new Vector3(0, 10, 0)], CullMode.Landblock);

        [TestMethod]
        public void AFloor_CarriesASphereThatOverlapsItsCornerAlone()
        {
            Assert.IsTrue(floor.CheckWalkable(new Sphere(new Vector3(10.3f, 10.3f, 0.5f), 0.5f), Vector3.UnitZ));
            Assert.IsFalse(floor.CheckWalkable(new Sphere(new Vector3(10.4f, 10.4f, 0.5f), 0.5f), Vector3.UnitZ));
        }

        // retail: Frame::grotate
        [TestMethod]
        public void ATurnByAVector_IsAboutItInTheSpaceAround()
        {
            var frame = new WorldFrame(Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2));

            frame.GRotate(new Vector3(MathF.PI / 2, 0, 0));
            // the object's Y pointed to -X, which a turn about X leaves, and its X to Y, which goes up
            Assert.IsTrue(Vector3.Distance(-Vector3.UnitX, Vector3.Transform(Vector3.UnitY, frame.Orientation)) < 1e-5f);
            Assert.IsTrue(Vector3.Distance(Vector3.UnitZ, Vector3.Transform(Vector3.UnitX, frame.Orientation)) < 1e-5f);

            var before = frame.Orientation;
            frame.GRotate(new Vector3(0, 0, 0.00019f));
            Assert.AreEqual(before, frame.Orientation);
        }

        [TestMethod]
        public void AFloor_IsWalkableFromItsBackToo()
        {
            Assert.IsTrue(floor.CheckWalkable(new Sphere(new Vector3(5, 5, -0.5f), 0.5f), -Vector3.UnitZ));
        }

        [TestMethod]
        [DataRow(1f, false, 0.5f)]
        [DataRow(1f, true, -0.5f)]
        [DataRow(-1f, false, -0.5f)]
        [DataRow(-1f, true, 0.5f)]
        public void APlacedSphere_IsPushedToTheFreeSide(float height, bool centerSolid, float expected)
        {
            var sphere = new Sphere(new Vector3(5, 5, height), 0.5f);
            var other = default(Sphere);

            floor.AdjustToPlacementPoly(ref sphere, ref other, false, 0.5f, centerSolid, solidCheck: true);

            Assert.AreEqual(expected, sphere.Center.Z, 1e-5f);
        }

        [TestMethod]
        public void ASphereBetweenTwoOppositeSurfaces_Collides()
        {
            var transition = Transition.MakeTransition();
            transition.CollisionInfo.SetContactPlane(new Plane(Vector3.UnitZ, 0), false);

            var normal = -Vector3.UnitZ;
            var state = Sphere.SlideSphere(new Sphere(new Vector3(0, 0, 1), 0.5f), transition, ref normal, Vector3.Zero);

            Assert.AreEqual(TransitionState.Collided, state);
        }

        [TestMethod]
        public void TheHeadAgainstACylinderAbove_IsPushedDown()
        {
            var transition = Transition.MakeTransition();
            transition.ObjectInfo.State = ObjectInfoState.Contact | ObjectInfoState.OnWalkable;

            var path = transition.SpherePath;
            path.NumSphere = 2;
            path.GlobalSphere[0] = new Sphere(new Vector3(0, 0, 1), 0.5f);
            path.GlobalSphere[1] = new Sphere(new Vector3(0, 0, 2.7f), 0.5f);
            path.GlobalCurrCenter[0] = new Sphere(new Vector3(0, 0, 0.3f), 0.5f);
            path.GlobalCurrCenter[1] = new Sphere(new Vector3(0, 0, 2), 0.5f);

            new CylSphere(new Vector3(0, 0, 3), 2, 0.5f).IntersectsSphere(transition);

            Assert.AreEqual(-Vector3.UnitZ, transition.CollisionInfo.CollisionNormal);
        }

        [TestMethod]
        [DataRow(ObjectInfoState.Default, TransitionState.Collided)]
        [DataRow(ObjectInfoState.PathClipped, TransitionState.OK)]
        public void TheSecondSphereOfAMissile_HitsNothing(ObjectInfoState state, TransitionState expected)
        {
            var room = (EnvCell)NewWorld().GetLandCell(RoomInHoltburg);
            var place = room.Pos.Frame.GlobalToLocal(inTheRoom);

            var transition = Transition.MakeTransition();
            transition.ObjectInfo.State = state;

            // the first is clear of the floor and the second in it, both on their way down
            var path = transition.SpherePath;
            path.NumSphere = 2;
            path.LocalSpaceSphere[0] = new Sphere(place + new Vector3(0, 0, 1), 0.4f);
            path.LocalSpaceSphere[1] = new Sphere(place + new Vector3(0, 0, 0.3f), 0.4f);
            path.LocalSpaceCurrCenter[0] = new Sphere(place + new Vector3(0, 0, 1.2f), 0.4f);

            Assert.AreEqual(expected, room.CellStructure.PhysicsBsp.FindCollisions(transition, 1));
        }

        [TestMethod]
        public void AStepDownOntoACylinder_NamesItsCell()
        {
            var transition = Transition.MakeTransition();
            var path = transition.SpherePath;
            path.NumSphere = 1;
            path.StepDownAmt = 1;
            path.WalkInterp = 1;
            path.CheckPos.Cell = 0xA9B40001;

            var sphere = new Sphere(new Vector3(0, 0, 1.2f), 0.5f);
            path.GlobalSphere[0] = sphere;

            Assert.AreEqual(TransitionState.Adjusted, new CylSphere(Vector3.Zero, 1, 0.5f).StepSphereDown(transition, sphere, sphere.Center, 1));
            Assert.AreEqual(0xA9B40001, transition.CollisionInfo.ContactPlaneCellId);
        }

        [TestMethod]
        public void AStepOnGroundTooSteep_IsLeftToTheSlide()
        {
            var steep = new Plane(Vector3.Normalize(new Vector3(1, 0, 0.3f)), 0);
            var sphere = new Sphere(new Vector3(-0.2f, 0, 0.5f), 0.5f);

            Assert.AreEqual(TransitionState.OK, Walk(steep, sphere, out var moved));
            Assert.AreEqual(Vector3.Zero, moved);

            Assert.AreEqual(TransitionState.Adjusted, Walk(new Plane(Vector3.UnitZ, -0.2f), sphere, out moved));
            Assert.AreEqual(0.2f, moved.Z, 1e-5f);
        }

        private static TransitionState Walk(Plane ground, in Sphere sphere, out Vector3 moved)
        {
            var transition = Transition.MakeTransition();
            transition.ObjectInfo.State = ObjectInfoState.Contact | ObjectInfoState.OnWalkable;

            var state = transition.ObjectInfo.ValidateWalkable(sphere, ground, false, 0, transition, 0xA9B40001);
            moved = transition.SpherePath.CheckPos.Frame.Origin;

            return state;
        }

        [TestMethod]
        public void ATurnedBox_HoldsAllItsCorners()
        {
            var box = new BBox(new Vector3(-1, -2, -3), new Vector3(1, 2, 3));
            var here = new WorldPosition(0xA9B40001, WorldFrame.Identity);

            for (var yaw = 0; yaw < 360; yaw += 15)
            {
                for (var pitch = 0; pitch < 360; pitch += 45)
                {
                    var turned = new WorldPosition(0xA9B40001, new WorldFrame(Vector3.Zero, Quaternion.CreateFromYawPitchRoll(0, pitch * MathF.PI / 180, yaw * MathF.PI / 180)));
                    var global = new BBox();
                    var local = new BBox();

                    global.LocalToGlobal(box, turned, here);
                    local.LocalToLocal(box, turned, here);

                    Span<Vector3> corners = stackalloc Vector3[BBox.CornerCount];
                    box.GetCorners(corners);

                    foreach (var corner in corners)
                    {
                        var at = Vector3.Transform(corner, turned.Frame.Orientation);

                        foreach (var result in new[] { global, local })
                        {
                            var out1 = Vector3.Max(result.Min - at, at - result.Max);
                            Assert.IsTrue(Math.Max(out1.X, Math.Max(out1.Y, out1.Z)) < 1e-4f, $"yaw {yaw}, pitch {pitch}: {at} is outside {result.Min} to {result.Max}");
                        }
                    }
                }
            }
        }

        [TestMethod]
        public void APlane_HasTheSameToleranceOnBothSides()
        {
            var plane = new Plane(Vector3.UnitZ, 0);

            Assert.AreEqual(Sidedness.Negative, plane.IntersectBox(new BBox(new Vector3(0, 0, -1), new Vector3(1, 1, -0.0003f))));
            Assert.AreEqual(Sidedness.Crossing, plane.IntersectBox(new BBox(new Vector3(0, 0, -1), new Vector3(1, 1, -0.0001f))));
            Assert.AreEqual(Sidedness.Positive, plane.IntersectBox(new BBox(new Vector3(0, 0, 0.0003f), new Vector3(1, 1, 1))));
            Assert.AreEqual(Sidedness.Crossing, plane.IntersectBox(new BBox(new Vector3(0, 0, 0.0001f), new Vector3(1, 1, 1))));
        }

        [TestMethod]
        public void ATurnOnTheSpot_IsAnotherPosition()
        {
            var here = new WorldPosition(0xA9B40001, new WorldFrame(new Vector3(1, 2, 3), Quaternion.Identity));
            var turned = here with { Frame = new WorldFrame(here.Frame.Origin, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.1f)) };

            Assert.IsTrue(here.IsSamePlace(here));
            Assert.IsFalse(here.IsSamePlace(turned));
            Assert.IsTrue(here.Frame.IsSamePlace(turned.Frame), "An update that only turns an object has not moved it.");
        }

        [TestMethod]
        public void ACellBeyondTheNorthOfTheMap_IsNone()
        {
            Assert.IsTrue(LandDefs.InboundValidCellId(0xFEFE0001));
            Assert.IsFalse(LandDefs.InboundValidCellId(0x00FF0001));
            Assert.IsFalse(LandDefs.InboundValidCellId(0xFF000001));
        }

        [TestMethod]
        public void AModelWithoutADrawingTree_IsTaken()
        {
            Assert.IsNull(new GfxObj(new ACE.DatLoader.FileTypes.GfxObj()).DrawingSphere);
        }

        [TestMethod]
        public void ASetOfCells_KeepsItsOrder_AndFillsAGapWithItsLast()
        {
            var cells = new CellArray();

            foreach (var id in new uint[] { 5, 3, 9, 3, 7 })
                cells.AddCell(id, null);

            cells.RemoveCellAt(0);

            CollectionAssert.AreEqual(new uint[] { 7, 3, 9 }, Ids(cells));
        }

        [TestMethod]
        public void ASearchForCells_StartsFromNone()
        {
            var world = NewWorld();
            var cells = new CellArray();

            ObjCell.FindCellList(world, new WorldPosition(0xA9B40001, new Vector3(12, 12, 94), Quaternion.Identity), new Sphere(Vector3.Zero, 0.5f), cells);
            ObjCell.FindCellList(world, new WorldPosition(0xA9B40013, new Vector3(60, 60, 94), Quaternion.Identity), new Sphere(Vector3.Zero, 0.5f), cells);

            CollectionAssert.AreEqual(new uint[] { 0xA9B40013 }, Ids(cells));
        }

        [TestMethod]
        [DataRow(Human, 0.01f, DisplayName = "By its cylinders")]
        [DataRow(0x01000055u, 0.01f, DisplayName = "By its box")]
        [DataRow(0x01000055u, -0.01f, DisplayName = "By its box, whose middle is over that land")]
        public void WhatStandsAtAnEdge_WaitsForTheLandBesideIt(uint model, float x)
        {
            var world = NewWorld();
            var landblock = world.GetLandblock(Holtburg);
            var held = world.LandblockCount;

            var obj = PhysicsObj.MakeObject(world, model, 0, false);
            obj.AddObjToCell(landblock.GetLandCell(0xA9B40005), new WorldFrame(new Vector3(x, 108, 94), Quaternion.Identity));
            landblock.StaticObjects.Add(obj);

            Assert.IsTrue(obj.HasMissingCells);
            Assert.AreEqual(held, world.LandblockCount, "It loaded the land beside it.");

            var beside = world.GetLandblock(WestOfHoltburg).GetLandCell(0xA8B4003D);

            Assert.IsFalse(obj.HasMissingCells);
            Assert.IsTrue(beside.ShadowObjectList.Any(shadow => shadow.PhysicsObj == obj));
        }

        [TestMethod]
        public void WhatStandsInARoom_IsInIt_SeenThroughEachOfItsDoors()
        {
            var world = NewWorld();
            var room = (EnvCell)world.GetLandCell(RoomInHoltburg);
            var obj = PhysicsObj.MakeObject(world, Human, 0, false);

            obj.AddObjToCell(room, new WorldFrame(inTheRoom, Quaternion.Identity));
            for (var portal = 0; portal < room.Portals.Count; portal++)
                CollectionAssert.Contains(Ids(Through(portal)), RoomInHoltburg, $"portal {portal}");

            obj.AddObjToCell(room, new WorldFrame(inTheRoom + new Vector3(20, 0, 0), Quaternion.Identity));
            for (var portal = 0; portal < room.Portals.Count; portal++)
                Assert.AreEqual(0, Through(portal).Count, $"portal {portal}");

            CellArray Through(int portal)
            {
                var cells = new CellArray();
                room.CheckBuildingTransit(portal, obj.PartArray, cells);
                return cells;
            }
        }

        [TestMethod]
        public void ARoomThatTheDatLacks_IsNone()
        {
            Assert.IsNull(NewWorld().GetLandCell(0xA9B4FFF0));
        }

        [TestMethod]
        public void LandThatIsDroppedAndReadAgain_HasItsObjectsOnce()
        {
            NewWorld();
            var collision = new DatWorldCollision();
            var world = (PhysicsWorld)typeof(DatWorldCollision).GetMethod("GetOrCreatePhysicsWorld", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(collision, null);

            var before = Shadows();
            collision.EvictOutsideRadius(0xC9, 0x8F, keepRadius: 0);
            Assert.AreEqual(before, Shadows());

            // those in the landblock that is kept, and those in the ones around it
            (int, int) Shadows()
            {
                var around = new System.Collections.Generic.List<Landblock>();
                for (var x = 0xC8u; x <= 0xCA; x++)
                {
                    for (var y = 0x8Eu; y <= 0x90; y++)
                        around.Add(world.GetLandblock(x << 24 | y << 16 | 0xFFFF));
                }

                return (Count(around[4]), around.Sum(Count));
            }

            static int Count(Landblock landblock) => landblock.LandCells.Sum(cell => cell.ShadowObjectList.Count);
        }

        [TestMethod]
        public void ARoomOfAnotherLandblock_IsNotOnTheListOfVisibleOnes()
        {
            var room = (EnvCell)NewWorld().GetLandCell(RoomInHoltburg);
            var seen = room.VisibleCellIds[0];

            Assert.IsTrue(room.IsOnVisibleList(0xA9B40000u | seen));
            Assert.IsFalse(room.IsOnVisibleList(0xA8B40000u | seen));
        }

        [TestMethod]
        public void Water_IsAsDeepAtTheEdgeOfACellAsJustInside()
        {
            // a coast: some of its corners are water and some are not
            var landblock = NewWorld().GetLandblock(0xE658FFFF);
            var depths = new System.Collections.Generic.HashSet<float>();

            foreach (var cell in landblock.LandCells)
            {
                var index = (int)(cell.Id & 0xFFFF) - 1;
                var west = index / 8 * 24f;
                var south = index % 8 * 24f;

                depths.Add(landblock.CalcWaterDepth(cell.Id, new Vector3(west, south, 0)));

                foreach (var (x, y, insideX, insideY) in new[] { (24f, 6f, 23f, 6f), (6f, 24f, 6f, 23f), (24f, 24f, 23f, 23f), (12f, 6f, 11f, 6f), (6f, 12f, 6f, 11f) })
                {
                    Assert.AreEqual(landblock.CalcWaterDepth(cell.Id, new Vector3(west + insideX, south + insideY, 0)),
                        landblock.CalcWaterDepth(cell.Id, new Vector3(west + x, south + y, 0)), $"{cell.Id:X8} at {x}, {y}");
                }
            }

            Assert.AreEqual(2, depths.Count);
        }

        private static uint[] Ids(CellArray cells)
        {
            return Enumerable.Range(0, cells.Count).Select(cells.GetCellIdAt).ToArray();
        }

        private static PhysicsWorld NewWorld()
        {
            var dats = PhysicsTests.FindDatsFolder();
            if (dats == null)
                Assert.Inconclusive("EoR Dats folder was not found.");

            PhysicsTests.EnsureDatsInitialized(dats);

            return new PhysicsWorld(new PhysicsData(DatManager.PortalDat, DatManager.CellDat), PhysicsRole.Client);
        }
    }
}
