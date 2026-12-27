using System;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Client;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;

using Mag_ACClient.Core.Networking;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests.Networking
{
    /// <summary>
    /// The retail client's rule for when everything a character carries has arrived.
    /// </summary>
    [TestClass]
    public class CarriedObjectTrackerTests
    {
        private const uint Player = 0x50000001;
        private const uint Sword = 0x80000010;
        private const uint Potion = 0x80000011;
        private const uint Pack = 0x80000020;
        private const uint Gem = 0x80000021;
        private const uint Key = 0x80000022;

        private readonly CarriedObjectTracker tracker = new CarriedObjectTracker();

        [TestInitialize]
        public void EnterWorld()
        {
            tracker.Start(Player);
        }

        [TestMethod]
        public void AnItemThatLeavesThePack_IsNoLongerWaitedFor()
        {
            Create(Player);
            Describe((Sword, ContainerType.NonContainer), (Potion, ContainerType.NonContainer), (Gem, ContainerType.NonContainer), (Key, ContainerType.NonContainer));
            Assert.AreEqual(4, tracker.CountMissing());

            var waiting = tracker.WhenAllArrivedAsync();

            // Used up, wielded, dropped, and put in a chest that isn't the character's.
            tracker.Process(Event(TestMessages.ItemRemoved(Potion)));
            Assert.AreEqual(3, tracker.CountMissing());

            tracker.Process(Event(TestMessages.ItemWielded(Player, 2, Sword, EquipMask.MeleeWeapon)));
            Assert.AreEqual(2, tracker.CountMissing());

            tracker.Process(Event(TestMessages.ItemPutInWorld(Player, 3, Gem)));
            Assert.AreEqual(1, tracker.CountMissing());
            Assert.IsFalse(waiting.IsCompleted);

            tracker.Process(Event(TestMessages.ItemPutInContainer(Player, 4, Key, 0x80000777)));
            Assert.AreEqual(0, tracker.CountMissing());
            Assert.IsTrue(waiting.IsCompletedSuccessfully);
        }

        [TestMethod]
        public void AnItemPutInAPack_IsWaitedFor()
        {
            Create(Player);
            Describe((Pack, ContainerType.Container));
            Create(Pack);
            tracker.Process(Event(TestMessages.ViewContents(Player, 2, Pack)));
            Assert.IsTrue(tracker.WhenAllArrivedAsync().IsCompletedSuccessfully);

            // Into the main pack, and into the side pack, before either item has arrived.
            tracker.Process(Event(TestMessages.ItemPutInContainer(Player, 3, Sword, Player)));
            tracker.Process(Event(TestMessages.ItemPutInContainer(Player, 4, Gem, Pack)));
            Assert.AreEqual(2, tracker.CountMissing());

            var waiting = tracker.WhenAllArrivedAsync();
            Assert.IsFalse(waiting.IsCompleted);

            Create(Sword);
            Create(Gem);
            Assert.IsTrue(waiting.IsCompletedSuccessfully);
        }

        [TestMethod]
        public void AnItemMovedBetweenPacks_IsCountedOnce_AndAPackThatLeavesTakesItsListWithIt()
        {
            Create(Player);
            Describe((Sword, ContainerType.NonContainer), (Pack, ContainerType.Container));
            Create(Pack);
            tracker.Process(Event(TestMessages.ViewContents(Player, 2, Pack, Gem)));
            Assert.AreEqual(2, tracker.CountMissing());

            tracker.Process(Event(TestMessages.ItemPutInContainer(Player, 3, Sword, Pack)));
            Assert.AreEqual(2, tracker.CountMissing());

            // The pack is dropped with both still missing.
            tracker.Process(Event(TestMessages.ItemPutInWorld(Player, 4, Pack)));
            Assert.AreEqual(0, tracker.CountMissing());
            Assert.IsTrue(tracker.WhenAllArrivedAsync().IsCompletedSuccessfully);
        }

        [TestMethod]
        public void ACharacterThatCarriesNothing_NeedsItsDescriptionAndItself()
        {
            Assert.IsFalse(tracker.WhenAllArrivedAsync().IsCompleted);

            Create(Player);
            Assert.IsFalse(tracker.WhenAllArrivedAsync().IsCompleted, "The description hasn't come.");

            Describe();
            Assert.IsTrue(tracker.WhenAllArrivedAsync().IsCompletedSuccessfully);
            Assert.AreEqual(0, tracker.CountMissing());
        }

        [TestMethod]
        public void EverythingInTheMainPack_MustArrive()
        {
            Create(Player);
            Describe((Sword, ContainerType.NonContainer), (Potion, ContainerType.NonContainer), (Pack, ContainerType.Container));
            Assert.AreEqual(3, tracker.CountMissing());

            var waiting = tracker.WhenAllArrivedAsync();

            Create(Sword);
            Create(Pack);
            Assert.IsFalse(waiting.IsCompleted);
            Assert.AreEqual(1, tracker.CountMissing());

            // Something else in the world doesn't count.
            Create(0x80000999);
            Assert.IsFalse(waiting.IsCompleted);

            Create(Potion);
            Assert.IsTrue(waiting.IsCompletedSuccessfully);
            Assert.IsTrue(tracker.WhenAllArrivedAsync().IsCompletedSuccessfully);
        }

        [TestMethod]
        public void ASidePack_CountsAsItIs_UntilItsListComes()
        {
            Create(Player);
            Describe((Pack, ContainerType.Container));
            Create(Pack);

            // retail: a pack with no list of its own holds nothing that is waited for.
            Assert.IsTrue(tracker.WhenAllArrivedAsync().IsCompletedSuccessfully);

            // Once the list has come, what is on it is waited for too.
            Assert.IsTrue(tracker.Process(Event(TestMessages.ViewContents(Player, 2, Pack, Gem, Key))));
            var waiting = tracker.WhenAllArrivedAsync();
            Assert.IsFalse(waiting.IsCompleted);
            Assert.AreEqual(2, tracker.CountMissing());

            Create(Gem);
            Create(Key);
            Assert.IsTrue(waiting.IsCompletedSuccessfully);
        }

        [TestMethod]
        public void AListThatComesBeforeItsPack_StillCounts()
        {
            Create(Player);
            Describe((Pack, ContainerType.Foci));
            tracker.Process(Event(TestMessages.ViewContents(Player, 2, Pack, Gem)));
            Create(Gem);

            var waiting = tracker.WhenAllArrivedAsync();
            Assert.IsFalse(waiting.IsCompleted, "The pack itself hasn't arrived.");

            Create(Pack);
            Assert.IsTrue(waiting.IsCompletedSuccessfully);
        }

        [TestMethod]
        public void TheListsOfOtherContainers_ArentWaitedFor()
        {
            Create(Player);
            Describe((Sword, ContainerType.NonContainer));
            Create(Sword);

            // A chest in the world that the server lists, which the character doesn't carry.
            tracker.Process(Event(TestMessages.ViewContents(Player, 2, 0x70000001, Gem)));
            Assert.IsTrue(tracker.WhenAllArrivedAsync().IsCompletedSuccessfully);
        }

        [TestMethod]
        public void ADelete_DoesntUndoAnArrival()
        {
            Create(Player);
            Describe((Sword, ContainerType.NonContainer));
            Create(Sword);

            // Retail servers sent a delete of the player's own object during 69 of 438 logins in the captures.
            foreach (var deleted in new[] { Player, Sword })
            {
                tracker.Process(new InboundMessage(GameMessageGroup.SmartboxQueue, TestMessages.Build(GameMessageOpcode.ObjectDelete, writer =>
                {
                    writer.Write(deleted);
                    writer.Write(1u);
                })));
            }

            Assert.IsTrue(tracker.WhenAllArrivedAsync().IsCompletedSuccessfully);
        }

        [TestMethod]
        public void ADescriptionThatCantBeRead_IsReported_AndOnlyTheCharacterIsWaitedFor()
        {
            Create(Player);

            var description = TestMessages.PlayerDescription(Player, (Sword, ContainerType.NonContainer));
            Assert.IsFalse(tracker.Process(Event(description.AsSpan(0, description.Length - 6).ToArray())));

            Assert.IsTrue(tracker.WhenAllArrivedAsync().IsCompletedSuccessfully);
        }

        [TestMethod]
        public void PacksThatListEachOther_DontHangTheCheck()
        {
            Create(Player);
            Describe((Pack, ContainerType.Container));
            Create(Pack);

            // No server sends this: a pack that holds itself.
            var contents = TestMessages.Build(GameMessageOpcode.GameEvent, writer =>
            {
                writer.Write(Player);
                writer.Write(2u);
                writer.Write(0x196u);
                writer.Write(Pack);
                writer.Write(1u);
                writer.Write(Pack);
                writer.Write((uint)ContainerType.Container);
            });

            Assert.IsTrue(tracker.Process(Event(contents)));
            Assert.IsTrue(tracker.WhenAllArrivedAsync().IsCompletedSuccessfully);
        }

        [TestMethod]
        public async Task AWait_EndsWhenTheConnectionIsLost()
        {
            Create(Player);
            Describe((Sword, ContainerType.NonContainer));

            var waiting = tracker.WhenAllArrivedAsync();
            tracker.Fail(new InvalidOperationException("gone"));

            await Assert.ThrowsAsync<InvalidOperationException>(() => waiting);
            await Assert.ThrowsAsync<InvalidOperationException>(() => tracker.WhenAllArrivedAsync());
        }

        [TestMethod]
        public void AfterItStops_NothingIsFollowed()
        {
            Create(Player);
            Describe((Sword, ContainerType.NonContainer));
            var waiting = tracker.WhenAllArrivedAsync();

            tracker.Stop();
            Assert.IsTrue(waiting.IsCanceled);

            // A new world session starts from nothing.
            Create(Sword);
            tracker.Start(Player);
            Create(Player);
            Describe((Sword, ContainerType.NonContainer));
            Assert.IsFalse(tracker.WhenAllArrivedAsync().IsCompleted);
        }

        private void Create(uint objectId)
        {
            Assert.IsTrue(tracker.Process(new InboundMessage(GameMessageGroup.SmartboxQueue, TestMessages.ObjectCreate(objectId))));
        }

        private void Describe(params (uint Id, ContainerType Kind)[] carried)
        {
            Assert.IsTrue(tracker.Process(Event(TestMessages.PlayerDescription(Player, carried))));
        }

        private static InboundMessage Event(byte[] message)
        {
            return new InboundMessage(GameMessageGroup.UIQueue, message);
        }
    }
}
