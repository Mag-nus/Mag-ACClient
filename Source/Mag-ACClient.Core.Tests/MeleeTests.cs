using System;
using System.Diagnostics;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// What a blow waits for before it is sent, against the network tests' scripted server.
    /// </summary>
    [TestClass]
    public class MeleeTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Olthoi = 0x70000040;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private uint stamp = 2;

        [TestMethod]
        public async Task ABlow_IsSentWhenTheBarHasFilled()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                Assert.IsNull(client.Combat.SetMode(CombatMode.Melee));

                var clock = Stopwatch.StartNew();
                var striking = client.Combat.AttackAsync(Olthoi, power: 0.5f);
                Assert.IsTrue(client.Combat.IsAttackPending);
                Assert.IsFalse(client.Combat.IsAttackInProgress);
                Assert.AreEqual(AttackOutcome.Busy, (await client.Combat.AttackAsync(Olthoi)).Outcome);

                await server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack).WaitAsync(timeout);
                Assert.IsTrue(clock.Elapsed >= TimeSpan.FromSeconds(0.49), clock.Elapsed.ToString());
                Assert.IsFalse(client.Combat.IsAttackInProgress, "Nothing is held back until the server says the blow begins.");

                await server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.CombatCommenceAttack));
                await WorldScript.WaitForAsync(() => client.Combat.IsAttackInProgress, "the blow to begin");

                await FinishAsync(server);
                Assert.AreEqual(new AttackResult(AttackOutcome.Done, WeenieError.ActionCancelled, 0, 0, 0, null), await striking.WaitAsync(timeout));
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ABlow_IsNotSent_WhenItIsCancelledFirst_OrTheCharacterLeavesMeleeMode()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                Assert.IsNull(client.Combat.SetMode(CombatMode.Melee));

                var striking = client.Combat.AttackAsync(Olthoi, power: 0.3f);
                client.Combat.CancelAttack();
                Assert.AreEqual(AttackResult.Declined("The attack was cancelled before it was sent."), await striking.WaitAsync(timeout));

                striking = client.Combat.AttackAsync(Olthoi, power: 0.3f);
                Assert.IsNull(client.Combat.SetMode(CombatMode.NonCombat));
                Assert.AreEqual(AttackResult.Declined("The character isn't in melee mode."), await striking.WaitAsync(timeout));

                // The target is gone by the time the bar has filled.
                Assert.IsNull(client.Combat.SetMode(CombatMode.Melee));
                striking = client.Combat.AttackAsync(Olthoi, power: 0.3f);
                await server.SendAsync(TestMessages.ObjectDelete(Olthoi, 1), GameMessageGroup.SmartboxQueue);
                Assert.AreEqual(AttackResult.Declined("You must select a valid combat target before attacking"), await striking.WaitAsync(timeout));

                // Of the three the server has heard only that the first was called off, and what follows is the first blow it is asked for.
                await SendCreatureAsync(server, client);
                striking = client.Combat.AttackAsync(Olthoi, AttackHeight.Low, 0);
                await server.ReceiveActionAsync(GameActionType.CancelAttack).WaitAsync(timeout);
                Assert.AreEqual("40000070" + "03000000" + "00000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack).WaitAsync(timeout)));
                await FinishAsync(server);
                await striking.WaitAsync(timeout);
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task TheCharacter_StopsBeforeItStrikes()
        {
            if (DatFiles.Physics == null)
                Assert.Inconclusive("The dat files weren't found.");

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);
                await TestWorld.StandOnTheLandAsync(server, client);
                Assert.IsNull(client.Combat.SetMode(CombatMode.Melee));

                Assert.IsTrue(client.Motion.Start(MotionCommand.TurnRight));
                await server.ReceiveActionAsync(GameActionType.MoveToState).WaitAsync(timeout);

                // The movement state that says the character stands comes before the attack.
                var striking = client.Combat.AttackAsync(Olthoi, power: 0.1f);
                Assert.IsFalse(client.Motion.IsMoving);
                await server.ReceiveActionAsync(GameActionType.MoveToState).WaitAsync(timeout);
                await server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack).WaitAsync(timeout);
                await FinishAsync(server);
                await striking.WaitAsync(timeout);

                // A character that sets off before its blow has gone doesn't strike.
                striking = client.Combat.AttackAsync(Olthoi, power: 1);
                Assert.IsTrue(client.Motion.Start(MotionCommand.WalkForward));
                Assert.AreEqual(AttackOutcome.Declined, (await striking.WaitAsync(timeout)).Outcome);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public void TheBar_FillsFasterWithAWeaponInEachHand()
        {
            Assert.AreEqual(TimeSpan.FromSeconds(1), CombatRules.GetBarFillTime(MotionStance.SwordCombat));
            Assert.AreEqual(TimeSpan.FromSeconds(0.8), CombatRules.GetBarFillTime(MotionStance.DualWieldCombat));
        }

        private async Task EnterAsync(ScriptedServer server, GameClient client)
        {
            await TestWorld.EnterAsync(server, client);
            await SendCreatureAsync(server, client);
        }

        private static async Task SendCreatureAsync(ScriptedServer server, GameClient client)
        {
            var sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1);
            await server.SendAsync(TestMessages.ObjectCreate(Olthoi, TestWorld.Here, new Vector3(2, 1, 1), Quaternion.Identity, sequences, "Olthoi Soldier", ItemType.Creature,
                ObjectDescriptionFlag.Attackable), GameMessageGroup.SmartboxQueue);
            await WorldScript.WaitForAsync(() => client.Objects.Contains(Olthoi), "the creature");
        }

        /// <summary>
        /// The server ends the attack, as ACE ends every one.
        /// </summary>
        private Task FinishAsync(ScriptedServer server)
        {
            return server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, GameEventType.AttackDone, writer => writer.Write((uint)WeenieError.ActionCancelled)));
        }
    }
}
