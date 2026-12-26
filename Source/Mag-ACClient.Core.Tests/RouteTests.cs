using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity;
using ACE.Entity.Enum;

using Mag_ACClient.Core.Routes;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// The ways that are worked out through the world, from the list of portals and the dat files.
    /// </summary>
    [TestClass]
    public class RouteTests
    {
        private static readonly WorldPosition holtburg = PlaceOf("Holtburg");

        // Where a new character begins on ACE.
        private static readonly WorldPosition academy = new WorldPosition(0x860201AD, new Vector3(12.3f, -28.5f, 0.005f), Quaternion.Identity);

        [TestMethod]
        public void ThePortalList_IsReadWhole()
        {
            Assert.IsTrue(PortalList.Portals.Count > 4000, $"{PortalList.Portals.Count} portals");
            Assert.IsTrue(PortalList.Places.Count > 50, $"{PortalList.Places.Count} places");

            foreach (var portal in PortalList.Portals)
            {
                Assert.IsTrue((portal.Position.Cell & 0xFFFF) != 0 && (portal.Destination.Cell & 0xFFFF) != 0, portal.Name);
                Assert.IsTrue(portal.MinLevel >= 0 && portal.MaxLevel >= 0, portal.Name);
            }
        }

        [TestMethod]
        public void TheRecallSpells_LeadSomewhere()
        {
            Assert.IsTrue(PortalList.Recalls.Count > 40, $"{PortalList.Recalls.Count} spells");

            foreach (var (spellId, place) in PortalList.Recalls)
            {
                Assert.IsTrue(DatFiles.Physics.Spells.TryGet(spellId, out var spell), $"{spellId}");
                Assert.IsTrue(spell.MetaSpellType is SpellType.PortalSending or SpellType.FellowPortalSending, $"{spell.Name}: {spell.MetaSpellType}");
                Assert.IsTrue((place.Cell & 0xFFFF) != 0, spell.Name);
            }
        }

        [TestMethod]
        [DataRow("Holtburg", "Holtburg", 1)]
        [DataRow("hebian to", "Hebian-to", 1)]
        [DataRow("TOWN NETWORK", "Town Network", 1)]
        [DataRow("Glenden*", "Glenden Wood", 1)]
        [DataRow("facility hub", "Portal to Facility Hub", 1)]
        [DataRow("Bandit Castle Portal", "Bandit Castle Portal", 1)]
        [DataRow("Nowhere at all", null, 0)]
        [DataRow("*", null, 0)]
        [DataRow("", null, 0)]
        public void APlace_IsFoundByItsName(string text, string name, int places)
        {
            Assert.AreEqual(name != null, RouteGoal.TryFind(text, out var goal));
            Assert.AreEqual(name, goal?.Name);
            Assert.AreEqual(places, goal?.Places.Count ?? 0);
        }

        [TestMethod]
        public void APlaceWithSeveralNames_IsListedOnce()
        {
            var names = RouteGoal.PlaceNames.ToList();

            CollectionAssert.Contains(names, "Town Network");
            CollectionAssert.DoesNotContain(names, "TN");
            CollectionAssert.AllItemsAreUnique(names);
        }

        [TestMethod]
        public void TheWayToATown_LeadsThroughTheTownNetwork()
        {
            var route = Plan(holtburg, "Shoushi");

            CollectionAssert.AreEqual(new[] { RouteStepKind.Walk, RouteStepKind.Portal, RouteStepKind.Walk, RouteStepKind.Portal }, route.Steps.Select(step => step.Kind).ToArray());
            Assert.AreEqual("Portal to Town Network", route.Steps[1].Name);
            Assert.AreEqual("Portal to Shoushi", route.Steps[3].Name);
            Assert.AreEqual(PlaceOf("Shoushi").Landblock, route.Steps[3].Position.Landblock);
            Assert.IsTrue(route.Steps[0].Meters is > 50 and < 150, $"{route.Steps[0].Meters} m");
            Assert.IsTrue(route.Seconds is > 30 and < 60, $"{route.Seconds} s");
        }

        [TestMethod]
        public void EveryTown_CanBeGoneTo()
        {
            // These are for administrators, and no portal that stands in the world leads there.
            var closed = new[] { "Hotel Swank", "Night Club", "Storage" };
            var none = RouteGoal.PlaceNames.Where(name => Plan(holtburg, name, level: 100) == null).ToList();

            CollectionAssert.AreEquivalent(closed, none);
        }

        [TestMethod]
        public void AWay_EndsWhereItIsNearEnough()
        {
            Assert.AreEqual(0, Plan(holtburg, "Holtburg").Steps.Count);

            // 60 m to the north, over open land.
            var there = holtburg;
            there.Frame.Origin.Y += 60;
            var route = Plan(holtburg, RouteGoal.At(there, true));

            Assert.AreEqual(1, route.Steps.Count);
            Assert.AreEqual(RouteStepKind.Walk, route.Steps[0].Kind);
            Assert.AreEqual(60, route.Steps[0].Meters, 10);
        }

        [TestMethod]
        public void APortalThatDoesntTakeTheCharacter_IsntCountedOn()
        {
            // By level, by quest, and because it turned out not to be of use.
            Assert.IsNull(Plan(holtburg, "Banished Assembly", level: 99));
            Assert.IsNotNull(Plan(holtburg, "Banished Assembly", level: 100));

            Assert.IsNull(Plan(academy, "Holtburg"));
            Assert.AreEqual("Exit to Holtburg", Plan(academy, "Holtburg", usesQuestPortals: true).Steps.Last(step => step.Kind == RouteStepKind.Portal).Name);

            var first = Plan(holtburg, "Shoushi").Steps[1].Portal;
            var around = Plan(holtburg, RouteGoal.At(PlaceOf("Shoushi"), true), closed: first);
            Assert.IsTrue(around.Steps.Count > 0 && around.Steps.All(step => step.Portal != first));
        }

        [TestMethod]
        public void ARecall_IsMadeWhenItIsQuicker()
        {
            var marketplace = new Recall("Marketplace", RecallPlace.Marketplace, 0, 0, false, PlaceOf("Marketplace"));
            var route = Plan(holtburg, "Marketplace", recalls: marketplace);

            Assert.AreEqual(1, route.Steps.Count);
            Assert.AreEqual(RouteStepKind.Recall, route.Steps[0].Kind);
            Assert.AreEqual(RecallPlace.Marketplace, route.Steps[0].Recall.Place);

            // Out of a dungeon that no portal leads out of.
            var lifestone = new Recall("Lifestone", RecallPlace.Lifestone, 0, 0, false, holtburg);
            route = Plan(academy, "Shoushi", recalls: lifestone);
            Assert.AreEqual(RouteStepKind.Recall, route.Steps[0].Kind);
            Assert.AreEqual("Portal to Shoushi", route.Steps[^1].Name);

            // A spell takes less time than a command.
            var spell = new Recall("A spell", null, 1, 0, false, holtburg);
            Assert.AreEqual("A spell", Plan(academy, RouteGoal.At(holtburg, true), recalls: new[] { lifestone, spell }).Steps[0].Name);
        }

        [TestMethod]
        public void AWayOverLand_GoesAroundWhatIsTooSteep()
        {
            var map = new LandMap(DatFiles.Physics.Data);
            var from = LandMap.ToMap(PlaceOf("Zaikhal"));
            var to = LandMap.ToMap(PortalList.Portals.First(portal => portal.Name == "West Zaikhal Freehold Portal").Position);

            Assert.IsTrue(map.TryFindWay(from, to, out var way, out var meters));
            Assert.IsTrue(way.Count > 1, "It is a straight line.");
            Assert.AreEqual(to, way[^1]);
            Assert.IsTrue(meters > Vector2.Distance(from, to) && meters < 2 * Vector2.Distance(from, to), $"{meters} m");

            // To an island there is none, whichever end is on it.
            var island = LandMap.ToMap(PlaceOf("Ayan Baqur"));
            Assert.IsFalse(map.TryFindWay(from, island, out _, out _));
            Assert.IsFalse(map.TryFindWay(island, from, out _, out _));
        }

        [TestMethod]
        public void APointOfTheMap_IsThePlaceItCameFrom()
        {
            var place = LandMap.FromMap(LandMap.ToMap(holtburg));

            Assert.AreEqual(holtburg.Cell, place.Cell);
            Assert.AreEqual(holtburg.Frame.Origin.X, place.Frame.Origin.X, 0.01f);
            Assert.AreEqual(holtburg.Frame.Origin.Y, place.Frame.Origin.Y, 0.01f);
        }

        private static WorldPosition PlaceOf(string name)
        {
            Assert.IsTrue(RouteGoal.TryFind(name, out var goal), name);
            return goal.Places[0];
        }

        private static Route Plan(WorldPosition from, string to, int level = 50, bool usesQuestPortals = false, Recall recalls = null)
        {
            Assert.IsTrue(RouteGoal.TryFind(to, out var goal), to);
            return Plan(from, goal, level, usesQuestPortals, recalls != null ? new[] { recalls } : null);
        }

        private static Route Plan(WorldPosition from, RouteGoal goal, int level = 50, bool usesQuestPortals = false,
            Recall[] recalls = null, MappedPortal closed = null)
        {
            return DatFiles.Physics.Routes.Plan(new RouteRequest
            {
                From = from,
                Goal = goal,
                Within = 5,
                Level = level,
                Speed = 8,
                UsesQuestPortals = usesQuestPortals,
                Recalls = recalls ?? Array.Empty<Recall>(),
                Closed = closed != null ? new HashSet<MappedPortal> { closed } : new HashSet<MappedPortal>(),
            });
        }
    }
}
