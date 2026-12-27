using System;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using ACE.Entity.Enum;
using ACE.Networking.Common;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Scripting;
using Mag_ACClient.Core.Tests.Helpers;

namespace Mag_ACClient.Core.Tests
{
    /// <summary>
    /// Putting things on and fighting, as a script asks for them, against the network tests' scripted server.
    /// What goes out is what the retail client sends when its player uses an item, changes combat mode and attacks.
    /// </summary>
    [TestClass]
    public class EquipAndCombatTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Sword = 0x80000010;
        private const uint Shield = 0x80000011;
        private const uint Mace = 0x80000012;
        private const uint Boots = 0x80000013;
        private const uint Sollerets = 0x80000014;
        private const uint Ring = 0x80000015;
        private const uint Olthoi = 0x70000040;

        // The same layer of the same part of the body, for the two things that go on the feet.
        private const CoverageMask Feet = (CoverageMask)0x10000;

        private static readonly TimeSpan timeout = TestWorld.Timeout;

        private string directory;

        [TestInitialize]
        public void MakeADirectory()
        {
            directory = Path.Combine(Path.GetTempPath(), "Mag-ACClient.Core.Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
        }

        [TestCleanup]
        public void RemoveTheDirectory()
        {
            Directory.Delete(directory, true);
        }

        [TestMethod]
        public async Task WhatIsInTheWay_ComesOffFirst()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                await TestWorld.GiveRoomAsync(server, client);

                // A sword and a shield in the hands and boots on the feet; a two-handed mace, better boots and a ring in the pack.
                await server.SendAsync(TestMessages.ItemCreate(Sword, "Iron Sword", 0, Character, EquipMask.MeleeWeapon, validLocations: EquipMask.MeleeWeapon,
                    combatUse: CombatUse.Melee), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Shield, "Kite Shield", 0, Character, EquipMask.Shield, validLocations: EquipMask.Shield,
                    combatUse: CombatUse.Shield), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Boots, "Leather Boots", 0, Character, EquipMask.FootWear, validLocations: EquipMask.FootWear,
                    priority: Feet), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Mace, "Acid Great Star Mace", Character, validLocations: EquipMask.TwoHanded,
                    combatUse: CombatUse.TwoHanded), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Sollerets, "Relic Alduressa Sollerets", Character, validLocations: EquipMask.FootWear | EquipMask.LowerLegWear,
                    priority: Feet), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Ring, "Gold Ring", Character, validLocations: EquipMask.FingerWear), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Ring), "the items");

                var log = new NamedLog();
                var script = Start(client, log, "gear.lua", @"
                    command_delay(0)
                    print(inventory.equip('Relic*'))
                    print(inventory.dequip('*Boots*'))
                    print(inventory.equip('Relic*'))
                    print(inventory.equip('*Tetsubo*'))
                    print(inventory.equip('*Mace*'))
                    print(inventory.equip('*Mace*'))
                    print(inventory.equip('Kite Shield'))
                    print(inventory.equip('Gold Ring'))
                    print(inventory.dequip('Gold Ring'))");

                // The boots that are on are in the way of the better ones, and the retail client says so and sends nothing.
                // Taken off, they go to the main pack; then the better ones go on, wherever they fit.
                Assert.AreEqual("13000080" + "01000050" + "00000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.PutItemInContainer).WaitAsync(timeout)));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, 2, Boots, Character));

                Assert.AreEqual("14000080" + "80010000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.GetAndWieldItem).WaitAsync(timeout)));
                await server.SendAsync(TestMessages.ItemWielded(Character, 3, Sollerets, EquipMask.FootWear | EquipMask.LowerLegWear));

                // The mace needs both hands: the sword goes to the pack, then the shield, each once the server has moved the one before.
                Assert.AreEqual("10000080" + "01000050" + "00000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.PutItemInContainer).WaitAsync(timeout)));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, 4, Sword, Character));

                Assert.AreEqual("11000080" + "01000050" + "00000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.PutItemInContainer).WaitAsync(timeout)));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, 5, Shield, Character));

                Assert.AreEqual("12000080" + "00000002", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.GetAndWieldItem).WaitAsync(timeout)));
                await server.SendAsync(TestMessages.ItemWielded(Character, 6, Mace, EquipMask.TwoHanded));

                // The ring goes on the right hand, and comes off into the main pack.
                Assert.AreEqual("15000080" + "00000800", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.GetAndWieldItem).WaitAsync(timeout)));
                await server.SendAsync(TestMessages.ItemWielded(Character, 7, Ring, EquipMask.FingerWearRight));
                Assert.AreEqual("15000080" + "01000050" + "00000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.PutItemInContainer).WaitAsync(timeout)));
                await server.SendAsync(TestMessages.ItemPutInContainer(Character, 8, Ring, Character));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                CollectionAssert.AreEqual(new[]
                {
                    "[script] Information: Script gear.lua started",
                    "[script] Information: false\tYou must remove your Leather Boots to wear that",
                    "[script] Information: true",
                    "[script] Information: true",
                    "[script] Information: false\tnothing in the pack is called '*Tetsubo*'",
                    "[script] Information: true",
                    "[script] Information: false\tnothing in the pack is called '*Mace*'",
                    "[script] Information: false\tA shield may not be worn with the Acid Great Star Mace",
                    "[script] Information: true",
                    "[script] Information: true",
                    "[script] Information: Script gear.lua finished",
                }, log.Entries);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ACharacter_Fights()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                var sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1);
                await server.SendAsync(TestMessages.ObjectCreate(Olthoi, TestWorld.Here, new Vector3(2, 1, 1), Quaternion.Identity, sequences, "Olthoi Soldier",
                    ItemType.Creature, ObjectDescriptionFlag.Attackable), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Mace, "Acid Great Star Mace", 0, Character, EquipMask.TwoHanded, validLocations: EquipMask.TwoHanded,
                    combatUse: CombatUse.TwoHanded), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Mace) && client.Objects.Contains(Olthoi), "the creature and the mace");

                var log = new NamedLog();
                var script = Start(client, log, "fight.lua", @"
                    command_delay(0)
                    local target = world.nearest('monster')
                    print(combat.mode(), combat.attack(target))
                    print(combat.mode('missile'))
                    print(combat.mode('melee'), combat.mode())
                    print(combat.attack(character.id() + 99))
                    print(combat.attack(target, { height = 'low', power = 0.75 }))
                    print(combat.attack(target, { timeout = 0.2, power = 0 }))
                    print(combat.mode('peace'), combat.mode(), combat.kills())");

                // Into melee mode, which the client takes up without waiting to be told.
                Assert.AreEqual("02000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.ChangeCombatMode).WaitAsync(timeout)));

                // A low blow at three quarters power. As ACE does it: the first blow lands and ends with no error, the server begins the next by
                // itself, that one is evaded, the third kills, and the attack ends with an error because the creature is dead.
                // The retail client answers that error by telling the server to stop.
                Assert.AreEqual("40000070" + "03000000" + "0000403F", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack).WaitAsync(timeout)));
                await server.SendAsync(TestMessages.BlowLanded(Character, 2, "Olthoi Soldier", 120));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 3, GameEventType.AttackDone, writer => writer.Write(0u)));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 4, GameEventType.CombatCommenceAttack));
                await server.SendAsync(TestMessages.BlowEvaded(Character, 5, "Olthoi Soldier"));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 6, GameEventType.KillerNotification, writer => writer.WriteString16L("You killed Olthoi Soldier!")));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 7, GameEventType.AttackDone, writer => writer.Write((uint)WeenieError.ActionCancelled)));
                Assert.AreEqual(string.Empty, TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.CancelAttack).WaitAsync(timeout)));

                // A long fight: blows keep coming, so the script's limit, which is on the time with no blow, doesn't end it.
                // When they stop and the server says nothing more, the client tells it to stop and gives up waiting.
                Assert.AreEqual("40000070" + "02000000" + "00000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack).WaitAsync(timeout)));
                await Task.Delay(150);
                await server.SendAsync(TestMessages.BlowLanded(Character, 8, "Olthoi Soldier", 80));
                await Task.Delay(150);
                await server.SendAsync(TestMessages.BlowLanded(Character, 9, "Olthoi Soldier", 80));
                Assert.AreEqual(string.Empty, TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.CancelAttack).WaitAsync(timeout)));

                Assert.AreEqual("01000000", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.ChangeCombatMode).WaitAsync(timeout)));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                CollectionAssert.AreEqual(new[]
                {
                    "[script] Information: Script fight.lua started",
                    "[script] Information: peace\tfalse\tThe character isn't in melee or missile mode.\t0\t0",
                    "[script] Information: false\tYou can't enter missile mode while wielding the Acid Great Star Mace",
                    "[script] Information: true\tmelee",
                    "[script] Information: false\tYou must select a valid combat target before attacking\t0\t0",
                    "[script] Information: true\tActionCancelled\t3\t0",
                    "[script] Information: true\ttimed out\t2\t0",
                    "[script] Information: true\tpeace\t1",
                    "[script] Information: Script fight.lua finished",
                }, log.Entries);

                Assert.IsFalse(client.Combat.IsAttackPending);
                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task ACharacterNotSetToRepeatItsAttacks_StrikesOnce()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);
                Assert.IsTrue(client.Combat.RepeatsAttacks);

                // As ACE answers /config AutoRepeatAttack off.
                await server.SendAsync(TestMessages.PlayerDescription(Character, 2, CharacterOptions1.Default & ~CharacterOptions1.AutoRepeatAttack));

                var sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1);
                await server.SendAsync(TestMessages.ObjectCreate(Olthoi, TestWorld.Here, new Vector3(2, 1, 1), Quaternion.Identity, sequences, "Olthoi Soldier",
                    ItemType.Creature, ObjectDescriptionFlag.Attackable), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Olthoi) && !client.Combat.RepeatsAttacks, "the creature and the new options");

                var log = new NamedLog();
                var script = Start(client, log, "once.lua", @"
                    command_delay(0)
                    print(character.option('AutoRepeatAttack'), character.option('autotarget'), character.option('HearGeneralChat'))
                    print(character.option('HearPKDeaths'), character.option('HearPKDeath'), character.options().ShowTooltips)
                    combat.mode('melee')
                    print(combat.attack(world.nearest('monster')))");

                await server.ReceiveActionAsync(GameActionType.ChangeCombatMode).WaitAsync(timeout);
                await server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack).WaitAsync(timeout);

                // The one blow, and the attack is over without the client telling the server to stop.
                await server.SendAsync(TestMessages.BlowLanded(Character, 3, "Olthoi Soldier", 120));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 4, GameEventType.AttackDone, writer => writer.Write(0u)));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                CollectionAssert.AreEqual(new[]
                {
                    "[script] Information: Script once.lua started",
                    "[script] Information: false\ttrue\ttrue",
                    "[script] Information: true\ttrue\ttrue",
                    "[script] Information: true\tNone\t1\t0",
                    "[script] Information: Script once.lua finished",
                }, log.Entries);

                Assert.IsFalse(client.Combat.IsAttackPending);
                await client.DisposeAsync();
            }
        }

        /// <summary>
        /// Starts a script, and gives it the server's messages as whoever runs a script does.
        /// </summary>
        private Script Start(GameClient client, NamedLog log, string name, string source)
        {
            var path = Path.Combine(directory, name);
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
    }
}
