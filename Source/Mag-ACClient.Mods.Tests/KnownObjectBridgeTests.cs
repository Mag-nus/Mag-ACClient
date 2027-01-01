using System.Numerics;

using ACE.Entity.Enum;
using ACE.Entity;
using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Core;

namespace Mag_ACClient.Mods.Tests
{
    [TestClass]
    public class KnownObjectBridgeTests
    {
        private const uint Holder = 0x80000001u;
        private const uint Item = 0x80000002u;

        [TestMethod]
        public void HeldItem_IsHiddenAndShownWithItsHolder()
        {
            var bridge = new KnownObjectBridge();
            var item = Create(Item, holder: Holder);

            bridge.Sync(new[] { Create(Holder, PhysicsState.Hidden), item });
            Assert.IsTrue(IsHidden(bridge, Item));

            // The holder is deleted while hidden, and described again in sight.
            bridge.Sync(new[] { item });
            Assert.IsFalse(IsHidden(bridge, Item));
            var holder = Create(Holder);
            bridge.Sync(new[] { holder, item });
            Assert.IsFalse(IsHidden(bridge, Item));

            bridge.Sync(new[] { holder.WithState(PhysicsState.Hidden, 1), item });
            Assert.IsTrue(IsHidden(bridge, Item));
            bridge.Sync(new[] { holder.WithState(default, 2), item });
            Assert.IsFalse(IsHidden(bridge, Item));

            // Made anew in sight while it was hidden.
            bridge.Sync(new[] { holder.WithState(PhysicsState.Hidden, 3), item });
            bridge.Sync(new[] { Create(Holder), item });
            Assert.IsFalse(IsHidden(bridge, Item));
        }

        [TestMethod]
        public void HeldItem_HiddenOnItsOwnStaysHidden()
        {
            var bridge = new KnownObjectBridge();
            var holder = Create(Holder);
            var item = Create(Item, holder: Holder, translucency: 1f);

            bridge.Sync(new[] { holder, item });
            Assert.IsTrue(IsHidden(bridge, Item));
            bridge.Sync(new[] { holder, item.MovedTo(Place, 1, 0) });
            Assert.IsTrue(IsHidden(bridge, Item));
        }

        [TestMethod]
        public void AnObjectMadeAnew_IsBuiltFromItsNewDescription()
        {
            var bridge = new KnownObjectBridge();
            var first = Create(Holder, translucency: 0.5f);
            var item = Create(Item, holder: Holder);

            bridge.Sync(new[] { first, item });
            Assert.IsTrue(bridge.TryGetVisual(Holder, out var before));
            bridge.Sync(new[] { first.MovedTo(Place, 1, 0), item });
            Assert.IsTrue(bridge.TryGetVisual(Holder, out var moved));
            Assert.AreSame(before, moved);

            bridge.Sync(new[] { Create(Holder, PhysicsState.NoDraw, translucency: 0f, setup: 0x01000002u, scale: 2f), item });
            Assert.IsTrue(bridge.TryGetVisual(Holder, out var anew));
            Assert.AreEqual(0x01000002u, anew.SetupId);
            Assert.AreEqual(2f, anew.Scale);
            Assert.AreEqual(1, anew.Children.Count);
            Assert.IsTrue(IsHidden(bridge, Holder));
        }

        [TestMethod]
        public void EveryVisual_HeldOnesToo_IsGivenOutAsItIsMade()
        {
            var bridge = new KnownObjectBridge();
            var made = 0;
            bridge.VisualMade = _ => made++;
            var objects = new[] { Create(Holder), Create(Item, holder: Holder) };

            bridge.Sync(objects);
            bridge.Sync(objects);
            Assert.AreEqual(2, made);
        }

        [TestMethod]
        public void AnObjectMadeStatic_IsHeldStillUntilItStopsBeingStatic()
        {
            var bridge = new KnownObjectBridge();
            var made = Create(Holder, PhysicsState.Static);

            bridge.Sync(new[] { made });
            Assert.IsTrue(bridge.TryGetVisual(Holder, out var visual));
            Assert.IsTrue(visual.IsHeldStill);

            bridge.Sync(new[] { made.WithState(default, 1) });
            Assert.IsFalse(visual.IsHeldStill);

            // It was active by then, and goes on.
            bridge.Sync(new[] { made.WithState(PhysicsState.Static, 2) });
            Assert.IsFalse(visual.IsHeldStill);
        }

        private static bool IsHidden(KnownObjectBridge bridge, uint id)
        {
            Assert.IsTrue(bridge.TryGetVisual(id, out var visual));
            return visual.EffectiveNoDraw;
        }

        private static readonly WorldPosition Place = new WorldPosition(0xA9B40001u, new Vector3(10f, 10f, 0f), Quaternion.Identity);

        // The default setup is a bare graphic, which needs no dats
        private static KnownObject Create(uint id, PhysicsState state = default, uint holder = 0, float? translucency = null, uint setup = 0x01000001u, float? scale = null) =>
            KnownObject.From(new GameMessageObjectCreate
            {
                ObjectId = id,
                Physics = new PhysicsDescription
                {
                    State = state,
                    SetupId = setup,
                    Scale = scale,
                    Position = holder != 0 ? null : Place,
                    ParentId = holder != 0 ? holder : null,
                    ParentLocation = holder != 0 ? ParentLocation.RightHand : ParentLocation.None,
                    Translucency = translucency
                }
            });
    }
}
