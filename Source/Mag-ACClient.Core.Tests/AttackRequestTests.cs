using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// The attack a player asks for by holding a key, with the times and powers of the retail client's ClientCombatSystem.
    /// </summary>
    [TestClass]
    public class AttackRequestTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Monster = 0x70000801;

        private readonly ManualTimeProvider clock = new ManualTimeProvider();
        private readonly List<string> refusals = new List<string>();

        private ScriptedServer server;
        private GameClient client;
        private Combat combat;
        private uint selected = Monster;
        private uint stamp = 1;

        [TestInitialize]
        public async Task EnterTheWorld()
        {
            server = new ScriptedServer();
            client = TestWorld.NewClient(server, handler: message => combat?.Process(message));
            await TestWorld.EnterAsync(server, client);

            await server.SendAsync(TestMessages.ObjectCreate(Monster, TestWorld.Here, new Vector3(5, 0, 0), Quaternion.Identity,
                new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1), "Drudge", ItemType.Creature, ObjectDescriptionFlag.Attackable), GameMessageGroup.SmartboxQueue);
            await WorldScript.WaitForAsync(() => client.Objects.Contains(Monster), "the creature");
            // Nobody is ready for a blow without a combat table.
            await server.SendAsync(TestMessages.PrivateUpdate((uint)GameMessageOpcode.PrivateUpdatePropertyDataID, 1, (uint)PropertyDataId.CombatTable, writer => writer.Write(0x30000000u)));
            await WorldScript.WaitForAsync(() => client.Character.GetDataId(PropertyDataId.CombatTable) != null, "the combat table");

            // A second one with the test's own clock, for the client's own goes by the real time.
            combat = new Combat(client.Session, client.Objects, client.Character, null, clock) { Motion = client.Motion, AttackTarget = () => selected };
            combat.Refused += refusals.Add;
        }

        [TestCleanup]
        public async Task LeaveTheWorld()
        {
            await client.DisposeAsync();
            server.Dispose();
        }

        [TestMethod]
        public async Task AKeyThatIsTapped_AttacksWhenTheBarReachesThePowerThatIsSet()
        {
            Assert.IsNull(combat.SetMode(CombatMode.Melee));
            combat.PressAttack(AttackHeight.High);
            Advance(0.2);
            combat.ReleaseAttack();
            Advance(0.2);
            Assert.AreEqual(PowerBarMode.Combat, combat.PowerBarMode);
            Assert.AreEqual(0.4f, combat.PowerBarLevel, 1e-3f);
            Assert.IsFalse(combat.IsAttackInProgress);

            Advance(0.15);
            await ExpectAttackAsync(AttackHeight.High, 0.5f);
            Assert.IsFalse(combat.IsAttackInProgress, "Items move until the server says a blow begins.");
        }

        [TestMethod]
        public async Task AnOverchargedAttack_IsFollowedByOneWithThePowerThatIsSet()
        {
            Assert.IsNull(combat.SetMode(CombatMode.Melee));
            combat.PressAttack(AttackHeight.Low);
            Advance(0.25);

            // Another height changes nothing but the height.
            combat.PressAttack(AttackHeight.Medium);
            Advance(0.5);
            Assert.IsFalse(combat.IsAttackInProgress);

            combat.ReleaseAttack();
            await ExpectAttackAsync(AttackHeight.Medium, 0.75f);
            await ExpectAttackAsync(AttackHeight.Medium, 0.5f);
        }

        [TestMethod]
        public async Task ARepeatingAttack_TakesANewHeightAndPower_AndRefillsTheBarByItself()
        {
            Assert.IsNull(combat.SetMode(CombatMode.Melee));
            await AttackAsync(AttackHeight.High);

            // Asked for while the server hasn't answered, it waits for the answer and then goes out at once.
            combat.PressAttack(AttackHeight.Low);
            combat.ReleaseAttack();
            await SendAsync(GameEventType.CombatCommenceAttack);
            Assert.IsTrue(combat.IsAttackInProgress);
            await AttackDoneAsync();
            await ExpectAttackAsync(AttackHeight.Low, 0.5f);

            // The power that was changed in the meantime goes out when the blow is done, and the server doesn't answer that.
            combat.DesiredPower = 0.8f;
            await AttackDoneAsync();
            await ExpectAttackAsync(AttackHeight.Low, 0.8f);
            Assert.IsFalse(combat.IsAttackInProgress);

            Advance(0.4);
            Assert.AreEqual(0.4f, combat.PowerBarLevel, 1e-3f);
            Advance(0.6);
            Assert.AreEqual(0.8f, combat.PowerBarLevel, 1e-3f);
            Assert.IsFalse(combat.IsAttackInProgress, "A bar that fills by itself attacks nothing.");

            // An error ends it, and the server is told.
            await AttackDoneAsync(WeenieError.ActionCancelled);
            await server.ReceiveActionAsync(GameActionType.CancelAttack).WaitAsync(TestWorld.Timeout);
            Assert.IsFalse(combat.IsRepeating);
            Assert.AreEqual(PowerBarMode.None, combat.PowerBarMode);
        }

        [TestMethod]
        public async Task ABlowThatIsDone_LeavesTheBarOfAHeldKeyAlone()
        {
            Assert.IsNull(combat.SetMode(CombatMode.Melee));
            await AttackAsync(AttackHeight.High);
            await AttackDoneAsync();
            Advance(0.3);
            combat.PressAttack(AttackHeight.High);
            await SendAsync(GameEventType.CombatCommenceAttack);
            await AttackDoneAsync();
            Advance(0.3);
            Assert.AreEqual(0.6f, combat.PowerBarLevel, 1e-3f);
        }

        [TestMethod]
        public async Task AnAttackAskedForDuringOneThatFails_IsMadeWhenTheBarHasFilled()
        {
            Assert.IsNull(combat.SetMode(CombatMode.Melee));
            await AttackAsync(AttackHeight.High);
            combat.PressAttack(AttackHeight.Low);
            combat.ReleaseAttack();
            await AttackDoneAsync(WeenieError.ActionCancelled);
            Assert.IsFalse(combat.IsAttackInProgress);

            Advance(0.55);
            await ExpectAttackAsync(AttackHeight.Low, 0.5f);
        }

        [TestMethod]
        public async Task WithoutTheOptionToRepeat_AnotherSelectionLeavesTheAttackAlone()
        {
            Assert.IsNull(combat.SetMode(CombatMode.Melee));
            await AttackAsync(AttackHeight.High);
            Assert.IsTrue(combat.IsRepeatAttackInProgress);

            client.Settings.Set(CharacterOption.AutoRepeatAttacks, false);
            Assert.IsFalse(combat.IsRepeatAttackInProgress);
        }

        [TestMethod]
        public async Task TheAdvancedInterface_FillsTheBarWithoutATarget_AndAttacksWithWhatItHolds()
        {
            client.Settings.Set(CharacterOption.AdvancedCombatInterface, true);
            Assert.IsNull(combat.SetMode(CombatMode.Melee));
            selected = 0;
            combat.PressAttack(AttackHeight.High);
            Assert.AreEqual(0, refusals.Count);
            Advance(0.3);
            Assert.AreEqual(PowerBarMode.AdvancedCombat, combat.PowerBarMode);

            selected = Monster;
            combat.ReleaseAttack();
            await ExpectAttackAsync(AttackHeight.High, 0.3f);
        }

        [TestMethod]
        public void WithoutATarget_AHeldKeyIsRefusedOnce_AndStartsNothingLater()
        {
            Assert.IsNull(combat.SetMode(CombatMode.Melee));
            selected = 0;
            combat.PressAttack(AttackHeight.High);
            selected = Monster;
            Advance(1);
            Assert.AreEqual("You must select a valid combat target before attacking", string.Join("|", refusals));
            Assert.AreEqual(PowerBarMode.None, combat.PowerBarMode);
        }

        private void Advance(double seconds)
        {
            clock.Advance(seconds);
            combat.UpdateAttackRequest();
        }

        private async Task AttackAsync(AttackHeight height)
        {
            combat.PressAttack(height);
            Advance(0.5);
            combat.ReleaseAttack();
            await ExpectAttackAsync(height, 0.5f);
        }

        private async Task AttackDoneAsync(WeenieError error = WeenieError.None)
        {
            var count = combat.DoneCount;
            await server.SendAsync(TestMessages.CharacterEvent(Character, ++stamp, GameEventType.AttackDone, writer => writer.Write((uint)error)));
            await WaitForEventAsync(() => combat.DoneCount > count);
        }

        private async Task SendAsync(GameEventType type)
        {
            var count = combat.CommenceCount;
            await server.SendAsync(TestMessages.CharacterEvent(Character, ++stamp, type));
            await WaitForEventAsync(() => combat.CommenceCount > count);
        }

        // The counts go up before the rest of the event is taken in, on the network's thread.
        private static async Task WaitForEventAsync(Func<bool> isCounted)
        {
            await WorldScript.WaitForAsync(isCounted, "the server's event");
            await Task.Delay(50);
        }

        private async Task ExpectAttackAsync(AttackHeight height, float power)
        {
            var attack = await server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack).WaitAsync(TestWorld.Timeout);
            Assert.AreEqual(Monster, BitConverter.ToUInt32(attack.Data, 12));
            Assert.AreEqual(height, (AttackHeight)BitConverter.ToUInt32(attack.Data, 16));
            Assert.AreEqual(power, BitConverter.ToSingle(attack.Data, 20), 1e-3f);
        }
    }
}
