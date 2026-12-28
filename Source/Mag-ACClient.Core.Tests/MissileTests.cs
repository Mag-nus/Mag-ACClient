using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Entity.Enum.Properties;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Fighting with a bow and wielding its ammunition, against the network tests' scripted server.
    /// </summary>
    [TestClass]
    public class MissileTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Bow = 0x80000010;
        private const uint WornArrows = 0x80000011;
        private const uint MoreArrows = 0x80000012;
        private const uint FireArrows = 0x80000013;
        private const uint Bolts = 0x80000014;
        private const uint WornDaggers = 0x80000015;
        private const uint MoreDaggers = 0x80000016;
        private const uint Crossbow = 0x80000017;
        private const uint Olthoi = 0x70000040;
        private const uint Pet = 0x70000041;

        private const ushort BowStance = 0x3F;
        private const ushort NoAmmoStance = 0xE8;
        private const ushort Ready = 0x03;
        private const ushort RunForward = 0x07;
        private const ushort Reload = 0x16;
        private const ushort AimLevel = 0x1E;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private string directory;
        private uint stamp = 2;

        // The character is described with the sequences 1 to 9, the last of them its instance.
        private ushort movement = 7;

        [TestInitialize]
        public void MakeADirectory()
        {
            directory = Directory.CreateTempSubdirectory("mag-acclient-").FullName;
        }

        [TestCleanup]
        public void RemoveTheDirectory()
        {
            Directory.Delete(directory, true);
        }

        [TestMethod]
        public async Task AScript_ShootsUntilItIsOutOfArrows_AndPutsOnMore()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                await SendAsync(server, TestMessages.ItemCreate(MoreArrows, "Fire Arrow", Character, stackSize: 100, maxStackSize: 250, validLocations: EquipMask.MissileAmmo,
                    combatUse: CombatUse.Ammo, classId: 301, ammoType: AmmoType.Arrow));

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    local target = world.nearest('monster')
                    print(combat.mode('missile'))
                    print(combat.attack(target, { height = 'high', accuracy = 0.25 }))
                    print(combat.attack(target, { power = 0 }))
                    print(combat.mode())
                    print(combat.mode('missile'))
                    print(combat.attack(target))
                    print(inventory.equip('Fire Arrow'))");

                Assert.AreEqual("04000000", await ReceiveAsync(server, GameActionType.ChangeCombatMode));

                // Nothing is sent before the server has the character stand ready with its bow, and then the bar fills first.
                var attack = ReceiveAsync(server, GameActionType.TargetedMissileAttack);
                await Task.Delay(300);
                Assert.IsFalse(attack.IsCompleted);
                await MoveAsync(server, NoAmmoStance, Ready);
                await Task.Delay(300);
                Assert.IsFalse(attack.IsCompleted);
                await MoveAsync(server, BowStance, Ready);
                Assert.AreEqual("40000070" + "01000000" + "0000803E", await attack);

                // As ACE does it: a shot that is evaded, and one that kills, which is reported in no other way.
                await MoveAsync(server, BowStance, AimLevel);
                await MoveAsync(server, BowStance, Reload);
                await server.SendAsync(TestMessages.BlowEvaded(Character, stamp++, "Olthoi Soldier"));
                await MoveAsync(server, BowStance, Ready);
                await SendEventAsync(server, GameEventType.AttackDone, writer => writer.Write(0u));
                await SendEventAsync(server, GameEventType.CombatCommenceAttack);
                await MoveAsync(server, BowStance, AimLevel);
                await SendEventAsync(server, GameEventType.KillerNotification, writer => writer.WriteString16L("You killed Olthoi Soldier!"));
                await MoveAsync(server, BowStance, Ready);
                await SendEventAsync(server, GameEventType.AttackDone, writer => writer.Write((uint)WeenieError.ActionCancelled));
                Assert.AreEqual(string.Empty, await ReceiveAsync(server, GameActionType.CancelAttack));

                // The next goes out at once, for it isn't aimed at all. One arrow hits a wall. With the last one the server takes the character out
                // of combat and says the attack is done, and the arrow lands after that.
                Assert.AreEqual("40000070" + "02000000" + "00000000", await ReceiveAsync(server, GameActionType.TargetedMissileAttack));
                await MoveAsync(server, BowStance, AimLevel);
                await HitAWallAsync(server);
                await SendEventAsync(server, GameEventType.AttackDone, writer => writer.Write(0u));
                await MoveAsync(server, BowStance, AimLevel);
                await SendAsync(server, TestMessages.ItemRemoved(WornArrows));
                await SendEventAsync(server, GameEventType.CommunicationTransientString, writer => writer.WriteString16L("You are out of ammunition!"));
                await SetModeAsync(server, CombatMode.NonCombat);
                await SendEventAsync(server, GameEventType.AttackDone, writer => writer.Write((uint)WeenieError.ActionCancelled));
                Assert.AreEqual(string.Empty, await ReceiveAsync(server, GameActionType.CancelAttack));
                await Task.Delay(200);
                Assert.IsTrue(client.Combat.IsAttackPending);
                Assert.IsFalse(client.Combat.IsAttackInProgress);
                await server.SendAsync(TestMessages.BlowLanded(Character, stamp++, "Olthoi Soldier", 80));

                Assert.AreEqual("04000000", await ReceiveAsync(server, GameActionType.ChangeCombatMode));
                Assert.AreEqual("12000080" + "00008000", await ReceiveAsync(server, GameActionType.GetAndWieldItem));
                await server.SendAsync(TestMessages.ItemWielded(Character, stamp++, MoreArrows, EquipMask.MissileAmmo));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                CollectionAssert.AreEqual(new[]
                {
                    "true",
                    "true\tActionCancelled\t2\t0",
                    "true\tYouAreOutOfAmmunition\t1\t1",
                    "peace",
                    "true",
                    "false\tYou are out of ammunition!\t0\t0",
                    "true",
                }, Printed(log), string.Join("\n", log.Entries));

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// A creature behind a wall. ACE ends the attack a moment after it is told to, and that isn't the end of the next one.
        /// </summary>
        [TestMethod]
        public async Task AnAttackThatTimesOut_IsOverBeforeTheNextBegins()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    local target = world.nearest('monster')
                    combat.mode('missile')
                    print(combat.attack(target, { accuracy = 0, timeout = 0.5 }))
                    print(combat.attack(target, { accuracy = 0 }))");

                await MoveAsync(server, BowStance, Ready);
                await ReceiveAsync(server, GameActionType.TargetedMissileAttack);
                await MoveAsync(server, BowStance, AimLevel);
                await HitAWallAsync(server);
                await SendEventAsync(server, GameEventType.AttackDone, writer => writer.Write(0u));
                await MoveAsync(server, BowStance, AimLevel);

                Assert.AreEqual(string.Empty, await ReceiveAsync(server, GameActionType.CancelAttack));
                var next = ReceiveAsync(server, GameActionType.TargetedMissileAttack);
                await HitAWallAsync(server);
                await MoveAsync(server, BowStance, Ready);
                await Task.Delay(300);
                Assert.IsFalse(next.IsCompleted);
                await SendEventAsync(server, GameEventType.AttackDone, writer => writer.Write((uint)WeenieError.ActionCancelled));

                await next;
                await SendEventAsync(server, GameEventType.KillerNotification, writer => writer.WriteString16L("You killed Olthoi Soldier!"));
                await SendEventAsync(server, GameEventType.AttackDone, writer => writer.Write((uint)WeenieError.ActionCancelled));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                CollectionAssert.AreEqual(new[] { "false\ttimed out\t0\t2", "true\tActionCancelled\t1\t0" }, Printed(log), string.Join("\n", log.Entries));

                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// retail: ClientCombatSystem::HandleAttackDoneEvent tells the server to stop only after an error.
        /// </summary>
        [TestMethod]
        public async Task AnAttackDoneWithoutAnError_AfterTheServerEndsCombat_SendsNothing()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    combat.mode('missile')
                    print(combat.attack(world.nearest('monster'), { accuracy = 0 }))");

                await MoveAsync(server, BowStance, Ready);
                await ReceiveAsync(server, GameActionType.TargetedMissileAttack);
                await SetModeAsync(server, CombatMode.NonCombat);
                await SendEventAsync(server, GameEventType.AttackDone, writer => writer.Write(0u));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);
                var cancel = ReceiveAsync(server, GameActionType.CancelAttack);
                await Task.Delay(300);
                Assert.IsFalse(cancel.IsCompleted);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task AShot_IsNotSent_WhenItIsCancelledFirst_OrTheCharacterLeavesMissileMode()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                Assert.IsNull(client.Combat.SetMode(CombatMode.Missile));
                await MoveAsync(server, BowStance, Ready);
                await WorldScript.WaitForAsync(() => client.Objects.Player.Motion?.CurrentStyle == MotionStance.BowCombat, "the bow");

                // The retail client tells the server to stop even then.
                var shooting = client.Combat.AttackAsync(Olthoi, power: 1);
                Assert.IsTrue(client.Combat.IsAttackPending);
                Assert.IsFalse(client.Combat.IsAttackInProgress);
                client.Combat.CancelAttack();
                Assert.AreEqual(AttackOutcome.Declined, (await shooting.WaitAsync(timeout)).Outcome);
                Assert.AreEqual(GameActionType.CancelAttack, await ReceiveCancelOrAttackAsync(server));

                shooting = client.Combat.AttackAsync(Olthoi, power: 1);
                await SetModeAsync(server, CombatMode.NonCombat);
                Assert.AreEqual(AttackResult.Declined("The character isn't in missile mode."), await shooting.WaitAsync(timeout));

                // The bar starts over when the character sets off, and the server is told. Then the attack goes out.
                await SetModeAsync(server, CombatMode.Missile);
                await WorldScript.WaitForAsync(() => client.Combat.Mode == CombatMode.Missile, "missile mode");
                shooting = client.Combat.AttackAsync(Olthoi, power: 0.6f);
                await Task.Delay(100);
                await MoveAsync(server, BowStance, RunForward);
                Assert.AreEqual(GameActionType.CancelAttack, await ReceiveCancelOrAttackAsync(server));
                await MoveAsync(server, BowStance, Ready);
                Assert.AreEqual(GameActionType.TargetedMissileAttack, await ReceiveCancelOrAttackAsync(server));
                await SendEventAsync(server, GameEventType.CombatCommenceAttack);
                await WorldScript.WaitForAsync(() => client.Combat.IsAttackInProgress, "the shot to begin");

                // Something out of range is said to be before the attack is done, and a missile that is never heard of isn't waited for long.
                await SendEventAsync(server, GameEventType.WeenieError, writer => writer.Write((uint)WeenieError.MissileOutOfRange));
                await SendEventAsync(server, GameEventType.AttackDone, writer => writer.Write((uint)WeenieError.ActionCancelled));
                Assert.AreEqual(new AttackResult(AttackOutcome.Done, WeenieError.MissileOutOfRange, 0, 0, 0, null), await shooting.WaitAsync(timeout));

                shooting = client.Combat.AttackAsync(Olthoi, power: 0);
                await server.ReceiveActionAsync(GameActionType.TargetedMissileAttack).WaitAsync(timeout);
                await MoveAsync(server, BowStance, AimLevel);
                await SendEventAsync(server, GameEventType.AttackDone, writer => writer.Write((uint)WeenieError.ActionCancelled));
                Assert.AreEqual(new AttackResult(AttackOutcome.Done, WeenieError.ActionCancelled, 0, 0, 0, null), await shooting.WaitAsync(timeout));

                // A town crier and somebody's pet aren't for attacking.
                await SendAsync(server, Creature(Pet, "Olthoi Pet", 0));
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Pet), "the pet");
                Assert.AreEqual(AttackResult.Declined("You must select a valid combat target before attacking"), await client.Combat.AttackAsync(Pet).WaitAsync(timeout));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task TheCharacter_StopsBeforeItShoots()
        {
            if (DatFiles.Physics == null)
                Assert.Inconclusive("The dat files weren't found.");

            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server, DatFiles.Physics);
                await EnterAsync(server, client);
                await TestWorld.StandOnTheLandAsync(server, client);
                Assert.IsNull(client.Combat.SetMode(CombatMode.Missile));
                await SendAsync(server, TestMessages.Motion(Character, 100, 5, 5, BowStance, Ready));
                await WorldScript.WaitForAsync(() => client.Objects.Player.Motion?.CurrentStyle == MotionStance.BowCombat, "the bow");

                Assert.IsTrue(client.Motion.Start(MotionCommand.TurnRight));
                await server.ReceiveActionAsync(GameActionType.MoveToState).WaitAsync(timeout);

                // The movement state that says the character stands comes before the attack.
                var shooting = client.Combat.AttackAsync(Olthoi, power: 0.1f);
                await server.ReceiveActionAsync(GameActionType.MoveToState).WaitAsync(timeout);
                await server.ReceiveActionAsync(GameActionType.TargetedMissileAttack).WaitAsync(timeout);
                Assert.IsFalse(client.Motion.IsMoving);
                await SendEventAsync(server, GameEventType.AttackDone, writer => writer.Write((uint)WeenieError.ActionCancelled));
                await shooting.WaitAsync(timeout);

                // A character that sets off before its shot has gone doesn't shoot.
                shooting = client.Combat.AttackAsync(Olthoi, power: 1);
                Assert.IsTrue(client.Motion.Start(MotionCommand.WalkForward));
                Assert.AreEqual(AttackOutcome.Declined, (await shooting.WaitAsync(timeout)).Outcome);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task Ammunition_IsAddedTo_OrPutInThePlaceOfAnother()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await EnterAsync(server, client);
                await TestWorld.GiveRoomAsync(server, client);

                foreach (var (id, name, size, classId, kind) in new[]
                {
                    (MoreArrows, "Arrow", 100, 300u, AmmoType.Arrow),
                    (FireArrows, "Fire Arrow", 40, 301u, AmmoType.Arrow),
                    (Bolts, "Bolt", 40, 302u, AmmoType.Bolt),
                })
                {
                    await SendAsync(server, TestMessages.ItemCreate(id, name, Character, stackSize: (ushort)size, maxStackSize: 250, validLocations: EquipMask.MissileAmmo,
                        combatUse: CombatUse.Ammo, classId: classId, ammoType: kind));
                }

                await SendAsync(server, TestMessages.ItemCreate(Crossbow, "Crossbow", Character, validLocations: EquipMask.MissileWeapon, combatUse: CombatUse.Missile, ammoType: AmmoType.Bolt));
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Crossbow), "the items");

                var log = new NamedLog();
                var script = Start(client, log, @"
                    command_delay(0)
                    print(inventory.equip('Bolt'))
                    print(inventory.equip('Arrow'))
                    print(inventory.equip('Arrow'))
                    print(inventory.equip('Fire Arrow'))
                    print(inventory.equip('Crossbow'))");

                // There are 200 on the character already, and room for 50 more.
                Assert.AreEqual("12000080" + "11000080" + "32000000", await ReceiveAsync(server, GameActionType.StackableMerge));
                await SendAsync(server, TestMessages.StackSize(1, WornArrows, 250, 250));
                await SendAsync(server, TestMessages.StackSize(1, MoreArrows, 50, 50));

                // The others go to the pack, onto the stack that is there and what is left beside it: the client asks for one move at a time.
                Assert.AreEqual("11000080" + "01000050" + "00000000", await ReceiveAsync(server, GameActionType.PutItemInContainer));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, WornArrows, Character));
                Assert.AreEqual("13000080" + "00008000", await ReceiveAsync(server, GameActionType.GetAndWieldItem));
                await server.SendAsync(TestMessages.ItemWielded(Character, stamp++, FireArrows, EquipMask.MissileAmmo));

                // A crossbow is no use with arrows: the bow comes off, then they do.
                Assert.AreEqual("10000080" + "01000050" + "00000000", await ReceiveAsync(server, GameActionType.PutItemInContainer));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, Bow, Character));
                Assert.AreEqual("13000080" + "01000050" + "00000000", await ReceiveAsync(server, GameActionType.PutItemInContainer));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, stamp++, FireArrows, Character));
                Assert.AreEqual("17000080" + "00004000", await ReceiveAsync(server, GameActionType.GetAndWieldItem));
                await server.SendAsync(TestMessages.ItemWielded(Character, stamp++, Crossbow, EquipMask.MissileWeapon));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                CollectionAssert.AreEqual(new[]
                {
                    "false\tCannot be used with Yumi",
                    "true",
                    "false\tYou cannot wield more Arrows",
                    "true",
                    "true",
                }, Printed(log), string.Join("\n", log.Entries));

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ThrownWeapons_AreAddedToThoseInTheHand()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await SendAsync(server, TestMessages.ItemCreate(WornDaggers, "Throwing Dagger", 0, Character, EquipMask.MissileWeapon, stackSize: 10, maxStackSize: 100,
                    validLocations: EquipMask.MissileWeapon, combatUse: CombatUse.Missile, classId: 310));
                await SendAsync(server, TestMessages.ItemCreate(MoreDaggers, "Throwing Dagger", Character, stackSize: 30, maxStackSize: 100,
                    validLocations: EquipMask.MissileWeapon, combatUse: CombatUse.Missile, classId: 310));
                await SendAsync(server, Creature(Olthoi, "Olthoi Soldier", ObjectDescriptionFlag.Attackable));
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Olthoi), "the daggers and the creature");

                var adding = client.Inventory.EquipAsync(MoreDaggers);
                Assert.AreEqual("16000080" + "15000080" + "1E000000", await ReceiveAsync(server, GameActionType.StackableMerge));
                await SendAsync(server, TestMessages.StackSize(1, WornDaggers, 40, 40));
                await SendAsync(server, TestMessages.ItemRemoved(MoreDaggers));
                Assert.AreEqual(InventoryOutcome.Moved, (await adding.WaitAsync(timeout)).Outcome);

                // They take no ammunition, so none is missed.
                Assert.AreEqual(CombatMode.Missile, client.Combat.GetDefaultMode());
                Assert.IsNull(client.Combat.SetMode(CombatMode.Missile));
                await MoveAsync(server, 0x47, Ready);
                var throwing = client.Combat.AttackAsync(Olthoi, AttackHeight.Low, 0);
                Assert.AreEqual("40000070" + "03000000" + "00000000", await ReceiveAsync(server, GameActionType.TargetedMissileAttack));

                // Nothing is put on or taken up meanwhile.
                await SendEventAsync(server, GameEventType.CombatCommenceAttack);
                await WorldScript.WaitForAsync(() => client.Combat.IsAttackInProgress, "the shot to begin");
                Assert.AreEqual(EquipResult.Declined("You cannot move or use an item while attacking"), await client.Inventory.EquipAsync(WornDaggers).WaitAsync(timeout));
                client.Combat.AbandonAttack();
                await throwing.WaitAsync(timeout);
                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// Enters the world as a character with a bow in its hand and 200 arrows, with an olthoi near it.
        /// </summary>
        private async Task EnterAsync(ScriptedServer server, GameClient client)
        {
            await TestWorld.EnterAsync(server, client);
            await SendAsync(server, TestMessages.ItemCreate(Bow, "Yumi", 0, Character, EquipMask.MissileWeapon, validLocations: EquipMask.MissileWeapon,
                combatUse: CombatUse.Missile, ammoType: AmmoType.Arrow));
            await SendAsync(server, TestMessages.ItemCreate(WornArrows, "Arrow", 0, Character, EquipMask.MissileAmmo, stackSize: 200, maxStackSize: 250,
                validLocations: EquipMask.MissileAmmo, combatUse: CombatUse.Ammo, classId: 300, ammoType: AmmoType.Arrow));
            await SendAsync(server, Creature(Olthoi, "Olthoi Soldier", ObjectDescriptionFlag.Attackable));
            await WorldScript.WaitForAsync(() => client.Objects.Contains(Olthoi), "the bow, the arrows and the creature");
        }

        private static byte[] Creature(uint id, string name, ObjectDescriptionFlag flags)
        {
            return TestMessages.ObjectCreate(id, TestWorld.Here, new Vector3(2, 1, 1), Quaternion.Identity, new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1), name, ItemType.Creature, flags);
        }

        private static Task SendAsync(ScriptedServer server, byte[] message)
        {
            return server.SendAsync(message, GameMessageGroup.SmartboxQueue);
        }

        private Task SendEventAsync(ScriptedServer server, GameEventType type, Action<BinaryWriter> write = null)
        {
            return server.SendAsync(TestMessages.CharacterEvent(Character, stamp++, type, write));
        }

        /// <summary>
        /// The server has the character take up a motion.
        /// </summary>
        private Task MoveAsync(ScriptedServer server, ushort stance, ushort forwardCommand)
        {
            return SendAsync(server, TestMessages.Motion(Character, 9, movement, movement++, stance, forwardCommand));
        }

        private static Task HitAWallAsync(ScriptedServer server)
        {
            return server.SendAsync(TestMessages.Build(GameMessageOpcode.ServerMessage, writer =>
            {
                writer.WriteString16L("Your missile attack hit the environment.");
                writer.Write((uint)ChatMessageType.Broadcast);
            }));
        }

        private Task SetModeAsync(ScriptedServer server, CombatMode mode)
        {
            return server.SendAsync(TestMessages.PrivateUpdate((uint)GameMessageOpcode.PrivateUpdatePropertyInt, (byte)stamp, (uint)PropertyInt.CombatMode, writer => writer.Write((int)mode)));
        }

        private static async Task<string> ReceiveAsync(ScriptedServer server, GameActionType action)
        {
            return TestWorld.Arguments(await server.ReceiveActionAsync(action).WaitAsync(timeout));
        }

        /// <summary>
        /// Which of the two comes first.
        /// </summary>
        private static async Task<GameActionType> ReceiveCancelOrAttackAsync(ScriptedServer server)
        {
            while (true)
            {
                var message = await server.ReceiveAsync().WaitAsync(timeout);
                if (message.Data.Length < 12 || BitConverter.ToUInt32(message.Data, 0) != (uint)GameMessageOpcode.GameAction)
                    continue;

                var action = (GameActionType)BitConverter.ToUInt32(message.Data, 8);
                if (action == GameActionType.CancelAttack || action == GameActionType.TargetedMissileAttack)
                    return action;
            }
        }

        private Script Start(GameClient client, NamedLog log, string source)
        {
            var path = Path.Combine(directory, "missiles.lua");
            File.WriteAllText(path, source);

            var script = new Script(client, path, log.Create("script"));

            _ = Task.Run(async () =>
            {
                await foreach (var message in client.Messages.ReadAllAsync())
                    script.OnMessage(message);
            });

            script.Start();
            return script;
        }

        private static string[] Printed(NamedLog log)
        {
            return log.Entries.Where(entry => entry.StartsWith("[script] Information: ") && !entry.Contains(": Script ")).Select(entry => entry.Replace("[script] Information: ", string.Empty)).ToArray();
        }
    }
}
