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

        [TestMethod]
        public async Task Combat_ObjectIsAttackable_MatchesRetailPkFreePkAndNpcRules()
        {
            using var server = new ScriptedServer();
            var client = TestWorld.NewClient(server);
            await TestWorld.EnterAsync(server, client);

            var seq = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1);
            const uint Monster = 0x70000701u;
            const uint FriendlyNpc = 0x70000702u;
            const uint NonPkPlayer = 0x50000703u;
            const uint FreePkPlayer = 0x50000704u;

            await server.SendAsync(TestMessages.ObjectCreate(Monster, Here, new Vector3(5, 0, 0), Quaternion.Identity, seq, "Drudge", ItemType.Creature, ObjectDescriptionFlag.Attackable), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ObjectCreate(FriendlyNpc, Here, new Vector3(6, 0, 0), Quaternion.Identity, seq, "Town Crier", ItemType.Creature, ObjectDescriptionFlag.None), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ObjectCreate(NonPkPlayer, Here, new Vector3(7, 0, 0), Quaternion.Identity, seq, "Adventurer", ItemType.Creature, ObjectDescriptionFlag.Player | ObjectDescriptionFlag.Attackable), GameMessageGroup.SmartboxQueue);
            await server.SendAsync(TestMessages.ObjectCreate(FreePkPlayer, Here, new Vector3(8, 0, 0), Quaternion.Identity, seq, "Arena", ItemType.Creature, ObjectDescriptionFlag.Player | ObjectDescriptionFlag.FreePkStatus), GameMessageGroup.SmartboxQueue);
            await WaitForAsync(() => client.Objects.Contains(FreePkPlayer));

            Assert.IsTrue(client.Combat.IsAttackable(Monster));
            Assert.IsFalse(client.Combat.IsAttackable(FriendlyNpc), "Non-attackable NPC must not be attackable.");
            Assert.IsFalse(client.Combat.IsAttackable(NonPkPlayer), "Non-PK player must not be attackable by NPK.");
            Assert.IsTrue(client.Combat.IsAttackable(FreePkPlayer), "FreePkStatus player must be attackable.");

            // Mutual PK / PKLite check via static ObjectIsAttackable.
            Assert.IsTrue(client.Objects.TryGet(NonPkPlayer, out var npcPlayer));
            Assert.IsFalse(Combat.IsObjectAttackable(npcPlayer, Character, ObjectDescriptionFlag.PlayerKiller));
            Assert.IsTrue(Combat.IsObjectAttackable(npcPlayer, Character, ObjectDescriptionFlag.FreePkStatus));

            await client.DisposeAsync();
        }

        [TestMethod]
        public void CharacterState_EnchantmentDueling_MatchesRetailSharedCategoryRebasedStartTimeAndFlags()
        {
            static Enchantment MakeEnch(ushort id, SpellCategory cat, uint power, EnchantmentTypeFlags flags, uint key, float val) =>
                new Enchantment(id, 0, cat, power, 300.0, 0.0, 0, 0f, 0f, 0.0, flags, key, val, null);

            // Shared category dueling: Multiplicative and Additive in the same SpellCategory duel each other (not separate maps).
            var multLow = MakeEnch(100, SpellCategory.StrengthRaising, 100, EnchantmentTypeFlags.Attribute | EnchantmentTypeFlags.Multiplicative, (uint)ACE.Entity.Enum.Properties.PropertyAttribute.Strength, 1.5f);
            var addHigh = MakeEnch(101, SpellCategory.StrengthRaising, 200, EnchantmentTypeFlags.Attribute | EnchantmentTypeFlags.Additive, (uint)ACE.Entity.Enum.Properties.PropertyAttribute.Strength, 25f);
            var cooldown = MakeEnch(102, SpellCategory.StrengthRaising, 999, EnchantmentTypeFlags.Attribute | EnchantmentTypeFlags.Additive | EnchantmentTypeFlags.Cooldown, (uint)ACE.Entity.Enum.Properties.PropertyAttribute.Strength, 99f);

            var winners = CharacterState.DuelEnchantments(
                new[] { (multLow, 10.0), (addHigh, 10.0), (cooldown, 10.0) },
                EnchantmentTypeFlags.Attribute,
                (uint)ACE.Entity.Enum.Properties.PropertyAttribute.Strength);
            Assert.AreEqual(1, winners.Count);
            Assert.AreEqual((ushort)101, winners[0].SpellId, "Higher-power Additive must beat lower-power Multiplicative in same category, and Cooldown must be excluded.");

            // Equal power tie-break: newer rebased StartTime (ReceivedAt + StartTime) wins even when raw StartTime is 0 on both.
            var older = MakeEnch(200, SpellCategory.RunRaising, 150, EnchantmentTypeFlags.Skill | EnchantmentTypeFlags.Additive, (uint)Skill.Run, 15f);
            var newer = MakeEnch(201, SpellCategory.RunRaising, 150, EnchantmentTypeFlags.Skill | EnchantmentTypeFlags.Additive, (uint)Skill.Run, 35f);
            var tieWinners = CharacterState.DuelEnchantments(
                new[] { (newer, 50.0), (older, 10.0) },
                EnchantmentTypeFlags.Skill,
                (uint)Skill.Run);
            Assert.AreEqual(1, tieWinners.Count);
            Assert.AreEqual((ushort)201, tieWinners[0].SpellId);

            // AttackSkills (0x10000) & DefenseSkills (0x20000) blanket flags apply to retail skill sets.
            var atkAura = MakeEnch(300, (SpellCategory)100, 100, EnchantmentTypeFlags.Skill | EnchantmentTypeFlags.Additive | EnchantmentTypeFlags.AttackSkills, 0u, 10f);
            var defAura = MakeEnch(301, SpellCategory.MeleeDefenseRaising, 100, EnchantmentTypeFlags.Skill | EnchantmentTypeFlags.Additive | EnchantmentTypeFlags.DefenseSkills, 0u, 12f);
            Assert.AreEqual(1, CharacterState.DuelEnchantments(new[] { (atkAura, 1.0) }, EnchantmentTypeFlags.Skill, (uint)Skill.HeavyWeapons).Count);
            Assert.AreEqual(0, CharacterState.DuelEnchantments(new[] { (atkAura, 1.0) }, EnchantmentTypeFlags.Skill, (uint)Skill.MeleeDefense).Count);
            Assert.AreEqual(1, CharacterState.DuelEnchantments(new[] { (defAura, 1.0) }, EnchantmentTypeFlags.Skill, (uint)Skill.MeleeDefense).Count);
            Assert.AreEqual(0, CharacterState.DuelEnchantments(new[] { (defAura, 1.0) }, EnchantmentTypeFlags.Skill, (uint)Skill.HeavyWeapons).Count);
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
