using System;
using System.Numerics;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity;
using ACE.Networking.Common.Messages.Structures;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Distances, headings and map coordinates.
    /// </summary>
    [TestClass]
    public class WorldGeometryTests
    {
        [TestMethod]
        public void Distance_CountsLandblocks()
        {
            var here = new WorldPosition(0xA9B40019, new Vector3(10, 20, 5), Quaternion.Identity);

            Assert.AreEqual(0f, WorldGeometry.GetDistance(here, here));
            Assert.AreEqual(5f, WorldGeometry.GetDistance(here, new WorldPosition(0xA9B40019, new Vector3(13, 24, 5), Quaternion.Identity)), 0.001f);
            Assert.AreEqual(2f, WorldGeometry.GetDistance(here, new WorldPosition(0xA9B40019, new Vector3(10, 20, 7), Quaternion.Identity)), 0.001f);

            // One landblock east, and one south: 192 meters each.
            Assert.AreEqual(192f, WorldGeometry.GetDistance(here, new WorldPosition(0xAAB40019, new Vector3(10, 20, 5), Quaternion.Identity)), 0.001f);
            Assert.AreEqual(190f, WorldGeometry.GetDistance(here, new WorldPosition(0xA9B30019, new Vector3(10, 22, 5), Quaternion.Identity)), 0.001f);
        }

        [TestMethod]
        public void Heading_IsClockwiseFromNorth()
        {
            // The orientation turns counter-clockwise from north about the vertical.
            Assert.AreEqual(0, WorldGeometry.GetHeading(Facing(0)), 0.01);
            Assert.AreEqual(270, WorldGeometry.GetHeading(Facing(90)), 0.01);
            Assert.AreEqual(180, WorldGeometry.GetHeading(Facing(180)), 0.01);
            Assert.AreEqual(90, WorldGeometry.GetHeading(Facing(270)), 0.01);
            Assert.AreEqual(45, WorldGeometry.GetHeading(Facing(-45)), 0.01);

            Assert.AreEqual("N", WorldGeometry.GetCompassPoint(0));
            Assert.AreEqual("N", WorldGeometry.GetCompassPoint(355));
            Assert.AreEqual("NNE", WorldGeometry.GetCompassPoint(20));
            Assert.AreEqual("E", WorldGeometry.GetCompassPoint(90));
            Assert.AreEqual("SW", WorldGeometry.GetCompassPoint(225));
            Assert.AreEqual("NNW", WorldGeometry.GetCompassPoint(337.5));
        }

        [TestMethod]
        public void MapCoordinates_AreForOutdoors()
        {
            // The middle of the map is 101.95 units of 240 meters from its south-west corner.
            var middle = new WorldPosition(0x7F7F0001, new Vector3(84, 84, 0), Quaternion.Identity);
            Assert.IsTrue(WorldGeometry.TryGetMapCoordinates(middle, out var north, out var east));
            Assert.AreEqual(0.0, north, 0.001);
            Assert.AreEqual(0.0, east, 0.001);
            Assert.AreEqual("0.0N, 0.0E", WorldGeometry.FormatMapCoordinates(middle));

            // Holtburg, which players know as 42.1N, 33.6E; and the far south-west corner.
            Assert.AreEqual("42.1N, 33.6E", WorldGeometry.FormatMapCoordinates(new WorldPosition(0xA9B40019, new Vector3(84, 12, 0), Quaternion.Identity)));
            Assert.AreEqual("102.0S, 102.0W", WorldGeometry.FormatMapCoordinates(new WorldPosition(0x00000001, Vector3.Zero, Quaternion.Identity)));

            // Indoors, and nowhere.
            var dungeon = new WorldPosition(0x01E50123, new Vector3(30, -40, 0), Quaternion.Identity);
            Assert.IsTrue(WorldGeometry.IsIndoors(dungeon));
            Assert.IsNull(WorldGeometry.FormatMapCoordinates(dungeon));
            Assert.IsNull(WorldGeometry.FormatMapCoordinates(default));
            Assert.IsFalse(WorldGeometry.IsIndoors(middle));
        }

        private static WorldPosition Facing(double degreesCounterClockwise)
        {
            var half = degreesCounterClockwise * Math.PI / 360;
            return new WorldPosition(0xA9B40019, Vector3.Zero, new Quaternion(0, 0, (float)Math.Sin(half), (float)Math.Cos(half)));
        }
    }
}
