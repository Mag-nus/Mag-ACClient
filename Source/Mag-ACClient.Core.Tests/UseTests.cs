using System;
using System.Diagnostics;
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
    /// Using things, against the network tests' scripted server.
    /// What goes out, and what doesn't, is what the retail client sends when its player double-clicks a thing and chooses a target for it.
    /// </summary>
    [TestClass]
    public class UseTests
    {
        private const uint Character = TestWorld.Character;
        private const uint Charge = 0x80000020;
        private const uint Gem = 0x80000021;
        private const uint Sword = 0x80000022;
        private const uint Rock = 0x80000023;
        private const uint Mace = 0x80000024;
        private const uint Door = 0x70000050;
        private const uint Olthoi = 0x70000051;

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
        public async Task AScript_UsesThings()
        {
            using (var server = new ScriptedServer())
            {
                var client = TestWorld.NewClient(server);
                await TestWorld.EnterAsync(server, client);

                // In the pack: a mana charge, which is used on the character or on what it carries, a gem that is used by itself, a sword, and a
                // rock that has no use. Nearby, a door.
                await server.SendAsync(TestMessages.ItemCreate(Charge, "Mana Charge", Character, type: ItemType.ManaStone,
                    usable: Usable.SourceContainedTargetSelfOrContained, targetType: ItemType.Creature | ItemType.Jewelry), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Gem, "Gem", Character, type: ItemType.Gem, usable: Usable.Contained), GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Sword, "Iron Sword", Character, validLocations: EquipMask.MeleeWeapon, combatUse: CombatUse.Melee),
                    GameMessageGroup.SmartboxQueue);
                await server.SendAsync(TestMessages.ItemCreate(Rock, "Rock", Character, usable: Usable.No), GameMessageGroup.SmartboxQueue);

                var sequences = new ObjectSequences(1, 1, 1, 1, 1, 1, 1, 1, 1);
                await server.SendAsync(TestMessages.ObjectCreate(Door, TestWorld.Here, new Vector3(3, 1, 1), Quaternion.Identity, sequences, "Door", ItemType.Misc,
                    ObjectDescriptionFlag.Stuck | ObjectDescriptionFlag.Door), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Rock) && client.Objects.Contains(Door), "the items and the door");

                var log = new NamedLog();
                var script = Start(client, log, "use.lua", @"
                    command_delay(0)
                    print(use('Mana Charge', character.id()))
                    print(use('Mana Charge', character.id()))
                    print(use('Mana Charge'))
                    print(use('Gem'))
                    print(use('Gem', character.id()))
                    print(use('Iron Sword'))
                    print(use('Rock'))
                    print(use('Mana Charge', 'Rock'))
                    print(use('Door', nil, { timeout = 1 }))
                    print(use(inventory.find('Gem')))
                    print(use('Tetsubo'))");

                // The charge on the character, twice. The second waits, as the retail client lets 0.2 s pass between uses, and the server finds
                // nothing left to charge.
                Assert.AreEqual("20000080" + "01000050", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.UseWithTarget).WaitAsync(timeout)));
                var between = Stopwatch.StartNew();
                await server.SendAsync(TestMessages.CharacterEvent(Character, 2, GameEventType.UseDone, writer => writer.Write(0u)));

                Assert.AreEqual("20000080" + "01000050", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.UseWithTarget).WaitAsync(timeout)));
                Assert.IsTrue(between.Elapsed >= TimeSpan.FromSeconds(0.15), $"The second use came {between.Elapsed.TotalSeconds:F3} s after the first.");
                await server.SendAsync(TestMessages.CharacterEvent(Character, 3, GameEventType.UseDone, writer => writer.Write((uint)WeenieError.ActionCancelled)));

                // The gem by itself.
                Assert.AreEqual("21000080", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.Use).WaitAsync(timeout)));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 4, GameEventType.UseDone, writer => writer.Write(0u)));

                // The door, which this server never answers about. The script stops waiting, and the answer to the next use is that use's.
                Assert.AreEqual("50000070", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.Use).WaitAsync(timeout)));

                Assert.AreEqual("21000080", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.Use).WaitAsync(timeout)));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 5, GameEventType.UseDone, writer => writer.Write(0u)));

                await script.Completion.WaitAsync(timeout);
                Assert.AreEqual(ScriptStatus.Finished, script.Status, script.Error);

                CollectionAssert.AreEqual(new[]
                {
                    "[script] Information: Script use.lua started",
                    "[script] Information: true",
                    "[script] Information: false\tActionCancelled",
                    "[script] Information: false\tChoose a target for the Mana Charge",
                    "[script] Information: true",
                    "[script] Information: false\tThe Gem isn't used on a target.",
                    "[script] Information: false\tThe retail client puts the Iron Sword on when it is used: equip it instead.",
                    "[script] Information: false\tThe Rock cannot be used",
                    "[script] Information: false\tCannot use the Mana Charge with the Rock",
                    "[script] Information: false\ttimed out",
                    "[script] Information: true",
                    "[script] Information: false\tnothing carried or nearby is called 'Tetsubo'",
                    "[script] Information: Script use.lua finished",
                }, log.Entries);

                await client.DisposeAsync();
            }
        }

        [TestMethod]
        public async Task NothingIsUsed_WhileAnItemMovesOrAnAttackBegins()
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
                await server.SendAsync(TestMessages.ItemCreate(Gem, "Gem", Character, type: ItemType.Gem, usable: Usable.Contained), GameMessageGroup.SmartboxQueue);
                await WorldScript.WaitForAsync(() => client.Objects.Contains(Gem) && client.Objects.Contains(Olthoi), "the creature and the items");

                // An item the server hasn't yet said it moved.
                var moving = client.Inventory.PutInContainerAsync(Gem, Character);
                await server.ReceiveActionAsync(GameActionType.PutItemInContainer).WaitAsync(timeout);
                Assert.AreEqual(UseResult.Declined("You can only move or use one item at a time"), await client.ItemUse.UseAsync(Gem).WaitAsync(timeout));

                await server.SendAsync(TestMessages.ItemPutInContainer(Character, 2, Gem, Character));
                Assert.AreEqual(InventoryOutcome.Moved, (await moving.WaitAsync(timeout)).Outcome);

                // A blow the server has said began, and not yet that it is done.
                Assert.IsNull(client.Combat.SetMode(CombatMode.Melee));
                await server.ReceiveActionAsync(GameActionType.ChangeCombatMode).WaitAsync(timeout);

                var attacking = client.Combat.AttackAsync(Olthoi);
                await server.ReceiveActionAsync(GameActionType.TargetedMeleeAttack).WaitAsync(timeout);
                await server.SendAsync(TestMessages.CharacterEvent(Character, 3, GameEventType.CombatCommenceAttack));
                await WorldScript.WaitForAsync(() => client.Combat.IsAttackInProgress, "the blow to begin");
                Assert.AreEqual(UseResult.Declined("You cannot move or use an item while attacking"), await client.ItemUse.UseAsync(Gem).WaitAsync(timeout));

                // Its first blow is over. The character repeats its attacks, so the attack goes on, and the retail client uses things again.
                await server.SendAsync(TestMessages.CharacterEvent(Character, 4, GameEventType.AttackDone, writer => writer.Write(0u)));
                await WorldScript.WaitForAsync(() => !client.Combat.IsAttackInProgress, "the blow to be over");
                Assert.IsTrue(client.Combat.IsAttackPending);

                var use = client.ItemUse.UseAsync(Gem);
                Assert.AreEqual("21000080", TestWorld.Arguments(await server.ReceiveActionAsync(GameActionType.Use).WaitAsync(timeout)));
                await server.SendAsync(TestMessages.CharacterEvent(Character, 5, GameEventType.UseDone, writer => writer.Write(0u)));
                Assert.IsTrue((await use.WaitAsync(timeout)).Succeeded);

                client.Combat.AbandonAttack();
                await attacking.WaitAsync(timeout);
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
