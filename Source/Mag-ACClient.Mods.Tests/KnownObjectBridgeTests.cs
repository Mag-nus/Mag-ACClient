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
            bridge.Sync(new[] { Create(Holder), item });
            Assert.IsFalse(IsHidden(bridge, Item));

            bridge.Sync(new[] { Create(Holder, PhysicsState.Hidden), item });
            Assert.IsTrue(IsHidden(bridge, Item));
            bridge.Sync(new[] { Create(Holder), item });
            Assert.IsFalse(IsHidden(bridge, Item));
        }

        [TestMethod]
        public void HeldItem_HiddenOnItsOwnStaysHidden()
        {
            var bridge = new KnownObjectBridge();
            var holder = Create(Holder);

            bridge.Sync(new[] { holder, Create(Item, holder: Holder, translucency: 1f) });
            Assert.IsTrue(IsHidden(bridge, Item));
            bridge.Sync(new[] { holder, Create(Item, translucency: 1f) });
            Assert.IsTrue(IsHidden(bridge, Item));
        }

        [TestMethod]
        public void TranslucencyBackToZero_DoesNotShowWhatTheStateHides()
        {
            var bridge = new KnownObjectBridge();
            bridge.Sync(new[] { Create(Item, translucency: 0.5f) });
            Assert.IsFalse(IsHidden(bridge, Item));
            bridge.Sync(new[] { Create(Item, PhysicsState.NoDraw) });
            Assert.IsTrue(IsHidden(bridge, Item));
        }

        private static bool IsHidden(KnownObjectBridge bridge, uint id)
        {
            Assert.IsTrue(bridge.TryGetVisual(id, out var visual));
            return visual.EffectiveNoDraw;
        }

        private static KnownObject Create(uint id, PhysicsState state = default, uint holder = 0, float? translucency = null) =>
            KnownObject.From(new GameMessageObjectCreate
            {
                ObjectId = id,
                Physics = new PhysicsDescription
                {
                    State = state,
                    // A bare graphic, which needs no dats
                    SetupId = 0x01000001u,
                    Position = holder != 0 ? null : new WorldPosition(0xA9B40001u, new Vector3(10f, 10f, 0f), Quaternion.Identity),
                    ParentId = holder != 0 ? holder : null,
                    ParentLocation = holder != 0 ? ParentLocation.RightHand : ParentLocation.None,
                    Translucency = translucency
                }
            });
    }
}
