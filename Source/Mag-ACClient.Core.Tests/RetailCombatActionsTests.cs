using System;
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
    [TestClass]
    public class RetailCombatActionsTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Here = TestWorld.Here;
        private static readonly TimeSpan Timeout = TestWorld.Timeout;

        [TestMethod]
        public async Task Combat_ToggleMode_FireMissileAsync_AndSetCharacterOption_MatchRetail()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            const uint Bow = 0x80000601u;
            const uint Monster = 0x70000602u;

            var seq = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1);
            await server.SendAsync(TestMessages.ItemCreate(Bow, "Longbow", 0, Character, EquipMask.MissileWeapon, validLocations: EquipMask.MissileWeapon, combatUse: CombatUse.Missile), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ObjectCreate(Monster, Here, new Vector3(10, 0, 0), Quaternion.Identity, seq, "Drudge Skulker", ItemType.Creature, ObjectDescriptionFlag.Attackable), GameMessageGroup.SmartboxQueue);
            await WaitForAsync(() => client.Objects.Contains(Monster));

            // ToggleMode enters Missile mode when wielding a bow.
            Assert.IsNull(client.Combat.ToggleMode());
            Assert.AreEqual(CombatMode.Missile, client.Combat.Mode);
            var enterMode = await server.ReceiveActionAsync(GameActionType.ChangeCombatMode).WaitAsync(Timeout);
            Assert.AreEqual((uint)CombatMode.Missile, BitConverter.ToUInt32(enterMode.Data, 12));

            // FireMissileAsync sends TargetedMissileAttack (0x000A) and tracks CommenceAttack + AttackDone.
            var shot = client.Combat.FireMissileAsync(Monster, AttackHeight.High, 0.75f);
            var missileAct = await server.ReceiveActionAsync(GameActionType.TargetedMissileAttack).WaitAsync(Timeout);
            Assert.AreEqual(Monster, BitConverter.ToUInt32(missileAct.Data, 12));
            Assert.AreEqual((uint)AttackHeight.High, BitConverter.ToUInt32(missileAct.Data, 16));
            Assert.AreEqual(0.75f, BitConverter.ToSingle(missileAct.Data, 20), 1e-4f);
            Assert.IsTrue(client.Combat.IsAttackPending);
            Assert.IsTrue(client.Combat.IsAttackInProgress);

            await server.SendAsync(TestMessages.CharacterEvent(Character, 2, GameEventType.AttackDone, w => w.Write(0u)));
            await WaitForAsync(() => !client.Combat.IsAttackInProgress);
            Assert.IsTrue(client.Combat.IsAttackPending, "AutoRepeat keeps missile attack pending after clean AttackDone.");

            // Server commences the next repeating shot -> IsAttackInProgress becomes true again.
            await server.SendAsync(TestMessages.CharacterEvent(Character, 3, GameEventType.CombatCommenceAttack));
            await WaitForAsync(() => client.Combat.CommenceCount == 1);
            Assert.IsTrue(client.Combat.IsAttackInProgress);

            // Toggling back to Peace cancels the active attack before changing combat mode.
            Assert.IsNull(client.Combat.ToggleMode());
            Assert.AreEqual(CombatMode.NonCombat, client.Combat.Mode);
            await server.ReceiveActionAsync(GameActionType.CancelAttack).WaitAsync(Timeout);
            var exitMode = await server.ReceiveActionAsync(GameActionType.ChangeCombatMode).WaitAsync(Timeout);
            Assert.AreEqual((uint)CombatMode.NonCombat, BitConverter.ToUInt32(exitMode.Data, 12));

            await server.SendAsync(TestMessages.CharacterEvent(Character, 4, GameEventType.AttackDone, w => w.Write(0u)));
            var result = await shot.WaitAsync(Timeout);
            Assert.AreEqual(AttackOutcome.Done, result.Outcome);

            // SetCharacterOption sends GameActionSetSingleCharacterOption and updates CharacterState immediately.
            Assert.IsTrue(client.Character.HasOption(CharacterOptions1.AutoRepeatAttack));
            client.SetCharacterOption(CharacterOption.AutoRepeatAttacks, false);
            var optAct = await server.ReceiveActionAsync(GameActionType.SetSingleCharacterOption).WaitAsync(Timeout);
            Assert.AreEqual((uint)CharacterOption.AutoRepeatAttacks, BitConverter.ToUInt32(optAct.Data, 12));
            Assert.AreEqual(0u, BitConverter.ToUInt32(optAct.Data, 16));
            Assert.IsFalse(client.Character.HasOption(CharacterOptions1.AutoRepeatAttack));

            await client.DisposeAsync();
        }

        private static async Task WaitForAsync(Func<bool> predicate)
        {
            var deadline = DateTime.UtcNow + Timeout;
            while (!predicate())
            {
                if (DateTime.UtcNow >= deadline)
                    Assert.Fail("Timed out waiting for combat state.");
                await Task.Delay(10);
            }
        }
    }
}
